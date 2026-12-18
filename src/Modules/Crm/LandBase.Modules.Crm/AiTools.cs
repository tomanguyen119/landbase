using System.Text.Json;
using System.Text.Json.Nodes;
using LandBase.Modules.Crm.Contracts;
using LandBase.Platform.AI.Abstractions;

namespace LandBase.Modules.Crm;

/// <summary>
/// crm.lead_list – leads the requester may see, with masked contacts only and the first-contact SLA (ADR-028). Lead names come from outside,
/// so the result is UNTRUSTED. The assistant never assigns, converts or merges a lead (BQ-30).
/// </summary>
public sealed class LeadListTool(LeadService leads) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("crm.lead_list",
        "Danh sách khách hàng tiềm năng (lead) người dùng được xem: nguồn, trạng thái, người phụ trách, hạn liên hệ lần đầu, quá hạn. " +
        "Số điện thoại / email chỉ ở dạng che. Chỉ để xem; trợ lý không phân công, không chuyển đổi, không gộp lead.",
        CrmModule.Code, "QUERY", ActionLevel.L1Read, CrmPermissions.LeadView,
        AiToolInput.Schema("""{"type":"object","properties":{"projectId":{"type":"integer"},"status":{"type":"string"},"sourceChannel":{"type":"string"},"campaignId":{"type":"integer"},"search":{"type":"string"}},"additionalProperties":false}"""),
        ResultTrust.Untrusted, DataClass.Confidential);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        var p = await leads.ListAsync(new LeadListQuery(AiToolInput.Long(input, "projectId"), AiToolInput.Str(input, "status", 20),
            AiToolInput.Str(input, "sourceChannel", 30), null, AiToolInput.Str(input, "search", 100), null, 1, 30,
            AiToolInput.Long(input, "campaignId")), ct);
        return new AiToolResult(new JsonObject
        {
            ["total"] = p.Total,
            ["items"] = new JsonArray(p.Items.Select(l => (JsonNode)new JsonObject
            {
                ["leadId"] = l.Id, ["leadCode"] = l.LeadCode, ["projectId"] = l.ProjectId, ["fullName"] = l.FullName, ["phoneMasked"] = l.PhoneMasked,
                ["sourceChannel"] = l.SourceChannel, ["status"] = l.Status, ["assignedUserId"] = l.AssignedUserId,
                ["firstContactDueAt"] = l.FirstContactDueAt, ["overdue"] = l.IsOverdue, ["createdAt"] = l.CreatedAt,
            }).ToArray()),
        }, DataClass.Confidential);
    }
}
