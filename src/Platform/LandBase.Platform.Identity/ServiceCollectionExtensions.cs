using LandBase.Platform.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Platform.Identity;

public static class IdentityServiceCollectionExtensions
{
    public static IServiceCollection AddLandBaseIdentity(this IServiceCollection services, AuthOptions options)
    {
        options.Validate();
        services.AddSingleton(options);
        services.AddSingleton<PasswordService>();
        services.AddSingleton<TokenService>();
        services.AddSingleton<AuthService>();
        services.AddSingleton<TenantBootstrapper>();
        services.AddScoped<UserAdministration>();
        services.AddScoped<ApiClientAdministration>();
        return services.AddLandBaseUserDirectory();
    }

    /// <summary>Read-only user directory for hosts without sign-in (LandBase.Worker): no signing key needed.</summary>
    public static IServiceCollection AddLandBaseUserDirectory(this IServiceCollection services)
    {
        services.AddScoped<UserDirectory>();
        services.AddScoped<IUserDirectory>(sp => sp.GetRequiredService<UserDirectory>());
        return services;
    }
}
