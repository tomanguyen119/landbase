using System.Globalization;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;

namespace LandBase.Platform.Rules.CustomFields;

/// <summary>
/// Custom field values for document generation (ADR-085, the <c>{{cf.CODE}}</c> convention reserved by ADR-079). The generating module has
/// already resolved the record with its own permission and scope; sensitive fields are never read here (they are refused in templates).
/// Values are formatted as printed on Vietnamese documents: dates dd/MM/yyyy, numbers and money #,##0 (dot grouping), options by label.
/// </summary>
public sealed class CustomFieldMergeReader(IDbSession db, IUserDirectory users) : RepositoryBase(db), ICustomFieldMergeReader
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    public async Task<IReadOnlyList<CustomFieldMergeDefinition>> DefinitionsAsync(string entityType, CancellationToken ct = default) =>
        (await QueryAsync<CustomFieldMergeDefinition>("""
            SELECT EntityType, FieldCode, Label, DataType, IsSensitive, IsActive FROM core.CustomFieldDefinition
            WHERE EntityType = @entityType AND IsDeleted = 0 ORDER BY DisplayOrder, Id;
            """, new { entityType })).ToList();

    public async Task<IReadOnlyDictionary<string, string>> ValuesAsync(string entityType, long entityId, CancellationToken ct = default)
    {
        var rows = (await QueryAsync<Row>("""
            SELECT d.Id AS FieldId, d.FieldCode, d.DataType, d.Decimals, v.ValueText, v.ValueNumber, v.ValueDate, v.ValueBool, v.ValueUserId
            FROM core.CustomFieldDefinition d JOIN core.CustomFieldValue v ON v.FieldId = d.Id
            WHERE d.EntityType = @entityType AND d.IsDeleted = 0 AND d.IsActive = 1 AND d.IsSensitive = 0 AND v.EntityId = @entityId;
            """, new { entityType, entityId })).ToList();
        if (rows.Count == 0) return new Dictionary<string, string>();
        var labels = (await QueryAsync<(long FieldId, string OptionCode, string Label)>(
                "SELECT FieldId, OptionCode, Label FROM core.CustomFieldOption WHERE FieldId IN @ids;", new { ids = rows.Select(r => r.FieldId).Distinct().ToArray() }))
            .ToDictionary(o => (o.FieldId, o.OptionCode), o => o.Label);
        var userIds = rows.Where(r => r.ValueUserId is not null).Select(r => r.ValueUserId!.Value).Distinct().ToList();
        var names = userIds.Count == 0 ? new Dictionary<long, string>() : (await users.GetUsersAsync(userIds, ct)).ToDictionary(u => u.Id, u => u.FullName);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var r in rows)
        {
            string? text = r.DataType switch
            {
                CustomFieldTypes.Select => r.ValueText is { } c ? labels.GetValueOrDefault((r.FieldId, c), c) : null,
                CustomFieldTypes.MultiSelect => r.ValueText is { } j
                    ? string.Join(", ", CustomFieldRules.ReadCodes(j).Select(c => labels.GetValueOrDefault((r.FieldId, c), c))) : null,
                CustomFieldTypes.Number or CustomFieldTypes.Money => r.ValueNumber?.ToString("#,##0." + new string('#', Math.Max(0, (int)(r.Decimals ?? 0))), Vi)
                    .TrimEnd(','),
                CustomFieldTypes.Date => r.ValueDate?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                CustomFieldTypes.Boolean => r.ValueBool is { } b ? b ? "Có" : "Không" : null,
                CustomFieldTypes.User => r.ValueUserId is { } u ? names.GetValueOrDefault(u, "") : null,
                _ => r.ValueText,
            };
            if (text is not null) result[r.FieldCode] = text;
        }
        return result;
    }

    private sealed class Row
    {
        public long FieldId { get; init; }
        public string FieldCode { get; init; } = "";
        public string DataType { get; init; } = "";
        public short? Decimals { get; init; }
        public string? ValueText { get; init; }
        public decimal? ValueNumber { get; init; }
        public DateTime? ValueDate { get; init; }
        public bool? ValueBool { get; init; }
        public long? ValueUserId { get; init; }
    }
}
