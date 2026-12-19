using LandBase.Platform.AI.Abstractions;

namespace LandBase.Modules.Accounting;

/// <summary>AI context protocol (ADR-099): the journal entry on screen with its lines. The assistant never posts or reverses an entry.</summary>
public sealed class JournalEntryContextResolver(LedgerService ledger) : AiContextResolver
{
    public override string EntityType => "gl.JournalEntry";

    protected override async Task<AiToolResult> LoadAsync(long id, CancellationToken ct) =>
        new(AiContextSummary.Of(await ledger.GetEntryAsync(id, ct)), DataClass.Confidential);
}
