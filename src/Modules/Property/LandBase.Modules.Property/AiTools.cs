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
