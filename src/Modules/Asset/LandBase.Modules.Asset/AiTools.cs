using System.Text.Json;
using System.Text.Json.Nodes;
using LandBase.Modules.Asset.Contracts;
using LandBase.Platform.AI.Abstractions;

namespace LandBase.Modules.Asset;

/// <summary>
/// ast.asset_list – the asset register as the screen shows it (ast.asset.view, RLS by legal entity, ADR-099): code, name, category, cost,
/// acquisition date, project, location, status. Read only: the assistant never transfers, disposes or depreciates an asset.
/// </summary>
public sealed class AssetListTool(AssetService assets) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("ast.asset_list",
        "Danh sách tài sản: mã, tên, nhóm, số serial, ngày mua, nguyên giá, dự án, vị trí, trạng thái (ACTIVE / PENDING_DISPOSAL / DISPOSED). " +
        "Chỉ để xem; trợ lý không điều chuyển, thanh lý hay tính khấu hao.",
        AssetModule.Code, "QUERY", ActionLevel.L1Read, AssetPermissions.AssetView,
        AiToolOutput.ListSchema("""
            "status":{"type":"string","enum":["ACTIVE","PENDING_DISPOSAL","DISPOSED"]},"category":{"type":"string"},"projectId":{"type":"integer"},
            "search":{"type":"string"}
            """),
        ResultTrust.Trusted, DataClass.Internal);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        var limit = AiToolInput.Limit(input);
        var p = await assets.ListAsync(AiToolInput.Str(input, "status", 20), AiToolInput.Str(input, "category", 50), AiToolInput.Long(input, "projectId"), null,
            AiToolInput.Str(input, "search", 100), 1, limit, ct);
        return new AiToolResult(AiToolOutput.Page(p.Total, p.Items.Select(Summary), limit), DataClass.Internal);
    }

    internal static JsonObject Summary(AssetDto a) => new()
    {
        ["assetId"] = a.Id, ["legalEntityId"] = a.LegalEntityId, ["code"] = a.AssetCode, ["name"] = a.AssetName, ["category"] = a.Category,
        ["serialNo"] = a.SerialNo, ["acquisitionDate"] = a.AcquisitionDate.ToString("yyyy-MM-dd"), ["acquisitionCost"] = a.AcquisitionCost,
        ["projectId"] = a.ProjectId, ["location"] = a.Location, ["status"] = a.Status, ["disposalReason"] = a.DisposalReason,
    };
}

/// <summary>AI context protocol: the asset on screen.</summary>
public sealed class AssetContextResolver(AssetService assets) : AiContextResolver
{
    public override string EntityType => "ast.Asset";

    protected override async Task<AiToolResult> LoadAsync(long id, CancellationToken ct)
    {
        var a = await assets.GetAsync(id, ct);
        var o = AssetListTool.Summary(a);
        o["movements"] = new JsonArray(a.Movements.TakeLast(AiContextSummary.MaxItems).Select(m => AiToolOutput.Node(m)).ToArray());
        return new AiToolResult(o, DataClass.Internal);
    }
}
