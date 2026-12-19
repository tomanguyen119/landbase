using System.Text.Json;
using System.Text.Json.Nodes;
using LandBase.Platform.AI.Abstractions;

namespace LandBase.Modules.Land;

/// <summary>
/// land.parcel_list – land parcels as recorded (ADR-036). The legal status is what people recorded and verified; the assistant reports it as
/// such and never concludes on legal eligibility itself (09 §8, BQ-150).
/// </summary>
public sealed class ParcelListTool(ParcelService parcels) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("land.parcel_list",
        "Danh sách thửa đất đã ghi nhận: mã, tên, vị trí, diện tích, mã mục đích sử dụng, số giấy chứng nhận và tình trạng pháp lý DO NGƯỜI ghi nhận / " +
        "xác minh (UNVERIFIED, VERIFIED, DISPUTED). Trợ lý chỉ thuật lại dữ liệu, không kết luận tính pháp lý hay đủ điều kiện của thửa đất.",
        LandModule.Code, "QUERY", ActionLevel.L1Read, Contracts.LandPermissions.ParcelView,
        AiToolInput.Schema("""{"type":"object","properties":{"legalStatus":{"type":"string","enum":["UNVERIFIED","VERIFIED","DISPUTED"]},"projectId":{"type":"integer"},"search":{"type":"string"}},"additionalProperties":false}"""),
        ResultTrust.Untrusted, DataClass.Confidential);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        var list = await parcels.ListAsync(AiToolInput.Str(input, "legalStatus", 20), AiToolInput.Long(input, "projectId"), AiToolInput.Str(input, "search"), ct);
        return new AiToolResult(new JsonObject
        {
            ["total"] = list.Count, ["note"] = "Tình trạng pháp lý là dữ liệu do người ghi nhận, không phải kết luận của trợ lý.",
            ["items"] = new JsonArray(list.Take(100).Select(p => (JsonNode)new JsonObject
            {
                ["parcelId"] = p.Id, ["code"] = p.ParcelCode, ["name"] = p.ParcelName, ["projectId"] = p.ProjectId, ["province"] = p.Province,
                ["district"] = p.District, ["areaM2"] = p.AreaM2, ["landUsePurpose"] = p.LandUsePurpose, ["certificateNo"] = p.CertificateNo,
                ["recordedLegalStatus"] = p.LegalStatus, ["verifiedAt"] = p.VerifiedAt?.ToString("yyyy-MM-dd"),
            }).ToArray()),
        }, DataClass.Confidential);
    }
}

/// <summary>
/// ivm.case_analytics – computed investment metrics of a case (ADR-102): NPV, IRR (status, every root when several), MIRR, payback, break-even,
/// peak funding per scenario, from the approved (frozen) snapshot or else the latest one, with its revision and whether it is stale. The figures
/// come from the system's computation on the cash flow the user entered; the assistant reports them, never recomputes or recommends approval.
/// </summary>
public sealed class CaseAnalyticsTool(InvestmentService cases, Analytics.InvestmentAnalyticsService analytics) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("ivm.case_analytics",
        "Chỉ số đầu tư ĐÃ TÍNH của phương án (NPV, IRR kèm trạng thái OK / NO_SOLUTION / MULTIPLE, MIRR, thời gian hoàn vốn, hòa vốn, nhu cầu vốn đỉnh) " +
        "theo từng kịch bản, từ ảnh chụp kết quả đã duyệt (đóng băng) hoặc lần tính gần nhất. Không truyền caseId ⇒ danh sách phương án với chỉ số kịch bản cơ sở. " +
        "Trợ lý chỉ thuật lại số liệu hệ thống tính từ dòng tiền người lập nhập; không tự tính lại, không khuyến nghị duyệt.",
        LandModule.Code, "QUERY", ActionLevel.L1Read, Contracts.LandPermissions.CaseView,
        AiToolInput.Schema("""{"type":"object","properties":{"caseId":{"type":"integer"},"status":{"type":"string","enum":["DRAFT","PENDING_APPROVAL","APPROVED","CANCELLED"]}},"additionalProperties":false}"""),
        ResultTrust.Untrusted, DataClass.Confidential);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        const string note = "Số liệu do hệ thống tính từ dòng tiền và suất chiết khấu người lập nhập; IRR MULTIPLE nghĩa là có nhiều nghiệm – không chọn một.";
        if (AiToolInput.Long(input, "caseId") is { } id)
        {
            var a = await analytics.GetAnalyticsAsync(id, ct);
            var s = a.Approved ?? a.Latest;
            return new AiToolResult(new JsonObject
            {
                ["caseId"] = a.CaseId, ["caseNo"] = a.CaseNo, ["title"] = a.Title, ["status"] = a.Status, ["note"] = note,
                ["snapshot"] = s is null ? null : new JsonObject
                {
                    ["snapshotId"] = s.Id, ["revision"] = s.Revision, ["frozen"] = s.IsFrozen, ["stale"] = !s.IsCurrent,
                    ["computedAt"] = s.ComputedAt.ToString("yyyy-MM-dd HH:mm"), ["periodUnit"] = s.Result.PeriodUnit, ["discountRatePct"] = s.Result.DiscountRatePct,
                    ["scenarios"] = new JsonArray(s.Result.Scenarios.Select(Metrics).ToArray()),
                },
            }, DataClass.Confidential);
        }
        var list = (await cases.ListAsync(AiToolInput.Str(input, "status", 20), ct)).Take(20).Select(c => c.Id).ToList();
        var rows = list.Count == 0 ? [] : await analytics.CompareAsync(list, ct);
        return new AiToolResult(new JsonObject
        {
            ["total"] = rows.Count, ["note"] = note,
            ["items"] = new JsonArray(rows.Select(r => (JsonNode)new JsonObject
            {
                ["caseId"] = r.CaseId, ["caseNo"] = r.CaseNo, ["title"] = r.Title, ["status"] = r.Status, ["frozen"] = r.Frozen, ["stale"] = r.Stale,
                ["discountRatePct"] = r.DiscountRatePct, ["base"] = r.Base is null ? null : Metrics(r.Base),
            }).ToArray()),
        }, DataClass.Confidential);
    }

    private static JsonNode Metrics(Analytics.ScenarioMetrics m) => new JsonObject
    {
        ["scenario"] = m.Scenario, ["inflow"] = m.Inflow, ["outflow"] = m.Outflow, ["profit"] = m.Profit, ["marginPct"] = m.MarginPct, ["roiPct"] = m.RoiPct,
        ["npv"] = m.Npv, ["irrStatus"] = m.IrrStatus, ["irrAnnualPct"] = m.IrrAnnualPct,
        ["irrRootsAnnualPct"] = new JsonArray(m.IrrRootsAnnualPct.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray()), ["mirrAnnualPct"] = m.MirrAnnualPct,
        ["paybackYears"] = m.PaybackYears, ["discountedPaybackYears"] = m.DiscountedPaybackYears, ["breakEvenSellThroughPct"] = m.BreakEvenSellThroughPct,
        ["breakEvenUnits"] = m.BreakEvenUnits, ["peakFunding"] = m.PeakFunding, ["peakFundingPeriod"] = m.PeakFundingPeriod,
    };
}
