using System.Net;

namespace LandBase.IntegrationTests;

/// <summary>
/// Sprint 28 end-to-end (M03 slice 1, ADR-035): a parcel typed by one person is verified by another against the attached certificate (step-up);
/// changing verified legal data sends it back to UNVERIFIED; an investment case with figures from the feasibility study and its parcels is
/// approved in workflow INVESTMENT_CASE by someone other than the author, after which its figures are fixed.
/// </summary>
public sealed partial class SalesTests
{
    [SkippableFact]
    public async Task Parcels_are_verified_by_a_second_person_and_investment_cases_are_approved_through_workflow()
    {
        Skip.IfNot(db.Available, Skip_);
        var (t, _, _, _, _, _, _, _, project, _, _, _, _, _) = await ArrangeAsync(1);
        var analystRole = await RoleAsync(t, "LAND_ANALYST", "prj.project.view", "doc.document.view", "doc.document.upload", "land.parcel.view", "land.parcel.manage",
            "ivm.case.view", "ivm.case.manage");
        var legalRole = await RoleAsync(t, "LAND_LEGAL", "doc.document.view", "land.parcel.view", "land.parcel.verify", "ivm.case.view", "ivm.case.approve");
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "IVMCASE", workflowName = "Duyệt phương án đầu tư", documentType = "INVESTMENT_CASE",
            variant = "STANDARD", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "Hội đồng đầu tư", approvalMode = "ANY", approverType = "ROLE", approverRoleId = legalRole } } }), Created);
        var analyst = await UserWithRoleAsync(t, "landanalyst", analystRole);
        var legal = await UserWithRoleAsync(t, "landlegal", legalRole);
        await legal.StepUp(TenantScenario.NewPassword);
        string Ls(ApiUser.Result r) => r.Data.GetProperty("legalStatus").GetString()!;
        async Task<long> Upload(string title) => (await TenantScenario.Ok(analyst.Upload("/api/v1/doc/documents", $"{title}.pdf", DocumentTests.Pdf(title),
            new Dictionary<string, string> { ["title"] = title, ["category"] = "LEGAL", ["confidentiality"] = "INTERNAL" }), Created)).Id;

        var body = new { parcelCode = "TD-01", parcelName = "Khu đất phía Bắc", projectId = project, province = "Hà Nội", district = "Gia Lâm", mapSheetNo = "12",
            parcelNo = "345", areaM2 = 12_500.5m, landUsePurpose = "odt", useTerm = "50 năm", certificateNo = (string?)null, certificateDocumentId = (long?)null, rowVersion = (string?)null };
        var p = await TenantScenario.Ok(analyst.Post("/api/v1/land/parcels", body), Created);
        Assert.Equal(("UNVERIFIED", "ODT"), (Ls(p), p.Data.GetProperty("landUsePurpose").GetString()));
        Assert.Equal(HttpStatusCode.Conflict, (await analyst.Post("/api/v1/land/parcels", body)).Status);
        Assert.Equal("LAND_CERTIFICATE_REQUIRED", (await legal.Post($"/api/v1/land/parcels/{p.Id}/verify", new { rowVersion = Rv(p) })).ErrorCode);
        var cert = await Upload("GCN CS 01234");
        p = await TenantScenario.Ok(analyst.Put($"/api/v1/land/parcels/{p.Id}", body with { certificateNo = "CS 01234", certificateDocumentId = cert, rowVersion = Rv(p) }), Ok);
        Assert.Equal("FORBIDDEN", (await analyst.Post($"/api/v1/land/parcels/{p.Id}/verify", new { rowVersion = Rv(p) })).ErrorCode);
        p = await TenantScenario.Ok(legal.Post($"/api/v1/land/parcels/{p.Id}/verify", new { rowVersion = Rv(p) }), Ok);
        Assert.Equal("VERIFIED", Ls(p));
        // Descriptive change keeps the verification; a legal change resets it.
        p = await TenantScenario.Ok(analyst.Put($"/api/v1/land/parcels/{p.Id}", body with { parcelName = "Khu đất Bắc – lô A", certificateNo = "CS 01234",
            certificateDocumentId = cert, rowVersion = Rv(p) }), Ok);
        Assert.Equal("VERIFIED", Ls(p));
        p = await TenantScenario.Ok(analyst.Put($"/api/v1/land/parcels/{p.Id}", body with { areaM2 = 12_480m, certificateNo = "CS 01234", certificateDocumentId = cert,
            rowVersion = Rv(p) }), Ok);
        Assert.Equal("UNVERIFIED", Ls(p));
        p = await TenantScenario.Ok(legal.Post($"/api/v1/land/parcels/{p.Id}/verify", new { rowVersion = Rv(p) }), Ok);

        // ------------------------------------------------------------------ investment case
        var caseBody = new { title = "Phương án khu đô thị phía Bắc", projectId = project, totalInvestment = 1_200_000_000_000m, expectedRevenue = 1_650_000_000_000m,
            expectedProfit = 280_000_000_000m, irrPct = 18.5m, paybackMonths = (short)48, assumptions = "Giá bán bình quân 45 tr/m²",
            feasibilityDocumentId = (long?)null, parcelIds = new[] { p.Id }, rowVersion = (string?)null };
        var c = await TenantScenario.Ok(analyst.Post("/api/v1/ivm/cases", caseBody), Created);
        Assert.Equal("DRAFT", Status(c));
        Assert.Equal("VERIFIED", c.Data.GetProperty("parcels")[0].GetProperty("legalStatus").GetString());
        Assert.Equal("IVM_CASE_INCOMPLETE", (await analyst.Post($"/api/v1/ivm/cases/{c.Id}/submit", new { rowVersion = Rv(c) })).ErrorCode);
        c = await TenantScenario.Ok(analyst.Put($"/api/v1/ivm/cases/{c.Id}", caseBody with { feasibilityDocumentId = await Upload("BCKT khu Bac"), rowVersion = Rv(c) }), Ok);
        c = await TenantScenario.Ok(analyst.Post($"/api/v1/ivm/cases/{c.Id}/submit", new { rowVersion = Rv(c) }), Ok);
        Assert.Equal("PENDING_APPROVAL", Status(c));
        Assert.Equal("IVM_CASE_LOCKED", (await analyst.Put($"/api/v1/ivm/cases/{c.Id}", caseBody with { rowVersion = Rv(c) })).ErrorCode);
        await TenantScenario.Ok(ActAsync(legal, "INVESTMENT_CASE", c.Id, "APPROVE", "Thông qua"), Ok);
        c = await TenantScenario.Ok(analyst.Get($"/api/v1/ivm/cases/{c.Id}"), Ok);
        Assert.Equal("APPROVED", Status(c));
        Assert.Equal("INVALID_TRANSITION", (await analyst.Post($"/api/v1/ivm/cases/{c.Id}/cancel", new { rowVersion = Rv(c), reason = "Không làm nữa" })).ErrorCode);
    }
}
