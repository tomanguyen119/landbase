using System.Net;

namespace LandBase.IntegrationTests;

/// <summary>
/// ADR-105 – lookups behind the searchable pickers: the cost-code lookup (code + description only) for budget people and the screens that carry a
/// cost code, limited to the projects in their scope; 403 without any of those permissions; another tenant sees none of it (RLS). The contract list
/// searches by contract number.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class PickerLookupTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private ApiFactory Api => db.Api;
    private static readonly HttpStatusCode Created = HttpStatusCode.Created, Ok = HttpStatusCode.OK;

    private async Task<long> RoleAsync(TenantScenario t, string code, params string[] permissions) =>
        (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/roles", new { code, name = code, permissions }), Created)).Id;

    private async Task<ApiUser> UserAsync(TenantScenario t, string name, long roleId, object scope)
    {
        var id = await TenantScenario.CreateUser(t.Admin, name, t.LegalEntityId);
        await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{id}/role-assignments", new { roleId, scope }), Created);
        await t.ApproveAllPendingAsync(t.Admin2);
        var u = await t.SignInAsync(Api, name);
        u.LegalEntityHeader = t.LegalEntityId.ToString();
        return u;
    }

    private static string[] Codes(ApiUser.Result r) => r.Data.EnumerateArray().Select(x => x.GetProperty("costCode").GetString()!).ToArray();

    [SkippableFact]
    public async Task Cost_code_lookup_is_scoped_permission_checked_and_tenant_isolated()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var le = new { v = 1, legalEntityIds = new[] { t.LegalEntityId } };
        var planner = await UserAsync(t, "pick_planner", await RoleAsync(t, "PICK_PLANNER", "prj.project.view", "prj.project.create", "bud.budget.view",
            "bud.budget.manage"), le);
        var p1 = (await TenantScenario.Ok(planner.Post("/api/v1/prj/projects", new { projectCode = "PK1", projectName = "Dự án PK 1",
            projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79" }), Created)).Id;
        var p2 = (await TenantScenario.Ok(planner.Post("/api/v1/prj/projects", new { projectCode = "PK2", projectName = "Dự án PK 2",
            projectType = "RESIDENTIAL_APARTMENT", provinceCode = "79" }), Created)).Id;
        await TenantScenario.Ok(planner.Post("/api/v1/bud/budgets", new { projectId = p1, title = "NS 1", lines = new[] {
            new { costCode = "XD.MONG", description = "Phần móng", amount = 100_000_000m }, new { costCode = "XD.THAN", description = "Phần thân", amount = 50_000_000m } } }),
            Created);
        await TenantScenario.Ok(planner.Post("/api/v1/bud/budgets", new { projectId = p2, title = "NS 2", lines = new[] {
            new { costCode = "CQ.CAYXANH", description = "Cây xanh cảnh quan", amount = 10_000_000m } } }), Created);

        // Main path: code or description contains the text; code + description only (no amounts).
        var all = await TenantScenario.Ok(planner.Get("/api/v1/bud/cost-codes"), Ok);
        Assert.Equal(["CQ.CAYXANH", "XD.MONG", "XD.THAN"], Codes(all).Order().ToArray());
        var mong = await TenantScenario.Ok(planner.Get("/api/v1/bud/cost-codes?q=móng"), Ok);
        Assert.Equal(["XD.MONG"], Codes(mong));
        Assert.False(mong.Data[0].TryGetProperty("amount", out _));
        Assert.Equal(["XD.MONG", "XD.THAN"], Codes(await TenantScenario.Ok(planner.Get($"/api/v1/bud/cost-codes?q=xd&projectId={p1}"), Ok)));

        // A payment-request author limited to project 2 sees only that project's codes.
        var clerk = await UserAsync(t, "pick_clerk", await RoleAsync(t, "PICK_CLERK", "fin.payment.request"), new { v = 1, projectIds = new[] { p2 } });
        Assert.Equal(["CQ.CAYXANH"], Codes(await TenantScenario.Ok(clerk.Get("/api/v1/bud/cost-codes"), Ok)));

        // 403 without any permission that carries a cost code.
        var outsider = await UserAsync(t, "pick_outsider", await RoleAsync(t, "PICK_OUT", "prj.project.view"), le);
        var denied = await outsider.Get("/api/v1/bud/cost-codes");
        Assert.Equal((HttpStatusCode.Forbidden, "FORBIDDEN"), (denied.Status, denied.ErrorCode));

        // Another tenant sees none of it.
        var t2 = await TenantScenario.CreateAsync(db, Api);
        var stranger = await UserAsync(t2, "pick_stranger", await RoleAsync(t2, "PICK_PLANNER", "bud.budget.view"),
            new { v = 1, legalEntityIds = new[] { t2.LegalEntityId } });
        Assert.Empty(Codes(await TenantScenario.Ok(stranger.Get("/api/v1/bud/cost-codes?q=XD"), Ok)));
    }
}
