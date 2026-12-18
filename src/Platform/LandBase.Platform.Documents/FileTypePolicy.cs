using System.IO.Compression;

namespace LandBase.Platform.Documents;

/// <summary>
/// Accepted file types (06 §3.4). The extension decides the declared type and the content must match it (signature check), so a renamed
/// executable or HTML page is refused (DOC_FILE_TYPE_NOT_ALLOWED). Office files must be real OOXML packages; legacy .doc/.xls, macros,
/// archives, HTML and scripts are not accepted.
/// </summary>
internal static class FileTypePolicy
{
    private sealed record Kind(string ContentType, Func<Stream, bool> Matches);

    private static readonly Dictionary<string, Kind> Kinds = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = new("application/pdf", s => StartsWith(s, "%PDF-"u8)),
        [".png"] = new("image/png", s => StartsWith(s, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])),
        [".jpg"] = new("image/jpeg", s => StartsWith(s, [0xFF, 0xD8, 0xFF])),
        [".jpeg"] = new("image/jpeg", s => StartsWith(s, [0xFF, 0xD8, 0xFF])),
        [".docx"] = new("application/vnd.openxmlformats-officedocument.wordprocessingml.document", s => IsOoxml(s, "word/document.xml")),
        [".xlsx"] = new("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", s => IsOoxml(s, "xl/workbook.xml")),
    };

    /// <summary>
    /// Types accepted only when a module asks for them through document intake (ADR-075): an XML e-invoice. Must start with an XML declaration
    /// (optionally after a UTF-8 BOM) and carry no DOCTYPE (no entity expansion if anyone ever parses it). Served only as a download.
    /// </summary>
    private static readonly Dictionary<string, Kind> IntakeKinds = new(StringComparer.OrdinalIgnoreCase)
    {
        [".xml"] = new("application/xml", IsPlainXml),
    };

    public static IReadOnlyCollection<string> Extensions => Kinds.Keys;

    /// <summary>Returns the content type to store, or null when the file is not accepted. <paramref name="content"/> must be seekable.</summary>
    /// <param name="intakeTypes">Also accept the intake-only types (XML); the caller restricts the extensions itself.</param>
    public static string? Classify(string fileName, Stream content, bool intakeTypes = false)
    {
        var ext = Path.GetExtension(fileName);
        var kind = Kinds.GetValueOrDefault(ext) ?? (intakeTypes ? IntakeKinds.GetValueOrDefault(ext) : null);
        if (kind is null) return null;
        content.Position = 0;
        try { return kind.Matches(content) ? kind.ContentType : null; }
        finally { content.Position = 0; }
    }

    private static bool StartsWith(Stream s, ReadOnlySpan<byte> signature)
    {
        Span<byte> head = stackalloc byte[signature.Length];
        return s.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) == head.Length && head.SequenceEqual(signature);
    }

    private static bool IsPlainXml(Stream s)
    {
        var head = new byte[8192];
        var n = s.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        var text = System.Text.Encoding.UTF8.GetString(head, 0, n).TrimStart('\uFEFF');
        return text.StartsWith("<?xml", StringComparison.Ordinal) && !text.Contains("<!DOCTYPE", StringComparison.OrdinalIgnoreCase)
            && !text.Contains("<!ENTITY", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsOoxml(Stream s, string mainPart)
    {
        if (!StartsWith(s, [0x50, 0x4B, 0x03, 0x04])) return false;
        s.Position = 0;
        try
        {
            using var zip = new ZipArchive(s, ZipArchiveMode.Read, leaveOpen: true);
            var names = zip.Entries.Select(e => e.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (zip.Entries.Count > 10_000) return false; // zip bomb guard
            return names.Contains("[Content_Types].xml") && names.Contains(mainPart) && !names.Any(n => n.EndsWith("vbaProject.bin", StringComparison.OrdinalIgnoreCase));
        }
        catch (InvalidDataException) { return false; }
    }

    /// <summary>Keeps the original name for display/download only: path parts and control characters removed, length capped.</summary>
    public static string SafeFileName(string fileName)
    {
        var name = Path.GetFileName(fileName.Replace('\\', '/'));
        name = new string(name.Where(c => !char.IsControl(c) && c is not ('"' or '<' or '>' or '|' or ':' or '*' or '?')).ToArray()).Trim();
        if (name.Length > 255) name = name[..(255 - Path.GetExtension(name).Length)] + Path.GetExtension(name);
        return name;
    }
}
