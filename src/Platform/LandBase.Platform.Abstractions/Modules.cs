namespace LandBase.Platform.Abstractions;

/// <summary>Registration surface of a module (01-ARCHITECTURE §3.1). Modules only reference other modules' *.Contracts.</summary>
public interface IModuleRegistry
{
    void AddRuleDefinition(BusinessRuleDefinition definition);
    IReadOnlyCollection<BusinessRuleDefinition> RuleDefinitions { get; }
    void AddPermission(PermissionDefinition permission);
    IReadOnlyCollection<PermissionDefinition> Permissions { get; }
}

public sealed class ModuleRegistry : IModuleRegistry
{
    private readonly Dictionary<string, BusinessRuleDefinition> _rules = new(StringComparer.Ordinal);

    private readonly Dictionary<string, PermissionDefinition> _permissions = new(StringComparer.Ordinal);

    public IReadOnlyCollection<BusinessRuleDefinition> RuleDefinitions => _rules.Values;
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
