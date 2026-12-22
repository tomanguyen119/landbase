using LandBase.Modules.Collection.Contracts;
using LandBase.Modules.Contract.Contracts;
using LandBase.Modules.Legal.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Property.Contracts;
using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Contract;

public sealed record ContractCreateRequest(long? TransactionId, long? TemplateId, long? DocumentId, long? SignerUserId, DateOnly? ExpectedSignDate,
    string? ChangeNote);
public sealed record ContractVersionRequest(string? RowVersion, long? DocumentId, long? TemplateId, long? SignerUserId, DateOnly? ExpectedSignDate,
    string? ChangeNote);
public sealed record ContractRunChecksRequest(string? RowVersion, bool SubmitForReview);
public sealed record ContractLegalReviewRequest(string? RowVersion, string? Decision, string? Note);
public sealed record ContractRecordSignedRequest(string? RowVersion, DateOnly? SignedDate, long? SignedDocumentId);
public sealed record ContractActionRequest(string? RowVersion, string? Reason);
/// <param name="Search">ADR-105: part of the contract number – what the contract pickers search by.</param>
/// <param name="Ids">ADR-127: only these contracts (the "Đã tất toán" filter, ids from ContractOverviewService); null = no restriction.</param>
/// <param name="Sort">ADR-127: no, value, date (signed or expected), created; "-" = descending; default newest first.</param>
public sealed record ContractListQuery(long? TransactionId = null, long? ProjectId = null, string? Status = null, int Page = 1, int PageSize = 50,
    IReadOnlyList<CustomFieldFilter>? CustomFields = null, string? Search = null, IReadOnlyCollection<long>? Ids = null, string? Sort = null,
    DateOnly? DateFrom = null, DateOnly? DateTo = null);

/// <param name="VersionKind">CONTENT, or PAYMENT_METHOD_AMENDMENT for the amendment of a signed contract (ADR-090).</param>
public sealed record ContractVersionDto(int VersionNo, long DocumentId, int DocumentVersionNo, string ContentSha256, string? ChangeNote, long? CreatedBy,
    DateTime CreatedAt, ContractSnapshot Snapshot, string VersionKind = "CONTENT", long? PaymentMethodChangeId = null);
public sealed record ContractCheckDto(int RunNo, int VersionNo, string CheckCode, string Result, string Message, string? DetailJson, DateOnly AsOfDate,
    DateTime CreatedAt);
public sealed record ContractDto(long Id, string ContractNo, long LegalEntityId, string ContractKind, long TransactionId, string? TransactionNo,
    long ProjectId, long SubdivisionId, long PropertyId, long SalesUserId, long TemplateId, long QuotationId, long PaymentPlanTemplateId,
    decimal ContractValueExVat, decimal LandValueDeductible, decimal VatAmount, decimal MaintenanceFee, decimal ContractValueIncVat,
    DateOnly ExpectedSignDate, long SignerUserId, int CurrentVersionNo, int? ApprovedVersionNo, int LastCheckRunNo, string Status,
    long? LegalReviewedBy, DateTime? LegalReviewedAt, string? LegalReviewNote, long? SubmittedBy, DateTime? SubmittedAt, long? ApprovedBy,
    DateTime? ApprovedAt, string? SignatureMethod, DateOnly? SignedDate, DateOnly? EffectiveDate, long? SignedDocumentId, long? SignedRecordedBy,
    DateTime? SignedRecordedAt, long? SignedVerifiedBy, DateTime? SignedVerifiedAt, string? CancelReason, DateTime? CancelledAt, long? CreatedBy,
    DateTime CreatedAt, string RowVersion, IReadOnlyList<ContractVersionDto> Versions, IReadOnlyList<ContractCheckDto> LatestChecks)
{
    public bool HasFail => LatestChecks.Any(c => c.Result == "FAIL");
    /// <summary>The payment method of the contract and its late-penalty terms, read-only (ADR-089).</summary>
    public PaymentMethodSummary? PaymentMethod { get; init; }
}

/// <summary>
/// Sale contracts, slice 1 (03 §2.5 P-E, §3.6, ADR-020) – wet signature only. A contract is drafted from a DEPOSITED deal with its values copied
/// from the accepted quotation (never re-priced); each version is an uploaded file + a data snapshot hashed with SHA-256; ten checks run before
/// legal review and again on the signing date; author ≠ legal reviewer ≠ approver (workflow SALE_CONTRACT) and recorder of the signed copy ≠
/// verifier. Verification signs the contract, moves the deal to CONTRACT_SIGNED and replaces the deposit schedule by the contract schedule in
/// one database transaction. AI never approves or signs (HumanOnly permissions).
/// </summary>
public sealed class ContractService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access, ISalesContracting sales,
    ISalesTransactionDirectory transactions, IPaymentSchedules schedules, ContractChecker checker, TemplateService templates, IUserDirectory users, IWorkflowEngine workflow, IOutbox outbox,
    IAuditLog audit, IClock clock, ICustomFieldQuery customFields, IPaymentMethodDirectory methods, ILegalHoldQuery legalHolds) : RepositoryBase(db)
{
    public const string Entity = "ctr.Contract";

    public async Task<ContractDto> CreateAsync(ContractCreateRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ContractPermissions.ContractCreate);
        var txId = Input.Required(r.TransactionId, "transactionId");
        var deal = await DealAsync(txId, ContractPermissions.ContractCreate, ct);
        if (deal.Status != "DEPOSITED" || deal.AcceptedQuotation is null)
            throw new BusinessRuleException("CTR_DEAL_NOT_READY", "Chỉ soạn hợp đồng cho giao dịch đã nộp đủ cọc (DEPOSITED) và có báo giá đã chấp nhận.");
        var change = Input.Optional(r.ChangeNote, "changeNote", 1000);
        var draft = await PrepareAsync(deal, Input.Required(r.TemplateId, "templateId"), Input.Required(r.DocumentId, "documentId"),
            Input.Required(r.SignerUserId, "signerUserId"), Input.Required(r.ExpectedSignDate, "expectedSignDate"), ct);
        var q = deal.AcceptedQuotation;
        try
        {
            var id = await Db.InTransactionAsync(async () =>
            {
                var no = $"HD{await ScalarAsync<long>("SELECT NEXT VALUE FOR ctr.ContractNo;"):00000000}";
                var newId = await ScalarAsync<long>("""
                    INSERT INTO ctr.Contract (TenantId, LegalEntityId, ContractNo, Direction, ContractKind, TransactionId, ProjectId, SubdivisionId, PropertyId,
                        SalesUserId, TemplateId, QuotationId, PaymentPlanTemplateId, ContractValueExVat, LandValueDeductible, VatAmount, MaintenanceFee,
                        ContractValueIncVat, ExpectedSignDate, SignerUserId, CurrentVersionNo, Status, CreatedBy)
                    OUTPUT INSERTED.Id
                    VALUES (@TenantId, @LegalEntityId, @no, 'SALE', @Kind, @TransactionId, @ProjectId, @SubdivisionId, @PropertyId, @SalesUserId, @TemplateId,
                        @QuotationId, @PlanId, @ExVat, @Land, @Vat, @Fee, @IncVat, @ExpectedSignDate, @SignerUserId, 1, 'DRAFT', @UserId);
                    """, new
                {
                    me.TenantId, deal.LegalEntityId, no, Kind = draft.TemplateKind, deal.TransactionId, deal.ProjectId, deal.SubdivisionId, deal.PropertyId,
                    deal.SalesUserId, draft.Snapshot.TemplateId, QuotationId = q.Id, PlanId = q.PaymentPlanTemplateId, ExVat = q.NetPriceExVat,
                    Land = q.LandValueDeductible, Vat = q.VatAmount, Fee = q.MaintenanceFee, IncVat = q.NetPriceExVat + q.VatAmount,
                    draft.Snapshot.ExpectedSignDate, draft.Snapshot.SignerUserId, me.UserId,
                });
                await InsertVersionAsync(newId, deal.LegalEntityId, 1, draft, change ?? "Bản soạn đầu tiên");
                await sales.StartDraftingAsync(deal.TransactionId, newId, no, ct);
                await audit.WriteAsync("CREATE", Entity, newId, after: new { no, deal.TransactionId, q.QuotationNo, draft.Snapshot.TemplateId, Value = q.NetPriceExVat + q.VatAmount },
                    legalEntityId: deal.LegalEntityId, ct: ct);
                return newId;
            }, ct: ct);
            return await GetAsync(id, ct);
        }
        catch (SqlException e) when (e.Number is 2601 or 2627)
        {
            throw new ConflictException("Giao dịch đã có hợp đồng đang xử lý.", "CTR_CONTRACT_EXISTS");
        }
    }

    /// <summary>A new version (DRAFT only): new file and/or template, signer, expected date; the snapshot is rebuilt from the live deal.</summary>
    public async Task<ContractDto> NewVersionAsync(long id, ContractVersionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ContractPermissions.ContractCreate);
        var rv = Input.RowVersion(r.RowVersion);
        var c = await LoadAsync(id, ContractPermissions.ContractCreate, ct);
        if (c.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ lập phiên bản mới khi hợp đồng đang soạn (DRAFT).");
        var change = Input.Text(r.ChangeNote, "changeNote", 1000);
        var deal = await DealAsync(c.TransactionId, ContractPermissions.ContractCreate, ct);
        if (deal.AcceptedQuotation?.Id != c.QuotationId)
            throw new BusinessRuleException("CTR_QUOTATION_CHANGED", "Báo giá chấp nhận của giao dịch đã thay đổi – hủy hợp đồng này và soạn lại.");
        var current = await VersionSnapshotAsync(id, c.CurrentVersionNo);
        var draft = await PrepareAsync(deal, r.TemplateId ?? c.TemplateId, r.DocumentId ?? current.DocumentId, r.SignerUserId ?? c.SignerUserId,
            r.ExpectedSignDate ?? c.ExpectedSignDate, ct);
        if (draft.TemplateKind != c.ContractKind)
            throw ValidationException.For("templateId", "Mẫu phải cùng loại hợp đồng.");
        var version = c.CurrentVersionNo + 1;
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE ctr.Contract SET CurrentVersionNo = @version, TemplateId = @TemplateId, SignerUserId = @SignerUserId,
                        ExpectedSignDate = @ExpectedSignDate, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND RowVersion = @rv;
                    """, new { version, draft.Snapshot.TemplateId, draft.Snapshot.SignerUserId, draft.Snapshot.ExpectedSignDate, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await InsertVersionAsync(id, c.LegalEntityId, version, draft, change);
            await audit.WriteAsync("NEW_VERSION", Entity, id, before: new { c.CurrentVersionNo }, after: new { CurrentVersionNo = version, change },
                legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>
    /// Runs the ten checks on the current version (as of the expected signing date) and records them. With <c>submitForReview</c> (author side,
    /// DRAFT) and no FAIL, the contract goes to LEGAL_REVIEW.
    /// </summary>
    public async Task<ContractDto> RunChecksAsync(long id, ContractRunChecksRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ContractPermissions.ContractCheck);
        if (r.SubmitForReview) permissions.Ensure(ContractPermissions.ContractCreate);
        var rv = r.SubmitForReview ? Input.RowVersion(r.RowVersion) : null;
        var c = await LoadAsync(id, ContractPermissions.ContractCheck, ct);
        if (!ContractStatus.Cancellable.Contains(c.Status)) throw new BusinessRuleException("INVALID_TRANSITION", "Hợp đồng đã ký hoặc đã hủy.");
        if (r.SubmitForReview && c.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ chuyển rà soát pháp lý từ bản soạn (DRAFT).");
        var asOf = Max(c.ExpectedSignDate, clock.BusinessToday);
        var results = await checker.RunAsync(await SubjectAsync(c), asOf, ct);
        var fail = results.Any(x => x.Result == "FAIL");
        await Db.InTransactionAsync(async () =>
        {
            var submit = r.SubmitForReview && !fail;
            if (submit && await ExecAsync("""
                    UPDATE ctr.Contract SET Status = 'LEGAL_REVIEW', UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND RowVersion = @rv;
                    """, new { id, me.UserId, rv }) == 0)
                throw new ConcurrencyConflictException();
            var run = await RecordChecksAsync(c, results, asOf);
            if (submit)
                await audit.WriteAsync("TO_LEGAL_REVIEW", Entity, id, before: new { Status = "DRAFT" }, after: new { Status = "LEGAL_REVIEW", run },
                    legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);
        var dto = await GetAsync(id, ct);
        if (r.SubmitForReview && fail)
            throw new BusinessRuleException("CTR_CHECK_FAILED", "Còn kiểm tra không đạt – xử lý rồi chạy lại.", FailDetails(results));
        return dto;
    }

    /// <summary>
    /// Legal review of the current version (not by its author): the checks are run again; APPROVE (no FAIL; a WARN needs a note) → PENDING_APPROVAL
    /// and workflow SALE_CONTRACT; REQUEST_CHANGES (note required) → DRAFT.
    /// </summary>
    public async Task<ContractDto> LegalReviewAsync(long id, ContractLegalReviewRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ContractPermissions.ContractLegalReview);
        var rv = Input.RowVersion(r.RowVersion);
        var decision = Input.OneOf(r.Decision, "decision", ["APPROVE", "REQUEST_CHANGES"]);
        var note = Input.Optional(r.Note, "note", 2000);
        var c = await LoadAsync(id, ContractPermissions.ContractLegalReview, ct);
        if (c.Status != "LEGAL_REVIEW") throw new BusinessRuleException("INVALID_TRANSITION", "Hợp đồng không ở bước rà soát pháp lý.");
        if (c.CreatedBy == me.UserId || c.SalesUserId == me.UserId)
            throw new BusinessRuleException("SOD_VIOLATION", "Người soạn hợp đồng / người bán của giao dịch không tự rà soát pháp lý.");
        var now = clock.UtcNow;
        if (decision == "REQUEST_CHANGES")
        {
            if (note is null) throw ValidationException.For("note", "Nêu nội dung cần sửa.");
            await Db.InTransactionAsync(async () =>
            {
                if (await ExecAsync("""
                        UPDATE ctr.Contract SET Status = 'DRAFT', LegalReviewNote = @note, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                        WHERE Id = @id AND Status = 'LEGAL_REVIEW' AND RowVersion = @rv;
                        """, new { id, note, me.UserId, rv }) == 0)
                    throw new ConcurrencyConflictException();
                await audit.WriteAsync("REQUEST_CHANGES", Entity, id, before: new { c.Status }, after: new { Status = "DRAFT", note }, legalEntityId: c.LegalEntityId,
                    ct: ct);
            }, ct: ct);
            return await GetAsync(id, ct);
        }
        var asOf = Max(c.ExpectedSignDate, clock.BusinessToday);
        var results = await checker.RunAsync(await SubjectAsync(c), asOf, ct);
        if (results.Any(x => x.Result == "FAIL"))
        {
            await Db.InTransactionAsync(() => RecordChecksAsync(c, results, asOf), ct: ct);
            throw new BusinessRuleException("CTR_CHECK_FAILED", "Còn kiểm tra không đạt – trả về để soạn lại.", FailDetails(results));
        }
        if (results.Any(x => x.Result == "WARN") && note is null)
            throw ValidationException.For("note", "Có cảnh báo: ghi nhận xét pháp lý về các cảnh báo trước khi chuyển duyệt.");
        var tx = await sales.GetDealAsync(c.TransactionId, ct);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE ctr.Contract SET Status = 'PENDING_APPROVAL', LegalReviewedBy = @UserId, LegalReviewedAt = @now, LegalReviewNote = @note,
                        SubmittedBy = @UserId, SubmittedAt = @now, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'LEGAL_REVIEW' AND RowVersion = @rv;
                    """, new { id, me.UserId, now, note, rv }) == 0)
                throw new ConcurrencyConflictException();
            var run = await RecordChecksAsync(c, results, asOf);
            var excluded = new[] { c.CreatedBy ?? me.UserId, me.UserId, c.SalesUserId }.Distinct().ToList();
            await workflow.SubmitAsync(new WorkflowSubmission(ContractWorkflowHandler.Type, id,
                $"Hợp đồng {c.ContractNo} – giao dịch {tx?.TransactionNo} (v{c.CurrentVersionNo})", c.ContractNo, c.ContractValueIncVat, c.LegalEntityId,
                ContractWorkflowHandler.Standard, excluded), ct);
            await audit.WriteAsync("LEGAL_REVIEW", Entity, id, before: new { c.Status }, after: new { Status = "PENDING_APPROVAL", note, run, c.CurrentVersionNo },
                legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>The paper contract was signed (APPROVED): signing date and scanned signed copy. May be corrected until it is verified.</summary>
    public async Task<ContractDto> RecordSignedAsync(long id, ContractRecordSignedRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ContractPermissions.ContractSignRecord);
        var rv = Input.RowVersion(r.RowVersion);
        var signed = Input.Required(r.SignedDate, "signedDate");
        var c = await LoadAsync(id, ContractPermissions.ContractSignRecord, ct);
        // ADR-122 (LD-014): no contract / appendix is signed for a unit or transaction under an active legal hold.
        await legalHolds.EnsureNotHeldAsync(c.PropertyId, c.TransactionId, "ghi nhận ký hợp đồng", ct);
        if (c.Status != "APPROVED") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ ghi nhận ký cho hợp đồng đã duyệt.");
        if (signed > clock.BusinessToday) throw ValidationException.For("signedDate", "Ngày ký không được ở tương lai.");
        if (c.ApprovedAt is { } approvedAt && signed < clock.ToBusinessDate(approvedAt))
            throw ValidationException.For("signedDate", "Ngày ký không được trước ngày duyệt hợp đồng.");
        var doc = await templates.RequireDocumentAsync(Input.Required(r.SignedDocumentId, "signedDocumentId"), c.LegalEntityId, "signedDocumentId", ct);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE ctr.Contract SET SignatureMethod = 'WET', SignedDate = @signed, SignedDocumentId = @DocId, SignedRecordedBy = @UserId,
                        SignedRecordedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'APPROVED' AND RowVersion = @rv;
                    """, new { signed, DocId = doc.Id, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("RECORD_SIGNED", Entity, id, before: new { c.SignedDate, c.SignedDocumentId }, after: new { SignedDate = signed, SignedDocumentId = doc.Id },
                legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>
    /// Verification of the signed copy by someone other than its recorder (step-up): the checks run again on the signed date (no FAIL), the
    /// schedule recomputed on that date must keep the approved amounts; then, in one transaction, the contract is SIGNED, the deal
    /// CONTRACT_SIGNED (deposits APPLIED, property CONTRACT_SIGNED) and the contract schedule replaces the deposit schedule.
    /// </summary>
    public async Task<ContractDto> VerifySignedAsync(long id, ContractActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ContractPermissions.ContractSignVerify);
        var rv = Input.RowVersion(r.RowVersion);
        var c = await LoadAsync(id, ContractPermissions.ContractSignVerify, ct);
        await legalHolds.EnsureNotHeldAsync(c.PropertyId, c.TransactionId, "xác nhận hợp đồng đã ký", ct);
        if (c.Status != "APPROVED" || c.SignedRecordedBy is null || c.SignedDate is not { } signed)
            throw new BusinessRuleException("INVALID_TRANSITION", "Chưa ghi nhận bản hợp đồng đã ký.");
        if (c.SignedRecordedBy == me.UserId) throw new BusinessRuleException("SOD_VIOLATION", "Người ghi nhận bản ký không tự xác nhận.");
        if (c.SalesUserId == me.UserId) throw new BusinessRuleException("SOD_VIOLATION", "Người bán của giao dịch không xác nhận hợp đồng đã ký.");
        if (c.ApprovedVersionNo != c.CurrentVersionNo) throw new BusinessRuleException("CTR_VERSION_NOT_APPROVED", "Phiên bản hiện tại chưa được duyệt.");
        var subject = await SubjectAsync(c);
        var results = await checker.RunAsync(subject, signed, ct);
        if (results.Any(x => x.Result == "FAIL"))
        {
            await Db.InTransactionAsync(() => RecordChecksAsync(c, results, signed), ct: ct);
            throw new BusinessRuleException("CTR_CHECK_FAILED", "Kiểm tra tại ngày ký không đạt – không thể xác nhận hợp đồng.", FailDetails(results));
        }
        var deal = await DealAsync(c.TransactionId, ContractPermissions.ContractSignVerify, ct);
        var schedule = await checker.ScheduleAsync(deal, deal.AcceptedQuotation!, signed, ct);
        if (!ContractChecker.Amounts(schedule.Items).SequenceEqual(ContractChecker.Amounts(subject.Snapshot.Schedule)))
            throw new BusinessRuleException("CTR_SCHEDULE_CHANGED", "Lịch thanh toán tính tại ngày ký khác lịch đã duyệt.");
        var now = clock.UtcNow;
        long scheduleId = 0;
        // ADR-089: the due terms, the method name and the penalty policy are those of the approved version (template versions are immutable anyway).
        var terms = subject.Snapshot.Schedule.ToDictionary(i => i.SeqNo, i => i.DueTermText);
        var penaltyPolicyId = subject.Snapshot.PenaltyPolicyId ?? schedule.PenaltyPolicyId;
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE ctr.Contract SET Status = 'SIGNED', EffectiveDate = SignedDate, SignedVerifiedBy = @UserId, SignedVerifiedAt = @now,
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'APPROVED' AND RowVersion = @rv;
                    """, new { id, me.UserId, now, rv }) == 0)
                throw new ConcurrencyConflictException();
            var run = await RecordChecksAsync(c, results, signed);
            await sales.MarkSignedAsync(c.TransactionId, id, c.ContractNo, ct);
            scheduleId = await schedules.ReplaceWithContractScheduleAsync(new ContractScheduleReplacement(c.TransactionId, id, c.ContractNo, c.LegalEntityId,
                c.ProjectId, c.SubdivisionId, c.SalesUserId, schedule.Items.Select(i => new ContractScheduleLine(i.SeqNo, i.LineName, i.TriggerType, i.Component,
                    i.DueDate, i.GraceDays, i.AmountDue, i.PrincipalExVat, i.Vat, i.MilestoneCode, terms.GetValueOrDefault(i.SeqNo) ?? i.DueTermText)).ToList(),
                c.PaymentPlanTemplateId, subject.Snapshot.PaymentMethodName ?? schedule.PaymentMethodName, penaltyPolicyId), ct);
            await outbox.EnqueueAsync(new ContractSigned(me.TenantId, c.LegalEntityId, id, c.ContractNo, c.TransactionId, c.PropertyId, c.ContractValueIncVat,
                signed, scheduleId, now), ct);
            await audit.WriteAsync("VERIFY_SIGNED", Entity, id, before: new { c.Status }, after: new { Status = "SIGNED", SignedDate = signed, scheduleId, run },
                legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Cancels a contract before signing (a pending approval is withdrawn); the deal goes back to DEPOSITED.</summary>
    public async Task<ContractDto> CancelAsync(long id, ContractActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ContractPermissions.ContractCreate);
        var rv = Input.RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var c = await LoadAsync(id, ContractPermissions.ContractCreate, ct);
        if (!ContractStatus.Cancellable.Contains(c.Status)) throw new BusinessRuleException("INVALID_TRANSITION", "Hợp đồng đã ký hoặc đã hủy.");
        await Db.InTransactionAsync(async () =>
        {
            if (c.Status == "PENDING_APPROVAL") await workflow.WithdrawAsync(ContractWorkflowHandler.Type, id, reason, ct);
            if (await ExecAsync("""
                    UPDATE ctr.Contract SET Status = 'CANCELLED', CancelReason = @reason, CancelledAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(),
                        UpdatedBy = @UserId
                    WHERE Id = @id AND Status = @Status AND RowVersion = @rv;
                    """, new { reason, me.UserId, id, c.Status, rv }) == 0)
                throw new ConcurrencyConflictException();
            var deal = await sales.GetDealAsync(c.TransactionId, ct);
            if (deal?.Status == "CONTRACT_DRAFTING") await sales.StopDraftingAsync(c.TransactionId, id, $"Hủy hợp đồng {c.ContractNo}: {reason}", ct);
            await audit.WriteAsync("CANCEL", Entity, id, before: new { c.Status }, after: new { Status = "CANCELLED", reason }, legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<ContractDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(ContractPermissions.ContractView);
        var c = await LoadAsync(id, ContractPermissions.ContractView, ct);
        var versions = (await QueryAsync<VersionRow>("""
            SELECT VersionNo, DocumentId, DocumentVersionNo, ContentSha256, ChangeNote, CreatedBy, CreatedAt, SnapshotJson, VersionKind, PaymentMethodChangeId
            FROM ctr.ContractVersion WHERE ContractId = @id ORDER BY VersionNo DESC;
            """, new { id })).Select(v => new ContractVersionDto(v.VersionNo, v.DocumentId, v.DocumentVersionNo, Convert.ToHexString(v.ContentSha256).ToLowerInvariant(),
            v.ChangeNote, v.CreatedBy, v.CreatedAt, ContractSnapshot.FromJson(v.SnapshotJson), v.VersionKind, v.PaymentMethodChangeId)).ToList();
        var checks = (await QueryAsync<ContractCheckDto>("""
            SELECT RunNo, VersionNo, CheckCode, Result, Message, DetailJson, AsOfDate, CreatedAt FROM ctr.ContractCheck
            WHERE ContractId = @id AND RunNo = @LastCheckRunNo ORDER BY Id;
            """, new { id, c.LastCheckRunNo })).ToList();
        var txNo = (await sales.GetDealAsync(c.TransactionId, ct))?.TransactionNo;
        var planInForce = await AmendedPlanAsync(id) ?? c.PaymentPlanTemplateId;
        return Map(c, txNo, versions, checks) with { PaymentMethod = await methods.GetAsync(planInForce, ct) };
    }

    public async Task<PagedResult<ContractDto>> ListAsync(ContractListQuery q, CancellationToken ct = default)
    {
        permissions.Ensure(ContractPermissions.ContractView);
        var scope = await access.ForPermissionAsync(ContractPermissions.ContractView, ct);
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 200);
        // One status, or several separated by commas (ADR-127: the KPI tiles filter a group such as DRAFT + CHECKING); each one is validated.
        var statuses = (q.Status ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => Input.OptionalOneOf(x, "status", ContractStatus.Statuses)!).Distinct().ToArray();
        var p = new
        {
            q.TransactionId, q.ProjectId, noStatus = statuses.Length == 0, statuses = statuses.DefaultIfEmpty("-").ToArray(), all = scope.All,
            projectIds = scope.ProjectIds.DefaultIfEmpty(-1).ToArray(), skip = (page - 1) * size, size, search = Like(q.Search),
            // Custom field filter (ADR-079 / ADR-084): ids from the platform service, intersected with this module's scope.
            cfIds = q.CustomFields is { Count: > 0 } cf ? await customFields.MatchingIdsJsonAsync(CustomFieldEntityTypes.Contract, cf, ct) : null,
            noIds = q.Ids is null, ids = (q.Ids ?? []).DefaultIfEmpty(-1).ToArray(), q.DateFrom, q.DateTo,
        };
        var where = $"""
            WHERE IsDeleted = 0 AND (@all = 1 OR ProjectId IN @projectIds) AND (@TransactionId IS NULL OR TransactionId = @TransactionId)
              AND (@cfIds IS NULL OR {CustomFieldFilterSql.Where("Id", "@cfIds")})
              AND (@ProjectId IS NULL OR ProjectId = @ProjectId) AND (@noStatus = 1 OR Status IN @statuses)
              AND (@search IS NULL OR ContractNo LIKE @search) AND (@noIds = 1 OR Id IN @ids)
              AND (@DateFrom IS NULL OR COALESCE(SignedDate, ExpectedSignDate) >= @DateFrom)
              AND (@DateTo IS NULL OR COALESCE(SignedDate, ExpectedSignDate) <= @DateTo)
            """;
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) FROM ctr.Contract {where};", p);
        var rows = (await QueryAsync<Row>($"{Select} {where} ORDER BY {ListOrder(q.Sort)} OFFSET @skip ROWS FETCH NEXT @size ROWS ONLY;", p)).ToList();
        var numbers = await transactions.NumbersAsync(rows.Select(x => x.TransactionId).ToList(), ct);
        return new PagedResult<ContractDto>(rows.Select(x => Map(x, numbers.GetValueOrDefault(x.TransactionId), [], [])).ToList(), page, size, total);
    }

    /// <summary>ORDER BY of the list from a whitelisted key (never from the caller's text); ties broken by Id.</summary>
    internal static string ListOrder(string? sort)
    {
        var desc = sort?.StartsWith('-') == true;
        var key = sort?.TrimStart('-').ToLowerInvariant();
        var dir = desc ? "DESC" : "ASC";
        return key switch
        {
            "no" => $"ContractNo {dir}, Id {dir}",
            "value" => $"ContractValueIncVat {dir}, Id {dir}",
            "date" => $"COALESCE(SignedDate, ExpectedSignDate) {dir}, Id {dir}",
            "created" => $"CreatedAt {dir}, Id {dir}",
            null or "" => "Id DESC",
            _ => throw ValidationException.For("sort", "Chỉ sắp xếp theo no, value, date hoặc created."),
        };
    }

    // ------------------------------------------------------------------------------------------------------------------ payment method change (ADR-090)

    /// <summary>The live (not cancelled) contract of a deal, if any. No permission check: the caller checked its own.</summary>
    internal Task<Row?> ActiveContractAsync(long transactionId) =>
        FirstAsync<Row>($"{Select} WHERE TransactionId = @transactionId AND Status <> 'CANCELLED' AND IsDeleted = 0;", new { transactionId });

    /// <summary>
    /// An approved payment method change before signing, in the caller's transaction: the DRAFT contract takes the new accepted quotation (values
    /// and method) and a new version whose snapshot is rebuilt from the deal – same template, file (unless another is given) and signer; the
    /// expected signing date moves to today when it has passed. Returns the new version number.
    /// </summary>
    internal async Task<int> ApplyPaymentMethodChangeAsync(long contractId, string changeNo, long? documentId, CancellationToken ct)
    {
        var c = await FirstAsync<Row>($"{Select} WITH (UPDLOCK, ROWLOCK) WHERE Id = @contractId AND IsDeleted = 0;", new { contractId })
                ?? throw new NotFoundException("Hợp đồng", contractId);
        if (c.Status != "DRAFT")
            throw new BusinessRuleException("PMC_CONTRACT_NOT_DRAFT", "Hợp đồng đang rà soát / chờ duyệt / đã duyệt: trả về nháp hoặc hủy rồi mới đổi phương thức thanh toán.");
        var deal = await sales.GetDealAsync(c.TransactionId, ct) ?? throw new NotFoundException("Giao dịch", c.TransactionId);
        var q = deal.AcceptedQuotation ?? throw new BusinessRuleException("SAL_NO_ACCEPTED_QUOTATION", "Giao dịch chưa có báo giá được chấp nhận.");
        var current = await VersionSnapshotAsync(contractId, c.CurrentVersionNo);
        var draft = await PrepareAsync(deal, c.TemplateId, documentId ?? current.DocumentId, c.SignerUserId, Max(c.ExpectedSignDate, clock.BusinessToday), ct);
        var version = c.CurrentVersionNo + 1;
        // The value columns stay denied to the runtime login (V112); V154's procedure updates a DRAFT contract at the expected version only.
        if (await ScalarAsync<int>("""
                EXEC ctr.usp_ApplyPaymentMethodChangeValues @ContractId = @contractId, @CurrentVersionNo = @CurrentVersionNo, @NewVersionNo = @version,
                    @QuotationId = @QuotationId, @PlanId = @PlanId, @ExVat = @ExVat, @Land = @Land, @Vat = @Vat, @Fee = @Fee, @IncVat = @IncVat,
                    @ExpectedSignDate = @ExpectedSignDate, @UserId = @UserId;
                """, new
            {
                QuotationId = q.Id, PlanId = q.PaymentPlanTemplateId, ExVat = q.NetPriceExVat, Land = q.LandValueDeductible, Vat = q.VatAmount,
                Fee = q.MaintenanceFee, IncVat = q.NetPriceExVat + q.VatAmount, version, draft.Snapshot.ExpectedSignDate, me.UserId, contractId,
                c.CurrentVersionNo,
            }) == 0)
            throw new ConcurrencyConflictException();
        await InsertVersionAsync(contractId, c.LegalEntityId, version, draft, $"Đổi phương thức thanh toán theo đề nghị {changeNo}");
        await audit.WriteAsync("PAYMENT_METHOD_CHANGE", Entity, contractId,
            before: new { c.QuotationId, c.PaymentPlanTemplateId, c.ContractValueIncVat, c.MaintenanceFee, c.CurrentVersionNo },
            after: new { QuotationId = q.Id, q.PaymentPlanTemplateId, ContractValueIncVat = q.NetPriceExVat + q.VatAmount, q.MaintenanceFee, CurrentVersionNo = version, changeNo },
            legalEntityId: c.LegalEntityId, ct: ct);
        return version;
    }

    /// <summary>
    /// The amendment (phụ lục) of a signed contract recorded as its own version, in the caller's transaction: the snapshot of the signed version
    /// with the new method, its schedule, rules, penalty policy and the money already collected; the file is the amendment's (or the signed
    /// version's while none is uploaded). The signed version stays the contract's current version. Returns the amendment's version number.
    /// </summary>
    /// <param name="price">ADR-092: the recalculated price when the amendment changes it (null = the contract price stays).</param>
    internal async Task<int> InsertAmendmentVersionAsync(Row c, long changeId, string changeNo, long? documentId, long toPlanId, ContractSchedule schedule,
        IReadOnlyList<ContractInstallment> items, decimal collected, CancellationToken ct, AmendedPrice? price = null)
    {
        var signed = await VersionSnapshotAsync(c.Id, c.CurrentVersionNo);
        var doc = await templates.RequireDocumentAsync(documentId ?? signed.DocumentId, c.LegalEntityId, "documentId", ct);
        var snapshot = signed with
        {
            DocumentId = doc.Id, DocumentVersionNo = doc.CurrentVersionNo, PaymentPlanTemplateId = toPlanId, DepositsPaid = collected, Schedule = items,
            Rules = schedule.Rules, PaymentMethodName = schedule.PaymentMethodName, PenaltyPolicyId = schedule.PenaltyPolicyId,
        };
        if (price is { } np)
            snapshot = snapshot with
            {
                PriceExVat = np.PriceExVat, DiscountTotal = np.DiscountTotal, NetPriceExVat = np.NetPriceExVat, LandValueDeductible = np.LandValueDeductible,
                VatAmount = np.VatAmount, MaintenanceFee = np.MaintenanceFee, TotalPrice = np.NetPriceExVat + np.VatAmount + np.MaintenanceFee,
            };
        var json = snapshot.ToJson();
        var version = await ScalarAsync<int>("SELECT ISNULL(MAX(VersionNo), 0) + 1 FROM ctr.ContractVersion WITH (UPDLOCK, HOLDLOCK) WHERE ContractId = @Id;",
            new { c.Id });
        await ExecAsync("""
            INSERT INTO ctr.ContractVersion (TenantId, LegalEntityId, ContractId, VersionNo, DocumentId, DocumentVersionNo, SnapshotJson, ContentSha256, ChangeNote,
                VersionKind, PaymentMethodChangeId, CreatedBy)
            VALUES (@TenantId, @LegalEntityId, @Id, @version, @DocumentId, @DocumentVersionNo, @json, @hash, @note, 'PAYMENT_METHOD_AMENDMENT', @changeId, @UserId);
            """, new { me.TenantId, c.LegalEntityId, c.Id, version, snapshot.DocumentId, snapshot.DocumentVersionNo, json, hash = ContractSnapshot.Hash(json),
            note = $"Phụ lục đổi phương thức thanh toán {changeNo}", changeId, me.UserId });
        await audit.WriteAsync("PAYMENT_METHOD_AMENDMENT", Entity, c.Id, before: new { c.PaymentPlanTemplateId },
            after: new { PaymentPlanTemplateId = toPlanId, amendmentVersionNo = version, changeNo, collected }, legalEntityId: c.LegalEntityId, ct: ct);
        return version;
    }

    /// <summary>The recalculated price of a payment method amendment after signing (ADR-092).</summary>
    internal sealed record AmendedPrice(decimal PriceExVat, decimal DiscountTotal, decimal NetPriceExVat, decimal LandValueDeductible, decimal VatAmount,
        decimal MaintenanceFee);

    /// <summary>
    /// ADR-092 (owner's decision 18/12/2026): an approved payment method change after signing sets the contract price to the recalculated one, in the
    /// caller's transaction, through ctr.usp_ApplyPaymentMethodAmendmentValues (V156) – the value columns stay denied to the runtime login and the
    /// procedure accepts only the pending AFTER_SIGNING request of this contract with that new total. The quotation, the payment method of the
    /// contract and its signed version do not change. No accounting entry.
    /// </summary>
    internal async Task ApplyAmendmentPriceAsync(Row c, long changeId, string changeNo, AmendedPrice p, CancellationToken ct)
    {
        if (await ScalarAsync<int>("""
                EXEC ctr.usp_ApplyPaymentMethodAmendmentValues @ContractId = @Id, @ChangeId = @changeId, @ExVat = @NetPriceExVat, @Land = @LandValueDeductible,
                    @Vat = @VatAmount, @Fee = @MaintenanceFee, @IncVat = @incVat, @UserId = @UserId;
                """, new { c.Id, changeId, p.NetPriceExVat, p.LandValueDeductible, p.VatAmount, p.MaintenanceFee, incVat = p.NetPriceExVat + p.VatAmount, me.UserId }) == 0)
            throw new ConcurrencyConflictException();
        await audit.WriteAsync("PAYMENT_METHOD_AMENDMENT_PRICE", Entity, c.Id,
            before: new { c.ContractValueExVat, c.LandValueDeductible, c.VatAmount, c.MaintenanceFee, c.ContractValueIncVat },
            after: new { ContractValueExVat = p.NetPriceExVat, p.LandValueDeductible, p.VatAmount, p.MaintenanceFee, ContractValueIncVat = p.NetPriceExVat + p.VatAmount,
                changeNo }, legalEntityId: c.LegalEntityId, ct: ct);
    }

    /// <summary>The method in force: that of the latest signed amendment after signing (ADR-092: an approved one awaiting signature is not yet in
    /// force), else the contract's.</summary>
    private Task<long?> AmendedPlanAsync(long contractId) =>
        ScalarAsync<long?>("""
            SELECT TOP (1) ToPlanId FROM ctr.PaymentMethodChange
            WHERE ContractId = @contractId AND Phase = 'AFTER_SIGNING' AND Status = 'SIGNED' AND IsDeleted = 0 ORDER BY SignedAt DESC, Id DESC;
            """, new { contractId });

    // ------------------------------------------------------------------------------------------------------------------ helpers

    private sealed record Draft(ContractSnapshot Snapshot, string Json, byte[] Hash, string TemplateKind);

    /// <summary>Validates template, file, signer and date, and builds the snapshot of the live deal (schedule on the expected signing date).</summary>
    private async Task<Draft> PrepareAsync(SalesDealInfo deal, long templateId, long documentId, long signerUserId, DateOnly expected, CancellationToken ct)
    {
        if (expected < clock.BusinessToday) throw ValidationException.For("expectedSignDate", "Ngày dự kiến ký không được ở quá khứ.");
        var t = await FirstAsync<TemplateService.Row>($"{TemplateService.Select} WHERE Id = @templateId AND IsDeleted = 0;", new { templateId });
        if (t is null || t.LegalEntityId != deal.LegalEntityId || t.Status != "APPROVED" || !ContractStatus.SaleKinds.Contains(t.ContractKind)
            || (t.ProjectId is { } tp && tp != deal.ProjectId) || t.EffectiveFrom > expected || t.EffectiveTo < expected)
            throw new BusinessRuleException("CTR_TEMPLATE_NOT_USABLE",
                "Mẫu hợp đồng phải là mẫu bán đã duyệt, cùng pháp nhân / dự án, hiệu lực vào ngày dự kiến ký.");
        var doc = await templates.RequireDocumentAsync(documentId, deal.LegalEntityId, "documentId", ct);
        var signer = (await users.GetUsersAsync([signerUserId], ct)).FirstOrDefault();
        if (signer is null || !signer.IsActive || signer.UserType != "INTERNAL")
            throw ValidationException.For("signerUserId", "Người ký phải là người dùng nội bộ đang hoạt động.");
        var offset = await checker.RequireDepositOffsetAsync(deal.LegalEntityId, deal.ProjectId, expected, ct);
        var q = deal.AcceptedQuotation!;
        var schedule = await checker.ScheduleAsync(deal, q, expected, ct);
        var snapshot = new ContractSnapshot(1, deal.TransactionId, deal.TransactionNo, deal.ProjectId, deal.SubdivisionId, deal.PropertyId, q.Id, q.QuotationNo,
            t.Id, t.TemplateCode, t.VersionNo, doc.Id, doc.CurrentVersionNo, signerUserId, expected, q.PriceExVat, q.DiscountTotal, q.NetPriceExVat,
            q.LandValueDeductible, q.VatAmount, q.MaintenanceFee, q.TotalPrice, deal.DepositsPaid, offset, q.PaymentPlanTemplateId,
            deal.Parties.Select(p => new SnapshotParty(p.CustomerId, p.PartyRole, p.OwnershipPct)).ToList(), schedule.Items, schedule.Rules,
            schedule.PaymentMethodName, schedule.PenaltyPolicyId);
        var json = snapshot.ToJson();
        return new Draft(snapshot, json, ContractSnapshot.Hash(json), t.ContractKind!);
    }

    private Task InsertVersionAsync(long contractId, long legalEntityId, int version, Draft d, string? change) =>
        ExecAsync("""
            INSERT INTO ctr.ContractVersion (TenantId, LegalEntityId, ContractId, VersionNo, DocumentId, DocumentVersionNo, SnapshotJson, ContentSha256, ChangeNote,
                CreatedBy)
            VALUES (@TenantId, @legalEntityId, @contractId, @version, @DocumentId, @DocumentVersionNo, @Json, @Hash, @change, @UserId);
            """, new { me.TenantId, legalEntityId, contractId, version, d.Snapshot.DocumentId, d.Snapshot.DocumentVersionNo, d.Json, d.Hash, change, me.UserId });

    private async Task<int> RecordChecksAsync(Row c, IReadOnlyList<CheckResult> results, DateOnly asOf)
    {
        var run = await ScalarAsync<int>("""
            UPDATE ctr.Contract SET LastCheckRunNo = LastCheckRunNo + 1 WHERE Id = @Id;
            SELECT LastCheckRunNo FROM ctr.Contract WHERE Id = @Id;
            """, new { c.Id });
        foreach (var x in results)
            await ExecAsync("""
                INSERT INTO ctr.ContractCheck (TenantId, LegalEntityId, ContractId, VersionNo, RunNo, CheckCode, Result, Message, DetailJson, CheckedByType,
                    CheckedById, AsOfDate, CreatedBy)
                VALUES (@TenantId, @LegalEntityId, @Id, @CurrentVersionNo, @run, @CheckCode, @Result, @Message, @DetailJson, 'SYSTEM', @UserId, @asOf, @UserId);
                """, new { me.TenantId, c.LegalEntityId, c.Id, c.CurrentVersionNo, run, x.CheckCode, x.Result,
                Message = x.Message.Length > 1000 ? x.Message[..1000] : x.Message, x.DetailJson, me.UserId, asOf });
        return run;
    }

    private async Task<CheckSubject> SubjectAsync(Row c) =>
        new(c.Id, c.LegalEntityId, c.TransactionId, c.ProjectId, c.PropertyId, c.TemplateId, c.SignerUserId, c.ContractValueExVat, c.LandValueDeductible,
            c.VatAmount, c.MaintenanceFee, c.ContractValueIncVat, await VersionSnapshotAsync(c.Id, c.CurrentVersionNo));

    private async Task<ContractSnapshot> VersionSnapshotAsync(long contractId, int version) =>
        ContractSnapshot.FromJson(await ScalarAsync<string>("SELECT SnapshotJson FROM ctr.ContractVersion WHERE ContractId = @contractId AND VersionNo = @version;",
            new { contractId, version }));

    private async Task<SalesDealInfo> DealAsync(long transactionId, string permission, CancellationToken ct)
    {
        var deal = await sales.GetDealAsync(transactionId, ct);
        if (deal is null || !(await access.ForPermissionAsync(permission, ct)).Allows(deal.ProjectId)) throw new NotFoundException("Giao dịch", transactionId);
        return deal;
    }

    private async Task<Row> LoadAsync(long id, string permission, CancellationToken ct)
    {
        var c = await FirstAsync<Row>($"{Select} WHERE Id = @id AND IsDeleted = 0;", new { id });
        if (c is null || !(await access.ForPermissionAsync(permission, ct)).Allows(c.ProjectId)) throw new NotFoundException("Hợp đồng", id);
        return c;
    }

    private static DateOnly Max(DateOnly a, DateOnly b) => a > b ? a : b;

    private static IReadOnlyDictionary<string, string[]> FailDetails(IEnumerable<CheckResult> results) =>
        results.Where(x => x.Result == "FAIL").ToDictionary(x => x.CheckCode, x => new[] { x.Message });

    internal const string Select = """
        SELECT Id, ContractNo, LegalEntityId, ContractKind, TransactionId, ProjectId, SubdivisionId, PropertyId, SalesUserId, TemplateId, QuotationId,
               PaymentPlanTemplateId, ContractValueExVat, LandValueDeductible, VatAmount, MaintenanceFee, ContractValueIncVat, ExpectedSignDate, SignerUserId,
               CurrentVersionNo, ApprovedVersionNo, LastCheckRunNo, Status, LegalReviewedBy, LegalReviewedAt, LegalReviewNote, SubmittedBy, SubmittedAt,
               ApprovedBy, ApprovedAt, SignatureMethod, SignedDate, EffectiveDate, SignedDocumentId, SignedRecordedBy, SignedRecordedAt, SignedVerifiedBy,
               SignedVerifiedAt, CancelReason, CancelledAt, CreatedBy, CreatedAt, RowVersion
        FROM ctr.Contract
        """;

    internal sealed record Row(long Id, string ContractNo, long LegalEntityId, string ContractKind, long TransactionId, long ProjectId, long SubdivisionId,
        long PropertyId, long SalesUserId, long TemplateId, long QuotationId, long PaymentPlanTemplateId, decimal ContractValueExVat,
        decimal LandValueDeductible, decimal VatAmount, decimal MaintenanceFee, decimal ContractValueIncVat, DateOnly ExpectedSignDate, long SignerUserId,
        int CurrentVersionNo, int? ApprovedVersionNo, int LastCheckRunNo, string Status, long? LegalReviewedBy, DateTime? LegalReviewedAt,
        string? LegalReviewNote, long? SubmittedBy, DateTime? SubmittedAt, long? ApprovedBy, DateTime? ApprovedAt, string? SignatureMethod,
        DateOnly? SignedDate, DateOnly? EffectiveDate, long? SignedDocumentId, long? SignedRecordedBy, DateTime? SignedRecordedAt, long? SignedVerifiedBy,
        DateTime? SignedVerifiedAt, string? CancelReason, DateTime? CancelledAt, long? CreatedBy, DateTime CreatedAt, byte[] RowVersion);

    private sealed record VersionRow(int VersionNo, long DocumentId, int DocumentVersionNo, byte[] ContentSha256, string? ChangeNote, long? CreatedBy,
        DateTime CreatedAt, string SnapshotJson, string VersionKind, long? PaymentMethodChangeId);

    private static ContractDto Map(Row x, string? txNo, IReadOnlyList<ContractVersionDto> versions, IReadOnlyList<ContractCheckDto> checks) =>
        new(x.Id, x.ContractNo, x.LegalEntityId, x.ContractKind, x.TransactionId, txNo, x.ProjectId, x.SubdivisionId, x.PropertyId, x.SalesUserId, x.TemplateId,
            x.QuotationId, x.PaymentPlanTemplateId, x.ContractValueExVat, x.LandValueDeductible, x.VatAmount, x.MaintenanceFee, x.ContractValueIncVat,
            x.ExpectedSignDate, x.SignerUserId, x.CurrentVersionNo, x.ApprovedVersionNo, x.LastCheckRunNo, x.Status, x.LegalReviewedBy, x.LegalReviewedAt,
            x.LegalReviewNote, x.SubmittedBy, x.SubmittedAt, x.ApprovedBy, x.ApprovedAt, x.SignatureMethod, x.SignedDate, x.EffectiveDate, x.SignedDocumentId,
            x.SignedRecordedBy, x.SignedRecordedAt, x.SignedVerifiedBy, x.SignedVerifiedAt, x.CancelReason, x.CancelledAt, x.CreatedBy, x.CreatedAt,
            Convert.ToBase64String(x.RowVersion), versions, checks);
}

/// <summary>
/// End of a SALE_CONTRACT approval: APPROVED with the current version as the approved one (approver ≠ author, legal reviewer and the deal's sales
/// person – also a CHECK in the database); rejection, return or withdrawal by the submitter send it back to DRAFT.
/// </summary>
public sealed class ContractWorkflowHandler(IDbSession db, ICurrentUser me, IOutbox outbox, IAuditLog audit, IClock clock) : RepositoryBase(db),
    IWorkflowDocumentHandler
{
    public const string Type = "SALE_CONTRACT";
    /// <summary>One approval level in slice 1; a value threshold adding the general director is BQ-106.</summary>
    public const string Standard = "STANDARD";

    public static WorkflowDocumentType Registration => new(Type, "Duyệt hợp đồng mua bán", ContractModule.Code, ContractPermissions.ContractApprove, [Standard]);

    public string DocumentType => Type;

    public async Task OnApprovedAsync(WorkflowOutcome o, CancellationToken ct)
    {
        var c = await LoadAsync(o.DocumentId);
        // ADR-129: the legal reviewer (earlier control) and the seller (subject) are relaxed together with the drafter when the workflow allows it.
        var self = WorkflowSelfApproval.Check(o, "Người soạn, người rà soát pháp lý, người bán của giao dịch không duyệt hợp đồng.", c.CreatedBy,
            c.LegalReviewedBy, c.SalesUserId);
        var now = clock.UtcNow;
        await ExecAsync("""
            UPDATE ctr.Contract SET Status = 'APPROVED', ApprovedBy = @ActorUserId, SelfApproved = @self, ApprovedAt = @now, ApprovedVersionNo = CurrentVersionNo,
                UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId
            WHERE Id = @Id AND Status = 'PENDING_APPROVAL';
            """, new { o.ActorUserId, self, now, c.Id });
        await audit.WriteAsync("APPROVE", ContractService.Entity, c.Id, before: new { c.Status },
            after: new { Status = "APPROVED", ApprovedVersionNo = c.CurrentVersionNo, o.Comment, WorkflowInstanceId = o.InstanceId }, legalEntityId: c.LegalEntityId,
            ct: ct);
        await outbox.EnqueueAsync(new ContractApproved(me.TenantId, c.LegalEntityId, c.Id, c.ContractNo, c.TransactionId, c.CurrentVersionNo, now), ct);
    }

    public Task OnRejectedAsync(WorkflowOutcome o, CancellationToken ct) => BackToDraftAsync(o, "REJECT", ct);
    public Task OnReturnedAsync(WorkflowOutcome o, CancellationToken ct) => BackToDraftAsync(o, "RETURN", ct);
    public Task OnCancelledAsync(WorkflowOutcome o, CancellationToken ct) => BackToDraftAsync(o, "WITHDRAW", ct);

    private async Task BackToDraftAsync(WorkflowOutcome o, string action, CancellationToken ct)
    {
        var c = await LoadAsync(o.DocumentId);
        await ExecAsync("""
            UPDATE ctr.Contract SET Status = 'DRAFT', UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId WHERE Id = @Id AND Status = 'PENDING_APPROVAL';
            """, new { o.ActorUserId, c.Id });
        await audit.WriteAsync(action, ContractService.Entity, c.Id, before: new { c.Status }, after: new { Status = "DRAFT", o.Comment, WorkflowInstanceId = o.InstanceId },
            legalEntityId: c.LegalEntityId, ct: ct);
    }

    private async Task<Row> LoadAsync(long id)
    {
        var c = await FirstAsync<Row>("""
            SELECT Id, ContractNo, LegalEntityId, TransactionId, Status, CurrentVersionNo, CreatedBy, LegalReviewedBy, SalesUserId
            FROM ctr.Contract WITH (UPDLOCK, ROWLOCK) WHERE Id = @id AND IsDeleted = 0;
            """, new { id }) ?? throw new NotFoundException("Hợp đồng", id);
        if (c.Status != "PENDING_APPROVAL") throw new BusinessRuleException("INVALID_TRANSITION", "Hợp đồng không ở trạng thái chờ duyệt.");
        return c;
    }

    private sealed record Row(long Id, string ContractNo, long LegalEntityId, long TransactionId, string Status, int CurrentVersionNo, long? CreatedBy,
        long? LegalReviewedBy, long SalesUserId);
}
