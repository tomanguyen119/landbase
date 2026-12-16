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

    public static IReadOnlyCollection<string> Extensions => Kinds.Keys;

    /// <summary>Returns the content type to store, or null when the file is not accepted. <paramref name="content"/> must be seekable.</summary>
    public static string? Classify(string fileName, Stream content)
    {
        if (!Kinds.TryGetValue(Path.GetExtension(fileName), out var kind)) return null;
        content.Position = 0;
        try { return kind.Matches(content) ? kind.ContentType : null; }
        finally { content.Position = 0; }
    }

    private static bool StartsWith(Stream s, ReadOnlySpan<byte> signature)
    {
        Span<byte> head = stackalloc byte[signature.Length];
        return s.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) == head.Length && head.SequenceEqual(signature);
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
