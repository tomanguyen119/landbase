using LandBase.Platform.AI.Abstractions;

namespace LandBase.Modules.Crm;

// AI context protocol (ADR-029 / ADR-099): CRM records on screen, under the requester's permissions and project scope. Identity papers,
// contact points, birth date and tax code are never handed to the model (they stay on the CRM screens behind crm.customer.pii.view).

public sealed class CustomerContextResolver(CustomerService customers) : AiContextResolver
{
    public override string EntityType => "crm.Customer";

    protected override async Task<AiToolResult> LoadAsync(long id, CancellationToken ct) =>
        new(AiContextSummary.Of(await customers.GetAsync(id, ct), "identities", "contactPoints", "dateOfBirthMasked", "taxCode"), DataClass.Confidential);
}

public sealed class LeadContextResolver(LeadService leads) : AiContextResolver
{
    public override string EntityType => "crm.Lead";

    protected override async Task<AiToolResult> LoadAsync(long id, CancellationToken ct) =>
        new(AiContextSummary.Of(await leads.GetAsync(id, ct), "phoneMasked", "emailMasked", "utm", "externalRef"), DataClass.Confidential);
}

public sealed class OpportunityContextResolver(LeadService leads) : AiContextResolver
{
    public override string EntityType => "crm.Opportunity";

    protected override async Task<AiToolResult> LoadAsync(long id, CancellationToken ct) =>
        new(AiContextSummary.Of(await leads.GetOpportunityAsync(id, ct)), DataClass.Confidential);
}
