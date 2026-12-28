using System.Collections.Concurrent;
using System.Data;
using System.Diagnostics;
using System.Text;
using Microsoft.Data.SqlClient;
using Npgsql;

namespace Sql2Pg.Core;

public sealed class Migrator(SourceSettings source, TargetSettings target, MigrationOptions options,
    IProgress<MigrationEvent>? progress = null)
{
    private const string LockTimeout = "SET lock_timeout = '30s'; SET statement_timeout = 0; SET client_min_messages = warning";

    public async Task<MigrationResult> RunAsync(IReadOnlyList<TableRef> tables, CancellationToken ct = default)
    {
        if (tables.Count == 0) throw new InvalidOperationException("No tables are selected.");

        using var output = new RunOutput(options.OutputDirectory, progress);
        output.Report(Severity.Info, $"Source {source.DataSource}/{source.Database}, target {target.Host}:{target.Port}/{target.Database}" +
                                     (options.DryRun ? " (dry run)" : ""));
        var watch = Stopwatch.StartNew();
        try
        {
            await ExecuteAsync(output, tables.Distinct().ToList(), ct);
        }
        catch (Exception e) when (ct.IsCancellationRequested)
        {
            output.Result.Cancelled = true;
            output.Report(Severity.Warning, $"Cancelled by the operator ({e.GetType().Name}). Committed tables are kept.");
        }
        catch (Exception e)
        {
            output.Report(Severity.Error, e.Message);
            output.Result.Warnings.Add($"The run stopped: {e.Message}");
            throw;
        }
        finally
        {
            output.Result.Duration = watch.Elapsed;
            output.Report(Severity.Info, $"Total duration: {watch.Elapsed:hh\\:mm\\:ss\\.f}");
            output.WriteReport($"- Source: `{source.DataSource}` / `{source.Database}`\n- Target: `{target.Host}:{target.Port}` / `{target.Database}`\n" +
                               $"- Mode: {options.ExistingTables}{(options.DryRun ? ", dry run" : "")}\n" +
                               $"- Total duration: {watch.Elapsed:hh\\:mm\\:ss\\.f}");
        }
        return output.Result;
    }

    private async Task ExecuteAsync(RunOutput output, List<TableRef> tables, CancellationToken ct)
    {
        await using var sql = new SqlConnection(source.ToConnectionString());
        await sql.OpenAsync(ct);

        var definitions = new List<SourceTable>();
        foreach (var table in tables) definitions.Add(await SqlServerCatalog.ReadTableAsync(sql, table, ct));

        NpgsqlConnection? pg = null;
        var pgMajor = 14;
        try
        {
            pg = new NpgsqlConnection(target.ToConnectionString());
            await pg.OpenAsync(ct);
            pgMajor = pg.PostgreSqlVersion.Major;
        }
        catch (Exception e) when (options.DryRun && !ct.IsCancellationRequested)
        {
            output.Report(Severity.Warning, $"Target is not reachable, the script assumes PostgreSQL 14: {e.Message}");
            pg = null;
        }

        await using (pg)
        {
            var plan = PlanBuilder.Build(definitions, options, pgMajor);
            foreach (var warning in plan.Warnings) output.Report(Severity.Warning, warning);
            output.Write("schema.sql", Script(plan));

            if (options.DryRun)
            {
                foreach (var t in plan.Tables)
                    output.Add(new TableResult(t.Source.Ref, t.Target, true, 0, TimeSpan.Zero, null));
                output.Report(Severity.Info, "Dry run finished, nothing was changed on the target.");
                return;
            }

            var existing = await PreflightAsync(pg!, plan, pgMajor, ct);
            var snapshot = await UseSnapshotAsync(sql, output, ct);
            await CreateSchemasAsync(pg!, plan, output, ct);
            var dropped = options.ExistingTables == ExistingTableMode.Fail
                ? []
                : await DropForeignKeysAsync(pg!, plan, existing, output, ct);
            // Recreate mode builds the keys again from the source definitions.
            var rebuilt = options.ExistingTables == ExistingTableMode.Recreate && options.ForeignKeys;

            var completed = false;
            try
            {
                await LoadAsync(plan, existing, sql, snapshot, output, ct);
                completed = true;
            }
            finally
            {
                // Removed foreign keys must come back after a failure or cancellation.
                var failed = output.Result.Tables.Where(t => !t.Success).Select(t => t.Target).ToHashSet();
                var restore = dropped.Where(d => !rebuilt || !completed || failed.Contains(d.Table)).Select(d => d.Restore).ToList();
                if (restore.Count > 0) await RunOptionalAsync(pg!, restore, output, false, CancellationToken.None);
            }

            await CreateForeignKeysAsync(pg!, plan, existing, output, ct);
        }
    }

    private async Task<HashSet<string>> PreflightAsync(NpgsqlConnection pg, MigrationPlan plan, int pgMajor, CancellationToken ct)
    {
        if (pgMajor < 14) throw new InvalidOperationException($"PostgreSQL 14 or newer is required, the target is {pgMajor}.");

        var encoding = (string)(await ScalarAsync(pg, "SELECT current_setting('server_encoding')", ct))!;
        if (encoding != "UTF8") throw new InvalidOperationException($"The target database encoding is {encoding}; UTF8 is required.");

        var existing = new HashSet<string>();
        foreach (var t in plan.Tables)
        {
            await using var cmd = new NpgsqlCommand("SELECT to_regclass($1) IS NOT NULL", pg);
            cmd.Parameters.AddWithValue(t.Target);
            if ((bool)(await cmd.ExecuteScalarAsync(ct))!) existing.Add(t.Target);
        }
        if (existing.Count > 0 && options.ExistingTables == ExistingTableMode.Fail)
            throw new InvalidOperationException(
                $"Target table(s) already exist: {string.Join(", ", existing)}. Choose Truncate or Recreate, or remove them. Nothing was changed.");
        return existing;
    }

    private async Task<bool> UseSnapshotAsync(SqlConnection sql, RunOutput output, CancellationToken ct)
    {
        if (options.Consistency == ConsistencyMode.ReadCommitted) return false;
        await using var cmd = new SqlCommand("SELECT snapshot_isolation_state FROM sys.databases WHERE database_id = DB_ID()", sql);
        if (Convert.ToInt32(await cmd.ExecuteScalarAsync(ct)) == 1) return true;

        const string advice = "Stop writes on the source during the migration, or ask the source DBA to run " +
                              "ALTER DATABASE ... SET ALLOW_SNAPSHOT_ISOLATION ON.";
        if (options.Consistency == ConsistencyMode.Snapshot)
            throw new InvalidOperationException("Snapshot isolation is disabled on the source database. " + advice);
        output.Report(Severity.Warning, "Snapshot isolation is disabled, tables are not read from one point in time. " + advice);
        return false;
    }

    private async Task CreateSchemasAsync(NpgsqlConnection pg, MigrationPlan plan, RunOutput output, CancellationToken ct)
    {
        foreach (var schema in plan.Tables.Select(t => t.Schema).Distinct())
        {
            await using var check = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM pg_namespace WHERE nspname = $1)", pg);
            check.Parameters.AddWithValue(schema);
            if ((bool)(await check.ExecuteScalarAsync(ct))!) continue;
            await ExecAsync(pg, $"CREATE SCHEMA {Naming.Quote(schema)}", ct);
            output.Rollback($"DROP SCHEMA IF EXISTS {Naming.Quote(schema)}");
        }
    }

    /// <summary>
    /// TRUNCATE and DROP fail while other tables reference the table. Foreign keys between selected
    /// tables are removed first; in Truncate mode their definitions are saved and restored.
    /// </summary>
    private async Task<List<(string Table, Statement Restore)>> DropForeignKeysAsync(NpgsqlConnection pg, MigrationPlan plan,
        HashSet<string> existing, RunOutput output, CancellationToken ct)
    {
        var selected = plan.Tables.Where(t => existing.Contains(t.Target)).Select(t => t.Target).ToArray();
        if (selected.Length == 0) return [];

        var keys = new List<(string Table, string Name, string Definition)>();
        await using (var cmd = new NpgsqlCommand("""
            SELECT '"' || replace(n.nspname, '"', '""') || '"."' || replace(c.relname, '"', '""') || '"',
                   quote_ident(con.conname), pg_get_constraintdef(con.oid)
            FROM pg_constraint con
            JOIN pg_class c ON c.oid = con.conrelid
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE con.contype = 'f' AND con.conparentid = 0
              AND con.conrelid = ANY ($1::text[]::regclass[]) AND con.confrelid = ANY ($1::text[]::regclass[])
            """, pg))
        {
            cmd.Parameters.AddWithValue(selected);
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) keys.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2)));
        }
        if (keys.Count == 0) return [];

        var restore = keys.Select(k => (k.Table, Restore: new Statement($"restore foreign key {k.Name} on {k.Table}",
            $"ALTER TABLE {k.Table} ADD CONSTRAINT {k.Name} {k.Definition}"))).ToList();
        output.Write("restore_foreign_keys.sql", string.Concat(restore.Select(s => s.Restore.Sql + ";\n")));

        await using var tx = await pg.BeginTransactionAsync(ct);
        await ExecAsync(pg, LockTimeout, ct);
        foreach (var k in keys) await ExecAsync(pg, $"ALTER TABLE {k.Table} DROP CONSTRAINT {k.Name}", ct);
        await tx.CommitAsync(ct);
        return restore;
    }

    private async Task LoadAsync(MigrationPlan plan, HashSet<string> existing, SqlConnection sql, bool snapshot,
        RunOutput output, CancellationToken ct)
    {
        if (snapshot)
        {
            if (options.Parallelism > 1)
                output.Report(Severity.Info, "A consistent snapshot needs one transaction, tables are loaded one at a time.");
            await using var tx = (SqlTransaction)await sql.BeginTransactionAsync(IsolationLevel.Snapshot, ct);
            foreach (var table in plan.Tables) await LoadTableAsync(table, existing, sql, tx, output, ct);
            await tx.CommitAsync(ct);
            return;
        }

        var queue = new ConcurrentQueue<TablePlan>(plan.Tables);
        var workers = Math.Clamp(options.Parallelism, 1, Math.Min(16, plan.Tables.Count));
        await Task.WhenAll(Enumerable.Range(0, workers).Select(_ => Task.Run(async () =>
        {
            await using var own = new SqlConnection(source.ToConnectionString());
            await own.OpenAsync(ct);
            while (queue.TryDequeue(out var table))
            {
                ct.ThrowIfCancellationRequested();
                await LoadTableAsync(table, existing, own, null, output, ct);
            }
        }, ct)));
    }

    /// <summary>Creates and loads one table in a single target transaction: all or nothing.</summary>
    private async Task LoadTableAsync(TablePlan table, HashSet<string> existing, SqlConnection sql, SqlTransaction? sqlTx,
        RunOutput output, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var watch = Stopwatch.StartNew();
        var origin = table.Source.Ref;
        output.Report(Severity.Info, $"{origin}: started", origin, "Copying", 0);
        try
        {
            await using var pg = new NpgsqlConnection(target.ToConnectionString());
            await pg.OpenAsync(ct);
            await using var tx = await pg.BeginTransactionAsync(ct);
            await ExecAsync(pg, LockTimeout, ct);

            var exists = existing.Contains(table.Target);
            var truncate = exists && options.ExistingTables == ExistingTableMode.Truncate;
            if (truncate) await ExecAsync(pg, $"TRUNCATE TABLE {table.Target}", ct);
            else
            {
                if (exists) await ExecAsync(pg, $"DROP TABLE {table.Target}", ct);
                await ExecAsync(pg, table.CreateTable, ct);
            }

            var rows = await CopyAsync(table, sql, sqlTx, pg, output, ct);
            var loaded = (long)(await ScalarAsync(pg, $"SELECT count(*) FROM {table.Target}", ct))!;
            if (loaded != rows)
                throw new InvalidOperationException($"Row count mismatch: {rows} read from the source, {loaded} in the target.");

            if (!truncate)
            {
                foreach (var key in table.Keys) await ExecAsync(pg, key, ct);
                await RunOptionalAsync(pg, table.Optional, output, true, ct);
            }
            await ResetIdentityAsync(table, pg, ct);
            await tx.CommitAsync(ct);

            if (!exists) output.Rollback($"DROP TABLE IF EXISTS {table.Target}");
            if (options.Analyze)
            {
                try { await ExecAsync(pg, $"ANALYZE {table.Target}", ct); }
                catch (PostgresException e) { output.Report(Severity.Warning, $"{origin}: ANALYZE failed: {e.MessageText}"); }
            }

            output.Add(new TableResult(origin, table.Target, true, rows, watch.Elapsed, null));
            output.Report(Severity.Info, $"{origin}: {rows} rows in {watch.Elapsed.TotalSeconds:F1}s", origin, "Done", rows);
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            var message = e is PostgresException p ? $"{p.SqlState}: {p.MessageText} {p.Where}".Trim() : e.Message;
            output.Add(new TableResult(origin, table.Target, false, 0, watch.Elapsed, message));
            output.Report(Severity.Error, $"{origin}: {message} (table transaction rolled back)", origin, "Failed");
        }
    }

    private async Task<long> CopyAsync(TablePlan table, SqlConnection sql, SqlTransaction? sqlTx, NpgsqlConnection pg,
        RunOutput output, CancellationToken ct)
    {
        // A truncated table keeps its own definition: generated columns cannot be written.
        var columns = table.Columns;
        if (options.ExistingTables == ExistingTableMode.Truncate)
        {
            await using var cmd = new NpgsqlCommand(
                "SELECT attname FROM pg_attribute WHERE attrelid = $1::text::regclass AND attgenerated <> ''", pg);
            cmd.Parameters.AddWithValue(table.Target);
            var generated = new HashSet<string>();
            await using (var r = await cmd.ExecuteReaderAsync(ct))
                while (await r.ReadAsync(ct)) generated.Add(r.GetString(0));
            columns = columns.Where(c => !generated.Contains(c.Name)).ToList();
        }

        static string Bracket(string name) => "[" + name.Replace("]", "]]") + "]";
        var select = "SELECT " + string.Join(", ", columns.Select(c => string.Format(c.Mapping.SelectExpression, Bracket(c.Source.Name)))) +
                     $" FROM {Bracket(table.Source.Ref.Schema)}.{Bracket(table.Source.Ref.Name)}";
        var copy = $"COPY {table.Target} ({string.Join(", ", columns.Select(c => Naming.Quote(c.Name)))}) FROM STDIN";

        await using var command = new SqlCommand(select, sql, sqlTx) { CommandTimeout = 0 };
        await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SequentialAccess, ct);

        var import = await pg.BeginTextImportAsync(copy, ct);
        long rows = 0;
        try
        {
            var writer = new CopyRowWriter(import, columns.Select(c => c.Mapping.Kind).ToArray(),
                columns.Select(c => $"{table.Source.Ref}.{c.Source.Name}").ToArray(), options.StripNulCharacters);
            var tick = Stopwatch.StartNew();
            while (await reader.ReadAsync(ct))
            {
                await writer.WriteRowAsync(reader, ct);
                rows++;
                if (tick.ElapsedMilliseconds > 500)
                {
                    output.Report(Severity.Info, "", table.Source.Ref, "Copying", rows);
                    tick.Restart();
                }
            }
            // Disposing completes the COPY and surfaces server side errors.
            await import.DisposeAsync();
        }
        catch
        {
            // A failed stream is cancelled, never completed. Cleanup errors must not hide the cause.
            command.Cancel();
            try
            {
                await import.CancelAsync();
                await import.DisposeAsync();
            }
            catch (Exception cleanup) when (cleanup is NpgsqlException or InvalidOperationException or IOException or OperationCanceledException) { }
            throw;
        }
        return rows;
    }

    private static async Task ResetIdentityAsync(TablePlan table, NpgsqlConnection pg, CancellationToken ct)
    {
        foreach (var column in table.Columns.Where(c => c.Source.Identity != null))
        {
            await using var find = new NpgsqlCommand("SELECT pg_get_serial_sequence($1, $2)", pg);
            find.Parameters.AddWithValue(table.Target);
            find.Parameters.AddWithValue(column.Name);
            if (await find.ExecuteScalarAsync(ct) is not string sequence) continue;

            // The next value must follow both the data and the last value SQL Server handed out.
            var identity = column.Source.Identity!;
            var ascending = identity.Increment > 0;
            var extreme = $"SELECT {(ascending ? "max" : "min")}({Naming.Quote(column.Name)}) FROM {table.Target}";
            var data = await ScalarAsync(pg, extreme, ct);
            decimal? last = identity.LastValue;
            if (data is not null and not DBNull)
            {
                var value = Convert.ToDecimal(data);
                last = last == null ? value : ascending ? Math.Max(last.Value, value) : Math.Min(last.Value, value);
            }

            // Never used and no rows: start again from the seed (matters when reloading a truncated table).
            await using var set = new NpgsqlCommand("SELECT setval($1::text::regclass, $2, $3)", pg);
            set.Parameters.AddWithValue(sequence);
            set.Parameters.AddWithValue((long)(last ?? identity.Seed));
            set.Parameters.AddWithValue(last != null);
            await set.ExecuteScalarAsync(ct);
        }
    }

    private async Task CreateForeignKeysAsync(NpgsqlConnection pg, MigrationPlan plan, HashSet<string> existing,
        RunOutput output, CancellationToken ct)
    {
        var loaded = output.Result.Tables.Where(t => t.Success).Select(t => t.Table).ToHashSet();
        foreach (var table in plan.Tables.Where(t => loaded.Contains(t.Source.Ref)))
        {
            // Truncated tables keep the definition they already had.
            if (options.ExistingTables == ExistingTableMode.Truncate && existing.Contains(table.Target)) continue;
            if (table.ForeignKeys.Count == 0) continue;
            output.Report(Severity.Info, $"{table.Source.Ref}: creating foreign keys");
            await RunOptionalAsync(pg, table.ForeignKeys, output, false, ct);
        }
    }

    /// <summary>Runs statements whose failure is only a warning, with savepoints inside a transaction.</summary>
    private static async Task RunOptionalAsync(NpgsqlConnection pg, List<Statement> statements, RunOutput output,
        bool inTransaction, CancellationToken ct)
    {
        foreach (var statement in statements)
        {
            try
            {
                if (inTransaction) await ExecAsync(pg, "SAVEPOINT optional_object", ct);
                await ExecAsync(pg, statement.Sql, ct);
                if (inTransaction) await ExecAsync(pg, "RELEASE SAVEPOINT optional_object", ct);
            }
            catch (PostgresException e)
            {
                if (inTransaction) await ExecAsync(pg, "ROLLBACK TO SAVEPOINT optional_object", ct);
                output.Report(Severity.Warning, $"{statement.Description}: not applied ({e.MessageText}). SQL: {statement.Sql}");
            }
        }
    }

    private static string Script(MigrationPlan plan)
    {
        var sb = new StringBuilder("-- Generated by SQL2PGmigrator. Data is loaded between CREATE TABLE and the keys.\n\n");
        foreach (var schema in plan.Tables.Select(t => t.Schema).Distinct())
            sb.Append($"CREATE SCHEMA IF NOT EXISTS {Naming.Quote(schema)};\n");
        foreach (var t in plan.Tables)
        {
            sb.Append($"\n-- {t.Source.Ref}\n{t.CreateTable};\n");
            foreach (var key in t.Keys) sb.Append(key).Append(";\n");
            foreach (var s in t.Optional) sb.Append(s.Sql).Append(";\n");
        }
        sb.Append("\n-- Foreign keys\n");
        foreach (var s in plan.Tables.SelectMany(t => t.ForeignKeys)) sb.Append(s.Sql).Append(";\n");
        return sb.ToString();
    }

    private static async Task ExecAsync(NpgsqlConnection pg, string sql, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, pg);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<object?> ScalarAsync(NpgsqlConnection pg, string sql, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, pg);
        return await cmd.ExecuteScalarAsync(ct);
    }
}
