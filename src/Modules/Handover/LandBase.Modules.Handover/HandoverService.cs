using System.Text.Json;
using Dapper;
using LandBase.Modules.Collection.Contracts;
using LandBase.Modules.Contract.Contracts;
using LandBase.Modules.Handover.Contracts;
using LandBase.Modules.Legal.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Property.Contracts;
using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Handover;

public sealed record AddItemRequest(long? TransactionId, DateOnly? PlannedDate);
public sealed record ItemListQuery(long? PlanId, long? ProjectId, string? Status, long? TransactionId, int Page = 1, int PageSize = 50);
public sealed record ManualResultInput(string? RequirementCode, string? Result, string? Note, long? EvidenceDocumentId);
public sealed record PrepareCheckRequest(IReadOnlyList<ManualResultInput>? Manual);
public sealed record ItemActionRequest(string? RowVersion, string? Reason = null, string? ReasonCode = null, DateOnly? PostponedUntil = null);
public sealed record ScheduleRequest(string? RowVersion, DateTime? AppointmentAt, string? Location);
public sealed record NoticeRequest(string? RowVersion, string? Channel, DateTime? SentAt, long? NoticeDocumentId);
public sealed record InspectionRequest(string? RowVersion, string? Note);
public sealed record MinutesRequest(string? RowVersion, DateOnly? HandoverDate, decimal? HandoverAreaM2, decimal? ElectricMeterReading,
    decimal? WaterMeterReading, short? KeysCount, short? AccessCardsCount, string? CustomerOpinion, string? DeveloperOpinion, long? DeveloperSignerUserId,
    long? SignedDocumentId, string? RemediationCommitment = null);
public sealed record VoidMinutesRequest(string? Reason);

public sealed record CheckResultDto(string RequirementCode, string GroupCode, string EvaluationMode, string Result, string? Message, string? EvidenceJson,
    long? EvidenceDocumentId, decimal? ShortfallAmount, string? Note);
public sealed record EligibilityCheckDto(long Id, long ItemId, int CheckNo, DateOnly AsOfDate, string Outcome, decimal ShortfallAmount,
    long? FinancialRuleVersionId, string Status, long? CreatedBy, DateTime CreatedAt, long? ConfirmedBy, DateTime? ConfirmedAt,
    IReadOnlyList<CheckResultDto> Results);
public sealed record MinutesDto(long Id, string MinutesNo, long ItemId, DateOnly HandoverDate, decimal? HandoverAreaM2, decimal? ElectricMeterReading,
    decimal? WaterMeterReading, short? KeysCount, short? AccessCardsCount, string? CustomerOpinion, string? DeveloperOpinion, long DeveloperSignerUserId,
    long? SigningAuthorityId, string SignatureMethod, long SignedDocumentId, string? OutstandingDefectIdsJson, string? RemediationCommitment, string Status,
    string? VoidReason, long? VoidedBy, DateTime? VoidedAt, long? CreatedBy, DateTime CreatedAt);
public sealed record InspectionSummaryDto(long Id, string InspectionNo, string InspectionKind, string Status, string? Outcome, DateTime StartedAt,
    DateTime? CompletedAt, long InspectorUserId);
public sealed record DefectSummaryDto(long Id, string DefectNo, string CategoryCode, string Severity, bool BlocksHandover, string Status,
    string Description, DateOnly? DueDate, long? ResponsibleUserId);
public sealed record ItemHistoryDto(string FromStatus, string ToStatus, string? Reason, string? SourceType, long? SourceId, DateTime CreatedAt);
public sealed record HandoverItemDto(long Id, long PlanId, string PlanNo, long LegalEntityId, long ProjectId, long PropertyId, string? PropertyCode,
    long TransactionId, string? TransactionNo, long ContractId, string? ContractNo, long CustomerId, short AttemptNo, DateOnly? PlannedDate, string Status,
    bool IsActive, long? LatestEligibilityCheckId, DateTime? AppointmentAt, string? AppointmentLocation, string? NoticeChannel, DateTime? NoticeSentAt,
    long? NoticeDocumentId, DateTime? InspectionStartedAt, string? InspectionNote, DateTime? ActualHandoverAt, long? CompletedBy, string? ReasonCode,
    string? Reason, DateOnly? PostponedUntil, long? CreatedBy, DateTime CreatedAt, string RowVersion, EligibilityCheckDto? LatestCheck,
    IReadOnlyList<EligibilityCheckDto> Checks, IReadOnlyList<MinutesDto> Minutes, IReadOnlyList<ItemHistoryDto> History,
    IReadOnlyList<InspectionSummaryDto> Inspections, IReadOnlyList<DefectSummaryDto> Defects);

/// <summary>What the inspection and defect services need to know about a handover attempt.</summary>
internal sealed record ItemRef(long Id, long LegalEntityId, long ProjectId, long PropertyId, long TransactionId, string Status, bool IsActive);

/// <summary>
/// Units of a handover plan (10 §7.2, ADR-022). The item follows its own state machine (DB trigger) and moves the property's HANDOVER
/// dimension through <see cref="IPropertyStatusService"/>. Creating a notice or recording signed minutes never hands a unit over: only
/// <see cref="CompleteAsync"/> does, by a person other than the minutes' recorder, after every AUTO requirement is checked again on the
/// handover date. The financial condition is the approved HDO_FINANCIAL_CONDITIONS rule – there is no "100 % paid" default.
/// </summary>
public sealed class HandoverService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access, PlanService plans,
    RequirementEvaluator evaluator, ISalesContracting sales, ISalesTransactionDirectory transactionDirectory, IContractDirectory contracts, IPropertySalesDirectory properties,
    IPropertyStatusService status, IPaymentSchedules schedules, IBusinessRules rules, ISigningAuthorities authorities, IDocumentDirectory documents,
    IUserDirectory users, IOutbox outbox, IAuditLog audit, IClock clock, ILegalHoldQuery legalHolds) : RepositoryBase(db)
{
    public const string Entity = "hdo.HandoverItem";
    public const string CheckEntity = "hdo.EligibilityCheck";
    public const string MinutesEntity = "hdo.HandoverMinutes";
    private const string Module = "hdo";

    // ----------------------------------------------------------------------------------------------------------------- items

    /// <summary>Adds a contracted unit to an approved plan; the property's HANDOVER dimension moves NOT_PLANNED → PENDING_ELIGIBILITY.</summary>
    public async Task<HandoverItemDto> AddItemAsync(long planId, AddItemRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(HandoverPermissions.PlanManage);
        var plan = await plans.LoadAsync(planId, HandoverPermissions.PlanManage, ct);
        if (plan.Status is not ("APPROVED" or "IN_PROGRESS")) throw new BusinessRuleException("HDO_PLAN_NOT_APPROVED", "Chỉ thêm căn vào kế hoạch đã duyệt.");
        var txId = Input.Required(r.TransactionId, "transactionId");
        if (r.PlannedDate is { } pd && (pd < plan.PlannedStart || pd > plan.PlannedEnd))
            throw ValidationException.For("plannedDate", "Ngày dự kiến phải nằm trong khoảng thời gian của kế hoạch.");
        var deal = await sales.GetDealAsync(txId, ct);
        if (deal is null || deal.ProjectId != plan.ProjectId) throw new NotFoundException("Giao dịch", txId);
        // ADR-122 (LD-014): a unit / transaction under an active legal hold is not handed over (LEGAL_HOLD_ACTIVE).
        await legalHolds.EnsureNotHeldAsync(deal.PropertyId, deal.TransactionId, "đưa căn vào bàn giao", ct);
        if (deal.Status != "CONTRACT_SIGNED" || !deal.IsActive || deal.ContractId is not { } contractId)
            throw new BusinessRuleException("HDO_DEAL_NOT_CONTRACTED", "Chỉ bàn giao căn của giao dịch đã ký hợp đồng và đang hiệu lực.");
        var contract = await contracts.GetAsync(contractId, ct);
        if (contract is not { Status: "SIGNED" }) throw new BusinessRuleException("HDO_DEAL_NOT_CONTRACTED", "Hợp đồng của giao dịch chưa có hiệu lực.");
        var unit = await properties.StatusesAsync(deal.PropertyId, ct) ?? throw new NotFoundException("Căn", deal.PropertyId);
        if (unit.HandoverStatus is not ("NOT_PLANNED" or "PENDING_ELIGIBILITY"))
            throw new BusinessRuleException("HDO_PROPERTY_STATE", $"Trạng thái bàn giao của căn là {unit.HandoverStatus} – không thêm vào kế hoạch.");
        var id = await Db.InTransactionAsync(async () =>
        {
            if (await ScalarAsync<int>("SELECT COUNT(*) FROM hdo.HandoverItem WITH (UPDLOCK, HOLDLOCK) WHERE PropertyId = @PropertyId AND IsActive = 1 AND IsDeleted = 0;",
                    new { deal.PropertyId }) > 0)
                throw new BusinessRuleException("HDO_ITEM_EXISTS", "Căn đang có một lần bàn giao chưa kết thúc.");
            var attempt = await ScalarAsync<short>("SELECT CAST(ISNULL(MAX(AttemptNo), 0) + 1 AS smallint) FROM hdo.HandoverItem WHERE PropertyId = @PropertyId;",
                new { deal.PropertyId });
            var newId = await ScalarAsync<long>("""
                INSERT INTO hdo.HandoverItem (TenantId, LegalEntityId, PlanId, ProjectId, PropertyId, TransactionId, ContractId, CustomerId, AttemptNo, PlannedDate,
                    Status, IsActive, CreatedBy)
                OUTPUT INSERTED.Id
                VALUES (@TenantId, @LegalEntityId, @planId, @ProjectId, @PropertyId, @txId, @contractId, @PrimaryCustomerId, @attempt, @PlannedDate,
                    'PENDING_ELIGIBILITY', 1, @UserId);
                """, new { me.TenantId, plan.LegalEntityId, planId, plan.ProjectId, deal.PropertyId, txId, contractId, deal.PrimaryCustomerId, attempt,
                r.PlannedDate, me.UserId });
            await HistoryAsync(newId, "NEW", "PENDING_ELIGIBILITY", null, "HandoverPlan", planId);
            if (unit.HandoverStatus == "NOT_PLANNED")
                await status.ChangeAsync(new StatusChangeCommand(deal.PropertyId, StatusDimensions.Handover, "PENDING_ELIGIBILITY", Module, TriggerKinds.Command,
                    "HandoverItem", newId, null, $"Đưa vào kế hoạch bàn giao {plan.PlanNo}", TransactionId: txId), ct);
            if (plan.Status == "APPROVED")
                await ExecAsync("UPDATE hdo.HandoverPlan SET Status = 'IN_PROGRESS', UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId WHERE Id = @planId AND Status = 'APPROVED';",
                    new { me.UserId, planId });
            await audit.WriteAsync("ADD_ITEM", Entity, newId, after: new { planId, txId, deal.PropertyId, contractId, attempt, r.PlannedDate },
                legalEntityId: plan.LegalEntityId, ct: ct);
            return newId;
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<HandoverItemDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(HandoverPermissions.PlanView);
        var i = await LoadAsync(id, HandoverPermissions.PlanView, ct);
        var checks = await ChecksAsync(id);
        var minutes = (await QueryAsync<MinutesDto>($"{MinutesSelect} WHERE ItemId = @id AND IsDeleted = 0 ORDER BY Id DESC;", new { id })).ToList();
        var history = (await QueryAsync<ItemHistoryDto>("""
            SELECT FromStatus, ToStatus, Reason, SourceType, SourceId, CreatedAt FROM hdo.HandoverItemStatusHistory WHERE ItemId = @id ORDER BY Id;
            """, new { id })).ToList();
        var codes = await properties.CodesAsync([i.PropertyId], ct);
        var numbers = await TransactionNumbersAsync([i.TransactionId], ct);
        var contract = await contracts.GetAsync(i.ContractId, ct);
        var inspections = (await QueryAsync<InspectionSummaryDto>("""
            SELECT Id, InspectionNo, InspectionKind, Status, Outcome, StartedAt, CompletedAt, InspectorUserId FROM hdo.Inspection
            WHERE ItemId = @id AND IsDeleted = 0 ORDER BY Id DESC;
            """, new { id })).ToList();
        var defects = (await QueryAsync<DefectSummaryDto>("""
            SELECT Id, DefectNo, CategoryCode, Severity, BlocksHandover, Status, Description, DueDate, ResponsibleUserId FROM hdo.Defect
            WHERE ItemId = @id AND IsDeleted = 0 ORDER BY Id;
            """, new { id })).ToList();
        return Map(i, codes.GetValueOrDefault(i.PropertyId), numbers.GetValueOrDefault(i.TransactionId), contract?.ContractNo,
            checks.FirstOrDefault(c => c.Id == i.LatestEligibilityCheckId), checks, minutes, history, inspections, defects);
    }

    public async Task<PagedResult<HandoverItemDto>> ListAsync(ItemListQuery q, CancellationToken ct = default)
    {
        permissions.Ensure(HandoverPermissions.PlanView);
        var scope = await access.ForPermissionAsync(HandoverPermissions.PlanView, ct);
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 200);
        var p = new
        {
            q.PlanId, q.ProjectId, q.TransactionId, status = Input.OptionalOneOf(q.Status, "status", HandoverStatus.ItemStatuses), all = scope.All,
            projectIds = scope.ProjectIds.DefaultIfEmpty(-1).ToArray(), skip = (page - 1) * size, size,
        };
        const string where = """
            WHERE i.IsDeleted = 0 AND (@all = 1 OR i.ProjectId IN @projectIds) AND (@PlanId IS NULL OR i.PlanId = @PlanId)
              AND (@ProjectId IS NULL OR i.ProjectId = @ProjectId) AND (@TransactionId IS NULL OR i.TransactionId = @TransactionId)
              AND (@status IS NULL OR i.Status = @status)
            """;
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM hdo.HandoverItem i {where};", p);
        var rows = (await QueryAsync<Row>($"{Select} {where} ORDER BY i.Id DESC OFFSET @skip ROWS FETCH NEXT @size ROWS ONLY;", p)).ToList();
        var codes = await properties.CodesAsync(rows.Select(x => x.PropertyId).Distinct().ToList(), ct);
        var numbers = await TransactionNumbersAsync(rows.Select(x => x.TransactionId).Distinct().ToList(), ct);
        return new PagedResult<HandoverItemDto>(rows.Select(x => Map(x, codes.GetValueOrDefault(x.PropertyId), numbers.GetValueOrDefault(x.TransactionId), null,
            null, [], [], [], [], [])).ToList(), page, size, total);
    }

    // ----------------------------------------------------------------------------------------------------------------- eligibility

    /// <summary>
    /// Prepares an eligibility check: AUTO requirements are computed now, MANUAL ones are taken from the request (missing = NOT_CHECKED).
    /// A previous unconfirmed check is superseded. Nothing changes on the unit until someone else confirms.
    /// </summary>
    public async Task<HandoverItemDto> PrepareCheckAsync(long id, PrepareCheckRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(HandoverPermissions.EligibilityPrepare);
        var i = await LoadAsync(id, HandoverPermissions.EligibilityPrepare, ct);
        if (i.Status is not ("PENDING_ELIGIBILITY" or "NOT_ELIGIBLE"))
            throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ kiểm tra điều kiện khi căn đang chờ / chưa đủ điều kiện.");
        var manual = await ManualAsync(r.Manual ?? [], i.LegalEntityId, ct);
        var today = clock.BusinessToday;
        var auto = await evaluator.EvaluateAsync(i.LegalEntityId, i.ProjectId, i.PropertyId, i.TransactionId, i.ContractId, today, PlannedDate(i), null, ct);
        var results = Order(auto.Results.Concat(manual));
        var outcome = HandoverRequirements.Outcome(results);
        await Db.InTransactionAsync(async () =>
        {
            await ExecAsync("""
                UPDATE hdo.EligibilityCheck SET Status = 'SUPERSEDED', UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId WHERE ItemId = @id AND Status = 'DRAFT';
                """, new { me.UserId, id });
            var no = await ScalarAsync<int>("SELECT ISNULL(MAX(CheckNo), 0) + 1 FROM hdo.EligibilityCheck WITH (UPDLOCK, HOLDLOCK) WHERE ItemId = @id;", new { id });
            var checkId = await ScalarAsync<long>("""
                INSERT INTO hdo.EligibilityCheck (TenantId, LegalEntityId, ItemId, CheckNo, AsOfDate, Outcome, ShortfallAmount, FinancialRuleVersionId, Status, CreatedBy)
                OUTPUT INSERTED.Id
                VALUES (@TenantId, @LegalEntityId, @id, @no, @today, @outcome, @Shortfall, @rule, 'DRAFT', @UserId);
                """, new { me.TenantId, i.LegalEntityId, id, no, today, outcome, auto.Shortfall, rule = auto.Rule?.VersionId, me.UserId });
            foreach (var x in results)
                await ExecAsync("""
                    INSERT INTO hdo.EligibilityCheckResult (TenantId, CheckId, RequirementCode, GroupCode, EvaluationMode, Result, Message, EvidenceJson,
                        EvidenceDocumentId, ShortfallAmount, Note)
                    VALUES (@TenantId, @checkId, @RequirementCode, @GroupCode, @EvaluationMode, @Result, @Message, @EvidenceJson, @EvidenceDocumentId,
                        @ShortfallAmount, @Note);
                    """, new { me.TenantId, checkId, x.RequirementCode, x.GroupCode, x.EvaluationMode, x.Result,
                    Message = x.Message is { Length: > 1000 } m ? m[..1000] : x.Message, x.EvidenceJson, x.EvidenceDocumentId, x.ShortfallAmount, x.Note });
            await ExecAsync("UPDATE hdo.HandoverItem SET LatestEligibilityCheckId = @checkId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId WHERE Id = @id;",
                new { checkId, me.UserId, id });
            if (auto.Rule is { } rule)
                await rules.RecordEvaluationAsync(rule, CheckEntity, checkId,
                    JsonSerializer.Serialize(new { itemId = id, i.TransactionId, asOf = auto.FinancialAsOf }, RequirementEvaluator.Json),
                    JsonSerializer.Serialize(new { outcome, auto.Shortfall }, RequirementEvaluator.Json), ct);
            await audit.WriteAsync("PREPARE_CHECK", CheckEntity, checkId, after: new { itemId = id, no, outcome, auto.Shortfall, rule = auto.Rule?.VersionId },
                legalEntityId: i.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>
    /// Confirms the latest prepared check (step-up, a person other than the preparer). The AUTO requirements are computed again: if any
    /// result changed the check is stale and must be prepared again. PASS → unit ELIGIBLE (construction HANDOVER_READY when it was
    /// TECHNICALLY_ACCEPTED); FAIL / INCOMPLETE → NOT_ELIGIBLE.
    /// </summary>
    public async Task<HandoverItemDto> ConfirmCheckAsync(long checkId, CancellationToken ct = default)
    {
        permissions.Ensure(HandoverPermissions.EligibilityConfirm);
        var c = await FirstAsync<(long Id, long ItemId, string Status, string Outcome, decimal ShortfallAmount, long? CreatedBy)>("""
            SELECT Id, ItemId, Status, Outcome, ShortfallAmount, CreatedBy FROM hdo.EligibilityCheck WHERE Id = @checkId AND IsDeleted = 0;
            """, new { checkId });
        if (c == default) throw new NotFoundException("Lần kiểm tra điều kiện", checkId);
        var i = await LoadAsync(c.ItemId, HandoverPermissions.EligibilityConfirm, ct);
        if (c.Status != "DRAFT" || i.LatestEligibilityCheckId != c.Id || i.Status is not ("PENDING_ELIGIBILITY" or "NOT_ELIGIBLE"))
            throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ xác nhận lần kiểm tra mới nhất chưa xác nhận.");
        if (c.CreatedBy == me.UserId) throw new BusinessRuleException("SOD_VIOLATION", "Người lập kiểm tra không tự xác nhận.");
        var stored = await ResultsAsync(c.Id);
        var auto = await evaluator.EvaluateAsync(i.LegalEntityId, i.ProjectId, i.PropertyId, i.TransactionId, i.ContractId, clock.BusinessToday, PlannedDate(i),
            null, ct);
        if (HandoverRequirements.Signature(auto.Results) != HandoverRequirements.Signature(stored))
            throw new BusinessRuleException("HDO_CHECK_STALE", "Số liệu đã thay đổi từ lúc lập kiểm tra – lập lại kiểm tra điều kiện.");
        var now = clock.UtcNow;
        var pass = c.Outcome == "PASS";
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE hdo.EligibilityCheck SET Status = 'CONFIRMED', ConfirmedBy = @UserId, ConfirmedAt = @now, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @checkId AND Status = 'DRAFT';
                    """, new { me.UserId, now, checkId }) == 0)
                throw new ConcurrencyConflictException();
            if (pass)
            {
                var unit = await properties.StatusesAsync(i.PropertyId, ct) ?? throw new NotFoundException("Căn", i.PropertyId);
                if (unit.ConstructionStatus == "TECHNICALLY_ACCEPTED")
                    await PropertyAsync(i, StatusDimensions.Construction, "HANDOVER_READY", TriggerKinds.Event, "Đủ điều kiện kỹ thuật bàn giao", null, ct);
                await PropertyAsync(i, StatusDimensions.Handover, "ELIGIBLE", TriggerKinds.Command, $"Xác nhận đủ điều kiện (lần {checkId})", null, ct);
                await MoveAsync(i, "ELIGIBLE", null, "Đủ điều kiện bàn giao", CheckEntity, checkId);
            }
            else if (i.Status != "NOT_ELIGIBLE")
                await MoveAsync(i, "NOT_ELIGIBLE", null, $"Kiểm tra điều kiện: {c.Outcome}", CheckEntity, checkId);
            await outbox.EnqueueAsync(new HandoverEligibilityConfirmed(me.TenantId, i.LegalEntityId, i.Id, checkId, i.PropertyId, c.Outcome, c.ShortfallAmount, now), ct);
            await audit.WriteAsync("CONFIRM_CHECK", CheckEntity, checkId, before: new { c.Status }, after: new { Status = "CONFIRMED", c.Outcome },
                legalEntityId: i.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(i.Id, ct);
    }

    // ----------------------------------------------------------------------------------------------------------------- appointment, notice, inspection

    /// <summary>The customer is invited to register a handover slot (ELIGIBLE / APPOINTMENT_CANCELLED → AWAITING_REGISTRATION).</summary>
    public Task<HandoverItemDto> InviteAsync(long id, ItemActionRequest r, CancellationToken ct = default) =>
        ActAsync(id, r.RowVersion, HandoverPermissions.AppointmentManage, ["ELIGIBLE", "APPOINTMENT_CANCELLED"], "AWAITING_REGISTRATION", "Mời đăng ký lịch bàn giao",
            null, null, ct);

    public async Task<HandoverItemDto> ScheduleAsync(long id, ScheduleRequest r, CancellationToken ct = default)
    {
        var at = Input.Required(r.AppointmentAt, "appointmentAt");
        if (at < clock.UtcNow.AddMinutes(-5)) throw ValidationException.For("appointmentAt", "Lịch hẹn phải ở tương lai.");
        var location = Input.Text(r.Location, "location", 255);
        return await ActAsync(id, r.RowVersion, HandoverPermissions.AppointmentManage, ["ELIGIBLE", "AWAITING_REGISTRATION"], "SCHEDULED",
            $"Hẹn bàn giao {clock.ToBusinessDate(at):dd/MM/yyyy}", "AppointmentAt = @at, AppointmentLocation = @location", new { at, location }, ct);
    }

    /// <summary>The written notice was sent (channel, time, copy of the notice). Sending a notice does not hand the unit over.</summary>
    public async Task<HandoverItemDto> NotifyAsync(long id, NoticeRequest r, CancellationToken ct = default)
    {
        var channel = Input.OneOf(r.Channel, "channel", HandoverStatus.NoticeChannels);
        var sentAt = Input.Required(r.SentAt, "sentAt");
        if (sentAt > clock.UtcNow.AddMinutes(5)) throw ValidationException.For("sentAt", "Thời điểm gửi không được ở tương lai.");
        var i = await LoadAsync(id, HandoverPermissions.AppointmentManage, ct);
        var doc = await RequireDocumentAsync(Input.Required(r.NoticeDocumentId, "noticeDocumentId"), i.LegalEntityId, "noticeDocumentId", ct);
        return await ActAsync(id, r.RowVersion, HandoverPermissions.AppointmentManage, ["SCHEDULED"], "NOTIFIED", $"Đã gửi thông báo bàn giao ({channel})",
            "NoticeChannel = @channel, NoticeSentAt = @sentAt, NoticeDocumentId = @docId", new { channel, sentAt, docId = doc.Id }, ct);
    }

    public Task<HandoverItemDto> StartInspectionAsync(long id, ItemActionRequest r, CancellationToken ct = default) =>
        ActAsync(id, r.RowVersion, HandoverPermissions.InspectionPerform, ["NOTIFIED"], "INSPECTING", "Bắt đầu kiểm tra hiện trạng cùng khách hàng",
            "InspectionStartedAt = @now", new { now = clock.UtcNow }, ct);

    /// <summary>
    /// Ends the on-site inspection: the inspection with the customer (if one was opened) must be completed or cancelled first, and no defect
    /// blocking the handover may be open – a blocking defect found with the customer means POSTPONED, not minutes (10 §8.7).
    /// </summary>
    public async Task<HandoverItemDto> FinishInspectionAsync(long id, InspectionRequest r, CancellationToken ct = default)
    {
        var note = Input.Optional(r.Note, "note", 2000);
        await EnsureNoOpenInspectionAsync(id);
        await EnsureNoBlockingDefectAsync(id);
        return await ActAsync(id, r.RowVersion, HandoverPermissions.InspectionPerform, ["INSPECTING"], "MINUTES_DRAFTING", "Kết thúc kiểm tra – lập biên bản",
            "InspectionNote = @note", new { note }, ct);
    }

    /// <summary>The customer refused to receive the unit (INSPECTING / MINUTES_DRAFTING, no signed minutes).</summary>
    public async Task<HandoverItemDto> RefuseAsync(long id, ItemActionRequest r, CancellationToken ct = default)
    {
        var reason = Input.Reason(r.Reason);
        var code = r.ReasonCode is null ? null : Input.Code(r.ReasonCode, "reasonCode");
        if (await ScalarAsync<int>("SELECT COUNT(*) FROM hdo.HandoverMinutes WHERE ItemId = @id AND Status = 'SIGNED' AND IsDeleted = 0;", new { id }) > 0)
            throw new BusinessRuleException("HDO_MINUTES_SIGNED", "Đã có biên bản ký – hủy biên bản trước khi ghi nhận khách từ chối.");
        return await ActAsync(id, r.RowVersion, HandoverPermissions.InspectionPerform, ["INSPECTING", "MINUTES_DRAFTING"], "REFUSED", reason,
            "ReasonCode = @code, Reason = @reason", new { code, reason }, ct);
    }

    public async Task<HandoverItemDto> PostponeAsync(long id, ItemActionRequest r, CancellationToken ct = default)
    {
        var reason = Input.Reason(r.Reason);
        var code = r.ReasonCode is null ? null : Input.Code(r.ReasonCode, "reasonCode");
        if (r.PostponedUntil is { } u && u < clock.BusinessToday) throw ValidationException.For("postponedUntil", "Ngày hoãn đến không được ở quá khứ.");
        await EnsureNoOpenInspectionAsync(id);
        return await ActAsync(id, r.RowVersion, HandoverPermissions.AppointmentManage, ["ELIGIBLE", "SCHEDULED", "NOTIFIED", "INSPECTING"], "POSTPONED", reason,
            "ReasonCode = @code, Reason = @reason, PostponedUntil = @until", new { code, reason, until = r.PostponedUntil }, ct);
    }

    public async Task<HandoverItemDto> CancelAppointmentAsync(long id, ItemActionRequest r, CancellationToken ct = default)
    {
        var reason = Input.Reason(r.Reason);
        var code = r.ReasonCode is null ? null : Input.Code(r.ReasonCode, "reasonCode");
        return await ActAsync(id, r.RowVersion, HandoverPermissions.AppointmentManage, ["SCHEDULED", "NOTIFIED"], "APPOINTMENT_CANCELLED", reason,
            "ReasonCode = @code, Reason = @reason, AppointmentAt = NULL, AppointmentLocation = NULL", new { code, reason }, ct);
    }

    /// <summary>After a refusal or a postponement the unit goes back to PENDING_ELIGIBILITY: a new check is needed (the old one no longer counts).</summary>
    public Task<HandoverItemDto> RecheckAsync(long id, ItemActionRequest r, CancellationToken ct = default) =>
        ActAsync(id, r.RowVersion, HandoverPermissions.EligibilityPrepare, ["REFUSED", "POSTPONED"], "PENDING_ELIGIBILITY", "Kiểm tra lại điều kiện bàn giao",
            """
            LatestEligibilityCheckId = NULL, AppointmentAt = NULL, AppointmentLocation = NULL, NoticeChannel = NULL, NoticeSentAt = NULL, NoticeDocumentId = NULL,
            InspectionStartedAt = NULL, InspectionNote = NULL, ReasonCode = NULL, Reason = NULL, PostponedUntil = NULL
            """, new { }, ct);

    // ----------------------------------------------------------------------------------------------------------------- minutes and completion

    /// <summary>
    /// Records the signed handover minutes (wet signature, scanned copy). The developer's signer must hold a HANDOVER_MINUTES signing
    /// authority valid on the handover date. Signing the minutes does not hand the unit over.
    /// </summary>
    public async Task<HandoverItemDto> RecordMinutesAsync(long id, MinutesRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(HandoverPermissions.MinutesSign);
        var rv = Input.RowVersion(r.RowVersion);
        var i = await LoadAsync(id, HandoverPermissions.MinutesSign, ct);
        await legalHolds.EnsureNotHeldAsync(i.PropertyId, i.TransactionId, "lập biên bản bàn giao", ct);
        if (i.Status != "MINUTES_DRAFTING") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ lập biên bản sau khi kiểm tra hiện trạng.");
        var date = Input.Required(r.HandoverDate, "handoverDate");
        if (date > clock.BusinessToday) throw ValidationException.For("handoverDate", "Ngày bàn giao không được ở tương lai.");
        if (i.InspectionStartedAt is { } started && date < clock.ToBusinessDate(started))
            throw ValidationException.For("handoverDate", "Ngày bàn giao không được trước ngày kiểm tra hiện trạng.");
        if (r.HandoverAreaM2 is <= 0) throw ValidationException.For("handoverAreaM2", "Diện tích phải lớn hơn 0.");
        if (r.ElectricMeterReading is < 0 || r.WaterMeterReading is < 0) throw ValidationException.For("meter", "Chỉ số đồng hồ không được âm.");
        if (r.KeysCount is < 0 || r.AccessCardsCount is < 0) throw ValidationException.For("keysCount", "Số lượng không được âm.");
        var signer = Input.Required(r.DeveloperSignerUserId, "developerSignerUserId");
        var u = (await users.GetUsersAsync([signer], ct)).FirstOrDefault();
        if (u is null || !u.IsActive || u.UserType != "INTERNAL")
            throw ValidationException.For("developerSignerUserId", "Người ký phải là người dùng nội bộ đang hoạt động.");
        var authority = await authorities.CheckAsync(signer, i.LegalEntityId, SigningScopes.HandoverMinutes, 0m, i.ProjectId, date, ct);
        if (!authority.Authorized) throw new BusinessRuleException("HDO_SIGNER_NOT_AUTHORIZED", authority.Message);
        var doc = await RequireDocumentAsync(Input.Required(r.SignedDocumentId, "signedDocumentId"), i.LegalEntityId, "signedDocumentId", ct);
        var customerOpinion = Input.Optional(r.CustomerOpinion, "customerOpinion", 4000);
        var developerOpinion = Input.Optional(r.DeveloperOpinion, "developerOpinion", 4000);
        var remediation = Input.Optional(r.RemediationCommitment, "remediationCommitment", 4000);
        await EnsureNoOpenInspectionAsync(id);
        await EnsureNoBlockingDefectAsync(id);
        // The defects still open are part of what the customer signs: listed in the minutes with the developer's remediation commitment (10 §8.5).
        var outstanding = await OpenDefectsAsync(id);
        if (outstanding.Count > 0 && remediation is null)
            throw ValidationException.For("remediationCommitment", "Còn lỗi chưa khắc phục – ghi cam kết khắc phục (thời hạn, cách làm) vào biên bản.");
        var outstandingJson = JsonSerializer.Serialize(outstanding.Select(x => x.Id).ToArray());
        var snapshot = JsonSerializer.Serialize(new
        {
            itemId = i.Id, i.PlanId, i.PropertyId, i.TransactionId, i.ContractId, i.CustomerId, i.AttemptNo, checkId = i.LatestEligibilityCheckId, handoverDate = date,
            r.HandoverAreaM2, r.ElectricMeterReading, r.WaterMeterReading, r.KeysCount, r.AccessCardsCount, signer, authority.AuthorityId,
            authority.AuthorizationDocNo, documentId = doc.Id, doc.CurrentVersionNo,
            outstandingDefects = outstanding.Select(x => new { x.Id, x.DefectNo, x.CategoryCode, x.Severity, x.Status }), remediation,
        }, RequirementEvaluator.Json);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("UPDATE hdo.HandoverItem SET UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId WHERE Id = @id AND Status = 'MINUTES_DRAFTING' AND RowVersion = @rv;",
                    new { me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            if (await ScalarAsync<int>("SELECT COUNT(*) FROM hdo.HandoverMinutes WITH (UPDLOCK, HOLDLOCK) WHERE ItemId = @id AND Status = 'SIGNED' AND IsDeleted = 0;",
                    new { id }) > 0)
                throw new BusinessRuleException("HDO_MINUTES_SIGNED", "Lần bàn giao đã có biên bản ký – hủy biên bản cũ trước.");
            var no = $"BBBG{await ScalarAsync<long>("SELECT NEXT VALUE FOR hdo.MinutesNo;"):000000}";
            var minutesId = await ScalarAsync<long>("""
                INSERT INTO hdo.HandoverMinutes (TenantId, LegalEntityId, MinutesNo, ItemId, HandoverDate, HandoverAreaM2, ElectricMeterReading, WaterMeterReading,
                    KeysCount, AccessCardsCount, CustomerOpinion, DeveloperOpinion, DeveloperSignerUserId, SigningAuthorityId, SignatureMethod, SignedDocumentId,
                    DataSnapshotJson, OutstandingDefectIdsJson, RemediationCommitment, Status, CreatedBy)
                OUTPUT INSERTED.Id
                VALUES (@TenantId, @LegalEntityId, @no, @id, @date, @HandoverAreaM2, @ElectricMeterReading, @WaterMeterReading, @KeysCount, @AccessCardsCount,
                    @customerOpinion, @developerOpinion, @signer, @AuthorityId, 'WET_SCANNED', @docId, @snapshot, @outstandingJson, @remediation, 'SIGNED', @UserId);
                """, new { me.TenantId, i.LegalEntityId, no, id, date, r.HandoverAreaM2, r.ElectricMeterReading, r.WaterMeterReading, r.KeysCount,
                r.AccessCardsCount, customerOpinion, developerOpinion, signer, authority.AuthorityId, docId = doc.Id, snapshot, outstandingJson, remediation,
                me.UserId });
            await audit.WriteAsync("RECORD_MINUTES", MinutesEntity, minutesId, after: new { no, itemId = id, date, signer, authority.AuthorityId, docId = doc.Id,
                    outstanding = outstanding.Count },
                legalEntityId: i.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Voids signed minutes before completion (a wrong scan, wrong data) – a new minutes record replaces them.</summary>
    public async Task<HandoverItemDto> VoidMinutesAsync(long minutesId, VoidMinutesRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(HandoverPermissions.MinutesSign);
        var reason = Input.Reason(r.Reason);
        var m = await FirstAsync<(long Id, long ItemId, string Status)>("SELECT Id, ItemId, Status FROM hdo.HandoverMinutes WHERE Id = @minutesId AND IsDeleted = 0;",
            new { minutesId });
        if (m == default) throw new NotFoundException("Biên bản bàn giao", minutesId);
        var i = await LoadAsync(m.ItemId, HandoverPermissions.MinutesSign, ct);
        if (m.Status != "SIGNED" || i.Status != "MINUTES_DRAFTING")
            throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ hủy biên bản đã ký của lần bàn giao chưa hoàn tất.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE hdo.HandoverMinutes SET Status = 'VOIDED', VoidReason = @reason, VoidedBy = @UserId, VoidedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(),
                        UpdatedBy = @UserId
                    WHERE Id = @minutesId AND Status = 'SIGNED';
                    """, new { reason, me.UserId, minutesId }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("VOID_MINUTES", MinutesEntity, minutesId, before: new { m.Status }, after: new { Status = "VOIDED", reason },
                legalEntityId: i.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(i.Id, ct);
    }

    /// <summary>
    /// Completes the handover (step-up, a person other than the recorder of the minutes). Requires signed minutes and a confirmed PASS check;
    /// every AUTO requirement is computed again on the handover date (financial ones against the approved rule) – any FAIL or NOT_CHECKED
    /// refuses with HDO_NOT_ELIGIBLE and the shortfall. Then, in one transaction: unit HANDED_OVER (HANDOVER and OCCUPANCY dimensions), deal
    /// HANDED_OVER, ON_HANDOVER installments dated, outbox Handover.Completed. Warranty is not started here (BQ-55). Defects still open (all
    /// listed in the minutes, none blocking) make it HANDED_OVER_WITH_DEFECTS until the last one is closed (ADR-023, BQ-54).
    /// </summary>
    public async Task<HandoverItemDto> CompleteAsync(long id, ItemActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(HandoverPermissions.HandoverComplete);
        var rv = Input.RowVersion(r.RowVersion);
        var i = await LoadAsync(id, HandoverPermissions.HandoverComplete, ct);
        await legalHolds.EnsureNotHeldAsync(i.PropertyId, i.TransactionId, "hoàn tất bàn giao", ct);
        if (i.Status != "MINUTES_DRAFTING") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ hoàn tất khi đã lập biên bản bàn giao.");
        var m = await FirstAsync<(long Id, DateOnly HandoverDate, long? CreatedBy, string? Outstanding)>("""
            SELECT Id, HandoverDate, CreatedBy, OutstandingDefectIdsJson FROM hdo.HandoverMinutes WHERE ItemId = @id AND Status = 'SIGNED' AND IsDeleted = 0;
            """, new { id });
        if (m == default) throw new BusinessRuleException("HDO_MINUTES_REQUIRED", "Chưa có biên bản bàn giao đã ký.");
        if (m.CreatedBy == me.UserId) throw new BusinessRuleException("SOD_VIOLATION", "Người ghi nhận biên bản không tự hoàn tất bàn giao.");
        var check = await FirstAsync<(long Id, string Status, string Outcome)>("SELECT Id, Status, Outcome FROM hdo.EligibilityCheck WHERE Id = @c;",
            new { c = i.LatestEligibilityCheckId ?? -1 });
        if (check is not { Status: "CONFIRMED", Outcome: "PASS" })
            throw new BusinessRuleException("HDO_NOT_ELIGIBLE", "Không có lần kiểm tra điều kiện đã xác nhận đạt.");
        var auto = await evaluator.EvaluateAsync(i.LegalEntityId, i.ProjectId, i.PropertyId, i.TransactionId, i.ContractId, clock.BusinessToday, null,
            m.HandoverDate, ct);
        var failed = auto.Results.Where(x => x.Result is "FAIL" or "NOT_CHECKED").ToList();
        if (failed.Count > 0)
        {
            var details = failed.ToDictionary(x => x.RequirementCode, x => new[] { x.Message ?? x.Result });
            if (auto.Shortfall > 0) details["shortfallAmount"] = [auto.Shortfall.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)];
            throw new BusinessRuleException("HDO_NOT_ELIGIBLE", $"Điều kiện bàn giao không còn đạt tại ngày {m.HandoverDate:dd/MM/yyyy}.", details);
        }
        // Every defect still open must be one the customer signed for in the minutes; a defect recorded after them means new minutes.
        var listed = m.Outstanding is null ? [] : JsonSerializer.Deserialize<long[]>(m.Outstanding) ?? [];
        var open = await OpenDefectsAsync(id);
        if (open.Any(x => !listed.Contains(x.Id)))
            throw new BusinessRuleException("HDO_MINUTES_OUTDATED", "Có lỗi mới ghi nhận sau biên bản – hủy biên bản và lập lại (liệt kê đủ tồn tại).");
        var to = open.Count > 0 ? "HANDED_OVER_WITH_DEFECTS" : "HANDED_OVER";
        var now = clock.UtcNow;
        var at = HandoverInstant(m.HandoverDate, now);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE hdo.HandoverItem SET Status = @to, IsActive = CASE WHEN @to = 'HANDED_OVER' THEN 0 ELSE 1 END, ActualHandoverAt = @at,
                        CompletedBy = @UserId, ClosedAt = CASE WHEN @to = 'HANDED_OVER' THEN @now END, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'MINUTES_DRAFTING' AND RowVersion = @rv;
                    """, new { to, at, me.UserId, now, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            var label = open.Count > 0 ? $"Hoàn tất bàn giao – còn {open.Count} tồn tại cần khắc phục" : "Hoàn tất bàn giao";
            await HistoryAsync(id, i.Status, to, label, MinutesEntity, m.Id);
            await PropertyAsync(i, StatusDimensions.Handover, to, TriggerKinds.Command, label, at, ct);
            var unit = await properties.StatusesAsync(i.PropertyId, ct);
            if (unit?.OccupancyStatus == "NOT_IN_USE")
                await PropertyAsync(i, StatusDimensions.Occupancy, "HANDED_OVER", TriggerKinds.Command, "Hoàn tất bàn giao", at, ct);
            await sales.MarkHandedOverAsync(i.TransactionId, id, at, ct);
            var dated = await schedules.SetHandoverDueDatesAsync(i.TransactionId, m.HandoverDate, ct);
            if (auto.Rule is { } rule)
                await rules.RecordEvaluationAsync(rule, Entity, id,
                    JsonSerializer.Serialize(new { itemId = id, asOf = m.HandoverDate, minutesId = m.Id }, RequirementEvaluator.Json),
                    JsonSerializer.Serialize(new { outcome = "PASS", auto.Shortfall }, RequirementEvaluator.Json), ct);
            await outbox.EnqueueAsync(new HandoverCompleted(me.TenantId, i.LegalEntityId, id, i.PlanId, i.PropertyId, i.TransactionId, i.ContractId, m.Id,
                m.HandoverDate, dated, now, to, open.Count), ct);
            await audit.WriteAsync("COMPLETE", Entity, id, before: new { i.Status }, after: new { Status = to, m.HandoverDate, minutesId = m.Id, dated,
                    outstanding = open.Count },
                legalEntityId: i.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public static IReadOnlyList<RequirementDefinition> Requirements() => HandoverRequirements.All;

    // ----------------------------------------------------------------------------------------------------------------- for inspections and defects

    internal async Task<ItemRef> ItemRefAsync(long id, string permission, CancellationToken ct)
    {
        var i = await LoadAsync(id, permission, ct);
        return new ItemRef(i.Id, i.LegalEntityId, i.ProjectId, i.PropertyId, i.TransactionId, i.Status, i.IsActive);
    }

    /// <summary>
    /// Called by the defect service in the transaction that closes or cancels a defect: a unit handed over with defects becomes HANDED_OVER
    /// when none of its defects is open any more. The handover date and the person who completed it do not change.
    /// </summary>
    internal async Task ClearDefectsIfDoneAsync(long itemId, CancellationToken ct)
    {
        await ExecAsync("SELECT Id FROM hdo.HandoverItem WITH (UPDLOCK, HOLDLOCK) WHERE Id = @itemId;", new { itemId });
        var i = await FirstAsync<Row>($"{Select} WHERE i.Id = @itemId;", new { itemId });
        if (i is not { Status: "HANDED_OVER_WITH_DEFECTS" } || (await OpenDefectsAsync(itemId)).Count > 0) return;
        var now = clock.UtcNow;
        await MoveAsync(i, "HANDED_OVER", "IsActive = 0, ClosedAt = SYSUTCDATETIME()", "Đã khắc phục xong mọi tồn tại", null, null);
        await PropertyAsync(i, StatusDimensions.Handover, "HANDED_OVER", TriggerKinds.Command, "Đã khắc phục xong mọi tồn tại", null, ct);
        await outbox.EnqueueAsync(new HandoverDefectsCleared(me.TenantId, i.LegalEntityId, i.Id, i.PropertyId, now), ct);
        await audit.WriteAsync("DEFECTS_CLEARED", Entity, i.Id, before: new { i.Status }, after: new { Status = "HANDED_OVER" }, legalEntityId: i.LegalEntityId,
            ct: ct);
    }

    private async Task<List<(long Id, string DefectNo, string CategoryCode, string Severity, string Status)>> OpenDefectsAsync(long itemId) =>
        (await QueryAsync<(long, string, string, string, string)>("""
            SELECT Id, DefectNo, CategoryCode, Severity, Status FROM hdo.Defect
            WHERE ItemId = @itemId AND Status NOT IN ('CLOSED', 'CANCELLED') AND IsDeleted = 0 ORDER BY Id;
            """, new { itemId })).ToList();

    private async Task EnsureNoBlockingDefectAsync(long itemId)
    {
        var blocking = await QueryAsync<string>("""
            SELECT DefectNo FROM hdo.Defect WHERE ItemId = @itemId AND BlocksHandover = 1 AND Status NOT IN ('CLOSED', 'CANCELLED') AND IsDeleted = 0;
            """, new { itemId });
        if (blocking.Any())
            throw new BusinessRuleException("HDO_BLOCKING_DEFECTS", $"Còn lỗi chặn bàn giao chưa khắc phục: {string.Join(", ", blocking)} – hoãn bàn giao.");
    }

    private async Task EnsureNoOpenInspectionAsync(long itemId)
    {
        if (await ScalarAsync<int>("SELECT COUNT(*) FROM hdo.Inspection WHERE ItemId = @itemId AND Status = 'IN_PROGRESS' AND IsDeleted = 0;", new { itemId }) > 0)
            throw new BusinessRuleException("HDO_INSPECTION_OPEN", "Lần kiểm tra hiện trạng đang diễn ra – hoàn tất hoặc hủy trước.");
    }

    // ----------------------------------------------------------------------------------------------------------------- helpers

    /// <summary>The handover instant recorded on the property: the handover date at 10:00 Vietnam time, never later than now.</summary>
    internal static DateTime HandoverInstant(DateOnly date, DateTime now)
    {
        var at = date.ToDateTime(new TimeOnly(3, 0), DateTimeKind.Utc);
        return at > now ? now : at;
    }

    private async Task<HandoverItemDto> ActAsync(long id, string? rowVersion, string permission, string[] from, string to, string reason, string? set,
        object? values, CancellationToken ct)
    {
        permissions.Ensure(permission);
        var rv = Input.RowVersion(rowVersion);
        var i = await LoadAsync(id, permission, ct);
        if (!from.Contains(i.Status)) throw new BusinessRuleException("INVALID_TRANSITION", $"Không chuyển từ {i.Status} sang {to}.");
        await Db.InTransactionAsync(async () =>
        {
            var p = new DynamicParameters(values);
            p.AddDynamicParams(new { to, me.UserId, id, rv, from = i.Status });
            if (await ExecAsync($"""
                    UPDATE hdo.HandoverItem SET Status = @to{(set is null ? "" : ", " + set)}, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = @from AND RowVersion = @rv;
                    """, p) == 0)
                throw new ConcurrencyConflictException();
            await HistoryAsync(id, i.Status, to, reason, null, null);
            var unit = await properties.StatusesAsync(i.PropertyId, ct);
            if (unit is not null && unit.HandoverStatus != to && !(i.Status == "NOT_ELIGIBLE" && to == "PENDING_ELIGIBILITY"))
                await PropertyAsync(i, StatusDimensions.Handover, to, TriggerKinds.Command, reason, null, ct);
            await audit.WriteAsync(to, Entity, id, before: new { i.Status }, after: new { Status = to, reason }, legalEntityId: i.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    private async Task MoveAsync(Row i, string to, string? set, string reason, string? sourceType, long? sourceId)
    {
        if (await ExecAsync($"""
                UPDATE hdo.HandoverItem SET Status = @to{(set is null ? "" : ", " + set)}, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @Id AND Status = @Status;
                """, new { to, me.UserId, i.Id, i.Status }) == 0)
            throw new ConcurrencyConflictException();
        await HistoryAsync(i.Id, i.Status, to, reason, sourceType, sourceId);
    }

    private Task HistoryAsync(long itemId, string from, string to, string? reason, string? sourceType, long? sourceId) =>
        ExecAsync("""
            INSERT INTO hdo.HandoverItemStatusHistory (TenantId, ItemId, FromStatus, ToStatus, Reason, SourceType, SourceId)
            VALUES (@TenantId, @itemId, @from, @to, @reason, @sourceType, @sourceId);
            """, new { me.TenantId, itemId, from, to, reason = reason is { Length: > 1000 } x ? x[..1000] : reason, sourceType, sourceId });

    private Task<StatusChangeResult> PropertyAsync(Row i, string dimension, string to, string kind, string reason, DateTime? effectiveAt, CancellationToken ct) =>
        status.ChangeAsync(new StatusChangeCommand(i.PropertyId, dimension, to, Module, kind, "HandoverItem", i.Id, null, reason, effectiveAt,
            TransactionId: i.TransactionId), ct);

    private async Task<List<RequirementResult>> ManualAsync(IReadOnlyList<ManualResultInput> input, long legalEntityId, CancellationToken ct)
    {
        var manual = HandoverRequirements.All.Where(d => d.Mode == "MANUAL").ToList();
        foreach (var x in input)
            if (manual.All(d => d.Code != x.RequirementCode))
                throw ValidationException.For("manual", $"Yêu cầu {x.RequirementCode} không phải yêu cầu nhập tay.");
        if (input.GroupBy(x => x.RequirementCode).Any(g => g.Count() > 1)) throw ValidationException.For("manual", "Mỗi yêu cầu nhập một lần.");
        var list = new List<RequirementResult>();
        foreach (var d in manual)
        {
            var x = input.FirstOrDefault(m => m.RequirementCode == d.Code);
            var result = x is null ? "NOT_CHECKED" : Input.OneOf(x.Result, $"manual.{d.Code}.result", HandoverStatus.ManualResults);
            var note = Input.Optional(x?.Note, $"manual.{d.Code}.note", 1000);
            long? docId = null;
            if (x?.EvidenceDocumentId is { } evidence) docId = (await RequireDocumentAsync(evidence, legalEntityId, $"manual.{d.Code}.evidenceDocumentId", ct)).Id;
            if (result is "FAIL" or "NOT_APPLICABLE" && note is null) throw ValidationException.For($"manual.{d.Code}.note", "Ghi chú lý do.");
            if (result == "PASS" && note is null && docId is null)
                throw ValidationException.For($"manual.{d.Code}", "Kết quả đạt cần chứng từ hoặc ghi chú đối chiếu.");
            list.Add(new RequirementResult(d.Code, d.Group, "MANUAL", result, x is null ? "Chưa ghi nhận." : null, null, docId, null, note));
        }
        return list;
    }

    private static List<RequirementResult> Order(IEnumerable<RequirementResult> results)
    {
        var order = HandoverRequirements.All.Select((d, n) => (d.Code, n)).ToDictionary(x => x.Code, x => x.n);
        return results.OrderBy(x => order[x.RequirementCode]).ToList();
    }

    private static DateOnly? PlannedDate(Row i) => i.AppointmentAt is { } a ? DateOnly.FromDateTime(a.AddHours(7)) : i.PlannedDate;

    private async Task<DocumentRef> RequireDocumentAsync(long documentId, long legalEntityId, string field, CancellationToken ct)
    {
        var doc = await documents.GetAsync(documentId, ct);
        if (doc is null || doc.LegalEntityId != legalEntityId) throw ValidationException.For(field, "Tài liệu không tồn tại hoặc không thuộc pháp nhân.");
        return doc;
    }

    private async Task<IReadOnlyDictionary<long, string>> TransactionNumbersAsync(IReadOnlyCollection<long> ids, CancellationToken ct) =>
        ids.Count == 0 ? new Dictionary<long, string>() : await transactionDirectory.NumbersAsync(ids, ct);

    private async Task<List<RequirementResult>> ResultsAsync(long checkId) =>
        (await QueryAsync<RequirementResult>("""
            SELECT RequirementCode, GroupCode, EvaluationMode, Result, Message, EvidenceJson, EvidenceDocumentId, ShortfallAmount, Note
            FROM hdo.EligibilityCheckResult WHERE CheckId = @checkId ORDER BY Id;
            """, new { checkId })).ToList();

    private async Task<List<EligibilityCheckDto>> ChecksAsync(long itemId)
    {
        var checks = (await QueryAsync<CheckRow>("""
            SELECT Id, ItemId, CheckNo, AsOfDate, Outcome, ShortfallAmount, FinancialRuleVersionId, Status, CreatedBy, CreatedAt, ConfirmedBy, ConfirmedAt
            FROM hdo.EligibilityCheck WHERE ItemId = @itemId AND IsDeleted = 0 ORDER BY CheckNo DESC;
            """, new { itemId })).ToList();
        var list = new List<EligibilityCheckDto>();
        foreach (var c in checks)
        {
            var results = (await ResultsAsync(c.Id)).Select(x => new CheckResultDto(x.RequirementCode, x.GroupCode, x.EvaluationMode, x.Result, x.Message,
                x.EvidenceJson, x.EvidenceDocumentId, x.ShortfallAmount, x.Note)).ToList();
            list.Add(new EligibilityCheckDto(c.Id, c.ItemId, c.CheckNo, c.AsOfDate, c.Outcome, c.ShortfallAmount, c.FinancialRuleVersionId, c.Status, c.CreatedBy,
                c.CreatedAt, c.ConfirmedBy, c.ConfirmedAt, results));
        }
        return list;
    }

    private async Task<Row> LoadAsync(long id, string permission, CancellationToken ct)
    {
        var i = await FirstAsync<Row>($"{Select} WHERE i.Id = @id AND i.IsDeleted = 0;", new { id });
        if (i is null || !(await access.ForPermissionAsync(permission, ct)).Allows(i.ProjectId)) throw new NotFoundException("Căn bàn giao", id);
        return i;
    }

    private static HandoverItemDto Map(Row i, string? propertyCode, string? transactionNo, string? contractNo, EligibilityCheckDto? latest,
        IReadOnlyList<EligibilityCheckDto> checks, IReadOnlyList<MinutesDto> minutes, IReadOnlyList<ItemHistoryDto> history,
        IReadOnlyList<InspectionSummaryDto> inspections, IReadOnlyList<DefectSummaryDto> defects) =>
        new(i.Id, i.PlanId, i.PlanNo, i.LegalEntityId, i.ProjectId, i.PropertyId, propertyCode, i.TransactionId, transactionNo, i.ContractId, contractNo,
            i.CustomerId, i.AttemptNo, i.PlannedDate, i.Status, i.IsActive, i.LatestEligibilityCheckId, i.AppointmentAt, i.AppointmentLocation, i.NoticeChannel,
            i.NoticeSentAt, i.NoticeDocumentId, i.InspectionStartedAt, i.InspectionNote, i.ActualHandoverAt, i.CompletedBy, i.ReasonCode, i.Reason,
            i.PostponedUntil, i.CreatedBy, i.CreatedAt, Convert.ToBase64String(i.RowVersion), latest, checks, minutes, history, inspections, defects);

    private const string Select = """
        SELECT i.Id, i.PlanId, p.PlanNo, i.LegalEntityId, i.ProjectId, i.PropertyId, i.TransactionId, i.ContractId, i.CustomerId, i.AttemptNo, i.PlannedDate,
               i.Status, i.IsActive, i.LatestEligibilityCheckId, i.AppointmentAt, i.AppointmentLocation, i.NoticeChannel, i.NoticeSentAt, i.NoticeDocumentId,
               i.InspectionStartedAt, i.InspectionNote, i.ActualHandoverAt, i.CompletedBy, i.ReasonCode, i.Reason, i.PostponedUntil, i.CreatedBy, i.CreatedAt,
               i.RowVersion
        FROM hdo.HandoverItem i JOIN hdo.HandoverPlan p ON p.Id = i.PlanId
        """;

    private const string MinutesSelect = """
        SELECT Id, MinutesNo, ItemId, HandoverDate, HandoverAreaM2, ElectricMeterReading, WaterMeterReading, KeysCount, AccessCardsCount, CustomerOpinion,
               DeveloperOpinion, DeveloperSignerUserId, SigningAuthorityId, SignatureMethod, SignedDocumentId, OutstandingDefectIdsJson, RemediationCommitment, Status,
               VoidReason, VoidedBy, VoidedAt, CreatedBy, CreatedAt
        FROM hdo.HandoverMinutes
        """;

    private sealed record Row(long Id, long PlanId, string PlanNo, long LegalEntityId, long ProjectId, long PropertyId, long TransactionId, long ContractId,
        long CustomerId, short AttemptNo, DateOnly? PlannedDate, string Status, bool IsActive, long? LatestEligibilityCheckId, DateTime? AppointmentAt,
        string? AppointmentLocation, string? NoticeChannel, DateTime? NoticeSentAt, long? NoticeDocumentId, DateTime? InspectionStartedAt, string? InspectionNote,
        DateTime? ActualHandoverAt, long? CompletedBy, string? ReasonCode, string? Reason, DateOnly? PostponedUntil, long? CreatedBy, DateTime CreatedAt,
        byte[] RowVersion);

    private sealed record CheckRow(long Id, long ItemId, int CheckNo, DateOnly AsOfDate, string Outcome, decimal ShortfallAmount, long? FinancialRuleVersionId,
        string Status, long? CreatedBy, DateTime CreatedAt, long? ConfirmedBy, DateTime? ConfirmedAt);
}
