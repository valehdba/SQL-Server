using System.Security.Cryptography;
using System.Text;

namespace Sql2Pg.Core;

public static class Naming
{
    /// <summary>PostgreSQL silently truncates identifiers longer than NAMEDATALEN - 1 bytes.</summary>
    public const int MaxBytes = 63;

    public static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";

    public static string Qualified(string schema, string name) => Quote(schema) + "." + Quote(name);

    public static string Literal(string value) => "'" + value.Replace("'", "''") + "'";

    public static string Normalize(string name, bool lowercase) =>
        Fit(lowercase ? name.ToLowerInvariant() : name);

    /// <summary>Shortens a name to 63 bytes, keeping it unique with a hash of the full name.</summary>
    public static string Fit(string name)
    {
        if (Encoding.UTF8.GetByteCount(name) <= MaxBytes) return name;
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(name)))[..8];
        var sb = new StringBuilder();
        var bytes = 0;
        foreach (var rune in name.EnumerateRunes())
        {
            if (bytes + rune.Utf8SequenceLength > MaxBytes - 9) break;
            bytes += rune.Utf8SequenceLength;
            sb.Append(rune.ToString());
        }
        return sb.Append('_').Append(hash).ToString();
    }

    /// <summary>Index names are per table in SQL Server but per schema in PostgreSQL.</summary>
    public static string Unique(ISet<string> used, string preferred, string table)
    {
        var candidate = Fit(preferred);
        if (used.Add(candidate)) return candidate;
        candidate = Fit($"{table}_{preferred}");
        for (var i = 2; !used.Add(candidate); i++) candidate = Fit($"{table}_{preferred}_{i}");
        return candidate;
    }
}
