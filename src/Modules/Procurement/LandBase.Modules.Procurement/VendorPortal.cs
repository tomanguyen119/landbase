using LandBase.Modules.Procurement.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Procurement;

internal sealed class SupplierDirectory(IDbSession db) : RepositoryBase(db), ISupplierDirectory
{
    public Task<SupplierInfo?> GetAsync(long supplierId, CancellationToken ct = default) =>
        FirstAsync<SupplierInfo>("SELECT Id, LegalEntityId, SupplierName, Status FROM pur.Supplier WHERE Id = @supplierId AND IsDeleted = 0;", new { supplierId });
}

public sealed record VendorOrderDto(long Id, string OrderNo, long ProjectId, DateOnly OrderDate, DateOnly? ExpectedDate, decimal SubTotal, decimal VatAmount,
    decimal TotalAmount, string? Terms, string Status, DateTime? IssuedAt, string? VendorResponse = null);
public sealed record VendorOrderLineDto(short Seq, string Description, string Unit, decimal Quantity, decimal UnitPrice, decimal ReceivedQuantity);
public sealed record VendorReceiptDto(string ReceiptNo, DateOnly ReceivedDate);
/// <summary>The supplier's answer to an order (ADR-075): CONFIRMED (optional promised date, note) or DECLINED (reason in Note).</summary>
public sealed record VendorResponseDto(string Response, DateOnly? PromisedDate, string? Note, DateTime RespondedAt);
/// <param name="CanRespond">The order is ISSUED and not answered yet.</param>
/// <param name="CanInvoice">The order is issued and not cancelled: an invoice may be submitted.</param>
public sealed record VendorOrderDetail(VendorOrderDto Order, IReadOnlyList<VendorOrderLineDto> Lines, IReadOnlyList<VendorReceiptDto> Receipts,
    VendorResponseDto? Response = null, IReadOnlyList<VendorInvoiceDto>? Invoices = null, bool CanRespond = false, bool CanInvoice = false);

public sealed record VendorConfirmRequest(DateOnly? PromisedDate, string? Note);
public sealed record VendorDeclineRequest(string? Reason);
/// <summary>Invoice as DECLARED by the supplier (amounts in đồng). The file travels separately (multipart).</summary>
public sealed record VendorInvoiceInput(long? OrderId, string? InvoiceNo, DateOnly? InvoiceDate, decimal? AmountBeforeTax, decimal? VatAmount,
    decimal? TotalAmount, string? Note);
public sealed record VendorInvoiceFile(string FileName, long Length, Stream Content);
public sealed record VendorInvoiceDto(long Id, long OrderId, string OrderNo, string InvoiceNo, DateOnly InvoiceDate, decimal AmountBeforeTax, decimal VatAmount,
    decimal TotalAmount, string? VendorNote, string Status, DateTime SubmittedAt, DateTime? ReviewedAt, string? ReviewReason);

/// <summary>
/// Vendor portal (ADR-046, ADR-075): the purchase orders the developer has issued to the signed-in supplier (drafts never shown), their lines
/// with the quantity received so far and the goods receipts. The supplier answers an ISSUED order once – confirm (optional promised date, note)
/// or decline with a reason – and submits invoices with a PDF/XML file. Neither changes the order's amounts, lines or status, creates a receipt,
/// posts to the ledger or creates a payable. Every query is narrowed to the supplier on the account; another supplier's order is a 404.
/// </summary>
public sealed class VendorPortal(IDbSession db, ICurrentUser me, IDocumentIntake documents, INotificationSink notifications, IAuditLog audit,
    IClock clock) : RepositoryBase(db)
{
    public const string ResponseEntity = "pur.VendorOrderResponse";
    public const string InvoiceEntity = "pur.SupplierInvoice";
    public static readonly IReadOnlyCollection<string> InvoiceFileTypes = [".pdf", ".xml"];

    private const string Columns = """
        o.Id, o.OrderNo, o.ProjectId, o.OrderDate, o.ExpectedDate, o.SubTotal, o.VatAmount, o.TotalAmount, o.Terms, o.Status, o.IssuedAt,
        (SELECT r.Response FROM pur.VendorOrderResponse r WHERE r.OrderId = o.Id AND r.IsDeleted = 0) AS VendorResponse
        """;

    public async Task<IReadOnlyList<VendorOrderDto>> OrdersAsync(CancellationToken ct = default)
    {
        var supplierId = PortalAccess.Vendor(me);
        return (await QueryAsync<VendorOrderDto>($"""
            SELECT TOP (500) {Columns} FROM pur.PurchaseOrder o
            WHERE o.SupplierId = @supplierId AND o.IsDeleted = 0 AND o.IssuedAt IS NOT NULL ORDER BY o.Id DESC;
            """, new { supplierId })).ToList();
    }

    public async Task<VendorOrderDetail> OrderAsync(long id, CancellationToken ct = default)
    {
        var supplierId = PortalAccess.Vendor(me);
        var o = await LoadOrderAsync(id, supplierId);
        var lines = (await QueryAsync<VendorOrderLineDto>("""
            SELECT Seq, Description, Unit, Quantity, UnitPrice, ReceivedQuantity FROM pur.PurchaseOrderLine WHERE OrderId = @id ORDER BY Seq;
            """, new { id })).ToList();
        var receipts = (await QueryAsync<VendorReceiptDto>("""
            SELECT ReceiptNo, ReceivedDate FROM pur.GoodsReceipt WHERE OrderId = @id AND IsDeleted = 0 ORDER BY ReceivedDate, Id;
            """, new { id })).ToList();
        var response = await FirstAsync<VendorResponseDto>("""
            SELECT Response, PromisedDate, Note, RespondedAt FROM pur.VendorOrderResponse WHERE OrderId = @id AND IsDeleted = 0;
            """, new { id });
        var invoices = await InvoicesOfAsync(supplierId, id);
        return new VendorOrderDetail(o, lines, receipts, response, invoices, o.Status == "ISSUED" && response is null, Invoiceable(o.Status));
    }

    /// <summary>The supplier confirms an ISSUED order once (final). Optional promised delivery date (not in the past) and note.</summary>
    public async Task<VendorOrderDetail> ConfirmAsync(long id, VendorConfirmRequest r, CancellationToken ct = default)
    {
        var note = Input.Optional(r.Note, "note", 1000);
        if (r.PromisedDate is { } d && d < clock.BusinessToday) throw ValidationException.For("promisedDate", "Ngày giao cam kết không trước hôm nay.");
        return await RespondAsync(id, "CONFIRMED", r.PromisedDate, note, ct);
    }

    /// <summary>The supplier declines an ISSUED order once (final), with a reason. The order itself stays ISSUED: the buyer decides (cancel / close).</summary>
    public async Task<VendorOrderDetail> DeclineAsync(long id, VendorDeclineRequest r, CancellationToken ct = default) =>
        await RespondAsync(id, "DECLINED", null, Input.Reason(r.Reason), ct);

    private async Task<VendorOrderDetail> RespondAsync(long id, string response, DateOnly? promised, string? note, CancellationToken ct)
    {
        var supplierId = PortalAccess.Vendor(me);
        var o = await LoadOrderAsync(id, supplierId);
        if (o.Status != "ISSUED") throw new BusinessRuleException("PUR_VENDOR_RESPONSE_CLOSED", "Chỉ phản hồi đơn đã phát hành, chưa nhận hàng.");
        if (await ScalarAsync<int>("SELECT COUNT(*) FROM pur.VendorOrderResponse WHERE OrderId = @id AND IsDeleted = 0;", new { id }) > 0)
            throw AlreadyResponded();
        var buyer = await BuyerAsync(id);
        await Db.InTransactionAsync(async () =>
        {
            try
            {
                await ExecAsync("""
                    INSERT INTO pur.VendorOrderResponse (TenantId, LegalEntityId, OrderId, SupplierId, Response, PromisedDate, Note, RespondedBy, RespondedAt, CreatedBy)
                    VALUES (@TenantId, @LegalEntityId, @id, @supplierId, @response, @promised, @note, @UserId, @now, @UserId);
                    """, new { me.TenantId, buyer.LegalEntityId, id, supplierId, response, promised, note, me.UserId, now = clock.UtcNow });
            }
            catch (SqlException e) when (e.Number is 2601 or 2627) { throw AlreadyResponded(); }
            catch (SqlException e) when (e.Number == 51750)
            {
                throw new BusinessRuleException("PUR_VENDOR_RESPONSE_CLOSED", "Chỉ phản hồi đơn đã phát hành, chưa nhận hàng.");
            }
            await audit.WriteAsync(response == "CONFIRMED" ? "VENDOR_CONFIRM" : "VENDOR_DECLINE", PurchaseService.OrderEntity, id,
                after: new { response, promisedDate = promised, note }, legalEntityId: buyer.LegalEntityId, ct: ct);
            var title = response == "CONFIRMED"
                ? $"Nhà cung cấp đã xác nhận đơn {o.OrderNo}" + (promised is { } p ? $" – giao {p:dd/MM/yyyy}" : "")
                : $"Nhà cung cấp từ chối đơn {o.OrderNo}";
            await notifications.NotifyAsync(buyer.Recipients, "PURCHASE_VENDOR", title, note, PurchaseService.OrderEntity, id, ct);
        }, ct: ct);
        return await OrderAsync(id, ct);
    }

    private static ConflictException AlreadyResponded() =>
        new("Đơn này đã được phản hồi; phản hồi không sửa được – liên hệ bộ phận mua hàng nếu cần thay đổi.", "PUR_VENDOR_ALREADY_RESPONDED");

    // ---------------------------------------------------------------- invoices

    public async Task<IReadOnlyList<VendorInvoiceDto>> InvoicesAsync(CancellationToken ct = default) => await InvoicesOfAsync(PortalAccess.Vendor(me), null);

    /// <summary>
    /// Submits an invoice for one of the supplier's issued (not cancelled) orders: number, date (not after today), amounts as declared
    /// (whole đồng, total = before tax + VAT) and a PDF/XML file (type checked on the bytes, malware scanned). An invoice number already submitted
    /// or accepted for this supplier is refused (a rejected one may be submitted again). Status SUBMITTED; the buyer is notified.
    /// </summary>
    public async Task<VendorInvoiceDto> SubmitInvoiceAsync(VendorInvoiceInput r, VendorInvoiceFile? file, CancellationToken ct = default)
    {
        var supplierId = PortalAccess.Vendor(me);
        var orderId = Input.Required(r.OrderId, "orderId");
        var invoiceNo = Input.Text(r.InvoiceNo, "invoiceNo", 50).ToUpperInvariant();
        var date = Input.Required(r.InvoiceDate, "invoiceDate");
        if (date > clock.BusinessToday) throw ValidationException.For("invoiceDate", "Ngày hóa đơn không sau hôm nay.");
        var before = Money(r.AmountBeforeTax, "amountBeforeTax");
        var vat = Money(r.VatAmount, "vatAmount");
        var total = Money(r.TotalAmount, "totalAmount");
        if (before <= 0) throw ValidationException.For("amountBeforeTax", "Số tiền trước thuế phải > 0.");
        if (total != before + vat) throw ValidationException.For("totalAmount", "Tổng tiền phải bằng tiền trước thuế cộng thuế GTGT.");
        var note = Input.Optional(r.Note, "note", 1000);
        if (file is null || file.Length <= 0) throw ValidationException.For("file", "Đính kèm tệp hóa đơn (PDF hoặc XML).");

        var o = await LoadOrderAsync(orderId, supplierId);
        if (!Invoiceable(o.Status)) throw new BusinessRuleException("PUR_INVOICE_ORDER", "Chỉ gửi hóa đơn cho đơn đã phát hành, chưa hủy.");
        if (await DuplicateAsync(supplierId, invoiceNo)) throw Duplicate(invoiceNo);
        var buyer = await BuyerAsync(orderId);
        var id = await Db.InTransactionAsync(async () =>
        {
            var doc = await documents.IntakeAsync(new DocumentIntakeRequest(buyer.LegalEntityId, $"Hóa đơn {invoiceNo} – đơn {o.OrderNo}", "FINANCE",
                file.FileName, file.Length, file.Content, InvoiceFileTypes), ct);
            long newId;
            try
            {
                newId = await ScalarAsync<long>("""
                    INSERT INTO pur.SupplierInvoice (TenantId, LegalEntityId, OrderId, SupplierId, InvoiceNo, InvoiceDate, AmountBeforeTax, VatAmount, TotalAmount,
                        DocumentId, VendorNote, Status, SubmittedBy, SubmittedAt, CreatedBy)
                    VALUES (@TenantId, @LegalEntityId, @orderId, @supplierId, @invoiceNo, @date, @before, @vat, @total, @docId, @note, 'SUBMITTED', @UserId, @now, @UserId);
                    SELECT CAST(SCOPE_IDENTITY() AS bigint); -- no OUTPUT clause: the table has a trigger
                    """, new { me.TenantId, buyer.LegalEntityId, orderId, supplierId, invoiceNo, date, before, vat, total, docId = doc.Id, note, me.UserId,
                        now = clock.UtcNow });
            }
            catch (SqlException e) when (e.Number is 2601 or 2627) { throw Duplicate(invoiceNo); }
            catch (SqlException e) when (e.Number == 51752)
            {
                throw new BusinessRuleException("PUR_INVOICE_ORDER", "Chỉ gửi hóa đơn cho đơn đã phát hành, chưa hủy.");
            }
            await audit.WriteAsync("SUBMIT", InvoiceEntity, newId, after: new { orderId, o.OrderNo, invoiceNo, date, before, vat, total, documentId = doc.Id,
                doc.ScanStatus }, legalEntityId: buyer.LegalEntityId, ct: ct);
            await notifications.NotifyAsync(buyer.Recipients, "PURCHASE_VENDOR", $"Nhà cung cấp gửi hóa đơn {invoiceNo} cho đơn {o.OrderNo}",
                $"Tổng tiền kê khai {total:N0} đ – chờ mua hàng xem xét.", PurchaseService.OrderEntity, orderId, ct);
            return newId;
        }, ct: ct);
        return (await InvoicesOfAsync(supplierId, orderId)).Single(x => x.Id == id);
    }

    private async Task<bool> DuplicateAsync(long supplierId, string invoiceNo) =>
        await ScalarAsync<int>("""
            SELECT COUNT(*) FROM pur.SupplierInvoice WHERE SupplierId = @supplierId AND InvoiceNo = @invoiceNo AND Status <> 'REJECTED' AND IsDeleted = 0;
            """, new { supplierId, invoiceNo }) > 0;

    private static ConflictException Duplicate(string invoiceNo) =>
        new($"Hóa đơn số {invoiceNo} đã được gửi (đang chờ xem xét hoặc đã chấp nhận).", "PUR_INVOICE_DUPLICATE");

    private static decimal Money(decimal? value, string field)
    {
        var v = Input.Required(value, field);
        if (v < 0 || v != decimal.Truncate(v)) throw ValidationException.For(field, "Số tiền theo đồng, không âm, không lẻ.");
        return v;
    }

    private static bool Invoiceable(string status) => status is "ISSUED" or "PARTIALLY_RECEIVED" or "RECEIVED" or "CLOSED";

    private async Task<IReadOnlyList<VendorInvoiceDto>> InvoicesOfAsync(long supplierId, long? orderId) =>
        (await QueryAsync<VendorInvoiceDto>("""
            SELECT TOP (500) i.Id, i.OrderId, o.OrderNo, i.InvoiceNo, i.InvoiceDate, i.AmountBeforeTax, i.VatAmount, i.TotalAmount, i.VendorNote, i.Status,
                   i.SubmittedAt, i.ReviewedAt, i.ReviewReason
            FROM pur.SupplierInvoice i JOIN pur.PurchaseOrder o ON o.Id = i.OrderId
            WHERE i.SupplierId = @supplierId AND i.IsDeleted = 0 AND (@orderId IS NULL OR i.OrderId = @orderId)
            ORDER BY i.Id DESC;
            """, new { supplierId, orderId })).ToList();

    private async Task<VendorOrderDto> LoadOrderAsync(long id, long supplierId) =>
        await FirstAsync<VendorOrderDto>($"""
            SELECT {Columns} FROM pur.PurchaseOrder o WHERE o.Id = @id AND o.SupplierId = @supplierId AND o.IsDeleted = 0 AND o.IssuedAt IS NOT NULL;
            """, new { id, supplierId }) ?? throw new NotFoundException("Đơn mua", id);

    /// <summary>Legal entity of the order and the people to tell: who prepared and who issued it.</summary>
    private async Task<(long LegalEntityId, IReadOnlyList<long> Recipients)> BuyerAsync(long orderId)
    {
        var b = await FirstAsync<(long LegalEntityId, long? CreatedBy, long? IssuedBy)>(
            "SELECT LegalEntityId, CreatedBy, IssuedBy FROM pur.PurchaseOrder WHERE Id = @orderId;", new { orderId });
        return (b.LegalEntityId, new[] { b.CreatedBy, b.IssuedBy }.OfType<long>().Distinct().ToList());
    }
}

/// <summary>Supplier invoice and response as procurement staff see them on the order (ADR-075).</summary>
public sealed record OrderVendorResponseDto(string Response, DateOnly? PromisedDate, string? Note, long RespondedBy, DateTime RespondedAt);
public sealed record SupplierInvoiceDto(long Id, long? OrderId, string InvoiceNo, DateOnly InvoiceDate, decimal AmountBeforeTax, decimal VatAmount,
    decimal TotalAmount, long? DocumentId, string? VendorNote, string Status, long SubmittedBy, DateTime SubmittedAt, long? ReviewedBy, DateTime? ReviewedAt,
    string? ReviewReason, string RowVersion, string Source = "PORTAL", DateOnly? DueDate = null);
/// <param name="CanReview">The caller holds pur.invoice.review for the order's project.</param>
public sealed record OrderVendorActivity(OrderVendorResponseDto? Response, IReadOnlyList<SupplierInvoiceDto> Invoices, bool CanReview);

/// <summary>
/// Internal side of the vendor portal (ADR-075): the supplier's response and invoices on an order (pur.request.view, project scope) and the review
/// of a SUBMITTED invoice by holders of pur.invoice.review: ACCEPTED (documents in order) or REJECTED with a reason. A review is final. Accepting
/// only records that the paperwork is in order: no journal, no payable, no payment (BQ-140).
/// </summary>
public sealed class SupplierInvoiceService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, LandBase.Modules.Project.Contracts.IProjectAccess access,
    IAuditLog audit, IClock clock) : RepositoryBase(db)
{
    public async Task<OrderVendorActivity> ForOrderAsync(long orderId, CancellationToken ct = default)
    {
        permissions.Ensure(ProcurementPermissions.RequestView);
        var o = await FirstAsync<(long Id, long ProjectId)>("SELECT Id, ProjectId FROM pur.PurchaseOrder WHERE Id = @orderId AND IsDeleted = 0;", new { orderId });
        if (o == default || !(await access.ForPermissionAsync(ProcurementPermissions.RequestView, ct)).Allows(o.ProjectId))
            throw new NotFoundException("Đơn mua hàng", orderId);
        var response = await FirstAsync<OrderVendorResponseDto>("""
            SELECT Response, PromisedDate, Note, RespondedBy, RespondedAt FROM pur.VendorOrderResponse WHERE OrderId = @orderId AND IsDeleted = 0;
            """, new { orderId });
        var invoices = (await QueryAsync<SupplierInvoiceDto>(InvoiceSelect + " WHERE i.OrderId = @orderId AND i.IsDeleted = 0 ORDER BY i.Id DESC;",
            new { orderId })).ToList();
        var canReview = permissions.Has(ProcurementPermissions.InvoiceReview)
            && (await access.ForPermissionAsync(ProcurementPermissions.InvoiceReview, ct)).Allows(o.ProjectId);
        return new OrderVendorActivity(response, invoices, canReview);
    }

    public Task<SupplierInvoiceDto> AcceptAsync(long id, PurchaseActionRequest r, CancellationToken ct = default) => ReviewAsync(id, r, "ACCEPTED", ct);
    public Task<SupplierInvoiceDto> RejectAsync(long id, PurchaseActionRequest r, CancellationToken ct = default) => ReviewAsync(id, r, "REJECTED", ct);

    private async Task<SupplierInvoiceDto> ReviewAsync(long id, PurchaseActionRequest r, string to, CancellationToken ct)
    {
        permissions.Ensure(ProcurementPermissions.InvoiceReview);
        var rv = SupplierService.RowVersion(r.RowVersion);
        var reason = to == "REJECTED" ? Input.Reason(r.Reason) : Input.Optional(r.Reason, "reason", 1000);
        var inv = await LoadAsync(id, ct);
        if (inv.Status != "SUBMITTED") throw new BusinessRuleException("PUR_INVOICE_REVIEWED", "Hóa đơn đã được xem xét.");
        // ADR-097: an invoice recorded by staff is reviewed by someone else (four eyes on what becomes a payable).
        if (inv.Dto.Source == "INTERNAL" && inv.Dto.SubmittedBy == me.UserId)
            throw new BusinessRuleException("SOD_VIOLATION", "Người ghi nhận hóa đơn không tự xem xét (cần người thứ hai).");
        // ADR-097 / ADR-059: an accepted order invoice falls due the order's payment days after delivery (latest receipt; invoice date when none).
        var due = inv.Dto.DueDate;
        if (to == "ACCEPTED" && inv.OrderId is { } orderId)
        {
            var o = await FirstAsync<(short? Days, DateOnly? Delivered)>("""
                SELECT o.PaymentTermDays AS Days, (SELECT MAX(g.ReceivedDate) FROM pur.GoodsReceipt g WHERE g.OrderId = o.Id AND g.IsDeleted = 0) AS Delivered
                FROM pur.PurchaseOrder o WHERE o.Id = @orderId;
                """, new { orderId });
            due = (o.Delivered ?? inv.Dto.InvoiceDate).AddDays(o.Days ?? 0);
        }
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE pur.SupplierInvoice SET Status = @to, ReviewedBy = @UserId, ReviewedAt = @now, ReviewReason = @reason, DueDate = @due,
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'SUBMITTED' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { to, me.UserId, now = clock.UtcNow, reason, id, rv, due }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync(to == "ACCEPTED" ? "ACCEPT" : "REJECT", VendorPortal.InvoiceEntity, id, before: new { inv.Status },
                after: new { Status = to, reason, inv.InvoiceNo, inv.OrderId, DueDate = due }, legalEntityId: inv.LegalEntityId, ct: ct);
        }, ct: ct);
        return (await LoadAsync(id, ct)).Dto;
    }

    private const string InvoiceSelect = """
        SELECT i.Id, i.OrderId, i.InvoiceNo, i.InvoiceDate, i.AmountBeforeTax, i.VatAmount, i.TotalAmount, i.DocumentId, i.VendorNote, i.Status, i.SubmittedBy,
               i.SubmittedAt, i.ReviewedBy, i.ReviewedAt, i.ReviewReason, CONVERT(varchar(20), CAST(i.RowVersion AS bigint)) AS RowVersion, i.Source, i.DueDate
        FROM pur.SupplierInvoice i
        """;

    private async Task<(SupplierInvoiceDto Dto, long LegalEntityId, string Status, string InvoiceNo, long? OrderId)> LoadAsync(long id, CancellationToken ct)
    {
        var inv = await FirstAsync<SupplierInvoiceDto>(InvoiceSelect + " WHERE i.Id = @id AND i.IsDeleted = 0;", new { id });
        // An order invoice belongs to the order's project; a contract invoice (ADR-097) to its own.
        var o = inv is null ? default : await FirstAsync<(long ProjectId, long LegalEntityId)>("""
            SELECT COALESCE(o.ProjectId, i.ProjectId), i.LegalEntityId FROM pur.SupplierInvoice i LEFT JOIN pur.PurchaseOrder o ON o.Id = i.OrderId WHERE i.Id = @id;
            """, new { id });
        if (inv is null || !(await access.ForPermissionAsync(ProcurementPermissions.InvoiceReview, ct)).Allows(o.ProjectId))
            throw new NotFoundException("Hóa đơn nhà cung cấp", id);
        return (inv, o.LegalEntityId, inv.Status, inv.InvoiceNo, inv.OrderId);
    }
}
