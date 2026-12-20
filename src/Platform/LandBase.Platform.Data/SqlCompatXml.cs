using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml;
using Dapper;
using LandBase.Platform.Abstractions;
using Microsoft.Data.SqlClient;

namespace LandBase.Platform.Data;

/// <summary>
/// Row sets sent from C# as a JSON array (ADR-106; ported from ConBase SqlCompat). On SQL Server 2016+ the JSON string is sent unchanged and read
/// with <c>OPENJSON(@p) WITH (...)</c>. On SQL Server 2014 the array is converted to XML in C# and sent as an <c>xml</c> parameter, which SQL Server
/// parses once (natively, unlike the T-SQL dbo.LandBaseOpenJson) and the statement reads with <c>@p.nodes()</c> – for bulk payloads.
/// </summary>
public static class SqlCompatXml
{
    /// <summary>Index attribute of each item: not a property name of the application's payloads, so it cannot collide with them.</summary>
    internal const string KeyAttribute = "_k";

    /// <summary>A JSON array as a parameter: the string on SQL 2016+, an xml parameter on SQL 2014.</summary>
    public static ListParameter Json(string? json) => new(json is null || !SqlCompat.Legacy ? json : JsonToXml(json));

    /// <summary>Serializes <paramref name="value"/> as <c>JsonSerializer.Serialize(value)</c>, then <see cref="Json(string)"/>.</summary>
    public static ListParameter ToJson<T>(T value) => Json(JsonSerializer.Serialize(value));

    /// <summary><c>OPENJSON(@p) WITH (...)</c> over an array of objects: columns "name type" or "name type '$.prop'" (one level only).</summary>
    public static string OpenJson(string param, string with)
    {
        if (!SqlCompat.Legacy) return $"OPENJSON({param}) WITH ({with})";
        var cols = SplitColumns(with).Select(c =>
        {
            var (name, type, path) = ParseColumn(c);
            var xpath = path switch
            {
                null => "@" + name.Trim('[', ']'),
                "$" => "(./text())[1]",
                _ when path.StartsWith("$.", StringComparison.Ordinal) && path.IndexOfAny(['.', '['], 2) < 0 => "@" + path[2..],
                _ => throw new NotSupportedException($"SQL Server 2014: unsupported OPENJSON path '{path}'."),
            };
            return $"x.n.value('{xpath}', '{type}') AS {name}";
        });
        return $"(SELECT {string.Join(", ", cols)} FROM {param}.nodes('/a/*') x(n))";
    }

    /// <summary>
    /// A list sent to SQL Server: <c>nvarchar(max)</c> JSON on SQL 2016+, <c>xml</c> on SQL 2014 – typed, so SQL Server parses it once.
    /// </summary>
    public sealed class ListParameter(string? value) : SqlMapper.ICustomQueryParameter
    {
        public string? Value { get; } = value;

        public void AddParameter(System.Data.IDbCommand command, string name)
        {
            var p = SqlCompat.Legacy ? new SqlParameter(name, System.Data.SqlDbType.Xml) : new SqlParameter(name, System.Data.SqlDbType.NVarChar, -1);
            p.Value = (object?)Value ?? DBNull.Value;
            command.Parameters.Add(p);
        }

        public override string? ToString() => Value;
    }

    /// <summary>
    /// JSON array → <c>&lt;a&gt;</c> with one <c>&lt;i _k="index"&gt;text&lt;/i&gt;</c> per scalar and one <c>&lt;o _k="index" prop="…"/&gt;</c> per object
    /// (nested objects / arrays keep their JSON text). null values become missing text / attributes, i.e. NULL in SQL, as with OPENJSON.
    /// Characters XML 1.0 cannot carry (most control characters) are dropped (docs/operations/SQL2014.md).
    /// </summary>
    public static string JsonToXml(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) throw new NotSupportedException("SQL Server 2014: only JSON arrays can be sent as a list.");
        var sb = new StringBuilder();
        using (var w = XmlWriter.Create(sb, new XmlWriterSettings { OmitXmlDeclaration = true, ConformanceLevel = ConformanceLevel.Fragment }))
        {
            w.WriteStartElement("a");
            var k = 0;
            foreach (var e in doc.RootElement.EnumerateArray())
            {
                if (e.ValueKind == JsonValueKind.Object)
                {
                    w.WriteStartElement("o");
                    w.WriteAttributeString(KeyAttribute, k.ToString(CultureInfo.InvariantCulture));
                    foreach (var p in e.EnumerateObject())
                        if (Scalar(p.Value) is { } v) w.WriteAttributeString(p.Name, v);
                    w.WriteEndElement();
                }
                else
                {
                    w.WriteStartElement("i");
                    w.WriteAttributeString(KeyAttribute, k.ToString(CultureInfo.InvariantCulture));
                    if (Scalar(e) is { } v) w.WriteString(v);
                    w.WriteEndElement();
                }
                k++;
            }
            w.WriteEndElement();
        }
        return sb.ToString();
    }

    private static string? Scalar(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.String => XmlSafe(e.GetString()!),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Number => Number(e.GetRawText()),
        _ => XmlSafe(e.GetRawText()),
    };

    /// <summary>xs:decimal has no exponent: 1E-05 becomes 0.00001.</summary>
    private static string Number(string raw) =>
        raw.IndexOfAny(['e', 'E']) < 0 ? raw : decimal.Parse(raw, NumberStyles.Float, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);

    private static string XmlSafe(string s)
    {
        foreach (var ch in s)
            if (!XmlConvert.IsXmlChar(ch) && !char.IsSurrogate(ch)) return new string(s.Where(c => XmlConvert.IsXmlChar(c) || char.IsSurrogate(c)).ToArray());
        return s;
    }

    private static IEnumerable<string> SplitColumns(string with)
    {
        var depth = 0; var quote = false; var start = 0;
        for (var i = 0; i < with.Length; i++)
        {
            var ch = with[i];
            if (ch == '\'') quote = !quote;
            else if (quote) continue;
            else if (ch == '(') depth++;
            else if (ch == ')') depth--;
            else if (ch == ',' && depth == 0) { yield return with[start..i]; start = i + 1; }
        }
        if (start < with.Length && !string.IsNullOrWhiteSpace(with[start..])) yield return with[start..];
    }

    private static (string Name, string Type, string? Path) ParseColumn(string column)
    {
        var c = column.Trim();
        string? path = null;
        if (c.EndsWith('\''))
        {
            var q = c.LastIndexOf('\'', c.Length - 2);
            path = c[(q + 1)..^1];
            c = c[..q].TrimEnd();
        }
        var sp = c.IndexOfAny([' ', '\t', '\r', '\n']);
        if (sp < 0) throw new NotSupportedException($"SQL Server 2014: cannot read OPENJSON column '{column}'.");
        var type = c[(sp + 1)..].Trim();
        if (type.Contains(" AS JSON", StringComparison.OrdinalIgnoreCase)) throw new NotSupportedException("SQL Server 2014: OPENJSON AS JSON columns are not supported.");
        var collate = type.IndexOf(" COLLATE ", StringComparison.OrdinalIgnoreCase);
        if (collate >= 0) type = type[..collate].Trim();
        return (c[..sp], type, path);
    }
}
