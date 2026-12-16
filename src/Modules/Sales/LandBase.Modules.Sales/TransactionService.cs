using System.Text.Json;
using LandBase.Modules.Crm.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Property.Contracts;
using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Sales;

public sealed record HoldRequest(long? PropertyId, long? CustomerId, long? OpportunityId, string? SalesChannel, long? AgencyPartnerId, decimal? HoldAmount,
    string? Note);
public sealed record HoldActionRequest(string? RowVersion, string? Reason);
public sealed record PartyInput(long? CustomerId, string? PartyRole, decimal? OwnershipPct);
public sealed record PartiesRequest(string? RowVersion, IReadOnlyList<PartyInput>? Parties);

public sealed record HoldListQuery(string? Status, bool Mine, long? ProjectId, int Page = 1, int PageSize = 20);
public sealed record TransactionListQuery(long? ProjectId, long? PropertyId, long? CustomerId, string? Status, long? SalesUserId, bool? IsActive,
    bool Mine, string? Search, int Page = 1, int PageSize = 20);

public sealed record HoldDto(long Id, string HoldNo, long TransactionId, string TransactionNo, long ProjectId, long PropertyId, string? PropertyCode,
    long CustomerId, string? CustomerName, long SalesUserId, DateTime HeldAt, DateTime ExpiresAt, long RemainingSeconds, string Status, short ExtendedCount,
    DateTime? ClosedAt, string? ReleaseReason, string RowVersion);

public sealed record TransactionListItem(long Id, string TransactionNo, long ProjectId, long PropertyId, string? PropertyCode, long PrimaryCustomerId,
    string? CustomerName, string SalesChannel, long SalesUserId, string Status, bool IsActive, DateTime StatusChangedAt, long? AcceptedQuotationId,
    DateTime CreatedAt);

public sealed record PartyDto(long Id, long CustomerId, string? CustomerName, string PartyRole, decimal? OwnershipPct, DateTime ValidFrom, DateTime? ValidTo);
public sealed record DocRef(long Id, string No, string Status, decimal? Amount, DateTime? At);
public sealed record TransactionDto(long Id, string TransactionNo, long LegalEntityId, long ProjectId, long SubdivisionId, long PropertyId,
    string? PropertyCode, long PrimaryCustomerId, string? CustomerName, string SalesChannel, long? AgencyPartnerId, long SalesUserId, long? OpportunityId,
    string Status, bool IsActive, DateTime StatusChangedAt, long? PriceListLineId, long? AcceptedQuotationId, string? CloseReason, DateTime CreatedAt,
    IReadOnlyList<PartyDto> Parties, IReadOnlyList<DocRef> Holds, IReadOnlyList<DocRef> Quotations, IReadOnlyList<DocRef> Deposits, string RowVersion);
public sealed record TimelineItem(long Id, string? FromStatus, string ToStatus, string? Reason, long? ChangedBy, string? SourceType, long? SourceId,
    DateTime CreatedAt);

/// <summary>
/// M09 transactions and holds (03 §2.3, 06 §3.10). Placing a hold runs in one database transaction: the transaction row is inserted first, so
/// the filtered unique index U(PropertyId) WHERE IsActive = 1 serialises competing holds on one property (the loser waits, then gets 2601 →
/// SAL_PROPERTY_NOT_AVAILABLE), then M06's status service locks the property (UPDLOCK), checks AVAILABLE and the sales gate (≥ HOLD) and sets
/// SALES = HOLD with ActiveTransactionId – the status changes if and only if the hold exists (ADR-004). Nothing is ever deleted.
/// </summary>
public sealed class TransactionService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access, IPropertySalesDirectory properties,
    IQuotationPricing pricing, IPropertyStatusService statuses, ICustomerDirectory customers, IBusinessRules rules, IOutbox outbox, IAuditLog audit,
    IClock clock) : RepositoryBase(db)
{
    public const string Entity = "sal.Transaction";
    public const string HoldEntity = "sal.Hold";

    // ------------------------------------------------------------------------------------------------------------------ holds

    public async Task<HoldDto> PlaceHoldAsync(HoldRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.Hold);
        var propertyId = r.PropertyId ?? throw ValidationException.For("propertyId", "Bắt buộc.");
        var customerId = r.CustomerId ?? throw ValidationException.For("customerId", "Bắt buộc.");
        var channel = Input.OneOf(r.SalesChannel ?? "DIRECT", "salesChannel", SalesStatus.Channels);
        if (channel == "AGENCY" || r.AgencyPartnerId is not null)
            throw ValidationException.For("salesChannel", "Kênh đại lý mở ở đợt E4 (chưa có danh mục đối tác); lát này chỉ nhận DIRECT.");
        if (r.HoldAmount is > 0)
            throw ValidationException.For("holdAmount", "Lát này không thu tiền giữ chỗ (BQ-12): tiền chỉ đi qua thu tiền M12.");
        var note = Input.Optional(r.Note, "note", 1000);

        var p = await properties.GetAsync(propertyId, ct);
        if (p is null || !(await access.ForPermissionAsync(SalesPermissions.Hold, ct)).Allows(p.ProjectId)) throw new NotFoundException("Sản phẩm", propertyId);
        if (!me.LegalEntityIds.Contains(p.LegalEntityId))
            throw new AccessDeniedException("LEGAL_ENTITY_FORBIDDEN", "Pháp nhân của dự án không thuộc ngữ cảnh làm việc.");
        if (p.SalesStatus != "AVAILABLE")
            throw new SalesConflictException("SAL_PROPERTY_NOT_AVAILABLE", "Sản phẩm không ở trạng thái đang mở bán.");
        var c = await CustomerAsync(customerId, p.LegalEntityId, ct);
        var now = clock.UtcNow;
        var today = clock.BusinessToday;
        CheckProtection(c, now);
        CheckForeigner(c, p, today);
        var priceLineId = await pricing.ActivePriceLineIdAsync(p.Id, ct)
                          ?? throw new BusinessRuleException("PROP_PRICE_NOT_ACTIVE", "Căn chưa có giá trong bảng giá đang hiệu lực.");
        var holdRule = await rules.RequireAsync(SalesRules.HoldPolicy, new RuleScope(p.LegalEntityId, p.ProjectId), today, ct);
        var policy = SalesPolicies.ParseHold(holdRule.ValueJson);
        if (r.OpportunityId is < 1) throw ValidationException.For("opportunityId", "Không hợp lệ.");

        try
        {
            var holdId = await Db.InTransactionAsync(async () =>
            {
                // Quota per sales person (03 §2.3 step 3): serialised by an application lock, counted on active holds.
                await ExecAsync("EXEC sp_getapplock @Resource = @res, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000;",
                    new { res = $"sal.hold-quota.{me.TenantId}.{me.UserId}" });
                var active = await ScalarAsync<int>("""
                    SELECT COUNT(*) FROM sal.Hold h JOIN sal.[Transaction] t ON t.Id = h.TransactionId
                    WHERE h.Status = 'ACTIVE' AND h.IsDeleted = 0 AND t.SalesUserId = @UserId;
                    """, new { me.UserId });
                if (active >= policy.MaxActivePerSale)
                    throw new BusinessRuleException("SAL_HOLD_LIMIT_EXCEEDED", $"Đã đạt số giữ chỗ tối đa ({policy.MaxActivePerSale}) đang hiệu lực của bạn.");

                var txNo = $"GD{await ScalarAsync<long>("SELECT NEXT VALUE FOR sal.TransactionNo;"):00000000}";
                var txId = await ScalarAsync<long>("""
                    INSERT INTO sal.[Transaction] (TenantId, LegalEntityId, TransactionNo, ProjectId, SubdivisionId, PropertyId, PrimaryCustomerId, SalesChannel,
                        SalesUserId, OpportunityId, Status, IsActive, StatusChangedAt, PriceListLineId, CurrencyCode, CreatedBy)
                    OUTPUT INSERTED.Id
                    VALUES (@TenantId, @LegalEntityId, @txNo, @ProjectId, @SubdivisionId, @PropertyId, @customerId, @channel, @UserId, @OpportunityId, 'HOLD', 1,
                        @now, @priceLineId, 'VND', @UserId);
                    """, new { me.TenantId, p.LegalEntityId, txNo, p.ProjectId, p.SubdivisionId, PropertyId = p.Id, customerId, channel, me.UserId,
                    r.OpportunityId, now, priceLineId });
                await ExecAsync("""
                    INSERT INTO sal.TransactionParty (TenantId, TransactionId, CustomerId, PartyRole, OwnershipPct, ValidFrom, CreatedBy)
                    VALUES (@TenantId, @txId, @customerId, 'BUYER', 100, @now, @UserId);
                    """, new { me.TenantId, txId, customerId, now, me.UserId });
                var holdNo = $"GC{await ScalarAsync<long>("SELECT NEXT VALUE FOR sal.HoldNo;"):00000000}";
                var id = await ScalarAsync<long>("""
                    INSERT INTO sal.Hold (TenantId, LegalEntityId, TransactionId, HoldNo, HeldAt, ExpiresAt, QueuePosition, HoldAmount, Status, RuleVersionId, CreatedBy)
                    OUTPUT INSERTED.Id
                    VALUES (@TenantId, @LegalEntityId, @txId, @holdNo, @now, @expires, 1, 0, 'ACTIVE', @VersionId, @UserId);
                    """, new { me.TenantId, p.LegalEntityId, txId, holdNo, now, expires = now.AddHours(policy.DurationHours), holdRule.VersionId, me.UserId });
                await HistoryAsync(txId, null, "HOLD", note, HoldEntity, id);
                await ChangePropertyAsync(p.Id, "HOLD", txId, "Hold", id, note, ct);
                await customers.RequireConsentAsync(customerId, p.LegalEntityId, ConsentActions.TransactionCreate, today, Entity, txId, ct);
                await customers.LinkProjectAsync(customerId, p.ProjectId, p.LegalEntityId, "TRANSACTION", ct);
                await rules.RecordEvaluationAsync(holdRule, HoldEntity, id, JsonSerializer.Serialize(new { propertyId = p.Id, salesUserId = me.UserId, active }),
                    JsonSerializer.Serialize(new { durationHours = policy.DurationHours, maxActivePerSale = policy.MaxActivePerSale }), ct);
                await audit.WriteAsync("HOLD", Entity, txId, after: new { txNo, holdNo, propertyId = p.Id, customerId, channel, expiresAt = now.AddHours(policy.DurationHours) },
                    legalEntityId: p.LegalEntityId, ct: ct);
                await outbox.EnqueueAsync(new TransactionStatusChanged(me.TenantId, p.LegalEntityId, txId, txNo, p.ProjectId, p.Id, null, "HOLD", "Hold", id, now), ct);
                return id;
            }, ct: ct);
            return await GetHoldAsync(holdId, ct);
        }
        catch (SqlException e) when (e.Number is 2601 or 2627)
        {
            throw new SalesConflictException("SAL_PROPERTY_NOT_AVAILABLE", "Sản phẩm vừa được giữ chỗ bởi giao dịch khác.");
        }
        catch (BusinessRuleException e) when (e.Code is "PROP_STATUS_TRANSITION_NOT_ALLOWED")
        {
            throw new SalesConflictException("SAL_PROPERTY_NOT_AVAILABLE", "Sản phẩm không còn ở trạng thái đang mở bán.");
        }
    }

    public async Task<HoldDto> GetHoldAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.TransactionView);
        var h = await HoldRowAsync(id, SalesPermissions.TransactionView, ct);
        return (await DecorateAsync([h], ct))[0];
    }

    public async Task<PagedResult<HoldDto>> ListHoldsAsync(HoldListQuery q, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.TransactionView);
        var scope = await access.ForPermissionAsync(SalesPermissions.TransactionView, ct);
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 200);
        var p = new
        {
            status = Input.OptionalOneOf(q.Status, "status", ["ACTIVE", "CONVERTED", "EXPIRED", "RELEASED"]), mine = q.Mine ? me.UserId : (long?)null,
            projectId = q.ProjectId, all = scope.All, projectIds = scope.ProjectIds.DefaultIfEmpty(-1).ToArray(), skip = (page - 1) * size, size,
        };
        const string where = """
            FROM sal.Hold h JOIN sal.[Transaction] t ON t.Id = h.TransactionId
            WHERE h.IsDeleted = 0 AND (@all = 1 OR t.ProjectId IN @projectIds) AND (@status IS NULL OR h.Status = @status)
              AND (@mine IS NULL OR t.SalesUserId = @mine) AND (@projectId IS NULL OR t.ProjectId = @projectId)
            """;
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {where};", p);
        var rows = (await QueryAsync<HoldRow>($"{HoldSelect} {where} ORDER BY h.ExpiresAt, h.Id OFFSET @skip ROWS FETCH NEXT @size ROWS ONLY;", p)).ToList();
        return new PagedResult<HoldDto>(await DecorateAsync(rows, ct), page, size, total);
    }

    public async Task<HoldDto> ReleaseHoldAsync(long id, HoldActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.Hold);
        var rv = Input.RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var h = await HoldRowAsync(id, SalesPermissions.Hold, ct);
        if (h.SalesUserId != me.UserId) permissions.Ensure(SalesPermissions.HoldRelease);
        if (h.Status != "ACTIVE") throw new BusinessRuleException("SAL_HOLD_NOT_ACTIVE", "Giữ chỗ không còn hiệu lực.");
        var now = clock.UtcNow;
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE sal.Hold SET Status = 'RELEASED', ClosedAt = @now, ReleasedBy = @UserId, ReleaseReason = @reason, UpdatedAt = SYSUTCDATETIME(),
                        UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'ACTIVE' AND RowVersion = @rv;
                    """, new { id, now, me.UserId, reason = reason.Length > 500 ? reason[..500] : reason, rv }) == 0)
                throw new ConcurrencyConflictException();
            await CloseTransactionAsync(h.TransactionId, "HOLD", "RELEASED", reason, HoldEntity, id, now);
            await ChangePropertyAsync(h.PropertyId, "AVAILABLE", h.TransactionId, "Hold", id, reason, ct);
            await audit.WriteAsync("RELEASE", HoldEntity, id, before: new { h.Status }, after: new { Status = "RELEASED", reason }, legalEntityId: h.LegalEntityId, ct: ct);
            await outbox.EnqueueAsync(new TransactionStatusChanged(me.TenantId, h.LegalEntityId, h.TransactionId, h.TransactionNo, h.ProjectId, h.PropertyId,
                "HOLD", "RELEASED", "Hold", id, now), ct);
        }, ct: ct);
        return await GetHoldAsync(id, ct);
    }

    public async Task<HoldDto> ExtendHoldAsync(long id, HoldActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.HoldExtend);
        var rv = Input.RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var h = await HoldRowAsync(id, SalesPermissions.HoldExtend, ct);
        var now = clock.UtcNow;
        if (h.Status != "ACTIVE") throw new BusinessRuleException("SAL_HOLD_NOT_ACTIVE", "Giữ chỗ không còn hiệu lực.");
        if (h.ExpiresAt <= now) throw new BusinessRuleException("SAL_HOLD_EXPIRED", "Giữ chỗ đã hết hạn.");
        var rule = await rules.RequireAsync(SalesRules.HoldPolicy, new RuleScope(h.LegalEntityId, h.ProjectId), clock.BusinessToday, ct);
        var policy = SalesPolicies.ParseHold(rule.ValueJson);
        if (!policy.CanExtend(h.ExtendedCount))
            throw new BusinessRuleException("SAL_HOLD_EXTENSION_NOT_ALLOWED", "Quy tắc giữ chỗ không cho gia hạn thêm.");
        var newExpiry = h.ExpiresAt.AddHours(policy.ExtensionHours!.Value);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE sal.Hold SET ExpiresAt = @newExpiry, ExtendedCount = ExtendedCount + 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'ACTIVE' AND RowVersion = @rv;
                    """, new { id, newExpiry, me.UserId, rv }) == 0)
                throw new ConcurrencyConflictException();
            await rules.RecordEvaluationAsync(rule, HoldEntity, id, JsonSerializer.Serialize(new { h.ExtendedCount, h.ExpiresAt }),
                JsonSerializer.Serialize(new { result = "EXTENDED", newExpiry }), ct);
            await audit.WriteAsync("EXTEND", HoldEntity, id, before: new { h.ExpiresAt, h.ExtendedCount },
                after: new { ExpiresAt = newExpiry, ExtendedCount = h.ExtendedCount + 1, reason }, legalEntityId: h.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetHoldAsync(id, ct);
    }

    // ------------------------------------------------------------------------------------------------------------------ transactions

    public async Task<PagedResult<TransactionListItem>> ListAsync(TransactionListQuery q, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.TransactionView);
        var scope = await access.ForPermissionAsync(SalesPermissions.TransactionView, ct);
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 200);
        var p = new
        {
            projectId = q.ProjectId, propertyId = q.PropertyId, customerId = q.CustomerId, status = q.Status?.Trim().ToUpperInvariant() is { Length: > 0 } s ? s : null,
            salesUserId = q.Mine ? me.UserId : q.SalesUserId, isActive = q.IsActive, search = Like(q.Search), all = scope.All,
            projectIds = scope.ProjectIds.DefaultIfEmpty(-1).ToArray(), skip = (page - 1) * size, size,
        };
        const string where = """
            FROM sal.[Transaction] t
            WHERE t.IsDeleted = 0 AND (@all = 1 OR t.ProjectId IN @projectIds)
              AND (@projectId IS NULL OR t.ProjectId = @projectId) AND (@propertyId IS NULL OR t.PropertyId = @propertyId)
              AND (@customerId IS NULL OR EXISTS (SELECT 1 FROM sal.TransactionParty x WHERE x.TransactionId = t.Id AND x.CustomerId = @customerId))
              AND (@status IS NULL OR t.Status = @status) AND (@salesUserId IS NULL OR t.SalesUserId = @salesUserId)
              AND (@isActive IS NULL OR t.IsActive = @isActive) AND (@search IS NULL OR t.TransactionNo LIKE @search)
            """;
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {where};", p);
        var rows = (await QueryAsync<TransactionListItem>($"""
            SELECT t.Id, t.TransactionNo, t.ProjectId, t.PropertyId, CAST(NULL AS nvarchar(50)) AS PropertyCode, t.PrimaryCustomerId,
                   CAST(NULL AS nvarchar(255)) AS CustomerName, t.SalesChannel, t.SalesUserId, t.Status, t.IsActive, t.StatusChangedAt, t.AcceptedQuotationId, t.CreatedAt
            {where}
            ORDER BY t.Id DESC OFFSET @skip ROWS FETCH NEXT @size ROWS ONLY;
            """, p)).ToList();
        var codes = await properties.CodesAsync(rows.Select(x => x.PropertyId).ToList(), ct);
        var names = await customers.NamesAsync(rows.Select(x => x.PrimaryCustomerId).ToList(), ct);
        return new PagedResult<TransactionListItem>(rows.Select(x => x with
        {
            PropertyCode = codes.GetValueOrDefault(x.PropertyId), CustomerName = names.GetValueOrDefault(x.PrimaryCustomerId),
        }).ToList(), page, size, total);
    }

    public async Task<TransactionDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.TransactionView);
        var t = await LoadAsync(id, SalesPermissions.TransactionView, ct);
        var parties = (await QueryAsync<PartyDto>("""
            SELECT Id, CustomerId, CAST(NULL AS nvarchar(255)) AS CustomerName, PartyRole, OwnershipPct, ValidFrom, ValidTo
            FROM sal.TransactionParty WHERE TransactionId = @id ORDER BY CASE WHEN ValidTo IS NULL THEN 0 ELSE 1 END, Id;
            """, new { id })).ToList();
        var names = await customers.NamesAsync(parties.Select(x => x.CustomerId).Append(t.PrimaryCustomerId).ToList(), ct);
        var holds = (await QueryAsync<DocRef>("""
            SELECT Id, HoldNo AS No, Status, CAST(NULL AS decimal(19,4)) AS Amount, ExpiresAt AS At FROM sal.Hold WHERE TransactionId = @id ORDER BY Id;
            """, new { id })).ToList();
        var quotations = permissions.Has(SalesPermissions.QuotationView)
            ? (await QueryAsync<DocRef>("""
                SELECT Id, QuotationNo AS No, Status, TotalPrice AS Amount, ValidUntil AS At FROM sal.Quotation WHERE TransactionId = @id AND IsDeleted = 0 ORDER BY Id;
                """, new { id })).ToList()
            : [];
        var deposits = permissions.Has(SalesPermissions.DepositView)
            ? (await QueryAsync<DocRef>("""
                SELECT Id, DepositNo AS No, Status, Amount, CAST(DueDate AS datetime2(3)) AS At FROM sal.Deposit WHERE TransactionId = @id AND IsDeleted = 0 ORDER BY Id;
                """, new { id })).ToList()
            : [];
        var code = (await properties.CodesAsync([t.PropertyId], ct)).GetValueOrDefault(t.PropertyId);
        return new TransactionDto(t.Id, t.TransactionNo, t.LegalEntityId, t.ProjectId, t.SubdivisionId, t.PropertyId, code, t.PrimaryCustomerId,
            names.GetValueOrDefault(t.PrimaryCustomerId), t.SalesChannel, t.AgencyPartnerId, t.SalesUserId, t.OpportunityId, t.Status, t.IsActive,
            t.StatusChangedAt, t.PriceListLineId, t.AcceptedQuotationId, t.CloseReason, t.CreatedAt,
            parties.Select(x => x with { CustomerName = names.GetValueOrDefault(x.CustomerId) }).ToList(), holds, quotations, deposits,
            Convert.ToBase64String(t.RowVersion));
    }

    public async Task<IReadOnlyList<TimelineItem>> TimelineAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.TransactionView);
        await LoadAsync(id, SalesPermissions.TransactionView, ct);
        return (await QueryAsync<TimelineItem>("""
            SELECT Id, FromStatus, ToStatus, Reason, ChangedBy, SourceType, SourceId, CreatedAt FROM sal.TransactionStatusHistory
            WHERE TransactionId = @id ORDER BY Id;
            """, new { id })).ToList();
    }

    /// <summary>
    /// Replaces the current parties (before the sale contract): exactly one BUYER – the primary customer – and BUYER + CO_BUYER shares adding up
    /// to 100 %. Each buying party must be a customer of the legal entity with the consents required for TRANSACTION_CREATE. Old parties are
    /// closed (ValidTo), never deleted.
    /// </summary>
    public async Task<TransactionDto> SetPartiesAsync(long id, PartiesRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(SalesPermissions.PartyManage);
        var rv = Input.RowVersion(r.RowVersion);
        var t = await LoadAsync(id, SalesPermissions.PartyManage, ct);
        if (!SalesStatus.PreContract.Contains(t.Status))
            throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ đổi bên mua khi giao dịch đang giữ chỗ / đặt cọc (trước hợp đồng).");
        var input = r.Parties ?? throw ValidationException.For("parties", "Bắt buộc.");
        if (input.Count is 0 or > 10) throw ValidationException.For("parties", "Từ 1 đến 10 bên.");
        var parties = input.Select((x, i) => (CustomerId: x.CustomerId ?? throw ValidationException.For($"parties[{i}].customerId", "Bắt buộc."),
            Role: Input.OneOf(x.PartyRole, $"parties[{i}].partyRole", SalesStatus.PartyRoles), Pct: x.OwnershipPct)).ToList();
        if (parties.Count(x => x.Role == "BUYER") != 1 || parties.Single(x => x.Role == "BUYER").CustomerId != t.PrimaryCustomerId)
            throw new BusinessRuleException("SAL_PARTY_SHARE_INVALID", "Phải có đúng một bên mua chính (BUYER) là khách hàng của giao dịch.");
        if (parties.GroupBy(x => (x.CustomerId, x.Role)).Any(g => g.Count() > 1))
            throw ValidationException.For("parties", "Một khách hàng không lặp lại cùng vai trò.");
        foreach (var x in parties)
        {
            var owning = x.Role is "BUYER" or "CO_BUYER";
            if (owning != (x.Pct is not null) || x.Pct is <= 0 or > 100)
                throw new BusinessRuleException("SAL_PARTY_SHARE_INVALID", "Tỷ lệ sở hữu chỉ cho bên mua/đồng sở hữu, từ trên 0 đến 100.");
        }
        if (parties.Where(x => x.Pct is not null).Sum(x => x.Pct!.Value) != 100m)
            throw new BusinessRuleException("SAL_PARTY_SHARE_INVALID", "Tổng tỷ lệ sở hữu của bên mua và đồng sở hữu phải bằng 100%.");
        var today = clock.BusinessToday;
        var now = clock.UtcNow;
        foreach (var x in parties.Select(x => x.CustomerId).Distinct()) await CustomerAsync(x, t.LegalEntityId, ct);
        var before = (await GetAsync(id, ct)).Parties.Where(x => x.ValidTo is null).ToList();
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("UPDATE sal.[Transaction] SET UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId WHERE Id = @id AND RowVersion = @rv;",
                    new { id, rv, me.UserId }) == 0)
                throw new ConcurrencyConflictException();
            await ExecAsync("UPDATE sal.TransactionParty SET ValidTo = @now, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId WHERE TransactionId = @id AND ValidTo IS NULL;",
                new { id, now, me.UserId });
            foreach (var x in parties)
            {
                if (x.Role is "BUYER" or "CO_BUYER")
                    await customers.RequireConsentAsync(x.CustomerId, t.LegalEntityId, ConsentActions.TransactionCreate, today, Entity, id, ct);
                await ExecAsync("""
                    INSERT INTO sal.TransactionParty (TenantId, TransactionId, CustomerId, PartyRole, OwnershipPct, ValidFrom, CreatedBy)
                    VALUES (@TenantId, @id, @CustomerId, @Role, @Pct, @now, @UserId);
                    """, new { me.TenantId, id, x.CustomerId, x.Role, x.Pct, now, me.UserId });
                await customers.LinkProjectAsync(x.CustomerId, t.ProjectId, t.LegalEntityId, "TRANSACTION", ct);
            }
            await audit.WriteAsync("SET_PARTIES", Entity, id, before: before.Select(x => new { x.CustomerId, x.PartyRole, x.OwnershipPct }),
                after: parties.Select(x => new { x.CustomerId, PartyRole = x.Role, OwnershipPct = x.Pct }), legalEntityId: t.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    // ------------------------------------------------------------------------------------------------------------------ shared with M09 services

    internal async Task<CustomerSaleInfo> CustomerAsync(long customerId, long legalEntityId, CancellationToken ct)
    {
        var c = await customers.GetAsync(customerId, legalEntityId, ct) ?? throw new NotFoundException("Khách hàng", customerId);
        if (c.Status != "ACTIVE") throw new BusinessRuleException("CRM_CUSTOMER_INACTIVE", "Khách hàng không ở trạng thái hoạt động.");
        return c;
    }

    /// <summary>A customer protected for another owner cannot be taken by someone else (⚠BQ-30; the protection period is set by CRM).</summary>
    internal void CheckProtection(CustomerSaleInfo c, DateTime now)
    {
        if (c.ProtectedUntil is { } until && until > now && c.OwnerUserId is { } owner && owner != me.UserId)
            throw new BusinessRuleException("CRM_CUSTOMER_PROTECTED", "Khách hàng đang được bảo vệ cho người phụ trách khác.");
    }

    /// <summary>
    /// Foreign buyers (⚠BQ-35): a property not open to foreigners refuses; for an eligible one the foreign-ownership quota rule
    /// (SAL_FOREIGN_OWNERSHIP) is not part of this slice, so the sale is refused as not configured rather than assumed allowed.
    /// </summary>
    internal static void CheckForeigner(CustomerSaleInfo c, PropertySaleInfo p, DateOnly today)
    {
        if (!c.IsForeigner) return;
        if (!p.ForeignBuyerEligible)
            throw new BusinessRuleException("SAL_FOREIGN_NOT_ELIGIBLE", "Sản phẩm không thuộc diện người nước ngoài được sở hữu.");
        throw new RuleNotConfiguredException("SAL_FOREIGN_OWNERSHIP", today);
    }

    internal async Task<TxRow> LoadAsync(long id, string permission, CancellationToken ct, bool forUpdate = false)
    {
        var t = await FirstAsync<TxRow>($"""
            SELECT Id, TransactionNo, LegalEntityId, ProjectId, SubdivisionId, PropertyId, PrimaryCustomerId, SalesChannel, AgencyPartnerId, SalesUserId,
                   OpportunityId, Status, IsActive, StatusChangedAt, PriceListLineId, AcceptedQuotationId, CloseReason, CreatedAt, RowVersion
            FROM sal.[Transaction] {(forUpdate ? "WITH (UPDLOCK, ROWLOCK)" : "")} WHERE Id = @id AND IsDeleted = 0;
            """, new { id });
        if (t is null || !(await access.ForPermissionAsync(permission, ct)).Allows(t.ProjectId)) throw new NotFoundException("Giao dịch", id);
        return t;
    }

    internal Task HistoryAsync(long txId, string? from, string to, string? reason, string? sourceType, long? sourceId) =>
        ExecAsync("""
            INSERT INTO sal.TransactionStatusHistory (TenantId, TransactionId, FromStatus, ToStatus, Reason, ChangedBy, SourceType, SourceId)
            VALUES (@TenantId, @txId, @from, @to, @reason, @ChangedBy, @sourceType, @sourceId);
            """, new { TenantId = me.IsAuthenticated ? me.TenantId : 0, txId, from, to, reason, ChangedBy = me.IsAuthenticated ? me.UserId : (long?)null,
            sourceType, sourceId });

    internal async Task MoveTransactionAsync(long txId, string from, string to, string? reason, string sourceType, long sourceId, DateTime now)
    {
        if (await ExecAsync("""
                UPDATE sal.[Transaction] SET Status = @to, StatusChangedAt = @now, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @txId AND Status = @from;
                """, new { txId, from, to, now, me.UserId }) == 0)
            throw new ConflictException("Giao dịch đã thay đổi trạng thái. Tải lại rồi thử lại.", "SAL_TRANSACTION_STALE");
        await HistoryAsync(txId, from, to, reason, sourceType, sourceId);
    }

    private async Task CloseTransactionAsync(long txId, string from, string to, string reason, string sourceType, long sourceId, DateTime now)
    {
        if (await ExecAsync("""
                UPDATE sal.[Transaction] SET Status = @to, IsActive = 0, CloseReason = @reason, StatusChangedAt = @now, UpdatedAt = SYSUTCDATETIME(),
                    UpdatedBy = @UserId
                WHERE Id = @txId AND Status = @from;
                """, new { txId, from, to, reason, now, me.UserId }) == 0)
            throw new ConflictException("Giao dịch đã thay đổi trạng thái. Tải lại rồi thử lại.", "SAL_TRANSACTION_STALE");
        await HistoryAsync(txId, from, to, reason, sourceType, sourceId);
    }

    internal Task ChangePropertyAsync(long propertyId, string to, long txId, string sourceType, long sourceId, string? reason, CancellationToken ct) =>
        statuses.ChangeAsync(new StatusChangeCommand(propertyId, StatusDimensions.Sales, to, "sal", TriggerKinds.Command, SourceType: sourceType,
            SourceId: sourceId, Reason: reason, TransactionId: txId), ct);

    // ------------------------------------------------------------------------------------------------------------------ helpers

    private const string HoldSelect = """
        SELECT h.Id, h.HoldNo, h.TransactionId, t.TransactionNo, h.LegalEntityId, t.ProjectId, t.PropertyId, t.PrimaryCustomerId, t.SalesUserId, h.HeldAt,
               h.ExpiresAt, h.Status, h.ExtendedCount, h.ClosedAt, h.ReleaseReason, h.RowVersion
        """;

    private async Task<HoldRow> HoldRowAsync(long id, string permission, CancellationToken ct)
    {
        var h = await FirstAsync<HoldRow>($"{HoldSelect} FROM sal.Hold h JOIN sal.[Transaction] t ON t.Id = h.TransactionId WHERE h.Id = @id AND h.IsDeleted = 0;",
            new { id });
        if (h is null || !(await access.ForPermissionAsync(permission, ct)).Allows(h.ProjectId)) throw new NotFoundException("Giữ chỗ", id);
        return h;
    }

    private async Task<IReadOnlyList<HoldDto>> DecorateAsync(IReadOnlyList<HoldRow> rows, CancellationToken ct)
    {
        var codes = await properties.CodesAsync(rows.Select(x => x.PropertyId).ToList(), ct);
        var names = await customers.NamesAsync(rows.Select(x => x.PrimaryCustomerId).ToList(), ct);
        var now = clock.UtcNow;
        return rows.Select(h => new HoldDto(h.Id, h.HoldNo, h.TransactionId, h.TransactionNo, h.ProjectId, h.PropertyId, codes.GetValueOrDefault(h.PropertyId),
            h.PrimaryCustomerId, names.GetValueOrDefault(h.PrimaryCustomerId), h.SalesUserId, h.HeldAt, h.ExpiresAt,
            h.Status == "ACTIVE" ? Math.Max(0, (long)(h.ExpiresAt - now).TotalSeconds) : 0, h.Status, h.ExtendedCount, h.ClosedAt, h.ReleaseReason,
            Convert.ToBase64String(h.RowVersion))).ToList();
    }

    internal sealed record HoldRow(long Id, string HoldNo, long TransactionId, string TransactionNo, long LegalEntityId, long ProjectId, long PropertyId,
        long PrimaryCustomerId, long SalesUserId, DateTime HeldAt, DateTime ExpiresAt, string Status, short ExtendedCount, DateTime? ClosedAt,
        string? ReleaseReason, byte[] RowVersion);

    internal sealed record TxRow(long Id, string TransactionNo, long LegalEntityId, long ProjectId, long SubdivisionId, long PropertyId, long PrimaryCustomerId,
        string SalesChannel, long? AgencyPartnerId, long SalesUserId, long? OpportunityId, string Status, bool IsActive, DateTime StatusChangedAt,
        long? PriceListLineId, long? AcceptedQuotationId, string? CloseReason, DateTime CreatedAt, byte[] RowVersion);
}
