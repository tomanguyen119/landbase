using System.Text.Json;
using LandBase.Modules.Crm.Contracts;
using LandBase.Modules.Marketing.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Crm;

/// <param name="AllowDuplicate">Create although an open lead of the same project has the same phone / e-mail; the pair is recorded for review.</param>
public sealed record LeadRequest(long? LegalEntityId, long? ProjectId, string? FullName, string? Phone, string? Email, string? SourceChannel,
    JsonElement? Interest, JsonElement? Utm, string? Note, string? ExternalSource, string? ExternalRef, bool? AllowDuplicate, long? CampaignId = null);
public sealed record LeadUpdateRequest(string? FullName, JsonElement? Interest, string? Note, string? RowVersion);
public sealed record LeadAssignRequest(long? AssignedUserId, string? RowVersion);
/// <param name="LostReasonCode">Required for LOST (catalogue CRM_LOST_REASON, ADR-088); <paramref name="Reason"/> is then an optional note.</param>
/// <param name="UnqualifiedReasonCode">Required for UNQUALIFIED (catalogue CRM_LEAD_UNQUALIFIED_REASON, ADR-096).</param>
public sealed record LeadStatusRequest(string? Status, string? Reason, string? RowVersion, string? LostReasonCode = null, string? UnqualifiedReasonCode = null);
/// <summary>Close as lost (ADR-088): a reason from CRM_LOST_REASON (top-level or detail item) and an optional note.</summary>
public sealed record LeadCloseLostRequest(string? LostReasonCode, string? Note, string? RowVersion);
public sealed record LeadReopenRequest(string? Reason, string? RowVersion);
public sealed record OpportunityCloseRequest(string? LostReasonCode, string? Note, string? RowVersion);
public sealed record OpportunityReopenRequest(string? Reason, string? RowVersion);
public sealed record LeadDuplicateRequest(long? DuplicateOfLeadId, string? RowVersion);
/// <summary>Either an existing visible customer or the data of a new one (contacts default to the lead's phone / e-mail).</summary>
public sealed record LeadConvertRequest(long? CustomerId, CreateCustomerRequest? Customer, bool? CreateOpportunity, decimal? ExpectedValue,
    DateOnly? ExpectedCloseDate, string? RowVersion);
public sealed record LeadListQuery(long? ProjectId, string? Status, string? SourceChannel, long? AssignedUserId, string? Search, string? Phone,
    int Page = 1, int PageSize = 50, long? CampaignId = null, IReadOnlyList<CustomFieldFilter>? CustomFields = null,
    DateOnly? CreatedFrom = null, DateOnly? CreatedTo = null, bool? Overdue = null, string? Sort = null);
/// <summary>Filters of the lead summary (same scope and meaning as the list); dates are business (Vietnam) dates, both inclusive.</summary>
public sealed record LeadSummaryQuery(long? ProjectId, string? SourceChannel, long? AssignedUserId, long? CampaignId, DateOnly? From, DateOnly? To,
    string? Bucket);
public sealed record ActivityRequest(long? LeadId, long? CustomerId, long? OpportunityId, string? ActivityType, string? Subject, string? Content,
    DateTime? DueAt, bool? Done, string? OutcomeCode);

public sealed record LeadListItem(long Id, string LeadCode, long LegalEntityId, long? ProjectId, string FullName, string? PhoneMasked, string? EmailMasked,
    string SourceChannel, string Status, long? AssignedUserId, DateTime? FirstContactDueAt, bool IsOverdue, DateTime CreatedAt,
    long? CampaignId = null, int? Score = null, string? Priority = null, DateTime? FirstContactedAt = null, DateTime? UpdatedAt = null,
    long? CustomerId = null);
public sealed record LeadSummaryPeriod(DateOnly From, DateOnly To, long Total, IReadOnlyDictionary<string, long> ByStatus);
public sealed record LeadFunnel(long Total, long Contacted, long Qualified, long Converted);
public sealed record LeadSourceRow(string Code, long Total, long Converted);
public sealed record LeadCampaignRow(long? CampaignId, long Total, long Qualified, long Converted);
public sealed record LeadAssigneeRow(long? UserId, long Total, long Contacted, long Qualified, long Converted, long Overdue);
public sealed record LeadSeriesPoint(DateOnly BucketStart, long Created, long Converted);
/// <summary>Lead workspace report (2026-12): the leads CREATED in [From, To] (all when no dates) counted once with their CURRENT status; DUPLICATE
/// leads are left out of every total (they are not unique leads) but shown in ByStatus. Contacted = first contact recorded or status past NEW;
/// qualified = QUALIFIED or CONVERTED. Previous = the same-length period just before From.</summary>
public sealed record LeadSummaryDto(DateOnly? From, DateOnly? To, string Bucket, long Total, IReadOnlyDictionary<string, long> ByStatus, long Overdue,
    LeadSummaryPeriod? Previous, LeadFunnel Funnel, IReadOnlyList<LeadSourceRow> BySource, IReadOnlyList<LeadCampaignRow> ByCampaign,
    IReadOnlyList<LeadAssigneeRow> ByAssignee, IReadOnlyList<LeadSeriesPoint> Series);
public sealed record ActivityDto(long Id, long? CustomerId, long? LeadId, long? OpportunityId, string ActivityType, string Subject, string? Content,
    DateTime? DueAt, DateTime? DoneAt, long OwnerUserId, string? OutcomeCode, string Source, DateTime CreatedAt);
public sealed record LeadDto(long Id, string LeadCode, long LegalEntityId, long? ProjectId, long? CustomerId, string FullName, string? PhoneMasked,
    string? EmailMasked, string SourceChannel, JsonElement? Interest, JsonElement? Utm, string? Note, string Status, string? StatusReason,
    long? DuplicateOfLeadId, long? AssignedUserId, DateTime? AssignedAt, DateTime? FirstContactDueAt, DateTime? FirstContactedAt, bool IsOverdue,
    string? ExternalSource, string? ExternalRef, DateTime CreatedAt, string RowVersion, IReadOnlyList<ActivityDto> Activities, long? CampaignId = null,
    string? LostReasonCode = null, string? UnqualifiedReasonCode = null, int ReopenCount = 0, string? Priority = null);
public sealed record LeadConvertResult(long LeadId, long CustomerId, long? OpportunityId);
public sealed record OpportunityDto(long Id, string OpportunityCode, long CustomerId, long ProjectId, long? LeadId, long OwnerUserId, string Stage,
    decimal? ExpectedValue, DateOnly? ExpectedCloseDate, DateTime CreatedAt, string? LostReasonCode = null, string? CloseNote = null,
    DateTime? ClosedAt = null, string RowVersion = "", long? TransactionId = null, long? AgencyPartnerId = null);
/// <summary>Survivor: one of the pair's two customers; the other is retired (ADR-061). Reason is kept in the merge log.</summary>
public sealed record MergeCustomersRequest(long? SurvivorId, string? Reason);

public sealed record DuplicateCandidateDto(long Id, string EntityType, long LeftId, long RightId, string MatchKeys, decimal Score, string Status,
    DateTime CreatedAt);

/// <summary>
/// M08 leads (03 §3.12, 06 §3.9). Leads are business rows of a legal entity (row-level security) and, with a project, of the caller's project
/// scope. Phone / e-mail are stored like customer contacts (encrypted + hash + masked). An import is idempotent on (ExternalSource,
/// ExternalRef). The first-contact SLA comes from CRM_LEAD_ASSIGNMENT when approved; nobody owns or protects a lead or customer automatically
/// (BQ-30), duplicates are flagged for a person.
/// </summary>
public sealed class LeadService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IPiiProtector pii, IProjectAccess access,
    IProjectDirectory projects, IUserDirectory users, IBusinessRules rules, CustomerService customers, IAuditLog audit, IOutbox outbox, IClock clock, IMarketingDirectory marketing,
    ICatalogue catalogue, ICustomFieldQuery customFields, CustomerProtectionService protection, IOpportunityDealCheck? deals = null)
    : RepositoryBase(db)
{
    public const string Entity = "crm.Lead";
    public static readonly string[] SourceChannels =
        ["WEBSITE", "FACEBOOK", "ZALO", "GOOGLE", "TIKTOK", "EVENT", "REFERRAL", "AGENCY", "WALK_IN", "HOTLINE", "IMPORT", "OTHER"];
    public static readonly string[] OpenStatuses = ["NEW", "CONTACTING", "QUALIFIED"];
    public static readonly string[] ActivityTypes = ["CALL", "MEETING", "SITE_VISIT", "ZALO", "EMAIL", "SMS", "NOTE", "TASK"];

    /// <summary>Transitions a person may ask for (03 §3.12); NEW → CONTACTING happens with the first completed activity, CONVERTED / DUPLICATE
    /// through their own commands.</summary>
    internal static readonly IReadOnlyDictionary<string, string[]> ManualTransitions = new Dictionary<string, string[]>
    {
        ["NEW"] = ["LOST"],
        ["CONTACTING"] = ["QUALIFIED", "UNQUALIFIED", "LOST"],
        ["QUALIFIED"] = ["LOST"],
        ["UNQUALIFIED"] = ["CONTACTING"],
        ["LOST"] = ["CONTACTING"],
    };

    // ------------------------------------------------------------------------------------------------------------------ queries

    public async Task<PagedResult<LeadListItem>> ListAsync(LeadListQuery q, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.LeadView);
        var scope = await access.ForPermissionAsync(CrmPermissions.LeadView, ct);
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 200);
        byte[]? phoneHash = string.IsNullOrWhiteSpace(q.Phone) ? null
            : pii.Hash(me.TenantId, PiiPurpose.Phone, Pii.NormalizePhone(q.Phone) ?? throw ValidationException.For("phone", "Số điện thoại không hợp lệ."));
        var p = new
        {
            projectId = q.ProjectId, status = q.Status?.Trim().ToUpperInvariant() is { Length: > 0 } s ? s : null,
            source = Input.OptionalCode(q.SourceChannel, "sourceChannel"), campaignId = q.CampaignId, assigned = q.AssignedUserId, search = Like(q.Search), phoneHash,
            all = scope.All, projectIds = scope.ProjectIds.DefaultIfEmpty(-1).ToArray(), now = clock.UtcNow, skip = (page - 1) * size, size,
            fromUtc = StartUtc(q.CreatedFrom), toUtc = StartUtc(q.CreatedTo?.AddDays(1)), overdue = q.Overdue == true,
            // Custom field filter (ADR-079 / ADR-084): ids from the platform service, intersected with this module's scope.
            cfIds = q.CustomFields is { Count: > 0 } cf ? await customFields.MatchingIdsJsonAsync(CustomFieldEntityTypes.Lead, cf, ct) : null,
        };
        var where = $"""
            FROM crm.Lead l
            WHERE l.IsDeleted = 0 AND (l.ProjectId IS NULL OR @all = 1 OR l.ProjectId IN @projectIds)
              AND (@projectId IS NULL OR l.ProjectId = @projectId) AND (@status IS NULL OR l.Status = @status)
              AND (@cfIds IS NULL OR {CustomFieldFilterSql.Where("l.Id", "@cfIds")})
              AND (@source IS NULL OR l.SourceChannel = @source) AND (@campaignId IS NULL OR l.CampaignId = @campaignId) AND (@assigned IS NULL OR l.AssignedUserId = @assigned)
              AND (@search IS NULL OR l.FullName LIKE @search OR l.LeadCode LIKE @search) AND (@phoneHash IS NULL OR l.PhoneHash = @phoneHash)
              AND (@fromUtc IS NULL OR l.CreatedAt >= @fromUtc) AND (@toUtc IS NULL OR l.CreatedAt < @toUtc)
              AND (@overdue = 0 OR (l.FirstContactedAt IS NULL AND l.FirstContactDueAt < @now AND l.Status = 'NEW'))
            """;
        var total = await ScalarAsync<long>($"SELECT COUNT_BIG(*) {where};", p);
        var items = (await QueryAsync<LeadListItem>($"""
            SELECT l.Id, l.LeadCode, l.LegalEntityId, l.ProjectId, l.FullName, l.PhoneMasked, l.EmailMasked, l.SourceChannel, l.Status, l.AssignedUserId,
                   l.FirstContactDueAt,
                   CAST(CASE WHEN l.FirstContactedAt IS NULL AND l.FirstContactDueAt < @now AND l.Status = 'NEW' THEN 1 ELSE 0 END AS bit) AS IsOverdue,
                   l.CreatedAt, l.CampaignId, l.Score, l.Priority, l.FirstContactedAt, l.UpdatedAt, l.CustomerId
            {where}
            ORDER BY {OrderBy(q.Sort)} OFFSET @skip ROWS FETCH NEXT @size ROWS ONLY;
            """, p)).ToList();
        return new PagedResult<LeadListItem>(items, page, size, total);
    }

    /// <summary>List order from a whitelisted key ("-" = descending); newest first by default. Nulls (score, due) sort last.</summary>
    internal static string OrderBy(string? sort)
    {
        var key = sort?.Trim().ToLowerInvariant() ?? "";
        var dir = key.StartsWith('-') ? "DESC" : "ASC";
        return key.TrimStart('-') switch
        {
            "code" => $"l.LeadCode {dir}, l.Id {dir}",
            "name" => $"l.FullName {dir}, l.Id {dir}",
            "score" => $"CASE WHEN l.Score IS NULL THEN 1 ELSE 0 END, l.Score {dir}, l.Id DESC",
            "due" => $"CASE WHEN l.FirstContactDueAt IS NULL THEN 1 ELSE 0 END, l.FirstContactDueAt {dir}, l.Id DESC",
            "updated" => $"COALESCE(l.UpdatedAt, l.CreatedAt) {dir}, l.Id {dir}",
            "created" => $"l.CreatedAt {dir}, l.Id {dir}",
            _ => "l.Id DESC",
        };
    }

    /// <summary>Start of a business (Vietnam) date in UTC; null stays null.</summary>
    private static DateTime? StartUtc(DateOnly? d) =>
        d is { } x ? TimeZoneInfo.ConvertTimeToUtc(x.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified), SystemClock.VietnamTimeZone) : null;

    public static readonly string[] SummaryBuckets = ["DAY", "WEEK", "MONTH", "QUARTER", "YEAR"];

    /// <summary>Lead workspace report: see <see cref="LeadSummaryDto"/> for what is counted (crm.lead.view, project scope).</summary>
    public async Task<LeadSummaryDto> SummaryAsync(LeadSummaryQuery q, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.LeadView);
        var scope = await access.ForPermissionAsync(CrmPermissions.LeadView, ct);
        if (q.From is { } f0 && q.To is { } t0 && t0 < f0) throw ValidationException.For("to", "Đến ngày phải sau từ ngày.");
        var bucket = string.IsNullOrWhiteSpace(q.Bucket)
            ? (q.From is { } bf && q.To is { } bt && bt.DayNumber - bf.DayNumber <= 62 ? "DAY" : "MONTH")
            : Input.OneOf(q.Bucket.Trim().ToUpperInvariant(), "bucket", SummaryBuckets);
        var source = Input.OptionalCode(q.SourceChannel, "sourceChannel");
        var projectIds = scope.ProjectIds.DefaultIfEmpty(-1).ToArray();
        var now = clock.UtcNow;
        object Args(DateOnly? from, DateOnly? to) => new
        {
            projectId = q.ProjectId, source, campaignId = q.CampaignId, assigned = q.AssignedUserId, all = scope.All, projectIds, now,
            fromUtc = StartUtc(from), toUtc = StartUtc(to?.AddDays(1)),
        };
        const string Where = """
            FROM crm.Lead l
            WHERE l.IsDeleted = 0 AND (l.ProjectId IS NULL OR @all = 1 OR l.ProjectId IN @projectIds)
              AND (@projectId IS NULL OR l.ProjectId = @projectId) AND (@source IS NULL OR l.SourceChannel = @source)
              AND (@campaignId IS NULL OR l.CampaignId = @campaignId) AND (@assigned IS NULL OR l.AssignedUserId = @assigned)
              AND (@fromUtc IS NULL OR l.CreatedAt >= @fromUtc) AND (@toUtc IS NULL OR l.CreatedAt < @toUtc)
            """;
        const string Unique = " AND l.Status <> 'DUPLICATE'";
        const string Conv = "CAST(ISNULL(SUM(CASE WHEN l.Status = 'CONVERTED' THEN 1 ELSE 0 END), 0) AS bigint)";
        const string Qual = "CAST(ISNULL(SUM(CASE WHEN l.Status IN ('QUALIFIED', 'CONVERTED') THEN 1 ELSE 0 END), 0) AS bigint)";
        const string Contacted =
            "CAST(ISNULL(SUM(CASE WHEN l.FirstContactedAt IS NOT NULL OR l.Status IN ('CONTACTING', 'QUALIFIED', 'UNQUALIFIED', 'CONVERTED') THEN 1 ELSE 0 END), 0) AS bigint)";
        const string Late = "CAST(ISNULL(SUM(CASE WHEN l.FirstContactedAt IS NULL AND l.FirstContactDueAt < @now AND l.Status = 'NEW' THEN 1 ELSE 0 END), 0) AS bigint)";
        var p = Args(q.From, q.To);

        async Task<Dictionary<string, long>> StatusCounts(object args) =>
            (await QueryAsync<StatusCount>($"SELECT l.Status, COUNT_BIG(*) AS N {Where} GROUP BY l.Status;", args)).ToDictionary(x => x.Status, x => x.N);
        static long UniqueTotal(Dictionary<string, long> m) => m.Where(kv => kv.Key != "DUPLICATE").Sum(kv => kv.Value);

        var byStatus = await StatusCounts(p);
        var funnel = (await FirstAsync<LeadFunnel>(
            $"SELECT COUNT_BIG(*) AS Total, {Contacted} AS Contacted, {Qual} AS Qualified, {Conv} AS Converted {Where}{Unique};", p))!;
        var overdue = await ScalarAsync<long>($"SELECT {Late} {Where}{Unique};", p);
        var bySource = (await QueryAsync<LeadSourceRow>(
            $"SELECT l.SourceChannel AS Code, COUNT_BIG(*) AS Total, {Conv} AS Converted {Where}{Unique} GROUP BY l.SourceChannel ORDER BY COUNT_BIG(*) DESC;", p)).ToList();
        var byCampaign = (await QueryAsync<LeadCampaignRow>(
            $"SELECT l.CampaignId, COUNT_BIG(*) AS Total, {Qual} AS Qualified, {Conv} AS Converted {Where}{Unique} GROUP BY l.CampaignId ORDER BY COUNT_BIG(*) DESC;", p)).ToList();
        var byAssignee = (await QueryAsync<LeadAssigneeRow>(
            $"SELECT l.AssignedUserId AS UserId, COUNT_BIG(*) AS Total, {Contacted} AS Contacted, {Qual} AS Qualified, {Conv} AS Converted, {Late} AS Overdue " +
            $"{Where}{Unique} GROUP BY l.AssignedUserId ORDER BY COUNT_BIG(*) DESC;", p)).ToList();
        // Created per business day (Vietnam is UTC+7 all year), rolled up to the bucket here.
        var days = await QueryAsync<DayCount>(
            $"SELECT CAST(DATEADD(hour, 7, l.CreatedAt) AS date) AS Day, COUNT_BIG(*) AS Created, {Conv} AS Converted " +
            $"{Where}{Unique} GROUP BY CAST(DATEADD(hour, 7, l.CreatedAt) AS date);", p);
        var series = days
            .GroupBy(d => BucketStart(DateOnly.FromDateTime(d.Day), bucket))
            .Select(g => new LeadSeriesPoint(g.Key, g.Sum(x => x.Created), g.Sum(x => x.Converted)))
            .OrderBy(x => x.BucketStart).ToList();

        LeadSummaryPeriod? previous = null;
        if (q.From is { } from && q.To is { } to)
        {
            var len = to.DayNumber - from.DayNumber + 1;
            DateOnly pf = from.AddDays(-len), pt = from.AddDays(-1);
            var prev = await StatusCounts(Args(pf, pt));
            previous = new LeadSummaryPeriod(pf, pt, UniqueTotal(prev), prev);
        }
        return new LeadSummaryDto(q.From, q.To, bucket, UniqueTotal(byStatus), byStatus, overdue, previous, funnel, bySource, byCampaign, byAssignee, series);
    }

    private sealed record StatusCount(string Status, long N);
    private sealed record DayCount(DateTime Day, long Created, long Converted);

    /// <summary>First day of the bucket a business date falls in (weeks start on Monday).</summary>
    internal static DateOnly BucketStart(DateOnly d, string bucket) => bucket switch
    {
        "WEEK" => d.AddDays(-(((int)d.DayOfWeek + 6) % 7)),
        "MONTH" => new DateOnly(d.Year, d.Month, 1),
        "QUARTER" => new DateOnly(d.Year, (d.Month - 1) / 3 * 3 + 1, 1),
        "YEAR" => new DateOnly(d.Year, 1, 1),
        _ => d,
    };

    public async Task<LeadDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.LeadView);
        var l = await LoadAsync(id, CrmPermissions.LeadView, ct);
        var activities = permissions.Has(CrmPermissions.ActivityView)
            ? (await QueryAsync<ActivityDto>($"{ActivitySelect} WHERE LeadId = @id AND IsDeleted = 0 ORDER BY ISNULL(DoneAt, DueAt) DESC, Id DESC;", new { id })).ToList()
            : [];
        return l.ToDto(clock.UtcNow, activities);
    }

    // ------------------------------------------------------------------------------------------------------------------ commands

    public async Task<(LeadDto Lead, bool Created)> CreateAsync(LeadRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.LeadCreate);
        long le;
        if (r.ProjectId is { } projectId)
        {
            var project = await projects.GetProjectAsync(projectId, ct);
            if (project is null || !(await access.ForPermissionAsync(CrmPermissions.LeadCreate, ct)).Allows(projectId)) throw new NotFoundException("Dự án", projectId);
            le = project.LegalEntityId;
        }
        else if (r.LegalEntityId is { } requested)
            le = me.LegalEntityIds.Contains(requested) ? requested : throw new AccessDeniedException("LEGAL_ENTITY_FORBIDDEN", "Pháp nhân không thuộc ngữ cảnh làm việc.");
        else le = me.LegalEntityIds.Count == 1 ? me.LegalEntityIds[0] : throw ValidationException.For("legalEntityId", "Chọn dự án hoặc pháp nhân.");

        var name = Input.Text(r.FullName, "fullName", 255);
        var phone = string.IsNullOrWhiteSpace(r.Phone) ? null : PiiValues.Contact(pii, me.TenantId, "PHONE", r.Phone, "phone");
        var email = string.IsNullOrWhiteSpace(r.Email) ? null : PiiValues.Contact(pii, me.TenantId, "EMAIL", r.Email, "email");
        if (phone is null && email is null) throw ValidationException.For("phone", "Cần số điện thoại hoặc email.");
        var source = await catalogue.RequireAsync(CrmCatalogues.LeadSource, r.SourceChannel, "sourceChannel", ct: ct);   // ADR-082
        var extSource = Input.OptionalCode(r.ExternalSource, "externalSource");
        var extRef = Input.Optional(r.ExternalRef, "externalRef", 200);
        if ((extSource is null) != (extRef is null)) throw ValidationException.For("externalRef", "externalSource và externalRef đi cùng nhau.");
        var interest = Input.Json(r.Interest, "interest");
        var utm = Input.Json(r.Utm, "utm", 2000);
        var note = Input.Optional(r.Note, "note", 2000);
        if (r.CampaignId is { } campaignId)
        {
            // ADR-026: attribution is fixed at creation; the campaign must have run and belong to the lead's legal entity / project.
            var check = await marketing.CheckLeadCampaignAsync(campaignId, le, r.ProjectId, ct);
            if (!check.Allowed) throw ValidationException.For("campaignId", check.Message ?? "Chiến dịch không hợp lệ.");
        }

        if (extSource is not null && await FirstAsync<long?>("SELECT Id FROM crm.Lead WHERE ExternalSource = @extSource AND ExternalRef = @extRef;",
                new { extSource, extRef }) is { } existing)
            return (await GetAsync(existing, ct), false);   // idempotent import / intake

        var sla = await rules.ResolveAsync(CrmRules.LeadAssignment, new RuleScope(le, r.ProjectId), clock.BusinessToday, ct);
        DateTime? due = null;
        if (sla is not null)
        {
            using var doc = JsonDocument.Parse(sla.ValueJson);
            if (doc.RootElement.TryGetProperty("firstContactSlaMinutes", out var m) && m.TryGetInt32(out var minutes)) due = clock.UtcNow.AddMinutes(minutes);
        }

        var id = await Db.InTransactionAsync(async () =>
        {
            var dupes = (await QueryAsync<long>("""
                SELECT Id FROM crm.Lead WITH (UPDLOCK, HOLDLOCK)
                WHERE IsDeleted = 0 AND Status IN @OpenStatuses AND ISNULL(ProjectId, 0) = ISNULL(@ProjectId, 0)
                  AND ((@phoneHash IS NOT NULL AND PhoneHash = @phoneHash) OR (@emailHash IS NOT NULL AND EmailHash = @emailHash));
                """, new { OpenStatuses, r.ProjectId, phoneHash = phone?.Hash, emailHash = email?.Hash })).ToList();
            if (dupes.Count > 0 && r.AllowDuplicate != true)
                throw new DuplicateSuspectedException("Đã có lead đang mở cùng số điện thoại/email cho dự án này.", dupes);
            var no = await ScalarAsync<long>("SELECT NEXT VALUE FOR crm.LeadNo;");
            long newId;
            try
            {
                newId = await ScalarAsync<long>("""
                    INSERT INTO crm.Lead (TenantId, LegalEntityId, LeadCode, ProjectId, FullName, PhoneEnc, PhoneHash, PhoneMasked, EmailEnc, EmailHash,
                        EmailMasked, FirstContactDueAt, SourceChannel, CampaignId, UtmJson, InterestJson, ExternalSource, ExternalRef, Note, CreatedBy)
                    VALUES (@TenantId, @le, @code, @ProjectId, @name, @phoneEnc, @phoneHash, @phoneMasked, @emailEnc, @emailHash, @emailMasked, @due,
                        @source, @CampaignId, @utm, @interest, @extSource, @extRef, @note, @UserId);
                    SELECT CAST(SCOPE_IDENTITY() AS bigint);
                    """, new { me.TenantId, le, code = $"LD{no:00000000}", r.ProjectId, r.CampaignId, name, phoneEnc = phone?.Enc, phoneHash = phone?.Hash,
                        phoneMasked = phone?.Masked, emailEnc = email?.Enc, emailHash = email?.Hash, emailMasked = email?.Masked, due, source, utm, interest,
                        extSource, extRef, note, me.UserId });
            }
            catch (SqlException e) when (e.Number is 2601 or 2627)
            {
                throw new ConflictException("Lead với mã ngoài này đã được nhập.", "CONFLICT");
            }
            catch (SqlException e) when (e.Number == 51132)
            {
                throw ValidationException.For("campaignId", "Chiến dịch không còn hợp lệ cho pháp nhân / dự án của lead.");
            }
            foreach (var other in dupes)
                await ExecAsync("""
                    INSERT INTO crm.DuplicateCandidate (TenantId, EntityType, LeftId, RightId, MatchKeys, Score, CreatedBy)
                    VALUES (@TenantId, 'LEAD', @other, @newId, @keys, 90, @UserId);
                    """, new { me.TenantId, other, newId, keys = phone is not null ? "PHONE" : "EMAIL", me.UserId });
            if (sla is not null)
                await rules.RecordEvaluationAsync(sla, Entity, newId, "{}", JsonSerializer.Serialize(new { firstContactDueAt = due }), ct);
            await audit.WriteAsync("CREATE", Entity, newId, after: new { name, r.ProjectId, source, r.CampaignId, phone = phone?.Masked, email = email?.Masked, extSource, extRef },
                legalEntityId: le, ct: ct);
            await outbox.EnqueueAsync(new LeadCreated(me.TenantId, le, newId, $"LD{no:00000000}", r.ProjectId, source, r.CampaignId), ct);
            return newId;
        }, ct: ct);
        return (await GetAsync(id, ct), true);
    }

    public async Task<LeadDto> UpdateAsync(long id, LeadUpdateRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.LeadUpdate);
        var rowVersion = Input.RowVersion(r.RowVersion);
        var l = await LoadAsync(id, CrmPermissions.LeadUpdate, ct);
        RequireOpen(l);
        var name = Input.Text(r.FullName ?? l.FullName, "fullName", 255);
        var interest = r.Interest is null ? l.InterestJson : Input.Json(r.Interest, "interest");
        var note = r.Note is null ? l.Note : Input.Optional(r.Note, "note", 2000);
        await Db.InTransactionAsync(async () =>
        {
            await UpdateOrConflictAsync("""
                UPDATE crm.Lead SET FullName = @name, InterestJson = @interest, Note = @note, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @id AND RowVersion = @rowVersion AND IsDeleted = 0;
                """, new { name, interest, note, me.UserId, id, rowVersion });
            await audit.WriteAsync("UPDATE", Entity, id, before: new { l.FullName, l.Note }, after: new { name, note }, legalEntityId: l.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<LeadDto> AssignAsync(long id, LeadAssignRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.LeadAssign);
        var rowVersion = Input.RowVersion(r.RowVersion);
        var l = await LoadAsync(id, CrmPermissions.LeadAssign, ct);
        RequireOpen(l);
        var userId = r.AssignedUserId ?? throw ValidationException.For("assignedUserId", "Bắt buộc.");
        var u = (await users.GetUsersAsync([userId], ct)).FirstOrDefault();
        if (u is null || !u.IsActive || u.UserType != "INTERNAL") throw ValidationException.For("assignedUserId", "Người dùng nội bộ đang hoạt động của tenant.");
        await Db.InTransactionAsync(async () =>
        {
            await UpdateOrConflictAsync("""
                UPDATE crm.Lead SET AssignedUserId = @assignee, AssignedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @id AND RowVersion = @rowVersion AND IsDeleted = 0;
                """, new { assignee = userId, me.UserId, id, rowVersion });
            await audit.WriteAsync("ASSIGN", Entity, id, before: new { l.AssignedUserId }, after: new { assignedUserId = userId }, legalEntityId: l.LegalEntityId, ct: ct);
            await outbox.EnqueueAsync(new LeadAssigned(me.TenantId, l.LegalEntityId, id, userId, l.AssignedUserId), ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<LeadDto> ChangeStatusAsync(long id, LeadStatusRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.LeadUpdate);
        var rowVersion = Input.RowVersion(r.RowVersion);
        var l = await LoadAsync(id, CrmPermissions.LeadUpdate, ct);
        var to = Input.OneOf(r.Status, "status", ["NEW", "CONTACTING", "QUALIFIED", "UNQUALIFIED", "CONVERTED", "DUPLICATE", "LOST"]);
        if (!ManualTransitions.TryGetValue(l.Status, out var allowed) || !allowed.Contains(to))
            throw new BusinessRuleException("INVALID_TRANSITION", $"Không chuyển lead từ {l.Status} sang {to}.");
        var reason = Input.Optional(r.Reason, "reason", 1000);
        // ADR-088: lost needs a reason from the tenant's CRM_LOST_REASON (the free text is an optional note); reopening a lost lead is its own
        // permission and is audited as REOPEN. The lost reason is cleared on reopen (kept in the audit trail).
        // ADR-096 (BQ-180): unqualified needs a reason from CRM_LEAD_UNQUALIFIED_REASON; reopening a lost or unqualified lead needs the reopen
        // permission (team lead / floor director) and a written reason, and is counted (leads reopened more than twice show in the report).
        var reopen = l.Status is "LOST" or "UNQUALIFIED";
        if (reopen)
        {
            await EnsureInScopeAsync(CrmPermissions.LeadReopen, l.ProjectId, ct);
            if (reason is null) throw ValidationException.For("reason", "Bắt buộc nêu lý do mở lại lead.");
        }
        var lostReason = to == "LOST" ? await RequireLostReasonAsync(r.LostReasonCode, ct) : null;
        var unqualifiedReason = to == "UNQUALIFIED"
            ? await catalogue.RequireAsync(CrmCatalogues.LeadUnqualifiedReason, r.UnqualifiedReasonCode, "unqualifiedReasonCode", ct: ct) : null;
        await Db.InTransactionAsync(async () =>
        {
            await UpdateOrConflictAsync("""
                UPDATE crm.Lead SET Status = @to, StatusReason = @reason, LostReasonCode = @lostReason, UnqualifiedReasonCode = @unqualifiedReason,
                    ReopenCount = ReopenCount + @reopened, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @id AND RowVersion = @rowVersion AND IsDeleted = 0;
                """, new { to, reason, lostReason, unqualifiedReason, reopened = reopen ? 1 : 0, me.UserId, id, rowVersion });
            await audit.WriteAsync(reopen ? "REOPEN" : to == "LOST" ? "CLOSE_LOST" : to == "UNQUALIFIED" ? "CLOSE_UNQUALIFIED" : "STATUS_CHANGE", Entity, id,
                before: new { l.Status, l.StatusReason, l.LostReasonCode, l.UnqualifiedReasonCode, l.ReopenCount },
                after: new { status = to, reason, lostReasonCode = lostReason, unqualifiedReasonCode = unqualifiedReason,
                    reopenCount = l.ReopenCount + (reopen ? 1 : 0) },
                legalEntityId: l.LegalEntityId, ct: ct);
            await outbox.EnqueueAsync(new LeadStatusChanged(me.TenantId, l.LegalEntityId, id, l.Status, to), ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Close a lead as LOST with a catalogue reason (ADR-088) – same state machine and event as <see cref="ChangeStatusAsync"/>.</summary>
    public Task<LeadDto> CloseLostAsync(long id, LeadCloseLostRequest r, CancellationToken ct = default) =>
        ChangeStatusAsync(id, new LeadStatusRequest("LOST", r.Note, r.RowVersion, r.LostReasonCode), ct);

    /// <summary>Reopen a LOST or UNQUALIFIED lead: back to CONTACTING (crm.lead.reopen, reason required, counted, audited, Lead.StatusChanged).</summary>
    public async Task<LeadDto> ReopenAsync(long id, LeadReopenRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.LeadReopen);
        var l = await LoadAsync(id, CrmPermissions.LeadView, ct);
        if (l.Status is not ("LOST" or "UNQUALIFIED"))
            throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ mở lại được lead đã mất (LOST) hoặc không đạt (UNQUALIFIED).");
        return await ChangeStatusAsync(id, new LeadStatusRequest("CONTACTING", r.Reason, r.RowVersion), ct);
    }

    public async Task<LeadDto> MarkDuplicateAsync(long id, LeadDuplicateRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.LeadUpdate);
        var rowVersion = Input.RowVersion(r.RowVersion);
        var l = await LoadAsync(id, CrmPermissions.LeadUpdate, ct);
        if (l.Status != "NEW") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ lead mới (NEW) được đánh dấu trùng.");
        var originalId = r.DuplicateOfLeadId ?? throw ValidationException.For("duplicateOfLeadId", "Bắt buộc.");
        if (originalId == id) throw ValidationException.For("duplicateOfLeadId", "Không trùng với chính nó.");
        var original = await LoadAsync(originalId, CrmPermissions.LeadView, ct);
        if (original.Status == "DUPLICATE") throw ValidationException.For("duplicateOfLeadId", "Lead gốc cũng là lead trùng; chọn lead gốc thật.");
        await Db.InTransactionAsync(async () =>
        {
            await UpdateOrConflictAsync("""
                UPDATE crm.Lead SET Status = 'DUPLICATE', DuplicateOfLeadId = @originalId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @id AND RowVersion = @rowVersion AND IsDeleted = 0;
                """, new { originalId, me.UserId, id, rowVersion });
            await ExecAsync("""
                UPDATE crm.Activity SET LeadId = @originalId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId WHERE LeadId = @id AND IsDeleted = 0;
                UPDATE crm.DuplicateCandidate SET Status = 'MERGED', ResolvedBy = @UserId, ResolvedAt = SYSUTCDATETIME()
                WHERE EntityType = 'LEAD' AND Status = 'OPEN' AND LeftId = @left AND RightId = @right;
                """, new { originalId, id, me.UserId, left = Math.Min(id, originalId), right = Math.Max(id, originalId) });
            await audit.WriteAsync("MARK_DUPLICATE", Entity, id, after: new { duplicateOfLeadId = originalId }, legalEntityId: l.LegalEntityId, ct: ct);
            await outbox.EnqueueAsync(new LeadStatusChanged(me.TenantId, l.LegalEntityId, id, l.Status, "DUPLICATE"), ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>
    /// QUALIFIED → CONVERTED (03 §3.12): links an existing visible customer (to the lead's legal entity and project) or creates one through the
    /// customer duplicate checks; the consent purposes required for LEAD_CONVERT by CRM_CONSENT_PURPOSES must be granted; an opportunity is
    /// opened for the lead's project unless declined. All in one transaction.
    /// </summary>
    public async Task<LeadConvertResult> ConvertAsync(long id, LeadConvertRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.LeadConvert);
        var rowVersion = Input.RowVersion(r.RowVersion);
        var l = await LoadAsync(id, CrmPermissions.LeadConvert, ct);
        if (l.Status != "QUALIFIED") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ lead đã đủ điều kiện (QUALIFIED) được chuyển đổi.");
        if ((r.CustomerId is null) == (r.Customer is null)) throw ValidationException.For("customerId", "Chọn khách hàng có sẵn hoặc nhập khách hàng mới.");
        if (r.ExpectedValue is < 0) throw ValidationException.For("expectedValue", "Không âm.");
        var withOpportunity = r.CreateOpportunity ?? true;
        if (withOpportunity && l.ProjectId is not null) permissions.Ensure(CrmPermissions.OpportunityManage);
        var result = await Db.InTransactionAsync(async () =>
        {
            long customerId;
            if (r.CustomerId is { } existing)
            {
                await customers.LoadAsync(existing);
                var policy = await ConsentPolicy.RequireAsync(rules, l.LegalEntityId, clock.BusinessToday, ct);
                policy.RequireGranted(ConsentPolicy.ActionLeadConvert, await customers.ActivePurposesAsync(existing));
                await customers.LinkEntityAsync(existing, l.LegalEntityId, "LEAD");
                customerId = existing;
            }
            else
            {
                permissions.Ensure(CrmPermissions.CustomerCreate);
                var c = r.Customer!;
                var contacts = c.ContactPoints is { Count: > 0 } ? c.ContactPoints : DefaultContacts(l);
                customerId = await customers.CreateInTransactionAsync(c with { LegalEntityId = l.LegalEntityId, ContactPoints = contacts,
                    FullName = c.FullName ?? l.FullName, SourceChannel = c.SourceChannel ?? l.SourceChannel }, "LEAD", ConsentPolicy.ActionLeadConvert, ct);
            }
            // LD-006: registration through a converted lead – protected for the converting sales person (SALE) or the lead's agency (AGENCY);
            // a protection already running for someone else is kept (first registration wins).
            var leadAgency = await ScalarAsync<long?>("SELECT AgencyPartnerId FROM crm.Lead WHERE Id = @id;", new { id });
            await protection.OpenAsync(customerId, me.UserId, leadAgency, l.LegalEntityId, l.ProjectId, "LEAD_CONVERT", null, ct);
            long? opportunityId = null;
            if (l.ProjectId is { } projectId)
            {
                await customers.LinkProjectAsync(customerId, projectId, l.LegalEntityId, "LEAD");
                if (withOpportunity)
                {
                    var no = await ScalarAsync<long>("SELECT NEXT VALUE FOR crm.OpportunityNo;");
                    opportunityId = await ScalarAsync<long>("""
                        INSERT INTO crm.Opportunity (TenantId, LegalEntityId, OpportunityCode, CustomerId, ProjectId, LeadId, OwnerUserId, ExpectedValue,
                            ExpectedCloseDate, CreatedBy)
                        OUTPUT inserted.Id
                        VALUES (@TenantId, @LegalEntityId, @code, @customerId, @projectId, @id, @owner, @ExpectedValue, @ExpectedCloseDate, @UserId);
                        """, new { me.TenantId, l.LegalEntityId, code = $"CH{no:00000000}", customerId, projectId, id, owner = l.AssignedUserId ?? me.UserId,
                            r.ExpectedValue, r.ExpectedCloseDate, me.UserId });
                }
            }
            await UpdateOrConflictAsync("""
                UPDATE crm.Lead SET Status = 'CONVERTED', CustomerId = @customerId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @id AND RowVersion = @rowVersion AND IsDeleted = 0;
                """, new { customerId, me.UserId, id, rowVersion });
            await audit.WriteAsync("CONVERT", Entity, id, after: new { customerId, opportunityId }, legalEntityId: l.LegalEntityId, ct: ct);
            await outbox.EnqueueAsync(new LeadConverted(me.TenantId, l.LegalEntityId, id, customerId, l.ProjectId, opportunityId), ct);
            return new LeadConvertResult(id, customerId, opportunityId);
        }, ct: ct);
        return result;
    }

    // ------------------------------------------------------------------------------------------------------------------ activities

    public async Task<IReadOnlyList<ActivityDto>> ListActivitiesAsync(long? leadId, long? customerId, CancellationToken ct = default, long? opportunityId = null)
    {
        permissions.Ensure(CrmPermissions.ActivityView);
        if (leadId is { } lid) await LoadAsync(lid, CrmPermissions.LeadView, ct);
        else if (customerId is { } cid) await customers.LoadAsync(cid);
        else if (opportunityId is { } oid) await LoadOpportunityAsync(oid, CrmPermissions.OpportunityView, ct);
        else throw ValidationException.For("leadId", "Chọn lead, khách hàng hoặc cơ hội.");
        return (await QueryAsync<ActivityDto>($"""
            {ActivitySelect} WHERE IsDeleted = 0 AND (@leadId IS NULL OR LeadId = @leadId) AND (@customerId IS NULL OR CustomerId = @customerId)
              AND (@opportunityId IS NULL OR OpportunityId = @opportunityId)
            ORDER BY ISNULL(DoneAt, DueAt) DESC, Id DESC;
            """, new { leadId, customerId, opportunityId })).ToList();
    }

    /// <summary>A completed activity on a NEW lead is its first contact: the lead becomes CONTACTING and the SLA clock stops (03 §3.12).</summary>
    public async Task<ActivityDto> CreateActivityAsync(ActivityRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.ActivityManage);
        var subject = Input.Text(r.Subject, "subject", 255);
        var content = Input.Optional(r.Content, "content", 4000);
        var type = await catalogue.RequireAsync(CrmCatalogues.ActivityType, r.ActivityType, "activityType", ct: ct);   // ADR-082
        var outcome = string.IsNullOrWhiteSpace(r.OutcomeCode) ? null : await catalogue.RequireAsync(CrmCatalogues.ActivityOutcome, r.OutcomeCode, "outcomeCode", ct: ct);
        long le;
        LeadRow? lead = null;
        // ADR-116: an activity may belong to an opportunity (consultation, site visit… of that deal). The opportunity gives the customer and the
        // legal entity; a customer / lead given as well must be the opportunity's own (an activity never ties two customers' histories together).
        OpportunityRow? opp = null;
        if (r.OpportunityId is { } oppId)
        {
            opp = await LoadOpportunityAsync(oppId, CrmPermissions.OpportunityView, ct);
            if (r.CustomerId is { } c0 && c0 != opp.CustomerId)
                throw ValidationException.For("customerId", "Khách hàng không phải khách của cơ hội.");
            if (r.LeadId is { } l0 && l0 != opp.LeadId)
                throw ValidationException.For("leadId", "Lead không phải lead gốc của cơ hội.");
        }
        if (opp is not null && r.LeadId is null)
            le = opp.LegalEntityId;
        else if (r.LeadId is { } leadId)
        {
            lead = await LoadAsync(leadId, CrmPermissions.LeadView, ct);
            le = lead.LegalEntityId;
        }
        else if (r.CustomerId is { } customerId)
        {
            await customers.LoadAsync(customerId);
            le = (await QueryAsync<long>("SELECT LegalEntityId FROM crm.CustomerEntityLink WHERE CustomerId = @customerId AND LegalEntityId IN @les;",
                new { customerId, les = me.LegalEntityIds })).First();
        }
        else throw ValidationException.For("leadId", "Chọn lead hoặc khách hàng.");
        var done = r.Done == true;
        var id = await Db.InTransactionAsync(async () =>
        {
            var newId = await ScalarAsync<long>("""
                INSERT INTO crm.Activity (TenantId, LegalEntityId, CustomerId, LeadId, OpportunityId, ActivityType, Subject, Content, DueAt, DoneAt, OwnerUserId,
                    OutcomeCode, CreatedBy)
                OUTPUT inserted.Id
                VALUES (@TenantId, @le, @CustomerId, @LeadId, @OpportunityId, @type, @subject, @content, @DueAt, @doneAt, @UserId, @outcome, @UserId);
                """, new { me.TenantId, le, CustomerId = r.CustomerId ?? opp?.CustomerId ?? lead?.CustomerId, r.LeadId, OpportunityId = opp?.Id, type, subject,
                    content, r.DueAt, doneAt = done ? clock.UtcNow : (DateTime?)null, me.UserId, outcome });
            if (done && lead is not null) await FirstContactAsync(lead.Id);
            if (done && (r.CustomerId ?? opp?.CustomerId ?? lead?.CustomerId) is { } protectedCustomer)
                await protection.ExtendOnActivityAsync(protectedCustomer, me.UserId, ct);   // LD-006 extendOnActivity
            await audit.WriteAsync("CREATE", "crm.Activity", newId, after: new { type, subject, r.LeadId, r.CustomerId, opportunityId = opp?.Id, done },
                legalEntityId: le, ct: ct);
            return newId;
        }, ct: ct);
        return (await FirstAsync<ActivityDto>($"{ActivitySelect} WHERE Id = @id;", new { id }))!;
    }

    public async Task<ActivityDto> CompleteActivityAsync(long id, string? outcomeCode, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.ActivityManage);
        var a = await FirstAsync<ActivityDto>($"{ActivitySelect} WHERE Id = @id AND IsDeleted = 0;", new { id }) ?? throw new NotFoundException("Hoạt động", id);
        if (a.LeadId is { } leadId) await LoadAsync(leadId, CrmPermissions.LeadView, ct);
        else if (a.CustomerId is { } customerId) await customers.LoadAsync(customerId);
        else if (a.OpportunityId is { } oppId) await LoadOpportunityAsync(oppId, CrmPermissions.OpportunityView, ct);
        if (a.DoneAt is not null) throw new BusinessRuleException("INVALID_TRANSITION", "Hoạt động đã hoàn thành.");
        var outcome = string.IsNullOrWhiteSpace(outcomeCode) ? null : await catalogue.RequireAsync(CrmCatalogues.ActivityOutcome, outcomeCode, "outcomeCode", ct: ct);
        await Db.InTransactionAsync(async () =>
        {
            await ExecAsync("""
                UPDATE crm.Activity SET DoneAt = SYSUTCDATETIME(), OutcomeCode = ISNULL(@outcome, OutcomeCode), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @id AND DoneAt IS NULL;
                """, new { outcome, me.UserId, id });
            if (a.LeadId is { } lid) await FirstContactAsync(lid);
            if (a.CustomerId is { } protectedCustomer) await protection.ExtendOnActivityAsync(protectedCustomer, me.UserId, ct);   // LD-006
            await audit.WriteAsync("COMPLETE", "crm.Activity", id, after: new { outcome }, ct: ct);
        }, ct: ct);
        return (await FirstAsync<ActivityDto>($"{ActivitySelect} WHERE Id = @id;", new { id }))!;
    }

    // ------------------------------------------------------------------------------------------------------------------ opportunities, duplicates

    public async Task<IReadOnlyList<OpportunityDto>> ListOpportunitiesAsync(long? customerId, long? projectId, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.OpportunityView);
        var scope = await access.ForPermissionAsync(CrmPermissions.OpportunityView, ct);
        if (customerId is { } cid) await customers.LoadAsync(cid);
        return (await QueryAsync<OpportunityRow>($"""
            SELECT {OpportunityColumns}
            FROM crm.Opportunity
            WHERE IsDeleted = 0 AND (@all = 1 OR ProjectId IN @projectIds) AND (@customerId IS NULL OR CustomerId = @customerId)
              AND (@projectId IS NULL OR ProjectId = @projectId)
            ORDER BY Id DESC;
            """, new { all = scope.All, projectIds = scope.ProjectIds.DefaultIfEmpty(-1).ToArray(), customerId, projectId })).Select(o => o.ToDto()).ToList();
    }

    /// <summary>One opportunity the caller may see (crm.opportunity.view, project scope) – screen context for the assistant (ADR-099).</summary>
    public async Task<OpportunityDto> GetOpportunityAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.OpportunityView);
        return (await LoadOpportunityAsync(id, CrmPermissions.OpportunityView, ct)).ToDto();
    }

    public static readonly string[] OpenStages = ["NEW", "NEEDS_IDENTIFIED", "SITE_VISIT", "NEGOTIATION", "HOLD", "DEPOSIT"];

    /// <summary>Open stage → WON (ADR-088). Records who / when and the stage it was closed from (for reopen). Nothing in sales or money changes.</summary>
    public Task<OpportunityDto> CloseWonAsync(long id, OpportunityCloseRequest r, CancellationToken ct = default) => CloseAsync(id, "WON", r, ct);

    /// <summary>Open stage → LOST with a reason from CRM_LOST_REASON and an optional note (ADR-088).</summary>
    public Task<OpportunityDto> CloseLostAsync(long id, OpportunityCloseRequest r, CancellationToken ct = default) => CloseAsync(id, "LOST", r, ct);

    private async Task<OpportunityDto> CloseAsync(long id, string to, OpportunityCloseRequest r, CancellationToken ct)
    {
        permissions.Ensure(CrmPermissions.OpportunityManage);
        var rowVersion = Input.RowVersion(r.RowVersion);
        var o = await LoadOpportunityAsync(id, CrmPermissions.OpportunityManage, ct);
        if (!OpenStages.Contains(o.Stage)) throw new BusinessRuleException("INVALID_TRANSITION", $"Cơ hội đã đóng ({o.Stage}).");
        var note = Input.Optional(r.Note, "note", 1000);
        var lostReason = to == "LOST" ? await RequireLostReasonAsync(r.LostReasonCode, ct) : null;
        // ADR-096 (BQ-180): "won" only with a deposited deal (DEPOSITED or later) – a verbal promise is not a win. The deal is linked.
        long? deal = null;
        if (to == "WON")
        {
            deal = deals is null ? null : await deals.DepositedDealAsync(id, o.TransactionId, ct);
            if (deal is null)
                throw new BusinessRuleException("CRM_WON_REQUIRES_DEPOSIT", "Chỉ đóng thắng khi cơ hội đã có giao dịch đặt cọc (đã cọc trở lên).");
        }
        await Db.InTransactionAsync(async () =>
        {
            var n = await ExecAsync("""
                UPDATE crm.Opportunity SET Stage = @to, StageBeforeClose = Stage, LostReasonCode = @lostReason, CloseNote = @note,
                    TransactionId = COALESCE(@deal, TransactionId),
                    ClosedAt = SYSUTCDATETIME(), ClosedBy = @UserId, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @id AND RowVersion = @rowVersion AND IsDeleted = 0 AND Stage IN @OpenStages;
                """, new { to, lostReason, note, deal, me.UserId, id, rowVersion, OpenStages });
            if (n == 0) throw new ConcurrencyConflictException();
            await audit.WriteAsync(to == "WON" ? "CLOSE_WON" : "CLOSE_LOST", "crm.Opportunity", id, before: new { o.Stage },
                after: new { stage = to, lostReasonCode = lostReason, note }, legalEntityId: o.LegalEntityId, ct: ct);
            await outbox.EnqueueAsync(new OpportunityStageChanged(me.TenantId, o.LegalEntityId, id, o.CustomerId, o.ProjectId, o.Stage, to, lostReason), ct);
        }, ct: ct);
        return (await LoadOpportunityAsync(id, CrmPermissions.OpportunityManage, ct)).ToDto();
    }

    /// <summary>WON / LOST → the stage it was closed from (crm.opportunity.reopen, audited with the reason given).</summary>
    public async Task<OpportunityDto> ReopenOpportunityAsync(long id, OpportunityReopenRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.OpportunityReopen);
        var rowVersion = Input.RowVersion(r.RowVersion);
        var o = await LoadOpportunityAsync(id, CrmPermissions.OpportunityReopen, ct);
        if (o.Stage is not ("WON" or "LOST")) throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ mở lại được cơ hội đã đóng thắng / thua.");
        var reason = Input.Text(r.Reason, "reason", 1000);
        var back = o.StageBeforeClose is { } s && OpenStages.Contains(s) ? s : "NEGOTIATION";
        await Db.InTransactionAsync(async () =>
        {
            var n = await ExecAsync("""
                UPDATE crm.Opportunity SET Stage = @back, StageBeforeClose = NULL, LostReasonCode = NULL, CloseNote = NULL, ClosedAt = NULL, ClosedBy = NULL,
                    UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @id AND RowVersion = @rowVersion AND IsDeleted = 0 AND Stage IN ('WON', 'LOST');
                """, new { back, me.UserId, id, rowVersion });
            if (n == 0) throw new ConcurrencyConflictException();
            await audit.WriteAsync("REOPEN", "crm.Opportunity", id, before: new { o.Stage, o.LostReasonCode, o.CloseNote, o.ClosedAt, o.ClosedBy },
                after: new { stage = back, reason }, legalEntityId: o.LegalEntityId, ct: ct);
            await outbox.EnqueueAsync(new OpportunityStageChanged(me.TenantId, o.LegalEntityId, id, o.CustomerId, o.ProjectId, o.Stage, back, null), ct);
        }, ct: ct);
        return (await LoadOpportunityAsync(id, CrmPermissions.OpportunityReopen, ct)).ToDto();
    }

    internal const string OpportunityColumns = """
        Id, LegalEntityId, OpportunityCode, CustomerId, ProjectId, LeadId, OwnerUserId, Stage, ExpectedValue, ExpectedCloseDate, CreatedAt, LostReasonCode,
        CloseNote, ClosedAt, ClosedBy, StageBeforeClose, RowVersion, TransactionId, AgencyPartnerId
        """;

    internal async Task<OpportunityRow> LoadOpportunityAsync(long id, string permission, CancellationToken ct)
    {
        var o = await FirstAsync<OpportunityRow>($"SELECT {OpportunityColumns} FROM crm.Opportunity WHERE Id = @id AND IsDeleted = 0;", new { id });
        if (o is null || !(await access.ForPermissionAsync(permission, ct)).Allows(o.ProjectId)) throw new NotFoundException("Cơ hội", id);
        return o;
    }

    /// <summary>A lost reason for new entry: an active item of CRM_LOST_REASON, top-level or a detail item under an active group.</summary>
    internal async Task<string> RequireLostReasonAsync(string? code, CancellationToken ct)
    {
        var value = (code ?? "").Trim().ToUpperInvariant();
        if (value.Length == 0) throw ValidationException.For("lostReasonCode", "Bắt buộc chọn lý do mất / thua.");
        var parent = (await catalogue.ItemsAsync(CrmCatalogues.LostReason, includeInactive: true, ct)).FirstOrDefault(i => i.Code == value)?.ParentCode;
        return await catalogue.RequireAsync(CrmCatalogues.LostReason, value, "lostReasonCode", parent, ct);
    }

    private async Task EnsureInScopeAsync(string permission, long? projectId, CancellationToken ct)
    {
        permissions.Ensure(permission);
        if (projectId is { } pid && !(await access.ForPermissionAsync(permission, ct)).Allows(pid))
            throw new AccessDeniedException("FORBIDDEN", "Bạn không có quyền này trên dự án của lead.");
    }

    internal sealed class OpportunityRow
    {
        public long Id { get; init; }
        public long LegalEntityId { get; init; }
        public string OpportunityCode { get; init; } = "";
        public long CustomerId { get; init; }
        public long ProjectId { get; init; }
        public long? LeadId { get; init; }
        public long OwnerUserId { get; init; }
        public string Stage { get; init; } = "";
        public decimal? ExpectedValue { get; init; }
        public DateTime? ExpectedCloseDate { get; init; }
        public DateTime CreatedAt { get; init; }
        public string? LostReasonCode { get; init; }
        public string? CloseNote { get; init; }
        public DateTime? ClosedAt { get; init; }
        public long? ClosedBy { get; init; }
        public string? StageBeforeClose { get; init; }
        public byte[] RowVersion { get; init; } = [];
        public long? TransactionId { get; init; }

        public long? AgencyPartnerId { get; init; }

        public OpportunityDto ToDto() => new(Id, OpportunityCode, CustomerId, ProjectId, LeadId, OwnerUserId, Stage, ExpectedValue,
            ExpectedCloseDate is { } d ? DateOnly.FromDateTime(d) : null, CreatedAt, LostReasonCode, CloseNote, ClosedAt, Convert.ToBase64String(RowVersion),
            TransactionId, AgencyPartnerId);
    }

    /// <summary>Open pairs whose both sides the caller can see (customers through their legal-entity links, leads through row-level security).</summary>
    public async Task<IReadOnlyList<DuplicateCandidateDto>> ListDuplicatesAsync(string? entityType, string? status, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.DuplicateResolve);
        var type = Input.OptionalOneOf(entityType, "entityType", ["LEAD", "CUSTOMER"]);
        var st = Input.OneOf(status ?? "OPEN", "status", ["OPEN", "MERGED", "DISMISSED"]);
        return (await QueryAsync<DuplicateCandidateDto>("""
            SELECT d.Id, d.EntityType, d.LeftId, d.RightId, d.MatchKeys, d.Score, d.Status, d.CreatedAt
            FROM crm.DuplicateCandidate d
            WHERE d.Status = @st AND (@type IS NULL OR d.EntityType = @type)
              AND ((d.EntityType = 'LEAD' AND EXISTS (SELECT 1 FROM crm.Lead a WHERE a.Id = d.LeftId AND a.IsDeleted = 0)
                                          AND EXISTS (SELECT 1 FROM crm.Lead b WHERE b.Id = d.RightId AND b.IsDeleted = 0))
                OR (d.EntityType = 'CUSTOMER'
                    AND EXISTS (SELECT 1 FROM crm.CustomerEntityLink a WHERE a.CustomerId = d.LeftId AND a.LegalEntityId IN @les)
                    AND EXISTS (SELECT 1 FROM crm.CustomerEntityLink b WHERE b.CustomerId = d.RightId AND b.LegalEntityId IN @les)))
            ORDER BY d.Id DESC;
            """, new { st, type, les = me.LegalEntityIds })).ToList();
    }

    public async Task<DuplicateCandidateDto> DismissDuplicateAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.DuplicateResolve);
        var d = (await ListDuplicatesAsync(null, "OPEN", ct)).FirstOrDefault(x => x.Id == id) ?? throw new NotFoundException("Cặp nghi trùng", id);
        await Db.InTransactionAsync(async () =>
        {
            await ExecAsync("""
                UPDATE crm.DuplicateCandidate SET Status = 'DISMISSED', ResolvedBy = @UserId, ResolvedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(),
                    UpdatedBy = @UserId
                WHERE Id = @id AND Status = 'OPEN';
                """, new { me.UserId, id });
            await audit.WriteAsync("DISMISS", "crm.DuplicateCandidate", id, before: new { d.EntityType, d.LeftId, d.RightId }, ct: ct);
        }, ct: ct);
        return d with { Status = "DISMISSED" };
    }

    /// <summary>
    /// Customer merge, conservative (ADR-061, BQ-160): the pair must be an open CUSTOMER pair the caller sees; the record retired is the one not chosen
    /// as survivor and must have no business documents (transactions, parties, quotations, opportunities, tickets, handovers, receipts), no portal
    /// account and no identity papers. Nothing is moved or deleted: the retired record becomes MERGED and points at the survivor; the log keeps who
    /// and why. Contact points and consents stay on the retired record (moving consent is a legal decision, BQ-160).
    /// </summary>
    public async Task<DuplicateCandidateDto> MergeCustomersAsync(long id, MergeCustomersRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(CrmPermissions.CustomerMerge);
        permissions.Ensure(CrmPermissions.DuplicateResolve);
        var reason = Input.Text(r.Reason, "reason", 1000);
        var d = (await ListDuplicatesAsync("CUSTOMER", "OPEN", ct)).FirstOrDefault(x => x.Id == id) ?? throw new NotFoundException("Cặp nghi trùng", id);
        var survivor = r.SurvivorId is { } s && (s == d.LeftId || s == d.RightId) ? s
            : throw ValidationException.For("survivorId", "Hồ sơ giữ lại phải là một trong hai khách của cặp.");
        var retired = survivor == d.LeftId ? d.RightId : d.LeftId;
        await Db.InTransactionAsync(async () =>
        {
            var states = (await QueryAsync<(long Id, string Status)>(
                "SELECT Id, Status FROM crm.Customer WITH (UPDLOCK, HOLDLOCK) WHERE Id IN @ids AND IsDeleted = 0;", new { ids = new[] { survivor, retired } })).ToList();
            if (states.Count != 2 || states.Any(x => x.Status is "MERGED" or "ANONYMIZED"))
                throw new BusinessRuleException("INVALID_TRANSITION", "Một trong hai khách đã được gộp hoặc ẩn danh.");
            // Documents of a legal entity the caller does not hold are hidden by row-level security, and documents exist only where the customer is
            // linked (BQ-37): the retired record must be linked only to the caller's legal entities, so the checks below see everything.
            var foreign = await ScalarAsync<int>("""
                SELECT COUNT(*) FROM crm.CustomerEntityLink WHERE CustomerId = @retired AND LegalEntityId NOT IN @les;
                """, new { retired, les = me.LegalEntityIds.DefaultIfEmpty(-1).ToArray() });
            var blockers = (await QueryAsync<string>("""
                SELECT DISTINCT Kind FROM crm.vw_CustomerDocumentReference WHERE CustomerId = @retired
                UNION SELECT N'IDENTITY' WHERE EXISTS (SELECT 1 FROM crm.CustomerIdentity WHERE CustomerId = @retired);
                """, new { retired })).ToList();
            if (foreign > 0) blockers.Add("OTHER_LEGAL_ENTITY");
            if (await users.HasPortalAccountAsync(retired, ct)) blockers.Add("PORTAL_ACCOUNT");
            if (blockers.Count > 0)
                throw new BusinessRuleException("CRM_MERGE_NOT_ALLOWED",
                    "Hồ sơ bị gộp đã có chứng từ / giấy tờ / tài khoản cổng – không gộp được. Hãy chọn hồ sơ đó làm hồ sơ giữ lại, hoặc bỏ qua cặp này.",
                    new Dictionary<string, string[]> { ["blockers"] = blockers.ToArray() });
            await ExecAsync("""
                UPDATE crm.Customer SET Status = 'MERGED', MergedIntoCustomerId = @survivor, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @retired;
                INSERT crm.CustomerMerge (TenantId, SurvivorId, MergedId, DuplicateCandidateId, Reason, MergedBy)
                VALUES (@TenantId, @survivor, @retired, @id, @reason, @UserId);
                UPDATE crm.DuplicateCandidate SET Status = 'MERGED', ResolvedBy = @UserId, ResolvedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(),
                    UpdatedBy = @UserId
                WHERE Id = @id AND Status = 'OPEN';
                """, new { survivor, retired, id, reason, me.UserId, me.TenantId });
            await audit.WriteAsync("MERGE", CustomerService.Entity, retired, before: new { Status = states.Single(x => x.Id == retired).Status },
                after: new { Status = "MERGED", MergedIntoCustomerId = survivor, DuplicateCandidateId = id }, ct: ct);
        }, ct: ct);
        return d with { Status = "MERGED" };
    }

    // ------------------------------------------------------------------------------------------------------------------ helpers

    /// <summary>First contact: NEW → CONTACTING (published as Lead.StatusChanged, ADR-081).</summary>
    private async Task FirstContactAsync(long leadId)
    {
        // crm.Lead has triggers: OUTPUT needs INTO.
        var changed = (await QueryAsync<(string From, string To, long LegalEntityId)>("""
            DECLARE @o TABLE (FromStatus nvarchar(50), ToStatus nvarchar(50), LegalEntityId bigint);
            UPDATE crm.Lead SET FirstContactedAt = ISNULL(FirstContactedAt, SYSUTCDATETIME()),
                Status = CASE WHEN Status = 'NEW' THEN 'CONTACTING' ELSE Status END, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
            OUTPUT deleted.Status, inserted.Status, inserted.LegalEntityId INTO @o
            WHERE Id = @leadId AND (Status = 'NEW' OR FirstContactedAt IS NULL) AND Status NOT IN ('CONVERTED', 'DUPLICATE');
            SELECT FromStatus, ToStatus, LegalEntityId FROM @o;
            """, new { leadId, me.UserId })).ToList();
        foreach (var c in changed.Where(c => c.From != c.To))
            await outbox.EnqueueAsync(new LeadStatusChanged(me.TenantId, c.LegalEntityId, leadId, c.From, c.To));
    }

    private IReadOnlyList<ContactInput> DefaultContacts(LeadRow l)
    {
        var list = new List<ContactInput>();
        if (l.PhoneEnc is { } p) list.Add(new ContactInput("PHONE", pii.Decrypt(p, PiiPurpose.Phone), null, true));
        if (l.EmailEnc is { } e) list.Add(new ContactInput("EMAIL", pii.Decrypt(e, PiiPurpose.Email), null, true));
        return list;
    }

    private static void RequireOpen(LeadRow l)
    {
        if (l.Status is "CONVERTED" or "DUPLICATE") throw new BusinessRuleException("INVALID_TRANSITION", "Lead đã đóng (chuyển đổi hoặc trùng).");
    }

    private async Task UpdateOrConflictAsync(string sql, object p)
    {
        int n;
        try { n = await ExecAsync(sql, p); }
        catch (SqlException e) when (e.Number is 51071 or 51072) { throw new BusinessRuleException("INVALID_TRANSITION", "Chuyển trạng thái lead không hợp lệ."); }
        if (n == 0) throw new ConcurrencyConflictException();
    }

    private async Task<LeadRow> LoadAsync(long id, string permission, CancellationToken ct)
    {
        var l = await FirstAsync<LeadRow>("""
            SELECT Id, LeadCode, LegalEntityId, ProjectId, CustomerId, FullName, PhoneEnc, PhoneMasked, EmailEnc, EmailMasked, SourceChannel, InterestJson,
                   UtmJson, Note, Status, StatusReason, DuplicateOfLeadId, AssignedUserId, AssignedAt, FirstContactDueAt, FirstContactedAt, ExternalSource,
                   ExternalRef, CreatedAt, RowVersion, CampaignId, LostReasonCode, UnqualifiedReasonCode, ReopenCount, Priority
            FROM crm.Lead WHERE Id = @id AND IsDeleted = 0;
            """, new { id });
        if (l is null || l.ProjectId is { } pid && !(await access.ForPermissionAsync(permission, ct)).Allows(pid)) throw new NotFoundException("Lead", id);
        return l;
    }

    private const string ActivitySelect = """
        SELECT Id, CustomerId, LeadId, OpportunityId, ActivityType, Subject, Content, DueAt, DoneAt, OwnerUserId, OutcomeCode, Source, CreatedAt FROM crm.Activity
        """;

    internal sealed class LeadRow
    {
        public long Id { get; init; }
        public string LeadCode { get; init; } = "";
        public long LegalEntityId { get; init; }
        public long? ProjectId { get; init; }
        public long? CustomerId { get; init; }
        public string FullName { get; init; } = "";
        public byte[]? PhoneEnc { get; init; }
        public string? PhoneMasked { get; init; }
        public byte[]? EmailEnc { get; init; }
        public string? EmailMasked { get; init; }
        public string SourceChannel { get; init; } = "";
        public string? InterestJson { get; init; }
        public string? UtmJson { get; init; }
        public string? Note { get; init; }
        public string Status { get; init; } = "";
        public string? StatusReason { get; init; }
        public long? DuplicateOfLeadId { get; init; }
        public long? AssignedUserId { get; init; }
        public DateTime? AssignedAt { get; init; }
        public DateTime? FirstContactDueAt { get; init; }
        public DateTime? FirstContactedAt { get; init; }
        public string? ExternalSource { get; init; }
        public string? ExternalRef { get; init; }
        public DateTime CreatedAt { get; init; }
        public byte[] RowVersion { get; init; } = [];
        public long? CampaignId { get; init; }
        public string? LostReasonCode { get; init; }
        public string? UnqualifiedReasonCode { get; init; }
        public int ReopenCount { get; init; }
        public string? Priority { get; init; }

        public LeadDto ToDto(DateTime now, IReadOnlyList<ActivityDto> activities) => new(Id, LeadCode, LegalEntityId, ProjectId, CustomerId, FullName,
            PhoneMasked, EmailMasked, SourceChannel, Parse(InterestJson), Parse(UtmJson), Note, Status, StatusReason, DuplicateOfLeadId, AssignedUserId,
            AssignedAt, FirstContactDueAt, FirstContactedAt, Status == "NEW" && FirstContactedAt is null && FirstContactDueAt < now, ExternalSource,
            ExternalRef, CreatedAt, Convert.ToBase64String(RowVersion), activities, CampaignId, LostReasonCode, UnqualifiedReasonCode, ReopenCount, Priority);

        private static JsonElement? Parse(string? json) => json is null ? null : JsonDocument.Parse(json).RootElement.Clone();
    }
}
