using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using Dapper;
using Microsoft.Data.SqlClient;
using LandBase.Platform.Abstractions;

namespace LandBase.IntegrationTests;

/// <summary>Documents end-to-end through HTTP (06 §3.4, SEC-11): typed uploads, append-only versions, classification, signed short-lived links.</summary>
[Collection(SqlCollection.Name)]
public sealed class DocumentTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private ApiFactory Api => db.Api;
    private static readonly HttpStatusCode Created = HttpStatusCode.Created, Ok = HttpStatusCode.OK;

    internal static byte[] Pdf(string text) => System.Text.Encoding.ASCII.GetBytes($"%PDF-1.7\n% {text}\n%%EOF\n");
    internal static byte[] Png() => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52];

    internal static byte[] Docx(bool withMacro = false)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var name in new[] { "[Content_Types].xml", "word/document.xml" }.Concat(withMacro ? ["word/vbaProject.bin"] : []))
                using (var w = new StreamWriter(zip.CreateEntry(name).Open())) w.Write("<x/>");
        }
        return ms.ToArray();
    }

    private static Dictionary<string, string> Meta(string title, string category = "LEGAL", string confidentiality = "INTERNAL") =>
        new() { ["title"] = title, ["category"] = category, ["confidentiality"] = confidentiality };

    /// <summary>Tenant + a "clerk" holding document permissions on LE1 (and the confidential class when asked).</summary>
    private async Task<(TenantScenario T, ApiUser Clerk, ApiUser Reader)> SetupAsync(bool confidential = false)
    {
        var t = await TenantScenario.CreateAsync(db, Api);
        var perms = new List<string> { "doc.document.view", "doc.document.upload" };
        if (confidential) perms.Add("doc.document.confidential.view");
        var role = (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/roles", new { code = "DOC_CLERK", name = "Văn thư", permissions = perms }), Created)).Id;
        var readerRole = (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/roles", new { code = "DOC_READER", name = "Xem tài liệu",
            permissions = new[] { "doc.document.view" } }), Created)).Id;
        foreach (var (name, r) in new[] { ("clerk", role), ("reader", readerRole) })
        {
            var id = await TenantScenario.CreateUser(t.Admin, name, t.LegalEntityId);
            await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{id}/role-assignments",
                new { roleId = r, scope = new { v = 1, legalEntityIds = new[] { t.LegalEntityId } } }), Created);
        }
        var clerk = await t.SignInAsync(Api, "clerk");
        clerk.LegalEntityHeader = t.LegalEntityId.ToString();
        var reader = await t.SignInAsync(Api, "reader");
        return (t, clerk, reader);
    }

    [SkippableFact]
    public async Task Upload_new_version_and_download_through_a_signed_link_are_audited()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, clerk, reader) = await SetupAsync();
        var v1 = Pdf("giay phep xay dung");
        var up = await TenantScenario.Ok(clerk.Upload("/api/v1/doc/documents", "../../Giấy phép XD.pdf", v1, Meta("Giấy phép xây dựng")), Created);
        var id = up.Id;
        var ver = up.Data.GetProperty("versions")[0];
        Assert.Equal(("Giấy phép XD.pdf", "application/pdf", "CLEAN"),
            (ver.GetProperty("fileName").GetString(), ver.GetProperty("contentType").GetString(), ver.GetProperty("scanStatus").GetString()));
        Assert.Equal(Convert.ToHexString(SHA256.HashData(v1)).ToLowerInvariant(), ver.GetProperty("sha256").GetString());

        var v2 = Png();
        var added = await TenantScenario.Ok(clerk.Upload($"/api/v1/doc/documents/{id}/versions", "ban-ve.png", v2,
            new Dictionary<string, string> { ["changeNote"] = "Bản vẽ" }), Created);
        Assert.Equal(2, added.Data.GetProperty("currentVersionNo").GetInt32());

        // A reader (view only) lists and downloads; the latest version by default, an older one on request.
        var list = await TenantScenario.Ok(reader.Get("/api/v1/doc/documents?category=LEGAL"), Ok);
        Assert.Contains(list.Data.GetProperty("items").EnumerateArray(), d => d.GetProperty("id").GetInt64() == id);
        var link = (await TenantScenario.Ok(reader.Get($"/api/v1/doc/documents/{id}/download-url"), Ok)).Data;
        Assert.Equal(2, link.GetProperty("versionNo").GetInt32());
        var anonymous = new ApiUser(Api.CreateClient());
        var file = await anonymous.GetRaw(link.GetProperty("url").GetString()!);
        Assert.Equal(HttpStatusCode.OK, file.Status);
        Assert.Equal(v2, file.Bytes);
        Assert.Equal("nosniff", file.Response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("attachment", file.Response.Content.Headers.ContentDisposition?.DispositionType);
        var old = (await TenantScenario.Ok(reader.Get($"/api/v1/doc/documents/{id}/download-url?version=1"), Ok)).Data.GetProperty("url").GetString()!;
        Assert.Equal(v1, (await anonymous.GetRaw(old)).Bytes);

        // Tampered link → refused.
        var tampered = old[..^2] + (old[^2] == 'A' ? "B" : "A") + old[^1];
        var bad = await anonymous.GetRaw(tampered);
        Assert.Equal(HttpStatusCode.Forbidden, bad.Status);

        // Reader cannot upload; nobody can rewrite a stored version.
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.Upload("/api/v1/doc/documents", "x.pdf", Pdf("x"), Meta("x"))).Status);
        await using var runtime = new SqlConnection(db.RuntimeConnectionString);
        await runtime.OpenAsync();
        await runtime.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @t", new { t = (await TenantIdAsync(t.Code)) });
        var ex = await Assert.ThrowsAsync<SqlException>(() => runtime.ExecuteAsync("UPDATE doc.DocumentVersion SET FileName = N'x' WHERE DocumentId = @id", new { id }));
        Assert.Contains("permission was denied", ex.Message);

        await using var admin = new SqlConnection(db.AdminDbConnectionString);
        var actions = (await admin.QueryAsync<string>(
            $"EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @tenant; SELECT Action FROM core.AuditLog WHERE EntityName = 'doc.Document' AND EntityId = @id;",
            new { tenant = await TenantIdAsync(t.Code), id })).ToList();
        foreach (var a in new[] { "UPLOAD", "UPLOAD_VERSION", "DOWNLOAD_URL_ISSUED", "DOWNLOAD" }) Assert.Contains(a, actions);
    }

    [SkippableFact]
    public async Task Only_accepted_types_within_the_size_limit_are_stored()
    {
        Skip.IfNot(db.Available, Skip_);
        var (_, clerk, _) = await SetupAsync();
        async Task<string?> Code(string name, byte[] content) => (await clerk.Upload("/api/v1/doc/documents", name, content, Meta("t"))).ErrorCode;

        Assert.Equal("DOC_FILE_TYPE_NOT_ALLOWED", await Code("hop-dong.pdf", "MZ\u0090\0fake exe"u8.ToArray()));     // renamed executable
        Assert.Equal("DOC_FILE_TYPE_NOT_ALLOWED", await Code("trang.docx", "<html><script>x</script></html>"u8.ToArray()));
        Assert.Equal("DOC_FILE_TYPE_NOT_ALLOWED", await Code("macro.docx", Docx(withMacro: true)));
        Assert.Equal("DOC_FILE_TYPE_NOT_ALLOWED", await Code("script.js", "alert(1)"u8.ToArray()));
        var big = new byte[ApiFactory.MaxFileBytes + 1];
        "%PDF-"u8.CopyTo(big);
        Assert.Equal("PAYLOAD_TOO_LARGE", await Code("lon.pdf", big));
        Assert.Equal("VALIDATION_ERROR", await Code("rong.pdf", []));
        Assert.Null(await Code("hop-dong.docx", Docx()));
    }

    [SkippableFact]
    public async Task Infected_files_are_refused_and_uploads_fail_closed_when_the_scanner_is_down()
    {
        Skip.IfNot(db.Available, Skip_);
        var (_, clerk, _) = await SetupAsync();
        var infected = await clerk.Upload("/api/v1/doc/documents", "virus.pdf", Pdf(FakeClamd.Eicar), Meta("Nhiễm"));
        Assert.Equal(((HttpStatusCode)422, "DOC_MALWARE_DETECTED"), (infected.Status, infected.ErrorCode));
        await using (var conn = new Microsoft.Data.SqlClient.SqlConnection(db.AdminDbConnectionString))
            Assert.Equal(0, await Dapper.SqlMapper.ExecuteScalarAsync<int>(conn, "SELECT COUNT(*) FROM doc.Document WHERE Title = N'Nhiễm'"));
        Api.Clamd.Down = true;
        try
        {
            var down = await clerk.Upload("/api/v1/doc/documents", "sach.pdf", Pdf("sach"), Meta("Khi máy quét lỗi"));
            Assert.Equal((HttpStatusCode.ServiceUnavailable, "DOC_SCAN_UNAVAILABLE"), (down.Status, down.ErrorCode));
        }
        finally { Api.Clamd.Down = false; }
    }

    [SkippableFact]
    public async Task Confidential_and_pii_files_are_hidden_from_users_without_the_class_permission()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, clerk, reader) = await SetupAsync(confidential: true);
        var id = (await TenantScenario.Ok(clerk.Upload("/api/v1/doc/documents", "dam-phan.pdf", Pdf("mat"),
            Meta("Hồ sơ đàm phán quỹ đất", confidentiality: "LEGAL_CONFIDENTIAL")), Created)).Id;
        Assert.Equal(Ok, (await clerk.Get($"/api/v1/doc/documents/{id}")).Status);

        Assert.DoesNotContain((await reader.Get("/api/v1/doc/documents")).Data.GetProperty("items").EnumerateArray(), d => d.GetProperty("id").GetInt64() == id);
        Assert.Equal(HttpStatusCode.NotFound, (await reader.Get($"/api/v1/doc/documents/{id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await reader.Get($"/api/v1/doc/documents/{id}/download-url")).Status);

        // PII files need crm.customer.pii.view, which no module grants yet: refused for everyone (fail closed).
        Assert.Equal(HttpStatusCode.Forbidden,
            (await clerk.Upload("/api/v1/doc/documents", "cccd.png", Png(), Meta("CCCD", "IDENTITY", "PII"))).Status);

        // Another legal entity of the same tenant does not see the document (RLS on doc.Document).
        var le2 = (await t.Admin.Post("/api/v1/core/legal-entities", new { code = "LE2", legalName = "Công ty dự án 2", entityType = "PROJECT_COMPANY" })).Id;
        var other = await TenantScenario.CreateUser(t.Admin, "clerk2", le2);
        var role = (await t.Admin.Get("/api/v1/core/roles")).Data.EnumerateArray().First(r => r.GetProperty("roleCode").GetString() == "DOC_CLERK").GetProperty("id").GetInt64();
        await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{other}/role-assignments",
            new { roleId = role, scope = new { v = 1, legalEntityIds = new[] { le2 } } }), Created);
        var clerk2 = await t.SignInAsync(Api, "clerk2");
        Assert.Equal(HttpStatusCode.NotFound, (await clerk2.Get($"/api/v1/doc/documents/{id}")).Status);
    }

    private async Task<long> TenantIdAsync(string code)
    {
        await using var conn = new SqlConnection(db.AdminDbConnectionString);
        return await conn.ExecuteScalarAsync<long>("SELECT Id FROM core.Tenant WHERE TenantCode = @code", new { code });
    }
}
