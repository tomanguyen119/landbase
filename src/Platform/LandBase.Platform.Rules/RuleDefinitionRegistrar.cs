using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;

namespace LandBase.Platform.Rules;

/// <summary>
/// Synchronises rule definitions declared in module code into core.BusinessRuleDefinition (a global catalogue, no tenant).
/// Only definitions are written – never values: values are configured and approved per tenant by people (ADR-005).
/// Definitions are never deleted (DENY DELETE in V100); a definition removed from code stays for historical evaluations.
/// </summary>
public sealed class RuleDefinitionRegistrar(IDbSession db, IModuleRegistry registry) : RepositoryBase(db)
{
    public async Task<int> SyncAsync(CancellationToken ct = default)
    {
        var count = 0;
        await Db.InTransactionAsync(async () =>
        {
            foreach (var d in registry.RuleDefinitions.OrderBy(x => x.RuleCode, StringComparer.Ordinal))
            {
                count += await ExecAsync("""
                    MERGE core.BusinessRuleDefinition WITH (HOLDLOCK) AS t
                    USING (SELECT @RuleCode AS RuleCode) AS s ON t.RuleCode = s.RuleCode
                    WHEN MATCHED AND (t.Category <> @Category OR t.Name <> @Name OR t.Description <> @Description OR t.ValueSchemaJson <> @ValueSchemaJson
                                      OR t.AllowedScopes <> @AllowedScopes OR t.OwnerModule <> @OwnerModule OR t.BlockingWhenMissing <> @BlockingWhenMissing)
                        THEN UPDATE SET Category = @Category, Name = @Name, Description = @Description, ValueSchemaJson = @ValueSchemaJson,
                                        AllowedScopes = @AllowedScopes, OwnerModule = @OwnerModule, BlockingWhenMissing = @BlockingWhenMissing
                    WHEN NOT MATCHED THEN
                        INSERT (RuleCode, Category, Name, Description, ValueSchemaJson, AllowedScopes, OwnerModule, BlockingWhenMissing)
                        VALUES (@RuleCode, @Category, @Name, @Description, @ValueSchemaJson, @AllowedScopes, @OwnerModule, @BlockingWhenMissing);
                    """, d);
            }
        }, ct: ct);
        return count;
    }
}
