using System.Text.Json;
using LandBase.Modules.Legal.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Property.Contracts;
using LandBase.Modules.Sales.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Property;

public sealed record PropertyTypeRequest(string? TypeCode, string? TypeName, string? Category, bool? IsResidential, string? DefaultAreaBasis,
    string? Status, string? RowVersion = null);
public sealed record PropertyTypeDto(long Id, string TypeCode, string TypeName, string Category, bool IsResidential, string DefaultAreaBasis,
    string Status, string RowVersion);

public sealed record PropertyRequest(long ProjectId, long? PhaseId, long SubdivisionId, string? PropertyCode, long PropertyTypeId, string? FloorNo,
    string? UnitNo, string? Direction, string? ViewDescription, short? Bedrooms, short? Bathrooms, decimal? NetAreaM2, decimal? GrossAreaM2,
    decimal? LandAreaM2, decimal? ConstructionAreaM2, decimal? FloorAreaM2, string? PriceAreaBasis, string? LandUseTerm, DateOnly? LandUseExpiry,
    bool? ForeignBuyerEligible, JsonElement? Attributes, string? RowVersion = null);

public sealed record PropertyStatuses(string Sales, string Payment, string Construction, string Handover, string Legal, string Occupancy, string Warranty);

public sealed record PropertyDto(long Id, long LegalEntityId, long ProjectId, long? PhaseId, long SubdivisionId, string PropertyCode,
    long PropertyTypeId, string PropertyTypeCode, string Category, string? FloorNo, string? UnitNo, string? Direction, string? ViewDescription,
    short? Bedrooms, short? Bathrooms, decimal? NetAreaM2, decimal? GrossAreaM2, decimal? LandAreaM2, decimal? ConstructionAreaM2,
    decimal? FloorAreaM2, string PriceAreaBasis, string? LandUseTerm, DateOnly? LandUseExpiry, PropertyStatuses Statuses, int StatusVersion,
    int OpenDefectCount, int OpenWarrantyRequestCount, int OpenComplaintCount, bool EligibilityFailed, string? LockReason,
    bool ForeignBuyerEligible, JsonElement? Attributes, string RowVersion);

public sealed record PropertyListQuery(long? ProjectId, long? SubdivisionId, long? PropertyTypeId, string? Direction, short? Bedrooms,
    string? FloorNo, decimal? NetAreaFrom, decimal? NetAreaTo, string? Search, IReadOnlyDictionary<string, string[]> StatusFilters,
    bool? HasOpenDefects, string? Sort, int Page = 1, int PageSize = 50, IReadOnlyList<CustomFieldFilter>? CustomFields = null);

public sealed record StatusCommandRequest(string? Dimension, string? ToStatus, string? Reason, string? ReasonCode, string? RowVersion);
public sealed record LockRequest(string? Reason, string? RowVersion);

public sealed record StatusHistoryDto(long Id, string Dimension, string FromStatus, string ToStatus, string ChangeKind, string TriggerKind,
    string SourceModule, string? SourceType, long? SourceId, string? ReasonCode, string? Reason, DateTime EffectiveAt, DateTime CreatedAt,
    long? ChangedBy, string ChangedByType, int StatusVersion, JsonElement? Warnings);

public sealed record GridCell(long PropertyId, string PropertyCode, string? UnitNo, string PropertyTypeCode, decimal? NetAreaM2,
    PropertyStatuses Statuses, string Status, int OpenDefectCount)
{
    /// <summary>Additive (V180 grid): the building the unit is in – the key of <see cref="InventoryGrid.Layouts"/>.</summary>
    public long SubdivisionId { get; init; }
    public short? Bedrooms { get; init; }
    public short? Bathrooms { get; init; }
    /// <summary>Door direction (N, S, E, W, NE, NW, SE, SW).</summary>
    public string? Direction { get; init; }
    public string? ViewDescription { get; init; }
    /// <summary>
    /// Price before VAT (PriceExVat) of the active price list line – the same line quotations use (latest activated). Null when the unit has
    /// no active price, or when the caller lacks prop.pricelist.view for the project (<see cref="InventoryGrid.PricesVisible"/> false).
    /// Left out of the response when null, so a caller without the permission receives no price field at all.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public decimal? PriceExVat { get; init; }
}
public sealed record GridFloor(string FloorNo, IReadOnlyList<GridCell> Cells);
public sealed record InventoryGrid(long ProjectId, long? SubdivisionId, string ColorBy, IReadOnlyList<GridFloor> Floors,
    IReadOnlyDictionary<string, int> Counts)
{
    /// <summary>Additive (V180): floor layouts (wings / corridor) of the buildings in the grid that have one, by subdivision id.</summary>
    public IReadOnlyDictionary<long, SubdivisionLayout> Layouts { get; init; } = new Dictionary<long, SubdivisionLayout>();
    /// <summary>Whether the caller may see prices (prop.pricelist.view within the project scope).</summary>
    public bool PricesVisible { get; init; }
}
public sealed record SummaryRow(long SubdivisionId, string SubdivisionCode, long PropertyTypeId, string PropertyTypeCode, string Status, int Count);

public sealed record StatusCodeDto(string Code, string LabelVi, string LabelEn, bool IsInitial, bool IsTerminal, string? SemanticGroup, int SortOrder);
public sealed record StatusDimensionDto(string Code, string Name, string OwnerModule, string ChangeMode, IReadOnlyList<StatusCodeDto> Statuses,
    IReadOnlyDictionary<string, IReadOnlyList<string>> DisabledByCategory);
public sealed record StatusCatalogDto(IReadOnlyList<StatusDimensionDto> Dimensions, IReadOnlyList<StatusTransition> Transitions,
    IReadOnlyList<StatusConstraint> Constraints);

/// <summary>
/// M06 slice 1 (06 §3.7): property types, the property register, the inventory grid/summary and the status commands of M06 (lock/unlock,
/// manual override where the configuration allows a COMMAND from M06). Statuses are never edited as fields: every change goes through
/// <see cref="IPropertyStatusService"/>. Data scope: the project of the property must be within the permission's scope (else 404).
/// </summary>
public sealed partial class PropertyService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access,
    IProjectDirectory projects, IPropertyStatusService statuses, IAuditLog audit, ICustomFieldQuery customFields,
    ISalesTransactionDirectory transactions, ILegalHoldQuery legalHolds) : RepositoryBase(db)
{
    public const string EntityName = "prop.Property";
    /// <summary>LD-042: physical attributes of a unit in an active deal cannot be edited.</summary>
    public const string PropertyLocked = "PROPERTY_LOCKED";

    private static readonly IReadOnlySet<string> Categories = new HashSet<string>(StringComparer.Ordinal)
        { "APARTMENT", "SHOPHOUSE", "TOWNHOUSE", "VILLA", "LAND_PLOT", "OFFICETEL", "CONDOTEL", "COMMERCIAL_UNIT", "PARKING", "OTHER", "OFFICE", "WAREHOUSE" };
    private static readonly IReadOnlySet<string> AreaBases = new HashSet<string>(StringComparer.Ordinal) { "NET", "GROSS", "LAND", "FLOOR", "LUMPSUM" };
    private static readonly IReadOnlySet<string> Directions = new HashSet<string>(StringComparer.Ordinal) { "N", "S", "E", "W", "NE", "NW", "SE", "SW" };
    private static readonly IReadOnlySet<string> SalesWithoutTransaction = new HashSet<string>(PropertyStatusRules.Unsold, StringComparer.Ordinal);
    private static readonly IReadOnlyDictionary<string, string> SortColumns = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["propertyCode"] = "p.PropertyCode", ["floorNo"] = "p.FloorNo", ["netAreaM2"] = "p.NetAreaM2", ["salesStatus"] = "p.SalesStatus",
    };

    private const string Columns = """
        p.Id, p.LegalEntityId, p.ProjectId, p.PhaseId, p.SubdivisionId, p.PropertyCode, p.PropertyTypeId, t.TypeCode AS PropertyTypeCode, t.Category,
        p.FloorNo, p.UnitNo, p.Direction, p.ViewDescription, p.Bedrooms, p.Bathrooms, p.NetAreaM2, p.GrossAreaM2, p.LandAreaM2, p.ConstructionAreaM2,
        p.FloorAreaM2, p.PriceAreaBasis, p.LandUseTerm, p.LandUseExpiry, p.SalesStatus, p.PaymentStatus, p.ConstructionStatus, p.HandoverStatus,
        p.LegalStatus, p.OccupancyStatus, p.WarrantyStatus, p.StatusVersion, p.OpenDefectCount, p.OpenWarrantyRequestCount, p.OpenComplaintCount,
        p.EligibilityFailed, p.LockReason, p.ForeignBuyerEligible, p.AttributesJson, p.RowVersion
        """;
    private const string From = "FROM prop.Property p JOIN prop.PropertyType t ON t.Id = p.PropertyTypeId";

    // ------------------------------------------------------------------ property types

    public async Task<IReadOnlyList<PropertyTypeDto>> ListTypesAsync()
    {
        permissions.Ensure(PropertyPermissions.View);
        return (await QueryAsync<TypeRow>("""
            SELECT Id, TypeCode, TypeName, Category, IsResidential, DefaultAreaBasis, Status, RowVersion
            FROM prop.PropertyType WHERE IsDeleted = 0 ORDER BY TypeCode;
            """)).Select(t => t.ToDto()).ToList();
    }

    public async Task<PropertyTypeDto> SaveTypeAsync(long? id, PropertyTypeRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.TypeManage);
        var code = Code(r.TypeCode, "typeCode");
        var name = Text(r.TypeName, "typeName", 255);
        var category = Upper(r.Category);
        if (!Categories.Contains(category)) throw ValidationException.For("category", "Nhóm sản phẩm không hợp lệ.");
        var basis = Upper(r.DefaultAreaBasis);
        if (!AreaBases.Contains(basis)) throw ValidationException.For("defaultAreaBasis", "Cơ sở diện tích tính giá không hợp lệ.");
        var status = string.IsNullOrWhiteSpace(r.Status) ? "ACTIVE" : Upper(r.Status);
        if (status is not ("ACTIVE" or "INACTIVE")) throw ValidationException.For("status", "Trạng thái không hợp lệ.");
        var isResidential = r.IsResidential ?? category is "APARTMENT" or "TOWNHOUSE" or "VILLA" or "CONDOTEL" or "OFFICETEL";
        return await Db.InTransactionAsync(async () =>
        {
            long typeId;
            try
            {
                if (id is null)
                {
                    typeId = await ScalarAsync<long>("""
                        INSERT prop.PropertyType (TenantId, TypeCode, TypeName, Category, IsResidential, DefaultAreaBasis, Status, CreatedBy)
                        OUTPUT inserted.Id VALUES (@TenantId, @code, @name, @category, @isResidential, @basis, @status, @UserId);
                        """, new { me.TenantId, code, name, category, isResidential, basis, status, me.UserId });
                    await audit.WriteAsync("CREATE", "prop.PropertyType", typeId, after: new { code, name, category, basis }, ct: ct);
                }
                else
                {
                    typeId = id.Value;
                    var rowVersion = RowVersion(r.RowVersion);
                    var before = await LoadTypeAsync(typeId) ?? throw new NotFoundException("Loại sản phẩm", typeId);
                    if (before.Category != category && await ScalarAsync<int>(
                            "SELECT COUNT(*) FROM prop.Property WHERE PropertyTypeId = @typeId AND IsDeleted = 0;", new { typeId }) > 0)
                        throw new BusinessRuleException("PROP_TYPE_IN_USE", "Loại đã có sản phẩm: không đổi nhóm sản phẩm (ảnh hưởng cấu hình trạng thái).");
                    var n = await ExecAsync("""
                        UPDATE prop.PropertyType SET TypeCode = @code, TypeName = @name, Category = @category, IsResidential = @isResidential,
                            DefaultAreaBasis = @basis, Status = @status, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                        WHERE Id = @typeId AND IsDeleted = 0 AND RowVersion = @rowVersion;
                        """, new { code, name, category, isResidential, basis, status, me.UserId, typeId, rowVersion });
                    if (n == 0) throw new ConcurrencyConflictException();
                    await audit.WriteAsync("UPDATE", "prop.PropertyType", typeId, before: before.ToDto(), after: new { code, name, category, basis, status }, ct: ct);
                }
            }
            catch (SqlException e) when (e.Number is 2601 or 2627)
            {
                throw new ConflictException($"Mã loại sản phẩm '{code}' đã tồn tại.", "PROP_TYPE_CODE_DUPLICATE");
            }
            return (await LoadTypeAsync(typeId))!.ToDto();
        }, ct: ct);
    }

    private Task<TypeRow?> LoadTypeAsync(long id) => FirstAsync<TypeRow>("""
        SELECT Id, TypeCode, TypeName, Category, IsResidential, DefaultAreaBasis, Status, RowVersion FROM prop.PropertyType WHERE Id = @id AND IsDeleted = 0;
        """, new { id });

    // ------------------------------------------------------------------ properties

    public async Task<PagedResult<PropertyDto>> ListAsync(PropertyListQuery q, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.View);
        var scope = await access.ForPermissionAsync(PropertyPermissions.View, ct);
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 500);
        if (scope.IsEmpty || (q.ProjectId is { } pid && !scope.Allows(pid))) return new PagedResult<PropertyDto>([], page, size, 0);

        var where = new List<string>
        {
            "p.IsDeleted = 0", "(@All = 1 OR p.ProjectId IN @Ids)", "(@ProjectId IS NULL OR p.ProjectId = @ProjectId)",
            "(@SubdivisionId IS NULL OR p.SubdivisionId = @SubdivisionId)", "(@PropertyTypeId IS NULL OR p.PropertyTypeId = @PropertyTypeId)",
            "(@Direction IS NULL OR p.Direction = @Direction)", "(@Bedrooms IS NULL OR p.Bedrooms = @Bedrooms)", "(@FloorNo IS NULL OR p.FloorNo = @FloorNo)",
            "(@NetAreaFrom IS NULL OR p.NetAreaM2 >= @NetAreaFrom)", "(@NetAreaTo IS NULL OR p.NetAreaM2 <= @NetAreaTo)",
            "(@Search IS NULL OR p.PropertyCode LIKE @Search OR p.UnitNo LIKE @Search)",
        };
        var args = new Dapper.DynamicParameters(new
        {
            All = scope.All, Ids = scope.ProjectIds.DefaultIfEmpty(0).ToArray(), q.ProjectId, q.SubdivisionId, q.PropertyTypeId, q.Direction, q.Bedrooms,
            q.FloorNo, q.NetAreaFrom, q.NetAreaTo, Search = Like(q.Search), Skip = (page - 1) * size, Take = size,
        });
        foreach (var (dimension, values) in q.StatusFilters)
        {
            if (!PropertyStatusRules.Columns.TryGetValue(dimension, out var column)) throw ValidationException.For("status", "Chiều trạng thái không hợp lệ.");
            var bad = values.FirstOrDefault(v => !PropertyStatusRules.Codes[dimension].Contains(v));
            if (bad is not null) throw ValidationException.For(column, $"Trạng thái '{bad}' không thuộc chiều {dimension}.");
            if (values.Length == 0) continue;
            where.Add($"p.{column} IN @{column}");
            args.Add(column, values);
        }
        if (q.HasOpenDefects is { } hasDefects) where.Add(hasDefects ? "p.OpenDefectCount > 0" : "p.OpenDefectCount = 0");
        if (q.CustomFields is { Count: > 0 } cf)
        {
            // Custom field filter (ADR-079): ids from the platform service, intersected here with this module's own scope.
            where.Add(CustomFieldFilterSql.Where("p.Id", "@CfIds"));
            args.Add("CfIds", await customFields.MatchingIdsJsonAsync(CustomFieldEntityTypes.Property, cf, ct));
        }
        var order = q.Sort is { Length: > 0 } sort
            ? (SortColumns.TryGetValue(sort.TrimStart('-'), out var col) ? $"{col} {(sort.StartsWith('-') ? "DESC" : "ASC")}, p.Id"
                : throw ValidationException.For("sort", "Trường sắp xếp không hợp lệ."))
            : "p.PropertyCode, p.Id";
        var filter = "WHERE " + string.Join(" AND ", where);
        var total = await ScalarAsync<int>($"SELECT COUNT(*) {From} {filter}", args);
        var items = (await QueryAsync<PropertyRow>($"SELECT {Columns} {From} {filter} ORDER BY {order} OFFSET @Skip ROWS FETCH NEXT @Take ROWS ONLY;", args))
            .Select(r => r.ToDto()).ToList();
        return new PagedResult<PropertyDto>(items, page, size, total);
    }

    public async Task<PropertyDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.View);
        return (await LoadAsync(id, PropertyPermissions.View, ct)).ToDto();
    }

    public async Task<PropertyDto> CreateAsync(PropertyRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.Manage);
        if (!(await access.ForPermissionAsync(PropertyPermissions.Manage, ct)).Allows(r.ProjectId)) throw new NotFoundException("Dự án", r.ProjectId);
        var project = await projects.GetProjectAsync(r.ProjectId, ct) ?? throw new NotFoundException("Dự án", r.ProjectId);
        var v = await ValidateAsync(r, ct);
        var code = Code(r.PropertyCode, "propertyCode");
        return await Db.InTransactionAsync(async () =>
        {
            var id = await InsertAsync(project.LegalEntityId, r, v, code, null, ct);
            return (await LoadRowAsync(id))!.ToDto();
        }, ct: ct);
    }

    /// <summary>Inserts one validated property and audits it (inside the caller's transaction). <paramref name="source"/>: null or "IMPORT".</summary>
    private async Task<long> InsertAsync(long legalEntityId, PropertyRequest r, Validated v, string code, string? source, CancellationToken ct)
    {
        long id;
        try
        {
            // prop.Property has a trigger (V105): OUTPUT must go INTO a table variable.
            id = await ScalarAsync<long>("""
                DECLARE @ids TABLE (Id bigint);
                INSERT prop.Property (TenantId, LegalEntityId, ProjectId, PhaseId, SubdivisionId, PropertyCode, PropertyTypeId, FloorNo, UnitNo,
                    Direction, ViewDescription, Bedrooms, Bathrooms, NetAreaM2, GrossAreaM2, LandAreaM2, ConstructionAreaM2, FloorAreaM2,
                    PriceAreaBasis, LandUseTerm, LandUseExpiry, ForeignBuyerEligible, AttributesJson, CreatedBy)
                OUTPUT inserted.Id INTO @ids
                VALUES (@TenantId, @LegalEntityId, @ProjectId, @PhaseId, @SubdivisionId, @code, @PropertyTypeId, @FloorNo, @UnitNo,
                    @Direction, @ViewDescription, @Bedrooms, @Bathrooms, @NetAreaM2, @GrossAreaM2, @LandAreaM2, @ConstructionAreaM2, @FloorAreaM2,
                    @PriceAreaBasis, @LandUseTerm, @LandUseExpiry, @ForeignBuyerEligible, @AttributesJson, @UserId);
                SELECT Id FROM @ids;
                """, new
            {
                me.TenantId, LegalEntityId = legalEntityId, r.ProjectId, r.PhaseId, r.SubdivisionId, code, r.PropertyTypeId, v.FloorNo, v.UnitNo,
                v.Direction, v.ViewDescription, r.Bedrooms, r.Bathrooms, r.NetAreaM2, r.GrossAreaM2, r.LandAreaM2, r.ConstructionAreaM2,
                r.FloorAreaM2, v.PriceAreaBasis, v.LandUseTerm, r.LandUseExpiry, ForeignBuyerEligible = r.ForeignBuyerEligible ?? true,
                v.AttributesJson, me.UserId,
            });
        }
        catch (SqlException e) when (e.Number is 2601 or 2627)
        {
            throw new ConflictException($"Mã sản phẩm '{code}' đã tồn tại trong dự án.", "PROP_CODE_DUPLICATE");
        }
        await audit.WriteAsync("CREATE", EntityName, id, after: new { code, r.ProjectId, r.SubdivisionId, r.PropertyTypeId, r.NetAreaM2, source },
            legalEntityId: legalEntityId, ct: ct);
        return id;
    }

    /// <summary>
    /// Updates the attributes; statuses are not fields (10 §4). LD-042 (CR-05): the physical attributes the deal captured – type, areas, floor,
    /// direction and the price area basis – are frozen while a sales transaction is active on the unit (read through the Sales contract, and
    /// also while M06's own status says the unit is in a deal): PROPERTY_LOCKED. A survey correction goes through an approved adjustment and a
    /// contract annex, not this edit.
    /// </summary>
    public async Task<PropertyDto> UpdateAsync(long id, PropertyRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.Manage);
        var rowVersion = RowVersion(r.RowVersion);
        var before = await LoadAsync(id, PropertyPermissions.Manage, ct);
        if (r.ProjectId != before.ProjectId) throw ValidationException.For("projectId", "Không chuyển sản phẩm sang dự án khác.");
        if (r.PropertyCode is not null && Code(r.PropertyCode, "propertyCode") != before.PropertyCode)
            throw ValidationException.For("propertyCode", "Không đổi mã sản phẩm.");
        var v = await ValidateAsync(r, ct);
        var physicalChange = r.PropertyTypeId != before.PropertyTypeId || r.NetAreaM2 != before.NetAreaM2 || r.GrossAreaM2 != before.GrossAreaM2
                             || r.LandAreaM2 != before.LandAreaM2 || r.ConstructionAreaM2 != before.ConstructionAreaM2 || r.FloorAreaM2 != before.FloorAreaM2
                             || v.PriceAreaBasis != before.PriceAreaBasis || v.FloorNo != before.FloorNo || v.Direction != before.Direction;
        return await Db.InTransactionAsync(async () =>
        {
            var current = await FirstAsync<(string SalesStatus, long? ActiveTransactionId)>(
                "SELECT SalesStatus, ActiveTransactionId FROM prop.Property WITH (UPDLOCK, ROWLOCK) WHERE Id = @id;", new { id });
            if (physicalChange && (current.ActiveTransactionId is not null || !SalesWithoutTransaction.Contains(current.SalesStatus)
                                   || await transactions.ActiveForPropertyAsync(id, ct) is not null))
                throw new BusinessRuleException(PropertyLocked,
                    "Căn đang có giao dịch: không đổi loại, diện tích, tầng, hướng hoặc cơ sở tính giá (điều chỉnh đo đạc đi qua duyệt + phụ lục HĐ).");
            var n = await ExecAsync("""
                UPDATE prop.Property SET PhaseId = @PhaseId, SubdivisionId = @SubdivisionId, PropertyTypeId = @PropertyTypeId, FloorNo = @FloorNo,
                    UnitNo = @UnitNo, Direction = @Direction, ViewDescription = @ViewDescription, Bedrooms = @Bedrooms, Bathrooms = @Bathrooms,
                    NetAreaM2 = @NetAreaM2, GrossAreaM2 = @GrossAreaM2, LandAreaM2 = @LandAreaM2, ConstructionAreaM2 = @ConstructionAreaM2,
                    FloorAreaM2 = @FloorAreaM2, PriceAreaBasis = @PriceAreaBasis, LandUseTerm = @LandUseTerm, LandUseExpiry = @LandUseExpiry,
                    ForeignBuyerEligible = @ForeignBuyerEligible, AttributesJson = @AttributesJson, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @id AND IsDeleted = 0 AND RowVersion = @rowVersion;
                """, new
            {
                r.PhaseId, r.SubdivisionId, r.PropertyTypeId, v.FloorNo, v.UnitNo, v.Direction, v.ViewDescription, r.Bedrooms, r.Bathrooms, r.NetAreaM2,
                r.GrossAreaM2, r.LandAreaM2, r.ConstructionAreaM2, r.FloorAreaM2, v.PriceAreaBasis, v.LandUseTerm, r.LandUseExpiry,
                ForeignBuyerEligible = r.ForeignBuyerEligible ?? before.ForeignBuyerEligible, v.AttributesJson, me.UserId, id, rowVersion,
            });
            if (n == 0) throw new ConcurrencyConflictException();
            var after = (await LoadRowAsync(id))!.ToDto();
            await audit.WriteAsync("UPDATE", EntityName, id, before: before.ToDto() with { Attributes = null },
                after: after with { Attributes = null }, legalEntityId: before.LegalEntityId, ct: ct);
            return after;
        }, ct: ct);
    }

    // ------------------------------------------------------------------ status commands of M06

    public Task<StatusChangeResult> LockAsync(long id, LockRequest r, bool locked, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.Lock);
        var reason = Text(r.Reason, "reason", 500);
        return ApplyAsync(id, PropertyPermissions.Lock, StatusDimensions.Sales, locked ? "LOCKED" : "AVAILABLE", reason, null, r.RowVersion,
            locked ? "LOCK" : "UNLOCK", ct);
    }

    /// <summary>
    /// Suspend (ADR-114): an unsold unit (NOT_RELEASED, READY_FOR_SALE, AVAILABLE, LOCKED) is withdrawn from sale for a legal/technical reason;
    /// no hold/booking can be placed (the sales module needs AVAILABLE). Resume: back to READY_FOR_SALE when the unit has an active price,
    /// else NOT_RELEASED – opening for sale again is the release command (sales gate + price re-checked). Reason mandatory, history recorded.
    /// </summary>
    public async Task<StatusChangeResult> SuspendAsync(long id, LockRequest r, bool suspend, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.Suspend);
        var reason = Text(r.Reason, "reason", 500);
        var to = "SUSPENDED";
        if (!suspend)
            to = await ScalarAsync<int>("""
                SELECT CASE WHEN EXISTS (
                    SELECT 1 FROM prop.PriceListLine l
                    JOIN prop.PriceListVersion v ON v.Id = l.PriceListVersionId AND v.Status = 'ACTIVE' AND v.IsDeleted = 0
                    JOIN prop.PriceList pl ON pl.Id = v.PriceListId AND pl.IsDeleted = 0 AND pl.Status = 'ACTIVE'
                    WHERE l.PropertyId = @id) THEN 1 ELSE 0 END;
                """, new { id }) == 1 ? "READY_FOR_SALE" : "NOT_RELEASED";
        return await ApplyAsync(id, PropertyPermissions.Suspend, StatusDimensions.Sales, to, reason, null, r.RowVersion,
            suspend ? "SUSPEND" : "RESUME", ct);
    }

    /// <summary>Manual change (06 §3.7 status-changes): only transitions configured as a COMMAND of M06; reason mandatory.</summary>
    public Task<StatusChangeResult> ChangeStatusAsync(long id, StatusCommandRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.StatusChange);
        var reason = Text(r.Reason, "reason", 1000);
        return ApplyAsync(id, PropertyPermissions.StatusChange, Upper(r.Dimension), Upper(r.ToStatus), reason, r.ReasonCode, r.RowVersion,
            "STATUS_CHANGE", ct);
    }

    public async Task<StatusChangePreview> PreviewStatusAsync(long id, StatusCommandRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.View);
        var unit = await LoadAsync(id, PropertyPermissions.View, ct);
        // ADR-122 (LD-014): re-releasing a cancelled unit under an active legal hold is refused – shown in the preview as well.
        if (IsRerelease(unit, Upper(r.Dimension)) && await legalHolds.ActiveAsync(id, null, ct) is { Count: > 0 } held)
            return new StatusChangePreview(false, unit.SalesStatus, LegalCodes.LegalHoldActive,
                $"Căn đang bị phong tỏa pháp lý ({string.Join(", ", held.Select(h => h.HoldNo))}) – không mở bán lại.", null, []);
        return await statuses.PreviewAsync(new StatusChangeCommand(id, Upper(r.Dimension), Upper(r.ToStatus), "prop", TriggerKinds.Command,
            Reason: r.Reason, ReasonCode: r.ReasonCode), ct);
    }

    private async Task<StatusChangeResult> ApplyAsync(long id, string permission, string dimension, string toStatus, string reason, string? reasonCode,
        string? rowVersionText, string auditAction, CancellationToken ct)
    {
        var rowVersion = RowVersion(rowVersionText);
        var before = await LoadAsync(id, permission, ct);
        if (IsRerelease(before, dimension)) await legalHolds.EnsureNotHeldAsync(id, null, "mở bán lại căn đã hủy giao dịch", ct);
        return await Db.InTransactionAsync(async () =>
        {
            var current = await FirstAsync<(int StatusVersion, byte[] RowVersion)>(
                "SELECT StatusVersion, RowVersion FROM prop.Property WITH (UPDLOCK, ROWLOCK) WHERE Id = @id AND IsDeleted = 0;", new { id });
            if (current.RowVersion is null || !current.RowVersion.AsSpan().SequenceEqual(rowVersion)) throw new ConcurrencyConflictException();
            var result = await statuses.ChangeAsync(new StatusChangeCommand(id, dimension, toStatus, "prop", TriggerKinds.Command,
                SourceType: "ManualCommand", ReasonCode: reasonCode, Reason: reason, ExpectedStatusVersion: current.StatusVersion), ct);
            await audit.WriteAsync(auditAction, EntityName, id, before: new { dimension, status = result.FromStatus },
                after: new { dimension, status = result.ToStatus, reason, result.StatusVersion }, legalEntityId: before.LegalEntityId, ct: ct);
            return result;
        }, ct: ct);
    }

    /// <summary>Re-release (10 §5.1): a SALES change out of CANCELLED – refused while a legal hold is active on the unit (ADR-122).</summary>
    private static bool IsRerelease(PropertyRow unit, string dimension) => dimension == StatusDimensions.Sales && unit.SalesStatus == "CANCELLED";

    public async Task<IReadOnlyList<StatusHistoryDto>> HistoryAsync(long id, string? dimension, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.View);
        await LoadAsync(id, PropertyPermissions.View, ct);
        var dim = string.IsNullOrWhiteSpace(dimension) ? null : Upper(dimension);
        if (dim is not null && !PropertyStatusRules.Codes.ContainsKey(dim)) throw ValidationException.For("dimension", "Chiều trạng thái không hợp lệ.");
        return (await QueryAsync<HistoryRow>("""
            SELECT Id, DimensionCode, FromStatus, ToStatus, ChangeKind, TriggerKind, SourceModule, SourceType, SourceId, ReasonCode, Reason,
                   EffectiveAt, CreatedAt, ChangedBy, ChangedByType, StatusVersion, ConstraintWarningsJson
            FROM prop.PropertyStatusHistory WHERE PropertyId = @id AND (@dim IS NULL OR DimensionCode = @dim)
            ORDER BY Id DESC;
            """, new { id, dim })).Select(h => h.ToDto()).ToList();
    }

    // ------------------------------------------------------------------ inventory

    public async Task<InventoryGrid> GridAsync(long projectId, long? subdivisionId, string? colorBy, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.View);
        if (!(await access.ForPermissionAsync(PropertyPermissions.View, ct)).Allows(projectId)) throw new NotFoundException("Dự án", projectId);
        var dimension = string.IsNullOrWhiteSpace(colorBy) ? StatusDimensions.Sales : Upper(colorBy);
        if (!PropertyStatusRules.Columns.ContainsKey(dimension)) throw ValidationException.For("colorBy", "Chiều trạng thái không hợp lệ.");
        var rows = (await QueryAsync<PropertyRow>($"""
            SELECT {Columns} {From}
            WHERE p.IsDeleted = 0 AND p.ProjectId = @projectId AND (@subdivisionId IS NULL OR p.SubdivisionId = @subdivisionId);
            """, new { projectId, subdivisionId })).Select(r => r.ToDto()).ToList();
        // Prices only for a caller who may read price lists of this project (same rule as GET .../active-price).
        var pricesVisible = permissions.Has(PropertyPermissions.PriceListView)
            && (await access.ForPermissionAsync(PropertyPermissions.PriceListView, ct)).Allows(projectId);
        var prices = pricesVisible
            ? (await QueryAsync<(long PropertyId, decimal PriceExVat)>("""
                SELECT x.PropertyId, x.PriceExVat FROM (
                    SELECT l.PropertyId, l.PriceExVat,
                           ROW_NUMBER() OVER (PARTITION BY l.PropertyId ORDER BY v.ActivatedAt DESC, l.Id DESC) AS rn
                    FROM prop.PriceListLine l
                    JOIN prop.PriceListVersion v ON v.Id = l.PriceListVersionId AND v.Status = 'ACTIVE' AND v.IsDeleted = 0
                    JOIN prop.PriceList pl ON pl.Id = v.PriceListId AND pl.IsDeleted = 0 AND pl.Status = 'ACTIVE'
                    JOIN prop.Property p ON p.Id = l.PropertyId AND p.IsDeleted = 0
                    WHERE p.ProjectId = @projectId AND (@subdivisionId IS NULL OR p.SubdivisionId = @subdivisionId)) x
                WHERE x.rn = 1;
                """, new { projectId, subdivisionId })).ToDictionary(x => x.PropertyId, x => x.PriceExVat)
            : new Dictionary<long, decimal>();
        var floors = rows.GroupBy(p => p.FloorNo ?? "-")
            .OrderByDescending(g => int.TryParse(g.Key, out var n) ? n : int.MinValue).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new GridFloor(g.Key, g.OrderBy(p => p.UnitNo ?? p.PropertyCode, StringComparer.Ordinal)
                .Select(p => new GridCell(p.Id, p.PropertyCode, p.UnitNo, p.PropertyTypeCode, p.NetAreaM2, p.Statuses, StatusOf(p.Statuses, dimension),
                    p.OpenDefectCount)
                {
                    SubdivisionId = p.SubdivisionId, Bedrooms = p.Bedrooms, Bathrooms = p.Bathrooms, Direction = p.Direction,
                    ViewDescription = p.ViewDescription, PriceExVat = prices.TryGetValue(p.Id, out var price) ? price : null,
                }).ToList()))
            .ToList();
        var counts = rows.GroupBy(p => StatusOf(p.Statuses, dimension)).ToDictionary(g => g.Key, g => g.Count());
        var inGrid = rows.Select(p => p.SubdivisionId).ToHashSet();
        var layouts = (await projects.ListSubdivisionLayoutsAsync(projectId, ct)).Where(x => inGrid.Contains(x.Key))
            .ToDictionary(x => x.Key, x => x.Value);
        return new InventoryGrid(projectId, subdivisionId, dimension, floors, counts) { Layouts = layouts, PricesVisible = pricesVisible };
    }

    public async Task<IReadOnlyList<SummaryRow>> SummaryAsync(long projectId, string? dimension, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.View);
        if (!(await access.ForPermissionAsync(PropertyPermissions.View, ct)).Allows(projectId)) throw new NotFoundException("Dự án", projectId);
        var dim = string.IsNullOrWhiteSpace(dimension) ? StatusDimensions.Sales : Upper(dimension);
        if (!PropertyStatusRules.Columns.TryGetValue(dim, out var column)) throw ValidationException.For("dimension", "Chiều trạng thái không hợp lệ.");
        // Column name from the whitelist above, never from the request.
        var rows = (await QueryAsync<(long SubdivisionId, long PropertyTypeId, string PropertyTypeCode, string Status, int Count)>($"""
            SELECT p.SubdivisionId, p.PropertyTypeId, t.TypeCode, p.{column}, COUNT(*)
            FROM prop.Property p JOIN prop.PropertyType t ON t.Id = p.PropertyTypeId
            WHERE p.IsDeleted = 0 AND p.ProjectId = @projectId
            GROUP BY p.SubdivisionId, p.PropertyTypeId, t.TypeCode, p.{column};
            """, new { projectId })).ToList();
        var codes = (await projects.ListSubdivisionsAsync(projectId, ct)).ToDictionary(s => s.Id, s => s.SubdivisionCode);
        return rows.Select(r => new SummaryRow(r.SubdivisionId, codes.GetValueOrDefault(r.SubdivisionId, "?"), r.PropertyTypeId, r.PropertyTypeCode,
                r.Status, r.Count))
            .OrderBy(r => r.SubdivisionCode, StringComparer.Ordinal).ThenBy(r => r.PropertyTypeCode, StringComparer.Ordinal)
            .ThenBy(r => r.Status, StringComparer.Ordinal).ToList();
    }

    public async Task<StatusCatalogDto> CatalogAsync()
    {
        permissions.Ensure(PropertyPermissions.View);
        var dims = (await QueryAsync<(string DimensionCode, string Name, string OwnerModule, string ChangeMode)>(
            "SELECT DimensionCode, Name, OwnerModule, ChangeMode FROM prop.PropertyStatusDimension ORDER BY SortOrder;")).ToList();
        var codes = (await QueryAsync<(string DimensionCode, string StatusCode, string DefaultLabelVi, string DefaultLabelEn, bool IsInitial,
            bool IsTerminal, string? SemanticGroup, int SortOrder)>("""
            SELECT DimensionCode, StatusCode, DefaultLabelVi, DefaultLabelEn, IsInitial, IsTerminal, SemanticGroup, SortOrder
            FROM prop.PropertyStatusCode ORDER BY DimensionCode, SortOrder;
            """)).ToLookup(c => c.DimensionCode);
        return new StatusCatalogDto(dims.Select(d => new StatusDimensionDto(d.DimensionCode, d.Name, d.OwnerModule, d.ChangeMode,
                codes[d.DimensionCode].Select(c => new StatusCodeDto(c.StatusCode, c.DefaultLabelVi, c.DefaultLabelEn, c.IsInitial, c.IsTerminal,
                    c.SemanticGroup, c.SortOrder)).ToList(),
                PropertyStatusRules.DisabledByCategory.Where(x => x.Value.ContainsKey(d.DimensionCode))
                    .ToDictionary(x => x.Key, x => (IReadOnlyList<string>)x.Value[d.DimensionCode].Order(StringComparer.Ordinal).ToList()))).ToList(),
            PropertyStatusRules.Transitions, PropertyStatusRules.Constraints);
    }

    // ------------------------------------------------------------------ helpers

    private static string StatusOf(PropertyStatuses s, string dimension) => dimension switch
    {
        StatusDimensions.Sales => s.Sales, StatusDimensions.Payment => s.Payment, StatusDimensions.Construction => s.Construction,
        StatusDimensions.Handover => s.Handover, StatusDimensions.Legal => s.Legal, StatusDimensions.Occupancy => s.Occupancy,
        _ => s.Warranty,
    };

    private sealed record Validated(string? FloorNo, string? UnitNo, string? Direction, string? ViewDescription, string PriceAreaBasis,
        string? LandUseTerm, string? AttributesJson);

    private async Task<Validated> ValidateAsync(PropertyRequest r, CancellationToken ct)
    {
        var subdivision = await projects.GetSubdivisionAsync(r.SubdivisionId, ct);
        if (subdivision is null || subdivision.ProjectId != r.ProjectId) throw ValidationException.For("subdivisionId", "Phân khu không thuộc dự án.");
        if (r.PhaseId is { } phaseId && await projects.GetPhaseProjectIdAsync(phaseId, ct) != r.ProjectId)
            throw ValidationException.For("phaseId", "Giai đoạn không thuộc dự án.");
        var type = await LoadTypeAsync(r.PropertyTypeId);
        if (type is not { Status: "ACTIVE" }) throw ValidationException.For("propertyTypeId", "Loại sản phẩm không tồn tại hoặc đã ngừng dùng.");
        var basis = string.IsNullOrWhiteSpace(r.PriceAreaBasis) ? type.DefaultAreaBasis : Upper(r.PriceAreaBasis);
        if (!AreaBases.Contains(basis)) throw ValidationException.For("priceAreaBasis", "Cơ sở diện tích tính giá không hợp lệ.");
        foreach (var (value, field) in new[] { (r.NetAreaM2, "netAreaM2"), (r.GrossAreaM2, "grossAreaM2"), (r.LandAreaM2, "landAreaM2"),
                     (r.ConstructionAreaM2, "constructionAreaM2"), (r.FloorAreaM2, "floorAreaM2") })
            if (value is <= 0) throw ValidationException.For(field, "Diện tích phải lớn hơn 0.");
        var basisArea = basis switch { "NET" => r.NetAreaM2, "GROSS" => r.GrossAreaM2, "LAND" => r.LandAreaM2, "FLOOR" => r.FloorAreaM2, _ => 1m };
        if (basisArea is null) throw ValidationException.For("priceAreaBasis", $"Thiếu diện tích dùng làm cơ sở tính giá ({basis}).");
        if (r.Bedrooms is < 0 || r.Bathrooms is < 0) throw ValidationException.For("bedrooms", "Không âm.");
        var direction = string.IsNullOrWhiteSpace(r.Direction) ? null : Upper(r.Direction);
        if (direction is not null && !Directions.Contains(direction)) throw ValidationException.For("direction", "Hướng không hợp lệ.");
        var term = string.IsNullOrWhiteSpace(r.LandUseTerm) ? null : Upper(r.LandUseTerm);
        if (term is not (null or "LONG_TERM" or "FIXED_TERM")) throw ValidationException.For("landUseTerm", "Thời hạn sử dụng đất không hợp lệ.");
        if (term == "FIXED_TERM" && r.LandUseExpiry is null) throw ValidationException.For("landUseExpiry", "Đất có thời hạn phải có ngày hết hạn.");
        string? attributes = null;
        if (r.Attributes is { ValueKind: not JsonValueKind.Null and not JsonValueKind.Undefined } a)
        {
            if (a.ValueKind != JsonValueKind.Object) throw ValidationException.For("attributes", "Thuộc tính bổ sung phải là object JSON.");
            attributes = a.GetRawText();
            if (attributes.Length > 8000) throw ValidationException.For("attributes", "Thuộc tính bổ sung tối đa 8000 ký tự.");
        }
        return new Validated(Optional(r.FloorNo, "floorNo", 10), Optional(r.UnitNo, "unitNo", 20), direction, Optional(r.ViewDescription, "viewDescription", 255),
            basis, term, attributes);
    }

    private async Task<PropertyRow> LoadAsync(long id, string permission, CancellationToken ct)
    {
        var row = await LoadRowAsync(id) ?? throw new NotFoundException("Sản phẩm", id);
        if (!(await access.ForPermissionAsync(permission, ct)).Allows(row.ProjectId)) throw new NotFoundException("Sản phẩm", id);
        return row;
    }

    private Task<PropertyRow?> LoadRowAsync(long id) => FirstAsync<PropertyRow>($"SELECT {Columns} {From} WHERE p.Id = @id AND p.IsDeleted = 0;", new { id });

    private static string Upper(string? s) => (s ?? "").Trim().ToUpperInvariant();

    private static string Code(string? value, string field)
    {
        var code = Upper(value);
        if (!System.Text.RegularExpressions.Regex.IsMatch(code, "^[A-Z0-9][A-Z0-9_.-]{0,49}$"))
            throw ValidationException.For(field, "Mã chỉ gồm chữ, số, '_', '.', '-' (tối đa 50 ký tự).");
        return code;
    }

    private static string Text(string? value, string field, int max)
    {
        var text = (value ?? "").Trim();
        if (text.Length == 0 || text.Length > max) throw ValidationException.For(field, $"Bắt buộc, tối đa {max} ký tự.");
        return text;
    }

    private static string? Optional(string? value, string field, int max)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        if (text.Length > max) throw ValidationException.For(field, $"Tối đa {max} ký tự.");
        return text;
    }

    private static byte[] RowVersion(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new RowVersionRequiredException();
        try { return Convert.FromBase64String(value); }
        catch (FormatException) { throw ValidationException.For("rowVersion", "rowVersion không hợp lệ."); }
    }

    private sealed record TypeRow(long Id, string TypeCode, string TypeName, string Category, bool IsResidential, string DefaultAreaBasis, string Status,
        byte[] RowVersion)
    {
        public PropertyTypeDto ToDto() => new(Id, TypeCode, TypeName, Category, IsResidential, DefaultAreaBasis, Status, Convert.ToBase64String(RowVersion));
    }

    private sealed record PropertyRow(long Id, long LegalEntityId, long ProjectId, long? PhaseId, long SubdivisionId, string PropertyCode,
        long PropertyTypeId, string PropertyTypeCode, string Category, string? FloorNo, string? UnitNo, string? Direction, string? ViewDescription,
        short? Bedrooms, short? Bathrooms, decimal? NetAreaM2, decimal? GrossAreaM2, decimal? LandAreaM2, decimal? ConstructionAreaM2,
        decimal? FloorAreaM2, string PriceAreaBasis, string? LandUseTerm, DateOnly? LandUseExpiry, string SalesStatus, string PaymentStatus,
        string ConstructionStatus, string HandoverStatus, string LegalStatus, string OccupancyStatus, string WarrantyStatus, int StatusVersion,
        int OpenDefectCount, int OpenWarrantyRequestCount, int OpenComplaintCount, bool EligibilityFailed, string? LockReason,
        bool ForeignBuyerEligible, string? AttributesJson, byte[] RowVersion)
    {
        public PropertyDto ToDto() => new(Id, LegalEntityId, ProjectId, PhaseId, SubdivisionId, PropertyCode, PropertyTypeId, PropertyTypeCode, Category,
            FloorNo, UnitNo, Direction, ViewDescription, Bedrooms, Bathrooms, NetAreaM2, GrossAreaM2, LandAreaM2, ConstructionAreaM2, FloorAreaM2,
            PriceAreaBasis, LandUseTerm, LandUseExpiry,
            new PropertyStatuses(SalesStatus, PaymentStatus, ConstructionStatus, HandoverStatus, LegalStatus, OccupancyStatus, WarrantyStatus),
            StatusVersion, OpenDefectCount, OpenWarrantyRequestCount, OpenComplaintCount, EligibilityFailed, LockReason, ForeignBuyerEligible,
            AttributesJson is null ? null : JsonDocument.Parse(AttributesJson).RootElement.Clone(), Convert.ToBase64String(RowVersion));
    }

    private sealed record HistoryRow(long Id, string DimensionCode, string FromStatus, string ToStatus, string ChangeKind, string TriggerKind,
        string SourceModule, string? SourceType, long? SourceId, string? ReasonCode, string? Reason, DateTime EffectiveAt, DateTime CreatedAt,
        long? ChangedBy, string ChangedByType, int StatusVersion, string? ConstraintWarningsJson)
    {
        public StatusHistoryDto ToDto() => new(Id, DimensionCode, FromStatus, ToStatus, ChangeKind, TriggerKind, SourceModule, SourceType, SourceId,
            ReasonCode, Reason, EffectiveAt, CreatedAt, ChangedBy, ChangedByType, StatusVersion,
            ConstraintWarningsJson is null ? null : JsonDocument.Parse(ConstraintWarningsJson).RootElement.Clone());
    }
}
