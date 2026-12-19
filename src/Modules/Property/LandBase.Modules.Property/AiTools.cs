using System.Text.Json;
using System.Text.Json.Nodes;
using LandBase.Modules.Property.Contracts;
using LandBase.Platform.AI.Abstractions;

namespace LandBase.Modules.Property;

/// <summary>
/// prop.inventory_list – units and their recorded statuses (ADR-039). Read only. No prices: price always comes from the effective price list
/// on the screens (09 §9.2). The legal status is recorded data; the assistant never says a unit may be sold.
/// </summary>
public sealed class InventoryListTool(PropertyService properties) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("prop.inventory_list",
        "Danh sách căn / sản phẩm: mã căn, loại, tầng, hướng, số phòng ngủ, diện tích, trạng thái bán / pháp lý / xây dựng / bàn giao (dữ liệu ghi nhận). " +
        "Không có giá (giá chỉ lấy theo bảng giá hiệu lực trên màn hình). Trợ lý không kết luận căn được phép bán và không giữ căn.",
        PropertyModule.Code, "QUERY", ActionLevel.L1Read, PropertyPermissions.View,
        AiToolInput.Schema("""{"type":"object","properties":{"projectId":{"type":"integer"},"salesStatus":{"type":"string","description":"Trạng thái bán, vd AVAILABLE"},"bedrooms":{"type":"integer"},"direction":{"type":"string"},"search":{"type":"string"}},"additionalProperties":false}"""),
        ResultTrust.Trusted, DataClass.Internal);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        var status = AiToolInput.Str(input, "salesStatus", 30);
        var filters = status is null ? new Dictionary<string, string[]>() : new Dictionary<string, string[]> { [StatusDimensions.Sales] = [status] };
        var bedrooms = AiToolInput.Long(input, "bedrooms");
        var p = await properties.ListAsync(new PropertyListQuery(AiToolInput.Long(input, "projectId"), null, null, AiToolInput.Str(input, "direction", 20),
            bedrooms is null ? null : (short)bedrooms, null, null, null, AiToolInput.Str(input, "search"), filters, null, null, 1, 50), ct);
        return new AiToolResult(new JsonObject
        {
            ["total"] = p.Total,
            ["items"] = new JsonArray(p.Items.Select(x => (JsonNode)new JsonObject
            {
                ["propertyId"] = x.Id, ["code"] = x.PropertyCode, ["projectId"] = x.ProjectId, ["type"] = x.PropertyTypeCode, ["floor"] = x.FloorNo,
                ["direction"] = x.Direction, ["bedrooms"] = x.Bedrooms, ["netAreaM2"] = x.NetAreaM2, ["landAreaM2"] = x.LandAreaM2,
                ["salesStatus"] = x.Statuses.Sales, ["recordedLegalStatus"] = x.Statuses.Legal, ["constructionStatus"] = x.Statuses.Construction,
                ["handoverStatus"] = x.Statuses.Handover, ["locked"] = x.LockReason is not null,
            }).ToArray()),
        }, DataClass.Internal);
    }
}

/// <summary>
/// prop.inventory_summary – unit counts of a project by subdivision, product type and status of one dimension (sales by default), as the
/// inventory screen computes them (ADR-099). Without projectId the project open on screen is used.
/// </summary>
public sealed class InventorySummaryTool(PropertyService properties) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("prop.inventory_summary",
        "Tồn kho theo trạng thái của một dự án: số căn theo phân khu × loại sản phẩm × trạng thái (mặc định chiều bán hàng; có thể chọn LEGAL, CONSTRUCTION, " +
        "HANDOVER). Không có projectId thì dùng dự án đang mở trên màn hình. Trợ lý không kết luận căn được phép bán.",
        PropertyModule.Code, "QUERY", ActionLevel.L1Read, PropertyPermissions.View,
        AiToolOutput.ListSchema("""
            "projectId":{"type":"integer"},"dimension":{"type":"string","enum":["SALES","LEGAL","CONSTRUCTION","HANDOVER"]}
            """),
        ResultTrust.Trusted, DataClass.Internal);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        var limit = AiToolInput.Limit(input, AiToolOutput.MaxRows);
        var projectId = AiToolInput.Long(input, "projectId")
                        ?? (context.CurrentEntity is { Type: "prj.Project" } e ? e.Id : throw new ArgumentException("projectId is required."));
        var rows = await properties.SummaryAsync(projectId, AiToolInput.Str(input, "dimension", 20), ct);
        var o = AiToolOutput.Page(rows.Count, rows.Select(r => (JsonNode)new JsonObject
        {
            ["subdivision"] = r.SubdivisionCode, ["productType"] = r.PropertyTypeCode, ["status"] = r.Status, ["count"] = r.Count,
        }), limit);
        o["projectId"] = projectId;
        o["totalsByStatus"] = new JsonObject(rows.GroupBy(r => r.Status).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => KeyValuePair.Create(g.Key, (JsonNode?)g.Sum(r => r.Count))));
        return new AiToolResult(o, DataClass.Internal);
    }
}

/// <summary>
/// prop.price_list – price lists of a project and their versions (status, effective dates, totals) as the price-list screen shows them; an
/// unreleased version is masked for users without prop.pricelist.unreleased.view (ADR-099). The assistant never computes or promises a price.
/// </summary>
public sealed class PriceListTool(PriceListService prices) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("prop.price_list",
        "Bảng giá của một dự án: mã, tên, phân khu, trạng thái, phiên bản đang áp dụng; với priceListId: các phiên bản (trạng thái, hiệu lực từ / đến, " +
        "số dòng, tổng giá trị trước VAT, tổng giá) – phiên bản chưa công bố bị che như trên màn hình. Trợ lý không tự tính hay hứa giá.",
        PropertyModule.Code, "QUERY", ActionLevel.L1Read, PropertyPermissions.PriceListView,
        AiToolOutput.ListSchema("""
            "projectId":{"type":"integer"},"priceListId":{"type":"integer"}
            """),
        ResultTrust.Trusted, DataClass.Internal);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        var limit = AiToolInput.Limit(input);
        if (AiToolInput.Long(input, "priceListId") is { } listId)
        {
            var l = await prices.GetAsync(listId, ct);
            var versions = l.Versions ?? [];
            var o = AiToolOutput.Page(versions.Count, versions.Select(v => (JsonNode)new JsonObject
            {
                ["versionId"] = v.Id, ["versionNo"] = v.VersionNo, ["status"] = v.Status, ["effectiveFrom"] = v.EffectiveFrom, ["effectiveTo"] = v.EffectiveTo,
                ["lineCount"] = v.LineCount, ["totalValueExVat"] = v.TotalValueExVat, ["totalPrice"] = v.TotalPrice, ["masked"] = v.Masked,
                ["pricingNote"] = v.PricingNote,
            }), limit);
            o["priceListId"] = l.Id; o["code"] = l.PriceListCode; o["name"] = l.PriceListName; o["activeVersionNo"] = l.ActiveVersionNo;
            return new AiToolResult(o, DataClass.Internal);
        }
        var projectId = AiToolInput.Long(input, "projectId")
                        ?? (context.CurrentEntity is { Type: "prj.Project" } e ? e.Id : throw new ArgumentException("projectId or priceListId is required."));
        var lists = await prices.ListAsync(projectId, ct);
        return new AiToolResult(AiToolOutput.Page(lists.Count, lists.Select(l => (JsonNode)new JsonObject
        {
            ["priceListId"] = l.Id, ["code"] = l.PriceListCode, ["name"] = l.PriceListName, ["subdivisionId"] = l.SubdivisionId, ["status"] = l.Status,
            ["activeVersionNo"] = l.ActiveVersionNo, ["currency"] = l.CurrencyCode,
        }), limit), DataClass.Internal);
    }
}

/// <summary>AI context protocol: the unit on screen (recorded statuses, no price).</summary>
public sealed class PropertyContextResolver(PropertyService properties) : AiContextResolver
{
    public override string EntityType => "prop.Property";

    protected override async Task<AiToolResult> LoadAsync(long id, CancellationToken ct) =>
        new(AiContextSummary.Of(await properties.GetAsync(id, ct), "attributes", "statusVersion"), DataClass.Internal);
}
