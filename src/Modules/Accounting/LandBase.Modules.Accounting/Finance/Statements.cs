using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using LandBase.Modules.Accounting.Contracts;
using LandBase.Modules.Collection.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.Platform.Rules.AdminUnits;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Accounting.Finance;

public sealed record StatementLineDto(long Id, long StatementId, long CashAccountId, int LineNo, DateOnly TxnDate, string Direction, decimal Amount,
    string? Description, string? Reference, string MatchStatus, string? SuggestedKind, long? SuggestedId, string? MatchedKind, long? MatchedId,
    long? MatchedBy, DateTime? MatchedAt, string? IgnoreReason)
{
    /// <summary>Number of the suggested / matched document (phiếu thu / phiếu chi).</summary>
    public string? DocumentNo { get; init; }
}
public sealed record StatementDto(long Id, long LegalEntityId, string StatementNo, long CashAccountId, string FileName, DateOnly DateFrom, DateOnly DateTo,
    int LineCount, int SkippedCount, decimal TotalIn, decimal TotalOut, decimal? ClosingBalance, long? CreatedBy, DateTime CreatedAt)
{
    public IReadOnlyList<StatementLineDto> Lines { get; init; } = [];
    public int Matched { get; init; }
    public int Suggested { get; init; }
    public int Unmatched { get; init; }
}
public sealed record StatementImportProblem(int Line, string Message);
public sealed record StatementImportResult(StatementDto? Statement, int Imported, int Duplicates, IReadOnlyList<StatementImportProblem> Problems);
public sealed record MatchInput(string? Kind, long? DocumentId);
public sealed record IgnoreInput(string? Reason);
/// <summary>A document that could match a line: same direction, same amount, close in date, not matched yet.</summary>
public sealed record MatchCandidate(string Kind, long Id, string DocumentNo, DateOnly Date, decimal Amount, string? Reference);

/// <summary>
/// Bank statements (ADR-097): a CSV / XLSX exported from the bank is imported for one bank account of the legal entity – no bank API. Columns are
/// recognised by their header (Ngày / Ngày giao dịch, Nội dung / Diễn giải, Số tham chiếu, Ghi có / Tiền vào, Ghi nợ / Tiền ra, or a signed Số tiền,
/// Số dư). A line already imported (same account, date, direction, amount, description, reference and rank in the file) is skipped. For each line
/// the system SUGGESTS one confirmed receipt (money in) or payment of the account (money out) of the same amount within a few days; a person
/// CONFIRMS, picks another, or ignores the line with a reason. A receipt / payment matches one line only.
/// </summary>
public sealed partial class StatementService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IReceiptLedger receipts, IAuditLog audit,
    IClock clock) : RepositoryBase(db)
{
    public const string Entity = "fin.BankStatement";
    public const string LineEntity = "fin.BankStatementLine";
    public const int MaxLines = 5_000;
    /// <summary>Days either side of the line date a document may be dated to be suggested.</summary>
    public const int SuggestDays = 3;
    public static readonly string[] Kinds = ["RECEIPT", "PAYMENT"];

    private static readonly Dictionary<string, string> Columns = new(StringComparer.Ordinal)
    {
        ["ngay"] = "date", ["ngaygiaodich"] = "date", ["ngayhachtoan"] = "date", ["ngaygd"] = "date", ["date"] = "date", ["txndate"] = "date",
        ["transactiondate"] = "date", ["postingdate"] = "date", ["ngayhieuluc"] = "date",
        ["noidung"] = "description", ["diengiai"] = "description", ["mota"] = "description", ["noidunggiaodich"] = "description",
        ["description"] = "description", ["details"] = "description", ["narrative"] = "description",
        ["sothamchieu"] = "reference", ["thamchieu"] = "reference", ["magiaodich"] = "reference", ["soct"] = "reference", ["sochungtu"] = "reference",
        ["reference"] = "reference", ["ref"] = "reference", ["refno"] = "reference", ["transactionid"] = "reference",
        ["ghico"] = "in", ["tienvao"] = "in", ["sotienghico"] = "in", ["phatsinhco"] = "in", ["credit"] = "in", ["co"] = "in",
        ["ghino"] = "out", ["tienra"] = "out", ["sotienghino"] = "out", ["phatsinhno"] = "out", ["debit"] = "out", ["no"] = "out",
        ["sotien"] = "amount", ["amount"] = "amount",
        ["sodu"] = "balance", ["balance"] = "balance", ["sodusaugiaodich"] = "balance",
    };

    internal sealed record Parsed(int Row, DateOnly Date, string Direction, decimal Amount, string? Description, string? Reference, decimal? Balance);

    // ------------------------------------------------------------------ import

    public async Task<StatementImportResult> ImportAsync(long cashAccountId, string fileName, byte[] content, CancellationToken ct = default)
    {
        permissions.Ensure(FinancePermissions.StatementManage);
        var account = await FirstAsync<(long Id, long LegalEntityId, string Kind, string Status)>(
            "SELECT Id, LegalEntityId, Kind, Status FROM fin.CashAccount WHERE Id = @cashAccountId AND IsDeleted = 0;", new { cashAccountId });
        if (account == default) throw new NotFoundException("Tài khoản ngân hàng", cashAccountId);
        FinanceInput.LegalEntity(me, account.LegalEntityId);
        if (account.Kind != "BANK" || account.Status != "ACTIVE")
            throw new BusinessRuleException("FIN_STATEMENT_ACCOUNT", "Chỉ nhập sao kê cho tài khoản ngân hàng đang dùng.");
        var name = Input.Text(Path.GetFileName(fileName ?? ""), "file", 255);
        if (content.Length == 0 || content.LongLength > AdminUnitFile.MaxBytes) throw ValidationException.For("file", "Tệp rỗng hoặc quá 10 MB.");

        List<string[]> table;
        try
        {
            table = Path.GetExtension(name).ToLowerInvariant() switch
            {
                ".csv" or ".txt" => AdminUnitFile.ReadCsv(content),
                ".xlsx" => AdminUnitFile.ReadXlsx(content),
                _ => throw ValidationException.For("file", "Chỉ nhận tệp .csv hoặc .xlsx."),
            };
        }
        catch (Exception e) when (e is not (ValidationException or OutOfMemoryException))
        {
            throw new BusinessRuleException("FILE_UNREADABLE", e is DecoderFallbackException ? "Tệp CSV phải mã hoá UTF-8." : "Không đọc được tệp (hỏng hoặc sai định dạng).");
        }
        var (lines, problems) = Parse(table);
        if (lines.Count == 0)
            return new StatementImportResult(null, 0, 0, problems.Count > 0 ? problems : [new StatementImportProblem(0, "Tệp không có dòng giao dịch.")]);

        // Fingerprint: the same transaction imported twice (overlapping exports) is skipped; identical lines in one file are kept apart by their rank.
        var rank = new Dictionary<string, int>(StringComparer.Ordinal);
        var withPrint = lines.Select(l =>
        {
            var key = $"{l.Date:yyyy-MM-dd}|{l.Direction}|{l.Amount:0}|{AdminUnitFile.Fold(l.Description)}|{FinanceInput.Normalize(l.Reference)}";
            rank[key] = rank.GetValueOrDefault(key) + 1;
            return (Line: l, Print: SHA256.HashData(Encoding.UTF8.GetBytes($"{cashAccountId}|{key}|{rank[key]}")));
        }).ToList();
        var existing = (await QueryAsync<byte[]>("SELECT Fingerprint FROM fin.BankStatementLine WHERE CashAccountId = @cashAccountId;", new { cashAccountId }))
            .Select(Convert.ToHexString).ToHashSet();
        var fresh = withPrint.Where(x => !existing.Contains(Convert.ToHexString(x.Print))).ToList();
        var duplicates = withPrint.Count - fresh.Count;
        if (fresh.Count == 0) return new StatementImportResult(null, 0, duplicates, problems);

        var closing = lines.OrderBy(l => l.Date).ThenBy(l => l.Row).LastOrDefault(l => l.Balance is not null)?.Balance;
        var id = await Db.InTransactionAsync(async () =>
        {
            var no = $"SK{clock.BusinessToday:yyMM}-{await ScalarAsync<long>("SELECT NEXT VALUE FOR fin.DocNo;"):D5}";
            var statementId = await ScalarAsync<long>("""
                INSERT INTO fin.BankStatement (TenantId, LegalEntityId, StatementNo, CashAccountId, FileName, DateFrom, DateTo, LineCount, SkippedCount, TotalIn,
                    TotalOut, ClosingBalance, CreatedBy)
                VALUES (@TenantId, @LegalEntityId, @no, @cashAccountId, @name, @from, @to, @count, @skipped, @totalIn, @totalOut, @closing, @UserId);
                SELECT CAST(SCOPE_IDENTITY() AS bigint);
                """, new
            {
                me.TenantId, account.LegalEntityId, no, cashAccountId, name, from = fresh.Min(x => x.Line.Date), to = fresh.Max(x => x.Line.Date),
                count = fresh.Count, skipped = duplicates + problems.Count, totalIn = fresh.Where(x => x.Line.Direction == "IN").Sum(x => x.Line.Amount),
                totalOut = fresh.Where(x => x.Line.Direction == "OUT").Sum(x => x.Line.Amount), closing, me.UserId,
            });
            var n = 0;
            foreach (var (l, print) in fresh)
                await ExecAsync("""
                    INSERT INTO fin.BankStatementLine (TenantId, StatementId, CashAccountId, [LineNo], TxnDate, Direction, Amount, Description, Reference, Fingerprint, CreatedBy)
                    VALUES (@TenantId, @statementId, @cashAccountId, @lineNo, @Date, @Direction, @Amount, @Description, @Reference, @print, @UserId);
                    """, new { me.TenantId, statementId, cashAccountId, lineNo = ++n, l.Date, l.Direction, l.Amount, l.Description, l.Reference, print, me.UserId });
            await audit.WriteAsync("IMPORT", Entity, statementId, after: new { no, cashAccountId, name, lines = fresh.Count, duplicates, problems = problems.Count },
                legalEntityId: account.LegalEntityId, ct: ct);
            return statementId;
        }, ct: ct);
        await SuggestAsync(id, account.LegalEntityId, ct);
        return new StatementImportResult(await GetAsync(id, ct), fresh.Count, duplicates, problems);
    }

    internal static (List<Parsed> Lines, List<StatementImportProblem> Problems) Parse(IReadOnlyList<string[]> table)
    {
        Dictionary<string, int>? map = null;
        var header = -1;
        for (var i = 0; i < Math.Min(table.Count, 30) && map is null; i++)
        {
            var m = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var c = 0; c < table[i].Length; c++)
                if (Columns.TryGetValue(AdminUnitFile.Fold(table[i][c]), out var col) && !m.ContainsKey(col)) m[col] = c;
            if (m.ContainsKey("date") && (m.ContainsKey("amount") || m.ContainsKey("in") || m.ContainsKey("out"))) { map = m; header = i; }
        }
        if (map is null)
            return ([], [new StatementImportProblem(0, "Không tìm thấy dòng tiêu đề có cột Ngày và Số tiền (hoặc Ghi có / Ghi nợ).")]);
        string? Cell(string[] row, string col) =>
            map.TryGetValue(col, out var idx) && idx < row.Length && !string.IsNullOrWhiteSpace(row[idx]) ? row[idx].Trim() : null;

        var lines = new List<Parsed>();
        var problems = new List<StatementImportProblem>();
        for (var i = header + 1; i < table.Count; i++)
        {
            var r = table[i];
            if (r.All(string.IsNullOrWhiteSpace)) continue;
            var line = i + 1;
            var dateText = Cell(r, "date");
            if (dateText is null) continue;   // totals / footer lines
            if (ParseDate(dateText) is not { } date) { problems.Add(new StatementImportProblem(line, $"Ngày không đọc được: {dateText}")); continue; }
            decimal? credit = ParseMoney(Cell(r, "in")), debit = ParseMoney(Cell(r, "out")), signed = ParseMoney(Cell(r, "amount"));
            string direction; decimal amount;
            if (credit is > 0 && debit is not > 0) (direction, amount) = ("IN", credit.Value);
            else if (debit is > 0 && credit is not > 0) (direction, amount) = ("OUT", debit.Value);
            else if (credit is not > 0 && debit is not > 0 && signed is { } s && s != 0) (direction, amount) = (s > 0 ? "IN" : "OUT", Math.Abs(s));
            else { problems.Add(new StatementImportProblem(line, "Không xác định được số tiền vào / ra.")); continue; }
            amount = decimal.Truncate(amount);
            if (amount <= 0) { problems.Add(new StatementImportProblem(line, "Số tiền phải lớn hơn 0.")); continue; }
            var description = Cell(r, "description");
            var reference = Cell(r, "reference");
            lines.Add(new Parsed(line, date, direction, amount, description is { Length: > 500 } ? description[..500] : description,
                reference is { Length: > 100 } ? reference[..100] : reference, ParseMoney(Cell(r, "balance"))));
            if (lines.Count > MaxLines) return ([], [new StatementImportProblem(0, $"Tệp có quá {MaxLines} dòng giao dịch – tách theo kỳ.")]);
        }
        return (lines, problems);
    }

    private static readonly string[] DateFormats = ["dd/MM/yyyy", "d/M/yyyy", "dd-MM-yyyy", "d-M-yyyy", "dd.MM.yyyy", "yyyy-MM-dd", "yyyy/MM/dd",
        "dd/MM/yyyy HH:mm:ss", "d/M/yyyy HH:mm:ss", "dd/MM/yyyy HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss"];

    internal static DateOnly? ParseDate(string text)
    {
        var t = text.Trim();
        if (DateTime.TryParseExact(t, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return DateOnly.FromDateTime(d);
        // Excel stores dates as serial numbers (OA dates).
        if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var oa) && oa is > 20000 and < 80000)
            return DateOnly.FromDateTime(DateTime.FromOADate(Math.Floor(oa)));
        return null;
    }

    /// <summary>"1.000.000", "1,000,000", "1 000 000", "1000000.00", "-500,000", "(500.000)" → whole đồng; null when empty or unreadable.</summary>
    internal static decimal? ParseMoney(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim().Replace(" ", "").Replace("\u00A0", "").Replace("VND", "", StringComparison.OrdinalIgnoreCase).Replace("đ", "");
        var negative = t.StartsWith('-') || (t.StartsWith('(') && t.EndsWith(')'));
        t = t.Trim('-', '+', '(', ')');
        if (t.Length == 0) return null;
        // A trailing separator followed by 1–2 digits is a decimal part (truncated: money is in whole đồng); other separators group thousands.
        var m = DecimalTail().Match(t);
        if (m.Success) t = t[..m.Index];
        t = t.Replace(".", "").Replace(",", "");
        if (t.Length == 0 || !t.All(char.IsDigit) || t.Length > 15) return null;
        var v = decimal.Parse(t, CultureInfo.InvariantCulture);
        return negative ? -v : v;
    }

    [GeneratedRegex(@"[.,]\d{1,2}$")]
    private static partial Regex DecimalTail();

    // ------------------------------------------------------------------ suggestions and matching

    /// <summary>Suggests a document for each UNMATCHED / SUGGESTED line of the statement: the single best candidate (reference / number found in the
    /// line text first, then the nearest date). Lines with no candidate stay UNMATCHED. Never confirms.</summary>
    private async Task SuggestAsync(long statementId, long legalEntityId, CancellationToken ct)
    {
        var lines = (await QueryAsync<StatementLineDto>(LineSelect + " WHERE l.StatementId = @statementId AND l.MatchStatus IN ('UNMATCHED','SUGGESTED');",
            new { statementId })).ToList();
        if (lines.Count == 0) return;
        var taken = new HashSet<(string, long)>();
        foreach (var l in lines.OrderBy(x => x.LineNo))
        {
            var best = (await CandidatesFor(l, legalEntityId, ct)).Where(c => !taken.Contains((c.Kind, c.Id)))
                .OrderByDescending(c => Mentions(l, c)).ThenBy(c => Math.Abs(c.Date.DayNumber - l.TxnDate.DayNumber)).ThenBy(c => c.Id).FirstOrDefault();
            if (best is null) continue;
            taken.Add((best.Kind, best.Id));
            await ExecAsync("""
                UPDATE fin.BankStatementLine SET MatchStatus = 'SUGGESTED', SuggestedKind = @Kind, SuggestedId = @Id, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @lineId AND MatchStatus IN ('UNMATCHED','SUGGESTED');
                """, new { best.Kind, best.Id, me.UserId, lineId = l.Id });
        }
    }

    private static bool Mentions(StatementLineDto l, MatchCandidate c)
    {
        var text = FinanceInput.Normalize($"{l.Description} {l.Reference}");
        return text.Contains(FinanceInput.Normalize(c.DocumentNo), StringComparison.Ordinal)
            || (c.Reference is { Length: >= 4 } r && text.Contains(FinanceInput.Normalize(r), StringComparison.Ordinal));
    }

    /// <summary>Documents of the same amount and direction, dated within <see cref="SuggestDays"/> days, not matched to another line.</summary>
    private async Task<List<MatchCandidate>> CandidatesFor(StatementLineDto l, long legalEntityId, CancellationToken ct)
    {
        var from = l.TxnDate.AddDays(-SuggestDays);
        var to = l.TxnDate.AddDays(SuggestDays);
        var matched = (await QueryAsync<long>("""
            SELECT MatchedId FROM fin.BankStatementLine WHERE MatchStatus = 'MATCHED' AND MatchedKind = @kind AND Id <> @Id;
            """, new { kind = l.Direction == "IN" ? "RECEIPT" : "PAYMENT", l.Id })).ToHashSet();
        if (l.Direction == "IN")
            return (await receipts.ConfirmedAsync(legalEntityId, from, to, ct))
                .Where(r => r.Amount == l.Amount && r.ReceiptChannel != "CASH" && (r.CashAccountId is null || r.CashAccountId == l.CashAccountId) && !matched.Contains(r.Id))
                .Select(r => new MatchCandidate("RECEIPT", r.Id, r.ReceiptNo, r.ReceivedDate, r.Amount, r.BankReference)).ToList();
        return (await QueryAsync<MatchCandidate>("""
            SELECT 'PAYMENT' AS Kind, Id, PaymentNo AS DocumentNo, PaymentDate AS [Date], Amount, BankReference AS Reference
            FROM fin.Payment
            WHERE CashAccountId = @CashAccountId AND Status = 'PAID' AND IsDeleted = 0 AND Amount = @Amount AND PaymentDate BETWEEN @from AND @to;
            """, new { l.CashAccountId, l.Amount, from, to })).Where(p => !matched.Contains(p.Id)).ToList();
    }

    /// <summary>Candidates a person may pick for a line (the suggestion included).</summary>
    public async Task<IReadOnlyList<MatchCandidate>> CandidatesAsync(long lineId, CancellationToken ct = default)
    {
        permissions.Ensure(FinancePermissions.StatementManage);
        var (line, le) = await LineAsync(lineId);
        return (await CandidatesFor(line, le, ct)).OrderByDescending(c => Mentions(line, c)).ThenBy(c => Math.Abs(c.Date.DayNumber - line.TxnDate.DayNumber)).ToList();
    }

    /// <summary>A person confirms the line is the given receipt / payment (the suggestion or another one): same direction, same amount, same legal
    /// entity (and same account for a payment); the document is matched to no other line.</summary>
    public async Task<StatementLineDto> ConfirmAsync(long lineId, MatchInput r, CancellationToken ct = default)
    {
        permissions.Ensure(FinancePermissions.StatementManage);
        var (line, le) = await LineAsync(lineId);
        if (line.MatchStatus is "MATCHED" or "IGNORED") throw new BusinessRuleException("INVALID_TRANSITION", "Dòng sao kê đã được xử lý – bỏ khớp trước.");
        var kind = r.Kind is null && r.DocumentId is null ? line.SuggestedKind ?? throw ValidationException.For("documentId", "Chọn chứng từ khớp.")
            : Input.OneOf(r.Kind, "kind", Kinds);
        var docId = r.DocumentId ?? line.SuggestedId ?? throw ValidationException.For("documentId", "Chọn chứng từ khớp.");
        if ((kind == "RECEIPT") != (line.Direction == "IN"))
            throw new BusinessRuleException("FIN_MATCH_DIRECTION", "Tiền vào chỉ khớp phiếu thu, tiền ra chỉ khớp phiếu chi.");
        var doc = kind == "RECEIPT"
            ? (await receipts.ByIdsAsync([docId], ct)).Where(x => x.LegalEntityId == le && (x.CashAccountId is null || x.CashAccountId == line.CashAccountId))
                .Select(x => (x.ReceiptNo, x.Amount)).FirstOrDefault()
            : await FirstAsync<(string, decimal)>("""
                SELECT PaymentNo, Amount FROM fin.Payment WHERE Id = @docId AND CashAccountId = @CashAccountId AND Status = 'PAID' AND IsDeleted = 0;
                """, new { docId, line.CashAccountId });
        if (doc == default) throw ValidationException.For("documentId", "Không tìm thấy chứng từ hợp lệ của tài khoản / pháp nhân.");
        if (doc.Item2 != line.Amount) throw new BusinessRuleException("FIN_MATCH_AMOUNT", $"Số tiền chứng từ ({doc.Item2:N0} đ) khác dòng sao kê ({line.Amount:N0} đ).");
        try
        {
            await Db.InTransactionAsync(async () =>
            {
                if (await ExecAsync("""
                        UPDATE fin.BankStatementLine SET MatchStatus = 'MATCHED', MatchedKind = @kind, MatchedId = @docId, MatchedBy = @UserId, MatchedAt = SYSUTCDATETIME(),
                            IgnoreReason = NULL, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                        WHERE Id = @lineId AND MatchStatus IN ('UNMATCHED','SUGGESTED');
                        """, new { kind, docId, me.UserId, lineId }) == 0)
                    throw new ConcurrencyConflictException();
                await audit.WriteAsync("MATCH", LineEntity, lineId, before: new { line.MatchStatus, line.SuggestedKind, line.SuggestedId },
                    after: new { MatchStatus = "MATCHED", kind, docId, DocumentNo = doc.Item1, Suggested = kind == line.SuggestedKind && docId == line.SuggestedId },
                    legalEntityId: le, ct: ct);
            }, ct: ct);
        }
        catch (SqlException e) when (e.Number is 2601 or 2627)
        {
            throw new ConflictException("Chứng từ đã được khớp với một dòng sao kê khác.", "FIN_MATCH_TAKEN");
        }
        return (await LineAsync(lineId)).Line;
    }

    public async Task<StatementLineDto> IgnoreAsync(long lineId, IgnoreInput r, CancellationToken ct = default)
    {
        permissions.Ensure(FinancePermissions.StatementManage);
        var reason = Input.Reason(r.Reason);
        if (reason.Length > 500) throw ValidationException.For("reason", "Tối đa 500 ký tự.");
        var (line, le) = await LineAsync(lineId);
        if (line.MatchStatus is "MATCHED" or "IGNORED") throw new BusinessRuleException("INVALID_TRANSITION", "Dòng sao kê đã được xử lý – bỏ khớp trước.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE fin.BankStatementLine SET MatchStatus = 'IGNORED', IgnoreReason = @reason, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @lineId AND MatchStatus IN ('UNMATCHED','SUGGESTED');
                    """, new { reason, me.UserId, lineId }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("IGNORE", LineEntity, lineId, before: new { line.MatchStatus }, after: new { MatchStatus = "IGNORED", reason }, legalEntityId: le, ct: ct);
        }, ct: ct);
        return (await LineAsync(lineId)).Line;
    }

    /// <summary>MATCHED / IGNORED → UNMATCHED with a reason (a wrong confirmation); suggestions are computed again.</summary>
    public async Task<StatementLineDto> UnmatchAsync(long lineId, IgnoreInput r, CancellationToken ct = default)
    {
        permissions.Ensure(FinancePermissions.StatementManage);
        var reason = Input.Reason(r.Reason);
        var (line, le) = await LineAsync(lineId);
        if (line.MatchStatus is not ("MATCHED" or "IGNORED")) throw new BusinessRuleException("INVALID_TRANSITION", "Dòng sao kê chưa khớp / bỏ qua.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE fin.BankStatementLine SET MatchStatus = 'UNMATCHED', MatchedKind = NULL, MatchedId = NULL, MatchedBy = NULL, MatchedAt = NULL,
                        SuggestedKind = NULL, SuggestedId = NULL, IgnoreReason = NULL, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @lineId AND MatchStatus = @MatchStatus;
                    """, new { me.UserId, lineId, line.MatchStatus }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("UNMATCH", LineEntity, lineId, before: new { line.MatchStatus, line.MatchedKind, line.MatchedId, line.IgnoreReason },
                after: new { MatchStatus = "UNMATCHED", reason }, legalEntityId: le, ct: ct);
        }, ct: ct);
        await SuggestAsync(line.StatementId, le, ct);
        return (await LineAsync(lineId)).Line;
    }

    // ------------------------------------------------------------------ reads

    private const string StatementSelect = """
        SELECT s.Id, s.LegalEntityId, s.StatementNo, s.CashAccountId, s.FileName, s.DateFrom, s.DateTo, s.LineCount, s.SkippedCount, s.TotalIn, s.TotalOut,
               s.ClosingBalance, s.CreatedBy, s.CreatedAt
        FROM fin.BankStatement s
        """;

    private const string LineSelect = """
        SELECT l.Id, l.StatementId, l.CashAccountId, l.[LineNo], l.TxnDate, l.Direction, l.Amount, l.Description, l.Reference, l.MatchStatus, l.SuggestedKind,
               l.SuggestedId, l.MatchedKind, l.MatchedId, l.MatchedBy, l.MatchedAt, l.IgnoreReason
        FROM fin.BankStatementLine l
        """;

    public async Task<IReadOnlyList<StatementDto>> ListAsync(long? cashAccountId, CancellationToken ct = default)
    {
        permissions.Ensure(FinancePermissions.CashView);
        var list = (await QueryAsync<StatementDto>(StatementSelect + """
             WHERE s.IsDeleted = 0 AND (@cashAccountId IS NULL OR s.CashAccountId = @cashAccountId)
             ORDER BY s.Id DESC OFFSET 0 ROWS FETCH NEXT 200 ROWS ONLY;
            """, new { cashAccountId })).ToList();
        var counts = (await QueryAsync<(long StatementId, string MatchStatus, int N)>("""
            SELECT StatementId, MatchStatus, COUNT(*) AS N FROM fin.BankStatementLine WHERE StatementId IN @ids GROUP BY StatementId, MatchStatus;
            """, new { ids = list.Select(s => s.Id).DefaultIfEmpty(-1).ToArray() })).ToList();
        int Count(long id, string st) => counts.Where(c => c.StatementId == id && c.MatchStatus == st).Sum(c => c.N);
        return list.Select(s => s with { Matched = Count(s.Id, "MATCHED"), Suggested = Count(s.Id, "SUGGESTED"), Unmatched = Count(s.Id, "UNMATCHED") }).ToList();
    }

    public async Task<StatementDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(FinancePermissions.CashView);
        var s = await FirstAsync<StatementDto>(StatementSelect + " WHERE s.Id = @id AND s.IsDeleted = 0;", new { id }) ?? throw new NotFoundException("Sao kê", id);
        var lines = (await QueryAsync<StatementLineDto>(LineSelect + " WHERE l.StatementId = @id ORDER BY l.[LineNo];", new { id })).ToList();
        lines = await WithNumbersAsync(lines, ct);
        return s with
        {
            Lines = lines, Matched = lines.Count(l => l.MatchStatus == "MATCHED"), Suggested = lines.Count(l => l.MatchStatus == "SUGGESTED"),
            Unmatched = lines.Count(l => l.MatchStatus == "UNMATCHED"),
        };
    }

    private async Task<List<StatementLineDto>> WithNumbersAsync(List<StatementLineDto> lines, CancellationToken ct)
    {
        var refs = lines.Select(l => l.MatchStatus == "MATCHED" ? (l.MatchedKind, l.MatchedId) : (l.SuggestedKind, l.SuggestedId)).Where(x => x.Item2 is not null).ToList();
        var receiptIds = refs.Where(x => x.Item1 == "RECEIPT").Select(x => x.Item2!.Value).Distinct().ToList();
        var paymentIds = refs.Where(x => x.Item1 == "PAYMENT").Select(x => x.Item2!.Value).Distinct().ToArray();
        var receiptNos = receiptIds.Count == 0 ? new Dictionary<long, string>()
            : (await receipts.ByIdsAsync(receiptIds, ct)).ToDictionary(x => x.Id, x => x.ReceiptNo);
        var paymentNos = paymentIds.Length == 0 ? new Dictionary<long, string>()
            : (await QueryAsync<(long Id, string No)>("SELECT Id, PaymentNo FROM fin.Payment WHERE Id IN @paymentIds;", new { paymentIds })).ToDictionary(x => x.Id, x => x.No);
        return lines.Select(l =>
        {
            var (kind, docId) = l.MatchStatus == "MATCHED" ? (l.MatchedKind, l.MatchedId) : (l.SuggestedKind, l.SuggestedId);
            var no = docId is not { } d ? null : kind == "RECEIPT" ? receiptNos.GetValueOrDefault(d) : paymentNos.GetValueOrDefault(d);
            return l with { DocumentNo = no };
        }).ToList();
    }

    private async Task<(StatementLineDto Line, long LegalEntityId)> LineAsync(long lineId)
    {
        var line = await FirstAsync<StatementLineDto>(LineSelect + " WHERE l.Id = @lineId;", new { lineId }) ?? throw new NotFoundException("Dòng sao kê", lineId);
        var le = await ScalarAsync<long?>("SELECT LegalEntityId FROM fin.BankStatement WHERE Id = @StatementId AND IsDeleted = 0;", new { line.StatementId })
            ?? throw new NotFoundException("Dòng sao kê", lineId);
        FinanceInput.LegalEntity(me, le);
        var withNo = await WithNumbersAsync([line], CancellationToken.None);
        return (withNo[0], le);
    }
}
