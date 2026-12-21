using LandBase.Modules.Accounting.Contracts;
using LandBase.Modules.Procurement.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Procurement;

/// <summary>An invoice recorded by staff (ADR-097): against an issued order of the supplier, or – without an order – a contractor contract of a project.</summary>
/// <param name="DueDate">Contract invoices only (the contract's payment term, typed by the recorder); an order invoice gets it from the order on acceptance.</param>
public sealed record InternalInvoiceInput(long? SupplierId, long? OrderId, string? ContractRef, long? ProjectId, string? CostCode, string? InvoiceNo,
    DateOnly? InvoiceDate, decimal? AmountBeforeTax, decimal? VatAmount, decimal? TotalAmount, DateOnly? DueDate, long? DocumentId, string? Note,
    long? PaymentCertificateId = null);

/// <summary>A supplier / contractor invoice in the AP list, with its live 3-way match.</summary>
public sealed record ApInvoiceDto(long Id, long LegalEntityId, long SupplierId, string SupplierName, string Source, long? OrderId, string? OrderNo, string? ContractRef,
    long? ProjectId, string? CostCode, string InvoiceNo, DateOnly InvoiceDate, DateOnly? DueDate, decimal AmountBeforeTax, decimal VatAmount, decimal TotalAmount,
    long? DocumentId, string Status, long SubmittedBy, DateTime SubmittedAt, long? ReviewedBy, DateTime? ReviewedAt, string? ReviewReason, string RowVersion,
    string MatchStatus, decimal MatchExcess, decimal? OrderedAmount, decimal? ReceivedAmount, decimal? InvoicedToDate, long? PaymentCertificateId = null);

/// <summary>
/// Payables of M15 (ADR-097). The supplier invoice (portal or recorded by staff) is the payable once ACCEPTED by a second person. 3-way match, before
/// VAT, per order: the invoices accepted on the order up to this one must not exceed what was ordered nor what was received by more than the
/// tenant's tolerance (FIN_PAYABLES; none = exact). Computed live (a later receipt can clear a mismatch); a MISMATCH invoice cannot be paid.
/// The due date of an order invoice = latest goods receipt of the order (or the invoice date when nothing was received) + the order's payment days
/// (ADR-059; empty = 0, pay on delivery).
/// </summary>
public sealed class PayablesService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access, IProjectDirectory projects,
    InvoiceMatcher matcher, IAuditLog audit, IClock clock) : RepositoryBase(db)
{
    public static readonly string[] Statuses = ["SUBMITTED", "ACCEPTED", "REJECTED"];

    public async Task<ApInvoiceDto> RecordAsync(InternalInvoiceInput r, CancellationToken ct = default)
    {
        permissions.Ensure(ProcurementPermissions.InvoiceRecord);
        var supplierId = Input.Required(r.SupplierId, "supplierId");
        var invoiceNo = Input.Text(r.InvoiceNo, "invoiceNo", 50).ToUpperInvariant();
        var date = Input.Required(r.InvoiceDate, "invoiceDate");
        if (date > clock.BusinessToday) throw ValidationException.For("invoiceDate", "Ngày hóa đơn không sau hôm nay.");
        var before = Money(r.AmountBeforeTax, "amountBeforeTax");
        var vat = Money(r.VatAmount, "vatAmount");
        var total = Money(r.TotalAmount, "totalAmount");
        if (before <= 0) throw ValidationException.For("amountBeforeTax", "Số tiền trước thuế phải > 0.");
        if (total != before + vat) throw ValidationException.For("totalAmount", "Tổng tiền phải bằng tiền trước thuế cộng thuế GTGT.");
        var note = Input.Optional(r.Note, "note", 1000);
        var supplier = await FirstAsync<(long LegalEntityId, string Status)>("SELECT LegalEntityId, Status FROM pur.Supplier WHERE Id = @supplierId AND IsDeleted = 0;",
            new { supplierId });
        if (supplier == default) throw new NotFoundException("Nhà cung cấp", supplierId);
        var scope = await access.ForPermissionAsync(ProcurementPermissions.InvoiceRecord, ct);

        long? projectId = null;
        string? contractRef = null, costCode = null;
        DateOnly? due = null;
        if (r.PaymentCertificateId is { } certId)
        {
            // ADR-118: an invoice of a registered contractor contract refers to an approved payment certificate and stays within its net amount.
            if (r.OrderId is not null) throw ValidationException.For("orderId", "Hóa đơn theo chứng nhận thanh toán không kèm đơn mua.");
            var cert = await FirstAsync<(string Status, long SupplierId, long ProjectId, string ContractNo, short? Days, decimal NetAmount, decimal Invoiced)>("""
                SELECT p.Status, c.SupplierId, c.ProjectId, c.ContractNo, c.PaymentTermDays, p.NetAmount,
                       ISNULL((SELECT SUM(i.AmountBeforeTax) FROM pur.SupplierInvoice i WHERE i.PaymentCertificateId = p.Id AND i.Status <> 'REJECTED' AND i.IsDeleted = 0), 0)
                FROM pur.PaymentCertificate p JOIN pur.ContractorContract c ON c.Id = p.ContractId
                WHERE p.Id = @certId AND p.IsDeleted = 0;
                """, new { certId });
            if (cert == default || !scope.Allows(cert.ProjectId)) throw new NotFoundException("Chứng nhận thanh toán", certId);
            if (cert.SupplierId != supplierId) throw ValidationException.For("paymentCertificateId", "Chứng nhận không phải của nhà thầu này.");
            if (cert.Status != "APPROVED") throw new BusinessRuleException("PUR_CERTIFICATE_NOT_APPROVED", "Chỉ ghi hóa đơn theo chứng nhận thanh toán đã duyệt.");
            if (!string.IsNullOrWhiteSpace(r.ContractRef) && !string.Equals(r.ContractRef.Trim(), cert.ContractNo, StringComparison.OrdinalIgnoreCase))
                throw ValidationException.For("contractRef", $"Chứng nhận thuộc hợp đồng {cert.ContractNo}.");
            if (cert.Invoiced + before > cert.NetAmount)
                throw new BusinessRuleException("PUR_OVER_CERTIFIED",
                    $"Hóa đơn vượt số được thanh toán của chứng nhận: còn {cert.NetAmount - cert.Invoiced:N0} đ (trước thuế).");
            contractRef = cert.ContractNo;
            projectId = cert.ProjectId;
            costCode = string.IsNullOrWhiteSpace(r.CostCode) ? null : Input.Code(r.CostCode, "costCode");
            due = r.DueDate ?? date.AddDays(cert.Days ?? 0);
            if (due < date) throw ValidationException.For("dueDate", "Hạn thanh toán không trước ngày hóa đơn.");
        }
        else if (r.OrderId is { } orderId)
        {
            var o = await FirstAsync<(long SupplierId, long ProjectId, string Status)>(
                "SELECT SupplierId, ProjectId, Status FROM pur.PurchaseOrder WHERE Id = @orderId AND IsDeleted = 0;", new { orderId });
            if (o == default || !scope.Allows(o.ProjectId)) throw new NotFoundException("Đơn mua hàng", orderId);
            if (o.SupplierId != supplierId) throw ValidationException.For("orderId", "Đơn mua không phải của nhà cung cấp này.");
            if (o.Status is "DRAFT" or "CANCELLED") throw new BusinessRuleException("PUR_INVOICE_ORDER", "Chỉ ghi hóa đơn cho đơn đã phát hành, chưa hủy.");
            if (r.DueDate is not null) throw ValidationException.For("dueDate", "Hóa đơn theo đơn mua lấy hạn thanh toán từ số ngày thanh toán của đơn.");
        }
        else
        {
            contractRef = Input.Text(r.ContractRef, "contractRef", 100);
            projectId = Input.Required(r.ProjectId, "projectId");
            var project = await projects.GetProjectAsync(projectId.Value, ct);
            if (project is null || !scope.Allows(projectId.Value)) throw new NotFoundException("Dự án", projectId.Value);
            if (project.LegalEntityId != supplier.LegalEntityId) throw ValidationException.For("projectId", "Dự án không thuộc pháp nhân của nhà cung cấp.");
            costCode = string.IsNullOrWhiteSpace(r.CostCode) ? null : Input.Code(r.CostCode, "costCode");
            due = r.DueDate ?? date;
            if (due < date) throw ValidationException.For("dueDate", "Hạn thanh toán không trước ngày hóa đơn.");
            // ADR-118: a contract registered in LandCore is paid through its approved payment certificates (acceptance first), never by reference only.
            if (await ScalarAsync<int>("""
                    SELECT COUNT(*) FROM pur.ContractorContract WHERE SupplierId = @supplierId AND ContractNo = @contractRef AND Status <> 'CANCELLED' AND IsDeleted = 0;
                    """, new { supplierId, contractRef }) > 0)
                throw new BusinessRuleException("PUR_CERTIFICATE_REQUIRED", "Hợp đồng nhà thầu đã đăng ký: ghi hóa đơn theo chứng nhận thanh toán đã duyệt.");
        }
        if (await ScalarAsync<int>("""
                SELECT COUNT(*) FROM pur.SupplierInvoice WHERE SupplierId = @supplierId AND InvoiceNo = @invoiceNo AND Status <> 'REJECTED' AND IsDeleted = 0;
                """, new { supplierId, invoiceNo }) > 0) throw Duplicate(invoiceNo);
        var id = await Db.InTransactionAsync(async () =>
        {
            long newId;
            try
            {
                newId = await ScalarAsync<long>("""
                    INSERT INTO pur.SupplierInvoice (TenantId, LegalEntityId, OrderId, SupplierId, InvoiceNo, InvoiceDate, AmountBeforeTax, VatAmount, TotalAmount,
                        DocumentId, VendorNote, Status, SubmittedBy, SubmittedAt, CreatedBy, Source, ProjectId, ContractRef, CostCode, DueDate, PaymentCertificateId)
                    VALUES (@TenantId, @LegalEntityId, @OrderId, @supplierId, @invoiceNo, @date, @before, @vat, @total, @DocumentId, @note, 'SUBMITTED', @UserId, @now,
                        @UserId, 'INTERNAL', @projectId, @contractRef, @costCode, @due, @PaymentCertificateId);
                    SELECT CAST(SCOPE_IDENTITY() AS bigint); -- no OUTPUT clause: the table has a trigger
                    """, new { me.TenantId, supplier.LegalEntityId, r.OrderId, supplierId, invoiceNo, date, before, vat, total, r.DocumentId, note, me.UserId,
                        now = clock.UtcNow, projectId, contractRef, costCode, due, r.PaymentCertificateId });
            }
            catch (SqlException e) when (e.Number is 2601 or 2627) { throw Duplicate(invoiceNo); }
            catch (SqlException e) when (e.Number == 51780)
            {
                throw new BusinessRuleException("PUR_OVER_CERTIFIED", "Hóa đơn vượt số được thanh toán của chứng nhận thanh toán đã duyệt.");
            }
            catch (SqlException e) when (e.Number == 51752)
            {
                throw new BusinessRuleException("PUR_INVOICE_ORDER", "Hóa đơn phải theo đơn đã phát hành của nhà cung cấp, hoặc hợp đồng của dự án cùng pháp nhân.");
            }
            await audit.WriteAsync("RECORD", VendorPortal.InvoiceEntity, newId, after: new { supplierId, r.OrderId, contractRef, projectId, invoiceNo, date, before, vat,
                total, due, r.PaymentCertificateId }, legalEntityId: supplier.LegalEntityId, ct: ct);
            return newId;
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<ApInvoiceDto> GetAsync(long id, CancellationToken ct = default)
    {
        var scope = await ListScopeAsync(ct);
        var row = (await LoadAsync(" WHERE i.Id = @id AND i.IsDeleted = 0", new { id })).FirstOrDefault();
        if (row is null || !scope.Allows(row.ProjectId ?? -1)) throw new NotFoundException("Hóa đơn nhà cung cấp", id);
        return row;
    }

    public async Task<IReadOnlyList<ApInvoiceDto>> ListAsync(string? status, long? supplierId, string? q, CancellationToken ct = default)
    {
        var scope = await ListScopeAsync(ct);
        var st = Input.OptionalOneOf(status, "status", Statuses);
        var rows = await LoadAsync("""
             WHERE i.IsDeleted = 0 AND (@st IS NULL OR i.Status = @st) AND (@supplierId IS NULL OR i.SupplierId = @supplierId)
               AND (@search IS NULL OR i.InvoiceNo LIKE @search OR s.SupplierName LIKE @search OR o.OrderNo LIKE @search OR i.ContractRef LIKE @search)
            """, new { st, supplierId, search = Like(q) });
        return rows.Where(x => scope.Allows(x.ProjectId ?? -1)).Take(500).ToList();
    }

    /// <summary>Recording or reviewing invoices lets one see them (project scope of either permission).</summary>
    private async Task<ProjectAccess> ListScopeAsync(CancellationToken ct)
    {
        var (rec, rev) = (permissions.Has(ProcurementPermissions.InvoiceRecord), permissions.Has(ProcurementPermissions.InvoiceReview));
        if (!rec && !rev) permissions.Ensure(ProcurementPermissions.InvoiceReview);
        var a = rec ? await access.ForPermissionAsync(ProcurementPermissions.InvoiceRecord, ct) : ProjectAccess.None;
        var b = rev ? await access.ForPermissionAsync(ProcurementPermissions.InvoiceReview, ct) : ProjectAccess.None;
        return new ProjectAccess(a.All || b.All, a.ProjectIds.Union(b.ProjectIds).ToHashSet());
    }

    private sealed record Row(long Id, long LegalEntityId, long SupplierId, string SupplierName, string Source, long? OrderId, string? OrderNo, string? ContractRef,
        long? ProjectId, string? CostCode, string InvoiceNo, DateOnly InvoiceDate, DateOnly? DueDate, decimal AmountBeforeTax, decimal VatAmount, decimal TotalAmount,
        long? DocumentId, string Status, long SubmittedBy, DateTime SubmittedAt, long? ReviewedBy, DateTime? ReviewedAt, string? ReviewReason, string RowVersion,
        long? PaymentCertificateId);

    private async Task<IReadOnlyList<ApInvoiceDto>> LoadAsync(string where, object args)
    {
        var rows = (await QueryAsync<Row>("""
            SELECT TOP (2000) i.Id, i.LegalEntityId, i.SupplierId, s.SupplierName, i.Source, i.OrderId, o.OrderNo, i.ContractRef,
                   COALESCE(o.ProjectId, i.ProjectId) AS ProjectId,
                   COALESCE(i.CostCode, (SELECT CASE WHEN COUNT(DISTINCT l.CostCode) = 1 AND COUNT(*) = COUNT(l.CostCode) THEN MAX(l.CostCode) END
                                         FROM pur.PurchaseOrderLine l WHERE l.OrderId = i.OrderId)) AS CostCode,
                   i.InvoiceNo, i.InvoiceDate, i.DueDate, i.AmountBeforeTax, i.VatAmount, i.TotalAmount, i.DocumentId, i.Status, i.SubmittedBy, i.SubmittedAt,
                   i.ReviewedBy, i.ReviewedAt, i.ReviewReason, CONVERT(varchar(20), CAST(i.RowVersion AS bigint)) AS RowVersion, i.PaymentCertificateId
            FROM pur.SupplierInvoice i JOIN pur.Supplier s ON s.Id = i.SupplierId LEFT JOIN pur.PurchaseOrder o ON o.Id = i.OrderId
            """ + where + " ORDER BY i.Id DESC;", args)).ToList();
        var match = await matcher.MatchAsync(rows.Select(r => (r.Id, r.OrderId, r.AmountBeforeTax, r.Status)).ToList());
        return rows.Select(r =>
        {
            var m = match[r.Id];
            return new ApInvoiceDto(r.Id, r.LegalEntityId, r.SupplierId, r.SupplierName, r.Source, r.OrderId, r.OrderNo, r.ContractRef, r.ProjectId, r.CostCode,
                r.InvoiceNo, r.InvoiceDate, r.DueDate, r.AmountBeforeTax, r.VatAmount, r.TotalAmount, r.DocumentId, r.Status, r.SubmittedBy, r.SubmittedAt,
                r.ReviewedBy, r.ReviewedAt, r.ReviewReason, r.RowVersion, m.Status, m.Excess, m.Ordered, m.Received, m.Invoiced, r.PaymentCertificateId);
        }).ToList();
    }

    private static decimal Money(decimal? value, string field)
    {
        var v = Input.Required(value, field);
        if (v < 0 || v != decimal.Truncate(v)) throw ValidationException.For(field, "Số tiền theo đồng, không âm, không lẻ.");
        return v;
    }

    private static ConflictException Duplicate(string invoiceNo) =>
        new($"Hóa đơn số {invoiceNo} của nhà cung cấp này đã được ghi nhận (đang chờ xem xét hoặc đã chấp nhận).", "PUR_INVOICE_DUPLICATE");
}

/// <summary>Live 3-way match of supplier invoices (ADR-097), see <see cref="PayablesService"/>.</summary>
public sealed class InvoiceMatcher(IDbSession db, ITenantSettings settings) : RepositoryBase(db)
{
    public sealed record Match(string Status, decimal Excess, decimal? Ordered, decimal? Received, decimal? Invoiced);

    /// <summary>
    /// 3-way match of each invoice (before VAT). For an order invoice: invoiced to date = invoices of the order ACCEPTED with a lower id + this one
    /// (a rejected invoice counts nothing); excess = invoiced to date − min(ordered, received); within the tolerance ⇒ WITHIN_TOLERANCE.
    /// </summary>
    public async Task<IReadOnlyDictionary<long, Match>> MatchAsync(IReadOnlyList<(long Id, long? OrderId, decimal AmountBeforeTax, string Status)> invoices)
    {
        var result = new Dictionary<long, Match>();
        var orderIds = invoices.Where(i => i.OrderId is not null).Select(i => i.OrderId!.Value).Distinct().ToArray();
        var tolerance = PayablesSettings.Read(await settings.GetAsync(PayablesSettings.Key));
        var orders = orderIds.Length == 0 ? new Dictionary<long, (decimal Ordered, decimal Received)>()
            : (await QueryAsync<(long Id, decimal Ordered, decimal Received)>("""
                SELECT o.Id, o.SubTotal AS Ordered, ISNULL((SELECT SUM(ROUND(l.ReceivedQuantity * l.UnitPrice, 0)) FROM pur.PurchaseOrderLine l WHERE l.OrderId = o.Id), 0)
                FROM pur.PurchaseOrder o WHERE o.Id IN @orderIds;
                """, new { orderIds })).ToDictionary(x => x.Id, x => (x.Ordered, x.Received));
        var accepted = orderIds.Length == 0 ? [] : (await QueryAsync<(long Id, long OrderId, decimal AmountBeforeTax)>("""
            SELECT Id, OrderId, AmountBeforeTax FROM pur.SupplierInvoice WHERE OrderId IN @orderIds AND Status = 'ACCEPTED' AND IsDeleted = 0;
            """, new { orderIds })).ToList();
        foreach (var i in invoices)
        {
            if (i.OrderId is not { } orderId) { result[i.Id] = new Match("NO_PO", 0, null, null, null); continue; }
            if (i.Status == "REJECTED") { result[i.Id] = new Match("REJECTED", 0, null, null, null); continue; }
            var (ordered, received) = orders[orderId];
            var invoiced = accepted.Where(a => a.OrderId == orderId && a.Id < i.Id).Sum(a => a.AmountBeforeTax) + i.AmountBeforeTax;
            var basis = Math.Min(ordered, received);
            var excess = Math.Max(0, invoiced - basis);
            var status = excess == 0 ? "MATCHED" : excess <= tolerance.Allowed(basis) ? "WITHIN_TOLERANCE" : "MISMATCH";
            result[i.Id] = new Match(status, excess, ordered, received, invoiced);
        }
        return result;
    }

}

/// <summary><see cref="IPayables"/> for M17 (ADR-097).</summary>
internal sealed class Payables(IDbSession db, InvoiceMatcher matcher) : RepositoryBase(db), IPayables
{
    public async Task<IReadOnlyList<PayableInvoice>> AcceptedAsync(long legalEntityId, long? supplierId = null, IReadOnlyCollection<long>? ids = null,
        CancellationToken ct = default)
    {
        var rows = (await QueryAsync<(long Id, long LegalEntityId, long SupplierId, string SupplierName, string InvoiceNo, DateOnly InvoiceDate, DateOnly? DueDate,
            decimal AmountBeforeTax, decimal VatAmount, decimal TotalAmount, long? OrderId, string? OrderNo, string? ContractRef, long? ProjectId, string? CostCode,
            string Source)>("""
            SELECT i.Id, i.LegalEntityId, i.SupplierId, s.SupplierName, i.InvoiceNo, i.InvoiceDate, i.DueDate, i.AmountBeforeTax, i.VatAmount, i.TotalAmount,
                   i.OrderId, o.OrderNo, i.ContractRef, COALESCE(o.ProjectId, i.ProjectId) AS ProjectId,
                   COALESCE(i.CostCode, (SELECT CASE WHEN COUNT(DISTINCT l.CostCode) = 1 AND COUNT(*) = COUNT(l.CostCode) THEN MAX(l.CostCode) END
                                         FROM pur.PurchaseOrderLine l WHERE l.OrderId = i.OrderId)) AS CostCode, i.Source
            FROM pur.SupplierInvoice i JOIN pur.Supplier s ON s.Id = i.SupplierId LEFT JOIN pur.PurchaseOrder o ON o.Id = i.OrderId
            WHERE i.LegalEntityId = @legalEntityId AND i.Status = 'ACCEPTED' AND i.IsDeleted = 0 AND (@supplierId IS NULL OR i.SupplierId = @supplierId)
              AND (@any = 0 OR i.Id IN @ids)
            ORDER BY i.InvoiceDate, i.Id;
            """, new { legalEntityId, supplierId, any = ids is { Count: > 0 } ? 1 : 0, ids = (ids ?? []).DefaultIfEmpty(-1).ToArray() })).ToList();
        var match = await matcher.MatchAsync(rows.Select(r => (r.Id, r.OrderId, r.AmountBeforeTax, "ACCEPTED")).ToList());
        return rows.Select(r => new PayableInvoice(r.Id, r.LegalEntityId, r.SupplierId, r.SupplierName, r.InvoiceNo, r.InvoiceDate, r.DueDate, r.AmountBeforeTax,
            r.VatAmount, r.TotalAmount, r.OrderId, r.OrderNo, r.ContractRef, r.ProjectId, r.CostCode, r.Source, match[r.Id].Status, match[r.Id].Excess)).ToList();
    }

    public Task<SupplierPayee?> SupplierAsync(long supplierId, CancellationToken ct = default) =>
        FirstAsync<SupplierPayee>("""
            SELECT s.Id, s.LegalEntityId, s.SupplierCode, s.SupplierName, s.Status, s.BankName, s.BankAccountNo, s.BankAccountName,
                   CAST(CASE WHEN EXISTS (SELECT 1 FROM pur.SupplierBankChange c WHERE c.SupplierId = s.Id AND c.Status = 'PENDING' AND c.IsDeleted = 0)
                        THEN 1 ELSE 0 END AS bit) AS BankChangePending
            FROM pur.Supplier s WHERE s.Id = @supplierId AND s.IsDeleted = 0;
            """, new { supplierId });
}

/// <summary>Accepted supplier / contractor invoices for automatic journal drafts (ADR-097): the invoice total (VAT included) on the invoice date;
/// splitting VAT is done by the accountant on the draft (ADR-041 drafts are adjustable).</summary>
internal sealed class SupplierInvoicePostingSource(IDbSession db) : RepositoryBase(db), IPostingSource
{
    public string SourceType => PostingSourceTypes.SupplierInvoice;

    public async Task<IReadOnlyList<PostingCandidate>> ListAsync(long legalEntityId, DateOnly from, DateOnly to, CancellationToken ct = default) =>
        (await QueryAsync<(long Id, string InvoiceNo, string SupplierName, DateOnly InvoiceDate, decimal TotalAmount, long? ProjectId)>("""
            SELECT i.Id, i.InvoiceNo, s.SupplierName, i.InvoiceDate, i.TotalAmount, COALESCE(o.ProjectId, i.ProjectId) AS ProjectId
            FROM pur.SupplierInvoice i JOIN pur.Supplier s ON s.Id = i.SupplierId LEFT JOIN pur.PurchaseOrder o ON o.Id = i.OrderId
            WHERE i.LegalEntityId = @legalEntityId AND i.Status = 'ACCEPTED' AND i.IsDeleted = 0 AND i.InvoiceDate BETWEEN @from AND @to;
            """, new { legalEntityId, from, to }))
        .Select(r => new PostingCandidate(SourceType, r.Id, r.InvoiceNo, null, r.InvoiceDate, r.TotalAmount, r.ProjectId,
            $"Hóa đơn {r.InvoiceNo} của {r.SupplierName}"))
        .ToList();
}
