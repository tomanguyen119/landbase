using System.Net;
using System.Text.Json;
using Dapper;
using LandBase.Modules.Project;
using LandBase.Modules.Property;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.Platform.Integration;
using LandBase.Platform.Jobs;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.IntegrationTests;

/// <summary>
/// Sprint 7 end-to-end: legal documents (four-eyes verification, frozen once verified), the sales-gate checklist from the approved rule
/// SAL_GATE_REQUIREMENTS (prepare / confirm by two people), a gate decision through workflow SALES_GATE (stale evidence refused at approval),
/// price lists priced from the approved TAX_VAT / MAINTENANCE_FUND / PRICE_ROUNDING rules, approved through workflow PRICE_LIST and activated
/// (NOT_RELEASED → READY_FOR_SALE), then release for sale (→ AVAILABLE) which needs both the open gate and the active price.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class SalesGatePriceListTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private ApiFactory Api => db.Api;
    private static readonly HttpStatusCode Created = HttpStatusCode.Created, Ok = HttpStatusCode.OK;

    private static string Today => DateTime.UtcNow.AddHours(7).ToString("yyyy-MM-dd");

    private async Task<long> RoleAsync(TenantScenario t, string code, params string[] permissions) =>
        (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/roles", new { code, name = code, permissions }), Created)).Id;

    private async Task<ApiUser> UserWithRoleAsync(TenantScenario t, string name, long roleId)
    {
        var id = await TenantScenario.CreateUser(t.Admin, name, t.LegalEntityId);
        await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{id}/role-assignments",
            new { roleId, scope = new { v = 1, legalEntityIds = new[] { t.LegalEntityId } } }), Created);
        await t.ApproveAllPendingAsync(t.Admin2); // critical permissions need a second administrator
        var u = await t.SignInAsync(Api, name);
        u.LegalEntityHeader = t.LegalEntityId.ToString();
        return u;
    }

    private static async Task ApproveRuleAsync(ApiUser maker, ApiUser approver, TenantScenario t, string ruleCode, object value, long? propertyTypeId = null)
    {
        var v = await TenantScenario.Ok(maker.Post("/api/v1/core/rules/versions", new { ruleCode, scopeLegalEntityId = t.LegalEntityId,
            scopePropertyTypeId = propertyTypeId, value, legalReference = "Quyết định nội bộ (test)", effectiveFrom = Today }), Created);
        await TenantScenario.Ok(maker.Post($"/api/v1/core/rules/versions/{v.Id}/submit"), Ok);
        await TenantScenario.Ok(approver.Post($"/api/v1/core/rules/versions/{v.Id}/approve"), Ok);
    }

    private static async Task<ApiUser.Result> ActAsync(ApiUser approver, string documentType, long documentId, string action, string? comment = null)
    {
        var inbox = await TenantScenario.Ok(approver.Get("/api/v1/wf/tasks?box=inbox"), Ok);
        var task = inbox.Data.GetProperty("items").EnumerateArray()
            .Single(x => x.GetProperty("documentType").GetString() == documentType && x.GetProperty("documentId").GetInt64() == documentId);
        return await approver.Post($"/api/v1/wf/tasks/{task.GetProperty("taskId").GetInt64()}/act", new { action, comment });
    }

    private async Task<SqlConnection> RuntimeAsync(long tenantId, long legalEntityId)
    {
        var c = new SqlConnection(db.RuntimeConnectionString);
        await c.OpenAsync();
        await c.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @tenantId; EXEC {SqlCompat.SetSessionContextProcedure} N'LegalEntityIds', @le;",
            new { tenantId, le = legalEntityId.ToString() });
        return c;
    }

    /// <summary>The Worker's composition for the price activation job (system actor: user permissions always refused).</summary>
    private ServiceProvider Worker()
    {
        var s = new ServiceCollection();
        s.AddLogging();
        s.AddLandBaseData(db.Options(db.SystemConnectionString));
        s.AddSingleton<IClock, SystemClock>();
        s.AddLandBaseOutbox();
        s.AddScoped<IPermissionChecker, DenyAll>();
        s.AddProjectDirectory();
        s.AddPropertyJobs();
        s.AddSingleton<ScheduledJobRunner>();
        return s.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
    }

    private sealed class DenyAll : IPermissionChecker
    {
        public bool Has(string permissionCode) => false;
        public void Ensure(string permissionCode) => throw new ForbiddenException();
    }

    private static JsonElement Check(JsonElement gate, string level, string code) =>
        gate.GetProperty("checks").EnumerateArray().Single(c => c.GetProperty("gateLevel").GetString() == level && c.GetProperty("requirementCode").GetString() == code);

    [SkippableFact]
    public async Task Legal_dossier_opens_the_gate_and_an_approved_price_list_allows_release()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var admin = t.Admin;

        // Roles: legal clerk (enters/prepares), legal head (verifies/confirms), director (approves gate and price), project manager (prices, releases).
        var clerkRole = await RoleAsync(t, "LEGAL_CLERK", "prj.project.view", "lgl.document.view", "lgl.document.manage", "lgl.document.verify",
            "lgl.doctype.manage", "lgl.salesgate.view", "lgl.salesgate.prepare", "lgl.salesgate.submit", "doc.document.view", "doc.document.upload");
        var headRole = await RoleAsync(t, "LEGAL_HEAD", "prj.project.view", "lgl.document.view", "lgl.document.verify", "lgl.salesgate.view",
            "lgl.salesgate.confirm");
        var directorRole = await RoleAsync(t, "DIRECTOR", "prj.project.view", "lgl.salesgate.view", "lgl.salesgate.approve", "prop.pricelist.view",
            "prop.pricelist.unreleased.view", "prop.pricelist.approve");
        var pmRole = await RoleAsync(t, "PM_SALES", "prj.project.view", "prj.project.create", "prj.structure.manage", "prop.property.view",
            "prop.property.manage", "prop.propertytype.manage", "prop.pricelist.view", "prop.pricelist.unreleased.view", "prop.pricelist.manage",
            "prop.property.release");
        foreach (var (code, variant, wfType, role) in new[]
                 {
                     ("RULE_LGL", (string?)"LEGAL", "BUSINESS_RULE", t.ApproverRoleId), ("RULE_TAX", "TAX", "BUSINESS_RULE", t.ApproverRoleId),
                     ("GATE", null, "SALES_GATE", directorRole), ("PRICE", null, "PRICE_LIST", directorRole),
                 })
            await TenantScenario.Ok(admin.Post("/api/v1/wf/definitions", new { workflowCode = code, workflowName = code, documentType = wfType, variant,
                priority = 0, steps = new[] { new { stepNo = 1, stepName = "Duyệt", approvalMode = "ANY", approverType = "ROLE", approverRoleId = role } } }),
                Created);
        var clerk = await UserWithRoleAsync(t, "clerk", clerkRole);
        var head = await UserWithRoleAsync(t, "head", headRole);
        var director = await UserWithRoleAsync(t, "director", directorRole);
        var pm = await UserWithRoleAsync(t, "pm", pmRole);
        await director.StepUp(TenantScenario.NewPassword);

        // Project, tower, two apartments.
        var project = (await TenantScenario.Ok(pm.Post("/api/v1/prj/projects", new { projectCode = "GATE", projectName = "Dự án cổng",
            projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79" }), Created)).Id;
        var tower = (await TenantScenario.Ok(pm.Post($"/api/v1/prj/projects/{project}/subdivisions", new { subdivisionCode = "T1",
            subdivisionName = "Tháp 1", subdivisionType = "TOWER" }), Created)).Id;
        var type = (await TenantScenario.Ok(pm.Post("/api/v1/prop/property-types", new { typeCode = "APT", typeName = "Căn hộ", category = "APARTMENT",
            defaultAreaBasis = "NET" }), Created)).Id;
        var p1 = (await TenantScenario.Ok(pm.Post("/api/v1/prop/properties", new { projectId = project, subdivisionId = tower, propertyTypeId = type,
            propertyCode = "A-1201", floorNo = "12", unitNo = "01", netAreaM2 = 75.5m }), Created)).Id;
        var p2 = (await TenantScenario.Ok(pm.Post("/api/v1/prop/properties", new { projectId = project, subdivisionId = tower, propertyTypeId = type,
            propertyCode = "A-1202", floorNo = "12", unitNo = "02", netAreaM2 = 80m }), Created)).Id;

        // Without an approved checklist rule nothing can open (no default).
        var gate = await TenantScenario.Ok(clerk.Get($"/api/v1/lgl/subdivisions/{tower}/sales-gate"), Ok);
        Assert.False(gate.Data.GetProperty("ruleConfigured").GetBoolean());
        Assert.Equal("RULE_NOT_CONFIGURED", (await clerk.Post($"/api/v1/lgl/subdivisions/{tower}/sales-gate/sync")).ErrorCode);

        // Approved rules (maker/approver of the tenant scenario).
        var maker = await t.SignInAsync(Api, "maker");
        var approver = await t.SignInAsync(Api, "approver");
        await approver.StepUp(TenantScenario.NewPassword);
        await ApproveRuleAsync(maker, approver, t, "SAL_GATE_REQUIREMENTS", new Dictionary<string, object>
        {
            ["HOLD"] = new[] { new { code = "INVEST", name = "Chủ trương đầu tư" } },
            ["DEPOSIT"] = new[] { new { code = "BUILD", name = "Giấy phép xây dựng" } },
        });

        gate = await TenantScenario.Ok(clerk.Post($"/api/v1/lgl/subdivisions/{tower}/sales-gate/sync"), Ok);
        Assert.Equal(2, gate.Data.GetProperty("checks").GetArrayLength());
        Assert.Equal("CLOSED", gate.Data.GetProperty("readyLevel").GetString());
        var unmet = await clerk.Post("/api/v1/lgl/sales-gate-decisions", new { subdivisionId = tower, toLevel = "HOLD", reason = "Mở giữ chỗ" });
        Assert.Equal("LGL_GATE_REQUIREMENTS_UNMET", unmet.ErrorCode);

        // Legal document: stored file → DRAFT → verified by a second person → frozen.
        var docType = (await TenantScenario.Ok(clerk.Post("/api/v1/lgl/document-types", new { typeCode = "INVEST_POLICY", typeName = "Chủ trương đầu tư",
            category = "INVESTMENT" }), Created)).Id;
        var file = (await TenantScenario.Ok(clerk.Upload("/api/v1/doc/documents", "chu-truong.pdf", DocumentTests.Pdf("chu truong"),
            new Dictionary<string, string> { ["title"] = "Chủ trương đầu tư", ["category"] = "LEGAL", ["confidentiality"] = "INTERNAL" }), Created)).Id;
        var legalDoc = await TenantScenario.Ok(clerk.Post("/api/v1/lgl/legal-documents", new { projectId = project, typeId = docType,
            documentNo = "123/QĐ-UBND", issuedBy = "UBND TP.HCM", issuedDate = "2026-01-15", documentId = file }), Created);
        Assert.Equal("DRAFT", legalDoc.Data.GetProperty("status").GetString());
        var draftCheck = Check(gate.Data, "HOLD", "INVEST");
        var notVerified = await clerk.Post($"/api/v1/lgl/sales-gate-checks/{draftCheck.GetProperty("id").GetInt64()}/prepare", new { status = "SATISFIED",
            legalDocumentId = legalDoc.Id, rowVersion = draftCheck.GetProperty("rowVersion").GetString() });
        Assert.Equal("LGL_DOCUMENT_NOT_VERIFIED", notVerified.ErrorCode);
        Assert.Equal("LGL_SAME_VERIFIER", (await clerk.Post($"/api/v1/lgl/legal-documents/{legalDoc.Id}/verify",
            new { rowVersion = legalDoc.Data.GetProperty("rowVersion").GetString() })).ErrorCode);
        var verified = await TenantScenario.Ok(head.Post($"/api/v1/lgl/legal-documents/{legalDoc.Id}/verify",
            new { rowVersion = legalDoc.Data.GetProperty("rowVersion").GetString() }), Ok);
        Assert.Equal("VERIFIED", verified.Data.GetProperty("status").GetString());
        Assert.Equal("LGL_DOCUMENT_IMMUTABLE", (await clerk.Put($"/api/v1/lgl/legal-documents/{legalDoc.Id}", new { typeId = docType,
            documentNo = "999", issuedBy = "x", issuedDate = "2026-01-15", documentId = file,
            rowVersion = verified.Data.GetProperty("rowVersion").GetString() })).ErrorCode);

        // Prepare (clerk) and confirm (head, step-up) the HOLD item.
        var prepared = await TenantScenario.Ok(clerk.Post($"/api/v1/lgl/sales-gate-checks/{draftCheck.GetProperty("id").GetInt64()}/prepare",
            new { status = "SATISFIED", legalDocumentId = legalDoc.Id, rowVersion = draftCheck.GetProperty("rowVersion").GetString() }), Ok);
        Assert.Equal("NOT_CONFIRMED", prepared.Data.GetProperty("problem").GetString());
        var checkId = prepared.Id;
        Assert.Equal("FORBIDDEN", (await clerk.Post($"/api/v1/lgl/sales-gate-checks/{checkId}/confirm",
            new { rowVersion = prepared.Data.GetProperty("rowVersion").GetString() })).ErrorCode);
        Assert.Equal("STEP_UP_REQUIRED", (await head.Post($"/api/v1/lgl/sales-gate-checks/{checkId}/confirm",
            new { rowVersion = prepared.Data.GetProperty("rowVersion").GetString() })).ErrorCode);
        await head.StepUp(TenantScenario.NewPassword);
        var confirmed = await TenantScenario.Ok(head.Post($"/api/v1/lgl/sales-gate-checks/{checkId}/confirm",
            new { rowVersion = prepared.Data.GetProperty("rowVersion").GetString() }), Ok);
        Assert.True(confirmed.Data.GetProperty("problem").ValueKind == JsonValueKind.Null);
        gate = await TenantScenario.Ok(clerk.Get($"/api/v1/lgl/subdivisions/{tower}/sales-gate"), Ok);
        Assert.Equal("HOLD", gate.Data.GetProperty("readyLevel").GetString());
        Assert.Equal("LGL_GATE_REQUIREMENTS_UNMET", (await clerk.Post("/api/v1/lgl/sales-gate-decisions",
            new { subdivisionId = tower, toLevel = "DEPOSIT", reason = "Mở cọc" })).ErrorCode);

        // Decision to HOLD; the evidence changes before approval ⇒ the approval is refused; reject, confirm again, resubmit, approve.
        var decision = await TenantScenario.Ok(clerk.Post("/api/v1/lgl/sales-gate-decisions", new { subdivisionId = tower, toLevel = "HOLD",
            reason = "Đủ điều kiện giữ chỗ" }), Created);
        Assert.Equal("PENDING_APPROVAL", decision.Data.GetProperty("status").GetString());
        Assert.Equal("LGL_GATE_DECISION_PENDING", (await clerk.Post("/api/v1/lgl/sales-gate-decisions", new { subdivisionId = tower, toLevel = "HOLD",
            reason = "lần 2" })).ErrorCode);
        var reprepared = await TenantScenario.Ok(clerk.Post($"/api/v1/lgl/sales-gate-checks/{checkId}/prepare", new { status = "SATISFIED",
            legalDocumentId = legalDoc.Id, rowVersion = confirmed.Data.GetProperty("rowVersion").GetString() }), Ok);
        Assert.Equal("LGL_GATE_SNAPSHOT_STALE", (await ActAsync(director, "SALES_GATE", decision.Id, "APPROVE")).ErrorCode);
        await TenantScenario.Ok(ActAsync(director, "SALES_GATE", decision.Id, "REJECT", "Hồ sơ thay đổi"), Ok);
        await TenantScenario.Ok(head.Post($"/api/v1/lgl/sales-gate-checks/{checkId}/confirm",
            new { rowVersion = reprepared.Data.GetProperty("rowVersion").GetString() }), Ok);
        var decision2 = await TenantScenario.Ok(clerk.Post("/api/v1/lgl/sales-gate-decisions", new { subdivisionId = tower, toLevel = "HOLD",
            reason = "Đủ điều kiện giữ chỗ" }), Created);
        await TenantScenario.Ok(ActAsync(director, "SALES_GATE", decision2.Id, "APPROVE", "Đồng ý mở giữ chỗ"), Ok);
        gate = await TenantScenario.Ok(clerk.Get($"/api/v1/lgl/subdivisions/{tower}/sales-gate"), Ok);
        Assert.Equal("HOLD", gate.Data.GetProperty("currentLevel").GetString());
        var statuses = gate.Data.GetProperty("decisions").EnumerateArray().Select(d => d.GetProperty("status").GetString()).ToList();
        Assert.Equal(["APPROVED", "REJECTED"], statuses);

        // Pricing rules (no rule ⇒ no price).
        var pl = (await TenantScenario.Ok(pm.Post("/api/v1/prop/price-lists", new { projectId = project, priceListCode = "BG1",
            priceListName = "Bảng giá đợt 1" }), Created)).Id;
        var version = await TenantScenario.Ok(pm.Post($"/api/v1/prop/price-lists/{pl}/versions", new { effectiveFrom = TenantScenario.RecentInstantToday() }), Created);
        var vid = version.Id;
        var lines = new
        {
            lines = new object[]
            {
                new { propertyId = p1, unitPriceExVat = 50_000_000m, landValueDeductible = 500_000_000m },
                new { propertyId = p2, priceExVat = 4_000_000_000m },
            },
        };
        Assert.Equal("RULE_NOT_CONFIGURED", (await pm.Post($"/api/v1/prop/price-list-versions/{vid}/lines", lines)).ErrorCode);
        await ApproveRuleAsync(maker, approver, t, "TAX_VAT", new { ratePct = 10, landDeductionMethod = "PER_LINE_INPUT", invoiceTiming = "ON_COLLECTION" });
        await ApproveRuleAsync(maker, approver, t, "MAINTENANCE_FUND", new { pctOfPriceExVat = 2, collectedAtInstallment = "HANDOVER" });
        await ApproveRuleAsync(maker, approver, t, "PRICE_ROUNDING", new { currency = "VND", decimals = 0, mode = "AWAY_FROM_ZERO", level = "LINE" });

        var priced = await TenantScenario.Ok(pm.Post($"/api/v1/prop/price-list-versions/{vid}/lines", lines), Ok);
        Assert.Equal(2, priced.Data.GetProperty("lineCount").GetInt32());
        var lineRows = (await TenantScenario.Ok(pm.Get($"/api/v1/prop/price-list-versions/{vid}/lines"), Ok)).Data.EnumerateArray().ToList();
        var l1 = lineRows.Single(l => l.GetProperty("propertyId").GetInt64() == p1);
        Assert.Equal(3_775_000_000m, l1.GetProperty("priceExVat").GetDecimal());   // 50 tr × 75.5 m²
        Assert.Equal(3_275_000_000m, l1.GetProperty("vatBase").GetDecimal());
        Assert.Equal(327_500_000m, l1.GetProperty("vatAmount").GetDecimal());
        Assert.Equal(75_500_000m, l1.GetProperty("maintenanceFee").GetDecimal());
        Assert.Equal(4_178_000_000m, l1.GetProperty("totalPrice").GetDecimal());

        // Release needs READY_FOR_SALE (an active price): refused as a whole.
        var early = await pm.Post("/api/v1/prop/properties/release", new { propertyIds = new[] { p1, p2 } });
        Assert.Equal("PROP_RELEASE_FAILED", early.ErrorCode);

        var submitted = await TenantScenario.Ok(pm.Post($"/api/v1/prop/price-list-versions/{vid}/submit",
            new { rowVersion = priced.Data.GetProperty("rowVersion").GetString() }), Ok);
        Assert.Equal("PENDING_APPROVAL", submitted.Data.GetProperty("status").GetString());
        Assert.Equal("PROP_PRICELIST_NOT_DRAFT", (await pm.Post($"/api/v1/prop/price-list-versions/{vid}/lines", lines)).ErrorCode);
        long tenantId;
        await using (var s0 = new SqlConnection(db.SystemConnectionString))
        {
            await s0.OpenAsync();
            await s0.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'IsSystem', 1");
            tenantId = await s0.ExecuteScalarAsync<long>("SELECT Id FROM core.Tenant WHERE TenantCode = @Code", new { t.Code });
        }
        await using (var rt = await RuntimeAsync(tenantId, t.LegalEntityId))
        {
            var e = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync(
                "UPDATE prop.PriceListLine SET Note = N'sửa lén' WHERE PriceListVersionId = @vid;", new { vid }));
            Assert.Contains("PROP_PRICELIST_NOT_DRAFT", e.Message);
            e = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync(
                "UPDATE lgl.LegalDocument SET DocumentNo = N'sửa lén' WHERE Id = @Id;", new { legalDoc.Id }));
            Assert.Contains("LGL_DOCUMENT_IMMUTABLE", e.Message);
        }

        await TenantScenario.Ok(ActAsync(director, "PRICE_LIST", vid, "APPROVE"), Ok);
        var active = await TenantScenario.Ok(pm.Get($"/api/v1/prop/price-list-versions/{vid}"), Ok);
        Assert.Equal("ACTIVE", active.Data.GetProperty("status").GetString());
        var p1Detail = await TenantScenario.Ok(pm.Get($"/api/v1/prop/properties/{p1}"), Ok);
        Assert.Equal("READY_FOR_SALE", p1Detail.Data.GetProperty("statuses").GetProperty("sales").GetString());
        var price = await TenantScenario.Ok(pm.Get($"/api/v1/prop/properties/{p1}/price"), Ok);
        Assert.Equal(4_178_000_000m, price.Data.GetProperty("totalPrice").GetDecimal());

        // Gate HOLD + active price ⇒ release for sale.
        var released = await TenantScenario.Ok(pm.Post("/api/v1/prop/properties/release", new { propertyIds = new[] { p1, p2 }, reason = "Mở bán đợt 1" }), Ok);
        Assert.All(released.Data.EnumerateArray(), r => Assert.Equal("AVAILABLE", r.GetProperty("toStatus").GetString()));

        // Version 2 (copied from 1) takes effect in the future: approved now, activated by the Worker job at its time; version 1 is superseded.
        var v2 = await TenantScenario.Ok(pm.Post($"/api/v1/prop/price-lists/{pl}/versions", new { effectiveFrom = DateTime.UtcNow.AddSeconds(4),
            copyFromVersionId = vid }), Created);
        Assert.Equal(2, v2.Data.GetProperty("lineCount").GetInt32());
        await TenantScenario.Ok(pm.Post($"/api/v1/prop/price-list-versions/{v2.Id}/submit", new { rowVersion = v2.Data.GetProperty("rowVersion").GetString() }), Ok);
        await TenantScenario.Ok(ActAsync(director, "PRICE_LIST", v2.Id, "APPROVE"), Ok);
        Assert.Equal("APPROVED", (await TenantScenario.Ok(pm.Get($"/api/v1/prop/price-list-versions/{v2.Id}"), Ok)).Data.GetProperty("status").GetString());
        await Task.Delay(TimeSpan.FromSeconds(5));
        await using (var worker = Worker())
        {
            var summary = await worker.GetRequiredService<ScheduledJobRunner>().RunNowAsync(PriceActivationJob.JobId);
            Assert.Contains("activated=1", summary);
        }
        Assert.Equal("ACTIVE", (await TenantScenario.Ok(pm.Get($"/api/v1/prop/price-list-versions/{v2.Id}"), Ok)).Data.GetProperty("status").GetString());
        var v1After = (await TenantScenario.Ok(pm.Get($"/api/v1/prop/price-list-versions/{vid}"), Ok)).Data;
        Assert.Equal("SUPERSEDED", v1After.GetProperty("status").GetString());
        Assert.NotEqual(JsonValueKind.Null, v1After.GetProperty("effectiveTo").ValueKind);

        // Closing the gate never waits for paperwork; it is still a decision approved by someone else.
        var close = await TenantScenario.Ok(clerk.Post("/api/v1/lgl/sales-gate-decisions", new { subdivisionId = tower, toLevel = "CLOSED",
            reason = "Tạm dừng" }), Created);
        await TenantScenario.Ok(ActAsync(director, "SALES_GATE", close.Id, "APPROVE"), Ok);
        await using var sys = new SqlConnection(db.SystemConnectionString);
        await sys.OpenAsync();
        await sys.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'IsSystem', 1");
        Assert.Equal("CLOSED", await sys.ExecuteScalarAsync<string>("SELECT SalesGateLevel FROM prj.Subdivision WHERE Id = @tower", new { tower }));
        Assert.Equal(2, await sys.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM core.OutboxMessage WHERE TenantId = @tenantId AND EventType = 'Subdivision.SalesGateChanged'", new { tenantId }));
        Assert.Equal(2, await sys.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM core.OutboxMessage WHERE TenantId = @tenantId AND EventType = 'PriceList.Activated'", new { tenantId }));
        Assert.True(await sys.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM core.BusinessRuleEvaluation WHERE EntityType = 'prop.PriceListVersion' AND EntityId = @vid", new { vid }) >= 3);
    }
}
