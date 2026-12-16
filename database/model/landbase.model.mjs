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
               'ScopeProjectId id?', 'ValidFrom date?', 'ValidTo date?'],
        checks: ['ValidTo IS NULL OR ValidFrom IS NULL OR ValidTo >= ValidFrom'] },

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

      { name: 'IdempotencyRecord', kind: 'ten', desc: 'Khóa Idempotency-Key của API, ghi cùng transaction với thay đổi nghiệp vụ (06 §1)',
        cols: ['IdemKey str100', 'UserId id', 'Method str10', 'Path str300', 'RequestHash bin32', 'StatusCode smallint',
               'ResponseJson json?', 'ExpiresAt dt'],
        uniques: [['TenantId', 'UserId', 'IdemKey']], indexes: [['ExpiresAt']] },
    ],
  },
];
