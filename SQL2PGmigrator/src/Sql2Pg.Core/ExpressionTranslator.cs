using System.Text;
using System.Text.RegularExpressions;

namespace Sql2Pg.Core;

/// <summary>
/// Conservative translation of DEFAULT, CHECK and filtered index expressions.
/// Anything that is not clearly portable returns null and is reported for manual review.
/// </summary>
public static partial class ExpressionTranslator
{
    [GeneratedRegex(@"\G(?:(?<ws>\s+)|(?<str>[Nn]?'(?:[^']|'')*')|(?<id>\[(?:[^\]]|\]\])+\])|(?<hex>0[xX][0-9a-fA-F]*)|(?<num>\d+(?:\.\d*)?(?:[eE][+-]?\d+)?|\.\d+)|(?<word>[A-Za-z_][A-Za-z0-9_]*)|(?<op><>|!=|<=|>=|[=<>+\-*/%(),.]))")]
    private static partial Regex Token();

    private static readonly HashSet<string> Keywords = new(StringComparer.OrdinalIgnoreCase)
        { "and", "or", "not", "is", "null", "in", "between" };

    private static readonly Dictionary<string, string> NoArgumentFunctions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["getdate"] = "LOCALTIMESTAMP",
        ["sysdatetime"] = "LOCALTIMESTAMP",
        ["sysdatetimeoffset"] = "CURRENT_TIMESTAMP",
        ["getutcdate"] = "(CURRENT_TIMESTAMP AT TIME ZONE 'UTC')",
        ["sysutcdatetime"] = "(CURRENT_TIMESTAMP AT TIME ZONE 'UTC')",
        ["newid"] = "gen_random_uuid()",
        ["newsequentialid"] = "gen_random_uuid()",
        ["suser_sname"] = "CURRENT_USER",
        ["suser_name"] = "CURRENT_USER",
        ["user_name"] = "CURRENT_USER"
    };

    private static readonly Dictionary<string, string> Functions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["abs"] = "abs", ["upper"] = "upper", ["lower"] = "lower", ["coalesce"] = "coalesce", ["isnull"] = "coalesce"
    };

    /// <param name="columns">Source column name (case insensitive) to target column name.</param>
    public static string? Translate(string expression, IReadOnlyDictionary<string, string> columns)
    {
        var tokens = new List<(string Kind, string Text)>();
        for (var pos = 0; pos < expression.Length;)
        {
            var m = Token().Match(expression, pos);
            if (!m.Success) return null;
            pos += m.Length;
            var kind = new[] { "str", "id", "hex", "num", "word", "op" }.FirstOrDefault(g => m.Groups[g].Success);
            if (kind != null) tokens.Add((kind, m.Value));
        }

        // "+" concatenates strings in SQL Server but not in PostgreSQL.
        if (tokens.Any(t => t.Kind == "str") && tokens.Any(t => t.Text == "+")) return null;

        var sb = new StringBuilder();
        for (var i = 0; i < tokens.Count; i++)
        {
            var (kind, text) = tokens[i];
            switch (kind)
            {
                case "str":
                    sb.Append(text.TrimStart('N', 'n'));
                    break;
                case "id":
                    var name = text[1..^1].Replace("]]", "]");
                    if (!columns.TryGetValue(name, out var target)) return null;
                    sb.Append(Naming.Quote(target));
                    break;
                case "hex":
                    return null;
                case "word":
                    var call = i + 1 < tokens.Count && tokens[i + 1].Text == "(";
                    if (Keywords.Contains(text)) sb.Append(' ').Append(text.ToUpperInvariant()).Append(' ');
                    else if (call && NoArgumentFunctions.TryGetValue(text, out var replacement)
                             && i + 2 < tokens.Count && tokens[i + 2].Text == ")")
                    {
                        sb.Append(replacement);
                        i += 2;
                    }
                    else if (call && Functions.TryGetValue(text, out var function)) sb.Append(function);
                    else return null;
                    break;
                case "op":
                    sb.Append(text == "!=" ? "<>" : text);
                    break;
                default:
                    sb.Append(text);
                    break;
            }
        }
        return sb.ToString().Trim();
    }

    /// <summary>Default expressions on bit columns are numbers, PostgreSQL needs boolean literals.</summary>
    public static string? TranslateDefault(string expression, string pgType, IReadOnlyDictionary<string, string> columns)
    {
        if (pgType == "boolean")
        {
            var bare = expression.Trim('(', ')', ' ', '\'');
            return bare switch { "0" => "FALSE", "1" => "TRUE", _ => null };
        }
        return Translate(expression, columns);
    }
}
