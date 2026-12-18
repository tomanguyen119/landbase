namespace LandBase.Platform.Documents;

public sealed class DocumentOptions
{
    public const string Section = "Documents";

    /// <summary>Largest accepted file (06 §3.4: 50 MB).</summary>
    public long MaxFileBytes { get; set; } = 50L * 1024 * 1024;
    /// <summary>Lifetime of a download link (SEC-11: 5 minutes).</summary>
    public int DownloadUrlMinutes { get; set; } = 5;
    /// <summary>HMAC key (≥ 32 bytes, base64) that signs download links. Secret: environment variable / secret store only.</summary>
    public string UrlSigningKey { get; set; } = "";
    /// <summary>"Local" is the only store implemented so far (development, single node or shared volume). S3/MinIO comes with deployment work.</summary>
    public string Storage { get; set; } = "Local";
    /// <summary>Root folder of the local store; outside the web root.</summary>
    public string LocalRoot { get; set; } = "";
    /// <summary>ClamAV daemon (clamd) host. Empty: no scanner, versions are stored as NOT_SCANNED (ADR-057).</summary>
    public string? ClamAvHost { get; set; }
    public int ClamAvPort { get; set; } = 3310;
    public int ScanTimeoutSeconds { get; set; } = 30;

    public byte[] SigningKeyBytes()
    {
        byte[] key;
        try { key = Convert.FromBase64String(UrlSigningKey); }
        catch (FormatException) { throw new InvalidOperationException("Documents:UrlSigningKey must be base64."); }
        if (key.Length < 32) throw new InvalidOperationException("Documents:UrlSigningKey must be at least 32 bytes (base64) and come from a secret store.");
        return key;
    }

    public void Validate()
    {
        _ = SigningKeyBytes();
        if (MaxFileBytes is <= 0 or > 200L * 1024 * 1024) throw new InvalidOperationException("Documents:MaxFileBytes must be 1 B – 200 MB.");
        if (DownloadUrlMinutes is < 1 or > 15) throw new InvalidOperationException("Documents:DownloadUrlMinutes must be 1–15.");
        if (!string.Equals(Storage, "Local", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Documents:Storage '{Storage}' is not implemented (only Local).");
        if (string.IsNullOrWhiteSpace(LocalRoot) || !Path.IsPathFullyQualified(LocalRoot))
            throw new InvalidOperationException("Documents:LocalRoot must be an absolute folder path.");
    }
}
