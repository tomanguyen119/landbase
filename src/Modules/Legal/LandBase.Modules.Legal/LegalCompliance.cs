using System.Text.Json;
using Dapper;
using LandBase.Modules.Legal.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.Modules.Legal;

/// <summary>
/// ADR-115: effective sales eligibility of a subdivision = the gate level opened by an approved decision, capped by the level whose checklist is
/// still complete today. A document that expired or was revoked after the gate opened lowers the effective level at once, without waiting for a
/// closing decision (the stored level itself only moves through workflow SALES_GATE).
/// </summary>
public sealed class SalesGateEligibilityService(IDbSession db, IProjectDirectory projects, IBusinessRules rules, IClock clock)
    : RepositoryBase(db), ISalesGateEligibility
{
    public async Task<SalesEligibility> EvaluateAsync(long subdivisionId, CancellationToken ct = default)
    {
        var s = await projects.GetSubdivisionAsync(subdivisionId, ct);
        return s is null
            ? new SalesEligibility(subdivisionId, 0, "CLOSED", "CLOSED", "CLOSED", false, ["SUBDIVISION_NOT_FOUND"])
            : await EvaluateAsync(s, ct);
    }

    internal async Task<SalesEligibility> EvaluateAsync(SubdivisionInfo s, CancellationToken ct)
    {
        var today = clock.BusinessToday;
        var problems = new List<string>();
        IReadOnlyList<GateRequirement> requirements = [];
        var configured = false;
        var rule = await rules.ResolveAsync(LegalCodes.SalesGateRequirementsRule, new RuleScope(s.LegalEntityId, s.ProjectId), today, ct);
        if (rule is null) problems.Add("RULE_NOT_CONFIGURED");
        else
        {
            try
            {
                var projectType = (await projects.GetProjectAsync(s.ProjectId, ct))?.ProjectType;
                requirements = SalesGateRules.Applicable(SalesGateRules.ParseRequirements(rule.ValueJson), projectType);
                configured = true;
            }
            catch (BusinessRuleException e) { problems.Add(e.Code); }
        }
        var states = (await QueryAsync<SalesGateService.CheckRow>(
                $"{SalesGateService.CheckSelect} WHERE c.SubdivisionId = @Id AND c.IsDeleted = 0 ORDER BY c.GateLevel, c.RequirementCode;", new { s.Id }))
            .Select(c => c.ToState()).ToList();
        var ready = configured ? SalesGateRules.ReadyLevel(requirements, states, today) : "CLOSED";
        if (configured && SalesGateRules.Rank(s.SalesGateLevel) > 0)
            problems.AddRange(SalesGateRules.Gaps(s.SalesGateLevel, requirements, states, today).Select(g => $"{g.GateLevel}/{g.RequirementCode}:{g.Reason}"));
        var lapsed = SalesGateRules.Rank(s.SalesGateLevel) > SalesGateRules.Rank(ready);
        var policy = LegalExpiryAlerter.ParseOnLapse(
            (await rules.ResolveAsync(LegalCodes.ExpiryAlertRule, new RuleScope(s.LegalEntityId), today, ct))?.ValueJson);
        var effective = policy == LegalCodes.LapseWarn ? s.SalesGateLevel : SalesGateRules.EffectiveLevel(s.SalesGateLevel, ready);
        return new SalesEligibility(s.Id, s.ProjectId, s.SalesGateLevel, ready, effective, configured, problems, policy, lapsed);
    }
}

public sealed record LegalRiskItem(string Severity, string Code, long ProjectId, long? SubdivisionId, long? LegalDocumentId, string Message);
public sealed record ProjectLegalRisk(long ProjectId, string? ProjectCode, string? ProjectName, int Draft, int Verified, int ExpiringSoon, int Lapsed,
    int Revoked, int GatesOpen, int GatesAboveDossier, int PendingDecisions, string RiskLevel);
public sealed record LegalRiskDashboard(DateOnly AsOf, int WithinDays, int High, int Medium, int Low, IReadOnlyList<ProjectLegalRisk> Projects,
    IReadOnlyList<LegalRiskItem> Items);

/// <summary>
/// ADR-115: Legal Risk Dashboard (lgl.risk.view, project data scope). Read-only; it never changes a document or a gate. Severity:
/// H – a gate open above what its dossier supports today, or a lapsed/revoked document a checklist item rests on;
/// M – a document expiring within the window, or lapsed without a gate depending on it; L – drafts awaiting verification, decisions pending.
/// </summary>
public sealed class LegalRiskService(IDbSession db, IPermissionChecker permissions, IProjectAccess access, IProjectDirectory projects,
    SalesGateEligibilityService eligibility, IClock clock) : RepositoryBase(db)
{
    private sealed record DocRisk(long Id, long ProjectId, long? SubdivisionId, string DocumentNo, string TypeName, string Status, DateOnly? ExpiryDate,
        int GateLinks);

    public async Task<LegalRiskDashboard> GetAsync(long? projectId, int? withinDays, CancellationToken ct = default)
    {
        permissions.Ensure(LegalPermissions.RiskView);
        var days = Math.Clamp(withinDays ?? 30, 1, 365);
        var today = clock.BusinessToday;
        var scope = await access.ForPermissionAsync(LegalPermissions.RiskView, ct);
        if (scope.IsEmpty) return new LegalRiskDashboard(today, days, 0, 0, 0, [], []);
        var p = new { All = scope.All, Ids = scope.ProjectIds.DefaultIfEmpty(0).ToArray(), projectId, Until = today.AddDays(days), Today = today };

        var docs = (await QueryAsync<DocRisk>("""
            SELECT d.Id, d.ProjectId, d.SubdivisionId, d.DocumentNo, t.TypeName, d.Status, d.ExpiryDate,
                   (SELECT COUNT(*) FROM lgl.SalesGateCheck c WHERE c.LegalDocumentId = d.Id AND c.Status = 'SATISFIED' AND c.IsDeleted = 0) AS GateLinks
            FROM lgl.LegalDocument d JOIN lgl.LegalDocumentType t ON t.Id = d.TypeId
            WHERE d.IsDeleted = 0 AND (@All = 1 OR d.ProjectId IN @Ids) AND (@projectId IS NULL OR d.ProjectId = @projectId);
            """, p)).ToList();
        var subdivisions = (await QueryAsync<long>("""
            SELECT DISTINCT SubdivisionId FROM (
                SELECT SubdivisionId, ProjectId FROM lgl.SalesGateCheck WHERE IsDeleted = 0
                UNION SELECT SubdivisionId, ProjectId FROM lgl.SalesGateDecision WHERE IsDeleted = 0) x
            WHERE (@All = 1 OR x.ProjectId IN @Ids) AND (@projectId IS NULL OR x.ProjectId = @projectId);
            """, p)).ToList();
        var pending = (await QueryAsync<(long ProjectId, long Id, long SubdivisionId)>("""
            SELECT ProjectId, Id, SubdivisionId FROM lgl.SalesGateDecision
            WHERE IsDeleted = 0 AND Status = 'PENDING_APPROVAL' AND (@All = 1 OR ProjectId IN @Ids) AND (@projectId IS NULL OR ProjectId = @projectId);
            """, p)).ToList();

        var items = new List<LegalRiskItem>();
        bool Lapsed(DocRisk d) => d.Status == "EXPIRED" || (d.Status == "VERIFIED" && d.ExpiryDate is { } e && e < today);
        foreach (var d in docs)
        {
            if (Lapsed(d))
                items.Add(new(d.GateLinks > 0 ? "H" : "M", "DOCUMENT_LAPSED", d.ProjectId, d.SubdivisionId, d.Id,
                    $"{d.TypeName} {d.DocumentNo} đã hết hiệu lực ngày {d.ExpiryDate:dd/MM/yyyy}" + (d.GateLinks > 0 ? " – đang là căn cứ của cổng bán hàng." : ".")));
            else if (d.Status == "REVOKED" && d.GateLinks > 0)
                items.Add(new("H", "DOCUMENT_REVOKED", d.ProjectId, d.SubdivisionId, d.Id, $"{d.TypeName} {d.DocumentNo} đã bị thu hồi – đang là căn cứ của cổng bán hàng."));
            else if (d.Status == "VERIFIED" && d.ExpiryDate is { } e && e <= p.Until)
                items.Add(new("M", "DOCUMENT_EXPIRING", d.ProjectId, d.SubdivisionId, d.Id,
                    $"{d.TypeName} {d.DocumentNo} hết hạn sau {e.DayNumber - today.DayNumber} ngày ({e:dd/MM/yyyy})."));
        }

        var gateRows = new List<(long ProjectId, bool Open, bool Above)>();
        foreach (var sid in subdivisions)
        {
            var s = await projects.GetSubdivisionAsync(sid, ct);
            if (s is null) continue;
            var e = await eligibility.EvaluateAsync(s, ct);
            var above = e.DossierLapsed;
            gateRows.Add((s.ProjectId, s.SalesGateLevel != "CLOSED", above));
            if (above)
                items.Add(new("H", "GATE_ABOVE_DOSSIER", s.ProjectId, s.Id, null,
                    $"Phân khu {s.SubdivisionCode}: cổng đang mở {e.StoredLevel} nhưng hồ sơ hiện chỉ đáp ứng {e.ReadyLevel} ({string.Join(", ", e.Problems.Take(5))}). " +
                    "Cần trình quyết định thu hẹp/đóng cổng hoặc bổ sung hồ sơ."));
        }
        foreach (var d in pending)
            items.Add(new("L", "GATE_DECISION_PENDING", d.ProjectId, d.SubdivisionId, null, $"Quyết định cổng bán hàng SG-{d.Id} đang chờ duyệt."));
        foreach (var g in docs.Where(d => d.Status == "DRAFT").GroupBy(d => d.ProjectId))
            items.Add(new("L", "DOCUMENT_DRAFT", g.Key, null, null, $"{g.Count()} giấy tờ nháp chưa được xác minh."));

        var projectIds = docs.Select(d => d.ProjectId).Concat(gateRows.Select(g => g.ProjectId)).Concat(pending.Select(x => x.ProjectId)).Distinct().ToList();
        var list = new List<ProjectLegalRisk>();
        foreach (var id in projectIds)
        {
            var info = await projects.GetProjectAsync(id, ct);
            var pd = docs.Where(d => d.ProjectId == id).ToList();
            var pi = items.Where(i => i.ProjectId == id).ToList();
            list.Add(new ProjectLegalRisk(id, info?.ProjectCode, info?.ProjectName, pd.Count(d => d.Status == "DRAFT"),
                pd.Count(d => d.Status == "VERIFIED" && !Lapsed(d)), pi.Count(i => i.Code == "DOCUMENT_EXPIRING"), pd.Count(Lapsed),
                pd.Count(d => d.Status == "REVOKED"), gateRows.Count(g => g.ProjectId == id && g.Open), gateRows.Count(g => g.ProjectId == id && g.Above),
                pending.Count(x => x.ProjectId == id), pi.Any(i => i.Severity == "H") ? "H" : pi.Any(i => i.Severity == "M") ? "M" : pi.Count > 0 ? "L" : "OK"));
        }
        var ordered = items.OrderBy(i => i.Severity switch { "H" => 0, "M" => 1, _ => 2 }).ThenBy(i => i.ProjectId).ThenBy(i => i.Code).Take(500).ToList();
        return new LegalRiskDashboard(today, days, items.Count(i => i.Severity == "H"), items.Count(i => i.Severity == "M"), items.Count(i => i.Severity == "L"),
            list.OrderBy(x => x.RiskLevel switch { "H" => 0, "M" => 1, "L" => 2, _ => 3 }).ThenBy(x => x.ProjectCode).ToList(), ordered);
    }
}

/// <summary>
/// ADR-115: expiry alerts for one tenant (run by <see cref="LegalExpiryAlertJob"/> in a scope fixed to the tenant). For each verified document
/// with an expiry date: the smallest configured milestone it has reached (D90, D30, D7… from LGL_EXPIRY_ALERT_DAYS, 30 days when the setting is
/// missing) or EXPIRED is announced once (lgl.LegalExpiryAlert, unique per document and milestone), to the holders of lgl.document.manage /
/// lgl.document.verify (and lgl.salesgate.submit when an open sales gate rests on the document) and the person who entered it. A document past
/// its expiry date moves VERIFIED → EXPIRED (a date fact, not a decision; V106 allows the transition). Nothing is approved, closed or deleted.
/// </summary>
public sealed class LegalExpiryAlerter(IDbSession db, IBusinessRules rules, INotificationSink notify, IUserDirectory users, IProjectDirectory projects,
    IAuditLog audit, IClock clock, IServiceProvider services) : RepositoryBase(db)
{
    public static readonly IReadOnlyList<int> DefaultDaysBefore = [30];

    private sealed record Candidate(long Id, long LegalEntityId, long ProjectId, string DocumentNo, string TypeName, string Status, DateOnly ExpiryDate,
        long? CreatedBy);

    /// <summary>onLapse of LGL_EXPIRY_ALERT_DAYS: RESTRICT (default when missing) or WARN.</summary>
    public static string ParseOnLapse(string? valueJson)
    {
        if (valueJson is null) return LegalCodes.LapseRestrict;
        using var doc = JsonDocument.Parse(valueJson);
        return doc.RootElement.TryGetProperty("onLapse", out var v) && v.ValueKind == JsonValueKind.String && v.GetString() == LegalCodes.LapseWarn
            ? LegalCodes.LapseWarn : LegalCodes.LapseRestrict;
    }

    public static IReadOnlyList<int> ParseDays(string? valueJson)
    {
        if (valueJson is null) return DefaultDaysBefore;
        using var doc = JsonDocument.Parse(valueJson);
        var list = doc.RootElement.TryGetProperty("daysBefore", out var a) && a.ValueKind == JsonValueKind.Array
            ? a.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Number && x.TryGetInt32(out var n) && n is >= 0 and <= 365)
                .Select(x => x.GetInt32()).Distinct().OrderByDescending(x => x).ToList()
            : [];
        return list.Count > 0 ? list : DefaultDaysBefore;
    }

    /// <summary>Milestone reached on <paramref name="today"/>: EXPIRED, D{n} for the smallest n ≥ days left, or null (not yet in any window).</summary>
    public static string? AlertKey(DateOnly expiry, DateOnly today, IReadOnlyList<int> daysBefore)
    {
        var left = expiry.DayNumber - today.DayNumber;
        if (left < 0) return "EXPIRED";
        var stage = daysBefore.Where(d => left <= d).DefaultIfEmpty(-1).Min();
        return stage < 0 ? null : $"D{stage}";
    }

    public async Task<(int Alerts, int Expired)> RunAsync(CancellationToken ct)
    {
        var today = clock.BusinessToday;
        var candidates = (await QueryAsync<Candidate>("""
            SELECT d.Id, d.LegalEntityId, d.ProjectId, d.DocumentNo, t.TypeName, d.Status, d.ExpiryDate, d.CreatedBy
            FROM lgl.LegalDocument d JOIN lgl.LegalDocumentType t ON t.Id = d.TypeId
            WHERE d.IsDeleted = 0 AND d.Status IN ('VERIFIED', 'EXPIRED') AND d.ExpiryDate IS NOT NULL AND d.ExpiryDate <= @Until
            ORDER BY d.ExpiryDate, d.Id;
            """, new { Until = today.AddDays(366) })).ToList();
        var daysByLe = new Dictionary<long, IReadOnlyList<int>>();
        var holders = services.GetService<IPermissionDirectory>();
        int alerts = 0, expired = 0;
        foreach (var c in candidates)
        {
            ct.ThrowIfCancellationRequested();
            if (!daysByLe.TryGetValue(c.LegalEntityId, out var daysBefore))
            {
                var rule = await rules.ResolveAsync(LegalCodes.ExpiryAlertRule, new RuleScope(c.LegalEntityId), today, ct);
                daysByLe[c.LegalEntityId] = daysBefore = ParseDays(rule?.ValueJson);
            }
            var key = AlertKey(c.ExpiryDate, today, daysBefore);
            if (c.Status == "EXPIRED" && key != "EXPIRED") continue;
            var mustExpire = c.Status == "VERIFIED" && key == "EXPIRED";
            if (key is null) continue;
            if (await ScalarAsync<int>("SELECT COUNT(*) FROM lgl.LegalExpiryAlert WHERE LegalDocumentId = @Id AND AlertKey = @key;", new { c.Id, key }) > 0
                && !mustExpire) continue;
            var (sent, didExpire) = await Db.InTransactionAsync(async () =>
            {
                var moved = false;
                if (mustExpire && await ExecAsync("""
                        UPDATE lgl.LegalDocument SET Status = 'EXPIRED', UpdatedAt = SYSUTCDATETIME()
                        WHERE Id = @Id AND Status = 'VERIFIED' AND IsDeleted = 0 AND ExpiryDate < @today;
                        """, new { c.Id, today }) == 1)
                {
                    moved = true;
                    await audit.WriteAsync("EXPIRE", LegalDocumentService.EntityName, c.Id, before: new { Status = "VERIFIED" },
                        after: new { Status = "EXPIRED", c.ExpiryDate, by = "job:lgl-expiry-alert" }, legalEntityId: c.LegalEntityId, ct: ct);
                }
                var openGates = await OpenGatesOnAsync(c.Id, ct);
                var recipients = new HashSet<long>();
                if (holders is not null)
                {
                    recipients.UnionWith(await holders.UsersHoldingAsync(LegalPermissions.DocumentManage, c.LegalEntityId, null, ct));
                    recipients.UnionWith(await holders.UsersHoldingAsync(LegalPermissions.DocumentVerify, c.LegalEntityId, null, ct));
                    if (openGates.Count > 0)
                        recipients.UnionWith(await holders.UsersHoldingAsync(LegalPermissions.SalesGateSubmit, c.LegalEntityId, null, ct));
                }
                if (c.CreatedBy is { } creator) recipients.Add(creator);
                if (recipients.Count == 0) recipients.UnionWith(await users.ListTenantAdminsAsync(ct));
                var left = c.ExpiryDate.DayNumber - today.DayNumber;
                int inserted;
                try
                {
                    // Append-only (V168): the row is written once, complete.
                    inserted = await ExecAsync("""
                        INSERT lgl.LegalExpiryAlert (TenantId, LegalDocumentId, AlertKey, ExpiryDate, DaysToExpiry, RecipientCount, AffectsOpenGate)
                        SELECT d.TenantId, d.Id, @key, d.ExpiryDate, @left, @n, @gate FROM lgl.LegalDocument d
                        WHERE d.Id = @Id AND NOT EXISTS (SELECT 1 FROM lgl.LegalExpiryAlert a WHERE a.LegalDocumentId = d.Id AND a.AlertKey = @key);
                        """, new { c.Id, key, left, n = recipients.Count, gate = openGates.Count > 0 });
                }
                catch (SqlException e) when (LegalText.IsUniqueViolation(e)) { inserted = 0; }
                if (inserted == 0) return (false, moved);
                var title = key == "EXPIRED"
                    ? $"Giấy tờ pháp lý đã hết hiệu lực: {c.TypeName} {c.DocumentNo}"
                    : $"Giấy tờ pháp lý sắp hết hạn ({left} ngày): {c.TypeName} {c.DocumentNo}";
                var body = $"Ngày hết hạn {c.ExpiryDate:dd/MM/yyyy}." + (openGates.Count > 0
                    ? $" Đang là căn cứ cổng bán hàng của phân khu {string.Join(", ", openGates)} – hồ sơ không còn đủ thì mức bán hiệu lực bị hạ ngay; cân nhắc gia hạn/thay thế hoặc trình đóng cổng."
                    : " Cần gia hạn hoặc nhập giấy tờ thay thế.");
                await notify.NotifyAsync(recipients, openGates.Count > 0 ? "LEGAL_GATE_AT_RISK" : "LEGAL_EXPIRY", title, body,
                    LegalDocumentService.EntityName, c.Id, ct);
                return (true, moved);
            }, ct: ct);
            if (sent) alerts++;
            if (didExpire) expired++;
        }
        return (alerts, expired);
    }

    /// <summary>Codes of subdivisions whose gate is open (≠ CLOSED) and has a SATISFIED checklist item resting on the document.</summary>
    internal async Task<List<string>> OpenGatesOnAsync(long documentId, CancellationToken ct)
    {
        var sids = (await QueryAsync<long>("""
            SELECT DISTINCT SubdivisionId FROM lgl.SalesGateCheck WHERE LegalDocumentId = @documentId AND Status = 'SATISFIED' AND IsDeleted = 0;
            """, new { documentId })).ToList();
        var open = new List<string>();
        foreach (var sid in sids)
            if (await projects.GetSubdivisionAsync(sid, ct) is { } s && s.SalesGateLevel != "CLOSED") open.Add(s.SubdivisionCode);
        return open;
    }
}

/// <summary>Daily (00:15 UTC = 07:15 Việt Nam): legal document expiry alerts, tenant by tenant. Idempotent (one alert per document and milestone).</summary>
public sealed class LegalExpiryAlertJob(IDbSession db, IServiceScopeFactory scopes, IClock clock) : IScheduledJob
{
    public const string JobId = "lgl-expiry-alert";

    public async Task<string> RunAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        var today = clock.BusinessToday;
        var tenants = (await db.Connection.QueryAsync<long>("""
            SELECT DISTINCT TenantId FROM lgl.LegalDocument
            WHERE IsDeleted = 0 AND Status IN ('VERIFIED', 'EXPIRED') AND ExpiryDate IS NOT NULL AND ExpiryDate <= @Until;
            """, new { Until = today.AddDays(366) })).ToList();
        int alerts = 0, expired = 0, failed = 0;
        foreach (var tenantId in tenants)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var (a, e) = await SystemScopes.ForTenantAsync(scopes, tenantId, $"job:{JobId}:{now:yyyyMMddHHmm}",
                    sp => sp.GetRequiredService<LegalExpiryAlerter>().RunAsync(ct));
                alerts += a;
                expired += e;
            }
            catch (AppException) { failed++; }
        }
        return $"tenants={tenants.Count} alerts={alerts} expired={expired} failed={failed}";
    }
}
