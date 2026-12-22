using System.Text.Json;
using Dapper;

namespace LandBase.IntegrationTests;

/// <summary>
/// ADR-129 (owner's decision 22/12/2026): a workflow definition may let the maker approve their own document. Opt-in per definition, copied to the
/// request at submission, marked everywhere it happens, and the module's own check and the database guard of the document accept it only then.
/// Shown end to end on a price list version (prop.PriceListVersion: CK ApprovedBy &lt;&gt; CreatedBy / SubmittedBy, workflow PRICE_LIST).
/// </summary>
public sealed partial class SalesTests
{
    private static async Task<long> PriceVersionAsync(ApiUser maker, long priceList, long unit, int daysAhead)
    {
        var vid = (await TenantScenario.Ok(maker.Post($"/api/v1/prop/price-lists/{priceList}/versions",
            new { effectiveFrom = DateTime.UtcNow.Date.AddDays(daysAhead) }), Created)).Id;
        var priced = await TenantScenario.Ok(maker.Post($"/api/v1/prop/price-list-versions/{vid}/lines",
            new { lines = new[] { new { propertyId = unit, unitPriceExVat = 51_000_000m + daysAhead, landValueDeductible = 500_000_000m } } }), Ok);
        await TenantScenario.Ok(maker.Post($"/api/v1/prop/price-list-versions/{vid}/submit", new { rowVersion = Rv(priced) }), Ok);
        return vid;
    }

    private static object PriceDefinition(long roleId, bool allowSelfApproval, int steps = 1) => new
    {
        workflowCode = "PRICE", workflowName = "Duyệt bảng giá", documentType = "PRICE_LIST", priority = 0, allowSelfApproval,
        steps = Enumerable.Range(1, steps).Select(n => new { stepNo = n, stepName = $"Cấp {n}", approvalMode = "ANY", approverType = "ROLE", approverRoleId = roleId })
            .ToArray(),
    };

    private static async Task<List<JsonElement>> MyInboxAsync(ApiUser u) =>
        (await TenantScenario.Ok(u.Get("/api/v1/wf/tasks?box=inbox"), Ok)).Data.GetProperty("items").EnumerateArray().ToList();

    [SkippableFact]
    public async Task Self_approval_is_opt_in_per_workflow_snapshotted_at_submission_marked_and_accepted_by_the_price_list()
    {
        Skip.IfNot(db.Available, Skip_);
        var a = await ArrangeAsync(1);
        var t = a.T;
        var role = await RoleAsync(t, "SELF_PRICER", "prj.project.view", "prop.property.view", "prop.pricelist.view", "prop.pricelist.unreleased.view",
            "prop.pricelist.manage", "prop.pricelist.approve");
        var owner = await UserWithRoleAsync(t, "selfpricer", role);
        await owner.StepUp(TenantScenario.NewPassword);
        var ownerId = (await owner.Get("/api/v1/auth/me")).Data.GetProperty("userId").GetInt64();
        // New versions of the project's price list (a unit is priced by one price list only).
        var priceList = await db.AsTenantAdminAsync(a.TenantId, [t.LegalEntityId], c =>
            c.QuerySingleAsync<long>("SELECT Id FROM prop.PriceList WHERE ProjectId = @Project AND PriceListCode = 'BG1'", new { a.Project }));

        // Default (the flag omitted = false): the maker is the only holder of the role, so nobody may approve – exactly as before.
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new
        {
            workflowCode = "PRICE", workflowName = "Duyệt bảng giá", documentType = "PRICE_LIST", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "Cấp 1", approvalMode = "ANY", approverType = "ROLE", approverRoleId = role } },
        }), Created);
        var draft = (await TenantScenario.Ok(owner.Post($"/api/v1/prop/price-lists/{priceList}/versions",
            new { effectiveFrom = DateTime.UtcNow.Date.AddDays(30) }), Created)).Id;
        var priced = await TenantScenario.Ok(owner.Post($"/api/v1/prop/price-list-versions/{draft}/lines",
            new { lines = new[] { new { propertyId = a.Units[0], unitPriceExVat = 52_000_000m, landValueDeductible = 500_000_000m } } }), Ok);
        Assert.Equal("WF_NO_APPROVER", (await owner.Post($"/api/v1/prop/price-list-versions/{draft}/submit", new { rowVersion = Rv(priced) })).ErrorCode);

        // Opt-in: the maker gets the task.
        var def = await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", PriceDefinition(role, allowSelfApproval: true)), Created);
        var list = (await TenantScenario.Ok(t.Admin.Get("/api/v1/wf/definitions"), Ok)).Data.EnumerateArray().ToList();
        Assert.True(list.Single(d => d.GetProperty("id").GetInt64() == def.Id).GetProperty("allowSelfApproval").GetBoolean());
        var v1 = await PriceVersionAsync(owner, priceList, a.Units[0], 40);
        var task = Assert.Single(await MyInboxAsync(owner));
        Assert.Equal(ownerId, task.GetProperty("submittedBy").GetInt64());

        // The definition is switched off while the request is pending: the request keeps what it started with.
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", PriceDefinition(role, allowSelfApproval: false)), Created);
        await TenantScenario.Ok(ActAsync(owner, "PRICE_LIST", v1, "APPROVE", "Tự duyệt theo quy trình"), Ok);
        var instanceId = task.GetProperty("instanceId").GetInt64();
        var instance = (await TenantScenario.Ok(owner.Get($"/api/v1/wf/instances/{instanceId}"), Ok)).Data;
        Assert.Equal("APPROVED", instance.GetProperty("status").GetString());
        Assert.True(instance.GetProperty("allowSelfApproval").GetBoolean());
        var approve = instance.GetProperty("history").EnumerateArray().Single(h => h.GetProperty("action").GetString() == "APPROVE");
        Assert.True(approve.GetProperty("isSelfApproval").GetBoolean());
        Assert.False(instance.GetProperty("history").EnumerateArray().Single(h => h.GetProperty("action").GetString() == "SUBMIT")
            .GetProperty("isSelfApproval").GetBoolean());

        // The module accepted it, marked the document, and the audit log says so.
        var (approvedBy, createdBy, selfApproved, status) = await db.AsTenantAdminAsync(a.TenantId, [t.LegalEntityId], c =>
            c.QuerySingleAsync<(long, long, bool, string)>("SELECT ApprovedBy, CreatedBy, SelfApproved, Status FROM prop.PriceListVersion WHERE Id = @v1", new { v1 }));
        Assert.Equal((ownerId, ownerId, true), (approvedBy, createdBy, selfApproved));
        Assert.Equal("APPROVED", status);
        var auditJson = await db.AsTenantAdminAsync(a.TenantId, [t.LegalEntityId], c => c.QuerySingleAsync<string>("""
            SELECT TOP (1) a.AfterJson FROM core.AuditLog a JOIN wf.WorkflowTask k ON k.Id = a.EntityId
            WHERE a.EntityName = 'wf.WorkflowTask' AND a.Action = 'APPROVE' AND k.InstanceId = @instanceId ORDER BY a.Id DESC;
            """, new { instanceId }));
        Assert.Contains("\"selfApproval\":true", auditJson.Replace(" ", ""));

        // New requests follow the new version of the definition: self-approval no longer possible (nobody else holds the role).
        var draft2 = (await TenantScenario.Ok(owner.Post($"/api/v1/prop/price-lists/{priceList}/versions",
            new { effectiveFrom = DateTime.UtcNow.Date.AddDays(50) }), Created)).Id;
        var priced2 = await TenantScenario.Ok(owner.Post($"/api/v1/prop/price-list-versions/{draft2}/lines",
            new { lines = new[] { new { propertyId = a.Units[0], unitPriceExVat = 53_000_000m, landValueDeductible = 500_000_000m } } }), Ok);
        Assert.Equal("WF_NO_APPROVER", (await owner.Post($"/api/v1/prop/price-list-versions/{draft2}/submit", new { rowVersion = Rv(priced2) })).ErrorCode);

        // Still one person per level: with two levels the maker approves the first, nobody is left for the second.
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", PriceDefinition(role, allowSelfApproval: true, steps: 2)), Created);
        var v2 = await PriceVersionAsync(owner, priceList, a.Units[0], 60);
        Assert.Equal("WF_NO_APPROVER", (await ActAsync(owner, "PRICE_LIST", v2, "APPROVE")).ErrorCode);
        Assert.Equal("PENDING_APPROVAL", await db.AsTenantAdminAsync(a.TenantId, [t.LegalEntityId], c =>
            c.QuerySingleAsync<string>("SELECT Status FROM prop.PriceListVersion WHERE Id = @v2", new { v2 })));

        // The database guard: a maker-approved row must be marked (the application never writes one unmarked).
        var guard = await Assert.ThrowsAnyAsync<Microsoft.Data.SqlClient.SqlException>(() => db.AsTenantAdminAsync(a.TenantId, [t.LegalEntityId], c =>
            c.ExecuteAsync("UPDATE prop.PriceListVersion SET SelfApproved = 0 WHERE Id = @v1", new { v1 })));
        Assert.Contains("CK_prop_PriceListVersion", guard.Message);
    }
}
