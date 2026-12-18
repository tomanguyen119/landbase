using System.Net;
using Dapper;
using LandBase.Platform.Abstractions;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace LandBase.IntegrationTests;

/// <summary>
/// ADR-091 end-to-end: no formula exists until a tenant configures one; versions go DRAFT → PENDING → APPROVED through workflow FORMULA_VERSION with
/// four eyes; approved versions are frozen (service + trigger); the engine picks the version by effective date; a nested FORMULA() call; the
/// snapshot stays reproducible after a new version is approved; simulator, comparison, edge cases, rollback, expiry, samples only as drafts;
/// permissions (403 / step-up) and tenant isolation.
/// </summary>
[Collection(SqlCollection.Name)]
public sealed class FormulaEngineTests(SqlFixture db)
{
    private const string Skip_ = $"{SqlFixture.EnvVar} not set";
    private ApiFactory Api => db.Api;
    private static readonly HttpStatusCode Created = HttpStatusCode.Created, Ok = HttpStatusCode.OK;
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd");

    private async Task<long> RoleAsync(TenantScenario t, string code, params string[] permissions) =>
        (await TenantScenario.Ok(t.Admin.Post("/api/v1/core/roles", new { code, name = code, permissions }), Created)).Id;

    private async Task<(ApiUser User, long Id)> UserAsync(TenantScenario t, string name, long? roleId, bool stepUp = true)
    {
        var id = await TenantScenario.CreateUser(t.Admin, name, t.LegalEntityId);
        if (roleId is { } r)
        {
            await TenantScenario.Ok(t.Admin.Post($"/api/v1/core/users/{id}/role-assignments", new { roleId = r, scope = new { v = 1, all = true } }), Created);
            await t.ApproveAllPendingAsync(t.Admin2);
        }
        var u = await t.SignInAsync(Api, name);
        u.LegalEntityHeader = t.LegalEntityId.ToString();
        if (stepUp) await u.StepUp(TenantScenario.NewPassword);
        return (u, id);
    }

    private async Task<long> TenantIdAsync(TenantScenario t)
    {
        await using var c = new SqlConnection(db.AdminDbConnectionString);
        return await c.ExecuteScalarAsync<long>("SELECT Id FROM core.Tenant WHERE TenantCode = @Code", new { t.Code });
    }

    /// <summary>What a module does: call IFormulaEngine inside its own transaction, as the signed-in user.</summary>
    private async Task<FormulaResult> EngineAsync(long tenantId, long userId, long le, FormulaEvaluationRequest request)
    {
        await using var scope = Api.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ScopedDataContextAccessor>().Set(DataContext.ForUser(tenantId, userId, [le], "test-formula"));
        var session = scope.ServiceProvider.GetRequiredService<IDbSession>();
        var engine = scope.ServiceProvider.GetRequiredService<IFormulaEngine>();
        return await session.InTransactionAsync(() => engine.EvaluateAsync(request));
    }

    private static Dictionary<string, object?> Inputs(decimal giaBan, decimal giaDat, decimal? thueSuat) =>
        new() { ["GIA_BAN"] = giaBan, ["GIA_DAT"] = giaDat, ["THUE_SUAT"] = thueSuat };

    private static string Status(ApiUser.Result r) => r.Data.GetProperty("status").GetString()!;
    private static string Rv(ApiUser.Result r) => r.Data.GetProperty("rowVersion").GetString()!;

    [SkippableFact]
    public async Task Formula_versions_are_approved_by_a_second_person_frozen_selected_by_date_and_snapshots_stay_reproducible()
    {
        Skip.IfNot(db.Available, Skip_);
        var t = await TenantScenario.CreateAsync(db, Api);
        var tenantId = await TenantIdAsync(t);
        var le = t.LegalEntityId;
        var authorRole = await RoleAsync(t, "FML_AUTHOR", "core.formula.view", "core.formula.manage", "core.formula.simulate");
        var approverRole = await RoleAsync(t, "FML_APPROVER", "core.formula.view", "core.formula.manage", "core.formula.simulate", "core.formula.approve");
        var viewerRole = await RoleAsync(t, "FML_VIEWER", "core.formula.view");
        await TenantScenario.Ok(t.Admin.Post("/api/v1/wf/definitions", new { workflowCode = "FORMULA", workflowName = "Duyệt công thức tính",
            documentType = "FORMULA_VERSION", priority = 0,
            steps = new[] { new { stepNo = 1, stepName = "Kế toán trưởng", approvalMode = "ANY", approverType = "ROLE", approverRoleId = approverRole } } }), Created);
        var (author, authorId) = await UserAsync(t, "fauthor", authorRole);
        var (approver1, _) = await UserAsync(t, "fapprover1", approverRole);
        var (approver2, _) = await UserAsync(t, "fapprover2", approverRole);
        var (viewer, _) = await UserAsync(t, "fviewer", viewerRole);
        var (nobody, _) = await UserAsync(t, "fnobody", null);
        var (lateAuthor, _) = await UserAsync(t, "fauthor2", authorRole, stepUp: false);

        // ------------------------------------------------------------------ permissions; nothing seeded
        Assert.Equal("FORBIDDEN", (await nobody.Get("/api/v1/core/formulas")).ErrorCode);
        Assert.Empty((await TenantScenario.Ok(viewer.Get("/api/v1/core/formulas"), Ok)).Data.EnumerateArray());
        Assert.Empty((await TenantScenario.Ok(viewer.Get("/api/v1/core/formulas/variables"), Ok)).Data.EnumerateArray());
        var catalog = await TenantScenario.Ok(viewer.Get("/api/v1/core/formulas/catalog"), Ok);
        Assert.Contains(catalog.Data.GetProperty("groups").EnumerateArray(), g => g.GetProperty("code").GetString() == "PRICE_BY_PAYMENT_METHOD");
        Assert.Contains(catalog.Data.GetProperty("systemFields").EnumerateArray(), f => f.GetProperty("key").GetString() == "PROPERTY.LIST_PRICE_EX_VAT");
        Assert.Contains(catalog.Data.GetProperty("systemFields").EnumerateArray(), f => f.GetProperty("key").GetString() == "PAYMENT_PLAN.PLAN_TYPE");
        var variable = new { code = "GIA_BAN", name = "Giá bán chưa thuế", dataType = "DECIMAL", unit = "VND" };
        Assert.Equal("FORBIDDEN", (await viewer.Post("/api/v1/core/formulas/variables", variable)).ErrorCode);
        Assert.Equal("STEP_UP_REQUIRED", (await lateAuthor.Post("/api/v1/core/formulas/variables", variable)).ErrorCode);
        Assert.Equal("FORBIDDEN", (await viewer.Post("/api/v1/core/formulas/simulate", new { draft = new { expression = "1 + 1" } })).ErrorCode);
        var notConfigured = await Assert.ThrowsAsync<BusinessRuleException>(() =>
            EngineAsync(tenantId, authorId, le, new("VAT_TEST", Today, Inputs(1, 1, 1))));
        Assert.Equal("FORMULA_NOT_CONFIGURED", notConfigured.Code);

        // ------------------------------------------------------------------ dictionary and formulas
        await TenantScenario.Ok(author.Post("/api/v1/core/formulas/variables", variable), Created);
        await TenantScenario.Ok(author.Post("/api/v1/core/formulas/variables", new { code = "GIA_DAT", name = "Giá đất theo hồ sơ", dataType = "DECIMAL",
            unit = "VND" }), Created);
        var thue = await TenantScenario.Ok(author.Post("/api/v1/core/formulas/variables", new { code = "THUE_SUAT", name = "Thuế suất", dataType = "DECIMAL",
            isRequired = true }), Created);
        Assert.Equal("FORMULA_VARIABLE_EXISTS", (await author.Post("/api/v1/core/formulas/variables", variable)).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await author.Post("/api/v1/core/formulas/variables", new { code = "IF", name = "x", dataType = "DECIMAL" })).ErrorCode);
        Assert.Equal("VALIDATION_ERROR", (await author.Post("/api/v1/core/formulas/variables", new { code = "DT", name = "x", dataType = "DECIMAL",
            sourceType = "SYSTEM", systemFieldKey = "SELECT * FROM core.AppUser" })).ErrorCode);
        Assert.Equal("FORMULA_VARIABLE_TYPE_FIXED", (await author.Put($"/api/v1/core/formulas/variables/{thue.Id}", new { name = "Thuế suất",
            dataType = "STRING", rowVersion = Rv(thue) })).ErrorCode);

        var dedId = (await TenantScenario.Ok(author.Post("/api/v1/core/formulas", new { code = "GIA_DAT_DUOC_TRU", name = "Giá đất được trừ",
            groupCode = "DEDUCTION_EXEMPTION", resultType = "DECIMAL", unit = "VND" }), Created)).Id;
        var vatId = (await TenantScenario.Ok(author.Post("/api/v1/core/formulas", new { code = "VAT_TEST", name = "Thuế GTGT (thử)", groupCode = "VAT",
            resultType = "DECIMAL", unit = "VND" }), Created)).Id;
        Assert.Equal("FORMULA_CODE_EXISTS", (await author.Post("/api/v1/core/formulas", new { code = "VAT_TEST", name = "x", groupCode = "VAT",
            resultType = "DECIMAL" })).ErrorCode);

        // syntax check with positions; invalid drafts are refused
        var check = await TenantScenario.Ok(author.Post("/api/v1/core/formulas/validate", new { expression = "GIA_BAN * XYZ", resultType = "DECIMAL" }), Ok);
        Assert.False(check.Data.GetProperty("ok").GetBoolean());
        var err = check.Data.GetProperty("expressionErrors")[0];
        Assert.Equal(("FORMULA_UNDECLARED_VARIABLE", 10), (err.GetProperty("code").GetString(), err.GetProperty("position").GetInt32()));
        Assert.Equal("VALIDATION_ERROR", (await author.Post($"/api/v1/core/formulas/{vatId}/versions", new { expression = "GIA_BAN * (", effectiveFrom = D(Today) })).ErrorCode);

        var from = Today.AddDays(-30);
        var ded1 = await TenantScenario.Ok(author.Post($"/api/v1/core/formulas/{dedId}/versions", new { expression = "GIA_DAT", resultDecimals = -3,
            effectiveFrom = D(from), legalBasis = "Điều 8 Nghị định 181/2025/NĐ-CP – theo hồ sơ thực tế (test)" }), Created);
        var vat1 = await TenantScenario.Ok(author.Post($"/api/v1/core/formulas/{vatId}/versions", new { expression = "(GIA_BAN - FORMULA(\"GIA_DAT_DUOC_TRU\")) * THUE_SUAT",
            effectiveFrom = D(from) }), Created);
        Assert.Equal(("DRAFT", 1), (Status(vat1), vat1.Data.GetProperty("versionNo").GetInt32()));
        Assert.Equal(["GIA_DAT_DUOC_TRU"], vat1.Data.GetProperty("references").EnumerateArray().Select(x => x.GetString()).ToArray());

        // a reference cycle is refused at save
        var cycId = (await TenantScenario.Ok(author.Post("/api/v1/core/formulas", new { code = "CYC_A", name = "Vòng", groupCode = "OTHER", resultType = "DECIMAL" }), Created)).Id;
        await TenantScenario.Ok(author.Post($"/api/v1/core/formulas/{cycId}/versions", new { expression = "FORMULA(\"VAT_TEST\")", effectiveFrom = D(from) }), Created);
        Assert.Equal("FORMULA_CYCLE", (await author.Post($"/api/v1/core/formulas/{dedId}/versions", new { expression = "FORMULA(\"CYC_A\")",
            effectiveFrom = D(from) })).ErrorCode);

        // a draft can be simulated, but a nested call only uses approved versions
        var inputs = new { GIA_BAN = 3_000_000_000m, GIA_DAT = 600_000_123m, THUE_SUAT = 0.1m };
        var sim0 = await TenantScenario.Ok(author.Post("/api/v1/core/formulas/simulate", new { versionId = vat1.Id, inputs }), Ok);
        Assert.Equal((false, "FORMULA_NOT_CONFIGURED"), (sim0.Data.GetProperty("ok").GetBoolean(), sim0.Data.GetProperty("errorCode").GetString()));

        // ------------------------------------------------------------------ four eyes
        Assert.Equal("PENDING", Status(await TenantScenario.Ok(author.Post($"/api/v1/core/formulas/versions/{ded1.Id}/submit"), Ok)));
        Assert.Equal("FORBIDDEN", (await author.Post($"/api/v1/core/formulas/versions/{ded1.Id}/approve")).ErrorCode);
        Assert.Equal("FORMULA_VERSION_IMMUTABLE", (await author.Put($"/api/v1/core/formulas/versions/{ded1.Id}", new { expression = "GIA_DAT * 2",
            effectiveFrom = D(from), rowVersion = Rv(ded1) })).ErrorCode);
        Assert.Equal("APPROVED", Status(await TenantScenario.Ok(approver1.Post($"/api/v1/core/formulas/versions/{ded1.Id}/approve"), Ok)));

        // the approver's own draft: excluded from approving it
        var ownId = (await TenantScenario.Ok(approver1.Post("/api/v1/core/formulas", new { code = "PHI_TEST", name = "Phí", groupCode = "FEES_CHARGES",
            resultType = "DECIMAL" }), Created)).Id;
        var own = await TenantScenario.Ok(approver1.Post($"/api/v1/core/formulas/{ownId}/versions", new { expression = "GIA_BAN * 0.5%", effectiveFrom = D(from) }), Created);
        await TenantScenario.Ok(approver1.Post($"/api/v1/core/formulas/versions/{own.Id}/submit"), Ok);
        Assert.Equal("SELF_APPROVAL_FORBIDDEN", (await approver1.Post($"/api/v1/core/formulas/versions/{own.Id}/approve")).ErrorCode);
        Assert.Equal("DRAFT", Status(await TenantScenario.Ok(approver2.Post($"/api/v1/core/formulas/versions/{own.Id}/reject", new { reason = "Thiếu căn cứ" }), Ok)));

        // simulator with the step trace; missing required input
        var sim = await TenantScenario.Ok(author.Post("/api/v1/core/formulas/simulate", new { versionId = vat1.Id, inputs }), Ok);
        Assert.True(sim.Data.GetProperty("ok").GetBoolean(), sim.ToString());
        Assert.Equal("240000000.0", sim.Data.GetProperty("value").GetString());
        Assert.Contains(sim.Data.GetProperty("trace").EnumerateArray(), s => s.GetProperty("kind").GetString() == "FORMULA"
            && s.GetProperty("value").GetString() == "600000000");
        Assert.Equal("INPUT", sim.Data.GetProperty("inputs").GetProperty("THUE_SUAT").GetProperty("origin").GetString());
        var missing = await TenantScenario.Ok(author.Post("/api/v1/core/formulas/simulate", new { versionId = vat1.Id,
            inputs = new { GIA_BAN = 1m, GIA_DAT = 1m } }), Ok);
        Assert.Equal("FORMULA_INPUT_MISSING", missing.Data.GetProperty("errorCode").GetString());
        var divZero = await TenantScenario.Ok(author.Post("/api/v1/core/formulas/simulate", new { draft = new { expression = "GIA_BAN / (GIA_DAT - GIA_DAT)" },
            inputs }), Ok);
        Assert.Equal("FORMULA_DIVIDE_BY_ZERO", divZero.Data.GetProperty("errorCode").GetString());

        await TenantScenario.Ok(author.Post($"/api/v1/core/formulas/versions/{vat1.Id}/submit"), Ok);
        Assert.Equal("APPROVED", Status(await TenantScenario.Ok(approver2.Post($"/api/v1/core/formulas/versions/{vat1.Id}/approve"), Ok)));
        await db.AsTenantAdminAsync(tenantId, [le], async c =>   // frozen below the application
            await Assert.ThrowsAnyAsync<SqlException>(() => c.ExecuteAsync("UPDATE core.FormulaVersion SET Expression = N'1' WHERE Id = @Id", new { vat1.Id })));

        // ------------------------------------------------------------------ engine: snapshot used by a document
        var r1 = await EngineAsync(tenantId, authorId, le, new("vat_test", Today, Inputs(3_000_000_000m, 600_000_123m, 0.1m),
            SourceType: "test.Quotation", SourceId: 42));
        Assert.Equal((240_000_000m, 1), (r1.DecimalValue, r1.VersionNo));
        Assert.NotNull(r1.SnapshotId);

        // a new version from today: v1 is closed the day before; the date picks the version
        var vat2 = await TenantScenario.Ok(author.Post($"/api/v1/core/formulas/{vatId}/versions", new {
            expression = "(GIA_BAN - FORMULA(\"GIA_DAT_DUOC_TRU\")) * THUE_SUAT * 2", effectiveFrom = D(Today), resultDecimals = 0 }), Created);
        await TenantScenario.Ok(author.Post($"/api/v1/core/formulas/versions/{vat2.Id}/submit"), Ok);
        await TenantScenario.Ok(approver1.Post($"/api/v1/core/formulas/versions/{vat2.Id}/approve"), Ok);
        var closed = await TenantScenario.Ok(viewer.Get($"/api/v1/core/formulas/versions/{vat1.Id}"), Ok);
        Assert.Equal(D(Today.AddDays(-1)), closed.Data.GetProperty("effectiveTo").GetString());
        Assert.Equal(1, (await EngineAsync(tenantId, authorId, le, new("VAT_TEST", Today.AddDays(-5), Inputs(3_000_000_000m, 600_000_000m, 0.1m)))).VersionNo);
        var r2 = await EngineAsync(tenantId, authorId, le, new("VAT_TEST", Today, Inputs(3_000_000_000m, 600_000_000m, 0.1m)));
        Assert.Equal((480_000_000m, 2), (r2.DecimalValue, r2.VersionNo));
        Assert.Null(r2.SnapshotId);   // no source document ⇒ nothing stored

        // the old snapshot is unchanged and reproducible from its own stored texts
        var snaps = await TenantScenario.Ok(viewer.Get("/api/v1/core/formulas/snapshots?sourceType=test.Quotation&sourceId=42"), Ok);
        Assert.Single(snaps.Data.EnumerateArray());
        var snap = await TenantScenario.Ok(viewer.Get($"/api/v1/core/formulas/snapshots/{r1.SnapshotId}"), Ok);
        Assert.Equal((1, "240000000.0"), (snap.Data.GetProperty("versionNo").GetInt32(), snap.Data.GetProperty("resultValue").GetString()));
        Assert.Equal("(GIA_BAN - FORMULA(\"GIA_DAT_DUOC_TRU\")) * THUE_SUAT", snap.Data.GetProperty("expression").GetString());
        Assert.NotEmpty(snap.Data.GetProperty("trace").EnumerateArray());
        var replay = await TenantScenario.Ok(author.Post($"/api/v1/core/formulas/snapshots/{r1.SnapshotId}/replay"), Ok);
        Assert.True(replay.Data.GetProperty("identical").GetBoolean(), replay.ToString());
        Assert.Equal(1, await db.AsTenantAdminAsync(tenantId, [le], c =>
            c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM core.FormulaEvaluation WHERE SourceId = 42")));

        // ------------------------------------------------------------------ compare, edge cases, rollback, expiry
        var cmp = await TenantScenario.Ok(author.Post("/api/v1/core/formulas/compare", new { versionIdA = vat1.Id, versionIdB = vat2.Id, inputs }), Ok);
        Assert.Equal(240_000_000m, cmp.Data.GetProperty("difference").GetDecimal());
        var edges = (await TenantScenario.Ok(author.Post("/api/v1/core/formulas/edge-cases", new { versionId = vat2.Id, inputs }), Ok)).Data.EnumerateArray().ToList();
        Assert.Contains(edges, e => e.GetProperty("scenario").GetString() == "MISSING" && e.GetProperty("variable").GetString() == "THUE_SUAT"
            && e.GetProperty("errorCode").GetString() == "FORMULA_INPUT_MISSING");
        Assert.Contains(edges, e => e.GetProperty("scenario").GetString() == "ZERO" && e.GetProperty("variable").GetString() == "THUE_SUAT"
            && e.GetProperty("value").GetString() == "0");
        Assert.Contains(edges, e => e.GetProperty("scenario").GetString() == "BEFORE_EFFECTIVE_FROM" && !e.GetProperty("inEffect").GetBoolean());

        var rb = await TenantScenario.Ok(author.Post($"/api/v1/core/formulas/versions/{vat1.Id}/rollback", new { effectiveFrom = D(Today.AddDays(10)) }), Created);
        Assert.Equal(("DRAFT", 3, vat1.Id), (Status(rb), rb.Data.GetProperty("versionNo").GetInt32(), rb.Data.GetProperty("sourceVersionId").GetInt64()));
        Assert.Equal(vat1.Data.GetProperty("expression").GetString(), rb.Data.GetProperty("expression").GetString());

        Assert.Equal("FORBIDDEN", (await author.Post($"/api/v1/core/formulas/versions/{vat2.Id}/expire")).ErrorCode);
        Assert.Equal("EXPIRED", Status(await TenantScenario.Ok(approver1.Post($"/api/v1/core/formulas/versions/{vat2.Id}/expire"), Ok)));
        Assert.Equal("FORMULA_NOT_CONFIGURED", (await Assert.ThrowsAsync<BusinessRuleException>(() =>
            EngineAsync(tenantId, authorId, le, new("VAT_TEST", Today, Inputs(1, 1, 1))))).Code);

        // ------------------------------------------------------------------ samples are drafts only
        var sample = await TenantScenario.Ok(author.Post("/api/v1/core/formulas/samples/VAT_BDS/copy", new { formulaCode = "VAT_MAU" }), Created);
        Assert.Contains("minh họa", sample.Data.GetProperty("description").GetString());
        Assert.Equal("DRAFT", sample.Data.GetProperty("versions")[0].GetProperty("status").GetString());
        Assert.Equal("FORMULA_NOT_CONFIGURED", (await Assert.ThrowsAsync<BusinessRuleException>(() =>
            EngineAsync(tenantId, authorId, le, new("VAT_MAU", Today, Inputs(1, 1, 1))))).Code);

        // ------------------------------------------------------------------ audit
        var actions = (await db.AsTenantAdminAsync(tenantId, [le], c => c.QueryAsync<string>(
            "SELECT DISTINCT Action FROM core.AuditLog WHERE EntityName = N'core.FormulaVersion'"))).ToHashSet();
        Assert.Superset(new HashSet<string> { "CREATE", "SUBMIT", "APPROVE", "CLOSE", "EXPIRE", "ROLLBACK_DRAFT", "REJECT" }, actions);

        // ------------------------------------------------------------------ tenant isolation (RLS)
        var t2 = await TenantScenario.CreateAsync(db, Api);
        var viewer2Role = await RoleAsync(t2, "FML_VIEWER", "core.formula.view", "core.formula.manage");
        var (viewer2, _) = await UserAsync(t2, "fviewer", viewer2Role);
        Assert.Empty((await TenantScenario.Ok(viewer2.Get("/api/v1/core/formulas"), Ok)).Data.EnumerateArray());
        Assert.Equal("NOT_FOUND", (await viewer2.Get($"/api/v1/core/formulas/{vatId}")).ErrorCode);
        Assert.Equal("NOT_FOUND", (await viewer2.Get($"/api/v1/core/formulas/versions/{vat1.Id}")).ErrorCode);
        Assert.Equal("NOT_FOUND", (await viewer2.Get($"/api/v1/core/formulas/snapshots/{r1.SnapshotId}")).ErrorCode);
        Assert.Empty((await TenantScenario.Ok(viewer2.Get("/api/v1/core/formulas/snapshots"), Ok)).Data.EnumerateArray());
        await TenantScenario.Ok(viewer2.Post("/api/v1/core/formulas", new { code = "VAT_TEST", name = "Khác tenant", groupCode = "VAT", resultType = "DECIMAL" }), Created);
    }
}
