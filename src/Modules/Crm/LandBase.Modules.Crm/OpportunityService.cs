using LandBase.Modules.Agency.Contracts;
using LandBase.Modules.Crm.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Property.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Crm;

/// <summary>A new opportunity for a customer already known (repeat buyer, another project) – ADR-116.</summary>
public sealed record OpportunityCreateRequest(long? CustomerId, long? ProjectId, long? OwnerUserId, long? AgencyPartnerId, decimal? ExpectedValue,
    DateOnly? ExpectedCloseDate, string? Note);
/// <summary>Move an open opportunity between the pre-deal stages (NEW, NEEDS_IDENTIFIED, SITE_VISIT, NEGOTIATION).</summary>
public sealed record OpportunityStageRequest(string? Stage, string? Note, string? RowVersion);
public sealed record OpportunityInterestRequest(long? PropertyId, string? InterestLevel, string? Note);
public sealed record OpportunityInterestDto(long Id, long OpportunityId, long PropertyId, string? PropertyCode, string? SalesStatus, string InterestLevel,
    string? Note, DateTime CreatedAt);
/// <summary>Who owns a customer (ADR-116): a sales person, optionally on behalf of an agency, protected until a date. Reason required, audited.</summary>
public sealed record CustomerOwnerRequest(long? OwnerUserId, long? OwnerAgencyPartnerId, DateTime? ProtectedUntil, string? Reason, string? RowVersion);
public sealed record CustomerOwnerDto(long CustomerId, long? OwnerUserId, long? OwnerAgencyPartnerId, DateTime? ProtectedUntil, string RowVersion);

/// <summary>
/// ADR-116 (A05 audit) – the opportunity as the working object of a sale: one customer may have many opportunities (projects, repeat purchases),
/// each with its own owner, stage, shortlist of products and activities (consultation, site visit…). People move the pre-deal stages; HOLD /
/// DEPOSIT are set by M09 when the deal moves (<see cref="OpportunityDeals"/>), WON / LOST stay with <see cref="LeadService"/> (ADR-088/096).
/// Customer ownership (sales person / agency / protection) changes only here, with a reason and an audit entry.
/// </summary>
public sealed class OpportunityService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access, IProjectDirectory projects,
    IUserDirectory users, CustomerService customers, LeadService leads, IAuditLog audit, IOutbox outbox, IClock clock, CustomerProtectionService protection,
    IPropertySalesDirectory? properties = null, IAgencyDirectory? agencies = null, IOpportunityDealCheck? deals = null) : RepositoryBase(db)
{
    public const string Entity = "crm.Opportunity";
    public const string InterestEntity = "crm.OpportunityInterest";

    /// <summary>Stages a person moves an open opportunity between; HOLD / DEPOSIT follow the deal (M09), WON / LOST are closing commands.</summary>
    public static readonly string[] ManualStages = ["NEW", "NEEDS_IDENTIFIED", "SITE_VISIT", "NEGOTIATION"];
    public static readonly string[] InterestLevels = ["LOW", "MEDIUM", "HIGH"];

    public async Task<OpportunityDto> GetAsync(long id, CancellationToken ct = default) => await leads.GetOpportunityAsync(id, ct);

    public async Task<OpportunityDto> CreateAsync(OpportunityCreateRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.OpportunityManage);
        var customerId = r.CustomerId ?? throw ValidationException.For("customerId", "Bắt buộc.");
        var projectId = r.ProjectId ?? throw ValidationException.For("projectId", "Bắt buộc.");
        if (r.ExpectedValue is < 0) throw ValidationException.For("expectedValue", "Không âm.");
        var note = Input.Optional(r.Note, "note", 1000);
        var project = await projects.GetProjectAsync(projectId, ct);
        if (project is null || !(await access.ForPermissionAsync(CrmPermissions.OpportunityManage, ct)).Allows(projectId))
            throw new NotFoundException("Dự án", projectId);
        if (!me.LegalEntityIds.Contains(project.LegalEntityId))
            throw new AccessDeniedException("LEGAL_ENTITY_FORBIDDEN", "Pháp nhân của dự án không thuộc ngữ cảnh làm việc.");
        var c = await customers.LoadAsync(customerId);
        if (c.Status != "ACTIVE") throw new BusinessRuleException("CRM_CUSTOMER_INACTIVE", "Khách hàng không ở trạng thái hoạt động.");
        var owner = r.OwnerUserId ?? me.UserId;
        if (owner != me.UserId) await RequireInternalUserAsync(owner, "ownerUserId", ct);
        await CheckProtectionAsync(customerId, owner);
        if (r.AgencyPartnerId is { } partnerId) await RequireActivePartnerAsync(partnerId, "agencyPartnerId", ct);
        var id = await Db.InTransactionAsync(async () =>
        {
            await customers.LinkEntityAsync(customerId, project.LegalEntityId, "OPPORTUNITY");
            await customers.LinkProjectAsync(customerId, projectId, project.LegalEntityId, "OPPORTUNITY");
            var no = await ScalarAsync<long>("SELECT NEXT VALUE FOR crm.OpportunityNo;");
            var code = $"CH{no:00000000}";
            var newId = await ScalarAsync<long>("""
                INSERT INTO crm.Opportunity (TenantId, LegalEntityId, OpportunityCode, CustomerId, ProjectId, OwnerUserId, AgencyPartnerId, ExpectedValue,
                    ExpectedCloseDate, CreatedBy)
                OUTPUT inserted.Id
                VALUES (@TenantId, @LegalEntityId, @code, @customerId, @projectId, @owner, @AgencyPartnerId, @ExpectedValue, @ExpectedCloseDate, @UserId);
                """, new { me.TenantId, project.LegalEntityId, code, customerId, projectId, owner, r.AgencyPartnerId, r.ExpectedValue,
                    ExpectedCloseDate = r.ExpectedCloseDate?.ToDateTime(TimeOnly.MinValue), me.UserId });
            await audit.WriteAsync("CREATE", Entity, newId, after: new { code, customerId, projectId, owner, r.AgencyPartnerId, r.ExpectedValue, note },
                legalEntityId: project.LegalEntityId, ct: ct);
            return newId;
        }, ct: ct);
        return await leads.GetOpportunityAsync(id, ct);
    }

    /// <summary>
    /// Moves an open opportunity to another pre-deal stage (forward or back – the customer may need a second visit). From HOLD / DEPOSIT a person
    /// may only go back to a pre-deal stage when the deal is no longer active (released, expired, cancelled): the deal is the source of truth.
    /// </summary>
    public async Task<OpportunityDto> ChangeStageAsync(long id, OpportunityStageRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.OpportunityManage);
        var rowVersion = Input.RowVersion(r.RowVersion);
        var to = Input.OneOf(r.Stage, "stage", ManualStages);
        var note = Input.Optional(r.Note, "note", 1000);
        var o = await leads.LoadOpportunityAsync(id, CrmPermissions.OpportunityManage, ct);
        if (o.Stage is "WON" or "LOST") throw new BusinessRuleException("INVALID_TRANSITION", $"Cơ hội đã đóng ({o.Stage}) – mở lại trước.");
        if (o.Stage == to) throw new BusinessRuleException("INVALID_TRANSITION", "Cơ hội đang ở giai đoạn này.");
        if (o.Stage is "HOLD" or "DEPOSIT" && await ActiveDealAsync(o.Id, o.TransactionId) is not null)
            throw new BusinessRuleException("CRM_OPPORTUNITY_HAS_ACTIVE_DEAL", "Cơ hội đang có giao dịch giữ chỗ / đặt cọc hiệu lực – giai đoạn theo giao dịch.");
        await Db.InTransactionAsync(async () =>
        {
            var n = await ExecAsync("""
                UPDATE crm.Opportunity SET Stage = @to, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @id AND RowVersion = @rowVersion AND IsDeleted = 0 AND Stage = @from;
                """, new { to, me.UserId, id, rowVersion, from = o.Stage });
            if (n == 0) throw new ConcurrencyConflictException();
            await audit.WriteAsync("STAGE_CHANGE", Entity, id, before: new { o.Stage }, after: new { stage = to, note }, legalEntityId: o.LegalEntityId, ct: ct);
            await outbox.EnqueueAsync(new OpportunityStageChanged(me.TenantId, o.LegalEntityId, id, o.CustomerId, o.ProjectId, o.Stage, to, null), ct);
        }, ct: ct);
        return await leads.GetOpportunityAsync(id, ct);
    }

    /// <summary>The active sales transaction of the opportunity, from M09 (no deal check registered = none).</summary>
    private async Task<long?> ActiveDealAsync(long opportunityId, long? transactionId) =>
        deals is null ? null : await deals.ActiveDealAsync(opportunityId, transactionId);

    // ------------------------------------------------------------------------------------------------------------------ shortlist

    public async Task<IReadOnlyList<OpportunityInterestDto>> ListInterestsAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.OpportunityView);
        await leads.LoadOpportunityAsync(id, CrmPermissions.OpportunityView, ct);
        var rows = (await QueryAsync<OpportunityInterestDto>("""
            SELECT Id, OpportunityId, PropertyId, CAST(NULL AS nvarchar(50)) AS PropertyCode, CAST(NULL AS nvarchar(30)) AS SalesStatus, InterestLevel, Note, CreatedAt
            FROM crm.OpportunityInterest WHERE OpportunityId = @id AND IsDeleted = 0 ORDER BY Id;
            """, new { id })).ToList();
        if (properties is null || rows.Count == 0) return rows;
        var result = new List<OpportunityInterestDto>(rows.Count);
        foreach (var x in rows)
        {
            var p = await properties.GetAsync(x.PropertyId, ct);
            result.Add(x with { PropertyCode = p?.PropertyCode, SalesStatus = p?.SalesStatus });
        }
        return result;
    }

    /// <summary>Adds a unit of the opportunity's project to its shortlist (not a reservation – the unit stays on sale for everyone).</summary>
    public async Task<IReadOnlyList<OpportunityInterestDto>> AddInterestAsync(long id, OpportunityInterestRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.OpportunityManage);
        var o = await leads.LoadOpportunityAsync(id, CrmPermissions.OpportunityManage, ct);
        if (o.Stage is "WON" or "LOST") throw new BusinessRuleException("INVALID_TRANSITION", $"Cơ hội đã đóng ({o.Stage}).");
        var propertyId = r.PropertyId ?? throw ValidationException.For("propertyId", "Bắt buộc.");
        var level = Input.OneOf(r.InterestLevel ?? "MEDIUM", "interestLevel", InterestLevels);
        var note = Input.Optional(r.Note, "note", 500);
        var p = properties is null ? null : await properties.GetAsync(propertyId, ct);
        if (p is null || p.ProjectId != o.ProjectId) throw ValidationException.For("propertyId", "Sản phẩm không thuộc dự án của cơ hội.");
        await Db.InTransactionAsync(async () =>
        {
            try
            {
                var newId = await ScalarAsync<long>("""
                    INSERT INTO crm.OpportunityInterest (TenantId, LegalEntityId, OpportunityId, PropertyId, InterestLevel, Note, CreatedBy)
                    OUTPUT inserted.Id
                    VALUES (@TenantId, @LegalEntityId, @id, @propertyId, @level, @note, @UserId);
                    """, new { me.TenantId, o.LegalEntityId, id, propertyId, level, note, me.UserId });
                await audit.WriteAsync("ADD", InterestEntity, newId, after: new { opportunityId = id, propertyId, level }, legalEntityId: o.LegalEntityId, ct: ct);
            }
            catch (SqlException e) when (e.Number is 2601 or 2627)
            {
                throw new BusinessRuleException("CRM_INTEREST_EXISTS", "Sản phẩm đã có trong danh sách quan tâm của cơ hội.");
            }
        }, ct: ct);
        return await ListInterestsAsync(id, ct);
    }

    public async Task<IReadOnlyList<OpportunityInterestDto>> RemoveInterestAsync(long id, long interestId, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.OpportunityManage);
        var o = await leads.LoadOpportunityAsync(id, CrmPermissions.OpportunityManage, ct);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE crm.OpportunityInterest SET IsDeleted = 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @interestId AND OpportunityId = @id AND IsDeleted = 0;
                    """, new { interestId, id, me.UserId }) == 0)
                throw new NotFoundException("Sản phẩm quan tâm", interestId);
            await audit.WriteAsync("REMOVE", InterestEntity, interestId, before: new { opportunityId = id }, legalEntityId: o.LegalEntityId, ct: ct);
        }, ct: ct);
        return await ListInterestsAsync(id, ct);
    }

    // ------------------------------------------------------------------------------------------------------------------ customer ownership

    /// <summary>
    /// Sets who owns a customer (ADR-116): the sales person (internal, active), optionally the agency on whose behalf (active partner), and an
    /// optional protection end (in the future; how long is the company's policy – BQ-30, not decided here). The history is the audit trail
    /// (before / after / reason). Past deals keep their own sales person and channel – ownership never rewrites history.
    /// </summary>
    public async Task<CustomerOwnerDto> SetOwnerAsync(long customerId, CustomerOwnerRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.CustomerReassign);
        var rowVersion = Input.RowVersion(r.RowVersion);
        var reason = Input.Text(r.Reason, "reason", 1000);
        var owner = r.OwnerUserId ?? throw ValidationException.For("ownerUserId", "Bắt buộc.");
        var c = await customers.LoadAsync(customerId);
        if (c.Status is "MERGED" or "ANONYMIZED") throw new BusinessRuleException("INVALID_TRANSITION", "Khách hàng đã gộp/ẩn danh.");
        await RequireInternalUserAsync(owner, "ownerUserId", ct);
        if (r.OwnerAgencyPartnerId is { } partnerId) await RequireActivePartnerAsync(partnerId, "ownerAgencyPartnerId", ct);
        if (r.ProtectedUntil is { } until && until <= clock.UtcNow) throw ValidationException.For("protectedUntil", "Phải ở tương lai.");
        var before = await FirstAsync<(long? OwnerUserId, long? OwnerAgencyPartnerId, DateTime? ProtectedUntil)>(
            "SELECT OwnerUserId, OwnerAgencyPartnerId, ProtectedUntil FROM crm.Customer WHERE Id = @customerId;", new { customerId });
        // The policy of a legal entity of the working context the customer is linked to (the customer itself is tenant-wide, BQ-37).
        var protectionEntity = (await QueryAsync<long>("""
            SELECT LegalEntityId FROM crm.CustomerEntityLink WHERE CustomerId = @customerId AND LegalEntityId IN @les ORDER BY LegalEntityId;
            """, new { customerId, les = me.LegalEntityIds.DefaultIfEmpty(-1).ToArray() })).Cast<long?>().FirstOrDefault();
        await Db.InTransactionAsync(async () =>
        {
            var n = await ExecAsync("""
                UPDATE crm.Customer SET OwnerUserId = @owner, OwnerAgencyPartnerId = @OwnerAgencyPartnerId, ProtectedUntil = @ProtectedUntil,
                    UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @customerId AND IsDeleted = 0 AND RowVersion = @rowVersion;
                """, new { owner, r.OwnerAgencyPartnerId, r.ProtectedUntil, me.UserId, customerId, rowVersion });
            if (n == 0) throw new ConcurrencyConflictException();
            await audit.WriteAsync("REASSIGN_OWNER", CustomerService.Entity, customerId,
                before: new { before.OwnerUserId, before.OwnerAgencyPartnerId, before.ProtectedUntil },
                after: new { OwnerUserId = owner, r.OwnerAgencyPartnerId, r.ProtectedUntil, reason }, ct: ct);
            // LD-006: a transfer ends the running protection and, under an active CRM_PROTECTION_POLICY, opens one for the new owner.
            await protection.EndAsync(customerId, $"REASSIGN: {reason}", ct);
            if (protectionEntity is { } le)
                await protection.OpenAsync(customerId, owner, r.OwnerAgencyPartnerId, le, null, "REASSIGN", r.ProtectedUntil, ct);
        }, ct: ct);
        var after = await FirstAsync<(long? OwnerUserId, long? OwnerAgencyPartnerId, DateTime? ProtectedUntil, byte[] RowVersion)>(
            "SELECT OwnerUserId, OwnerAgencyPartnerId, ProtectedUntil, RowVersion FROM crm.Customer WHERE Id = @customerId;", new { customerId });
        return new CustomerOwnerDto(customerId, after.OwnerUserId, after.OwnerAgencyPartnerId, after.ProtectedUntil, Convert.ToBase64String(after.RowVersion));
    }

    // ------------------------------------------------------------------------------------------------------------------ helpers

    private async Task RequireInternalUserAsync(long userId, string field, CancellationToken ct)
    {
        var u = (await users.GetUsersAsync([userId], ct)).FirstOrDefault();
        if (u is null || !u.IsActive || u.UserType != "INTERNAL") throw ValidationException.For(field, "Người dùng nội bộ đang hoạt động của tenant.");
    }

    private async Task RequireActivePartnerAsync(long partnerId, string field, CancellationToken ct)
    {
        if (agencies is null || await agencies.PartnerStatusAsync(partnerId, ct) != "ACTIVE")
            throw ValidationException.For(field, "Đối tác đại lý đang hoạt động.");
    }

    /// <summary>A customer protected for another owner (BQ-30) does not get a new opportunity for someone else.</summary>
    private async Task CheckProtectionAsync(long customerId, long owner)
    {
        var p = await FirstAsync<(long? OwnerUserId, DateTime? ProtectedUntil)>(
            "SELECT OwnerUserId, ProtectedUntil FROM crm.Customer WHERE Id = @customerId;", new { customerId });
        if (p.ProtectedUntil is { } until && until > clock.UtcNow && p.OwnerUserId is { } o && o != owner)
            throw new BusinessRuleException("CRM_CUSTOMER_PROTECTED", "Khách hàng đang được bảo vệ cho người phụ trách khác.");
    }

}
