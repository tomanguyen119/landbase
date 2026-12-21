using System.Text.Json;
using LandBase.Modules.Contract.Contracts;
using LandBase.Modules.Crm.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.Crm;

/// <summary>
/// LD-007 (b): consumes the outbox event <see cref="ContractSigned"/> of M11 and closes the opportunity of the signed deal as WON
/// (StageBeforeClose kept for reopen, CloseNote "CONTRACT_SIGNED …", audit CLOSE_WON with reason CONTRACT_SIGNED, OpportunityStageChanged).
/// Only a signed contract wins an opportunity: holds and deposits move it to HOLD / DEPOSIT (<see cref="OpportunityDeals"/>) and never to WON.
/// Idempotent: the dispatcher's inbox runs it once per event, and an opportunity already closed (WON by an earlier contract – the first signed
/// contract wins –, LOST, or reopened by a person and closed again) is left as it is. CRM_OPPORTUNITY_AUTO_WON {enabled:false} switches it off.
/// Runs in the Worker (system data context of the event's tenant); a WON opportunity is never moved back when the contract ends (LD-007).
/// </summary>
public sealed class OpportunityWonOnContractSigned(IDbSession db, IDataContextAccessor ctx, IBusinessRules rules, IAuditLog audit, IOutbox outbox,
    IClock clock) : RepositoryBase(db), IIntegrationEventHandler
{
    public const string HandlerName = "crm.opportunity-won-on-contract-signed";
    public const string Reason = "CONTRACT_SIGNED";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string[] OpenStages = LeadService.OpenStages;

    public string Name => HandlerName;

    public bool CanHandle(string eventType, int eventVersion) => eventType == "Contract.Signed" && eventVersion == 1;

    public async Task HandleAsync(OutboxEnvelope envelope, CancellationToken ct)
    {
        var e = JsonSerializer.Deserialize<ContractSigned>(envelope.PayloadJson, Json)
                ?? throw new InvalidOperationException("Contract.Signed without a payload.");
        await WinAsync(e.TransactionId, e.ContractId, e.ContractNo, ct);
    }

    /// <summary>Closes the open opportunity linked to the deal as WON; returns its id, or null when there is nothing to do.</summary>
    internal async Task<long?> WinAsync(long transactionId, long contractId, string contractNo, CancellationToken ct)
    {
        var o = await FirstAsync<(long Id, long LegalEntityId, long CustomerId, long ProjectId, string Stage)>("""
            SELECT TOP (1) Id, LegalEntityId, CustomerId, ProjectId, Stage FROM crm.Opportunity WITH (UPDLOCK, ROWLOCK)
            WHERE TransactionId = @transactionId AND IsDeleted = 0 ORDER BY Id;
            """, new { transactionId });
        if (o == default || !OpenStages.Contains(o.Stage)) return null;
        if (!await EnabledAsync(o.LegalEntityId, o.ProjectId, ct)) return null;
        var c = ctx.Current;
        var note = $"{Reason} {contractNo}";
        var n = await ExecAsync("""
            UPDATE crm.Opportunity SET Stage = 'WON', StageBeforeClose = Stage, CloseNote = @note, ClosedAt = @now, ClosedBy = NULL,
                UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
            WHERE Id = @Id AND IsDeleted = 0 AND Stage IN @OpenStages;
            """, new { note, now = clock.UtcNow, c.UserId, o.Id, OpenStages });
        if (n == 0) return null;
        await audit.WriteAsync("CLOSE_WON", OpportunityService.Entity, o.Id, before: new { o.Stage },
            after: new { stage = "WON", reason = Reason, contractId, contractNo, transactionId }, legalEntityId: o.LegalEntityId, ct: ct);
        await outbox.EnqueueAsync(new OpportunityStageChanged(c.TenantId!.Value, o.LegalEntityId, o.Id, o.CustomerId, o.ProjectId, o.Stage, "WON", null), ct);
        return o.Id;
    }

    private async Task<bool> EnabledAsync(long legalEntityId, long projectId, CancellationToken ct)
    {
        var rule = await rules.ResolveAsync(CrmRules.OpportunityAutoWon, new RuleScope(legalEntityId, projectId), clock.BusinessToday, ct);
        if (rule is null) return true;   // LD-007: on unless a business switches it off
        using var doc = JsonDocument.Parse(rule.ValueJson);
        return !(doc.RootElement.TryGetProperty("enabled", out var en) && en.ValueKind == JsonValueKind.False);
    }
}

public static class CrmJobs
{
    /// <summary>Worker: CRM subscribers of integration events (LD-007 b). Needs IBusinessRules, IAuditLog and IOutbox from the host.</summary>
    public static IServiceCollection AddCrmJobs(this IServiceCollection services)
    {
        services.AddScoped<IIntegrationEventHandler, OpportunityWonOnContractSigned>();
        return services;
    }
}
