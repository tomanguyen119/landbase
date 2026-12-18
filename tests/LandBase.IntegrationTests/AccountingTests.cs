using System.Net;

namespace LandBase.IntegrationTests;

/// <summary>
/// Sprint 23 end-to-end (M17 slice 1, ADR-030): accounts declared by the company, monthly periods, manual entries prepared by one person and
/// posted by a second one (step-up), returned with a reason, never changed once posted, corrected by a reversal; trial balance of posted entries;
/// a locked period takes no entry.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class AccountingTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private ApiFactory Api => db.Api;
    private static readonly HttpStatusCode Created = HttpStatusCode.Created, Ok = HttpStatusCode.OK;
    private static string Rv(ApiUser.Result r) => r.Data.GetProperty("rowVersion").GetString()!;

    private async Task<ApiUser> UserAsync(TenantScenario t, string name, params string[] permissions)
    {
        var role = (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/roles", new { code = name.ToUpperInvariant(), name, permissions }), Created)).Id;
        var id = await TenantScenario.CreateUser(t.Admin, name, t.LegalEntityId);
        await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{id}/role-assignments",
            new { roleId = role, scope = new { v = 1, legalEntityIds = new[] { t.LegalEntityId } } }), Created);
        await t.ApproveAllPendingAsync(t.Admin2);
        var u = await t.SignInAsync(Api, name);
        u.LegalEntityHeader = t.LegalEntityId.ToString();
        return u;
    }

    [SkippableFact]
    public async Task Manual_entries_are_posted_by_a_second_person_and_corrected_only_by_reversal()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var acc = await UserAsync(t, "glacc", "gl.account.view", "gl.account.manage", "gl.period.manage", "gl.journal.view", "gl.journal.create");
        var chief = await UserAsync(t, "glchief", "gl.account.view", "gl.journal.view", "gl.journal.post", "gl.period.lock");
        var both = await UserAsync(t, "glboth", "gl.account.view", "gl.journal.view", "gl.journal.create", "gl.journal.post");
        var viewer = await UserAsync(t, "glview", "gl.journal.view");
        await chief.StepUp(TenantScenario.NewPassword);
        await both.StepUp(TenantScenario.NewPassword);

        // ------------------------------------------------------------------ chart of accounts (declared by the company)
        Assert.Equal("FORBIDDEN", (await viewer.Post("/api/v1/gl/accounts", new { accountCode = "112", accountName = "Tiền gửi", accountType = "ASSET", normalBalance = "DEBIT" })).ErrorCode);
        var bank = await TenantScenario.Ok(acc.Post("/api/v1/gl/accounts", new { accountCode = "112", accountName = "Tiền gửi ngân hàng", accountType = "ASSET",
            normalBalance = "DEBIT", isPosting = false }), Created);
        var bankVnd = await TenantScenario.Ok(acc.Post("/api/v1/gl/accounts", new { accountCode = "1121", accountName = "Tiền gửi VND", parentAccountId = bank.Id,
            accountType = "ASSET", normalBalance = "DEBIT" }), Created);
        var advance = await TenantScenario.Ok(acc.Post("/api/v1/gl/accounts", new { accountCode = "131", accountName = "Phải thu khách hàng",
            accountType = "ASSET", normalBalance = "DEBIT" }), Created);
        Assert.Equal(HttpStatusCode.Conflict,
            (await acc.Post("/api/v1/gl/accounts", new { accountCode = "1121", accountName = "Trùng", accountType = "ASSET", normalBalance = "DEBIT" })).Status);
        Assert.Equal("VALIDATION_ERROR", (await acc.Post("/api/v1/gl/accounts", new { accountCode = "1122", accountName = "Con của chi tiết",
            parentAccountId = bankVnd.Id, accountType = "ASSET", normalBalance = "DEBIT" })).ErrorCode);

        // ------------------------------------------------------------------ period
        var month = DateTime.UtcNow.AddHours(7);
        var today = month.ToString("yyyy-MM-dd");
        var period = await TenantScenario.Ok(acc.Post("/api/v1/gl/periods", new { periodCode = month.ToString("yyyy-MM") }), Created);
        Assert.Equal("OPEN", period.Data.GetProperty("status").GetString());
        Assert.NotEqual(HttpStatusCode.Created, (await acc.Post("/api/v1/gl/periods", new { periodCode = month.ToString("yyyy-MM") })).Status);
        Assert.Equal("GL_PERIOD_CLOSED", (await acc.Post("/api/v1/gl/entries", new { entryDate = month.AddYears(-3).ToString("yyyy-MM-dd"), description = "x",
            lines = Array.Empty<object>() })).ErrorCode);

        // ------------------------------------------------------------------ prepare: lines on posting accounts only, unbalanced cannot be submitted
        object Line(long account, decimal debit, decimal credit) => new { accountId = account, debit, credit, description = (string?)null, projectId = (long?)null };
        Assert.Equal("VALIDATION_ERROR", (await acc.Post("/api/v1/gl/entries", new { entryDate = today, description = "Thu tiền",
            lines = new[] { Line(bank.Id, 1_000_000, 0), Line(advance.Id, 0, 1_000_000) } })).ErrorCode);   // 112 is a summary account
        Assert.Equal("VALIDATION_ERROR", (await acc.Post("/api/v1/gl/entries", new { entryDate = today, description = "Hai bên",
            lines = new[] { Line(bankVnd.Id, 5, 5) } })).ErrorCode);
        var e = await TenantScenario.Ok(acc.Post("/api/v1/gl/entries", new { entryDate = today, description = "Khách trả tiền",
            lines = new[] { Line(bankVnd.Id, 1_000_000, 0), Line(advance.Id, 0, 900_000) } }), Created);
        Assert.Equal("DRAFT", e.Data.GetProperty("status").GetString());
        Assert.Equal("GL_ENTRY_UNBALANCED", (await acc.Post($"/api/v1/gl/entries/{e.Id}/submit", new { rowVersion = Rv(e) })).ErrorCode);
        e = await TenantScenario.Ok(acc.Put($"/api/v1/gl/entries/{e.Id}", new { entryDate = today, description = "Khách trả tiền",
            lines = new[] { Line(bankVnd.Id, 1_000_000, 0), Line(advance.Id, 0, 1_000_000) }, rowVersion = Rv(e) }), Ok);
        e = await TenantScenario.Ok(acc.Post($"/api/v1/gl/entries/{e.Id}/submit", new { rowVersion = Rv(e) }), Ok);
        Assert.Equal("SUBMITTED", e.Data.GetProperty("status").GetString());

        // ------------------------------------------------------------------ post: preparer cannot; poster returns with a reason, then posts
        Assert.Equal("FORBIDDEN", (await acc.Post($"/api/v1/gl/entries/{e.Id}/post", new { rowVersion = Rv(e) })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await chief.Post($"/api/v1/gl/entries/{e.Id}/return", new { rowVersion = Rv(e) })).ErrorCode);
        e = await TenantScenario.Ok(chief.Post($"/api/v1/gl/entries/{e.Id}/return", new { rowVersion = Rv(e), reason = "Bổ sung diễn giải số sao kê" }), Ok);
        Assert.Equal("DRAFT", e.Data.GetProperty("status").GetString());
        e = await TenantScenario.Ok(acc.Post($"/api/v1/gl/entries/{e.Id}/submit", new { rowVersion = Rv(e) }), Ok);
        e = await TenantScenario.Ok(chief.Post($"/api/v1/gl/entries/{e.Id}/post", new { rowVersion = Rv(e) }), Ok);
        Assert.Equal("POSTED", e.Data.GetProperty("status").GetString());
        Assert.Equal("GL_ENTRY_LOCKED", (await acc.Put($"/api/v1/gl/entries/{e.Id}", new { entryDate = today, description = "Sửa",
            lines = new[] { Line(bankVnd.Id, 1, 0), Line(advance.Id, 0, 1) }, rowVersion = Rv(e) })).ErrorCode);
        Assert.Equal("INVALID_TRANSITION", (await acc.Post($"/api/v1/gl/entries/{e.Id}/cancel", new { rowVersion = Rv(e), reason = "Hủy bút toán" })).ErrorCode);

        // Holding both permissions does not allow posting one's own entry.
        var own = await TenantScenario.Ok(both.Post("/api/v1/gl/entries", new { entryDate = today, description = "Tự lập",
            lines = new[] { Line(bankVnd.Id, 10_000, 0), Line(advance.Id, 0, 10_000) } }), Created);
        own = await TenantScenario.Ok(both.Post($"/api/v1/gl/entries/{own.Id}/submit", new { rowVersion = Rv(own) }), Ok);
        Assert.Equal("GL_SELF_POST", (await both.Post($"/api/v1/gl/entries/{own.Id}/post", new { rowVersion = Rv(own) })).ErrorCode);
        own = await TenantScenario.Ok(both.Post($"/api/v1/gl/entries/{own.Id}/cancel", new { rowVersion = Rv(own), reason = "Không dùng nữa" }), Ok);
        Assert.Equal("CANCELLED", own.Data.GetProperty("status").GetString());

        // Type of a used account is fixed.
        var a = await TenantScenario.Ok(acc.Get("/api/v1/gl/accounts?q=1121"), Ok);
        var used = a.Data.EnumerateArray().Single();
        Assert.True(used.GetProperty("used").GetBoolean());
        Assert.Equal("GL_ACCOUNT_USED", (await acc.Put($"/api/v1/gl/accounts/{bankVnd.Id}", new { accountName = "Tiền gửi VND", parentAccountId = bank.Id,
            accountType = "LIABILITY", normalBalance = "CREDIT", rowVersion = used.GetProperty("rowVersion").GetString() })).ErrorCode);

        // ------------------------------------------------------------------ trial balance of posted entries
        async Task<(decimal D, decimal C, bool Balanced, decimal Bank)> TbAsync()
        {
            var tb = (await TenantScenario.Ok(viewer.Get($"/api/v1/gl/trial-balance?from={month:yyyy-MM}-01&to={today}"), Ok)).Data;
            var bankRow = tb.GetProperty("rows").EnumerateArray().First(r => r.GetProperty("accountCode").GetString() == "1121");
            return (tb.GetProperty("totalPeriodDebit").GetDecimal(), tb.GetProperty("totalPeriodCredit").GetDecimal(), tb.GetProperty("balanced").GetBoolean(),
                bankRow.GetProperty("closingDebit").GetDecimal());
        }
        Assert.Equal((1_000_000m, 1_000_000m, true, 1_000_000m), await TbAsync());

        // ------------------------------------------------------------------ correction by reversal, same two-person flow
        var rev = await TenantScenario.Ok(acc.Post($"/api/v1/gl/entries/{e.Id}/reverse", new { entryDate = today }), Created);
        Assert.Equal(("REVERSAL", e.Id), (rev.Data.GetProperty("sourceType").GetString(), rev.Data.GetProperty("reversalOfEntryId").GetInt64()));
        Assert.Equal(1_000_000m, rev.Data.GetProperty("lines")[0].GetProperty("credit").GetDecimal());
        Assert.NotEqual(HttpStatusCode.Created, (await acc.Post($"/api/v1/gl/entries/{e.Id}/reverse", new { entryDate = today })).Status);
        rev = await TenantScenario.Ok(acc.Post($"/api/v1/gl/entries/{rev.Id}/submit", new { rowVersion = Rv(rev) }), Ok);
        await TenantScenario.Ok(chief.Post($"/api/v1/gl/entries/{rev.Id}/post", new { rowVersion = Rv(rev) }), Ok);
        Assert.Equal((2_000_000m, 2_000_000m, true, 0m), await TbAsync());
        var original = await TenantScenario.Ok(viewer.Get($"/api/v1/gl/entries/{e.Id}"), Ok);
        Assert.Equal(rev.Id, original.Data.GetProperty("reversedByEntryId").GetInt64());

        // ------------------------------------------------------------------ lock: no pending entries, then nothing more in the period
        var pending = await TenantScenario.Ok(acc.Post("/api/v1/gl/entries", new { entryDate = today, description = "Chờ ghi sổ",
            lines = new[] { Line(bankVnd.Id, 5_000, 0), Line(advance.Id, 0, 5_000) } }), Created);
        pending = await TenantScenario.Ok(acc.Post($"/api/v1/gl/entries/{pending.Id}/submit", new { rowVersion = Rv(pending) }), Ok);
        var periodRv = Rv(period);
        Assert.Equal("FORBIDDEN", (await acc.Post($"/api/v1/gl/periods/{period.Id}/lock", new { rowVersion = periodRv })).ErrorCode);
        Assert.Equal("GL_PERIOD_PENDING", (await chief.Post($"/api/v1/gl/periods/{period.Id}/lock", new { rowVersion = periodRv })).ErrorCode);
        await TenantScenario.Ok(chief.Post($"/api/v1/gl/entries/{pending.Id}/return", new { rowVersion = Rv(pending), reason = "Để sang kỳ sau" }), Ok);
        var locked = await TenantScenario.Ok(chief.Post($"/api/v1/gl/periods/{period.Id}/lock", new { rowVersion = periodRv }), Ok);
        Assert.Equal("LOCKED", locked.Data.GetProperty("status").GetString());
        Assert.Equal("GL_PERIOD_CLOSED", (await acc.Post("/api/v1/gl/entries", new { entryDate = today, description = "Sau khóa",
            lines = new[] { Line(bankVnd.Id, 1, 0), Line(advance.Id, 0, 1) } })).ErrorCode);
        var list = await TenantScenario.Ok(viewer.Get("/api/v1/gl/entries?status=POSTED"), Ok);
        Assert.Equal(2, list.Data.GetProperty("total").GetInt64());
    }
}
