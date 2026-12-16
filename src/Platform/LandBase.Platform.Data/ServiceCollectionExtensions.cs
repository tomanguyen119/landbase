using LandBase.Platform.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Platform.Data;

public static class DataServiceCollectionExtensions
{
    /// <summary>Registers one <see cref="IDbSession"/> per scope. The scope's data context must be set before the first query.</summary>
    public static IServiceCollection AddLandBaseData(this IServiceCollection services, DatabaseOptions options)
    {
        options.Validate();
        DapperSetup.Configure();
        services.AddSingleton(options);
        services.AddScoped<ScopedDataContextAccessor>();
        services.AddScoped<IDataContextAccessor>(sp => sp.GetRequiredService<ScopedDataContextAccessor>());
        services.AddScoped<DbSession>();
        services.AddScoped<IDbSession>(sp => sp.GetRequiredService<DbSession>());
        services.AddSingleton<DbSessionFactory>();
        services.AddScoped<IAuditLog, AuditWriter>();
        return services;
    }
}
