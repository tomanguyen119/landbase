using LandBase.Modules.CustomerService.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.AI.Abstractions;

namespace LandBase.Modules.CustomerService;

public sealed record TicketDraftReplyDto(long TicketId, string TicketNo, string Draft, string Status, string? Model, bool FallbackUsed,
    IReadOnlyList<string> Notices, string TraceId);

/// <summary>
/// "Soạn trả lời" (ADR-072, AI level DRAFT): a suggested reply to the customer from the ticket thread the caller may see. Needs the assistant
/// permission and cs.ticket.view (the ticket is loaded with the caller's project scope – not visible ⇒ 404). Only what the customer already
/// saw or wrote is sent: subject, description, replies, resolution – internal notes stay out, and the customer's name is not sent. Ticket
/// text is untrusted data. Nothing on the ticket changes: the person edits the draft and sends it with the normal reply (cs.ticket.manage).
/// </summary>
public sealed class TicketDraftService(IPermissionChecker permissions, TicketService tickets, IAiDrafter drafter)
{
    public const string Feature = "DRAFT_CS_REPLY";
    public const int ThreadLimit = 20;

    internal const string Instructions = """
        Soạn một tin trả lời của bộ phận chăm sóc khách hàng gửi khách cho ticket dưới đây, dựa trên nội dung yêu cầu và các trao đổi trước đó.
        Trả lời đúng điều khách hỏi hoặc phản ánh, nêu bước xử lý tiếp theo một cách chung (bộ phận phụ trách kiểm tra, sẽ liên hệ lại) nếu chưa
        có kết quả; không hứa thời hạn, bồi thường hay kết quả cụ thể nào không có trong dữ liệu. Tối đa khoảng 150 từ.
        """;

    public async Task<TicketDraftReplyDto> DraftReplyAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.AiAssistantUse);
        permissions.Ensure(CustomerServicePermissions.TicketView);
        var t = await tickets.GetAsync(id, ct);
        var thread = t.Activities.Where(a => !a.IsInternal && !string.IsNullOrWhiteSpace(a.Content)).TakeLast(ThreadLimit)
            .Select(a => new { action = a.ActionType, toStatus = a.ToStatus, content = a.Content, at = a.CreatedAt }).ToList();
        var facts = AiDraftSource.Of("cs.ticket", new { ticketNo = t.TicketNo, category = t.Category, priority = t.Priority, channel = t.Channel, status = t.Status,
            propertyCode = t.PropertyCode, createdAt = t.CreatedAt, firstRespondedAt = t.FirstRespondedAt }, trusted: true);
        var customerText = AiDraftSource.Of("cs.ticket_thread", new { subject = t.Subject, description = t.Description, resolution = t.Resolution, thread },
            trusted: false);
        var d = await drafter.DraftAsync(new AiDraftRequest(Feature, TicketService.Entity, t.Id, t.LegalEntityId, Instructions,
            [facts, customerText],
            DataClass.Confidential, MaxChars: 4000) { AgentCode = "CUSTOMER_SERVICE" }, ct);
        return new TicketDraftReplyDto(t.Id, t.TicketNo, d.Text, d.Status, d.Model, d.FallbackUsed, d.Notices, d.TraceId);
    }
}
