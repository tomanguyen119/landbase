using LandBase.Platform.Abstractions;
using LandBase.SharedKernel;

namespace LandBase.Modules.CustomerService;

public sealed record PortalTicketRequest(long? LegalEntityId, string? Category, string? Subject, string? Description);
public sealed record PortalCommentRequest(string? Content);
public sealed record PortalTicketActivityDto(string ActionType, string? ToStatus, string? Content, bool ByCustomer, DateTime CreatedAt);
public sealed record PortalTicketDto(long Id, string TicketNo, string Category, string Subject, string Description, string Status, string? Resolution,
    DateTime CreatedAt, DateTime? ResolvedAt, DateTime? ClosedAt, IReadOnlyList<PortalTicketActivityDto> Activities);
internal sealed record PortalTicketRow(long Id, string TicketNo, string Category, string Subject, string Description, string Status, string? Resolution,
    DateTime CreatedAt, DateTime? ResolvedAt, DateTime? ClosedAt)
{
    public PortalTicketDto With(IReadOnlyList<PortalTicketActivityDto> acts) =>
        new(Id, TicketNo, Category, Subject, Description, Status, Resolution, CreatedAt, ResolvedAt, ClosedAt, acts);
}

/// <summary>
/// Customer portal side of M13 (ADR-043). A customer sees only its own tickets and only the messages sent to the customer (internal notes
/// stay internal); it may open a ticket (channel PORTAL, priority NORMAL – staff triage it) and add a message. Closing still needs the
/// customer's confirmation recorded by staff: the portal does not close, resolve or cancel.
/// </summary>
public sealed partial class TicketService
{
    public async Task<IReadOnlyList<PortalTicketDto>> PortalListAsync(CancellationToken ct = default)
    {
        var customerId = PortalAccess.Customer(me);
        return (await QueryAsync<PortalTicketRow>("""
            SELECT Id, TicketNo, Category, Subject, Description, Status, Resolution, CreatedAt, ResolvedAt, ClosedAt
            FROM cs.Ticket WHERE CustomerId = @customerId AND IsDeleted = 0 ORDER BY Id DESC;
            """, new { customerId })).Select(t => t.With([])).ToList();
    }

    public async Task<PortalTicketDto> PortalGetAsync(long id, CancellationToken ct = default)
    {
        var customerId = PortalAccess.Customer(me);
        var t = await FirstAsync<PortalTicketRow>("""
            SELECT Id, TicketNo, Category, Subject, Description, Status, Resolution, CreatedAt, ResolvedAt, ClosedAt
            FROM cs.Ticket WHERE Id = @id AND CustomerId = @customerId AND IsDeleted = 0;
            """, new { id, customerId }) ?? throw new NotFoundException("Ticket", id);
        var acts = (await QueryAsync<PortalTicketActivityDto>("""
            SELECT ActionType, ToStatus, Content, CAST(CASE WHEN CreatedBy = @UserId THEN 1 ELSE 0 END AS bit) AS ByCustomer, CreatedAt
            FROM cs.TicketActivity WHERE TicketId = @id AND (IsInternal = 0 OR ActionType <> 'COMMENT') ORDER BY Id;
            """, new { id, me.UserId })).Select(a => a.ActionType == "COMMENT" ? a : a with { Content = null }).ToList();
        return t.With(acts);
    }

    public async Task<PortalTicketDto> PortalCreateAsync(PortalTicketRequest r, CancellationToken ct = default)
    {
        var customerId = PortalAccess.Customer(me);
        var category = Input.OneOf(r.Category, "category", Categories);
        var subject = Input.Text(r.Subject, "subject", 255);
        var description = Input.Text(r.Description, "description", 4000);
        var candidates = r.LegalEntityId is { } requested
            ? (me.LegalEntityIds.Contains(requested) ? [requested] : throw ValidationException.For("legalEntityId", "Chủ đầu tư không hợp lệ."))
            : me.LegalEntityIds;
        long? le = null;
        foreach (var c in candidates)
            if (await customers.GetAsync(customerId, c, ct) is not null) { le = c; break; }
        if (le is null) throw ValidationException.For("legalEntityId", "Tài khoản chưa được liên kết với chủ đầu tư nào.");
        var id = await InsertAsync(le.Value, null, null, customerId, category, "NORMAL", "PORTAL", subject, description, null, ct);
        return await PortalGetAsync(id, ct);
    }

    public async Task<PortalTicketDto> PortalCommentAsync(long id, PortalCommentRequest r, CancellationToken ct = default)
    {
        var t = await PortalGetAsync(id, ct);
        if (Final.Contains(t.Status)) throw new BusinessRuleException("CS_TICKET_CLOSED", "Yêu cầu đã đóng; vui lòng tạo yêu cầu mới.");
        var content = Input.Text(r.Content, "content", 4000);
        await Db.InTransactionAsync(async () =>
        {
            await LogAsync(id, "COMMENT", null, null, false, content, null);
            await audit.WriteAsync("COMMENT", Entity, id, after: new { portal = true }, ct: ct);
            return 0;
        }, ct: ct);
        return await PortalGetAsync(id, ct);
    }
}
