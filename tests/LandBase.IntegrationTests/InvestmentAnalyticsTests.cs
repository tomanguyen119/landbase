using System.Net;
using System.Text;

namespace LandBase.IntegrationTests;

/// <summary>
/// ADR-102 end-to-end: an investment case gets a cash-flow schedule (typed and imported), the system computes NPV / IRR / payback / break-even per
/// scenario and stores a snapshot tied to the schedule revision; a changed schedule must be recomputed before submission; approval freezes the
/// snapshot. Permission 403 without ivm.case.manage; another tenant does not see the case (RLS).
/// </summary>
public sealed partial class SalesTests
{
    [SkippableFact]
    public async Task Investment_case_cash_flow_is_computed_and_the_snapshot_is_frozen_on_approval()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, _, _, _, _, _, _, _, project, _, _, _, _, _) = await ArrangeAsync(1);
        var analystRole = await RoleAsync(t, "IVM_ANALYST", "prj.project.view", "doc.document.view", "doc.document.upload", "land.parcel.view",
            "land.parcel.manage", "ivm.case.view", "ivm.case.manage");
        var boardRole = await RoleAsync(t, "IVM_BOARD", "doc.document.view", "land.parcel.view", "ivm.case.view", "ivm.case.approve");
        var viewerRole = await RoleAsync(t, "IVM_VIEWER", "ivm.case.view");
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "IVMCASE2", workflowName = "Duyệt phương án đầu tư",
            documentType = "INVESTMENT_CASE", variant = "STANDARD", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "Hội đồng đầu tư", approvalMode = "ANY", approverType = "ROLE", approverRoleId = boardRole } } }), Created);
        var analyst = await UserWithRoleAsync(t, "ivmanalyst", analystRole);
        var board = await UserWithRoleAsync(t, "ivmboard", boardRole);
        var viewer = await UserWithRoleAsync(t, "ivmviewer", viewerRole);

        var parcel = await TenantScenario.Ok(analyst.Post("/api/v1/land/parcels", new { parcelCode = "TD-AN", parcelName = "Khu đất phân tích", projectId = project,
            province = "Hà Nội", areaM2 = 10_000m, landUsePurpose = "ODT", rowVersion = (string?)null }), Created);
        var doc = (await TenantScenario.Ok(analyst.Upload("/api/v1/doc/documents", "bckt.pdf", DocumentTests.Pdf("BCKT"),
            new Dictionary<string, string> { ["title"] = "BCKT", ["category"] = "LEGAL", ["confidentiality"] = "INTERNAL" }), Created)).Id;
        var c = await TenantScenario.Ok(analyst.Post("/api/v1/ivm/cases", new { title = "Phương án có dòng tiền", projectId = project,
            totalInvestment = 2_000_000_000m, expectedRevenue = 2_400_000_000m, expectedProfit = 400_000_000m, feasibilityDocumentId = doc,
            parcelIds = new[] { parcel.Id } }), Created);

        // ------------------------------------------------------------------ schedule
        var cf = await TenantScenario.Ok(analyst.Get($"/api/v1/ivm/cases/{c.Id}/cashflow"), Ok);
        Assert.Equal(0, cf.Data.GetProperty("revision").GetInt32());
        object L(string scenario, int period, string direction, string code, decimal amount) =>
            new { scenario, periodNo = (short)period, direction, categoryCode = code, description = (string?)null, amount };
        var lines = new[]
        {
            L("BASE", 0, "OUTFLOW", "DAT", 1_000_000_000m), L("BASE", 1, "OUTFLOW", "XAY_DUNG", 500_000_000m), L("BASE", 2, "OUTFLOW", "XAY_DUNG", 500_000_000m),
            L("BASE", 2, "INFLOW", "BAN_HANG", 1_200_000_000m), L("BASE", 3, "INFLOW", "BAN_HANG", 1_200_000_000m),
            L("PESSIMISTIC", 0, "OUTFLOW", "DAT", 1_000_000_000m), L("PESSIMISTIC", 3, "INFLOW", "BAN_HANG", 1_100_000_000m),
        };
        Assert.Equal("VALIDATION_ERROR", (await analyst.Put($"/api/v1/ivm/cases/{c.Id}/cashflow", new { periodUnit = (string?)null, discountRatePct = 10m,
            lines, rowVersion = Rv(cf) })).ErrorCode);   // periods need a unit
        Assert.Equal("FORBIDDEN", (await viewer.Put($"/api/v1/ivm/cases/{c.Id}/cashflow", new { periodUnit = "YEAR", lines, rowVersion = Rv(cf) })).ErrorCode);
        cf = await TenantScenario.Ok(analyst.Put($"/api/v1/ivm/cases/{c.Id}/cashflow", new { periodUnit = "YEAR", discountRatePct = (decimal?)null, unitsTotal = 100,
            lines, rowVersion = Rv(cf) }), Ok);
        Assert.Equal((1, 7), (cf.Data.GetProperty("revision").GetInt32(), cf.Data.GetProperty("lines").GetArrayLength()));
        Assert.Contains("DAT", cf.Data.GetProperty("unbudgetedCodes").EnumerateArray().Select(x => x.GetString()));   // no budget declares it: warning only
        // No default discount rate: computing needs the user's rate.
        Assert.Equal("IVM_ANALYTICS_INPUT_MISSING", (await analyst.Post($"/api/v1/ivm/cases/{c.Id}/analytics/compute", new { })).ErrorCode);
        cf = await TenantScenario.Ok(analyst.Put($"/api/v1/ivm/cases/{c.Id}/cashflow", new { periodUnit = "YEAR", discountRatePct = 10m, unitsTotal = 100,
            lines, rowVersion = Rv(cf) }), Ok);

        // Import reads the file back into rows (nothing stored).
        var csv = Encoding.UTF8.GetBytes("Kịch bản;Kỳ;Loại;Mã hạng mục;Số tiền\nLạc quan;2;Thu;BAN_HANG;1.500.000.000\nLạc quan;0;Chi;DAT;1.000.000.000\n");
        var imp = await TenantScenario.Ok(analyst.Upload($"/api/v1/ivm/cases/{c.Id}/cashflow/import", "dongtien.csv", csv), Ok);
        Assert.Equal(2, imp.Data.GetProperty("lines").GetArrayLength());
        Assert.Equal(0, imp.Data.GetProperty("errors").GetArrayLength());

        // ------------------------------------------------------------------ compute
        var s = await TenantScenario.Ok(analyst.Post($"/api/v1/ivm/cases/{c.Id}/analytics/compute", new { priceSteps = new[] { -10m, 10m },
            speedSteps = new[] { -20m, 20m } }), Ok);
        var res = s.Data.GetProperty("result");
        var b = res.GetProperty("scenarios")[0];
        Assert.Equal("BASE", b.GetProperty("scenario").GetString());
        Assert.Equal("OK", b.GetProperty("irrStatus").GetString());
        Assert.Equal(400_000_000m, b.GetProperty("profit").GetDecimal());
        Assert.Equal(84, b.GetProperty("breakEvenUnits").GetInt32());
        Assert.Equal(1_500_000_000m, b.GetProperty("peakFunding").GetDecimal());
        Assert.Equal(9, res.GetProperty("sensitivity").GetArrayLength());
        Assert.Equal(2, res.GetProperty("scenarios").GetArrayLength());
        Assert.True(s.Data.GetProperty("isCurrent").GetBoolean());
        Assert.False(s.Data.GetProperty("isFrozen").GetBoolean());

        // A changed schedule makes the snapshot stale: submission needs a recompute.
        cf = await TenantScenario.Ok(analyst.Get($"/api/v1/ivm/cases/{c.Id}/cashflow"), Ok);
        cf = await TenantScenario.Ok(analyst.Put($"/api/v1/ivm/cases/{c.Id}/cashflow", new { periodUnit = "YEAR", discountRatePct = 12m, unitsTotal = 100,
            lines, rowVersion = Rv(cf) }), Ok);
        c = await TenantScenario.Ok(analyst.Get($"/api/v1/ivm/cases/{c.Id}"), Ok);
        Assert.Equal("IVM_ANALYTICS_STALE", (await analyst.Post($"/api/v1/ivm/cases/{c.Id}/submit", new { rowVersion = Rv(c) })).ErrorCode);
        s = await TenantScenario.Ok(analyst.Post($"/api/v1/ivm/cases/{c.Id}/analytics/compute", new { priceSteps = new[] { 10m } }), Ok);
        var snapshotId = s.Id;
        c = await TenantScenario.Ok(analyst.Post($"/api/v1/ivm/cases/{c.Id}/submit", new { rowVersion = Rv(c) }), Ok);
        Assert.Equal("PENDING_APPROVAL", Status(c));
        cf = await TenantScenario.Ok(analyst.Get($"/api/v1/ivm/cases/{c.Id}/cashflow"), Ok);
        Assert.Equal("IVM_CASE_LOCKED", (await analyst.Put($"/api/v1/ivm/cases/{c.Id}/cashflow", new { periodUnit = "YEAR", discountRatePct = 12m,
            lines, rowVersion = Rv(cf) })).ErrorCode);
        Assert.Equal("IVM_CASE_LOCKED", (await analyst.Post($"/api/v1/ivm/cases/{c.Id}/analytics/compute", new { })).ErrorCode);

        await TenantScenario.Ok(ActAsync(board, "INVESTMENT_CASE", c.Id, "APPROVE", "Thông qua"), Ok);
        var a = await TenantScenario.Ok(viewer.Get($"/api/v1/ivm/cases/{c.Id}/analytics"), Ok);
        var approved = a.Data.GetProperty("approved");
        Assert.Equal(snapshotId, approved.GetProperty("id").GetInt64());
        Assert.True(approved.GetProperty("isFrozen").GetBoolean());
        Assert.Equal(12m, approved.GetProperty("result").GetProperty("discountRatePct").GetDecimal());
        Assert.Equal(2, a.Data.GetProperty("history").GetArrayLength());

        var cmp = await TenantScenario.Ok(viewer.Get($"/api/v1/ivm/analytics/compare?caseIds={c.Id}"), Ok);
        Assert.True(cmp.Data[0].GetProperty("frozen").GetBoolean());
        Assert.Equal("OK", cmp.Data[0].GetProperty("base").GetProperty("irrStatus").GetString());

        // RLS: another tenant does not see the case.
        var other = await TenantScenario.CreateAsync(db, Api);
        var stranger = await UserWithRoleAsync(other, "ivmstranger", await RoleAsync(other, "IVM_VIEWER", "ivm.case.view"));
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Get($"/api/v1/ivm/cases/{c.Id}/analytics")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Get($"/api/v1/ivm/cases/{c.Id}/cashflow")).Status);
    }
}
