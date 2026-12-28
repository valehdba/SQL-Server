using System.Text;

namespace Sql2Pg.Core;

public enum Severity { Info, Warning, Error }

public sealed record MigrationEvent(Severity Severity, string Message, TableRef? Table = null, string? Status = null, long? Rows = null);

public sealed record TableResult(TableRef Table, string Target, bool Success, long Rows, TimeSpan Duration, string? Error);

public sealed class MigrationResult
{
    public required string Directory { get; init; }
    public List<TableResult> Tables { get; } = [];
    public List<string> Warnings { get; } = [];
    public bool Cancelled { get; set; }
    public TimeSpan Duration { get; set; }
    public bool Success => !Cancelled && Tables.All(t => t.Success);
}

/// <summary>Writes the log, SQL scripts and report of one run. Passwords are never written.</summary>
internal sealed class RunOutput : IDisposable
{
    private readonly StreamWriter _log;
    private readonly IProgress<MigrationEvent>? _progress;
    private readonly Lock _gate = new();
    private readonly List<string> _rollback = [];

    public MigrationResult Result { get; }

    public RunOutput(string baseDirectory, IProgress<MigrationEvent>? progress)
    {
        var directory = Path.GetFullPath(Path.Combine(baseDirectory, $"run_{DateTime.Now:yyyyMMdd_HHmmss_fff}"));
        System.IO.Directory.CreateDirectory(directory);
        Result = new MigrationResult { Directory = directory };
        _log = new StreamWriter(Path.Combine(directory, "migration.log"), append: true) { AutoFlush = true };
        _progress = progress;
    }

    public void Report(Severity severity, string message, TableRef? table = null, string? status = null, long? rows = null)
    {
        lock (_gate)
        {
            if (severity == Severity.Warning) Result.Warnings.Add(message);
            // Row progress is for the UI only and would flood the log.
            if (message.Length > 0) _log.WriteLine($"{DateTime.Now:u} [{severity}] {message}");
        }
        _progress?.Report(new MigrationEvent(severity, message, table, status, rows));
    }

    public void Add(TableResult result)
    {
        lock (_gate) Result.Tables.Add(result);
    }

    public void Write(string file, string content) => File.WriteAllText(Path.Combine(Result.Directory, file), content);

    /// <summary>Statements are written newest first so that dependencies are undone in order.</summary>
    public void Rollback(string statement)
    {
        lock (_gate)
        {
            _rollback.Insert(0, statement + ";");
            Write("rollback.sql", "-- Removes only the objects created by this run. Review before executing.\n" +
                                  string.Join('\n', _rollback) + "\n");
        }
    }

    public void WriteReport(string header)
    {
        var sb = new StringBuilder($"# Migration report\n\n{header}\n\n| Source | Target | Status | Rows | Seconds |\n|---|---|---|---:|---:|\n");
        foreach (var t in Result.Tables.OrderBy(t => t.Table.ToString(), StringComparer.Ordinal))
            sb.Append($"| {t.Table} | {t.Target} | {(t.Success ? "OK" : "FAILED")} | {t.Rows} | {t.Duration.TotalSeconds:F1} |\n");
        var failed = Result.Tables.Where(t => !t.Success).ToList();
        if (failed.Count > 0)
            sb.Append("\n## Errors\n\n").AppendJoin('\n', failed.Select(t => $"- {t.Table}: {t.Error}")).Append('\n');
        if (Result.Warnings.Count > 0)
            sb.Append("\n## Warnings and manual actions\n\n").AppendJoin('\n', Result.Warnings.Select(w => $"- {w}")).Append('\n');
        if (Result.Cancelled) sb.Append("\nThe run was cancelled.\n");
        Write("report.md", sb.ToString());
    }

    public void Dispose() => _log.Dispose();
}
