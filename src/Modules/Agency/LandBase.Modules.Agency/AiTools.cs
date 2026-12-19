using System.Text.Json;
using System.Text.Json.Nodes;
using LandBase.Modules.Agency.Commission;
using LandBase.Modules.Agency.Contracts;
using LandBase.Platform.AI.Abstractions;
using LandBase.SharedKernel;

namespace LandBase.Modules.Agency;

// ADR-099 read tools of M10. Distribution contracts and commission statements as the screens show them (agy.* permissions, project scope,
// RLS by legal entity). Commission amounts are those of the statements already prepared; the assistant never computes, approves or pays one.

/// <summary>agy.agency_performance – per distribution contract: partner, project, validity, units allocated, commission statements so far.</summary>
public sealed class AgencyPerformanceTool(DistributionService distribution, CommissionStatementService statements) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("agy.agency_performance",
        "Hiệu quả đại lý theo hợp đồng phân phối: đối tác, dự án, hiệu lực, trạng thái, số căn / phân khu được phân bổ còn hiệu lực, và tổng hoa hồng " +
        "trên các bảng kê đã lập theo trạng thái (nếu người dùng được xem hoa hồng). Chỉ để xem.",
        AgencyModule.Code, "QUERY", ActionLevel.L1Read, AgencyPermissions.ContractView,
        AiToolOutput.ListSchema("""
            "partnerId":{"type":"integer"},"projectId":{"type":"integer"},"status":{"type":"string"}
            """),
        ResultTrust.Untrusted, DataClass.Internal);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        var limit = AiToolInput.Limit(input);
        var p = await distribution.ListAsync(AiToolInput.Long(input, "partnerId"), AiToolInput.Long(input, "projectId"), AiToolInput.Str(input, "status", 20),
            1, limit, ct);
        Dictionary<long, JsonObject>? commission = null;
        try
        {
            var all = await statements.ListAsync(null, null, 1, 200, ct);
            commission = all.Items.GroupBy(s => s.PartnerId).ToDictionary(g => g.Key, g => new JsonObject
            {
                ["statements"] = g.Count(),
                ["byStatus"] = new JsonObject(g.GroupBy(s => s.Status).Select(s => KeyValuePair.Create(s.Key, (JsonNode?)s.Sum(x => x.TotalAmount)))),
            });
        }
        catch (Exception ex) when (ex is ForbiddenException or AccessDeniedException) { }
        return new AiToolResult(AiToolOutput.Page(p.Total, p.Items.Select(c => (JsonNode)new JsonObject
        {
            ["agencyContractId"] = c.Id, ["contractNo"] = c.ContractNo, ["partnerId"] = c.PartnerId, ["partner"] = c.PartnerName, ["projectId"] = c.ProjectId,
            ["validFrom"] = c.ValidFrom.ToString("yyyy-MM-dd"), ["validTo"] = c.ValidTo.ToString("yyyy-MM-dd"), ["status"] = c.Status,
            ["activeAllocations"] = c.Allocations.Count(a => a.Status == "ACTIVE"), ["maxActiveHolds"] = c.MaxActiveHolds,
            ["commission"] = commission is null ? "Không có quyền xem hoa hồng." : commission.TryGetValue(c.PartnerId, out var x) ? x.DeepClone() : null,
        }), limit), DataClass.Internal);
    }
}

/// <summary>agy.commission_statement_list – commission statements (period, total, status, agency response).</summary>
public sealed class CommissionStatementListTool(CommissionStatementService statements) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("agy.commission_statement_list",
        "Bảng kê hoa hồng đại lý: số bảng kê, đối tác, kỳ, tổng tiền, số dòng, trạng thái (DRAFT / SUBMITTED / APPROVED / PAID / CANCELLED), phản hồi của đại lý. " +
        "Số tiền là số trên bảng kê đã lập; trợ lý không tính lại, không duyệt, không chi.",
        AgencyModule.Code, "QUERY", ActionLevel.L1Read, AgencyPermissions.CommissionView,
        AiToolOutput.ListSchema("""
            "partnerId":{"type":"integer"},"status":{"type":"string","enum":["DRAFT","SUBMITTED","APPROVED","PAID","CANCELLED"]}
            """),
        ResultTrust.Untrusted, DataClass.Internal);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        var limit = AiToolInput.Limit(input);
        var p = await statements.ListAsync(AiToolInput.Long(input, "partnerId"), AiToolInput.Str(input, "status", 20), 1, limit, ct);
        return new AiToolResult(AiToolOutput.Page(p.Total, p.Items.Select(s => (JsonNode)new JsonObject
        {
            ["statementId"] = s.Id, ["statementNo"] = s.StatementNo, ["partnerId"] = s.PartnerId, ["partner"] = s.PartnerName,
            ["periodFrom"] = s.PeriodFrom.ToString("yyyy-MM-dd"), ["periodTo"] = s.PeriodTo.ToString("yyyy-MM-dd"), ["totalAmount"] = s.TotalAmount,
            ["lineCount"] = s.LineCount, ["status"] = s.Status, ["agencyResponse"] = s.AgencyResponse, ["paidDate"] = s.PaidDate?.ToString("yyyy-MM-dd"),
        }), limit), DataClass.Internal);
    }
}

/// <summary>AI context protocol: the distribution contract on screen.</summary>
public sealed class AgencyContractContextResolver(DistributionService distribution) : AiContextResolver
{
    public override string EntityType => "agy.AgencyContract";

    protected override async Task<AiToolResult> LoadAsync(long id, CancellationToken ct) =>
        new(AiContextSummary.Of(await distribution.GetAsync(id, ct), "signedDocumentId", "createdBy", "commissionTermsJson"), DataClass.Internal);
}
