using System.Text.Json;
using System.Text.Json.Nodes;
using LandBase.Modules.Hr.Contracts;
using LandBase.Platform.AI.Abstractions;

namespace LandBase.Modules.Hr;

/// <summary>
/// hr.org_structure – the organisation chart of the requester's legal entities (hr.org.view, ADR-074, ADR-099): departments (tree, head,
/// head-count) and positions with head-count. No personal data beyond the department head's display name: no employee list, contact,
/// identity, birth date or pay (pay is out of scope, BQ-164).
/// </summary>
public sealed class OrgStructureTool(OrgService org) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("hr.org_structure",
        "Cơ cấu tổ chức: phòng ban theo pháp nhân (mã, tên, phòng ban cha, trưởng phòng, số nhân viên, đang hoạt động) và chức danh (số người giữ). " +
        "Không có danh sách nhân viên hay thông tin cá nhân.",
        HrModule.Code, "QUERY", ActionLevel.L1Read, HrPermissions.OrgView,
        AiToolOutput.ListSchema("""
            "legalEntityId":{"type":"integer"},"includeInactive":{"type":"boolean"}
            """),
        ResultTrust.Trusted, DataClass.Internal);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        var limit = AiToolInput.Limit(input, AiToolOutput.MaxRows);
        var inactive = AiToolInput.Bool(input, "includeInactive") ?? false;
        var departments = (await org.ListDepartmentsAsync(AiToolInput.Long(input, "legalEntityId"), ct)).Where(d => inactive || d.IsActive).ToList();
        var positions = (await org.ListPositionsAsync(ct)).Where(p => inactive || p.IsActive).ToList();
        return new AiToolResult(new JsonObject
        {
            ["departments"] = AiToolOutput.Page(departments.Count, departments.Select(d => (JsonNode)new JsonObject
            {
                ["departmentId"] = d.Id, ["legalEntityId"] = d.LegalEntityId, ["parentDepartmentId"] = d.ParentDepartmentId, ["code"] = d.DepartmentCode,
                ["name"] = d.DepartmentName, ["head"] = d.HeadName, ["employeeCount"] = d.EmployeeCount, ["isActive"] = d.IsActive,
            }), limit),
            ["positions"] = AiToolOutput.Page(positions.Count, positions.Select(p => (JsonNode)new JsonObject
            {
                ["code"] = p.PositionCode, ["name"] = p.PositionName, ["employeeCount"] = p.EmployeeCount,
            }), limit),
        }, DataClass.Internal);
    }
}
