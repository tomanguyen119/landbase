using System.Text.Json;
using System.Text.Json.Nodes;
using LandBase.Platform.Abstractions;
using LandBase.Platform.AI.Abstractions;
using LandBase.SharedKernel;

namespace LandBase.Platform.Formulas;

// ADR-099 read tools over the formula engine (ADR-091/094). They call the formula screens' queries (core.formula.view; versions scoped to a
// legal entity outside the user's working context are invisible; variables guarded by an access permission are masked). The assistant explains
// a stored result – it never evaluates, confirms or retires a formula.

/// <summary>fml.formula_list – formulas with the version in force today and open drafts.</summary>
public sealed class FormulaListTool(FormulaQueries queries, IClock clock) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("fml.formula_list",
        "Danh sách công thức tính (giá, thuế, tiền đất, hoa hồng…): mã, tên, nhóm, kiểu kết quả, phiên bản đang áp dụng hôm nay, số bản nháp. " +
        "Chỉ để xem; trợ lý không tính, không xác nhận hay cho hết hiệu lực công thức.",
        "PL", "QUERY", ActionLevel.L1Read, PlatformPermissions.FormulaView,
        AiToolOutput.ListSchema("""
            "group":{"type":"string"},"search":{"type":"string"}
            """),
        ResultTrust.Trusted, DataClass.Internal);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        var limit = AiToolInput.Limit(input);
        var rows = await queries.FormulasAsync(AiToolInput.Str(input, "group", 50), AiToolInput.Str(input, "search", 100), clock.BusinessToday);
        return new AiToolResult(AiToolOutput.Page(rows.Count, rows.Select(f => (JsonNode)new JsonObject
        {
            ["formulaId"] = f.Id, ["code"] = f.Code, ["name"] = f.Name, ["group"] = f.GroupCode, ["resultType"] = f.ResultType, ["unit"] = f.Unit,
            ["isActive"] = f.IsActive, ["versionInForce"] = f.CurrentVersionNo, ["latestVersionNo"] = f.LatestVersionNo, ["drafts"] = f.DraftCount,
        }), limit), DataClass.Internal);
    }
}

/// <summary>fml.snapshot_explain – how a stored result was computed: expression, inputs (masked when guarded) and the evaluation trace.</summary>
public sealed class FormulaSnapshotExplainTool(FormulaQueries queries) : IAiTool
{
    public const int MaxTraceSteps = 40;

    public ToolDescriptor Descriptor { get; } = new("fml.snapshot_explain",
        "Giải thích một kết quả đã tính và lưu (ảnh chụp lần tính): công thức và phiên bản, ngày áp dụng, biểu thức, giá trị đầu vào (biến được bảo vệ bị che ***), " +
        "các bước tính và kết quả. Với snapshotId: chi tiết một lần tính; không có snapshotId: danh sách lần tính gần nhất theo formulaCode / sourceType / sourceId.",
        "PL", "QUERY", ActionLevel.L1Read, PlatformPermissions.FormulaView,
        AiToolOutput.ListSchema("""
            "snapshotId":{"type":"integer"},"formulaCode":{"type":"string"},"sourceType":{"type":"string"},"sourceId":{"type":"integer"}
            """),
        ResultTrust.Trusted, DataClass.Internal);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        var limit = AiToolInput.Limit(input);
        if (AiToolInput.Long(input, "snapshotId") is not { } id)
        {
            var rows = await queries.SnapshotsAsync(AiToolInput.Str(input, "formulaCode", 50), AiToolInput.Str(input, "sourceType", 50),
                AiToolInput.Long(input, "sourceId"), limit + 1);
            return new AiToolResult(AiToolOutput.Page(rows.Count, rows.Select(s => AiToolOutput.Node(s)), limit), DataClass.Internal);
        }
        var s = await queries.SnapshotAsync(id);
        return new AiToolResult(new JsonObject
        {
            ["snapshotId"] = s.Id, ["formulaCode"] = s.FormulaCode, ["versionNo"] = s.VersionNo, ["asOfDate"] = s.AsOfDate.ToString("yyyy-MM-dd"),
            ["expression"] = s.Expression, ["condition"] = s.Condition, ["resultType"] = s.ResultType, ["result"] = s.ResultValue,
            ["source"] = $"{s.SourceType}#{s.SourceId}", ["computedAt"] = s.CreatedAt,
            ["inputs"] = new JsonObject(s.Inputs.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)new JsonObject
                { ["value"] = kv.Value.Value, ["type"] = kv.Value.Type, ["origin"] = kv.Value.Origin }))),
            ["steps"] = new JsonArray(s.Trace.Take(MaxTraceSteps).Select(t => (JsonNode)new JsonObject
                { ["depth"] = t.Depth, ["formula"] = t.FormulaCode, ["text"] = t.Text, ["kind"] = t.Kind, ["value"] = t.Value }).ToArray()),
            ["traceTruncated"] = s.TraceTruncated || s.Trace.Count > MaxTraceSteps,
        }, DataClass.Internal);
    }
}
