using System.IO.Compression;
using System.Security.Cryptography;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Documents;

namespace LandBase.UnitTests;

public sealed class DocumentTests
{
    private static DocumentOptions Options() => new()
    {
        UrlSigningKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)), LocalRoot = Path.Combine(Path.GetTempPath(), "lb-unit"),
    };

    private static MemoryStream S(byte[] b) => new(b);

    private static byte[] Zip(params string[] entries)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var e in entries) using (var w = new StreamWriter(zip.CreateEntry(e).Open())) w.Write("<x/>");
        return ms.ToArray();
    }

    [Theory]
    [InlineData("a.pdf", "%PDF-1.4 x", "application/pdf")]
    [InlineData("A.PDF", "%PDF-1.4 x", "application/pdf")]
    [InlineData("a.pdf", "MZ fake exe", null)]
    [InlineData("a.exe", "MZ fake exe", null)]
    [InlineData("a.html", "<html>", null)]
    [InlineData("a.svg", "<svg onload=alert(1)>", null)]
    [InlineData("a.jpg", "%PDF-1.4", null)]
    [InlineData("noext", "%PDF-1.4", null)]
    public void File_type_is_decided_by_extension_and_confirmed_by_content(string name, string content, string? expected) =>
        Assert.Equal(expected, FileTypePolicy.Classify(name, S(System.Text.Encoding.ASCII.GetBytes(content))));

    [Fact]
    public void Office_files_must_be_real_macro_free_packages_of_the_right_kind()
    {
        Assert.NotNull(FileTypePolicy.Classify("a.docx", S(Zip("[Content_Types].xml", "word/document.xml"))));
        Assert.NotNull(FileTypePolicy.Classify("a.xlsx", S(Zip("[Content_Types].xml", "xl/workbook.xml"))));
        Assert.Null(FileTypePolicy.Classify("a.xlsx", S(Zip("[Content_Types].xml", "word/document.xml"))));
        Assert.Null(FileTypePolicy.Classify("a.docx", S(Zip("[Content_Types].xml", "word/document.xml", "word/vbaProject.bin"))));
        Assert.Null(FileTypePolicy.Classify("a.docx", S(Zip("payload.exe"))));
        Assert.Null(FileTypePolicy.Classify("a.docx", S([0x50, 0x4B, 0x03, 0x04, 1, 2, 3])));
    }

    [Fact]
    public void Xml_is_accepted_only_through_intake_and_only_without_a_doctype()
    {
        byte[] B(string x) => System.Text.Encoding.UTF8.GetBytes(x);
        const string invoice = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><HDon/>";
        Assert.Null(FileTypePolicy.Classify("hd.xml", S(B(invoice))));
        Assert.Equal("application/xml", FileTypePolicy.Classify("hd.xml", S(B(invoice)), intakeTypes: true));
        Assert.Equal("application/xml", FileTypePolicy.Classify("hd.xml", S([0xEF, 0xBB, 0xBF, .. B(invoice)]), intakeTypes: true));
        Assert.Null(FileTypePolicy.Classify("hd.xml", S(B("<?xml version=\"1.0\"?><!DOCTYPE x [<!ENTITY a \"b\">]><x/>")), intakeTypes: true));
        Assert.Null(FileTypePolicy.Classify("hd.xml", S(B("<html><script>alert(1)</script></html>")), intakeTypes: true));
        Assert.Equal("application/pdf", FileTypePolicy.Classify("hd.pdf", S(B("%PDF-1.7 x")), intakeTypes: true));
    }

    [Theory]
    [InlineData("../../etc/passwd.pdf", "passwd.pdf")]
    [InlineData("C:\\Users\\a\\Hợp đồng.pdf", "Hợp đồng.pdf")]
    [InlineData("a\"<b>|.pdf", "ab.pdf")]
    public void File_names_are_kept_for_display_only_without_paths_or_markup(string input, string expected) =>
        Assert.Equal(expected, FileTypePolicy.SafeFileName(input));

    [Fact]
    public void Download_links_are_bound_signed_and_short_lived()
    {
        var opts = Options();
        var tokens = new DownloadTokens(opts);
        var now = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var grant = new DownloadGrant(1, 2, 3, 4, 5, now.AddMinutes(5));
        var token = tokens.Issue(grant);

        Assert.Equal(grant, tokens.Validate(token, now));
        Assert.Null(tokens.Validate(token, now.AddMinutes(5)));                       // expired
        Assert.Null(new DownloadTokens(Options()).Validate(token, now));               // other key
        var parts = token.Split('.');
        var forged = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("""{"T":1,"U":2,"L":3,"D":999,"V":5,"E":9999999999}"""))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        Assert.Null(tokens.Validate(forged + "." + parts[1], now));                    // altered payload
        Assert.Null(tokens.Validate("garbage", now));
        Assert.Null(tokens.Validate("a.b", now));
    }

    [Fact]
    public void Options_refuse_missing_or_weak_signing_keys_and_unknown_stores()
    {
        Assert.Throws<InvalidOperationException>(() => new DocumentOptions { LocalRoot = "/tmp/x" }.Validate());
        Assert.Throws<InvalidOperationException>(() => new DocumentOptions { LocalRoot = "/tmp/x", UrlSigningKey = Convert.ToBase64String(new byte[16]) }.Validate());
        var o = Options();
        o.Storage = "S3";
        Assert.Throws<InvalidOperationException>(o.Validate);
        o = Options();
        o.LocalRoot = "relative/path";
        Assert.Throws<InvalidOperationException>(o.Validate);
        Options().Validate();
    }

    [Theory]
    [InlineData("12/2027/01/0123456789abcdef0123456789abcdef", true)]
    [InlineData("../2027/01/0123456789abcdef0123456789abcdef", false)]
    [InlineData("12/2027/01/../../x", false)]
    [InlineData("/etc/passwd", false)]
    public void Storage_keys_cannot_escape_the_store(string key, bool valid) => Assert.Equal(valid, LocalFileStorage.IsValidKey(key));

    [Theory]
    [InlineData("outbox-dispatch", true)]
    [InlineData("workflow-sla", true)]
    [InlineData("Outbox", false)]
    [InlineData("a b", false)]
    public void Job_ids_are_kebab_case(string id, bool valid) => Assert.Equal(valid, ScheduledJobRegistration.IsValidId(id));

    [Fact]
    public void Clamd_replies_are_parsed_and_unknown_ones_are_errors()
    {
        Assert.Equal((ScanVerdict.Clean, (string?)null), ClamAvScanner.Parse("stream: OK\0"));
        Assert.Equal((ScanVerdict.Infected, (string?)"Eicar-Test-Signature"), ClamAvScanner.Parse("stream: Eicar-Test-Signature FOUND\0"));
        Assert.Throws<InvalidOperationException>(() => ClamAvScanner.Parse("INSTREAM size limit exceeded. ERROR\0"));
        Assert.Throws<InvalidOperationException>(() => ClamAvScanner.Parse(""));
    }

    // ------------------------------------------------------------------ S3-compatible storage (ADR-070) – no network

    private static DocumentOptions S3Options(Action<S3StorageOptions>? change = null)
    {
        var o = Options();
        o.Storage = "S3";
        o.LocalRoot = "";
        o.S3 = new S3StorageOptions { Endpoint = "https://s3.example.test", Bucket = "landbase-docs", AccessKey = "test-access", SecretKey = "test-secret" };
        change?.Invoke(o.S3);
        return o;
    }

    [Fact]
    public void S3_store_is_chosen_by_configuration_and_its_settings_are_validated()
    {
        S3Options().Validate();                                                               // custom endpoint (MinIO, Viettel, VNPT, CMC…)
        S3Options(s => { s.Endpoint = null; s.Region = "ap-southeast-1"; }).Validate();       // AWS S3
        S3Options(s => { s.AccessKey = null; s.SecretKey = null; }).Validate();             // SDK default credentials (instance role)
        S3Options(s => s.Prefix = "landbase/prod/").Validate();
        Assert.True(S3Options().IsS3);
        Assert.False(Options().IsS3);

        Assert.Throws<InvalidOperationException>(S3Options(s => s.Bucket = "").Validate);
        Assert.Throws<InvalidOperationException>(S3Options(s => s.Bucket = "Upper_Case").Validate);
        Assert.Throws<InvalidOperationException>(S3Options(s => s.Endpoint = null).Validate);                      // AWS needs a region
        Assert.Throws<InvalidOperationException>(S3Options(s => s.Endpoint = "ftp://s3.example.test").Validate);
        Assert.Throws<InvalidOperationException>(S3Options(s => s.Endpoint = "https://user:pw@s3.example.test").Validate); // no credentials in URLs
        Assert.Throws<InvalidOperationException>(S3Options(s => s.Endpoint = "s3.example.test").Validate);
        Assert.Throws<InvalidOperationException>(S3Options(s => s.SecretKey = null).Validate);                     // keys go together
        Assert.Throws<InvalidOperationException>(S3Options(s => s.Prefix = "../x/").Validate);
        Assert.Throws<InvalidOperationException>(S3Options(s => s.Prefix = "noslash").Validate);
        Assert.Throws<InvalidOperationException>(S3Options(s => s.TimeoutSeconds = 0).Validate);
        var unknown = Options();
        unknown.Storage = "Azure";
        Assert.Throws<InvalidOperationException>(unknown.Validate);
        var share = Options();
        share.ShareMaxDays = 0;
        Assert.Throws<InvalidOperationException>(share.Validate);
    }

    [Fact]
    public void S3_object_keys_are_the_platform_key_under_the_optional_prefix_and_never_escape_it()
    {
        const string key = "12/2027/01/0123456789abcdef0123456789abcdef";
        Assert.Equal(key, S3FileStorage.ObjectKey(null, key));
        Assert.Equal("landbase/" + key, S3FileStorage.ObjectKey("landbase/", key));
        Assert.Throws<ArgumentException>(() => S3FileStorage.ObjectKey("landbase/", "../2027/01/0123456789abcdef0123456789abcdef"));
        Assert.Throws<ArgumentException>(() => S3FileStorage.ObjectKey(null, "/etc/passwd"));
    }

    [Fact]
    public void S3_client_settings_come_from_configuration()
    {
        var minio = S3FileStorage.BuildConfig(new S3StorageOptions { Endpoint = "http://minio:9000", Bucket = "b-1", ForcePathStyle = true, TimeoutSeconds = 30 });
        Assert.StartsWith("http://minio:9000", minio.ServiceURL);
        Assert.True(minio.ForcePathStyle);
        Assert.Equal("us-east-1", minio.AuthenticationRegion);                                  // signing region default for custom endpoints
        Assert.Equal(TimeSpan.FromSeconds(30), minio.Timeout);
        Assert.Equal(Amazon.Runtime.RequestChecksumCalculation.WHEN_REQUIRED, minio.RequestChecksumCalculation);

        var viettel = S3FileStorage.BuildConfig(new S3StorageOptions { Endpoint = "https://s3.example.vn", Region = "hn-1", Bucket = "b-1" });
        Assert.Equal("hn-1", viettel.AuthenticationRegion);

        var aws = S3FileStorage.BuildConfig(new S3StorageOptions { Region = "ap-southeast-1", Bucket = "b-1", ForcePathStyle = false });
        Assert.Equal(Amazon.RegionEndpoint.APSoutheast1, aws.RegionEndpoint);
        Assert.False(aws.ForcePathStyle);

        // Building the store makes no network call.
        using var store = new S3FileStorage(S3Options());
    }

    // ------------------------------------------------------------------ external share links (ADR-070)

    [Fact]
    public void Share_tokens_are_32_random_bytes_base64url_and_only_their_hash_is_kept()
    {
        var a = ShareTokens.NewToken();
        var b = ShareTokens.NewToken();
        Assert.NotEqual(a, b);
        Assert.Equal(43, a.Length);
        Assert.True(ShareTokens.IsWellFormed(a));
        Assert.Equal(32, ShareTokens.Hash(a).Length);
        Assert.Equal(SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(a)), ShareTokens.Hash(a));
        Assert.False(ShareTokens.IsWellFormed(a[..42]));
        Assert.False(ShareTokens.IsWellFormed(a[..42] + "="));
        Assert.False(ShareTokens.IsWellFormed(a[..42] + "/"));
        Assert.False(ShareTokens.IsWellFormed(null));
    }

    [Fact]
    public void Share_link_state_revoked_then_expired_then_limit()
    {
        var now = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal("ACTIVE", ShareTokens.State("ACTIVE", now.AddHours(1), null, 100, now));
        Assert.Equal("ACTIVE", ShareTokens.State("ACTIVE", now.AddHours(1), 3, 2, now));
        Assert.Equal("LIMIT_REACHED", ShareTokens.State("ACTIVE", now.AddHours(1), 3, 3, now));
        Assert.Equal("EXPIRED", ShareTokens.State("ACTIVE", now, 3, 3, now));
        Assert.Equal("REVOKED", ShareTokens.State("REVOKED", now.AddHours(-1), 3, 3, now));
    }
}
