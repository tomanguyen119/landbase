using LandBase.Platform.AI.Abstractions;

namespace LandBase.Modules.Handover;

// AI context protocol (ADR-099): the handover item / plan on screen. The assistant never marks a unit as handed over.

public sealed class HandoverItemContextResolver(HandoverService items) : AiContextResolver
{
    public override string EntityType => "hdo.HandoverItem";

    protected override async Task<AiToolResult> LoadAsync(long id, CancellationToken ct) =>
        new(AiContextSummary.Of(await items.GetAsync(id, ct), "noticeDocumentId", "minutes", "createdBy", "completedBy"), DataClass.Confidential);
}

public sealed class HandoverPlanContextResolver(PlanService plans) : AiContextResolver
{
    public override string EntityType => "hdo.HandoverPlan";

    protected override async Task<AiToolResult> LoadAsync(long id, CancellationToken ct) =>
        new(AiContextSummary.Of(await plans.GetAsync(id, ct)), DataClass.Internal);
}
