using System.Globalization;
using System.Text.Json;
using LandBase.Modules.Project.Contracts;
using LandBase.Modules.Property.Contracts;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Data;
using LandBase.SharedKernel;
using Microsoft.Data.SqlClient;

namespace LandBase.Modules.Property;

public sealed record SalesPolicyRequest(long? ProjectId, string? PolicyCode, string? PolicyName, string? PolicyType, DateOnly? EffectiveFrom,
    DateOnly? EffectiveTo, int? Priority, bool? Stackable, string? StackGroup, JsonElement? Condition, JsonElement? Calculation, decimal? MaxValuePct,
    string? Description, string? RowVersion = null);
public sealed record CatalogActionRequest(string? RowVersion, string? Reason = null);

/// <param name="Facts">Facts not taken from the property (customer.*, channel, plan.*, date.sign, deal.*), by catalogue name (03 §5.2).</param>
/// <param name="DraftPolicyIds">DRAFT/PENDING versions to try in place of the approved version of the same code (what-if before submitting).</param>
public sealed record PolicyPreviewRequest(long? ProjectId, long? PropertyId, decimal? ListPriceExVat, DateOnly? QuoteDate,
    Dictionary<string, JsonElement>? Facts, Dictionary<string, decimal>? ManualValues, IReadOnlyList<long>? DraftPolicyIds);

public sealed record SalesPolicyDto(long Id, long LegalEntityId, long ProjectId, string PolicyCode, string PolicyName, string PolicyType, int VersionNo,
    DateOnly EffectiveFrom, DateOnly? EffectiveTo, int Priority, bool Stackable, string? StackGroup, JsonElement Condition, JsonElement Calculation,
    decimal? MaxValuePct, string? Description, string Status, long? SubmittedBy, DateTime? SubmittedAt, long? ApprovedBy, DateTime? ApprovedAt,
    long? RetiredBy, DateTime? RetiredAt, string? RetireReason, long? CreatedBy, DateTime CreatedAt, string RowVersion);

public sealed record PolicyPreviewDto(decimal ListPriceExVat, DateOnly QuoteDate, IReadOnlyDictionary<string, object?> Facts,
    PolicyEvaluationResult Result, string Note);

/// <summary>
/// M06 sales policies (03 §5, 06 §3.7): versioned per (project, code); a DRAFT is edited, then submitted to workflow SALES_POLICY and frozen
/// (V107). For a quote date the version used is the highest APPROVED version of the code effective that day (older approved versions stay
/// as history; RETIRED ones are never used). The DSL is validated on every save. The preview runs <see cref="PolicyEvaluator"/> – the same
/// code the quotation will use in E2 – and stores nothing: it is not a quotation and grants no discount.
/// </summary>
public sealed class SalesPolicyService(IDbSession db, ICurrentUser me, IPermissionChecker permissions, IProjectAccess access, IProjectDirectory projects,
    IBusinessRules rules, IWorkflowEngine workflow, IAuditLog audit, IClock clock) : RepositoryBase(db)
{
    public const string Entity = "prop.SalesPolicy";
    public static readonly string[] PolicyTypes = ["DISCOUNT", "GIFT", "INTEREST_SUPPORT", "LEASEBACK", "PAYMENT_METHOD", "LOYALTY", "INTERNAL", "OTHER"];

    public async Task<IReadOnlyList<SalesPolicyDto>> ListAsync(long projectId, string? status, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.SalesPolicyView);
        await ProjectAsync(projectId, PropertyPermissions.SalesPolicyView, ct);
        status = string.IsNullOrWhiteSpace(status) ? null : status.Trim().ToUpperInvariant();
        return (await QueryAsync<Row>($"""
            {Select} WHERE ProjectId = @projectId AND IsDeleted = 0 AND (@status IS NULL OR Status = @status)
            ORDER BY Priority, PolicyCode, VersionNo DESC;
            """, new { projectId, status })).Select(r => r.ToDto()).ToList();
    }

    public async Task<SalesPolicyDto> GetAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.SalesPolicyView);
        return (await LoadAsync(id, PropertyPermissions.SalesPolicyView, ct)).ToDto();
    }

    public async Task<SalesPolicyDto> CreateAsync(SalesPolicyRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.SalesPolicyManage);
        var projectId = r.ProjectId ?? throw ValidationException.For("projectId", "Bắt buộc.");
        var project = await ProjectAsync(projectId, PropertyPermissions.SalesPolicyManage, ct);
        var code = Input.Code(r.PolicyCode, "policyCode");
        var f = Fields(r);
        var id = await Db.InTransactionAsync(async () =>
        {
            if (await ScalarAsync<int>("SELECT COUNT(*) FROM prop.SalesPolicy WHERE ProjectId = @projectId AND PolicyCode = @code AND IsDeleted = 0;",
                    new { projectId, code }) > 0)
                throw new ConflictException($"Mã chính sách '{code}' đã có trong dự án; tạo phiên bản mới từ phiên bản hiện có.", "PROP_CODE_DUPLICATE");
            var newId = await InsertAsync(project.LegalEntityId, projectId, code, 1, f);
            await audit.WriteAsync("CREATE", Entity, newId, after: new { projectId, code, f.Name, f.Type, f.From, f.To }, legalEntityId: project.LegalEntityId, ct: ct);
            return newId;
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    public async Task<SalesPolicyDto> UpdateAsync(long id, SalesPolicyRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.SalesPolicyManage);
        var rowVersion = Input.RowVersion(r.RowVersion);
        var before = await LoadAsync(id, PropertyPermissions.SalesPolicyManage, ct);
        RequireDraft(before.Status);
        if (r.PolicyCode is not null && Input.Code(r.PolicyCode, "policyCode") != before.PolicyCode) throw ValidationException.For("policyCode", "Không đổi mã chính sách.");
        var f = Fields(r);
        await Db.InTransactionAsync(async () =>
        {
            var n = await ExecAsync("""
                UPDATE prop.SalesPolicy SET PolicyName = @Name, PolicyType = @Type, EffectiveFrom = @From, EffectiveTo = @To, Priority = @Priority,
                    Stackable = @Stackable, StackGroup = @StackGroup, ConditionJson = @Condition, CalculationJson = @Calculation, MaxValuePct = @MaxValuePct,
                    Description = @Description, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                WHERE Id = @id AND Status = 'DRAFT' AND IsDeleted = 0 AND RowVersion = @rowVersion;
                """, new { f.Name, f.Type, f.From, f.To, f.Priority, f.Stackable, f.StackGroup, f.Condition, f.Calculation, f.MaxValuePct, f.Description,
                me.UserId, id, rowVersion });
            if (n == 0) throw new ConcurrencyConflictException();
            await audit.WriteAsync("UPDATE", Entity, id, before: before.ToDto(), after: f, legalEntityId: before.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>A new DRAFT version copied from an existing one; refused while another version of the code is a draft or pending.</summary>
    public async Task<SalesPolicyDto> NewVersionAsync(long id, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.SalesPolicyManage);
        var src = await LoadAsync(id, PropertyPermissions.SalesPolicyManage, ct);
        var newId = await Db.InTransactionAsync(async () =>
        {
            var versions = (await QueryAsync<(int VersionNo, string Status)>("""
                SELECT VersionNo, Status FROM prop.SalesPolicy WITH (UPDLOCK, HOLDLOCK)
                WHERE ProjectId = @ProjectId AND PolicyCode = @PolicyCode AND IsDeleted = 0;
                """, new { src.ProjectId, src.PolicyCode })).ToList();
            if (versions.Any(v => v.Status is "DRAFT" or "PENDING_APPROVAL"))
                throw new BusinessRuleException("PROP_POLICY_CONFLICT", "Chính sách này đang có một phiên bản nháp hoặc chờ duyệt.");
            var f = new PolicyFields(src.PolicyName, src.PolicyType, src.EffectiveFrom, src.EffectiveTo, src.Priority, src.Stackable, src.StackGroup,
                src.ConditionJson, src.CalculationJson, src.MaxValuePct, src.Description);
            var no = versions.Max(v => v.VersionNo) + 1;
            var created = await InsertAsync(src.LegalEntityId, src.ProjectId, src.PolicyCode, no, f);
            await audit.WriteAsync("CREATE_VERSION", Entity, created, after: new { fromId = id, src.PolicyCode, versionNo = no }, legalEntityId: src.LegalEntityId, ct: ct);
            return created;
        }, ct: ct);
        return await GetAsync(newId, ct);
    }

    /// <summary>Submits a DRAFT to workflow SALES_POLICY (re-validating the DSL); one pending version per code.</summary>
    public async Task<SalesPolicyDto> SubmitAsync(long id, CatalogActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.SalesPolicyManage);
        var rowVersion = Input.RowVersion(r.RowVersion);
        var p = await LoadAsync(id, PropertyPermissions.SalesPolicyManage, ct);
        RequireDraft(p.Status);
        if (!p.RowVersion.AsSpan().SequenceEqual(rowVersion)) throw new ConcurrencyConflictException();
        SalesPolicyDsl.ParseCondition(p.ConditionJson, "condition");
        var calc = SalesPolicyDsl.ParseCalculation(p.CalculationJson, "calculation");
        await Db.InTransactionAsync(async () =>
        {
            if (await ScalarAsync<int>("""
                    SELECT COUNT(*) FROM prop.SalesPolicy WITH (UPDLOCK, HOLDLOCK)
                    WHERE ProjectId = @ProjectId AND PolicyCode = @PolicyCode AND Status = 'PENDING_APPROVAL' AND IsDeleted = 0;
                    """, new { p.ProjectId, p.PolicyCode }) > 0)
                throw new BusinessRuleException("PROP_POLICY_CONFLICT", "Chính sách này đang có một phiên bản chờ duyệt.");
            await ExecAsync("""
                UPDATE prop.SalesPolicy SET Status = 'PENDING_APPROVAL', SubmittedBy = @UserId, SubmittedAt = SYSUTCDATETIME(), UpdatedAt = SYSUTCDATETIME(),
                    UpdatedBy = @UserId
                WHERE Id = @id AND Status = 'DRAFT';
                """, new { me.UserId, id });
            await audit.WriteAsync("SUBMIT", Entity, id, after: new { p.PolicyCode, p.VersionNo, calc.Effect, calc.Type, p.MaxValuePct },
                legalEntityId: p.LegalEntityId, ct: ct);
            // Amount = the policy's ceiling in % of list price, so a workflow definition can route by size (BQ-84).
            await workflow.SubmitAsync(new WorkflowSubmission(SalesPolicyWorkflowHandler.Type, id,
                $"Chính sách bán hàng {p.PolicyCode} – {p.PolicyName} (phiên bản {p.VersionNo})", $"{p.PolicyCode}-V{p.VersionNo}", p.MaxValuePct,
                p.LegalEntityId, ExcludedApproverIds: p.CreatedBy is { } c ? [c] : null), ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Stops an APPROVED version from being offered (RETIRED is final; history stays). Needs the approve permission and a reason.</summary>
    public async Task<SalesPolicyDto> RetireAsync(long id, CatalogActionRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.SalesPolicyApprove);
        var rowVersion = Input.RowVersion(r.RowVersion);
        var reason = Input.Text(r.Reason, "reason", 1000);
        var p = await LoadAsync(id, PropertyPermissions.SalesPolicyApprove, ct);
        if (p.Status != "APPROVED") throw new BusinessRuleException("INVALID_TRANSITION", "Chỉ ngừng áp dụng được phiên bản đã duyệt.");
        await Db.InTransactionAsync(async () =>
        {
            if (await ExecAsync("""
                    UPDATE prop.SalesPolicy SET Status = 'RETIRED', RetiredBy = @UserId, RetiredAt = SYSUTCDATETIME(), RetireReason = @reason,
                        UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @UserId
                    WHERE Id = @id AND Status = 'APPROVED' AND RowVersion = @rowVersion;
                    """, new { me.UserId, reason, id, rowVersion }) == 0)
                throw new ConcurrencyConflictException();
            await audit.WriteAsync("RETIRE", Entity, id, before: new { p.Status }, after: new { Status = "RETIRED", reason }, legalEntityId: p.LegalEntityId, ct: ct);
        }, ct: ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Validates a condition/calculation pair without saving (for the editor).</summary>
    public static object Validate(JsonElement? condition, JsonElement? calculation)
    {
        var c = SalesPolicyDsl.ParseCondition(Raw(condition, "condition"), "condition");
        var k = SalesPolicyDsl.ParseCalculation(Raw(calculation, "calculation"), "calculation");
        return new { valid = true, effect = k.Effect, type = k.Type, alwaysTrue = c == PolicyCondition.True };
    }

    // ------------------------------------------------------------------ preview

    /// <summary>
    /// What the approved policies (plus the drafts named) would give for a property on a date. Property facts come from the property itself;
    /// the list price from its active price-list line unless one is given. Rounding: PRICE_ROUNDING of the legal entity (none ⇒ RULE_NOT_CONFIGURED).
    /// </summary>
    public async Task<PolicyPreviewDto> PreviewAsync(PolicyPreviewRequest r, CancellationToken ct = default)
    {
        permissions.Ensure(PropertyPermissions.SalesPolicyView);
        var date = r.QuoteDate ?? clock.BusinessToday;
        var facts = new Dictionary<string, object?>(StringComparer.Ordinal);
        long projectId;
        decimal? listPrice = r.ListPriceExVat;
        if (r.PropertyId is { } propertyId)
        {
            var p = await FirstAsync<PropFacts>("""
                SELECT p.Id, p.ProjectId, p.SubdivisionId, p.FloorNo, p.Direction, p.PriceAreaBasis, p.NetAreaM2, p.GrossAreaM2, p.LandAreaM2, p.FloorAreaM2,
                       t.TypeCode, t.Category, p.PropertyCode
                FROM prop.Property p JOIN prop.PropertyType t ON t.Id = p.PropertyTypeId WHERE p.Id = @propertyId AND p.IsDeleted = 0;
                """, new { propertyId });
            if (p is null || !(await access.ForPermissionAsync(PropertyPermissions.SalesPolicyView, ct)).Allows(p.ProjectId))
                throw new NotFoundException("Sản phẩm", propertyId);
            if (r.ProjectId is { } rp && rp != p.ProjectId) throw ValidationException.For("projectId", "Sản phẩm không thuộc dự án.");
            projectId = p.ProjectId;
            facts["property.typeCode"] = p.TypeCode;
            facts["property.typeCategory"] = p.Category;
            facts["property.floorNo"] = p.FloorNo;
            facts["property.direction"] = p.Direction;
            facts["property.netAreaM2"] = p.NetAreaM2;
            facts["property.grossAreaM2"] = p.GrossAreaM2;
            facts["property.landAreaM2"] = p.LandAreaM2;
            facts["property.areaM2"] = PriceCalculator.AreaOf(new PricedProperty(p.Id, 0, p.PriceAreaBasis, p.NetAreaM2, p.GrossAreaM2, p.LandAreaM2, p.FloorAreaM2));
            facts["property.code"] = p.PropertyCode;
            facts["property.floorNumber"] = QuotationPricing.FloorNumber(p.FloorNo);
            var path = new List<string>();
            for (long? sid = p.SubdivisionId; sid is { } s && path.Count < 10;)
            {
                var sub = await projects.GetSubdivisionAsync(s, ct);
                if (sub is null) break;
                path.Insert(0, sub.SubdivisionCode);
                sid = sub.ParentSubdivisionId;
            }
            facts["property.subdivisionCode"] = path.LastOrDefault();
            facts["property.subdivisionPath"] = path.ToArray();
            listPrice ??= await FirstAsync<decimal?>("""
                SELECT TOP (1) l.PriceExVat FROM prop.PriceListLine l
                JOIN prop.PriceListVersion v ON v.Id = l.PriceListVersionId AND v.Status = 'ACTIVE' AND v.IsDeleted = 0
                JOIN prop.PriceList pl ON pl.Id = v.PriceListId AND pl.IsDeleted = 0 AND pl.Status = 'ACTIVE'
                WHERE l.PropertyId = @propertyId;
                """, new { propertyId });
        }
        else projectId = r.ProjectId ?? throw ValidationException.For("projectId", "Bắt buộc khi không chọn sản phẩm.");
        var project = await ProjectAsync(projectId, PropertyPermissions.SalesPolicyView, ct);
        if (listPrice is not > 0) throw ValidationException.For("listPriceExVat", "Sản phẩm chưa có giá hiệu lực; nhập giá bảng (chưa VAT) để xem thử.");
        facts["property.listPriceExVat"] = listPrice;
        facts["date.quote"] = date;
        foreach (var (name, value) in r.Facts ?? [])
        {
            if (name.StartsWith("property.", StringComparison.Ordinal) || name is "date.quote" or "quotation.hasPolicy")
                throw ValidationException.For($"facts.{name}", "Dữ kiện này lấy từ hệ thống, không nhập tay.");
            facts[name] = FactValue(name, value);
        }

        var rows = (await QueryAsync<Row>($"""
            {Select} WHERE ProjectId = @projectId AND IsDeleted = 0 AND Status = 'APPROVED'
              AND EffectiveFrom <= @date AND (EffectiveTo IS NULL OR EffectiveTo >= @date);
            """, new { projectId, date })).GroupBy(x => x.PolicyCode).Select(g => g.MaxBy(x => x.VersionNo)!).ToList();
        var drafts = (r.DraftPolicyIds ?? []).Distinct().ToArray();
        if (drafts.Length > 0)
        {
            var draftRows = (await QueryAsync<Row>($"{Select} WHERE Id IN @drafts AND IsDeleted = 0;", new { drafts })).ToList();
            if (draftRows.Count != drafts.Length || draftRows.Any(d => d.ProjectId != projectId || d.Status is not ("DRAFT" or "PENDING_APPROVAL")))
                throw ValidationException.For("draftPolicyIds", "Chỉ chọn phiên bản nháp/chờ duyệt của cùng dự án.");
            rows = rows.Where(x => draftRows.All(d => d.PolicyCode != x.PolicyCode)).Concat(draftRows).ToList();
        }
        var candidates = rows.Select(x => new PolicyCandidate(x.Id, x.PolicyCode, x.VersionNo, x.Priority, x.Stackable, x.StackGroup, x.EffectiveFrom,
            x.EffectiveTo, SalesPolicyDsl.ParseCondition(x.ConditionJson), SalesPolicyDsl.ParseCalculation(x.CalculationJson), x.MaxValuePct)).ToList();
        var rounding = PriceCalculator.ParseRounding((await rules.RequireAsync(RulePricer.RoundingRuleCode, new RuleScope(project.LegalEntityId), date, ct)).ValueJson);
        var stackingRule = await rules.ResolveAsync(PromotionStackingRule.Code, new RuleScope(project.LegalEntityId, projectId), date, ct);
        var stacking = stackingRule is null ? null : PromotionStackingRule.Parse(stackingRule.ValueJson);
        var result = PolicyEvaluator.Evaluate(candidates, new PolicyEvaluationInput(listPrice.Value, date, facts, r.ManualValues, rounding, stacking));
        return new PolicyPreviewDto(listPrice.Value, date, facts, result,
            "Xem thử theo thứ tự ưu tiên đã cấu hình; không phải báo giá, không giữ giá, không cấp chiết khấu, chưa kiểm tra suất/ngân sách (BQ-15). " +
            "Mô phỏng đầy đủ (nhiều căn, khách hàng, phương thức thanh toán, suất): /sal/promotions/simulate.");
    }

    private static object? FactValue(string name, JsonElement v)
    {
        if (!SalesPolicyDsl.Facts.TryGetValue(name, out var kind)) throw ValidationException.For($"facts.{name}", "Dữ kiện không có trong danh mục (03 §5.2).");
        if (v.ValueKind == JsonValueKind.Null) return null;
        object? value = kind switch
        {
            FactKind.Code when v.ValueKind == JsonValueKind.String => v.GetString(),
            FactKind.Number when v.ValueKind == JsonValueKind.Number => v.GetDecimal(),
            FactKind.Bool when v.ValueKind is JsonValueKind.True or JsonValueKind.False => v.GetBoolean(),
            FactKind.Date when v.ValueKind == JsonValueKind.String
                && DateOnly.TryParseExact(v.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) => d,
            FactKind.CodeArray when v.ValueKind == JsonValueKind.Array && v.EnumerateArray().All(e => e.ValueKind == JsonValueKind.String)
                => v.EnumerateArray().Select(e => e.GetString()!).ToArray(),
            _ => null,
        };
        return value ?? throw ValidationException.For($"facts.{name}", $"Giá trị phải có kiểu {kind}.");
    }

    // ------------------------------------------------------------------ helpers

    private const string Select = """
        SELECT Id, LegalEntityId, ProjectId, PolicyCode, PolicyName, PolicyType, VersionNo, EffectiveFrom, EffectiveTo, Priority, Stackable, StackGroup,
               ConditionJson, CalculationJson, MaxValuePct, Description, Status, SubmittedBy, SubmittedAt, ApprovedBy, ApprovedAt, RetiredBy, RetiredAt,
               RetireReason, CreatedBy, CreatedAt, RowVersion
        FROM prop.SalesPolicy
        """;

    private sealed record PolicyFields(string Name, string Type, DateOnly From, DateOnly? To, int Priority, bool Stackable, string? StackGroup,
        string Condition, string Calculation, decimal? MaxValuePct, string? Description);

    private static PolicyFields Fields(SalesPolicyRequest r)
    {
        var name = Input.Text(r.PolicyName, "policyName", 255);
        var type = Input.OneOf(r.PolicyType, "policyType", PolicyTypes);
        var from = r.EffectiveFrom ?? throw ValidationException.For("effectiveFrom", "Bắt buộc.");
        Input.Period(from, r.EffectiveTo);
        var priority = r.Priority ?? 100;
        if (priority is < 0 or > 10000) throw ValidationException.For("priority", "Từ 0 đến 10000 (nhỏ hơn áp dụng trước).");
        if (r.MaxValuePct is { } m && m is <= 0 or > 100) throw ValidationException.For("maxValuePct", "Trong (0, 100].");
        var condition = Raw(r.Condition, "condition");
        var calculation = Raw(r.Calculation, "calculation");
        SalesPolicyDsl.ParseCondition(condition, "condition");
        SalesPolicyDsl.ParseCalculation(calculation, "calculation");
        return new PolicyFields(name, type, from, r.EffectiveTo, priority, r.Stackable ?? false, Input.OptionalCode(r.StackGroup, "stackGroup"),
            condition, calculation, r.MaxValuePct, Input.Optional(r.Description, "description", 2000));
    }

    private static string Raw(JsonElement? e, string field) =>
        e is { ValueKind: JsonValueKind.Object } o ? o.GetRawText() : throw ValidationException.For(field, "Bắt buộc, là một đối tượng JSON.");

    private async Task<long> InsertAsync(long legalEntityId, long projectId, string code, int versionNo, PolicyFields f)
    {
        try
        {
            return await ScalarAsync<long>("""
                INSERT prop.SalesPolicy (TenantId, LegalEntityId, ProjectId, PolicyCode, PolicyName, PolicyType, VersionNo, EffectiveFrom, EffectiveTo,
                    Priority, Stackable, StackGroup, ConditionJson, CalculationJson, MaxValuePct, Description, CreatedBy)
                OUTPUT inserted.Id
                VALUES (@TenantId, @legalEntityId, @projectId, @code, @Name, @Type, @versionNo, @From, @To, @Priority, @Stackable, @StackGroup, @Condition,
                    @Calculation, @MaxValuePct, @Description, @UserId);
                """, new
            {
                me.TenantId, legalEntityId, projectId, code, f.Name, f.Type, versionNo, f.From, f.To, f.Priority, f.Stackable, f.StackGroup, f.Condition,
                f.Calculation, f.MaxValuePct, f.Description, me.UserId,
            });
        }
        catch (SqlException e) when (e.Number is 2601 or 2627)
        {
            throw new ConflictException("Phiên bản chính sách đã tồn tại.", "PROP_POLICY_CONFLICT");
        }
    }

    private static void RequireDraft(string status)
    {
        if (status != "DRAFT") throw new BusinessRuleException("PROP_POLICY_NOT_DRAFT", "Chỉ sửa được phiên bản nháp; phiên bản đã trình/duyệt không đổi.");
    }

    private async Task<ProjectInfo> ProjectAsync(long projectId, string permission, CancellationToken ct)
    {
        var p = await projects.GetProjectAsync(projectId, ct);
        if (p is null || !(await access.ForPermissionAsync(permission, ct)).Allows(projectId)) throw new NotFoundException("Dự án", projectId);
        return p;
    }

    private async Task<Row> LoadAsync(long id, string permission, CancellationToken ct)
    {
        var row = await FirstAsync<Row>($"{Select} WHERE Id = @id AND IsDeleted = 0;", new { id });
        if (row is null || !(await access.ForPermissionAsync(permission, ct)).Allows(row.ProjectId)) throw new NotFoundException("Chính sách bán hàng", id);
        return row;
    }

    private sealed record PropFacts(long Id, long ProjectId, long SubdivisionId, string? FloorNo, string? Direction, string PriceAreaBasis, decimal? NetAreaM2,
        decimal? GrossAreaM2, decimal? LandAreaM2, decimal? FloorAreaM2, string TypeCode, string Category, string PropertyCode);

    internal sealed record Row(long Id, long LegalEntityId, long ProjectId, string PolicyCode, string PolicyName, string PolicyType, int VersionNo,
        DateOnly EffectiveFrom, DateOnly? EffectiveTo, int Priority, bool Stackable, string? StackGroup, string ConditionJson, string CalculationJson,
        decimal? MaxValuePct, string? Description, string Status, long? SubmittedBy, DateTime? SubmittedAt, long? ApprovedBy, DateTime? ApprovedAt,
        long? RetiredBy, DateTime? RetiredAt, string? RetireReason, long? CreatedBy, DateTime CreatedAt, byte[] RowVersion)
    {
        public SalesPolicyDto ToDto() => new(Id, LegalEntityId, ProjectId, PolicyCode, PolicyName, PolicyType, VersionNo, EffectiveFrom, EffectiveTo, Priority,
            Stackable, StackGroup, Json(ConditionJson), Json(CalculationJson), MaxValuePct, Description, Status, SubmittedBy, SubmittedAt, ApprovedBy,
            ApprovedAt, RetiredBy, RetiredAt, RetireReason, CreatedBy, CreatedAt, Convert.ToBase64String(RowVersion));

        private static JsonElement Json(string s)
        {
            using var d = JsonDocument.Parse(s);
            return d.RootElement.Clone();
        }
    }
}
