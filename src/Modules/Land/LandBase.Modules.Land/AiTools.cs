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
