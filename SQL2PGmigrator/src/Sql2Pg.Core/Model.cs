namespace Sql2Pg.Core;

public sealed record IdentitySpec(decimal Seed, decimal Increment, decimal? LastValue);

public sealed record SourceColumn(
    string Name,
    string TypeName,
    short MaxLength,
    byte Precision,
    byte Scale,
    bool Nullable,
    IdentitySpec? Identity,
    string? Default,
    string? ComputedDefinition,
    string? Collation);

public sealed record IndexColumn(string Name, bool Descending, bool Included);

public sealed record SourceIndex(
    string Name,
    bool IsPrimaryKey,
    bool IsUniqueConstraint,
    bool IsUnique,
    int Type,
    string? Filter,
    bool Disabled,
    List<IndexColumn> Columns);

public sealed record SourceForeignKey(
    string Name,
    TableRef Referenced,
    List<string> Columns,
    List<string> ReferencedColumns,
    string OnDelete,
    string OnUpdate,
    bool Disabled,
    bool NotTrusted);

public sealed record SourceCheck(string Name, string Definition, bool Disabled, bool NotTrusted);

public sealed record SourceTable(
    TableRef Ref,
    List<SourceColumn> Columns,
    List<SourceIndex> Indexes,
    List<SourceForeignKey> ForeignKeys,
    List<SourceCheck> Checks,
    int TriggerCount);
