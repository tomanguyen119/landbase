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
        services.AddScoped<IUserDirectory, UserDirectory>();
        return services;
    }
}
