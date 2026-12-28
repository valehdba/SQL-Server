namespace Sql2Pg.Core;

/// <summary>How a source value is read and written into the COPY stream.</summary>
public enum ValueKind
{
    Boolean, Integer, Decimal, Double, Single, Date, Timestamp, TimestampTz, Time, Uuid, Binary, Text
}

/// <param name="PgType">PostgreSQL column type.</param>
/// <param name="SelectExpression">SQL Server select expression; {0} is the quoted column.</param>
/// <param name="Warning">Possible information loss that the operator should review.</param>
public sealed record TypeMapping(string PgType, ValueKind Kind, string SelectExpression = "{0}", string? Warning = null);

public static class TypeMapper
{
    public static TypeMapping Map(SourceColumn c)
    {
        var type = c.TypeName.ToLowerInvariant();
        var fraction = Math.Min((int)c.Scale, 6);
        var rounding = c.Scale > 6 ? "100 ns precision is truncated to microseconds" : null;

        // Identity is only valid on integer types in PostgreSQL.
        if (c.Identity != null && type is "decimal" or "numeric")
        {
            return c.Precision <= 18
                ? new("bigint", ValueKind.Decimal, Warning: $"{type}({c.Precision},0) identity is mapped to bigint")
                : new($"numeric({c.Precision},{c.Scale})", ValueKind.Decimal,
                    Warning: "identity with precision above 18 cannot be an identity column in PostgreSQL");
        }

        return type switch
        {
            "bit" => new("boolean", ValueKind.Boolean),
            "tinyint" or "smallint" => new("smallint", ValueKind.Integer),
            "int" => new("integer", ValueKind.Integer),
            "bigint" => new("bigint", ValueKind.Integer),
            "decimal" or "numeric" => new($"numeric({c.Precision},{c.Scale})", ValueKind.Decimal),
            "money" => new("numeric(19,4)", ValueKind.Decimal),
            "smallmoney" => new("numeric(10,4)", ValueKind.Decimal),
            "float" => c.Precision <= 24 ? new("real", ValueKind.Single) : new("double precision", ValueKind.Double),
            "real" => new("real", ValueKind.Single),
            "date" => new("date", ValueKind.Date),
            "smalldatetime" => new("timestamp(0)", ValueKind.Timestamp),
            "datetime" => new("timestamp(3)", ValueKind.Timestamp),
            "datetime2" => new($"timestamp({fraction})", ValueKind.Timestamp, Warning: rounding),
            "datetimeoffset" => new($"timestamptz({fraction})", ValueKind.TimestampTz,
                Warning: "the original UTC offset is not preserved (the instant is)" + (rounding == null ? "" : "; " + rounding)),
            "time" => new($"time({fraction})", ValueKind.Time, Warning: rounding),
            "char" => new($"char({c.MaxLength})", ValueKind.Text),
            "nchar" => new($"char({c.MaxLength / 2})", ValueKind.Text),
            "varchar" => new(c.MaxLength < 0 ? "text" : $"varchar({c.MaxLength})", ValueKind.Text),
            "nvarchar" => new(c.MaxLength < 0 ? "text" : $"varchar({c.MaxLength / 2})", ValueKind.Text),
            "sysname" => new("varchar(128)", ValueKind.Text),
            "text" or "ntext" => new("text", ValueKind.Text),
            "binary" or "varbinary" or "image" => new("bytea", ValueKind.Binary),
            "timestamp" or "rowversion" => new("bytea", ValueKind.Binary,
                Warning: "rowversion values are copied but PostgreSQL will not update them automatically"),
            "uniqueidentifier" => new("uuid", ValueKind.Uuid),
            "xml" => new("xml", ValueKind.Text),
            "json" => new("jsonb", ValueKind.Text, "CONVERT(nvarchar(max), {0})"),
            "sql_variant" => new("text", ValueKind.Text, "CONVERT(nvarchar(4000), {0})",
                "sql_variant is converted to text; the base type is lost"),
            "hierarchyid" => new("text", ValueKind.Text, "{0}.ToString()", "hierarchyid is stored as its text path"),
            "geography" or "geometry" => new("text", ValueKind.Text,
                "CASE WHEN {0} IS NULL THEN NULL ELSE CONCAT('SRID=', {0}.STSrid, ';', {0}.AsTextZM()) END",
                "spatial data is stored as EWKT text; convert it with PostGIS if required"),
            "vector" => new("text", ValueKind.Text, "CONVERT(nvarchar(max), {0})",
                "vector is stored as text; convert it with pgvector if required"),
            _ => new("bytea", ValueKind.Binary, "CONVERT(varbinary(max), {0})",
                $"unknown type '{type}' is copied as raw bytes")
        };
    }
}
