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
    /// <summary>"Local" (development, single node or shared volume – the default) or "S3" (any S3-compatible object store: AWS S3, MinIO,
    /// Viettel / VNPT / CMC object storage – settings in <see cref="S3"/>, ADR-070).</summary>
    public string Storage { get; set; } = "Local";
    /// <summary>Object store settings, used when <see cref="Storage"/> is "S3" (Documents__S3__Bucket, ...; keys from the secret store only).</summary>
    public S3StorageOptions S3 { get; set; } = new();
    /// <summary>Root folder of the local store; outside the web root.</summary>
    public string LocalRoot { get; set; } = "";
    /// <summary>ClamAV daemon (clamd) host. Empty: no scanner, versions are stored as NOT_SCANNED (ADR-057).</summary>
    public string? ClamAvHost { get; set; }
    public int ClamAvPort { get; set; } = 3310;
    public int ScanTimeoutSeconds { get; set; } = 30;
    /// <summary>Longest lifetime of an external share link in days (ADR-070; default 7).</summary>
    public int ShareMaxDays { get; set; } = 7;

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
        if (ShareMaxDays is < 1 or > 90) throw new InvalidOperationException("Documents:ShareMaxDays must be 1–90.");
        if (IsS3) S3.Validate();
        else if (!string.Equals(Storage, "Local", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Documents:Storage '{Storage}' is not supported (Local or S3).");
        else if (string.IsNullOrWhiteSpace(LocalRoot) || !Path.IsPathFullyQualified(LocalRoot))
            throw new InvalidOperationException("Documents:LocalRoot must be an absolute folder path.");
    }

    public bool IsS3 => string.Equals(Storage, "S3", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// S3-compatible object store (ADR-070). Endpoint empty ⇒ AWS S3 in <see cref="Region"/>; otherwise the provider's URL (MinIO, Viettel, VNPT, CMC…).
/// AccessKey / SecretKey come from environment variables or the secret store (Documents__S3__AccessKey, Documents__S3__SecretKey); both empty ⇒
/// the AWS SDK's default credential chain (instance role). Nothing here is ever hard-coded or logged.
/// </summary>
public sealed class S3StorageOptions
{
    public string? Endpoint { get; set; }
    public string? Region { get; set; }
    public string Bucket { get; set; } = "";
    /// <summary>Optional folder inside the bucket ("landbase/" …): letters, digits, '-', '_', '/' – ends with '/'.</summary>
    public string? Prefix { get; set; }
    public string? AccessKey { get; set; }
    public string? SecretKey { get; set; }
    /// <summary>bucket in the path (https://host/bucket/key) – needed by MinIO and most on-premise / Vietnamese providers.</summary>
    public bool ForcePathStyle { get; set; } = true;
    /// <summary>Send If-None-Match: * so a key is never overwritten. Turn off only for a provider that rejects conditional writes.</summary>
    public bool ConditionalPut { get; set; } = true;
    public int TimeoutSeconds { get; set; } = 60;

    public void Validate()
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(Bucket ?? "", "^[a-z0-9][a-z0-9.-]{1,61}[a-z0-9]$") || Bucket!.Contains(".."))
            throw new InvalidOperationException("Documents:S3:Bucket must be a valid bucket name (3–63 lower-case letters, digits, '.', '-').");
        if (string.IsNullOrWhiteSpace(Endpoint))
        {
            if (string.IsNullOrWhiteSpace(Region)) throw new InvalidOperationException("Documents:S3:Region is required when no Endpoint is set (AWS S3).");
        }
        else if (!Uri.TryCreate(Endpoint, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http") || !string.IsNullOrEmpty(uri.UserInfo)
                 || uri.Query.Length > 0)
            throw new InvalidOperationException("Documents:S3:Endpoint must be an absolute http(s) URL without credentials or query.");
        if (!string.IsNullOrEmpty(Prefix) && !System.Text.RegularExpressions.Regex.IsMatch(Prefix, "^[A-Za-z0-9_-]+(/[A-Za-z0-9_-]+)*/$"))
            throw new InvalidOperationException("Documents:S3:Prefix must look like 'folder/' or 'a/b/' (letters, digits, '-', '_').");
        if (string.IsNullOrEmpty(AccessKey) != string.IsNullOrEmpty(SecretKey))
            throw new InvalidOperationException("Documents:S3:AccessKey and Documents:S3:SecretKey must be set together (secret store) or both left empty.");
        if (TimeoutSeconds is < 5 or > 600) throw new InvalidOperationException("Documents:S3:TimeoutSeconds must be 5–600.");
    }
}
