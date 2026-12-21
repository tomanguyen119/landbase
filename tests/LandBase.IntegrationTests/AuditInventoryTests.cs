using System.Net;
using System.Text.Json;
using Dapper;
using LandBase.Platform.Abstractions;
using Microsoft.Data.SqlClient;

namespace LandBase.IntegrationTests;

/// <summary>
/// Audit A03 (ADR-114) – product &amp; inventory rules of M06: illegal sales-status transitions are refused by the server, a LOCKED or SUSPENDED
/// unit cannot be held, SUSPENDED (new, additive) needs its own permission and a reason, resuming never opens a unit for sale directly (sales gate +
/// price re-checked by the release command), every change is in the status history (who / when / why), the database refuses direct writes and a
/// SUSPENDED unit without reason, and the selling price is not visible without prop.pricelist.view. Cross-module races are A09's tests.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class AuditInventoryTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private ApiFactory Api => db.Api;
    private static readonly HttpStatusCode Created = HttpStatusCode.Created, Ok = HttpStatusCode.OK;
    private static string Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7)).ToString("yyyy-MM-dd");

    private async Task<long> RoleAsync(TenantScenario t, string code, params string[] permissions) =>
        (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/roles", new { code, name = code, permissions }), Created)).Id;

    private async Task<(ApiUser User, long Id)> UserWithRoleAsync(TenantScenario t, string name, long roleId)
    {
        var id = await TenantScenario.CreateUser(t.Admin, name, t.LegalEntityId);
        await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{id}/role-assignments",
            new { roleId, scope = new { v = 1, legalEntityIds = new[] { t.LegalEntityId } } }), Created);
        await t.ApproveAllPendingAsync(t.Admin2);
        var u = await t.SignInAsync(Api, name);
        u.LegalEntityHeader = t.LegalEntityId.ToString();
        return (u, id);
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

    private static readonly string[] InventoryPermissions =
    [
        "prj.project.view", "prj.project.create", "prj.structure.manage", "prop.property.view", "prop.property.manage", "prop.propertytype.manage",
        "prop.property.lock", "prop.property.release", "prop.status.change",
    ];

    [SkippableFact]
    public async Task Audit_inventory_illegal_transitions_suspend_resume_history_and_database_guards()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var tenantId = await TenantIdAsync(t.Code);
        var (pm, _) = await UserWithRoleAsync(t, "pm", await RoleAsync(t, "INV_PM", InventoryPermissions));
        var (legal, legalId) = await UserWithRoleAsync(t, "legal", await RoleAsync(t, "INV_SUSPEND", "prj.project.view", "prop.property.view",
            "prop.property.suspend"));

        var project = (await TenantScenario.Ok(pm.Post("/api/v1/prj/projects", new { projectCode = "INV", projectName = "Dự án quỹ căn",
            projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79" }), Created)).Id;
        var tower = (await TenantScenario.Ok(pm.Post($"/api/v1/prj/projects/{project}/subdivisions", new { subdivisionCode = "T1",
            subdivisionName = "Tháp 1", subdivisionType = "TOWER" }), Created)).Id;
        var apt = (await TenantScenario.Ok(pm.Post("/api/v1/prop/property-types", new { typeCode = "APT", typeName = "Căn hộ", category = "APARTMENT",
            defaultAreaBasis = "NET" }), Created)).Id;
        var id = (await TenantScenario.Ok(pm.Post("/api/v1/prop/properties", new { projectId = project, subdivisionId = tower, propertyTypeId = apt,
            propertyCode = "A-0101", floorNo = "1", unitNo = "01", netAreaM2 = 70m }), Created)).Id;
        Assert.Equal("NOT_RELEASED", await Sales(pm, id));

        // New categories (ADR-114): office and warehouse/factory units are not residential by default.
        foreach (var category in new[] { "OFFICE", "WAREHOUSE" })
        {
            var type = await TenantScenario.Ok(pm.Post("/api/v1/prop/property-types", new { typeCode = "T-" + category, typeName = category, category,
                defaultAreaBasis = "FLOOR" }), Created);
            Assert.False(type.Data.GetProperty("isResidential").GetBoolean());
        }

        // Illegal transitions are refused by the server, whatever the caller tries.
        var rv = await RvOf(pm, id);
        Assert.Equal("PROP_STATUS_TRANSITION_NOT_ALLOWED", (await pm.Post($"/api/v1/prop/properties/{id}/lock", new { reason = "Giữ lại", rowVersion = rv })).ErrorCode);
        await pm.StepUp(TenantScenario.NewPassword);
        foreach (var to in new[] { "AVAILABLE", "HOLD", "BOOKED", "DEPOSITED", "CONTRACT_SIGNED", "CANCELLED", "SUSPENDED" })
        {
            var r = await pm.Post($"/api/v1/prop/properties/{id}/status-changes", new { dimension = "SALES", toStatus = to, reason = "thử", rowVersion = rv });
            Assert.True(r.ErrorCode is "PROP_STATUS_TRANSITION_NOT_ALLOWED" or "FORBIDDEN" or "SAL_SALES_GATE_CLOSED" or "PROP_PRICE_NOT_ACTIVE",
                $"{to}: {r.ErrorCode}");
        }
        // SUSPENDED needs prop.property.suspend (pm has lock/status change, not suspend).
        Assert.Equal("FORBIDDEN", (await pm.Post($"/api/v1/prop/properties/{id}/suspend", new { reason = "Tranh chấp", rowVersion = rv })).ErrorCode);
        Assert.Equal("PROP_STATUS_TRANSITION_NOT_ALLOWED", (await legal.Post($"/api/v1/prop/properties/{id}/resume",
            new { reason = "Không bị tạm ngưng", rowVersion = rv })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await legal.Post($"/api/v1/prop/properties/{id}/suspend", new { reason = " ", rowVersion = rv })).ErrorCode);
        Assert.Equal(HttpStatusCode.PreconditionRequired, (await legal.Post($"/api/v1/prop/properties/{id}/suspend", new { reason = "Tranh chấp" })).Status);

        var suspended = await TenantScenario.Ok(legal.Post($"/api/v1/prop/properties/{id}/suspend",
            new { reason = "Tranh chấp ranh giới với chủ đất liền kề", rowVersion = rv }), Ok);
        Assert.Equal(("NOT_RELEASED", "SUSPENDED"), (suspended.Data.GetProperty("fromStatus").GetString(), suspended.Data.GetProperty("toStatus").GetString()));
        var d = await Detail(pm, id);
        Assert.Equal("Tranh chấp ranh giới với chủ đất liền kề", d.GetProperty("lockReason").GetString());
        Assert.Equal("CONCURRENCY_CONFLICT", (await legal.Post($"/api/v1/prop/properties/{id}/resume", new { reason = "Hết tranh chấp", rowVersion = rv })).ErrorCode);

        // While suspended: no lock, no release, no manual change to a sales status.
        rv = d.GetProperty("rowVersion").GetString()!;
        Assert.Equal("PROP_STATUS_TRANSITION_NOT_ALLOWED", (await pm.Post($"/api/v1/prop/properties/{id}/lock", new { reason = "Giữ lại", rowVersion = rv })).ErrorCode);
        Assert.Equal("PROP_STATUS_TRANSITION_NOT_ALLOWED", (await pm.Post($"/api/v1/prop/properties/{id}/status-changes",
            new { dimension = "SALES", toStatus = "AVAILABLE", reason = "Mở bán", rowVersion = rv })).ErrorCode);
        Assert.Equal("PROP_RELEASE_FAILED", (await pm.Post("/api/v1/prop/properties/release", new { propertyIds = new[] { id }, reason = "Mở bán" })).ErrorCode);

        // Inventory views know the new status (grid count, list filter, catalogue label).
        var grid = (await TenantScenario.Ok(pm.Get($"/api/v1/prop/inventory/grid?projectId={project}&colorBy=sales"), Ok)).Data;
        Assert.Equal(1, grid.GetProperty("counts").GetProperty("SUSPENDED").GetInt32());
        Assert.Equal(1, (await TenantScenario.Ok(pm.Get($"/api/v1/prop/properties?projectId={project}&salesStatus=SUSPENDED"), Ok)).Data
            .GetProperty("total").GetInt64());
        var catalog = (await TenantScenario.Ok(pm.Get("/api/v1/prop/status-catalog"), Ok)).Data;
        var salesCodes = catalog.GetProperty("dimensions").EnumerateArray().Single(x => x.GetProperty("code").GetString() == "SALES")
            .GetProperty("statuses").EnumerateArray().ToList();
        Assert.Equal("Tạm ngưng giao dịch", salesCodes.Single(x => x.GetProperty("code").GetString() == "SUSPENDED").GetProperty("labelVi").GetString());

        // The database refuses a direct write and a SUSPENDED unit without reason.
        await using (var rt = new SqlConnection(db.RuntimeConnectionString))
        {
            await rt.OpenAsync();
            await rt.ExecuteAsync($"""
                EXEC {SqlCompat.SetSessionContextProcedure} N'TenantId', @tenantId; EXEC {SqlCompat.SetSessionContextProcedure} N'LegalEntityIds', @le;
                """, new { tenantId, le = t.LegalEntityId.ToString() });
            var denied = await Assert.ThrowsAsync<SqlException>(() => rt.ExecuteAsync("UPDATE prop.Property SET SalesStatus = 'AVAILABLE' WHERE Id = @id", new { id }));
            Assert.Equal(230, denied.Number);
        }
        var noReason = await Assert.ThrowsAsync<SqlException>(() => db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], c => c.ExecuteAsync(
            "UPDATE prop.Property SET LockReason = NULL WHERE Id = @id", new { id })));
        Assert.Equal(547, noReason.Number);

        // Resume without an active price: back to NOT_RELEASED (never straight to AVAILABLE); the reason is cleared.
        var resumed = await TenantScenario.Ok(legal.Post($"/api/v1/prop/properties/{id}/resume", new { reason = "Tòa án đã giải quyết xong", rowVersion = rv }), Ok);
        Assert.Equal(("SUSPENDED", "NOT_RELEASED"), (resumed.Data.GetProperty("fromStatus").GetString(), resumed.Data.GetProperty("toStatus").GetString()));
        Assert.Equal(JsonValueKind.Null, (await Detail(pm, id)).GetProperty("lockReason").ValueKind);

        // History: who, when, why, from where – newest first.
        var history = (await TenantScenario.Ok(pm.Get($"/api/v1/prop/properties/{id}/status-history?dimension=SALES"), Ok)).Data;
        Assert.Equal(2, history.GetArrayLength());
        var (h0, h1) = (history[0], history[1]);
        Assert.Equal(("SUSPENDED", "NOT_RELEASED", "Tòa án đã giải quyết xong"), (h0.GetProperty("fromStatus").GetString(), h0.GetProperty("toStatus").GetString(),
            h0.GetProperty("reason").GetString()));
        Assert.Equal(("NOT_RELEASED", "SUSPENDED", "prop", "COMMAND", "USER", legalId), (h1.GetProperty("fromStatus").GetString(),
            h1.GetProperty("toStatus").GetString(), h1.GetProperty("sourceModule").GetString(), h1.GetProperty("triggerKind").GetString(),
            h1.GetProperty("changedByType").GetString(), h1.GetProperty("changedBy").GetInt64()));
        Assert.True(h1.GetProperty("effectiveAt").GetDateTime() > DateTime.UtcNow.AddMinutes(-10));
        Assert.True(h0.GetProperty("statusVersion").GetInt32() > h1.GetProperty("statusVersion").GetInt32());

        // Each command is also in the audit log; the status change is published for other modules (outbox).
        await using var sys = new SqlConnection(db.SystemConnectionString);
        await sys.OpenAsync();
        await sys.ExecuteAsync($"EXEC {SqlCompat.SetSessionContextProcedure} N'IsSystem', 1");
        Assert.Equal(2, await sys.ExecuteScalarAsync<int>("""
            SELECT COUNT(*) FROM core.AuditLog WHERE TenantId = @tenantId AND EntityName = 'prop.Property' AND EntityId = @id AND Action IN ('SUSPEND', 'RESUME');
            """, new { tenantId, id }));
        Assert.Equal(2, await sys.ExecuteScalarAsync<int>($"""
            SELECT COUNT(*) FROM core.OutboxMessage WHERE TenantId = @tenantId AND EventType = 'Property.StatusChanged'
              AND {SqlCompat.JsonValue("PayloadJson", "$.propertyId")} = CAST(@id AS nvarchar(20));
            """, new { tenantId, id }));
    }

    [SkippableFact]
    public async Task Audit_inventory_locked_or_suspended_units_cannot_be_held_and_price_needs_permission()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var tenantId = await TenantIdAsync(t.Code);
        var directorRole = await RoleAsync(t, "INV_DIRECTOR", "prj.project.view", "prop.pricelist.view", "prop.pricelist.unreleased.view",
            "prop.pricelist.approve");
        foreach (var (code, variant, wfType, role) in new[]
                 {
                     ("RULE_SAL", (string?)"SALES", "BUSINESS_RULE", t.ApproverRoleId), ("RULE_CRM", "CRM", "BUSINESS_RULE", t.ApproverRoleId),
                     ("RULE_COL", "COLLECTION", "BUSINESS_RULE", t.ApproverRoleId), ("RULE_TAX", "TAX", "BUSINESS_RULE", t.ApproverRoleId),
                     ("RULE_PROP", "PROPERTY", "BUSINESS_RULE", t.ApproverRoleId), ("PRICE", null, "PRICE_LIST", directorRole),
                 })
            await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = code, workflowName = code, documentType = wfType, variant,
                priority = 0, steps = new[] { new { stepNo = 1, stepName = "Duyệt", approvalMode = "ANY", approverType = "ROLE", approverRoleId = role } } }),
                Created);
        var (pm, _) = await UserWithRoleAsync(t, "pm", await RoleAsync(t, "INV_PM", [.. InventoryPermissions, "prop.property.suspend",
            "prop.pricelist.view", "prop.pricelist.unreleased.view", "prop.pricelist.manage"]));
        var (director, _) = await UserWithRoleAsync(t, "director", directorRole);
        await director.StepUp(TenantScenario.NewPassword);
        // Sales: may see the inventory and hold, but not the price lists (no prop.pricelist.view).
        var (sales, _) = await UserWithRoleAsync(t, "sales", await RoleAsync(t, "INV_SALES", "prj.project.view", "prop.property.view", "crm.customer.view",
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

        var project = (await TenantScenario.Ok(pm.Post("/api/v1/prj/projects", new { projectCode = "INV2", projectName = "Dự án quỹ căn 2",
            projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79" }), Created)).Id;
        var tower = (await TenantScenario.Ok(pm.Post($"/api/v1/prj/projects/{project}/subdivisions", new { subdivisionCode = "T1",
            subdivisionName = "Tháp 1", subdivisionType = "TOWER" }), Created)).Id;
        var type = (await TenantScenario.Ok(pm.Post("/api/v1/prop/property-types", new { typeCode = "APT", typeName = "Căn hộ", category = "APARTMENT",
            defaultAreaBasis = "NET" }), Created)).Id;
        var units = new List<long>();
        foreach (var no in new[] { "01", "02", "03" })
            units.Add((await TenantScenario.Ok(pm.Post("/api/v1/prop/properties", new { projectId = project, subdivisionId = tower, propertyTypeId = type,
                propertyCode = $"B-05{no}", floorNo = "5", unitNo = no, netAreaM2 = 80m }), Created)).Id);
        var (locked, suspended, free) = (units[0], units[1], units[2]);

        await Rule("TAX_VAT", new { ratePct = 10, landDeductionMethod = "PER_LINE_INPUT", invoiceTiming = "ON_COLLECTION" });
        await Rule("MAINTENANCE_FUND", new { pctOfPriceExVat = 2, collectedAtInstallment = "HANDOVER" });
        await Rule("PRICE_ROUNDING", new { currency = "VND", decimals = 0, mode = "AWAY_FROM_ZERO", level = "LINE" });
        var pl = (await TenantScenario.Ok(pm.Post("/api/v1/prop/price-lists", new { projectId = project, priceListCode = "BG1", priceListName = "Bảng giá 1" }),
            Created)).Id;
        var vid = (await TenantScenario.Ok(pm.Post($"/api/v1/prop/price-lists/{pl}/versions", new { effectiveFrom = TenantScenario.RecentInstantToday() }),
            Created)).Id;
        var priced = await TenantScenario.Ok(pm.Post($"/api/v1/prop/price-list-versions/{vid}/lines", new
        {
            lines = units.Select(p => new { propertyId = p, unitPriceExVat = 60_000_000m, landValueDeductible = 600_000_000m }).ToArray(),
        }), Ok);
        await TenantScenario.Ok(pm.Post($"/api/v1/prop/price-list-versions/{vid}/submit", new { rowVersion = Rv(priced) }), Ok);
        var inbox = await TenantScenario.Ok(director.Get("/api/v1/wf/tasks?box=inbox"), Ok);
        var task = inbox.Data.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("documentType").GetString() == "PRICE_LIST");
        await TenantScenario.Ok(director.Post($"/api/v1/wf/tasks/{task.GetProperty("taskId").GetInt64()}/act", new { action = "APPROVE" }), Ok);
        await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], c => c.ExecuteAsync("UPDATE prj.Subdivision SET SalesGateLevel = 'HOLD' WHERE Id = @tower",
            new { tower }));
        await TenantScenario.Ok(pm.Post("/api/v1/prop/properties/release", new { propertyIds = units, reason = "Mở bán đợt 1" }), Ok);
        foreach (var u in units) Assert.Equal("AVAILABLE", await Sales(pm, u));

        await Rule("SAL_HOLD_POLICY", new { durationHours = 24, maxActivePerSale = 5, allowMoney = false, queueEnabled = false, extensionHours = 12,
            maxExtensions = 1 });
        await Rule("CRM_CONSENT_PURPOSES", new { policyVersion = "2026.1", purposes = new object[]
        {
            new { code = "CONTRACT", name = "Giao kết và thực hiện hợp đồng", requiredFor = new[] { "CUSTOMER_CREATE", "LEAD_CONVERT", "TRANSACTION_CREATE" } },
        } });
        var customer = (await TenantScenario.Ok(sales.Post("/api/v1/crm/customers", new
        {
            customerType = "INDIVIDUAL", fullName = "Lê Văn Cường", dateOfBirth = "1988-06-07", nationalityCode = "VN",
            identities = new[] { new { idType = "CCCD", idNumber = "079088000333", issuedDate = "2021-05-01", issuedPlace = "Cục CS QLHC về TTXH", isPrimary = true } },
            contactPoints = new[] { new { channel = "PHONE", value = "0912000333", isPrimary = true } },
            consents = new[] { new { purposeCode = "CONTRACT", policyVersion = "2026.1", granted = true, channel = "PAPER" } },
        }), Created)).Id;

        // LOCKED and SUSPENDED units cannot be held (the sales module needs AVAILABLE; the status service re-checks under UPDLOCK).
        await TenantScenario.Ok(pm.Post($"/api/v1/prop/properties/{locked}/lock", new { reason = "Giữ cho khách VIP của CĐT", rowVersion = await RvOf(pm, locked) }), Ok);
        await TenantScenario.Ok(pm.Post($"/api/v1/prop/properties/{suspended}/suspend", new { reason = "Ngân hàng chưa giải chấp", rowVersion = await RvOf(pm, suspended) }), Ok);
        foreach (var u in new[] { locked, suspended })
        {
            var r = await sales.Post("/api/v1/sal/holds", new { propertyId = u, customerId = customer });
            Assert.Equal((HttpStatusCode.Conflict, "SAL_PROPERTY_NOT_AVAILABLE"), (r.Status, r.ErrorCode));
        }
        Assert.Equal("LOCKED", await Sales(pm, locked));
        Assert.Equal("SUSPENDED", await Sales(pm, suspended));
        Assert.Equal(0, (await TenantScenario.Ok(sales.Get("/api/v1/sal/holds?status=ACTIVE"), Ok)).Data.GetProperty("total").GetInt64());

        // Resume with an active price: READY_FOR_SALE – still not sellable until the release command re-checks gate and price.
        var resumed = await TenantScenario.Ok(pm.Post($"/api/v1/prop/properties/{suspended}/resume", new { reason = "Đã giải chấp",
            rowVersion = await RvOf(pm, suspended) }), Ok);
        Assert.Equal("READY_FOR_SALE", resumed.Data.GetProperty("toStatus").GetString());
        Assert.Equal("SAL_PROPERTY_NOT_AVAILABLE", (await sales.Post("/api/v1/sal/holds", new { propertyId = suspended, customerId = customer })).ErrorCode);
        await TenantScenario.Ok(pm.Post("/api/v1/prop/properties/release", new { propertyIds = new[] { suspended }, reason = "Mở bán lại" }), Ok);
        var hold = await TenantScenario.Ok(sales.Post("/api/v1/sal/holds", new { propertyId = suspended, customerId = customer }), Created);
        Assert.Equal("HOLD", await Sales(pm, suspended));

        // A unit in a transaction cannot be locked or suspended (the transaction must be released/cancelled first).
        var rv = await RvOf(pm, suspended);
        Assert.Equal("PROP_STATUS_TRANSITION_NOT_ALLOWED", (await pm.Post($"/api/v1/prop/properties/{suspended}/suspend", new { reason = "x", rowVersion = rv })).ErrorCode);
        Assert.Equal("PROP_STATUS_TRANSITION_NOT_ALLOWED", (await pm.Post($"/api/v1/prop/properties/{suspended}/lock", new { reason = "x", rowVersion = rv })).ErrorCode);
        Assert.Equal("HOLD", await Sales(pm, suspended));
        Assert.Equal("ACTIVE", hold.Data.GetProperty("status").GetString());

        // Price visibility: the property, grid and list carry no price; the selling price needs prop.pricelist.view.
        Assert.Equal("FORBIDDEN", (await sales.Get($"/api/v1/prop/properties/{free}/price")).ErrorCode);
        Assert.Equal("FORBIDDEN", (await sales.Get($"/api/v1/prop/price-lists?projectId={project}")).ErrorCode);
        Assert.Equal("FORBIDDEN", (await sales.Get($"/api/v1/prop/price-list-versions/{vid}/lines")).ErrorCode);
        var detail = await Detail(sales, free);
        var grid = (await TenantScenario.Ok(sales.Get($"/api/v1/prop/inventory/grid?projectId={project}"), Ok)).Data;
        var list = (await TenantScenario.Ok(sales.Get($"/api/v1/prop/properties?projectId={project}"), Ok)).Data;
        foreach (var json in new[] { detail.GetRawText(), grid.GetRawText(), list.GetRawText() })
            Assert.DoesNotContain("price", json.Replace("priceAreaBasis", "").Replace("\"pricesVisible\":false", ""), StringComparison.OrdinalIgnoreCase);
        Assert.False(grid.GetProperty("pricesVisible").GetBoolean());
        var price = (await TenantScenario.Ok(pm.Get($"/api/v1/prop/properties/{free}/price"), Ok)).Data;
        Assert.Equal(4_800_000_000m, price.GetProperty("priceExVat").GetDecimal());

        // V180 grid: with prop.pricelist.view each cell carries the price before VAT of the active line (the one quotations use) and its rooms.
        var pmGrid = (await TenantScenario.Ok(pm.Get($"/api/v1/prop/inventory/grid?projectId={project}"), Ok)).Data;
        Assert.True(pmGrid.GetProperty("pricesVisible").GetBoolean());
        var cells = pmGrid.GetProperty("floors").EnumerateArray().SelectMany(f => f.GetProperty("cells").EnumerateArray()).ToList();
        Assert.Equal(3, cells.Count);
        Assert.All(cells, c => Assert.Equal(4_800_000_000m, c.GetProperty("priceExVat").GetDecimal()));
        Assert.All(cells, c => Assert.Equal(tower, c.GetProperty("subdivisionId").GetInt64()));
        Assert.Empty(pmGrid.GetProperty("layouts").EnumerateObject());

        // V180 floor layout of the tower: validated (ranges must not overlap), optimistic concurrency, audited, read back by the grid; null clears it.
        var towerRv = (await TenantScenario.Ok(pm.Get($"/api/v1/prj/projects/{project}/subdivisions"), Ok)).Data.EnumerateArray()
            .Single(x => x.GetProperty("id").GetInt64() == tower).GetProperty("rowVersion").GetString();
        var bad = await pm.Put($"/api/v1/prj/projects/{project}/subdivisions/{tower}/layout", new
        {
            layout = new { wings = new[] { new { code = "A", name = "Dãy A", fromUnit = "01", toUnit = "02" }, new { code = "B", name = "Dãy B", fromUnit = "02", toUnit = "03" } } },
            rowVersion = towerRv,
        });
        Assert.Equal((HttpStatusCode.BadRequest, "VALIDATION_ERROR"), (bad.Status, bad.ErrorCode));
        Assert.Equal("FORBIDDEN", (await sales.Put($"/api/v1/prj/projects/{project}/subdivisions/{tower}/layout",
            new { layout = (object?)null, rowVersion = towerRv })).ErrorCode);
        var laid = await TenantScenario.Ok(pm.Put($"/api/v1/prj/projects/{project}/subdivisions/{tower}/layout", new
        {
            layout = new
            {
                corridorLabel = "  ",
                wings = new[] { new { code = "b", name = " Dãy B ", fromUnit = "03", toUnit = "03", note = "View nội khu" },
                                new { code = "A", name = "Dãy A", fromUnit = "01", toUnit = "02", note = "View sông" } },
            },
            rowVersion = towerRv,
        }), Ok);
        var saved = laid.Data.GetProperty("layout");
        Assert.Equal("Hành lang", saved.GetProperty("corridorLabel").GetString());
        Assert.Equal(new[] { "A", "B" }, saved.GetProperty("wings").EnumerateArray().Select(w => w.GetProperty("code").GetString()).ToArray());
        Assert.Equal("Dãy B", saved.GetProperty("wings")[1].GetProperty("name").GetString());
        var stale = await pm.Put($"/api/v1/prj/projects/{project}/subdivisions/{tower}/layout", new { layout = (object?)null, rowVersion = towerRv });
        Assert.Equal(HttpStatusCode.Conflict, stale.Status);
        var gridLayouts = (await TenantScenario.Ok(sales.Get($"/api/v1/prop/inventory/grid?projectId={project}"), Ok)).Data.GetProperty("layouts");
        Assert.Equal(2, gridLayouts.GetProperty(tower.ToString()).GetProperty("wings").GetArrayLength());
        var cleared = await TenantScenario.Ok(pm.Put($"/api/v1/prj/projects/{project}/subdivisions/{tower}/layout",
            new { layout = (object?)null, rowVersion = Rv(laid) }), Ok);
        Assert.Equal(JsonValueKind.Null, cleared.Data.GetProperty("layout").ValueKind);
        Assert.Empty((await TenantScenario.Ok(pm.Get($"/api/v1/prop/inventory/grid?projectId={project}"), Ok)).Data.GetProperty("layouts").EnumerateObject());
        Assert.Equal(2, await db.AsTenantAdminAsync(tenantId, [t.LegalEntityId], c => c.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM core.AuditLog WHERE EntityName = 'prj.Subdivision' AND EntityId = @tower AND Action = 'LAYOUT'", new { tower })));
    }
}
