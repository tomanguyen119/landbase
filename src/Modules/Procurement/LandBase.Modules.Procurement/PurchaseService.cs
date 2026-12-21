using LandBase.Modules.Procurement.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Procurement;

/// <param name="CostCode">Optional budget cost code of the project (ADR-040); not validated against the budget, shown as unbudgeted in the comparison.</param>
public sealed record ItemRequest(string? Description, string? Unit, decimal? Quantity, decimal? UnitPrice, string? CostCode = null);
public sealed record PurchaseRequestInput(long? ProjectId, string? Title, string? Purpose, DateOnly? NeededBy, IReadOnlyList<ItemRequest>? Lines, string? RowVersion = null);
public sealed record PurchaseActionRequest(string? RowVersion, string? Reason = null);
/// <param name="PaymentTermDays">Days after delivery the supplier is paid (BQ-159 proposal, ADR-059); null = not agreed / pay on delivery.</param>
public sealed record OrderInput(long? RequestId, long? SupplierId, DateOnly? OrderDate, DateOnly? ExpectedDate, decimal? VatAmount, string? Terms,
    IReadOnlyList<ItemRequest>? Lines, string? RowVersion = null, short? PaymentTermDays = null);
public sealed record ReceiptLineInput(long? OrderLineId, decimal? Quantity);
public sealed record ReceiptInput(DateOnly? ReceivedDate, string? Note, long? DocumentId, IReadOnlyList<ReceiptLineInput>? Lines);

public sealed record ItemDto(long Id, short Seq, string Description, string Unit, decimal Quantity, decimal UnitPrice, decimal Amount, decimal ReceivedQuantity,
    string? CostCode);
public sealed record PurchaseRequestDto(long Id, long LegalEntityId, string RequestNo, long ProjectId, string Title, string? Purpose, DateOnly? NeededBy,
    decimal EstimatedAmount, decimal OrderedAmount, string Status, long? CreatedBy, DateTime CreatedAt, long? SubmittedBy, DateTime? SubmittedAt, long? ApprovedBy,
    DateTime? ApprovedAt, string? StatusReason, string RowVersion, IReadOnlyList<ItemDto> Lines);
public sealed record ReceiptDto(long Id, string ReceiptNo, DateOnly ReceivedDate, string? Note, long? DocumentId, long? CreatedBy, DateTime CreatedAt,
    IReadOnlyList<ReceiptLineDto> Lines);
public sealed record ReceiptLineDto(long OrderLineId, decimal Quantity);
public sealed record OrderDto(long Id, long LegalEntityId, string OrderNo, long SupplierId, string SupplierName, long ProjectId, long RequestId, string RequestNo,
    DateOnly OrderDate, DateOnly? ExpectedDate, decimal SubTotal, decimal VatAmount, decimal TotalAmount, string? Terms, string Status, long? CreatedBy,
    DateTime CreatedAt, long? IssuedBy, DateTime? IssuedAt, string? StatusReason, string RowVersion, IReadOnlyList<ItemDto> Lines, IReadOnlyList<ReceiptDto> Receipts,
    short? PaymentTermDays = null);
public sealed record OrderListItem(long Id, string OrderNo, string SupplierName, long ProjectId, string RequestNo, DateOnly OrderDate, decimal TotalAmount,
    string Status);

/// <summary>
/// Purchase requests, orders and receipts of M15 (ADR-031). A request of a project is approved in workflow PURCHASE_REQUEST (never by its author).
/// An order is made from an approved request of the same project; the sum of live orders stays within the request's estimate (a bigger need is a
/// new request, BQ-138); it is issued to an active supplier by a second person (step-up). VAT is typed from the quotation (BQ-139). Receipts add
/// received quantities, never past the ordered quantity; the order becomes RECEIVED when every line is received. Payment is a later slice.
/// </summary>
public sealed class PurchaseService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access, IProjectDirectory projects,
    IWorkflowEngine workflow, IAuditLog audit, IClock clock) : RepositoryBase(db)
{
    public const string RequestEntity = "pur.PurchaseRequest";
    public const string OrderEntity = "pur.PurchaseOrder";
    public const int MaxLines = 200;

    // ---------------------------------------------------------------- requests

    public async Task<PurchaseRequestDto> CreateRequestAsync(PurchaseRequestInput r, CancellationToken ct = default)
    {
        permissions.Ensure(ProcurementPermissions.RequestCreate);
        var projectId = Input.Required(r.ProjectId, "projectId");
        var project = await projects.GetProjectAsync(projectId, ct);
        if (project is null || !(await access.ForPermissionAsync(ProcurementPermissions.RequestCreate, ct)).Allows(projectId)) throw new NotFoundException("Dự án", projectId);
        var (title, purpose, lines) = (Input.Text(r.Title, "title", 255), Input.Optional(r.Purpose, "purpose", 2000), Items(r.Lines));
        var id = await Db.InTransactionAsync(async () =>
        {
            var no = $"DNM{clock.BusinessToday:yyMM}-{await ScalarAsync<long>("SELECT NEXT VALUE FOR pur.DocNo;"):D5}";
            var newId = await ScalarAsync<long>("""
                INSERT INTO pur.PurchaseRequest (TenantId, LegalEntityId, RequestNo, ProjectId, Title, Purpose, NeededBy, EstimatedAmount, Status, CreatedBy)
                VALUES (@TenantId, @LegalEntityId, @no, @projectId, @title, @purpose, @NeededBy, @amount, 'DRAFT', @UserId);
                SELECT CAST(SCOPE_IDENTITY() AS bigint);
                """, new { me.TenantId, project.LegalEntityId, no, projectId, title, purpose, r.NeededBy, amount = lines.Sum(l => l.Amount), me.UserId });
            await InsertItemsAsync("pur.PurchaseRequestLine", "RequestId", "EstimatedUnitPrice", newId, lines);
            await audit.WriteAsync("CREATE", RequestEntity, newId, after: new { no, projectId, title, amount = lines.Sum(l => l.Amount) }, legalEntityId: project.LegalEntityId, ct: ct);
            return newId;
        }, ct: ct);
        return await GetRequestAsync(id, ct);
    }

    public async Task<PurchaseRequestDto> UpdateRequestAsync(long id, PurchaseRequestInput r, CancellationToken ct = default)
    {
        permissions.Ensure(ProcurementPermissions.RequestCreate);
        var rv = SupplierService.RowVersion(r.RowVersion);
        var p = await LoadRequestAsync(id, ProcurementPermissions.RequestCreate, ct);
        if (p.Status != "DRAFT") throw new BusinessRuleException("PUR_REQUEST_LOCKED", "Chỉ sửa đề nghị nháp.");
        var (title, purpose, lines) = (Input.Text(r.Title, "title", 255), Input.Optional(r.Purpose, "purpose", 2000), Items(r.Lines));
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE pur.PurchaseRequest SET Title = @title, Purpose = @purpose, NeededBy = @NeededBy, EstimatedAmount = @amount, UpdatedAt = SYSUTCDATETIME(),
                        UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { title, purpose, r.NeededBy, amount = lines.Sum(l => l.Amount), me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await ExecAsync("DELETE FROM pur.PurchaseRequestLine WHERE RequestId = @id;", new { id });
            await InsertItemsAsync("pur.PurchaseRequestLine", "RequestId", "EstimatedUnitPrice", id, lines);
            await audit.WriteAsync("UPDATE", RequestEntity, id, before: new { p.Title, p.EstimatedAmount }, after: new { title, amount = lines.Sum(l => l.Amount) },
                legalEntityId: p.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetRequestAsync(id, ct);
    }

    /// <summary>DRAFT → PENDING_APPROVAL (workflow PURCHASE_REQUEST, amount = estimate; the author never approves).</summary>
    public async Task<PurchaseRequestDto> SubmitRequestAsync(long id, PurchaseActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ProcurementPermissions.RequestCreate);
        var rv = SupplierService.RowVersion(r.RowVersion);
        var p = await LoadRequestAsync(id, ProcurementPermissions.RequestCreate, ct);
        if (p.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ trình đề nghị nháp.");
        if (p.Lines.Count == 0 || p.EstimatedAmount <= 0) throw new BusinessRuleException("PUR_REQUEST_EMPTY", "Đề nghị cần ít nhất một dòng có giá trị dự toán.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE pur.PurchaseRequest SET Status = 'PENDING_APPROVAL', SubmittedBy = @UserId, SubmittedAt = SYSUTCDATETIME(), StatusReason = NULL,
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await workflow.SubmitAsync(new WorkflowSubmission(RequestWorkflowHandler.Type, id, $"Đề nghị mua {p.RequestNo} – {p.Title}", p.RequestNo,
                p.EstimatedAmount, p.LegalEntityId, RequestWorkflowHandler.Standard, new[] { p.CreatedBy ?? me.UserId, me.UserId }.Distinct().ToList()), ct);
            await audit.WriteAsync("SUBMIT", RequestEntity, id, before: new { p.Status }, after: new { Status = "PENDING_APPROVAL" }, legalEntityId: p.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetRequestAsync(id, ct);
    }

    /// <summary>DRAFT / PENDING (approval withdrawn) / APPROVED without live orders → CANCELLED; APPROVED → CLOSED (nothing more will be ordered).</summary>
    public async Task<PurchaseRequestDto> CancelRequestAsync(long id, PurchaseActionRequest r, CancellationToken ct = default) =>
        await EndRequestAsync(id, r, "CANCELLED", ct);
    public async Task<PurchaseRequestDto> CloseRequestAsync(long id, PurchaseActionRequest r, CancellationToken ct = default) =>
        await EndRequestAsync(id, r, "CLOSED", ct);

    private async Task<PurchaseRequestDto> EndRequestAsync(long id, PurchaseActionRequest r, string to, CancellationToken ct)
    {
        permissions.Ensure(ProcurementPermissions.RequestCreate);
        var rv = SupplierService.RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var p = await LoadRequestAsync(id, ProcurementPermissions.RequestCreate, ct);
        var allowed = to == "CLOSED" ? p.Status == "APPROVED" : p.Status is "DRAFT" or "PENDING_APPROVAL" or "APPROVED";
        if (!allowed) throw new BusinessRuleException("INVALID_TRANSITION", $"Không thể chuyển đề nghị từ {p.Status} sang {to}.");
        await Db.InTransactionAsync(async () =>
        {
            var open = await ScalarAsync<int>("SELECT COUNT(*) FROM pur.PurchaseOrder WHERE RequestId = @id AND Status IN ('DRAFT','ISSUED','PARTIALLY_RECEIVED') AND IsDeleted = 0;",
                new { id });
            if (to == "CANCELLED" && await ScalarAsync<int>("SELECT COUNT(*) FROM pur.PurchaseOrder WHERE RequestId = @id AND Status <> 'CANCELLED' AND IsDeleted = 0;", new { id }) > 0)
                throw new BusinessRuleException("PUR_REQUEST_HAS_ORDERS", "Đề nghị đã có đơn mua – đóng đề nghị thay vì hủy.");
            if (to == "CLOSED" && open > 0) throw new BusinessRuleException("PUR_REQUEST_HAS_ORDERS", "Còn đơn mua đang mở của đề nghị này.");
            if (p.Status == "PENDING_APPROVAL") await workflow.WithdrawAsync(RequestWorkflowHandler.Type, id, reason, ct);
            if (await ExecAsync("""
                    UPDATE pur.PurchaseRequest SET Status = @to, StatusReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = @Status AND CAST(RowVersion AS bigint) = @rv;
                    """, new { to, reason, me.UserId, id, p.Status, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync(to == "CLOSED" ? "CLOSE" : "CANCEL", RequestEntity, id, before: new { p.Status }, after: new { Status = to, reason },
                legalEntityId: p.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetRequestAsync(id, ct);
    }

    public Task<PurchaseRequestDto> GetRequestAsync(long id, CancellationToken ct = default) => LoadRequestAsync(id, ProcurementPermissions.RequestView, ct);

    public async Task<PagedResult<PurchaseRequestDto>> ListRequestsAsync(long? projectId, string? status, string? q, int page, int pageSize, CancellationToken ct = default)
    {
        permissions.Ensure(ProcurementPermissions.RequestView);
        var scope = await access.ForPermissionAsync(ProcurementPermissions.RequestView, ct);
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);
        var p = new { projectId, status = string.IsNullOrWhiteSpace(status) ? null : status.Trim().ToUpperInvariant(), search = Like(q), all = scope.All,
            projectIds = scope.ProjectIds.DefaultIfEmpty(-1).ToArray(), skip = (page - 1) * pageSize, size = pageSize };
        const string where = """
            FROM pur.PurchaseRequest r WHERE r.IsDeleted = 0 AND (@all = 1 OR r.ProjectId IN @projectIds) AND (@projectId IS NULL OR r.ProjectId = @projectId)
              AND (@status IS NULL OR r.Status = @status) AND (@search IS NULL OR r.RequestNo LIKE @search OR r.Title LIKE @search)
            """;
        var total = await ScalarAsync<long>("SELECT COUNT(*) " + where, p);
        var rows = (await QueryAsync<RequestRow>(RequestSelect + where.Replace("FROM pur.PurchaseRequest r", "") +
            " ORDER BY r.Id DESC OFFSET @skip ROWS FETCH NEXT @size ROWS ONLY;", p)).Select(x => x.ToDto([])).ToList();
        return new PagedResult<PurchaseRequestDto>(rows, page, pageSize, total);
    }

    private const string RequestSelect = """
        SELECT r.Id, r.LegalEntityId, r.RequestNo, r.ProjectId, r.Title, r.Purpose, r.NeededBy, r.EstimatedAmount,
               ISNULL((SELECT SUM(o.SubTotal) FROM pur.PurchaseOrder o WHERE o.RequestId = r.Id AND o.Status NOT IN ('DRAFT','CANCELLED') AND o.IsDeleted = 0), 0) AS OrderedAmount,
               r.Status, r.CreatedBy, r.CreatedAt, r.SubmittedBy, r.SubmittedAt, r.ApprovedBy, r.ApprovedAt, r.StatusReason,
               CONVERT(varchar(20), CAST(r.RowVersion AS bigint)) AS RowVersion
        FROM pur.PurchaseRequest r
        """;

    private sealed record RequestRow(long Id, long LegalEntityId, string RequestNo, long ProjectId, string Title, string? Purpose, DateOnly? NeededBy,
        decimal EstimatedAmount, decimal OrderedAmount, string Status, long? CreatedBy, DateTime CreatedAt, long? SubmittedBy, DateTime? SubmittedAt,
        long? ApprovedBy, DateTime? ApprovedAt, string? StatusReason, string RowVersion)
    {
        public PurchaseRequestDto ToDto(IReadOnlyList<ItemDto> lines) => new(Id, LegalEntityId, RequestNo, ProjectId, Title, Purpose, NeededBy, EstimatedAmount,
            OrderedAmount, Status, CreatedBy, CreatedAt, SubmittedBy, SubmittedAt, ApprovedBy, ApprovedAt, StatusReason, RowVersion, lines);
    }

    private async Task<PurchaseRequestDto> LoadRequestAsync(long id, string permission, CancellationToken ct)
    {
        permissions.Ensure(permission);
        var r = await FirstAsync<RequestRow>(RequestSelect + " WHERE r.Id = @id AND r.IsDeleted = 0;", new { id });
        if (r is null || !(await access.ForPermissionAsync(permission, ct)).Allows(r.ProjectId)) throw new NotFoundException("Đề nghị mua", id);
        var lines = (await QueryAsync<ItemDto>("""
            SELECT Id, Seq, Description, Unit, Quantity, EstimatedUnitPrice AS UnitPrice, ROUND(Quantity * EstimatedUnitPrice, 0) AS Amount,
                   CAST(0 AS decimal(19,6)) AS ReceivedQuantity, CostCode
            FROM pur.PurchaseRequestLine WHERE RequestId = @id ORDER BY Seq;
            """, new { id })).ToList();
        return r.ToDto(lines);
    }

    // ---------------------------------------------------------------- orders

    public async Task<OrderDto> CreateOrderAsync(OrderInput r, CancellationToken ct = default)
    {
        permissions.Ensure(ProcurementPermissions.OrderCreate);
        var req = await LoadRequestAsync(Input.Required(r.RequestId, "requestId"), ProcurementPermissions.OrderCreate, ct);
        if (req.Status != "APPROVED") throw new BusinessRuleException("PUR_REQUEST_NOT_APPROVED", "Chỉ lập đơn mua từ đề nghị đã duyệt.");
        var v = await ValidateOrderAsync(r, req, null, ct);
        CheckTerm(r.PaymentTermDays);
        var id = await Db.InTransactionAsync(async () =>
        {
            var no = $"PO{clock.BusinessToday:yyMM}-{await ScalarAsync<long>("SELECT NEXT VALUE FOR pur.DocNo;"):D5}";
            var newId = await ScalarAsync<long>("""
                INSERT INTO pur.PurchaseOrder (TenantId, LegalEntityId, OrderNo, SupplierId, ProjectId, RequestId, OrderDate, ExpectedDate, PaymentTermDays, SubTotal,
                    VatAmount, TotalAmount, Terms, Status, CreatedBy)
                VALUES (@TenantId, @LegalEntityId, @no, @SupplierId, @ProjectId, @RequestId, @OrderDate, @ExpectedDate, @PaymentTermDays, @Sub, @Vat, @Total,
                    @Terms, 'DRAFT', @UserId);
                SELECT CAST(SCOPE_IDENTITY() AS bigint);
                """, new { me.TenantId, req.LegalEntityId, no, v.SupplierId, req.ProjectId, RequestId = req.Id, v.OrderDate, r.ExpectedDate, v.Sub, v.Vat,
                    Total = v.Sub + v.Vat, v.Terms, me.UserId, r.PaymentTermDays });
            await InsertItemsAsync("pur.PurchaseOrderLine", "OrderId", "UnitPrice", newId, v.Lines);
            await audit.WriteAsync("CREATE", OrderEntity, newId, after: new { no, v.SupplierId, RequestId = req.Id, v.Sub, v.Vat }, legalEntityId: req.LegalEntityId, ct: ct);
            return newId;
        }, ct: ct);
        return await GetOrderAsync(id, ct);
    }

    public async Task<OrderDto> UpdateOrderAsync(long id, OrderInput r, CancellationToken ct = default)
    {
        permissions.Ensure(ProcurementPermissions.OrderCreate);
        var rv = SupplierService.RowVersion(r.RowVersion);
        var o = await LoadOrderAsync(id, ProcurementPermissions.OrderCreate, ct);
        if (o.Status != "DRAFT") throw new BusinessRuleException("PUR_ORDER_LOCKED", "Chỉ sửa đơn mua nháp.");
        var req = await LoadRequestAsync(o.RequestId, ProcurementPermissions.OrderCreate, ct);
        var v = await ValidateOrderAsync(r with { RequestId = o.RequestId }, req, o.Id, ct);
        CheckTerm(r.PaymentTermDays);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE pur.PurchaseOrder SET OrderDate = @OrderDate, ExpectedDate = @ExpectedDate, SubTotal = @Sub, VatAmount = @Vat, TotalAmount = @Total,
                        Terms = @Terms, PaymentTermDays = @PaymentTermDays, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND SupplierId = @SupplierId AND CAST(RowVersion AS bigint) = @rv;
                    """, new { v.OrderDate, r.ExpectedDate, v.Sub, v.Vat, Total = v.Sub + v.Vat, v.Terms, me.UserId, id, v.SupplierId, rv, r.PaymentTermDays }) == 0)
                throw new ConcurrencyConflictException();
            await ExecAsync("DELETE FROM pur.PurchaseOrderLine WHERE OrderId = @id;", new { id });
            await InsertItemsAsync("pur.PurchaseOrderLine", "OrderId", "UnitPrice", id, v.Lines);
            await audit.WriteAsync("UPDATE", OrderEntity, id, before: new { o.SubTotal, o.VatAmount }, after: new { v.Sub, v.Vat }, legalEntityId: o.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetOrderAsync(id, ct);
    }

    /// <summary>DRAFT → ISSUED by a second person; the database checks again supplier, request and estimate.</summary>
    public async Task<OrderDto> IssueOrderAsync(long id, PurchaseActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(ProcurementPermissions.OrderIssue);
        var rv = SupplierService.RowVersion(r.RowVersion);
        var o = await LoadOrderAsync(id, ProcurementPermissions.OrderIssue, ct);
        if (o.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ phát hành đơn nháp.");
        if (o.CreatedBy == me.UserId) throw new BusinessRuleException("PUR_SELF_ISSUE", "Người lập đơn không tự phát hành (cần người thứ hai).");
        var req = await LoadRequestAsync(o.RequestId, ProcurementPermissions.OrderIssue, ct);
        if (req.Status != "APPROVED") throw new BusinessRuleException("PUR_REQUEST_NOT_APPROVED", "Đề nghị mua không còn ở trạng thái đã duyệt.");
        if (req.OrderedAmount + o.SubTotal > req.EstimatedAmount)
            throw new BusinessRuleException("PUR_OVER_ESTIMATE", $"Vượt dự toán đề nghị ({req.EstimatedAmount:N0} đ; đã đặt {req.OrderedAmount:N0} đ) – lập đề nghị bổ sung.");
        await Db.InTransactionAsync(async () =>
        {
            try
            {
                if (await ExecAsync("""
                        UPDATE pur.PurchaseOrder SET Status = 'ISSUED', IssuedBy = @UserId, IssuedAt = @now, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                        WHERE Id = @id AND Status = 'DRAFT' AND CAST(RowVersion AS bigint) = @rv;
                        """, new { me.UserId, now = clock.UtcNow, id, rv }) == 0)
                    throw new ConcurrencyConflictException();
            }
            catch (SqlException e) when (e.Number == 51164)
            {
                throw new BusinessRuleException("PUR_ORDER_ISSUE", "Nhà cung cấp phải đang hoạt động, đề nghị đã duyệt và tổng đơn trong dự toán.");
            }
            await audit.WriteAsync("ISSUE", OrderEntity, id, before: new { o.Status }, after: new { Status = "ISSUED", o.TotalAmount }, legalEntityId: o.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetOrderAsync(id, ct);
    }

    /// <summary>DRAFT / ISSUED with nothing received → CANCELLED; ISSUED / PARTIALLY_RECEIVED → CLOSED (the rest will not be delivered).</summary>
    public async Task<OrderDto> CancelOrderAsync(long id, PurchaseActionRequest r, CancellationToken ct = default) => await EndOrderAsync(id, r, "CANCELLED", ct);
    public async Task<OrderDto> CloseOrderAsync(long id, PurchaseActionRequest r, CancellationToken ct = default) => await EndOrderAsync(id, r, "CLOSED", ct);

    private async Task<OrderDto> EndOrderAsync(long id, PurchaseActionRequest r, string to, CancellationToken ct)
    {
        permissions.Ensure(ProcurementPermissions.OrderCreate);
        var rv = SupplierService.RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var o = await LoadOrderAsync(id, ProcurementPermissions.OrderCreate, ct);
        var received = o.Lines.Any(l => l.ReceivedQuantity > 0);
        var ok = to == "CANCELLED" ? o.Status == "DRAFT" || (o.Status == "ISSUED" && !received) : o.Status is "ISSUED" or "PARTIALLY_RECEIVED";
        if (!ok) throw new BusinessRuleException("INVALID_TRANSITION", $"Không thể chuyển đơn từ {o.Status} sang {to}.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE pur.PurchaseOrder SET Status = @to, StatusReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = @Status AND CAST(RowVersion AS bigint) = @rv;
                    """, new { to, reason, me.UserId, id, o.Status, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync(to == "CLOSED" ? "CLOSE" : "CANCEL", OrderEntity, id, before: new { o.Status }, after: new { Status = to, reason },
                legalEntityId: o.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetOrderAsync(id, ct);
    }

    /// <summary>Records what was delivered against an issued order; each line's cumulative receipt stays within the ordered quantity.</summary>
    public async Task<OrderDto> ReceiveAsync(long id, ReceiptInput r, CancellationToken ct = default)
    {
        permissions.Ensure(ProcurementPermissions.ReceiptManage);
        var o = await LoadOrderAsync(id, ProcurementPermissions.ReceiptManage, ct);
        if (o.Status is not ("ISSUED" or "PARTIALLY_RECEIVED")) throw new BusinessRuleException("PUR_ORDER_NOT_ISSUED", "Chỉ nhận hàng theo đơn đã phát hành, chưa nhận đủ.");
        var date = r.ReceivedDate ?? clock.BusinessToday;
        if (date > clock.BusinessToday) throw ValidationException.For("receivedDate", "Ngày nhận không sau hôm nay.");
        var byLine = o.Lines.ToDictionary(l => l.Id);
        var lines = new List<(long LineId, decimal Qty)>();
        foreach (var (l, i) in (r.Lines ?? []).Select((l, i) => (l, i)))
        {
            var lineId = Input.Required(l.OrderLineId, $"lines[{i}].orderLineId");
            var qty = Input.Required(l.Quantity, $"lines[{i}].quantity");
            if (!byLine.TryGetValue(lineId, out var ol)) throw ValidationException.For($"lines[{i}].orderLineId", "Dòng không thuộc đơn mua.");
            if (qty <= 0 || qty > ol.Quantity - ol.ReceivedQuantity - lines.Where(x => x.LineId == lineId).Sum(x => x.Qty))
                throw ValidationException.For($"lines[{i}].quantity", $"Số lượng nhận phải > 0 và không vượt số còn lại ({ol.Quantity - ol.ReceivedQuantity:0.##}).");
            lines.Add((lineId, qty));
        }
        if (lines.Count == 0) throw ValidationException.For("lines", "Nhập ít nhất một dòng nhận hàng.");
        var note = Input.Optional(r.Note, "note", 1000);
        await Db.InTransactionAsync(async () =>
        {
            var no = $"PNH{clock.BusinessToday:yyMM}-{await ScalarAsync<long>("SELECT NEXT VALUE FOR pur.DocNo;"):D5}";
            var rid = await ScalarAsync<long>("""
                INSERT INTO pur.GoodsReceipt (TenantId, LegalEntityId, ReceiptNo, OrderId, ReceivedDate, Note, DocumentId, CreatedBy)
                OUTPUT INSERTED.Id VALUES (@TenantId, @LegalEntityId, @no, @id, @date, @note, @DocumentId, @UserId);
                """, new { me.TenantId, o.LegalEntityId, no, id, date, note, r.DocumentId, me.UserId });
            foreach (var (lineId, qty) in lines)
            {
                await ExecAsync("INSERT INTO pur.GoodsReceiptLine (TenantId, ReceiptId, OrderLineId, Quantity, CreatedBy) VALUES (@TenantId, @rid, @lineId, @qty, @UserId);",
                    new { me.TenantId, rid, lineId, qty, me.UserId });
                if (await ExecAsync("""
                        UPDATE pur.PurchaseOrderLine SET ReceivedQuantity = ReceivedQuantity + @qty, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                        WHERE Id = @lineId AND OrderId = @id AND ReceivedQuantity + @qty <= Quantity;
                        """, new { qty, me.UserId, lineId, id }) != 1)
                    throw new ConcurrencyConflictException();
            }
            var full = await ScalarAsync<int>("SELECT CASE WHEN EXISTS (SELECT 1 FROM pur.PurchaseOrderLine WHERE OrderId = @id AND ReceivedQuantity < Quantity) THEN 0 ELSE 1 END;",
                new { id });
            var to = full == 1 ? "RECEIVED" : "PARTIALLY_RECEIVED";
            if (to != o.Status)
                await ExecAsync("UPDATE pur.PurchaseOrder SET Status = @to, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId WHERE Id = @id;", new { to, me.UserId, id });
            await audit.WriteAsync("RECEIVE", OrderEntity, id, after: new { receipt = no, lines = lines.Count, Status = to }, legalEntityId: o.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetOrderAsync(id, ct);
    }

    public Task<OrderDto> GetOrderAsync(long id, CancellationToken ct = default) => LoadOrderAsync(id, ProcurementPermissions.RequestView, ct);

    public async Task<PagedResult<OrderListItem>> ListOrdersAsync(long? projectId, long? requestId, string? status, string? q, int page, int pageSize,
        CancellationToken ct = default)
    {
        permissions.Ensure(ProcurementPermissions.RequestView);
        var scope = await access.ForPermissionAsync(ProcurementPermissions.RequestView, ct);
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);
        var p = new { projectId, requestId, status = string.IsNullOrWhiteSpace(status) ? null : status.Trim().ToUpperInvariant(), search = Like(q), all = scope.All,
            projectIds = scope.ProjectIds.DefaultIfEmpty(-1).ToArray(), skip = (page - 1) * pageSize, size = pageSize };
        const string where = """
            FROM pur.PurchaseOrder o JOIN pur.Supplier s ON s.Id = o.SupplierId JOIN pur.PurchaseRequest r ON r.Id = o.RequestId
            WHERE o.IsDeleted = 0 AND (@all = 1 OR o.ProjectId IN @projectIds) AND (@projectId IS NULL OR o.ProjectId = @projectId)
              AND (@requestId IS NULL OR o.RequestId = @requestId) AND (@status IS NULL OR o.Status = @status)
              AND (@search IS NULL OR o.OrderNo LIKE @search OR s.SupplierName LIKE @search)
            """;
        var total = await ScalarAsync<long>("SELECT COUNT(*) " + where, p);
        var rows = (await QueryAsync<OrderListItem>("SELECT o.Id, o.OrderNo, s.SupplierName, o.ProjectId, r.RequestNo, o.OrderDate, o.TotalAmount, o.Status " + where +
            " ORDER BY o.Id DESC OFFSET @skip ROWS FETCH NEXT @size ROWS ONLY;", p)).ToList();
        return new PagedResult<OrderListItem>(rows, page, pageSize, total);
    }

    private sealed record OrderRow(long Id, long LegalEntityId, string OrderNo, long SupplierId, string SupplierName, long ProjectId, long RequestId, string RequestNo,
        DateOnly OrderDate, DateOnly? ExpectedDate, decimal SubTotal, decimal VatAmount, decimal TotalAmount, string? Terms, string Status, long? CreatedBy,
        DateTime CreatedAt, long? IssuedBy, DateTime? IssuedAt, string? StatusReason, string RowVersion, short? PaymentTermDays);

    private static void CheckTerm(short? days)
    {
        if (days is < 0 or > 365) throw ValidationException.For("paymentTermDays", "Số ngày thanh toán từ 0 đến 365.");
    }

    private async Task<OrderDto> LoadOrderAsync(long id, string permission, CancellationToken ct)
    {
        permissions.Ensure(permission);
        var o = await FirstAsync<OrderRow>("""
            SELECT o.Id, o.LegalEntityId, o.OrderNo, o.SupplierId, s.SupplierName, o.ProjectId, o.RequestId, r.RequestNo, o.OrderDate, o.ExpectedDate, o.SubTotal,
                   o.VatAmount, o.TotalAmount, o.Terms, o.Status, o.CreatedBy, o.CreatedAt, o.IssuedBy, o.IssuedAt, o.StatusReason,
                   CONVERT(varchar(20), CAST(o.RowVersion AS bigint)) AS RowVersion, o.PaymentTermDays
            FROM pur.PurchaseOrder o JOIN pur.Supplier s ON s.Id = o.SupplierId JOIN pur.PurchaseRequest r ON r.Id = o.RequestId
            WHERE o.Id = @id AND o.IsDeleted = 0;
            """, new { id });
        if (o is null || !(await access.ForPermissionAsync(permission, ct)).Allows(o.ProjectId)) throw new NotFoundException("Đơn mua hàng", id);
        var lines = (await QueryAsync<ItemDto>("""
            SELECT Id, Seq, Description, Unit, Quantity, UnitPrice, ROUND(Quantity * UnitPrice, 0) AS Amount, ReceivedQuantity, CostCode
            FROM pur.PurchaseOrderLine WHERE OrderId = @id ORDER BY Seq;
            """, new { id })).ToList();
        var receiptRows = (await QueryAsync<(long Id, string ReceiptNo, DateOnly ReceivedDate, string? Note, long? DocumentId, long? CreatedBy, DateTime CreatedAt,
            long OrderLineId, decimal Quantity)>("""
            SELECT g.Id, g.ReceiptNo, g.ReceivedDate, g.Note, g.DocumentId, g.CreatedBy, g.CreatedAt, l.OrderLineId, l.Quantity
            FROM pur.GoodsReceipt g JOIN pur.GoodsReceiptLine l ON l.ReceiptId = g.Id WHERE g.OrderId = @id AND g.IsDeleted = 0 ORDER BY g.Id, l.Id;
            """, new { id })).ToList();
        var receipts = receiptRows.GroupBy(x => x.Id).Select(g => new ReceiptDto(g.Key, g.First().ReceiptNo, g.First().ReceivedDate, g.First().Note,
            g.First().DocumentId, g.First().CreatedBy, g.First().CreatedAt, g.Select(x => new ReceiptLineDto(x.OrderLineId, x.Quantity)).ToList())).ToList();
        return new OrderDto(o.Id, o.LegalEntityId, o.OrderNo, o.SupplierId, o.SupplierName, o.ProjectId, o.RequestId, o.RequestNo, o.OrderDate, o.ExpectedDate,
            o.SubTotal, o.VatAmount, o.TotalAmount, o.Terms, o.Status, o.CreatedBy, o.CreatedAt, o.IssuedBy, o.IssuedAt, o.StatusReason, o.RowVersion, lines, receipts,
            o.PaymentTermDays);
    }

    private async Task<(long SupplierId, DateOnly OrderDate, decimal Sub, decimal Vat, string? Terms, List<Item> Lines)> ValidateOrderAsync(OrderInput r,
        PurchaseRequestDto req, long? orderId, CancellationToken ct)
    {
        var supplierId = Input.Required(r.SupplierId, "supplierId");
        var supplier = await FirstAsync<(long LegalEntityId, string Status)>("SELECT LegalEntityId, Status FROM pur.Supplier WHERE Id = @supplierId AND IsDeleted = 0;",
            new { supplierId });
        if (supplier == default || supplier.LegalEntityId != req.LegalEntityId) throw ValidationException.For("supplierId", "Nhà cung cấp không thuộc pháp nhân của đề nghị.");
        if (supplier.Status != "ACTIVE") throw new BusinessRuleException("PUR_SUPPLIER_BLOCKED", "Nhà cung cấp đang bị chặn.");
        var lines = Items(r.Lines);
        var sub = lines.Sum(l => l.Amount);
        var vat = Math.Round(r.VatAmount ?? 0, 0);
        if (vat < 0) throw ValidationException.For("vatAmount", "Thuế GTGT không âm.");
        var other = await ScalarAsync<decimal>("""
            SELECT ISNULL(SUM(SubTotal), 0) FROM pur.PurchaseOrder WHERE RequestId = @Id AND Status <> 'CANCELLED' AND IsDeleted = 0 AND (@orderId IS NULL OR Id <> @orderId);
            """, new { req.Id, orderId });
        if (other + sub > req.EstimatedAmount)
            throw new BusinessRuleException("PUR_OVER_ESTIMATE", $"Tổng đơn ({other + sub:N0} đ) vượt dự toán đề nghị ({req.EstimatedAmount:N0} đ) – lập đề nghị bổ sung.");
        return (supplierId, r.OrderDate ?? clock.BusinessToday, sub, vat, Input.Optional(r.Terms, "terms", 2000), lines);
    }

    // ---------------------------------------------------------------- items

    private sealed record Item(string Description, string Unit, decimal Quantity, decimal UnitPrice, string? CostCode)
    {
        public decimal Amount => Math.Round(Quantity * UnitPrice, 0, MidpointRounding.AwayFromZero);
    }

    private static List<Item> Items(IReadOnlyList<ItemRequest>? lines)
    {
        lines ??= [];
        if (lines.Count > MaxLines) throw ValidationException.For("lines", $"Tối đa {MaxLines} dòng.");
        return lines.Select((l, i) =>
        {
            var qty = Input.Required(l.Quantity, $"lines[{i}].quantity");
            var price = Math.Round(Input.Required(l.UnitPrice, $"lines[{i}].unitPrice"), 0);
            if (qty <= 0) throw ValidationException.For($"lines[{i}].quantity", "Số lượng phải > 0.");
            if (price < 0) throw ValidationException.For($"lines[{i}].unitPrice", "Đơn giá không âm.");
            return new Item(Input.Text(l.Description, $"lines[{i}].description", 500), Input.Text(l.Unit, $"lines[{i}].unit", 50), Math.Round(qty, 6), price,
                string.IsNullOrWhiteSpace(l.CostCode) ? null : Input.Code(l.CostCode, $"lines[{i}].costCode"));
        }).ToList();
    }

    private async Task InsertItemsAsync(string table, string parentColumn, string priceColumn, long parentId, IReadOnlyList<Item> lines)
    {
        short seq = 0;
        foreach (var l in lines)
            await ExecAsync($"""
                INSERT INTO {table} (TenantId, {parentColumn}, Seq, Description, Unit, Quantity, {priceColumn}, CostCode, CreatedBy)
                VALUES (@TenantId, @parentId, @seq, @Description, @Unit, @Quantity, @UnitPrice, @CostCode, @UserId);
                """, new { me.TenantId, parentId, seq = ++seq, l.Description, l.Unit, l.Quantity, l.UnitPrice, l.CostCode, me.UserId });
    }
}

/// <summary>Approval of a purchase request (workflow PURCHASE_REQUEST): approved → APPROVED, never by its author; rejected / returned / withdrawn → DRAFT.</summary>
public sealed class RequestWorkflowHandler(IDbSession db, IAuditLog audit, IClock clock) : RepositoryBase(db), IWorkflowDocumentHandler
{
    public const string Type = "PURCHASE_REQUEST";
    public const string Standard = "STANDARD";

    public static WorkflowDocumentType Registration => new(Type, "Duyệt đề nghị mua", ProcurementModule.Code, ProcurementPermissions.RequestApprove, [Standard]);

    public string DocumentType => Type;

    public async Task OnApprovedAsync(WorkflowOutcome o, CancellationToken ct)
    {
        var p = await LoadAsync(o.DocumentId);
        if (o.ActorUserId == p.CreatedBy) throw new BusinessRuleException("WF_SELF_APPROVAL", "Người lập đề nghị không tự duyệt.");
        await SetAsync(o, p, "APPROVED", "APPROVE", true, ct);
    }

    public async Task OnRejectedAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LoadAsync(o.DocumentId), "DRAFT", "REJECT", false, ct);
    public async Task OnReturnedAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LoadAsync(o.DocumentId), "DRAFT", "RETURN", false, ct);
    public async Task OnCancelledAsync(WorkflowOutcome o, CancellationToken ct) => await SetAsync(o, await LoadAsync(o.DocumentId), "DRAFT", "WITHDRAW", false, ct);

    private async Task<(long Id, long LegalEntityId, string Status, long? CreatedBy)> LoadAsync(long id)
    {
        var p = await FirstAsync<(long Id, long LegalEntityId, string Status, long? CreatedBy)>(
            "SELECT Id, LegalEntityId, Status, CreatedBy FROM pur.PurchaseRequest WITH (UPDLOCK, ROWLOCK) WHERE Id = @id AND IsDeleted = 0;", new { id });
        if (p == default) throw new NotFoundException("Đề nghị mua", id);
        if (p.Status != "PENDING_APPROVAL") throw new BusinessRuleException("INVALID_TRANSITION", "Đề nghị không ở trạng thái chờ duyệt.");
        return p;
    }

    private async Task SetAsync(WorkflowOutcome o, (long Id, long LegalEntityId, string Status, long? CreatedBy) p, string to, string action, bool approve,
        CancellationToken ct)
    {
        await ExecAsync("""
            UPDATE pur.PurchaseRequest SET Status = @to, ApprovedBy = CASE WHEN @approve = 1 THEN @ActorUserId END,
                ApprovedAt = CASE WHEN @approve = 1 THEN @now END, StatusReason = CASE WHEN @approve = 1 THEN NULL ELSE @Comment END,
                UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId
            WHERE Id = @Id AND Status = 'PENDING_APPROVAL';
            """, new { to, approve, o.ActorUserId, now = clock.UtcNow, o.Comment, p.Id });
        await audit.WriteAsync(action, PurchaseService.RequestEntity, p.Id, before: new { p.Status }, after: new { Status = to, o.Comment, WorkflowInstanceId = o.InstanceId },
            legalEntityId: p.LegalEntityId, ct: ct);
    }
}

/// <summary><see cref="IProcurementCommitments"/> for M18: issued orders of a project (SubTotal, before VAT) and the received value.</summary>
internal sealed class ProcurementCommitments(IDbSession db) : RepositoryBase(db), IProcurementCommitments
{
    public async Task<ProjectCommitment> ForProjectAsync(long projectId, CancellationToken ct = default)
    {
        var r = await FirstAsync<ProjectCommitment>("""
            SELECT @projectId AS ProjectId, ISNULL(SUM(x.Committed), 0) AS CommittedAmount, ISNULL(SUM(x.Received), 0) AS ReceivedAmount, COUNT(*) AS OrderCount
            FROM (
                SELECT o.SubTotal AS Committed, ISNULL(r.Received, 0) AS Received
                FROM pur.PurchaseOrder o
                OUTER APPLY (SELECT SUM(ROUND(l.ReceivedQuantity * l.UnitPrice, 0)) AS Received FROM pur.PurchaseOrderLine l WHERE l.OrderId = o.Id) r
                WHERE o.ProjectId = @projectId AND o.IsDeleted = 0 AND o.Status NOT IN ('DRAFT', 'CANCELLED')
                UNION ALL
                -- ADR-118: contractor contracts in force commit their current value (approved variations included); a settled one its settled value
                SELECT CASE WHEN c.Status = 'SETTLED' THEN c.SettledValue ELSE c.CurrentValue END, ISNULL(a.Accepted, 0)
                FROM pur.ContractorContract c
                OUTER APPLY (SELECT SUM(w.Amount) AS Accepted FROM pur.WorkAcceptance w WHERE w.ContractId = c.Id AND w.Status = 'APPROVED' AND w.IsDeleted = 0) a
                WHERE c.ProjectId = @projectId AND c.IsDeleted = 0 AND c.Status IN ('ACTIVE', 'SETTLEMENT_PENDING', 'SETTLED')
            ) x;
            """, new { projectId });
        return r ?? new ProjectCommitment(projectId, 0, 0, 0);
    }

    public async Task<IReadOnlyList<CostCodeCommitment>> ByCostCodeAsync(long projectId, CancellationToken ct = default) =>
        (await QueryAsync<CostCodeCommitment>("""
            SELECT x.CostCode, SUM(x.Committed) AS CommittedAmount, SUM(x.Received) AS ReceivedAmount
            FROM (
                SELECT l.CostCode, ROUND(l.Quantity * l.UnitPrice, 0) AS Committed, ROUND(l.ReceivedQuantity * l.UnitPrice, 0) AS Received
                FROM pur.PurchaseOrder o JOIN pur.PurchaseOrderLine l ON l.OrderId = o.Id
                WHERE o.ProjectId = @projectId AND o.IsDeleted = 0 AND o.Status NOT IN ('DRAFT', 'CANCELLED')
                UNION ALL
                -- ADR-118: BOQ lines of contracts in force (a settled contract commits what was accepted)
                SELECT l.CostCode, CASE WHEN c.Status = 'SETTLED' THEN ISNULL(a.Accepted, 0) ELSE ROUND(l.Quantity * l.UnitPrice, 0) END, ISNULL(a.Accepted, 0)
                FROM pur.ContractorContract c JOIN pur.ContractorContractLine l ON l.ContractId = c.Id
                OUTER APPLY (SELECT SUM(al.Amount) AS Accepted FROM pur.WorkAcceptanceLine al JOIN pur.WorkAcceptance w ON w.Id = al.AcceptanceId
                             WHERE al.ContractLineId = l.Id AND w.Status = 'APPROVED' AND w.IsDeleted = 0) a
                WHERE c.ProjectId = @projectId AND c.IsDeleted = 0 AND c.Status IN ('ACTIVE', 'SETTLEMENT_PENDING', 'SETTLED')
            ) x
            GROUP BY x.CostCode;
            """, new { projectId })).ToList();

    public async Task<bool> IsReceivedOrderAsync(long orderId, long legalEntityId, CancellationToken ct = default) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM pur.PurchaseOrder
            WHERE Id = @orderId AND LegalEntityId = @legalEntityId AND Status IN ('PARTIALLY_RECEIVED','RECEIVED','CLOSED') AND IsDeleted = 0;
            """, new { orderId, legalEntityId }) > 0;
}

/// <summary>Goods receipts for automatic journal drafts (ADR-041): value received at the order's unit price, before VAT (VAT invoices are a later slice).</summary>
internal sealed class GoodsReceiptPostingSource(IDbSession db) : RepositoryBase(db), LandBase.Modules.Accounting.Contracts.IPostingSource
{
    public string SourceType => LandBase.Modules.Accounting.Contracts.PostingSourceTypes.GoodsReceipt;

    public async Task<IReadOnlyList<LandBase.Modules.Accounting.Contracts.PostingCandidate>> ListAsync(long legalEntityId, DateOnly from, DateOnly to,
        CancellationToken ct = default) =>
        (await QueryAsync<(long Id, string ReceiptNo, string OrderNo, DateOnly ReceivedDate, decimal Amount, long ProjectId)>("""
            SELECT g.Id, g.ReceiptNo, o.OrderNo, g.ReceivedDate, v.Amount, o.ProjectId
            FROM pur.GoodsReceipt g JOIN pur.PurchaseOrder o ON o.Id = g.OrderId
            OUTER APPLY (SELECT SUM(ROUND(gl.Quantity * ol.UnitPrice, 0)) AS Amount
                         FROM pur.GoodsReceiptLine gl JOIN pur.PurchaseOrderLine ol ON ol.Id = gl.OrderLineId WHERE gl.ReceiptId = g.Id) v
            WHERE g.LegalEntityId = @legalEntityId AND g.IsDeleted = 0 AND g.ReceivedDate BETWEEN @from AND @to;
            """, new { legalEntityId, from, to }))
        .Select(r => new LandBase.Modules.Accounting.Contracts.PostingCandidate(SourceType, r.Id, r.ReceiptNo, null, r.ReceivedDate, r.Amount, r.ProjectId,
            $"Nhận hàng {r.ReceiptNo} theo đơn {r.OrderNo}"))
        .ToList();
}
