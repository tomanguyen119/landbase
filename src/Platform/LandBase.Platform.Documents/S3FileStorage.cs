using System.Net;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using LandBase.Platform.Abstractions;

namespace LandBase.Platform.Documents;

/// <summary>
/// S3-compatible object store (ADR-070): AWS S3, MinIO, Viettel / VNPT / CMC object storage – anything speaking the S3 API with SigV4.
/// Same contract as <see cref="LocalFileStorage"/>: platform-generated keys only (validated, no traversal), never overwritten
/// (If-None-Match: * unless the provider cannot do conditional writes), a missing object is <see cref="FileNotFoundException"/>.
/// Checksums are sent / validated only when the operation requires them and payloads are not chunk-encoded: several S3-compatible
/// providers reject the newer AWS-only trailing checksums.
/// </summary>
public sealed class S3FileStorage : IFileStorage, IStorageHealth, IDisposable
{
    private readonly IAmazonS3 _s3;
    private readonly S3StorageOptions _o;

    public S3FileStorage(DocumentOptions options) : this(options.S3, CreateClient(options.S3)) { }

    internal S3FileStorage(S3StorageOptions options, IAmazonS3 client)
    {
        _o = options;
        _s3 = client;
    }

    public async Task PutAsync(string key, Stream content, string contentType, CancellationToken ct = default)
    {
        var request = new PutObjectRequest
        {
            BucketName = _o.Bucket, Key = ObjectKey(_o.Prefix, key), InputStream = content, ContentType = contentType, AutoCloseStream = false,
            UseChunkEncoding = false,
        };
        if (_o.ConditionalPut) request.IfNoneMatch = "*";
        try { await _s3.PutObjectAsync(request, ct); }
        catch (AmazonS3Exception e) when (e.StatusCode == HttpStatusCode.PreconditionFailed)
        {
            throw new IOException("Storage key already exists.", e);
        }
    }

    public async Task<Stream> OpenReadAsync(string key, CancellationToken ct = default)
    {
        try
        {
            var response = await _s3.GetObjectAsync(new GetObjectRequest { BucketName = _o.Bucket, Key = ObjectKey(_o.Prefix, key) }, ct);
            return response.ResponseStream;
        }
        catch (AmazonS3Exception e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            throw new FileNotFoundException("Stored file is missing.", key, e);
        }
    }

    /// <summary>
    /// Readiness (ADR-101): list at most one key under a probe prefix that is never written (no business file is read). Success proves the
    /// endpoint answers, the signature is accepted and the bucket exists; 403 AccessDenied is accepted for a key allowed to PUT/GET but not
    /// LIST. An unknown bucket (NoSuchBucket), a wrong key or a network failure throws.
    /// </summary>
    public async Task CheckAsync(CancellationToken ct = default)
    {
        try { await _s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = _o.Bucket, Prefix = (_o.Prefix ?? "") + ".landbase-health-probe", MaxKeys = 1 }, ct); }
        catch (AmazonS3Exception e) when (e.StatusCode == HttpStatusCode.Forbidden && e.ErrorCode is "AccessDenied") { }
    }

    /// <summary>Object key = optional prefix + the platform key, which must match the platform key pattern (no "..", no leading "/").</summary>
    internal static string ObjectKey(string? prefix, string key)
    {
        if (!LocalFileStorage.IsValidKey(key)) throw new ArgumentException("Invalid storage key.", nameof(key));
        return (prefix ?? "") + key;
    }

    /// <summary>Client settings from configuration (never from code): custom endpoint ⇒ ServiceURL (+ signing region, default us-east-1).</summary>
    internal static AmazonS3Config BuildConfig(S3StorageOptions o)
    {
        var config = new AmazonS3Config
        {
            ForcePathStyle = o.ForcePathStyle,
            Timeout = TimeSpan.FromSeconds(o.TimeoutSeconds),
            RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
            ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
        };
        if (string.IsNullOrWhiteSpace(o.Endpoint))
            config.RegionEndpoint = Amazon.RegionEndpoint.GetBySystemName(o.Region);
        else
        {
            config.ServiceURL = o.Endpoint;
            config.AuthenticationRegion = string.IsNullOrWhiteSpace(o.Region) ? "us-east-1" : o.Region;
        }
        return config;
    }

    private static AmazonS3Client CreateClient(S3StorageOptions o) =>
        string.IsNullOrEmpty(o.AccessKey)
            ? new AmazonS3Client(BuildConfig(o))
            : new AmazonS3Client(new BasicAWSCredentials(o.AccessKey, o.SecretKey), BuildConfig(o));

    public void Dispose() => _s3.Dispose();
}
