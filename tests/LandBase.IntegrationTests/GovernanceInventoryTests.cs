using System.Net;
using System.Text.Json;
using Dapper;
using LandBase.Platform.Abstractions;
using Microsoft.Data.SqlClient;

namespace LandBase.IntegrationTests;

/// <summary>
/// Governance decisions on the inventory of M06:
/// LD-015 / CR-04 (audit A03-L2, test A03-T19) – unlocking a unit (LOCKED → AVAILABLE) passes the same guard as the release command: sales gate
/// ≥ HOLD (read through Legal's <c>ISalesGateEligibility</c>) and an effective approved price; otherwise 422 and the unit stays LOCKED.
/// LD-042 (CR-05) – the physical attributes of a unit with an active sales transaction (type, area, floor, direction) cannot be edited:
/// PROPERTY_LOCKED, read through the Sales contract (<c>ISalesTransactionDirectory.ActiveForPropertyAsync</c>).
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class GovernanceInventoryTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private ApiFactory Api => db.Api;
    private static readonly HttpStatusCode Created = HttpStatusCode.Created, Ok = HttpStatusCode.OK;
    private static string Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7)).ToString("yyyy-MM-dd");

    private async Task<long> RoleAsync(TenantScenario t, string code, params string[] permissions) =>
        (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/roles", new { code, name = code, permissions }), Created)).Id;

    private async Task<ApiUser> UserWithRoleAsync(TenantScenario t, string name, long roleId)
    {
        var id = await TenantScenario.CreateUser(t.Admin, name, t.LegalEntityId);
        await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{id}/role-assignments",
            new { roleId, scope = new { v = 1, legalEntityIds = new[] { t.LegalEntityId } } }), Created);
        await t.ApproveAllPendingAsync(t.Admin2);
        var u = await t.SignInAsync(Api, name);
        u.LegalEntityHeader = t.LegalEntityId.ToString();
        return u;
    }

    private async Task<long> TenantIdAsync(string code)
    {
        await using var s = new SqlConnection(db.SystemConnectionString);
        await s.OpenAsync();
        await s.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'IsSystem', 1");
        return await s.ExecuteScalarAsync<long>("SELECT Id FROM core.Tenant WHERE TenantCode = @code", new { code });
    }

    private static string Rv(ApiUser.Result r) => r.Data.GetProperty("rowVersion").GetString()!;
    private static async Task<JsonElement> Detail(ApiUser u, long id) => (await TenantScenario.Ok(u.Get($"/api/v1/prop/properties/{id}"), Ok)).Data;
    private static async Task<string> Sales(ApiUser u, long id) => (await Detail(u, id)).GetProperty("statuses").GetProperty("sales").GetString()!;
    private static async Task<string> RvOf(ApiUser u, long id) => (await Detail(u, id)).GetProperty("rowVersion").GetString()!;

    /// <summary>PUT body = the current attributes with <paramref name="changes"/> applied (camelCase keys of the property).</summary>
    private static async Task<ApiUser.Result> EditAsync(ApiUser u, long id, params (string Key, object? Value)[] changes)
    {
        var d = await Detail(u, id);
        string[] keys = ["projectId", "phaseId", "subdivisionId", "propertyCode", "propertyTypeId", "floorNo", "unitNo", "direction", "viewDescription",
            "bedrooms", "bathrooms", "netAreaM2", "grossAreaM2", "landAreaM2", "constructionAreaM2", "floorAreaM2", "priceAreaBasis", "landUseTerm",
            "landUseExpiry", "foreignBuyerEligible", "rowVersion"];
        var body = keys.Where(k => d.TryGetProperty(k, out _)).ToDictionary(k => k, k => (object?)d.GetProperty(k));
        foreach (var (k, v) in changes) body[k] = v;
        return await u.Put($"/api/v1/prop/properties/{id}", body);
    }

    private async Task SetGateAsync(long tenantId, long legalEntityId, long tower, string level) =>
        await db.AsTenantAdminAsync(tenantId, [legalEntityId], c => c.ExecuteAsync("UPDATE prj.Subdivision SET SalesGateLevel = @level WHERE Id = @tower",
            new { level, tower }));

    private static readonly string[] InventoryPermissions =
    [
        "prj.project.view", "prj.project.create", "prj.structure.manage", "prop.property.view", "prop.property.manage", "prop.propertytype.manage",
        "prop.property.lock", "prop.property.release", "prop.status.change", "prop.pricelist.view", "prop.pricelist.unreleased.view",
        "prop.pricelist.manage",
    ];

    [SkippableFact]
    public async Task LD015_unlock_passes_the_release_guard_and_LD042_physical_attributes_are_locked_while_a_deal_is_active()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var tenantId = await TenantIdAsync(t.Code);
        var directorRole = await RoleAsync(t, "GOV_DIRECTOR", "prj.project.view", "prop.pricelist.view", "prop.pricelist.unreleased.view",
            "prop.pricelist.approve");
        foreach (var (code, variant, wfType, role) in new[]
                 {
                     ("RULE_SAL", (string?)"SALES", "BUSINESS_RULE", t.ApproverRoleId), ("RULE_CRM", "CRM", "BUSINESS_RULE", t.ApproverRoleId),
                     ("RULE_COL", "COLLECTION", "BUSINESS_RULE", t.ApproverRoleId), ("RULE_TAX", "TAX", "BUSINESS_RULE", t.ApproverRoleId),
                     ("RULE_PROP", "PROPERTY", "BUSINESS_RULE", t.ApproverRoleId), ("RULE_LGL", "LEGAL", "BUSINESS_RULE", t.ApproverRoleId),
                     ("PRICE", null, "PRICE_LIST", directorRole),
                 })
            await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = code, workflowName = code, documentType = wfType, variant,
                priority = 0, steps = new[] { new { stepNo = 1, stepName = "Duyệt", approvalMode = "ANY", approverType = "ROLE", approverRoleId = role } } }),
                Created);
        var pm = await UserWithRoleAsync(t, "pm", await RoleAsync(t, "GOV_PM", InventoryPermissions));
        var director = await UserWithRoleAsync(t, "director", directorRole);
        await director.StepUp(TenantScenario.NewPassword);
        var sales = await UserWithRoleAsync(t, "sales", await RoleAsync(t, "GOV_SALES", "prj.project.view", "prop.property.view", "crm.customer.view",
            "crm.customer.create", "crm.consent.view", "crm.consent.manage", "sal.transaction.view", "sal.transaction.hold"));
        var maker = await t.SignInAsync(Api, "maker");
        var approver = await t.SignInAsync(Api, "approver");
        await approver.StepUp(TenantScenario.NewPassword);
        async Task Rule(string ruleCode, object value)
        {
            var v = await TenantScenario.Ok(maker.Post("/api/v1/core/rules/versions", new { ruleCode, scopeLegalEntityId = t.LegalEntityId, value,
                legalReference = "Quyết định nội bộ (test)", effectiveFrom = Today }), Created);
            await TenantScenario.Ok(maker.Post($"/api/v1/core/rules/versions/{v.Id}/submit"), Ok);
            await TenantScenario.Ok(approver.Post($"/api/v1/core/rules/versions/{v.Id}/approve"), Ok);
        }

        var project = (await TenantScenario.Ok(pm.Post("/api/v1/prj/projects", new { projectCode = "GOV", projectName = "Dự án quyết định quản trị",
            projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79" }), Created)).Id;
        var tower = (await TenantScenario.Ok(pm.Post($"/api/v1/prj/projects/{project}/subdivisions", new { subdivisionCode = "T1",
            subdivisionName = "Tháp 1", subdivisionType = "TOWER" }), Created)).Id;
        var type = (await TenantScenario.Ok(pm.Post("/api/v1/prop/property-types", new { typeCode = "APT", typeName = "Căn hộ", category = "APARTMENT",
            defaultAreaBasis = "NET" }), Created)).Id;
        var otherType = (await TenantScenario.Ok(pm.Post("/api/v1/prop/property-types", new { typeCode = "APT-DUP", typeName = "Căn hộ thông tầng",
            category = "APARTMENT", defaultAreaBasis = "NET" }), Created)).Id;
        var units = new List<long>();
        foreach (var no in new[] { "01", "02", "03" })
            units.Add((await TenantScenario.Ok(pm.Post("/api/v1/prop/properties", new { projectId = project, subdivisionId = tower, propertyTypeId = type,
                propertyCode = $"G-07{no}", floorNo = "7", unitNo = no, direction = "SE", netAreaM2 = 75m }), Created)).Id);
        var (unlocked, deal, unpriced) = (units[0], units[1], units[2]);

        // An approved, active price for two of the three units; the third is never priced.
        await Rule("TAX_VAT", new { ratePct = 10, landDeductionMethod = "PER_LINE_INPUT", invoiceTiming = "ON_COLLECTION" });
        await Rule("MAINTENANCE_FUND", new { pctOfPriceExVat = 2, collectedAtInstallment = "HANDOVER" });
        await Rule("PRICE_ROUNDING", new { currency = "VND", decimals = 0, mode = "AWAY_FROM_ZERO", level = "LINE" });
        var pl = (await TenantScenario.Ok(pm.Post("/api/v1/prop/price-lists", new { projectId = project, priceListCode = "BG1", priceListName = "Bảng giá 1" }),
            Created)).Id;
        var vid = (await TenantScenario.Ok(pm.Post($"/api/v1/prop/price-lists/{pl}/versions", new { effectiveFrom = TenantScenario.RecentInstantToday() }),
            Created)).Id;
        var priced = await TenantScenario.Ok(pm.Post($"/api/v1/prop/price-list-versions/{vid}/lines", new
        {
            lines = new[] { unlocked, deal }.Select(p => new { propertyId = p, unitPriceExVat = 60_000_000m, landValueDeductible = 600_000_000m }).ToArray(),
        }), Ok);
        await TenantScenario.Ok(pm.Post($"/api/v1/prop/price-list-versions/{vid}/submit", new { rowVersion = Rv(priced) }), Ok);
        var inbox = await TenantScenario.Ok(director.Get("/api/v1/wf/tasks?box=inbox"), Ok);
        var task = inbox.Data.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("documentType").GetString() == "PRICE_LIST");
        await TenantScenario.Ok(director.Post($"/api/v1/wf/tasks/{task.GetProperty("taskId").GetInt64()}/act", new { action = "APPROVE" }), Ok);
        await SetGateAsync(tenantId, t.LegalEntityId, tower, "HOLD");
        await TenantScenario.Ok(pm.Post("/api/v1/prop/properties/release", new { propertyIds = new[] { unlocked, deal }, reason = "Mở bán đợt 1" }), Ok);
        Assert.Equal("PROP_RELEASE_FAILED", (await pm.Post("/api/v1/prop/properties/release", new { propertyIds = new[] { unpriced }, reason = "Mở bán" })).ErrorCode);
        // The unpriced unit reached AVAILABLE before LD-015 (e.g. a legacy import): put it there directly to exercise the unlock guard.
        await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], c => c.ExecuteAsync(
            "UPDATE prop.Property SET SalesStatus = 'AVAILABLE', StatusVersion = StatusVersion + 1 WHERE Id = @unpriced;", new { unpriced }));

        // ---- LD-015: unlock with the sales gate closed → 422 SAL_SALES_GATE_CLOSED, the unit stays LOCKED (no history, no event).
        await TenantScenario.Ok(pm.Post($"/api/v1/prop/properties/{unlocked}/lock", new { reason = "Giữ cho CĐT", rowVersion = await RvOf(pm, unlocked) }), Ok);
        await SetGateAsync(tenantId, t.LegalEntityId, tower, "CLOSED");
        var preview = await TenantScenario.Ok(pm.Post($"/api/v1/prop/properties/{unlocked}/status-changes/preview",
            new { dimension = "SALES", toStatus = "AVAILABLE", reason = "Mở lại" }), Ok);
        Assert.Equal((false, "SAL_SALES_GATE_CLOSED"), (preview.Data.GetProperty("allowed").GetBoolean(), preview.Data.GetProperty("errorCode").GetString()));
        var closed = await pm.Post($"/api/v1/prop/properties/{unlocked}/unlock", new { reason = "Mở lại", rowVersion = await RvOf(pm, unlocked) });
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "SAL_SALES_GATE_CLOSED"), (closed.Status, closed.ErrorCode));
        Assert.Equal("LOCKED", await Sales(pm, unlocked));

        // Gate open again and an active price: the unlock goes through and is in the history.
        await SetGateAsync(tenantId, t.LegalEntityId, tower, "HOLD");
        var ok = await TenantScenario.Ok(pm.Post($"/api/v1/prop/properties/{unlocked}/unlock", new { reason = "Mở lại", rowVersion = await RvOf(pm, unlocked) }), Ok);
        Assert.Equal(("LOCKED", "AVAILABLE"), (ok.Data.GetProperty("fromStatus").GetString(), ok.Data.GetProperty("toStatus").GetString()));
        var history = (await TenantScenario.Ok(pm.Get($"/api/v1/prop/properties/{unlocked}/status-history?dimension=SALES"), Ok)).Data;
        Assert.Equal(("LOCKED", "AVAILABLE"), (history[0].GetProperty("fromStatus").GetString(), history[0].GetProperty("toStatus").GetString()));

        // Unlock without an effective approved price → 422 PROP_PRICE_NOT_ACTIVE (gate open), the unit stays LOCKED.
        await TenantScenario.Ok(pm.Post($"/api/v1/prop/properties/{unpriced}/lock", new { reason = "Chờ giá", rowVersion = await RvOf(pm, unpriced) }), Ok);
        var noPrice = await pm.Post($"/api/v1/prop/properties/{unpriced}/unlock", new { reason = "Mở lại", rowVersion = await RvOf(pm, unpriced) });
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "PROP_PRICE_NOT_ACTIVE"), (noPrice.Status, noPrice.ErrorCode));
        Assert.Equal("LOCKED", await Sales(pm, unpriced));

        // ---- LD-042: a hold opens an active sales transaction on the unit.
        await Rule("SAL_HOLD_POLICY", new { durationHours = 24, maxActivePerSale = 5, allowMoney = false, queueEnabled = false, extensionHours = 12,
            maxExtensions = 1 });
        await Rule("CRM_CONSENT_PURPOSES", new { policyVersion = "2026.1", purposes = new object[]
        {
            new { code = "CONTRACT", name = "Giao kết và thực hiện hợp đồng", requiredFor = new[] { "CUSTOMER_CREATE", "LEAD_CONVERT", "TRANSACTION_CREATE" } },
        } });
        var customer = (await TenantScenario.Ok(sales.Post("/api/v1/crm/customers", new
        {
            customerType = "INDIVIDUAL", fullName = "Phạm Thị Dung", dateOfBirth = "1990-03-04", nationalityCode = "VN",
            identities = new[] { new { idType = "CCCD", idNumber = "079090000444", issuedDate = "2021-05-01", issuedPlace = "Cục CS QLHC về TTXH", isPrimary = true } },
            contactPoints = new[] { new { channel = "PHONE", value = "0912000444", isPrimary = true } },
            consents = new[] { new { purposeCode = "CONTRACT", policyVersion = "2026.1", granted = true, channel = "PAPER" } },
        }), Created)).Id;
        await TenantScenario.Ok(sales.Post("/api/v1/sal/holds", new { propertyId = deal, customerId = customer }), Created);
        Assert.Equal("HOLD", await Sales(pm, deal));

        foreach (var change in new (string, object?)[] { ("netAreaM2", 80m), ("floorNo", "8"), ("direction", "NW"), ("propertyTypeId", otherType),
                     ("grossAreaM2", 90m) })
        {
            var r = await EditAsync(pm, deal, change);
            Assert.True((HttpStatusCode.UnprocessableEntity, "PROPERTY_LOCKED") == (r.Status, r.ErrorCode), $"{change.Item1}: {r.Status} {r.ErrorCode}");
        }
        var d = await Detail(pm, deal);
        Assert.Equal((75m, "7", "SE", type), (d.GetProperty("netAreaM2").GetDecimal(), d.GetProperty("floorNo").GetString(), d.GetProperty("direction").GetString(),
            d.GetProperty("propertyTypeId").GetInt64()));
        // A descriptive attribute is not part of what the deal captured: it can still be edited.
        await TenantScenario.Ok(EditAsync(pm, deal, ("viewDescription", "Hướng sông")), Ok);

        // The Sales contract is the source of truth: even if M06's own status lags behind (status and link cleared directly), the active
        // transaction in sal.Transaction still freezes the unit.
        await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], c => c.ExecuteAsync(
            "UPDATE prop.Property SET SalesStatus = 'AVAILABLE', ActiveTransactionId = NULL, StatusVersion = StatusVersion + 1 WHERE Id = @deal;", new { deal }));
        Assert.Equal("PROPERTY_LOCKED", (await EditAsync(pm, deal, ("netAreaM2", 80m))).ErrorCode);

        // A unit without an active transaction keeps its attributes editable.
        var edited = await TenantScenario.Ok(EditAsync(pm, unlocked, ("netAreaM2", 76.5m), ("floorNo", "8"), ("direction", "NW")), Ok);
        Assert.Equal((76.5m, "8", "NW"), (edited.Data.GetProperty("netAreaM2").GetDecimal(), edited.Data.GetProperty("floorNo").GetString(),
            edited.Data.GetProperty("direction").GetString()));

        // ---- LD-015 + ADR-115: once Legal has a requirement checklist, unlock reads the effective level (min of the approved gate and what the
        // dossier supports today). Stored gate HOLD, checklist not met → effective CLOSED → the unlock is refused.
        await Rule("SAL_GATE_REQUIREMENTS", new Dictionary<string, object>
        {
            ["HOLD"] = new object[] { new { code = "INVEST", name = "Chủ trương đầu tư", kind = "LEGAL_MANDATORY" } },
        });
        await TenantScenario.Ok(pm.Post($"/api/v1/prop/properties/{unlocked}/lock", new { reason = "Giữ lại", rowVersion = await RvOf(pm, unlocked) }), Ok);
        var lapsed = await pm.Post($"/api/v1/prop/properties/{unlocked}/unlock", new { reason = "Mở lại", rowVersion = await RvOf(pm, unlocked) });
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "SAL_SALES_GATE_CLOSED"), (lapsed.Status, lapsed.ErrorCode));
        Assert.Equal("LOCKED", await Sales(pm, unlocked));
    }
}
