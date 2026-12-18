using System.Text;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using LandBase.Platform.Abstractions;

namespace LandBase.Platform.Documents;

/// <summary>
/// Merge engine over .docx (ADR-085). Syntax: <c>{{code}}</c> for a field, <c>{{#name}} … {{/name}}</c> for a repeating block (no nesting).
/// Word splits typed text into several runs (spell-check, formatting, revisions), so each paragraph is first normalised: a token spread over
/// several <c>w:t</c> elements is moved whole into the first one (keeping that run's formatting) and removed from the others.
/// A block repeats either the table row(s) from the row holding <c>{{#name}}</c> to the row holding <c>{{/name}}</c> (same table), or the
/// sibling paragraphs / tables between two marker paragraphs; marker-only paragraphs are dropped. Fields in headers and footers are merged,
/// blocks there are refused. Values are inserted as plain text (a line break becomes <c>w:br</c>), never as markup.
/// </summary>
public sealed partial class DocxTemplateEngine : IDocxTemplateEngine
{
    [GeneratedRegex(@"\{\{\s*([#/]?)\s*([A-Za-z][A-Za-z0-9_.]*)\s*\}\}")]
    private static partial Regex TokenRegex();

    public DocxTemplateInspection Inspect(byte[] docx)
    {
        var errors = new List<string>();
        var fields = new SortedSet<string>(StringComparer.Ordinal);
        var blocks = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        try
        {
            using var ms = Copy(docx);
            using var doc = WordprocessingDocument.Open(ms, true);
            if (doc.DocumentType != WordprocessingDocumentType.Document || doc.MainDocumentPart?.VbaProjectPart is not null)
                return new DocxTemplateInspection([], new Dictionary<string, IReadOnlyList<string>>(), ["Tệp chứa macro hoặc không phải tài liệu Word (.docx) thông thường."]);
            var main = doc.MainDocumentPart ?? throw new InvalidDataException("no main part");
            var body = main.Document?.Body ?? throw new InvalidDataException("no body");
            foreach (var root in Roots(main))
            {
                var isBody = ReferenceEquals(root, body);
                string? open = null;
                Text? openText = null;
                foreach (var p in root.Descendants<Paragraph>())
                {
                    NormalizeParagraph(p);
                    var text = string.Concat(p.Descendants<Text>().Select(t => t.Text));
                    var tokens = TokenRegex().Matches(text);
                    if (Unclosed(text, tokens) is { } bad) errors.Add($"Trường trộn chưa đóng hoặc sai cú pháp: \"{bad}\".");
                    foreach (Match m in tokens)
                    {
                        var (kind, name) = (m.Groups[1].Value, m.Groups[2].Value);
                        if (kind == "#")
                        {
                            if (!isBody) errors.Add($"Khối lặp {{{{#{name}}}}} chỉ dùng trong thân văn bản (không dùng ở đầu / chân trang).");
                            else if (open is not null) errors.Add($"Không lồng khối lặp: {{{{#{name}}}}} nằm trong khối {{{{#{open}}}}}.");
                            else { open = name; openText = p.Descendants<Text>().First(t => t.Text.Contains(m.Value, StringComparison.Ordinal)); blocks.TryAdd(name, new SortedSet<string>(StringComparer.Ordinal)); }
                        }
                        else if (kind == "/")
                        {
                            if (open != name) errors.Add($"Thẻ đóng {{{{/{name}}}}} không khớp với khối đang mở{(open is null ? "" : $" {{{{#{open}}}}}")}.");
                            else
                            {
                                var closeText = p.Descendants<Text>().First(t => t.Text.Contains(m.Value, StringComparison.Ordinal));
                                if (BlockRange(openText!, closeText) is null)
                                    errors.Add($"Khối lặp {{{{#{name}}}}} phải mở và đóng trong cùng một dòng bảng, các dòng của cùng một bảng hoặc các đoạn cùng cấp.");
                                open = null;
                                openText = null;
                            }
                        }
                        else if (open is not null) blocks[open].Add(name);
                        else fields.Add(name);
                    }
                }
                if (open is not null) errors.Add($"Khối lặp {{{{#{open}}}}} chưa có thẻ đóng {{{{/{open}}}}}.");
            }
        }
        catch (Exception e) when (e is OpenXmlPackageException or InvalidDataException or IOException or InvalidOperationException
                                       or System.Xml.XmlException or NotSupportedException or ArgumentException or FormatException)
        {
            errors.Add("Không đọc được tệp Word (.docx).");
        }
        return new DocxTemplateInspection(fields.ToList(),
            blocks.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<string>)kv.Value.ToList(), StringComparer.Ordinal), errors.Distinct().ToList());
    }

    public byte[] Merge(byte[] docx, DocxMergeData data)
    {
        using var ms = Copy(docx);
        using (var doc = WordprocessingDocument.Open(ms, true))
        {
            var main = doc.MainDocumentPart ?? throw new InvalidDataException("no main part");
            var body = main.Document?.Body ?? throw new InvalidDataException("no body");
            foreach (var root in Roots(main))
                foreach (var p in root.Descendants<Paragraph>().ToList()) NormalizeParagraph(p);
            ExpandBlocks(body, data);
            foreach (var root in Roots(main)) ReplaceFields(root, data.Values, null);
            main.Document.Save();
            foreach (var h in main.HeaderParts) h.Header?.Save();
            foreach (var f in main.FooterParts) f.Footer?.Save();
        }
        return ms.ToArray();
    }

    // ------------------------------------------------------------------------------------------------ run normalisation

    /// <summary>Moves every token that spans several <c>w:t</c> elements of the paragraph into the first of them.</summary>
    internal static void NormalizeParagraph(Paragraph p)
    {
        var texts = p.Descendants<Text>().ToList();
        if (texts.Count < 2) return;
        var segments = texts.Select(t => t.Text).ToArray();
        var starts = new int[segments.Length];
        for (int i = 0, pos = 0; i < segments.Length; pos += segments[i].Length, i++) starts[i] = pos;
        var full = string.Concat(segments);
        var matches = TokenRegex().Matches(full);
        if (matches.Count == 0) return;
        var changed = false;
        for (var k = matches.Count - 1; k >= 0; k--)
        {
            var m = matches[k];
            var s = Segment(starts, m.Index);
            var e = Segment(starts, m.Index + m.Length - 1);
            if (s == e) continue;
            var localStart = m.Index - starts[s];
            var localEnd = m.Index + m.Length - starts[e];
            segments[e] = segments[e][localEnd..];
            for (var i = s + 1; i < e; i++) segments[i] = "";
            segments[s] = segments[s][..localStart] + m.Value;
            changed = true;
        }
        if (!changed) return;
        for (var i = 0; i < texts.Count; i++)
        {
            if (texts[i].Text == segments[i]) continue;
            texts[i].Text = segments[i];
            texts[i].Space = SpaceProcessingModeValues.Preserve;
        }
    }

    private static int Segment(int[] starts, int index)
    {
        var i = Array.BinarySearch(starts, index);
        if (i >= 0)
        {
            // several empty segments may start at the same offset: take the last one that does not end before the index
            while (i + 1 < starts.Length && starts[i + 1] == index) i++;
            return i;
        }
        return ~i - 1;
    }

    private static string? Unclosed(string text, MatchCollection tokens)
    {
        var rest = tokens.Count == 0 ? text : TokenRegex().Replace(text, "");
        var at = rest.IndexOf("{{", StringComparison.Ordinal);
        if (at < 0) at = rest.IndexOf("}}", StringComparison.Ordinal);
        if (at < 0) return null;
        var end = Math.Min(rest.Length, at + 40);
        return rest[at..end];
    }

    // ------------------------------------------------------------------------------------------------ blocks

    private static void ExpandBlocks(Body body, DocxMergeData data)
    {
        for (var guard = 0; guard < 1000; guard++)
        {
            Text? openText = null;
            Match? openMatch = null;
            foreach (var t in body.Descendants<Text>())
            {
                var m = TokenRegex().Matches(t.Text).FirstOrDefault(x => x.Groups[1].Value == "#");
                if (m is not null) { openText = t; openMatch = m; break; }
            }
            if (openText is null || openMatch is null) return;
            var name = openMatch.Groups[2].Value;
            var closeText = body.Descendants<Text>().SkipWhile(t => !ReferenceEquals(t, openText))
                .FirstOrDefault(t => TokenRegex().Matches(t.Text).Any(x => x.Groups[1].Value == "/" && x.Groups[2].Value == name));
            var range = closeText is null ? null : BlockRange(openText, closeText);
            if (range is null)
            {
                // malformed (refused at upload): drop the marker so the loop ends
                openText.Text = openText.Text.Replace(openMatch.Value, "", StringComparison.Ordinal);
                continue;
            }
            var rows = data.Blocks.GetValueOrDefault(name) ?? [];
            var anchor = range[0];
            foreach (var row in rows)
            {
                foreach (var element in range)
                {
                    var clone = (OpenXmlElement)element.CloneNode(true);
                    if (!RemoveMarkers(clone, name)) continue;
                    ReplaceFields(clone, data.Values, row);
                    anchor.InsertBeforeSelf(clone);
                }
            }
            foreach (var element in range) element.Remove();
        }
    }

    /// <summary>The sibling elements repeated by a block, or null when the markers do not delimit such a range.</summary>
    private static List<OpenXmlElement>? BlockRange(Text open, Text close)
    {
        var openRow = open.Ancestors<TableRow>().FirstOrDefault();
        var closeRow = close.Ancestors<TableRow>().FirstOrDefault();
        OpenXmlElement? first, last;
        if (openRow is not null && closeRow is not null && ReferenceEquals(openRow.Parent, closeRow.Parent))
        {
            (first, last) = (openRow, closeRow);
        }
        else
        {
            first = open.Ancestors<Paragraph>().FirstOrDefault();
            last = close.Ancestors<Paragraph>().FirstOrDefault();
            if (first is null || last is null || !ReferenceEquals(first.Parent, last.Parent)) return null;
        }
        var range = new List<OpenXmlElement>();
        for (var e = first; e is not null; e = e.NextSibling())
        {
            range.Add(e);
            if (ReferenceEquals(e, last)) return range;
        }
        return null;
    }

    /// <summary>Removes the block markers; returns false when <paramref name="element"/> itself was a marker-only paragraph to drop.</summary>
    private static bool RemoveMarkers(OpenXmlElement element, string name)
    {
        var markers = new[] { $"#{name}", $"/{name}" };
        foreach (var p in element is Paragraph self ? [self] : element.Descendants<Paragraph>().ToList())
        {
            var hadMarker = false;
            foreach (var t in p.Descendants<Text>())
            {
                var replaced = TokenRegex().Replace(t.Text, m => markers.Contains(m.Groups[1].Value + m.Groups[2].Value) ? "" : m.Value);
                if (replaced != t.Text) { t.Text = replaced; t.Space = SpaceProcessingModeValues.Preserve; hadMarker = true; }
            }
            // a paragraph that only held a marker (block over paragraphs) disappears; a table cell keeps at least one paragraph
            if (hadMarker && string.IsNullOrWhiteSpace(string.Concat(p.Descendants<Text>().Select(t => t.Text))) && p.Parent is not TableCell)
            {
                if (ReferenceEquals(p, element)) return false;
                p.Remove();
            }
        }
        return true;
    }

    // ------------------------------------------------------------------------------------------------ fields

    private static void ReplaceFields(OpenXmlElement root, IReadOnlyDictionary<string, string> values, IReadOnlyDictionary<string, string>? row)
    {
        foreach (var t in root.Descendants<Text>().ToList())
        {
            if (!t.Text.Contains("{{", StringComparison.Ordinal)) continue;
            var merged = TokenRegex().Replace(t.Text, m =>
            {
                if (m.Groups[1].Value.Length > 0) return "";
                var code = m.Groups[2].Value;
                return row is not null && row.TryGetValue(code, out var v) ? v : values.GetValueOrDefault(code) ?? "";
            });
            SetText(t, merged);
        }
    }

    private static void SetText(Text t, string value)
    {
        var lines = value.Replace("\r\n", "\n").Split('\n');
        t.Text = Clean(lines[0]);
        t.Space = SpaceProcessingModeValues.Preserve;
        OpenXmlElement after = t;
        for (var i = 1; i < lines.Length; i++)
        {
            var br = new Break();
            after.InsertAfterSelf(br);
            var next = new Text(Clean(lines[i])) { Space = SpaceProcessingModeValues.Preserve };
            br.InsertAfterSelf(next);
            after = next;
        }
    }

    /// <summary>Characters not allowed in XML 1.0 are dropped (a value never breaks the package).</summary>
    private static string Clean(string s)
    {
        if (s.All(XmlChar)) return s;
        var sb = new StringBuilder(s.Length);
        foreach (var c in s) if (XmlChar(c)) sb.Append(c);
        return sb.ToString();

        static bool XmlChar(char c) => c is '\t' or (>= ' ' and <= '\uD7FF') or (>= '\uE000' and <= '\uFFFD') || char.IsSurrogate(c);
    }

    private static IEnumerable<OpenXmlElement> Roots(MainDocumentPart main)
    {
        if (main.Document?.Body is { } body) yield return body;
        foreach (var h in main.HeaderParts) if (h.Header is { } header) yield return header;
        foreach (var f in main.FooterParts) if (f.Footer is { } footer) yield return footer;
    }

    private static MemoryStream Copy(byte[] bytes)
    {
        var ms = new MemoryStream();
        ms.Write(bytes, 0, bytes.Length);
        ms.Position = 0;
        return ms;
    }
}
