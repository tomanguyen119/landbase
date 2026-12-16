using System.Text.Json;
using System.Text.Json.Nodes;
using LandBase.Platform.Abstractions;
using LandBase.Platform.AI.Abstractions;
using LandBase.Platform.Documents;
using LandBase.Platform.Notifications;
using LandBase.Platform.Rules;
using LandBase.Platform.Workflow;
using LandBase.SharedKernel;

namespace LandBase.Platform.AI;

// Read tools of the platform (slice 1). Each one calls the same query service as the screens, inside the requester's scope, so the
// permission checks, the data classification filters and row-level security are those of the user. Results carry ids and facts only:
// no download links, no secrets, no other user's private data.

/// <summary>wf.my_pending_approvals – the requester's own approval inbox. Reading it does not approve anything.</summary>
public sealed class MyPendingApprovalsTool(WorkflowQueries queries, IClock clock) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("wf.my_pending_approvals",
        "Liệt kê các yêu cầu phê duyệt đang chờ chính người dùng xử lý (tiêu đề, loại chứng từ, số tiền, hạn, quá hạn hay chưa). " +
        "Chỉ để xem; trợ lý không duyệt/từ chối thay người dùng.",
        "PL", "QUERY", ActionLevel.L1Read, null,
        ToolInput.Schema("""{"type":"object","properties":{"documentType":{"type":"string","description":"Lọc theo loại chứng từ, ví dụ BUSINESS_RULE"}},"additionalProperties":false}"""),
        ResultTrust.Untrusted, DataClass.Internal);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        var page = await queries.MyTasksAsync("inbox", ToolInput.Str(input, "documentType", 50), 1, 50);
        var now = clock.UtcNow;
        return new AiToolResult(new JsonObject
        {
            ["total"] = page.Total,
            ["items"] = new JsonArray(page.Items.Select(t => (JsonNode)new JsonObject
            {
                ["taskId"] = t.TaskId, ["documentType"] = t.DocumentType, ["documentId"] = t.DocumentId, ["documentNo"] = t.DocumentNo,
                ["title"] = t.Title, ["amount"] = t.Amount, ["stepName"] = t.StepName, ["dueAt"] = t.DueAt,
                ["overdue"] = t.DueAt is { } d && d < now, ["submittedAt"] = t.SubmittedAt,
            }).ToArray()),
        }, DataClass.Internal);
    }
}

/// <summary>core.rule_overview – which business rules are configured (approved, effective on a date) and which are missing.</summary>
public sealed class RuleOverviewTool(RuleQueries queries, IClock clock) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("core.rule_overview",
        "Tra cứu quy tắc nghiệp vụ (pháp lý, thuế, kế toán, bán hàng…) đã được phê duyệt và có hiệu lực tại một ngày, và những quy tắc chưa cấu hình. " +
        "Nếu quy tắc chưa cấu hình thì phải nói rõ là chưa có, không tự đưa ra giá trị mặc định.",
        "PL", "QUERY", ActionLevel.L1Read, PlatformPermissions.RuleView,
        ToolInput.Schema("""{"type":"object","properties":{"ruleCode":{"type":"string","description":"Mã quy tắc, ví dụ PRICE_ROUNDING"},"effectiveOn":{"type":"string","description":"Ngày yyyy-MM-dd, mặc định hôm nay"}},"additionalProperties":false}"""),
        ResultTrust.Trusted, DataClass.Internal);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        var ruleCode = ToolInput.Str(input, "ruleCode", 100);
        var on = ToolInput.Date(input, "effectiveOn") ?? clock.BusinessToday;
        var definitions = (await queries.DefinitionsAsync(null, null)).Where(d => ruleCode is null || d.RuleCode == ruleCode).ToList();
        var versions = await queries.VersionsAsync(new RuleVersionFilter(ruleCode, "APPROVED", null, null, on));
        return new AiToolResult(new JsonObject
        {
            ["effectiveOn"] = on.ToString("yyyy-MM-dd"),
            ["rules"] = new JsonArray(definitions.Take(100).Select(d => (JsonNode)new JsonObject
            {
                ["ruleCode"] = d.RuleCode, ["category"] = d.Category, ["name"] = d.Name, ["description"] = d.Description,
                ["blockingWhenMissing"] = d.BlockingWhenMissing,
                ["approvedVersions"] = new JsonArray(versions.Where(v => v.RuleCode == d.RuleCode).Take(20).Select(v => (JsonNode)new JsonObject
                {
                    ["versionId"] = v.Id, ["versionNo"] = v.VersionNo, ["scopeLegalEntityId"] = v.ScopeLegalEntityId, ["scopeProjectId"] = v.ScopeProjectId,
                    ["value"] = JsonNode.Parse(v.ValueJson), ["legalReference"] = v.LegalReference,
                    ["effectiveFrom"] = v.EffectiveFrom.ToString("yyyy-MM-dd"), ["effectiveTo"] = v.EffectiveTo?.ToString("yyyy-MM-dd"),
                }).ToArray()),
            }).ToArray()),
        }, DataClass.Internal);
    }
}

/// <summary>doc.search_documents – documents the requester may read (classification filters of the document service apply).</summary>
public sealed class SearchDocumentsTool(DocumentService documents) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("doc.search_documents",
        "Tìm tài liệu (pháp lý, hợp đồng, bàn giao…) mà người dùng được xem: tiêu đề, nhóm, mức bảo mật, phiên bản hiện tại. Không trả nội dung tệp " +
        "hay đường dẫn tải; người dùng tự mở tài liệu trên màn hình Tài liệu.",
        "PL", "QUERY", ActionLevel.L1Read, PlatformPermissions.DocumentView,
        ToolInput.Schema("""{"type":"object","properties":{"search":{"type":"string","description":"Từ khóa trong tiêu đề"},"category":{"type":"string","enum":["LEGAL","CONTRACT","IDENTITY","PROPERTY","HANDOVER","TEMPLATE","FINANCE","EVIDENCE","OTHER"]}},"additionalProperties":false}"""),
        ResultTrust.Untrusted, DataClass.Internal);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        var page = await documents.ListAsync(new DocumentListQuery(ToolInput.Str(input, "category", 20), ToolInput.Str(input, "search", 200), 1, 30));
        var cls = page.Items.Any(d => d.Confidentiality is "LEGAL_CONFIDENTIAL" or "PII") ? DataClass.Confidential : DataClass.Internal;
        return new AiToolResult(new JsonObject
        {
            ["total"] = page.Total,
            ["items"] = new JsonArray(page.Items.Select(d => (JsonNode)new JsonObject
            {
                ["documentId"] = d.Id, ["legalEntityId"] = d.LegalEntityId, ["title"] = d.Title, ["category"] = d.Category,
                ["confidentiality"] = d.Confidentiality, ["currentVersionNo"] = d.CurrentVersionNo, ["status"] = d.Status, ["createdAt"] = d.CreatedAt,
            }).ToArray()),
        }, cls);
    }
}

/// <summary>core.my_notifications – the requester's own in-app notifications.</summary>
public sealed class MyNotificationsTool(NotificationInbox inbox) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("core.my_notifications",
        "Đọc các thông báo gần đây của chính người dùng (tiêu đề, nội dung ngắn, đối tượng liên quan, đã đọc hay chưa).",
        "PL", "QUERY", ActionLevel.L1Read, null,
        ToolInput.Schema("""{"type":"object","properties":{"unreadOnly":{"type":"boolean"}},"additionalProperties":false}"""),
        ResultTrust.Untrusted, DataClass.Internal);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        var (items, unread) = await inbox.ListAsync(ToolInput.Bool(input, "unreadOnly") ?? false, 20);
        return new AiToolResult(new JsonObject
        {
            ["unread"] = unread,
            ["items"] = new JsonArray(items.Select(n => (JsonNode)new JsonObject
            {
                ["id"] = n.Id, ["category"] = n.Category, ["title"] = n.Title, ["body"] = n.Body, ["entityType"] = n.EntityType,
                ["entityId"] = n.EntityId, ["createdAt"] = n.CreatedAt, ["read"] = n.ReadAt is not null,
            }).ToArray()),
        }, DataClass.Internal);
    }
}

/// <summary>context.get_current_entity – the record the user is looking at, re-read under the user's permissions (AI Context protocol).</summary>
public sealed class CurrentEntityTool(IEnumerable<IAiContextEntityResolver> resolvers) : IAiTool
{
    public ToolDescriptor Descriptor { get; } = new("context.get_current_entity",
        "Đọc tóm tắt bản ghi người dùng đang mở trên màn hình (nếu có và người dùng có quyền xem).",
        "PL", "QUERY", ActionLevel.L1Read, null,
        ToolInput.Schema("""{"type":"object","properties":{},"additionalProperties":false}"""),
        ResultTrust.Untrusted, DataClass.Internal);

    public async Task<AiToolResult> ExecuteAsync(JsonElement input, AiToolContext context, CancellationToken ct)
    {
        if (context.CurrentEntity is not { } e)
            return new AiToolResult(new JsonObject { ["entity"] = null, ["note"] = "Người dùng không mở bản ghi nào." }, DataClass.Public);
        var resolver = resolvers.LastOrDefault(r => r.EntityType == e.Type);
        var summary = resolver is null ? null : await resolver.SummaryAsync(e.Id, ct);
        return summary is null
            ? new AiToolResult(new JsonObject { ["entity"] = null, ["note"] = "Không đọc được bản ghi (không tồn tại hoặc không có quyền)." }, DataClass.Public)
            : summary with { Data = new JsonObject { ["entityType"] = e.Type, ["entityId"] = e.Id, ["summary"] = summary.Data } };
    }
}

// ------------------------------------------------------------------ context resolvers (screens that can hand their record to the assistant)

public sealed class DocumentContextResolver(DocumentService documents) : IAiContextEntityResolver
{
    public string EntityType => DocumentService.EntityName;

    public async Task<AiToolResult?> SummaryAsync(long id, CancellationToken ct)
    {
        try
        {
            var d = await documents.GetAsync(id);
            return new AiToolResult(new JsonObject
            {
                ["title"] = d.Title, ["category"] = d.Category, ["confidentiality"] = d.Confidentiality, ["description"] = d.Description,
                ["currentVersionNo"] = d.CurrentVersionNo, ["status"] = d.Status, ["createdAt"] = d.CreatedAt,
                ["versions"] = new JsonArray((d.Versions ?? []).Take(10).Select(v => (JsonNode)new JsonObject
                {
                    ["versionNo"] = v.VersionNo, ["fileName"] = v.FileName, ["fileSize"] = v.FileSize, ["scanStatus"] = v.ScanStatus,
                    ["changeNote"] = v.ChangeNote, ["createdAt"] = v.CreatedAt,
                }).ToArray()),
            }, d.Confidentiality is "LEGAL_CONFIDENTIAL" or "PII" ? DataClass.Confidential : DataClass.Internal);
        }
        catch (Exception ex) when (ex is NotFoundException or ForbiddenException or AccessDeniedException or StepUpRequiredException)
        {
            return null;
        }
    }
}

public sealed class WorkflowInstanceContextResolver(WorkflowQueries queries) : IAiContextEntityResolver
{
    public string EntityType => "wf.WorkflowInstance";

    public async Task<AiToolResult?> SummaryAsync(long id, CancellationToken ct)
    {
        try
        {
            var i = await queries.GetInstanceAsync(id, ct);
            return new AiToolResult(new JsonObject
            {
                ["documentType"] = i.DocumentType, ["documentId"] = i.DocumentId, ["documentNo"] = i.DocumentNo, ["title"] = i.Title,
                ["amount"] = i.Amount, ["status"] = i.Status, ["currentStepNo"] = i.CurrentStepNo, ["submittedBy"] = i.SubmittedByName,
                ["submittedAt"] = i.SubmittedAt, ["completedAt"] = i.CompletedAt,
                ["tasks"] = new JsonArray(i.Tasks.Select(t => (JsonNode)new JsonObject
                {
                    ["stepNo"] = t.StepNo, ["stepName"] = t.StepName, ["assignee"] = t.AssigneeName, ["status"] = t.Status, ["dueAt"] = t.DueAt,
                    ["actedAt"] = t.ActedAt,
                }).ToArray()),
            }, DataClass.Internal);
        }
        catch (Exception ex) when (ex is NotFoundException or ForbiddenException or AccessDeniedException)
        {
            return null;
        }
    }
}
