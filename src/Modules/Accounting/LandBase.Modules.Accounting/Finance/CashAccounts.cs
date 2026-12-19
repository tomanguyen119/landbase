using System.Text.Json;
using LandBase.Modules.Accounting.Contracts;
using LandBase.Modules.Collection.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Accounting.Finance;

public sealed record CashAccountRequest(long? LegalEntityId, string? AccountCode, string? AccountName, string? Kind, string? BankName, string? BankAccountNo,
    decimal? OpeningBalance, DateOnly? OpeningDate, long? GlAccountId);
public sealed record CashAccountUpdate(string? AccountName, string? BankName, long? GlAccountId, string? Status, string? RowVersion);
public sealed record CashAccountDto(long Id, long LegalEntityId, string AccountCode, string AccountName, string Kind, string? BankName, string? BankAccountNo,
    string CurrencyCode, decimal OpeningBalance, DateOnly OpeningDate, long? GlAccountId, string Status, string RowVersion, decimal Balance = 0);

/// <summary>One line of a cash book / bank book with the running balance.</summary>
/// <param name="Kind">RECEIPT (phiếu thu into the account), PAYMENT (phiếu chi / ủy nhiệm chi), PAYMENT_REVERSAL (a reversed payment back in).</param>
public sealed record CashBookLine(DateOnly Date, string Kind, long DocumentId, string DocumentNo, string? Description, decimal In, decimal Out, decimal Balance,
    long? ProjectId);
public sealed record CashBookDto(CashAccountDto Account, DateOnly From, DateOnly To, decimal OpeningBalance, decimal TotalIn, decimal TotalOut, decimal ClosingBalance,
    IReadOnlyList<CashBookLine> Lines);
/// <summary>Cash position of the working legal entities: book balance of each active account on a date.</summary>
public sealed record CashPositionDto(DateOnly AsOf, IReadOnlyList<CashAccountDto> Accounts, decimal TotalCash, decimal TotalBank, decimal Total);

public sealed record PayablesSettingsDto(decimal? MatchTolerancePct, decimal? MatchToleranceAmount, string BudgetCheck, bool IsDefault);
public sealed record PayablesSettingsRequest(decimal? MatchTolerancePct, decimal? MatchToleranceAmount, string? BudgetCheck);

/// <summary>
/// Cash books and bank accounts of a legal entity (ADR-097). The book balance runs from the opening balance at the opening date: + confirmed receipts
/// placed in the account (named on the receipt, or matched to a line of its bank statement), − payments made from it (+ back when reversed).
/// Bank statements are imported, never fetched: there is no bank connection.
/// </summary>
public sealed class CashAccountService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IReceiptLedger receipts, IAuditLog audit, IClock clock)
    : RepositoryBase(db)
{
    public const string Entity = "fin.CashAccount";
    public static readonly string[] Kinds = ["CASH", "BANK"];

    private const string Select = """
        SELECT Id, LegalEntityId, AccountCode, AccountName, Kind, BankName, BankAccountNo, CurrencyCode, OpeningBalance, OpeningDate, GlAccountId, Status,
               CONVERT(varchar(20), CAST(RowVersion AS bigint)) AS RowVersion, CAST(0 AS decimal(19,4)) AS Balance
        FROM fin.CashAccount
        """;

    internal long LegalEntity(long? requested) => FinanceInput.LegalEntity(me, requested);

    public async Task<IReadOnlyList<CashAccountDto>> ListAsync(long? legalEntityId, CancellationToken ct = default)
    {
        permissions.Ensure(FinancePermissions.CashView);
        var accounts = (await QueryAsync<CashAccountDto>(Select + " WHERE IsDeleted = 0 AND (@le IS NULL OR LegalEntityId = @le) ORDER BY LegalEntityId, AccountCode;",
            new { le = legalEntityId })).ToList();
        var result = new List<CashAccountDto>();
        foreach (var g in accounts.GroupBy(a => a.LegalEntityId))
        {
            var balances = await BalancesAsync(g.Key, g.ToList(), clock.BusinessToday);
            result.AddRange(g.Select(a => a with { Balance = balances.GetValueOrDefault(a.Id, a.OpeningBalance) }));
        }
        return result;
    }

    public async Task<CashAccountDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(FinancePermissions.CashView);
        return await LoadAsync(id);
    }

    internal async Task<CashAccountDto> LoadAsync(long id) =>
        await FirstAsync<CashAccountDto>(Select + " WHERE Id = @id AND IsDeleted = 0;", new { id }) ?? throw new NotFoundException("Quỹ / tài khoản ngân hàng", id);

    public async Task<CashAccountDto> CreateAsync(CashAccountRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(FinancePermissions.CashManage);
        var le = LegalEntity(r.LegalEntityId);
        var code = Input.Code(r.AccountCode, "accountCode");
        var name = Input.Text(r.AccountName, "accountName", 255);
        var kind = Input.OneOf(r.Kind, "kind", Kinds);
        string? bank = null, number = null;
        if (kind == "BANK")
        {
            bank = Input.Text(r.BankName, "bankName", 200);
            number = FinanceInput.BankAccountNo(r.BankAccountNo, "bankAccountNo");
        }
        var opening = r.OpeningBalance ?? 0;
        if (opening != decimal.Round(opening, 0)) throw ValidationException.For("openingBalance", "Số dư đầu kỳ theo đồng, không lẻ.");
        if (kind == "CASH" && opening < 0) throw ValidationException.For("openingBalance", "Quỹ tiền mặt không có số dư âm.");
        var openingDate = r.OpeningDate ?? clock.BusinessToday;
        await CheckGlAccountAsync(r.GlAccountId, le);
        try
        {
            var id = await Db.InTransactionAsync(async () =>
            {
                var newId = await ScalarAsync<long>("""
                    INSERT INTO fin.CashAccount (TenantId, LegalEntityId, AccountCode, AccountName, Kind, BankName, BankAccountNo, CurrencyCode, OpeningBalance, OpeningDate,
                        GlAccountId, Status, CreatedBy)
                    OUTPUT INSERTED.Id
                    VALUES (@TenantId, @le, @code, @name, @kind, @bank, @number, 'VND', @opening, @openingDate, @GlAccountId, 'ACTIVE', @UserId);
                    """, new { me.TenantId, le, code, name, kind, bank, number, opening, openingDate, r.GlAccountId, me.UserId });
                await audit.WriteAsync("CREATE", Entity, newId, after: new { code, name, kind, bank, number, opening, openingDate }, legalEntityId: le, ct: ct);
                return newId;
            }, ct: ct);
            return await LoadAsync(id);
        }
        catch (SqlException e) when (e.Number is 2601 or 2627)
        {
            throw new ConflictException("Mã quỹ / số tài khoản đã được khai báo.", "FIN_ACCOUNT_EXISTS");
        }
    }

    /// <summary>Name, bank name, linked ledger account and status change; the kind, number and opening balance do not (they make the history).</summary>
    public async Task<CashAccountDto> UpdateAsync(long id, CashAccountUpdate r, CancellationToken ct = default)
    {
        permissions.Ensure(FinancePermissions.CashManage);
        var rv = FinanceInput.RowVersion(r.RowVersion);
        var a = await LoadAsync(id);
        var name = Input.Text(r.AccountName, "accountName", 255);
        var bank = a.Kind == "BANK" ? Input.Text(r.BankName, "bankName", 200) : null;
        var status = Input.OneOf(r.Status ?? a.Status, "status", ["ACTIVE", "INACTIVE"]);
        await CheckGlAccountAsync(r.GlAccountId, a.LegalEntityId);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE fin.CashAccount SET AccountName = @name, BankName = @bank, GlAccountId = @GlAccountId, Status = @status, UpdatedAt = SYSUTCDATETIME(),
                        UpdatedBy = @UserId
                    WHERE Id = @id AND CAST(RowVersion AS bigint) = @rv;
                    """, new { name, bank, r.GlAccountId, status, me.UserId, id, rv }) == 0) throw new ConcurrencyConflictException();
            await audit.WriteAsync("UPDATE", Entity, id, before: new { a.AccountName, a.Status, a.GlAccountId }, after: new { name, status, r.GlAccountId },
                legalEntityId: a.LegalEntityId, ct: ct);
        }, ct: ct);
        return await LoadAsync(id);
    }

    private async Task CheckGlAccountAsync(long? glAccountId, long le)
    {
        if (glAccountId is not { } id) return;
        if (await ScalarAsync<int>("SELECT COUNT(*) FROM gl.Account WHERE Id = @id AND LegalEntityId = @le AND IsPosting = 1 AND IsDeleted = 0;", new { id, le }) == 0)
            throw ValidationException.For("glAccountId", "Tài khoản kế toán phải là tài khoản chi tiết của pháp nhân.");
    }

    // ------------------------------------------------------------------ books and balances

    private sealed record Movement(DateOnly Date, string Kind, long DocumentId, string DocumentNo, string? Description, decimal In, decimal Out, long? ProjectId,
        long CashAccountId);

    /// <summary>Every movement of the accounts of one legal entity up to <paramref name="to"/>.</summary>
    private async Task<List<Movement>> MovementsAsync(long legalEntityId, IReadOnlyCollection<long> accountIds, DateOnly to)
    {
        var ids = accountIds.DefaultIfEmpty(-1).ToArray();
        var list = new List<Movement>();
        var payments = await QueryAsync<(long Id, string PaymentNo, long CashAccountId, DateOnly PaymentDate, decimal Amount, string Status, DateTime? ReversedAt,
            string? Note, string RequestNo, string Purpose, long? ProjectId)>("""
            SELECT p.Id, p.PaymentNo, p.CashAccountId, p.PaymentDate, p.Amount, p.Status, p.ReversedAt, p.Note, r.RequestNo, r.Purpose, p.ProjectId
            FROM fin.Payment p JOIN fin.PaymentRequest r ON r.Id = p.RequestId
            WHERE p.CashAccountId IN @ids AND p.IsDeleted = 0 AND p.PaymentDate <= @to;
            """, new { ids, to });
        foreach (var p in payments)
        {
            list.Add(new Movement(p.PaymentDate, "PAYMENT", p.Id, p.PaymentNo, $"{p.RequestNo} – {p.Purpose}", 0, p.Amount, p.ProjectId, p.CashAccountId));
            if (p.Status == "REVERSED" && p.ReversedAt is { } at && DateOnly.FromDateTime(at.AddHours(7)) is var d && d <= to)
                list.Add(new Movement(d, "PAYMENT_REVERSAL", p.Id, p.PaymentNo, "Đảo phiếu chi", p.Amount, 0, p.ProjectId, p.CashAccountId));
        }
        var matched = (await QueryAsync<(long MatchedId, long CashAccountId)>("""
            SELECT MatchedId, CashAccountId FROM fin.BankStatementLine
            WHERE CashAccountId IN @ids AND MatchStatus = 'MATCHED' AND MatchedKind = 'RECEIPT';
            """, new { ids })).ToDictionary(x => x.MatchedId, x => x.CashAccountId);
        foreach (var r in await receipts.ConfirmedAsync(legalEntityId, null, to))
        {
            var account = r.CashAccountId ?? (matched.TryGetValue(r.Id, out var a) ? a : (long?)null);
            if (account is { } acc && accountIds.Contains(acc))
                list.Add(new Movement(r.ReceivedDate, "RECEIPT", r.Id, r.ReceiptNo, r.BankReference, r.Amount, 0, r.ProjectId, acc));
        }
        return list;
    }

    internal async Task<Dictionary<long, decimal>> BalancesAsync(long legalEntityId, IReadOnlyList<CashAccountDto> accounts, DateOnly asOf)
    {
        var moves = await MovementsAsync(legalEntityId, accounts.Select(a => a.Id).ToList(), asOf);
        return accounts.ToDictionary(a => a.Id, a => a.OpeningBalance
            + moves.Where(m => m.CashAccountId == a.Id && m.Date >= a.OpeningDate).Sum(m => m.In - m.Out));
    }

    public async Task<CashBookDto> BookAsync(long id, DateOnly? from, DateOnly? to, CancellationToken ct = default)
    {
        permissions.Ensure(FinancePermissions.CashView);
        var a = await LoadAsync(id);
        var end = to ?? clock.BusinessToday;
        var start = from ?? new DateOnly(end.Year, end.Month, 1);
        if (start > end) throw ValidationException.For("from", "Từ ngày không sau đến ngày.");
        if (start < a.OpeningDate) start = a.OpeningDate;
        var moves = (await MovementsAsync(a.LegalEntityId, [a.Id], end)).Where(m => m.Date >= a.OpeningDate)
            .OrderBy(m => m.Date).ThenBy(m => m.Kind == "PAYMENT" ? 1 : 0).ThenBy(m => m.DocumentNo, StringComparer.Ordinal).ToList();
        var opening = a.OpeningBalance + moves.Where(m => m.Date < start).Sum(m => m.In - m.Out);
        var running = opening;
        var lines = new List<CashBookLine>();
        foreach (var m in moves.Where(m => m.Date >= start))
        {
            running += m.In - m.Out;
            lines.Add(new CashBookLine(m.Date, m.Kind, m.DocumentId, m.DocumentNo, m.Description, m.In, m.Out, running, m.ProjectId));
        }
        return new CashBookDto(a with { Balance = running }, start, end, opening, lines.Sum(l => l.In), lines.Sum(l => l.Out), running, lines);
    }

    public async Task<CashPositionDto> PositionAsync(DateOnly? asOf, CancellationToken ct = default)
    {
        permissions.Ensure(FinancePermissions.CashView);
        var date = asOf ?? clock.BusinessToday;
        var accounts = (await QueryAsync<CashAccountDto>(Select + " WHERE IsDeleted = 0 AND Status = 'ACTIVE' ORDER BY LegalEntityId, AccountCode;")).ToList();
        var result = new List<CashAccountDto>();
        foreach (var g in accounts.GroupBy(a => a.LegalEntityId))
        {
            var balances = await BalancesAsync(g.Key, g.ToList(), date);
            result.AddRange(g.Select(a => a with { Balance = balances[a.Id] }));
        }
        var cash = result.Where(a => a.Kind == "CASH").Sum(a => a.Balance);
        var bank = result.Where(a => a.Kind == "BANK").Sum(a => a.Balance);
        return new CashPositionDto(date, result, cash, bank, cash + bank);
    }
}

/// <summary><see cref="ICashAccountDirectory"/> for receipts (M12).</summary>
internal sealed class CashAccountDirectory(IDbSession db) : RepositoryBase(db), ICashAccountDirectory
{
    public async Task<bool> IsActiveAsync(long cashAccountId, long legalEntityId, CancellationToken ct = default) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM fin.CashAccount WHERE Id = @cashAccountId AND LegalEntityId = @legalEntityId AND Status = 'ACTIVE' AND IsDeleted = 0;",
            new { cashAccountId, legalEntityId }) > 0;
}

/// <summary>Tenant setting FIN_PAYABLES (ADR-097): 3-way match tolerance and budget check of payment requests. Audited by the setting store.</summary>
public sealed class PayablesSettingsService(IPermissionChecker permissions, ITenantSettings settings)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<PayablesSettingsDto> GetAsync(CancellationToken ct = default)
    {
        if (!permissions.Has(FinancePermissions.PayableView) && !permissions.Has(FinancePermissions.PaymentView)) permissions.Ensure(FinancePermissions.SettingsManage);
        var json = await settings.GetAsync(PayablesSettings.Key, ct);
        var s = PayablesSettings.Read(json);
        return new PayablesSettingsDto(s.MatchTolerancePct, s.MatchToleranceAmount, s.BudgetCheck, json is null);
    }

    public async Task<PayablesSettingsDto> SaveAsync(PayablesSettingsRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(FinancePermissions.SettingsManage);
        var s = new PayablesSettings(r.MatchTolerancePct, r.MatchToleranceAmount is { } a ? decimal.Round(a, 0) : null,
            (r.BudgetCheck ?? "").Trim().ToUpperInvariant());
        if (s.MatchTolerancePct is < 0 or > 100) throw ValidationException.For("matchTolerancePct", "Từ 0 đến 100 (%).");
        if (s.MatchToleranceAmount is < 0) throw ValidationException.For("matchToleranceAmount", "Không âm.");
        if (!PayablesSettings.BudgetChecks.Contains(s.BudgetCheck)) throw ValidationException.For("budgetCheck", "WARN hoặc BLOCK.");
        await settings.SetAsync(PayablesSettings.Key, JsonSerializer.Serialize(s, Json), ct);
        return new PayablesSettingsDto(s.MatchTolerancePct, s.MatchToleranceAmount, s.BudgetCheck, false);
    }
}
