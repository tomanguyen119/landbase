using System.Security.Cryptography;
using System.Text.Json;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Platform.Rules.AdminUnits;

public sealed record AdminUnitReleaseDto(long Id, string ReleaseCode, string SourceDocument, DateOnly EffectiveFrom, string? SourceUrl, string? SourceCommit,
    string? Note, int ProvinceCount, int CommuneCount, int ChangedUnitCount, string LoadedVia, long? ImportId, DateTime LoadedAt)
{
    /// <summary>ADR-094 (BQ-204): the count checks of the import that produced the release (null for releases loaded by migration).</summary>
    public AdminUnitCountCheck? CountCheck { get; init; }
}

/// <summary>Number of units of one type: in the file and in force before the import.</summary>
public sealed record AdminUnitTypeCount(string Level, string UnitType, int Count, int CurrentCount);

/// <summary>
/// ADR-094 (BQ-204): count checks of an import – province total against the decision (34 since 01/7/2025), commune total against the decision
/// when given, totals by type (TINH / THANH_PHO_TRUNG_UONG, XA / PHUONG / DAC_KHU) and the difference with the list in force. Shown in the preview,
/// stored with the import and copied into the release; re-checked against core.AdminUnit right after the release is applied.
/// </summary>
public sealed record AdminUnitCountCheck(int ExpectedProvinceCount, int ProvinceCount, bool ProvinceCountOk, int? ExpectedCommuneCount, int CommuneCount,
    bool? CommuneCountOk, int CurrentProvinceCount, int CurrentCommuneCount, IReadOnlyList<AdminUnitTypeCount> ByType)
{
    public bool Passed => ProvinceCountOk && CommuneCountOk != false;
}

/// <param name="ExpectedProvinceCount">The number of provincial units the decision states (34 since 01/7/2025): the file must match it.</param>
/// <param name="ExpectedCommuneCount">Optional: the number of commune-level units the decision states.</param>
public sealed record AdminUnitImportRequest(string? SourceDocument, DateOnly? EffectiveFrom, int? ExpectedProvinceCount, int? ExpectedCommuneCount, string? Note);

public sealed record AdminUnitImportDto(long Id, string FileName, string FileSha256, string SourceDocument, DateOnly EffectiveFrom, string? Note,
    int ExpectedProvinceCount, int? ExpectedCommuneCount, long? BaseReleaseId, string Status, int TotalRows, int ProvinceCount, int CommuneCount,
    int ErrorCount, int AddedCount, int ChangedCount, int ClosedCount, int UnchangedCount, long? ReleaseId, long? CreatedBy, DateTime CreatedAt,
    long? CommittedBy, DateTime? CommittedAt, long? DiscardedBy, DateTime? DiscardedAt)
{
    public IReadOnlyList<AdminUnitImportError>? Errors { get; init; }
    /// <summary>ADR-094 (BQ-204).</summary>
    public AdminUnitCountCheck? CountCheck { get; init; }
}

public sealed record AdminUnitImportRowDto(int LineNumber, string UnitLevel, string UnitCode, string UnitName, string FullName, string UnitType,
    string? ParentCode, string ChangeKind, string? PreviousFullName, string? PreviousUnitType, string? PreviousParentCode);

/// <summary>
/// Vietnamese administrative units (ADR-093). Reading: any signed-in user (public national data, used by pickers and validation). Importing the
/// official list: core.adminunit.import (critical, step-up, a person) – upload CSV / XLSX → validation + change preview (stored, audited) →
/// commit (core.usp_AdminUnit_ApplyImport: new versions from the effective date, nothing deleted) or discard. The runtime login cannot write
/// core.AdminUnit / core.AdminUnitRelease otherwise.
/// </summary>
public sealed class AdminUnitService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IAuditLog audit, IClock clock, DeploymentOptions deployment)
    : RepositoryBase(db), IAdministrativeUnits
{
    public const string ImportEntity = "core.AdminUnitImport";
    private const int MaxStoredErrors = 500;
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    private const string UnitColumns = "UnitLevel AS Level, UnitCode AS Code, UnitName AS Name, FullName, UnitType, ParentCode, EffectiveFrom, EffectiveTo";
    private const string InForce = "EffectiveFrom <= @asOf AND (EffectiveTo IS NULL OR EffectiveTo > @asOf)";

    private sealed record LatestRow(long? ReleaseId, DateOnly? MaxFrom);

    private sealed record UnitRow(string Level, string Code, string Name, string FullName, string UnitType, string? ParentCode, DateOnly EffectiveFrom,
        DateOnly? EffectiveTo)
    {
        public AdminUnitView View(DateOnly asOf) => new(Level, Code, Name, FullName, UnitType, ParentCode, EffectiveFrom, EffectiveTo,
            EffectiveFrom <= asOf && (EffectiveTo is null || EffectiveTo > asOf));
    }

    // ------------------------------------------------------------------ read side

    public async Task<IReadOnlyList<AdminUnitView>> ProvincesAsync(DateOnly? asOf = null)
    {
        var d = asOf ?? clock.BusinessToday;
        return (await QueryAsync<UnitRow>($"SELECT {UnitColumns} FROM core.AdminUnit WHERE UnitLevel = 'PROVINCE' AND {InForce} ORDER BY UnitCode;",
            new { asOf = d })).Select(r => r.View(d)).ToList();
    }

    /// <summary>Communes of a province in force on the date (all of them: at most a few hundred), optionally filtered by name / code.</summary>
    public async Task<IReadOnlyList<AdminUnitView>> CommunesAsync(string provinceCode, string? q, DateOnly? asOf = null)
    {
        var d = asOf ?? clock.BusinessToday;
        var rows = (await QueryAsync<UnitRow>($"""
            SELECT {UnitColumns} FROM core.AdminUnit WHERE UnitLevel = 'COMMUNE' AND ParentCode = @provinceCode AND {InForce} ORDER BY UnitName, UnitCode;
            """, new { provinceCode = (provinceCode ?? "").Trim(), asOf = d })).Select(r => r.View(d));
        var f = AdminUnitFile.Fold(q);
        return (f.Length == 0 ? rows : rows.Where(r => r.Code.StartsWith(f, StringComparison.Ordinal) || AdminUnitFile.Fold(r.FullName).Contains(f, StringComparison.Ordinal)))
            .ToList();
    }

    public async Task<IReadOnlyDictionary<string, AdminUnitView>> FindAsync(string level, IEnumerable<string> codes, DateOnly? asOf = null,
        CancellationToken ct = default)
    {
        var d = asOf ?? clock.BusinessToday;
        var list = codes.Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim()).Distinct(StringComparer.Ordinal).ToArray();
        if (list.Length == 0) return new Dictionary<string, AdminUnitView>(StringComparer.Ordinal);
        var rows = await QueryAsync<UnitRow>($"""
            SELECT {UnitColumns} FROM (
                SELECT *, ROW_NUMBER() OVER (PARTITION BY UnitCode
                    ORDER BY CASE WHEN {InForce} THEN 0 ELSE 1 END, EffectiveFrom DESC) AS Pick
                FROM core.AdminUnit WHERE UnitLevel = @level AND UnitCode IN (SELECT [value] FROM {SqlCompat.OpenJson("@codes")} j)) x
            WHERE Pick = 1;
            """, new { level, codes = JsonSerializer.Serialize(list), asOf = d });
        return rows.ToDictionary(r => r.Code, r => r.View(d), StringComparer.Ordinal);
    }

    public async Task<IReadOnlyList<AdminAddressCheck>> CheckAsync(IReadOnlyList<(string? ProvinceCode, string? CommuneCode)> addresses,
        DateOnly? asOf = null, CancellationToken ct = default)
    {
        if (addresses.Count == 0) return [];
        var provinces = await FindAsync(AdminUnitLevels.Province, addresses.Select(a => a.ProvinceCode ?? ""), asOf, ct);
        var communes = await FindAsync(AdminUnitLevels.Commune, addresses.Select(a => a.CommuneCode ?? ""), asOf, ct);
        return addresses.Select(a => AdminUnitLevels.Check(a.ProvinceCode, a.CommuneCode, provinces, communes)).ToList();
    }

    public async Task<(AdminUnitView? Province, AdminUnitView? Commune)> RequireAsync(string? provinceCode, string? communeCode, bool provinceRequired,
        string provinceField, string communeField, DateOnly? asOf = null, CancellationToken ct = default)
    {
        var p = string.IsNullOrWhiteSpace(provinceCode) ? null : provinceCode.Trim();
        var c = string.IsNullOrWhiteSpace(communeCode) ? null : communeCode.Trim();
        if (p is null)
        {
            if (provinceRequired) throw ValidationException.For(provinceField, "Chọn tỉnh / thành phố.");
            if (c is not null) throw ValidationException.For(provinceField, "Chọn tỉnh / thành phố trước khi chọn xã / phường.");
            return (null, null);
        }
        var check = (await CheckAsync([(p, c)], asOf, ct))[0];
        return check.Problem switch
        {
            null => (check.Province, check.Commune),
            "PROVINCE_UNKNOWN" => throw ValidationException.For(provinceField, $"Mã tỉnh / thành phố '{p}' không có trong danh mục đơn vị hành chính."),
            "PROVINCE_SUPERSEDED" => throw ValidationException.For(provinceField,
                $"Mã tỉnh / thành phố '{p}' là mã cũ, không còn hiệu lực – chọn lại theo danh mục hiện hành."),
            "COMMUNE_UNKNOWN" => throw ValidationException.For(communeField, $"Mã xã / phường '{c}' không có trong danh mục đơn vị hành chính."),
            "COMMUNE_SUPERSEDED" => throw ValidationException.For(communeField,
                $"Mã xã / phường '{c}' là mã cũ, không còn hiệu lực – chọn lại theo danh mục hiện hành."),
            _ => throw ValidationException.For(communeField, $"Xã / phường '{c}' không thuộc tỉnh / thành phố '{p}'."),
        };
    }

    public async Task<IReadOnlyList<AdminUnitReleaseDto>> ReleasesAsync()
    {
        var releases = (await QueryAsync<AdminUnitReleaseDto>("""
            SELECT Id, ReleaseCode, SourceDocument, EffectiveFrom, SourceUrl, SourceCommit, Note, ProvinceCount, CommuneCount, ChangedUnitCount, LoadedVia,
                   ImportId, LoadedAt
            FROM core.AdminUnitRelease ORDER BY EffectiveFrom DESC, Id DESC;
            """)).ToList();
        var checks = (await QueryAsync<(long Id, string Json)>("SELECT Id, CountCheckJson AS Json FROM core.AdminUnitRelease WHERE CountCheckJson IS NOT NULL;"))
            .ToDictionary(x => x.Id, x => JsonSerializer.Deserialize<AdminUnitCountCheck>(x.Json, WebJson));
        return releases.Select(r => checks.TryGetValue(r.Id, out var c) ? r with { CountCheck = c } : r).ToList();
    }

    /// <summary>The units in force on the date as CSV in the import format (provinces first, then communes by province).</summary>
    public async Task<byte[]> ExportCsvAsync(DateOnly? asOf = null)
    {
        var d = asOf ?? clock.BusinessToday;
        var rows = (await QueryAsync<UnitRow>($"""
            SELECT {UnitColumns} FROM core.AdminUnit WHERE {InForce}
            ORDER BY CASE UnitLevel WHEN 'PROVINCE' THEN 0 ELSE 1 END, ISNULL(ParentCode, UnitCode), UnitCode;
            """, new { asOf = d })).Select(r => r.View(d)).ToList();
        return AdminUnitFile.ToCsv(rows, rows.Where(r => r.Level == AdminUnitLevels.Province).ToDictionary(r => r.Code, StringComparer.Ordinal));
    }

    // ------------------------------------------------------------------ import

    public async Task<AdminUnitImportDto> PreviewAsync(AdminUnitImportRequest r, string fileName, byte[] content, CancellationToken ct = default)
    {
        await EnsureMayImportAsync();
        var name = Path.GetFileName(fileName ?? "").Trim();
        if (name.Length is 0 or > 255) throw ValidationException.For("file", "Tên tệp không hợp lệ.");
        if (content.Length == 0) throw ValidationException.For("file", "Tệp rỗng.");
        if (content.Length > AdminUnitFile.MaxBytes) throw ValidationException.For("file", "Tệp vượt quá 10 MB.");
        var source = (r.SourceDocument ?? "").Trim();
        if (source.Length is 0 or > 200) throw ValidationException.For("sourceDocument", "Ghi số hiệu văn bản ban hành danh mục (bắt buộc, tối đa 200 ký tự).");
        var eff = r.EffectiveFrom ?? throw ValidationException.For("effectiveFrom", "Bắt buộc ngày hiệu lực của danh mục.");
        var expectedProvinces = r.ExpectedProvinceCount ?? 34;
        if (expectedProvinces is < 1 or > 200) throw ValidationException.For("expectedProvinceCount", "Số đơn vị cấp tỉnh theo quyết định không hợp lệ.");
        if (r.ExpectedCommuneCount is < 1 or > 20_000) throw ValidationException.For("expectedCommuneCount", "Số đơn vị cấp xã theo quyết định không hợp lệ.");
        var note = string.IsNullOrWhiteSpace(r.Note) ? null : r.Note.Trim();
        if (note is { Length: > 2000 }) throw ValidationException.For("note", "Tối đa 2000 ký tự.");

        var latest = (await FirstAsync<LatestRow>("""
            SELECT (SELECT MAX(Id) FROM core.AdminUnitRelease) AS ReleaseId, (SELECT MAX(EffectiveFrom) FROM core.AdminUnit) AS MaxFrom;
            """))!;
        if (latest.MaxFrom is { } maxFrom && eff <= maxFrom)
            throw ValidationException.For("effectiveFrom", $"Ngày hiệu lực phải sau {maxFrom:dd/MM/yyyy} (phiên bản mới nhất đang có).");

        var (rows, readErrors) = AdminUnitFile.Read(name, content);
        var current = (await QueryAsync<AdminUnitCurrent>("""
            SELECT UnitLevel AS Level, UnitCode AS Code, UnitName AS Name, FullName, UnitType, ParentCode FROM core.AdminUnit WHERE EffectiveTo IS NULL;
            """)).ToList();
        var plan = readErrors.Count > 0 ? new AdminUnitImportPlan(readErrors, [], 0, 0, 0)
            : AdminUnitFile.Plan(rows, expectedProvinces, r.ExpectedCommuneCount, current);
        var sha = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();
        var errors = plan.Errors.Take(MaxStoredErrors).ToList();
        var countCheck = CountCheckOf(plan, expectedProvinces, r.ExpectedCommuneCount, current);
        var countCheckJson = JsonSerializer.Serialize(countCheck, WebJson);
        return await Db.InTransactionAsync(async () =>
        {
            var id = await ScalarAsync<long>("""
                INSERT core.AdminUnitImport (TenantId, FileName, FileSha256, SourceDocument, EffectiveFrom, Note, ExpectedProvinceCount, ExpectedCommuneCount,
                    BaseReleaseId, Status, TotalRows, ProvinceCount, CommuneCount, ErrorCount, AddedCount, ChangedCount, ClosedCount, UnchangedCount, ErrorsJson,
                    CountCheckJson, CreatedBy)
                OUTPUT inserted.Id
                VALUES (@TenantId, @name, @sha, @source, @eff, @note, @expectedProvinces, @ExpectedCommuneCount, @baseRelease, 'PREVIEWED', @TotalRows,
                    @ProvinceCount, @CommuneCount, @errorCount, @added, @changed, @closed, @unchanged, @errorsJson, @countCheckJson, @UserId);
                """, new
            {
                me.TenantId, name, sha, source, eff, note, expectedProvinces, r.ExpectedCommuneCount, baseRelease = latest.ReleaseId, plan.TotalRows,
                plan.ProvinceCount, plan.CommuneCount, errorCount = plan.Errors.Count, added = plan.Count("ADDED"), changed = plan.Count("CHANGED"),
                closed = plan.Count("CLOSED"), unchanged = plan.Count("UNCHANGED"),
                errorsJson = errors.Count == 0 ? null : JsonSerializer.Serialize(errors, WebJson), countCheckJson, me.UserId,
            });
            if (plan.Errors.Count == 0 && plan.Changes.Count > 0)
            {
                var payload = JsonSerializer.Serialize(plan.Changes.Select(c => new
                {
                    l = c.Unit.Line, v = c.Unit.Level, c = c.Unit.Code, n = c.Unit.Name, f = c.Unit.FullName, t = c.Unit.UnitType, p = c.Unit.ParentCode,
                    k = c.Kind, pf = c.Kind == "CHANGED" ? c.Previous?.FullName : null, pt = c.Kind == "CHANGED" ? c.Previous?.UnitType : null,
                    pp = c.Kind == "CHANGED" ? c.Previous?.ParentCode : null,
                }));
                await ExecAsync($"""
                    INSERT core.AdminUnitImportRow (TenantId, ImportId, LineNumber, UnitLevel, UnitCode, UnitName, FullName, UnitType, ParentCode, ChangeKind,
                        PreviousFullName, PreviousUnitType, PreviousParentCode, CreatedBy)
                    SELECT @TenantId, @id, j.l, j.v, j.c, j.n, j.f, j.t, j.p, j.k, j.pf, j.pt, j.pp, @UserId
                    FROM {SqlCompatXml.OpenJson("@payload", """
                        l int, v nvarchar(20), c nvarchar(10), n nvarchar(150), f nvarchar(200), t nvarchar(30), p nvarchar(10),
                        k nvarchar(20), pf nvarchar(200), pt nvarchar(30), pp nvarchar(10)
                        """)} j;
                    """, new { me.TenantId, id, payload = SqlCompatXml.Json(payload), me.UserId });
            }
            await audit.WriteAsync("PREVIEW", ImportEntity, id, after: new
            {
                name, sha, source, eff, expectedProvinces, r.ExpectedCommuneCount, plan.TotalRows, plan.ProvinceCount, plan.CommuneCount,
                errors = plan.Errors.Count, added = plan.Count("ADDED"), changed = plan.Count("CHANGED"), closed = plan.Count("CLOSED"),
            }, ct: ct);
            return await GetImportCoreAsync(id);
        }, ct: ct);
    }

    public async Task<IReadOnlyList<AdminUnitImportDto>> ImportsAsync()
    {
        await EnsureMayImportAsync();
        return (await QueryAsync<AdminUnitImportDto>($"SELECT TOP (100) {ImportColumns} FROM core.AdminUnitImport WHERE IsDeleted = 0 ORDER BY Id DESC;")).ToList();
    }

    public async Task<AdminUnitImportDto> GetImportAsync(long id)
    {
        await EnsureMayImportAsync();
        return await GetImportCoreAsync(id);
    }

    /// <summary>Rows of a preview by change kind (UNCHANGED included on request), 200 per page.</summary>
    public async Task<PagedResult<AdminUnitImportRowDto>> ImportRowsAsync(long id, string? changeKind, int page)
    {
        await EnsureMayImportAsync();
        await GetImportCoreAsync(id);
        var kind = string.IsNullOrWhiteSpace(changeKind) ? null : changeKind.Trim().ToUpperInvariant();
        page = Math.Max(1, page);
        const int size = 200;
        const string where = "WHERE ImportId = @id AND (@kind IS NULL AND ChangeKind <> 'UNCHANGED' OR ChangeKind = @kind)";
        var total = await ScalarAsync<int>($"SELECT COUNT(*) FROM core.AdminUnitImportRow {where};", new { id, kind });
        var items = (await QueryAsync<AdminUnitImportRowDto>($"""
            SELECT LineNumber, UnitLevel, UnitCode, UnitName, FullName, UnitType, ParentCode, ChangeKind, PreviousFullName, PreviousUnitType, PreviousParentCode
            FROM core.AdminUnitImportRow {where}
            ORDER BY CASE ChangeKind WHEN 'ADDED' THEN 0 WHEN 'CHANGED' THEN 1 WHEN 'CLOSED' THEN 2 ELSE 3 END,
                     CASE UnitLevel WHEN 'PROVINCE' THEN 0 ELSE 1 END, UnitCode
            OFFSET @skip ROWS FETCH NEXT @size ROWS ONLY;
            """, new { id, kind, skip = (page - 1) * size, size })).ToList();
        return new PagedResult<AdminUnitImportRowDto>(items, page, size, total);
    }

    /// <summary>Applies a clean preview: a new release, closed versions and new versions from the effective date. Nothing is deleted.</summary>
    public async Task<AdminUnitImportDto> CommitAsync(long id, CancellationToken ct = default)
    {
        await EnsureMayImportAsync();
        var before = await GetImportCoreAsync(id);
        if (before.Status != "PREVIEWED") throw new BusinessRuleException("INVALID_TRANSITION", "Lần nhập đã được ghi nhận hoặc đã bỏ.");
        if (before.ErrorCount > 0) throw new BusinessRuleException("ADMIN_UNIT_IMPORT_HAS_ERRORS", "Tệp còn lỗi – sửa tệp và nhập lại.");
        return await Db.InTransactionAsync(async () =>
        {
            long release;
            try
            {
                release = await ScalarAsync<long>("EXEC core.usp_AdminUnit_ApplyImport @ImportId = @id, @UserId = @UserId, @ReleaseCode = @code;",
                    new { id, me.UserId, code = $"IMP-{before.EffectiveFrom:yyyyMMdd}-{id}" });
            }
            catch (SqlException e) when (e.Number is >= 51570 and <= 51575)
            {
                throw e.Number switch
                {
                    51573 => new ConflictException("Danh mục đã được cập nhật bởi một lần nhập khác sau khi xem trước – nhập lại tệp.", "ADMIN_UNIT_IMPORT_STALE"),
                    51574 => new BusinessRuleException("ADMIN_UNIT_EFFECTIVE_DATE_NOT_AFTER", "Ngày hiệu lực phải sau mọi phiên bản đang có."),
                    51575 => new BusinessRuleException("ADMIN_UNIT_IMPORT_NO_CHANGE", "Tệp giống hệt danh mục đang hiệu lực – không có gì để ghi nhận."),
                    51572 => new BusinessRuleException("ADMIN_UNIT_IMPORT_HAS_ERRORS", "Tệp còn lỗi – sửa tệp và nhập lại."),
                    51570 => new NotFoundException("Lần nhập danh mục", id),
                    _ => new BusinessRuleException("INVALID_TRANSITION", "Lần nhập đã được ghi nhận hoặc đã bỏ."),
                };
            }
            // ADR-094 (BQ-204): re-count what is in force from the effective date – must equal the checked file (else nothing is applied)
            var inForce = await FirstAsync<(int Provinces, int Communes)>($"""
                SELECT SUM(CASE WHEN UnitLevel = 'PROVINCE' THEN 1 ELSE 0 END) AS Provinces, SUM(CASE WHEN UnitLevel = 'COMMUNE' THEN 1 ELSE 0 END) AS Communes
                FROM core.AdminUnit WHERE {InForce};
                """, new { asOf = before.EffectiveFrom });
            if (before.CountCheck is { } cc && (inForce.Provinces != cc.ProvinceCount || inForce.Communes != cc.CommuneCount))
                throw new BusinessRuleException("ADMIN_UNIT_COUNT_CHECK_FAILED",
                    $"Sau khi ghi nhận, danh mục hiệu lực từ {before.EffectiveFrom:dd/MM/yyyy} có {inForce.Provinces} tỉnh / {inForce.Communes} xã, khác tệp " +
                    $"({cc.ProvinceCount} / {cc.CommuneCount}) – không ghi nhận.");
            await audit.WriteAsync("COMMIT", ImportEntity, id, before: new { before.Status },
                after: new { Status = "COMMITTED", releaseId = release, before.EffectiveFrom, before.SourceDocument, before.AddedCount, before.ChangedCount,
                    before.ClosedCount }, ct: ct);
            return await GetImportCoreAsync(id);
        }, ct: ct);
    }

    public async Task<AdminUnitImportDto> DiscardAsync(long id, CancellationToken ct = default)
    {
        await EnsureMayImportAsync();
        var before = await GetImportCoreAsync(id);
        return await Db.InTransactionAsync(async () =>
        {
            var n = await ExecAsync("""
                UPDATE core.AdminUnitImport SET Status = 'DISCARDED', DiscardedBy = @UserId, DiscardedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(),
                    UpdatedBy = @UserId
                WHERE Id = @id AND Status = 'PREVIEWED' AND IsDeleted = 0;
                """, new { id, me.UserId });
            if (n == 0) throw new BusinessRuleException("INVALID_TRANSITION", "Lần nhập đã được ghi nhận hoặc đã bỏ.");
            await audit.WriteAsync("DISCARD", ImportEntity, id, before: new { before.Status }, after: new { Status = "DISCARDED" }, ct: ct);
            return await GetImportCoreAsync(id);
        }, ct: ct);
    }

    private const string ImportColumns = """
        Id, FileName, FileSha256, SourceDocument, EffectiveFrom, Note, ExpectedProvinceCount, ExpectedCommuneCount, BaseReleaseId, Status, TotalRows,
        ProvinceCount, CommuneCount, ErrorCount, AddedCount, ChangedCount, ClosedCount, UnchangedCount, ReleaseId, CreatedBy, CreatedAt, CommittedBy,
        CommittedAt, DiscardedBy, DiscardedAt
        """;

    private async Task<AdminUnitImportDto> GetImportCoreAsync(long id)
    {
        var dto = await FirstAsync<AdminUnitImportDto>($"SELECT {ImportColumns} FROM core.AdminUnitImport WHERE Id = @id AND IsDeleted = 0;", new { id })
            ?? throw new NotFoundException("Lần nhập danh mục", id);
        var json = await ScalarAsync<string?>("SELECT ErrorsJson FROM core.AdminUnitImport WHERE Id = @id;", new { id });
        var check = await ScalarAsync<string?>("SELECT CountCheckJson FROM core.AdminUnitImport WHERE Id = @id;", new { id });
        return dto with
        {
            Errors = json is null ? [] : JsonSerializer.Deserialize<List<AdminUnitImportError>>(json, WebJson) ?? [],
            CountCheck = check is null ? null : JsonSerializer.Deserialize<AdminUnitCountCheck>(check, WebJson),
        };
    }

    /// <summary>ADR-094 (BQ-204): counts of the file (units ADDED / CHANGED / UNCHANGED, i.e. all but CLOSED) against the decision and the list in force.</summary>
    internal static AdminUnitCountCheck CountCheckOf(AdminUnitImportPlan plan, int expectedProvinces, int? expectedCommunes,
        IReadOnlyCollection<AdminUnitCurrent> current)
    {
        var file = plan.Changes.Where(c => c.Kind != "CLOSED").Select(c => c.Unit).ToList();
        var types = new[] { ("PROVINCE", "TINH"), ("PROVINCE", "THANH_PHO_TRUNG_UONG"), ("COMMUNE", "XA"), ("COMMUNE", "PHUONG"), ("COMMUNE", "DAC_KHU") }
            .Concat(file.Select(u => (u.Level, u.UnitType))).Concat(current.Select(c => (c.Level, c.UnitType))).Distinct()
            .Select(t => new AdminUnitTypeCount(t.Item1, t.Item2, file.Count(u => u.Level == t.Item1 && u.UnitType == t.Item2),
                current.Count(c => c.Level == t.Item1 && c.UnitType == t.Item2)))
            .ToList();
        return new AdminUnitCountCheck(expectedProvinces, plan.ProvinceCount, plan.ProvinceCount == expectedProvinces, expectedCommunes, plan.CommuneCount,
            expectedCommunes is { } ec ? plan.CommuneCount == ec : null,
            current.Count(c => c.Level == AdminUnitLevels.Province), current.Count(c => c.Level == AdminUnitLevels.Commune), types);
    }

    /// <summary>
    /// ADR-094 (BQ-203): core.adminunit.import, and – in a multi-tenant SaaS install – only the operator tenant (configuration
    /// Deployment:OperatorTenantCode): the list is shared by every customer. A single-customer install: the customer's administrators.
    /// </summary>
    private async Task EnsureMayImportAsync()
    {
        permissions.Ensure(PlatformPermissions.AdminUnitImport);
        if (!deployment.IsMultiTenantSaas) return;
        var code = await ScalarAsync<string?>("SELECT TenantCode FROM core.Tenant WHERE Id = @TenantId;", new { me.TenantId });
        if (string.IsNullOrWhiteSpace(deployment.OperatorTenantCode)
            || !string.Equals(code, deployment.OperatorTenantCode.Trim(), StringComparison.OrdinalIgnoreCase))
            throw new BusinessRuleException("ADMIN_UNIT_IMPORT_OPERATOR_ONLY",
                "Danh mục đơn vị hành chính dùng chung cho mọi doanh nghiệp trên hệ thống – chỉ đơn vị vận hành được nhập / cập nhật.");
    }
}
