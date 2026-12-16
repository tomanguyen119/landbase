// =====================================================================================
// LANDBASE – Canonical data model (single source of truth) – docs/design/02-DATA-MODEL.md
// -------------------------------------------------------------------------------------
// The generator (generate.mjs) produces from this file:
//   database/migrations/V001__schemas.sql, V002__tables.sql, V003__constraints.sql, V004__rls.sql
//   docs/generated/database-tables.md
// Hand-written migrations start at V100 (roles, grants, reference data, procedures).
//
// Column DSL:  "Name type[?] [=default] [>schema.Table]"   (02 §1.1)
//   ?  nullable · =value default (SQL literal) · >s.Table foreign key (FK column is indexed automatically)
// Types: id int smallint bit date dt time money qty pct code name text json guid str<N> bin<N> enum(A,B)
//
// Table kinds (standard columns added by the generator, 02 §1.2) and row-level security (05 §4.3):
//   biz  : Id, TenantId, LegalEntityId, CreatedAt, CreatedBy, UpdatedAt, UpdatedBy, IsDeleted, RowVersion   RLS tenant + legal entity
//   ten  : Id, TenantId,                CreatedAt, CreatedBy, UpdatedAt, UpdatedBy, IsDeleted, RowVersion   RLS tenant
//   line : Id, TenantId,                CreatedAt, CreatedBy, UpdatedAt, UpdatedBy,            RowVersion   RLS tenant
//   log  : Id, TenantId,                CreatedAt                                  (append-only)            RLS tenant
//   sys  : Id                                                                       (global catalogue)       no RLS
// A table may opt out of RLS only with  rls: false  and a reason (identity lookup before the tenant is known).
// Unique keys on tables having IsDeleted are filtered "WHERE IsDeleted = 0" unless an explicit where is given.
// =====================================================================================

export const modules = [
  {
    schema: 'core', code: 'PL', title: 'Nền tảng: tenant, pháp nhân, người dùng, quyền, quy tắc nghiệp vụ, sự kiện', wave: 'F',
    tables: [
      { name: 'Tenant', kind: 'sys', desc: 'Doanh nghiệp thuê bao (tenant) – gốc cô lập dữ liệu',
        cols: ["TenantCode code", "TenantName name", "Status enum(ACTIVE,SUSPENDED,CLOSED)='ACTIVE'", 'CreatedAt dt=sysutcdatetime()'],
        uniques: [['TenantCode']] },

      { name: 'AppUser', kind: 'ten', rls: false, rlsReason: 'Đăng nhập phải tìm người dùng trước khi biết tenant; chỉ Platform.Identity truy vấn (05 §4.3)',
        desc: 'Người dùng (nội bộ, đại lý, khách hàng, nhà cung cấp, danh tính hệ thống/agent)',
        cols: ['UserName str100', 'Email str255', 'NormalizedEmail str255', 'PasswordHash str500?', 'FullName str150', 'Phone str30?',
               "UserType enum(INTERNAL,AGENCY,CUSTOMER,VENDOR,SYSTEM)='INTERNAL'", 'PartnerId id?', 'CustomerId id?',
               'IsTenantAdmin bit=0', 'IsLocked bit=0', 'FailedLoginCount int=0', 'LockoutEndAt dt?', 'LastLoginAt dt?',
               'MustChangePassword bit=0', 'PasswordChangedAt dt?', 'SecurityStamp guid=newid()', "Status enum(ACTIVE,INACTIVE)='ACTIVE'"],
        uniques: [['TenantId', 'UserName'], ['TenantId', 'NormalizedEmail']],
        checks: ["UserType NOT IN ('AGENCY','VENDOR') OR PartnerId IS NOT NULL", "UserType <> 'CUSTOMER' OR CustomerId IS NOT NULL"] },

      { name: 'UserSession', kind: 'ten', rls: false,
        rlsReason: 'Refresh token được tra cứu trước khi biết tenant; chỉ Platform.Identity truy vấn (05 §4.3)',
        desc: 'Phiên đăng nhập: refresh token xoay vòng (lưu băm), phát hiện dùng lại, step-up, thu hồi',
        cols: ['UserId id >core.AppUser', 'RefreshTokenHash bin32', 'PreviousTokenHash bin32?', 'RefreshExpiresAt dt',
               "Status enum(ACTIVE,REVOKED)='ACTIVE'", 'SecurityStamp guid', 'StepUpUntil dt?', 'LastSeenAt dt?', 'RotatedAt dt?',
               'RevokedAt dt?', 'RevokeReason str100?', 'IpAddress str64?', 'UserAgent str300?'],
        uniques: [{ cols: ['RefreshTokenHash'], where: null }],
        indexes: [['PreviousTokenHash'], ['UserId', 'Status']] },

      { name: 'LegalEntity', kind: 'ten', desc: 'Pháp nhân (thay core.Company của ConBase)',
        cols: ['LegalEntityCode code', 'LegalName name', 'ShortName str100?', 'TaxCode str20?', 'EnterpriseRegNo str50?',
               'RegisteredAddress str500?', 'LegalRepName str150?', 'LegalRepTitle str100?', "BaseCurrencyCode str3='VND'",
               'EntityType enum(HOLDING,PROJECT_COMPANY,DISTRIBUTION,OPERATIONS,CONSTRUCTION,OTHER)', 'IsDeveloper bit=0',
               'HasForeignInvestment bit=0', "AccountingRegime enum(TT99)='TT99'", "Status enum(ACTIVE,INACTIVE)='ACTIVE'"],
        uniques: [['TenantId', 'LegalEntityCode'], { cols: ['TenantId', 'TaxCode'], where: 'IsDeleted = 0 AND TaxCode IS NOT NULL' }] },

      { name: 'LegalEntityOwnership', kind: 'ten', desc: 'Sở hữu giữa các pháp nhân theo hiệu lực (phục vụ hợp nhất)',
        cols: ['ParentEntityId id >core.LegalEntity', 'ChildEntityId id >core.LegalEntity', 'OwnershipPct pct', 'VotingPct pct',
               'ConsolidationMethod enum(FULL,EQUITY,NONE)', 'EffectiveFrom date', 'EffectiveTo date?'],
        checks: ['ParentEntityId <> ChildEntityId', 'OwnershipPct BETWEEN 0 AND 100', 'VotingPct BETWEEN 0 AND 100',
                 'EffectiveTo IS NULL OR EffectiveTo >= EffectiveFrom'] },

      { name: 'UserLegalEntity', kind: 'line', desc: 'Pháp nhân người dùng được truy cập',
        cols: ['UserId id >core.AppUser', 'LegalEntityId id >core.LegalEntity', 'IsDefault bit=0'], uniques: [['UserId', 'LegalEntityId']] },

      { name: 'Role', kind: 'ten', desc: 'Vai trò',
        cols: ['RoleCode code', 'RoleName name', 'Description str500?', 'IsSystem bit=0'], uniques: [['TenantId', 'RoleCode']] },

      { name: 'Permission', kind: 'sys', desc: 'Danh mục quyền {schema}.{resource}.{action} – do module đăng ký (05 §7)',
        cols: ['PermissionCode str150', 'ModuleCode code', 'Risk enum(NORMAL,SENSITIVE,CRITICAL)=\'NORMAL\'', 'RequiresStepUp bit=0',
               "AllowedUserTypes str100='INTERNAL,SYSTEM'", 'HumanOnly bit=0', 'Description str500?', 'RegisteredAt dt=sysutcdatetime()'],
        uniques: [['PermissionCode']] },

      { name: 'RolePermission', kind: 'line', desc: 'Quyền gán cho vai trò',
        cols: ['RoleId id >core.Role', 'PermissionId id >core.Permission'], uniques: [['RoleId', 'PermissionId']] },

      { name: 'RoleAssignment', kind: 'ten', desc: 'Gán vai trò kèm phạm vi dữ liệu đa chiều ScopeJson (05 §3)',
        cols: ['UserId id >core.AppUser', 'RoleId id >core.Role', 'ScopeJson json', 'ScopeLegalEntityId id? >core.LegalEntity',
               'ScopeProjectId id?', 'ValidFrom date?', 'ValidTo date?',
               "Status enum(PENDING_APPROVAL,ACTIVE,REJECTED,CANCELLED)='ACTIVE'", 'ApprovedBy id? >core.AppUser', 'ApprovedAt dt?'],
        indexes: [['UserId', 'Status']],
        checks: ['ValidTo IS NULL OR ValidFrom IS NULL OR ValidTo >= ValidFrom', 'ApprovedBy IS NULL OR ApprovedBy <> CreatedBy',
                 'ApprovedBy IS NULL OR ApprovedBy <> UserId'] },

      { name: 'SigningAuthority', kind: 'biz', desc: 'Thẩm quyền ký chứng từ của pháp nhân',
        cols: ['UserId id >core.AppUser', 'DocumentScope enum(SALE_CONTRACT,DEPOSIT_AGREEMENT,PURCHASE_CONTRACT,HANDOVER_MINUTES,ALL)',
               'MaxAmount money?', 'ProjectId id?', 'AuthorizationDocNo str100?', 'DocumentId id?', 'ValidFrom date', 'ValidTo date?'],
        checks: ['ValidTo IS NULL OR ValidTo >= ValidFrom', 'MaxAmount IS NULL OR MaxAmount > 0'] },

      { name: 'BusinessRuleDefinition', kind: 'sys', desc: 'Định nghĩa quy tắc nghiệp vụ (đăng ký từ mã module) – ADR-005',
        cols: ['RuleCode code', 'Category enum(LEGAL,TAX,ACCOUNTING,SALES,COLLECTION,CRM,HANDOVER,PROPERTY,SYSTEM)', 'Name name',
               'Description text', 'ValueSchemaJson json', 'AllowedScopes str200', 'OwnerModule code', 'BlockingWhenMissing bit=1',
               'RegisteredAt dt=sysutcdatetime()'],
        uniques: [['RuleCode']] },

      { name: 'BusinessRuleVersion', kind: 'ten', desc: 'Giá trị quy tắc theo phạm vi và hiệu lực; người lập ≠ người duyệt; bản đã duyệt bất biến',
        cols: ['DefinitionId id >core.BusinessRuleDefinition', 'ScopeLegalEntityId id? >core.LegalEntity', 'ScopeProjectId id?',
               'ScopePropertyTypeId id?', 'ScopeTransactionKind code?', 'ValueJson json', 'LegalReference str500?', 'VersionNo int',
               'EffectiveFrom date', 'EffectiveTo date?', "Status enum(DRAFT,PENDING_APPROVAL,APPROVED,REJECTED,RETIRED)='DRAFT'",
               'SubmittedBy id? >core.AppUser', 'SubmittedAt dt?', 'ApprovedBy id? >core.AppUser', 'ApprovedAt dt?', 'ChangeNote str1000?'],
        uniques: [['DefinitionId', 'ScopeLegalEntityId', 'ScopeProjectId', 'ScopePropertyTypeId', 'ScopeTransactionKind', 'VersionNo']],
        indexes: [['DefinitionId', 'Status', 'EffectiveFrom']],
        checks: ['EffectiveTo IS NULL OR EffectiveTo >= EffectiveFrom', 'ApprovedBy IS NULL OR ApprovedBy <> CreatedBy',
                 "Status <> 'APPROVED' OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL)", 'VersionNo > 0'] },

      { name: 'BusinessRuleEvaluation', kind: 'log', desc: 'Bằng chứng: phiên bản quy tắc nào đã áp cho chứng từ nào',
        cols: ['RuleCode code', 'VersionId id >core.BusinessRuleVersion', 'EntityType str100', 'EntityId id', 'ContextJson json',
               'ResultJson json', 'EvaluatedBy id?'],
        indexes: [['TenantId', 'EntityType', 'EntityId']] },

      { name: 'OutboxMessage', kind: 'line', desc: 'Hộp thư đi: sự kiện tích hợp ghi cùng transaction nghiệp vụ (ADR-003)',
        cols: ['EventId guid', 'EventType str150', 'EventVersion int', 'LegalEntityId id?', 'PayloadJson json', 'CorrelationId str64?',
               'OccurredAt dt', "Status enum(PENDING,PUBLISHED,FAILED)='PENDING'", 'Attempts int=0', 'NextAttemptAt dt?',
               'PublishedAt dt?', 'LastError str2000?'],
        uniques: [['EventId']], indexes: [['Status', 'NextAttemptAt']] },

      { name: 'InboxMessage', kind: 'line', desc: 'Hộp thư đến: chống xử lý trùng một sự kiện theo từng handler',
        cols: ['EventId guid', 'Handler str200', 'ProcessedAt dt'], uniques: [['Handler', 'EventId']] },

      { name: 'AuditLog', kind: 'log', desc: 'Nhật ký thao tác + dữ liệu trước/sau thay đổi',
        cols: ['LegalEntityId id?', 'UserId id?', 'Action str50', 'EntityName str100', 'EntityId id?', 'BeforeJson text?',
               'AfterJson text?', 'IpAddress str64?', 'CorrelationId str64?'],
        indexes: [['TenantId', 'EntityName', 'EntityId'], ['TenantId', 'CreatedAt']] },

      { name: 'Notification', kind: 'ten', desc: 'Thông báo trong ứng dụng cho từng người dùng (ghi cùng transaction nghiệp vụ)',
        cols: ['UserId id >core.AppUser', 'Category code', 'Title str300', 'Body str2000?', 'EntityType str100?', 'EntityId id?', 'ReadAt dt?'],
        indexes: [['UserId', 'ReadAt']] },

      { name: 'IdempotencyRecord', kind: 'ten', desc: 'Khóa Idempotency-Key của API, ghi cùng transaction với thay đổi nghiệp vụ (06 §1)',
        cols: ['IdemKey str100', 'UserId id', 'Method str10', 'Path str300', 'RequestHash bin32', 'StatusCode smallint',
               'ResponseJson json?', 'ExpiresAt dt'],
        uniques: [['TenantId', 'UserId', 'IdemKey']], indexes: [['ExpiresAt']] },
    ],
  },
  {
    schema: 'wf', code: 'PL', title: 'Nền tảng: workflow phê duyệt (định nghĩa có phiên bản, nhiệm vụ, ủy quyền)', wave: 'F',
    tables: [
      { name: 'WorkflowDefinition', kind: 'ten', desc: 'Định nghĩa chuỗi duyệt theo loại chứng từ, biến thể, pháp nhân, khoảng giá trị; lưu = phiên bản mới',
        cols: ['WorkflowCode code', 'WorkflowName name', 'DocumentType code', 'Variant code?', 'LegalEntityId id? >core.LegalEntity',
               'MinAmount money?', 'MaxAmount money?', 'Priority int=0', 'VersionNo int', 'IsActive bit=1'],
        uniques: [['TenantId', 'WorkflowCode', 'VersionNo']],
        indexes: [['TenantId', 'DocumentType', 'IsActive']],
        checks: ['MinAmount IS NULL OR MaxAmount IS NULL OR MaxAmount >= MinAmount', 'VersionNo > 0', 'Priority BETWEEN 0 AND 1000'] },
      { name: 'WorkflowStep', kind: 'line', desc: 'Bước duyệt: tuần tự theo StepNo; nhiều người duyệt song song trong một bước (ANY/ALL)',
        cols: ['DefinitionId id >wf.WorkflowDefinition', 'StepNo int', 'StepName name', "ApprovalMode enum(ANY,ALL)='ANY'",
               'ApproverType enum(ROLE,USER,TENANT_ADMIN)', 'ApproverRoleId id? >core.Role', 'ApproverUserId id? >core.AppUser',
               'MinAmount money?', 'SlaHours int?', 'AllowDelegate bit=1'],
        uniques: [['DefinitionId', 'StepNo']],
        checks: ["ApproverType <> 'ROLE' OR ApproverRoleId IS NOT NULL", "ApproverType <> 'USER' OR ApproverUserId IS NOT NULL",
                 'StepNo > 0', 'SlaHours IS NULL OR SlaHours > 0'] },
      { name: 'WorkflowInstance', kind: 'ten', desc: 'Một lần trình duyệt một chứng từ; giữ định nghĩa đã chọn lúc trình',
        cols: ['DefinitionId id >wf.WorkflowDefinition', 'DocumentType code', 'DocumentId id', 'DocumentNo str50?', 'Title str300',
               'Amount money?', 'LegalEntityId id? >core.LegalEntity', 'Variant code?', 'ExcludedUserIdsJson json?', 'CurrentStepNo int=0',
               'SubmittedBy id >core.AppUser', 'SubmittedAt dt', 'CompletedAt dt?',
               "Status enum(PENDING,APPROVED,REJECTED,RETURNED,CANCELLED)='PENDING'"],
        uniques: [{ cols: ['TenantId', 'DocumentType', 'DocumentId'], where: "IsDeleted = 0 AND Status = 'PENDING'" }],
        indexes: [['TenantId', 'DocumentType', 'DocumentId']] },
      { name: 'WorkflowTask', kind: 'line', desc: 'Nhiệm vụ duyệt của từng người',
        cols: ['InstanceId id >wf.WorkflowInstance', 'StepId id >wf.WorkflowStep', 'StepNo int', 'AssigneeUserId id >core.AppUser',
               'DelegatedFromUserId id? >core.AppUser', 'DueAt dt?', 'ActedAt dt?', 'Comment str2000?', 'RemindedAt dt?', 'EscalatedAt dt?',
               "Status enum(PENDING,APPROVED,REJECTED,RETURNED,DELEGATED,SKIPPED,CANCELLED)='PENDING'"],
        indexes: [['AssigneeUserId', 'Status'], ['Status', 'DueAt']] },
      { name: 'WorkflowHistory', kind: 'log', desc: 'Lịch sử phê duyệt (chỉ ghi thêm)',
        cols: ['InstanceId id >wf.WorkflowInstance', 'TaskId id? >wf.WorkflowTask',
               'Action enum(SUBMIT,APPROVE,REJECT,RETURN,DELEGATE,CANCEL,WITHDRAW,COMPLETE,REMIND,ESCALATE)', 'ActorUserId id? >core.AppUser', 'Comment str2000?'] },
      { name: 'ApprovalDelegation', kind: 'ten', desc: 'Ủy quyền duyệt theo thời gian (vắng mặt)',
        cols: ['FromUserId id >core.AppUser', 'ToUserId id >core.AppUser', 'DocumentType code?', 'StartDate date', 'EndDate date',
               "Status enum(ACTIVE,CANCELLED)='ACTIVE'", 'Reason str500?'],
        indexes: [['FromUserId', 'Status']],
        checks: ['EndDate >= StartDate', 'FromUserId <> ToUserId'] },
    ],
  },
  {
    schema: 'doc', code: 'PL', title: 'Nền tảng: tài liệu (tệp có phiên bản, lưu ngoài CSDL, tải qua URL có hạn)', wave: 'F',
    tables: [
      { name: 'Document', kind: 'biz', desc: 'Tài liệu thuộc một pháp nhân; module nghiệp vụ tham chiếu bằng DocumentId (02 §5)',
        cols: ['Title str300', 'Category enum(LEGAL,CONTRACT,IDENTITY,PROPERTY,HANDOVER,TEMPLATE,FINANCE,EVIDENCE,OTHER)',
               "Confidentiality enum(INTERNAL,PII,LEGAL_CONFIDENTIAL)='INTERNAL'", 'Description str2000?', 'CurrentVersionNo int=0',
               "Status enum(ACTIVE,ARCHIVED)='ACTIVE'"],
        indexes: [['TenantId', 'LegalEntityId', 'Category']],
        checks: ['CurrentVersionNo >= 0'] },
      { name: 'DocumentVersion', kind: 'log', desc: 'Phiên bản tệp (chỉ ghi thêm); nội dung nằm ở kho tệp theo StorageKey, kiểm tra bằng SHA-256',
        cols: ['DocumentId id >doc.Document', 'VersionNo int', 'FileName str255', 'ContentType str100', 'FileSize id', 'StorageKey str500',
               'Sha256 bin32', "ScanStatus enum(NOT_SCANNED,CLEAN)='NOT_SCANNED'", 'ChangeNote str500?', 'UploadedBy id >core.AppUser'],
        uniques: [['DocumentId', 'VersionNo']],
        checks: ['FileSize > 0', 'VersionNo > 0'] },
    ],
  },
  {
    schema: 'ai', code: 'PL', title: 'Nền tảng AI (lát cắt 1 – chỉ đọc & gợi ý): nhà cung cấp, mô hình, hồ sơ, chính sách dữ liệu, ngân sách, hội thoại, nhật ký', wave: 'F',
    tables: [
      { name: 'Setting', kind: 'ten', desc: 'Công tắc AI của tenant (mặc định TẮT – kill switch)',
        cols: ['AiEnabled bit=0', 'DisabledReason str500?'],
        uniques: [['TenantId']] },
      { name: 'Provider', kind: 'ten', desc: 'Nhà cung cấp mô hình; khóa API KHÔNG lưu trong CSDL – chỉ tên bí mật trong kho bí mật của host (AiSecrets:{tên})',
        cols: ['ProviderCode enum(ANTHROPIC)', 'DisplayName name', 'BaseUrl str500?', 'ApiKeySecretName str100',
               'DataResidency enum(VN,FOREIGN,SELF_HOSTED)', 'IsActive bit=1'],
        uniques: [['TenantId', 'DisplayName']] },
      { name: 'ModelCatalog', kind: 'ten', desc: 'Mô hình của nhà cung cấp; khả năng là dữ liệu (không đoán theo tên), giá để tính chi phí',
        cols: ['ProviderId id >ai.Provider', 'ModelKey str100', 'DisplayName name', 'CapabilitiesJson json', 'MaxOutputTokens int',
               'InputCostPerMTok money', 'OutputCostPerMTok money', 'CacheReadCostPerMTok money?', 'CacheWriteCostPerMTok money?',
               "BillingCurrency str3='USD'", "Status enum(ACTIVE,RETIRED)='ACTIVE'"],
        uniques: [['ProviderId', 'ModelKey']],
        checks: ['MaxOutputTokens > 0', 'InputCostPerMTok >= 0', 'OutputCostPerMTok >= 0'] },
      { name: 'ModelProfile', kind: 'ten', desc: 'Hồ sơ năng lực (FAST/STANDARD/REASONING…) → mô hình chính + chuỗi dự phòng',
        cols: ['ProfileCode code', 'PrimaryModelId id >ai.ModelCatalog', 'Effort enum(low,medium,high,xhigh,max)?', 'MaxOutputTokens int',
               'TimeoutSeconds int=60', "MaxDataClass enum(PUBLIC,INTERNAL,CONFIDENTIAL,SECRET)='INTERNAL'", "Status enum(ACTIVE,INACTIVE)='ACTIVE'"],
        uniques: [['TenantId', 'ProfileCode']],
        checks: ['MaxOutputTokens > 0', 'TimeoutSeconds BETWEEN 5 AND 600'] },
      { name: 'ModelProfileFallback', kind: 'line', desc: 'Mô hình dự phòng theo thứ tự; phải thỏa chính sách dữ liệu như mô hình chính',
        cols: ['ProfileId id >ai.ModelProfile', 'SeqNo smallint', 'ModelId id >ai.ModelCatalog', "OnConditions str200='TRANSIENT,RATE_LIMIT,REFUSAL'"],
        uniques: [['ProfileId', 'SeqNo']], checks: ['SeqNo > 0'] },
      { name: 'DataPolicy', kind: 'ten', desc: 'Dữ liệu loại nào được gửi tới nhà cung cấp ở đâu, xử lý PII, ghi nội dung (BQ-45). Lập–duyệt; thiếu bản đã duyệt ⇒ AI bị chặn',
        cols: ['DataClass enum(PUBLIC,INTERNAL,CONFIDENTIAL,SECRET)', 'AllowedResidency str100', 'PiiHandling enum(BLOCK,REDACT,ALLOW)',
               "ContentLogging enum(NONE,REDACTED,FULL)='REDACTED'", 'ConversationRetentionDays int=365', 'Note str1000?',
               "Status enum(DRAFT,PENDING_APPROVAL,APPROVED,REJECTED,RETIRED)='DRAFT'", 'SubmittedBy id? >core.AppUser', 'SubmittedAt dt?',
               'ApprovedBy id? >core.AppUser', 'ApprovedAt dt?'],
        uniques: [{ cols: ['TenantId', 'DataClass'], where: "IsDeleted = 0 AND Status = 'APPROVED'" }],
        checks: ['ApprovedBy IS NULL OR ApprovedBy <> CreatedBy', "Status <> 'APPROVED' OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL)",
                 'ConversationRetentionDays BETWEEN 1 AND 3650'] },
      { name: 'UsageBudget', kind: 'ten', desc: 'Ngân sách chi phí AI theo tháng của tenant; đặt trước rồi quyết toán (không vượt trần)',
        cols: ['PeriodMonth str7', 'CostLimit money', 'UsedCost money=0', 'ReservedCost money=0', 'SoftLimitPct pct=80', "Currency str3='USD'"],
        uniques: [['TenantId', 'PeriodMonth']],
        checks: ['CostLimit >= 0', 'UsedCost >= 0', 'ReservedCost >= 0'] },
      { name: 'Conversation', kind: 'ten', desc: 'Hội thoại của một người dùng (chỉ chủ hội thoại đọc được)',
        cols: ['UserId id >core.AppUser', 'LegalEntityId id? >core.LegalEntity', "Channel enum(WEB_PANEL,CONTEXT_ACTION,API)='WEB_PANEL'",
               'Title str300', 'ContextJson json?', 'ContextHash bin32?',
               "ContextStatus enum(NONE,VERIFIED,DROPPED_NO_ACCESS,DROPPED_INVALID)='NONE'", "Status enum(ACTIVE,ARCHIVED)='ACTIVE'"],
        indexes: [['TenantId', 'UserId', 'Status']] },
      { name: 'Message', kind: 'log', desc: 'Tin nhắn; nội dung lưu theo DataPolicy.ContentLogging',
        cols: ['ConversationId id >ai.Conversation', 'Role enum(USER,ASSISTANT)', 'Content text?', 'ContentRedacted bit=0', 'ContextHash bin32?',
               'ModelProfileCode code?', 'Model str100?', 'FallbackUsed bit=0', 'StopReason str30?',
               "GroundingStatus enum(NOT_APPLICABLE,PASSED,FAILED)='NOT_APPLICABLE'", 'TraceId str64?'],
        indexes: [['ConversationId']] },
      { name: 'ToolExecution', kind: 'log', desc: 'Mỗi lần AI gọi công cụ: dưới danh tính người hỏi, kết quả chính sách, băm đầu vào/kết quả',
        cols: ['ConversationId id? >ai.Conversation', 'ToolCode str100', 'OnBehalfOfUserId id >core.AppUser', 'LegalEntityId id?',
               'Status enum(SUCCEEDED,DENIED,FAILED)', 'PolicyCode str50?', 'InputSha256 bin32', 'ResultSha256 bin32?', 'DurationMs int', 'TraceId str64'],
        indexes: [['TenantId', 'CreatedAt']] },
      { name: 'UsageLog', kind: 'log', desc: 'Mỗi lần gọi mô hình: token, chi phí, độ trễ, dự phòng',
        cols: ['UserId id?', 'LegalEntityId id?', 'ConversationId id?', 'Feature code', 'ModelProfileCode code', 'ProviderCode code', 'Model str100',
               'FallbackFromModel str100?', 'FallbackReason code?', 'TokensIn int', 'TokensOut int', 'CacheReadTokens int=0', 'CacheWriteTokens int=0',
               'Cost money', 'LatencyMs int', 'StopReason str30', 'TraceId str64'],
        indexes: [['TenantId', 'CreatedAt']] },
      { name: 'GuardrailEvent', kind: 'log', desc: 'Sự kiện bảo vệ: chặn, che PII, nghi chèn lệnh, yêu cầu thao tác bị cấm',
        cols: ['ConversationId id?', 'UserId id?', 'RuleCode code', 'Action enum(BLOCK,REDACT,FLAG)', 'Detail str500?', 'TraceId str64?'],
        indexes: [['TenantId', 'CreatedAt']] },
    ],
  },
];
