using LandBase.Modules.Sales.Contracts;
using LandBase.SharedKernel;

namespace LandBase.Modules.Sales;

/// <summary>
/// Direct deposit offer (LD-060 gap G-C, LD-002): a business that does not use holds (SAL_SALES_FLOW.skipHold = true) offers a deposit on an
/// AVAILABLE unit from an issued reference quotation of the customer. Price and promotions come from that quotation (checked and computed again).
/// </summary>
/// <param name="QuotationId">An ISSUED reference quotation (no transaction yet) for the unit and the customer; it is accepted with the offer.</param>
public sealed record DirectDepositRequest(long? QuotationId, string? AcceptanceChannel, long? EvidenceDocumentId, long? OpportunityId, decimal? Amount,
    DateOnly? DueDate, DateOnly? SignContractBy, string? Note);

public sealed partial class DepositService
{
    /// <summary>
    /// POST /sal/deposits/direct. The same checks as a hold followed by a deposit – unit AVAILABLE, customer active / not protected for someone else /
    /// foreign-ownership rule, consent, active price, SAL_DEPOSIT_POLICY (cap, minimum, deadlines, identity on file), the sales gate (≥ HOLD for the
    /// hold, ≥ DEPOSIT for the booking, both checked by M06 and never skipped) – and the same permissions (deposit, hold, quotation acceptance). One
    /// database transaction writes: the transaction (HOLD) with a zero-duration hold already CONVERTED, the quotation ACCEPTED on it, then the
    /// deposit (PENDING_PAYMENT) and the transaction / property HOLD → BOOKED. The status history therefore reads HOLD → BOOKED as in the standard
    /// flow. Without skipHold: SAL_HOLD_REQUIRED. The agency channel is not offered here (a reference quotation is priced for the direct channel).
    /// </summary>
    public async Task<DepositDto> CreateDirectAsync(DirectDepositRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.DepositCreate);
        permissions.Ensure(SalesPermissions.Hold);
        permissions.Ensure(SalesPermissions.QuotationAccept);
        var quotationId = r.QuotationId ?? throw ValidationException.For("quotationId", "Bắt buộc.");
        var channel = Input.OneOf(r.AcceptanceChannel, "acceptanceChannel", SalesStatus.AcceptChannels);
        var amount = r.Amount ?? throw ValidationException.For("amount", "Bắt buộc.");
        var due = r.DueDate ?? throw ValidationException.For("dueDate", "Bắt buộc.");
        var signBy = r.SignContractBy ?? throw ValidationException.For("signContractBy", "Bắt buộc.");
        var note = Input.Optional(r.Note, "note", 1000);
        if (r.OpportunityId is < 1) throw ValidationException.For("opportunityId", "Không hợp lệ.");

        var quote = await quotations.PrepareDirectAcceptAsync(quotationId, ct);
        var customerId = quote.Row.CustomerId!.Value;
        var plan = await transactions.PrepareHoldAsync(quote.Row.PropertyId, customerId, SalesPermissions.DepositCreate, ct, direct: true);
        await transactions.EnsureCustomerCanTransactAsync(customerId, null, ct);   // LD-006: no hold step here, so the protection check runs on this path
        if (plan.PriceLineId != quote.Row.PriceListLineId)
            throw new BusinessRuleException("SAL_QUOTATION_STALE_PRICE", "Bảng giá của căn đã đổi sau khi phát hành báo giá – lập báo giá mới.");
        if (r.OpportunityId is { } oppId) await transactions.CheckOpportunityAsync(oppId, customerId, plan.Property.ProjectId, ct);
        var price = new QuotedPrice(quote.Row.NetPriceExVat, quote.Row.VatAmount, quote.Row.TotalPrice);
        var (rule, policy) = await CheckPolicyAsync(plan.Property.LegalEntityId, plan.Property.ProjectId, customerId, amount, due, signBy, price, ct);
        // LD-060: the same SAL.DEPOSIT.CREATE as the standard path (no transaction yet: the evaluation is linked to the reference quotation).
        var decision = await EvaluateRulesAsync(plan.Property.LegalEntityId, plan.Property.ProjectId, plan.Property.Id, amount, quotationId,
            QuotationService.Entity, quotationId, ct);

        var id = await TransactionService.MapHoldConflicts(() => Db.InTransactionAsync(async () =>
        {
            var now = clock.UtcNow;
            var (txId, _, _) = await transactions.PlaceHoldInTransactionAsync(plan, r.OpportunityId, note, null, null, ct);
            await quotations.AcceptDirectInTransactionAsync(quote, txId, channel, r.EvidenceDocumentId, ct);
            var t = await transactions.LoadAsync(txId, null, ct);
            var newId = await BookAsync(t, quotationId, amount, due, signBy, note, rule, policy, price, now, ct);
            await ruleGate.RecordAsync(decision, Entity, newId, t.LegalEntityId, ct);
            return newId;
        }, ct: ct));
        return await GetAsync(id, ct);
    }
}
