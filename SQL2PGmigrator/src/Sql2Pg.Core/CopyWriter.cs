using System.Globalization;
using System.Text;
using Microsoft.Data.SqlClient;

namespace Sql2Pg.Core;

/// <summary>Encodes rows in the PostgreSQL COPY text format, streaming large values in chunks.</summary>
internal sealed class CopyRowWriter(TextWriter output, ValueKind[] kinds, string[] names, bool stripNul)
{
    private const int ChunkSize = 16 * 1024;
    private readonly char[] _chars = new char[ChunkSize];
    private readonly byte[] _bytes = new byte[ChunkSize];
    private readonly StringBuilder _buffer = new(ChunkSize * 2);

    public async Task WriteRowAsync(SqlDataReader reader, CancellationToken ct)
    {
        // Columns must be read in ordinal order because the reader uses SequentialAccess.
        for (var i = 0; i < kinds.Length; i++)
        {
            if (i > 0) _buffer.Append('\t');
            if (await reader.IsDBNullAsync(i, ct)) _buffer.Append("\\N");
            else if (kinds[i] == ValueKind.Text) await WriteTextAsync(reader, i, ct);
            else if (kinds[i] == ValueKind.Binary) await WriteBinaryAsync(reader, i, ct);
            else _buffer.Append(Scalar(reader, i, kinds[i]));
            if (_buffer.Length >= ChunkSize) await FlushAsync(ct);
        }
        _buffer.Append('\n');
        await FlushAsync(ct);
    }

    private static string Scalar(SqlDataReader r, int i, ValueKind kind)
    {
        var inv = CultureInfo.InvariantCulture;
        return kind switch
        {
            ValueKind.Boolean => r.GetBoolean(i) ? "t" : "f",
            ValueKind.Integer => Convert.ToString(r.GetValue(i), inv)!,
            // SqlDecimal keeps all 38 digits, System.Decimal would overflow above 28.
            ValueKind.Decimal => r.GetSqlValue(i) switch
            {
                System.Data.SqlTypes.SqlMoney money => money.Value.ToString(inv),
                var other => other.ToString()!
            },
            ValueKind.Double => r.GetDouble(i).ToString("R", inv),
            ValueKind.Single => Convert.ToSingle(r.GetValue(i), inv).ToString("R", inv),
            ValueKind.Date => FormatDate(r.GetDateTime(i)),
            // Fractions are truncated to microseconds so that 9999-12-31 23:59:59.9999999 stays in range.
            ValueKind.Timestamp => FormatTimestamp(r.GetDateTime(i)),
            ValueKind.TimestampTz => FormatTimestampTz(r.GetDateTimeOffset(i)),
            ValueKind.Time => FormatTime(r.GetTimeSpan(i)),
            ValueKind.Uuid => r.GetGuid(i).ToString("D"),
            _ => throw new InvalidOperationException($"Unsupported kind {kind}")
        };
    }

    internal static string FormatDate(DateTime v) => v.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    internal static string FormatTimestamp(DateTime v) => v.ToString("yyyy-MM-dd HH:mm:ss.ffffff", CultureInfo.InvariantCulture);
    internal static string FormatTimestampTz(DateTimeOffset v) => v.ToString("yyyy-MM-dd HH:mm:ss.ffffffzzz", CultureInfo.InvariantCulture);
    internal static string FormatTime(TimeSpan v) => v.ToString(@"hh\:mm\:ss\.ffffff", CultureInfo.InvariantCulture);

    private async Task WriteTextAsync(SqlDataReader reader, int i, CancellationToken ct)
    {
        long offset = 0;
        var pendingSurrogate = false;
        int read;
        while ((read = (int)reader.GetChars(i, offset, _chars, 0, ChunkSize)) > 0)
        {
            offset += read;
            pendingSurrogate = Escape(_buffer, _chars.AsSpan(0, read), pendingSurrogate, names[i], stripNul);
            if (_buffer.Length >= ChunkSize) await FlushAsync(ct);
        }
        if (pendingSurrogate) throw InvalidSurrogate(names[i]);
    }

    /// <returns>True when the chunk ends with a high surrogate that still needs its pair.</returns>
    internal static bool Escape(StringBuilder target, ReadOnlySpan<char> value, bool pendingSurrogate, string column, bool stripNul)
    {
        foreach (var c in value)
        {
            if (pendingSurrogate != char.IsLowSurrogate(c)) throw InvalidSurrogate(column);
            pendingSurrogate = char.IsHighSurrogate(c);
            switch (c)
            {
                case '\\': target.Append("\\\\"); break;
                case '\t': target.Append("\\t"); break;
                case '\n': target.Append("\\n"); break;
                case '\r': target.Append("\\r"); break;
                case '\0':
                    if (!stripNul)
                        throw new InvalidDataException($"Column {column} contains a NUL character, which PostgreSQL text cannot store. Enable 'strip NUL characters' or clean the data.");
                    break;
                default: target.Append(c); break;
            }
        }
        return pendingSurrogate;
    }

    private static InvalidDataException InvalidSurrogate(string column) =>
        new($"Column {column} contains an unpaired UTF-16 surrogate that cannot be converted to UTF-8 without loss.");

    private async Task WriteBinaryAsync(SqlDataReader reader, int i, CancellationToken ct)
    {
        _buffer.Append("\\\\x");
        long offset = 0;
        int read;
        while ((read = (int)reader.GetBytes(i, offset, _bytes, 0, ChunkSize)) > 0)
        {
            offset += read;
            _buffer.Append(Convert.ToHexString(_bytes, 0, read));
            if (_buffer.Length >= ChunkSize) await FlushAsync(ct);
        }
    }

    private async Task FlushAsync(CancellationToken ct)
    {
        foreach (var chunk in _buffer.GetChunks()) await output.WriteAsync(chunk, ct);
        _buffer.Clear();
    }
}
