using LandBase.Modules.Asset.Contracts;
using LandBase.Modules.Procurement.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Asset;

public sealed record AssetInput(long? LegalEntityId, string? AssetCode, string? AssetName, string? Category, string? SerialNo, DateOnly? AcquisitionDate,
    decimal? AcquisitionCost, long? PurchaseOrderId, long? ProjectId, string? Location, long? CustodianUserId, string? Note, string? RowVersion = null);
public sealed record TransferInput(string? RowVersion, DateOnly? MovedOn, string? Location, long? CustodianUserId, long? ProjectId, string? Note);
public sealed record DisposalInput(string? RowVersion, string? Reason, decimal? DisposalValue);

public sealed record MovementDto(long Id, string MovementType, DateOnly MovedOn, string? FromLocation, string? ToLocation, long? FromCustodianUserId,
    long? ToCustodianUserId, long? FromProjectId, long? ToProjectId, string? Note, long? CreatedBy, DateTime CreatedAt);
public sealed record AssetDto(long Id, long LegalEntityId, string AssetCode, string AssetName, string Category, string? SerialNo, DateOnly AcquisitionDate,
    decimal AcquisitionCost, long? PurchaseOrderId, long? ProjectId, string? Location, long? CustodianUserId, string? Note, string Status,
    string? DisposalReason, decimal? DisposalValue, long? DisposalRequestedBy, long? DisposedBy, DateTime? DisposedAt, long? CreatedBy, DateTime CreatedAt,
    string RowVersion, IReadOnlyList<MovementDto> Movements);

/// <summary>
/// Asset register of M16 slice 1 (ADR-033). Cost and acquisition date are fixed at registration (BQ-145); no depreciation (BQ-144). Location,
/// custodian and project change only through a transfer, which is logged. Disposal is requested (reason, expected proceeds) and approved in
/// workflow ASSET_DISPOSAL by someone other than the requester; until then the asset cannot move.
/// </summary>
public sealed class AssetService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectDirectory projects, IUserDirectory users,
    IProcurementCommitments orders, IWorkflowEngine workflow, IAuditLog audit, IClock clock) : RepositoryBase(db)
{
    public const string Entity = "ast.Asset";

    public async Task<AssetDto> RegisterAsync(AssetInput r, CancellationToken ct = default)
    {
        permissions.Ensure(AssetPermissions.AssetManage);
        var le = r.LegalEntityId is { } x
            ? me.LegalEntityIds.Contains(x) ? x : throw new AccessDeniedException("LEGAL_ENTITY_FORBIDDEN", "Pháp nhân không thuộc ngữ cảnh làm việc.")
            : me.LegalEntityIds.Count == 1 ? me.LegalEntityIds[0] : throw ValidationException.For("legalEntityId", "Chọn pháp nhân.");
        var code = Input.Code(r.AssetCode, "assetCode");
        var (name, category, serial, note) = (Input.Text(r.AssetName, "assetName", 200), Input.Code(r.Category, "category"),
            Input.Optional(r.SerialNo, "serialNo", 100), Input.Optional(r.Note, "note", 1000));
        var acquired = Input.Required(r.AcquisitionDate, "acquisitionDate");
        if (acquired > clock.BusinessToday) throw ValidationException.For("acquisitionDate", "Ngày ghi tăng không ở tương lai.");
        var cost = Math.Round(Input.Required(r.AcquisitionCost, "acquisitionCost"), 0);
        if (cost < 0) throw ValidationException.For("acquisitionCost", "Nguyên giá không âm.");
        var location = Input.Optional(r.Location, "location", 255);
        await CheckTargetsAsync(le, r.ProjectId, r.CustodianUserId, ct);
        if (r.PurchaseOrderId is { } po && !await orders.IsReceivedOrderAsync(po, le, ct))
            throw new BusinessRuleException("AST_PO_INVALID", "Đơn mua phải thuộc pháp nhân và đã nhận hàng.");
        var id = await Db.InTransactionAsync(async () =>
        {
            long newId;
            try
            {
                newId = await ScalarAsync<long>("""
                    INSERT INTO ast.Asset (TenantId, LegalEntityId, AssetCode, AssetName, Category, SerialNo, AcquisitionDate, AcquisitionCost, PurchaseOrderId,
                        ProjectId, Location, CustodianUserId, Note, Status, CreatedBy)
                    VALUES (@TenantId, @le, @code, @name, @category, @serial, @acquired, @cost, @PurchaseOrderId, @ProjectId, @location, @CustodianUserId, @note,
                        'ACTIVE', @UserId);
                    SELECT CAST(SCOPE_IDENTITY() AS bigint);
                    """, new { me.TenantId, le, code, name, category, serial, acquired, cost, r.PurchaseOrderId, r.ProjectId, location, r.CustodianUserId, note, me.UserId });
            }
            catch (SqlException e) when (e.Number is 2601 or 2627)
            {
                throw new ConflictException($"Mã tài sản {code} đã tồn tại.", "AST_CODE_EXISTS");
            }
            await MoveAsync(newId, "REGISTER", acquired, null, location, null, r.CustodianUserId, null, r.ProjectId, note);
            await audit.WriteAsync("CREATE", Entity, newId, after: new { code, name, category, cost, acquired }, legalEntityId: le, ct: ct);
            return newId;
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Descriptive data only (name, category, serial, note); cost / date / location / custodian are not edited here.</summary>
    public async Task<AssetDto> UpdateAsync(long id, AssetInput r, CancellationToken ct = default)
    {
        permissions.Ensure(AssetPermissions.AssetManage);
        var rv = RowVersion(r.RowVersion);
        var a = await GetAsync(id, ct);
        if (a.Status != "ACTIVE") throw new BusinessRuleException("AST_LOCKED", "Chỉ sửa tài sản đang sử dụng.");
        var (name, category, serial, note) = (Input.Text(r.AssetName, "assetName", 200), Input.Code(r.Category, "category"),
            Input.Optional(r.SerialNo, "serialNo", 100), Input.Optional(r.Note, "note", 1000));
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE ast.Asset SET AssetName = @name, Category = @category, SerialNo = @serial, Note = @note, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'ACTIVE' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { name, category, serial, note, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("UPDATE", Entity, id, before: new { a.AssetName, a.Category, a.SerialNo }, after: new { name, category, serial },
                legalEntityId: a.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Moves the asset (location, custodian, project) – logged as a TRANSFER; only an asset in use.</summary>
    public async Task<AssetDto> TransferAsync(long id, TransferInput r, CancellationToken ct = default)
    {
        permissions.Ensure(AssetPermissions.AssetManage);
        var rv = RowVersion(r.RowVersion);
        var a = await GetAsync(id, ct);
        if (a.Status != "ACTIVE") throw new BusinessRuleException("AST_LOCKED", "Tài sản đang chờ thanh lý hoặc đã thanh lý.");
        var location = Input.Optional(r.Location, "location", 255);
        var note = Input.Optional(r.Note, "note", 1000);
        var on = r.MovedOn ?? clock.BusinessToday;
        if (on > clock.BusinessToday || on < a.AcquisitionDate) throw ValidationException.For("movedOn", "Ngày điều chuyển từ ngày ghi tăng đến hôm nay.");
        if (location == a.Location && r.CustodianUserId == a.CustodianUserId && r.ProjectId == a.ProjectId)
            throw new BusinessRuleException("AST_NO_CHANGE", "Không có thay đổi vị trí, người giữ hoặc dự án.");
        await CheckTargetsAsync(a.LegalEntityId, r.ProjectId, r.CustodianUserId, ct);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE ast.Asset SET Location = @location, CustodianUserId = @CustodianUserId, ProjectId = @ProjectId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'ACTIVE' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { location, r.CustodianUserId, r.ProjectId, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await MoveAsync(id, "TRANSFER", on, a.Location, location, a.CustodianUserId, r.CustodianUserId, a.ProjectId, r.ProjectId, note);
            await audit.WriteAsync("TRANSFER", Entity, id, before: new { a.Location, a.CustodianUserId, a.ProjectId },
                after: new { location, r.CustodianUserId, r.ProjectId, on }, legalEntityId: a.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>ACTIVE → PENDING_DISPOSAL (workflow ASSET_DISPOSAL, amount = acquisition cost; the requester never approves).</summary>
    public async Task<AssetDto> RequestDisposalAsync(long id, DisposalInput r, CancellationToken ct = default)
    {
        permissions.Ensure(AssetPermissions.AssetManage);
        var rv = RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var value = r.DisposalValue is { } v ? Math.Round(v, 0) : (decimal?)null;
        if (value < 0) throw ValidationException.For("disposalValue", "Giá trị thu hồi không âm.");
        var a = await GetAsync(id, ct);
        if (a.Status != "ACTIVE") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ đề nghị thanh lý tài sản đang sử dụng.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE ast.Asset SET Status = 'PENDING_DISPOSAL', DisposalReason = @reason, DisposalValue = @value, DisposalRequestedBy = @UserId,
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'ACTIVE' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { reason, value, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await MoveAsync(id, "DISPOSAL_REQUEST", clock.BusinessToday, a.Location, a.Location, a.CustodianUserId, a.CustodianUserId, a.ProjectId, a.ProjectId, reason);
            await workflow.SubmitAsync(new WorkflowSubmission(DisposalWorkflowHandler.Type, id, $"Thanh lý tài sản {a.AssetCode} – {a.AssetName}", a.AssetCode,
                a.AcquisitionCost, a.LegalEntityId, DisposalWorkflowHandler.Standard, [me.UserId]), ct);
            await audit.WriteAsync("DISPOSAL_REQUEST", Entity, id, before: new { a.Status }, after: new { Status = "PENDING_DISPOSAL", reason, value },
                legalEntityId: a.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>The request is withdrawn: PENDING_DISPOSAL → ACTIVE.</summary>
    public async Task<AssetDto> WithdrawDisposalAsync(long id, DisposalInput r, CancellationToken ct = default)
    {
        permissions.Ensure(AssetPermissions.AssetManage);
        var rv = RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var a = await GetAsync(id, ct);
        if (a.Status != "PENDING_DISPOSAL") throw new BusinessRuleException("INVALID_TRANSITION", "Tài sản không chờ thanh lý.");
        await Db.InTransactionAsync(async () =>
        {
            await workflow.WithdrawAsync(DisposalWorkflowHandler.Type, id, reason, ct);
            if (await ExecAsync("""
                    UPDATE ast.Asset SET Status = 'ACTIVE', DisposalReason = NULL, DisposalValue = NULL, DisposalRequestedBy = NULL,
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'PENDING_DISPOSAL' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await MoveAsync(id, "DISPOSAL_REJECT", clock.BusinessToday, a.Location, a.Location, a.CustodianUserId, a.CustodianUserId, a.ProjectId, a.ProjectId,
                "Rút đề nghị: " + reason);
            await audit.WriteAsync("DISPOSAL_WITHDRAW", Entity, id, before: new { a.Status }, after: new { Status = "ACTIVE", reason }, legalEntityId: a.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<AssetDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(AssetPermissions.AssetView);
        var a = await FirstAsync<Row>(Select + " WHERE a.Id = @id AND a.IsDeleted = 0;", new { id }) ?? throw new NotFoundException("Tài sản", id);
        var moves = (await QueryAsync<MovementDto>("""
            SELECT Id, MovementType, MovedOn, FromLocation, ToLocation, FromCustodianUserId, ToCustodianUserId, FromProjectId, ToProjectId, Note, CreatedBy, CreatedAt
            FROM ast.AssetMovement WHERE AssetId = @id ORDER BY Id;
            """, new { id })).ToList();
        return a.ToDto(moves);
    }

    public async Task<PagedResult<AssetDto>> ListAsync(string? status, string? category, long? projectId, long? custodianUserId, string? q, int page, int pageSize,
        CancellationToken ct = default)
    {
        permissions.Ensure(AssetPermissions.AssetView);
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);
        var p = new { status = Norm(status), category = Norm(category), projectId, custodianUserId, search = Like(q), skip = (page - 1) * pageSize, size = pageSize };
        const string where = """
             WHERE a.IsDeleted = 0 AND (@status IS NULL OR a.Status = @status) AND (@category IS NULL OR a.Category = @category)
               AND (@projectId IS NULL OR a.ProjectId = @projectId) AND (@custodianUserId IS NULL OR a.CustodianUserId = @custodianUserId)
               AND (@search IS NULL OR a.AssetCode LIKE @search OR a.AssetName LIKE @search OR a.SerialNo LIKE @search)
            """;
        var total = await ScalarAsync<long>("SELECT COUNT(*) FROM ast.Asset a" + where, p);
        var rows = (await QueryAsync<Row>(Select + where + " ORDER BY a.AssetCode OFFSET @skip ROWS FETCH NEXT @size ROWS ONLY;", p)).Select(x => x.ToDto([])).ToList();
        return new PagedResult<AssetDto>(rows, page, pageSize, total);
    }

    private static string? Norm(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim().ToUpperInvariant();

    private async Task CheckTargetsAsync(long legalEntityId, long? projectId, long? custodianUserId, CancellationToken ct)
    {
        if (projectId is { } pid && (await projects.GetProjectAsync(pid, ct))?.LegalEntityId != legalEntityId)
            throw new BusinessRuleException("AST_PROJECT_INVALID", "Dự án không thuộc pháp nhân của tài sản.");
        if (custodianUserId is { } uid && await users.GetUserTypeAsync(uid, ct) is null)
            throw new BusinessRuleException("AST_CUSTODIAN_INVALID", "Người giữ không tồn tại.");
    }

    private Task MoveAsync(long assetId, string type, DateOnly on, string? fromLoc, string? toLoc, long? fromUser, long? toUser, long? fromPrj, long? toPrj, string? note) =>
        ExecAsync("""
            INSERT INTO ast.AssetMovement (TenantId, AssetId, MovementType, MovedOn, FromLocation, ToLocation, FromCustodianUserId, ToCustodianUserId,
                FromProjectId, ToProjectId, Note, CreatedBy)
            VALUES (@TenantId, @assetId, @type, @on, @fromLoc, @toLoc, @fromUser, @toUser, @fromPrj, @toPrj, @note, @UserId);
            """, new { me.TenantId, assetId, type, on, fromLoc, toLoc, fromUser, toUser, fromPrj, toPrj, note, me.UserId });

    private const string Select = """
        SELECT a.Id, a.LegalEntityId, a.AssetCode, a.AssetName, a.Category, a.SerialNo, a.AcquisitionDate, a.AcquisitionCost, a.PurchaseOrderId, a.ProjectId,
               a.Location, a.CustodianUserId, a.Note, a.Status, a.DisposalReason, a.DisposalValue, a.DisposalRequestedBy, a.DisposedBy, a.DisposedAt,
               a.CreatedBy, a.CreatedAt, CONVERT(varchar(20), CAST(a.RowVersion AS bigint)) AS RowVersion
        FROM ast.Asset a
        """;

    private sealed record Row(long Id, long LegalEntityId, string AssetCode, string AssetName, string Category, string? SerialNo, DateOnly AcquisitionDate,
        decimal AcquisitionCost, long? PurchaseOrderId, long? ProjectId, string? Location, long? CustodianUserId, string? Note, string Status,
        string? DisposalReason, decimal? DisposalValue, long? DisposalRequestedBy, long? DisposedBy, DateTime? DisposedAt, long? CreatedBy, DateTime CreatedAt,
        string RowVersion)
    {
        public AssetDto ToDto(IReadOnlyList<MovementDto> m) => new(Id, LegalEntityId, AssetCode, AssetName, Category, SerialNo, AcquisitionDate, AcquisitionCost,
            PurchaseOrderId, ProjectId, Location, CustodianUserId, Note, Status, DisposalReason, DisposalValue, DisposalRequestedBy, DisposedBy, DisposedAt,
            CreatedBy, CreatedAt, RowVersion, m);
    }

    internal static long RowVersion(string? value) =>
        long.TryParse(value, out var v) ? v : string.IsNullOrWhiteSpace(value) ? throw new RowVersionRequiredException()
            : throw ValidationException.For("rowVersion", "rowVersion không hợp lệ.");
}

/// <summary>Disposal approval (workflow ASSET_DISPOSAL): approved → DISPOSED (never by the requester); rejected / returned / withdrawn → ACTIVE.</summary>
public sealed class DisposalWorkflowHandler(IDbSession db, IAuditLog audit, IClock clock) : RepositoryBase(db), IWorkflowDocumentHandler
{
    public const string Type = "ASSET_DISPOSAL";
    public const string Standard = "STANDARD";

    public static WorkflowDocumentType Registration => new(Type, "Duyệt thanh lý tài sản", AssetModule.Code, AssetPermissions.DisposalApprove, [Standard]);

    public string DocumentType => Type;

    public async Task OnApprovedAsync(WorkflowOutcome o, CancellationToken ct)
    {
        var a = await LoadAsync(o.DocumentId);
        if (o.ActorUserId == a.DisposalRequestedBy) throw new BusinessRuleException("WF_SELF_APPROVAL", "Người đề nghị không tự duyệt thanh lý.");
        await ExecAsync("""
            UPDATE ast.Asset SET Status = 'DISPOSED', DisposedBy = @ActorUserId, DisposedAt = @now, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId
            WHERE Id = @Id AND Status = 'PENDING_DISPOSAL';
            """, new { o.ActorUserId, now = clock.UtcNow, a.Id });
        await LogAsync(o, a, "DISPOSE", "DISPOSED", ct);
    }

    public async Task OnRejectedAsync(WorkflowOutcome o, CancellationToken ct) => await BackAsync(o, ct);
    public async Task OnReturnedAsync(WorkflowOutcome o, CancellationToken ct) => await BackAsync(o, ct);
    public async Task OnCancelledAsync(WorkflowOutcome o, CancellationToken ct) => await BackAsync(o, ct);

    private async Task BackAsync(WorkflowOutcome o, CancellationToken ct)
    {
        var a = await LoadAsync(o.DocumentId);
        await ExecAsync("""
            UPDATE ast.Asset SET Status = 'ACTIVE', DisposalReason = NULL, DisposalValue = NULL, DisposalRequestedBy = NULL, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId
            WHERE Id = @Id AND Status = 'PENDING_DISPOSAL';
            """, new { o.ActorUserId, a.Id });
        await LogAsync(o, a, "DISPOSAL_REJECT", "ACTIVE", ct);
    }

    private sealed record Loaded(long Id, long TenantId, long LegalEntityId, long? DisposalRequestedBy, string? Location, long? CustodianUserId, long? ProjectId);

    private async Task<Loaded> LoadAsync(long id)
    {
        var a = await FirstAsync<Loaded>("""
            SELECT Id, TenantId, LegalEntityId, DisposalRequestedBy, Location, CustodianUserId, ProjectId FROM ast.Asset WITH (UPDLOCK, ROWLOCK)
            WHERE Id = @id AND IsDeleted = 0 AND Status = 'PENDING_DISPOSAL';
            """, new { id });
        return a ?? throw new BusinessRuleException("INVALID_TRANSITION", "Tài sản không chờ thanh lý.");
    }

    private async Task LogAsync(WorkflowOutcome o, Loaded a, string type, string to, CancellationToken ct)
    {
        await ExecAsync("""
            INSERT INTO ast.AssetMovement (TenantId, AssetId, MovementType, MovedOn, FromLocation, ToLocation, FromCustodianUserId, ToCustodianUserId,
                FromProjectId, ToProjectId, Note, CreatedBy)
            VALUES (@TenantId, @Id, @type, @on, @Location, @Location, @CustodianUserId, @CustodianUserId, @ProjectId, @ProjectId, @Comment, @ActorUserId);
            """, new { a.TenantId, a.Id, type, on = clock.BusinessToday, a.Location, a.CustodianUserId, a.ProjectId, o.Comment, o.ActorUserId });
        await audit.WriteAsync(type, AssetService.Entity, a.Id, before: new { Status = "PENDING_DISPOSAL" }, after: new { Status = to, o.Comment, WorkflowInstanceId = o.InstanceId },
            legalEntityId: a.LegalEntityId, ct: ct);
    }
}
