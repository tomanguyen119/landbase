namespace LandBase.Platform.Documents;

/// <summary>
/// Readiness probe of a file store (ADR-101): proves the store can be reached with the configured credentials without reading or writing any
/// business file. Throws when the store is not usable; the exception message never contains a credential.
/// </summary>
public interface IStorageHealth
{
    Task CheckAsync(CancellationToken ct = default);
}

public sealed partial class LocalFileStorage : IStorageHealth
{
    /// <summary>The root folder exists (it is a mounted volume in production; a missing mount must not look healthy).</summary>
    public Task CheckAsync(CancellationToken ct = default) =>
        Directory.Exists(options.LocalRoot) ? Task.CompletedTask : throw new DirectoryNotFoundException("Documents:LocalRoot does not exist.");
}
