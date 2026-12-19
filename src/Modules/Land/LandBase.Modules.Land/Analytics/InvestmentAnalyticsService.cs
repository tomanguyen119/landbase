using System.Text.Json;
using LandBase.Modules.Budget.Contracts;
using LandBase.Modules.Land.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;

namespace LandBase.Modules.Land.Analytics;

public sealed record CashFlowLineInput(string? Scenario, short? PeriodNo, string? Direction, string? CategoryCode, string? Description, decimal? Amount);
public sealed record CashFlowRequest(string? PeriodUnit, DateOnly? StartDate, decimal? DiscountRatePct, decimal? FinanceRatePct, decimal? ReinvestRatePct,
    int? UnitsTotal, IReadOnlyList<CashFlowLineInput>? Lines, string? RowVersion);
public sealed record CashFlowLineDto(string Scenario, short PeriodNo, string Direction, string CategoryCode, string? Description, decimal Amount);
public sealed record CostCodeOptionDto(string Code, string Description, bool InApprovedBudget);
/// <param name="UnbudgetedCodes">Outflow codes not found among the budget cost codes (warning only, like ADR-040).</param>
public sealed record CashFlowDto(long CaseId, string Status, string? PeriodUnit, DateOnly? StartDate, decimal? DiscountRatePct, decimal? FinanceRatePct,
    decimal? ReinvestRatePct, int? UnitsTotal, int Revision, string RowVersion, IReadOnlyList<CashFlowLineDto> Lines, IReadOnlyList<CostCodeOptionDto> CostCodes,
    IReadOnlyList<string> UnbudgetedCodes);
public sealed record CashFlowImportDto(IReadOnlyList<CashFlowLineInput> Lines, IReadOnlyList<CashFlowFileError> Errors);
public sealed record ComputeRequest(IReadOnlyList<decimal>? PriceSteps, IReadOnlyList<decimal>? SpeedSteps);
public sealed record SnapshotDto(long Id, long CaseId, int Revision, bool IsCurrent, DateTime ComputedAt, long ComputedBy, bool IsFrozen, DateTime? FrozenAt,
    AnalyticsResult Result);
public sealed record SnapshotSummaryDto(long Id, int Revision, DateTime ComputedAt, long ComputedBy, bool IsFrozen, decimal? BaseNpv, decimal? BaseIrrAnnualPct,
    string? BaseIrrStatus);
public sealed record CaseAnalyticsDto(long CaseId, string CaseNo, string Title, string Status, int Revision, SnapshotDto? Latest, SnapshotDto? Approved,
    IReadOnlyList<SnapshotSummaryDto> History);
public sealed record CaseComparisonDto(long CaseId, string CaseNo, string Title, string Status, bool Frozen, bool Stale, ScenarioMetrics? Base,
    string? PeriodUnit, decimal? DiscountRatePct);

/// <summary>
/// Investment analytics of a case (ADR-102): the cash-flow schedule (periods × inflows by scenario / outflows by the budget's cost codes), computed
/// in code (<see cref="InvestmentAnalytics"/>) and stored as a snapshot tied to the schedule revision. A case with a schedule is submitted only with
/// a snapshot of its current revision; approval (workflow INVESTMENT_CASE) freezes that snapshot. No rate has a default: the user types them.
/// The typed IRR / payback of ADR-035 stay as history (deprecated).
/// </summary>
public sealed class InvestmentAnalyticsService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IBudgetCostCodes costCodes, IAuditLog audit,
    IClock clock) : RepositoryBase(db)
{
    public const int MaxLines = 5000;
    public const int MaxSteps = 6;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record Head(long Id, long LegalEntityId, string CaseNo, string Title, long? ProjectId, string Status, string? PeriodUnit, DateTime? StartDate,
        decimal? DiscountRatePct, decimal? FinanceRatePct, decimal? ReinvestRatePct, int? UnitsTotal, int CashFlowRevision, long? ApprovedSnapshotId,
        string RowVersion);

    private async Task<Head> HeadAsync(long id, bool lockRow = false) =>
        await FirstAsync<Head>($"""
            SELECT Id, LegalEntityId, CaseNo, Title, ProjectId, Status, PeriodUnit, CAST(StartDate AS datetime2) AS StartDate, DiscountRatePct, FinanceRatePct,
                   ReinvestRatePct, UnitsTotal, CashFlowRevision, ApprovedSnapshotId, CONVERT(varchar(20), CAST(RowVersion AS bigint)) AS RowVersion
            FROM ivm.InvestmentCase {(lockRow ? "WITH (UPDLOCK, ROWLOCK)" : "")} WHERE Id = @id AND IsDeleted = 0;
            """, new { id }) ?? throw new NotFoundException("Phương án đầu tư", id);

    // ---------------------------------------------------------------------------------------------------------------- cash flow

    public async Task<CashFlowDto> GetCashFlowAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(LandPermissions.CaseView);
        var h = await HeadAsync(id);
        var lines = (await QueryAsync<CashFlowLineDto>("""
            SELECT Scenario, PeriodNo, Direction, CategoryCode, Description, Amount FROM ivm.CashFlowLine WHERE CaseId = @id
            ORDER BY Scenario, Direction, CategoryCode, PeriodNo;
            """, new { id })).ToList();
        var codes = (await costCodes.CostCodesAsync(h.ProjectId, ct)).Select(c => new CostCodeOptionDto(c.CostCode, c.Description, c.InApprovedBudget)).ToList();
        var known = codes.Select(c => c.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unbudgeted = lines.Where(l => l.Direction == "OUTFLOW" && !known.Contains(l.CategoryCode)).Select(l => l.CategoryCode).Distinct().Order().ToList();
        return new CashFlowDto(h.Id, h.Status, h.PeriodUnit, h.StartDate is { } d ? DateOnly.FromDateTime(d) : null, h.DiscountRatePct, h.FinanceRatePct,
            h.ReinvestRatePct, h.UnitsTotal, h.CashFlowRevision, h.RowVersion, lines, codes, unbudgeted);
    }

    /// <summary>Saves the settings and replaces the whole schedule of a DRAFT case; the revision goes up (earlier snapshots become stale).</summary>
    public async Task<CashFlowDto> SaveCashFlowAsync(long id, CashFlowRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(LandPermissions.CaseManage);
        var rv = ParcelService.RowVersion(r.RowVersion);
        var unit = Input.OptionalOneOf(r.PeriodUnit, "periodUnit", InvestmentAnalytics.Units);
        Rate(r.DiscountRatePct, "discountRatePct");
        Rate(r.FinanceRatePct, "financeRatePct");
        Rate(r.ReinvestRatePct, "reinvestRatePct");
        if (r.UnitsTotal is <= 0) throw ValidationException.For("unitsTotal", "Số sản phẩm phải > 0.");
        if ((r.FinanceRatePct is null) != (r.ReinvestRatePct is null))
            throw ValidationException.For("reinvestRatePct", "MIRR cần cả lãi suất vay và lãi suất tái đầu tư (hoặc bỏ trống cả hai).");
        var lines = ValidateLines(r.Lines ?? []);
        if (lines.Count > 0 && unit is null) throw ValidationException.For("periodUnit", "Chọn đơn vị kỳ (tháng / quý / năm).");
        var h = await HeadAsync(id);
        if (h.Status != "DRAFT") throw new BusinessRuleException("IVM_CASE_LOCKED", "Chỉ sửa dòng tiền của phương án nháp.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE ivm.InvestmentCase SET PeriodUnit = @unit, StartDate = @StartDate, DiscountRatePct = @DiscountRatePct, FinanceRatePct = @FinanceRatePct,
                        ReinvestRatePct = @ReinvestRatePct, UnitsTotal = @UnitsTotal, CashFlowRevision = CashFlowRevision + 1,
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { unit, r.StartDate, r.DiscountRatePct, r.FinanceRatePct, r.ReinvestRatePct, r.UnitsTotal, me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await ExecAsync("DELETE FROM ivm.CashFlowLine WHERE CaseId = @id;", new { id });
            foreach (var l in lines)
                await ExecAsync("""
                    INSERT INTO ivm.CashFlowLine (TenantId, CaseId, Scenario, PeriodNo, Direction, CategoryCode, Description, Amount, CreatedBy)
                    VALUES (@TenantId, @id, @Scenario, @PeriodNo, @Direction, @CategoryCode, @Description, @Amount, @UserId);
                    """, new { me.TenantId, id, l.Scenario, l.PeriodNo, l.Direction, l.CategoryCode, l.Description, l.Amount, me.UserId });
            await audit.WriteAsync("CASHFLOW_SAVE", InvestmentService.Entity, id,
                before: new { h.PeriodUnit, h.DiscountRatePct, revision = h.CashFlowRevision },
                after: new { unit, r.DiscountRatePct, r.FinanceRatePct, r.ReinvestRatePct, r.UnitsTotal, lines = lines.Count, revision = h.CashFlowRevision + 1,
                    inflow = lines.Where(l => l.Direction == "INFLOW").Sum(l => l.Amount), outflow = lines.Where(l => l.Direction == "OUTFLOW").Sum(l => l.Amount) },
                legalEntityId: h.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetCashFlowAsync(id, ct);
    }

    /// <summary>Reads an uploaded schedule; nothing is stored (the grid shows the rows, the user saves).</summary>
    public async Task<CashFlowImportDto> ParseImportAsync(long id, string fileName, byte[] content, CancellationToken ct = default)
    {
        permissions.Ensure(LandPermissions.CaseManage);
        await HeadAsync(id);
        if (content.Length > CashFlowFile.MaxBytes) throw ValidationException.For("file", "Tệp vượt quá 5 MB.");
        var (lines, errors) = CashFlowFile.Read(fileName, content);
        return new CashFlowImportDto(lines, errors);
    }

    private static void Rate(decimal? v, string field)
    {
        if (v is < 0 or > 100) throw ValidationException.For(field, "Lãi suất năm 0 – 100%.");
    }

    private static List<CashFlowLineDto> ValidateLines(IReadOnlyList<CashFlowLineInput> lines)
    {
        if (lines.Count > MaxLines) throw ValidationException.For("lines", $"Tối đa {MaxLines} dòng.");
        var result = new List<CashFlowLineDto>();
        var keys = new HashSet<(string, short, string, string)>();
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            var f = $"lines[{i}]";
            var scenario = Input.OneOf(l.Scenario ?? "BASE", $"{f}.scenario", InvestmentAnalytics.Scenarios);
            var direction = Input.OneOf(l.Direction, $"{f}.direction", ["INFLOW", "OUTFLOW"]);
            var period = Input.Required(l.PeriodNo, $"{f}.periodNo");
            if (period is < 0 or > InvestmentAnalytics.MaxPeriod) throw ValidationException.For($"{f}.periodNo", $"Kỳ 0 – {InvestmentAnalytics.MaxPeriod}.");
            var code = Input.Code(l.CategoryCode, $"{f}.categoryCode");
            var amount = Math.Round(Input.Required(l.Amount, $"{f}.amount"), 0);
            if (amount < 0) throw ValidationException.For($"{f}.amount", "Số tiền không âm (chiều thu / chi cho biết dấu).");
            if (amount > 1_000_000_000_000_000m) throw ValidationException.For($"{f}.amount", "Số tiền quá lớn.");
            if (!keys.Add((scenario, period, direction, code)))
                throw ValidationException.For($"{f}.categoryCode", "Trùng kịch bản / kỳ / loại / mã hạng mục – gộp thành một dòng.");
            if (amount == 0) continue;   // an empty grid cell is not stored
            result.Add(new CashFlowLineDto(scenario, period, direction, code, Input.Optional(l.Description, $"{f}.description", 255), amount));
        }
        return result;
    }

    // ---------------------------------------------------------------------------------------------------------------- compute

    /// <summary>Computes every scenario of the current schedule and stores a snapshot for its revision (draft cases only).</summary>
    public async Task<SnapshotDto> ComputeAsync(long id, ComputeRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(LandPermissions.CaseManage);
        var price = Steps(r.PriceSteps, "priceSteps", -90m, 200m);
        var speed = Steps(r.SpeedSteps, "speedSteps", -80m, 300m);
        var h = await HeadAsync(id);
        if (h.Status != "DRAFT") throw new BusinessRuleException("IVM_CASE_LOCKED", "Chỉ tính lại phương án nháp; kết quả đã trình / duyệt được giữ nguyên.");
        if (h.PeriodUnit is null || h.DiscountRatePct is null)
            throw new BusinessRuleException("IVM_ANALYTICS_INPUT_MISSING", "Nhập đơn vị kỳ và suất chiết khấu trước khi tính (hệ thống không có giá trị mặc định).");
        var items = (await QueryAsync<CashFlowLineDto>("SELECT Scenario, PeriodNo, Direction, CategoryCode, Description, Amount FROM ivm.CashFlowLine WHERE CaseId = @id;",
            new { id })).Select(l => new CashFlowItem(l.Scenario, l.PeriodNo, l.Direction, l.CategoryCode, l.Amount)).ToList();
        if (!items.Any(i => i.Scenario == "BASE"))
            throw new BusinessRuleException("IVM_ANALYTICS_INPUT_MISSING", "Chưa có dòng tiền kịch bản cơ sở.");
        var input = new AnalyticsInput(h.PeriodUnit, h.DiscountRatePct.Value, h.FinanceRatePct, h.ReinvestRatePct, h.UnitsTotal, items, price, speed);
        var result = InvestmentAnalytics.Compute(input);
        var inputJson = JsonSerializer.Serialize(new { h.PeriodUnit, h.DiscountRatePct, h.FinanceRatePct, h.ReinvestRatePct, h.UnitsTotal, priceSteps = price,
            speedSteps = speed, lines = items.Count, revision = h.CashFlowRevision }, Json);
        var now = clock.UtcNow;
        var snapshotId = await Db.InTransactionAsync(async () =>
        {
            var sid = await ScalarAsync<long>("""
                INSERT INTO ivm.AnalyticsSnapshot (TenantId, CaseId, Revision, ComputedAt, ComputedBy, InputJson, ResultJson, CreatedBy)
                VALUES (@TenantId, @id, @CashFlowRevision, @now, @UserId, @inputJson, @resultJson, @UserId);
                SELECT CAST(SCOPE_IDENTITY() AS bigint);
                """, new { me.TenantId, id, h.CashFlowRevision, now, me.UserId, inputJson, resultJson = JsonSerializer.Serialize(result, Json) });
            var b = result.Scenarios.FirstOrDefault(s => s.Scenario == "BASE");
            await audit.WriteAsync("ANALYTICS_COMPUTE", InvestmentService.Entity, id, after: new { snapshotId = sid, revision = h.CashFlowRevision,
                h.DiscountRatePct, npv = b?.Npv, irrStatus = b?.IrrStatus, irrAnnualPct = b?.IrrAnnualPct }, legalEntityId: h.LegalEntityId, ct: ct);
            return sid;
        }, ct: ct);
        return (await SnapshotAsync(snapshotId, h.CashFlowRevision))!;
    }

    private static IReadOnlyList<decimal> Steps(IReadOnlyList<decimal>? steps, string field, decimal min, decimal max)
    {
        var list = (steps ?? []).Select(s => Math.Round(s, 2)).Distinct().ToList();
        if (list.Count > MaxSteps) throw ValidationException.For(field, $"Tối đa {MaxSteps} mức.");
        if (list.Any(s => s < min || s > max)) throw ValidationException.For(field, $"Mỗi mức trong khoảng {min}% – {max}%.");
        return list;
    }

    // ---------------------------------------------------------------------------------------------------------------- read

    public async Task<CaseAnalyticsDto> GetAnalyticsAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(LandPermissions.CaseView);
        var h = await HeadAsync(id);
        var history = (await QueryAsync<(long Id, int Revision, DateTime ComputedAt, long ComputedBy, bool IsFrozen, string ResultJson)>("""
            SELECT TOP (50) Id, Revision, ComputedAt, ComputedBy, IsFrozen, ResultJson FROM ivm.AnalyticsSnapshot WHERE CaseId = @id ORDER BY Id DESC;
            """, new { id })).ToList();
        var summaries = history.Select(x =>
        {
            var b = Read(x.ResultJson).Scenarios.FirstOrDefault(s => s.Scenario == "BASE");
            return new SnapshotSummaryDto(x.Id, x.Revision, x.ComputedAt, x.ComputedBy, x.IsFrozen, b?.Npv, b?.IrrAnnualPct, b?.IrrStatus);
        }).ToList();
        var latest = history.Count == 0 ? null : await SnapshotAsync(history[0].Id, h.CashFlowRevision);
        var approved = h.ApprovedSnapshotId is { } a ? await SnapshotAsync(a, h.CashFlowRevision) : null;
        return new CaseAnalyticsDto(h.Id, h.CaseNo, h.Title, h.Status, h.CashFlowRevision, latest, approved, summaries);
    }

    /// <summary>Base-scenario metrics of several cases side by side: the approved (frozen) snapshot, else the latest one.</summary>
    public async Task<IReadOnlyList<CaseComparisonDto>> CompareAsync(IReadOnlyList<long> caseIds, CancellationToken ct = default)
    {
        permissions.Ensure(LandPermissions.CaseView);
        var ids = caseIds.Distinct().ToList();
        if (ids.Count is < 1 or > 10) throw ValidationException.For("caseIds", "So sánh 1 – 10 phương án.");
        var list = new List<CaseComparisonDto>();
        foreach (var id in ids)
        {
            var a = await GetAnalyticsAsync(id, ct);
            var s = a.Approved ?? a.Latest;
            list.Add(new CaseComparisonDto(a.CaseId, a.CaseNo, a.Title, a.Status, s?.IsFrozen ?? false, s is not null && !s.IsCurrent,
                s?.Result.Scenarios.FirstOrDefault(x => x.Scenario == "BASE"), s?.Result.PeriodUnit, s?.Result.DiscountRatePct));
        }
        return list;
    }

    private async Task<SnapshotDto?> SnapshotAsync(long snapshotId, int currentRevision)
    {
        var s = await FirstAsync<(long Id, long CaseId, int Revision, DateTime ComputedAt, long ComputedBy, bool IsFrozen, DateTime? FrozenAt, string ResultJson)>("""
            SELECT Id, CaseId, Revision, ComputedAt, ComputedBy, IsFrozen, FrozenAt, ResultJson FROM ivm.AnalyticsSnapshot WHERE Id = @snapshotId;
            """, new { snapshotId });
        return s == default ? null
            : new SnapshotDto(s.Id, s.CaseId, s.Revision, s.Revision == currentRevision, s.ComputedAt, s.ComputedBy, s.IsFrozen, s.FrozenAt, Read(s.ResultJson));
    }

    private static AnalyticsResult Read(string json) => JsonSerializer.Deserialize<AnalyticsResult>(json, Json)!;

    // ---------------------------------------------------------------------------------------------------------------- workflow hooks

    /// <summary>Submission guard: a case with a schedule needs a snapshot of its current revision.</summary>
    internal async Task EnsureCurrentSnapshotAsync(long id)
    {
        var h = await HeadAsync(id);
        var hasLines = await ScalarAsync<int>("SELECT COUNT(*) FROM ivm.CashFlowLine WHERE CaseId = @id;", new { id }) > 0;
        if (!hasLines) return;
        if (await ScalarAsync<int>("SELECT COUNT(*) FROM ivm.AnalyticsSnapshot WHERE CaseId = @id AND Revision = @CashFlowRevision;",
                new { id, h.CashFlowRevision }) == 0)
            throw new BusinessRuleException("IVM_ANALYTICS_STALE", "Dòng tiền đã đổi từ lần tính gần nhất – bấm Tính lại trước khi trình.");
    }
}
