using System.Globalization;
using LandBase.Modules.Accounting.Contracts;
using LandBase.Modules.Asset.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Asset;

public sealed record DepreciationSetupInput(string? RowVersion, short? UsefulLifeMonths, DateOnly? DepreciationStartDate, decimal? ResidualValue);
public sealed record RunInput(long? LegalEntityId, string? PeriodCode);
public sealed record RunActionInput(string? RowVersion, string? Reason = null);
public sealed record DepreciationLineDto(long Id, long AssetId, string AssetCode, string AssetName, string Category, long? ProjectId, short MonthIndex,
    decimal Amount, decimal AccumulatedBefore, decimal AccumulatedAfter);
public sealed record DepreciationRunDto(long Id, long LegalEntityId, string RunNo, string PeriodCode, DateOnly PeriodEndDate, decimal TotalAmount, int AssetCount,
    string Status, long? CreatedBy, DateTime CreatedAt, long? ConfirmedBy, DateTime? ConfirmedAt, string? CancelReason, string RowVersion,
    IReadOnlyList<DepreciationLineDto> Lines);
public sealed record AssetDepreciationDto(long AssetId, short? UsefulLifeMonths, DateOnly? DepreciationStartDate, decimal ResidualValue, decimal Depreciable,
    decimal MonthlyAmount, decimal Accumulated, decimal NetBookValue, bool SetupLocked);

/// <summary>
/// Depreciation of M16 (ADR-042, decision of 18/12/2026 "có khấu hao"). Straight line by month: (cost − residual value) / useful life in months,
/// rounded to the đồng, the last month taking the remainder; the first month is the month of the depreciation start date, counted in full
/// (proration by days is BQ-154). A monthly run is prepared as a draft (recalculated freely), then confirmed by a second person; only confirmed
/// runs count in the accumulated depreciation. Assets disposed before the period are not depreciated in it (pending disposal still are).
/// Confirmed lines feed automatic journal drafts through the accountant's posting rules (source DEPRECIATION, variant = asset category).
/// </summary>
public sealed class DepreciationService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IAuditLog audit, IClock clock) : RepositoryBase(db)
{
    public const string RunEntity = "ast.DepreciationRun";

    /// <summary>Pure calculation for one month (unit-tested).</summary>
    public static (short MonthIndex, decimal Amount) Calculate(decimal cost, decimal residual, short life, DateOnly start, DateOnly periodEnd, decimal accumulated)
    {
        var index = (periodEnd.Year - start.Year) * 12 + periodEnd.Month - start.Month + 1;
        var depreciable = cost - residual;
        var remaining = depreciable - accumulated;
        if (index < 1 || remaining <= 0) return ((short)Math.Max(index, 0), 0m);
        var monthly = Math.Round(depreciable / life, 0, MidpointRounding.AwayFromZero);
        var amount = index >= life ? remaining : Math.Min(monthly, remaining);
        return ((short)Math.Min(index, short.MaxValue), amount);
    }

    public async Task<AssetDepreciationDto> SetupAsync(long assetId, DepreciationSetupInput r, CancellationToken ct = default)
    {
        permissions.Ensure(AssetPermissions.DepreciationPrepare);
        var rv = RowVersion(r.RowVersion);
        var a = await AssetAsync(assetId);
        var life = Input.Required(r.UsefulLifeMonths, "usefulLifeMonths");
        if (life is < 1 or > 1200) throw ValidationException.For("usefulLifeMonths", "Số tháng sử dụng từ 1 đến 1200.");
        var start = Input.Required(r.DepreciationStartDate, "depreciationStartDate");
        if (start < a.AcquisitionDate) throw ValidationException.For("depreciationStartDate", "Ngày bắt đầu khấu hao không trước ngày ghi tăng.");
        var residual = Math.Round(r.ResidualValue ?? 0, 0);
        if (residual < 0 || residual > a.AcquisitionCost) throw ValidationException.For("residualValue", "Giá trị thu hồi từ 0 đến nguyên giá.");
        if (a.Status == "DISPOSED") throw new BusinessRuleException("AST_DISPOSED", "Tài sản đã thanh lý.");
        if (await AccumulatedAsync(assetId) > 0) throw new BusinessRuleException("AST_DEPRECIATION_LOCKED", "Tài sản đã được khấu hao – không đổi khai báo.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE ast.Asset SET UsefulLifeMonths = @life, DepreciationStartDate = @start, ResidualValue = @residual, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @assetId AND CAST(RowVersion AS bigint) = @rv;
                    """, new { life, start, residual, me.UserId, assetId, rv }) == 0) throw new ConcurrencyConflictException();
            await audit.WriteAsync("DEPRECIATION_SETUP", AssetService.Entity, assetId, before: new { a.UsefulLifeMonths, a.DepreciationStartDate, a.ResidualValue },
                after: new { life, start, residual }, legalEntityId: a.LegalEntityId, ct: ct);
        }, ct: ct);
        return await AssetDepreciationAsync(assetId, ct);
    }

    public async Task<AssetDepreciationDto> AssetDepreciationAsync(long assetId, CancellationToken ct = default)
    {
        permissions.Ensure(AssetPermissions.AssetView);
        var a = await AssetAsync(assetId);
        var acc = await AccumulatedAsync(assetId);
        var depreciable = a.AcquisitionCost - a.ResidualValue;
        var monthly = a.UsefulLifeMonths is { } l ? Math.Round(depreciable / l, 0, MidpointRounding.AwayFromZero) : 0m;
        return new AssetDepreciationDto(assetId, a.UsefulLifeMonths, a.DepreciationStartDate, a.ResidualValue, depreciable, monthly, acc,
            a.AcquisitionCost - acc, acc > 0);
    }

    /// <summary>Prepares the DRAFT run of a month (one per legal entity and month), or recalculates the existing draft.</summary>
    public async Task<DepreciationRunDto> PrepareAsync(RunInput r, CancellationToken ct = default)
    {
        permissions.Ensure(AssetPermissions.DepreciationPrepare);
        var le = r.LegalEntityId is { } x
            ? me.LegalEntityIds.Contains(x) ? x : throw new AccessDeniedException("LEGAL_ENTITY_FORBIDDEN", "Pháp nhân không thuộc ngữ cảnh làm việc.")
            : me.LegalEntityIds.Count == 1 ? me.LegalEntityIds[0] : throw ValidationException.For("legalEntityId", "Chọn pháp nhân.");
        var code = (r.PeriodCode ?? "").Trim();
        if (!DateOnly.TryParseExact(code + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var first))
            throw ValidationException.For("periodCode", "Kỳ dạng yyyy-MM.");
        var end = first.AddMonths(1).AddDays(-1);
        if (first > clock.BusinessToday) throw ValidationException.For("periodCode", "Không lập khấu hao cho tháng tương lai.");
        var existing = await FirstAsync<(long Id, string Status)>(
            "SELECT Id, Status FROM ast.DepreciationRun WHERE LegalEntityId = @le AND PeriodCode = @code AND Status <> 'CANCELLED' AND IsDeleted = 0;", new { le, code });
        if (existing != default && existing.Status == "CONFIRMED") throw new BusinessRuleException("AST_RUN_CONFIRMED", $"Khấu hao tháng {code} đã xác nhận.");

        var assets = await QueryAsync<(long Id, string Category, long? ProjectId, decimal AcquisitionCost, decimal ResidualValue, short UsefulLifeMonths,
            DateOnly DepreciationStartDate, decimal Accumulated)>("""
            SELECT a.Id, a.Category, a.ProjectId, a.AcquisitionCost, a.ResidualValue, a.UsefulLifeMonths, a.DepreciationStartDate, ISNULL(acc.Amount, 0) AS Accumulated
            FROM ast.Asset a
            OUTER APPLY (SELECT SUM(l.Amount) AS Amount FROM ast.DepreciationLine l JOIN ast.DepreciationRun r ON r.Id = l.RunId
                         WHERE l.AssetId = a.Id AND r.Status = 'CONFIRMED') acc
            WHERE a.LegalEntityId = @le AND a.IsDeleted = 0 AND a.UsefulLifeMonths IS NOT NULL AND a.DepreciationStartDate <= @end
              AND (a.Status <> 'DISPOSED' OR a.DisposedAt >= @firstDt);
            """, new { le, end, firstDt = first.ToDateTime(TimeOnly.MinValue) });
        var lines = assets.Select(a => (a, calc: Calculate(a.AcquisitionCost, a.ResidualValue, a.UsefulLifeMonths, a.DepreciationStartDate, end, a.Accumulated)))
            .Where(x => x.calc.Amount > 0).ToList();

        var id = await Db.InTransactionAsync(async () =>
        {
            long runId;
            if (existing == default)
            {
                var no = $"KH{first:yyMM}-{await ScalarAsync<long>("SELECT NEXT VALUE FOR ast.DepreciationNo;"):D5}";
                try
                {
                    runId = await ScalarAsync<long>("""
                        INSERT INTO ast.DepreciationRun (TenantId, LegalEntityId, RunNo, PeriodCode, PeriodEndDate, Status, CreatedBy)
                        VALUES (@TenantId, @le, @no, @code, @end, 'DRAFT', @UserId);
                        SELECT CAST(SCOPE_IDENTITY() AS bigint);
                        """, new { me.TenantId, le, no, code, end, me.UserId });
                }
                catch (SqlException e) when (e.Number is 2601 or 2627)
                {
                    throw new ConflictException("AST_RUN_EXISTS", $"Khấu hao tháng {code} đang được lập.");
                }
            }
            else
            {
                runId = existing.Id;
                await ExecAsync("DELETE FROM ast.DepreciationLine WHERE RunId = @runId;", new { runId });
            }
            foreach (var (a, calc) in lines)
                await ExecAsync("""
                    INSERT INTO ast.DepreciationLine (TenantId, RunId, AssetId, Category, ProjectId, MonthIndex, Amount, AccumulatedBefore, AccumulatedAfter, CreatedBy)
                    VALUES (@TenantId, @runId, @Id, @Category, @ProjectId, @MonthIndex, @Amount, @Accumulated, @After, @UserId);
                    """, new { me.TenantId, runId, a.Id, a.Category, a.ProjectId, calc.MonthIndex, calc.Amount, a.Accumulated, After = a.Accumulated + calc.Amount, me.UserId });
            await ExecAsync("""
                UPDATE ast.DepreciationRun SET TotalAmount = @total, AssetCount = @count, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId WHERE Id = @runId;
                """, new { total = lines.Sum(x => x.calc.Amount), count = lines.Count, me.UserId, runId });
            await audit.WriteAsync(existing == default ? "CREATE" : "RECALCULATE", RunEntity, runId,
                after: new { code, total = lines.Sum(x => x.calc.Amount), count = lines.Count }, legalEntityId: le, ct: ct);
            return runId;
        }, ct: ct);
        return await GetRunAsync(id, ct);
    }

    public async Task<DepreciationRunDto> ConfirmAsync(long id, RunActionInput r, CancellationToken ct = default)
    {
        permissions.Ensure(AssetPermissions.DepreciationConfirm);
        var rv = RowVersion(r.RowVersion);
        var run = await GetRunAsync(id, ct);
        if (run.Status != "DRAFT") throw new BusinessRuleException("AST_RUN_STATE", "Chỉ xác nhận kỳ khấu hao nháp.");
        if (run.CreatedBy == me.UserId) throw new BusinessRuleException("AST_RUN_SELF_CONFIRM", "Người lập không tự xác nhận kỳ khấu hao.");
        if (run.AssetCount == 0) throw new BusinessRuleException("AST_RUN_EMPTY", "Kỳ khấu hao không có tài sản nào.");
        // Accumulated values must still match: another month confirmed after this draft was calculated ⇒ recalculate first.
        var stale = await ScalarAsync<int>("""
            SELECT COUNT(*) FROM ast.DepreciationLine l
            OUTER APPLY (SELECT SUM(x.Amount) AS Amount FROM ast.DepreciationLine x JOIN ast.DepreciationRun rr ON rr.Id = x.RunId
                         WHERE x.AssetId = l.AssetId AND rr.Status = 'CONFIRMED') acc
            WHERE l.RunId = @id AND ISNULL(acc.Amount, 0) <> l.AccumulatedBefore;
            """, new { id });
        if (stale > 0) throw new BusinessRuleException("AST_RUN_STALE", "Lũy kế đã thay đổi từ khi tính – hãy tính lại kỳ khấu hao.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE ast.DepreciationRun SET Status = 'CONFIRMED', ConfirmedBy = @UserId, ConfirmedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { me.UserId, id, rv }) == 0) throw new ConcurrencyConflictException();
            await audit.WriteAsync("CONFIRM", RunEntity, id, after: new { run.PeriodCode, run.TotalAmount }, legalEntityId: run.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetRunAsync(id, ct);
    }

    public async Task<DepreciationRunDto> CancelAsync(long id, RunActionInput r, CancellationToken ct = default)
    {
        permissions.Ensure(AssetPermissions.DepreciationPrepare);
        var rv = RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var run = await GetRunAsync(id, ct);
        if (run.Status != "DRAFT") throw new BusinessRuleException("AST_RUN_STATE", "Chỉ hủy kỳ khấu hao nháp.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE ast.DepreciationRun SET Status = 'CANCELLED', CancelReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { reason, me.UserId, id, rv }) == 0) throw new ConcurrencyConflictException();
            await audit.WriteAsync("CANCEL", RunEntity, id, after: new { reason }, legalEntityId: run.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetRunAsync(id, ct);
    }

    public async Task<IReadOnlyList<DepreciationRunDto>> ListRunsAsync(CancellationToken ct = default)
    {
        permissions.Ensure(AssetPermissions.AssetView);
        var rows = await QueryAsync<RunRow>(RunSelect + " WHERE r.IsDeleted = 0 AND r.LegalEntityId IN @les ORDER BY r.PeriodCode DESC, r.Id DESC;",
            new { les = me.LegalEntityIds.ToArray() });
        return rows.Select(x => x.ToDto([])).ToList();
    }

    public async Task<DepreciationRunDto> GetRunAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(AssetPermissions.AssetView);
        var run = await FirstAsync<RunRow>(RunSelect + " WHERE r.Id = @id AND r.IsDeleted = 0;", new { id });
        if (run is null || !me.LegalEntityIds.Contains(run.LegalEntityId)) throw new NotFoundException("Kỳ khấu hao", id);
        var lines = (await QueryAsync<DepreciationLineDto>("""
            SELECT l.Id, l.AssetId, a.AssetCode, a.AssetName, l.Category, l.ProjectId, l.MonthIndex, l.Amount, l.AccumulatedBefore, l.AccumulatedAfter
            FROM ast.DepreciationLine l JOIN ast.Asset a ON a.Id = l.AssetId WHERE l.RunId = @id ORDER BY a.AssetCode;
            """, new { id })).ToList();
        return run.ToDto(lines);
    }

    private async Task<decimal> AccumulatedAsync(long assetId) => await ScalarAsync<decimal>("""
        SELECT ISNULL(SUM(l.Amount), 0) FROM ast.DepreciationLine l JOIN ast.DepreciationRun r ON r.Id = l.RunId WHERE l.AssetId = @assetId AND r.Status = 'CONFIRMED';
        """, new { assetId });

    private async Task<AssetRow> AssetAsync(long id)
    {
        var a = await FirstAsync<AssetRow>("""
            SELECT Id, LegalEntityId, AcquisitionDate, AcquisitionCost, Status, UsefulLifeMonths, DepreciationStartDate, ResidualValue
            FROM ast.Asset WHERE Id = @id AND IsDeleted = 0;
            """, new { id });
        return a is not null && me.LegalEntityIds.Contains(a.LegalEntityId) ? a : throw new NotFoundException("Tài sản", id);
    }

    private sealed record AssetRow(long Id, long LegalEntityId, DateOnly AcquisitionDate, decimal AcquisitionCost, string Status, short? UsefulLifeMonths,
        DateOnly? DepreciationStartDate, decimal ResidualValue);

    private const string RunSelect = """
        SELECT r.Id, r.LegalEntityId, r.RunNo, r.PeriodCode, r.PeriodEndDate, r.TotalAmount, r.AssetCount, r.Status, r.CreatedBy, r.CreatedAt, r.ConfirmedBy,
               r.ConfirmedAt, r.CancelReason, CONVERT(varchar(20), CAST(r.RowVersion AS bigint)) AS RowVersion
        FROM ast.DepreciationRun r
        """;

    private sealed record RunRow(long Id, long LegalEntityId, string RunNo, string PeriodCode, DateOnly PeriodEndDate, decimal TotalAmount, int AssetCount,
        string Status, long? CreatedBy, DateTime CreatedAt, long? ConfirmedBy, DateTime? ConfirmedAt, string? CancelReason, string RowVersion)
    {
        public DepreciationRunDto ToDto(IReadOnlyList<DepreciationLineDto> lines) => new(Id, LegalEntityId, RunNo, PeriodCode, PeriodEndDate, TotalAmount,
            AssetCount, Status, CreatedBy, CreatedAt, ConfirmedBy, ConfirmedAt, CancelReason, RowVersion, lines);
    }

    private static long RowVersion(string? value) =>
        long.TryParse(value, out var v) ? v : throw ValidationException.For("rowVersion", "Thiếu phiên bản bản ghi.");
}

/// <summary>Confirmed depreciation lines for automatic journal drafts (ADR-041/042): one per asset and month, variant = asset category, dated at month end.</summary>
internal sealed class DepreciationPostingSource(IDbSession db) : RepositoryBase(db), IPostingSource
{
    public string SourceType => PostingSourceTypes.Depreciation;

    public async Task<IReadOnlyList<PostingCandidate>> ListAsync(long legalEntityId, DateOnly from, DateOnly to, CancellationToken ct = default) =>
        (await QueryAsync<(long Id, string RunNo, string PeriodCode, DateOnly PeriodEndDate, string AssetCode, string Category, long? ProjectId, decimal Amount)>("""
            SELECT l.Id, r.RunNo, r.PeriodCode, r.PeriodEndDate, a.AssetCode, l.Category, l.ProjectId, l.Amount
            FROM ast.DepreciationLine l JOIN ast.DepreciationRun r ON r.Id = l.RunId JOIN ast.Asset a ON a.Id = l.AssetId
            WHERE r.LegalEntityId = @legalEntityId AND r.Status = 'CONFIRMED' AND r.IsDeleted = 0 AND r.PeriodEndDate BETWEEN @from AND @to;
            """, new { legalEntityId, from, to }))
        .Select(x => new PostingCandidate(SourceType, x.Id, Cut($"{x.RunNo}/{x.AssetCode}"), x.Category, x.PeriodEndDate, x.Amount, x.ProjectId,
            $"Khấu hao tháng {x.PeriodCode} tài sản {x.AssetCode}"))
        .ToList();

    private static string Cut(string s) => s.Length <= 50 ? s : s[..50];
}
