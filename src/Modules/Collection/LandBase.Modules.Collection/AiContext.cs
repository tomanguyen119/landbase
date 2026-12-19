using LandBase.Platform.AI.Abstractions;

namespace LandBase.Modules.Collection;

/// <summary>AI context protocol (ADR-099): the payment schedule on screen with its installments (amounts due / paid / outstanding).</summary>
public sealed class PaymentScheduleContextResolver(PaymentScheduleService schedules) : AiContextResolver
{
    public override string EntityType => "col.PaymentSchedule";

    protected override async Task<AiToolResult> LoadAsync(long id, CancellationToken ct) =>
        new(AiContextSummary.Of(await schedules.GetScheduleAsync(id, ct)), DataClass.Confidential);
}
