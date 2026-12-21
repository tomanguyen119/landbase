namespace LandBase.Platform.Abstractions;

/// <summary>
/// Functional permission check for the current actor (05-AUTHORIZATION §1 L4, §2). Data scope (L5) is the Scope Resolver's job;
/// row-level security (L6) is enforced by the database.
/// </summary>
public interface IPermissionChecker
{
    bool Has(string permissionCode);
    /// <summary>Throws FORBIDDEN when the actor lacks the permission, STEP_UP_REQUIRED when it needs a recent re-authentication.</summary>
    void Ensure(string permissionCode);
}

/// <summary>
/// The data scopes (core.RoleAssignment.ScopeJson, 05 §3) through which the current actor holds a permission – input of the module scope
/// resolvers (L5). Empty when the permission is not held. A tenant administrator's implicit platform permissions count as {"v":1,"all":true}.
/// </summary>
public interface IGrantScopes
{
    IReadOnlyList<string> ScopesFor(string permissionCode);
}

public enum PermissionRisk { Normal, Sensitive, Critical }

/// <summary>A permission declared in code by its module and synchronised into core.Permission (05 §1 principle 2, §7).</summary>
public sealed record PermissionDefinition(string Code, string ModuleCode, string Description, PermissionRisk Risk = PermissionRisk.Normal,
    bool RequiresStepUp = false, string AllowedUserTypes = "INTERNAL,SYSTEM", bool HumanOnly = false)
{
    /// <summary>"{schema}.{resource}.{action}" in lower case (sub-resources allowed).</summary>
    public static bool IsValidCode(string code) =>
        System.Text.RegularExpressions.Regex.IsMatch(code, "^[a-z][a-z0-9]*(\\.[a-z][a-z0-9_]*){2,4}$");
}

/// <summary>The authenticated actor of the current request (set by the API pipeline after the session is validated in the database).</summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }
    long TenantId { get; }
    long UserId { get; }
    long SessionId { get; }
    string UserType { get; }
    bool IsTenantAdmin { get; }
    DateTime? StepUpUntil { get; }
    /// <summary>Legal entities of the working context (LE_ctx, 05 §2).</summary>
    IReadOnlyList<long> LegalEntityIds { get; }
    /// <summary>crm.Customer behind a CUSTOMER portal user (null otherwise).</summary>
    long? CustomerId { get; }
    /// <summary>Partner (agency/vendor) behind an AGENCY or VENDOR portal user (null otherwise).</summary>
    long? PartnerId { get; }
}

public sealed class CurrentUser : ICurrentUser
{
    private Snapshot? _s;

    public sealed record Snapshot(long TenantId, long UserId, long SessionId, string UserType, bool IsTenantAdmin, DateTime? StepUpUntil,
        IReadOnlyList<long> LegalEntityIds, long? CustomerId = null, long? PartnerId = null);

    public bool IsAuthenticated => _s is not null;
    public long TenantId => Value.TenantId;
    public long UserId => Value.UserId;
    public long SessionId => Value.SessionId;
    public string UserType => Value.UserType;
    public bool IsTenantAdmin => Value.IsTenantAdmin;
    public DateTime? StepUpUntil => Value.StepUpUntil;
    public IReadOnlyList<long> LegalEntityIds => Value.LegalEntityIds;
    public long? CustomerId => Value.CustomerId;
    public long? PartnerId => Value.PartnerId;

    private Snapshot Value => _s ?? throw new LandBase.SharedKernel.UnauthorizedException();

    public void Set(Snapshot snapshot)
    {
        if (_s is not null) throw new InvalidOperationException("The current user of a request is set once.");
        _s = snapshot;
    }
}

/// <summary>
/// External portals (ADR-043). A portal user holds no permissions: every portal query is filtered by the customer or partner on the user's
/// own record, never by an id from the request. The UserType gate of the API already keeps other user types off the portal routes.
/// </summary>
public static class PortalAccess
{
    public static long Customer(ICurrentUser me) => me.UserType == "CUSTOMER" && me.CustomerId is { } id ? id
        : throw new LandBase.SharedKernel.AccessDeniedException("PORTAL_CUSTOMER_ONLY", "Chỉ dành cho tài khoản khách hàng.");

    public static long Vendor(ICurrentUser me) => me.UserType == "VENDOR" && me.PartnerId is { } id ? id
        : throw new LandBase.SharedKernel.AccessDeniedException("PORTAL_VENDOR_ONLY", "Chỉ dành cho tài khoản nhà cung cấp.");

    public static long Agency(ICurrentUser me) => me.UserType == "AGENCY" && me.PartnerId is { } id ? id
        : throw new LandBase.SharedKernel.AccessDeniedException("PORTAL_AGENCY_ONLY", "Chỉ dành cho tài khoản đại lý.");
}

public static class PlatformPermissions
{
    public const string LegalEntityView = "core.legalentity.view";
    public const string LegalEntityManage = "core.legalentity.manage";
    public const string LegalEntityGroupView = "core.legalentity.group_view";
    public const string UserView = "core.user.view";
    public const string UserManage = "core.user.manage";
    public const string RoleView = "core.role.view";
    public const string RoleManage = "core.role.manage";
    public const string RoleAssignmentManage = "core.roleassignment.manage";
    public const string RoleAssignmentApprove = "core.roleassignment.approve";
    public const string AuditView = "core.audit.view";
    public const string RuleView = "core.rule.view";
    public const string RuleManage = "core.rule.manage";
    public const string RuleApprove = "core.rule.approve";
    /// <summary>Tenant business lists (ADR-082): add / relabel / reorder / deactivate / delete unused catalogue items.</summary>
    public const string CatalogueManage = "core.catalogue.manage";
    public const string SecurityPolicyManage = "sec.policy.manage";
    public const string WorkflowDefinitionView = "wf.definition.view";
    public const string WorkflowDefinitionManage = "wf.definition.manage";
    public const string WorkflowInstanceView = "wf.instance.view";
    public const string WorkflowDelegationManage = "wf.delegation.manage";
    public const string WorkflowInstanceAdmin = "wf.instance.admin";
    public const string SigningAuthorityView = "core.signingauthority.view";
    public const string SigningAuthorityManage = "core.signingauthority.manage";
    public const string DocumentView = "doc.document.view";
    public const string DocumentUpload = "doc.document.upload";
    public const string DocumentConfidentialView = "doc.document.confidential.view";
    /// <summary>External share links for one document version (ADR-070).</summary>
    public const string DocumentShare = "doc.document.share";
    /// <summary>Approve a merge template for document generation (workflow DOC_TEMPLATE, ADR-085) – legal, a person, never the uploader.</summary>
    public const string DocumentTemplateApprove = "doc.template.approve";
    /// <summary>Generate a document (.docx) from an approved template for a record the user can see (ADR-085). Changes no business status.</summary>
    public const string DocumentGenerate = "doc.document.generate";
    /// <summary>ADR-096 (BQ-179): generate only payment notices (sales staff); contracts, deposit agreements and minutes need doc.document.generate.</summary>
    public const string DocumentGeneratePaymentNotice = "doc.paymentnotice.generate";
    /// <summary>Owned by the CRM module (05 §6.3); files classified PII need it. Until CRM registers it, nobody can read or store PII files.</summary>
    public const string CustomerPiiView = "crm.customer.pii.view";
    public const string AiAssistantUse = "ai.assistant.use";
    public const string AiAdminManage = "ai.admin.manage";
    public const string AiDataPolicyManage = "ai.datapolicy.manage";
    public const string AiDataPolicyApprove = "ai.datapolicy.approve";
    public const string AiUsageView = "ai.usage.view";
    /// <summary>ADR-099: edit agent prompts (draft) and confirm a version so it becomes active – changes what every user's assistant is told.</summary>
    public const string AiPromptManage = "ai.prompt.manage";
    /// <summary>SMS / Zalo OA connection status, send log and a test message (ADR-064).</summary>
    public const string MessagingManage = "core.messaging.manage";
    /// <summary>Partner API keys (ADR-069): create, list, revoke. Human-only with a fresh step-up, so a key can never manage keys.</summary>
    public const string ApiClientManage = "core.apiclient.manage";
    /// <summary>Custom field definitions (ADR-079): add / change / deactivate fields and options per entity type.</summary>
    public const string CustomFieldManage = "core.customfield.manage";
    /// <summary>See and edit values of custom fields marked sensitive (on top of the entity's own permissions).</summary>
    public const string CustomFieldSensitiveView = "core.customfield.sensitive.view";
    /// <summary>Tenant-configured automation rules (ADR-081): view rules and the execution log.</summary>
    public const string AutomationRuleView = "automation.rule.view";
    /// <summary>Draft / edit / submit / pause rules and run a dry-run (never activates).</summary>
    public const string AutomationRuleManage = "automation.rule.manage";
    /// <summary>Activate (second person, never the author or submitter), reject or resume a rule.</summary>
    public const string AutomationRuleActivate = "automation.rule.activate";
    /// <summary>Dynamic formula engine (ADR-091): view formulas, variables, versions and evaluation snapshots.</summary>
    public const string FormulaView = "core.formula.view";
    /// <summary>Create / edit variables, formulas and draft versions, confirm a draft (ADR-092: applies at once, no approval), roll back to a new
    /// draft. High risk: changes prices and taxes (step-up).</summary>
    public const string FormulaManage = "core.formula.manage";
    /// <summary>Syntax check, simulator, version comparison, edge-case checks, snapshot replay (reads only).</summary>
    public const string FormulaSimulate = "core.formula.simulate";
    /// <summary>End ("hết hiệu lực") an approved formula version. Since ADR-092 versions are confirmed by core.formula.manage, not approved.</summary>
    public const string FormulaApprove = "core.formula.approve";
    /// <summary>Import the official list of administrative units (ADR-093): national data shared by every tenant – preview, commit, discard.</summary>
    public const string AdminUnitImport = "core.adminunit.import";
    /// <summary>ADR-112: see the enterprise business configuration (business models, module enablement, recommendation, change history).</summary>
    public const string BizConfigView = "core.bizconfig.view";
    /// <summary>ADR-112: change business models / module enablement, apply a recommendation (menus only – never grants permissions or creates roles).</summary>
    public const string BizConfigManage = "core.bizconfig.manage";

    /// <summary>Platform catalogue (05 §7.1, the part implemented so far).</summary>
    public static IEnumerable<PermissionDefinition> All() =>
    [
        new(LegalEntityView, "PL", "Xem pháp nhân, cơ cấu sở hữu"),
        new(LegalEntityManage, "PL", "Tạo/sửa pháp nhân", PermissionRisk.Critical, RequiresStepUp: true),
        new(LegalEntityGroupView, "PL", "Xem gộp nhiều pháp nhân (X-Legal-Entity-Id: ALL)", PermissionRisk.Sensitive),
        new(UserView, "PL", "Xem người dùng"),
        new(UserManage, "PL", "Tạo/khóa người dùng, gán pháp nhân", PermissionRisk.Critical, RequiresStepUp: true),
        new(RoleView, "PL", "Xem vai trò, quyền"),
        new(RoleManage, "PL", "Định nghĩa vai trò", PermissionRisk.Critical, RequiresStepUp: true),
        new(RoleAssignmentManage, "PL", "Gán vai trò kèm phạm vi", PermissionRisk.Critical, RequiresStepUp: true),
        new(RoleAssignmentApprove, "PL", "Duyệt gán vai trò có quyền trọng yếu (workflow ROLE_ASSIGNMENT, người duyệt thứ hai)",
            PermissionRisk.Critical, RequiresStepUp: true, HumanOnly: true),
        new(AuditView, "PL", "Xem nhật ký audit", PermissionRisk.Sensitive),
        new(RuleView, "PL", "Xem Business Rule Registry"),
        new(RuleManage, "PL", "Lập/sửa phiên bản quy tắc (DRAFT)", PermissionRisk.Sensitive),
        new(RuleApprove, "PL", "Duyệt/ngưng phiên bản quy tắc", PermissionRisk.Critical, RequiresStepUp: true, HumanOnly: true),
        new(CatalogueManage, "PL", "Quản lý danh mục động của doanh nghiệp (thêm, đổi nhãn, sắp xếp, ngưng dùng, xóa mục chưa dùng; mã không đổi)",
            PermissionRisk.Sensitive),
        new(SecurityPolicyManage, "PL", "Chính sách bảo mật", PermissionRisk.Critical, RequiresStepUp: true),
        new(SigningAuthorityView, "PL", "Xem thẩm quyền ký của pháp nhân"),
        new(SigningAuthorityManage, "PL", "Lập / duyệt (người thứ hai) / thu hồi thẩm quyền ký (giấy ủy quyền)", PermissionRisk.Critical, RequiresStepUp: true,
            HumanOnly: true),
        new(WorkflowDefinitionView, "PL", "Xem định nghĩa workflow"),
        new(WorkflowDefinitionManage, "PL", "Định nghĩa chuỗi duyệt (phiên bản mới / ngừng)", PermissionRisk.Critical, RequiresStepUp: true),
        new(WorkflowInstanceView, "PL", "Xem tiến trình phê duyệt của chứng từ (không cần là người tham gia)"),
        new(WorkflowDelegationManage, "PL", "Quản lý ủy quyền duyệt của người khác", PermissionRisk.Sensitive),
        new(WorkflowInstanceAdmin, "PL", "Chuyển nhiệm vụ duyệt đang chờ sang người duyệt khác khi bị kẹt (bắt buộc lý do, không tự nhận)",
            PermissionRisk.Critical, RequiresStepUp: true, HumanOnly: true),
        new(DocumentView, "PL", "Xem tài liệu và lấy link tải có hạn (tài liệu thường)"),
        new(DocumentUpload, "PL", "Tải lên tài liệu / phiên bản mới"),
        new(DocumentConfidentialView, "PL", "Xem/tải tài liệu LEGAL_CONFIDENTIAL", PermissionRisk.Sensitive),
        new(DocumentShare, "PL", "Tạo / thu hồi link chia sẻ tài liệu ra ngoài có hạn (không áp dụng tài liệu mật)", PermissionRisk.Sensitive,
            RequiresStepUp: true, HumanOnly: true),
        new(DocumentTemplateApprove, "PL", "Duyệt mẫu tài liệu trộn trường (pháp chế; không phải người tải mẫu lên)", PermissionRisk.Critical,
            RequiresStepUp: true, HumanOnly: true),
        new(DocumentGenerate, "PL", "Tạo tài liệu (.docx) từ mẫu đã duyệt cho hồ sơ mình được xem – không đổi trạng thái nghiệp vụ", PermissionRisk.Sensitive,
            HumanOnly: true),
        new(DocumentGeneratePaymentNotice, "PL", "Chỉ tạo phiếu báo thanh toán (.docx) từ mẫu đã duyệt cho đợt thu mình được xem (nhân viên kinh doanh)",
            PermissionRisk.Sensitive, HumanOnly: true),
        new(AiAssistantUse, "PL", "Dùng trợ lý AI (chỉ đọc và gợi ý, theo đúng quyền của người dùng)"),
        new(AiAdminManage, "PL", "Bật/tắt AI, cấu hình nhà cung cấp, mô hình, hồ sơ, ngân sách", PermissionRisk.Critical, RequiresStepUp: true),
        new(AiDataPolicyManage, "PL", "Lập chính sách dữ liệu gửi tới nhà cung cấp AI (bản nháp, trình duyệt)", PermissionRisk.Sensitive),
        new(AiDataPolicyApprove, "PL", "Duyệt chính sách dữ liệu AI (workflow AI_DATA_POLICY)", PermissionRisk.Critical, RequiresStepUp: true,
            HumanOnly: true),
        new(AiUsageView, "PL", "Xem chi phí và nhật ký sử dụng AI", PermissionRisk.Sensitive),
        new(AiPromptManage, "PL", "Sửa định nghĩa / prompt tác tử AI (bản nháp) và xác nhận phiên bản áp dụng (lưu lịch sử phiên bản)",
            PermissionRisk.Critical, RequiresStepUp: true, HumanOnly: true),
        new(MessagingManage, "PL", "Xem kết nối SMS / Zalo OA, nhật ký gửi, gửi tin thử", PermissionRisk.Sensitive, HumanOnly: true),
        new(ApiClientManage, "PL", "Tạo / thu hồi khoá API cho hệ thống đối tác (tài khoản dịch vụ)", PermissionRisk.Critical, RequiresStepUp: true,
            HumanOnly: true),
        new(CustomFieldManage, "PL", "Khai báo trường dữ liệu tùy chỉnh (thêm / sửa / ngừng dùng trường và lựa chọn)", PermissionRisk.Sensitive),
        new(CustomFieldSensitiveView, "PL", "Xem / sửa giá trị trường tùy chỉnh đánh dấu nhạy cảm", PermissionRisk.Sensitive),
        new(AutomationRuleView, "PL", "Xem quy tắc tự động hoá và nhật ký thực thi"),
        new(AutomationRuleManage, "PL", "Soạn / sửa / trình / tạm dừng quy tắc tự động hoá, chạy thử với dữ liệu gần đây (không kích hoạt)",
            PermissionRisk.Sensitive, HumanOnly: true),
        new(AutomationRuleActivate, "PL", "Kích hoạt (người thứ hai, khác người soạn / trình), từ chối, chạy lại quy tắc tự động hoá",
            PermissionRisk.Critical, RequiresStepUp: true, HumanOnly: true),
        new(FormulaView, "PL", "Xem công thức tính, từ điển biến, phiên bản và ảnh chụp các lần tính"),
        new(FormulaManage, "PL", "Khai báo biến, lập / sửa phiên bản công thức nháp, xác nhận áp dụng (không qua duyệt), khôi phục thành bản nháp mới (ảnh hưởng giá, thuế, tiền đất)",
            PermissionRisk.Critical, RequiresStepUp: true, HumanOnly: true),
        new(FormulaSimulate, "PL", "Kiểm tra cú pháp, tính thử, so sánh phiên bản, kiểm tra trường hợp biên (không lưu kết quả)"),
        new(FormulaApprove, "PL", "(Không còn dùng – ADR-094: cho hết hiệu lực cần core.formula.manage + lý do) Cho hết hiệu lực phiên bản công thức đã xác nhận",
            PermissionRisk.Critical, RequiresStepUp: true, HumanOnly: true),
        new(AdminUnitImport, "PL", "Nhập danh mục đơn vị hành chính chính thức (dữ liệu quốc gia dùng chung mọi doanh nghiệp): xem trước, ghi nhận, bỏ",
            PermissionRisk.Critical, RequiresStepUp: true, HumanOnly: true),
        new(BizConfigView, "PL", "Xem cấu hình mô hình kinh doanh: loại hình doanh nghiệp, phân hệ bật / tắt, khuyến nghị, lịch sử thay đổi"),
        new(BizConfigManage, "PL", "Đổi loại hình doanh nghiệp, bật / tắt phân hệ (chỉ ẩn / hiện menu), áp dụng khuyến nghị – bắt buộc lý do, lưu lịch sử",
            PermissionRisk.Critical, RequiresStepUp: true, HumanOnly: true),
    ];

    /// <summary>
    /// What a tenant administrator holds without any role (05 §1 principle 4 and §8 row SYSTEM_ADMIN: G1 manage + G2 view).
    /// Deliberately excludes business permissions and rule authoring/approval: a tenant admin is not a CFO.
    /// </summary>
    public static readonly IReadOnlySet<string> TenantAdminImplicit = new HashSet<string>(StringComparer.Ordinal)
    {
        LegalEntityView, LegalEntityManage, LegalEntityGroupView, UserView, UserManage, RoleView, RoleManage, RoleAssignmentManage,
        AuditView, RuleView, SecurityPolicyManage, WorkflowDefinitionView, WorkflowDefinitionManage,
        // Unblocking a stuck approval (ADR-068): moves the task to another holder of the approve permission, never to the administrator.
        WorkflowInstanceAdmin,
        // Second-person approval of critical role assignments: another tenant administrator (05 §9 #15, ADR D-07).
        RoleAssignmentApprove,
        // AI platform configuration (not the data policy approval: that is a legal/CTO decision – BQ-45).
        AiAdminManage, AiDataPolicyManage, AiUsageView,
        // Agent prompts (ADR-099): product configuration of the assistant, critical with step-up; every version is kept.
        AiPromptManage,
        // Partner API keys (ADR-069); what a key may do still comes from role assignments (critical ones approved by a second administrator).
        ApiClientManage,
        // Custom field definitions (ADR-079): configuration, not data – values still need the entity's own permissions.
        CustomFieldManage,
        // Business lists (ADR-082): labels and order only – the codes the system logic depends on are not catalogues.
        CatalogueManage,
        // Enterprise business configuration (ADR-112): which modules the menu shows – configuration like catalogues, no permission granted.
        BizConfigView, BizConfigManage,
    };
}

/// <summary>Fail-closed checker for hosts or scopes without an authenticated user: every permission is refused.</summary>
public sealed class DenyAllPermissionChecker : IPermissionChecker
{
    public bool Has(string permissionCode) => false;
    public void Ensure(string permissionCode) =>
        throw new LandBase.SharedKernel.ForbiddenException($"Quyền '{permissionCode}' chưa được cấp.");
}

/// <summary>Append-only audit trail (05 §1 L9) written in the caller's transaction.</summary>
public interface IAuditLog
{
    Task WriteAsync(string action, string entityName, long? entityId, object? before = null, object? after = null, long? legalEntityId = null,
        CancellationToken ct = default);
}

/// <summary>
/// Read access to the identity tables (core.AppUser, core.UserSession are exempt from RLS) for other platform modules.
/// Only Platform.Identity queries those tables (05 §10, architecture test); everyone else goes through this interface, tenant-filtered.
/// </summary>
public interface IUserDirectory
{
    /// <summary>The user's type if the user exists in the current tenant and is not deleted; otherwise null.</summary>
    Task<string?> GetUserTypeAsync(long userId, CancellationToken ct = default);

    /// <summary>Users of the current tenant (not deleted) among the ids, with their state; unknown ids are absent.</summary>
    Task<IReadOnlyList<DirectoryUser>> GetUsersAsync(IReadOnlyCollection<long> userIds, CancellationToken ct = default);

    /// <summary>E-mail addresses of active, unlocked users of the current tenant among the ids who accept notification mail; others are absent.</summary>
    Task<IReadOnlyDictionary<long, string>> GetActiveEmailsAsync(IReadOnlyCollection<long> userIds, CancellationToken ct = default);

    /// <summary>True when any user of the current tenant (any status, deleted ones too) is the portal account of the customer.</summary>
    Task<bool> HasPortalAccountAsync(long customerId, CancellationToken ct = default);

    /// <summary>Active, unlocked internal tenant administrators of the current tenant.</summary>
    Task<IReadOnlyList<long>> ListTenantAdminsAsync(CancellationToken ct = default);

    /// <summary>ADR-096 (BQ-181): who created portal accounts (any status, deleted ones too) of the partner – for segregation of duties.</summary>
    Task<IReadOnlyList<long>> PortalAccountCreatorsAsync(string userType, long partnerId, CancellationToken ct = default);
}

/// <summary><see cref="IsActive"/>: status ACTIVE, not locked (lockout after failed logins does not count as inactive).</summary>
public sealed record DirectoryUser(long Id, string UserName, string FullName, string UserType, bool IsTenantAdmin, bool IsActive);

/// <summary>Document scopes of core.SigningAuthority.</summary>
public static class SigningScopes
{
    public const string SaleContract = "SALE_CONTRACT";
    public const string DepositAgreement = "DEPOSIT_AGREEMENT";
    public const string HandoverMinutes = "HANDOVER_MINUTES";
    public const string All = "ALL";
}

/// <summary>Result of a signing-authority lookup: the authority used, or why there is none.</summary>
public sealed record SigningAuthorityCheck(bool Authorized, long? AuthorityId, string? AuthorizationDocNo, string Message);

/// <summary>Who may sign a document of a legal entity (05 §7.1, core.SigningAuthority): ACTIVE, approved by a second person.</summary>
public interface ISigningAuthorities
{
    /// <summary>An ACTIVE authority of <paramref name="userId"/> in the legal entity for the scope (or ALL), the project (or all projects), the amount
    /// (or no ceiling) and valid on <paramref name="date"/>.</summary>
    Task<SigningAuthorityCheck> CheckAsync(long userId, long legalEntityId, string scope, decimal amount, long? projectId, DateOnly date,
        CancellationToken ct = default);
}

/// <summary>
/// Background work on behalf of one internal user (scheduled report deliveries, ADR-078): the work runs in a new scope whose current user,
/// permissions, project scopes and row-level security are exactly that user's (working legal entities as when the user opens the app without
/// choosing: the default one, or all of them for a holder of core.legalentity.group_view). Implemented by the API host.
/// </summary>
public interface IUserScopeRunner
{
    /// <summary>Active tenants (for per-tenant system scopes of a scheduler).</summary>
    Task<IReadOnlyList<long>> ActiveTenantsAsync(CancellationToken ct = default);

    /// <summary>Runs <paramref name="work"/> as the user, or returns why it cannot (USER_NOT_FOUND, NOT_INTERNAL_USER, USER_INACTIVE).</summary>
    Task<UserScopeOutcome<T>> RunAsUserAsync<T>(long tenantId, long userId, string correlationId, Func<IServiceProvider, Task<T>> work,
        CancellationToken ct = default);
}

public sealed record UserScopeOutcome<T>(bool Ran, string? Reason, T? Value);
