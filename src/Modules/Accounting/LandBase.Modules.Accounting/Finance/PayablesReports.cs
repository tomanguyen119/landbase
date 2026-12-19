using System.Text.Json;
using LandBase.Modules.Accounting.Contracts;
using LandBase.Modules.Procurement.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Accounting.Finance;

/// <summary>An accepted supplier invoice with what is paid (payments PAID), reserved (live payment requests) and still open.</summary>
public sealed record OpenInvoiceDto(long Id, long LegalEntityId, long SupplierId, string SupplierName, string InvoiceNo, DateOnly InvoiceDate, DateOnly? DueDate,
    decimal TotalAmount, decimal Paid, decimal Reserved, decimal Outstanding, int? DaysOverdue, string Bucket, string? OrderNo, string? ContractRef,
    long? ProjectId, string? CostCode, string MatchStatus, decimal MatchExcess);
public sealed record AgingRowDto(long SupplierId, string SupplierName, IReadOnlyDictionary<string, decimal> Buckets, decimal Total, int InvoiceCount);
public sealed record ApAgingDto(DateOnly AsOf, IReadOnlyList<string> Buckets, IReadOnlyList<AgingRowDto> Rows, IReadOnlyDictionary<string, decimal> Totals,
    decimal Total);
public sealed record SupplierLedgerLine(DateOnly Date, string Kind, long DocumentId, string DocumentNo, string? Description, decimal Increase, decimal Decrease,
    decimal Balance);
public sealed record SupplierLedgerDto(long SupplierId, string SupplierName, DateOnly From, DateOnly To, decimal OpeningBalance, decimal TotalIncrease,
    decimal TotalDecrease, decimal ClosingBalance, IReadOnlyList<SupplierLedgerLine> Lines);

/// <summary>
/// Payables reports (ADR-097): open invoices, AP aging and the supplier ledger. Age counts from the invoice due date; the bucket thresholds are the
/// same tenant setting as receivables (RPT_AGING_BUCKETS, default 30 / 60 / 90 / 180 days – chief accountant to confirm). The supplier ledger is
/// the payable as the system knows it (accepted invoices − payments + reversals); it is not the general ledger.
/// </summary>
public sealed class PayablesReportService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IPayables payables, ITenantSettings settings,
    IClock clock) : RepositoryBase(db)
{
    public static readonly int[] DefaultThresholds = [30, 60, 90, 180];

    public async Task<IReadOnlyList<OpenInvoiceDto>> OpenInvoicesAsync(long? legalEntityId, long? supplierId, DateOnly? asOf, CancellationToken ct = default)
    {
        permissions.Ensure(FinancePermissions.PayableView);
        var day = asOf ?? clock.BusinessToday;
        var thresholds = await ThresholdsAsync(ct);
        var list = new List<OpenInvoiceDto>();
        foreach (var le in Entities(legalEntityId))
            list.AddRange(await OpenOfAsync(le, supplierId, day, thresholds, ct));
        return list.OrderBy(x => x.DueDate ?? DateOnly.MaxValue).ThenBy(x => x.Id).ToList();
    }

    public async Task<ApAgingDto> AgingAsync(long? legalEntityId, DateOnly? asOf, CancellationToken ct = default)
    {
        permissions.Ensure(FinancePermissions.PayableView);
        var day = asOf ?? clock.BusinessToday;
        var thresholds = await ThresholdsAsync(ct);
        var codes = Codes(thresholds);
        var open = new List<OpenInvoiceDto>();
        foreach (var le in Entities(legalEntityId)) open.AddRange(await OpenOfAsync(le, null, day, thresholds, ct));
        var rows = open.GroupBy(x => (x.SupplierId, x.SupplierName)).Select(g => new AgingRowDto(g.Key.SupplierId, g.Key.SupplierName,
                codes.ToDictionary(c => c, c => g.Where(x => x.Bucket == c).Sum(x => x.Outstanding)), g.Sum(x => x.Outstanding), g.Count()))
            .OrderByDescending(r => r.Total).ToList();
        return new ApAgingDto(day, codes, rows, codes.ToDictionary(c => c, c => open.Where(x => x.Bucket == c).Sum(x => x.Outstanding)),
            open.Sum(x => x.Outstanding));
    }

    public async Task<SupplierLedgerDto> SupplierLedgerAsync(long supplierId, DateOnly? from, DateOnly? to, CancellationToken ct = default)
    {
        permissions.Ensure(FinancePermissions.PayableView);
        var supplier = await payables.SupplierAsync(supplierId, ct) ?? throw new NotFoundException("Nhà cung cấp", supplierId);
        FinanceInput.LegalEntity(me, supplier.LegalEntityId);
        var end = to ?? clock.BusinessToday;
        var start = from ?? new DateOnly(end.Year, 1, 1);
        if (start > end) throw ValidationException.For("from", "Từ ngày phải trước đến ngày.");

        var moves = new List<SupplierLedgerLine>();
        foreach (var i in await payables.AcceptedAsync(supplier.LegalEntityId, supplierId, null, ct))
            moves.Add(new SupplierLedgerLine(i.InvoiceDate, "INVOICE", i.Id, i.InvoiceNo, i.OrderNo ?? i.ContractRef, i.TotalAmount, 0, 0));
        var payments = await QueryAsync<(long Id, string PaymentNo, DateOnly PaymentDate, decimal Amount, string Status, DateTime? ReversedAt, string RequestNo)>("""
            SELECT p.Id, p.PaymentNo, p.PaymentDate, p.Amount, p.Status, p.ReversedAt, r.RequestNo
            FROM fin.Payment p JOIN fin.PaymentRequest r ON r.Id = p.RequestId
            WHERE r.SupplierId = @supplierId AND r.PayeeType = 'SUPPLIER' AND p.IsDeleted = 0;
            """, new { supplierId });
        foreach (var p in payments)
        {
            moves.Add(new SupplierLedgerLine(p.PaymentDate, "PAYMENT", p.Id, p.PaymentNo, p.RequestNo, 0, p.Amount, 0));
            if (p.Status == "REVERSED" && p.ReversedAt is { } at)
                moves.Add(new SupplierLedgerLine(DateOnly.FromDateTime(at.AddHours(7)), "PAYMENT_REVERSAL", p.Id, p.PaymentNo, "Đảo phiếu chi", p.Amount, 0, 0));
        }
        var opening = moves.Where(m => m.Date < start).Sum(m => m.Increase - m.Decrease);
        var balance = opening;
        var lines = moves.Where(m => m.Date >= start && m.Date <= end).OrderBy(m => m.Date).ThenBy(m => m.Kind == "INVOICE" ? 0 : 1).ThenBy(m => m.DocumentId)
            .Select(m => m with { Balance = balance += m.Increase - m.Decrease }).ToList();
        return new SupplierLedgerDto(supplierId, supplier.SupplierName, start, end, opening, lines.Sum(l => l.Increase), lines.Sum(l => l.Decrease), balance, lines);
    }

    // ------------------------------------------------------------------ helpers

    private IEnumerable<long> Entities(long? legalEntityId) =>
        legalEntityId is { } le ? [FinanceInput.LegalEntity(me, le)] : me.LegalEntityIds;

    private async Task<List<OpenInvoiceDto>> OpenOfAsync(long le, long? supplierId, DateOnly day, IReadOnlyList<int> thresholds, CancellationToken ct)
    {
        var invoices = (await payables.AcceptedAsync(le, supplierId, null, ct)).Where(i => i.InvoiceDate <= day).ToList();
        if (invoices.Count == 0) return [];
        var ids = invoices.Select(i => i.Id).ToArray();
        var alloc = (await QueryAsync<(long InvoiceId, decimal Paid, decimal Reserved)>("""
            SELECT a.InvoiceId,
                   ISNULL(SUM(CASE WHEN r.Status = 'PAID' AND p.PaymentDate <= @day THEN a.Amount END), 0) AS Paid,
                   ISNULL(SUM(CASE WHEN r.Status IN ('DRAFT','PENDING_APPROVAL','APPROVED') THEN a.Amount END), 0) AS Reserved
            FROM fin.PaymentAllocation a
            JOIN fin.PaymentRequest r ON r.Id = a.RequestId AND r.IsDeleted = 0
            LEFT JOIN fin.Payment p ON p.RequestId = r.Id AND p.Status = 'PAID' AND p.IsDeleted = 0
            WHERE a.InvoiceId IN @ids
            GROUP BY a.InvoiceId;
            """, new { ids, day })).ToDictionary(x => x.InvoiceId);
        return invoices.Select(i =>
        {
            var a = alloc.GetValueOrDefault(i.Id);
            var outstanding = i.TotalAmount - a.Paid;
            int? overdue = i.DueDate is { } due ? day.DayNumber - due.DayNumber : null;
            return new OpenInvoiceDto(i.Id, i.LegalEntityId, i.SupplierId, i.SupplierName, i.InvoiceNo, i.InvoiceDate, i.DueDate, i.TotalAmount, a.Paid, a.Reserved,
                outstanding, overdue, Bucket(overdue, thresholds), i.OrderNo, i.ContractRef, i.ProjectId, i.CostCode, i.MatchStatus, i.MatchExcess);
        }).Where(x => x.Outstanding > 0).ToList();
    }

    private async Task<IReadOnlyList<int>> ThresholdsAsync(CancellationToken ct)
    {
        var json = await settings.GetAsync(TenantSettingKeys.AgingBuckets, ct);
        if (json is null) return DefaultThresholds;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var t = doc.RootElement.GetProperty("thresholds").EnumerateArray().Select(e => e.GetInt32()).ToArray();
            return t.Length is > 0 and <= 8 && t.Zip(t.Skip(1)).All(p => p.First < p.Second) && t[0] >= 1 ? t : DefaultThresholds;
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return DefaultThresholds;
        }
    }

    /// <summary>Same codes as receivable aging: NOT_DUE, D0_30, D31_60, …, D181_PLUS, NO_DUE_DATE.</summary>
    public static IReadOnlyList<string> Codes(IReadOnlyList<int> t)
    {
        var codes = new List<string> { "NOT_DUE" };
        for (var i = 0; i < t.Count; i++) codes.Add($"D{(i == 0 ? 0 : t[i - 1] + 1)}_{t[i]}");
        codes.Add($"D{t[^1] + 1}_PLUS");
        codes.Add("NO_DUE_DATE");
        return codes;
    }

    public static string Bucket(int? daysOverdue, IReadOnlyList<int> t)
    {
        if (daysOverdue is not { } d) return "NO_DUE_DATE";
        if (d <= 0) return "NOT_DUE";
        for (var i = 0; i < t.Count; i++)
            if (d <= t[i]) return $"D{(i == 0 ? 0 : t[i - 1] + 1)}_{t[i]}";
        return $"D{t[^1] + 1}_PLUS";
    }
}
