using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Collection;

/// <summary>
/// System fields the formula engine may read from M12 (ADR-094, BQ-197): the money the customer has paid on the deal (deposit + principal,
/// before and after the contract, VAT included) as of the formula's calculation date – so a price formula of a payment method can grant its
/// discount on the unpaid part only, e.g. GIA_MOI = DA_THU + (GIA_CU − DA_THU) × (1 − TY_LE_CK). Allocations of confirmed receipts received on
/// or before that date count (reversals negative); waivers and other components do not. Callers pass EntityRefs {"TRANSACTION": id}. Reads go
/// through the caller's row-level security; the list is fixed here.
/// </summary>
internal sealed class CollectionFormulaFields(IDbSession db, IClock clock) : RepositoryBase(db), IFormulaFieldSource
{
    public const string Transaction = "TRANSACTION";
    public const string CollectedToDate = $"{Transaction}.COLLECTED_TO_DATE";

    public IReadOnlyList<FormulaSystemField> Fields { get; } =
    [
        new(CollectedToDate, Transaction, "Giao dịch: số tiền khách đã thanh toán (cọc + gốc, gồm VAT) đến ngày tính", "DECIMAL", "VND", "M12"),
    ];

    public Task<IReadOnlyDictionary<string, object?>> ResolveAsync(string entityType, long entityId, IReadOnlyCollection<string> keys,
        CancellationToken ct = default) => ResolveAsync(entityType, entityId, keys, clock.BusinessToday, ct);

    public async Task<IReadOnlyDictionary<string, object?>> ResolveAsync(string entityType, long entityId, IReadOnlyCollection<string> keys, DateOnly asOf,
        CancellationToken ct = default)
    {
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (entityType != Transaction || !keys.Contains(CollectedToDate)) return result;
        result[CollectedToDate] = await ScalarAsync<decimal>("""
            SELECT ISNULL(SUM(a.Amount), 0)
            FROM col.InstallmentAllocation a
            JOIN col.Installment i ON i.Id = a.InstallmentId
            JOIN pay.ReceiptVoucher r ON r.Id = a.ReceiptVoucherId
            WHERE a.TransactionId = @entityId AND a.IsDeleted = 0 AND i.Component IN ('DEPOSIT', 'PRINCIPAL') AND r.ReceivedDate <= @asOf;
            """, new { entityId, asOf });
        return result;
    }
}
