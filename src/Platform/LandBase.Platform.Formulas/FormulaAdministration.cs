using System.Data;
using System.Text.Json;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.Platform.Formulas.Engine;
using LandBase.SharedKernel;

namespace LandBase.Platform.Formulas;

public sealed record VariableRequest(string? Code, string? Name, string? Description, string? DataType, string? Unit, string? SourceType,
    string? SystemFieldKey, string? DefaultValue, IReadOnlyList<string>? AllowedValues, bool? IsRequired, string? AccessPermission, string? RowVersion);

public sealed record FormulaRequest(string? Code, string? Name, string? GroupCode, string? Description, string? ResultType, string? Unit, string? RowVersion);

public sealed record VersionRequest(string? Expression, string? ConditionExpression, long? ScopeLegalEntityId, long? ScopeProjectId, DateOnly? EffectiveFrom,
    DateOnly? EffectiveTo, int? ResultDecimals, string? RoundingMode, string? LegalBasis, string? ChangeNote, string? RowVersion);

/// <summary>
/// Maker side of the formula engine (ADR-091): variable dictionary, formulas, draft versions, submission to workflow FORMULA_VERSION, the
/// approver's shortcuts, "hết hiệu lực" and rollback (= a new draft copied from an old version; nothing approved is ever edited). Every change is
/// audited. A version leaves DRAFT only when it compiles against the active dictionary and creates no reference cycle.
/// </summary>
public sealed class FormulaAdministration(IDbSession db, IDataContextAccessor ctx, IPermissionChecker permissions, IAuditLog audit, IWorkflowEngine workflow,
    IModuleRegistry registry, IClock clock, FormulaStore store, FormulaQueries queries) : RepositoryBase(db)
{
    public const string DocumentType = "FORMULA_VERSION";

    // ------------------------------------------------------------------------------------------------------------------ variables

    public async Task<FormulaVariableView> CreateVariableAsync(VariableRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.FormulaManage);
        var (tenantId, userId) = Actor();
        var code = (r.Code ?? "").Trim().ToUpperInvariant();
        if (!FormulaNames.IsValidCode(code)) throw ValidationException.For("code", "Mã biến 2–50 ký tự: chữ in hoa không dấu, số, '_' và bắt đầu bằng chữ.");
        if (FormulaNames.IsReserved(code)) throw ValidationException.For("code", $"'{code}' là từ khóa / tên hàm của ngôn ngữ công thức.");
        if (!FTypes.TryParse(r.DataType, out var type)) throw ValidationException.For("dataType", "Kiểu dữ liệu: DECIMAL, INTEGER, DATE, BOOLEAN, STRING.");
        var v = Normalize(r, type);
        return await Db.InTransactionAsync(async () =>
        {
            if (await ScalarAsync<int>("SELECT COUNT(*) FROM core.FormulaVariable WHERE VariableCode = @code", new { code }) > 0)
                throw new ConflictException($"Đã có biến mã {code}.", "FORMULA_VARIABLE_EXISTS");
            var id = await ScalarAsync<long>("""
                INSERT core.FormulaVariable (TenantId, VariableCode, Name, Description, DataType, Unit, SourceType, SystemFieldKey, DefaultValue,
                    AllowedValuesJson, IsRequired, AccessPermission, CreatedBy)
                OUTPUT inserted.Id
                VALUES (@tenantId, @code, @Name, @Description, @DataType, @Unit, @SourceType, @SystemFieldKey, @DefaultValue, @AllowedValuesJson, @IsRequired,
                    @AccessPermission, @userId);
                """, new { tenantId, code, v.Name, v.Description, DataType = FTypes.Code(type), v.Unit, v.SourceType, v.SystemFieldKey, v.DefaultValue,
                v.AllowedValuesJson, v.IsRequired, v.AccessPermission, userId });
            await audit.WriteAsync("CREATE", "core.FormulaVariable", id, null, new { code, v.Name, DataType = FTypes.Code(type), v.SourceType, v.SystemFieldKey,
                v.DefaultValue, v.IsRequired, v.AccessPermission }, null, ct);
            return await queries.VariableAsync(id);
        }, IsolationLevel.ReadCommitted, ct);
    }

    public async Task<FormulaVariableView> UpdateVariableAsync(long id, VariableRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.FormulaManage);
        var (_, userId) = Actor();
        var before = await queries.VariableAsync(id);
        if (r.DataType is not null && !string.Equals(r.DataType.Trim(), before.DataType, StringComparison.OrdinalIgnoreCase))
            throw new BusinessRuleException("FORMULA_VARIABLE_TYPE_FIXED", "Không đổi kiểu dữ liệu của biến đã tạo; hãy tạo biến mới.");
        var v = Normalize(r, FTypes.Parse(before.DataType));
        var rv = RowVersionBytes(r.RowVersion);
        return await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE core.FormulaVariable SET Name = @Name, Description = @Description, Unit = @Unit, SourceType = @SourceType, SystemFieldKey = @SystemFieldKey,
                        DefaultValue = @DefaultValue, AllowedValuesJson = @AllowedValuesJson, IsRequired = @IsRequired, AccessPermission = @AccessPermission,
                        UpdatedBy = @userId, UpdatedAt = SYSUTCDATETIME()
                    WHERE Id = @id AND RowVersion = @rv AND IsDeleted = 0;
                    """, new { v.Name, v.Description, v.Unit, v.SourceType, v.SystemFieldKey, v.DefaultValue, v.AllowedValuesJson, v.IsRequired, v.AccessPermission,
                    userId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("UPDATE", "core.FormulaVariable", id, before, v, null, ct);
            return await queries.VariableAsync(id);
        }, IsolationLevel.ReadCommitted, ct);
    }

    /// <summary>Deactivated variables cannot be used by new drafts; approved versions that use them keep working (results must not change).</summary>
    public async Task<FormulaVariableView> SetVariableActiveAsync(long id, bool active, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.FormulaManage);
        var (_, userId) = Actor();
        await queries.VariableAsync(id);
        return await Db.InTransactionAsync(async () =>
        {
            await ExecAsync("UPDATE core.FormulaVariable SET IsActive = @active, UpdatedBy = @userId, UpdatedAt = SYSUTCDATETIME() WHERE Id = @id AND IsDeleted = 0;",
                new { id, active, userId });
            await audit.WriteAsync(active ? "ACTIVATE" : "DEACTIVATE", "core.FormulaVariable", id, null, new { IsActive = active }, null, ct);
            return await queries.VariableAsync(id);
        }, IsolationLevel.ReadCommitted, ct);
    }

    private sealed record NormalizedVariable(string Name, string? Description, string? Unit, string SourceType, string? SystemFieldKey, string? DefaultValue,
        string? AllowedValuesJson, bool IsRequired, string? AccessPermission);

    private NormalizedVariable Normalize(VariableRequest r, FType type)
    {
        var name = (r.Name ?? "").Trim();
        if (name.Length is 0 or > 200) throw ValidationException.For("name", "Tên biến 1–200 ký tự.");
        var source = string.IsNullOrWhiteSpace(r.SourceType) ? "INPUT" : r.SourceType.Trim().ToUpperInvariant();
        if (source is not ("INPUT" or "SYSTEM")) throw ValidationException.For("sourceType", "Nguồn dữ liệu: INPUT (nhập tay) hoặc SYSTEM (trường hệ thống).");
        string? key = null;
        if (source == "SYSTEM")
        {
            key = (r.SystemFieldKey ?? "").Trim().ToUpperInvariant();
            var field = store.SystemFields.FirstOrDefault(f => f.Key == key)
                        ?? throw ValidationException.For("systemFieldKey", "Chọn một trường hệ thống trong danh mục được phép.");
            if (field.DataType != FTypes.Code(type) && !(type == FType.Decimal && field.DataType == "INTEGER"))
                throw ValidationException.For("systemFieldKey", $"Trường {field.Label} có kiểu {field.DataType}, không khớp kiểu biến {FTypes.Code(type)}.");
        }
        string? def = string.IsNullOrWhiteSpace(r.DefaultValue) ? null : r.DefaultValue.Trim();
        if (def is not null && !FTypes.TryCoerce(def, type, out _, out var why)) throw ValidationException.For("defaultValue", $"Giá trị mặc định: {why}");
        string? allowedJson = null;
        if (r.AllowedValues is { Count: > 0 } allowed)
        {
            if (type != FType.String) throw ValidationException.For("allowedValues", "Danh sách giá trị chỉ dùng cho biến kiểu chuỗi.");
            var list = allowed.Select(a => (a ?? "").Trim()).Where(a => a.Length > 0).Distinct().ToList();
            if (list.Count > 100 || list.Any(a => a.Length > 100)) throw ValidationException.For("allowedValues", "Tối đa 100 giá trị, mỗi giá trị ≤ 100 ký tự.");
            if (def is not null && !list.Contains(def)) throw ValidationException.For("defaultValue", "Giá trị mặc định phải nằm trong danh sách giá trị.");
            allowedJson = list.Count == 0 ? null : JsonSerializer.Serialize(list);
        }
        string? perm = string.IsNullOrWhiteSpace(r.AccessPermission) ? null : r.AccessPermission.Trim();
        if (perm is not null && registry.Permissions.All(p => p.Code != perm))
            throw ValidationException.For("accessPermission", $"Quyền '{perm}' không có trong danh mục quyền.");
        var desc = string.IsNullOrWhiteSpace(r.Description) ? null : r.Description.Trim();
        if (desc?.Length > 1000) throw ValidationException.For("description", "Mô tả tối đa 1000 ký tự.");
        var unit = string.IsNullOrWhiteSpace(r.Unit) ? null : r.Unit.Trim();
        if (unit?.Length > 50) throw ValidationException.For("unit", "Đơn vị tối đa 50 ký tự.");
        return new NormalizedVariable(name, desc, unit, source, key, def, allowedJson, r.IsRequired ?? false, perm);
    }

    // ------------------------------------------------------------------------------------------------------------------ formulas

    public async Task<FormulaDetailView> CreateFormulaAsync(FormulaRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.FormulaManage);
        var (tenantId, userId) = Actor();
        var code = (r.Code ?? "").Trim().ToUpperInvariant();
        if (!FormulaNames.IsValidCode(code)) throw ValidationException.For("code", "Mã công thức 2–50 ký tự: chữ in hoa không dấu, số, '_' và bắt đầu bằng chữ.");
        if (FormulaNames.IsReserved(code)) throw ValidationException.For("code", $"'{code}' là từ khóa / tên hàm của ngôn ngữ công thức.");
        if (!FTypes.TryParse(r.ResultType, out var type)) throw ValidationException.For("resultType", "Kiểu kết quả: DECIMAL, INTEGER, DATE, BOOLEAN, STRING.");
        var (name, group, desc, unit) = Header(r);
        return await Db.InTransactionAsync(async () =>
        {
            if (await ScalarAsync<int>("SELECT COUNT(*) FROM core.Formula WHERE FormulaCode = @code", new { code }) > 0)
                throw new ConflictException($"Đã có công thức mã {code}.", "FORMULA_CODE_EXISTS");
            var id = await ScalarAsync<long>("""
                INSERT core.Formula (TenantId, FormulaCode, Name, GroupCode, Description, ResultType, Unit, CreatedBy)
                OUTPUT inserted.Id VALUES (@tenantId, @code, @name, @group, @desc, @ResultType, @unit, @userId);
                """, new { tenantId, code, name, group, desc, ResultType = FTypes.Code(type), unit, userId });
            await audit.WriteAsync("CREATE", "core.Formula", id, null, new { code, name, group, ResultType = FTypes.Code(type), unit }, null, ct);
            return await queries.FormulaAsync(id);
        }, IsolationLevel.ReadCommitted, ct);
    }

    public async Task<FormulaDetailView> UpdateFormulaAsync(long id, FormulaRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.FormulaManage);
        var (_, userId) = Actor();
        var before = await queries.FormulaAsync(id);
        if (r.ResultType is not null && !string.Equals(r.ResultType.Trim(), before.ResultType, StringComparison.OrdinalIgnoreCase))
            throw new BusinessRuleException("FORMULA_RESULT_TYPE_FIXED", "Không đổi kiểu kết quả của công thức (công thức khác có thể đang gọi nó).");
        var (name, group, desc, unit) = Header(r);
        var rv = RowVersionBytes(r.RowVersion);
        return await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE core.Formula SET Name = @name, GroupCode = @group, Description = @desc, Unit = @unit, UpdatedBy = @userId, UpdatedAt = SYSUTCDATETIME()
                    WHERE Id = @id AND RowVersion = @rv AND IsDeleted = 0;
                    """, new { name, group, desc, unit, userId, id, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("UPDATE", "core.Formula", id, new { before.Name, before.GroupCode, before.Description, before.Unit },
                new { name, group, desc, unit }, null, ct);
            return await queries.FormulaAsync(id);
        }, IsolationLevel.ReadCommitted, ct);
    }

    private static (string Name, string Group, string? Desc, string? Unit) Header(FormulaRequest r)
    {
        var name = (r.Name ?? "").Trim();
        if (name.Length is 0 or > 200) throw ValidationException.For("name", "Tên công thức 1–200 ký tự.");
        var group = (r.GroupCode ?? "").Trim().ToUpperInvariant();
        if (!FormulaGroups.IsValid(group)) throw ValidationException.For("groupCode", "Nhóm nghiệp vụ không hợp lệ.");
        var desc = string.IsNullOrWhiteSpace(r.Description) ? null : r.Description.Trim();
        if (desc?.Length > 1000) throw ValidationException.For("description", "Mô tả tối đa 1000 ký tự.");
        var unit = string.IsNullOrWhiteSpace(r.Unit) ? null : r.Unit.Trim();
        if (unit?.Length > 50) throw ValidationException.For("unit", "Đơn vị tối đa 50 ký tự.");
        return (name, group, desc, unit);
    }

    // ------------------------------------------------------------------------------------------------------------------ versions

    public async Task<FormulaVersionView> CreateVersionAsync(long formulaId, VersionRequest r, long? sourceVersionId = null, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.FormulaManage);
        var (tenantId, userId) = Actor();
        var f = await queries.FormulaAsync(formulaId);
        var v = await ValidateDraftAsync(f.Code, f.ResultType, r);
        return await Db.InTransactionAsync(async () =>
        {
            var no = await ScalarAsync<int>("""
                UPDATE core.Formula SET LatestVersionNo = LatestVersionNo + 1, UpdatedBy = @userId, UpdatedAt = SYSUTCDATETIME()
                OUTPUT inserted.LatestVersionNo WHERE Id = @formulaId AND IsDeleted = 0;
                """, new { formulaId, userId });
            var id = await ScalarAsync<long>("""
                INSERT core.FormulaVersion (TenantId, FormulaId, VersionNo, Expression, ConditionExpression, ScopeLegalEntityId, ScopeProjectId, EffectiveFrom,
                    EffectiveTo, ResultDecimals, RoundingMode, LegalBasis, ChangeNote, VariablesJson, ReferencesJson, SourceVersionId, CreatedBy)
                OUTPUT inserted.Id
                VALUES (@tenantId, @formulaId, @no, @Expression, @Condition, @LegalEntityId, @ProjectId, @From, @To, @Decimals, @Rounding, @LegalBasis,
                    @ChangeNote, @VariablesJson, @ReferencesJson, @sourceVersionId, @userId);
                """, new { tenantId, formulaId, no, v.Expression, v.Condition, v.LegalEntityId, v.ProjectId, v.From, v.To, v.Decimals, v.Rounding, v.LegalBasis,
                v.ChangeNote, v.VariablesJson, v.ReferencesJson, sourceVersionId, userId });
            await audit.WriteAsync(sourceVersionId is null ? "CREATE" : "ROLLBACK_DRAFT", "core.FormulaVersion", id, null,
                new { f.Code, VersionNo = no, v.Expression, v.Condition, v.LegalEntityId, v.ProjectId, v.From, v.To, v.Decimals, v.Rounding, v.LegalBasis,
                    SourceVersionId = sourceVersionId }, v.LegalEntityId, ct);
            return await queries.VersionAsync(id);
        }, IsolationLevel.ReadCommitted, ct);
    }

    public async Task<FormulaVersionView> UpdateVersionAsync(long versionId, VersionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.FormulaManage);
        var (_, userId) = Actor();
        var before = await queries.VersionAsync(versionId);
        if (before.Status != "DRAFT") throw new BusinessRuleException("FORMULA_VERSION_IMMUTABLE", "Chỉ sửa được phiên bản nháp; hãy tạo phiên bản mới.");
        var v = await ValidateDraftAsync(before.FormulaCode, before.ResultType, r);
        var rv = RowVersionBytes(r.RowVersion);
        return await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE core.FormulaVersion SET Expression = @Expression, ConditionExpression = @Condition, ScopeLegalEntityId = @LegalEntityId,
                        ScopeProjectId = @ProjectId, EffectiveFrom = @From, EffectiveTo = @To, ResultDecimals = @Decimals, RoundingMode = @Rounding,
                        LegalBasis = @LegalBasis, ChangeNote = @ChangeNote, VariablesJson = @VariablesJson, ReferencesJson = @ReferencesJson,
                        UpdatedBy = @userId, UpdatedAt = SYSUTCDATETIME()
                    WHERE Id = @versionId AND Status = 'DRAFT' AND RowVersion = @rv AND IsDeleted = 0;
                    """, new { v.Expression, v.Condition, v.LegalEntityId, v.ProjectId, v.From, v.To, v.Decimals, v.Rounding, v.LegalBasis, v.ChangeNote,
                    v.VariablesJson, v.ReferencesJson, userId, versionId, rv }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("UPDATE", "core.FormulaVersion", versionId,
                new { before.Expression, before.ConditionExpression, before.EffectiveFrom, before.EffectiveTo, before.ResultDecimals, before.RoundingMode },
                new { v.Expression, v.Condition, v.From, v.To, v.Decimals, v.Rounding }, v.LegalEntityId, ct);
            return await queries.VersionAsync(versionId);
        }, IsolationLevel.ReadCommitted, ct);
    }

    /// <summary>Soft-deletes a draft (never a submitted / approved version).</summary>
    public async Task DeleteDraftAsync(long versionId, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.FormulaManage);
        var (_, userId) = Actor();
        var v = await queries.VersionAsync(versionId);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("UPDATE core.FormulaVersion SET IsDeleted = 1, UpdatedBy = @userId, UpdatedAt = SYSUTCDATETIME() WHERE Id = @versionId AND Status = 'DRAFT' AND IsDeleted = 0;",
                    new { versionId, userId }) == 0)
                throw new BusinessRuleException("FORMULA_VERSION_IMMUTABLE", "Chỉ xóa được phiên bản nháp.");
            await audit.WriteAsync("DELETE", "core.FormulaVersion", versionId, new { v.Status, v.VersionNo }, null, v.ScopeLegalEntityId, ct);
        }, IsolationLevel.ReadCommitted, ct);
    }

    /// <summary>Rollback = a new DRAFT with the content of an older version (the old one is untouched; the draft goes through approval again).</summary>
    public async Task<FormulaVersionView> RollbackAsync(long versionId, DateOnly? effectiveFrom, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.FormulaManage);
        var v = await queries.VersionAsync(versionId);
        var formulaId = v.FormulaId;
        return await CreateVersionAsync(formulaId, new VersionRequest(v.Expression, v.ConditionExpression, v.ScopeLegalEntityId, v.ScopeProjectId,
            effectiveFrom ?? clock.BusinessToday, null, v.ResultDecimals, v.RoundingMode, v.LegalBasis,
            $"Khôi phục nội dung phiên bản {v.VersionNo}", null), versionId, ct);
    }

    internal sealed record ValidDraft(string Expression, string? Condition, long? LegalEntityId, long? ProjectId, DateOnly From, DateOnly? To, short? Decimals,
        string Rounding, string? LegalBasis, string? ChangeNote, string VariablesJson, string ReferencesJson);

    private async Task<ValidDraft> ValidateDraftAsync(string code, string resultType, VersionRequest r)
    {
        var expression = (r.Expression ?? "").Trim();
        var condition = string.IsNullOrWhiteSpace(r.ConditionExpression) ? null : r.ConditionExpression.Trim();
        if (condition?.Length > 2000) throw ValidationException.For("conditionExpression", "Điều kiện áp dụng tối đa 2000 ký tự.");
        if (r.EffectiveFrom is not { } from) throw ValidationException.For("effectiveFrom", "Bắt buộc nhập ngày bắt đầu hiệu lực.");
        if (r.EffectiveTo is { } to && to < from) throw ValidationException.For("effectiveTo", "Ngày kết thúc hiệu lực phải ≥ ngày bắt đầu.");
        if (r.ScopeLegalEntityId is { } le && !ctx.Current.LegalEntityIds.Contains(le))
            throw new AccessDeniedException("LEGAL_ENTITY_FORBIDDEN", "Bạn không làm việc với pháp nhân này.");
        if (r.ScopeProjectId is { } p && p <= 0) throw ValidationException.For("scopeProjectId", "Dự án không hợp lệ.");
        var legal = string.IsNullOrWhiteSpace(r.LegalBasis) ? null : r.LegalBasis.Trim();
        if (legal?.Length > 1000) throw ValidationException.For("legalBasis", "Căn cứ pháp lý tối đa 1000 ký tự.");
        var note = string.IsNullOrWhiteSpace(r.ChangeNote) ? null : r.ChangeNote.Trim();
        if (note?.Length > 1000) throw ValidationException.For("changeNote", "Ghi chú tối đa 1000 ký tự.");
        var rounding = string.IsNullOrWhiteSpace(r.RoundingMode) ? "HALF_UP" : r.RoundingMode.Trim().ToUpperInvariant();

        var (env, _) = await store.EnvironmentAsync(activeOnly: true);
        var c = FormulaCompiler.Compile(code, 0, 0, expression, condition, FTypes.Parse(resultType), r.ResultDecimals, rounding, env);
        if (!c.Ok)
        {
            var details = new Dictionary<string, string[]>();
            if (c.ExpressionErrors.Count > 0) details["expression"] = c.ExpressionErrors.Select(Describe).ToArray();
            if (c.ConditionErrors.Count > 0) details["conditionExpression"] = c.ConditionErrors.Select(Describe).ToArray();
            throw new ValidationException("Công thức chưa hợp lệ.", details);
        }
        await store.EnsureNoCycleAsync(code, c.Formulas);
        return new ValidDraft(expression, condition, r.ScopeLegalEntityId, r.ScopeProjectId, from, r.EffectiveTo, (short?)r.ResultDecimals, rounding, legal, note,
            JsonSerializer.Serialize(c.Variables.Order(StringComparer.Ordinal)), JsonSerializer.Serialize(c.Formulas.Order(StringComparer.Ordinal)));
    }

    internal static string Describe(FormulaDiagnostic d) => $"[{d.Position}] {d.Message} ({d.Code})";

    // ------------------------------------------------------------------------------------------------------------------ approval

    /// <summary>DRAFT → PENDING and workflow FORMULA_VERSION (variant = group). The author is excluded from approving. No workflow ⇒ WF_NOT_CONFIGURED.</summary>
    public async Task<FormulaVersionView> SubmitAsync(long versionId, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.FormulaManage);
        var (_, userId) = Actor();
        await Db.InTransactionAsync(async () =>
        {
            var v = await store.VersionAsync(versionId, lockRow: true) ?? throw new NotFoundException("Phiên bản công thức", versionId);
            EnsureVisible(v);
            if (v.Status != "DRAFT") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ trình duyệt được phiên bản nháp.");
            var (env, _) = await store.EnvironmentAsync(activeOnly: true);
            var compiled = FormulaStore.CompileOrThrow(v, env);
            await store.EnsureNoCycleAsync(v.FormulaCode, FormulaStore.References(compiled));
            await ExecAsync("""
                UPDATE core.FormulaVersion SET Status = 'PENDING', SubmittedBy = @userId, SubmittedAt = SYSUTCDATETIME(), ReturnNote = NULL,
                    UpdatedBy = @userId, UpdatedAt = SYSUTCDATETIME()
                WHERE Id = @versionId AND Status = 'DRAFT';
                """, new { versionId, userId });
            await workflow.SubmitAsync(new WorkflowSubmission(DocumentType, v.Id, $"Công thức {v.FormulaCode} – phiên bản {v.VersionNo}",
                DocumentNo: $"{v.FormulaCode}#{v.VersionNo}", LegalEntityId: v.ScopeLegalEntityId, Variant: v.GroupCode,
                ExcludedApproverIds: v.CreatedBy is { } c ? [c] : []), ct);
            await audit.WriteAsync("SUBMIT", "core.FormulaVersion", v.Id, new { v.Status }, new { Status = "PENDING" }, v.ScopeLegalEntityId, ct);
        }, IsolationLevel.ReadCommitted, ct);
        return await queries.VersionAsync(versionId);
    }

    public Task<FormulaVersionView> ApproveAsync(long versionId, string? comment, CancellationToken ct = default) =>
        ActAsync(versionId, WorkflowActions.Approve, comment, ct);

    public Task<FormulaVersionView> RejectAsync(long versionId, string? reason, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw ValidationException.For("reason", "Phải nêu lý do từ chối.");
        return ActAsync(versionId, WorkflowActions.Reject, reason, ct);
    }

    private async Task<FormulaVersionView> ActAsync(long versionId, string action, string? comment, CancellationToken ct)
    {
        permissions.Ensure(PlatformPermissions.FormulaApprove);
        var (_, userId) = Actor();
        var v = await queries.VersionAsync(versionId);
        if (v.Status != "PENDING") throw new BusinessRuleException("INVALID_TRANSITION", "Phiên bản không ở trạng thái chờ duyệt.");
        var task = await workflow.FindMyPendingTaskAsync(DocumentType, versionId, ct);
        if (task is null)
        {
            if (v.CreatedBy == userId || v.SubmittedBy == userId)
                throw new BusinessRuleException("SELF_APPROVAL_FORBIDDEN", "Người duyệt phải khác người lập / người trình công thức (bốn mắt).");
            throw new BusinessRuleException("WF_NO_PENDING_TASK", "Bạn không có nhiệm vụ duyệt đang chờ cho phiên bản này.");
        }
        await workflow.ActAsync(task.Value, new WorkflowActRequest(action, comment), ct);
        return await queries.VersionAsync(versionId);
    }

    /// <summary>APPROVED → EXPIRED (stops applying from now; snapshots that used it are unchanged). An approver's decision.</summary>
    public async Task<FormulaVersionView> ExpireAsync(long versionId, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.FormulaApprove);
        var (_, userId) = Actor();
        var v = await queries.VersionAsync(versionId);
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE core.FormulaVersion SET Status = 'EXPIRED', ExpiredBy = @userId, ExpiredAt = SYSUTCDATETIME(), UpdatedBy = @userId, UpdatedAt = SYSUTCDATETIME()
                    WHERE Id = @versionId AND Status = 'APPROVED' AND IsDeleted = 0;
                    """, new { versionId, userId }) == 0)
                throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ cho hết hiệu lực được phiên bản đã duyệt.");
            await audit.WriteAsync("EXPIRE", "core.FormulaVersion", versionId, new { v.Status }, new { Status = "EXPIRED" }, v.ScopeLegalEntityId, ct);
        }, IsolationLevel.ReadCommitted, ct);
        return await queries.VersionAsync(versionId);
    }

    // ------------------------------------------------------------------------------------------------------------------ samples

    /// <summary>
    /// Copies an illustrative sample into a new formula with a DRAFT version (and the missing variables, INPUT unless the sample binds a system field).
    /// The draft is labelled as an illustration and is never approved automatically.
    /// </summary>
    public async Task<FormulaDetailView> CopySampleAsync(string sampleCode, string? formulaCode, DateOnly? effectiveFrom, CancellationToken ct = default)
    {
        permissions.Ensure(PlatformPermissions.FormulaManage);
        var sample = FormulaSamples.All.FirstOrDefault(s => s.Code == (sampleCode ?? "").Trim().ToUpperInvariant())
                     ?? throw new NotFoundException("Mẫu tham khảo", sampleCode ?? "");
        return await Db.InTransactionAsync(async () =>
        {
            var existing = (await store.VariablesAsync()).ToDictionary(v => v.VariableCode, StringComparer.Ordinal);
            foreach (var sv in sample.Variables)
            {
                if (existing.TryGetValue(sv.Code, out var have))
                {
                    if (have.DataType != sv.DataType)
                        throw new ConflictException($"Biến {sv.Code} đã có với kiểu {have.DataType}, khác kiểu {sv.DataType} của mẫu.", "FORMULA_VARIABLE_EXISTS");
                    continue;
                }
                var bindable = sv.SystemFieldKey is not null && store.SystemFields.Any(f => f.Key == sv.SystemFieldKey);
                await CreateVariableAsync(new VariableRequest(sv.Code, sv.Name, "Tạo từ mẫu tham khảo (minh họa).", sv.DataType, sv.Unit,
                    bindable ? "SYSTEM" : "INPUT", bindable ? sv.SystemFieldKey : null, null, null, false, null, null), ct);
            }
            var f = await CreateFormulaAsync(new FormulaRequest(string.IsNullOrWhiteSpace(formulaCode) ? sample.Code : formulaCode, sample.Name,
                sample.GroupCode, $"{FormulaSamples.Disclaimer} {sample.Note}", sample.ResultType, sample.Unit, null), ct);
            await CreateVersionAsync(f.Id, new VersionRequest(sample.Expression, null, null, null, effectiveFrom ?? clock.BusinessToday, null, null, null,
                null, "Bản nháp từ mẫu tham khảo – ví dụ minh họa, chưa phải căn cứ pháp lý.", null), null, ct);
            return await queries.FormulaAsync(f.Id);
        }, IsolationLevel.ReadCommitted, ct);
    }

    // ------------------------------------------------------------------------------------------------------------------ helpers

    private void EnsureVisible(VersionRow v)
    {
        if (v.ScopeLegalEntityId is { } le && !ctx.Current.LegalEntityIds.Contains(le)) throw new NotFoundException("Phiên bản công thức", v.Id);
    }

    private static byte[] RowVersionBytes(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new RowVersionRequiredException();
        try { return Convert.FromBase64String(value); }
        catch (FormatException) { throw ValidationException.For("rowVersion", "Phiên bản bản ghi không hợp lệ."); }
    }

    private (long TenantId, long UserId) Actor()
    {
        var c = ctx.Current;
        if (c.TenantId is null || c.UserId is null) throw new UnauthorizedException();
        return (c.TenantId.Value, c.UserId.Value);
    }
}
