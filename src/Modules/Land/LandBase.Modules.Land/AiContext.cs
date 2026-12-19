using System.Text.Json;
using System.Text.Json.Nodes;
using LandBase.Modules.Land.Contracts;
using LandBase.Platform.AI.Abstractions;

namespace LandBase.Modules.Land;

/// <summary>
/// ivm.case_list – investment cases (ADR-035, ADR-099): figures typed by the author from the feasibility study (the system does not compute
/// IRR or profit, BQ-151), with approval status. Read only; the assistant never submits or approves a case.
/// </summary>
public sealed class InvestmentCaseListTool(InvestmentService cases) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("ivm.case_list",
        "Phương án đầu tư: số, tên, dự án, tổng mức đầu tư, doanh thu dự kiến, lợi nhuận dự kiến, IRR (%), thời gian hoàn vốn (tháng), giả định, " +
        "trạng thái duyệt, các thửa đất gắn kèm. Số liệu do người lập nhập từ báo cáo khả thi – hệ thống không tự tính lại.",
        LandModule.Code, "QUERY", ActionLevel.L1Read, LandPermissions.CaseView,
        AiToolOutput.ListSchema("""
            "status":{"type":"string","enum":["DRAFT","PENDING_APPROVAL","APPROVED","CANCELLED"]}
            """),
        ResultTrust.Untrusted, DataClass.Internal);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        var limit = AiToolInput.Limit(input);
        var all = await cases.ListAsync(AiToolInput.Str(input, "status", 20), ct);
        return new AiToolResult(AiToolOutput.Page(all.Count, all.Select(Summary), limit), DataClass.Internal);
    }

    internal static JsonObject Summary(CaseDto c) => new()
    {
        ["caseId"] = c.Id, ["legalEntityId"] = c.LegalEntityId, ["caseNo"] = c.CaseNo, ["title"] = c.Title, ["projectId"] = c.ProjectId,
        ["totalInvestment"] = c.TotalInvestment, ["expectedRevenue"] = c.ExpectedRevenue, ["expectedProfit"] = c.ExpectedProfit, ["irrPct"] = c.IrrPct,
        ["paybackMonths"] = c.PaybackMonths, ["assumptions"] = c.Assumptions, ["status"] = c.Status, ["approvedAt"] = c.ApprovedAt,
        ["parcels"] = new JsonArray(c.Parcels.Take(AiContextSummary.MaxItems).Select(p => AiToolOutput.Node(p)).ToArray()),
    };
}

/// <summary>AI context protocol: the investment case on screen.</summary>
public sealed class InvestmentCaseContextResolver(InvestmentService cases) : AiContextResolver
{
    public override string EntityType => "ivm.InvestmentCase";

    protected override async Task<AiToolResult> LoadAsync(long id, CancellationToken ct) =>
        new(InvestmentCaseListTool.Summary(await cases.GetAsync(id, ct)), DataClass.Internal);
}

/// <summary>AI context protocol: the parcel on screen (recorded legal status; never a conclusion).</summary>
public sealed class ParcelContextResolver(ParcelService parcels) : AiContextResolver
{
    public override string EntityType => "land.Parcel";

    protected override async Task<AiToolResult> LoadAsync(long id, CancellationToken ct) =>
        new(AiContextSummary.Of(await parcels.GetAsync(id, ct), "certificateDocumentId", "createdBy", "verifiedBy"), DataClass.Internal);
}
