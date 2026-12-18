using System.Globalization;
using LandBase.Modules.Accounting.Contracts;
using LandBase.Modules.Project.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Accounting;

public sealed record AccountRequest(long? LegalEntityId, string? AccountCode, string? AccountName, long? ParentAccountId, string? AccountType,
    string? NormalBalance, bool? IsPosting, bool? RequiresProject, string? Status, string? RowVersion = null);
public sealed record AccountDto(long Id, long LegalEntityId, string AccountCode, string AccountName, long? ParentAccountId, string AccountType,
    string NormalBalance, bool IsPosting, bool RequiresProject, string Status, bool Used, string RowVersion);

public sealed record PeriodRequest(long? LegalEntityId, string? PeriodCode);
public sealed record PeriodDto(long Id, long LegalEntityId, string PeriodCode, DateOnly StartDate, DateOnly EndDate, string Status, long? LockedBy,
    DateTime? LockedAt, string RowVersion);

public sealed record JournalLineRequest(long? AccountId, decimal? Debit, decimal? Credit, string? Description, long? ProjectId);
public sealed record JournalRequest(long? LegalEntityId, DateOnly? EntryDate, string? Description, IReadOnlyList<JournalLineRequest>? Lines,
    string? RowVersion = null);
public sealed record JournalActionRequest(string? RowVersion, string? Reason = null);
public sealed record JournalListQuery(long? LegalEntityId, string? Status, string? PeriodCode, long? AccountId, string? Q, int Page = 1, int PageSize = 50);

public sealed record JournalLineDto(long Id, short LineNo, long AccountId, string AccountCode, string AccountName, decimal Debit, decimal Credit,
    string? Description, long? ProjectId);
public sealed record JournalDto(long Id, long LegalEntityId, string EntryNo, DateOnly EntryDate, long PeriodId, string PeriodCode, string Description,
    string SourceType, long? ReversalOfEntryId, long? ReversedByEntryId, decimal TotalDebit, decimal TotalCredit, string Status, long? CreatedBy,
    DateTime CreatedAt, long? SubmittedBy, DateTime? SubmittedAt, long? PostedBy, DateTime? PostedAt, string? StatusReason, string RowVersion,
    IReadOnlyList<JournalLineDto> Lines, long? SourceId = null, string? SourceNo = null);

public sealed record TrialBalanceRow(long AccountId, string AccountCode, string AccountName, string AccountType, string NormalBalance,
    decimal OpeningDebit, decimal OpeningCredit, decimal PeriodDebit, decimal PeriodCredit, decimal ClosingDebit, decimal ClosingCredit);
public sealed record TrialBalanceDto(long LegalEntityId, DateOnly From, DateOnly To, IReadOnlyList<TrialBalanceRow> Rows, decimal TotalPeriodDebit,
    decimal TotalPeriodCredit, bool Balanced);

/// <summary>
/// General ledger of M17 slice 1 (ADR-030). The chart of accounts is declared by the company (no default chart, BQ-135). An entry is prepared and
/// submitted by one person and posted by a second one holding gl.journal.post (step-up, people only); the database refuses the post otherwise.
/// Posted entries never change: a mistake is corrected by a reversal entry that goes through the same two-person flow. Drafts can be prepared
/// automatically from other modules' documents by accountant-declared posting rules (ADR-041); they are still edited, submitted and posted by people. Only POSTED entries count in the trial balance.
/// </summary>
public sealed partial class LedgerService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectDirectory projects, IAuditLog audit, IClock clock,
    IEnumerable<IPostingSource> sources)
    : RepositoryBase(db)
{
    public const string AccountEntity = "gl.Account";
    public const string PeriodEntity = "gl.FiscalPeriod";
    public const string JournalEntity = "gl.JournalEntry";
    public static readonly string[] AccountTypes = ["ASSET", "LIABILITY", "EQUITY", "REVENUE", "EXPENSE", "OFF_BALANCE"];
    public static readonly string[] Balances = ["DEBIT", "CREDIT"];
    public static readonly string[] EntryStatuses = ["DRAFT", "SUBMITTED", "POSTED", "CANCELLED"];
    public const int MaxLines = 200;

    private long LegalEntity(long? requested) => requested is { } le
        ? me.LegalEntityIds.Contains(le) ? le : throw new AccessDeniedException("LEGAL_ENTITY_FORBIDDEN", "Pháp nhân không thuộc ngữ cảnh làm việc.")
        : me.LegalEntityIds.Count == 1 ? me.LegalEntityIds[0] : throw ValidationException.For("legalEntityId", "Chọn pháp nhân.");

    // ---------------------------------------------------------------- accounts

    public async Task<IReadOnlyList<AccountDto>> AccountsAsync(long? legalEntityId, string? q, bool postingOnly, CancellationToken ct = default)
    {
        permissions.Ensure(AccountingPermissions.AccountView);
        return (await QueryAsync<AccountDto>($"""
            SELECT a.Id, a.LegalEntityId, a.AccountCode, a.AccountName, a.ParentAccountId, a.AccountType, a.NormalBalance, a.IsPosting, a.RequiresProject,
                   a.Status, CAST(CASE WHEN EXISTS (SELECT 1 FROM gl.JournalLine l WHERE l.AccountId = a.Id) THEN 1 ELSE 0 END AS bit) AS Used,
                   CONVERT(varchar(20), CAST(a.RowVersion AS bigint)) AS RowVersion
            FROM gl.Account a
            WHERE a.IsDeleted = 0 AND (@le IS NULL OR a.LegalEntityId = @le) AND (@q IS NULL OR a.AccountCode LIKE @q OR a.AccountName LIKE @q)
              {(postingOnly ? "AND a.IsPosting = 1 AND a.Status = 'ACTIVE'" : "")}
            ORDER BY a.LegalEntityId, a.AccountCode;
            """, new { le = legalEntityId, q = Like(q) })).ToList();
    }

    public async Task<AccountDto> CreateAccountAsync(AccountRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AccountingPermissions.AccountManage);
        var le = LegalEntity(r.LegalEntityId);
        var code = Input.Code(r.AccountCode, "accountCode");
        var v = ValidateAccount(r);
        var id = await Db.InTransactionAsync(async () =>
        {
            long newId;
            try
            {
                newId = await ScalarAsync<long>("""
                    INSERT INTO gl.Account (TenantId, LegalEntityId, AccountCode, AccountName, ParentAccountId, AccountType, NormalBalance, IsPosting,
                        RequiresProject, Status, CreatedBy)
                    VALUES (@TenantId, @le, @code, @Name, @ParentAccountId, @Type, @Balance, @IsPosting, @RequiresProject, @Status, @UserId);
                    SELECT CAST(SCOPE_IDENTITY() AS bigint);
                    """, new { me.TenantId, le, code, v.Name, r.ParentAccountId, v.Type, v.Balance, v.IsPosting, v.RequiresProject, v.Status, me.UserId });
            }
            catch (SqlException e) when (e.Number is 2601 or 2627)
            {
                throw new ConflictException("Số hiệu tài khoản đã tồn tại trong pháp nhân.", "GL_ACCOUNT_EXISTS");
            }
            catch (SqlException e) when (e.Number is 547 or 51150)
            {
                throw ValidationException.For("parentAccountId", "Tài khoản cấp trên phải là tài khoản tổng hợp của cùng pháp nhân.");
            }
            await audit.WriteAsync("CREATE", AccountEntity, newId, after: new { code, v.Name, v.Type, v.Balance, v.IsPosting, r.ParentAccountId }, legalEntityId: le, ct: ct);
            return newId;
        }, ct: ct);
        return await AccountAsync(id);
    }

    /// <summary>Name, parent, project requirement and status change at any time; type, normal balance and the posting flag only while unused.</summary>
    public async Task<AccountDto> UpdateAccountAsync(long id, AccountRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AccountingPermissions.AccountManage);
        var rv = RowVersion(r.RowVersion);
        var a = await AccountAsync(id);
        var v = ValidateAccount(r);
        if (a.Used && (v.Type != a.AccountType || v.Balance != a.NormalBalance || v.IsPosting != a.IsPosting))
            throw new BusinessRuleException("GL_ACCOUNT_USED", "Tài khoản đã có bút toán – không đổi loại, số dư thông thường hoặc tính chất chi tiết.");
        await Db.InTransactionAsync(async () =>
        {
            try
            {
                if (await ExecAsync("""
                        UPDATE gl.Account SET AccountName = @Name, ParentAccountId = @ParentAccountId, AccountType = @Type, NormalBalance = @Balance,
                            IsPosting = @IsPosting, RequiresProject = @RequiresProject, Status = @Status, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                        WHERE Id = @id AND CAST(RowVersion AS bigint) = @rv;
                        """, new { v.Name, r.ParentAccountId, v.Type, v.Balance, v.IsPosting, v.RequiresProject, v.Status, me.UserId, id, rv }) == 0)
                    throw new ConcurrencyConflictException();
            }
            catch (SqlException e) when (e.Number is 547 or 51150)
            {
                throw new BusinessRuleException("GL_ACCOUNT_WRITE",
                    "Tài khoản cấp trên phải là tài khoản tổng hợp của cùng pháp nhân; tài khoản có tài khoản con không thể là tài khoản chi tiết.");
            }
            await audit.WriteAsync("UPDATE", AccountEntity, id, before: new { a.AccountName, a.ParentAccountId, a.Status, a.AccountType },
                after: new { v.Name, r.ParentAccountId, v.Status, v.Type }, legalEntityId: a.LegalEntityId, ct: ct);
        }, ct: ct);
        return await AccountAsync(id);
    }

    private static (string Name, string Type, string Balance, bool IsPosting, bool RequiresProject, string Status) ValidateAccount(AccountRequest r) =>
        (Input.Text(r.AccountName, "accountName", 200), Input.OneOf(r.AccountType, "accountType", AccountTypes),
         Input.OneOf(r.NormalBalance, "normalBalance", Balances), r.IsPosting ?? true, r.RequiresProject ?? false,
         Input.OptionalOneOf(r.Status, "status", ["ACTIVE", "INACTIVE"]) ?? "ACTIVE");

    private async Task<AccountDto> AccountAsync(long id) =>
        (await AccountsByIdAsync([id])).FirstOrDefault() ?? throw new NotFoundException("Tài khoản", id);

    private async Task<IReadOnlyList<AccountDto>> AccountsByIdAsync(IReadOnlyCollection<long> ids) =>
        (await QueryAsync<AccountDto>("""
            SELECT a.Id, a.LegalEntityId, a.AccountCode, a.AccountName, a.ParentAccountId, a.AccountType, a.NormalBalance, a.IsPosting, a.RequiresProject,
                   a.Status, CAST(CASE WHEN EXISTS (SELECT 1 FROM gl.JournalLine l WHERE l.AccountId = a.Id) THEN 1 ELSE 0 END AS bit) AS Used,
                   CONVERT(varchar(20), CAST(a.RowVersion AS bigint)) AS RowVersion
            FROM gl.Account a WHERE a.Id IN @ids AND a.IsDeleted = 0;
            """, new { ids })).ToList();

    // ---------------------------------------------------------------- periods

    public async Task<IReadOnlyList<PeriodDto>> PeriodsAsync(long? legalEntityId, CancellationToken ct = default)
    {
        permissions.Ensure(AccountingPermissions.JournalView);
        return (await QueryAsync<PeriodDto>("""
            SELECT Id, LegalEntityId, PeriodCode, StartDate, EndDate, Status, LockedBy, LockedAt, CONVERT(varchar(20), CAST(RowVersion AS bigint)) AS RowVersion
            FROM gl.FiscalPeriod WHERE IsDeleted = 0 AND (@le IS NULL OR LegalEntityId = @le) ORDER BY LegalEntityId, StartDate DESC;
            """, new { le = legalEntityId })).ToList();
    }

    /// <summary>Opens a calendar month "yyyy-MM" (fiscal years that are not calendar years are a later slice, BQ-137).</summary>
    public async Task<PeriodDto> CreatePeriodAsync(PeriodRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AccountingPermissions.PeriodManage);
        var le = LegalEntity(r.LegalEntityId);
        var code = (r.PeriodCode ?? "").Trim();
        if (!DateOnly.TryParseExact(code + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start))
            throw ValidationException.For("periodCode", "Kỳ theo tháng, dạng yyyy-MM.");
        var end = start.AddMonths(1).AddDays(-1);
        var id = await Db.InTransactionAsync(async () =>
        {
            long newId;
            try
            {
                newId = await ScalarAsync<long>("""
                    INSERT INTO gl.FiscalPeriod (TenantId, LegalEntityId, PeriodCode, StartDate, EndDate, Status, CreatedBy)
                    VALUES (@TenantId, @le, @code, @start, @end, 'OPEN', @UserId);
                    SELECT CAST(SCOPE_IDENTITY() AS bigint);
                    """, new { me.TenantId, le, code, start, end, me.UserId });
            }
            catch (SqlException e) when (e.Number is 2601 or 2627 or 51151)
            {
                throw new ConflictException("Kỳ kế toán đã tồn tại hoặc trùng thời gian.", "GL_PERIOD_EXISTS");
            }
            await audit.WriteAsync("CREATE", PeriodEntity, newId, after: new { code, start, end }, legalEntityId: le, ct: ct);
            return newId;
        }, ct: ct);
        return (await PeriodsAsync(le, ct)).First(p => p.Id == id);
    }

    /// <summary>OPEN → LOCKED (final). Refused while the period still has submitted entries waiting to be posted.</summary>
    public async Task<PeriodDto> LockPeriodAsync(long id, JournalActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AccountingPermissions.PeriodLock);
        var rv = RowVersion(r.RowVersion);
        var p = (await PeriodsAsync(null, ct)).FirstOrDefault(x => x.Id == id) ?? throw new NotFoundException("Kỳ kế toán", id);
        if (p.Status != "OPEN") throw new BusinessRuleException("INVALID_TRANSITION", "Kỳ đã khóa.");
        await Db.InTransactionAsync(async () =>
        {
            var waiting = await ScalarAsync<int>("SELECT COUNT(*) FROM gl.JournalEntry WHERE PeriodId = @id AND Status = 'SUBMITTED' AND IsDeleted = 0;", new { id });
            if (waiting > 0)
                throw new BusinessRuleException("GL_PERIOD_PENDING", $"Còn {waiting} bút toán chờ ghi sổ trong kỳ – ghi sổ hoặc trả lại trước khi khóa.");
            if (await ExecAsync("""
                    UPDATE gl.FiscalPeriod SET Status = 'LOCKED', LockedBy = @UserId, LockedAt = @now, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'OPEN' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { me.UserId, now = clock.UtcNow, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("LOCK", PeriodEntity, id, before: new { p.Status }, after: new { Status = "LOCKED" }, legalEntityId: p.LegalEntityId, ct: ct);
        }, ct: ct);
        return (await PeriodsAsync(p.LegalEntityId, ct)).First(x => x.Id == id);
    }

    // ---------------------------------------------------------------- journal entries

    public async Task<JournalDto> CreateEntryAsync(JournalRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AccountingPermissions.JournalCreate);
        var le = LegalEntity(r.LegalEntityId);
        var (date, description, lines) = (Input.Required(r.EntryDate, "entryDate"), Input.Text(r.Description, "description", 1000), r.Lines ?? []);
        var period = await OpenPeriodAsync(le, date);
        var checkedLines = await ValidateLinesAsync(le, lines, ct);
        var id = await Db.InTransactionAsync(async () =>
        {
            var no = $"BT{clock.BusinessToday:yyMM}-{await ScalarAsync<long>("SELECT NEXT VALUE FOR gl.EntryNo;"):D6}";
            var newId = await ScalarAsync<long>("""
                INSERT INTO gl.JournalEntry (TenantId, LegalEntityId, EntryNo, EntryDate, PeriodId, Description, SourceType, TotalDebit, TotalCredit, Status, CreatedBy)
                VALUES (@TenantId, @le, @no, @date, @period, @description, 'MANUAL', @debit, @credit, 'DRAFT', @UserId);
                SELECT CAST(SCOPE_IDENTITY() AS bigint);
                """, new { me.TenantId, le, no, date, period, description, debit = checkedLines.Sum(l => l.Debit), credit = checkedLines.Sum(l => l.Credit), me.UserId });
            await InsertLinesAsync(newId, checkedLines);
            await audit.WriteAsync("CREATE", JournalEntity, newId, after: new { no, date, description, lines = checkedLines.Count }, legalEntityId: le, ct: ct);
            return newId;
        }, ct: ct);
        return await GetEntryAsync(id, ct);
    }

    /// <summary>A DRAFT is edited by replacing its date, description and all its lines.</summary>
    public async Task<JournalDto> UpdateEntryAsync(long id, JournalRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AccountingPermissions.JournalCreate);
        var rv = RowVersion(r.RowVersion);
        var e = await GetEntryAsync(id, ct);
        if (e.Status != "DRAFT") throw new BusinessRuleException("GL_ENTRY_LOCKED", "Chỉ sửa bút toán nháp.");
        if (e.SourceType == "REVERSAL") throw new BusinessRuleException("GL_ENTRY_LOCKED", "Bút toán đảo không sửa – hủy nếu không dùng.");
        var (date, description) = (Input.Required(r.EntryDate, "entryDate"), Input.Text(r.Description, "description", 1000));
        var period = await OpenPeriodAsync(e.LegalEntityId, date);
        var checkedLines = await ValidateLinesAsync(e.LegalEntityId, r.Lines ?? [], ct);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE gl.JournalEntry SET EntryDate = @date, PeriodId = @period, Description = @description, TotalDebit = @debit, TotalCredit = @credit,
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'DRAFT' AND CAST(RowVersion AS bigint) = @rv;
                    """, new { date, period, description, debit = checkedLines.Sum(l => l.Debit), credit = checkedLines.Sum(l => l.Credit), me.UserId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await ExecAsync("DELETE FROM gl.JournalLine WHERE EntryId = @id;", new { id });
            await InsertLinesAsync(id, checkedLines);
            await audit.WriteAsync("UPDATE", JournalEntity, id, before: new { e.EntryDate, e.Description, e.TotalDebit },
                after: new { date, description, debit = checkedLines.Sum(l => l.Debit) }, legalEntityId: e.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetEntryAsync(id, ct);
    }

    /// <summary>DRAFT → SUBMITTED: balanced, at least two lines, period still open.</summary>
    public async Task<JournalDto> SubmitAsync(long id, JournalActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AccountingPermissions.JournalCreate);
        var rv = RowVersion(r.RowVersion);
        var e = await GetEntryAsync(id, ct);
        if (e.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ trình bút toán nháp.");
        EnsureBalanced(e);
        await OpenPeriodAsync(e.LegalEntityId, e.EntryDate);
        await SetStatusAsync(e, rv, "SUBMITTED", "SUBMIT", null, "SubmittedBy = @UserId, SubmittedAt = @now, StatusReason = NULL,", ct);
        return await GetEntryAsync(id, ct);
    }

    /// <summary>SUBMITTED → DRAFT with the poster's reason.</summary>
    public async Task<JournalDto> ReturnAsync(long id, JournalActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AccountingPermissions.JournalPost);
        var rv = RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var e = await GetEntryAsync(id, ct);
        if (e.Status != "SUBMITTED") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ trả lại bút toán đang chờ ghi sổ.");
        await SetStatusAsync(e, rv, "DRAFT", "RETURN", reason, "SubmittedBy = NULL, SubmittedAt = NULL, StatusReason = @reason,", ct);
        return await GetEntryAsync(id, ct);
    }

    /// <summary>SUBMITTED → POSTED by a second person (not the preparer, not the submitter); the database checks it again.</summary>
    public async Task<JournalDto> PostAsync(long id, JournalActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AccountingPermissions.JournalPost);
        var rv = RowVersion(r.RowVersion);
        var e = await GetEntryAsync(id, ct);
        if (e.Status != "SUBMITTED") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ ghi sổ bút toán đã trình.");
        if (e.CreatedBy == me.UserId || e.SubmittedBy == me.UserId)
            throw new BusinessRuleException("GL_SELF_POST", "Người lập / trình bút toán không được tự ghi sổ (cần người thứ hai).");
        EnsureBalanced(e);
        await OpenPeriodAsync(e.LegalEntityId, e.EntryDate);
        await SetStatusAsync(e, rv, "POSTED", "POST", null, "PostedBy = @UserId, PostedAt = @now,", ct);
        return await GetEntryAsync(id, ct);
    }

    /// <summary>DRAFT / SUBMITTED → CANCELLED with a reason (the preparer or a poster).</summary>
    public async Task<JournalDto> CancelAsync(long id, JournalActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AccountingPermissions.JournalCreate);
        var rv = RowVersion(r.RowVersion);
        var reason = Input.Reason(r.Reason);
        var e = await GetEntryAsync(id, ct);
        if (e.Status is not ("DRAFT" or "SUBMITTED")) throw new BusinessRuleException("INVALID_TRANSITION", "Bút toán đã ghi sổ không hủy – lập bút toán đảo.");
        await SetStatusAsync(e, rv, "CANCELLED", "CANCEL", reason, "StatusReason = @reason,", ct);
        return await GetEntryAsync(id, ct);
    }

    /// <summary>Drafts the reversal of a POSTED entry (debit ⇄ credit) dated <paramref name="r"/>.EntryDate in an open period; it is posted by
    /// the same two-person flow. One live reversal per entry.</summary>
    public async Task<JournalDto> ReverseAsync(long id, JournalRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(AccountingPermissions.JournalCreate);
        var e = await GetEntryAsync(id, ct);
        if (e.Status != "POSTED") throw new BusinessRuleException("GL_REVERSE_NOT_POSTED", "Chỉ đảo bút toán đã ghi sổ.");
        if (e.SourceType == "REVERSAL") throw new BusinessRuleException("GL_REVERSE_REVERSAL", "Không đảo một bút toán đảo.");
        if (e.ReversedByEntryId is not null) throw new ConflictException("Bút toán đã có bút toán đảo.", "GL_ALREADY_REVERSED");
        var date = r.EntryDate ?? clock.BusinessToday;
        if (date < e.EntryDate) throw ValidationException.For("entryDate", "Ngày bút toán đảo không trước ngày bút toán gốc.");
        var period = await OpenPeriodAsync(e.LegalEntityId, date);
        var description = Input.Optional(r.Description, "description", 1000) ?? $"Đảo bút toán {e.EntryNo}";
        var newId = await Db.InTransactionAsync(async () =>
        {
            var no = $"BT{clock.BusinessToday:yyMM}-{await ScalarAsync<long>("SELECT NEXT VALUE FOR gl.EntryNo;"):D6}";
            long rid;
            try
            {
                rid = await ScalarAsync<long>("""
                    INSERT INTO gl.JournalEntry (TenantId, LegalEntityId, EntryNo, EntryDate, PeriodId, Description, SourceType, ReversalOfEntryId, TotalDebit,
                        TotalCredit, Status, CreatedBy)
                    VALUES (@TenantId, @LegalEntityId, @no, @date, @period, @description, 'REVERSAL', @id, @TotalCredit, @TotalDebit, 'DRAFT', @UserId);
                    SELECT CAST(SCOPE_IDENTITY() AS bigint);
                    """, new { me.TenantId, e.LegalEntityId, no, date, period, description, id, e.TotalCredit, e.TotalDebit, me.UserId });
            }
            catch (SqlException x) when (x.Number is 2601 or 2627)
            {
                throw new ConflictException("Bút toán đã có bút toán đảo.", "GL_ALREADY_REVERSED");
            }
            await InsertLinesAsync(rid, e.Lines.Select(l => new CheckedLine(l.AccountId, l.Credit, l.Debit, l.Description, l.ProjectId)).ToList());
            await audit.WriteAsync("REVERSE", JournalEntity, id, after: new { reversal = rid, no, date }, legalEntityId: e.LegalEntityId, ct: ct);
            return rid;
        }, ct: ct);
        return await GetEntryAsync(newId, ct);
    }

    public async Task<JournalDto> GetEntryAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(AccountingPermissions.JournalView);
        var e = await FirstAsync<JournalRow>("""
            SELECT e.Id, e.LegalEntityId, e.EntryNo, e.EntryDate, e.PeriodId, p.PeriodCode, e.Description, e.SourceType, e.ReversalOfEntryId,
                   (SELECT TOP 1 r.Id FROM gl.JournalEntry r WHERE r.ReversalOfEntryId = e.Id AND r.Status <> 'CANCELLED' AND r.IsDeleted = 0) AS ReversedByEntryId,
                   e.TotalDebit, e.TotalCredit, e.Status, e.CreatedBy, e.CreatedAt, e.SubmittedBy, e.SubmittedAt, e.PostedBy, e.PostedAt, e.StatusReason,
                   CONVERT(varchar(20), CAST(e.RowVersion AS bigint)) AS RowVersion, e.SourceId, e.SourceNo
            FROM gl.JournalEntry e JOIN gl.FiscalPeriod p ON p.Id = e.PeriodId
            WHERE e.Id = @id AND e.IsDeleted = 0;
            """, new { id }) ?? throw new NotFoundException("Bút toán", id);
        var lines = (await QueryAsync<JournalLineDto>("""
            SELECT l.Id, l.[LineNo], l.AccountId, a.AccountCode, a.AccountName, l.Debit, l.Credit, l.Description, l.ProjectId
            FROM gl.JournalLine l JOIN gl.Account a ON a.Id = l.AccountId WHERE l.EntryId = @id ORDER BY l.[LineNo];
            """, new { id })).ToList();
        return new JournalDto(e.Id, e.LegalEntityId, e.EntryNo, e.EntryDate, e.PeriodId, e.PeriodCode, e.Description, e.SourceType, e.ReversalOfEntryId,
            e.ReversedByEntryId, e.TotalDebit, e.TotalCredit, e.Status, e.CreatedBy, e.CreatedAt, e.SubmittedBy, e.SubmittedAt, e.PostedBy, e.PostedAt,
            e.StatusReason, e.RowVersion, lines, e.SourceId, e.SourceNo);
    }

    public async Task<PagedResult<JournalDto>> ListEntriesAsync(JournalListQuery q, CancellationToken ct = default)
    {
        permissions.Ensure(AccountingPermissions.JournalView);
        var status = Input.OptionalOneOf(q.Status, "status", EntryStatuses);
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 200);
        var p = new { le = q.LegalEntityId, status, period = string.IsNullOrWhiteSpace(q.PeriodCode) ? null : q.PeriodCode.Trim(), q.AccountId, search = Like(q.Q),
            skip = (page - 1) * size, size };
        const string where = """
            FROM gl.JournalEntry e JOIN gl.FiscalPeriod p ON p.Id = e.PeriodId
            WHERE e.IsDeleted = 0 AND (@le IS NULL OR e.LegalEntityId = @le) AND (@status IS NULL OR e.Status = @status)
              AND (@period IS NULL OR p.PeriodCode = @period) AND (@search IS NULL OR e.EntryNo LIKE @search OR e.Description LIKE @search)
              AND (@AccountId IS NULL OR EXISTS (SELECT 1 FROM gl.JournalLine l WHERE l.EntryId = e.Id AND l.AccountId = @AccountId))
            """;
        var total = await ScalarAsync<long>("SELECT COUNT(*) " + where, p);
        var rows = (await QueryAsync<JournalRow>($"""
            SELECT e.Id, e.LegalEntityId, e.EntryNo, e.EntryDate, e.PeriodId, p.PeriodCode, e.Description, e.SourceType, e.ReversalOfEntryId,
                   CAST(NULL AS bigint) AS ReversedByEntryId, e.TotalDebit, e.TotalCredit, e.Status, e.CreatedBy, e.CreatedAt, e.SubmittedBy, e.SubmittedAt,
                   e.PostedBy, e.PostedAt, e.StatusReason, CONVERT(varchar(20), CAST(e.RowVersion AS bigint)) AS RowVersion, e.SourceId, e.SourceNo
            {where}
            ORDER BY e.EntryDate DESC, e.Id DESC OFFSET @skip ROWS FETCH NEXT @size ROWS ONLY;
            """, p)).Select(e => new JournalDto(e.Id, e.LegalEntityId, e.EntryNo, e.EntryDate, e.PeriodId, e.PeriodCode, e.Description, e.SourceType,
                e.ReversalOfEntryId, null, e.TotalDebit, e.TotalCredit, e.Status, e.CreatedBy, e.CreatedAt, e.SubmittedBy, e.SubmittedAt, e.PostedBy, e.PostedAt,
                e.StatusReason, e.RowVersion, [], e.SourceId, e.SourceNo)).ToList();
        return new PagedResult<JournalDto>(rows, page, size, total);
    }

    /// <summary>Trial balance of POSTED entries: opening (before <paramref name="from"/>), movement in the range and closing, per posting account
    /// with any balance or movement. Debit / credit columns are netted by side.</summary>
    public async Task<TrialBalanceDto> TrialBalanceAsync(long? legalEntityId, DateOnly? from, DateOnly? to, CancellationToken ct = default)
    {
        permissions.Ensure(AccountingPermissions.JournalView);
        var le = LegalEntity(legalEntityId);
        var end = to ?? clock.BusinessToday;
        var start = from ?? new DateOnly(end.Year, end.Month, 1);
        if (start > end) throw ValidationException.For("from", "Từ ngày phải trước đến ngày.");
        var rows = (await QueryAsync<(long AccountId, string AccountCode, string AccountName, string AccountType, string NormalBalance, decimal OpenNet,
            decimal PeriodDebit, decimal PeriodCredit)>("""
            SELECT a.Id, a.AccountCode, a.AccountName, a.AccountType, a.NormalBalance,
                   SUM(CASE WHEN e.EntryDate < @start THEN l.Debit - l.Credit ELSE 0 END) AS OpenNet,
                   SUM(CASE WHEN e.EntryDate >= @start THEN l.Debit ELSE 0 END) AS PeriodDebit,
                   SUM(CASE WHEN e.EntryDate >= @start THEN l.Credit ELSE 0 END) AS PeriodCredit
            FROM gl.JournalLine l JOIN gl.JournalEntry e ON e.Id = l.EntryId JOIN gl.Account a ON a.Id = l.AccountId
            WHERE e.LegalEntityId = @le AND e.Status = 'POSTED' AND e.IsDeleted = 0 AND e.EntryDate <= @end
            GROUP BY a.Id, a.AccountCode, a.AccountName, a.AccountType, a.NormalBalance
            ORDER BY a.AccountCode;
            """, new { le, start, end })).Select(x =>
            {
                var close = x.OpenNet + x.PeriodDebit - x.PeriodCredit;
                return new TrialBalanceRow(x.AccountId, x.AccountCode, x.AccountName, x.AccountType, x.NormalBalance, Math.Max(x.OpenNet, 0), Math.Max(-x.OpenNet, 0),
                    x.PeriodDebit, x.PeriodCredit, Math.Max(close, 0), Math.Max(-close, 0));
            }).ToList();
        var (d, c) = (rows.Sum(x => x.PeriodDebit), rows.Sum(x => x.PeriodCredit));
        return new TrialBalanceDto(le, start, end, rows, d, c, d == c && rows.Sum(x => x.ClosingDebit) == rows.Sum(x => x.ClosingCredit));
    }

    // ---------------------------------------------------------------- helpers

    private sealed record CheckedLine(long AccountId, decimal Debit, decimal Credit, string? Description, long? ProjectId);

    private sealed record JournalRow(long Id, long LegalEntityId, string EntryNo, DateOnly EntryDate, long PeriodId, string PeriodCode, string Description,
        string SourceType, long? ReversalOfEntryId, long? ReversedByEntryId, decimal TotalDebit, decimal TotalCredit, string Status, long? CreatedBy,
        DateTime CreatedAt, long? SubmittedBy, DateTime? SubmittedAt, long? PostedBy, DateTime? PostedAt, string? StatusReason, string RowVersion, long? SourceId,
        string? SourceNo);

    private async Task<long> OpenPeriodAsync(long le, DateOnly date) =>
        await FirstAsync<long?>("""
            SELECT Id FROM gl.FiscalPeriod WHERE LegalEntityId = @le AND @date BETWEEN StartDate AND EndDate AND Status = 'OPEN' AND IsDeleted = 0;
            """, new { le, date })
        ?? throw new BusinessRuleException("GL_PERIOD_CLOSED", $"Không có kỳ kế toán đang mở chứa ngày {date:dd/MM/yyyy}.");

    private async Task<List<CheckedLine>> ValidateLinesAsync(long le, IReadOnlyList<JournalLineRequest> lines, CancellationToken ct)
    {
        if (lines.Count > MaxLines) throw ValidationException.For("lines", $"Tối đa {MaxLines} dòng.");
        var result = new List<CheckedLine>();
        var accounts = (await AccountsByIdAsync(lines.Where(l => l.AccountId is not null).Select(l => l.AccountId!.Value).Distinct().ToList()))
            .ToDictionary(a => a.Id);
        var projectLe = new Dictionary<long, long?>();
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            var field = $"lines[{i}]";
            var accountId = Input.Required(l.AccountId, $"{field}.accountId");
            if (!accounts.TryGetValue(accountId, out var a) || a.LegalEntityId != le)
                throw ValidationException.For($"{field}.accountId", "Tài khoản không thuộc pháp nhân của bút toán.");
            if (!a.IsPosting || a.Status != "ACTIVE")
                throw ValidationException.For($"{field}.accountId", $"Tài khoản {a.AccountCode} không phải tài khoản chi tiết đang dùng.");
            var (debit, credit) = (Math.Round(l.Debit ?? 0, 0), Math.Round(l.Credit ?? 0, 0));
            if (debit < 0 || credit < 0 || (debit > 0) == (credit > 0))
                throw ValidationException.For($"{field}.debit", "Mỗi dòng ghi Nợ hoặc Có (một bên lớn hơn 0, số nguyên VND).");
            if (l.ProjectId is { } pid)
            {
                if (!projectLe.TryGetValue(pid, out var ple)) projectLe[pid] = ple = (await projects.GetProjectAsync(pid, ct))?.LegalEntityId;
                if (ple != le) throw ValidationException.For($"{field}.projectId", "Dự án không thuộc pháp nhân của bút toán.");
            }
            else if (a.RequiresProject) throw ValidationException.For($"{field}.projectId", $"Tài khoản {a.AccountCode} yêu cầu ghi dự án.");
            result.Add(new CheckedLine(accountId, debit, credit, Input.Optional(l.Description, $"{field}.description", 500), l.ProjectId));
        }
        return result;
    }

    private async Task InsertLinesAsync(long entryId, IReadOnlyList<CheckedLine> lines)
    {
        short no = 0;
        foreach (var l in lines)
            await ExecAsync("""
                INSERT INTO gl.JournalLine (TenantId, EntryId, [LineNo], AccountId, Debit, Credit, Description, ProjectId, CreatedBy)
                VALUES (@TenantId, @entryId, @no, @AccountId, @Debit, @Credit, @Description, @ProjectId, @UserId);
                """, new { me.TenantId, entryId, no = ++no, l.AccountId, l.Debit, l.Credit, l.Description, l.ProjectId, me.UserId });
    }

    private static void EnsureBalanced(JournalDto e)
    {
        if (e.Lines.Count < 2) throw new BusinessRuleException("GL_ENTRY_UNBALANCED", "Bút toán cần ít nhất hai dòng.");
        if (e.TotalDebit != e.TotalCredit || e.TotalDebit <= 0)
            throw new BusinessRuleException("GL_ENTRY_UNBALANCED", $"Tổng Nợ ({e.TotalDebit:N0}) phải bằng tổng Có ({e.TotalCredit:N0}) và lớn hơn 0.");
    }

    private async Task SetStatusAsync(JournalDto e, long rv, string to, string action, string? reason, string set, CancellationToken ct)
    {
        await Db.InTransactionAsync(async () =>
        {
            try
            {
                if (await ExecAsync($"""
                        UPDATE gl.JournalEntry SET Status = @to, {set} UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                        WHERE Id = @Id AND Status = @Status AND CAST(RowVersion AS bigint) = @rv;
                        """, new { to, e.Id, e.Status, rv, reason, me.UserId, now = clock.UtcNow }) == 0)
                    throw new ConcurrencyConflictException();
            }
            catch (SqlException x) when (x.Number is 51152 or 51153 or 51154)
            {
                throw new BusinessRuleException("GL_ENTRY_POST", "Cơ sở dữ liệu từ chối: cần người thứ hai, kỳ đang mở và bút toán cân đối trên tài khoản chi tiết.");
            }
            await audit.WriteAsync(action, JournalEntity, e.Id, before: new { e.Status }, after: new { Status = to, reason }, legalEntityId: e.LegalEntityId, ct: ct);
        }, ct: ct);
    }

    private static long RowVersion(string? value) =>
        long.TryParse(value, out var v) ? v : string.IsNullOrWhiteSpace(value) ? throw new RowVersionRequiredException()
            : throw ValidationException.For("rowVersion", "rowVersion không hợp lệ.");
}
