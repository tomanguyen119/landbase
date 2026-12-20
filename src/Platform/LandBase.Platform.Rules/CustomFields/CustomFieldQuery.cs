using System.Data;
using System.Globalization;
using System.Text.Json;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Platform.Rules.CustomFields;

/// <summary>
/// List filters on custom-field values (ADR-079). Kept apart from <see cref="CustomFieldValueService"/>: module list services depend on it,
/// and the value service depends on the module adapters, so one class for both would be a dependency cycle.
/// </summary>
public sealed class CustomFieldQuery(IDbSession db, IPermissionChecker permissions) : RepositoryBase(db), ICustomFieldQuery
{
    /// <inheritdoc />
    public async Task<string> MatchingIdsJsonAsync(string entityType, IReadOnlyList<CustomFieldFilter> filters, CancellationToken ct = default)
    {
        var type = (entityType ?? "").Trim().ToUpperInvariant();
        if (filters.Count == 0) throw new ArgumentException("No filter.", nameof(filters));
        var sensitiveAllowed = permissions.Has(PlatformPermissions.CustomFieldSensitiveView);
        var codes = filters.Select(f => f.FieldCode.Trim().ToUpperInvariant()).Distinct().ToArray();
        var defs = (await QueryAsync<CustomFieldAdministration.DefinitionRow>($"""
            SELECT {CustomFieldAdministration.DefinitionColumns} FROM core.CustomFieldDefinition
            WHERE EntityType = @type AND FieldCode IN @codes AND IsDeleted = 0 AND IsActive = 1;
            """, new { type, codes })).ToDictionary(d => d.FieldCode, StringComparer.Ordinal);
        var parts = new List<string>();
        var empties = new List<string>();
        var args = new Dapper.DynamicParameters();
        var i = 0;
        foreach (var f in filters)
        {
            var code = f.FieldCode.Trim().ToUpperInvariant();
            if (!defs.TryGetValue(code, out var d)) throw ValidationException.For("cf." + code, "Trường lọc không tồn tại hoặc đã ngừng dùng.");
            if (d.IsSensitive && !sensitiveAllowed)
                throw new ForbiddenException($"Lọc theo trường nhạy cảm '{d.Label}' cần quyền {PlatformPermissions.CustomFieldSensitiveView}.");
            var p = $"f{i++}";
            args.Add(p, d.Id);
            var conds = new List<string>();
            ValidationException Bad(string m) => ValidationException.For("cf." + code, $"{d.Label}: {m}");
            if (f.Empty)
            {
                // "Chưa nhập" (ADR-096): the record holds no value of the field (a cleared value is a deleted row).
                if (f.Value is not null || f.Min is not null || f.Max is not null) throw Bad("lọc \"chưa nhập\" không đi cùng giá trị.");
                empties.Add($"SELECT v.EntityId FROM core.CustomFieldValue v WHERE v.FieldId = @{p}");
                continue;
            }
            decimal Num(string s) => decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var x) ? x : throw Bad("phải là số.");
            DateTime Day(string s) => DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var x)
                ? x.ToDateTime(TimeOnly.MinValue) : throw Bad("phải là ngày yyyy-MM-dd.");
            switch (d.DataType)
            {
                case CustomFieldTypes.Text or CustomFieldTypes.LongText:
                    if (f.Value is { } t) { conds.Add($"v.ValueText LIKE @{p}v"); args.Add(p + "v", Like(t)); }
                    break;
                case CustomFieldTypes.Select:
                    if (f.Value is { } s) { conds.Add($"v.ValueText IN @{p}v"); args.Add(p + "v", SplitCodes(s)); }
                    break;
                case CustomFieldTypes.MultiSelect:
                    if (f.Value is { } m)
                    {
                        conds.Add($"EXISTS (SELECT 1 FROM {SqlCompat.OpenJson("v.ValueText")} j WHERE j.[value] IN @{p}v)");
                        args.Add(p + "v", SplitCodes(m));
                    }
                    break;
                case CustomFieldTypes.Number or CustomFieldTypes.Money:
                    if (f.Value is { } n) { conds.Add($"v.ValueNumber = @{p}v"); args.Add(p + "v", Num(n)); }
                    if (f.Min is { } lo) { conds.Add($"v.ValueNumber >= @{p}lo"); args.Add(p + "lo", Num(lo)); }
                    if (f.Max is { } hi) { conds.Add($"v.ValueNumber <= @{p}hi"); args.Add(p + "hi", Num(hi)); }
                    break;
                case CustomFieldTypes.Date:
                    if (f.Value is { } dv) { conds.Add($"v.ValueDate = @{p}v"); args.Add(p + "v", Day(dv), DbType.Date); }
                    if (f.Min is { } dlo) { conds.Add($"v.ValueDate >= @{p}lo"); args.Add(p + "lo", Day(dlo), DbType.Date); }
                    if (f.Max is { } dhi) { conds.Add($"v.ValueDate <= @{p}hi"); args.Add(p + "hi", Day(dhi), DbType.Date); }
                    break;
                case CustomFieldTypes.Boolean:
                    if (f.Value is { } b)
                    {
                        conds.Add($"v.ValueBool = @{p}v");
                        args.Add(p + "v", bool.TryParse(b, out var bb) ? bb : throw Bad("phải là true / false."));
                    }
                    break;
                case CustomFieldTypes.User:
                    if (f.Value is { } u) { conds.Add($"v.ValueUserId = @{p}v"); args.Add(p + "v", long.TryParse(u, out var uid) ? uid : throw Bad("phải là mã người dùng.")); }
                    break;
            }
            if (f.Value is null && (f.Min is not null || f.Max is not null) && !(CustomFieldTypes.IsNumeric(d.DataType) || d.DataType == CustomFieldTypes.Date))
                throw Bad("chỉ trường số / tiền / ngày lọc theo khoảng.");
            if (conds.Count == 0) throw Bad("thiếu giá trị lọc.");
            parts.Add($"SELECT v.EntityId FROM core.CustomFieldValue v WHERE v.FieldId = @{p} AND {string.Join(" AND ", conds)}");
        }
        var ids = parts.Count == 0 ? null : (await QueryAsync<long>(string.Join("\nINTERSECT\n", parts) + ";", args)).ToList();
        var outIds = empties.Count == 0 ? [] : (await QueryAsync<long>(string.Join("\nUNION\n", empties) + ";", args)).ToList();
        return JsonSerializer.Serialize(new { @in = ids, @out = outIds });
    }

    private static string[] SplitCodes(string s) =>
        s.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(c => c.ToUpperInvariant()).Distinct().Take(50).ToArray();
}
