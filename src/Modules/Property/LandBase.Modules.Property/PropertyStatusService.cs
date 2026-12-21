using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LandBase.Modules.Legal.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Property.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.Property;

/// <summary>
/// The single write path of property statuses (10 §4.2):
///  1. read the property WITH (UPDLOCK, ROWLOCK) – serialises every change of one property;
///  2. ExpectedStatusVersion ≠ StatusVersion → PROP_STATUS_STALE (409);
///  3–6. owner module, enabled target, allowed transition for the trigger (<see cref="PropertyStatusRules.FindTransition"/>);
///  7. permission of a COMMAND transition (for a user actor), reason, guards;
///  8. cross-dimension constraints (BLOCK → PROP_STATUS_CONFLICT, WARN → returned);
///  9. prop.usp_ApplyPropertyStatus (the only principal able to write the status columns, V105);
///  10. prop.PropertyStatusHistory; 11. outbox Property.StatusChanged – all in the caller's transaction.
/// </summary>
internal sealed class PropertyStatusService(IDbSession db, IDataContextAccessor ctx, IPermissionChecker permissions, IProjectDirectory projects,
    IOutbox outbox, IClock clock, IServiceProvider services) : RepositoryBase(db), IPropertyStatusService
{
    public async Task<StatusChangeResult> ChangeAsync(StatusChangeCommand cmd, CancellationToken ct = default)
    {
        if (Db.Transaction is null)
            throw new InvalidOperationException("Property status changes run inside the caller's transaction (IDbSession.InTransactionAsync).");
        var state = await LoadStateAsync(cmd.PropertyId, forUpdate: true) ?? throw new NotFoundException("Sản phẩm", cmd.PropertyId);
        var (from, _, warnings, effectiveAt) = await EvaluateAsync(state, cmd, ct);

        var c = ctx.Current;
        int version;
        try
        {
            version = await ScalarAsync<int>("""
                EXEC prop.usp_ApplyPropertyStatus @PropertyId = @PropertyId, @DimensionCode = @Dimension, @FromStatus = @from, @ToStatus = @ToStatus,
                    @ExpectedVersion = @StatusVersion, @UserId = @UserId, @At = @effectiveAt, @LockReason = @LockReason,
                    @TransactionId = @TransactionId;
                """, new
            {
                cmd.PropertyId, cmd.Dimension, from, cmd.ToStatus, state.StatusVersion, c.UserId, effectiveAt, cmd.TransactionId,
                LockReason = cmd.Dimension == StatusDimensions.Sales && cmd.ToStatus is "LOCKED" or "SUSPENDED" ? Truncate(cmd.Reason ?? cmd.ReasonCode, 500) : null,
            });
        }
        catch (Microsoft.Data.SqlClient.SqlException e) when (e.Number == 51033)
        {
            throw new ConflictException("Trạng thái căn đã thay đổi kể từ lúc bạn tải. Tải lại rồi thử lại.", "PROP_STATUS_STALE");
        }
        await ExecAsync("""
            INSERT prop.PropertyStatusHistory (TenantId, PropertyId, DimensionCode, FromStatus, ToStatus, ChangeKind, TriggerKind, SourceModule,
                SourceType, SourceId, TransactionId, ReasonCode, Reason, EffectiveAt, ChangedBy, ChangedByType, ConfigVersionId,
                ConstraintWarningsJson, CorrelationId, StatusVersion)
            VALUES (@TenantId, @PropertyId, @Dimension, @from, @ToStatus, @ChangeKind, @TriggerKind, @SourceModule, @SourceType, @SourceId,
                @TransactionId, @ReasonCode, @Reason, @effectiveAt, @UserId, @ChangedByType, NULL, @Warnings, @CorrelationId, @version);
            """, new
        {
            TenantId = c.TenantId, cmd.PropertyId, cmd.Dimension, from, cmd.ToStatus, cmd.ChangeKind, cmd.TriggerKind, cmd.SourceModule,
            cmd.SourceType, cmd.SourceId, cmd.TransactionId, cmd.ReasonCode, Reason = Truncate(cmd.Reason, 1000), effectiveAt, c.UserId,
            ChangedByType = c.IsSystem || c.UserId is null ? (cmd.TriggerKind == TriggerKinds.Job ? "JOB" : "SYSTEM") : "USER",
            Warnings = warnings.Count == 0 ? null : JsonSerializer.Serialize(warnings), CorrelationId = CorrelationGuid(c.CorrelationId), version,
        });
        await outbox.EnqueueAsync(new PropertyStatusChanged(c.TenantId!.Value, state.LegalEntityId, state.Id, state.ProjectId, state.SubdivisionId,
            cmd.Dimension, from, cmd.ToStatus, cmd.ChangeKind, cmd.TriggerKind, cmd.SourceModule, cmd.SourceType, cmd.SourceId, effectiveAt, version), ct);
        return new StatusChangeResult(state.Id, cmd.Dimension, from, cmd.ToStatus, version, warnings);
    }

    public async Task<StatusChangePreview> PreviewAsync(StatusChangeCommand cmd, CancellationToken ct = default)
    {
        var state = await LoadStateAsync(cmd.PropertyId, forUpdate: false) ?? throw new NotFoundException("Sản phẩm", cmd.PropertyId);
        var from = state.Statuses.GetValueOrDefault(cmd.Dimension, "");
        try
        {
            var (_, _, warnings, _) = await EvaluateAsync(state, cmd, ct);
            return new StatusChangePreview(true, from, null, null, null, warnings);
        }
        catch (AppException e) when (e is not NotFoundException)
        {
            var constraint = e.Details is { } d && d.TryGetValue("constraintCode", out var codes) ? codes.FirstOrDefault() : null;
            return new StatusChangePreview(false, from, e.Code, e.Message, constraint, []);
        }
    }

    private async Task<(string From, StatusTransition Transition, IReadOnlyList<StatusWarning> Warnings, DateTime EffectiveAt)> EvaluateAsync(
        PropertyState state, StatusChangeCommand cmd, CancellationToken ct)
    {
        if (cmd.ExpectedStatusVersion is { } expected && expected != state.StatusVersion)
            throw new ConflictException("Trạng thái căn đã thay đổi kể từ lúc bạn tải. Tải lại rồi thử lại.", "PROP_STATUS_STALE");
        if (cmd.ChangeKind is not ("NORMAL" or "BULK" or "RERELEASE"))
            throw ValidationException.For("changeKind", "Loại thay đổi không hợp lệ (hiệu chỉnh đi qua workflow riêng).");
        var now = clock.UtcNow;
        var effectiveAt = cmd.EffectiveAt ?? now;
        if (effectiveAt > now.AddMinutes(5)) throw ValidationException.For("effectiveAt", "Thời điểm hiệu lực không được ở tương lai.");

        var t = PropertyStatusRules.FindTransition(state, cmd);
        var c = ctx.Current;
        if (t.TriggerKind == TriggerKinds.Command && t.Permission is not null && !c.IsSystem && c.UserId is not null)
            permissions.Ensure(t.Permission);
        var subdivision = await projects.GetSubdivisionAsync(state.SubdivisionId, ct);
        // HAS_ACTIVE_PRICE: a line in the ACTIVE version of an active price list (03 §3.9).
        var hasActivePrice = await ScalarAsync<int>("""
            SELECT CASE WHEN EXISTS (
                SELECT 1 FROM prop.PriceListLine l
                JOIN prop.PriceListVersion v ON v.Id = l.PriceListVersionId AND v.Status = 'ACTIVE' AND v.IsDeleted = 0
                JOIN prop.PriceList pl ON pl.Id = v.PriceListId AND pl.IsDeleted = 0 AND pl.Status = 'ACTIVE'
                WHERE l.PropertyId = @Id) THEN 1 ELSE 0 END;
            """, new { state.Id }) == 1;
        var gateLevel = subdivision?.SalesGateLevel ?? "CLOSED";
        if (OpensForSale(t)) gateLevel = await EligibleLevelAsync(state.SubdivisionId, gateLevel, ct);
        var guards = new GuardContext(gateLevel, hasActivePrice, clock.ToBusinessDate(now));
        var warnings = PropertyStatusRules.CheckAfter(state, cmd, t, guards);
        return (state.Statuses[cmd.Dimension], t, warnings, effectiveAt);
    }

    /// <summary>A command of M06 that puts the unit on sale (release READY_FOR_SALE → AVAILABLE, unlock LOCKED → AVAILABLE): LD-015 / CR-04.</summary>
    private static bool OpensForSale(StatusTransition t) =>
        t.Dimension == StatusDimensions.Sales && t.To == "AVAILABLE" && t.Sources.Contains("prop")
        && t.Guards?.Contains(PropertyStatusRules.GuardSalesGateHold) == true;

    /// <summary>
    /// LD-015 / ADR-115: release and unlock read the sales gate through <see cref="ISalesGateEligibility"/> – the approved level, lowered at once
    /// when Legal's requirement checklist (SAL_GATE_REQUIREMENTS) no longer supports it (lapsed / revoked document). Where Legal has no checklist
    /// configured for the scope, the approved level of the gate decision governs, as before (the fail-closed default for that case is LD-011's).
    /// Resolved from the container because the Worker composes the status service without the Legal module; it never opens a unit for sale,
    /// and if the service is missing the gate is treated as CLOSED.
    /// </summary>
    private async Task<string> EligibleLevelAsync(long subdivisionId, string approvedLevel, CancellationToken ct)
    {
        var eligibility = services.GetService<ISalesGateEligibility>();
        if (eligibility is null) return "CLOSED";
        var e = await eligibility.EvaluateAsync(subdivisionId, ct);
        if (!e.RuleConfigured) return approvedLevel;
        return SalesGate.AtLeast(e.EffectiveLevel, approvedLevel) ? approvedLevel : e.EffectiveLevel;
    }

    private async Task<PropertyState?> LoadStateAsync(long propertyId, bool forUpdate)
    {
        var hint = forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "";
        var row = await FirstAsync<StateRow>($"""
            SELECT p.Id, p.LegalEntityId, p.ProjectId, p.SubdivisionId, t.Category, p.SalesStatus, p.PaymentStatus,
                   p.ConstructionStatus, p.HandoverStatus, p.LegalStatus, p.OccupancyStatus, p.WarrantyStatus, p.StatusVersion, p.OpenDefectCount
            FROM prop.Property p {hint}
            JOIN prop.PropertyType t ON t.Id = p.PropertyTypeId
            WHERE p.Id = @propertyId AND p.IsDeleted = 0;
            """, new { propertyId });
        if (row is null) return null;
        var project = await projects.GetProjectAsync(row.ProjectId);
        return row.ToState(project?.ProjectType ?? "OTHER");
    }

    private static string? Truncate(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];

    /// <summary>History keeps a GUID correlation id: the request's id when it is one, else a stable GUID derived from it.</summary>
    internal static Guid CorrelationGuid(string? correlationId)
    {
        if (Guid.TryParse(correlationId, out var g)) return g;
        if (string.IsNullOrEmpty(correlationId)) return Guid.NewGuid();
        return new Guid(MD5.HashData(Encoding.UTF8.GetBytes(correlationId)));
    }

    private sealed record StateRow(long Id, long LegalEntityId, long ProjectId, long SubdivisionId, string Category,
        string SalesStatus, string PaymentStatus, string ConstructionStatus, string HandoverStatus, string LegalStatus, string OccupancyStatus,
        string WarrantyStatus, int StatusVersion, int OpenDefectCount)
    {
        public PropertyState ToState(string projectType) => new(Id, LegalEntityId, ProjectId, SubdivisionId, Category, projectType, new Dictionary<string, string>
        {
            [StatusDimensions.Sales] = SalesStatus, [StatusDimensions.Payment] = PaymentStatus, [StatusDimensions.Construction] = ConstructionStatus,
            [StatusDimensions.Handover] = HandoverStatus, [StatusDimensions.Legal] = LegalStatus, [StatusDimensions.Occupancy] = OccupancyStatus,
            [StatusDimensions.Warranty] = WarrantyStatus,
        }, StatusVersion, OpenDefectCount);
    }
}
