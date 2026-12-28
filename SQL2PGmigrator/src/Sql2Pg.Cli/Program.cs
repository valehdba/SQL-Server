using System.Text.Json;
using System.Text.Json.Serialization;
using Sql2Pg.Core;

// Exit codes: 0 success, 1 some tables failed, 2 fatal error or wrong usage, 130 cancelled.
if (args.Length == 0 || args[0] is "-h" or "--help")
{
    Console.WriteLine("""
        Usage: sql2pg <job.json> [--dry-run] [--confirm-recreate]

        Passwords are read from SQL2PG_SOURCE_PASSWORD and SQL2PG_TARGET_PASSWORD.
        ExistingTables=Recreate drops target tables and requires --confirm-recreate.
        """);
    return 2;
}

using var cancel = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };

try
{
    var json = new JsonSerializerOptions
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter() }
    };
    var job = JsonSerializer.Deserialize<Job>(File.ReadAllText(args[0]), json)!;
    var unknown = args.Skip(1).Except(["--dry-run", "--confirm-recreate"]).ToList();
    if (unknown.Count > 0) throw new ArgumentException($"Unknown argument(s): {string.Join(' ', unknown)}");

    job.Source.Password = Environment.GetEnvironmentVariable("SQL2PG_SOURCE_PASSWORD") ?? "";
    job.Target.Password = Environment.GetEnvironmentVariable("SQL2PG_TARGET_PASSWORD") ?? "";
    job.Options.DryRun |= args.Contains("--dry-run");
    if (job.Options is { ExistingTables: ExistingTableMode.Recreate, DryRun: false } && !args.Contains("--confirm-recreate"))
        throw new ArgumentException("Recreate drops target tables; pass --confirm-recreate to allow it.");

    var tables = job.Tables.Contains("*")
        ? (await SqlServerCatalog.ListTablesAsync(job.Source, cancel.Token)).Select(t => t.Table).ToList()
        : job.Tables.Select(TableRef.Parse).ToList();

    var result = await new Migrator(job.Source, job.Target, job.Options, new ConsoleProgress())
        .RunAsync(tables, cancel.Token);
    Console.WriteLine($"Output: {result.Directory}");
    return result.Cancelled ? 130 : result.Success ? 0 : 1;
}
catch (Exception e)
{
    Console.Error.WriteLine($"ERROR: {e.Message}");
    return 2;
}

internal sealed class Job
{
    public SourceSettings Source { get; set; } = new();
    public TargetSettings Target { get; set; } = new();
    public MigrationOptions Options { get; set; } = new();
    public List<string> Tables { get; set; } = [];
}

internal sealed class ConsoleProgress : IProgress<MigrationEvent>
{
    public void Report(MigrationEvent e)
    {
        if (e.Message.Length > 0) Console.WriteLine($"[{e.Severity}] {e.Message}");
    }
}
