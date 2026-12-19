using System.Text.Json;
using System.Text.Json.Nodes;
using LandBase.Modules.Legal.Contracts;
using LandBase.Platform.AI.Abstractions;

namespace LandBase.Modules.Legal;

// ADR-099 read tools of M05. Recorded legal documents and the sales gate as the screens show them (lgl.* permissions, project scope, RLS).
// Documents of a confidential type are masked by the service exactly as on screen. The assistant NEVER concludes that a project, subdivision
// or unit may be sold: the gate is confirmed by an authorised person on the sales-gate screen (ADR-012, 09 §8).

internal static class LegalAi
{
    public const string NoConclusion = "Đây là dữ liệu ghi nhận; trợ lý không kết luận đủ điều kiện mở bán / hợp pháp – việc đó do người có thẩm quyền xác nhận.";

    public static JsonObject Doc(LegalDocumentDto d) => new()
    {
        ["legalDocumentId"] = d.Id, ["projectId"] = d.ProjectId, ["subdivisionId"] = d.SubdivisionId, ["type"] = d.TypeCode, ["typeName"] = d.TypeName,
        ["category"] = d.Category, ["documentNo"] = d.DocumentNo, ["issuedBy"] = d.IssuedBy, ["issuedDate"] = d.IssuedDate.ToString("yyyy-MM-dd"),
        ["effectiveFrom"] = d.EffectiveFrom?.ToString("yyyy-MM-dd"), ["expiryDate"] = d.ExpiryDate?.ToString("yyyy-MM-dd"), ["status"] = d.Status,
        ["isExpired"] = d.IsExpired, ["daysToExpiry"] = d.DaysToExpiry, ["summary"] = d.Summary, ["masked"] = d.Masked,
    };
}

/// <summary>lgl.document_list – recorded legal documents (type, number, issuer, validity, status).</summary>
public sealed class LegalDocumentListTool(LegalDocumentService documents) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("lgl.document_list",
        "Danh sách văn bản pháp lý đã ghi nhận của dự án / phân khu: loại, số, cơ quan cấp, ngày cấp, hiệu lực, ngày hết hạn, trạng thái (DRAFT / VERIFIED / " +
        "EXPIRED / SUPERSEDED / REVOKED). Văn bản mật bị che như trên màn hình. " + LegalAi.NoConclusion,
        LegalModule.Code, "QUERY", ActionLevel.L1Read, LegalPermissions.DocumentView,
        AiToolOutput.ListSchema("""
            "projectId":{"type":"integer"},"subdivisionId":{"type":"integer"},
            "status":{"type":"string","enum":["DRAFT","VERIFIED","EXPIRED","SUPERSEDED","REVOKED"]},"search":{"type":"string"}
            """),
        ResultTrust.Untrusted, DataClass.Internal);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        var limit = AiToolInput.Limit(input);
        var p = await documents.ListAsync(new LegalDocumentListQuery(AiToolInput.Long(input, "projectId"), AiToolInput.Long(input, "subdivisionId"),
            AiToolInput.Str(input, "status", 20), null, null, AiToolInput.Str(input, "search", 100), 1, limit), ct);
        return new AiToolResult(AiToolOutput.Page(p.Total, p.Items.Select(LegalAi.Doc), limit), DataClass.Internal);
    }
}

/// <summary>lgl.deadline_list – legal documents expiring within N days (or already expired), soonest first.</summary>
public sealed class LegalDeadlineListTool(LegalDocumentService documents) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("lgl.deadline_list",
        "Văn bản pháp lý sắp hết hạn trong N ngày tới (mặc định 90, tối đa 365) hoặc đã hết hạn, sắp xếp theo ngày hết hạn. " + LegalAi.NoConclusion,
        LegalModule.Code, "QUERY", ActionLevel.L1Read, LegalPermissions.DocumentView,
        AiToolOutput.ListSchema("""
            "projectId":{"type":"integer"},"withinDays":{"type":"integer","description":"Số ngày tới, mặc định 90"}
            """),
        ResultTrust.Untrusted, DataClass.Internal);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        var limit = AiToolInput.Limit(input);
        var days = (int)Math.Min(AiToolInput.Long(input, "withinDays") ?? 90, 365);
        var p = await documents.ListAsync(new LegalDocumentListQuery(AiToolInput.Long(input, "projectId"), null, null, null, days, null, 1,
            AiToolOutput.MaxRows), ct);
        var rows = p.Items.Where(d => d.ExpiryDate is not null).OrderBy(d => d.ExpiryDate).Select(LegalAi.Doc).ToList();
        return new AiToolResult(AiToolOutput.Page(p.Total, rows, limit), DataClass.Internal);
    }
}

/// <summary>lgl.sales_gate_overview – the sales gate of a subdivision as recorded: current level, checklist items and gaps, pending decision.</summary>
public sealed class SalesGateOverviewTool(SalesGateService gates) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("lgl.sales_gate_overview",
        "Trạng thái cổng mở bán của một phân khu theo dữ liệu đã ghi nhận: mức hiện tại, quy tắc đã duyệt có hay chưa, từng hạng mục hồ sơ và tình trạng, " +
        "hạng mục còn thiếu theo quy tắc, đề nghị chuyển mức đang chờ duyệt. Hoặc theo dự án: các đề nghị chuyển mức. " + LegalAi.NoConclusion,
        LegalModule.Code, "QUERY", ActionLevel.L1Read, LegalPermissions.SalesGateView,
        AiToolInput.Schema("""{"type":"object","properties":{"subdivisionId":{"type":"integer"},"projectId":{"type":"integer"}},"additionalProperties":false}"""),
        ResultTrust.Untrusted, DataClass.Internal);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        if (AiToolInput.Long(input, "subdivisionId") is not { } subdivisionId)
        {
            var projectId = AiToolInput.Long(input, "projectId") ?? throw new ArgumentException("subdivisionId or projectId is required.");
            var decisions = await gates.ListDecisionsAsync(projectId, null, ct);
            return new AiToolResult(new JsonObject
            {
                ["note"] = LegalAi.NoConclusion,
                ["decisions"] = AiToolOutput.Page(decisions.Count, decisions.Select(d => AiToolOutput.Node(d)), AiToolOutput.MaxRows),
            }, DataClass.Internal);
        }
        var g = await gates.GetAsync(subdivisionId, ct);
        return new AiToolResult(new JsonObject
        {
            ["note"] = LegalAi.NoConclusion,
            ["subdivisionId"] = g.SubdivisionId, ["subdivisionCode"] = g.SubdivisionCode, ["projectId"] = g.ProjectId, ["currentLevel"] = g.CurrentLevel,
            ["ruleConfigured"] = g.RuleConfigured, ["ruleProblem"] = g.RuleProblem,
            ["recordedReadiness"] = new JsonArray(g.Levels.Select(l => (JsonNode)new JsonObject
            {
                ["level"] = l.Level, ["allRecordedItemsPresent"] = l.Ready,
                ["missing"] = new JsonArray(l.Gaps.Take(AiContextSummary.MaxItems).Select(x => (JsonNode)new JsonObject
                    { ["requirement"] = x.RequirementCode, ["reason"] = x.Reason }).ToArray()),
            }).ToArray()),
            ["checks"] = new JsonArray(g.Checks.Take(AiToolOutput.MaxRows).Select(c => (JsonNode)new JsonObject
            {
                ["level"] = c.GateLevel, ["requirement"] = c.RequirementCode, ["name"] = c.RequirementName, ["required"] = c.Required, ["status"] = c.Status,
                ["documentNo"] = c.DocumentNo, ["documentStatus"] = c.DocumentStatus, ["documentExpiryDate"] = c.DocumentExpiryDate?.ToString("yyyy-MM-dd"),
                ["problem"] = c.Problem,
            }).ToArray()),
            ["pendingDecision"] = AiToolOutput.Node(g.PendingDecision),
            ["warnings"] = new JsonArray(g.Warnings.Select(w => (JsonNode)JsonValue.Create(w)!).ToArray()),
        }, DataClass.Internal);
    }
}

/// <summary>AI context protocol: the legal document on screen.</summary>
public sealed class LegalDocumentContextResolver(LegalDocumentService documents) : AiContextResolver
{
    public override string EntityType => "lgl.LegalDocument";

    protected override async Task<AiToolResult> LoadAsync(long id, CancellationToken ct) =>
        new(LegalAi.Doc(await documents.GetAsync(id, ct)), DataClass.Internal);
}
