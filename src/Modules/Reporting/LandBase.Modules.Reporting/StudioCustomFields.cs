using System.Globalization;

namespace LandBase.Modules.Reporting;

/// <summary>
/// Custom fields as Report Studio columns (ADR-084). The definitions come from <c>rpt.vw_CustomFieldDefinition</c>, which only holds active,
/// non-sensitive definitions of groupable types – a sensitive field can never become a column, whatever the caller holds. Values are LEFT-joined
/// from <c>rpt.vw_CustomFieldValue</c> by the id of the dataset row (unique per field + entity, so rows never multiply): the base dataset is
/// already scoped (RLS + project scope of the dataset permission), so a value only shows next to a row the viewer may see.
/// </summary>
internal static class StudioCustomFields
{
    /// <summary>One reportable definition (from the rpt view) with its option labels.</summary>
    internal sealed record Field(long Id, string EntityType, string FieldCode, string Label, string DataType, IReadOnlyDictionary<string, string> Options);

    /// <summary>Datasets whose rows ARE entities with custom fields: entity type and the view column holding the entity id.</summary>
    private static readonly Dictionary<string, (string Entity, string IdColumn)> RowEntities = new(StringComparer.Ordinal)
    {
        ["INVENTORY"] = ("PROPERTY", "Id"),
        ["CONTRACTS"] = ("CONTRACT", "Id"),
        ["LEADS"] = ("LEAD", "Id"),
    };

    public const string ProjectEntity = "PROJECT";
    public const string RowPrefix = "cf_", ProjectPrefix = "cfp_";

    /// <summary>Entity types whose fields a dataset can offer: its own row entity, and the project of every row (all datasets have ProjectId).</summary>
    public static IReadOnlyList<string> EntityTypes(StudioDataset ds) =>
        RowEntities.TryGetValue(ds.Code, out var e) ? [e.Entity, ProjectEntity] : [ProjectEntity];

    /// <summary>The extra columns of <paramref name="ds"/>. Project fields only when <paramref name="projectFields"/> (caller holds prj.project.view).</summary>
    public static IReadOnlyList<StudioColumn> Columns(StudioDataset ds, IReadOnlyList<Field> fields, bool projectFields)
    {
        var list = new List<StudioColumn>();
        if (RowEntities.TryGetValue(ds.Code, out var row))
            list.AddRange(fields.Where(f => f.EntityType == row.Entity).Select(f => Column(f, RowPrefix + f.FieldCode, f.Label, $"v.{row.IdColumn}", false)));
        if (projectFields)
            list.AddRange(fields.Where(f => f.EntityType == ProjectEntity)
                .Select(f => Column(f, ProjectPrefix + f.FieldCode, $"Dự án – {f.Label}", "v.ProjectId", true)));
        return list;
    }

    private static readonly string[] NumberAggs = [StudioAgg.Sum, StudioAgg.Avg, StudioAgg.Min, StudioAgg.Max, StudioAgg.Count],
        DateAggs = [StudioAgg.Min, StudioAgg.Max];

    private static StudioColumn Column(Field f, string key, string label, string entityIdSql, bool projectScoped)
    {
        var alias = "cf" + f.Id.ToString(CultureInfo.InvariantCulture);
        var id = f.Id.ToString(CultureInfo.InvariantCulture);
        var scope = projectScoped ? " AND (@cfpAll = 1 OR v.ProjectId IN @cfpIds)" : "";
        var join = $"LEFT JOIN rpt.vw_CustomFieldValue {alias} ON {alias}.FieldId = {id} AND {alias}.EntityId = {entityIdSql}{scope}";
        var (type, sql, aggs) = f.DataType switch
        {
            "NUMBER" => (StudioType.Number, $"{alias}.ValueNumber", NumberAggs),
            "MONEY" => (StudioType.Money, $"{alias}.ValueNumber", NumberAggs),
            "DATE" => (StudioType.Date, $"{alias}.ValueDate", DateAggs),
            "BOOLEAN" => (StudioType.Bool, $"{alias}.ValueBool", Array.Empty<string>()),
            "USER" => (StudioType.Id, $"{alias}.ValueUserId", [StudioAgg.CountDistinct]),
            _ => (StudioType.Text, $"{alias}.ValueText", Array.Empty<string>()),   // TEXT, SELECT
        };
        return new StudioColumn(key, label, type, sql, true, aggs, f.DataType == "SELECT" ? [.. f.Options.Keys] : null)
        {
            CustomEntity = f.EntityType,
            Join = join,
            ValueLabels = f.DataType == "SELECT" ? f.Options : null,
            UserRef = f.DataType == "USER",
            ProjectScoped = projectScoped,
        };
    }
}
