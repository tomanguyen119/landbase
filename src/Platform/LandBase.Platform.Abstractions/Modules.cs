namespace LandBase.Platform.Abstractions;

/// <summary>Registration surface of a module (01-ARCHITECTURE §3.1). Modules only reference other modules' *.Contracts.</summary>
public interface IModuleRegistry
{
    void AddRuleDefinition(BusinessRuleDefinition definition);
    IReadOnlyCollection<BusinessRuleDefinition> RuleDefinitions { get; }
    void AddPermission(PermissionDefinition permission);
    IReadOnlyCollection<PermissionDefinition> Permissions { get; }
    void AddWorkflowDocumentType(WorkflowDocumentType documentType);
    IReadOnlyCollection<WorkflowDocumentType> WorkflowDocumentTypes { get; }
    /// <summary>Tenant-editable business list owned by the module (ADR-082).</summary>
    void AddCatalogueType(CatalogueTypeDefinition type);
    IReadOnlyCollection<CatalogueTypeDefinition> CatalogueTypes { get; }
}

public sealed class ModuleRegistry : IModuleRegistry, IExtensionPointRegistry
{
    private readonly Dictionary<string, ExtensionPointDefinition> _points = new(StringComparer.Ordinal);

    public IReadOnlyCollection<ExtensionPointDefinition> ExtensionPoints => _points.Values;

    public ExtensionPointDefinition? FindExtensionPoint(string code) => _points.GetValueOrDefault((code ?? "").Trim().ToUpperInvariant());

    /// <summary>
    /// Registers a rule engine extension point (LD-060) and its business rule definition ("BRE." + code, rule set schema, not blocking when
    /// missing: a point without a configured rule set adds nothing to the core rules). OCCURRED_AT (DATETIME) is added to every point.
    /// </summary>
    public void AddExtensionPoint(ExtensionPointDefinition point)
    {
        if (!Abstractions.ExtensionPoints.IsValidCode(point.Code))
            throw new InvalidOperationException($"Extension point '{point.Code}' must look like MODULE.OBJECT.ACTION in upper case.");
        if (!Abstractions.ExtensionPoints.IsValidWorkflowCode(point.FailClosedWorkflowCode))
            throw new InvalidOperationException($"Extension point {point.Code}: fail-closed workflow code '{point.FailClosedWorkflowCode}' is invalid.");
        var fields = new List<ExtensionPointField>();
        foreach (var f in point.Fields)
        {
            if (!Abstractions.ExtensionPoints.IsValidFieldCode(f.Code) || fields.Any(x => x.Code == f.Code))
                throw new InvalidOperationException($"Extension point {point.Code}: field '{f.Code}' is invalid or repeated.");
            if (!Abstractions.ExtensionPoints.FieldTypes.Contains(f.DataType))
                throw new InvalidOperationException($"Extension point {point.Code}: field {f.Code} has unknown type {f.DataType}.");
            fields.Add(f);
        }
        if (fields.All(f => f.Code != Abstractions.ExtensionPoints.OccurredAt))
            fields.Add(new ExtensionPointField(Abstractions.ExtensionPoints.OccurredAt, "DATETIME", "Thời điểm thực hiện thao tác"));
        var p = point with { Fields = fields };
        if (!_points.TryAdd(p.Code, p)) throw new InvalidOperationException($"Extension point {p.Code} is registered twice.");
        AddRuleDefinition(new BusinessRuleDefinition(p.RuleCode, p.Category, $"Quy tắc tại điểm mở rộng: {p.Name}",
            $"{p.Description} Bộ quy tắc IF <điều kiện> THEN ALLOW / WARN / REQUIRE_APPROVAL / BLOCK (LD-060); phải mô phỏng trước khi trình duyệt. " +
            $"Biến dùng được: {string.Join(", ", fields.Select(f => $"{f.Code} ({f.DataType})"))}.",
            Abstractions.ExtensionPoints.RuleSetSchemaJson, p.AllowedScopes, p.OwnerModule, BlockingWhenMissing: false));
    }

    private readonly Dictionary<string, BusinessRuleDefinition> _rules = new(StringComparer.Ordinal);

    private readonly Dictionary<string, PermissionDefinition> _permissions = new(StringComparer.Ordinal);

    private readonly Dictionary<string, WorkflowDocumentType> _documentTypes = new(StringComparer.Ordinal);

    private readonly Dictionary<string, CatalogueTypeDefinition> _catalogues = new(StringComparer.Ordinal);

    public IReadOnlyCollection<CatalogueTypeDefinition> CatalogueTypes => _catalogues.Values;

    public void AddCatalogueType(CatalogueTypeDefinition type)
    {
        if (!CatalogueTypeDefinition.IsValidCode(type.TypeCode))
            throw new InvalidOperationException($"Catalogue type '{type.TypeCode}' must be UPPER_SNAKE_CASE.");
        var codes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in type.Seeds)
        {
            if (!CatalogueTypeDefinition.IsValidCode(s.Code) || !codes.Add(s.Code))
                throw new InvalidOperationException($"Catalogue type {type.TypeCode}: seed code '{s.Code}' is invalid or repeated.");
            if (s.ParentCode is not null && (!type.AllowChildren || !type.Seeds.Any(x => x.Code == s.ParentCode && x.ParentCode is null)))
                throw new InvalidOperationException($"Catalogue type {type.TypeCode}: seed '{s.Code}' has an unknown parent.");
        }
        if (!_catalogues.TryAdd(type.TypeCode, type))
            throw new InvalidOperationException($"Catalogue type {type.TypeCode} is registered twice.");
    }

    public IReadOnlyCollection<BusinessRuleDefinition> RuleDefinitions => _rules.Values;
    public IReadOnlyCollection<WorkflowDocumentType> WorkflowDocumentTypes => _documentTypes.Values;

    /// <summary>Register permissions first: the approve permission must exist and be human-only (AI never approves, 05 §9 #19).</summary>
    public void AddWorkflowDocumentType(WorkflowDocumentType documentType)
    {
        if (!WorkflowDocumentType.IsValidCode(documentType.Code))
            throw new InvalidOperationException($"Workflow document type '{documentType.Code}' must be UPPER_SNAKE_CASE.");
        if (!_permissions.TryGetValue(documentType.ApprovePermission, out var p))
            throw new InvalidOperationException($"Document type {documentType.Code}: approve permission {documentType.ApprovePermission} is not registered.");
        if (!p.HumanOnly || p.Risk != PermissionRisk.Critical)
            throw new InvalidOperationException($"Document type {documentType.Code}: {p.Code} must be a human-only critical permission.");
        if (!_documentTypes.TryAdd(documentType.Code, documentType))
            throw new InvalidOperationException($"Workflow document type {documentType.Code} is registered twice.");
    }
    public IReadOnlyCollection<PermissionDefinition> Permissions => _permissions.Values;

    public void AddPermission(PermissionDefinition permission)
    {
        if (!PermissionDefinition.IsValidCode(permission.Code))
            throw new InvalidOperationException($"Permission code '{permission.Code}' does not follow {{schema}}.{{resource}}.{{action}}.");
        if (permission.Code.Split('.')[^1] is "approve" or "confirm" or "verify" && !permission.HumanOnly)
            throw new InvalidOperationException($"Permission {permission.Code} approves/confirms/verifies and must be HumanOnly (05 §9 #19).");
        if (!_permissions.TryAdd(permission.Code, permission))
            throw new InvalidOperationException($"Permission {permission.Code} is registered twice.");
    }

    public void AddRuleDefinition(BusinessRuleDefinition definition)
    {
        if (!_rules.TryAdd(definition.RuleCode, definition))
            throw new InvalidOperationException($"Rule {definition.RuleCode} is registered twice.");
    }
}
