using LandBase.Platform.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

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
        services.AddScoped<AuditLogViewer>();
        services.AddScoped<ILegalEntityDirectory, LegalEntityDirectory>();
        services.AddScoped<SigningAuthorityService>();
        services.AddScoped<ISigningAuthorities>(sp => sp.GetRequiredService<SigningAuthorityService>());
        // Targeted sharing (ADR-096): roles here, departments from HR when registered (it replaces the empty directory).
        services.TryAddScoped<IDepartmentDirectory, NoDepartmentDirectory>();
        services.AddScoped<IUserAudience, UserAudience>();
        return services;
    }
}
