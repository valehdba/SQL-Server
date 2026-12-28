using Microsoft.Data.SqlClient;
using Npgsql;

namespace Sql2Pg.Core;

/// <summary>SQL Server connection settings. The password is never persisted.</summary>
public sealed class SourceSettings
{
    public string Server { get; set; } = "localhost";
    /// <summary>TCP port. Null keeps the default (1433, or SQL Browser for a named instance).</summary>
    public int? Port { get; set; }
    public string Database { get; set; } = "";
    public bool IntegratedSecurity { get; set; }
    public string User { get; set; } = "";
    public string Password { get; set; } = "";
    public bool Encrypt { get; set; } = true;
    public bool TrustServerCertificate { get; set; }

    /// <summary>Server in SqlClient syntax: "host", "host,port" or "host\instance".</summary>
    public string DataSource
    {
        get
        {
            if (Port is null) return Server;
            if (Port is < 1 or > 65535) throw new ArgumentException($"Invalid SQL Server port {Port}.");
            if (Server.Contains(',')) throw new ArgumentException("Give the port either in Server or in Port, not both.");
            return $"{Server},{Port}";
        }
    }

    public string ToConnectionString()
    {
        var b = new SqlConnectionStringBuilder
        {
            DataSource = DataSource,
            InitialCatalog = Database,
            IntegratedSecurity = IntegratedSecurity,
            Encrypt = Encrypt,
            TrustServerCertificate = TrustServerCertificate,
            ApplicationName = "SQL2PGmigrator",
            ConnectTimeout = 15
        };
        if (!IntegratedSecurity)
        {
            b.UserID = User;
            b.Password = Password;
        }
        return b.ConnectionString;
    }
}

/// <summary>PostgreSQL connection settings. The password is never persisted.</summary>
public sealed class TargetSettings
{
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 5432;
    public string Database { get; set; } = "";
    public string User { get; set; } = "";
    public string Password { get; set; } = "";
    /// <summary>Disable, Prefer, Require, VerifyCA or VerifyFull.</summary>
    public string SslMode { get; set; } = "Prefer";

    public string ToConnectionString() => new NpgsqlConnectionStringBuilder
    {
        Host = Host,
        Port = Port,
        Database = Database,
        Username = User,
        Password = Password,
        SslMode = Enum.Parse<SslMode>(SslMode, ignoreCase: true),
        ApplicationName = "SQL2PGmigrator",
        Timeout = 15,
        CommandTimeout = 0,
        KeepAlive = 30
    }.ConnectionString;
}

public enum ExistingTableMode
{
    /// <summary>Abort before changing anything if a target table already exists.</summary>
    Fail,
    /// <summary>Keep the target table definition, TRUNCATE it and reload the data.</summary>
    Truncate,
    /// <summary>DROP (without CASCADE) and create the target table again.</summary>
    Recreate
}

public enum ConsistencyMode
{
    /// <summary>Snapshot when the database allows it, otherwise read committed with a warning.</summary>
    Auto,
    /// <summary>One snapshot transaction for all tables (forces a single worker).</summary>
    Snapshot,
    ReadCommitted
}

public sealed class MigrationOptions
{
    public ExistingTableMode ExistingTables { get; set; } = ExistingTableMode.Fail;
    public ConsistencyMode Consistency { get; set; } = ConsistencyMode.Auto;
    public bool LowercaseNames { get; set; } = true;
    /// <summary>Source schema to target schema. Unlisted schemas keep their (case folded) name.</summary>
    public Dictionary<string, string> SchemaMap { get; set; } = new(StringComparer.OrdinalIgnoreCase) { ["dbo"] = "public" };
    public bool Indexes { get; set; } = true;
    public bool ForeignKeys { get; set; } = true;
    public bool Defaults { get; set; } = true;
    public bool CheckConstraints { get; set; } = true;
    public bool Analyze { get; set; } = true;
    public int Parallelism { get; set; } = 1;
    /// <summary>PostgreSQL text cannot hold U+0000. When false such a value fails the table.</summary>
    public bool StripNulCharacters { get; set; }
    public bool DryRun { get; set; }
    public string OutputDirectory { get; set; } = "out";
}

public readonly record struct TableRef(string Schema, string Name)
{
    public override string ToString() => $"{Schema}.{Name}";

    public static TableRef Parse(string value)
    {
        var dot = value.IndexOf('.');
        return dot < 0 ? new TableRef("dbo", value) : new TableRef(value[..dot], value[(dot + 1)..]);
    }
}

public sealed record TableInfo(TableRef Table, long ApproximateRows);
