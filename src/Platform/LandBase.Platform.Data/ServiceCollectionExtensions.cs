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

    /// <summary>Field-level encryption of personal data (05 §5). Keys missing or malformed ⇒ start-up fails.</summary>
    public static IServiceCollection AddLandBasePii(this IServiceCollection services, PiiOptions options)
    {
        services.AddSingleton<IPiiProtector>(new PiiProtector(options));
        return services;
    }
}

/// <summary>Scopes for background work (ADR-009): a fresh DI scope whose data context is fixed before the first query.</summary>
public static class SystemScopes
{
    /// <summary>Runs <paramref name="work"/> in a new scope with <c>DataContext.System(tenantId)</c>: RLS still limits rows to that tenant.</summary>
    public static async Task<T> ForTenantAsync<T>(IServiceScopeFactory scopes, long tenantId, string correlationId, Func<IServiceProvider, Task<T>> work)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ScopedDataContextAccessor>().Set(DataContext.System(tenantId, correlationId));
        return await work(scope.ServiceProvider);
    }

    public static Task ForTenantAsync(IServiceScopeFactory scopes, long tenantId, string correlationId, Func<IServiceProvider, Task> work) =>
        ForTenantAsync(scopes, tenantId, correlationId, async sp => { await work(sp); return true; });
}

public static class ScheduledJobServiceCollectionExtensions
{
    /// <summary>Registers a recurring job (runs only where a job server is hosted, i.e. LandBase.Worker).</summary>
    public static IServiceCollection AddScheduledJob<TJob>(this IServiceCollection services, string jobId, string cron, string description)
        where TJob : class, IScheduledJob
    {
        if (!ScheduledJobRegistration.IsValidId(jobId)) throw new InvalidOperationException($"Job id '{jobId}' must be kebab-case.");
        services.AddScoped<TJob>();
        services.AddSingleton(new ScheduledJobRegistration(jobId, cron, typeof(TJob), description));
        return services;
    }
}
