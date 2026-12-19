using LandBase.Platform.AI.Abstractions;

namespace LandBase.Modules.Sales;

// AI context protocol (ADR-029 / ADR-099): the deal / quotation on screen. Parties (customers' personal data) and the raw calculator
// input are not handed to the model; amounts come from the stored quotation (the assistant never re-prices).

public sealed class TransactionContextResolver(TransactionService transactions) : AiContextResolver
{
    public override string EntityType => "sal.Transaction";

    protected override async Task<AiToolResult> LoadAsync(long id, CancellationToken ct) =>
        new(AiContextSummary.Of(await transactions.GetAsync(id, ct), "parties", "customerName"), DataClass.Confidential);
}

public sealed class QuotationContextResolver(QuotationService quotations) : AiContextResolver
{
    public override string EntityType => "sal.Quotation";

    protected override async Task<AiToolResult> LoadAsync(long id, CancellationToken ct) =>
        new(AiContextSummary.Of(await quotations.GetAsync(id, ct), "input", "ruleVersions", "customerName", "acceptanceEvidenceDocumentId"),
            DataClass.Confidential);
}
