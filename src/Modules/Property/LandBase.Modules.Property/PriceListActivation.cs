using Dapper;
using LandBase.Modules.Property.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.Property;

/// <summary>
/// Makes an APPROVED price-list version the selling price once its effective time has come (03 §3.9), in the caller's transaction:
/// the previous ACTIVE version of the list becomes SUPERSEDED (EffectiveTo = now), approved versions it overtook are SUPERSEDED too, and every
/// priced property still NOT_RELEASED becomes READY_FOR_SALE (EVENT of prop, 10 §5.1). Opening for sale (AVAILABLE) stays a human command.
/// </summary>
public sealed class PriceListActivator(IDbSession db, IPropertyStatusService statuses, IOutbox outbox, IAuditLog audit, IDataContextAccessor ctx,
    IClock clock) : RepositoryBase(db)
{
    /// <summary>False when the version is not (or no longer) APPROVED or not yet effective.</summary>
    public async Task<bool> ActivateAsync(long versionId, CancellationToken ct = default)
    {
        if (Db.Transaction is null) throw new InvalidOperationException("Activation runs inside a transaction.");
        var now = clock.UtcNow;
        var v = await FirstAsync<(long Id, long LegalEntityId, long PriceListId, long ProjectId, int VersionNo, DateTime EffectiveFrom, string Status)>("""
            SELECT Id, LegalEntityId, PriceListId, ProjectId, VersionNo, EffectiveFrom, Status
            FROM prop.PriceListVersion WITH (UPDLOCK, ROWLOCK) WHERE Id = @versionId AND IsDeleted = 0;
            """, new { versionId });
        if (v == default || v.Status != "APPROVED" || v.EffectiveFrom > now) return false;
        await ExecAsync("SELECT Id FROM prop.PriceList WITH (UPDLOCK, ROWLOCK) WHERE Id = @PriceListId;", new { v.PriceListId });
        var previous = await FirstAsync<long?>("""
            SELECT Id FROM prop.PriceListVersion WITH (UPDLOCK) WHERE PriceListId = @PriceListId AND Status = 'ACTIVE' AND IsDeleted = 0;
            """, new { v.PriceListId });
        if (previous is not null)
            await ExecAsync("""
                UPDATE prop.PriceListVersion SET Status = 'SUPERSEDED', EffectiveTo = CASE WHEN EffectiveFrom < @now THEN @now ELSE DATEADD(ms, 1, EffectiveFrom) END,
                    UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @previous AND Status = 'ACTIVE';
                """, new { previous, now, ctx.Current.UserId });
        var overtaken = (await QueryAsync<long>("""
            SELECT Id FROM prop.PriceListVersion WHERE PriceListId = @PriceListId AND Status = 'APPROVED' AND IsDeleted = 0 AND Id <> @Id
              AND (EffectiveFrom < @EffectiveFrom OR (EffectiveFrom = @EffectiveFrom AND VersionNo < @VersionNo));
            """, new { v.PriceListId, v.Id, v.EffectiveFrom, v.VersionNo })).ToList();
        if (overtaken.Count > 0)
            await ExecAsync("""
                UPDATE prop.PriceListVersion SET Status = 'SUPERSEDED', UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId WHERE Id IN @overtaken AND Status = 'APPROVED';
                """, new { overtaken, ctx.Current.UserId });
        await ExecAsync("""
            UPDATE prop.PriceListVersion SET Status = 'ACTIVE', ActivatedAt = @now, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
            WHERE Id = @Id AND Status = 'APPROVED';
            """, new { now, ctx.Current.UserId, v.Id });

        var toReady = (await QueryAsync<long>("""
            SELECT p.Id FROM prop.PriceListLine l JOIN prop.Property p ON p.Id = l.PropertyId
            WHERE l.PriceListVersionId = @Id AND p.IsDeleted = 0 AND p.SalesStatus = 'NOT_RELEASED' ORDER BY p.Id;
            """, new { v.Id })).ToList();
        foreach (var propertyId in toReady)
            await statuses.ChangeAsync(new StatusChangeCommand(propertyId, StatusDimensions.Sales, "READY_FOR_SALE", "prop", TriggerKinds.Event,
                SourceType: "PriceListVersion", SourceId: v.Id, Reason: $"Bảng giá phiên bản {v.VersionNo} có hiệu lực"), ct);
        var lineCount = await ScalarAsync<int>("SELECT COUNT(*) FROM prop.PriceListLine WHERE PriceListVersionId = @Id;", new { v.Id });
        await audit.WriteAsync("ACTIVATE", PriceListService.VersionEntity, v.Id,
            after: new { previous, overtaken, readyForSale = toReady.Count, activatedAt = now }, legalEntityId: v.LegalEntityId, ct: ct);
        await outbox.EnqueueAsync(new PriceListActivated(ctx.Current.TenantId!.Value, v.LegalEntityId, v.ProjectId, v.PriceListId, v.Id, v.VersionNo, previous,
            lineCount, now), ct);
        return true;
    }
}

/// <summary>
/// Effect of workflow PRICE_LIST. Approved: APPROVED (approver ≠ creator ≠ submitter, also a CHECK) and, when already effective, activated in
/// the same transaction; otherwise <see cref="PriceActivationJob"/> activates it at its time. Rejected: REJECTED. Returned/withdrawn: DRAFT.
/// </summary>
public sealed class PriceListWorkflowHandler(IDbSession db, PriceListActivator activator, IAuditLog audit, IClock clock) : RepositoryBase(db),
    IWorkflowDocumentHandler
{
    public const string DocumentType = "PRICE_LIST";

    string IWorkflowDocumentHandler.DocumentType => DocumentType;

    public static WorkflowDocumentType Registration =>
        new(DocumentType, "Phiên bản bảng giá", PropertyModule.Code, PropertyPermissions.PriceListApprove, []);

    public async Task OnApprovedAsync(WorkflowOutcome o, CancellationToken ct)
    {
        var v = await FirstAsync<(long Id, long LegalEntityId, string Status, long? CreatedBy, long? SubmittedBy, DateTime EffectiveFrom)>("""
            SELECT Id, LegalEntityId, Status, CreatedBy, SubmittedBy, EffectiveFrom FROM prop.PriceListVersion WITH (UPDLOCK, ROWLOCK)
            WHERE Id = @DocumentId AND IsDeleted = 0;
            """, new { o.DocumentId });
        if (v == default) throw new NotFoundException("Phiên bản bảng giá", o.DocumentId);
        if (v.Status != "PENDING_APPROVAL") throw new BusinessRuleException("INVALID_TRANSITION", "Phiên bản không ở trạng thái chờ duyệt.");
        if (o.ActorUserId == v.CreatedBy || o.ActorUserId == v.SubmittedBy)
            throw new BusinessRuleException("WF_SELF_APPROVAL", "Người lập/trình bảng giá không tự duyệt.");
        await ExecAsync("""
            UPDATE prop.PriceListVersion SET Status = 'APPROVED', ApprovedBy = @ActorUserId, ApprovedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(),
                UpdatedBy = @ActorUserId
            WHERE Id = @Id AND Status = 'PENDING_APPROVAL';
            """, new { o.ActorUserId, v.Id });
        await audit.WriteAsync("APPROVE", PriceListService.VersionEntity, v.Id, before: new { v.Status },
            after: new { Status = "APPROVED", o.Comment, WorkflowInstanceId = o.InstanceId }, legalEntityId: v.LegalEntityId, ct: ct);
        if (v.EffectiveFrom <= clock.UtcNow) await activator.ActivateAsync(v.Id, ct);
    }

    public Task OnRejectedAsync(WorkflowOutcome o, CancellationToken ct) => SetAsync(o, "REJECT", "REJECTED", ct);
    public Task OnReturnedAsync(WorkflowOutcome o, CancellationToken ct) => SetAsync(o, "RETURN", "DRAFT", ct);
    public Task OnCancelledAsync(WorkflowOutcome o, CancellationToken ct) => SetAsync(o, "WITHDRAW", "DRAFT", ct);

    private async Task SetAsync(WorkflowOutcome o, string action, string status, CancellationToken ct)
    {
        var le = await FirstAsync<long?>("SELECT LegalEntityId FROM prop.PriceListVersion WHERE Id = @DocumentId;", new { o.DocumentId });
        if (await ExecAsync("""
                UPDATE prop.PriceListVersion SET Status = @status, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @ActorUserId
                WHERE Id = @DocumentId AND Status = 'PENDING_APPROVAL' AND IsDeleted = 0;
                """, new { status, o.ActorUserId, o.DocumentId }) == 0)
            throw new BusinessRuleException("INVALID_TRANSITION", "Phiên bản không ở trạng thái chờ duyệt.");
        await audit.WriteAsync(action, PriceListService.VersionEntity, o.DocumentId, before: new { Status = "PENDING_APPROVAL" },
            after: new { Status = status, o.Comment, WorkflowInstanceId = o.InstanceId }, legalEntityId: le, ct: ct);
    }
}

/// <summary>Every 5 minutes: activates approved price-list versions whose effective time has come (each in its own transaction).</summary>
public sealed class PriceActivationJob(IDbSession db, IServiceScopeFactory scopes, IClock clock) : IScheduledJob
{
    public const string JobId = "prop-price-activation";

    public async Task<string> RunAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        var due = (await db.Connection.QueryAsync<(long TenantId, long Id)>("""
            SELECT TenantId, Id FROM prop.PriceListVersion WHERE Status = 'APPROVED' AND IsDeleted = 0 AND EffectiveFrom <= @now
            ORDER BY TenantId, EffectiveFrom, VersionNo;
            """, new { now })).ToList();
        int activated = 0, failed = 0;
        foreach (var tenant in due.GroupBy(d => d.TenantId))
        {
            ct.ThrowIfCancellationRequested();
            var (a, f) = await SystemScopes.ForTenantAsync(scopes, tenant.Key, $"job:{JobId}:{now:yyyyMMddHHmm}", async sp =>
            {
                var session = sp.GetRequiredService<IDbSession>();
                var activator = sp.GetRequiredService<PriceListActivator>();
                int ok = 0, ko = 0;
                foreach (var (_, id) in tenant)
                {
                    try
                    {
                        if (await session.InTransactionAsync(() => activator.ActivateAsync(id, ct), ct: ct)) ok++;
                    }
                    catch (AppException) { ko++; }
                }
                return (ok, ko);
            });
            activated += a;
            failed += f;
        }
        return $"due={due.Count} activated={activated} failed={failed}";
    }
}
