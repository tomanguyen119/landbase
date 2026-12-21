using LandBase.Platform.Abstractions;
using LandBase.Platform.Rules.BusinessModel;

namespace LandBase.Api;

/// <summary>Endpoint metadata: this command starts a new document of a business module (LD-031). Read by the filter and by tests.</summary>
public sealed record ModuleRequiredMetadata(string ModuleKey);

internal static class ModuleAvailabilityEndpointExtensions
{
    /// <summary>
    /// LD-031 (BQ-264): the endpoint STARTS a new document of <paramref name="moduleKey"/>. When the tenant turned the module off, the request is
    /// refused with 409 MODULE_DISABLED before the handler runs (nothing is written; the Idempotency-Key is released). Put it only on create
    /// commands – never on reads, exports or commands that continue / finish an existing document (approve, reject, cancel, refund, receipt
    /// confirmation, workflow actions). Core modules cannot be turned off, so tagging them is refused at start-up.
    /// </summary>
    public static RouteHandlerBuilder RequiresModuleEnabled(this RouteHandlerBuilder builder, string moduleKey)
    {
        var module = BusinessModelCatalogue.Module(moduleKey)
                     ?? throw new InvalidOperationException($"RequiresModuleEnabled: unknown business module '{moduleKey}'.");
        if (module.IsCore) throw new InvalidOperationException($"RequiresModuleEnabled: '{moduleKey}' is a core module and cannot be turned off.");
        return builder.WithMetadata(new ModuleRequiredMetadata(moduleKey)).AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            await http.RequestServices.GetRequiredService<IModuleAvailability>().EnsureCanCreateAsync(moduleKey, http.RequestAborted);
            return await next(context);
        });
    }
}
