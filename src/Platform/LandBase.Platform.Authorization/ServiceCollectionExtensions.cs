using LandBase.Platform.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Platform.Authorization;

public static class AuthorizationServiceCollectionExtensions
{
    public static IServiceCollection AddLandBaseAuthorization(this IServiceCollection services)
    {
        services.AddScoped<CurrentUser>();
        services.AddScoped<ICurrentUser>(sp => sp.GetRequiredService<CurrentUser>());
        services.AddScoped<PermissionChecker>();
        services.AddScoped<IPermissionChecker>(sp => sp.GetRequiredService<PermissionChecker>());
        services.AddScoped<IGrantScopes>(sp => sp.GetRequiredService<PermissionChecker>());
        services.AddScoped<PermissionRegistrar>();
        services.AddScoped<IPermissionDirectory, PermissionDirectory>();
        services.AddScoped<RoleAssignmentWorkflowHandler>();
        services.AddScoped<IWorkflowDocumentHandler>(sp => sp.GetRequiredService<RoleAssignmentWorkflowHandler>());
        services.AddScoped<AccessAdministration>();
        services.AddScoped<ILegalEntityDirectory, LegalEntityDirectory>();
        services.AddScoped<SigningAuthorityService>();
        services.AddScoped<ISigningAuthorities>(sp => sp.GetRequiredService<SigningAuthorityService>());
        return services;
    }
}
