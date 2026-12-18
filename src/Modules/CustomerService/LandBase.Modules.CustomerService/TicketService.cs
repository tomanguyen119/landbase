using System.Text.Json;
using LandBase.Modules.Crm.Contracts;
using LandBase.Modules.CustomerService.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Property.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.CustomerService;

public sealed record TicketRequest(long? CustomerId, long? LegalEntityId, long? ProjectId, long? PropertyId, string? Category, string? Priority, string? Channel,
    string? Subject, string? Description, long? AssignedUserId, string? SubCategory = null);
public sealed record TicketAssignRequest(long? AssignedUserId, string? RowVersion);
public sealed record TicketStepRequest(string? RowVersion, string? Content = null);
public sealed record TicketCommentRequest(string? Content, bool? IsInternal);
public sealed record TicketCloseRequest(string? RowVersion, string? ConfirmationChannel, short? CustomerRating, string? CustomerFeedback);
public sealed record TicketListQuery(string? Status, string? Category, long? AssignedUserId, long? CustomerId, long? ProjectId, long? PropertyId, bool? Overdue,
    string? Q, int Page = 1, int PageSize = 50);

public sealed record TicketActivityDto(long Id, string ActionType, string? FromStatus, string? ToStatus, bool IsInternal, string? Content, long? AssignedUserId,
    long? CreatedBy, DateTime CreatedAt);
public sealed record TicketDto(long Id, string TicketNo, long LegalEntityId, long CustomerId, string? CustomerName, long? ProjectId, long? PropertyId,
    string? PropertyCode, string Category, string Priority, string Channel, string Subject, string Description, long? AssignedUserId, DateTime? AssignedAt,
    DateTime? FirstResponseDueAt, DateTime? FirstRespondedAt, DateTime? ResolutionDueAt, DateTime? ResolvedAt, long? ResolvedBy, string? Resolution,
    string? ConfirmationChannel, DateTime? ClosedAt, short? CustomerRating, string? CustomerFeedback, short ReopenCount, string Status, string? StatusReason,
    bool ResponseOverdue, bool ResolutionOverdue, long? CreatedBy, DateTime CreatedAt, string RowVersion, IReadOnlyList<TicketActivityDto> Activities,
    string? SubCategoryCode = null);

/// <summary>
/// Customer tickets of M13 (ADR-027). A ticket belongs to a customer of the legal entity (BQ-37) and optionally a project / unit (then the
/// caller's project scope applies). Deadlines come from the approved CS_TICKET_SLA rule at creation and never move. A ticket is closed only
/// with the customer's confirmation recorded by a person (channel, optional rating) – never automatically; a resolved ticket may be reopened.
/// A complaint about a unit keeps the unit's open-complaint counter up to date.
/// </summary>
public sealed partial class TicketService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access, IProjectDirectory projects,
    IPropertySalesDirectory properties, IPropertyCounters counters, ICustomerDirectory customers, IUserDirectory users, IBusinessRules rules,
    IAuditLog audit, IClock clock, IOutbox outbox, ICatalogue catalogue) : RepositoryBase(db)
{
    public const string Entity = "cs.Ticket";
    public static readonly string[] Categories = ["INQUIRY", "PAYMENT", "CONTRACT", "DOCUMENT", "HANDOVER", "WARRANTY", "COMPLAINT", "MAINTENANCE", "OTHER"];
    public static readonly string[] Priorities = ["LOW", "NORMAL", "HIGH", "URGENT"];
    public static readonly string[] Channels = ["HOTLINE", "EMAIL", "ZALO", "WALK_IN", "PORTAL", "STAFF", "OTHER"];
    public static readonly string[] Statuses = ["NEW", "ASSIGNED", "IN_PROGRESS", "WAITING_CUSTOMER", "RESOLVED", "CLOSED", "CANCELLED"];
    private static readonly string[] Final = ["CLOSED", "CANCELLED"];

    /// <summary>Value schema of CS_TICKET_SLA: hours per priority; a priority left out has no deadline.</summary>
    public static readonly string SlaSchema = "{\"type\":\"object\",\"required\":[\"byPriority\"],\"properties\":{\"byPriority\":{\"type\":\"object\",\"properties\":{" +
        string.Join(",", Priorities.Select(p => $"\"{p}\":{{\"type\":\"object\",\"required\":[\"firstResponseHours\",\"resolutionHours\"],\"properties\":" +
            "{\"firstResponseHours\":{\"type\":\"number\",\"minimum\":0.25,\"maximum\":720},\"resolutionHours\":{\"type\":\"number\",\"minimum\":0.25,\"maximum\":8760}}}")) +
        "}}}}";

    public async Task<TicketDto> CreateAsync(TicketRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(CustomerServicePermissions.TicketCreate);
        long le;
        var projectId = r.ProjectId;
        if (r.PropertyId is { } propertyId)
        {
            var p = await properties.StatusesAsync(propertyId, ct) ?? throw ValidationException.For("propertyId", "Sản phẩm không tồn tại.");
            if (projectId is { } given && given != p.ProjectId) throw ValidationException.For("propertyId", "Sản phẩm không thuộc dự án đã chọn.");
            projectId = p.ProjectId;
        }
        if (projectId is { } pid)
        {
            var project = await projects.GetProjectAsync(pid, ct);
            if (project is null || !(await access.ForPermissionAsync(CustomerServicePermissions.TicketCreate, ct)).Allows(pid)) throw new NotFoundException("Dự án", pid);
            le = project.LegalEntityId;
        }
        else if (r.LegalEntityId is { } requested)
            le = me.LegalEntityIds.Contains(requested) ? requested : throw new AccessDeniedException("LEGAL_ENTITY_FORBIDDEN", "Pháp nhân không thuộc ngữ cảnh làm việc.");
        else le = me.LegalEntityIds.Count == 1 ? me.LegalEntityIds[0] : throw ValidationException.For("legalEntityId", "Chọn dự án hoặc pháp nhân.");

        var customerId = Input.Required(r.CustomerId, "customerId");
        if (await customers.GetAsync(customerId, le, ct) is null) throw ValidationException.For("customerId", "Khách hàng không thuộc pháp nhân này.");
        var category = Input.OneOf(r.Category, "category", Categories);
        // ADR-082: optional tenant sub-category, an active child of the (fixed) category in catalogue CS_TICKET_CATEGORY.
        var subCategory = string.IsNullOrWhiteSpace(r.SubCategory) ? null
            : await catalogue.RequireAsync(CustomerServiceCatalogues.TicketCategory, r.SubCategory, "subCategory", category, ct);
        var priority = string.IsNullOrWhiteSpace(r.Priority) ? "NORMAL" : Input.OneOf(r.Priority, "priority", Priorities);
        var channel = Input.OneOf(r.Channel, "channel", Channels);
        var subject = Input.Text(r.Subject, "subject", 255);
        var description = Input.Text(r.Description, "description", 4000);
        if (r.AssignedUserId is { } assignee) await RequireAssigneeAsync(assignee, ct);

        var id = await InsertAsync(le, projectId, r.PropertyId, customerId, category, priority, channel, subject, description, r.AssignedUserId, ct, subCategory);
        return await GetAsync(id, ct);
    }

    private async Task<long> InsertAsync(long le, long? projectId, long? propertyId, long customerId, string category, string priority, string channel,
        string subject, string description, long? assignedUserId, CancellationToken ct, string? subCategory = null)
    {
        var now = clock.UtcNow;
        DateTime? responseDue = null, resolutionDue = null;
        var sla = await rules.ResolveAsync(CustomerServiceRules.TicketSla, new RuleScope(le, projectId), clock.BusinessToday, ct);
        if (sla is not null)
        {
            using var doc = JsonDocument.Parse(sla.ValueJson);
            if (doc.RootElement.TryGetProperty("byPriority", out var by) && by.ValueKind == JsonValueKind.Object
                && by.EnumerateObject().FirstOrDefault(x => string.Equals(x.Name, priority, StringComparison.OrdinalIgnoreCase)) is { Value.ValueKind: JsonValueKind.Object } hit)
            {
                var h = hit.Value;
                responseDue = now.AddHours(h.GetProperty("firstResponseHours").GetDouble());
                resolutionDue = now.AddHours(h.GetProperty("resolutionHours").GetDouble());
            }
        }

        return await Db.InTransactionAsync(async () =>
        {
            var no = $"YC{await ScalarAsync<long>("SELECT NEXT VALUE FOR cs.TicketNo;"):00000000}";
            var status = assignedUserId is null ? "NEW" : "ASSIGNED";
            var newId = await ScalarAsync<long>("""
                INSERT INTO cs.Ticket (TenantId, LegalEntityId, TicketNo, CustomerId, ProjectId, PropertyId, Category, Priority, Channel, Subject, Description,
                    AssignedUserId, AssignedAt, FirstResponseDueAt, ResolutionDueAt, Status, CreatedBy, SubCategoryCode)
                OUTPUT INSERTED.Id
                VALUES (@TenantId, @le, @no, @customerId, @projectId, @propertyId, @category, @priority, @channel, @subject, @description,
                    @assignedUserId, CASE WHEN @assignedUserId IS NULL THEN NULL ELSE @now END, @responseDue, @resolutionDue, @status, @UserId, @subCategory);
                """, new { me.TenantId, le, no, customerId, projectId, propertyId, category, priority, channel, subject, description, assignedUserId, now,
                    responseDue, resolutionDue, status, me.UserId, subCategory });
            await LogAsync(newId, "CREATE", null, "NEW", true, null, null);
            if (assignedUserId is not null) await LogAsync(newId, "ASSIGN", "NEW", "ASSIGNED", true, null, assignedUserId);
            if (category == "COMPLAINT" && propertyId is { } unit) await counters.AdjustOpenComplaintsAsync(unit, 1, ct);
            if (sla is not null)
                await rules.RecordEvaluationAsync(sla, Entity, newId, JsonSerializer.Serialize(new { priority }),
                    JsonSerializer.Serialize(new { firstResponseDueAt = responseDue, resolutionDueAt = resolutionDue }), ct);
            await audit.WriteAsync("CREATE", Entity, newId, after: new { no, customerId, projectId, propertyId, category, priority, channel, subject },
                legalEntityId: le, ct: ct);
            await outbox.EnqueueAsync(new TicketCreated(me.TenantId, le, newId, no, customerId, projectId, category, priority, channel), ct);
            return newId;
        }, ct: ct);
    }

    /// <summary>Assigns or reassigns a ticket that is still open; NEW → ASSIGNED.</summary>
    public async Task<TicketDto> AssignAsync(long id, TicketAssignRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(CustomerServicePermissions.TicketManage);
        var rv = Input.RowVersion(r.RowVersion);
        var assignee = Input.Required(r.AssignedUserId, "assignedUserId");
        var t = await LoadAsync(id, CustomerServicePermissions.TicketManage, ct);
        if (t.Status is "RESOLVED" or "CLOSED" or "CANCELLED") throw new BusinessRuleException("CS_TICKET_NOT_OPEN", "Ticket đã giải quyết, đóng hoặc hủy.");
        await RequireAssigneeAsync(assignee, ct);
        var to = t.Status == "NEW" ? "ASSIGNED" : t.Status;
        await Db.InTransactionAsync(async () =>
        {
            await UpdateAsync("""
                UPDATE cs.Ticket SET AssignedUserId = @assignee, AssignedAt = SYSUTCDATETIME(), Status = @to, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @id AND RowVersion = @rv;
                """, new { assignee, to, me.UserId, id, rv });
            await LogAsync(id, "ASSIGN", t.Status, to, true, null, assignee);
            await audit.WriteAsync("ASSIGN", Entity, id, before: new { t.AssignedUserId }, after: new { AssignedUserId = assignee }, legalEntityId: t.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>ASSIGNED → IN_PROGRESS (work starts) or WAITING_CUSTOMER → IN_PROGRESS (the customer answered).</summary>
    public Task<TicketDto> StartAsync(long id, TicketStepRequest r, CancellationToken ct = default) =>
        StepAsync(id, r.RowVersion, ["ASSIGNED", "WAITING_CUSTOMER"], "IN_PROGRESS", "START", Input.Optional(r.Content, "content", 4000), internalNote: true, ct);

    /// <summary>IN_PROGRESS → WAITING_CUSTOMER: what was asked of the customer is recorded (counts as a response).</summary>
    public Task<TicketDto> WaitCustomerAsync(long id, TicketStepRequest r, CancellationToken ct = default) =>
        StepAsync(id, r.RowVersion, ["IN_PROGRESS"], "WAITING_CUSTOMER", "WAIT_CUSTOMER", Input.Text(r.Content, "content", 4000), internalNote: false, ct);

    /// <summary>IN_PROGRESS / WAITING_CUSTOMER → RESOLVED with the answer given to the customer. The ticket stays open until the customer confirms.</summary>
    public Task<TicketDto> ResolveAsync(long id, TicketStepRequest r, CancellationToken ct = default) =>
        StepAsync(id, r.RowVersion, ["IN_PROGRESS", "WAITING_CUSTOMER"], "RESOLVED", "RESOLVE", Input.Text(r.Content, "content", 2000), internalNote: false, ct);

    /// <summary>RESOLVED → IN_PROGRESS: the customer does not accept the resolution (reason required; counted).</summary>
    public Task<TicketDto> ReopenAsync(long id, TicketStepRequest r, CancellationToken ct = default) =>
        StepAsync(id, r.RowVersion, ["RESOLVED"], "IN_PROGRESS", "REOPEN", Input.Reason(r.Content, "content"), internalNote: false, ct);

    /// <summary>NEW / ASSIGNED → CANCELLED (duplicate, wrong customer, withdrawn) with a reason.</summary>
    public Task<TicketDto> CancelAsync(long id, TicketStepRequest r, CancellationToken ct = default) =>
        StepAsync(id, r.RowVersion, ["NEW", "ASSIGNED"], "CANCELLED", "CANCEL", Input.Reason(r.Content, "content"), internalNote: true, ct);

    private async Task<TicketDto> StepAsync(long id, string? rowVersion, string[] from, string to, string action, string? content, bool internalNote,
        CancellationToken ct)
    {
        permissions.Ensure(CustomerServicePermissions.TicketManage);
        var rv = Input.RowVersion(rowVersion);
        var t = await LoadAsync(id, CustomerServicePermissions.TicketManage, ct);
        if (!from.Contains(t.Status)) throw new BusinessRuleException("INVALID_TRANSITION", $"Không thể chuyển ticket từ {t.Status} sang {to}.");
        var responds = !internalNote;
        await Db.InTransactionAsync(async () =>
        {
            await UpdateAsync("""
                UPDATE cs.Ticket SET Status = @to,
                    FirstRespondedAt = CASE WHEN @responds = 1 AND FirstRespondedAt IS NULL THEN SYSUTCDATETIME() ELSE FirstRespondedAt END,
                    ResolvedAt = CASE WHEN @to = 'RESOLVED' THEN SYSUTCDATETIME() WHEN @action = 'REOPEN' THEN NULL ELSE ResolvedAt END,
                    ResolvedBy = CASE WHEN @to = 'RESOLVED' THEN @UserId WHEN @action = 'REOPEN' THEN NULL ELSE ResolvedBy END,
                    Resolution = CASE WHEN @to = 'RESOLVED' THEN @content WHEN @action = 'REOPEN' THEN NULL ELSE Resolution END,
                    ReopenCount = CASE WHEN @action = 'REOPEN' THEN ReopenCount + 1 ELSE ReopenCount END,
                    StatusReason = CASE WHEN @action IN ('CANCEL', 'REOPEN') THEN @content ELSE StatusReason END,
                    UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @id AND Status = @Status AND RowVersion = @rv;
                """, new { to, responds, action, content, me.UserId, id, t.Status, rv });
            await LogAsync(id, action, t.Status, to, internalNote, content, null);
            if (to == "CANCELLED") await ComplaintClosedAsync(t, ct);
            await audit.WriteAsync(action, Entity, id, before: new { t.Status }, after: new { Status = to, content }, legalEntityId: t.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>RESOLVED → CLOSED: the customer confirmed the resolution (channel recorded by the person closing; optional rating 1–5).</summary>
    public async Task<TicketDto> CloseAsync(long id, TicketCloseRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(CustomerServicePermissions.TicketManage);
        var rv = Input.RowVersion(r.RowVersion);
        var channel = Input.OneOf(r.ConfirmationChannel, "confirmationChannel", Channels);
        if (r.CustomerRating is < 1 or > 5) throw ValidationException.For("customerRating", "Từ 1 đến 5.");
        var feedback = Input.Optional(r.CustomerFeedback, "customerFeedback", 2000);
        var t = await LoadAsync(id, CustomerServicePermissions.TicketManage, ct);
        if (t.Status != "RESOLVED")
            throw new BusinessRuleException("CS_TICKET_NOT_RESOLVED", "Chỉ đóng ticket đã giải quyết, khi khách đã xác nhận.");
        await Db.InTransactionAsync(async () =>
        {
            await UpdateAsync("""
                UPDATE cs.Ticket SET Status = 'CLOSED', ConfirmationChannel = @channel, CustomerRating = @CustomerRating, CustomerFeedback = @feedback,
                    ClosedAt = SYSUTCDATETIME(), ClosedBy = @UserId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @id AND Status = 'RESOLVED' AND RowVersion = @rv;
                """, new { channel, r.CustomerRating, feedback, me.UserId, id, rv });
            await LogAsync(id, "CLOSE", "RESOLVED", "CLOSED", false, feedback, null);
            await ComplaintClosedAsync(t, ct);
            await audit.WriteAsync("CLOSE", Entity, id, before: new { t.Status }, after: new { Status = "CLOSED", channel, r.CustomerRating }, legalEntityId: t.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>A note (internal) or a reply sent to the customer (not internal: the first one is the first response).</summary>
    public async Task<TicketDto> CommentAsync(long id, TicketCommentRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(CustomerServicePermissions.TicketManage);
        var content = Input.Text(r.Content, "content", 4000);
        var isInternal = r.IsInternal ?? true;
        var t = await LoadAsync(id, CustomerServicePermissions.TicketManage, ct);
        if (Final.Contains(t.Status)) throw new BusinessRuleException("CS_TICKET_NOT_OPEN", "Ticket đã đóng hoặc hủy.");
        await Db.InTransactionAsync(async () =>
        {
            if (!isInternal && t.FirstRespondedAt is null)
                await ExecAsync("UPDATE cs.Ticket SET FirstRespondedAt = SYSUTCDATETIME() WHERE Id = @id AND FirstRespondedAt IS NULL;", new { id });
            await LogAsync(id, "COMMENT", null, null, isInternal, content, null);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    // ------------------------------------------------------------------------------------------------------------------ queries

    public async Task<TicketDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(CustomerServicePermissions.TicketView);
        var t = await LoadAsync(id, CustomerServicePermissions.TicketView, ct);
        var acts = (await QueryAsync<TicketActivityDto>("""
            SELECT Id, ActionType, FromStatus, ToStatus, IsInternal, Content, AssignedUserId, CreatedBy, CreatedAt
            FROM cs.TicketActivity WHERE TicketId = @id ORDER BY Id;
            """, new { id })).ToList();
        var names = await customers.NamesAsync([t.CustomerId], ct);
        var codes = t.PropertyId is { } p ? await properties.CodesAsync([p], ct) : new Dictionary<long, string>();
        return Map(t, names, codes, acts);
    }

    public async Task<PagedResult<TicketDto>> ListAsync(TicketListQuery q, CancellationToken ct = default)
    {
        permissions.Ensure(CustomerServicePermissions.TicketView);
        var scope = await access.ForPermissionAsync(CustomerServicePermissions.TicketView, ct);
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 200);
        var prm = new
        {
            status = Input.OptionalOneOf(q.Status, "status", Statuses), category = Input.OptionalOneOf(q.Category, "category", Categories),
            assigned = q.AssignedUserId, q.CustomerId, q.ProjectId, q.PropertyId, overdue = q.Overdue == true,
            search = string.IsNullOrWhiteSpace(q.Q) ? null : $"%{q.Q.Trim()}%", all = scope.All, projectIds = scope.ProjectIds.DefaultIfEmpty(-1).ToArray(),
            now = clock.UtcNow, skip = (page - 1) * size, size,
        };
        const string where = """
            WHERE t.IsDeleted = 0 AND (t.ProjectId IS NULL OR @all = 1 OR t.ProjectId IN @projectIds)
              AND (@status IS NULL OR t.Status = @status) AND (@category IS NULL OR t.Category = @category)
              AND (@assigned IS NULL OR t.AssignedUserId = @assigned) AND (@CustomerId IS NULL OR t.CustomerId = @CustomerId)
              AND (@ProjectId IS NULL OR t.ProjectId = @ProjectId) AND (@PropertyId IS NULL OR t.PropertyId = @PropertyId)
              AND (@search IS NULL OR t.TicketNo LIKE @search OR t.Subject LIKE @search)
              AND (@overdue = 0 OR (t.Status NOT IN ('RESOLVED', 'CLOSED', 'CANCELLED')
                   AND ((t.FirstRespondedAt IS NULL AND t.FirstResponseDueAt < @now) OR t.ResolutionDueAt < @now)))
            """;
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM cs.Ticket t {where};", prm);
        var rows = (await QueryAsync<Row>($"{Select} {where} ORDER BY t.Id DESC OFFSET @skip ROWS FETCH NEXT @size ROWS ONLY;", prm)).ToList();
        var names = await customers.NamesAsync(rows.Select(x => x.CustomerId).Distinct().ToList(), ct);
        var codes = await properties.CodesAsync(rows.Where(x => x.PropertyId is not null).Select(x => x.PropertyId!.Value).Distinct().ToList(), ct);
        return new PagedResult<TicketDto>(rows.Select(x => Map(x, names, codes, [])).ToList(), page, size, total);
    }

    // ------------------------------------------------------------------------------------------------------------------ helpers

    private async Task RequireAssigneeAsync(long userId, CancellationToken ct)
    {
        var u = (await users.GetUsersAsync([userId], ct)).FirstOrDefault();
        if (u is null || !u.IsActive || u.UserType != "INTERNAL")
            throw ValidationException.For("assignedUserId", "Người xử lý phải là người dùng nội bộ đang hoạt động.");
    }

    private async Task ComplaintClosedAsync(Row t, CancellationToken ct)
    {
        if (t.Category == "COMPLAINT" && t.PropertyId is { } unit) await counters.AdjustOpenComplaintsAsync(unit, -1, ct);
    }

    private async Task UpdateAsync(string sql, object p)
    {
        int n;
        try { n = await ExecAsync(sql, p); }
        catch (SqlException e) when (e.Number == 51140) { throw new BusinessRuleException("INVALID_TRANSITION", "Chuyển trạng thái ticket không hợp lệ."); }
        if (n == 0) throw new ConcurrencyConflictException();
    }

    private Task LogAsync(long ticketId, string action, string? from, string? to, bool isInternal, string? content, long? assigned) =>
        ExecAsync("""
            INSERT INTO cs.TicketActivity (TenantId, TicketId, ActionType, FromStatus, ToStatus, IsInternal, Content, AssignedUserId, CreatedBy)
            VALUES (@TenantId, @ticketId, @action, @from, @to, @isInternal, @content, @assigned, @UserId);
            """, new { me.TenantId, ticketId, action, from, to, isInternal, content, assigned, me.UserId });

    private async Task<Row> LoadAsync(long id, string permission, CancellationToken ct)
    {
        var t = await FirstAsync<Row>($"{Select} WHERE t.Id = @id AND t.IsDeleted = 0;", new { id, now = clock.UtcNow });
        if (t is null || t.ProjectId is { } pid && !(await access.ForPermissionAsync(permission, ct)).Allows(pid)) throw new NotFoundException("Ticket", id);
        return t;
    }

    private static TicketDto Map(Row t, IReadOnlyDictionary<long, string> names, IReadOnlyDictionary<long, string> codes, IReadOnlyList<TicketActivityDto> acts) =>
        new(t.Id, t.TicketNo, t.LegalEntityId, t.CustomerId, names.GetValueOrDefault(t.CustomerId), t.ProjectId, t.PropertyId,
            t.PropertyId is { } p ? codes.GetValueOrDefault(p) : null, t.Category, t.Priority, t.Channel, t.Subject, t.Description, t.AssignedUserId,
            t.AssignedAt, t.FirstResponseDueAt, t.FirstRespondedAt, t.ResolutionDueAt, t.ResolvedAt, t.ResolvedBy, t.Resolution, t.ConfirmationChannel,
            t.ClosedAt, t.CustomerRating, t.CustomerFeedback, t.ReopenCount, t.Status, t.StatusReason, t.ResponseOverdue, t.ResolutionOverdue, t.CreatedBy,
            t.CreatedAt, Convert.ToBase64String(t.RowVersion), acts, t.SubCategoryCode);

    private const string Select = """
        SELECT t.Id, t.TicketNo, t.LegalEntityId, t.CustomerId, t.ProjectId, t.PropertyId, t.Category, t.Priority, t.Channel, t.Subject, t.Description,
               t.AssignedUserId, t.AssignedAt, t.FirstResponseDueAt, t.FirstRespondedAt, t.ResolutionDueAt, t.ResolvedAt, t.ResolvedBy, t.Resolution,
               t.ConfirmationChannel, t.ClosedAt, t.CustomerRating, t.CustomerFeedback, t.ReopenCount, t.Status, t.StatusReason,
               CAST(CASE WHEN t.Status NOT IN ('CLOSED', 'CANCELLED') AND t.FirstRespondedAt IS NULL AND t.FirstResponseDueAt < @now THEN 1 ELSE 0 END AS bit) AS ResponseOverdue,
               CAST(CASE WHEN t.Status NOT IN ('RESOLVED', 'CLOSED', 'CANCELLED') AND t.ResolutionDueAt < @now THEN 1 ELSE 0 END AS bit) AS ResolutionOverdue,
               t.CreatedBy, t.CreatedAt, t.RowVersion, t.SubCategoryCode
        FROM cs.Ticket t
        """;

    internal sealed record Row(long Id, string TicketNo, long LegalEntityId, long CustomerId, long? ProjectId, long? PropertyId, string Category, string Priority,
        string Channel, string Subject, string Description, long? AssignedUserId, DateTime? AssignedAt, DateTime? FirstResponseDueAt, DateTime? FirstRespondedAt,
        DateTime? ResolutionDueAt, DateTime? ResolvedAt, long? ResolvedBy, string? Resolution, string? ConfirmationChannel, DateTime? ClosedAt,
        short? CustomerRating, string? CustomerFeedback, short ReopenCount, string Status, string? StatusReason, bool ResponseOverdue, bool ResolutionOverdue,
        long? CreatedBy, DateTime CreatedAt, byte[] RowVersion, string? SubCategoryCode);
}
