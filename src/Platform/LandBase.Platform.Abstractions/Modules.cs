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
}

public sealed class ModuleRegistry : IModuleRegistry
{
    private readonly Dictionary<string, BusinessRuleDefinition> _rules = new(StringComparer.Ordinal);

    private readonly Dictionary<string, PermissionDefinition> _permissions = new(StringComparer.Ordinal);

    private readonly Dictionary<string, WorkflowDocumentType> _documentTypes = new(StringComparer.Ordinal);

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
