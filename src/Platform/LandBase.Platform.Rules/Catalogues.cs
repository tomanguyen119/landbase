using System.Data;
using System.Text.RegularExpressions;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Platform.Rules;

/// <summary>Synchronises catalogue types declared in module code into core.CatalogueType (global, no tenant). Items are never written here.</summary>
public sealed class CatalogueTypeRegistrar(IDbSession db, IModuleRegistry registry) : RepositoryBase(db)
{
    public async Task<int> SyncAsync(CancellationToken ct = default)
    {
        var count = 0;
        await Db.InTransactionAsync(async () =>
        {
            foreach (var t in registry.CatalogueTypes.OrderBy(x => x.TypeCode, StringComparer.Ordinal))
                count += await ExecAsync("""
                    MERGE core.CatalogueType WITH (HOLDLOCK) AS t
                    USING (SELECT @TypeCode AS TypeCode) AS s ON t.TypeCode = s.TypeCode
                    WHEN MATCHED AND (t.OwnerModule <> @OwnerModule OR t.Name <> @Name OR ISNULL(t.Description, N'') <> @Description
                                      OR t.AllowCustomItems <> @AllowCustomItems OR t.AllowChildren <> @AllowChildren OR t.AllowColor <> @AllowColor
                                      OR t.SystemItemsLocked <> @SystemItemsLocked)
                        THEN UPDATE SET OwnerModule = @OwnerModule, Name = @Name, Description = @Description, AllowCustomItems = @AllowCustomItems,
                                        AllowChildren = @AllowChildren, AllowColor = @AllowColor, SystemItemsLocked = @SystemItemsLocked
                    WHEN NOT MATCHED THEN
                        INSERT (TypeCode, OwnerModule, Name, Description, AllowCustomItems, AllowChildren, AllowColor, SystemItemsLocked)
                        VALUES (@TypeCode, @OwnerModule, @Name, @Description, @AllowCustomItems, @AllowChildren, @AllowColor, @SystemItemsLocked);
                    """, new { t.TypeCode, t.OwnerModule, t.Name, t.Description, t.AllowCustomItems, t.AllowChildren, t.AllowColor, t.SystemItemsLocked });
        }, ct: ct);
        return count;
    }
}

public sealed record CatalogueTypeDto(string TypeCode, string OwnerModule, string Name, string Description, bool AllowCustomItems, bool AllowChildren,
    bool AllowColor, bool SystemItemsLocked, int ItemCount, int ActiveCount);
public sealed record CatalogueItemRequest(string? Code, string? Label, int? SortOrder, string? ParentCode, string? ColorHex);
public sealed record CatalogueItemUpdate(string? Label, int? SortOrder, string? ColorHex, string? RowVersion);

/// <summary>
/// Tenant catalogues (ADR-082). Read: any internal user (labels of business lists). Write: core.catalogue.manage. The code of an item never
/// changes; deactivating hides it from new entry and keeps history; deleting is a soft delete allowed only for a tenant item never used
/// (FirstUsedAt is set by <see cref="RequireAsync"/> when a module stores the code; a database trigger refuses the rest). System items – seeded
/// from code on first use in a tenant, or from data that existed before the list became a catalogue – are never deleted.
/// </summary>
public sealed partial class CatalogueService(IDbSession db, IDataContextAccessor ctx, IModuleRegistry registry, IPermissionChecker permissions,
    IAuditLog audit) : RepositoryBase(db), ICatalogue
{
    public const string Entity = "core.CatalogueItem";

    [GeneratedRegex("^[A-Z0-9][A-Z0-9_.\\-]{0,49}$")] private static partial Regex ItemCodePattern();
    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")] private static partial Regex ColorPattern();

    private sealed record Row(long Id, long TypeId, string ItemCode, string Label, int SortOrder, bool IsActive, long? ParentItemId, string? ParentCode,
        string? ColorHex, bool IsSystem, DateTime? FirstUsedAt, byte[] RowVersion, bool ParentActive);

    public IReadOnlyList<CatalogueTypeDto> Types(IReadOnlyDictionary<string, (int Items, int Active)> counts) =>
        registry.CatalogueTypes.OrderBy(t => t.OwnerModule).ThenBy(t => t.Name)
            .Select(t => new CatalogueTypeDto(t.TypeCode, t.OwnerModule, t.Name, t.Description, t.AllowCustomItems, t.AllowChildren, t.AllowColor,
                t.SystemItemsLocked, counts.GetValueOrDefault(t.TypeCode).Items, counts.GetValueOrDefault(t.TypeCode).Active)).ToList();

    /// <summary>Registered types with the tenant's item counts (admin page).</summary>
    public async Task<IReadOnlyList<CatalogueTypeDto>> TypesAsync(CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.CatalogueManage);
        var counts = (await QueryAsync<(string TypeCode, int Items, int Active)>("""
            SELECT t.TypeCode, COUNT(*) AS Items, SUM(CASE WHEN i.IsActive = 1 THEN 1 ELSE 0 END) AS Active
            FROM core.CatalogueItem i JOIN core.CatalogueType t ON t.Id = i.TypeId
            WHERE i.IsDeleted = 0 GROUP BY t.TypeCode;
            """)).ToDictionary(x => x.TypeCode, x => (x.Items, x.Active));
        return Types(counts);
    }

    public async Task<IReadOnlyList<CatalogueItemView>> ItemsAsync(string typeCode, bool includeInactive = false, CancellationToken ct = default)
    {
        var (_, typeId) = await EnsureSeededAsync(typeCode, ct);
        var rows = await LoadAsync(typeId, null);
        // Top-level items in order, each followed by its children in order.
        var roots = rows.Where(r => r.ParentItemId is null).OrderBy(r => r.SortOrder).ThenBy(r => r.Label, StringComparer.CurrentCulture).ToList();
        var result = new List<CatalogueItemView>();
        foreach (var root in roots)
        {
            if (includeInactive || root.IsActive) result.Add(View(typeCode, root));
            foreach (var c in rows.Where(r => r.ParentItemId == root.Id).OrderBy(r => r.SortOrder).ThenBy(r => r.Label, StringComparer.CurrentCulture))
                if (includeInactive || (c.IsActive && root.IsActive)) result.Add(View(typeCode, c));
        }
        return result;
    }

    public async Task<string> RequireAsync(string typeCode, string? code, string field, string? parentCode = null, CancellationToken ct = default)
    {
        var value = (code ?? "").Trim().ToUpperInvariant();
        if (value.Length == 0) throw ValidationException.For(field, "Bắt buộc chọn.");
        var (_, typeId) = await EnsureSeededAsync(typeCode, ct);
        var row = (await LoadAsync(typeId, value)).FirstOrDefault();
        var parent = parentCode?.Trim().ToUpperInvariant();
        if (row is null || !row.IsActive || (row.ParentItemId is not null && !row.ParentActive) || row.ParentCode != parent)
            throw ValidationException.For(field, parent is null
                ? "Giá trị không có trong danh mục hoặc đã ngưng dùng."
                : "Giá trị không có trong danh mục (theo nhóm đã chọn) hoặc đã ngưng dùng.");
        if (row.FirstUsedAt is null
            && await ExecAsync("""
                UPDATE core.CatalogueItem SET FirstUsedAt = SYSUTCDATETIME()
                WHERE Id = @Id AND FirstUsedAt IS NULL AND IsActive = 1 AND IsDeleted = 0;
                """, new { row.Id }) == 0
            && await ScalarAsync<int>("SELECT COUNT(*) FROM core.CatalogueItem WHERE Id = @Id AND IsActive = 1 AND IsDeleted = 0", new { row.Id }) == 0)
            throw ValidationException.For(field, "Giá trị vừa bị ngưng dùng hoặc xóa khỏi danh mục.");
        return value;
    }

    public async Task<CatalogueItemView> CreateAsync(string typeCode, CatalogueItemRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.CatalogueManage);
        var (type, typeId) = await EnsureSeededAsync(typeCode, ct);
        var code = (r.Code ?? "").Trim().ToUpperInvariant();
        if (!ItemCodePattern().IsMatch(code))
            throw ValidationException.For("code", "Mã gồm chữ in hoa, số, '_', '.', '-' (tối đa 50 ký tự) và không đổi được sau khi tạo.");
        var label = Label(r.Label);
        var order = Order(r.SortOrder);
        var color = Color(type, r.ColorHex);
        var parentCode = string.IsNullOrWhiteSpace(r.ParentCode) ? null : r.ParentCode.Trim().ToUpperInvariant();
        if (parentCode is null && !type.AllowCustomItems)
            throw new BusinessRuleException("CATALOGUE_CUSTOM_NOT_ALLOWED", "Danh mục này chỉ cho thêm mục con dưới các nhóm của hệ thống.");
        if (parentCode is not null && !type.AllowChildren)
            throw new BusinessRuleException("CATALOGUE_CHILDREN_NOT_ALLOWED", "Danh mục này chỉ có một cấp.");
        var (tenantId, userId) = Actor();
        return await Db.InTransactionAsync(async () =>
        {
            long? parentId = null;
            if (parentCode is not null)
            {
                var parent = (await LoadAsync(typeId, parentCode)).FirstOrDefault();
                if (parent is null || parent.ParentItemId is not null)
                    throw ValidationException.For("parentCode", "Nhóm cha phải là mục cấp 1 của danh mục này.");
                parentId = parent.Id;
            }
            if (await ScalarAsync<int>("""
                    SELECT COUNT(*) FROM core.CatalogueItem WITH (UPDLOCK, HOLDLOCK) WHERE TypeId = @typeId AND ItemCode = @code AND IsDeleted = 0;
                    """, new { typeId, code }) > 0)
                throw new ConflictException($"Mã {code} đã có trong danh mục.", "CATALOGUE_CODE_EXISTS");
            var id = await ScalarAsync<long>("""
                DECLARE @ids TABLE (Id bigint);
                INSERT core.CatalogueItem (TenantId, TypeId, ItemCode, Label, SortOrder, ParentItemId, ColorHex, IsActive, IsSystem, CreatedBy)
                OUTPUT inserted.Id INTO @ids VALUES (@tenantId, @typeId, @code, @label, @order, @parentId, @color, 1, 0, @userId);
                SELECT Id FROM @ids;
                """, new { tenantId, typeId, code, label, order, parentId, color, userId });
            await audit.WriteAsync("CREATE", Entity, id, null, new { typeCode, code, label, order, parentCode, color }, null, ct);
            return await ViewAsync(typeCode, id);
        }, IsolationLevel.ReadCommitted, ct);
    }

    public async Task<CatalogueItemView> UpdateAsync(long id, CatalogueItemUpdate r, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.CatalogueManage);
        var (type, row) = await ItemAsync(id);
        var label = Label(r.Label);
        var order = r.SortOrder is null ? row.SortOrder : Order(r.SortOrder);
        var color = Color(type, r.ColorHex);
        var rv = RowVersion(r.RowVersion);
        var (_, userId) = Actor();
        return await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE core.CatalogueItem SET Label = @label, SortOrder = @order, ColorHex = @color, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
                    WHERE Id = @id AND RowVersion = @rv AND IsDeleted = 0;
                    """, new { label, order, color, userId, id, rv }) == 0)
                throw new ConflictException("Mục danh mục vừa được người khác thay đổi; tải lại rồi thử lại.");
            await audit.WriteAsync("UPDATE", Entity, id, new { row.Label, row.SortOrder, row.ColorHex }, new { label, order, color }, null, ct);
            return await ViewAsync(type.TypeCode, id);
        }, IsolationLevel.ReadCommitted, ct);
    }

    /// <summary>Hides the item from new entry; records keep the code and the label stays readable (history).</summary>
    public async Task<CatalogueItemView> SetActiveAsync(long id, bool active, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.CatalogueManage);
        var (type, row) = await ItemAsync(id);
        if (!active && row.IsSystem && type.SystemItemsLocked)
            throw new BusinessRuleException("CATALOGUE_SYSTEM_LOCKED", "Mục hệ thống của danh mục này gắn với xử lý của hệ thống: chỉ đổi nhãn / thứ tự, không ngưng dùng.");
        var (_, userId) = Actor();
        return await Db.InTransactionAsync(async () =>
        {
            await ExecAsync("""
                UPDATE core.CatalogueItem SET IsActive = @active, DeactivatedAt = CASE WHEN @active = 1 THEN NULL ELSE SYSUTCDATETIME() END,
                       DeactivatedBy = CASE WHEN @active = 1 THEN NULL ELSE @userId END, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
                WHERE Id = @id AND IsDeleted = 0;
                """, new { active, userId, id });
            await audit.WriteAsync(active ? "ACTIVATE" : "DEACTIVATE", Entity, id, new { row.IsActive }, new { IsActive = active }, null, ct);
            return await ViewAsync(type.TypeCode, id);
        }, IsolationLevel.ReadCommitted, ct);
    }

    /// <summary>Soft delete of a tenant item no record ever used and without children; otherwise CATALOGUE_ITEM_IN_USE (deactivate instead).</summary>
    public async Task DeleteAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.CatalogueManage);
        var (_, row) = await ItemAsync(id);
        if (row.IsSystem) throw new BusinessRuleException("CATALOGUE_ITEM_IN_USE", "Mục hệ thống không xóa được; có thể ngưng dùng.");
        var (_, userId) = Actor();
        await Db.InTransactionAsync(async () =>
        {
            if (await ScalarAsync<int>("SELECT COUNT(*) FROM core.CatalogueItem WHERE ParentItemId = @id AND IsDeleted = 0", new { id }) > 0)
                throw new BusinessRuleException("CATALOGUE_ITEM_IN_USE", "Mục còn mục con; xóa hoặc ngưng dùng các mục con trước.");
            if (await ExecAsync("""
                    UPDATE core.CatalogueItem SET IsDeleted = 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
                    WHERE Id = @id AND IsDeleted = 0 AND IsSystem = 0 AND FirstUsedAt IS NULL;
                    """, new { id, userId }) == 0)
                throw new BusinessRuleException("CATALOGUE_ITEM_IN_USE", "Mục đã được dùng trong dữ liệu nên không xóa được; hãy ngưng dùng.");
            await audit.WriteAsync("DELETE", Entity, id, new { row.ItemCode, row.Label }, null, null, ct);
        }, IsolationLevel.ReadCommitted, ct);
    }

    // ------------------------------------------------------------------------------------------------------------------ helpers

    private CatalogueTypeDefinition Definition(string typeCode) =>
        registry.CatalogueTypes.FirstOrDefault(t => t.TypeCode == typeCode) ?? throw new NotFoundException("Danh mục", typeCode);

    /// <summary>System items are seeded the first time a tenant uses the type (never again: a deleted or relabelled item is not restored).</summary>
    private async Task<(CatalogueTypeDefinition Type, long TypeId)> EnsureSeededAsync(string typeCode, CancellationToken ct)
    {
        var type = Definition(typeCode);
        var typeId = await FirstAsync<long?>("SELECT Id FROM core.CatalogueType WHERE TypeCode = @typeCode", new { typeCode })
                     ?? throw new NotFoundException("Danh mục", typeCode);
        if (type.Seeds.Count == 0 || await ScalarAsync<int>("SELECT COUNT(*) FROM core.CatalogueItem WHERE TypeId = @typeId", new { typeId }) > 0)
            return (type, typeId);
        var (tenantId, userId) = (ctx.Current.TenantId ?? throw new UnauthorizedException(), ctx.Current.UserId);
        await Db.InTransactionAsync(async () =>
        {
            if (await ScalarAsync<int>("SELECT COUNT(*) FROM core.CatalogueItem WITH (UPDLOCK, HOLDLOCK) WHERE TypeId = @typeId", new { typeId }) > 0) return;
            foreach (var s in type.Seeds.Where(s => s.ParentCode is null).Concat(type.Seeds.Where(s => s.ParentCode is not null)))
                await ExecAsync("""
                    INSERT core.CatalogueItem (TenantId, TypeId, ItemCode, Label, SortOrder, ParentItemId, ColorHex, IsActive, IsSystem, CreatedBy)
                    VALUES (@tenantId, @typeId, @Code, @Label, @SortOrder,
                            (SELECT Id FROM core.CatalogueItem WHERE TypeId = @typeId AND ItemCode = @ParentCode AND IsDeleted = 0), @ColorHex, 1, 1, @userId);
                    """, new { tenantId, typeId, s.Code, s.Label, s.SortOrder, s.ParentCode, s.ColorHex, userId });
        }, IsolationLevel.ReadCommitted, ct);
        return (type, typeId);
    }

    private async Task<List<Row>> LoadAsync(long typeId, string? code) =>
        (await QueryAsync<Row>("""
            SELECT i.Id, i.TypeId, i.ItemCode, i.Label, i.SortOrder, i.IsActive, i.ParentItemId, p.ItemCode AS ParentCode, i.ColorHex, i.IsSystem,
                   i.FirstUsedAt, i.RowVersion, CAST(ISNULL(p.IsActive, 1) AS bit) AS ParentActive
            FROM core.CatalogueItem i LEFT JOIN core.CatalogueItem p ON p.Id = i.ParentItemId
            WHERE i.TypeId = @typeId AND i.IsDeleted = 0 AND (@code IS NULL OR i.ItemCode = @code);
            """, new { typeId, code })).ToList();

    private async Task<(CatalogueTypeDefinition Type, Row Row)> ItemAsync(long id)
    {
        var typeCode = await FirstAsync<string>("""
            SELECT t.TypeCode FROM core.CatalogueItem i JOIN core.CatalogueType t ON t.Id = i.TypeId WHERE i.Id = @id AND i.IsDeleted = 0;
            """, new { id }) ?? throw new NotFoundException("Mục danh mục", id);
        var type = Definition(typeCode);
        var row = (await QueryAsync<Row>("""
            SELECT i.Id, i.TypeId, i.ItemCode, i.Label, i.SortOrder, i.IsActive, i.ParentItemId, p.ItemCode AS ParentCode, i.ColorHex, i.IsSystem,
                   i.FirstUsedAt, i.RowVersion, CAST(ISNULL(p.IsActive, 1) AS bit) AS ParentActive
            FROM core.CatalogueItem i LEFT JOIN core.CatalogueItem p ON p.Id = i.ParentItemId WHERE i.Id = @id;
            """, new { id })).Single();
        return (type, row);
    }

    private async Task<CatalogueItemView> ViewAsync(string typeCode, long id) => View(typeCode, (await ItemAsync(id)).Row);

    private static CatalogueItemView View(string typeCode, Row r) =>
        new(r.Id, typeCode, r.ItemCode, r.Label, r.SortOrder, r.IsActive, r.ParentCode, r.ColorHex, r.IsSystem, r.IsSystem || r.FirstUsedAt is not null,
            Convert.ToBase64String(r.RowVersion));

    private static string Label(string? value)
    {
        var label = (value ?? "").Trim();
        if (label.Length is 0 or > 255) throw ValidationException.For("label", "Bắt buộc, tối đa 255 ký tự.");
        return label;
    }

    private static int Order(int? value) =>
        value is null ? 0 : value is >= 0 and <= 100000 ? value.Value : throw ValidationException.For("sortOrder", "Từ 0 đến 100000.");

    private static string? Color(CatalogueTypeDefinition type, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (!type.AllowColor) throw ValidationException.For("colorHex", "Danh mục này không dùng màu.");
        return ColorPattern().IsMatch(value.Trim()) ? value.Trim().ToUpperInvariant() : throw ValidationException.For("colorHex", "Màu dạng #RRGGBB.");
    }

    private static byte[] RowVersion(string? value)
    {
        try { return Convert.FromBase64String(value ?? ""); }
        catch (FormatException) { throw ValidationException.For("rowVersion", "Phiên bản bản ghi không hợp lệ."); }
    }

    private (long TenantId, long UserId) Actor()
    {
        var c = ctx.Current;
        if (c.TenantId is null || c.UserId is null) throw new UnauthorizedException();
        return (c.TenantId.Value, c.UserId.Value);
    }
}
