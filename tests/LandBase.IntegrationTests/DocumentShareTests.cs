using System.Net;
using System.Security.Cryptography;
using System.Text;
using Dapper;
using Microsoft.Data.SqlClient;
using LandBase.Platform.Abstractions;

namespace LandBase.IntegrationTests;

/// <summary>External share links (ADR-070): one version, time-limited, optional download limit, token shown once and stored only as SHA-256.</summary>
[Collection(SqlCollection.Name)]
public sealed class DocumentShareTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private ApiFactory Api => db.Api;
    private static readonly HttpStatusCode Created = HttpStatusCode.Created, Ok = HttpStatusCode.OK, NotFound = HttpStatusCode.NotFound;

    private static Dictionary<string, string> Meta(string title, string confidentiality = "INTERNAL") =>
        new() { ["title"] = title, ["category"] = "LEGAL", ["confidentiality"] = confidentiality };

    /// <summary>A "sharer" (view, upload, share, confidential class) and a "viewer" (view + upload, no share) on LE1.</summary>
    private async Task<(TenantScenario T, ApiUser Sharer, ApiUser Viewer)> SetupAsync()
    {
        var t = await TenantScenario.CreateAsync(db, Api);
        var sharerRole = (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/roles", new { code = "DOC_SHARER", name = "Chia sẻ tài liệu",
            permissions = new[] { "doc.document.view", "doc.document.upload", "doc.document.confidential.view", "doc.document.share" } }), Created)).Id;
        var viewerRole = (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/roles", new { code = "DOC_VIEWER", name = "Xem tài liệu",
            permissions = new[] { "doc.document.view", "doc.document.upload" } }), Created)).Id;
        foreach (var (name, r) in new[] { ("sharer", sharerRole), ("viewer", viewerRole) })
        {
            var id = await TenantScenario.CreateUser(t.Admin, name, t.LegalEntityId);
            await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{id}/role-assignments",
                new { roleId = r, scope = new { v = 1, legalEntityIds = new[] { t.LegalEntityId } } }), Created);
        }
        var sharer = await t.SignInAsync(Api, "sharer");
        sharer.LegalEntityHeader = t.LegalEntityId.ToString();
        var viewer = await t.SignInAsync(Api, "viewer");
        viewer.LegalEntityHeader = t.LegalEntityId.ToString();
        return (t, sharer, viewer);
    }

    [SkippableFact]
    public async Task Share_link_serves_one_version_anonymously_until_used_up_revoked_or_expired()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, sharer, viewer) = await SetupAsync();
        var v1 = DocumentTests.Pdf("ban ve phe duyet");
        var docId = (await TenantScenario.Ok(sharer.Upload("/api/v1/doc/documents", "ban-ve.pdf", v1, Meta("Bản vẽ phê duyệt")), Created)).Id;
        await TenantScenario.Ok(sharer.Upload($"/api/v1/doc/documents/{docId}/versions", "ban-ve-2.png", DocumentTests.Png()), Created);

        // Sensitive permission with step-up; a user without it gets 403.
        var body = new { versionNo = 1, expiresInHours = 48, maxDownloads = 2, note = "Gửi đơn vị thẩm tra" };
        Assert.Equal("STEP_UP_REQUIRED", (await sharer.Post($"/api/v1/doc/documents/{docId}/share-links", body)).ErrorCode);
        await sharer.StepUp(TenantScenario.NewPassword);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.Post($"/api/v1/doc/documents/{docId}/share-links", body)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.Get($"/api/v1/doc/documents/{docId}/share-links")).Status);
        Assert.Equal("VALIDATION_ERROR", (await sharer.Post($"/api/v1/doc/documents/{docId}/share-links", new { expiresInHours = 7 * 24 + 1 })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await sharer.Post($"/api/v1/doc/documents/{docId}/share-links", new { maxDownloads = 0 })).ErrorCode);

        var created = await TenantScenario.Ok(sharer.Post($"/api/v1/doc/documents/{docId}/share-links", body), Created);
        var linkId = created.Id;
        var token = created.Data.GetProperty("token").GetString()!;
        var url = created.Data.GetProperty("url").GetString()!;
        Assert.Equal(43, token.Length);
        Assert.Equal($"/api/v1/public/doc-share/{token}", url);
        Assert.Equal(1, created.Data.GetProperty("versionNo").GetInt32());

        // Anonymous: the chosen version (not the latest), twice; the third request is over the limit → 404 like any other refusal.
        var anonymous = new ApiUser(Api.CreateClient());
        var first = await anonymous.GetRaw(url);
        Assert.Equal(Ok, first.Status);
        Assert.Equal(v1, first.Bytes);
        Assert.Equal("attachment", first.Response.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("no-store", first.Response.Headers.CacheControl?.ToString());
        Assert.Equal(Ok, (await anonymous.GetRaw(url)).Status);
        var over = await anonymous.GetRaw(url);
        Assert.Equal(NotFound, over.Status);
        var unknown = await anonymous.GetRaw("/api/v1/public/doc-share/" + new string('A', 43));
        Assert.Equal(NotFound, unknown.Status);
        Assert.Equal(ErrorOf(unknown.Bytes), ErrorOf(over.Bytes));                            // same answer: never says why
        Assert.Equal(NotFound, (await anonymous.GetRaw("/api/v1/public/doc-share/not-a-token")).Status);

        // Revoked → 404; revoking twice is refused.
        var second = await TenantScenario.Ok(sharer.Post($"/api/v1/doc/documents/{docId}/share-links", new { }), Created);
        var secondUrl = second.Data.GetProperty("url").GetString()!;
        Assert.Equal(2, second.Data.GetProperty("versionNo").GetInt32());                      // latest version by default
        Assert.Equal(Ok, (await anonymous.GetRaw(secondUrl)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.Post($"/api/v1/doc/share-links/{second.Id}/revoke")).Status);
        var revoked = await TenantScenario.Ok(sharer.Post($"/api/v1/doc/share-links/{second.Id}/revoke"), Ok);
        Assert.Equal("REVOKED", revoked.Data.GetProperty("state").GetString());
        Assert.Equal(NotFound, (await anonymous.GetRaw(secondUrl)).Status);
        Assert.Equal("DOC_SHARE_ALREADY_REVOKED", (await sharer.Post($"/api/v1/doc/share-links/{second.Id}/revoke")).ErrorCode);

        // Expired → 404.
        var third = await TenantScenario.Ok(sharer.Post($"/api/v1/doc/documents/{docId}/share-links", new { expiresInHours = 1 }), Created);
        await using (var admin = new SqlConnection(db.AdminDbConnectionString))
            await admin.ExecuteAsync("UPDATE doc.ShareLink SET ExpiresAt = DATEADD(minute, -1, SYSUTCDATETIME()) WHERE Id = @id", new { id = third.Id });
        Assert.Equal(NotFound, (await anonymous.GetRaw(third.Data.GetProperty("url").GetString()!)).Status);

        // The list shows state and downloads – never a token.
        var list = (await TenantScenario.Ok(sharer.Get($"/api/v1/doc/documents/{docId}/share-links"), Ok)).Data;
        Assert.Equal(7, list.GetProperty("maxDays").GetInt32());
        var items = list.GetProperty("items").EnumerateArray().ToDictionary(i => i.GetProperty("id").GetInt64());
        Assert.Equal(("LIMIT_REACHED", 2), (items[linkId].GetProperty("state").GetString(), items[linkId].GetProperty("downloadCount").GetInt32()));
        Assert.Equal("REVOKED", items[second.Id].GetProperty("state").GetString());
        Assert.Equal("EXPIRED", items[third.Id].GetProperty("state").GetString());
        Assert.DoesNotContain(token, list.GetRawText());

        // Database: only the SHA-256 of the token; every matched request logged with its result; creation and revocation audited.
        var tenantId = await TenantIdAsync(t.Code);
        await using var conn = new SqlConnection(db.AdminDbConnectionString);
        await conn.OpenAsync();                                                                // keep the session context for RLS
        await conn.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @tenantId", new { tenantId });
        Assert.Equal(SHA256.HashData(Encoding.ASCII.GetBytes(token)),
            await conn.ExecuteScalarAsync<byte[]>("SELECT TokenHash FROM doc.ShareLink WHERE Id = @linkId", new { linkId }));
        Assert.Equal(0, await conn.ExecuteScalarAsync<int>("""
            SELECT (SELECT COUNT(*) FROM doc.ShareLink WHERE TenantId = @tenantId AND Note LIKE @like)
                 + (SELECT COUNT(*) FROM core.AuditLog WHERE AfterJson LIKE @like OR BeforeJson LIKE @like)
                 + (SELECT COUNT(*) FROM core.IdempotencyRecord WHERE ResponseJson LIKE @like);
            """, new { tenantId, like = "%" + token + "%" }));
        var log = (await conn.QueryAsync<string>("SELECT Result FROM doc.ShareLinkAccess WHERE ShareLinkId = @linkId ORDER BY Id", new { linkId })).ToList();
        Assert.Equal(["SERVED", "SERVED", "LIMIT_REACHED"], log);
        Assert.Equal(["SERVED", "REVOKED"],
            (await conn.QueryAsync<string>("SELECT Result FROM doc.ShareLinkAccess WHERE ShareLinkId = @id ORDER BY Id", new { id = second.Id })).ToList());
        Assert.Equal(["EXPIRED"],
            (await conn.QueryAsync<string>("SELECT Result FROM doc.ShareLinkAccess WHERE ShareLinkId = @id ORDER BY Id", new { id = third.Id })).ToList());
        var actions = (await conn.QueryAsync<string>("SELECT Action FROM core.AuditLog WHERE EntityName = 'doc.Document' AND EntityId = @docId",
            new { docId })).ToList();
        Assert.Equal(3, actions.Count(a => a == "SHARE_LINK_CREATED"));
        Assert.Contains("SHARE_LINK_REVOKED", actions);

        // The access log is append-only for the application account.
        await using var runtime = new SqlConnection(db.RuntimeConnectionString);
        await runtime.OpenAsync();
        await runtime.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @tenantId", new { tenantId });
        var ex = await Assert.ThrowsAsync<SqlException>(() => runtime.ExecuteAsync("UPDATE doc.ShareLinkAccess SET Result = 'SERVED' WHERE ShareLinkId = @linkId",
            new { linkId }));
        Assert.Contains("permission was denied", ex.Message);
    }

    [SkippableFact]
    public async Task Confidential_documents_cannot_be_shared_and_links_stay_inside_the_legal_entity()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, sharer, _) = await SetupAsync();
        await sharer.StepUp(TenantScenario.NewPassword);
        var secret = (await TenantScenario.Ok(sharer.Upload("/api/v1/doc/documents", "dam-phan.pdf", DocumentTests.Pdf("mat"),
            Meta("Hồ sơ đàm phán", "LEGAL_CONFIDENTIAL")), Created)).Id;
        var refused = await sharer.Post($"/api/v1/doc/documents/{secret}/share-links", new { expiresInHours = 24 });
        Assert.Equal(((HttpStatusCode)422, "DOC_SHARE_CONFIDENTIAL"), (refused.Status, refused.ErrorCode));
        await using (var conn = new SqlConnection(db.AdminDbConnectionString))
            Assert.Equal(0, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM doc.ShareLink WHERE DocumentId = @secret", new { secret }));

        // A sharer of another legal entity neither sees nor revokes links of LE1 documents (no RLS on doc.ShareLink: checked in code).
        var normal = (await TenantScenario.Ok(sharer.Upload("/api/v1/doc/documents", "thong-bao.pdf", DocumentTests.Pdf("tb"), Meta("Thông báo")), Created)).Id;
        var link = await TenantScenario.Ok(sharer.Post($"/api/v1/doc/documents/{normal}/share-links", new { maxDownloads = 1 }), Created);
        var le2 = (await t.Admin.Post("/api/v1/core/legal-entities", new { code = "LE2", legalName = "Công ty dự án 2", entityType = "PROJECT_COMPANY" })).Id;
        var otherId = await TenantScenario.CreateUser(t.Admin, "sharer2", le2);
        var role = (await t.Admin.Get("/api/v1/core/roles")).Data.EnumerateArray().First(r => r.GetProperty("roleCode").GetString() == "DOC_SHARER")
            .GetProperty("id").GetInt64();
        await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{otherId}/role-assignments",
            new { roleId = role, scope = new { v = 1, legalEntityIds = new[] { le2 } } }), Created);
        var sharer2 = await t.SignInAsync(Api, "sharer2");
        await sharer2.StepUp(TenantScenario.NewPassword);
        Assert.Equal(NotFound, (await sharer2.Get($"/api/v1/doc/documents/{normal}/share-links")).Status);
        Assert.Equal(NotFound, (await sharer2.Post($"/api/v1/doc/share-links/{link.Id}/revoke")).Status);
        Assert.Equal(Ok, (await new ApiUser(Api.CreateClient()).GetRaw(link.Data.GetProperty("url").GetString()!)).Status);
    }

    private static string ErrorOf(byte[] json) => System.Text.Json.JsonDocument.Parse(json).RootElement.GetProperty("error").GetRawText();

    private async Task<long> TenantIdAsync(string code)
    {
        await using var conn = new SqlConnection(db.AdminDbConnectionString);
        return await conn.ExecuteScalarAsync<long>("SELECT Id FROM core.Tenant WHERE TenantCode = @code", new { code });
    }
}
