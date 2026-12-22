using System.Threading.RateLimiting;
using LandBase.Api;
using LandBase.Modules.Crm;
using LandBase.Modules.Legal;
using LandBase.Modules.Project;
using LandBase.Modules.Property;
using LandBase.Modules.Collection;
using LandBase.Modules.Contract;
using LandBase.Modules.Agency;
using LandBase.Modules.Marketing;
using LandBase.Modules.CustomerService;
using LandBase.Modules.Accounting;
using LandBase.Modules.Procurement;
using LandBase.Modules.Budget;
using LandBase.Modules.Asset;
using LandBase.Modules.Hr;
using LandBase.Modules.Construction;
using LandBase.Modules.Land;
using LandBase.Modules.Handover;
using LandBase.Modules.Reporting;
using LandBase.Modules.Sales;
using LandBase.Platform.Abstractions;
using LandBase.Platform.AI;
using LandBase.Platform.AI.Infrastructure;
using LandBase.Platform.Authorization;
using LandBase.Platform.Data;
using LandBase.Platform.Documents;
using LandBase.Platform.Formulas;
using LandBase.Platform.Identity;
using LandBase.Platform.Integration;
using LandBase.Platform.Notifications;
using LandBase.Platform.Rules;
using LandBase.Platform.Workflow;
using LandBase.SharedKernel;
using Microsoft.AspNetCore.Authentication.JwtBearer;

// Container HEALTHCHECK (ADR-101): chiseled images have no curl, so the app probes itself and exits before building the host.
if (args.Length > 0 && args[0] == "--healthcheck") return await Operations.HealthCheckAsync(args);

var builder = WebApplication.CreateBuilder(args);
// ADR-107 (Windows Server / IIS): secrets from an ACL-protected JSON file and rotating JSON log files – both off unless configured.
LandBase.Hosting.OnPremHosting.AddSecretsFile(builder.Configuration);
LandBase.Hosting.OnPremHosting.AddJsonFileLogging(builder.Logging, builder.Configuration, "api");

// Configuration: appsettings (non-secret) + environment variables / secret store (Database__ConnectionString, Auth__SigningKey, ...).
// Missing secrets stop start-up (fail fast); nothing secret is committed.
var dbOptions = builder.Configuration.GetSection(DatabaseOptions.Section).Get<DatabaseOptions>() ?? new DatabaseOptions();
var authOptions = builder.Configuration.GetSection(AuthOptions.Section).Get<AuthOptions>() ?? new AuthOptions();
var docOptions = builder.Configuration.GetSection(DocumentOptions.Section).Get<DocumentOptions>() ?? new DocumentOptions();
// Personal-data keys (05 §5): Pii__Keys__{id}, Pii__ActiveKeyId, Pii__HashKey – secret store only.
var piiOptions = builder.Configuration.GetSection(PiiOptions.Section).Get<PiiOptions>() ?? new PiiOptions();
var authPerMinute = builder.Configuration.GetValue("RateLimit:AuthPerMinute", 10);
var publicSharePerMinute = builder.Configuration.GetValue("RateLimit:PublicSharePerMinute", 30);
// QR sign-in (ADR-128): new requests per client IP per 10 minutes; polls / cancels / sign-in options per client IP per minute (a screen polls every 2 s).
var qrStartPerTenMinutes = builder.Configuration.GetValue("RateLimit:QrStartPerTenMinutes", 20);
var authPollPerMinute = builder.Configuration.GetValue("RateLimit:AuthPollPerMinute", 120);
// Partner API keys (ADR-069): requests per minute per key (partitioned by the key prefix); requests without X-Api-Key are not limited here.
var apiKeyPerMinute = builder.Configuration.GetValue("ApiKeys:PermitPerMinute", 600);

builder.Services.AddLandBaseData(dbOptions);
// ADR-106: SQL Server 2014 statements when the database needs them (Database:SqlCompatibility = auto | legacy | modern).
SqlCompatDetector.Configure(dbOptions);
builder.Services.AddSingleton<IClock, SystemClock>();
builder.Services.AddSingleton<IModuleRegistry>(LandBaseModules.Build());
builder.Services.AddLandBaseIdentity(authOptions);
builder.Services.AddLandBaseAuthorization();
builder.Services.AddLandBaseRules();
// ADR-094 (BQ-203): SINGLE_CUSTOMER (default) or MULTI_TENANT_SAAS + OperatorTenantCode – who may import the national administrative-unit list.
builder.Services.AddSingleton(sp => sp.GetRequiredService<IConfiguration>().GetSection(DeploymentOptions.Section).Get<DeploymentOptions>() ?? new DeploymentOptions());
builder.Services.AddLandBaseFormulas();   // ADR-091 dynamic formula engine
builder.Services.AddLandBaseOutbox();
builder.Services.AddLandBaseWorkflow();
builder.Services.AddLandBaseNotifications();
// Real-time bell (ADR-071): Realtime__PollSeconds / HeartbeatSeconds / SessionCheckSeconds / MaxStreamsPerUser / Enabled.
builder.Services.AddLandBaseRealtime(builder.Configuration.GetSection(RealtimeOptions.Section).Get<RealtimeOptions>() ?? new RealtimeOptions());
// SMTP: Email__Host, Email__From, Email__UserName; Email__Password only from the secret store. Without a host nothing is sent.
builder.Services.AddLandBaseEmail(builder.Configuration.GetSection(EmailOptions.Section).Get<EmailOptions>() ?? new EmailOptions());
builder.Services.AddLandBaseMessaging(builder.Configuration.GetSection(MessagingOptions.Section).Get<MessagingOptions>() ?? new MessagingOptions());
builder.Services.AddLandBaseDocuments(docOptions);
builder.Services.AddLandBasePii(piiOptions);
builder.Services.AddLandBaseMessageAutomation();
builder.Services.AddMessageAutomationScheduler(builder.Configuration.GetValue("Automation:Enabled", true));
// Tenant-configured automation rules (ADR-081): engine every minute in the API host (same switch Automation__Enabled).
builder.Services.AddLandBaseAutomationRules(builder.Configuration.GetValue("Automation:Enabled", true));
// AI (slice 1, read/suggest). API keys only from the secret store: AiSecrets__{name} (the database holds the name, never the key).
builder.Services.AddLandBaseAi(builder.Configuration.GetSection("AiSecrets").GetChildren()
    .Where(c => c.Value is not null).ToDictionary(c => c.Key, c => c.Value!));
builder.Services.AddLandBaseAnthropic();
// Business modules (E1 slice 1).
builder.Services.AddProjectModule();
builder.Services.AddPropertyModule();
builder.Services.AddLegalModule();
builder.Services.AddCrmModule();
builder.Services.AddSalesModule();
builder.Services.AddCollectionModule();
builder.Services.AddContractModule();
builder.Services.AddHandoverModule();
builder.Services.AddAgencyModule();
builder.Services.AddMarketingModule();
builder.Services.AddCustomerServiceModule();
builder.Services.AddAccountingModule();
builder.Services.AddProcurementModule();
builder.Services.AddBudgetModule();
builder.Services.AddAssetModule();
builder.Services.AddHrModule();
builder.Services.AddConstructionModule();
builder.Services.AddLandModule();
builder.Services.AddReportingModule();
// Scheduled report e-mails (ADR-078): each recipient's data computed with their own permissions; ReportSchedules__Enabled=false to switch off.
builder.Services.AddSingleton<LandBase.Platform.Abstractions.IUserScopeRunner, LandBase.Api.UserScopeRunner>();
builder.Services.AddReportScheduleDelivery(builder.Configuration.GetValue("ReportSchedules:Enabled", true));
builder.Services.AddExceptionHandler<AppExceptionHandler>();
builder.Services.AddProblemDetails();
// Body/parameter binding failures become exceptions so they get the standard envelope (400 VALIDATION_ERROR) instead of an empty 400.
builder.Services.Configure<Microsoft.AspNetCore.Routing.RouteHandlerOptions>(o => o.ThrowOnBadRequest = true);

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.MapInboundClaims = false;
    o.TokenValidationParameters = new TokenService(authOptions).ValidationParameters();
    // An invalid token is simply "not authenticated"; RequestContextMiddleware answers with the standard 401 envelope.
    o.Events = new JwtBearerEvents { OnChallenge = ctx => { ctx.HandleResponse(); return Task.CompletedTask; } };
});
builder.Services.AddRateLimiter(o =>
{
    o.AddPolicy("auth", http => RateLimitPartition.GetFixedWindowLimiter(http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = authPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.AddPolicy("qr-start", http => RateLimitPartition.GetFixedWindowLimiter("qr:" + (http.Connection.RemoteIpAddress?.ToString() ?? "unknown"),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = qrStartPerTenMinutes, Window = TimeSpan.FromMinutes(10), QueueLimit = 0 }));
    o.AddPolicy("auth-poll", http => RateLimitPartition.GetFixedWindowLimiter("poll:" + (http.Connection.RemoteIpAddress?.ToString() ?? "unknown"),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = authPollPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    // Anonymous document share links (ADR-070): per client IP, so guessing tokens or hammering a link is throttled.
    o.AddPolicy("public-share", http => RateLimitPartition.GetFixedWindowLimiter("share:" + (http.Connection.RemoteIpAddress?.ToString() ?? "unknown"),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = publicSharePerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
        http.Request.Headers.TryGetValue(ApiKeyFormat.HeaderName, out var key)
            ? RateLimitPartition.GetFixedWindowLimiter("key:" + (ApiKeyFormat.PrefixOf(key.ToString()) ?? "malformed"),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = apiKeyPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 })
            : RateLimitPartition.GetNoLimiter("none"));
    o.OnRejected = async (ctx, ct) =>
    {
        ctx.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        ctx.HttpContext.Response.Headers.RetryAfter = "60";
        await ctx.HttpContext.Response.WriteAsJsonAsync(
            ApiResponse.Fail(new ApiError("RATE_LIMITED", "Quá nhiều yêu cầu. Vui lòng thử lại sau."), ctx.HttpContext.TraceIdentifier), ct);
    };
});

// ADR-101: forwarded headers from the reverse proxy, correlation id, metrics port – all off unless configured.
builder.AddLandBaseOperations();

var app = builder.Build();
app.UseLandBaseOperations();
app.UseLandBaseHttpMetrics();   // outside the exception handler, so a handled exception is counted with its real status (401, 500 ...)
app.UseExceptionHandler();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseMiddleware<RequestContextMiddleware>();
app.UseMiddleware<IdempotencyMiddleware>();

// Liveness: the process answers. Readiness (ADR-101): the database answers with the runtime account and that account is not over-privileged,
// the file store answers, the malware scanner answers when configured (a scanner outage is "degraded", not unready).
app.MapGet("/health/live", () => Results.Ok(new { status = "live" })).AllowAnonymous();
Operations.MapReadiness(app, dbOptions);

AuthEndpoints.Map(app);
CoreEndpoints.Map(app);
MessagingEndpoints.Map(app);
AutomationEndpoints.Map(app);   // ADR-081 automation rules
RuleEndpoints.Map(app);
CustomFieldEndpoints.Map(app);
WorkflowEndpoints.Map(app);
NotificationEndpoints.Map(app);
DocumentEndpoints.Map(app, docOptions);
AiEndpoints.Map(app);
ProjectEndpoints.Map(app);
PropertyEndpoints.Map(app);
LegalEndpoints.Map(app);
CrmEndpoints.Map(app);
SalesEndpoints.Map(app);
CollectionEndpoints.Map(app);
ContractEndpoints.Map(app);
HandoverEndpoints.Map(app);
AgencyEndpoints.Map(app);
MarketingEndpoints.Map(app);
CustomerServiceEndpoints.Map(app);
AccountingEndpoints.Map(app);
FinanceEndpoints.Map(app);     // ADR-097 payables, payments, cash and bank, refunds
ProcurementEndpoints.Map(app);
ContractorContractEndpoints.Map(app);   // ADR-118
BudgetEndpoints.Map(app);
AssetEndpoints.Map(app);
HrEndpoints.Map(app);
ConstructionEndpoints.Map(app);
LandEndpoints.Map(app);
ReportingEndpoints.Map(app);
DashboardEndpoints.Map(app);   // ADR-077 dynamic dashboards
PortalEndpoints.Map(app);
CatalogueEndpoints.Map(app);   // ADR-082 tenant catalogues
PenaltyEndpoints.Map(app);     // ADR-082 late-payment penalties
FormulaEndpoints.Map(app);     // ADR-091 dynamic formula engine
AdminUnitEndpoints.Map(app);   // ADR-093 Vietnamese administrative units
BusinessModelEndpoints.Map(app);   // ADR-112 enterprise business configuration

// Catalogues declared in code (permissions, rule definitions) are synchronised at start-up – definitions only, never rule values.
await using (var scope = app.Services.CreateAsyncScope())
{
    scope.ServiceProvider.GetRequiredService<ScopedDataContextAccessor>().Set(DataContext.System(correlationId: "startup"));
    WorkflowServiceCollectionExtensions.EnsureWorkflowHandlers(scope.ServiceProvider.GetRequiredService<IModuleRegistry>(),
        scope.ServiceProvider.GetRequiredService<IEnumerable<IWorkflowDocumentHandler>>());
    await scope.ServiceProvider.GetRequiredService<PermissionRegistrar>().SyncAsync();
    await scope.ServiceProvider.GetRequiredService<RuleDefinitionRegistrar>().SyncAsync();
    await scope.ServiceProvider.GetRequiredService<CatalogueTypeRegistrar>().SyncAsync();   // ADR-082
}

app.Run();
return 0;

public partial class Program;
