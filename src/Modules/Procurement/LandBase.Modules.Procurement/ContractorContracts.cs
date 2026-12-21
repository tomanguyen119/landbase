using LandBase.Modules.Budget.Contracts;
using LandBase.Modules.Procurement.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Procurement;

// ---------------------------------------------------------------------------------------------------------------- requests / DTOs (ADR-118)

/// <summary>A BOQ line (bảng khối lượng): quantity and unit price before VAT, optional item code and budget cost code.</summary>
public sealed record BoqLineInput(string? ItemCode, string? Description, string? Unit, decimal? Quantity, decimal? UnitPrice, string? CostCode = null);

/// <param name="AdvanceAmount">Advance agreed in the contract (tạm ứng), before VAT; 0 = none.</param>
/// <param name="AdvanceRecoveryPct">Share of each interim gross value recovered against the advance, as agreed in the contract.</param>
/// <param name="RetentionPct">Share of each interim gross value retained (giữ lại), as agreed in the contract; released after settlement.</param>
public sealed record ContractorContractInput(long? SupplierId, long? ProjectId, string? ContractType, string? PriceType, string? Title, DateOnly? SignedDate,
    DateOnly? StartDate, DateOnly? EndDate, decimal? AdvanceAmount, decimal? AdvanceRecoveryPct, decimal? RetentionPct, short? PaymentTermDays,
    long? DocumentId, string? Note, IReadOnlyList<BoqLineInput>? Lines, string? RowVersion = null);

/// <summary>Activation needs the signed copy (document) and the signing date when they were not recorded on the draft.</summary>
/// <param name="OverBudgetReason">Putting a contract in force / approving a variation: the approver's reason for a budget overrun when
/// FIN_BUDGET_CONTROL = REQUIRE_APPROVAL (LD-020).</param>
public sealed record ContractActionRequest(string? RowVersion, string? Reason = null, long? DocumentId = null, DateOnly? SignedDate = null,
    string? OverBudgetReason = null);

/// <summary>A variation line: <see cref="ContractLineId"/> + signed delta changes an existing BOQ line; otherwise a new item (delta &gt; 0).</summary>
public sealed record VariationLineInput(long? ContractLineId, decimal? QuantityDelta, string? Description = null, string? Unit = null, decimal? UnitPrice = null,
    string? CostCode = null);
public sealed record VariationInput(string? Title, string? Reason, long? DocumentId, IReadOnlyList<VariationLineInput>? Lines);

public sealed record AcceptanceLineInput(long? ContractLineId, decimal? Quantity);
public sealed record AcceptanceInput(DateOnly? AcceptanceDate, DateOnly? PeriodTo, long? DocumentId, string? Note, IReadOnlyList<AcceptanceLineInput>? Lines);

/// <param name="AdvanceRecovery">INTERIM only: overrides the recovery computed from the contract rate (0 … outstanding advance, ≤ gross − retention).</param>
public sealed record CertificateInput(string? Kind, long? AcceptanceId, decimal? AdvanceAmount, decimal? AdvanceRecovery, decimal? RetentionReleased, string? Note);

public sealed record BoqLineDto(long Id, short Seq, string? ItemCode, string Description, string Unit, decimal Quantity, decimal UnitPrice, decimal Amount,
    string? CostCode, long? VariationId, decimal AcceptedQuantity, decimal AcceptedAmount);
public sealed record VariationLineDto(long Id, short Seq, long? ContractLineId, string? Description, string? Unit, decimal? UnitPrice, decimal QuantityDelta,
    string? CostCode, decimal Amount);
public sealed record VariationDto(long Id, string VariationNo, string Title, string Reason, decimal Amount, long? DocumentId, string Status, long? CreatedBy,
    DateTime CreatedAt, long? ApprovedBy, DateTime? ApprovedAt, string? StatusReason, string RowVersion, IReadOnlyList<VariationLineDto> Lines);
public sealed record AcceptanceLineDto(long ContractLineId, decimal Quantity, decimal Amount);
public sealed record AcceptanceDto(long Id, string AcceptanceNo, DateOnly AcceptanceDate, DateOnly? PeriodTo, long DocumentId, decimal Amount, string? Note,
    string Status, long? CreatedBy, DateTime CreatedAt, long? ApprovedBy, DateTime? ApprovedAt, string? StatusReason, string RowVersion,
    IReadOnlyList<AcceptanceLineDto> Lines);
public sealed record CertificateDto(long Id, string CertificateNo, string Kind, long? AcceptanceId, decimal GrossAmount, decimal AdvanceAmount,
    decimal AdvanceRecovery, decimal RetentionHeld, decimal RetentionReleased, decimal NetAmount, string? Note, string Status, long? CreatedBy, DateTime CreatedAt,
    long? ApprovedBy, DateTime? ApprovedAt, string? StatusReason, string RowVersion, decimal InvoicedAmount);

/// <summary>Running position of a contract (approved documents only, except <see cref="InvoicedAmount"/> = invoices not rejected).</summary>
public sealed record ContractPosition(decimal OriginalValue, decimal CurrentValue, decimal ApprovedVariations, decimal AcceptedValue, decimal CertifiedGross,
    decimal AdvancePaid, decimal AdvanceRecovered, decimal AdvanceOutstanding, decimal RetentionHeld, decimal RetentionReleased, decimal CertifiedNet,
    decimal InvoicedAmount, decimal RemainingValue);

public sealed record ContractorContractDto(long Id, long LegalEntityId, string ContractNo, long SupplierId, string SupplierName, long ProjectId,
    string ContractType, string PriceType, string Title, DateOnly? SignedDate, DateOnly? StartDate, DateOnly? EndDate, decimal OriginalValue, decimal CurrentValue,
    decimal AdvanceAmount, decimal AdvanceRecoveryPct, decimal RetentionPct, short? PaymentTermDays, long? DocumentId, string? Note, string Status,
    long? CreatedBy, DateTime CreatedAt, long? ActivatedBy, DateTime? ActivatedAt, long? SettlementRequestedBy, DateTime? SettlementRequestedAt,
    long? SettlementDocumentId, decimal? SettledValue, long? SettledBy, DateTime? SettledAt, string? StatusReason, string RowVersion,
    IReadOnlyList<BoqLineDto> Lines, IReadOnlyList<VariationDto> Variations, IReadOnlyList<AcceptanceDto> Acceptances, IReadOnlyList<CertificateDto> Certificates,
    ContractPosition Position);

public sealed record ContractorContractListItem(long Id, string ContractNo, long SupplierId, string SupplierName, long ProjectId, string ContractType,
    string Title, decimal CurrentValue, decimal AcceptedValue, string Status, DateOnly? SignedDate);

/// <summary>
/// Contractor contracts of M15 (ADR-118, audit A07): the contract with its BOQ, variation orders, work acceptance (nghiệm thu khối lượng), payment
/// certificates and the final settlement (quyết toán). Every step that changes money or quantities is prepared by one person and approved by
/// another (never the preparer). The chain that leads to a payment: approved acceptance → approved INTERIM certificate (gross − advance recovery −
/// retention) → contractor invoice referring to the certificate (≤ its net) → payment request of M17. Rates come from the contract as typed.
/// Committed cost for the budget (M18) = the active contract value, which changes only through approved variations (<see cref="ProcurementCommitments"/>).
/// </summary>
public sealed class ContractorContractService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access, IProjectDirectory projects,
    IDocumentDirectory documents, IAuditLog audit, IClock clock, IBudgetControl budgetControl) : RepositoryBase(db)
{
    public const string Entity = "pur.ContractorContract";
    public const string VariationEntity = "pur.VariationOrder";
    public const string AcceptanceEntity = "pur.WorkAcceptance";
    public const string CertificateEntity = "pur.PaymentCertificate";
    public const int MaxLines = 500;
    public static readonly string[] ContractTypes = ["CONSTRUCTION", "SUPPLY_INSTALL", "SUPPLY", "CONSULTING", "OTHER"];
    public static readonly string[] PriceTypes = ["LUMP_SUM", "FIXED_UNIT_PRICE", "ADJUSTABLE_UNIT_PRICE", "TIME_BASED", "MIXED"];
    public static readonly string[] Statuses = ["DRAFT", "ACTIVE", "SETTLEMENT_PENDING", "SETTLED", "CANCELLED"];
    public static readonly string[] Kinds = ["ADVANCE", "INTERIM", "RETENTION_RELEASE"];

    // ---------------------------------------------------------------- contract

    public async Task<ContractorContractDto> CreateAsync(ContractorContractInput r, CancellationToken ct = default)
    {
        permissions.Ensure(ProcurementPermissions.ContractManage);
        var projectId = Input.Required(r.ProjectId, "projectId");
        var project = await projects.GetProjectAsync(projectId, ct);
        if (project is null || !(await access.ForPermissionAsync(ProcurementPermissions.ContractManage, ct)).Allows(projectId)) throw new NotFoundException("Dự án", projectId);
        var v = await ValidateAsync(r, project.LegalEntityId, ct);
        var id = await Db.InTransactionAsync(async () =>
        {
            var no = $"HDNT{clock.BusinessToday:yyMM}-{await ScalarAsync<long>("SELECT NEXT VALUE FOR pur.DocNo;"):D5}";
            var newId = await ScalarAsync<long>("""
                INSERT INTO pur.ContractorContract (TenantId, LegalEntityId, ContractNo, SupplierId, ProjectId, ContractType, PriceType, Title, SignedDate, StartDate,
                    EndDate, OriginalValue, CurrentValue, AdvanceAmount, AdvanceRecoveryPct, RetentionPct, PaymentTermDays, DocumentId, Note, Status, CreatedBy)
                VALUES (@TenantId, @LegalEntityId, @no, @SupplierId, @projectId, @Type, @Price, @Title, @SignedDate, @StartDate, @EndDate, @Value, @Value, @Advance,
                    @RecoveryPct, @RetentionPct, @PaymentTermDays, @DocumentId, @Note, 'DRAFT', @UserId);
                SELECT CAST(SCOPE_IDENTITY() AS bigint); -- no OUTPUT clause: the table has a trigger
                """, new { me.TenantId, project.LegalEntityId, no, v.SupplierId, projectId, v.Type, v.Price, v.Title, r.SignedDate, r.StartDate, r.EndDate, v.Value,
                    v.Advance, v.RecoveryPct, v.RetentionPct, r.PaymentTermDays, r.DocumentId, v.Note, me.UserId });
            await InsertLinesAsync(newId, v.Lines, null, 0);
            await audit.WriteAsync("CREATE", Entity, newId, after: new { no, v.SupplierId, projectId, v.Type, v.Price, v.Value, v.Advance, v.RecoveryPct, v.RetentionPct,
                lines = v.Lines.Count }, legalEntityId: project.LegalEntityId, ct: ct);
            return newId;
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<ContractorContractDto> UpdateAsync(long id, ContractorContractInput r, CancellationToken ct = default)
    {
        var rv = SupplierService.RowVersion(r.RowVersion);
        var c = await LoadHeadAsync(id, ProcurementPermissions.ContractManage, ct);
        if (c.Status != "DRAFT") throw new BusinessRuleException("PUR_CONTRACT_LOCKED", "Chỉ sửa hợp đồng nháp; sau khi hiệu lực, thay đổi khối lượng qua phát sinh.");
        if (r.ProjectId is { } p && p != c.ProjectId) throw ValidationException.For("projectId", "Không đổi dự án của hợp đồng.");
        if (r.SupplierId is { } s && s != c.SupplierId) throw ValidationException.For("supplierId", "Không đổi nhà thầu của hợp đồng.");
        var v = await ValidateAsync(r with { SupplierId = c.SupplierId }, c.LegalEntityId, ct);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE pur.ContractorContract SET ContractType = @Type, PriceType = @Price, Title = @Title, SignedDate = @SignedDate, StartDate = @StartDate,
                        EndDate = @EndDate, OriginalValue = @Value, CurrentValue = @Value, AdvanceAmount = @Advance, AdvanceRecoveryPct = @RecoveryPct,
                        RetentionPct = @RetentionPct, PaymentTermDays = @PaymentTermDays, DocumentId = @DocumentId, Note = @Note, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { v.Type, v.Price, v.Title, r.SignedDate, r.StartDate, r.EndDate, v.Value, v.Advance, v.RecoveryPct, v.RetentionPct, r.PaymentTermDays,
                        r.DocumentId, v.Note, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await ExecAsync("DELETE FROM pur.ContractorContractLine WHERE ContractId = @id;", new { id });
            await InsertLinesAsync(id, v.Lines, null, 0);
            await audit.WriteAsync("UPDATE", Entity, id, before: new { c.OriginalValue, c.AdvanceAmount, c.RetentionPct, c.AdvanceRecoveryPct },
                after: new { v.Value, v.Advance, v.RetentionPct, v.RecoveryPct, lines = v.Lines.Count }, legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>DRAFT → ACTIVE by a second person (not the author): the signed copy and the signing date are required; the value becomes a commitment.</summary>
    public async Task<ContractorContractDto> ActivateAsync(long id, ContractActionRequest r, CancellationToken ct = default)
    {
        var rv = SupplierService.RowVersion(r.RowVersion);
        var c = await LoadHeadAsync(id, ProcurementPermissions.ContractApprove, ct);
        if (c.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ cho hiệu lực hợp đồng nháp.");
        if (c.CreatedBy == me.UserId) throw new BusinessRuleException("SOD_VIOLATION", "Người lập hợp đồng không tự cho hiệu lực (cần người thứ hai).");
        var docId = r.DocumentId ?? c.DocumentId ?? throw ValidationException.For("documentId", "Cần bản hợp đồng đã ký (tài liệu).");
        await EnsureDocumentAsync(docId, c.LegalEntityId, "documentId", ct);
        var signed = r.SignedDate ?? c.SignedDate ?? throw ValidationException.For("signedDate", "Cần ngày ký hợp đồng.");
        if (signed > clock.BusinessToday) throw ValidationException.For("signedDate", "Ngày ký không ở tương lai.");
        var supplier = await FirstAsync<string>("SELECT Status FROM pur.Supplier WHERE Id = @SupplierId AND IsDeleted = 0;", new { c.SupplierId });
        if (supplier != "ACTIVE") throw new BusinessRuleException("PUR_SUPPLIER_BLOCKED", "Nhà thầu đang bị chặn.");
        await Db.InTransactionAsync(async () =>
        {
            // LD-020 / BR-FIN-02: the contract value becomes a commitment of the project – FIN_BUDGET_CONTROL decides on an overrun
            await budgetControl.CheckCommitmentAsync(new BudgetCommitmentCheck(c.ProjectId, c.LegalEntityId, Entity, id, c.ContractNo, c.CurrentValue,
                r.OverBudgetReason), ct);
            try
            {
                if (await ExecAsync("""
                        UPDATE pur.ContractorContract SET Status = 'ACTIVE', DocumentId = @docId, SignedDate = @signed, ActivatedBy = @UserId, ActivatedAt = @now,
                            StatusReason = NULL, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                        WHERE Id = @id AND Status = 'DRAFT' AND CAST(RowVersion AS bigint) = @rv;
                        """, new { docId, signed, me.UserId, now = clock.UtcNow, id, rv }) == 0)
                    throw new ConcurrencyConflictException();
            }
            catch (SqlException e) when (e.Number == 51772) { throw new BusinessRuleException("PUR_CONTRACT_EMPTY", "Hợp đồng cần có dòng khối lượng và nhà thầu đang hoạt động."); }
            await audit.WriteAsync("ACTIVATE", Entity, id, before: new { c.Status }, after: new { Status = "ACTIVE", docId, signed, c.CurrentValue },
                legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<ContractorContractDto> CancelAsync(long id, ContractActionRequest r, CancellationToken ct = default)
    {
        var rv = SupplierService.RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var c = await LoadHeadAsync(id, ProcurementPermissions.ContractManage, ct);
        if (c.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ hủy hợp đồng nháp; hợp đồng đã hiệu lực kết thúc bằng quyết toán.");
        await SetContractStatusAsync(c, rv, "CANCELLED", reason, "CANCEL", ct);
        return await GetAsync(id, ct);
    }

    /// <summary>
    /// ACTIVE → SETTLEMENT_PENDING (quyết toán): nothing in draft, the advance fully recovered; the settled value = approved accepted value; the
    /// settlement record (document) is required. Another person approves (→ SETTLED) or returns it (→ ACTIVE).
    /// </summary>
    public async Task<ContractorContractDto> RequestSettlementAsync(long id, ContractActionRequest r, CancellationToken ct = default)
    {
        var rv = SupplierService.RowVersion(r.RowVersion);
        var c = await LoadHeadAsync(id, ProcurementPermissions.ContractManage, ct);
        if (c.Status != "ACTIVE") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ trình quyết toán hợp đồng đang hiệu lực.");
        var docId = Input.Required(r.DocumentId, "documentId");
        await EnsureDocumentAsync(docId, c.LegalEntityId, "documentId", ct);
        var drafts = await ScalarAsync<int>("""
            SELECT (SELECT COUNT(*) FROM pur.VariationOrder WHERE ContractId = @id AND Status = 'DRAFT' AND IsDeleted = 0)
                 + (SELECT COUNT(*) FROM pur.WorkAcceptance WHERE ContractId = @id AND Status = 'DRAFT' AND IsDeleted = 0)
                 + (SELECT COUNT(*) FROM pur.PaymentCertificate WHERE ContractId = @id AND Status = 'DRAFT' AND IsDeleted = 0);
            """, new { id });
        if (drafts > 0) throw new BusinessRuleException("PUR_SETTLEMENT_OPEN_ITEMS", "Còn phát sinh / nghiệm thu / chứng nhận thanh toán nháp: duyệt hoặc hủy trước khi quyết toán.");
        var pos = await PositionAsync(id, c.OriginalValue, c.CurrentValue);
        if (pos.AdvanceOutstanding > 0)
            throw new BusinessRuleException("PUR_ADVANCE_NOT_RECOVERED", $"Tạm ứng chưa thu hồi hết ({pos.AdvanceOutstanding:N0} đ): thu hồi trong chứng nhận thanh toán đợt trước khi quyết toán.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE pur.ContractorContract SET Status = 'SETTLEMENT_PENDING', SettlementRequestedBy = @UserId, SettlementRequestedAt = @now,
                        SettlementDocumentId = @docId, SettledValue = @value, StatusReason = NULL, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'ACTIVE' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { me.UserId, now = clock.UtcNow, docId, value = pos.AcceptedValue, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("REQUEST_SETTLEMENT", Entity, id, before: new { c.Status }, after: new { Status = "SETTLEMENT_PENDING", settledValue = pos.AcceptedValue,
                docId, pos.CurrentValue }, legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<ContractorContractDto> ApproveSettlementAsync(long id, ContractActionRequest r, CancellationToken ct = default)
    {
        var rv = SupplierService.RowVersion(r.RowVersion);
        var c = await LoadHeadAsync(id, ProcurementPermissions.ContractApprove, ct);
        if (c.Status != "SETTLEMENT_PENDING") throw new BusinessRuleException("INVALID_TRANSITION", "Hợp đồng không chờ duyệt quyết toán.");
        if (c.SettlementRequestedBy == me.UserId) throw new BusinessRuleException("SOD_VIOLATION", "Người trình quyết toán không tự duyệt (cần người thứ hai).");
        var accepted = (await PositionAsync(id, c.OriginalValue, c.CurrentValue)).AcceptedValue;
        if (accepted != c.SettledValue) throw new BusinessRuleException("PUR_SETTLEMENT_STALE", "Giá trị nghiệm thu đã đổi sau khi trình: trả lại và trình lại quyết toán.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE pur.ContractorContract SET Status = 'SETTLED', SettledBy = @UserId, SettledAt = @now, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'SETTLEMENT_PENDING' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { me.UserId, now = clock.UtcNow, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("SETTLE", Entity, id, before: new { c.Status, c.CurrentValue }, after: new { Status = "SETTLED", c.SettledValue },
                legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<ContractorContractDto> ReturnSettlementAsync(long id, ContractActionRequest r, CancellationToken ct = default)
    {
        var rv = SupplierService.RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var c = await LoadHeadAsync(id, ProcurementPermissions.ContractApprove, ct);
        if (c.Status != "SETTLEMENT_PENDING") throw new BusinessRuleException("INVALID_TRANSITION", "Hợp đồng không chờ duyệt quyết toán.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE pur.ContractorContract SET Status = 'ACTIVE', SettlementRequestedBy = NULL, SettlementRequestedAt = NULL, SettlementDocumentId = NULL,
                        SettledValue = NULL, StatusReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'SETTLEMENT_PENDING' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { reason, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("RETURN_SETTLEMENT", Entity, id, before: new { c.Status, c.SettledValue }, after: new { Status = "ACTIVE", reason },
                legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    // ---------------------------------------------------------------- variation orders

    public async Task<ContractorContractDto> CreateVariationAsync(long contractId, VariationInput r, CancellationToken ct = default)
    {
        var c = await LoadHeadAsync(contractId, ProcurementPermissions.ContractManage, ct);
        if (c.Status != "ACTIVE") throw new BusinessRuleException("PUR_CONTRACT_NOT_ACTIVE", "Chỉ lập phát sinh cho hợp đồng đang hiệu lực.");
        var title = Input.Text(r.Title, "title", 255);
        var reason = Input.Text(r.Reason, "reason", 2000);
        if (r.DocumentId is { } d) await EnsureDocumentAsync(d, c.LegalEntityId, "documentId", ct);
        var boq = (await LinesAsync([contractId])).ToDictionary(l => l.Id);
        var lines = r.Lines ?? [];
        if (lines.Count == 0 || lines.Count > MaxLines) throw ValidationException.For("lines", $"Cần 1–{MaxLines} dòng phát sinh.");
        var parsed = lines.Select((l, i) =>
        {
            var delta = Math.Round(Input.Required(l.QuantityDelta, $"lines[{i}].quantityDelta"), 6);
            if (delta == 0) throw ValidationException.For($"lines[{i}].quantityDelta", "Khối lượng thay đổi khác 0.");
            if (l.ContractLineId is { } lineId)
            {
                if (!boq.TryGetValue(lineId, out var b)) throw ValidationException.For($"lines[{i}].contractLineId", "Dòng không thuộc hợp đồng.");
                if (b.Quantity + delta < b.AcceptedQuantity)
                    throw new BusinessRuleException("PUR_VARIATION_BELOW_ACCEPTED", $"Dòng {b.Seq}: khối lượng sau phát sinh nhỏ hơn khối lượng đã nghiệm thu ({b.AcceptedQuantity}).");
                return (LineId: (long?)lineId, Desc: (string?)null, Unit: (string?)null, Price: (decimal?)null, Delta: delta, Cost: (string?)null,
                    Amount: Math.Round(delta * b.UnitPrice, 0, MidpointRounding.AwayFromZero));
            }
            if (delta < 0) throw ValidationException.For($"lines[{i}].quantityDelta", "Hạng mục mới có khối lượng > 0.");
            var price = Math.Round(Input.Required(l.UnitPrice, $"lines[{i}].unitPrice"), 0);
            if (price < 0) throw ValidationException.For($"lines[{i}].unitPrice", "Đơn giá không âm.");
            return (LineId: (long?)null, Desc: (string?)Input.Text(l.Description, $"lines[{i}].description", 500), Unit: (string?)Input.Text(l.Unit, $"lines[{i}].unit", 50),
                Price: (decimal?)price, Delta: delta, Cost: string.IsNullOrWhiteSpace(l.CostCode) ? null : Input.Code(l.CostCode, $"lines[{i}].costCode"),
                Amount: Math.Round(delta * price, 0, MidpointRounding.AwayFromZero));
        }).ToList();
        if (parsed.Where(x => x.LineId is not null).GroupBy(x => x.LineId).Any(g => g.Count() > 1))
            throw ValidationException.For("lines", "Mỗi dòng hợp đồng chỉ xuất hiện một lần trong phát sinh.");
        var amount = parsed.Sum(x => x.Amount);
        if (c.CurrentValue + amount < 0) throw ValidationException.For("lines", "Giá trị hợp đồng sau phát sinh không âm.");
        await Db.InTransactionAsync(async () =>
        {
            var no = $"PS{clock.BusinessToday:yyMM}-{await ScalarAsync<long>("SELECT NEXT VALUE FOR pur.DocNo;"):D5}";
            var vid = await ScalarAsync<long>("""
                INSERT INTO pur.VariationOrder (TenantId, LegalEntityId, VariationNo, ContractId, Title, Reason, Amount, DocumentId, Status, CreatedBy)
                VALUES (@TenantId, @LegalEntityId, @no, @contractId, @title, @reason, @amount, @DocumentId, 'DRAFT', @UserId);
                SELECT CAST(SCOPE_IDENTITY() AS bigint);
                """, new { me.TenantId, c.LegalEntityId, no, contractId, title, reason, amount, r.DocumentId, me.UserId });
            short seq = 0;
            foreach (var x in parsed)
                await ExecAsync("""
                    INSERT INTO pur.VariationOrderLine (TenantId, VariationId, Seq, ContractLineId, Description, Unit, UnitPrice, QuantityDelta, CostCode, CreatedBy)
                    VALUES (@TenantId, @vid, @seq, @LineId, @Desc, @Unit, @Price, @Delta, @Cost, @UserId);
                    """, new { me.TenantId, vid, seq = ++seq, x.LineId, x.Desc, x.Unit, x.Price, x.Delta, x.Cost, me.UserId });
            await audit.WriteAsync("CREATE", VariationEntity, vid, after: new { no, contractId, title, amount, lines = parsed.Count }, legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(contractId, ct);
    }

    /// <summary>DRAFT → APPROVED by a second person: BOQ quantities change / new lines are added and the contract value (commitment) moves.</summary>
    public async Task<ContractorContractDto> ApproveVariationAsync(long id, ContractActionRequest r, CancellationToken ct = default)
    {
        var rv = SupplierService.RowVersion(r.RowVersion);
        var (vo, c) = await LoadVariationAsync(id, ProcurementPermissions.ContractApprove, ct);
        if (vo.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Phát sinh đã được quyết định.");
        if (vo.CreatedBy == me.UserId) throw new BusinessRuleException("SOD_VIOLATION", "Người lập phát sinh không tự duyệt (cần người thứ hai).");
        if (c.Status != "ACTIVE") throw new BusinessRuleException("PUR_CONTRACT_NOT_ACTIVE", "Hợp đồng không còn hiệu lực.");
        await Db.InTransactionAsync(async () =>
        {
            // the contract value after the variation (per line rounding, as the BOQ), computed before the variation is decided
            var value = await ScalarAsync<decimal>("""
                SELECT ISNULL((SELECT SUM(ROUND((l.Quantity + ISNULL(v.QuantityDelta, 0)) * l.UnitPrice, 0))
                               FROM pur.ContractorContractLine l WITH (UPDLOCK) LEFT JOIN pur.VariationOrderLine v ON v.ContractLineId = l.Id AND v.VariationId = @id
                               WHERE l.ContractId = @ContractId), 0)
                     + ISNULL((SELECT SUM(ROUND(v.QuantityDelta * v.UnitPrice, 0)) FROM pur.VariationOrderLine v WHERE v.VariationId = @id AND v.ContractLineId IS NULL), 0);
                """, new { id, vo.ContractId });
            var delta = value - c.CurrentValue;
            if (value < 0) throw new BusinessRuleException("PUR_VARIATION_NEGATIVE", "Giá trị hợp đồng sau phát sinh không âm.");
            // LD-020 / BR-FIN-02: a variation that raises the contract value raises the commitment – FIN_BUDGET_CONTROL decides on an overrun
            if (delta > 0)
                await budgetControl.CheckCommitmentAsync(new BudgetCommitmentCheck(c.ProjectId, c.LegalEntityId, VariationEntity, id, vo.VariationNo, delta,
                    r.OverBudgetReason), ct);
            if (await ExecAsync("""
                    UPDATE pur.VariationOrder SET Status = 'APPROVED', Amount = @delta, ApprovedBy = @UserId, ApprovedAt = @now, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { delta, me.UserId, now = clock.UtcNow, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            try
            {
                await ExecAsync("""
                    UPDATE l SET Quantity = l.Quantity + v.QuantityDelta, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    FROM pur.ContractorContractLine l JOIN pur.VariationOrderLine v ON v.ContractLineId = l.Id
                    WHERE v.VariationId = @id;
                    """, new { me.UserId, id });
            }
            catch (SqlException e) when (e.Number == 547)
            {
                throw new BusinessRuleException("PUR_VARIATION_BELOW_ACCEPTED", "Khối lượng sau phát sinh nhỏ hơn khối lượng đã nghiệm thu.");
            }
            var maxSeq = await ScalarAsync<short>("SELECT ISNULL(MAX(Seq), 0) FROM pur.ContractorContractLine WHERE ContractId = @ContractId;", new { vo.ContractId });
            await ExecAsync("""
                INSERT INTO pur.ContractorContractLine (TenantId, ContractId, Seq, ItemCode, Description, Unit, Quantity, UnitPrice, CostCode, VariationId, CreatedBy)
                SELECT @TenantId, @ContractId, @maxSeq + ROW_NUMBER() OVER (ORDER BY v.Seq), NULL, v.Description, v.Unit, v.QuantityDelta, v.UnitPrice, v.CostCode, @id, @UserId
                FROM pur.VariationOrderLine v WHERE v.VariationId = @id AND v.ContractLineId IS NULL;
                """, new { me.TenantId, vo.ContractId, maxSeq, id, me.UserId });
            await ExecAsync("UPDATE pur.ContractorContract SET CurrentValue = @value, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId WHERE Id = @ContractId AND Status = 'ACTIVE';",
                new { value, me.UserId, vo.ContractId });
            await audit.WriteAsync("APPROVE", VariationEntity, id, before: new { vo.Status, contractValue = c.CurrentValue },
                after: new { Status = "APPROVED", amount = delta, contractValue = value }, legalEntityId: c.LegalEntityId, ct: ct);
            await audit.WriteAsync("VARIATION", Entity, vo.ContractId, before: new { c.CurrentValue }, after: new { CurrentValue = value, variation = vo.VariationNo },
                legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(vo.ContractId, ct);
    }

    public Task<ContractorContractDto> RejectVariationAsync(long id, ContractActionRequest r, CancellationToken ct = default) =>
        EndVariationAsync(id, r, "REJECTED", ProcurementPermissions.ContractApprove, ct);
    public Task<ContractorContractDto> CancelVariationAsync(long id, ContractActionRequest r, CancellationToken ct = default) =>
        EndVariationAsync(id, r, "CANCELLED", ProcurementPermissions.ContractManage, ct);

    private async Task<ContractorContractDto> EndVariationAsync(long id, ContractActionRequest r, string to, string permission, CancellationToken ct)
    {
        var rv = SupplierService.RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var (vo, c) = await LoadVariationAsync(id, permission, ct);
        if (vo.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Phát sinh đã được quyết định.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE pur.VariationOrder SET Status = @to, StatusReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { to, reason, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync(to == "REJECTED" ? "REJECT" : "CANCEL", VariationEntity, id, before: new { vo.Status }, after: new { Status = to, reason },
                legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(vo.ContractId, ct);
    }

    // ---------------------------------------------------------------- work acceptance (nghiệm thu khối lượng)

    public async Task<ContractorContractDto> CreateAcceptanceAsync(long contractId, AcceptanceInput r, CancellationToken ct = default)
    {
        var c = await LoadHeadAsync(contractId, ProcurementPermissions.AcceptanceManage, ct);
        if (c.Status != "ACTIVE") throw new BusinessRuleException("PUR_CONTRACT_NOT_ACTIVE", "Chỉ nghiệm thu khối lượng của hợp đồng đang hiệu lực.");
        var date = Input.Required(r.AcceptanceDate, "acceptanceDate");
        if (date > clock.BusinessToday) throw ValidationException.For("acceptanceDate", "Ngày nghiệm thu không ở tương lai.");
        var docId = Input.Required(r.DocumentId, "documentId");
        await EnsureDocumentAsync(docId, c.LegalEntityId, "documentId", ct);
        var note = Input.Optional(r.Note, "note", 1000);
        var boq = (await LinesAsync([contractId])).ToDictionary(l => l.Id);
        var lines = r.Lines ?? [];
        if (lines.Count == 0 || lines.Count > MaxLines) throw ValidationException.For("lines", $"Cần 1–{MaxLines} dòng nghiệm thu.");
        var pending = await PendingAcceptedAsync(contractId, null);
        var parsed = lines.Select((l, i) =>
        {
            var lineId = Input.Required(l.ContractLineId, $"lines[{i}].contractLineId");
            if (!boq.TryGetValue(lineId, out var b)) throw ValidationException.For($"lines[{i}].contractLineId", "Dòng không thuộc hợp đồng.");
            var qty = Math.Round(Input.Required(l.Quantity, $"lines[{i}].quantity"), 6);
            if (qty <= 0) throw ValidationException.For($"lines[{i}].quantity", "Khối lượng nghiệm thu > 0.");
            if (b.AcceptedQuantity + pending.GetValueOrDefault(lineId) + qty > b.Quantity)
                throw new BusinessRuleException("PUR_OVER_ACCEPTANCE",
                    $"Dòng {b.Seq}: lũy kế nghiệm thu ({b.AcceptedQuantity + pending.GetValueOrDefault(lineId) + qty}) vượt khối lượng hợp đồng ({b.Quantity}) – lập phát sinh trước.");
            return (LineId: lineId, Qty: qty, Amount: Math.Round(qty * b.UnitPrice, 0, MidpointRounding.AwayFromZero));
        }).ToList();
        if (parsed.GroupBy(x => x.LineId).Any(g => g.Count() > 1)) throw ValidationException.For("lines", "Mỗi dòng hợp đồng chỉ xuất hiện một lần.");
        await Db.InTransactionAsync(async () =>
        {
            var no = $"NTKL{clock.BusinessToday:yyMM}-{await ScalarAsync<long>("SELECT NEXT VALUE FOR pur.DocNo;"):D5}";
            var aid = await ScalarAsync<long>("""
                INSERT INTO pur.WorkAcceptance (TenantId, LegalEntityId, AcceptanceNo, ContractId, AcceptanceDate, PeriodTo, DocumentId, Amount, Note, Status, CreatedBy)
                VALUES (@TenantId, @LegalEntityId, @no, @contractId, @date, @PeriodTo, @docId, @amount, @note, 'DRAFT', @UserId);
                SELECT CAST(SCOPE_IDENTITY() AS bigint);
                """, new { me.TenantId, c.LegalEntityId, no, contractId, date, r.PeriodTo, docId, amount = parsed.Sum(x => x.Amount), note, me.UserId });
            foreach (var x in parsed)
                await ExecAsync("""
                    INSERT INTO pur.WorkAcceptanceLine (TenantId, AcceptanceId, ContractLineId, Quantity, Amount, CreatedBy)
                    VALUES (@TenantId, @aid, @LineId, @Qty, @Amount, @UserId);
                    """, new { me.TenantId, aid, x.LineId, x.Qty, x.Amount, me.UserId });
            await audit.WriteAsync("CREATE", AcceptanceEntity, aid, after: new { no, contractId, date, docId, amount = parsed.Sum(x => x.Amount), lines = parsed.Count },
                legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(contractId, ct);
    }

    /// <summary>DRAFT → APPROVED by a second person: the accepted quantities are added to the BOQ (never past the contract quantity).</summary>
    public async Task<ContractorContractDto> ApproveAcceptanceAsync(long id, ContractActionRequest r, CancellationToken ct = default)
    {
        var rv = SupplierService.RowVersion(r.RowVersion);
        var (a, c) = await LoadAcceptanceAsync(id, ProcurementPermissions.AcceptanceApprove, ct);
        if (a.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Biên bản nghiệm thu đã được quyết định.");
        if (a.CreatedBy == me.UserId) throw new BusinessRuleException("SOD_VIOLATION", "Người lập nghiệm thu không tự duyệt (cần người thứ hai).");
        if (c.Status != "ACTIVE") throw new BusinessRuleException("PUR_CONTRACT_NOT_ACTIVE", "Hợp đồng không còn hiệu lực.");
        await Db.InTransactionAsync(async () =>
        {
            try
            {
                await ExecAsync("""
                    UPDATE l SET AcceptedQuantity = l.AcceptedQuantity + a.Quantity, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    FROM pur.ContractorContractLine l WITH (UPDLOCK) JOIN pur.WorkAcceptanceLine a ON a.ContractLineId = l.Id
                    WHERE a.AcceptanceId = @id;
                    """, new { me.UserId, id });
            }
            catch (SqlException e) when (e.Number == 547)
            {
                throw new BusinessRuleException("PUR_OVER_ACCEPTANCE", "Lũy kế nghiệm thu vượt khối lượng hợp đồng – lập phát sinh trước.");
            }
            if (await ExecAsync("""
                    UPDATE pur.WorkAcceptance SET Status = 'APPROVED', ApprovedBy = @UserId, ApprovedAt = @now, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { me.UserId, now = clock.UtcNow, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("APPROVE", AcceptanceEntity, id, before: new { a.Status }, after: new { Status = "APPROVED", a.Amount }, legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(a.ContractId, ct);
    }

    public async Task<ContractorContractDto> CancelAcceptanceAsync(long id, ContractActionRequest r, CancellationToken ct = default)
    {
        var rv = SupplierService.RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var (a, c) = await LoadAcceptanceAsync(id, ProcurementPermissions.AcceptanceManage, ct);
        if (a.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ hủy biên bản nghiệm thu nháp.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE pur.WorkAcceptance SET Status = 'CANCELLED', StatusReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { reason, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("CANCEL", AcceptanceEntity, id, before: new { a.Status }, after: new { Status = "CANCELLED", reason }, legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(a.ContractId, ct);
    }

    // ---------------------------------------------------------------- payment certificates

    public async Task<ContractorContractDto> CreateCertificateAsync(long contractId, CertificateInput r, CancellationToken ct = default)
    {
        var c = await LoadHeadAsync(contractId, ProcurementPermissions.CertificateManage, ct);
        var kind = Input.OneOf(r.Kind, "kind", Kinds);
        var note = Input.Optional(r.Note, "note", 1000);
        var pos = await PositionAsync(contractId, c.OriginalValue, c.CurrentValue);
        decimal gross = 0, advance = 0, recovery = 0, held = 0, released = 0;
        long? acceptanceId = null;
        switch (kind)
        {
            case "ADVANCE":
                if (c.Status != "ACTIVE") throw new BusinessRuleException("PUR_CONTRACT_NOT_ACTIVE", "Tạm ứng chỉ cho hợp đồng đang hiệu lực.");
                advance = Money(r.AdvanceAmount, "advanceAmount");
                if (advance <= 0) throw ValidationException.For("advanceAmount", "Số tạm ứng > 0.");
                var advanced = await ScalarAsync<decimal>("""
                    SELECT ISNULL(SUM(AdvanceAmount), 0) FROM pur.PaymentCertificate WHERE ContractId = @contractId AND Status <> 'CANCELLED' AND IsDeleted = 0;
                    """, new { contractId });
                if (advanced + advance > c.AdvanceAmount)
                    throw new BusinessRuleException("PUR_OVER_ADVANCE", $"Lũy kế tạm ứng ({advanced + advance:N0} đ) vượt mức tạm ứng của hợp đồng ({c.AdvanceAmount:N0} đ).");
                break;
            case "INTERIM":
                if (c.Status != "ACTIVE") throw new BusinessRuleException("PUR_CONTRACT_NOT_ACTIVE", "Thanh toán đợt chỉ cho hợp đồng đang hiệu lực.");
                acceptanceId = Input.Required(r.AcceptanceId, "acceptanceId");
                var acc = await FirstAsync<(long ContractId, string Status, decimal Amount)>(
                    "SELECT ContractId, Status, Amount FROM pur.WorkAcceptance WHERE Id = @acceptanceId AND IsDeleted = 0;", new { acceptanceId });
                if (acc == default || acc.ContractId != contractId) throw ValidationException.For("acceptanceId", "Biên bản nghiệm thu không thuộc hợp đồng.");
                if (acc.Status != "APPROVED") throw new BusinessRuleException("PUR_ACCEPTANCE_NOT_APPROVED", "Chỉ thanh toán theo biên bản nghiệm thu đã duyệt.");
                if (await ScalarAsync<int>("SELECT COUNT(*) FROM pur.PaymentCertificate WHERE AcceptanceId = @acceptanceId AND Status <> 'CANCELLED' AND IsDeleted = 0;",
                        new { acceptanceId }) > 0)
                    throw new ConflictException("Biên bản nghiệm thu này đã có chứng nhận thanh toán.", "PUR_ACCEPTANCE_CERTIFIED");
                gross = acc.Amount;
                held = Math.Round(gross * c.RetentionPct / 100m, 0, MidpointRounding.AwayFromZero);
                var outstanding = await OutstandingAdvanceAsync(contractId);
                var max = Math.Min(outstanding, gross - held);
                if (r.AdvanceRecovery is { } given)
                {
                    recovery = Money(given, "advanceRecovery");
                    if (recovery > max) throw ValidationException.For("advanceRecovery", $"Thu hồi tạm ứng tối đa {max:N0} đ (tạm ứng còn lại, không vượt số được thanh toán).");
                }
                else recovery = Math.Min(max, Math.Round(gross * c.AdvanceRecoveryPct / 100m, 0, MidpointRounding.AwayFromZero));
                break;
            default: // RETENTION_RELEASE
                if (c.Status != "SETTLED") throw new BusinessRuleException("PUR_CONTRACT_NOT_SETTLED", "Chỉ hoàn trả tiền giữ lại sau khi hợp đồng đã quyết toán.");
                released = Money(r.RetentionReleased, "retentionReleased");
                var left = pos.RetentionHeld - await ScalarAsync<decimal>("""
                    SELECT ISNULL(SUM(RetentionReleased), 0) FROM pur.PaymentCertificate WHERE ContractId = @contractId AND Status <> 'CANCELLED' AND IsDeleted = 0;
                    """, new { contractId });
                if (released <= 0 || released > left)
                    throw new BusinessRuleException("PUR_OVER_RETENTION_RELEASE", $"Số hoàn trả phải > 0 và không vượt tiền giữ lại còn lại ({left:N0} đ).");
                break;
        }
        var net = gross + advance - recovery - held + released;
        await Db.InTransactionAsync(async () =>
        {
            var no = $"CNTT{clock.BusinessToday:yyMM}-{await ScalarAsync<long>("SELECT NEXT VALUE FOR pur.DocNo;"):D5}";
            long cid;
            try
            {
                cid = await ScalarAsync<long>("""
                    INSERT INTO pur.PaymentCertificate (TenantId, LegalEntityId, CertificateNo, ContractId, Kind, AcceptanceId, GrossAmount, AdvanceAmount, AdvanceRecovery,
                        RetentionHeld, RetentionReleased, NetAmount, Note, Status, CreatedBy)
                    VALUES (@TenantId, @LegalEntityId, @no, @contractId, @kind, @acceptanceId, @gross, @advance, @recovery, @held, @released, @net, @note, 'DRAFT', @UserId);
                    SELECT CAST(SCOPE_IDENTITY() AS bigint);
                    """, new { me.TenantId, c.LegalEntityId, no, contractId, kind, acceptanceId, gross, advance, recovery, held, released, net, note, me.UserId });
            }
            catch (SqlException e) when (e.Number is 2601 or 2627) { throw new ConflictException("Biên bản nghiệm thu này đã có chứng nhận thanh toán.", "PUR_ACCEPTANCE_CERTIFIED"); }
            catch (SqlException e) when (e.Number == 51779) { throw new BusinessRuleException("PUR_CERTIFICATE_LIMIT", "Chứng nhận vượt khối lượng nghiệm thu, mức tạm ứng hoặc tiền giữ lại."); }
            await audit.WriteAsync("CREATE", CertificateEntity, cid, after: new { no, contractId, kind, acceptanceId, gross, advance, recovery, held, released, net },
                legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(contractId, ct);
    }

    /// <summary>DRAFT → APPROVED by a second person (step-up); the limits are checked again (and by the database).</summary>
    public async Task<ContractorContractDto> ApproveCertificateAsync(long id, ContractActionRequest r, CancellationToken ct = default)
    {
        var rv = SupplierService.RowVersion(r.RowVersion);
        var (p, c) = await LoadCertificateAsync(id, ProcurementPermissions.CertificateApprove, ct);
        if (p.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ duyệt chứng nhận nháp.");
        if (p.CreatedBy == me.UserId) throw new BusinessRuleException("SOD_VIOLATION", "Người lập chứng nhận thanh toán không tự duyệt (cần người thứ hai).");
        if (p.Kind == "INTERIM" && p.AdvanceRecovery > await OutstandingAdvanceAsync(p.ContractId, excludeCertificateId: id))
            throw new BusinessRuleException("PUR_CERTIFICATE_LIMIT", "Thu hồi tạm ứng vượt số tạm ứng đã duyệt còn lại: hủy và lập lại chứng nhận.");
        await Db.InTransactionAsync(async () =>
        {
            try
            {
                if (await ExecAsync("""
                        UPDATE pur.PaymentCertificate SET Status = 'APPROVED', ApprovedBy = @UserId, ApprovedAt = @now, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                        WHERE Id = @id AND Status = 'DRAFT' AND CAST(RowVersion AS bigint) = @rv;
                        """, new { me.UserId, now = clock.UtcNow, id, rv }) == 0)
                    throw new ConcurrencyConflictException();
            }
            catch (SqlException e) when (e.Number == 51779) { throw new BusinessRuleException("PUR_CERTIFICATE_LIMIT", "Chứng nhận vượt khối lượng nghiệm thu, mức tạm ứng hoặc tiền giữ lại."); }
            await audit.WriteAsync("APPROVE", CertificateEntity, id, before: new { p.Status }, after: new { Status = "APPROVED", p.Kind, p.NetAmount },
                legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(p.ContractId, ct);
    }

    /// <summary>A draft is cancelled by its preparer's role; an approved certificate only by an approver and only while no invoice refers to it.</summary>
    public async Task<ContractorContractDto> CancelCertificateAsync(long id, ContractActionRequest r, CancellationToken ct = default)
    {
        var rv = SupplierService.RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var current = await FirstAsync<string>("SELECT Status FROM pur.PaymentCertificate WHERE Id = @id AND IsDeleted = 0;", new { id });
        var (p, c) = await LoadCertificateAsync(id, current == "APPROVED" ? ProcurementPermissions.CertificateApprove : ProcurementPermissions.CertificateManage, ct);
        if (p.Status == "CANCELLED") throw new BusinessRuleException("INVALID_TRANSITION", "Chứng nhận đã hủy.");
        if (p.InvoicedAmount > 0) throw new BusinessRuleException("PUR_CERTIFICATE_INVOICED", "Đã có hóa đơn theo chứng nhận này: từ chối hóa đơn trước khi hủy.");
        await Db.InTransactionAsync(async () =>
        {
            try
            {
                if (await ExecAsync("""
                        UPDATE pur.PaymentCertificate SET Status = 'CANCELLED', StatusReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                        WHERE Id = @id AND Status = @Status AND CAST(RowVersion AS bigint) = @rv;
                        """, new { reason, me.UserId, id, p.Status, rv }) == 0)
                    throw new ConcurrencyConflictException();
            }
            catch (SqlException e) when (e.Number == 51778) { throw new BusinessRuleException("PUR_CERTIFICATE_INVOICED", "Đã có hóa đơn theo chứng nhận này."); }
            await audit.WriteAsync("CANCEL", CertificateEntity, id, before: new { p.Status }, after: new { Status = "CANCELLED", reason }, legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(p.ContractId, ct);
    }

    // ---------------------------------------------------------------- reads

    public Task<ContractorContractDto> GetAsync(long id, CancellationToken ct = default) => GetWithAsync(id, ProcurementPermissions.ContractView, ct);

    public async Task<IReadOnlyList<ContractorContractListItem>> ListAsync(long? projectId, long? supplierId, string? status, string? q, CancellationToken ct = default)
    {
        permissions.Ensure(ProcurementPermissions.ContractView);
        var scope = await access.ForPermissionAsync(ProcurementPermissions.ContractView, ct);
        var st = Input.OptionalOneOf(status, "status", Statuses);
        return (await QueryAsync<ContractorContractListItem>("""
            SELECT TOP (500) c.Id, c.ContractNo, c.SupplierId, s.SupplierName, c.ProjectId, c.ContractType, c.Title, c.CurrentValue,
                   ISNULL((SELECT SUM(l.Amount) FROM pur.WorkAcceptanceLine l JOIN pur.WorkAcceptance a ON a.Id = l.AcceptanceId
                           WHERE a.ContractId = c.Id AND a.Status = 'APPROVED' AND a.IsDeleted = 0), 0) AS AcceptedValue, c.Status, c.SignedDate
            FROM pur.ContractorContract c JOIN pur.Supplier s ON s.Id = c.SupplierId
            WHERE c.IsDeleted = 0 AND (@all = 1 OR c.ProjectId IN @projectIds) AND (@projectId IS NULL OR c.ProjectId = @projectId)
              AND (@supplierId IS NULL OR c.SupplierId = @supplierId) AND (@st IS NULL OR c.Status = @st)
              AND (@search IS NULL OR c.ContractNo LIKE @search OR c.Title LIKE @search OR s.SupplierName LIKE @search)
            ORDER BY c.Id DESC;
            """, new { all = scope.All, projectIds = scope.ProjectIds.DefaultIfEmpty(-1).ToArray(), projectId, supplierId, st, search = Like(q) })).ToList();
    }

    private sealed record Head(long Id, long LegalEntityId, string ContractNo, long SupplierId, string SupplierName, long ProjectId, string ContractType,
        string PriceType, string Title, DateOnly? SignedDate, DateOnly? StartDate, DateOnly? EndDate, decimal OriginalValue, decimal CurrentValue,
        decimal AdvanceAmount, decimal AdvanceRecoveryPct, decimal RetentionPct, short? PaymentTermDays, long? DocumentId, string? Note, string Status,
        long? CreatedBy, DateTime CreatedAt, long? ActivatedBy, DateTime? ActivatedAt, long? SettlementRequestedBy, DateTime? SettlementRequestedAt,
        long? SettlementDocumentId, decimal? SettledValue, long? SettledBy, DateTime? SettledAt, string? StatusReason, string RowVersion);

    private async Task<Head> LoadHeadAsync(long id, string permission, CancellationToken ct)
    {
        permissions.Ensure(permission);
        var c = await FirstAsync<Head>("""
            SELECT c.Id, c.LegalEntityId, c.ContractNo, c.SupplierId, s.SupplierName, c.ProjectId, c.ContractType, c.PriceType, c.Title, c.SignedDate, c.StartDate,
                   c.EndDate, c.OriginalValue, c.CurrentValue, c.AdvanceAmount, c.AdvanceRecoveryPct, c.RetentionPct, c.PaymentTermDays, c.DocumentId, c.Note, c.Status,
                   c.CreatedBy, c.CreatedAt, c.ActivatedBy, c.ActivatedAt, c.SettlementRequestedBy, c.SettlementRequestedAt, c.SettlementDocumentId, c.SettledValue,
                   c.SettledBy, c.SettledAt, c.StatusReason, CONVERT(varchar(20), CAST(c.RowVersion AS bigint)) AS RowVersion
            FROM pur.ContractorContract c JOIN pur.Supplier s ON s.Id = c.SupplierId WHERE c.Id = @id AND c.IsDeleted = 0;
            """, new { id });
        if (c is null || !(await access.ForPermissionAsync(permission, ct)).Allows(c.ProjectId)) throw new NotFoundException("Hợp đồng nhà thầu", id);
        return c;
    }

    private async Task<ContractorContractDto> GetWithAsync(long id, string permission, CancellationToken ct)
    {
        var c = await LoadHeadAsync(id, permission, ct);
        var lines = await LinesAsync([id]);
        var vos = await VariationsAsync(id);
        var accs = await AcceptancesAsync(id);
        var certs = await CertificatesAsync(id);
        var pos = await PositionAsync(id, c.OriginalValue, c.CurrentValue);
        return new ContractorContractDto(c.Id, c.LegalEntityId, c.ContractNo, c.SupplierId, c.SupplierName, c.ProjectId, c.ContractType, c.PriceType, c.Title,
            c.SignedDate, c.StartDate, c.EndDate, c.OriginalValue, c.CurrentValue, c.AdvanceAmount, c.AdvanceRecoveryPct, c.RetentionPct, c.PaymentTermDays,
            c.DocumentId, c.Note, c.Status, c.CreatedBy, c.CreatedAt, c.ActivatedBy, c.ActivatedAt, c.SettlementRequestedBy, c.SettlementRequestedAt,
            c.SettlementDocumentId, c.SettledValue, c.SettledBy, c.SettledAt, c.StatusReason, c.RowVersion, lines, vos, accs, certs, pos);
    }

    private async Task<IReadOnlyList<BoqLineDto>> LinesAsync(long[] contractIds) =>
        (await QueryAsync<BoqLineDto>("""
            SELECT l.Id, l.Seq, l.ItemCode, l.Description, l.Unit, l.Quantity, l.UnitPrice, ROUND(l.Quantity * l.UnitPrice, 0) AS Amount, l.CostCode, l.VariationId,
                   l.AcceptedQuantity,
                   ISNULL((SELECT SUM(al.Amount) FROM pur.WorkAcceptanceLine al JOIN pur.WorkAcceptance a ON a.Id = al.AcceptanceId
                           WHERE al.ContractLineId = l.Id AND a.Status = 'APPROVED' AND a.IsDeleted = 0), 0) AS AcceptedAmount
            FROM pur.ContractorContractLine l WHERE l.ContractId IN @contractIds ORDER BY l.Seq;
            """, new { contractIds })).ToList();

    private sealed record VariationRow(long Id, long ContractId, string VariationNo, string Title, string Reason, decimal Amount, long? DocumentId, string Status,
        long? CreatedBy, DateTime CreatedAt, long? ApprovedBy, DateTime? ApprovedAt, string? StatusReason, string RowVersion);

    private async Task<IReadOnlyList<VariationDto>> VariationsAsync(long contractId)
    {
        var rows = (await QueryAsync<VariationRow>(VariationSelect + " WHERE v.ContractId = @contractId AND v.IsDeleted = 0 ORDER BY v.Id;", new { contractId })).ToList();
        if (rows.Count == 0) return [];
        var lines = (await QueryAsync<(long VariationId, long Id, short Seq, long? ContractLineId, string? Description, string? Unit, decimal? UnitPrice,
            decimal QuantityDelta, string? CostCode, decimal Amount)>("""
            SELECT v.VariationId, v.Id, v.Seq, v.ContractLineId, COALESCE(v.Description, l.Description), COALESCE(v.Unit, l.Unit), COALESCE(v.UnitPrice, l.UnitPrice),
                   v.QuantityDelta, COALESCE(v.CostCode, l.CostCode), ROUND(v.QuantityDelta * COALESCE(v.UnitPrice, l.UnitPrice), 0)
            FROM pur.VariationOrderLine v LEFT JOIN pur.ContractorContractLine l ON l.Id = v.ContractLineId
            WHERE v.VariationId IN @ids ORDER BY v.VariationId, v.Seq;
            """, new { ids = rows.Select(x => x.Id).ToArray() })).ToList();
        return rows.Select(x => new VariationDto(x.Id, x.VariationNo, x.Title, x.Reason, x.Amount, x.DocumentId, x.Status, x.CreatedBy, x.CreatedAt, x.ApprovedBy,
            x.ApprovedAt, x.StatusReason, x.RowVersion, lines.Where(l => l.VariationId == x.Id)
                .Select(l => new VariationLineDto(l.Id, l.Seq, l.ContractLineId, l.Description, l.Unit, l.UnitPrice, l.QuantityDelta, l.CostCode, l.Amount)).ToList())).ToList();
    }

    private const string VariationSelect = """
        SELECT v.Id, v.ContractId, v.VariationNo, v.Title, v.Reason, v.Amount, v.DocumentId, v.Status, v.CreatedBy, v.CreatedAt, v.ApprovedBy, v.ApprovedAt,
               v.StatusReason, CONVERT(varchar(20), CAST(v.RowVersion AS bigint)) AS RowVersion
        FROM pur.VariationOrder v
        """;

    private sealed record AcceptanceRow(long Id, long ContractId, string AcceptanceNo, DateOnly AcceptanceDate, DateOnly? PeriodTo, long DocumentId, decimal Amount,
        string? Note, string Status, long? CreatedBy, DateTime CreatedAt, long? ApprovedBy, DateTime? ApprovedAt, string? StatusReason, string RowVersion);

    private const string AcceptanceSelect = """
        SELECT a.Id, a.ContractId, a.AcceptanceNo, a.AcceptanceDate, a.PeriodTo, a.DocumentId, a.Amount, a.Note, a.Status, a.CreatedBy, a.CreatedAt, a.ApprovedBy,
               a.ApprovedAt, a.StatusReason, CONVERT(varchar(20), CAST(a.RowVersion AS bigint)) AS RowVersion
        FROM pur.WorkAcceptance a
        """;

    private async Task<IReadOnlyList<AcceptanceDto>> AcceptancesAsync(long contractId)
    {
        var rows = (await QueryAsync<AcceptanceRow>(AcceptanceSelect + " WHERE a.ContractId = @contractId AND a.IsDeleted = 0 ORDER BY a.Id;", new { contractId })).ToList();
        if (rows.Count == 0) return [];
        var lines = (await QueryAsync<(long AcceptanceId, long ContractLineId, decimal Quantity, decimal Amount)>(
            "SELECT AcceptanceId, ContractLineId, Quantity, Amount FROM pur.WorkAcceptanceLine WHERE AcceptanceId IN @ids;",
            new { ids = rows.Select(x => x.Id).ToArray() })).ToList();
        return rows.Select(x => new AcceptanceDto(x.Id, x.AcceptanceNo, x.AcceptanceDate, x.PeriodTo, x.DocumentId, x.Amount, x.Note, x.Status, x.CreatedBy,
            x.CreatedAt, x.ApprovedBy, x.ApprovedAt, x.StatusReason, x.RowVersion,
            lines.Where(l => l.AcceptanceId == x.Id).Select(l => new AcceptanceLineDto(l.ContractLineId, l.Quantity, l.Amount)).ToList())).ToList();
    }

    private sealed record CertificateRow(long Id, long ContractId, string CertificateNo, string Kind, long? AcceptanceId, decimal GrossAmount, decimal AdvanceAmount,
        decimal AdvanceRecovery, decimal RetentionHeld, decimal RetentionReleased, decimal NetAmount, string? Note, string Status, long? CreatedBy, DateTime CreatedAt,
        long? ApprovedBy, DateTime? ApprovedAt, string? StatusReason, string RowVersion, decimal InvoicedAmount)
    {
        public CertificateDto ToDto() => new(Id, CertificateNo, Kind, AcceptanceId, GrossAmount, AdvanceAmount, AdvanceRecovery, RetentionHeld, RetentionReleased,
            NetAmount, Note, Status, CreatedBy, CreatedAt, ApprovedBy, ApprovedAt, StatusReason, RowVersion, InvoicedAmount);
    }

    private const string CertificateSelect = """
        SELECT p.Id, p.ContractId, p.CertificateNo, p.Kind, p.AcceptanceId, p.GrossAmount, p.AdvanceAmount, p.AdvanceRecovery, p.RetentionHeld, p.RetentionReleased,
               p.NetAmount, p.Note, p.Status, p.CreatedBy, p.CreatedAt, p.ApprovedBy, p.ApprovedAt, p.StatusReason,
               CONVERT(varchar(20), CAST(p.RowVersion AS bigint)) AS RowVersion,
               ISNULL((SELECT SUM(i.AmountBeforeTax) FROM pur.SupplierInvoice i WHERE i.PaymentCertificateId = p.Id AND i.Status <> 'REJECTED' AND i.IsDeleted = 0), 0)
                   AS InvoicedAmount
        FROM pur.PaymentCertificate p
        """;

    private async Task<IReadOnlyList<CertificateDto>> CertificatesAsync(long contractId) =>
        (await QueryAsync<CertificateRow>(CertificateSelect + " WHERE p.ContractId = @contractId AND p.IsDeleted = 0 ORDER BY p.Id;", new { contractId }))
        .Select(x => x.ToDto()).ToList();

    private async Task<(VariationRow Vo, Head Contract)> LoadVariationAsync(long id, string permission, CancellationToken ct)
    {
        permissions.Ensure(permission);
        var vo = await FirstAsync<VariationRow>(VariationSelect + " WHERE v.Id = @id AND v.IsDeleted = 0;", new { id }) ?? throw new NotFoundException("Phát sinh", id);
        return (vo, await LoadHeadAsync(vo.ContractId, permission, ct));
    }

    private async Task<(AcceptanceRow A, Head Contract)> LoadAcceptanceAsync(long id, string permission, CancellationToken ct)
    {
        permissions.Ensure(permission);
        var a = await FirstAsync<AcceptanceRow>(AcceptanceSelect + " WHERE a.Id = @id AND a.IsDeleted = 0;", new { id }) ?? throw new NotFoundException("Biên bản nghiệm thu", id);
        return (a, await LoadHeadAsync(a.ContractId, permission, ct));
    }

    private async Task<(CertificateRow P, Head Contract)> LoadCertificateAsync(long id, string permission, CancellationToken ct)
    {
        permissions.Ensure(permission);
        var p = await FirstAsync<CertificateRow>(CertificateSelect + " WHERE p.Id = @id AND p.IsDeleted = 0;", new { id }) ?? throw new NotFoundException("Chứng nhận thanh toán", id);
        return (p, await LoadHeadAsync(p.ContractId, permission, ct));
    }

    /// <summary>Position from approved documents. Advance outstanding = approved advances − recoveries of certificates not cancelled.</summary>
    private async Task<ContractPosition> PositionAsync(long contractId, decimal original, decimal current)
    {
        var x = await FirstAsync<(decimal Variations, decimal Accepted, decimal Gross, decimal Advance, decimal Recovered, decimal RecoveredLive, decimal Held,
            decimal Released, decimal Net, decimal Invoiced)>("""
            SELECT ISNULL((SELECT SUM(Amount) FROM pur.VariationOrder WHERE ContractId = @contractId AND Status = 'APPROVED' AND IsDeleted = 0), 0),
                   ISNULL((SELECT SUM(Amount) FROM pur.WorkAcceptance WHERE ContractId = @contractId AND Status = 'APPROVED' AND IsDeleted = 0), 0),
                   ISNULL(SUM(CASE WHEN p.Status = 'APPROVED' THEN p.GrossAmount END), 0),
                   ISNULL(SUM(CASE WHEN p.Status = 'APPROVED' THEN p.AdvanceAmount END), 0),
                   ISNULL(SUM(CASE WHEN p.Status = 'APPROVED' THEN p.AdvanceRecovery END), 0),
                   ISNULL(SUM(p.AdvanceRecovery), 0),
                   ISNULL(SUM(CASE WHEN p.Status = 'APPROVED' THEN p.RetentionHeld END), 0),
                   ISNULL(SUM(CASE WHEN p.Status = 'APPROVED' THEN p.RetentionReleased END), 0),
                   ISNULL(SUM(CASE WHEN p.Status = 'APPROVED' THEN p.NetAmount END), 0),
                   ISNULL((SELECT SUM(i.AmountBeforeTax) FROM pur.SupplierInvoice i JOIN pur.PaymentCertificate q ON q.Id = i.PaymentCertificateId
                           WHERE q.ContractId = @contractId AND i.Status <> 'REJECTED' AND i.IsDeleted = 0), 0)
            FROM pur.PaymentCertificate p WHERE p.ContractId = @contractId AND p.Status <> 'CANCELLED' AND p.IsDeleted = 0;
            """, new { contractId });
        return new ContractPosition(original, current, x.Variations, x.Accepted, x.Gross, x.Advance, x.Recovered, Math.Max(0, x.Advance - x.RecoveredLive), x.Held,
            x.Released, x.Net, x.Invoiced, current - x.Accepted);
    }

    private Task<decimal> OutstandingAdvanceAsync(long contractId, long? excludeCertificateId = null) =>
        ScalarAsync<decimal>("""
            SELECT ISNULL(SUM(CASE WHEN Status = 'APPROVED' THEN AdvanceAmount ELSE 0 END), 0) - ISNULL(SUM(CASE WHEN @exclude IS NULL OR Id <> @exclude THEN AdvanceRecovery ELSE 0 END), 0)
            FROM pur.PaymentCertificate WHERE ContractId = @contractId AND Status <> 'CANCELLED' AND IsDeleted = 0;
            """, new { contractId, exclude = excludeCertificateId });

    /// <summary>Quantities of the contract lines in acceptances still in draft (they are counted against the contract quantity too).</summary>
    private async Task<Dictionary<long, decimal>> PendingAcceptedAsync(long contractId, long? excludeAcceptanceId) =>
        (await QueryAsync<(long ContractLineId, decimal Quantity)>("""
            SELECT l.ContractLineId, SUM(l.Quantity) FROM pur.WorkAcceptanceLine l JOIN pur.WorkAcceptance a ON a.Id = l.AcceptanceId
            WHERE a.ContractId = @contractId AND a.Status = 'DRAFT' AND a.IsDeleted = 0 AND (@excludeAcceptanceId IS NULL OR a.Id <> @excludeAcceptanceId)
            GROUP BY l.ContractLineId;
            """, new { contractId, excludeAcceptanceId })).ToDictionary(x => x.ContractLineId, x => x.Quantity);

    private async Task SetContractStatusAsync(Head c, long rv, string to, string reason, string action, CancellationToken ct) =>
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE pur.ContractorContract SET Status = @to, StatusReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @Id AND Status = @Status AND CAST(RowVersion AS bigint) = @rv;
                    """, new { to, reason, me.UserId, c.Id, c.Status, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync(action, Entity, c.Id, before: new { c.Status }, after: new { Status = to, reason }, legalEntityId: c.LegalEntityId, ct: ct);
        }, ct: ct);

    private async Task EnsureDocumentAsync(long docId, long legalEntityId, string field, CancellationToken ct)
    {
        var doc = await documents.GetAsync(docId, ct);
        if (doc is null || doc.LegalEntityId != legalEntityId) throw ValidationException.For(field, "Tài liệu phải thuộc pháp nhân của hợp đồng.");
    }

    private sealed record Line(string? ItemCode, string Description, string Unit, decimal Quantity, decimal UnitPrice, string? CostCode)
    {
        public decimal Amount => Math.Round(Quantity * UnitPrice, 0, MidpointRounding.AwayFromZero);
    }

    private async Task<(long SupplierId, string Type, string Price, string Title, decimal Value, decimal Advance, decimal RecoveryPct, decimal RetentionPct,
        string? Note, List<Line> Lines)> ValidateAsync(ContractorContractInput r, long legalEntityId, CancellationToken ct)
    {
        var supplierId = Input.Required(r.SupplierId, "supplierId");
        var supplier = await FirstAsync<(long LegalEntityId, string Status)>("SELECT LegalEntityId, Status FROM pur.Supplier WHERE Id = @supplierId AND IsDeleted = 0;",
            new { supplierId });
        if (supplier == default || supplier.LegalEntityId != legalEntityId) throw ValidationException.For("supplierId", "Nhà thầu không thuộc pháp nhân của dự án.");
        if (supplier.Status != "ACTIVE") throw new BusinessRuleException("PUR_SUPPLIER_BLOCKED", "Nhà thầu đang bị chặn.");
        var type = Input.OneOf(r.ContractType, "contractType", ContractTypes);
        var price = Input.OneOf(r.PriceType, "priceType", PriceTypes);
        var title = Input.Text(r.Title, "title", 255);
        if (r.StartDate is { } s && r.EndDate is { } e && e < s) throw ValidationException.For("endDate", "Ngày kết thúc không trước ngày bắt đầu.");
        if (r.PaymentTermDays is < 0 or > 365) throw ValidationException.For("paymentTermDays", "0–365 ngày.");
        if (r.DocumentId is { } d) await EnsureDocumentAsync(d, legalEntityId, "documentId", ct);
        var input = r.Lines ?? [];
        if (input.Count == 0 || input.Count > MaxLines) throw ValidationException.For("lines", $"Cần 1–{MaxLines} dòng khối lượng.");
        var lines = input.Select((l, i) =>
        {
            var qty = Input.Required(l.Quantity, $"lines[{i}].quantity");
            var unitPrice = Math.Round(Input.Required(l.UnitPrice, $"lines[{i}].unitPrice"), 0);
            if (qty <= 0) throw ValidationException.For($"lines[{i}].quantity", "Khối lượng phải > 0.");
            if (unitPrice < 0) throw ValidationException.For($"lines[{i}].unitPrice", "Đơn giá không âm.");
            return new Line(Input.Optional(l.ItemCode, $"lines[{i}].itemCode", 50), Input.Text(l.Description, $"lines[{i}].description", 500),
                Input.Text(l.Unit, $"lines[{i}].unit", 50), Math.Round(qty, 6), unitPrice,
                string.IsNullOrWhiteSpace(l.CostCode) ? null : Input.Code(l.CostCode, $"lines[{i}].costCode"));
        }).ToList();
        var value = lines.Sum(l => l.Amount);
        var advance = Money(r.AdvanceAmount ?? 0, "advanceAmount");
        if (advance > value) throw ValidationException.For("advanceAmount", "Tạm ứng không vượt giá trị hợp đồng.");
        var recoveryPct = Pct(r.AdvanceRecoveryPct, "advanceRecoveryPct");
        var retentionPct = Pct(r.RetentionPct, "retentionPct");
        if (advance > 0 && recoveryPct == 0) throw ValidationException.For("advanceRecoveryPct", "Có tạm ứng thì nhập tỷ lệ thu hồi tạm ứng theo hợp đồng.");
        return (supplierId, type, price, title, value, advance, recoveryPct, retentionPct, Input.Optional(r.Note, "note", 2000), lines);
    }

    private async Task InsertLinesAsync(long contractId, IReadOnlyList<Line> lines, long? variationId, short startSeq)
    {
        var seq = startSeq;
        foreach (var l in lines)
            await ExecAsync("""
                INSERT INTO pur.ContractorContractLine (TenantId, ContractId, Seq, ItemCode, Description, Unit, Quantity, UnitPrice, CostCode, VariationId, CreatedBy)
                VALUES (@TenantId, @contractId, @seq, @ItemCode, @Description, @Unit, @Quantity, @UnitPrice, @CostCode, @variationId, @UserId);
                """, new { me.TenantId, contractId, seq = ++seq, l.ItemCode, l.Description, l.Unit, l.Quantity, l.UnitPrice, l.CostCode, variationId, me.UserId });
    }

    private static decimal Money(decimal? value, string field)
    {
        var v = Input.Required(value, field);
        if (v < 0 || v != decimal.Truncate(v)) throw ValidationException.For(field, "Số tiền theo đồng, không âm, không lẻ.");
        return v;
    }

    private static decimal Pct(decimal? value, string field)
    {
        var v = value ?? 0;
        if (v < 0 || v > 100) throw ValidationException.For(field, "Tỷ lệ 0–100%.");
        return Math.Round(v, 4);
    }
}
