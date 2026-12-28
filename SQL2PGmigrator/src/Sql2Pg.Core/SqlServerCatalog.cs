using Microsoft.Data.SqlClient;

namespace Sql2Pg.Core;

/// <summary>Read only access to SQL Server catalog views. Nothing is ever changed on the source.</summary>
public static class SqlServerCatalog
{
    public static async Task<(string Version, string Database, string Login)> TestConnectionAsync(
        SourceSettings source, CancellationToken ct = default)
    {
        await using var cn = new SqlConnection(source.ToConnectionString());
        await cn.OpenAsync(ct);
        return (await QueryAsync(cn,
            "SELECT CONVERT(nvarchar(128), SERVERPROPERTY('ProductVersion')), DB_NAME(), SUSER_SNAME()",
            null, r => (r.GetString(0), r.GetString(1), r.GetString(2)), ct))[0];
    }

    public static async Task<List<TableInfo>> ListTablesAsync(SourceSettings source, CancellationToken ct = default)
    {
        await using var cn = new SqlConnection(source.ToConnectionString());
        await cn.OpenAsync(ct);
        return await QueryAsync(cn, """
            SELECT s.name, t.name,
                   (SELECT SUM(p.rows) FROM sys.partitions p WHERE p.object_id = t.object_id AND p.index_id IN (0, 1))
            FROM sys.tables t
            JOIN sys.schemas s ON s.schema_id = t.schema_id
            WHERE t.is_ms_shipped = 0 AND t.is_external = 0
            ORDER BY s.name, t.name
            """, null, r => new TableInfo(new TableRef(r.GetString(0), r.GetString(1)), r.IsDBNull(2) ? 0 : r.GetInt64(2)), ct);
    }

    public static async Task<SourceTable> ReadTableAsync(SqlConnection cn, TableRef table, CancellationToken ct)
    {
        var id = (await QueryAsync(cn,
            "SELECT t.object_id FROM sys.tables t JOIN sys.schemas s ON s.schema_id = t.schema_id WHERE s.name = @s AND t.name = @t",
            c => { c.Parameters.AddWithValue("@s", table.Schema); c.Parameters.AddWithValue("@t", table.Name); },
            r => r.GetInt32(0), ct)).Cast<int?>().SingleOrDefault()
            ?? throw new InvalidOperationException($"Table {table} was not found on the source.");

        void Bind(SqlCommand c) => c.Parameters.AddWithValue("@id", id);

        // Alias types are resolved to their system type; CLR types keep their own name.
        var columns = await QueryAsync(cn, """
            SELECT c.name,
                   CASE WHEN ty.is_user_defined = 1 AND ty.is_assembly_type = 0 THEN bt.name ELSE ty.name END,
                   c.max_length, c.precision, c.scale, c.is_nullable,
                   CONVERT(decimal(38,0), ic.seed_value), CONVERT(decimal(38,0), ic.increment_value),
                   CONVERT(decimal(38,0), ic.last_value),
                   dc.definition, cc.definition, c.collation_name
            FROM sys.columns c
            JOIN sys.types ty ON ty.user_type_id = c.user_type_id
            LEFT JOIN sys.types bt ON bt.user_type_id = ty.system_type_id
            LEFT JOIN sys.identity_columns ic ON ic.object_id = c.object_id AND ic.column_id = c.column_id
            LEFT JOIN sys.default_constraints dc ON dc.object_id = c.default_object_id
            LEFT JOIN sys.computed_columns cc ON cc.object_id = c.object_id AND cc.column_id = c.column_id
            WHERE c.object_id = @id
            ORDER BY c.column_id
            """, Bind, r => new SourceColumn(
                r.GetString(0), r.GetString(1), r.GetInt16(2), r.GetByte(3), r.GetByte(4), r.GetBoolean(5),
                r.IsDBNull(6) ? null : new IdentitySpec(r.GetDecimal(6), r.GetDecimal(7), r.IsDBNull(8) ? null : r.GetDecimal(8)),
                Text(r, 9), Text(r, 10), Text(r, 11)), ct);

        var indexRows = await QueryAsync(cn, """
            SELECT i.index_id, i.name, i.is_primary_key, i.is_unique_constraint, i.is_unique, CONVERT(int, i.type),
                   i.filter_definition, i.is_disabled, c.name, ic.is_descending_key, ic.is_included_column
            FROM sys.indexes i
            JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
            JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
            WHERE i.object_id = @id AND i.type > 0 AND i.is_hypothetical = 0
              AND (ic.key_ordinal > 0 OR ic.is_included_column = 1)
            ORDER BY i.index_id, ic.is_included_column, ic.key_ordinal, ic.index_column_id
            """, Bind, r => (Id: r.GetInt32(0), Index: new SourceIndex(r.GetString(1), r.GetBoolean(2), r.GetBoolean(3),
                r.GetBoolean(4), r.GetInt32(5), Text(r, 6), r.GetBoolean(7), []),
                Column: new IndexColumn(r.GetString(8), r.GetBoolean(9), r.GetBoolean(10))), ct);
        var indexes = indexRows.GroupBy(x => x.Id).Select(g =>
        {
            var index = g.First().Index;
            index.Columns.AddRange(g.Select(x => x.Column));
            return index;
        }).ToList();

        var fkRows = await QueryAsync(cn, """
            SELECT f.object_id, f.name, rs.name, rt.name, pc.name, rc.name,
                   f.delete_referential_action_desc, f.update_referential_action_desc, f.is_disabled, f.is_not_trusted
            FROM sys.foreign_keys f
            JOIN sys.foreign_key_columns fc ON fc.constraint_object_id = f.object_id
            JOIN sys.tables rt ON rt.object_id = f.referenced_object_id
            JOIN sys.schemas rs ON rs.schema_id = rt.schema_id
            JOIN sys.columns pc ON pc.object_id = fc.parent_object_id AND pc.column_id = fc.parent_column_id
            JOIN sys.columns rc ON rc.object_id = fc.referenced_object_id AND rc.column_id = fc.referenced_column_id
            WHERE f.parent_object_id = @id
            ORDER BY f.object_id, fc.constraint_column_id
            """, Bind, r => (Id: r.GetInt32(0), Key: new SourceForeignKey(r.GetString(1),
                new TableRef(r.GetString(2), r.GetString(3)), [], [],
                r.GetString(6), r.GetString(7), r.GetBoolean(8), r.GetBoolean(9)),
                Column: r.GetString(4), Referenced: r.GetString(5)), ct);
        var foreignKeys = fkRows.GroupBy(x => x.Id).Select(g =>
        {
            var fk = g.First().Key;
            fk.Columns.AddRange(g.Select(x => x.Column));
            fk.ReferencedColumns.AddRange(g.Select(x => x.Referenced));
            return fk;
        }).ToList();

        var checks = await QueryAsync(cn,
            "SELECT name, definition, is_disabled, is_not_trusted FROM sys.check_constraints WHERE parent_object_id = @id ORDER BY name",
            Bind, r => new SourceCheck(r.GetString(0), r.GetString(1), r.GetBoolean(2), r.GetBoolean(3)), ct);

        var triggers = (await QueryAsync(cn, "SELECT COUNT(*) FROM sys.triggers WHERE parent_id = @id",
            Bind, r => r.GetInt32(0), ct))[0];

        return new SourceTable(table, columns, indexes, foreignKeys, checks, triggers);
    }

    private static string? Text(SqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);

    private static async Task<List<T>> QueryAsync<T>(SqlConnection cn, string sql, Action<SqlCommand>? bind,
        Func<SqlDataReader, T> map, CancellationToken ct)
    {
        await using var cmd = new SqlCommand(sql, cn) { CommandTimeout = 120 };
        bind?.Invoke(cmd);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var list = new List<T>();
        while (await reader.ReadAsync(ct)) list.Add(map(reader));
        return list;
    }
}
