namespace LandBase.Platform.Abstractions;

/// <summary>Registration surface of a module (01-ARCHITECTURE §3.1). Modules only reference other modules' *.Contracts.</summary>
public interface IModuleRegistry
{
    void AddRuleDefinition(BusinessRuleDefinition definition);
    IReadOnlyCollection<BusinessRuleDefinition> RuleDefinitions { get; }
}

public sealed class ModuleRegistry : IModuleRegistry
{
    private readonly Dictionary<string, BusinessRuleDefinition> _rules = new(StringComparer.Ordinal);

    public IReadOnlyCollection<BusinessRuleDefinition> RuleDefinitions => _rules.Values;

    public void AddRuleDefinition(BusinessRuleDefinition definition)
    {
        if (!_rules.TryAdd(definition.RuleCode, definition))
            throw new InvalidOperationException($"Rule {definition.RuleCode} is registered twice.");
    }
}
