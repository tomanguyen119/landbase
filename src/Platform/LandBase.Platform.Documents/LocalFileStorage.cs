using System.Text.RegularExpressions;
using LandBase.Platform.Abstractions;

namespace LandBase.Platform.Documents;

/// <summary>Development / single-node store: one file per key under <see cref="DocumentOptions.LocalRoot"/>. Keys are validated (no traversal).</summary>
public sealed partial class LocalFileStorage(DocumentOptions options) : IFileStorage
{
    [GeneratedRegex("^[0-9]{1,19}/[0-9]{4}/[0-9]{2}/[0-9a-f]{32}$")]
    private static partial Regex KeyPattern();

    public async Task PutAsync(string key, Stream content, string contentType, CancellationToken ct = default)
    {
        var path = PathOf(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        await content.CopyToAsync(file, ct);
    }

    public Task<Stream> OpenReadAsync(string key, CancellationToken ct = default)
    {
        var path = PathOf(key);
        if (!File.Exists(path)) throw new FileNotFoundException("Stored file is missing.", key);
        return Task.FromResult<Stream>(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true));
    }

    internal static bool IsValidKey(string key) => KeyPattern().IsMatch(key);

    private string PathOf(string key)
    {
        if (!IsValidKey(key)) throw new ArgumentException("Invalid storage key.", nameof(key));
        return Path.Combine(options.LocalRoot, key.Replace('/', Path.DirectorySeparatorChar));
    }
}
