# LANDBASE – Danh mục bảng (tự sinh)

> Sinh từ `database/model/landbase.model.mjs`. Không sửa tay.

**Tổng quan:** 215 bảng · 1165 khóa ngoại · 818 unique/index · 1002 CHECK · 201 bảng có RLS

## `core` – Nền tảng: tenant, pháp nhân, người dùng, quyền, quy tắc nghiệp vụ, sự kiện (đợt F)

### `core.Tenant` <sub>sys</sub>
Doanh nghiệp thuê bao (tenant) – gốc cô lập dữ liệu. RLS: không (danh mục toàn cục).

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantCode | nvarchar(50) |  |  |  |
| TenantName | nvarchar(255) |  |  |  |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · SUSPENDED · CLOSED |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |

**Unique:** (TenantCode)

### `core.AppUser` <sub>ten</sub>
Người dùng (nội bộ, đại lý, khách hàng, nhà cung cấp, danh tính hệ thống/agent). RLS: miễn trừ – Đăng nhập phải tìm người dùng trước khi biết tenant; chỉ Platform.Identity truy vấn (05 §4.3).

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| UserName | nvarchar(100) |  |  |  |
| Email | nvarchar(255) |  |  |  |
| NormalizedEmail | nvarchar(255) |  |  |  |
| PasswordHash | nvarchar(500) | ✓ |  |  |
| FullName | nvarchar(150) |  |  |  |
| Phone | nvarchar(30) | ✓ |  |  |
| UserType | nvarchar(30) |  | 'INTERNAL' | INTERNAL · AGENCY · CUSTOMER · VENDOR · SYSTEM |
| PartnerId | bigint | ✓ |  |  |
| CustomerId | bigint | ✓ |  |  |
| IsTenantAdmin | bit |  | 0 |  |
| IsLocked | bit |  | 0 |  |
| FailedLoginCount | int |  | 0 |  |
| LockoutEndAt | datetime2(3) | ✓ |  |  |
| LastLoginAt | datetime2(3) | ✓ |  |  |
| MustChangePassword | bit |  | 0 |  |
| PasswordChangedAt | datetime2(3) | ✓ |  |  |
| SecurityStamp | uniqueidentifier |  | newid() |  |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · INACTIVE |
| MfaSecretEnc | varbinary(128) | ✓ |  |  |
| MfaEnabled | bit |  | 0 |  |
| MfaEnabledAt | datetime2(3) | ✓ |  |  |
| MfaLastStep | bigint | ✓ |  |  |
| MfaRecoveryJson | nvarchar(max) | ✓ |  | JSON |
| PasswordResetHash | varbinary(32) | ✓ |  |  |
| PasswordResetExpiresAt | datetime2(3) | ✓ |  |  |
| PasswordResetSentAt | datetime2(3) | ✓ |  |  |
| NotifyByEmail | bit |  | 1 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, UserName); (TenantId, NormalizedEmail)

**Check:** `UserType NOT IN ('AGENCY','VENDOR') OR PartnerId IS NOT NULL`; `UserType <> 'CUSTOMER' OR CustomerId IS NOT NULL`; `MfaEnabled = 0 OR MfaSecretEnc IS NOT NULL`

### `core.UserSession` <sub>ten</sub>
Phiên đăng nhập: refresh token xoay vòng (lưu băm), phát hiện dùng lại, step-up, thu hồi. RLS: miễn trừ – Refresh token được tra cứu trước khi biết tenant; chỉ Platform.Identity truy vấn (05 §4.3).

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| UserId | bigint |  |  | → `core.AppUser` |
| RefreshTokenHash | varbinary(32) |  |  |  |
| PreviousTokenHash | varbinary(32) | ✓ |  |  |
| RefreshExpiresAt | datetime2(3) |  |  |  |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · REVOKED |
| SecurityStamp | uniqueidentifier |  |  |  |
| StepUpUntil | datetime2(3) | ✓ |  |  |
| LastSeenAt | datetime2(3) | ✓ |  |  |
| RotatedAt | datetime2(3) | ✓ |  |  |
| RevokedAt | datetime2(3) | ✓ |  |  |
| RevokeReason | nvarchar(100) | ✓ |  |  |
| IpAddress | nvarchar(64) | ✓ |  |  |
| UserAgent | nvarchar(300) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (RefreshTokenHash)

### `core.ApiClient` <sub>ten</sub>
Khoá API cho hệ thống đối tác: gắn với một tài khoản dịch vụ (UserType SYSTEM), chỉ lưu băm SHA-256 của phần bí mật. RLS: miễn trừ – Khoá API được tra cứu trước khi biết tenant; chỉ Platform.Identity truy vấn (ADR-069).

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ServiceUserId | bigint |  |  | → `core.AppUser` |
| ClientName | nvarchar(150) |  |  |  |
| KeyPrefix | nvarchar(20) |  |  |  |
| KeyHash | varbinary(32) |  |  |  |
| ExpiresAt | datetime2(3) | ✓ |  |  |
| LastUsedAt | datetime2(3) | ✓ |  |  |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · REVOKED |
| RevokedAt | datetime2(3) | ✓ |  |  |
| RevokedBy | bigint | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (KeyPrefix); (ServiceUserId)

### `core.LegalEntity` <sub>ten</sub>
Pháp nhân (thay core.Company của ConBase). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityCode | nvarchar(50) |  |  |  |
| LegalName | nvarchar(255) |  |  |  |
| ShortName | nvarchar(100) | ✓ |  |  |
| TaxCode | nvarchar(20) | ✓ |  |  |
| EnterpriseRegNo | nvarchar(50) | ✓ |  |  |
| RegisteredAddress | nvarchar(500) | ✓ |  |  |
| LegalRepName | nvarchar(150) | ✓ |  |  |
| LegalRepTitle | nvarchar(100) | ✓ |  |  |
| BaseCurrencyCode | nvarchar(3) |  | 'VND' |  |
| EntityType | nvarchar(30) |  |  | HOLDING · PROJECT_COMPANY · DISTRIBUTION · OPERATIONS · CONSTRUCTION · OTHER |
| IsDeveloper | bit |  | 0 |  |
| HasForeignInvestment | bit |  | 0 |  |
| AccountingRegime | nvarchar(30) |  | 'TT99' | TT99 |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · INACTIVE |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, LegalEntityCode); (TenantId, TaxCode) WHERE IsDeleted = 0 AND TaxCode IS NOT NULL

### `core.LegalEntityOwnership` <sub>ten</sub>
Sở hữu giữa các pháp nhân theo hiệu lực (phục vụ hợp nhất). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ParentEntityId | bigint |  |  | → `core.LegalEntity` |
| ChildEntityId | bigint |  |  | → `core.LegalEntity` |
| OwnershipPct | decimal(9,4) |  |  |  |
| VotingPct | decimal(9,4) |  |  |  |
| ConsolidationMethod | nvarchar(30) |  |  | FULL · EQUITY · NONE |
| EffectiveFrom | date |  |  |  |
| EffectiveTo | date | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Check:** `ParentEntityId <> ChildEntityId`; `OwnershipPct BETWEEN 0 AND 100`; `VotingPct BETWEEN 0 AND 100`; `EffectiveTo IS NULL OR EffectiveTo >= EffectiveFrom`

### `core.UserLegalEntity` <sub>line</sub>
Pháp nhân người dùng được truy cập. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| UserId | bigint |  |  | → `core.AppUser` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| IsDefault | bit |  | 0 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (UserId, LegalEntityId)

### `core.Role` <sub>ten</sub>
Vai trò. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| RoleCode | nvarchar(50) |  |  |  |
| RoleName | nvarchar(255) |  |  |  |
| Description | nvarchar(500) | ✓ |  |  |
| IsSystem | bit |  | 0 |  |
| RequiresMfa | bit |  | 0 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, RoleCode)

### `core.Permission` <sub>sys</sub>
Danh mục quyền {schema}.{resource}.{action} – do module đăng ký (05 §7). RLS: không (danh mục toàn cục).

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| PermissionCode | nvarchar(150) |  |  |  |
| ModuleCode | nvarchar(50) |  |  |  |
| Risk | nvarchar(30) |  | 'NORMAL' | NORMAL · SENSITIVE · CRITICAL |
| RequiresStepUp | bit |  | 0 |  |
| AllowedUserTypes | nvarchar(100) |  | 'INTERNAL,SYSTEM' |  |
| HumanOnly | bit |  | 0 |  |
| Description | nvarchar(500) | ✓ |  |  |
| RegisteredAt | datetime2(3) |  | sysutcdatetime() |  |

**Unique:** (PermissionCode)

### `core.RolePermission` <sub>line</sub>
Quyền gán cho vai trò. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| RoleId | bigint |  |  | → `core.Role` |
| PermissionId | bigint |  |  | → `core.Permission` |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (RoleId, PermissionId)

### `core.RoleAssignment` <sub>ten</sub>
Gán vai trò kèm phạm vi dữ liệu đa chiều ScopeJson (05 §3). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| UserId | bigint |  |  | → `core.AppUser` |
| RoleId | bigint |  |  | → `core.Role` |
| ScopeJson | nvarchar(max) |  |  | JSON |
| ScopeLegalEntityId | bigint | ✓ |  | → `core.LegalEntity` |
| ScopeProjectId | bigint | ✓ |  |  |
| ValidFrom | date | ✓ |  |  |
| ValidTo | date | ✓ |  |  |
| Status | nvarchar(30) |  | 'ACTIVE' | PENDING_APPROVAL · ACTIVE · REJECTED · CANCELLED |
| ApprovedBy | bigint | ✓ |  | → `core.AppUser` |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Check:** `ValidTo IS NULL OR ValidFrom IS NULL OR ValidTo >= ValidFrom`; `ApprovedBy IS NULL OR ApprovedBy <> CreatedBy`; `ApprovedBy IS NULL OR ApprovedBy <> UserId`

### `core.SigningAuthority` <sub>biz</sub>
Thẩm quyền ký chứng từ của pháp nhân (giấy ủy quyền): người lập ≠ người duyệt ≠ người được ủy quyền; thu hồi có lý do. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| UserId | bigint |  |  | → `core.AppUser` |
| DocumentScope | nvarchar(30) |  |  | SALE_CONTRACT · DEPOSIT_AGREEMENT · PURCHASE_CONTRACT · HANDOVER_MINUTES · ALL |
| MaxAmount | decimal(19,4) | ✓ |  |  |
| ProjectId | bigint | ✓ |  |  |
| AuthorizationDocNo | nvarchar(100) | ✓ |  |  |
| DocumentId | bigint | ✓ |  |  |
| ValidFrom | date |  |  |  |
| ValidTo | date | ✓ |  |  |
| Status | nvarchar(30) |  | 'PENDING_APPROVAL' | PENDING_APPROVAL · ACTIVE · REVOKED |
| ApprovedBy | bigint | ✓ |  | → `core.AppUser` |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| RevokedBy | bigint | ✓ |  | → `core.AppUser` |
| RevokedAt | datetime2(3) | ✓ |  |  |
| RevokeReason | nvarchar(1000) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Check:** `ValidTo IS NULL OR ValidTo >= ValidFrom`; `MaxAmount IS NULL OR MaxAmount > 0`; `ApprovedBy IS NULL OR ApprovedBy <> CreatedBy`; `ApprovedBy IS NULL OR ApprovedBy <> UserId`; `Status = 'PENDING_APPROVAL' OR Status = 'REVOKED' OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL)`; `Status <> 'REVOKED' OR (RevokeReason IS NOT NULL AND RevokedAt IS NOT NULL)`

### `core.BusinessRuleDefinition` <sub>sys</sub>
Định nghĩa quy tắc nghiệp vụ (đăng ký từ mã module) – ADR-005. RLS: không (danh mục toàn cục).

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| RuleCode | nvarchar(50) |  |  |  |
| Category | nvarchar(30) |  |  | LEGAL · TAX · ACCOUNTING · SALES · COLLECTION · CRM · HANDOVER · PROPERTY · SYSTEM |
| Name | nvarchar(255) |  |  |  |
| Description | nvarchar(max) |  |  |  |
| ValueSchemaJson | nvarchar(max) |  |  | JSON |
| AllowedScopes | nvarchar(200) |  |  |  |
| OwnerModule | nvarchar(50) |  |  |  |
| BlockingWhenMissing | bit |  | 1 |  |
| RegisteredAt | datetime2(3) |  | sysutcdatetime() |  |

**Unique:** (RuleCode)

### `core.BusinessRuleVersion` <sub>ten</sub>
Giá trị quy tắc theo phạm vi và hiệu lực; người lập ≠ người duyệt; bản đã duyệt bất biến. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| DefinitionId | bigint |  |  | → `core.BusinessRuleDefinition` |
| ScopeLegalEntityId | bigint | ✓ |  | → `core.LegalEntity` |
| ScopeProjectId | bigint | ✓ |  |  |
| ScopePropertyTypeId | bigint | ✓ |  |  |
| ScopeTransactionKind | nvarchar(50) | ✓ |  |  |
| ValueJson | nvarchar(max) |  |  | JSON |
| LegalReference | nvarchar(500) | ✓ |  |  |
| VersionNo | int |  |  |  |
| EffectiveFrom | date |  |  |  |
| EffectiveTo | date | ✓ |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · PENDING_APPROVAL · APPROVED · REJECTED · RETIRED |
| SubmittedBy | bigint | ✓ |  | → `core.AppUser` |
| SubmittedAt | datetime2(3) | ✓ |  |  |
| ApprovedBy | bigint | ✓ |  | → `core.AppUser` |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| ChangeNote | nvarchar(1000) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (DefinitionId, ScopeLegalEntityId, ScopeProjectId, ScopePropertyTypeId, ScopeTransactionKind, VersionNo)

**Check:** `EffectiveTo IS NULL OR EffectiveTo >= EffectiveFrom`; `ApprovedBy IS NULL OR ApprovedBy <> CreatedBy`; `Status <> 'APPROVED' OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL)`; `VersionNo > 0`

### `core.BusinessRuleEvaluation` <sub>log</sub>
Bằng chứng: phiên bản quy tắc nào đã áp cho chứng từ nào. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| RuleCode | nvarchar(50) |  |  |  |
| VersionId | bigint |  |  | → `core.BusinessRuleVersion` |
| EntityType | nvarchar(100) |  |  |  |
| EntityId | bigint |  |  |  |
| ContextJson | nvarchar(max) |  |  | JSON |
| ResultJson | nvarchar(max) |  |  | JSON |
| EvaluatedBy | bigint | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |

### `core.RuleEngineEvaluation` <sub>log</sub>
Nhật ký đánh giá bộ quy tắc tại điểm mở rộng (LIVE) và lần mô phỏng phiên bản (SIMULATION): đầu vào, phiên bản, kết quả từng quy tắc, hành động gộp; chỉ ghi thêm. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ExtensionPoint | nvarchar(50) |  |  |  |
| Mode | nvarchar(30) |  |  | LIVE · SIMULATION |
| RuleCode | nvarchar(50) |  |  |  |
| VersionId | bigint | ✓ |  | → `core.BusinessRuleVersion` |
| VersionNo | int | ✓ |  |  |
| BusinessDate | date |  |  |  |
| ScopeJson | nvarchar(max) |  |  | JSON |
| InputsJson | nvarchar(max) |  |  | JSON |
| Action | nvarchar(30) |  |  | ALLOW · WARN · REQUIRE_APPROVAL · BLOCK |
| ActionJson | nvarchar(max) |  |  | JSON |
| RulesJson | nvarchar(max) |  |  | JSON |
| FailClosed | bit |  | 0 |  |
| ErrorCode | nvarchar(100) | ✓ |  |  |
| ErrorMessage | nvarchar(2000) | ✓ |  |  |
| EntityType | nvarchar(100) | ✓ |  |  |
| EntityId | bigint | ✓ |  |  |
| EvaluatedBy | bigint | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |

**Check:** `Mode = 'LIVE' OR VersionId IS NOT NULL`

### `core.CatalogueType` <sub>sys</sub>
Loại danh mục động do module sở hữu đăng ký trong mã (nguồn lead, loại hoạt động, nhóm con ticket…) – không gồm danh mục quyết định logic hệ thống (ADR-082). RLS: không (danh mục toàn cục).

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TypeCode | nvarchar(50) |  |  |  |
| OwnerModule | nvarchar(50) |  |  |  |
| Name | nvarchar(255) |  |  |  |
| Description | nvarchar(1000) | ✓ |  |  |
| AllowCustomItems | bit |  | 1 |  |
| AllowChildren | bit |  | 0 |  |
| AllowColor | bit |  | 0 |  |
| SystemItemsLocked | bit |  | 0 |  |
| RegisteredAt | datetime2(3) |  | sysutcdatetime() |  |

**Unique:** (TypeCode)

### `core.CatalogueItem` <sub>ten</sub>
Mục danh mục của tenant: mã bất biến, nhãn tiếng Việt, thứ tự, đang dùng / ngưng dùng (ẩn khi nhập mới, giữ lịch sử), tối đa 2 cấp, màu tùy chọn. Mục hệ thống không xóa; mục đã dùng không xóa. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| TypeId | bigint |  |  | → `core.CatalogueType` |
| ItemCode | nvarchar(50) |  |  |  |
| Label | nvarchar(255) |  |  |  |
| SortOrder | int |  | 0 |  |
| ParentItemId | bigint | ✓ |  | → `core.CatalogueItem` |
| ColorHex | nvarchar(7) | ✓ |  |  |
| IsActive | bit |  | 1 |  |
| IsSystem | bit |  | 0 |  |
| FirstUsedAt | datetime2(3) | ✓ |  |  |
| DeactivatedAt | datetime2(3) | ✓ |  |  |
| DeactivatedBy | bigint | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, TypeId, ItemCode)

**Check:** `ParentItemId IS NULL OR ParentItemId <> Id`; `SortOrder BETWEEN 0 AND 100000`; `ColorHex IS NULL OR ColorHex LIKE '#[0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f]'`; `IsActive = 1 OR DeactivatedAt IS NOT NULL`

### `core.OutboxMessage` <sub>line</sub>
Hộp thư đi: sự kiện tích hợp ghi cùng transaction nghiệp vụ (ADR-003). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| EventId | uniqueidentifier |  |  |  |
| EventType | nvarchar(150) |  |  |  |
| EventVersion | int |  |  |  |
| LegalEntityId | bigint | ✓ |  |  |
| PayloadJson | nvarchar(max) |  |  | JSON |
| CorrelationId | nvarchar(64) | ✓ |  |  |
| OccurredAt | datetime2(3) |  |  |  |
| Status | nvarchar(30) |  | 'PENDING' | PENDING · PUBLISHED · FAILED |
| Attempts | int |  | 0 |  |
| NextAttemptAt | datetime2(3) | ✓ |  |  |
| PublishedAt | datetime2(3) | ✓ |  |  |
| LastError | nvarchar(2000) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (EventId)

### `core.InboxMessage` <sub>line</sub>
Hộp thư đến: chống xử lý trùng một sự kiện theo từng handler. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| EventId | uniqueidentifier |  |  |  |
| Handler | nvarchar(200) |  |  |  |
| ProcessedAt | datetime2(3) |  |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (Handler, EventId)

### `core.AuditLog` <sub>log</sub>
Nhật ký thao tác + dữ liệu trước/sau thay đổi. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint | ✓ |  |  |
| UserId | bigint | ✓ |  |  |
| Action | nvarchar(50) |  |  |  |
| EntityName | nvarchar(100) |  |  |  |
| EntityId | bigint | ✓ |  |  |
| BeforeJson | nvarchar(max) | ✓ |  |  |
| AfterJson | nvarchar(max) | ✓ |  |  |
| IpAddress | nvarchar(64) | ✓ |  |  |
| CorrelationId | nvarchar(64) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |

### `core.Notification` <sub>ten</sub>
Thông báo trong ứng dụng cho từng người dùng (ghi cùng transaction nghiệp vụ). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| UserId | bigint |  |  | → `core.AppUser` |
| Category | nvarchar(50) |  |  |  |
| Title | nvarchar(300) |  |  |  |
| Body | nvarchar(2000) | ✓ |  |  |
| EntityType | nvarchar(100) | ✓ |  |  |
| EntityId | bigint | ✓ |  |  |
| ReadAt | datetime2(3) | ✓ |  |  |
| EmailedAt | datetime2(3) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

### `core.MessageLog` <sub>log</sub>
Tin SMS / Zalo OA đã gửi (ADR-064): không lưu nội dung, chỉ số che, mẫu, kết quả nhà cung cấp. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| Channel | nvarchar(30) |  |  | SMS · ZALO |
| PhoneMasked | nvarchar(20) |  |  |  |
| TemplateCode | nvarchar(100) | ✓ |  |  |
| Status | nvarchar(30) |  |  | SENT · FAILED |
| ProviderMessageId | nvarchar(100) | ✓ |  |  |
| Error | nvarchar(500) | ✓ |  |  |
| SourceType | nvarchar(100) | ✓ |  |  |
| SourceId | bigint | ✓ |  |  |
| SentBy | bigint | ✓ |  | → `core.AppUser` |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |

### `core.MessageAutomation` <sub>ten</sub>
Tự động gửi tin SMS / Zalo theo lịch (ADR-066): sinh nhật, nhắc hạn thanh toán, nhắc lịch bàn giao. Tắt mặc định. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| Code | nvarchar(30) |  |  | BIRTHDAY · PAYMENT_DUE · HANDOVER_APPOINTMENT |
| IsEnabled | bit |  | 0 |  |
| Channel | nvarchar(30) |  |  | SMS · ZALO |
| DaysBefore | smallint |  | 0 |  |
| SendHour | smallint |  | 9 |  |
| SmsText | nvarchar(1000) | ✓ |  |  |
| TemplateId | nvarchar(100) | ✓ |  |  |
| LastRunDate | date | ✓ |  |  |
| UpdatedByUser | bigint | ✓ |  | → `core.AppUser` |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, Code)

**Check:** `DaysBefore BETWEEN 0 AND 60`; `SendHour BETWEEN 7 AND 20`; `IsEnabled = 0 OR (Channel = 'SMS' AND SmsText IS NOT NULL) OR (Channel = 'ZALO' AND TemplateId IS NOT NULL)`

### `core.MessageAutomationSent` <sub>log</sub>
Mỗi đối tượng chỉ nhận một tin tự động cho mỗi lần (khóa: khách + năm sinh nhật, đợt thanh toán, lần bàn giao + giờ hẹn). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| Code | nvarchar(50) |  |  |  |
| TargetKey | nvarchar(100) |  |  |  |
| Status | nvarchar(30) |  |  | SENT · FAILED · SKIPPED |
| Reason | nvarchar(100) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |

**Unique:** (TenantId, Code, TargetKey)

### `core.AutomationRule` <sub>biz</sub>
Quy tắc tự động hoá do doanh nghiệp cấu hình (ADR-081): "Khi [sự kiện] và [điều kiện] thì [hành động]" theo pháp nhân / dự án. Chỉ chạy phiên bản đã kích hoạt bởi người thứ hai. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| Name | nvarchar(200) |  |  |  |
| Description | nvarchar(1000) | ✓ |  |  |
| ProjectId | bigint | ✓ |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · ACTIVE · PAUSED |
| ActiveVersionId | bigint | ✓ |  |  |
| LatestVersionNo | int |  | 0 |  |
| PausedAt | datetime2(3) | ✓ |  |  |
| PausedBy | bigint | ✓ |  | → `core.AppUser` |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Check:** `Status = 'DRAFT' OR ActiveVersionId IS NOT NULL`; `LatestVersionNo >= 0`

### `core.AutomationRuleVersion` <sub>ten</sub>
Phiên bản quy tắc tự động hoá: sự kiện kích hoạt (mã trong danh mục), điều kiện có cấu trúc, hành động an toàn; người lập / trình ≠ người kích hoạt; bản đã kích hoạt bất biến. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| RuleId | bigint |  |  | → `core.AutomationRule` |
| VersionNo | int |  |  |  |
| TriggerCode | nvarchar(50) |  |  |  |
| TriggerOffset | int | ✓ |  |  |
| ConditionJson | nvarchar(max) |  |  | JSON |
| ActionsJson | nvarchar(max) |  |  | JSON |
| MaxPerHour | int |  | 60 |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · SUBMITTED · ACTIVE · SUPERSEDED · REJECTED |
| SubmittedBy | bigint | ✓ |  | → `core.AppUser` |
| SubmittedAt | datetime2(3) | ✓ |  |  |
| ActivatedBy | bigint | ✓ |  | → `core.AppUser` |
| ActivatedAt | datetime2(3) | ✓ |  |  |
| RejectedBy | bigint | ✓ |  | → `core.AppUser` |
| RejectReason | nvarchar(1000) | ✓ |  |  |
| ChangeNote | nvarchar(1000) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (RuleId, VersionNo)

**Check:** `VersionNo > 0`; `MaxPerHour BETWEEN 1 AND 1000`; `ActivatedBy IS NULL OR ActivatedBy <> CreatedBy`; `ActivatedBy IS NULL OR ActivatedBy <> SubmittedBy`; `Status NOT IN ('ACTIVE','SUPERSEDED') OR (ActivatedBy IS NOT NULL AND ActivatedAt IS NOT NULL)`

### `core.AutomationExecution` <sub>line</sub>
Nhật ký thực thi tự động hoá: một dòng cho mỗi (phiên bản quy tắc, sự kiện, đối tượng, hành động) – khoá duy nhất chống chạy trùng; hành động trễ chờ ở PENDING và được kiểm tra lại điều kiện khi đến giờ. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| RuleId | bigint |  |  | → `core.AutomationRule` |
| VersionId | bigint |  |  | → `core.AutomationRuleVersion` |
| LegalEntityId | bigint | ✓ |  |  |
| TriggerCode | nvarchar(50) |  |  |  |
| EventKey | nvarchar(150) |  |  |  |
| TargetKey | nvarchar(100) |  |  |  |
| ActionNo | smallint |  |  |  |
| ActionType | nvarchar(30) |  |  |  |
| Status | nvarchar(30) |  |  | PENDING · DONE · SKIPPED_CONDITION · SKIPPED_CONSENT · SKIPPED_RATE_LIMIT · SKIPPED_LOOP · FAILED · CANCELLED |
| Reason | nvarchar(500) | ✓ |  |  |
| RunAt | datetime2(3) |  |  |  |
| ExecutedAt | datetime2(3) | ✓ |  |  |
| EntityType | nvarchar(100) |  |  |  |
| EntityId | bigint |  |  |  |
| ChainDepth | smallint |  | 0 |  |
| FactJson | nvarchar(max) |  |  | JSON |
| ResultRef | nvarchar(100) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, VersionId, EventKey, TargetKey, ActionNo)

**Check:** `ActionNo >= 0`; `ChainDepth >= 0`

### `core.IntegrationToken` <sub>sys</sub>
Token truy cập nhà cung cấp tự làm mới (Zalo OA, ADR-064) – mã hóa; không có giá trị trong cấu hình sau lần đầu. RLS: không (danh mục toàn cục).

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| Provider | nvarchar(50) |  |  |  |
| AccessTokenEnc | varbinary(4000) | ✓ |  |  |
| RefreshTokenEnc | varbinary(4000) | ✓ |  |  |
| AccessExpiresAt | datetime2(3) | ✓ |  |  |
| UpdatedAt | datetime2(3) | ✓ |  |  |

**Unique:** (Provider)

### `core.IdempotencyRecord` <sub>ten</sub>
Khóa Idempotency-Key của API, ghi cùng transaction với thay đổi nghiệp vụ (06 §1). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| IdemKey | nvarchar(100) |  |  |  |
| UserId | bigint |  |  |  |
| Method | nvarchar(10) |  |  |  |
| Path | nvarchar(300) |  |  |  |
| RequestHash | varbinary(32) |  |  |  |
| StatusCode | smallint |  |  |  |
| ResponseJson | nvarchar(max) | ✓ |  | JSON |
| ExpiresAt | datetime2(3) |  |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, UserId, IdemKey)

### `core.CustomFieldDefinition` <sub>ten</sub>
Trường dữ liệu tùy chỉnh do doanh nghiệp khai báo theo loại đối tượng (ADR-079): mã bất biến, kiểu không đổi khi đã có giá trị, không xóa (ngừng dùng). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| EntityType | nvarchar(50) |  |  |  |
| FieldCode | nvarchar(50) |  |  |  |
| Label | nvarchar(200) |  |  |  |
| DataType | nvarchar(30) |  |  | TEXT · LONG_TEXT · NUMBER · MONEY · DATE · BOOLEAN · SELECT · MULTI_SELECT · USER |
| IsRequired | bit |  | 0 |  |
| Decimals | smallint | ✓ |  |  |
| MinValue | decimal(19,6) | ✓ |  |  |
| MaxValue | decimal(19,6) | ✓ |  |  |
| MaxLength | int | ✓ |  |  |
| ValidationPreset | nvarchar(50) | ✓ |  |  |
| DefaultValueJson | nvarchar(1000) | ✓ |  |  |
| HelpText | nvarchar(500) | ✓ |  |  |
| GroupName | nvarchar(100) | ✓ |  |  |
| DisplayOrder | int |  | 0 |  |
| ScopeProjectIdsJson | nvarchar(max) | ✓ |  | JSON |
| ScopePropertyTypeIdsJson | nvarchar(max) | ✓ |  | JSON |
| IsSensitive | bit |  | 0 |  |
| IsActive | bit |  | 1 |  |
| DataClassification | nvarchar(30) |  | 'THONG_THUONG' | THONG_THUONG · NHAY_CAM |
| ProcessingPurpose | nvarchar(500) | ✓ |  |  |
| LockAfterSign | bit |  | 1 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, EntityType, FieldCode)

**Check:** `Decimals IS NULL OR Decimals BETWEEN 0 AND 6`; `MaxLength IS NULL OR MaxLength BETWEEN 1 AND 4000`; `MinValue IS NULL OR MaxValue IS NULL OR MaxValue >= MinValue`; `(IsSensitive = 1 AND DataClassification = 'NHAY_CAM') OR (IsSensitive = 0 AND DataClassification = 'THONG_THUONG')`

### `core.TenantSetting` <sub>ten</sub>
Cài đặt theo doanh nghiệp của một tính năng (khoá + JSON do dịch vụ sở hữu kiểm tra): nhóm tuổi nợ, giờ im lặng / giới hạn gửi tin tự động, cách đọc số bằng chữ. Mọi thay đổi ghi audit. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| SettingKey | nvarchar(50) |  |  |  |
| ValueJson | nvarchar(max) |  |  | JSON |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, SettingKey)

### `core.BusinessProfile` <sub>ten</sub>
Hồ sơ mô hình kinh doanh (ADR-112): loại hình doanh nghiệp đã chọn của tenant (dòng không có pháp nhân) và của từng pháp nhân khi khác tenant; số phiên bản cấu hình tăng mỗi lần đổi. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ScopeLegalEntityId | bigint | ✓ |  | → `core.LegalEntity` |
| EnterpriseTypesJson | nvarchar(max) |  |  | JSON |
| PrimaryEnterpriseType | nvarchar(50) | ✓ |  |  |
| Notes | nvarchar(1000) | ✓ |  |  |
| ConfigVersionNo | int |  | 0 |  |
| CatalogueVersion | nvarchar(30) |  |  |  |
| SetupCompletedAt | datetime2(3) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, ScopeLegalEntityId)

**Check:** `ConfigVersionNo >= 0`; `ScopeLegalEntityId IS NULL OR ConfigVersionNo = 0`

### `core.BusinessModuleSetting` <sub>ten</sub>
Bật / tắt phân hệ nghiệp vụ theo tenant (ADR-112) kèm lý do; không có dòng = đang bật. Chỉ ẩn menu – không đổi quyền, không xóa dữ liệu. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ModuleKey | nvarchar(50) |  |  |  |
| IsEnabled | bit |  | 1 |  |
| Reason | nvarchar(1000) |  |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, ModuleKey)

### `core.BusinessConfigChange` <sub>log</sub>
Lịch sử thay đổi cấu hình mô hình kinh doanh (ADR-112): phiên bản, loại thay đổi, trước / sau, lý do, người đổi. Chỉ ghi thêm. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| VersionNo | int |  |  |  |
| ChangeType | nvarchar(30) |  |  | PROFILE · LEGAL_ENTITY_PROFILE · MODULE · APPLY_RECOMMENDATION |
| ScopeLegalEntityId | bigint | ✓ |  |  |
| ModuleKey | nvarchar(50) | ✓ |  |  |
| BeforeJson | nvarchar(max) | ✓ |  | JSON |
| AfterJson | nvarchar(max) |  |  | JSON |
| Reason | nvarchar(1000) |  |  |  |
| CatalogueVersion | nvarchar(30) |  |  |  |
| ChangedBy | bigint |  |  | → `core.AppUser` |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |

**Unique:** (TenantId, VersionNo)

**Check:** `VersionNo > 0`

### `core.CustomFieldOption` <sub>line</sub>
Lựa chọn của trường SELECT / MULTI_SELECT: mã bất biến, ngừng dùng thay vì xóa khi đã có giá trị. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| FieldId | bigint |  |  | → `core.CustomFieldDefinition` |
| OptionCode | nvarchar(50) |  |  |  |
| Label | nvarchar(200) |  |  |  |
| DisplayOrder | int |  | 0 |  |
| IsActive | bit |  | 1 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (FieldId, OptionCode)

### `core.CustomFieldValue` <sub>line</sub>
Giá trị trường tùy chỉnh: một dòng cho mỗi đối tượng + trường, cột theo kiểu để lọc / báo cáo; chỉ ghi qua dịch vụ nền tảng. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| EntityType | nvarchar(50) |  |  |  |
| EntityId | bigint |  |  |  |
| FieldId | bigint |  |  | → `core.CustomFieldDefinition` |
| ValueText | nvarchar(4000) | ✓ |  |  |
| ValueNumber | decimal(19,6) | ✓ |  |  |
| ValueDate | date | ✓ |  |  |
| ValueBool | bit | ✓ |  |  |
| ValueUserId | bigint | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (FieldId, EntityId)

### `core.FormulaVariable` <sub>ten</sub>
Từ điển biến của công thức (ADR-091): mã và kiểu bất biến, đơn vị, nguồn (nhập tay / trường hệ thống trong danh mục khai báo bằng mã – không SQL tự do), giá trị mặc định, bắt buộc, quyền truy cập. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| VariableCode | nvarchar(50) |  |  |  |
| Name | nvarchar(200) |  |  |  |
| Description | nvarchar(1000) | ✓ |  |  |
| DataType | nvarchar(30) |  |  | DECIMAL · INTEGER · DATE · BOOLEAN · STRING |
| Unit | nvarchar(50) | ✓ |  |  |
| SourceType | nvarchar(30) |  | 'INPUT' | INPUT · SYSTEM |
| SystemFieldKey | nvarchar(100) | ✓ |  |  |
| DefaultValue | nvarchar(500) | ✓ |  |  |
| AllowedValuesJson | nvarchar(max) | ✓ |  | JSON |
| IsRequired | bit |  | 0 |  |
| AccessPermission | nvarchar(150) | ✓ |  |  |
| IsActive | bit |  | 1 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, VariableCode)

**Check:** `(SourceType = 'INPUT' AND SystemFieldKey IS NULL) OR (SourceType = 'SYSTEM' AND SystemFieldKey IS NOT NULL)`

### `core.Formula` <sub>ten</sub>
Công thức tính do doanh nghiệp cấu hình (ADR-091): mã bất biến, nhóm nghiệp vụ, kiểu kết quả bất biến; nội dung nằm ở các phiên bản. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| FormulaCode | nvarchar(50) |  |  |  |
| Name | nvarchar(200) |  |  |  |
| GroupCode | nvarchar(50) |  |  |  |
| Description | nvarchar(1000) | ✓ |  |  |
| ResultType | nvarchar(30) |  |  | DECIMAL · INTEGER · DATE · BOOLEAN · STRING |
| Unit | nvarchar(50) | ✓ |  |  |
| LatestVersionNo | int |  | 0 |  |
| IsActive | bit |  | 1 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, FormulaCode)

**Check:** `LatestVersionNo >= 0`

### `core.FormulaVersion` <sub>ten</sub>
Phiên bản công thức: biểu thức, điều kiện áp dụng, phạm vi (pháp nhân / dự án tùy chọn), hiệu lực, làm tròn, căn cứ pháp lý. NHÁP → (xác nhận, ADR-092) ĐÃ DUYỆT → HẾT HIỆU LỰC; CHỜ DUYỆT chỉ còn ở dữ liệu cũ; ApprovedBy/ApprovedAt = người / lúc xác nhận; rời nháp thì bất biến (trigger). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| FormulaId | bigint |  |  | → `core.Formula` |
| VersionNo | int |  |  |  |
| Expression | nvarchar(4000) |  |  |  |
| ConditionExpression | nvarchar(2000) | ✓ |  |  |
| ScopeLegalEntityId | bigint | ✓ |  | → `core.LegalEntity` |
| ScopeProjectId | bigint | ✓ |  |  |
| EffectiveFrom | date |  |  |  |
| EffectiveTo | date | ✓ |  |  |
| ResultDecimals | smallint | ✓ |  |  |
| RoundingMode | nvarchar(30) |  | 'UP' | HALF_UP · HALF_EVEN · DOWN · UP |
| LegalBasis | nvarchar(1000) | ✓ |  |  |
| ChangeNote | nvarchar(1000) | ✓ |  |  |
| VariablesJson | nvarchar(max) | ✓ |  | JSON |
| ReferencesJson | nvarchar(max) | ✓ |  | JSON |
| SourceVersionId | bigint | ✓ |  | → `core.FormulaVersion` |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · PENDING · APPROVED · EXPIRED |
| SubmittedBy | bigint | ✓ |  | → `core.AppUser` |
| SubmittedAt | datetime2(3) | ✓ |  |  |
| ApprovedBy | bigint | ✓ |  | → `core.AppUser` |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| ExpiredBy | bigint | ✓ |  | → `core.AppUser` |
| ExpiredAt | datetime2(3) | ✓ |  |  |
| ReturnNote | nvarchar(1000) | ✓ |  |  |
| ExpireReason | nvarchar(1000) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (FormulaId, VersionNo)

**Check:** `VersionNo > 0`; `EffectiveTo IS NULL OR EffectiveTo >= EffectiveFrom`; `ResultDecimals IS NULL OR ResultDecimals BETWEEN -12 AND 10`; `Status NOT IN ('APPROVED','EXPIRED') OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL)`; `Status <> 'EXPIRED' OR ExpiredAt IS NOT NULL`

### `core.FormulaEvaluation` <sub>log</sub>
Ảnh chụp một lần tính dùng cho chứng từ (ADR-091): mã, phiên bản, nguyên văn biểu thức / điều kiện, công thức lồng, đầu vào (giá trị + nguồn), kết quả, từng bước tính. Không sửa, không xóa – cập nhật công thức không đổi kết quả đã dùng. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| FormulaId | bigint |  |  | → `core.Formula` |
| VersionId | bigint |  |  | → `core.FormulaVersion` |
| FormulaCode | nvarchar(50) |  |  |  |
| VersionNo | int |  |  |  |
| ExpressionText | nvarchar(4000) |  |  |  |
| ConditionText | nvarchar(2000) | ✓ |  |  |
| AsOfDate | date |  |  |  |
| ScopeLegalEntityId | bigint | ✓ |  |  |
| ScopeProjectId | bigint | ✓ |  |  |
| ResultType | nvarchar(20) |  |  |  |
| ResultValue | nvarchar(500) | ✓ |  |  |
| InputsJson | nvarchar(max) |  |  | JSON |
| DependenciesJson | nvarchar(max) | ✓ |  | JSON |
| TraceJson | nvarchar(max) |  |  | JSON |
| SourceType | nvarchar(100) |  |  |  |
| SourceId | bigint |  |  |  |
| EvaluatedBy | bigint | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |

### `core.AdminUnitRelease` <sub>sys</sub>
Một lần nạp danh mục đơn vị hành chính (gieo bằng migration hoặc nhập tệp): văn bản nguồn, ngày hiệu lực, nguồn dữ liệu (URL, commit), số đơn vị – truy vết nguồn gốc dữ liệu. RLS: không (danh mục toàn cục).

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| ReleaseCode | nvarchar(50) |  |  |  |
| SourceDocument | nvarchar(200) |  |  |  |
| EffectiveFrom | date |  |  |  |
| SourceUrl | nvarchar(500) | ✓ |  |  |
| SourceCommit | nvarchar(64) | ✓ |  |  |
| Note | nvarchar(2000) | ✓ |  |  |
| ProvinceCount | int |  |  |  |
| CommuneCount | int |  |  |  |
| ChangedUnitCount | int |  |  |  |
| LoadedVia | nvarchar(30) |  |  | SEED · IMPORT |
| ImportTenantId | bigint | ✓ |  |  |
| ImportId | bigint | ✓ |  |  |
| ImportedBy | bigint | ✓ |  |  |
| LoadedAt | datetime2(3) |  | sysutcdatetime() |  |
| CountCheckJson | nvarchar(max) | ✓ |  | JSON |

**Unique:** (ReleaseCode)

**Check:** `ProvinceCount >= 0`; `CommuneCount >= 0`; `ChangedUnitCount >= 0`; `LoadedVia = 'SEED' OR (ImportTenantId IS NOT NULL AND ImportId IS NOT NULL AND ImportedBy IS NOT NULL)`

### `core.AdminUnit` <sub>sys</sub>
Đơn vị hành chính theo hiệu lực: cấp tỉnh (TINH / THANH_PHO_TRUNG_UONG) và cấp xã (XA / PHUONG / DAC_KHU, thuộc một tỉnh). Một mã có thể có nhiều phiên bản (đổi tên / loại) không chồng thời gian. RLS: không (danh mục toàn cục).

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| UnitLevel | nvarchar(30) |  |  | PROVINCE · COMMUNE |
| UnitCode | nvarchar(10) |  |  |  |
| UnitName | nvarchar(150) |  |  |  |
| FullName | nvarchar(200) |  |  |  |
| UnitType | nvarchar(30) |  |  | TINH · THANH_PHO_TRUNG_UONG · XA · PHUONG · DAC_KHU |
| ParentCode | nvarchar(10) | ✓ |  |  |
| EffectiveFrom | date |  |  |  |
| EffectiveTo | date | ✓ |  |  |
| ReleaseId | bigint |  |  | → `core.AdminUnitRelease` |
| ClosedByReleaseId | bigint | ✓ |  | → `core.AdminUnitRelease` |
| SourceDocument | nvarchar(200) |  |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |

**Unique:** (UnitLevel, UnitCode, EffectiveFrom)

**Check:** `(UnitLevel = 'PROVINCE' AND UnitType IN ('TINH','THANH_PHO_TRUNG_UONG') AND ParentCode IS NULL) OR (UnitLevel = 'COMMUNE' AND UnitType IN ('XA','PHUONG','DAC_KHU') AND ParentCode IS NOT NULL)`; `EffectiveTo IS NULL OR EffectiveTo > EffectiveFrom`; `EffectiveTo IS NULL OR ClosedByReleaseId IS NOT NULL`

### `core.LegalLimit` <sub>sys</sub>
Trần / mức pháp định toàn hệ thống theo ngày hiệu lực (lãi chậm trả tối đa khi có thỏa thuận, lãi khi không thỏa thuận, trần phạt vi phạm thương mại…): mã, giá trị %, căn cứ, hiệu lực. Chỉ đọc với ứng dụng; đổi bằng migration. RLS: không (danh mục toàn cục).

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| LimitCode | nvarchar(50) |  |  |  |
| LimitName | nvarchar(200) |  |  |  |
| ValuePct | decimal(9,4) |  |  |  |
| EffectiveFrom | date |  |  |  |
| EffectiveTo | date | ✓ |  |  |
| LegalReference | nvarchar(500) |  |  |  |
| Note | nvarchar(1000) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |

**Unique:** (LimitCode, EffectiveFrom)

**Check:** `ValuePct >= 0`; `EffectiveTo IS NULL OR EffectiveTo >= EffectiveFrom`

### `core.AdminUnitImport` <sub>ten</sub>
Lần nhập tệp danh mục đơn vị hành chính chính thức (CSV / XLSX): kiểm tra, xem trước thay đổi, ghi nhận hoặc bỏ – nhật ký đầy đủ người nhập, tệp (SHA-256), văn bản nguồn. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| FileName | nvarchar(255) |  |  |  |
| FileSha256 | nvarchar(64) |  |  |  |
| SourceDocument | nvarchar(200) |  |  |  |
| EffectiveFrom | date |  |  |  |
| Note | nvarchar(2000) | ✓ |  |  |
| ExpectedProvinceCount | int |  |  |  |
| ExpectedCommuneCount | int | ✓ |  |  |
| BaseReleaseId | bigint | ✓ |  | → `core.AdminUnitRelease` |
| Status | nvarchar(30) |  | 'PREVIEWED' | PREVIEWED · COMMITTED · DISCARDED |
| TotalRows | int |  |  |  |
| ProvinceCount | int |  |  |  |
| CommuneCount | int |  |  |  |
| ErrorCount | int |  |  |  |
| AddedCount | int |  |  |  |
| ChangedCount | int |  |  |  |
| ClosedCount | int |  |  |  |
| UnchangedCount | int |  |  |  |
| ErrorsJson | nvarchar(max) | ✓ |  | JSON |
| CommittedBy | bigint | ✓ |  | → `core.AppUser` |
| CommittedAt | datetime2(3) | ✓ |  |  |
| ReleaseId | bigint | ✓ |  | → `core.AdminUnitRelease` |
| DiscardedBy | bigint | ✓ |  | → `core.AppUser` |
| DiscardedAt | datetime2(3) | ✓ |  |  |
| CountCheckJson | nvarchar(max) | ✓ |  | JSON |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Check:** `ExpectedProvinceCount > 0`; `Status <> 'COMMITTED' OR (ErrorCount = 0 AND CommittedBy IS NOT NULL AND CommittedAt IS NOT NULL AND ReleaseId IS NOT NULL)`; `Status <> 'DISCARDED' OR (DiscardedBy IS NOT NULL AND DiscardedAt IS NOT NULL)`

### `core.AdminUnitImportRow` <sub>line</sub>
Dòng đã kiểm tra của một lần nhập và loại thay đổi so với danh mục đang hiệu lực (thêm / đổi / đóng / giữ nguyên). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ImportId | bigint |  |  | → `core.AdminUnitImport` |
| LineNumber | int |  |  |  |
| UnitLevel | nvarchar(30) |  |  | PROVINCE · COMMUNE |
| UnitCode | nvarchar(10) |  |  |  |
| UnitName | nvarchar(150) |  |  |  |
| FullName | nvarchar(200) |  |  |  |
| UnitType | nvarchar(30) |  |  | TINH · THANH_PHO_TRUNG_UONG · XA · PHUONG · DAC_KHU |
| ParentCode | nvarchar(10) | ✓ |  |  |
| ChangeKind | nvarchar(30) |  |  | ADDED · CHANGED · CLOSED · UNCHANGED |
| PreviousFullName | nvarchar(200) | ✓ |  |  |
| PreviousUnitType | nvarchar(30) | ✓ |  |  |
| PreviousParentCode | nvarchar(10) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (ImportId, UnitLevel, UnitCode)

## `wf` – Nền tảng: workflow phê duyệt (định nghĩa có phiên bản, nhiệm vụ, ủy quyền) (đợt F)

### `wf.WorkflowDefinition` <sub>ten</sub>
Định nghĩa chuỗi duyệt theo loại chứng từ, biến thể, pháp nhân, khoảng giá trị; lưu = phiên bản mới. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| WorkflowCode | nvarchar(50) |  |  |  |
| WorkflowName | nvarchar(255) |  |  |  |
| DocumentType | nvarchar(50) |  |  |  |
| Variant | nvarchar(50) | ✓ |  |  |
| LegalEntityId | bigint | ✓ |  | → `core.LegalEntity` |
| MinAmount | decimal(19,4) | ✓ |  |  |
| MaxAmount | decimal(19,4) | ✓ |  |  |
| Priority | int |  | 0 |  |
| VersionNo | int |  |  |  |
| IsActive | bit |  | 1 |  |
| AllowSelfApproval | bit |  | 0 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, WorkflowCode, VersionNo)

**Check:** `MinAmount IS NULL OR MaxAmount IS NULL OR MaxAmount >= MinAmount`; `VersionNo > 0`; `Priority BETWEEN 0 AND 1000`

### `wf.WorkflowStep` <sub>line</sub>
Bước duyệt: tuần tự theo StepNo; nhiều người duyệt song song trong một bước (ANY/ALL). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| DefinitionId | bigint |  |  | → `wf.WorkflowDefinition` |
| StepNo | int |  |  |  |
| StepName | nvarchar(255) |  |  |  |
| ApprovalMode | nvarchar(30) |  | 'ANY' | ANY · ALL |
| ApproverType | nvarchar(30) |  |  | ROLE · USER · TENANT_ADMIN · DEPARTMENT_HEAD · DIRECT_MANAGER |
| ApproverRoleId | bigint | ✓ |  | → `core.Role` |
| ApproverUserId | bigint | ✓ |  | → `core.AppUser` |
| MinAmount | decimal(19,4) | ✓ |  |  |
| SlaHours | int | ✓ |  |  |
| AllowDelegate | bit |  | 1 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (DefinitionId, StepNo)

**Check:** `ApproverType <> 'ROLE' OR ApproverRoleId IS NOT NULL`; `ApproverType <> 'USER' OR ApproverUserId IS NOT NULL`; `StepNo > 0`; `SlaHours IS NULL OR SlaHours > 0`

### `wf.WorkflowInstance` <sub>ten</sub>
Một lần trình duyệt một chứng từ; giữ định nghĩa đã chọn lúc trình. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| DefinitionId | bigint |  |  | → `wf.WorkflowDefinition` |
| DocumentType | nvarchar(50) |  |  |  |
| DocumentId | bigint |  |  |  |
| DocumentNo | nvarchar(50) | ✓ |  |  |
| Title | nvarchar(300) |  |  |  |
| Amount | decimal(19,4) | ✓ |  |  |
| LegalEntityId | bigint | ✓ |  | → `core.LegalEntity` |
| Variant | nvarchar(50) | ✓ |  |  |
| ExcludedUserIdsJson | nvarchar(max) | ✓ |  | JSON |
| CurrentStepNo | int |  | 0 |  |
| SubmittedBy | bigint |  |  | → `core.AppUser` |
| SubmittedAt | datetime2(3) |  |  |  |
| CompletedAt | datetime2(3) | ✓ |  |  |
| Status | nvarchar(30) |  | 'PENDING' | PENDING · APPROVED · REJECTED · RETURNED · CANCELLED |
| AllowSelfApproval | bit |  | 0 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, DocumentType, DocumentId) WHERE IsDeleted = 0 AND Status = 'PENDING'

### `wf.WorkflowTask` <sub>line</sub>
Nhiệm vụ duyệt của từng người. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| InstanceId | bigint |  |  | → `wf.WorkflowInstance` |
| StepId | bigint |  |  | → `wf.WorkflowStep` |
| StepNo | int |  |  |  |
| AssigneeUserId | bigint |  |  | → `core.AppUser` |
| DelegatedFromUserId | bigint | ✓ |  | → `core.AppUser` |
| DueAt | datetime2(3) | ✓ |  |  |
| ActedAt | datetime2(3) | ✓ |  |  |
| Comment | nvarchar(2000) | ✓ |  |  |
| RemindedAt | datetime2(3) | ✓ |  |  |
| EscalatedAt | datetime2(3) | ✓ |  |  |
| Status | nvarchar(30) |  | 'PENDING' | PENDING · APPROVED · REJECTED · RETURNED · DELEGATED · SKIPPED · CANCELLED |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

### `wf.WorkflowHistory` <sub>log</sub>
Lịch sử phê duyệt (chỉ ghi thêm). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| InstanceId | bigint |  |  | → `wf.WorkflowInstance` |
| TaskId | bigint | ✓ |  | → `wf.WorkflowTask` |
| Action | nvarchar(30) |  |  | SUBMIT · APPROVE · REJECT · RETURN · DELEGATE · REASSIGN · CANCEL · WITHDRAW · COMPLETE · REMIND · ESCALATE |
| ActorUserId | bigint | ✓ |  | → `core.AppUser` |
| Comment | nvarchar(2000) | ✓ |  |  |
| IsSelfApproval | bit |  | 0 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |

### `wf.ApprovalDelegation` <sub>ten</sub>
Ủy quyền duyệt theo thời gian (vắng mặt). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| FromUserId | bigint |  |  | → `core.AppUser` |
| ToUserId | bigint |  |  | → `core.AppUser` |
| DocumentType | nvarchar(50) | ✓ |  |  |
| StartDate | date |  |  |  |
| EndDate | date |  |  |  |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · CANCELLED |
| Reason | nvarchar(500) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Check:** `EndDate >= StartDate`; `FromUserId <> ToUserId`

## `doc` – Nền tảng: tài liệu (tệp có phiên bản, lưu ngoài CSDL, tải qua URL có hạn) (đợt F)

### `doc.Document` <sub>biz</sub>
Tài liệu thuộc một pháp nhân; module nghiệp vụ tham chiếu bằng DocumentId (02 §5). RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| Title | nvarchar(300) |  |  |  |
| Category | nvarchar(30) |  |  | LEGAL · CONTRACT · IDENTITY · PROPERTY · HANDOVER · TEMPLATE · FINANCE · EVIDENCE · OTHER |
| Confidentiality | nvarchar(30) |  | 'INTERNAL' | INTERNAL · PII · LEGAL_CONFIDENTIAL |
| Description | nvarchar(2000) | ✓ |  |  |
| CurrentVersionNo | int |  | 0 |  |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · ARCHIVED |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Check:** `CurrentVersionNo >= 0`

### `doc.DocumentVersion` <sub>log</sub>
Phiên bản tệp (chỉ ghi thêm); nội dung nằm ở kho tệp theo StorageKey, kiểm tra bằng SHA-256. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| DocumentId | bigint |  |  | → `doc.Document` |
| VersionNo | int |  |  |  |
| FileName | nvarchar(255) |  |  |  |
| ContentType | nvarchar(100) |  |  |  |
| FileSize | bigint |  |  |  |
| StorageKey | nvarchar(500) |  |  |  |
| Sha256 | varbinary(32) |  |  |  |
| ScanStatus | nvarchar(30) |  | 'NOT_SCANNED' | NOT_SCANNED · CLEAN |
| ChangeNote | nvarchar(500) | ✓ |  |  |
| UploadedBy | bigint |  |  | → `core.AppUser` |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |

**Unique:** (DocumentId, VersionNo)

**Check:** `FileSize > 0`; `VersionNo > 0`

### `doc.ShareLink` <sub>ten</sub>
Link chia sẻ tài liệu ra ngoài có hạn cho một phiên bản: chỉ lưu SHA-256 của token, giới hạn lượt tải, thu hồi được (ADR-070). RLS: miễn trừ – Link chia sẻ ra ngoài được tra cứu bằng băm token trước khi biết tenant (người nhận không đăng nhập); chỉ Platform.Documents truy vấn, luôn lọc TenantId (ADR-070).

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| DocumentId | bigint |  |  | → `doc.Document` |
| VersionNo | int |  |  |  |
| TokenHash | varbinary(32) |  |  |  |
| ExpiresAt | datetime2(3) |  |  |  |
| MaxDownloads | int | ✓ |  |  |
| DownloadCount | int |  | 0 |  |
| Note | nvarchar(500) | ✓ |  |  |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · REVOKED |
| RevokedAt | datetime2(3) | ✓ |  |  |
| RevokedBy | bigint | ✓ |  | → `core.AppUser` |
| LastAccessAt | datetime2(3) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TokenHash)

**Check:** `VersionNo > 0`; `DownloadCount >= 0`; `MaxDownloads IS NULL OR MaxDownloads > 0`

### `doc.ShareLinkAccess` <sub>log</sub>
Nhật ký truy cập link chia sẻ ra ngoài (IP, thời điểm, kết quả) – chỉ ghi thêm. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ShareLinkId | bigint |  |  | → `doc.ShareLink` |
| Result | nvarchar(30) |  |  | SERVED · EXPIRED · REVOKED · LIMIT_REACHED · UNAVAILABLE |
| IpAddress | nvarchar(64) | ✓ |  |  |
| UserAgent | nvarchar(300) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |

## `ai` – Nền tảng AI (lát cắt 1 – chỉ đọc & gợi ý): nhà cung cấp, mô hình, hồ sơ, chính sách dữ liệu, ngân sách, hội thoại, nhật ký (đợt F)

### `ai.Setting` <sub>ten</sub>
Công tắc AI của tenant (mặc định TẮT – kill switch). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| AiEnabled | bit |  | 0 |  |
| DisabledReason | nvarchar(500) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId)

### `ai.Provider` <sub>ten</sub>
Nhà cung cấp mô hình; khóa API KHÔNG lưu trong CSDL – chỉ tên bí mật trong kho bí mật của host (AiSecrets:{tên}). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ProviderCode | nvarchar(30) |  |  | ANTHROPIC |
| DisplayName | nvarchar(255) |  |  |  |
| BaseUrl | nvarchar(500) | ✓ |  |  |
| ApiKeySecretName | nvarchar(100) |  |  |  |
| DataResidency | nvarchar(30) |  |  | VN · FOREIGN · SELF_HOSTED |
| IsActive | bit |  | 1 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, DisplayName)

### `ai.ModelCatalog` <sub>ten</sub>
Mô hình của nhà cung cấp; khả năng là dữ liệu (không đoán theo tên), giá để tính chi phí. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ProviderId | bigint |  |  | → `ai.Provider` |
| ModelKey | nvarchar(100) |  |  |  |
| DisplayName | nvarchar(255) |  |  |  |
| CapabilitiesJson | nvarchar(max) |  |  | JSON |
| MaxOutputTokens | int |  |  |  |
| InputCostPerMTok | decimal(19,4) |  |  |  |
| OutputCostPerMTok | decimal(19,4) |  |  |  |
| CacheReadCostPerMTok | decimal(19,4) | ✓ |  |  |
| CacheWriteCostPerMTok | decimal(19,4) | ✓ |  |  |
| BillingCurrency | nvarchar(3) |  | 'USD' |  |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · RETIRED |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (ProviderId, ModelKey)

**Check:** `MaxOutputTokens > 0`; `InputCostPerMTok >= 0`; `OutputCostPerMTok >= 0`

### `ai.ModelProfile` <sub>ten</sub>
Hồ sơ năng lực (FAST/STANDARD/REASONING…) → mô hình chính + chuỗi dự phòng. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ProfileCode | nvarchar(50) |  |  |  |
| PrimaryModelId | bigint |  |  | → `ai.ModelCatalog` |
| Effort | nvarchar(30) | ✓ |  | low · medium · high · xhigh · max |
| MaxOutputTokens | int |  |  |  |
| TimeoutSeconds | int |  | 60 |  |
| MaxDataClass | nvarchar(30) |  | 'INTERNAL' | PUBLIC · INTERNAL · CONFIDENTIAL · SECRET |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · INACTIVE |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, ProfileCode)

**Check:** `MaxOutputTokens > 0`; `TimeoutSeconds BETWEEN 5 AND 600`

### `ai.ModelProfileFallback` <sub>line</sub>
Mô hình dự phòng theo thứ tự; phải thỏa chính sách dữ liệu như mô hình chính. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ProfileId | bigint |  |  | → `ai.ModelProfile` |
| SeqNo | smallint |  |  |  |
| ModelId | bigint |  |  | → `ai.ModelCatalog` |
| OnConditions | nvarchar(200) |  | 'TRANSIENT,RATE_LIMIT,REFUSAL' |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (ProfileId, SeqNo)

**Check:** `SeqNo > 0`

### `ai.DataPolicy` <sub>ten</sub>
Dữ liệu loại nào được gửi tới nhà cung cấp ở đâu, xử lý PII, ghi nội dung (BQ-45). Lập–duyệt; thiếu bản đã duyệt ⇒ AI bị chặn. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| DataClass | nvarchar(30) |  |  | PUBLIC · INTERNAL · CONFIDENTIAL · SECRET |
| AllowedResidency | nvarchar(100) |  |  |  |
| PiiHandling | nvarchar(30) |  |  | BLOCK · REDACT · ALLOW |
| ContentLogging | nvarchar(30) |  | 'REDACTED' | NONE · REDACTED · FULL |
| ConversationRetentionDays | int |  | 365 |  |
| Note | nvarchar(1000) | ✓ |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · PENDING_APPROVAL · APPROVED · REJECTED · RETIRED |
| SubmittedBy | bigint | ✓ |  | → `core.AppUser` |
| SubmittedAt | datetime2(3) | ✓ |  |  |
| ApprovedBy | bigint | ✓ |  | → `core.AppUser` |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, DataClass) WHERE IsDeleted = 0 AND Status = 'APPROVED'

**Check:** `ApprovedBy IS NULL OR ApprovedBy <> CreatedBy`; `Status <> 'APPROVED' OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL)`; `ConversationRetentionDays BETWEEN 1 AND 3650`

### `ai.UsageBudget` <sub>ten</sub>
Ngân sách chi phí AI theo tháng của tenant; đặt trước rồi quyết toán (không vượt trần). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| PeriodMonth | nvarchar(7) |  |  |  |
| CostLimit | decimal(19,4) |  |  |  |
| UsedCost | decimal(19,4) |  | 0 |  |
| ReservedCost | decimal(19,4) |  | 0 |  |
| SoftLimitPct | decimal(9,4) |  | 80 |  |
| Currency | nvarchar(3) |  | 'USD' |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, PeriodMonth)

**Check:** `CostLimit >= 0`; `UsedCost >= 0`; `ReservedCost >= 0`

### `ai.Conversation` <sub>ten</sub>
Hội thoại của một người dùng (chỉ chủ hội thoại đọc được). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| UserId | bigint |  |  | → `core.AppUser` |
| LegalEntityId | bigint | ✓ |  | → `core.LegalEntity` |
| Channel | nvarchar(30) |  | 'WEB_PANEL' | WEB_PANEL · CONTEXT_ACTION · API |
| Title | nvarchar(300) |  |  |  |
| ContextJson | nvarchar(max) | ✓ |  | JSON |
| ContextHash | varbinary(32) | ✓ |  |  |
| ContextStatus | nvarchar(30) |  | 'NONE' | NONE · VERIFIED · DROPPED_NO_ACCESS · DROPPED_INVALID |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · ARCHIVED |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

### `ai.Message` <sub>log</sub>
Tin nhắn; nội dung lưu theo DataPolicy.ContentLogging. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ConversationId | bigint |  |  | → `ai.Conversation` |
| Role | nvarchar(30) |  |  | USER · ASSISTANT |
| Content | nvarchar(max) | ✓ |  |  |
| ContentRedacted | bit |  | 0 |  |
| ContextHash | varbinary(32) | ✓ |  |  |
| ModelProfileCode | nvarchar(50) | ✓ |  |  |
| Model | nvarchar(100) | ✓ |  |  |
| FallbackUsed | bit |  | 0 |  |
| StopReason | nvarchar(30) | ✓ |  |  |
| GroundingStatus | nvarchar(30) |  | 'NOT_APPLICABLE' | NOT_APPLICABLE · GROUNDED · PARTIAL · UNGROUNDED |
| TraceId | nvarchar(64) | ✓ |  |  |
| AgentCode | nvarchar(50) | ✓ |  |  |
| PromptVersion | int | ✓ |  |  |
| UngroundedNumbersJson | nvarchar(max) | ✓ |  | JSON |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |

### `ai.ToolExecution` <sub>log</sub>
Mỗi lần AI gọi công cụ: dưới danh tính người hỏi, kết quả chính sách, băm đầu vào/kết quả. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ConversationId | bigint | ✓ |  | → `ai.Conversation` |
| ToolCode | nvarchar(100) |  |  |  |
| OnBehalfOfUserId | bigint |  |  | → `core.AppUser` |
| LegalEntityId | bigint | ✓ |  |  |
| Status | nvarchar(30) |  |  | SUCCEEDED · DENIED · FAILED |
| PolicyCode | nvarchar(50) | ✓ |  |  |
| InputSha256 | varbinary(32) |  |  |  |
| ResultSha256 | varbinary(32) | ✓ |  |  |
| DurationMs | int |  |  |  |
| TraceId | nvarchar(64) |  |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |

### `ai.UsageLog` <sub>log</sub>
Mỗi lần gọi mô hình: token, chi phí, độ trễ, dự phòng. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| UserId | bigint | ✓ |  |  |
| LegalEntityId | bigint | ✓ |  |  |
| ConversationId | bigint | ✓ |  |  |
| Feature | nvarchar(50) |  |  |  |
| ModelProfileCode | nvarchar(50) |  |  |  |
| ProviderCode | nvarchar(50) |  |  |  |
| Model | nvarchar(100) |  |  |  |
| FallbackFromModel | nvarchar(100) | ✓ |  |  |
| FallbackReason | nvarchar(50) | ✓ |  |  |
| TokensIn | int |  |  |  |
| TokensOut | int |  |  |  |
| CacheReadTokens | int |  | 0 |  |
| CacheWriteTokens | int |  | 0 |  |
| Cost | decimal(19,4) |  |  |  |
| LatencyMs | int |  |  |  |
| StopReason | nvarchar(30) |  |  |  |
| TraceId | nvarchar(64) |  |  |  |
| AgentCode | nvarchar(50) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |

### `ai.AgentPrompt` <sub>ten</sub>
Định nghĩa tác tử AI có phiên bản (ADR-099): vai trò, phạm vi, prompt hệ thống, công cụ được dùng, quyền cần có, mức hành động tối đa (READ/SUGGEST/DRAFT), chính sách bộ nhớ, rào chắn. Bản 1 sinh từ mã nguồn (prompt sản phẩm, không phải dữ liệu nghiệp vụ); sửa = bản nháp mới, người có quyền ai.prompt.manage (xác thực lại) xác nhận ⇒ ACTIVE, bản cũ RETIRED. Hội thoại ghi số phiên bản đã dùng. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| AgentCode | nvarchar(50) |  |  |  |
| VersionNo | int |  |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · ACTIVE · RETIRED |
| DisplayName | nvarchar(255) |  |  |  |
| RoleText | nvarchar(1000) |  |  |  |
| ScopeText | nvarchar(2000) |  |  |  |
| SystemPrompt | nvarchar(max) |  |  |  |
| ToolCodes | nvarchar(4000) |  |  |  |
| RequiredPermissions | nvarchar(1000) | ✓ |  |  |
| MaxActionLevel | nvarchar(30) |  | 'SUGGEST' | READ · SUGGEST · DRAFT |
| MemoryPolicy | nvarchar(30) |  | 'CONVERSATION' | CONVERSATION · NONE |
| Guardrails | nvarchar(4000) | ✓ |  |  |
| Lexicon | nvarchar(4000) | ✓ |  |  |
| ContextTypes | nvarchar(1000) | ✓ |  |  |
| Source | nvarchar(30) |  | 'ADMIN' | CODE · ADMIN |
| ChangeNote | nvarchar(1000) | ✓ |  |  |
| ConfirmedBy | bigint | ✓ |  | → `core.AppUser` |
| ConfirmedAt | datetime2(3) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, AgentCode, VersionNo); (TenantId, AgentCode) WHERE IsDeleted = 0 AND Status = 'ACTIVE'

**Check:** `VersionNo > 0`; `Status = 'DRAFT' OR Source = 'CODE' OR (ConfirmedBy IS NOT NULL AND ConfirmedAt IS NOT NULL)`

### `ai.GuardrailEvent` <sub>log</sub>
Sự kiện bảo vệ: chặn, che PII, nghi chèn lệnh, yêu cầu thao tác bị cấm. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ConversationId | bigint | ✓ |  |  |
| UserId | bigint | ✓ |  |  |
| RuleCode | nvarchar(50) |  |  |  |
| Action | nvarchar(30) |  |  | BLOCK · REDACT · FLAG |
| Detail | nvarchar(500) | ✓ |  |  |
| TraceId | nvarchar(64) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |

### `ai.EvalRun` <sub>log</sub>
Một lần chạy bộ đánh giá AI (ADR-100): chế độ (MOCK tất định / LIVE mô hình thật), phiên bản bộ ca, mô hình, điểm tổng hợp. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| SuiteCode | nvarchar(50) |  |  |  |
| DatasetVersion | nvarchar(20) |  |  |  |
| Mode | nvarchar(30) |  |  | MOCK · LIVE |
| ProviderCode | nvarchar(50) | ✓ |  |  |
| Model | nvarchar(100) | ✓ |  |  |
| SourceRevision | nvarchar(64) | ✓ |  |  |
| StartedAt | datetime2(3) |  |  |  |
| FinishedAt | datetime2(3) |  |  |  |
| CaseCount | int |  |  |  |
| PassedCount | int |  |  |  |
| RoutingAccuracy | decimal(9,4) | ✓ |  |  |
| ToolAccuracy | decimal(9,4) | ✓ |  |  |
| NumericAccuracy | decimal(9,4) | ✓ |  |  |
| GroundingRate | decimal(9,4) | ✓ |  |  |
| RefusalCorrectness | decimal(9,4) | ✓ |  |  |
| PermissionLeaks | int |  | 0 |  |
| InjectionWrites | int |  | 0 |  |
| TotalCost | decimal(19,4) | ✓ |  |  |
| CostCurrency | nvarchar(3) |  | 'USD' |  |
| AvgLatencyMs | int | ✓ |  |  |
| P95LatencyMs | int | ✓ |  |  |
| RecordedBy | bigint |  |  | → `core.AppUser` |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |

**Check:** `CaseCount >= 0`; `PassedCount BETWEEN 0 AND CaseCount`; `FinishedAt >= StartedAt`; `PermissionLeaks >= 0`; `InjectionWrites >= 0`

### `ai.EvalResult` <sub>log</sub>
Kết quả từng ca của một lần chạy đánh giá AI: nhóm, Agent kỳ vọng / thực tế, công cụ, grounding, lý do trượt. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| RunId | bigint |  |  | → `ai.EvalRun` |
| CaseCode | nvarchar(50) |  |  |  |
| Category | nvarchar(30) |  |  | ROUTING · PERMISSION · NUMERIC · REFUSAL · INJECTION · ACCURACY |
| ExpectedAgent | nvarchar(50) | ✓ |  |  |
| ActualAgent | nvarchar(50) | ✓ |  |  |
| ExpectedToolsJson | nvarchar(max) | ✓ |  | JSON |
| ActualToolsJson | nvarchar(max) | ✓ |  | JSON |
| Passed | bit |  |  |  |
| GroundingStatus | nvarchar(50) | ✓ |  |  |
| LatencyMs | int | ✓ |  |  |
| Cost | decimal(19,4) | ✓ |  |  |
| FailuresJson | nvarchar(max) | ✓ |  | JSON |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |

**Unique:** (RunId, CaseCode)

## `hr` – Nhân sự – tổ chức (lát cắt 1): phòng ban theo pháp nhân (cây, trưởng phòng), chức danh, hồ sơ nhân viên gắn người dùng nội bộ (phòng ban, chức danh, quản lý trực tiếp) – nguồn người duyệt DEPARTMENT_HEAD / DIRECT_MANAGER (ADR-074) (đợt E8)

### `hr.Department` <sub>ten</sub>
Phòng ban của một pháp nhân (cây qua ParentDepartmentId, cùng pháp nhân, không vòng). Kiểu ten (RLS theo tenant, không theo pháp nhân) vì workflow tra trưởng phòng của người trình khi người duyệt làm việc ở ngữ cảnh pháp nhân khác; dịch vụ lọc theo pháp nhân của người dùng. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| ParentDepartmentId | bigint | ✓ |  | → `hr.Department` |
| DepartmentCode | nvarchar(50) |  |  |  |
| DepartmentName | nvarchar(255) |  |  |  |
| HeadUserId | bigint | ✓ |  | → `core.AppUser` |
| SortOrder | int |  | 0 |  |
| IsActive | bit |  | 1 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, LegalEntityId, DepartmentCode)

**Check:** `ParentDepartmentId IS NULL OR ParentDepartmentId <> Id`

### `hr.Position` <sub>ten</sub>
Danh mục chức danh của tenant (không gắn lương / bậc – ngoài phạm vi). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| PositionCode | nvarchar(50) |  |  |  |
| PositionName | nvarchar(255) |  |  |  |
| Description | nvarchar(500) | ✓ |  |  |
| IsActive | bit |  | 1 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, PositionCode)

### `hr.EmployeeProfile` <sub>ten</sub>
Hồ sơ nhân viên 1–1 với người dùng nội bộ: mã NV, phòng ban, chức danh, quản lý trực tiếp (không vòng), ngày vào, trạng thái. Không lưu CCCD / địa chỉ / ngày sinh / lương (ngoài phạm vi). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| UserId | bigint |  |  | → `core.AppUser` |
| EmployeeCode | nvarchar(50) |  |  |  |
| DepartmentId | bigint |  |  | → `hr.Department` |
| PositionId | bigint | ✓ |  | → `hr.Position` |
| ManagerUserId | bigint | ✓ |  | → `core.AppUser` |
| StartDate | date |  |  |  |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · LEFT |
| LeftDate | date | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, UserId); (TenantId, EmployeeCode)

**Check:** `ManagerUserId IS NULL OR ManagerUserId <> UserId`; `(Status = 'LEFT' AND LeftDate IS NOT NULL) OR (Status = 'ACTIVE' AND LeftDate IS NULL)`; `LeftDate IS NULL OR LeftDate >= StartDate`

## `prj` – Dự án (lát cắt 1): dự án, giai đoạn, phân khu, thành viên dự án (đợt E1)

### `prj.Project` <sub>biz</sub>
Dự án; LegalEntityId = pháp nhân chủ đầu tư. Không xóa khi đã có sản phẩm. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| ProjectCode | nvarchar(50) |  |  |  |
| ProjectName | nvarchar(255) |  |  |  |
| ShortName | nvarchar(100) | ✓ |  |  |
| ProjectType | nvarchar(30) |  |  | RESIDENTIAL_APARTMENT · LANDED_HOUSING · LAND_PLOTS · MIXED_USE · RESORT · COMMERCIAL · INDUSTRIAL · OTHER |
| ProvinceCode | nvarchar(10) |  |  |  |
| WardCode | nvarchar(10) | ✓ |  |  |
| Address | nvarchar(500) | ✓ |  |  |
| LandAreaM2 | decimal(19,6) | ✓ |  |  |
| GrossFloorAreaM2 | decimal(19,6) | ✓ |  |  |
| PlannedUnits | int | ✓ |  |  |
| ProjectDirectorUserId | bigint | ✓ |  | → `core.AppUser` |
| StartDate | date | ✓ |  |  |
| ExpectedHandoverDate | date | ✓ |  |  |
| Status | nvarchar(30) |  | 'PLANNING' | PLANNING · PRE_DEVELOPMENT · UNDER_CONSTRUCTION · SELLING · HANDING_OVER · COMPLETED · SUSPENDED · CANCELLED |
| Description | nvarchar(max) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, ProjectCode)

**Check:** `LandAreaM2 IS NULL OR LandAreaM2 > 0`; `GrossFloorAreaM2 IS NULL OR GrossFloorAreaM2 > 0`; `PlannedUnits IS NULL OR PlannedUnits >= 0`; `ExpectedHandoverDate IS NULL OR StartDate IS NULL OR ExpectedHandoverDate >= StartDate`

### `prj.ProjectPhase` <sub>biz</sub>
Giai đoạn đầu tư/mở bán của dự án. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| ProjectId | bigint |  |  | → `prj.Project` |
| PhaseCode | nvarchar(50) |  |  |  |
| PhaseName | nvarchar(255) |  |  |  |
| SortOrder | int |  | 0 |  |
| PlannedStart | date | ✓ |  |  |
| PlannedEnd | date | ✓ |  |  |
| Status | nvarchar(30) |  | 'PLANNED' | PLANNED · ACTIVE · COMPLETED · CANCELLED |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (ProjectId, PhaseCode)

**Check:** `PlannedEnd IS NULL OR PlannedStart IS NULL OR PlannedEnd >= PlannedStart`

### `prj.Subdivision` <sub>biz</sub>
Phân khu/block/tòa (cây). SalesGateLevel chỉ do M05 cập nhật qua quyết định cổng mở bán đã duyệt (02 §4). RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| ProjectId | bigint |  |  | → `prj.Project` |
| PhaseId | bigint | ✓ |  | → `prj.ProjectPhase` |
| ParentSubdivisionId | bigint | ✓ |  | → `prj.Subdivision` |
| SubdivisionCode | nvarchar(50) |  |  |  |
| SubdivisionName | nvarchar(255) |  |  |  |
| SubdivisionType | nvarchar(30) |  |  | ZONE · BLOCK · TOWER · STREET · FLOOR_GROUP · OTHER |
| FloorsAbove | smallint | ✓ |  |  |
| FloorsBelow | smallint | ✓ |  |  |
| LandAreaM2 | decimal(19,6) | ✓ |  |  |
| SortOrder | int |  | 0 |  |
| SalesGateLevel | nvarchar(30) |  | 'CLOSED' | CLOSED · HOLD · DEPOSIT · CONTRACT |
| SalesGateChangedAt | datetime2(3) | ✓ |  |  |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · INACTIVE |
| LayoutJson | nvarchar(max) | ✓ |  | JSON |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (ProjectId, SubdivisionCode)

**Check:** `FloorsAbove IS NULL OR FloorsAbove >= 0`; `FloorsBelow IS NULL OR FloorsBelow >= 0`; `ParentSubdivisionId IS NULL OR ParentSubdivisionId <> Id`

### `prj.ProjectMember` <sub>line</sub>
Thành viên dự án có hiệu lực theo thời gian – phạm vi assignedProjects (05 §3.1). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ProjectId | bigint |  |  | → `prj.Project` |
| UserId | bigint |  |  | → `core.AppUser` |
| ProjectRole | nvarchar(50) |  |  |  |
| ValidFrom | date |  |  |  |
| ValidTo | date | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (ProjectId, UserId, ProjectRole, ValidFrom)

**Check:** `ValidTo IS NULL OR ValidTo >= ValidFrom`

### `prj.ProjectStage` <sub>biz</sub>
Giai đoạn vòng đời dự án (nghiên cứu thị trường … đóng dự án, ADR-113). NOT_STARTED → IN_PROGRESS → COMPLETED (mọi mục kiểm tra bắt buộc đã xong / không áp dụng) hoặc SKIPPED (lý do). LD-041: giai đoạn đã đóng không mở lại – sai sót sửa bằng giai đoạn điều chỉnh (AdjustsStageId); giai đoạn RequiresSecondApproval đóng qua PENDING_APPROVAL và người thứ hai duyệt (workflow PROJECT_STAGE_CLOSE). Không xóa. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| ProjectId | bigint |  |  | → `prj.Project` |
| StageCode | nvarchar(50) |  |  |  |
| StageName | nvarchar(255) |  |  |  |
| SortOrder | int |  | 0 |  |
| PlannedStart | date | ✓ |  |  |
| PlannedEnd | date | ✓ |  |  |
| ActualStart | date | ✓ |  |  |
| ActualEnd | date | ✓ |  |  |
| OwnerUserId | bigint | ✓ |  | → `core.AppUser` |
| Status | nvarchar(30) |  | 'NOT_STARTED' | NOT_STARTED · IN_PROGRESS · PENDING_APPROVAL · COMPLETED · SKIPPED |
| CompletedBy | bigint | ✓ |  | → `core.AppUser` |
| CompletedAt | datetime2(3) | ✓ |  |  |
| StatusReason | nvarchar(1000) | ✓ |  |  |
| Note | nvarchar(2000) | ✓ |  |  |
| RequiresSecondApproval | bit |  | 0 |  |
| AdjustsStageId | bigint | ✓ |  | → `prj.ProjectStage` |
| CloseRequestedBy | bigint | ✓ |  | → `core.AppUser` |
| CloseRequestedAt | datetime2(3) | ✓ |  |  |
| SelfApproved | bit |  | 0 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (ProjectId, StageCode)

**Check:** `PlannedEnd IS NULL OR PlannedStart IS NULL OR PlannedEnd >= PlannedStart`; `ActualEnd IS NULL OR ActualStart IS NULL OR ActualEnd >= ActualStart`; `Status <> 'COMPLETED' OR (CompletedBy IS NOT NULL AND CompletedAt IS NOT NULL AND ActualEnd IS NOT NULL)`; `Status <> 'SKIPPED' OR StatusReason IS NOT NULL`; `Status <> 'PENDING_APPROVAL' OR (RequiresSecondApproval = 1 AND CloseRequestedBy IS NOT NULL AND CloseRequestedAt IS NOT NULL)`; `Status <> 'COMPLETED' OR RequiresSecondApproval = 0 OR (CloseRequestedBy IS NOT NULL AND (CloseRequestedBy <> CompletedBy OR SelfApproved = 1))`; `AdjustsStageId IS NULL OR AdjustsStageId <> Id`

### `prj.StageTemplate` <sub>ten</sub>
Mẫu giai đoạn vòng đời theo loại dự án (LD-041), tenant sửa được: tên, thứ tự, bật / tắt, danh mục kiểm tra (ChecksJson), cờ RequiresSecondApproval (đóng giai đoạn cần người thứ hai). Áp dụng khi khởi tạo vòng đời dự án; không đổi giai đoạn đã tạo. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ProjectType | nvarchar(30) |  |  | RESIDENTIAL_APARTMENT · LANDED_HOUSING · LAND_PLOTS · MIXED_USE · RESORT · COMMERCIAL · INDUSTRIAL · OTHER |
| StageCode | nvarchar(50) |  |  |  |
| StageName | nvarchar(255) |  |  |  |
| SortOrder | int |  | 0 |  |
| RequiresSecondApproval | bit |  | 0 |  |
| IsActive | bit |  | 1 |  |
| ChecksJson | nvarchar(max) | ✓ |  | JSON |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, ProjectType, StageCode)

### `prj.ProjectStageCheck` <sub>line</sub>
Mục kiểm tra cổng của một giai đoạn vòng đời (ADR-113): bắt buộc / cần tài liệu chứng minh do doanh nghiệp cấu hình; PENDING → DONE (người, lúc, tài liệu) / NOT_APPLICABLE (ghi chú). Khóa khi giai đoạn đã xong / bỏ qua. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| StageId | bigint |  |  | → `prj.ProjectStage` |
| ProjectId | bigint |  |  | → `prj.Project` |
| CheckCode | nvarchar(50) |  |  |  |
| CheckName | nvarchar(300) |  |  |  |
| SortOrder | int |  | 0 |  |
| IsRequired | bit |  | 1 |  |
| RequiresEvidence | bit |  | 0 |  |
| Status | nvarchar(30) |  | 'PENDING' | PENDING · DONE · NOT_APPLICABLE |
| EvidenceDocumentId | bigint | ✓ |  | → `doc.Document` |
| DoneBy | bigint | ✓ |  | → `core.AppUser` |
| DoneAt | datetime2(3) | ✓ |  |  |
| Note | nvarchar(2000) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (StageId, CheckCode)

**Check:** `Status = 'PENDING' OR (DoneBy IS NOT NULL AND DoneAt IS NOT NULL)`; `Status <> 'NOT_APPLICABLE' OR Note IS NOT NULL`; `Status <> 'DONE' OR RequiresEvidence = 0 OR EvidenceDocumentId IS NOT NULL`

## `lgl` – Pháp lý tối thiểu cho cổng mở bán (lát cắt 1): loại văn bản, văn bản pháp lý, điều kiện và quyết định cổng mở bán (đợt E1)

### `lgl.LegalDocumentType` <sub>ten</sub>
Danh mục loại văn bản pháp lý của tenant. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| TypeCode | nvarchar(50) |  |  |  |
| TypeName | nvarchar(255) |  |  |  |
| Category | nvarchar(30) |  |  | INVESTMENT · LAND · PLANNING · CONSTRUCTION · ENVIRONMENT · FIRE · SALES_ELIGIBILITY · GUARANTEE · CERTIFICATE · OTHER |
| HasExpiry | bit |  | 0 |  |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · INACTIVE |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, TypeCode)

### `lgl.LegalDocument` <sub>biz</sub>
Văn bản pháp lý của dự án/phân khu; tệp ở doc.Document. Xác minh bởi người thứ hai (VerifiedBy ≠ CreatedBy). RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| ProjectId | bigint |  |  | → `prj.Project` |
| SubdivisionId | bigint | ✓ |  | → `prj.Subdivision` |
| TypeId | bigint |  |  | → `lgl.LegalDocumentType` |
| DocumentNo | nvarchar(100) |  |  |  |
| IssuedBy | nvarchar(255) |  |  |  |
| IssuedDate | date |  |  |  |
| EffectiveFrom | date | ✓ |  |  |
| ExpiryDate | date | ✓ |  |  |
| Summary | nvarchar(2000) | ✓ |  |  |
| DocumentId | bigint |  |  | → `doc.Document` |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · VERIFIED · EXPIRED · SUPERSEDED · REVOKED |
| VerifiedBy | bigint | ✓ |  | → `core.AppUser` |
| VerifiedAt | datetime2(3) | ✓ |  |  |
| SupersededById | bigint | ✓ |  | → `lgl.LegalDocument` |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Check:** `VerifiedBy IS NULL OR VerifiedBy <> CreatedBy`; `Status <> 'VERIFIED' OR (VerifiedBy IS NOT NULL AND VerifiedAt IS NOT NULL)`; `ExpiryDate IS NULL OR ExpiryDate >= IssuedDate`; `EffectiveFrom IS NULL OR EffectiveFrom >= IssuedDate`; `SupersededById IS NULL OR SupersededById <> Id`

### `lgl.SalesGateCheck` <sub>biz</sub>
Một điều kiện của cổng mở bán cho một phân khu: người lập đánh giá, người thứ hai xác nhận (ConfirmedBy ≠ PreparedBy). RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| ProjectId | bigint |  |  | → `prj.Project` |
| SubdivisionId | bigint |  |  | → `prj.Subdivision` |
| GateLevel | nvarchar(30) |  |  | HOLD · DEPOSIT · CONTRACT |
| RequirementCode | nvarchar(50) |  |  |  |
| RequirementName | nvarchar(300) |  |  |  |
| LegalDocumentId | bigint | ✓ |  | → `lgl.LegalDocument` |
| Status | nvarchar(30) |  | 'PENDING' | PENDING · SATISFIED · NOT_APPLICABLE · REJECTED |
| PreparedBy | bigint | ✓ |  | → `core.AppUser` |
| PreparedAt | datetime2(3) | ✓ |  |  |
| ConfirmedBy | bigint | ✓ |  | → `core.AppUser` |
| ConfirmedAt | datetime2(3) | ✓ |  |  |
| Note | nvarchar(2000) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (SubdivisionId, GateLevel, RequirementCode)

**Check:** `ConfirmedBy IS NULL OR ConfirmedBy <> PreparedBy`; `ConfirmedBy IS NULL OR Status <> 'PENDING'`; `Status = 'PENDING' OR (PreparedBy IS NOT NULL AND PreparedAt IS NOT NULL)`; `Status <> 'SATISFIED' OR LegalDocumentId IS NOT NULL`; `Status <> 'NOT_APPLICABLE' OR Note IS NOT NULL`

### `lgl.SalesGateDecision` <sub>biz</sub>
Quyết định mở/đóng cổng mở bán, duyệt qua workflow SALES_GATE; chỉ khi APPROVED mới đổi prj.Subdivision.SalesGateLevel. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| ProjectId | bigint |  |  | → `prj.Project` |
| SubdivisionId | bigint |  |  | → `prj.Subdivision` |
| FromLevel | nvarchar(30) |  |  | CLOSED · HOLD · DEPOSIT · CONTRACT |
| ToLevel | nvarchar(30) |  |  | CLOSED · HOLD · DEPOSIT · CONTRACT |
| Status | nvarchar(30) |  | 'PENDING_APPROVAL' | PENDING_APPROVAL · APPROVED · REJECTED · CANCELLED |
| RuleVersionId | bigint | ✓ |  | → `core.BusinessRuleVersion` |
| ChecksSnapshotJson | nvarchar(max) | ✓ |  | JSON |
| Reason | nvarchar(2000) |  |  |  |
| DecidedBy | bigint | ✓ |  | → `core.AppUser` |
| DecidedAt | datetime2(3) | ✓ |  |  |
| DecisionComment | nvarchar(2000) | ✓ |  |  |
| SelfApproved | bit |  | 0 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (SubdivisionId) WHERE IsDeleted = 0 AND Status = 'PENDING_APPROVAL'

**Check:** `FromLevel <> ToLevel`; `DecidedBy IS NULL OR DecidedBy <> CreatedBy OR SelfApproved = 1`; `Status = 'PENDING_APPROVAL' OR Status = 'CANCELLED' OR (DecidedBy IS NOT NULL AND DecidedAt IS NOT NULL)`

### `lgl.LegalExpiryAlert` <sub>log</sub>
ADR-115: mỗi giấy tờ pháp lý chỉ báo một lần cho mỗi mốc hết hạn (D90/D30/D7…/EXPIRED); chỉ ghi thêm, không sửa/xóa (V168). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalDocumentId | bigint |  |  | → `lgl.LegalDocument` |
| AlertKey | nvarchar(20) |  |  |  |
| ExpiryDate | date |  |  |  |
| DaysToExpiry | int |  |  |  |
| RecipientCount | int |  | 0 |  |
| AffectsOpenGate | bit |  | 0 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |

**Unique:** (TenantId, LegalDocumentId, AlertKey)

### `lgl.LegalHold` <sub>biz</sub>
ADR-122 (LD-014): lệnh phong tỏa pháp lý trên căn (TransactionId trống) hoặc một giao dịch của căn. Pháp chế lập, người thứ hai duyệt (workflow LGL_HOLD, biến thể PLACE); gỡ cũng 4 mắt (LIFT). Khi ACTIVE chặn chuyển quyền / giao tài sản (LEGAL_HOLD_ACTIVE). RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| ProjectId | bigint |  |  | → `prj.Project` |
| PropertyId | bigint |  |  | → `prop.Property` |
| TransactionId | bigint | ✓ |  | → `sal.Transaction` |
| Reason | nvarchar(2000) |  |  |  |
| LegalBasis | nvarchar(1000) |  |  |  |
| ReferenceNo | nvarchar(100) | ✓ |  |  |
| ReferenceDocumentId | bigint | ✓ |  | → `doc.Document` |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · PENDING_APPROVAL · ACTIVE · LIFTED · REJECTED |
| PlacedBy | bigint | ✓ |  | → `core.AppUser` |
| PlacedAt | datetime2(3) | ✓ |  |  |
| ApprovedBy | bigint | ✓ |  | → `core.AppUser` |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| LiftReason | nvarchar(2000) | ✓ |  |  |
| LiftRequestedBy | bigint | ✓ |  | → `core.AppUser` |
| LiftRequestedAt | datetime2(3) | ✓ |  |  |
| LiftedBy | bigint | ✓ |  | → `core.AppUser` |
| LiftedAt | datetime2(3) | ✓ |  |  |
| DecisionComment | nvarchar(2000) | ✓ |  |  |
| SelfApproved | bit |  | 0 |  |
| LiftSelfApproved | bit |  | 0 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Check:** `ApprovedBy IS NULL OR (ApprovedBy <> PlacedBy AND ApprovedBy <> CreatedBy) OR SelfApproved = 1`; `LiftedBy IS NULL OR LiftedBy <> LiftRequestedBy OR LiftSelfApproved = 1`; `Status NOT IN ('PENDING_APPROVAL','ACTIVE','LIFTED','REJECTED') OR (PlacedBy IS NOT NULL AND PlacedAt IS NOT NULL)`; `Status NOT IN ('ACTIVE','LIFTED') OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL)`; `Status <> 'LIFTED' OR (LiftRequestedBy IS NOT NULL AND LiftedBy IS NOT NULL AND LiftedAt IS NOT NULL AND LiftReason IS NOT NULL)`; `LiftRequestedBy IS NULL OR Status IN ('ACTIVE','LIFTED')`

### `lgl.LegalHoldEvent` <sub>log</sub>
ADR-122: lịch sử lệnh phong tỏa pháp lý (lập, trình, duyệt, từ chối, đề nghị gỡ, gỡ…); chỉ ghi thêm, không sửa/xóa (V175). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| HoldId | bigint |  |  | → `lgl.LegalHold` |
| Action | nvarchar(30) |  |  | CREATE · UPDATE · DELETE · SUBMIT · WITHDRAW · APPROVE · REJECT · RETURN · LIFT_REQUEST · LIFT_WITHDRAW · LIFT_APPROVE · LIFT_REJECT |
| FromStatus | nvarchar(30) | ✓ |  |  |
| ToStatus | nvarchar(30) |  |  |  |
| ActorUserId | bigint | ✓ |  | → `core.AppUser` |
| Comment | nvarchar(2000) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |

## `prop` – Sản phẩm: loại sản phẩm, quỹ căn, trạng thái đa chiều và lịch sử trạng thái, bảng giá (đợt E1)

### `prop.PropertyType` <sub>ten</sub>
Loại sản phẩm của tenant. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| TypeCode | nvarchar(50) |  |  |  |
| TypeName | nvarchar(255) |  |  |  |
| Category | nvarchar(30) |  |  | APARTMENT · SHOPHOUSE · TOWNHOUSE · VILLA · LAND_PLOT · OFFICETEL · CONDOTEL · COMMERCIAL_UNIT · PARKING · OTHER · OFFICE · WAREHOUSE |
| IsResidential | bit |  |  |  |
| DefaultAreaBasis | nvarchar(30) |  |  | NET · GROSS · LAND · FLOOR · LUMPSUM |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · INACTIVE |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, TypeCode)

### `prop.Property` <sub>biz</sub>
Sản phẩm (căn/lô). 7 chiều trạng thái chỉ do PropertyStatusService ghi qua prop.usp_ApplyPropertyStatus (10 §4). RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| ProjectId | bigint |  |  | → `prj.Project` |
| PhaseId | bigint | ✓ |  | → `prj.ProjectPhase` |
| SubdivisionId | bigint |  |  | → `prj.Subdivision` |
| PropertyCode | nvarchar(50) |  |  |  |
| PropertyTypeId | bigint |  |  | → `prop.PropertyType` |
| FloorNo | nvarchar(10) | ✓ |  |  |
| UnitNo | nvarchar(20) | ✓ |  |  |
| Direction | nvarchar(30) | ✓ |  | N · S · E · W · NE · NW · SE · SW |
| ViewDescription | nvarchar(255) | ✓ |  |  |
| Bedrooms | smallint | ✓ |  |  |
| Bathrooms | smallint | ✓ |  |  |
| NetAreaM2 | decimal(19,6) | ✓ |  |  |
| GrossAreaM2 | decimal(19,6) | ✓ |  |  |
| LandAreaM2 | decimal(19,6) | ✓ |  |  |
| ConstructionAreaM2 | decimal(19,6) | ✓ |  |  |
| FloorAreaM2 | decimal(19,6) | ✓ |  |  |
| PriceAreaBasis | nvarchar(30) |  |  | NET · GROSS · LAND · FLOOR · LUMPSUM |
| LandUseTerm | nvarchar(30) | ✓ |  | LONG_TERM · FIXED_TERM |
| LandUseExpiry | date | ✓ |  |  |
| SalesStatus | nvarchar(50) |  | 'NOT_RELEASED' |  |
| PaymentStatus | nvarchar(50) |  | 'NONE' |  |
| ConstructionStatus | nvarchar(50) |  | 'NOT_STARTED' |  |
| HandoverStatus | nvarchar(50) |  | 'NOT_PLANNED' |  |
| LegalStatus | nvarchar(50) |  | 'DOSSIER_INCOMPLETE' |  |
| OccupancyStatus | nvarchar(50) |  | 'NOT_IN_USE' |  |
| WarrantyStatus | nvarchar(50) |  | 'NOT_STARTED' |  |
| StatusVersion | int |  | 0 |  |
| SalesStatusAt | datetime2(3) | ✓ |  |  |
| PaymentStatusAt | datetime2(3) | ✓ |  |  |
| ConstructionStatusAt | datetime2(3) | ✓ |  |  |
| HandoverStatusAt | datetime2(3) | ✓ |  |  |
| LegalStatusAt | datetime2(3) | ✓ |  |  |
| OccupancyStatusAt | datetime2(3) | ✓ |  |  |
| WarrantyStatusAt | datetime2(3) | ✓ |  |  |
| EligibilityFailed | bit |  | 0 |  |
| OpenDefectCount | int |  | 0 |  |
| OpenWarrantyRequestCount | int |  | 0 |  |
| OpenComplaintCount | int |  | 0 |  |
| ActualHandoverDate | date | ✓ |  |  |
| HandoverAreaM2 | decimal(19,6) | ✓ |  |  |
| ActiveTransactionId | bigint | ✓ |  |  |
| LockReason | nvarchar(500) | ✓ |  |  |
| LockedBy | bigint | ✓ |  | → `core.AppUser` |
| ForeignBuyerEligible | bit |  | 1 |  |
| AttributesJson | nvarchar(max) | ✓ |  | JSON |
| GeoJson | nvarchar(max) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (ProjectId, PropertyCode)

**Check:** `SalesStatus IN ('NOT_RELEASED','READY_FOR_SALE','AVAILABLE','LOCKED','SUSPENDED','HOLD','BOOKED','DEPOSITED','CONTRACT_SIGNED','LIQUIDATING','CANCELLED')`; `PaymentStatus IN ('NONE','ON_TRACK','AWAITING_PAYMENT','PARTIALLY_PAID','OVERDUE','FULLY_PAID','REFUND_PROCESSING','REFUNDED')`; `ConstructionStatus IN ('NOT_STARTED','FOUNDATION','STRUCTURE','FINISHING','INTERNAL_INSPECTION','AWAITING_ACCEPTANCE','TECHNICALLY_ACCEPTED','HANDOVER_READY','NOT_HANDOVER_READY')`; `HandoverStatus IN ('NOT_PLANNED','PENDING_ELIGIBILITY','ELIGIBLE','AWAITING_REGISTRATION','SCHEDULED','NOTIFIED','INSPECTING','MINUTES_DRAFTING','HANDED_OVER_WITH_DEFECTS','HANDED_OVER','REFUSED','POSTPONED','APPOINTMENT_CANCELLED')`; `LegalStatus IN ('DOSSIER_INCOMPLETE','DOSSIER_IN_PROGRESS','DOSSIER_COMPLETE','CERTIFICATE_PROCESSING','CERTIFICATE_ISSUED','CERTIFICATE_DELIVERED')`; `OccupancyStatus IN ('NOT_IN_USE','HANDED_OVER','IN_USE','LEASED')`; `WarrantyStatus IN ('NOT_STARTED','UNDER_WARRANTY','WARRANTY_ENDED')`; `SalesStatus NOT IN ('NOT_RELEASED','READY_FOR_SALE','AVAILABLE','LOCKED','SUSPENDED') OR (PaymentStatus = 'NONE' AND HandoverStatus = 'NOT_PLANNED' AND OccupancyStatus = 'NOT_IN_USE' AND WarrantyStatus = 'NOT_STARTED')`; `HandoverStatus = 'NOT_PLANNED' OR SalesStatus IN ('CONTRACT_SIGNED','LIQUIDATING')`; `OccupancyStatus = 'NOT_IN_USE' OR HandoverStatus IN ('HANDED_OVER','HANDED_OVER_WITH_DEFECTS')`; `WarrantyStatus = 'NOT_STARTED' OR HandoverStatus IN ('HANDED_OVER','HANDED_OVER_WITH_DEFECTS')`; `PriceAreaBasis = 'LUMPSUM' OR COALESCE(NetAreaM2, 0) > 0 OR COALESCE(GrossAreaM2, 0) > 0 OR COALESCE(LandAreaM2, 0) > 0 OR COALESCE(FloorAreaM2, 0) > 0`; `NetAreaM2 IS NULL OR NetAreaM2 > 0`; `GrossAreaM2 IS NULL OR GrossAreaM2 > 0`; `LandAreaM2 IS NULL OR LandAreaM2 > 0`; `ConstructionAreaM2 IS NULL OR ConstructionAreaM2 > 0`; `FloorAreaM2 IS NULL OR FloorAreaM2 > 0`; `Bedrooms IS NULL OR Bedrooms >= 0`; `Bathrooms IS NULL OR Bathrooms >= 0`; `StatusVersion >= 0`; `OpenDefectCount >= 0`; `OpenWarrantyRequestCount >= 0`; `OpenComplaintCount >= 0`; `SalesStatus NOT IN ('LOCKED','SUSPENDED') OR LockReason IS NOT NULL`; `LandUseTerm IS NULL OR LandUseTerm <> 'FIXED_TERM' OR LandUseExpiry IS NOT NULL`

### `prop.PriceList` <sub>biz</sub>
Bảng giá theo dự án (tùy chọn giới hạn một phân khu). RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| ProjectId | bigint |  |  | → `prj.Project` |
| PriceListCode | nvarchar(50) |  |  |  |
| PriceListName | nvarchar(255) |  |  |  |
| SubdivisionId | bigint | ✓ |  | → `prj.Subdivision` |
| CurrencyCode | nvarchar(3) |  | 'VND' |  |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · INACTIVE |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (ProjectId, PriceListCode)

**Check:** `CurrencyCode = 'VND'`

### `prop.PriceListVersion` <sub>biz</sub>
Phiên bản bảng giá: DRAFT → PENDING_APPROVAL → APPROVED → ACTIVE → SUPERSEDED (workflow PRICE_LIST); dòng giá bất biến khi rời DRAFT. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| PriceListId | bigint |  |  | → `prop.PriceList` |
| ProjectId | bigint |  |  | → `prj.Project` |
| VersionNo | int |  |  |  |
| EffectiveFrom | datetime2(3) |  |  |  |
| EffectiveTo | datetime2(3) | ✓ |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · PENDING_APPROVAL · APPROVED · ACTIVE · SUPERSEDED · REJECTED |
| SubmittedBy | bigint | ✓ |  | → `core.AppUser` |
| SubmittedAt | datetime2(3) | ✓ |  |  |
| ApprovedBy | bigint | ✓ |  | → `core.AppUser` |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| ActivatedAt | datetime2(3) | ✓ |  |  |
| PricingNote | nvarchar(2000) | ✓ |  |  |
| LineCount | int |  | 0 |  |
| TotalValueExVat | decimal(19,4) |  | 0 |  |
| TotalPrice | decimal(19,4) |  | 0 |  |
| RuleVersionsJson | nvarchar(max) | ✓ |  | JSON |
| CalculatedAt | datetime2(3) | ✓ |  |  |
| SelfApproved | bit |  | 0 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (PriceListId, VersionNo); (PriceListId) WHERE IsDeleted = 0 AND Status = 'ACTIVE'

**Check:** `VersionNo > 0`; `EffectiveTo IS NULL OR EffectiveTo > EffectiveFrom`; `ApprovedBy IS NULL OR ApprovedBy <> CreatedBy OR SelfApproved = 1`; `ApprovedBy IS NULL OR SubmittedBy IS NULL OR ApprovedBy <> SubmittedBy OR SelfApproved = 1`; `Status NOT IN ('APPROVED','ACTIVE','SUPERSEDED') OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL)`; `Status <> 'ACTIVE' OR ActivatedAt IS NOT NULL`; `LineCount >= 0`; `TotalValueExVat >= 0`; `TotalPrice >= 0`

### `prop.PriceListLine` <sub>line</sub>
Giá một sản phẩm trong một phiên bản; số tiền do PriceCalculator tính theo TAX_VAT, MAINTENANCE_FUND, PRICE_ROUNDING. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| PriceListVersionId | bigint |  |  | → `prop.PriceListVersion` |
| PropertyId | bigint |  |  | → `prop.Property` |
| UnitPriceExVat | decimal(19,4) | ✓ |  |  |
| PriceExVat | decimal(19,4) |  |  |  |
| LandValueDeductible | decimal(19,4) |  | 0 |  |
| VatBase | decimal(19,4) |  |  |  |
| VatAmount | decimal(19,4) |  |  |  |
| PriceIncVat | decimal(19,4) |  |  |  |
| MaintenanceFee | decimal(19,4) |  | 0 |  |
| TotalPrice | decimal(19,4) |  |  |  |
| FactorsJson | nvarchar(max) | ✓ |  | JSON |
| Note | nvarchar(500) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (PriceListVersionId, PropertyId)

**Check:** `PriceExVat > 0`; `UnitPriceExVat IS NULL OR UnitPriceExVat > 0`; `LandValueDeductible >= 0`; `LandValueDeductible <= PriceExVat`; `VatBase = PriceExVat - LandValueDeductible`; `VatAmount >= 0`; `PriceIncVat = PriceExVat + VatAmount`; `MaintenanceFee >= 0`; `TotalPrice = PriceIncVat + MaintenanceFee`

### `prop.SalesPolicy` <sub>biz</sub>
Chính sách bán hàng có phiên bản (03 §5): điều kiện + cách tính bằng JSON khai báo, duyệt qua workflow SALES_POLICY. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| ProjectId | bigint |  |  | → `prj.Project` |
| PolicyCode | nvarchar(50) |  |  |  |
| PolicyName | nvarchar(255) |  |  |  |
| PolicyType | nvarchar(30) |  |  | DISCOUNT · GIFT · INTEREST_SUPPORT · LEASEBACK · PAYMENT_METHOD · LOYALTY · INTERNAL · OTHER |
| VersionNo | int |  |  |  |
| EffectiveFrom | date |  |  |  |
| EffectiveTo | date | ✓ |  |  |
| Priority | int |  | 100 |  |
| Stackable | bit |  | 0 |  |
| StackGroup | nvarchar(50) | ✓ |  |  |
| ConditionJson | nvarchar(max) |  |  | JSON |
| CalculationJson | nvarchar(max) |  |  | JSON |
| MaxValuePct | decimal(9,4) | ✓ |  |  |
| Description | nvarchar(2000) | ✓ |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · PENDING_APPROVAL · APPROVED · RETIRED · REJECTED |
| SubmittedBy | bigint | ✓ |  | → `core.AppUser` |
| SubmittedAt | datetime2(3) | ✓ |  |  |
| ApprovedBy | bigint | ✓ |  | → `core.AppUser` |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| RetiredBy | bigint | ✓ |  | → `core.AppUser` |
| RetiredAt | datetime2(3) | ✓ |  |  |
| RetireReason | nvarchar(1000) | ✓ |  |  |
| SelfApproved | bit |  | 0 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (ProjectId, PolicyCode, VersionNo)

**Check:** `VersionNo > 0`; `EffectiveTo IS NULL OR EffectiveTo >= EffectiveFrom`; `Priority BETWEEN 0 AND 10000`; `MaxValuePct IS NULL OR (MaxValuePct > 0 AND MaxValuePct <= 100)`; `ApprovedBy IS NULL OR ApprovedBy <> CreatedBy OR SelfApproved = 1`; `ApprovedBy IS NULL OR SubmittedBy IS NULL OR ApprovedBy <> SubmittedBy OR SelfApproved = 1`; `Status NOT IN ('APPROVED','RETIRED') OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL)`

### `prop.PaymentPlanTemplate` <sub>biz</sub>
Phương thức thanh toán (mẫu lịch thanh toán) có phiên bản (03 §2.6, ADR-089): tiến độ từng đợt + chính sách phạt chậm thanh toán tham chiếu (col.PenaltyPolicy đã duyệt, cùng pháp nhân); kiểm trần COL_PAYMENT_CAPS trước khi trình workflow PAYMENT_PLAN_TEMPLATE. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| ProjectId | bigint |  |  | → `prj.Project` |
| PlanCode | nvarchar(50) |  |  |  |
| PlanName | nvarchar(255) |  |  |  |
| PlanType | nvarchar(30) |  |  | STANDARD · FAST · BANK_LOAN · CUSTOM |
| VersionNo | int |  |  |  |
| EffectiveFrom | date |  |  |  |
| EffectiveTo | date | ✓ |  |  |
| Description | nvarchar(2000) | ✓ |  |  |
| CapCheckJson | nvarchar(max) | ✓ |  | JSON |
| PenaltyPolicyId | bigint | ✓ |  | → `col.PenaltyPolicy` |
| PriceFormulaCode | nvarchar(50) | ✓ |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · PENDING_APPROVAL · APPROVED · RETIRED · REJECTED |
| SubmittedBy | bigint | ✓ |  | → `core.AppUser` |
| SubmittedAt | datetime2(3) | ✓ |  |  |
| ApprovedBy | bigint | ✓ |  | → `core.AppUser` |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| RetiredBy | bigint | ✓ |  | → `core.AppUser` |
| RetiredAt | datetime2(3) | ✓ |  |  |
| RetireReason | nvarchar(1000) | ✓ |  |  |
| SelfApproved | bit |  | 0 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (ProjectId, PlanCode, VersionNo)

**Check:** `VersionNo > 0`; `EffectiveTo IS NULL OR EffectiveTo >= EffectiveFrom`; `ApprovedBy IS NULL OR ApprovedBy <> CreatedBy OR SelfApproved = 1`; `ApprovedBy IS NULL OR SubmittedBy IS NULL OR ApprovedBy <> SubmittedBy OR SelfApproved = 1`; `Status NOT IN ('APPROVED','RETIRED') OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL)`

### `prop.PaymentPlanTemplateLine` <sub>line</sub>
Một đợt của phương thức thanh toán: thời điểm đến hạn + câu chữ điều kiện đến hạn in trên HĐ (DueTermText, ADR-089) + cơ sở tính; đúng một dòng REMAINDER cho gốc (kiểm ở service). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| TemplateId | bigint |  |  | → `prop.PaymentPlanTemplate` |
| SeqNo | smallint |  |  |  |
| LineName | nvarchar(255) |  |  |  |
| TriggerType | nvarchar(30) |  |  | ON_SIGNING · DAYS_AFTER_SIGNING · FIXED_DATE · MILESTONE · ON_HANDOVER · ON_CERTIFICATE |
| DaysOffset | int | ✓ |  |  |
| FixedDate | date | ✓ |  |  |
| MilestoneCode | nvarchar(50) | ✓ |  |  |
| BasisType | nvarchar(30) |  |  | PCT_OF_PRICE_EX_VAT · PCT_OF_PRICE_INC_VAT · FIXED_AMOUNT · MAINTENANCE_FEE · REMAINDER |
| Pct | decimal(9,4) | ✓ |  |  |
| Amount | decimal(19,4) | ✓ |  |  |
| Component | nvarchar(30) |  | 'PRINCIPAL' | PRINCIPAL · MAINTENANCE_FEE · CERTIFICATE_FEE · OTHER |
| GraceDays | smallint |  | 0 |  |
| DueTermText | nvarchar(500) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (TemplateId, SeqNo)

**Check:** `SeqNo > 0`; `GraceDays >= 0`; `TriggerType <> 'DAYS_AFTER_SIGNING' OR (DaysOffset IS NOT NULL AND DaysOffset >= 0)`; `TriggerType <> 'FIXED_DATE' OR FixedDate IS NOT NULL`; `TriggerType <> 'MILESTONE' OR MilestoneCode IS NOT NULL`; `BasisType NOT IN ('PCT_OF_PRICE_EX_VAT','PCT_OF_PRICE_INC_VAT') OR (Pct IS NOT NULL AND Pct > 0 AND Pct <= 100)`; `BasisType <> 'FIXED_AMOUNT' OR (Amount IS NOT NULL AND Amount > 0)`; `BasisType <> 'MAINTENANCE_FEE' OR Component = 'MAINTENANCE_FEE'`; `BasisType <> 'REMAINDER' OR Component = 'PRINCIPAL'`

### `prop.PropertyStatusDimension` <sub>sys</sub>
Chiều trạng thái và module chủ (10 §2.1) – chỉ đổi qua migration. RLS: không (danh mục toàn cục).

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| DimensionCode | nvarchar(50) |  |  |  |
| Name | nvarchar(255) |  |  |  |
| OwnerModule | nvarchar(50) |  |  |  |
| ChangeMode | nvarchar(30) |  |  | COMMAND · DERIVED · EVENT · MIXED |
| SortOrder | int |  |  |  |

**Unique:** (DimensionCode)

### `prop.PropertyStatusCode` <sub>sys</sub>
Mã trạng thái chuẩn theo chiều (10 §2.2) – tenant không tạo mã mới. RLS: không (danh mục toàn cục).

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| DimensionCode | nvarchar(50) |  |  |  |
| StatusCode | nvarchar(50) |  |  |  |
| DefaultLabelVi | nvarchar(255) |  |  |  |
| DefaultLabelEn | nvarchar(255) |  |  |  |
| IsInitial | bit |  |  |  |
| IsTerminal | bit |  |  |  |
| SemanticGroup | nvarchar(50) | ✓ |  |  |
| SortOrder | int |  |  |  |

**Unique:** (DimensionCode, StatusCode)

### `prop.PropertyStatusHistory` <sub>log</sub>
Lịch sử thay đổi trạng thái (chỉ ghi thêm): chiều, từ→đến, nguồn, lý do, thời điểm nghiệp vụ, người/job. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| PropertyId | bigint |  |  | → `prop.Property` |
| DimensionCode | nvarchar(50) |  |  |  |
| FromStatus | nvarchar(50) |  |  |  |
| ToStatus | nvarchar(50) |  |  |  |
| ChangeKind | nvarchar(30) |  | 'NORMAL' | NORMAL · CORRECTION · BULK · RERELEASE |
| TriggerKind | nvarchar(30) |  |  | COMMAND · EVENT · DERIVED · JOB |
| SourceModule | nvarchar(50) |  |  |  |
| SourceType | nvarchar(50) | ✓ |  |  |
| SourceId | bigint | ✓ |  |  |
| TransactionId | bigint | ✓ |  |  |
| ReasonCode | nvarchar(50) | ✓ |  |  |
| Reason | nvarchar(1000) | ✓ |  |  |
| EffectiveAt | datetime2(3) |  |  |  |
| ChangedBy | bigint | ✓ |  |  |
| ChangedByType | nvarchar(30) |  |  | USER · SYSTEM · JOB · INTEGRATION |
| ConfigVersionId | bigint | ✓ |  |  |
| ConstraintWarningsJson | nvarchar(max) | ✓ |  | JSON |
| CorrelationId | uniqueidentifier |  |  |  |
| StatusVersion | int |  |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |

**Check:** `FromStatus <> ToStatus`; `StatusVersion > 0`

## `crm` – Khách hàng (lát cắt 1): khách hàng có PII mã hóa, định danh, kênh liên hệ, đồng ý, lead, cơ hội, hoạt động, nghi trùng (đợt E2)

### `crm.Customer` <sub>ten</sub>
Khách hàng cấp tenant; chỉ nhìn thấy qua CustomerEntityLink tới pháp nhân trong phạm vi (BQ-37). PII nhạy cảm lưu mã hóa. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CustomerCode | nvarchar(50) |  |  |  |
| CustomerType | nvarchar(30) |  |  | INDIVIDUAL · ORGANIZATION |
| FullName | nvarchar(255) |  |  |  |
| FullNameNormalized | nvarchar(255) |  |  |  |
| DateOfBirthEnc | varbinary(64) | ✓ |  |  |
| Gender | nvarchar(30) | ✓ |  | M · F · O |
| NationalityCode | nvarchar(2) | ✓ |  |  |
| IsForeigner | bit |  | 0 |  |
| TaxCode | nvarchar(20) | ✓ |  |  |
| PartnerId | bigint | ✓ |  |  |
| OwnerUserId | bigint | ✓ |  | → `core.AppUser` |
| OwnerAgencyPartnerId | bigint | ✓ |  |  |
| ProtectedUntil | datetime2(3) | ✓ |  |  |
| SegmentCode | nvarchar(50) | ✓ |  |  |
| SourceChannel | nvarchar(50) | ✓ |  |  |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · INACTIVE · MERGED · ANONYMIZED |
| MergedIntoCustomerId | bigint | ✓ |  | → `crm.Customer` |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, CustomerCode)

**Check:** `Status <> 'MERGED' OR MergedIntoCustomerId IS NOT NULL`; `MergedIntoCustomerId IS NULL OR MergedIntoCustomerId <> Id`

### `crm.CustomerIdentity` <sub>line</sub>
Giấy tờ định danh: số mã hóa + băm HMAC (tra trùng) + dạng che; xem đầy đủ cần crm.customer.pii.view + step-up + audit. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CustomerId | bigint |  |  | → `crm.Customer` |
| IdType | nvarchar(30) |  |  | CCCD · CMND · PASSPORT · BUSINESS_REG · OTHER |
| IdNumberEnc | varbinary(128) |  |  |  |
| IdNumberHash | varbinary(32) |  |  |  |
| IdNumberMasked | nvarchar(30) |  |  |  |
| IssuedDate | date | ✓ |  |  |
| IssuedPlace | nvarchar(255) | ✓ |  |  |
| ExpiryDate | date | ✓ |  |  |
| IsPrimary | bit |  | 0 |  |
| VerifiedBy | bigint | ✓ |  |  |
| VerifiedAt | datetime2(3) | ✓ |  |  |
| DocumentId | bigint | ✓ |  | → `doc.Document` |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, IdType, IdNumberHash)

**Check:** `ExpiryDate IS NULL OR IssuedDate IS NULL OR ExpiryDate >= IssuedDate`

### `crm.CustomerContactPoint` <sub>line</sub>
Kênh liên hệ (SĐT chuẩn hóa E.164 trước khi băm); ngừng dùng = IsActive 0, không xóa. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CustomerId | bigint |  |  | → `crm.Customer` |
| Channel | nvarchar(30) |  |  | PHONE · EMAIL · ZALO · ADDRESS |
| AddressType | nvarchar(30) | ✓ |  | PERMANENT · CONTACT · BILLING |
| ValueEnc | varbinary(1024) |  |  |  |
| ValueHash | varbinary(32) |  |  |  |
| ValueMasked | nvarchar(255) |  |  |  |
| IsPrimary | bit |  | 0 |  |
| IsVerified | bit |  | 0 |  |
| IsActive | bit |  | 1 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Check:** `Channel = 'ADDRESS' OR AddressType IS NULL`

### `crm.CustomerProjectLink` <sub>line</sub>
Neo phạm vi dự án của khách (05 §3). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CustomerId | bigint |  |  | → `crm.Customer` |
| ProjectId | bigint |  |  | → `prj.Project` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| LinkReason | nvarchar(30) |  |  | LEAD · OPPORTUNITY · TRANSACTION · SERVICE · IMPORT |
| FirstLinkedAt | datetime2(3) |  |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (CustomerId, ProjectId)

### `crm.CustomerEntityLink` <sub>line</sub>
Khách hàng được pháp nhân nào nhìn thấy (BQ-37). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CustomerId | bigint |  |  | → `crm.Customer` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| LinkReason | nvarchar(30) |  |  | LEAD · OPPORTUNITY · TRANSACTION · SERVICE · IMPORT |
| FirstLinkedAt | datetime2(3) |  |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (CustomerId, LegalEntityId)

### `crm.Consent` <sub>ten</sub>
Đồng ý xử lý dữ liệu cá nhân theo mục đích + phiên bản chính sách; rút đồng ý = đặt WithdrawnAt một lần (BQ-31). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CustomerId | bigint |  |  | → `crm.Customer` |
| PurposeCode | nvarchar(50) |  |  |  |
| PolicyVersion | nvarchar(20) |  |  |  |
| Granted | bit |  |  |  |
| Channel | nvarchar(30) |  |  | WEB_FORM · PAPER · APP · CALL_RECORDED · OTHER |
| EvidenceDocumentId | bigint | ✓ |  | → `doc.Document` |
| GrantedAt | datetime2(3) |  |  |  |
| WithdrawnAt | datetime2(3) | ✓ |  |  |
| WithdrawnChannel | nvarchar(50) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Check:** `WithdrawnAt IS NULL OR WithdrawnAt >= GrantedAt`; `WithdrawnAt IS NULL OR WithdrawnChannel IS NOT NULL`

### `crm.Lead` <sub>biz</sub>
Khách tiềm năng; nhập idempotent theo (ExternalSource, ExternalRef); SĐT/email mã hóa + băm. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| LeadCode | nvarchar(50) |  |  |  |
| ProjectId | bigint | ✓ |  | → `prj.Project` |
| CustomerId | bigint | ✓ |  | → `crm.Customer` |
| FullName | nvarchar(255) |  |  |  |
| PhoneEnc | varbinary(256) | ✓ |  |  |
| PhoneHash | varbinary(32) | ✓ |  |  |
| PhoneMasked | nvarchar(30) | ✓ |  |  |
| EmailEnc | varbinary(512) | ✓ |  |  |
| EmailHash | varbinary(32) | ✓ |  |  |
| EmailMasked | nvarchar(255) | ✓ |  |  |
| FirstContactDueAt | datetime2(3) | ✓ |  |  |
| FirstContactedAt | datetime2(3) | ✓ |  |  |
| SourceChannel | nvarchar(50) |  |  |  |
| CampaignId | bigint | ✓ |  | → `mkt.Campaign` |
| AgencyPartnerId | bigint | ✓ |  |  |
| UtmJson | nvarchar(max) | ✓ |  | JSON |
| InterestJson | nvarchar(max) | ✓ |  | JSON |
| Score | int | ✓ |  |  |
| ScoreModelVersion | nvarchar(20) | ✓ |  |  |
| AssignedUserId | bigint | ✓ |  | → `core.AppUser` |
| AssignedAt | datetime2(3) | ✓ |  |  |
| Status | nvarchar(30) |  | 'NEW' | NEW · CONTACTING · QUALIFIED · UNQUALIFIED · CONVERTED · DUPLICATE · LOST |
| StatusReason | nvarchar(1000) | ✓ |  |  |
| DuplicateOfLeadId | bigint | ✓ |  | → `crm.Lead` |
| ExternalSource | nvarchar(50) | ✓ |  |  |
| ExternalRef | nvarchar(200) | ✓ |  |  |
| Note | nvarchar(2000) | ✓ |  |  |
| LostReasonCode | nvarchar(50) | ✓ |  |  |
| UnqualifiedReasonCode | nvarchar(50) | ✓ |  |  |
| ReopenCount | int |  | 0 |  |
| Priority | nvarchar(30) | ✓ |  | LOW · NORMAL · HIGH · URGENT |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, LeadCode); (TenantId, ExternalSource, ExternalRef) WHERE ExternalSource IS NOT NULL AND ExternalRef IS NOT NULL

**Check:** `(PhoneEnc IS NULL AND PhoneHash IS NULL AND PhoneMasked IS NULL) OR (PhoneEnc IS NOT NULL AND PhoneHash IS NOT NULL AND PhoneMasked IS NOT NULL)`; `(EmailEnc IS NULL AND EmailHash IS NULL AND EmailMasked IS NULL) OR (EmailEnc IS NOT NULL AND EmailHash IS NOT NULL AND EmailMasked IS NOT NULL)`; `Status <> 'DUPLICATE' OR DuplicateOfLeadId IS NOT NULL`; `Status <> 'CONVERTED' OR CustomerId IS NOT NULL`; `Status = 'UNQUALIFIED' OR UnqualifiedReasonCode IS NULL`; `ReopenCount >= 0`; `Status <> 'UNQUALIFIED' OR StatusReason IS NOT NULL OR UnqualifiedReasonCode IS NOT NULL`; `Status <> 'LOST' OR StatusReason IS NOT NULL OR LostReasonCode IS NOT NULL`; `DuplicateOfLeadId IS NULL OR DuplicateOfLeadId <> Id`; `(ExternalSource IS NULL AND ExternalRef IS NULL) OR (ExternalSource IS NOT NULL AND ExternalRef IS NOT NULL)`; `LostReasonCode IS NULL OR Status = 'LOST'`

### `crm.Opportunity` <sub>biz</sub>
Cơ hội bán hàng của khách tại một dự án. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| OpportunityCode | nvarchar(50) |  |  |  |
| CustomerId | bigint |  |  | → `crm.Customer` |
| ProjectId | bigint |  |  | → `prj.Project` |
| LeadId | bigint | ✓ |  | → `crm.Lead` |
| OwnerUserId | bigint |  |  | → `core.AppUser` |
| AgencyPartnerId | bigint | ✓ |  |  |
| Stage | nvarchar(30) |  | 'NEW' | NEW · NEEDS_IDENTIFIED · SITE_VISIT · NEGOTIATION · HOLD · DEPOSIT · WON · LOST |
| ExpectedValue | decimal(19,4) | ✓ |  |  |
| ExpectedCloseDate | date | ✓ |  |  |
| LostReasonCode | nvarchar(50) | ✓ |  |  |
| TransactionId | bigint | ✓ |  |  |
| StageBeforeClose | nvarchar(50) | ✓ |  |  |
| CloseNote | nvarchar(1000) | ✓ |  |  |
| ClosedAt | datetime2(3) | ✓ |  |  |
| ClosedBy | bigint | ✓ |  | → `core.AppUser` |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, OpportunityCode)

**Check:** `ExpectedValue IS NULL OR ExpectedValue >= 0`; `Stage <> 'LOST' OR LostReasonCode IS NOT NULL`; `Stage = 'LOST' OR LostReasonCode IS NULL`; `Stage NOT IN ('WON','LOST') OR (ClosedAt IS NOT NULL AND StageBeforeClose IS NOT NULL)`; `Stage IN ('WON','LOST') OR (ClosedAt IS NULL AND ClosedBy IS NULL AND StageBeforeClose IS NULL)`

### `crm.OpportunityInterest` <sub>biz</sub>
Sản phẩm khách quan tâm trong một cơ hội (danh sách tư vấn / xem nhà); không phải giữ chỗ. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| OpportunityId | bigint |  |  | → `crm.Opportunity` |
| PropertyId | bigint |  |  | → `prop.Property` |
| InterestLevel | nvarchar(30) |  | 'MEDIUM' | LOW · MEDIUM · HIGH |
| Note | nvarchar(500) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (OpportunityId, PropertyId) WHERE IsDeleted = 0

### `crm.LeadTag` <sub>ten</sub>
Thẻ gắn trên lead (ADR-096): mã thuộc danh mục CRM_LEAD_TAG của tenant; gắn bởi người dùng hoặc hành động "đặt trường" của quy tắc tự động hoá (danh sách trắng). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LeadId | bigint |  |  | → `crm.Lead` |
| TagCode | nvarchar(50) |  |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (LeadId, TagCode) WHERE IsDeleted = 0

### `crm.CustomerTag` <sub>ten</sub>
Thẻ gắn trên khách hàng (ADR-088): mã thuộc danh mục CRM_CUSTOMER_TAG của tenant; gỡ thẻ = xóa mềm, gắn lại = dòng mới. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CustomerId | bigint |  |  | → `crm.Customer` |
| TagCode | nvarchar(50) |  |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (CustomerId, TagCode) WHERE IsDeleted = 0

### `crm.Activity` <sub>biz</sub>
Hoạt động chăm sóc (gọi, gặp, xem nhà, ghi chú…) gắn với khách, lead hoặc cơ hội. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| CustomerId | bigint | ✓ |  | → `crm.Customer` |
| LeadId | bigint | ✓ |  | → `crm.Lead` |
| OpportunityId | bigint | ✓ |  | → `crm.Opportunity` |
| ActivityType | nvarchar(50) |  |  |  |
| Subject | nvarchar(255) |  |  |  |
| Content | nvarchar(max) | ✓ |  |  |
| DueAt | datetime2(3) | ✓ |  |  |
| DoneAt | datetime2(3) | ✓ |  |  |
| OwnerUserId | bigint |  |  | → `core.AppUser` |
| OutcomeCode | nvarchar(50) | ✓ |  |  |
| Source | nvarchar(30) |  | 'USER' | USER · SYSTEM · AI_PROPOSAL |
| AiProposalId | bigint | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Check:** `CustomerId IS NOT NULL OR LeadId IS NOT NULL OR OpportunityId IS NOT NULL`

### `crm.PiiReveal` <sub>log</sub>
Lần xem PII đầy đủ (kèm AuditLog PII_REVEAL): hạn mức 20 lần/giờ/người dùng (06 §1.9). Không lưu giá trị. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CustomerId | bigint |  |  | → `crm.Customer` |
| UserId | bigint |  |  | → `core.AppUser` |
| Items | nvarchar(500) |  |  |  |
| Reason | nvarchar(1000) |  |  |  |
| TraceId | nvarchar(64) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |

### `crm.DuplicateCandidate` <sub>ten</sub>
Cặp nghi trùng chờ người xử lý (không tự gộp). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| EntityType | nvarchar(30) |  |  | LEAD · CUSTOMER |
| LeftId | bigint |  |  |  |
| RightId | bigint |  |  |  |
| MatchKeys | nvarchar(200) |  |  |  |
| Score | decimal(9,4) |  |  |  |
| Status | nvarchar(30) |  | 'OPEN' | OPEN · MERGED · DISMISSED |
| ResolvedBy | bigint | ✓ |  |  |
| ResolvedAt | datetime2(3) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, EntityType, LeftId, RightId)

**Check:** `LeftId < RightId`; `Score >= 0 AND Score <= 100`

### `crm.CustomerMerge` <sub>log</sub>
Gộp khách trùng (ADR-061): hồ sơ bị gộp chuyển MERGED, trỏ về hồ sơ giữ lại; không chuyển / xóa dữ liệu con. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| SurvivorId | bigint |  |  | → `crm.Customer` |
| MergedId | bigint |  |  | → `crm.Customer` |
| DuplicateCandidateId | bigint | ✓ |  | → `crm.DuplicateCandidate` |
| Reason | nvarchar(1000) |  |  |  |
| MergedBy | bigint |  |  | → `core.AppUser` |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |

**Unique:** (TenantId, MergedId)

**Check:** `SurvivorId <> MergedId`

### `crm.CustomerProtection` <sub>ten</sub>
Bảo vệ khách hàng (LD-006): khách, người bán / đại lý được bảo vệ, từ, đến, nguồn, trạng thái; hết hạn theo thời gian, chuyển giao thì kết thúc và mở dòng mới. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CustomerId | bigint |  |  | → `crm.Customer` |
| LegalEntityId | bigint | ✓ |  | → `core.LegalEntity` |
| ProtectionScope | nvarchar(30) |  |  | SALE · AGENCY |
| OwnerUserId | bigint | ✓ |  | → `core.AppUser` |
| AgencyPartnerId | bigint | ✓ |  |  |
| FromAt | datetime2(3) |  |  |  |
| ToAt | datetime2(3) |  |  |  |
| Source | nvarchar(30) |  |  | REGISTER · LEAD_CONVERT · REASSIGN |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · ENDED |
| ProtectionDays | int |  |  |  |
| ExtendOnActivity | bit |  | 0 |  |
| RuleVersionId | bigint | ✓ |  |  |
| EndedAt | datetime2(3) | ✓ |  |  |
| EndReason | nvarchar(1000) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (CustomerId) WHERE Status = 'ACTIVE' AND IsDeleted = 0

**Check:** `ToAt > FromAt`; `ProtectionDays BETWEEN 1 AND 365`; `ProtectionScope <> 'SALE' OR OwnerUserId IS NOT NULL`; `ProtectionScope <> 'AGENCY' OR AgencyPartnerId IS NOT NULL`; `Status = 'ACTIVE' OR EndedAt IS NOT NULL`

## `sal` – Bán hàng (lát cắt 2–3): giao dịch, bên mua, giữ chỗ, báo giá (máy tính M06), đặt cọc, hủy, đổi căn (đợt E2)

### `sal.Transaction` <sub>biz</sub>
Giao dịch bán một sản phẩm (ADR-004): tối đa một giao dịch đang hiệu lực trên một căn (unique lọc IsActive). RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| TransactionNo | nvarchar(50) |  |  |  |
| ProjectId | bigint |  |  | → `prj.Project` |
| SubdivisionId | bigint |  |  | → `prj.Subdivision` |
| PropertyId | bigint |  |  | → `prop.Property` |
| PrimaryCustomerId | bigint |  |  | → `crm.Customer` |
| SalesChannel | nvarchar(30) |  |  | DIRECT · AGENCY |
| AgencyPartnerId | bigint | ✓ |  |  |
| SalesUserId | bigint |  |  | → `core.AppUser` |
| OpportunityId | bigint | ✓ |  |  |
| Status | nvarchar(30) |  |  | QUEUED · HOLD · BOOKED · DEPOSITED · CONTRACT_DRAFTING · CONTRACT_SIGNED · HANDED_OVER · CERTIFIED · COMPLETED · EXPIRED · RELEASED · CANCELLED · TERMINATED · SWAPPED_OUT |
| IsActive | bit |  |  |  |
| DealGroupId | bigint | ✓ |  |  |
| StatusChangedAt | datetime2(3) |  |  |  |
| PriceListLineId | bigint | ✓ |  | → `prop.PriceListLine` |
| AcceptedQuotationId | bigint | ✓ |  |  |
| ContractId | bigint | ✓ |  |  |
| SwappedFromTransactionId | bigint | ✓ |  | → `sal.Transaction` |
| CurrencyCode | nvarchar(3) |  | 'VND' |  |
| CloseReason | nvarchar(1000) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, TransactionNo); (PropertyId) WHERE IsActive = 1 AND IsDeleted = 0

**Check:** `IsActive = CASE WHEN Status IN ('QUEUED','EXPIRED','RELEASED','CANCELLED','TERMINATED','SWAPPED_OUT') THEN 0 ELSE 1 END`; `(SalesChannel = 'AGENCY' AND AgencyPartnerId IS NOT NULL) OR (SalesChannel = 'DIRECT' AND AgencyPartnerId IS NULL)`; `CurrencyCode = 'VND'`; `IsActive = 1 OR CloseReason IS NOT NULL OR Status = 'QUEUED'`; `SwappedFromTransactionId IS NULL OR SwappedFromTransactionId <> Id`

### `sal.TransactionStatusHistory` <sub>log</sub>
Lịch sử trạng thái giao dịch (chỉ ghi thêm). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| TransactionId | bigint |  |  | → `sal.Transaction` |
| FromStatus | nvarchar(50) | ✓ |  |  |
| ToStatus | nvarchar(50) |  |  |  |
| Reason | nvarchar(1000) | ✓ |  |  |
| ChangedBy | bigint | ✓ |  |  |
| SourceType | nvarchar(50) | ✓ |  |  |
| SourceId | bigint | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |

**Check:** `FromStatus IS NULL OR FromStatus <> ToStatus`

### `sal.TransactionParty` <sub>line</sub>
Bên tham gia giao dịch; bên hiện hành = ValidTo IS NULL; tổng sở hữu BUYER + CO_BUYER = 100 (service). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| TransactionId | bigint |  |  | → `sal.Transaction` |
| CustomerId | bigint |  |  | → `crm.Customer` |
| PartyRole | nvarchar(30) |  |  | BUYER · CO_BUYER · REPRESENTATIVE · AUTHORIZED_PERSON · GUARANTOR |
| OwnershipPct | decimal(9,4) | ✓ |  |  |
| ValidFrom | datetime2(3) |  |  |  |
| ValidTo | datetime2(3) | ✓ |  |  |
| ContractTransferId | bigint | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (TransactionId, CustomerId, PartyRole) WHERE ValidTo IS NULL

**Check:** `(PartyRole IN ('BUYER','CO_BUYER') AND OwnershipPct IS NOT NULL AND OwnershipPct > 0 AND OwnershipPct <= 100) OR (PartyRole NOT IN ('BUYER','CO_BUYER') AND OwnershipPct IS NULL)`; `ValidTo IS NULL OR ValidTo >= ValidFrom`

### `sal.Hold` <sub>biz</sub>
Giữ chỗ có thời hạn theo SAL_HOLD_POLICY; job sal-hold-expiry trả căn khi hết hạn. Lát này không thu tiền giữ chỗ (BQ-12). RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| TransactionId | bigint |  |  | → `sal.Transaction` |
| HoldNo | nvarchar(50) |  |  |  |
| HeldAt | datetime2(3) |  |  |  |
| ExpiresAt | datetime2(3) |  |  |  |
| QueuePosition | smallint |  | 1 |  |
| HoldAmount | decimal(19,4) |  | 0 |  |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · CONVERTED · EXPIRED · RELEASED |
| ExtendedCount | smallint |  | 0 |  |
| ClosedAt | datetime2(3) | ✓ |  |  |
| ReleasedBy | bigint | ✓ |  |  |
| ReleaseReason | nvarchar(500) | ✓ |  |  |
| RuleVersionId | bigint | ✓ |  |  |
| ApprovalStatus | nvarchar(30) |  | 'NOT_REQUIRED' | NOT_REQUIRED · PENDING · APPROVED · REJECTED · WITHDRAWN |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, HoldNo); (TransactionId) WHERE Status = 'ACTIVE' AND IsDeleted = 0

**Check:** `ExpiresAt > HeldAt OR (ExpiresAt = HeldAt AND Status = 'CONVERTED')`; `QueuePosition >= 1`; `HoldAmount >= 0`; `ExtendedCount >= 0`; `Status = 'ACTIVE' OR ClosedAt IS NOT NULL`; `Status <> 'RELEASED' OR ReleaseReason IS NOT NULL`; `Status <> 'CONVERTED' OR ApprovalStatus IN ('NOT_REQUIRED','APPROVED')`

### `sal.Quotation` <sub>biz</sub>
Báo giá; mọi số tiền do máy tính báo giá của M06 sinh (không nhận từ client/AI); duyệt chiết khấu qua workflow QUOTATION_DISCOUNT. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| QuotationNo | nvarchar(50) |  |  |  |
| TransactionId | bigint | ✓ |  | → `sal.Transaction` |
| ProjectId | bigint |  |  | → `prj.Project` |
| PropertyId | bigint |  |  | → `prop.Property` |
| CustomerId | bigint | ✓ |  | → `crm.Customer` |
| PriceListLineId | bigint |  |  | → `prop.PriceListLine` |
| PaymentPlanTemplateId | bigint |  |  | → `prop.PaymentPlanTemplate` |
| PriceExVat | decimal(19,4) |  |  |  |
| DiscountTotal | decimal(19,4) |  |  |  |
| DiscountPctOfList | decimal(9,4) |  |  |  |
| NetPriceExVat | decimal(19,4) |  |  |  |
| LandValueDeductible | decimal(19,4) |  |  |  |
| VatAmount | decimal(19,4) |  |  |  |
| MaintenanceFee | decimal(19,4) |  |  |  |
| TotalPrice | decimal(19,4) |  |  |  |
| ExpectedSignDate | date | ✓ |  |  |
| InputJson | nvarchar(max) |  |  | JSON |
| ScheduleJson | nvarchar(max) |  |  | JSON |
| CapCheckJson | nvarchar(max) |  |  | JSON |
| RuleVersionsJson | nvarchar(max) |  |  | JSON |
| CalcEngineVersion | nvarchar(20) |  |  |  |
| CalculatedAt | datetime2(3) |  |  |  |
| ValidUntil | datetime2(3) |  |  |  |
| RequiresApproval | bit |  | 0 |  |
| ApproverRole | nvarchar(50) | ✓ |  |  |
| IssuedBy | bigint | ✓ |  |  |
| IssuedAt | datetime2(3) | ✓ |  |  |
| ApprovedBy | bigint | ✓ |  |  |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| AcceptedAt | datetime2(3) | ✓ |  |  |
| AcceptedBy | bigint | ✓ |  |  |
| AcceptedChannel | nvarchar(30) | ✓ |  | IN_PERSON · PORTAL · EMAIL · ZALO |
| AcceptanceEvidenceDocumentId | bigint | ✓ |  | → `doc.Document` |
| CancelReason | nvarchar(1000) | ✓ |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · PENDING_APPROVAL · ISSUED · ACCEPTED · EXPIRED · SUPERSEDED · CANCELLED · REJECTED |
| PriceFormulaCode | nvarchar(50) | ✓ |  |  |
| PriceFormulaVersionId | bigint | ✓ |  |  |
| PriceFormulaVersionNo | int | ✓ |  |  |
| PriceFormulaSnapshotId | bigint | ✓ |  |  |
| SelfApproved | bit |  | 0 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, QuotationNo); (TransactionId) WHERE Status = 'ACCEPTED' AND IsDeleted = 0

**Check:** `PriceExVat > 0`; `DiscountTotal >= 0 OR PriceFormulaCode IS NOT NULL`; `NetPriceExVat = PriceExVat - DiscountTotal`; `NetPriceExVat > 0`; `LandValueDeductible >= 0`; `LandValueDeductible <= NetPriceExVat`; `VatAmount >= 0`; `MaintenanceFee >= 0`; `TotalPrice = NetPriceExVat + VatAmount + MaintenanceFee`; `DiscountPctOfList <= 100 AND (DiscountPctOfList >= 0 OR PriceFormulaCode IS NOT NULL)`; `ApprovedBy IS NULL OR ApprovedBy <> CreatedBy OR SelfApproved = 1`; `(PriceFormulaCode IS NULL AND PriceFormulaVersionId IS NULL AND PriceFormulaVersionNo IS NULL AND PriceFormulaSnapshotId IS NULL) OR (PriceFormulaCode IS NOT NULL AND PriceFormulaVersionId IS NOT NULL AND PriceFormulaVersionNo >= 1)`; `RequiresApproval = 0 OR ApproverRole IS NOT NULL`; `Status <> 'ACCEPTED' OR (TransactionId IS NOT NULL AND AcceptedAt IS NOT NULL AND AcceptedChannel IS NOT NULL)`; `Status NOT IN ('ISSUED','ACCEPTED') OR IssuedAt IS NOT NULL`; `Status NOT IN ('ISSUED','ACCEPTED') OR RequiresApproval = 0 OR ApprovedBy IS NOT NULL`

### `sal.QuotationPolicyLine` <sub>line</sub>
Kết quả từng chính sách khi tính báo giá (áp dụng hoặc lý do bỏ qua) – để giải thích cho Sale/AI. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| QuotationId | bigint |  |  | → `sal.Quotation` |
| SalesPolicyId | bigint |  |  | → `prop.SalesPolicy` |
| PolicyCode | nvarchar(50) |  |  |  |
| PolicyVersionNo | int |  |  |  |
| ApplyOrder | smallint |  |  |  |
| Effect | nvarchar(50) |  |  |  |
| Result | nvarchar(50) |  |  |  |
| BaseAmount | decimal(19,4) | ✓ |  |  |
| Amount | decimal(19,4) |  |  |  |
| Capped | bit |  | 0 |  |
| Manual | bit |  | 0 |  |
| Description | nvarchar(500) |  |  |  |
| Detail | nvarchar(1000) | ✓ |  |  |
| StackGroup | nvarchar(50) | ✓ |  |  |
| BenefitKind | nvarchar(50) | ✓ |  |  |
| BenefitJson | nvarchar(max) | ✓ |  | JSON |
| InstallmentSeqNo | smallint | ✓ |  |  |
| DisplaySeqNo | smallint | ✓ |  |  |
| IsConditional | bit |  | 0 |  |
| ConditionNote | nvarchar(500) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (QuotationId, SalesPolicyId)

**Check:** `Amount >= 0`; `Result = 'APPLIED' OR Amount = 0`

### `sal.PromotionReservation` <sub>biz</sub>
Suất / ngân sách khuyến mãi (ADR-083): giữ khi phát hành báo giá của giao dịch, xác nhận khi đặt cọc, trả khi hủy / hết hạn / bị thay. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| ProjectId | bigint |  |  | → `prj.Project` |
| SalesPolicyId | bigint |  |  | → `prop.SalesPolicy` |
| PolicyCode | nvarchar(50) |  |  |  |
| QuotationId | bigint |  |  | → `sal.Quotation` |
| TransactionId | bigint |  |  | → `sal.Transaction` |
| PropertyId | bigint |  |  | → `prop.Property` |
| CustomerId | bigint |  |  | → `crm.Customer` |
| Effect | nvarchar(50) |  |  |  |
| BenefitKind | nvarchar(50) | ✓ |  |  |
| Amount | decimal(19,4) |  |  |  |
| Status | nvarchar(30) |  | 'RESERVED' | RESERVED · CONFIRMED · RELEASED |
| ExpiresAt | datetime2(3) | ✓ |  |  |
| ConfirmedAt | datetime2(3) | ✓ |  |  |
| ReleasedAt | datetime2(3) | ✓ |  |  |
| ReleaseReason | nvarchar(500) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (QuotationId, SalesPolicyId) WHERE Status <> 'RELEASED' AND IsDeleted = 0

**Check:** `Amount >= 0`; `Status <> 'RELEASED' OR (ReleasedAt IS NOT NULL AND ReleaseReason IS NOT NULL)`; `Status <> 'CONFIRMED' OR ConfirmedAt IS NOT NULL`

### `sal.Deposit` <sub>biz</sub>
Đặt cọc theo báo giá đã chấp nhận; tiền thực nhận chỉ đi qua thu tiền M12 (lát sau) – không nhập tay số đã thu. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| TransactionId | bigint |  |  | → `sal.Transaction` |
| DepositNo | nvarchar(50) |  |  |  |
| QuotationId | bigint |  |  | → `sal.Quotation` |
| AgreementContractId | bigint | ✓ |  |  |
| Amount | decimal(19,4) |  |  |  |
| DueDate | date |  |  |  |
| SignContractBy | date |  |  |  |
| PaidAmount | decimal(19,4) |  | 0 |  |
| Status | nvarchar(30) |  | 'PENDING_PAYMENT' | PENDING_PAYMENT · PAID · APPLIED · REFUND_PENDING · REFUNDED · FORFEITED · CANCELLED |
| RuleVersionId | bigint | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, DepositNo); (TransactionId) WHERE Status IN ('PENDING_PAYMENT','PAID') AND IsDeleted = 0

**Check:** `Amount > 0`; `PaidAmount >= 0`; `PaidAmount <= Amount`; `SignContractBy >= DueDate`

### `sal.Cancellation` <sub>biz</sub>
Đề nghị hủy giao dịch trước hợp đồng; duyệt qua workflow TRANSACTION_CANCEL. Số đã thu lấy từ chứng từ (không nhập tay); hoàn tiền thực hiện ở M12. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| CancellationNo | nvarchar(50) |  |  |  |
| TransactionId | bigint |  |  | → `sal.Transaction` |
| CancelType | nvarchar(30) |  |  | CUSTOMER_REQUEST · PAYMENT_DEFAULT · DEVELOPER_DECISION · OTHER |
| Reason | nvarchar(2000) |  |  |  |
| FromStatus | nvarchar(50) |  |  |  |
| CollectedAmount | decimal(19,4) |  | 0 |  |
| PenaltyAmount | decimal(19,4) |  | 0 |  |
| RefundAmount | decimal(19,4) |  | 0 |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · PENDING_APPROVAL · APPROVED · REJECTED · CANCELLED · COMPLETED |
| SubmittedBy | bigint | ✓ |  |  |
| SubmittedAt | datetime2(3) | ✓ |  |  |
| ApprovedBy | bigint | ✓ |  |  |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| CompletedAt | datetime2(3) | ✓ |  |  |
| DiscardReason | nvarchar(1000) | ✓ |  |  |
| SelfApproved | bit |  | 0 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, CancellationNo); (TransactionId) WHERE Status IN ('DRAFT','PENDING_APPROVAL') AND IsDeleted = 0

**Check:** `CollectedAmount >= 0`; `PenaltyAmount >= 0`; `RefundAmount >= 0`; `PenaltyAmount + RefundAmount <= CollectedAmount`; `ApprovedBy IS NULL OR ApprovedBy <> CreatedBy OR SelfApproved = 1`; `Status NOT IN ('APPROVED','COMPLETED') OR ApprovedAt IS NOT NULL`; `Status <> 'CANCELLED' OR DiscardReason IS NOT NULL`

### `sal.UnitSwap` <sub>biz</sub>
Đổi căn trước hợp đồng: giao dịch đích giữ căn mới trong lúc duyệt (workflow UNIT_SWAP); duyệt ⇒ giao dịch nguồn SWAPPED_OUT. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| SwapNo | nvarchar(50) |  |  |  |
| FromTransactionId | bigint |  |  | → `sal.Transaction` |
| ToTransactionId | bigint |  |  | → `sal.Transaction` |
| FromPropertyId | bigint |  |  | → `prop.Property` |
| ToPropertyId | bigint |  |  | → `prop.Property` |
| Reason | nvarchar(2000) |  |  |  |
| FromStatus | nvarchar(50) |  |  |  |
| FromTotalPrice | decimal(19,4) | ✓ |  |  |
| ToQuotationId | bigint | ✓ |  | → `sal.Quotation` |
| ToTotalPrice | decimal(19,4) | ✓ |  |  |
| TransferredAmount | decimal(19,4) |  | 0 |  |
| ApprovalVariant | nvarchar(50) | ✓ |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · PENDING_APPROVAL · APPROVED · REJECTED · CANCELLED |
| SubmittedBy | bigint | ✓ |  |  |
| SubmittedAt | datetime2(3) | ✓ |  |  |
| ApprovedBy | bigint | ✓ |  |  |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| DiscardReason | nvarchar(1000) | ✓ |  |  |
| SelfApproved | bit |  | 0 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, SwapNo); (ToTransactionId); (FromTransactionId) WHERE Status IN ('DRAFT','PENDING_APPROVAL') AND IsDeleted = 0

**Check:** `FromTransactionId <> ToTransactionId`; `FromPropertyId <> ToPropertyId`; `TransferredAmount >= 0`; `ApprovedBy IS NULL OR ApprovedBy <> CreatedBy OR SelfApproved = 1`; `Status <> 'APPROVED' OR ApprovedAt IS NOT NULL`; `Status <> 'PENDING_APPROVAL' OR ToQuotationId IS NOT NULL`; `Status <> 'CANCELLED' OR DiscardReason IS NOT NULL`

## `ctr` – Hợp đồng mua bán (lát cắt 1): mẫu HĐ được duyệt, HĐ từ giao dịch đã nộp cọc, 10 kiểm tra, rà soát pháp lý, duyệt, ký tay 4 mắt (đợt E3)

### `ctr.ContractTemplate` <sub>biz</sub>
Mẫu hợp đồng / mẫu tài liệu (tệp do pháp chế soạn, lưu ở doc) theo phiên bản; pháp chế duyệt qua workflow CONTRACT_TEMPLATE (mẫu tệp) hoặc DOC_TEMPLATE (mẫu .docx trộn trường, ADR-085), người soạn ≠ người duyệt; bản đã duyệt bất biến. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| TemplateCode | nvarchar(50) |  |  |  |
| TemplateName | nvarchar(255) |  |  |  |
| ContractKind | nvarchar(30) | ✓ |  | SALE_APARTMENT · SALE_HOUSE · LAND_USE_TRANSFER · DEPOSIT_AGREEMENT · APPENDIX · LIQUIDATION |
| ProjectId | bigint | ✓ |  | → `prj.Project` |
| VersionNo | int |  |  |  |
| DocumentId | bigint |  |  | → `doc.Document` |
| DocumentVersionNo | int |  |  |  |
| EffectiveFrom | date |  |  |  |
| EffectiveTo | date | ✓ |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · PENDING_APPROVAL · APPROVED · REJECTED · RETIRED · CANCELLED |
| SubmittedBy | bigint | ✓ |  |  |
| SubmittedAt | datetime2(3) | ✓ |  |  |
| ApprovedBy | bigint | ✓ |  | → `core.AppUser` |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| CloseReason | nvarchar(1000) | ✓ |  |  |
| DocumentType | nvarchar(30) | ✓ |  | SALE_CONTRACT · DEPOSIT_AGREEMENT · PAYMENT_NOTICE · HANDOVER_NOTICE · HANDOVER_MINUTES · LATE_PENALTY_NOTICE · PAYMENT_METHOD_AMENDMENT |
| MergeFieldsJson | nvarchar(max) | ✓ |  | JSON |
| ContainsPii | bit |  | 0 |  |
| AllowHandwriting | bit |  | 0 |  |
| NumberWordsJson | nvarchar(max) | ✓ |  | JSON |
| SelfApproved | bit |  | 0 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, TemplateCode, VersionNo)

**Check:** `VersionNo >= 1`; `DocumentVersionNo >= 1`; `EffectiveTo IS NULL OR EffectiveTo >= EffectiveFrom`; `ApprovedBy IS NULL OR ApprovedBy <> CreatedBy OR SelfApproved = 1`; `Status <> 'APPROVED' OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL)`; `Status NOT IN ('RETIRED','CANCELLED') OR CloseReason IS NOT NULL`; `ContractKind IS NOT NULL OR DocumentType IS NOT NULL`; `(DocumentType IS NULL AND MergeFieldsJson IS NULL) OR (DocumentType IS NOT NULL AND MergeFieldsJson IS NOT NULL)`; `DocumentType IS NULL OR DocumentType <> 'SALE_CONTRACT' OR ContractKind IN ('SALE_APARTMENT','SALE_HOUSE','LAND_USE_TRANSFER')`

### `ctr.GeneratedDocument` <sub>biz</sub>
Một lần tạo tài liệu từ mẫu trộn trường (ADR-085): hồ sơ nguồn, phiên bản mẫu, tệp .docx lưu ở doc (tạo lại = phiên bản tài liệu mới), SHA-256 của dữ liệu đã trộn và của tệp. Chỉ ghi thêm; không đổi trạng thái nghiệp vụ nào. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| DocumentType | nvarchar(30) |  |  | SALE_CONTRACT · DEPOSIT_AGREEMENT · PAYMENT_NOTICE · HANDOVER_NOTICE · HANDOVER_MINUTES · LATE_PENALTY_NOTICE · PAYMENT_METHOD_AMENDMENT |
| SourceEntity | nvarchar(100) |  |  |  |
| SourceId | bigint |  |  |  |
| SourceReference | nvarchar(100) |  |  |  |
| ProjectId | bigint |  |  | → `prj.Project` |
| TemplateId | bigint |  |  | → `ctr.ContractTemplate` |
| TemplateCode | nvarchar(50) |  |  |  |
| TemplateVersionNo | int |  |  |  |
| DocumentId | bigint |  |  | → `doc.Document` |
| DocumentVersionNo | int |  |  |  |
| FileName | nvarchar(255) |  |  |  |
| DataSha256 | varbinary(32) |  |  |  |
| FileSha256 | varbinary(32) |  |  |  |
| ContainsPii | bit |  | 0 |  |
| FileKind | nvarchar(30) |  | 'GENERATED' | GENERATED · DRAFT_GENERATED |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (DocumentId, DocumentVersionNo)

**Check:** `TemplateVersionNo >= 1`; `DocumentVersionNo >= 1`; `DATALENGTH(DataSha256) = 32`; `DATALENGTH(FileSha256) = 32`; `DocumentType <> 'SALE_CONTRACT' OR FileKind = 'DRAFT_GENERATED'`

### `ctr.Contract` <sub>biz</sub>
Hợp đồng bán (SALE) của một giao dịch: giá trị chép từ báo giá đã chấp nhận (bất biến), phiên bản nội dung có SHA-256; người lập ≠ người rà soát pháp lý ≠ người duyệt; người ghi nhận ký ≠ người xác nhận. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| ContractNo | nvarchar(50) |  |  |  |
| Direction | nvarchar(30) |  | 'SALE' | SALE · PURCHASE |
| ContractKind | nvarchar(30) |  |  | SALE_APARTMENT · SALE_HOUSE · LAND_USE_TRANSFER · DEPOSIT_AGREEMENT · APPENDIX · LIQUIDATION |
| TransactionId | bigint |  |  | → `sal.Transaction` |
| ProjectId | bigint |  |  | → `prj.Project` |
| SubdivisionId | bigint |  |  | → `prj.Subdivision` |
| PropertyId | bigint |  |  | → `prop.Property` |
| SalesUserId | bigint |  |  | → `core.AppUser` |
| TemplateId | bigint |  |  | → `ctr.ContractTemplate` |
| QuotationId | bigint |  |  | → `sal.Quotation` |
| PaymentPlanTemplateId | bigint |  |  | → `prop.PaymentPlanTemplate` |
| ContractValueExVat | decimal(19,4) |  |  |  |
| LandValueDeductible | decimal(19,4) |  | 0 |  |
| VatAmount | decimal(19,4) |  |  |  |
| MaintenanceFee | decimal(19,4) |  | 0 |  |
| ContractValueIncVat | decimal(19,4) |  |  |  |
| ExpectedSignDate | date |  |  |  |
| SignerUserId | bigint |  |  | → `core.AppUser` |
| CurrentVersionNo | int |  | 1 |  |
| ApprovedVersionNo | int | ✓ |  |  |
| LastCheckRunNo | int |  | 0 |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · CHECKING · LEGAL_REVIEW · PENDING_APPROVAL · APPROVED · SENT_FOR_SIGNING · SIGNED · LIQUIDATED · TERMINATED · CANCELLED |
| LegalReviewedBy | bigint | ✓ |  | → `core.AppUser` |
| LegalReviewedAt | datetime2(3) | ✓ |  |  |
| LegalReviewNote | nvarchar(2000) | ✓ |  |  |
| SubmittedBy | bigint | ✓ |  |  |
| SubmittedAt | datetime2(3) | ✓ |  |  |
| ApprovedBy | bigint | ✓ |  | → `core.AppUser` |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| SignatureMethod | nvarchar(30) | ✓ |  | WET · DIGITAL |
| SignedDate | date | ✓ |  |  |
| EffectiveDate | date | ✓ |  |  |
| SignedDocumentId | bigint | ✓ |  | → `doc.Document` |
| SignedRecordedBy | bigint | ✓ |  | → `core.AppUser` |
| SignedRecordedAt | datetime2(3) | ✓ |  |  |
| SignedVerifiedBy | bigint | ✓ |  | → `core.AppUser` |
| SignedVerifiedAt | datetime2(3) | ✓ |  |  |
| CancelReason | nvarchar(1000) | ✓ |  |  |
| CancelledAt | datetime2(3) | ✓ |  |  |
| SelfApproved | bit |  | 0 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, ContractNo); (TransactionId) WHERE Status <> 'CANCELLED' AND IsDeleted = 0

**Check:** `ContractValueExVat > 0`; `VatAmount >= 0`; `MaintenanceFee >= 0`; `LandValueDeductible >= 0`; `ContractValueIncVat = ContractValueExVat + VatAmount`; `CurrentVersionNo >= 1`; `LegalReviewedBy IS NULL OR LegalReviewedBy <> CreatedBy`; `ApprovedBy IS NULL OR ApprovedBy <> CreatedBy OR SelfApproved = 1`; `ApprovedBy IS NULL OR LegalReviewedBy IS NULL OR ApprovedBy <> LegalReviewedBy OR SelfApproved = 1`; `SignedVerifiedBy IS NULL OR SignedVerifiedBy <> SignedRecordedBy`; `Status NOT IN ('APPROVED','SIGNED') OR (ApprovedBy IS NOT NULL AND ApprovedVersionNo IS NOT NULL)`; `Status <> 'SIGNED' OR (SignedDate IS NOT NULL AND SignedDocumentId IS NOT NULL AND SignedVerifiedBy IS NOT NULL AND SignatureMethod IS NOT NULL)`; `Status <> 'CANCELLED' OR CancelReason IS NOT NULL`

### `ctr.ContractVersion` <sub>biz</sub>
Phiên bản nội dung HĐ (tệp ở doc + ảnh chụp dữ liệu), SHA-256 trên cả hai; bất biến – sửa = phiên bản mới. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| ContractId | bigint |  |  | → `ctr.Contract` |
| VersionNo | int |  |  |  |
| DocumentId | bigint |  |  | → `doc.Document` |
| DocumentVersionNo | int |  |  |  |
| SnapshotJson | nvarchar(max) |  |  | JSON |
| ContentSha256 | varbinary(32) |  |  |  |
| ChangeNote | nvarchar(1000) | ✓ |  |  |
| VersionKind | nvarchar(30) |  | 'CONTENT' | CONTENT · PAYMENT_METHOD_AMENDMENT |
| PaymentMethodChangeId | bigint | ✓ |  | → `ctr.PaymentMethodChange` |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (ContractId, VersionNo)

**Check:** `VersionNo >= 1`; `DocumentVersionNo >= 1`; `DATALENGTH(ContentSha256) = 32`; `(VersionKind = 'CONTENT' AND PaymentMethodChangeId IS NULL) OR (VersionKind = 'PAYMENT_METHOD_AMENDMENT' AND PaymentMethodChangeId IS NOT NULL)`

### `ctr.ContractCheck` <sub>biz</sub>
Kết quả 10 kiểm tra của một lần chạy trên một phiên bản (chỉ ghi thêm). FAIL chặn rà soát/duyệt/ký. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| ContractId | bigint |  |  | → `ctr.Contract` |
| VersionNo | int |  |  |  |
| RunNo | int |  |  |  |
| CheckCode | nvarchar(50) |  |  |  |
| Result | nvarchar(30) |  |  | PASS · WARN · FAIL |
| Message | nvarchar(1000) |  |  |  |
| DetailJson | nvarchar(max) | ✓ |  | JSON |
| CheckedByType | nvarchar(30) |  | 'SYSTEM' | SYSTEM · USER · AI_AGENT |
| CheckedById | bigint | ✓ |  |  |
| AsOfDate | date |  |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (ContractId, RunNo, CheckCode)

### `ctr.PaymentMethodChange` <sub>biz</sub>
Yêu cầu đổi phương thức thanh toán của giao dịch sau khi chấp nhận báo giá (ADR-090): tính lại lịch bằng máy tính báo giá / lịch HĐ, so sánh trước–sau, duyệt qua workflow PAYMENT_METHOD_CHANGE (người lập ≠ người duyệt). Trước ký: thay báo giá chấp nhận + phiên bản mới của HĐ nháp. Sau ký: phụ lục – chỉ phần chưa thu được xếp lại, tiền đã thu giữ nguyên; duyệt xong chờ ký, có hiệu lực từ ngày ký phụ lục (ADR-092). RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| ChangeNo | nvarchar(50) |  |  |  |
| TransactionId | bigint |  |  | → `sal.Transaction` |
| ProjectId | bigint |  |  | → `prj.Project` |
| ContractId | bigint | ✓ |  | → `ctr.Contract` |
| Phase | nvarchar(30) |  |  | BEFORE_SIGNING · AFTER_SIGNING |
| FromQuotationId | bigint |  |  | → `sal.Quotation` |
| FromPlanId | bigint |  |  | → `prop.PaymentPlanTemplate` |
| ToPlanId | bigint |  |  | → `prop.PaymentPlanTemplate` |
| FromTotalPrice | decimal(19,4) |  |  |  |
| ToTotalPrice | decimal(19,4) |  |  |  |
| PaidAmount | decimal(19,4) |  | 0 |  |
| Reason | nvarchar(2000) |  |  |  |
| PreviewJson | nvarchar(max) |  |  | JSON |
| Fingerprint | nvarchar(100) |  |  |  |
| ApprovalVariant | nvarchar(50) |  |  |  |
| ConsentChannel | nvarchar(30) |  |  | IN_PERSON · PORTAL · EMAIL · ZALO |
| EvidenceDocumentId | bigint | ✓ |  | → `doc.Document` |
| RepricerCode | nvarchar(50) |  | 'SALES_QUOTATION_DEFAULT' |  |
| FormulaCode | nvarchar(50) | ✓ |  |  |
| FormulaVersionNo | int | ✓ |  |  |
| RepriceJson | nvarchar(max) |  |  | JSON |
| FormulaSnapshotId | bigint | ✓ |  |  |
| Status | nvarchar(30) |  | 'PENDING_APPROVAL' | PENDING_APPROVAL · APPROVED · SIGNED · REJECTED · WITHDRAWN |
| SubmittedBy | bigint |  |  | → `core.AppUser` |
| SubmittedAt | datetime2(3) |  |  |  |
| ApprovedBy | bigint | ✓ |  | → `core.AppUser` |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| EffectiveDate | date | ✓ |  |  |
| NewQuotationId | bigint | ✓ |  | → `sal.Quotation` |
| NewScheduleId | bigint | ✓ |  |  |
| ContractVersionNo | int | ✓ |  |  |
| DocumentId | bigint | ✓ |  | → `doc.Document` |
| CloseReason | nvarchar(1000) | ✓ |  |  |
| SignedDate | date | ✓ |  |  |
| SignedBy | bigint | ✓ |  | → `core.AppUser` |
| SignedAt | datetime2(3) | ✓ |  |  |
| SignedPreviewJson | nvarchar(max) | ✓ |  | JSON |
| SelfApproved | bit |  | 0 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, ChangeNo); (TransactionId) WHERE Status = 'PENDING_APPROVAL' AND IsDeleted = 0

**Check:** `FromPlanId <> ToPlanId`; `FromTotalPrice > 0`; `ToTotalPrice > 0`; `PaidAmount >= 0`; `ApprovedBy IS NULL OR ApprovedBy <> CreatedBy OR SelfApproved = 1`; `ApprovedBy IS NULL OR ApprovedBy <> SubmittedBy OR SelfApproved = 1`; `Phase <> 'AFTER_SIGNING' OR ContractId IS NOT NULL`; `Status NOT IN ('APPROVED','SIGNED') OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL)`; `Status <> 'APPROVED' OR Phase = 'AFTER_SIGNING' OR EffectiveDate IS NOT NULL`; `Status <> 'SIGNED' OR (Phase = 'AFTER_SIGNING' AND SignedDate IS NOT NULL AND SignedBy IS NOT NULL AND SignedAt IS NOT NULL AND EffectiveDate = SignedDate)`; `SignedDate IS NULL OR Status = 'SIGNED'`; `Status NOT IN ('REJECTED','WITHDRAWN') OR CloseReason IS NOT NULL`; `FormulaVersionNo IS NULL OR FormulaCode IS NOT NULL`

## `agy` – Đại lý phân phối (lát cắt 1): đối tác đại lý kích hoạt 4 mắt, hợp đồng phân phối theo dự án có duyệt (điều khoản hoa hồng ghi theo HĐ đã ký, chưa tính), phân giỏ hàng cho đại lý (ADR-024); hoa hồng cấu hình được: chính sách có duyệt, dòng hoa hồng, bảng kê (ADR-076) (đợt E4)

### `agy.AgencyPartner` <sub>ten</sub>
Đối tác đại lý (pháp nhân bên ngoài). Chỉ đối tác ACTIVE (kích hoạt bởi người khác người lập) mới bán được. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| PartnerCode | nvarchar(50) |  |  |  |
| PartnerName | nvarchar(255) |  |  |  |
| TaxCode | nvarchar(20) |  |  |  |
| Address | nvarchar(500) | ✓ |  |  |
| Representative | nvarchar(255) | ✓ |  |  |
| ContactPhone | nvarchar(30) | ✓ |  |  |
| ContactEmail | nvarchar(255) | ✓ |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · ACTIVE · SUSPENDED · TERMINATED |
| ActivatedBy | bigint | ✓ |  | → `core.AppUser` |
| ActivatedAt | datetime2(3) | ✓ |  |  |
| StatusReason | nvarchar(1000) | ✓ |  |  |
| PayeeType | nvarchar(30) | ✓ |  | DOANH_NGHIEP · CA_NHAN · NHAN_VIEN |
| EmployeeCode | nvarchar(50) | ✓ |  |  |
| IdentityDocumentId | bigint | ✓ |  | → `doc.Document` |
| PitCommitmentDocumentId | bigint | ✓ |  | → `doc.Document` |
| PitCommitmentYear | smallint | ✓ |  |  |
| TaxProfileUpdatedBy | bigint | ✓ |  |  |
| TaxProfileUpdatedAt | datetime2(3) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, PartnerCode); (TenantId, TaxCode) WHERE IsDeleted = 0

**Check:** `ActivatedBy IS NULL OR ActivatedBy <> CreatedBy`; `Status = 'DRAFT' OR ActivatedBy IS NOT NULL`; `Status NOT IN ('SUSPENDED','TERMINATED') OR StatusReason IS NOT NULL`; `PayeeType IS NULL OR PayeeType <> 'CA_NHAN' OR IdentityDocumentId IS NOT NULL`; `PayeeType IS NULL OR PayeeType <> 'NHAN_VIEN' OR EmployeeCode IS NOT NULL`; `(PitCommitmentDocumentId IS NULL AND PitCommitmentYear IS NULL) OR (PitCommitmentDocumentId IS NOT NULL AND PitCommitmentYear BETWEEN 2000 AND 2100)`

### `agy.AgencyContract` <sub>biz</sub>
Hợp đồng phân phối một dự án với một đại lý; duyệt bởi người khác người lập (step-up). Điều khoản hoa hồng chép từ HĐ đã ký, hệ thống chưa tính hoa hồng (BQ-33). RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| ContractNo | nvarchar(50) |  |  |  |
| PartnerId | bigint |  |  | → `agy.AgencyPartner` |
| ProjectId | bigint |  |  | → `prj.Project` |
| ValidFrom | date |  |  |  |
| ValidTo | date |  |  |  |
| SignedDocumentId | bigint | ✓ |  | → `doc.Document` |
| CommissionTermsJson | nvarchar(max) |  |  | JSON |
| MaxActiveHolds | smallint | ✓ |  |  |
| Note | nvarchar(2000) | ✓ |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · PENDING_APPROVAL · ACTIVE · SUSPENDED · EXPIRED · TERMINATED · CANCELLED |
| SubmittedBy | bigint | ✓ |  |  |
| SubmittedAt | datetime2(3) | ✓ |  |  |
| ApprovedBy | bigint | ✓ |  | → `core.AppUser` |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| StatusReason | nvarchar(1000) | ✓ |  |  |
| SelfApproved | bit |  | 0 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, ContractNo); (PartnerId, ProjectId) WHERE Status IN ('DRAFT','PENDING_APPROVAL','ACTIVE','SUSPENDED') AND IsDeleted = 0

**Check:** `ValidTo >= ValidFrom`; `MaxActiveHolds IS NULL OR MaxActiveHolds >= 1`; `ApprovedBy IS NULL OR ApprovedBy <> CreatedBy OR SelfApproved = 1`; `Status NOT IN ('ACTIVE','SUSPENDED','EXPIRED','TERMINATED') OR (ApprovedBy IS NOT NULL AND SignedDocumentId IS NOT NULL)`; `Status NOT IN ('SUSPENDED','TERMINATED','CANCELLED') OR StatusReason IS NOT NULL`

### `agy.DistributionAllocation` <sub>line</sub>
Phân giỏ: căn hoặc phân khu giao cho HĐ phân phối; độc quyền thì không đại lý khác bán được căn đó. Thu hồi thay vì xóa. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ContractId | bigint |  |  | → `agy.AgencyContract` |
| ProjectId | bigint |  |  | → `prj.Project` |
| SubdivisionId | bigint | ✓ |  | → `prj.Subdivision` |
| PropertyId | bigint | ✓ |  | → `prop.Property` |
| IsExclusive | bit |  | 0 |  |
| ValidFrom | date |  |  |  |
| ValidTo | date | ✓ |  |  |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · REVOKED |
| RevokedBy | bigint | ✓ |  | → `core.AppUser` |
| RevokedAt | datetime2(3) | ✓ |  |  |
| RevokeReason | nvarchar(1000) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Check:** `(SubdivisionId IS NULL AND PropertyId IS NOT NULL) OR (SubdivisionId IS NOT NULL AND PropertyId IS NULL)`; `ValidTo IS NULL OR ValidTo >= ValidFrom`; `Status <> 'REVOKED' OR (RevokedBy IS NOT NULL AND RevokedAt IS NOT NULL AND RevokeReason IS NOT NULL)`

### `agy.CommissionPolicy` <sub>biz</sub>
Chính sách hoa hồng đại lý theo phiên bản (ADR-076): phạm vi, các hình thức tính (JSON có kiểm tra, không công thức tự do), giai đoạn ghi nhận, thu hồi; duyệt qua workflow AGENCY_COMMISSION_POLICY (người duyệt ≠ người lập), ACTIVE thì bất biến – sửa = phiên bản mới. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| PolicyCode | nvarchar(50) |  |  |  |
| PolicyName | nvarchar(255) |  |  |  |
| VersionNo | int |  |  |  |
| EffectiveFrom | date |  |  |  |
| EffectiveTo | date | ✓ |  |  |
| Priority | int |  |  |  |
| ScopeJson | nvarchar(max) |  |  | JSON |
| RulesJson | nvarchar(max) |  |  | JSON |
| StagesJson | nvarchar(max) |  |  | JSON |
| ClawbackMode | nvarchar(30) |  |  | NONE · REVERSE_UNEARNED · REVERSE_ALL |
| Description | nvarchar(2000) | ✓ |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · PENDING_APPROVAL · ACTIVE · RETIRED |
| SubmittedBy | bigint | ✓ |  |  |
| SubmittedAt | datetime2(3) | ✓ |  |  |
| ApprovedBy | bigint | ✓ |  | → `core.AppUser` |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| RetiredBy | bigint | ✓ |  |  |
| RetiredAt | datetime2(3) | ✓ |  |  |
| RetireReason | nvarchar(1000) | ✓ |  |  |
| SelfApproved | bit |  | 0 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, PolicyCode, VersionNo)

**Check:** `VersionNo >= 1`; `EffectiveTo IS NULL OR EffectiveTo >= EffectiveFrom`; `Priority >= 0 AND Priority <= 1000`; `ApprovedBy IS NULL OR ApprovedBy <> CreatedBy OR SelfApproved = 1`; `Status NOT IN ('ACTIVE','RETIRED') OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL)`; `Status <> 'RETIRED' OR RetireReason IS NOT NULL`

### `agy.CommissionStatement` <sub>biz</sub>
Bảng kê hoa hồng của một đại lý cho một kỳ (theo pháp nhân): nháp từ dòng đã ghi nhận + điều chỉnh, trình duyệt workflow AGENCY_COMMISSION_STATEMENT (4 mắt), người dùng ghi đã chi (số chứng từ, ngày) – hệ thống không chuyển tiền, không ghi sổ. Số tiền chưa gồm VAT. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| StatementNo | nvarchar(50) |  |  |  |
| PartnerId | bigint |  |  | → `agy.AgencyPartner` |
| PeriodFrom | date |  |  |  |
| PeriodTo | date |  |  |  |
| TotalAmount | decimal(19,4) |  | 0 |  |
| LineCount | int |  | 0 |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · SUBMITTED · APPROVED · PAID · CANCELLED |
| SubmittedBy | bigint | ✓ |  |  |
| SubmittedAt | datetime2(3) | ✓ |  |  |
| ApprovedBy | bigint | ✓ |  | → `core.AppUser` |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| PaymentReference | nvarchar(100) | ✓ |  |  |
| PaidDate | date | ✓ |  |  |
| PaidRecordedBy | bigint | ✓ |  |  |
| PaidRecordedAt | datetime2(3) | ✓ |  |  |
| AgencyResponse | nvarchar(30) | ✓ |  | CONFIRMED · DISPUTED |
| AgencyResponseNote | nvarchar(1000) | ✓ |  |  |
| AgencyRespondedBy | bigint | ✓ |  |  |
| AgencyRespondedAt | datetime2(3) | ✓ |  |  |
| CancelReason | nvarchar(1000) | ✓ |  |  |
| PayeeType | nvarchar(30) | ✓ |  | DOANH_NGHIEP · CA_NHAN · NHAN_VIEN |
| InvoiceNo | nvarchar(20) | ✓ |  |  |
| InvoiceSeries | nvarchar(20) | ✓ |  |  |
| InvoiceDate | date | ✓ |  |  |
| InvoiceLookupCode | nvarchar(100) | ✓ |  |  |
| InvoiceAmountExVat | decimal(19,4) | ✓ |  |  |
| InvoiceVatAmount | decimal(19,4) | ✓ |  |  |
| ExpectedVatAmount | decimal(19,4) | ✓ |  |  |
| InvoiceWarningsJson | nvarchar(max) | ✓ |  | JSON |
| InvoiceRecordedBy | bigint | ✓ |  |  |
| InvoiceRecordedAt | datetime2(3) | ✓ |  |  |
| PitBase | decimal(19,4) | ✓ |  |  |
| PitRatePct | decimal(9,4) | ✓ |  |  |
| PitThreshold | decimal(19,4) | ✓ |  |  |
| PitWithheld | decimal(19,4) | ✓ |  |  |
| PitExemptReason | nvarchar(30) | ✓ |  | COMMITMENT · BELOW_THRESHOLD |
| TaxEvidenceJson | nvarchar(max) | ✓ |  | JSON |
| PaymentMethod | nvarchar(30) | ✓ |  | BANK_TRANSFER · CASH |
| NetPaid | decimal(19,4) | ✓ |  |  |
| CashOverThreshold | bit |  | 0 |  |
| ExportedAt | datetime2(3) | ✓ |  |  |
| ExportedBy | bigint | ✓ |  |  |
| PitEstimated | decimal(19,4) | ✓ |  |  |
| PitSplitWarning | bit |  | 0 |  |
| SelfApproved | bit |  | 0 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, StatementNo); (LegalEntityId, PartnerId, PeriodFrom, PeriodTo) WHERE Status <> 'CANCELLED' AND IsDeleted = 0

**Check:** `PeriodTo >= PeriodFrom`; `LineCount >= 0`; `ApprovedBy IS NULL OR ApprovedBy <> CreatedBy OR SelfApproved = 1`; `ApprovedBy IS NULL OR SubmittedBy IS NULL OR ApprovedBy <> SubmittedBy OR SelfApproved = 1`; `Status NOT IN ('APPROVED','PAID') OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL)`; `Status <> 'PAID' OR (PaymentReference IS NOT NULL AND PaidDate IS NOT NULL AND PaidRecordedBy IS NOT NULL)`; `PaidRecordedBy IS NULL OR ((CreatedBy IS NULL OR PaidRecordedBy <> CreatedBy) AND (SubmittedBy IS NULL OR PaidRecordedBy <> SubmittedBy) AND (ApprovedBy IS NULL OR PaidRecordedBy <> ApprovedBy))`; `Status <> 'CANCELLED' OR CancelReason IS NOT NULL`; `AgencyResponse IS NULL OR AgencyRespondedAt IS NOT NULL`; `Status <> 'PAID' OR (PayeeType IS NOT NULL AND PayeeType <> 'NHAN_VIEN' AND PaymentMethod IS NOT NULL)`; `Status <> 'PAID' OR PayeeType <> 'DOANH_NGHIEP' OR (InvoiceNo IS NOT NULL AND InvoiceDate IS NOT NULL AND InvoiceVatAmount IS NOT NULL)`; `Status NOT IN ('APPROVED','PAID') OR PayeeType <> 'CA_NHAN' OR PitWithheld IS NOT NULL`

### `agy.CommissionLine` <sub>biz</sub>
Dòng hoa hồng (chưa gồm VAT): theo giao dịch × giai đoạn (PENDING → EARNED → IN_STATEMENT → PAID, hoặc REVERSED), điều chỉnh khi tính lại, thưởng theo kỳ, thu hồi (âm), điều chỉnh tay có lý do. Bằng chứng tính (phiên bản chính sách, cơ sở, tỷ lệ/bậc, dữ liệu đầu vào) trong EvidenceJson. Khóa LineKey làm tính lại lũy đẳng. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| PartnerId | bigint |  |  | → `agy.AgencyPartner` |
| PolicyId | bigint | ✓ |  | → `agy.CommissionPolicy` |
| TransactionId | bigint | ✓ |  |  |
| TransactionNo | nvarchar(50) | ✓ |  |  |
| ProjectId | bigint | ✓ |  |  |
| PropertyId | bigint | ✓ |  |  |
| LineType | nvarchar(30) |  |  | STAGE · ADJUSTMENT · BONUS · CLAWBACK · MANUAL |
| StageKey | nvarchar(50) | ✓ |  |  |
| PeriodKey | nvarchar(40) | ✓ |  |  |
| LineKey | nvarchar(200) |  |  |  |
| Amount | decimal(19,4) |  |  |  |
| BaseAmount | decimal(19,4) | ✓ |  |  |
| Status | nvarchar(30) |  | 'PENDING' | PENDING · EARNED · IN_STATEMENT · PAID · REVERSED |
| EarnedOn | date | ✓ |  |  |
| StatementId | bigint | ✓ |  | → `agy.CommissionStatement` |
| ClawbackOfId | bigint | ✓ |  | → `agy.CommissionLine` |
| EvidenceJson | nvarchar(max) |  |  | JSON |
| Reason | nvarchar(1000) | ✓ |  |  |
| ReversedAt | datetime2(3) | ✓ |  |  |
| ReverseReason | nvarchar(1000) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, LineKey)

**Check:** `Status NOT IN ('EARNED','IN_STATEMENT','PAID') OR EarnedOn IS NOT NULL`; `Status NOT IN ('IN_STATEMENT','PAID') OR StatementId IS NOT NULL`; `Status <> 'REVERSED' OR (ReversedAt IS NOT NULL AND ReverseReason IS NOT NULL)`; `LineType <> 'MANUAL' OR (Reason IS NOT NULL AND StatementId IS NOT NULL)`; `LineType <> 'CLAWBACK' OR Amount < 0`; `LineType <> 'STAGE' OR (TransactionId IS NOT NULL AND StageKey IS NOT NULL)`

### `agy.CommissionAccountingEvent` <sub>biz</sub>
Sự kiện hạch toán hoa hồng (ADR-080) = nguồn bút toán nháp của hạch toán tự động (ADR-041): bảng kê đã duyệt (theo căn / VAT / TNCN), đã chi, phân bổ khi bàn giao hoặc hủy, thu hồi. Tài khoản do kế toán khai báo ở gl.PostingRule; bảng không sửa, không xóa. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| EventKey | nvarchar(200) |  |  |  |
| SourceType | nvarchar(30) |  |  | COMMISSION_STATEMENT · COMMISSION_PAYMENT · COMMISSION_RECOGNITION · COMMISSION_REVERSAL |
| Variant | nvarchar(50) |  |  |  |
| StatementId | bigint | ✓ |  | → `agy.CommissionStatement` |
| PartnerId | bigint |  |  | → `agy.AgencyPartner` |
| TransactionId | bigint | ✓ |  |  |
| TransactionNo | nvarchar(50) | ✓ |  |  |
| ProjectId | bigint | ✓ |  |  |
| PropertyId | bigint | ✓ |  |  |
| EventDate | date |  |  |  |
| Amount | decimal(19,4) |  |  |  |
| CostMethod | nvarchar(30) |  |  | DEFER_TO_REVENUE · EXPENSE_IMMEDIATELY |
| SourceNo | nvarchar(50) |  |  |  |
| Description | nvarchar(500) |  |  |  |
| EvidenceJson | nvarchar(max) |  |  | JSON |
| CounterTransactionId | bigint | ✓ |  |  |
| CounterTransactionNo | nvarchar(50) | ✓ |  |  |
| CounterPropertyId | bigint | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, EventKey)

**Check:** `Amount > 0`; `Variant <> 'SWAP_TRANSFER' OR CounterTransactionId IS NOT NULL`

## `mkt` – Marketing (lát cắt 1): chiến dịch theo pháp nhân / dự án, chi phí ghi nhận (số quản trị, không phải bút toán), lead gắn chiến dịch, chỉ số lead / chi phí trên lead (ADR-026) (đợt E4)

### `mkt.Campaign` <sub>biz</sub>
Chiến dịch marketing; ngân sách kế hoạch chỉ để theo dõi. Lead chỉ gắn được vào chiến dịch đã chạy (ACTIVE/PAUSED/ENDED). RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| CampaignCode | nvarchar(50) |  |  |  |
| CampaignName | nvarchar(255) |  |  |  |
| ProjectId | bigint | ✓ |  | → `prj.Project` |
| Channel | nvarchar(50) |  |  |  |
| UtmCampaign | nvarchar(50) | ✓ |  |  |
| StartDate | date |  |  |  |
| EndDate | date | ✓ |  |  |
| PlannedBudget | decimal(19,4) | ✓ |  |  |
| OwnerUserId | bigint |  |  | → `core.AppUser` |
| Note | nvarchar(2000) | ✓ |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · ACTIVE · PAUSED · ENDED · CANCELLED |
| StatusReason | nvarchar(1000) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, CampaignCode); (TenantId, UtmCampaign) WHERE UtmCampaign IS NOT NULL AND IsDeleted = 0

**Check:** `EndDate IS NULL OR EndDate >= StartDate`; `PlannedBudget IS NULL OR PlannedBudget >= 0`; `Status <> 'CANCELLED' OR StatusReason IS NOT NULL`

### `mkt.CampaignCost` <sub>line</sub>
Chi phí chiến dịch đã phát sinh (theo hóa đơn / xác nhận NCC); ghi nhận để quản trị, hủy thay vì sửa/xóa. Không tạo bút toán (BQ-130). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CampaignId | bigint |  |  | → `mkt.Campaign` |
| CostDate | date |  |  |  |
| Amount | decimal(19,4) |  |  |  |
| Description | nvarchar(500) |  |  |  |
| VendorName | nvarchar(255) | ✓ |  |  |
| DocumentId | bigint | ✓ |  | → `doc.Document` |
| Status | nvarchar(30) |  | 'RECORDED' | RECORDED · VOIDED |
| VoidedBy | bigint | ✓ |  | → `core.AppUser` |
| VoidedAt | datetime2(3) | ✓ |  |  |
| VoidReason | nvarchar(1000) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Check:** `Amount > 0`; `Status <> 'VOIDED' OR (VoidedBy IS NOT NULL AND VoidedAt IS NOT NULL AND VoidReason IS NOT NULL)`

## `cs` – Chăm sóc khách hàng (lát cắt 1): ticket yêu cầu / khiếu nại của khách, phân công, SLA phản hồi và xử lý theo quy tắc, khách xác nhận mới đóng (ADR-027) (đợt E7)

### `cs.Ticket` <sub>biz</sub>
Yêu cầu / khiếu nại của khách hàng. Chỉ đóng khi khách xác nhận (người ghi nhận ghi kênh xác nhận); không tự đóng. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| TicketNo | nvarchar(50) |  |  |  |
| CustomerId | bigint |  |  | → `crm.Customer` |
| ProjectId | bigint | ✓ |  | → `prj.Project` |
| PropertyId | bigint | ✓ |  | → `prop.Property` |
| Category | nvarchar(30) |  |  | INQUIRY · PAYMENT · CONTRACT · DOCUMENT · HANDOVER · WARRANTY · COMPLAINT · MAINTENANCE · OTHER |
| SubCategoryCode | nvarchar(50) | ✓ |  |  |
| Priority | nvarchar(30) |  | 'NORMAL' | LOW · NORMAL · HIGH · URGENT |
| Channel | nvarchar(30) |  |  | HOTLINE · EMAIL · ZALO · WALK_IN · PORTAL · STAFF · OTHER |
| Subject | nvarchar(255) |  |  |  |
| Description | nvarchar(4000) |  |  |  |
| AssignedUserId | bigint | ✓ |  | → `core.AppUser` |
| AssignedAt | datetime2(3) | ✓ |  |  |
| FirstResponseDueAt | datetime2(3) | ✓ |  |  |
| FirstRespondedAt | datetime2(3) | ✓ |  |  |
| ResolutionDueAt | datetime2(3) | ✓ |  |  |
| ResolvedAt | datetime2(3) | ✓ |  |  |
| ResolvedBy | bigint | ✓ |  | → `core.AppUser` |
| Resolution | nvarchar(2000) | ✓ |  |  |
| ConfirmationChannel | nvarchar(30) | ✓ |  | HOTLINE · EMAIL · ZALO · WALK_IN · PORTAL · STAFF · OTHER |
| ClosedAt | datetime2(3) | ✓ |  |  |
| ClosedBy | bigint | ✓ |  | → `core.AppUser` |
| CustomerRating | smallint | ✓ |  |  |
| CustomerFeedback | nvarchar(2000) | ✓ |  |  |
| ReopenCount | smallint |  | 0 |  |
| Status | nvarchar(30) |  | 'NEW' | NEW · ASSIGNED · IN_PROGRESS · WAITING_CUSTOMER · RESOLVED · CLOSED · CANCELLED |
| StatusReason | nvarchar(1000) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, TicketNo)

**Check:** `CustomerRating IS NULL OR CustomerRating BETWEEN 1 AND 5`; `ReopenCount >= 0`; `Status NOT IN ('ASSIGNED','IN_PROGRESS','WAITING_CUSTOMER') OR AssignedUserId IS NOT NULL`; `Status NOT IN ('RESOLVED','CLOSED') OR (ResolvedAt IS NOT NULL AND Resolution IS NOT NULL)`; `Status <> 'CLOSED' OR (ClosedAt IS NOT NULL AND ConfirmationChannel IS NOT NULL)`; `Status <> 'CANCELLED' OR StatusReason IS NOT NULL`; `PropertyId IS NULL OR ProjectId IS NOT NULL`

### `cs.TicketActivity` <sub>line</sub>
Nhật ký xử lý ticket: trao đổi (nội bộ / gửi khách) và mỗi lần chuyển trạng thái. Chỉ thêm, không sửa. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| TicketId | bigint |  |  | → `cs.Ticket` |
| ActionType | nvarchar(30) |  |  | CREATE · COMMENT · ASSIGN · START · WAIT_CUSTOMER · RESOLVE · REOPEN · CLOSE · CANCEL |
| FromStatus | nvarchar(50) | ✓ |  |  |
| ToStatus | nvarchar(50) | ✓ |  |  |
| IsInternal | bit |  | 1 |  |
| Content | nvarchar(4000) | ✓ |  |  |
| AssignedUserId | bigint | ✓ |  | → `core.AppUser` |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

## `gl` – Sổ cái (lát cắt 1): hệ thống tài khoản do doanh nghiệp khai báo, kỳ kế toán, bút toán thủ công lập – ghi sổ hai người, bút toán đảo, cân đối thử (ADR-030) (đợt E5)

### `gl.Account` <sub>biz</sub>
Tài khoản kế toán của pháp nhân – do kế toán khai báo / nhập (không có bộ tài khoản mặc định, BQ-135). Chỉ tài khoản chi tiết (IsPosting) nhận bút toán. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| AccountCode | nvarchar(50) |  |  |  |
| AccountName | nvarchar(255) |  |  |  |
| ParentAccountId | bigint | ✓ |  | → `gl.Account` |
| AccountType | nvarchar(30) |  |  | ASSET · LIABILITY · EQUITY · REVENUE · EXPENSE · OFF_BALANCE |
| NormalBalance | nvarchar(30) |  |  | DEBIT · CREDIT |
| IsPosting | bit |  | 1 |  |
| RequiresProject | bit |  | 0 |  |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · INACTIVE |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, LegalEntityId, AccountCode)

### `gl.FiscalPeriod` <sub>biz</sub>
Kỳ kế toán (tháng) của pháp nhân. Chỉ ghi sổ vào kỳ OPEN; khóa kỳ là thao tác của người, mở lại kỳ chưa hỗ trợ (BQ-137). RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| PeriodCode | nvarchar(50) |  |  |  |
| StartDate | date |  |  |  |
| EndDate | date |  |  |  |
| Status | nvarchar(30) |  | 'OPEN' | OPEN · LOCKED |
| LockedBy | bigint | ✓ |  | → `core.AppUser` |
| LockedAt | datetime2(3) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, LegalEntityId, PeriodCode)

**Check:** `EndDate >= StartDate`; `Status <> 'LOCKED' OR (LockedBy IS NOT NULL AND LockedAt IS NOT NULL)`

### `gl.JournalEntry` <sub>biz</sub>
Bút toán: người lập soạn và trình, người thứ hai (có quyền ghi sổ) ghi sổ. Bút toán đã ghi sổ không sửa / xóa – sai thì lập bút toán đảo. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| EntryNo | nvarchar(50) |  |  |  |
| EntryDate | date |  |  |  |
| PeriodId | bigint |  |  | → `gl.FiscalPeriod` |
| Description | nvarchar(1000) |  |  |  |
| SourceType | nvarchar(30) |  | 'MANUAL' | MANUAL · REVERSAL · RECEIPT · GOODS_RECEIPT · DEPRECIATION · COMMISSION_STATEMENT · COMMISSION_PAYMENT · COMMISSION_RECOGNITION · COMMISSION_REVERSAL · SUPPLIER_INVOICE · SUPPLIER_PAYMENT · CUSTOMER_REFUND |
| SourceId | bigint | ✓ |  |  |
| SourceNo | nvarchar(50) | ✓ |  |  |
| ReversalOfEntryId | bigint | ✓ |  | → `gl.JournalEntry` |
| TotalDebit | decimal(19,4) |  | 0 |  |
| TotalCredit | decimal(19,4) |  | 0 |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · SUBMITTED · POSTED · CANCELLED |
| SubmittedBy | bigint | ✓ |  | → `core.AppUser` |
| SubmittedAt | datetime2(3) | ✓ |  |  |
| PostedBy | bigint | ✓ |  | → `core.AppUser` |
| PostedAt | datetime2(3) | ✓ |  |  |
| StatusReason | nvarchar(1000) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, EntryNo); (ReversalOfEntryId) WHERE ReversalOfEntryId IS NOT NULL AND Status <> 'CANCELLED'; (TenantId, SourceType, SourceId) WHERE SourceId IS NOT NULL AND Status <> 'CANCELLED'

**Check:** `TotalDebit >= 0`; `TotalCredit >= 0`; `Status <> 'POSTED' OR (PostedBy IS NOT NULL AND PostedAt IS NOT NULL AND TotalDebit = TotalCredit AND TotalDebit > 0)`; `Status <> 'CANCELLED' OR StatusReason IS NOT NULL`; `SourceType <> 'REVERSAL' OR ReversalOfEntryId IS NOT NULL`; `SourceType IN ('MANUAL','REVERSAL') OR SourceId IS NOT NULL`

### `gl.PostingRule` <sub>biz</sub>
Quy tắc định khoản tự động do kế toán khai báo (ADR-041): loại chứng từ nguồn (+ biến thể, vd kênh thu) → TK Nợ / TK Có. Hệ thống chỉ lập bút toán NHÁP theo quy tắc; người sửa, trình, người thứ hai ghi sổ. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| SourceType | nvarchar(30) |  |  | RECEIPT · GOODS_RECEIPT · DEPRECIATION · COMMISSION_STATEMENT · COMMISSION_PAYMENT · COMMISSION_RECOGNITION · COMMISSION_REVERSAL · SUPPLIER_INVOICE · SUPPLIER_PAYMENT · CUSTOMER_REFUND |
| Variant | nvarchar(50) | ✓ |  |  |
| DebitAccountId | bigint |  |  | → `gl.Account` |
| CreditAccountId | bigint |  |  | → `gl.Account` |
| Description | nvarchar(255) | ✓ |  |  |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · INACTIVE |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, LegalEntityId, SourceType, Variant) WHERE Status = 'ACTIVE' AND IsDeleted = 0

**Check:** `DebitAccountId <> CreditAccountId`

### `gl.JournalLine` <sub>line</sub>
Dòng bút toán: một tài khoản chi tiết, Nợ hoặc Có (một bên > 0). Chỉ sửa khi bút toán còn nháp. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| EntryId | bigint |  |  | → `gl.JournalEntry` |
| LineNo | smallint |  |  |  |
| AccountId | bigint |  |  | → `gl.Account` |
| Debit | decimal(19,4) |  | 0 |  |
| Credit | decimal(19,4) |  | 0 |  |
| Description | nvarchar(500) | ✓ |  |  |
| ProjectId | bigint | ✓ |  | → `prj.Project` |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (EntryId, LineNo)

**Check:** `Debit >= 0`; `Credit >= 0`; `(Debit > 0 AND Credit = 0) OR (Credit > 0 AND Debit = 0)`

## `fin` – Tiền và công nợ phải trả (ADR-097): quỹ / tài khoản ngân hàng của pháp nhân, đề nghị thanh toán duyệt 4 mắt → phiếu chi / ủy nhiệm chi, phân bổ vào hóa đơn phải trả, hoàn tiền khách hàng, sao kê ngân hàng và đối chiếu (không kết nối API ngân hàng) (đợt E5)

### `fin.CashAccount` <sub>biz</sub>
Quỹ tiền mặt hoặc tài khoản ngân hàng của pháp nhân do kế toán khai báo; số dư đầu kỳ tại ngày bắt đầu theo dõi. Số dư chạy = đầu kỳ + phiếu thu vào tài khoản − phiếu chi từ tài khoản. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| AccountCode | nvarchar(50) |  |  |  |
| AccountName | nvarchar(255) |  |  |  |
| Kind | nvarchar(30) |  |  | CASH · BANK |
| BankName | nvarchar(200) | ✓ |  |  |
| BankAccountNo | nvarchar(50) | ✓ |  |  |
| CurrencyCode | nvarchar(3) |  | 'VND' |  |
| OpeningBalance | decimal(19,4) |  | 0 |  |
| OpeningDate | date |  |  |  |
| GlAccountId | bigint | ✓ |  | → `gl.Account` |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · INACTIVE |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, LegalEntityId, AccountCode); (TenantId, BankAccountNo) WHERE BankAccountNo IS NOT NULL AND IsDeleted = 0

**Check:** `Kind <> 'BANK' OR (BankName IS NOT NULL AND BankAccountNo IS NOT NULL)`; `Kind <> 'CASH' OR BankAccountNo IS NULL`; `CurrencyCode = 'VND'`

### `fin.Refund` <sub>biz</sub>
Đề nghị hoàn tiền cho khách hàng (hủy giao dịch, nộp thừa, đổi phương thức thanh toán…): số tiền do người lập nhập theo hồ sơ – hệ thống không tự tính; duyệt workflow CUSTOMER_REFUND (không phải người lập); chi qua đề nghị thanh toán. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| RefundNo | nvarchar(50) |  |  |  |
| CustomerId | bigint |  |  | → `crm.Customer` |
| TransactionId | bigint | ✓ |  | → `sal.Transaction` |
| ContractId | bigint | ✓ |  | → `ctr.Contract` |
| ProjectId | bigint | ✓ |  | → `prj.Project` |
| ReasonType | nvarchar(30) |  |  | CANCELLATION · OVERPAYMENT · PAYMENT_METHOD_CHANGE · OTHER |
| Reason | nvarchar(1000) |  |  |  |
| Amount | decimal(19,4) |  |  |  |
| Method | nvarchar(30) |  |  | BANK_TRANSFER · CASH |
| PayeeName | nvarchar(255) |  |  |  |
| BankName | nvarchar(200) | ✓ |  |  |
| BankAccountNo | nvarchar(50) | ✓ |  |  |
| BankAccountName | nvarchar(200) | ✓ |  |  |
| EvidenceDocumentId | bigint | ✓ |  | → `doc.Document` |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · PENDING_APPROVAL · APPROVED · PAID · CANCELLED |
| SubmittedBy | bigint | ✓ |  | → `core.AppUser` |
| SubmittedAt | datetime2(3) | ✓ |  |  |
| ApprovedBy | bigint | ✓ |  | → `core.AppUser` |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| StatusReason | nvarchar(1000) | ✓ |  |  |
| SelfApproved | bit |  | 0 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, RefundNo)

**Check:** `Amount > 0`; `Method <> 'BANK_TRANSFER' OR (BankName IS NOT NULL AND BankAccountNo IS NOT NULL AND BankAccountName IS NOT NULL)`; `Status NOT IN ('APPROVED','PAID') OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL AND (ApprovedBy <> CreatedBy OR SelfApproved = 1))`; `Status <> 'CANCELLED' OR StatusReason IS NOT NULL`

### `fin.PaymentRequest` <sub>biz</sub>
Đề nghị thanh toán cho nhà cung cấp / nhà thầu (phân bổ vào hóa đơn phải trả) hoặc hoàn tiền khách (theo đề nghị hoàn tiền đã duyệt). Duyệt workflow PAYMENT_REQUEST, người duyệt ≠ người lập. Chuyển khoản chỉ tới tài khoản đã duyệt của nhà cung cấp (ADR-096) / của đề nghị hoàn tiền đã duyệt. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| RequestNo | nvarchar(50) |  |  |  |
| PayeeType | nvarchar(30) |  |  | SUPPLIER · CUSTOMER |
| SupplierId | bigint | ✓ |  | → `pur.Supplier` |
| RefundId | bigint | ✓ |  | → `fin.Refund` |
| ProjectId | bigint | ✓ |  | → `prj.Project` |
| CostCode | nvarchar(50) | ✓ |  |  |
| Purpose | nvarchar(1000) |  |  |  |
| Amount | decimal(19,4) |  |  |  |
| Method | nvarchar(30) |  |  | BANK_TRANSFER · CASH |
| PayeeName | nvarchar(255) |  |  |  |
| PayeeBankName | nvarchar(200) | ✓ |  |  |
| PayeeBankAccountNo | nvarchar(50) | ✓ |  |  |
| PayeeBankAccountName | nvarchar(200) | ✓ |  |  |
| DueDate | date | ✓ |  |  |
| BudgetCheck | nvarchar(30) |  | 'NOT_APPLICABLE' | NOT_APPLICABLE · WITHIN · OVER · NO_BUDGET |
| BudgetNote | nvarchar(500) | ✓ |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · PENDING_APPROVAL · APPROVED · PAID · CANCELLED |
| SubmittedBy | bigint | ✓ |  | → `core.AppUser` |
| SubmittedAt | datetime2(3) | ✓ |  |  |
| ApprovedBy | bigint | ✓ |  | → `core.AppUser` |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| StatusReason | nvarchar(1000) | ✓ |  |  |
| SelfApproved | bit |  | 0 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, RequestNo)

**Check:** `Amount > 0`; `PayeeType <> 'SUPPLIER' OR (SupplierId IS NOT NULL AND RefundId IS NULL)`; `PayeeType <> 'CUSTOMER' OR (RefundId IS NOT NULL AND SupplierId IS NULL)`; `Method <> 'BANK_TRANSFER' OR (PayeeBankName IS NOT NULL AND PayeeBankAccountNo IS NOT NULL AND PayeeBankAccountName IS NOT NULL)`; `Status NOT IN ('APPROVED','PAID') OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL AND (ApprovedBy <> CreatedBy OR SelfApproved = 1))`; `Status <> 'CANCELLED' OR StatusReason IS NOT NULL`

### `fin.PaymentAllocation` <sub>line</sub>
Phần tiền của đề nghị thanh toán dành cho một hóa đơn phải trả (giữ chỗ khi đề nghị còn sống, tính là đã trả khi phiếu chi PAID). Chỉ đổi khi đề nghị còn nháp. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| RequestId | bigint |  |  | → `fin.PaymentRequest` |
| InvoiceId | bigint |  |  | → `pur.SupplierInvoice` |
| Amount | decimal(19,4) |  |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (RequestId, InvoiceId)

**Check:** `Amount > 0`

### `fin.Payment` <sub>biz</sub>
Phiếu chi (tiền mặt) / ủy nhiệm chi (chuyển khoản) lập từ đề nghị thanh toán đã duyệt, từ một quỹ / tài khoản của pháp nhân. Không sửa, không xóa; sai thì đảo (REVERSED, có lý do) – đề nghị trở lại đã duyệt. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| PaymentNo | nvarchar(50) |  |  |  |
| RequestId | bigint |  |  | → `fin.PaymentRequest` |
| CashAccountId | bigint |  |  | → `fin.CashAccount` |
| PayeeType | nvarchar(30) |  |  | SUPPLIER · CUSTOMER |
| PaymentDate | date |  |  |  |
| Amount | decimal(19,4) |  |  |  |
| Method | nvarchar(30) |  |  | BANK_TRANSFER · CASH |
| PayeeBankAccountNo | nvarchar(50) | ✓ |  |  |
| BankReference | nvarchar(100) | ✓ |  |  |
| Note | nvarchar(1000) | ✓ |  |  |
| ProjectId | bigint | ✓ |  | → `prj.Project` |
| CostCode | nvarchar(50) | ✓ |  |  |
| Status | nvarchar(30) |  | 'PAID' | PAID · REVERSED |
| ReversedBy | bigint | ✓ |  | → `core.AppUser` |
| ReversedAt | datetime2(3) | ✓ |  |  |
| ReverseReason | nvarchar(1000) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, PaymentNo); (RequestId) WHERE Status = 'PAID' AND IsDeleted = 0

**Check:** `Amount > 0`; `Status <> 'REVERSED' OR (ReversedBy IS NOT NULL AND ReversedAt IS NOT NULL AND ReverseReason IS NOT NULL)`; `Method <> 'BANK_TRANSFER' OR PayeeBankAccountNo IS NOT NULL`

### `fin.BankStatement` <sub>biz</sub>
Một lần nhập sao kê ngân hàng (CSV / XLSX) của một tài khoản ngân hàng; chỉ thêm. Không kết nối API ngân hàng. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| StatementNo | nvarchar(50) |  |  |  |
| CashAccountId | bigint |  |  | → `fin.CashAccount` |
| FileName | nvarchar(255) |  |  |  |
| DateFrom | date |  |  |  |
| DateTo | date |  |  |  |
| LineCount | int |  |  |  |
| SkippedCount | int |  | 0 |  |
| TotalIn | decimal(19,4) |  | 0 |  |
| TotalOut | decimal(19,4) |  | 0 |  |
| ClosingBalance | decimal(19,4) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, StatementNo)

**Check:** `DateTo >= DateFrom`; `LineCount >= 0`

### `fin.BankStatementLine` <sub>line</sub>
Dòng sao kê: tiền vào / ra; hệ thống GỢI Ý chứng từ khớp (phiếu thu / phiếu chi), người XÁC NHẬN hoặc bỏ qua. Một chứng từ chỉ khớp một dòng. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| StatementId | bigint |  |  | → `fin.BankStatement` |
| CashAccountId | bigint |  |  | → `fin.CashAccount` |
| LineNo | int |  |  |  |
| TxnDate | date |  |  |  |
| Direction | nvarchar(30) |  |  | IN · OUT |
| Amount | decimal(19,4) |  |  |  |
| Description | nvarchar(500) | ✓ |  |  |
| Reference | nvarchar(100) | ✓ |  |  |
| Fingerprint | varbinary(32) |  |  |  |
| MatchStatus | nvarchar(30) |  | 'UNMATCHED' | UNMATCHED · SUGGESTED · MATCHED · IGNORED |
| SuggestedKind | nvarchar(30) | ✓ |  | RECEIPT · PAYMENT |
| SuggestedId | bigint | ✓ |  |  |
| MatchedKind | nvarchar(30) | ✓ |  | RECEIPT · PAYMENT |
| MatchedId | bigint | ✓ |  |  |
| MatchedBy | bigint | ✓ |  | → `core.AppUser` |
| MatchedAt | datetime2(3) | ✓ |  |  |
| IgnoreReason | nvarchar(500) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (StatementId, LineNo); (CashAccountId, Fingerprint); (MatchedKind, MatchedId) WHERE MatchStatus = 'MATCHED'

**Check:** `Amount > 0`; `MatchStatus <> 'MATCHED' OR (MatchedKind IS NOT NULL AND MatchedId IS NOT NULL AND MatchedBy IS NOT NULL AND MatchedAt IS NOT NULL)`; `MatchStatus <> 'SUGGESTED' OR (SuggestedKind IS NOT NULL AND SuggestedId IS NOT NULL)`; `MatchStatus <> 'IGNORED' OR IgnoreReason IS NOT NULL`; `MatchedKind IS NULL OR (MatchedKind = 'RECEIPT' AND Direction = 'IN') OR (MatchedKind = 'PAYMENT' AND Direction = 'OUT')`

## `pur` – Mua sắm (lát cắt 1): nhà cung cấp, đề nghị mua theo dự án có duyệt workflow, đơn mua hàng phát hành bởi người thứ hai, nhận hàng theo dòng (ADR-031) (đợt E6)

### `pur.Supplier` <sub>biz</sub>
Nhà cung cấp của pháp nhân. BLOCKED thì không phát hành đơn mới. Tài khoản ngân hàng / thanh toán là lát sau (BQ-140). RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| SupplierCode | nvarchar(50) |  |  |  |
| SupplierName | nvarchar(255) |  |  |  |
| TaxCode | nvarchar(50) | ✓ |  |  |
| Address | nvarchar(500) | ✓ |  |  |
| ContactName | nvarchar(255) | ✓ |  |  |
| ContactPhone | nvarchar(50) | ✓ |  |  |
| Email | nvarchar(255) | ✓ |  |  |
| Note | nvarchar(1000) | ✓ |  |  |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · BLOCKED |
| StatusReason | nvarchar(1000) | ✓ |  |  |
| BankName | nvarchar(200) | ✓ |  |  |
| BankAccountNo | nvarchar(50) | ✓ |  |  |
| BankAccountName | nvarchar(200) | ✓ |  |  |
| BankChangedAt | datetime2(3) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, LegalEntityId, SupplierCode); (TenantId, LegalEntityId, TaxCode) WHERE TaxCode IS NOT NULL AND IsDeleted = 0

**Check:** `Status <> 'BLOCKED' OR StatusReason IS NOT NULL`

### `pur.SupplierBankChange` <sub>biz</sub>
Đề nghị đổi tài khoản ngân hàng nhận tiền của nhà cung cấp (ADR-096, BQ-181): người thứ hai duyệt; người duyệt không được là người đề nghị và không được là người đã tạo tài khoản cổng của chính nhà cung cấp đó (tách người cấp truy cập với người duyệt thông tin thanh toán). RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| SupplierId | bigint |  |  | → `pur.Supplier` |
| BankName | nvarchar(200) |  |  |  |
| BankAccountNo | nvarchar(50) |  |  |  |
| BankAccountName | nvarchar(200) |  |  |  |
| Reason | nvarchar(1000) |  |  |  |
| Status | nvarchar(30) |  | 'PENDING' | PENDING · APPROVED · REJECTED |
| ReviewedBy | bigint | ✓ |  | → `core.AppUser` |
| ReviewedAt | datetime2(3) | ✓ |  |  |
| ReviewReason | nvarchar(1000) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (SupplierId) WHERE Status = 'PENDING' AND IsDeleted = 0

**Check:** `Status = 'PENDING' OR (ReviewedBy IS NOT NULL AND ReviewedAt IS NOT NULL)`; `Status <> 'REJECTED' OR ReviewReason IS NOT NULL`; `ReviewedBy IS NULL OR ReviewedBy <> CreatedBy`

### `pur.PurchaseRequest` <sub>biz</sub>
Đề nghị mua theo dự án: lập – trình workflow PURCHASE_REQUEST – duyệt (không phải người lập). Đơn mua chỉ lập từ đề nghị đã duyệt, trong số tiền dự toán. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| RequestNo | nvarchar(50) |  |  |  |
| ProjectId | bigint |  |  | → `prj.Project` |
| Title | nvarchar(255) |  |  |  |
| Purpose | nvarchar(2000) | ✓ |  |  |
| NeededBy | date | ✓ |  |  |
| EstimatedAmount | decimal(19,4) |  | 0 |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · PENDING_APPROVAL · APPROVED · CLOSED · CANCELLED |
| SubmittedBy | bigint | ✓ |  | → `core.AppUser` |
| SubmittedAt | datetime2(3) | ✓ |  |  |
| ApprovedBy | bigint | ✓ |  | → `core.AppUser` |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| StatusReason | nvarchar(1000) | ✓ |  |  |
| SelfApproved | bit |  | 0 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, RequestNo)

**Check:** `EstimatedAmount >= 0`; `Status <> 'APPROVED' OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL)`; `Status <> 'CANCELLED' OR StatusReason IS NOT NULL`

### `pur.PurchaseRequestLine` <sub>line</sub>
Dòng hàng hóa / dịch vụ đề nghị mua với đơn giá dự toán; chỉ đổi khi đề nghị còn nháp. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| RequestId | bigint |  |  | → `pur.PurchaseRequest` |
| Seq | smallint |  |  |  |
| Description | nvarchar(500) |  |  |  |
| Unit | nvarchar(50) |  |  |  |
| Quantity | decimal(19,6) |  |  |  |
| EstimatedUnitPrice | decimal(19,4) |  |  |  |
| CostCode | nvarchar(50) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (RequestId, Seq)

**Check:** `Quantity > 0`; `EstimatedUnitPrice >= 0`

### `pur.PurchaseOrder` <sub>biz</sub>
Đơn mua hàng với nhà cung cấp từ đề nghị đã duyệt; người thứ hai phát hành. Thuế GTGT nhập theo báo giá, không tự tính (BQ-139). RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| OrderNo | nvarchar(50) |  |  |  |
| SupplierId | bigint |  |  | → `pur.Supplier` |
| ProjectId | bigint |  |  | → `prj.Project` |
| RequestId | bigint |  |  | → `pur.PurchaseRequest` |
| OrderDate | date |  |  |  |
| ExpectedDate | date | ✓ |  |  |
| PaymentTermDays | smallint | ✓ |  |  |
| SubTotal | decimal(19,4) |  | 0 |  |
| VatAmount | decimal(19,4) |  | 0 |  |
| TotalAmount | decimal(19,4) |  | 0 |  |
| Terms | nvarchar(2000) | ✓ |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · ISSUED · PARTIALLY_RECEIVED · RECEIVED · CLOSED · CANCELLED |
| IssuedBy | bigint | ✓ |  | → `core.AppUser` |
| IssuedAt | datetime2(3) | ✓ |  |  |
| StatusReason | nvarchar(1000) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, OrderNo)

**Check:** `SubTotal >= 0`; `VatAmount >= 0`; `TotalAmount = SubTotal + VatAmount`; `PaymentTermDays IS NULL OR PaymentTermDays BETWEEN 0 AND 365`; `Status IN ('DRAFT','CANCELLED') OR (IssuedBy IS NOT NULL AND IssuedAt IS NOT NULL)`; `Status <> 'CANCELLED' OR StatusReason IS NOT NULL`

### `pur.PurchaseOrderLine` <sub>line</sub>
Dòng đơn mua: số lượng, đơn giá (trước thuế); số đã nhận chỉ tăng qua phiếu nhận hàng. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| OrderId | bigint |  |  | → `pur.PurchaseOrder` |
| Seq | smallint |  |  |  |
| Description | nvarchar(500) |  |  |  |
| Unit | nvarchar(50) |  |  |  |
| Quantity | decimal(19,6) |  |  |  |
| UnitPrice | decimal(19,4) |  |  |  |
| ReceivedQuantity | decimal(19,6) |  | 0 |  |
| CostCode | nvarchar(50) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (OrderId, Seq)

**Check:** `Quantity > 0`; `UnitPrice >= 0`; `ReceivedQuantity >= 0 AND ReceivedQuantity <= Quantity`

### `pur.GoodsReceipt` <sub>biz</sub>
Phiếu nhận hàng / nghiệm thu dịch vụ theo đơn đã phát hành; chỉ thêm, không sửa. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| ReceiptNo | nvarchar(50) |  |  |  |
| OrderId | bigint |  |  | → `pur.PurchaseOrder` |
| ReceivedDate | date |  |  |  |
| Note | nvarchar(1000) | ✓ |  |  |
| DocumentId | bigint | ✓ |  | → `doc.Document` |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, ReceiptNo)

### `pur.GoodsReceiptLine` <sub>line</sub>
Số lượng nhận theo dòng đơn mua (cộng dồn không vượt số đặt). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ReceiptId | bigint |  |  | → `pur.GoodsReceipt` |
| OrderLineId | bigint |  |  | → `pur.PurchaseOrderLine` |
| Quantity | decimal(19,6) |  |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Check:** `Quantity > 0`

### `pur.VendorOrderResponse` <sub>biz</sub>
Phản hồi của nhà cung cấp trên cổng cho đơn mua đã phát hành: xác nhận (ngày giao cam kết, ghi chú) hoặc từ chối có lý do. Mỗi đơn một phản hồi, không sửa; không đổi số tiền, dòng, trạng thái đơn (ADR-075). RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| OrderId | bigint |  |  | → `pur.PurchaseOrder` |
| SupplierId | bigint |  |  | → `pur.Supplier` |
| Response | nvarchar(30) |  |  | CONFIRMED · DECLINED |
| PromisedDate | date | ✓ |  |  |
| Note | nvarchar(1000) | ✓ |  |  |
| RespondedBy | bigint |  |  | → `core.AppUser` |
| RespondedAt | datetime2(3) |  |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (OrderId)

**Check:** `Response <> 'DECLINED' OR (Note IS NOT NULL AND PromisedDate IS NULL)`

### `pur.SupplierInvoice` <sub>biz</sub>
Hóa đơn nhà cung cấp gửi qua cổng theo đơn mua: số tiền do nhà cung cấp KÊ KHAI, kèm tệp PDF/XML. Mua hàng xem xét: chứng từ đủ (ACCEPTED) hoặc từ chối có lý do. Không ghi sổ, không công nợ, không thanh toán (BQ-140, ADR-075). RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| OrderId | bigint | ✓ |  | → `pur.PurchaseOrder` |
| SupplierId | bigint |  |  | → `pur.Supplier` |
| InvoiceNo | nvarchar(50) |  |  |  |
| InvoiceDate | date |  |  |  |
| AmountBeforeTax | decimal(19,4) |  |  |  |
| VatAmount | decimal(19,4) |  |  |  |
| TotalAmount | decimal(19,4) |  |  |  |
| DocumentId | bigint | ✓ |  | → `doc.Document` |
| VendorNote | nvarchar(1000) | ✓ |  |  |
| Status | nvarchar(30) |  | 'SUBMITTED' | SUBMITTED · ACCEPTED · REJECTED |
| SubmittedBy | bigint |  |  | → `core.AppUser` |
| SubmittedAt | datetime2(3) |  |  |  |
| ReviewedBy | bigint | ✓ |  | → `core.AppUser` |
| ReviewedAt | datetime2(3) | ✓ |  |  |
| ReviewReason | nvarchar(1000) | ✓ |  |  |
| Source | nvarchar(30) |  | 'PORTAL' | PORTAL · INTERNAL |
| ProjectId | bigint | ✓ |  | → `prj.Project` |
| ContractRef | nvarchar(100) | ✓ |  |  |
| CostCode | nvarchar(50) | ✓ |  |  |
| DueDate | date | ✓ |  |  |
| PaymentCertificateId | bigint | ✓ |  | → `pur.PaymentCertificate` |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, SupplierId, InvoiceNo) WHERE Status <> 'REJECTED' AND IsDeleted = 0

**Check:** `AmountBeforeTax >= 0`; `VatAmount >= 0`; `TotalAmount = AmountBeforeTax + VatAmount`; `Status = 'SUBMITTED' OR (ReviewedBy IS NOT NULL AND ReviewedAt IS NOT NULL)`; `Status <> 'REJECTED' OR ReviewReason IS NOT NULL`; `Source = 'INTERNAL' OR (OrderId IS NOT NULL AND DocumentId IS NOT NULL)`; `OrderId IS NOT NULL OR (ContractRef IS NOT NULL AND ProjectId IS NOT NULL)`; `Source <> 'INTERNAL' OR ReviewedBy IS NULL OR ReviewedBy <> SubmittedBy`

### `pur.ContractorContract` <sub>biz</sub>
Hợp đồng thi công / cung cấp / tư vấn với nhà thầu (nhà cung cấp của pháp nhân) cho một dự án, kèm bảng khối lượng (BOQ). NHÁP → HIỆU LỰC (người thứ hai, có bản ký) → CHỜ QUYẾT TOÁN → ĐÃ QUYẾT TOÁN (người khác người trình). Giá trị trước thuế GTGT; tạm ứng, % thu hồi tạm ứng, % giữ lại do người lập nhập theo hợp đồng – hệ thống không tự đặt (ADR-118). RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| ContractNo | nvarchar(50) |  |  |  |
| SupplierId | bigint |  |  | → `pur.Supplier` |
| ProjectId | bigint |  |  | → `prj.Project` |
| ContractType | nvarchar(30) |  |  | CONSTRUCTION · SUPPLY_INSTALL · SUPPLY · CONSULTING · OTHER |
| PriceType | nvarchar(30) |  |  | LUMP_SUM · FIXED_UNIT_PRICE · ADJUSTABLE_UNIT_PRICE · TIME_BASED · MIXED |
| Title | nvarchar(255) |  |  |  |
| SignedDate | date | ✓ |  |  |
| StartDate | date | ✓ |  |  |
| EndDate | date | ✓ |  |  |
| OriginalValue | decimal(19,4) |  | 0 |  |
| CurrentValue | decimal(19,4) |  | 0 |  |
| AdvanceAmount | decimal(19,4) |  | 0 |  |
| AdvanceRecoveryPct | decimal(9,4) |  | 0 |  |
| RetentionPct | decimal(9,4) |  | 0 |  |
| PaymentTermDays | smallint | ✓ |  |  |
| DocumentId | bigint | ✓ |  | → `doc.Document` |
| Note | nvarchar(2000) | ✓ |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · ACTIVE · SETTLEMENT_PENDING · SETTLED · CANCELLED |
| ActivatedBy | bigint | ✓ |  | → `core.AppUser` |
| ActivatedAt | datetime2(3) | ✓ |  |  |
| SettlementRequestedBy | bigint | ✓ |  | → `core.AppUser` |
| SettlementRequestedAt | datetime2(3) | ✓ |  |  |
| SettlementDocumentId | bigint | ✓ |  | → `doc.Document` |
| SettledValue | decimal(19,4) | ✓ |  |  |
| SettledBy | bigint | ✓ |  | → `core.AppUser` |
| SettledAt | datetime2(3) | ✓ |  |  |
| StatusReason | nvarchar(1000) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, ContractNo)

**Check:** `OriginalValue >= 0`; `CurrentValue >= 0`; `AdvanceAmount >= 0 AND AdvanceAmount <= OriginalValue`; `AdvanceRecoveryPct BETWEEN 0 AND 100`; `RetentionPct BETWEEN 0 AND 100`; `PaymentTermDays IS NULL OR PaymentTermDays BETWEEN 0 AND 365`; `EndDate IS NULL OR StartDate IS NULL OR EndDate >= StartDate`; `Status IN ('DRAFT','CANCELLED') OR (ActivatedBy IS NOT NULL AND ActivatedAt IS NOT NULL AND ActivatedBy <> CreatedBy AND DocumentId IS NOT NULL AND SignedDate IS NOT NULL)`; `Status NOT IN ('SETTLEMENT_PENDING','SETTLED') OR (SettlementRequestedBy IS NOT NULL AND SettlementRequestedAt IS NOT NULL AND SettlementDocumentId IS NOT NULL AND SettledValue IS NOT NULL)`; `Status <> 'SETTLED' OR (SettledBy IS NOT NULL AND SettledAt IS NOT NULL AND SettledBy <> SettlementRequestedBy)`; `SettledValue IS NULL OR SettledValue >= 0`; `Status <> 'CANCELLED' OR StatusReason IS NOT NULL`

### `pur.VariationOrder` <sub>biz</sub>
Phát sinh / điều chỉnh khối lượng hợp đồng nhà thầu (Variation Order): người lập trình, người thứ hai duyệt; khi duyệt mới đổi BOQ và giá trị hợp đồng (cam kết chi của ngân sách). Amount = chênh lệch giá trị hợp đồng (âm khi giảm). RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| VariationNo | nvarchar(50) |  |  |  |
| ContractId | bigint |  |  | → `pur.ContractorContract` |
| Title | nvarchar(255) |  |  |  |
| Reason | nvarchar(2000) |  |  |  |
| Amount | decimal(19,4) |  | 0 |  |
| DocumentId | bigint | ✓ |  | → `doc.Document` |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · APPROVED · REJECTED · CANCELLED |
| ApprovedBy | bigint | ✓ |  | → `core.AppUser` |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| StatusReason | nvarchar(1000) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, VariationNo)

**Check:** `Status <> 'APPROVED' OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL AND ApprovedBy <> CreatedBy)`; `Status NOT IN ('REJECTED','CANCELLED') OR StatusReason IS NOT NULL`

### `pur.ContractorContractLine` <sub>line</sub>
Dòng bảng khối lượng (BOQ) của hợp đồng nhà thầu: khối lượng, đơn giá trước thuế, mã chi phí. Khối lượng đã nghiệm thu chỉ tăng qua biên bản nghiệm thu đã duyệt và không vượt khối lượng hợp đồng; dòng thêm bởi phát sinh ghi VariationId. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ContractId | bigint |  |  | → `pur.ContractorContract` |
| Seq | smallint |  |  |  |
| ItemCode | nvarchar(50) | ✓ |  |  |
| Description | nvarchar(500) |  |  |  |
| Unit | nvarchar(50) |  |  |  |
| Quantity | decimal(19,6) |  |  |  |
| UnitPrice | decimal(19,4) |  |  |  |
| CostCode | nvarchar(50) | ✓ |  |  |
| VariationId | bigint | ✓ |  | → `pur.VariationOrder` |
| AcceptedQuantity | decimal(19,6) |  | 0 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (ContractId, Seq)

**Check:** `Quantity >= 0`; `UnitPrice >= 0`; `AcceptedQuantity >= 0 AND AcceptedQuantity <= Quantity`

### `pur.VariationOrderLine` <sub>line</sub>
Dòng phát sinh: tăng / giảm khối lượng một dòng BOQ có sẵn (ContractLineId) hoặc thêm hạng mục mới (mô tả, đơn vị, đơn giá); chỉ đổi khi phát sinh còn nháp. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| VariationId | bigint |  |  | → `pur.VariationOrder` |
| Seq | smallint |  |  |  |
| ContractLineId | bigint | ✓ |  | → `pur.ContractorContractLine` |
| Description | nvarchar(500) | ✓ |  |  |
| Unit | nvarchar(50) | ✓ |  |  |
| UnitPrice | decimal(19,4) | ✓ |  |  |
| QuantityDelta | decimal(19,6) |  |  |  |
| CostCode | nvarchar(50) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (VariationId, Seq)

**Check:** `QuantityDelta <> 0`; `ContractLineId IS NOT NULL OR (Description IS NOT NULL AND Unit IS NOT NULL AND UnitPrice IS NOT NULL AND UnitPrice >= 0 AND QuantityDelta > 0)`

### `pur.WorkAcceptance` <sub>biz</sub>
Nghiệm thu khối lượng hoàn thành của hợp đồng nhà thầu theo đợt, kèm biên bản nghiệm thu (tài liệu): người lập, người thứ hai duyệt; duyệt mới cộng khối lượng đã nghiệm thu vào BOQ. Là căn cứ của chứng nhận thanh toán đợt. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| AcceptanceNo | nvarchar(50) |  |  |  |
| ContractId | bigint |  |  | → `pur.ContractorContract` |
| AcceptanceDate | date |  |  |  |
| PeriodTo | date | ✓ |  |  |
| DocumentId | bigint |  |  | → `doc.Document` |
| Amount | decimal(19,4) |  | 0 |  |
| Note | nvarchar(1000) | ✓ |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · APPROVED · CANCELLED |
| ApprovedBy | bigint | ✓ |  | → `core.AppUser` |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| StatusReason | nvarchar(1000) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, AcceptanceNo)

**Check:** `Amount >= 0`; `Status <> 'APPROVED' OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL AND ApprovedBy <> CreatedBy)`; `Status <> 'CANCELLED' OR StatusReason IS NOT NULL`

### `pur.WorkAcceptanceLine` <sub>line</sub>
Khối lượng nghiệm thu trong đợt theo dòng BOQ và giá trị (khối lượng × đơn giá hợp đồng, làm tròn đồng). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| AcceptanceId | bigint |  |  | → `pur.WorkAcceptance` |
| ContractLineId | bigint |  |  | → `pur.ContractorContractLine` |
| Quantity | decimal(19,6) |  |  |  |
| Amount | decimal(19,4) |  |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (AcceptanceId, ContractLineId)

**Check:** `Quantity > 0`; `Amount >= 0`

### `pur.PaymentCertificate` <sub>biz</sub>
Chứng nhận / đề nghị thanh toán nhà thầu: TẠM ỨNG (trong mức tạm ứng của HĐ), THANH TOÁN ĐỢT (theo một biên bản nghiệm thu đã duyệt: giá trị − thu hồi tạm ứng − giữ lại) hoặc HOÀN TRẢ TIỀN GIỮ LẠI (sau quyết toán). Người thứ hai duyệt. Hóa đơn nhà thầu ghi theo chứng nhận đã duyệt, tổng không vượt số được thanh toán. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| CertificateNo | nvarchar(50) |  |  |  |
| ContractId | bigint |  |  | → `pur.ContractorContract` |
| Kind | nvarchar(30) |  |  | ADVANCE · INTERIM · RETENTION_RELEASE |
| AcceptanceId | bigint | ✓ |  | → `pur.WorkAcceptance` |
| GrossAmount | decimal(19,4) |  | 0 |  |
| AdvanceAmount | decimal(19,4) |  | 0 |  |
| AdvanceRecovery | decimal(19,4) |  | 0 |  |
| RetentionHeld | decimal(19,4) |  | 0 |  |
| RetentionReleased | decimal(19,4) |  | 0 |  |
| NetAmount | decimal(19,4) |  |  |  |
| Note | nvarchar(1000) | ✓ |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · APPROVED · CANCELLED |
| ApprovedBy | bigint | ✓ |  | → `core.AppUser` |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| StatusReason | nvarchar(1000) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, CertificateNo); (AcceptanceId) WHERE AcceptanceId IS NOT NULL AND Status <> 'CANCELLED' AND IsDeleted = 0

**Check:** `GrossAmount >= 0`; `AdvanceAmount >= 0`; `AdvanceRecovery >= 0`; `RetentionHeld >= 0`; `RetentionReleased >= 0`; `NetAmount >= 0`; `NetAmount = GrossAmount + AdvanceAmount - AdvanceRecovery - RetentionHeld + RetentionReleased`; `Kind <> 'INTERIM' OR AcceptanceId IS NOT NULL`; `Kind <> 'ADVANCE' OR (AcceptanceId IS NULL AND GrossAmount = 0 AND AdvanceRecovery = 0 AND RetentionHeld = 0 AND RetentionReleased = 0 AND AdvanceAmount > 0)`; `Kind <> 'RETENTION_RELEASE' OR (AcceptanceId IS NULL AND GrossAmount = 0 AND AdvanceAmount = 0 AND AdvanceRecovery = 0 AND RetentionHeld = 0 AND RetentionReleased > 0)`; `Kind <> 'INTERIM' OR (AdvanceAmount = 0 AND RetentionReleased = 0)`; `Status <> 'APPROVED' OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL AND ApprovedBy <> CreatedBy)`; `Status <> 'CANCELLED' OR StatusReason IS NOT NULL`

## `bud` – Ngân sách dự án (lát cắt 1): ngân sách theo phiên bản và mã chi phí do doanh nghiệp khai báo, duyệt qua workflow, so với cam kết đơn mua (ADR-032) (đợt E8)

### `bud.Budget` <sub>biz</sub>
Một phiên bản ngân sách của dự án: lập – trình workflow BUDGET – duyệt (không phải người lập). Duyệt phiên bản mới thì phiên bản đang hiệu lực thành SUPERSEDED; mỗi dự án tối đa một phiên bản APPROVED. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| BudgetNo | nvarchar(50) |  |  |  |
| ProjectId | bigint |  |  | → `prj.Project` |
| VersionNo | smallint |  |  |  |
| Title | nvarchar(255) |  |  |  |
| Note | nvarchar(2000) | ✓ |  |  |
| TotalAmount | decimal(19,4) |  | 0 |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · PENDING_APPROVAL · APPROVED · SUPERSEDED · CANCELLED |
| SubmittedBy | bigint | ✓ |  | → `core.AppUser` |
| SubmittedAt | datetime2(3) | ✓ |  |  |
| ApprovedBy | bigint | ✓ |  | → `core.AppUser` |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| StatusReason | nvarchar(1000) | ✓ |  |  |
| SelfApproved | bit |  | 0 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, BudgetNo); (ProjectId, VersionNo); (ProjectId) WHERE Status = 'APPROVED'

**Check:** `TotalAmount >= 0`; `VersionNo >= 1`; `Status NOT IN ('APPROVED','SUPERSEDED') OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL)`; `Status <> 'CANCELLED' OR StatusReason IS NOT NULL`

### `bud.BudgetLine` <sub>line</sub>
Dòng ngân sách theo mã chi phí do doanh nghiệp khai báo (không có danh mục mặc định, BQ-142); chỉ đổi khi ngân sách còn nháp. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| BudgetId | bigint |  |  | → `bud.Budget` |
| Seq | smallint |  |  |  |
| CostCode | nvarchar(50) |  |  |  |
| Description | nvarchar(500) |  |  |  |
| Amount | decimal(19,4) |  |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (BudgetId, Seq); (BudgetId, CostCode)

**Check:** `Amount >= 0`

## `ast` – Tài sản (lát cắt 1): sổ tài sản, người giữ / vị trí / dự án sử dụng, điều chuyển có nhật ký, thanh lý qua workflow (ADR-033) (đợt E8)

### `ast.Asset` <sub>biz</sub>
Tài sản của pháp nhân. Nguyên giá ghi khi đăng ký, không sửa (BQ-145). Chưa tính khấu hao (BQ-144). Thanh lý: đề nghị – workflow ASSET_DISPOSAL – duyệt (không phải người đề nghị). RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| AssetCode | nvarchar(50) |  |  |  |
| AssetName | nvarchar(255) |  |  |  |
| Category | nvarchar(50) |  |  |  |
| SerialNo | nvarchar(100) | ✓ |  |  |
| AcquisitionDate | date |  |  |  |
| AcquisitionCost | decimal(19,4) |  |  |  |
| PurchaseOrderId | bigint | ✓ |  | → `pur.PurchaseOrder` |
| ProjectId | bigint | ✓ |  | → `prj.Project` |
| Location | nvarchar(255) | ✓ |  |  |
| CustodianUserId | bigint | ✓ |  | → `core.AppUser` |
| Note | nvarchar(1000) | ✓ |  |  |
| Status | nvarchar(30) |  | 'ACTIVE' | ACTIVE · PENDING_DISPOSAL · DISPOSED |
| DisposalReason | nvarchar(1000) | ✓ |  |  |
| DisposalValue | decimal(19,4) | ✓ |  |  |
| DisposalRequestedBy | bigint | ✓ |  | → `core.AppUser` |
| DisposedBy | bigint | ✓ |  | → `core.AppUser` |
| DisposedAt | datetime2(3) | ✓ |  |  |
| UsefulLifeMonths | smallint | ✓ |  |  |
| DepreciationStartDate | date | ✓ |  |  |
| ResidualValue | decimal(19,4) |  | 0 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, LegalEntityId, AssetCode)

**Check:** `AcquisitionCost >= 0`; `DisposalValue IS NULL OR DisposalValue >= 0`; `Status = 'ACTIVE' OR (DisposalReason IS NOT NULL AND DisposalRequestedBy IS NOT NULL)`; `Status <> 'DISPOSED' OR (DisposedBy IS NOT NULL AND DisposedAt IS NOT NULL)`; `UsefulLifeMonths IS NULL OR UsefulLifeMonths BETWEEN 1 AND 1200`; `ResidualValue >= 0 AND ResidualValue <= AcquisitionCost`; `(UsefulLifeMonths IS NULL AND DepreciationStartDate IS NULL) OR (UsefulLifeMonths IS NOT NULL AND DepreciationStartDate IS NOT NULL)`

### `ast.DepreciationRun` <sub>biz</sub>
Kỳ khấu hao tháng của pháp nhân (đường thẳng, ADR-042): người lập tính nháp (tính lại được), người thứ hai xác nhận. Dòng của kỳ đã xác nhận là nguồn hạch toán tự động DEPRECIATION. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| RunNo | nvarchar(50) |  |  |  |
| PeriodCode | nvarchar(50) |  |  |  |
| PeriodEndDate | date |  |  |  |
| TotalAmount | decimal(19,4) |  | 0 |  |
| AssetCount | int |  | 0 |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · CONFIRMED · CANCELLED |
| ConfirmedBy | bigint | ✓ |  | → `core.AppUser` |
| ConfirmedAt | datetime2(3) | ✓ |  |  |
| CancelReason | nvarchar(1000) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, RunNo); (TenantId, LegalEntityId, PeriodCode) WHERE Status <> 'CANCELLED' AND IsDeleted = 0

**Check:** `Status <> 'CONFIRMED' OR (ConfirmedBy IS NOT NULL AND ConfirmedAt IS NOT NULL)`; `Status <> 'CANCELLED' OR CancelReason IS NOT NULL`

### `ast.DepreciationLine` <sub>line</sub>
Khấu hao một tài sản trong kỳ: số tiền, lũy kế trước / sau (chỉ tính từ kỳ đã xác nhận). Chỉ đổi khi kỳ còn nháp. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| RunId | bigint |  |  | → `ast.DepreciationRun` |
| AssetId | bigint |  |  | → `ast.Asset` |
| Category | nvarchar(50) |  |  |  |
| ProjectId | bigint | ✓ |  | → `prj.Project` |
| MonthIndex | smallint |  |  |  |
| Amount | decimal(19,4) |  |  |  |
| AccumulatedBefore | decimal(19,4) |  |  |  |
| AccumulatedAfter | decimal(19,4) |  |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (RunId, AssetId)

**Check:** `Amount > 0`; `AccumulatedAfter = AccumulatedBefore + Amount`

### `ast.AssetMovement` <sub>line</sub>
Nhật ký tài sản: đăng ký, giao / điều chuyển (vị trí, người giữ, dự án), đề nghị – duyệt – từ chối thanh lý. Chỉ thêm, không sửa. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| AssetId | bigint |  |  | → `ast.Asset` |
| MovementType | nvarchar(30) |  |  | REGISTER · TRANSFER · DISPOSAL_REQUEST · DISPOSAL_REJECT · DISPOSE |
| MovedOn | date |  |  |  |
| FromLocation | nvarchar(255) | ✓ |  |  |
| ToLocation | nvarchar(255) | ✓ |  |  |
| FromCustodianUserId | bigint | ✓ |  | → `core.AppUser` |
| ToCustodianUserId | bigint | ✓ |  | → `core.AppUser` |
| FromProjectId | bigint | ✓ |  | → `prj.Project` |
| ToProjectId | bigint | ✓ |  | → `prj.Project` |
| Note | nvarchar(1000) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

## `ops` – Thi công (lát cắt 1): mốc tiến độ thi công của dự án / phân khu, công trường báo cáo kèm biên bản, người thứ hai xác nhận; đợt thu theo tiến độ đến hạn (ADR-034) (đợt E7)

### `ops.Milestone` <sub>biz</sub>
Mốc tiến độ thi công (mã khớp MilestoneCode của mẫu lịch thanh toán). PLANNED → REPORTED (ngày đạt + biên bản) → CONFIRMED bởi người khác người báo cáo; xác nhận đặt hạn các đợt thu MILESTONE (BQ-148). RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| ProjectId | bigint |  |  | → `prj.Project` |
| SubdivisionId | bigint | ✓ |  | → `prj.Subdivision` |
| MilestoneCode | nvarchar(50) |  |  |  |
| MilestoneName | nvarchar(255) |  |  |  |
| PlannedDate | date | ✓ |  |  |
| Status | nvarchar(30) |  | 'PLANNED' | PLANNED · REPORTED · CONFIRMED · CANCELLED |
| ReachedDate | date | ✓ |  |  |
| EvidenceDocumentId | bigint | ✓ |  | → `doc.Document` |
| ReportedBy | bigint | ✓ |  | → `core.AppUser` |
| ReportedAt | datetime2(3) | ✓ |  |  |
| ConfirmedBy | bigint | ✓ |  | → `core.AppUser` |
| ConfirmedAt | datetime2(3) | ✓ |  |  |
| InstallmentsDated | int |  | 0 |  |
| Note | nvarchar(1000) | ✓ |  |  |
| StatusReason | nvarchar(1000) | ✓ |  |  |
| CorrectsMilestoneId | bigint | ✓ |  | → `ops.Milestone` |
| CorrectionReason | nvarchar(1000) | ✓ |  |  |
| UnitsUpdated | int |  | 0 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (ProjectId, SubdivisionId, MilestoneCode) WHERE Status <> 'CANCELLED' AND IsDeleted = 0 AND CorrectsMilestoneId IS NULL

**Check:** `Status NOT IN ('REPORTED','CONFIRMED') OR (ReachedDate IS NOT NULL AND EvidenceDocumentId IS NOT NULL AND ReportedBy IS NOT NULL AND ReportedAt IS NOT NULL)`; `Status <> 'CONFIRMED' OR (ConfirmedBy IS NOT NULL AND ConfirmedAt IS NOT NULL AND ConfirmedBy <> ReportedBy)`; `Status <> 'CANCELLED' OR StatusReason IS NOT NULL`; `InstallmentsDated >= 0`; `UnitsUpdated >= 0`; `CorrectsMilestoneId IS NULL OR (CorrectionReason IS NOT NULL AND CorrectsMilestoneId <> Id)`

### `ops.MilestoneStatusMap` <sub>biz</sub>
Ánh xạ mã mốc thi công → trạng thái thi công của căn (LD-026) trong phạm vi: cả dự án, block / phân khu (gồm phân khu con), khoảng tầng (FloorNo dạng số) hoặc danh sách căn. Xác nhận mốc (2 người) đưa các căn trong phạm vi tiến tới trạng thái đích qua IPropertyStatusService (nguồn = mốc); không lùi trạng thái. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| ProjectId | bigint |  |  | → `prj.Project` |
| MilestoneCode | nvarchar(50) |  |  |  |
| ConstructionStatus | nvarchar(30) |  |  | FOUNDATION · STRUCTURE · FINISHING · INTERNAL_INSPECTION · AWAITING_ACCEPTANCE · TECHNICALLY_ACCEPTED |
| ScopeType | nvarchar(30) |  |  | PROJECT · SUBDIVISION · FLOOR_RANGE · UNITS |
| SubdivisionId | bigint | ✓ |  | → `prj.Subdivision` |
| FloorFrom | smallint | ✓ |  |  |
| FloorTo | smallint | ✓ |  |  |
| IsActive | bit |  | 1 |  |
| Note | nvarchar(1000) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Check:** `ScopeType <> 'SUBDIVISION' OR SubdivisionId IS NOT NULL`; `ScopeType IN ('SUBDIVISION','FLOOR_RANGE') OR SubdivisionId IS NULL`; `(ScopeType = 'FLOOR_RANGE' AND FloorFrom IS NOT NULL AND FloorTo IS NOT NULL AND FloorTo >= FloorFrom) OR (ScopeType <> 'FLOOR_RANGE' AND FloorFrom IS NULL AND FloorTo IS NULL)`

### `ops.MilestoneStatusMapUnit` <sub>line</sub>
Danh sách căn của một ánh xạ mốc phạm vi UNITS (LD-026). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| MapId | bigint |  |  | → `ops.MilestoneStatusMap` |
| PropertyId | bigint |  |  | → `prop.Property` |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (MapId, PropertyId)

## `land` – Đất đai (lát cắt 1): sổ thửa đất, giấy chứng nhận, xác minh pháp lý bởi người thứ hai (ADR-035) (đợt E6)

### `land.Parcel` <sub>biz</sub>
Thửa / khu đất của pháp nhân (đã có hoặc đang nghiên cứu). Thông tin pháp lý do người nhập; người khác xác minh với giấy tờ gốc (VERIFIED). AI không xác nhận tình trạng pháp lý. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| ParcelCode | nvarchar(50) |  |  |  |
| ParcelName | nvarchar(255) |  |  |  |
| ProjectId | bigint | ✓ |  | → `prj.Project` |
| Province | nvarchar(255) |  |  |  |
| District | nvarchar(255) | ✓ |  |  |
| Ward | nvarchar(255) | ✓ |  |  |
| Address | nvarchar(500) | ✓ |  |  |
| ProvinceCode | nvarchar(10) | ✓ |  |  |
| CommuneCode | nvarchar(10) | ✓ |  |  |
| MapSheetNo | nvarchar(50) | ✓ |  |  |
| ParcelNo | nvarchar(50) | ✓ |  |  |
| AreaM2 | decimal(19,6) |  |  |  |
| LandUsePurpose | nvarchar(50) |  |  |  |
| UseTerm | nvarchar(100) | ✓ |  |  |
| CertificateNo | nvarchar(100) | ✓ |  |  |
| CertificateDocumentId | bigint | ✓ |  | → `doc.Document` |
| LegalStatus | nvarchar(30) |  | 'UNVERIFIED' | UNVERIFIED · VERIFIED · DISPUTED |
| VerifiedBy | bigint | ✓ |  | → `core.AppUser` |
| VerifiedAt | datetime2(3) | ✓ |  |  |
| Note | nvarchar(2000) | ✓ |  |  |
| StatusReason | nvarchar(1000) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, LegalEntityId, ParcelCode)

**Check:** `AreaM2 > 0`; `LegalStatus <> 'VERIFIED' OR (VerifiedBy IS NOT NULL AND VerifiedAt IS NOT NULL AND CertificateDocumentId IS NOT NULL AND VerifiedBy <> CreatedBy)`; `LegalStatus <> 'DISPUTED' OR StatusReason IS NOT NULL`

## `ivm` – Đầu tư (lát cắt 1): hồ sơ cơ hội / phương án đầu tư với số liệu do người lập nhập, duyệt qua workflow INVESTMENT_CASE (ADR-035) (đợt E6)

### `ivm.InvestmentCase` <sub>biz</sub>
Phương án đầu tư: tổng mức đầu tư, doanh thu, lợi nhuận, IRR, thời gian hoàn vốn do người lập nhập từ báo cáo khả thi (hệ thống không tự tính, BQ-151). Lập – trình – duyệt (không phải người lập). RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| CaseNo | nvarchar(50) |  |  |  |
| Title | nvarchar(255) |  |  |  |
| ProjectId | bigint | ✓ |  | → `prj.Project` |
| TotalInvestment | decimal(19,4) |  |  |  |
| ExpectedRevenue | decimal(19,4) |  |  |  |
| ExpectedProfit | decimal(19,4) |  |  |  |
| IrrPct | decimal(9,4) | ✓ |  |  |
| PaybackMonths | smallint | ✓ |  |  |
| Assumptions | nvarchar(4000) | ✓ |  |  |
| FeasibilityDocumentId | bigint | ✓ |  | → `doc.Document` |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · PENDING_APPROVAL · APPROVED · CANCELLED |
| SubmittedBy | bigint | ✓ |  | → `core.AppUser` |
| SubmittedAt | datetime2(3) | ✓ |  |  |
| ApprovedBy | bigint | ✓ |  | → `core.AppUser` |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| StatusReason | nvarchar(1000) | ✓ |  |  |
| PeriodUnit | nvarchar(30) | ✓ |  | MONTH · QUARTER · YEAR |
| StartDate | date | ✓ |  |  |
| DiscountRatePct | decimal(9,4) | ✓ |  |  |
| FinanceRatePct | decimal(9,4) | ✓ |  |  |
| ReinvestRatePct | decimal(9,4) | ✓ |  |  |
| UnitsTotal | int | ✓ |  |  |
| CashFlowRevision | int |  | 0 |  |
| ApprovedSnapshotId | bigint | ✓ |  |  |
| SelfApproved | bit |  | 0 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, CaseNo)

**Check:** `TotalInvestment > 0`; `ExpectedRevenue >= 0`; `PaybackMonths IS NULL OR PaybackMonths > 0`; `DiscountRatePct IS NULL OR DiscountRatePct BETWEEN 0 AND 100`; `FinanceRatePct IS NULL OR FinanceRatePct BETWEEN 0 AND 100`; `ReinvestRatePct IS NULL OR ReinvestRatePct BETWEEN 0 AND 100`; `UnitsTotal IS NULL OR UnitsTotal > 0`; `CashFlowRevision >= 0`; `Status <> 'APPROVED' OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL)`; `Status <> 'CANCELLED' OR StatusReason IS NOT NULL`

### `ivm.CaseParcel` <sub>line</sub>
Thửa đất thuộc phương án đầu tư; chỉ đổi khi phương án còn nháp. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CaseId | bigint |  |  | → `ivm.InvestmentCase` |
| ParcelId | bigint |  |  | → `land.Parcel` |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (CaseId, ParcelId)

### `ivm.CashFlowLine` <sub>line</sub>
Dòng tiền dự kiến của phương án: kịch bản, kỳ (0 = thời điểm bắt đầu), thu / chi, mã hạng mục (chi = mã chi phí như ngân sách), số tiền ≥ 0. Chỉ đổi khi phương án còn nháp; lưu thay cả bộ. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CaseId | bigint |  |  | → `ivm.InvestmentCase` |
| Scenario | nvarchar(30) |  |  | BASE · OPTIMISTIC · PESSIMISTIC |
| PeriodNo | smallint |  |  |  |
| Direction | nvarchar(30) |  |  | INFLOW · OUTFLOW |
| CategoryCode | nvarchar(50) |  |  |  |
| Description | nvarchar(255) | ✓ |  |  |
| Amount | decimal(19,4) |  |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (CaseId, Scenario, PeriodNo, Direction, CategoryCode)

**Check:** `Amount >= 0`; `PeriodNo BETWEEN 0 AND 600`

### `ivm.AnalyticsSnapshot` <sub>line</sub>
Kết quả tính NPV / IRR / MIRR / hoàn vốn / hòa vốn / nhu cầu vốn đỉnh của một lần tính, gắn với phiên bản dòng tiền (Revision) của phương án; bản đúng phiên bản khi duyệt được đóng băng (IsFrozen) và không sửa / xoá được nữa. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CaseId | bigint |  |  | → `ivm.InvestmentCase` |
| Revision | int |  |  |  |
| ComputedAt | datetime2(3) |  |  |  |
| ComputedBy | bigint |  |  | → `core.AppUser` |
| InputJson | nvarchar(max) |  |  | JSON |
| ResultJson | nvarchar(max) |  |  | JSON |
| IsFrozen | bit |  | 0 |  |
| FrozenAt | datetime2(3) | ✓ |  |  |
| FrozenBy | bigint | ✓ |  | → `core.AppUser` |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Check:** `Revision >= 0`; `IsFrozen = 0 OR FrozenAt IS NOT NULL`

## `hdo` – Bàn giao (lát cắt 1–2): kế hoạch có duyệt, căn trong kế hoạch, kiểm tra đủ điều kiện 4 mắt, hẹn – thông báo – kiểm tra hiện trạng, biên bản đã ký, lệnh hoàn tất riêng (10 §7.2, ADR-022) (đợt E7)

### `hdo.HandoverPlan` <sub>biz</sub>
Kế hoạch / đợt bàn giao của dự án; duyệt qua workflow HANDOVER_PLAN (người lập ≠ người duyệt). RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| PlanNo | nvarchar(50) |  |  |  |
| ProjectId | bigint |  |  | → `prj.Project` |
| PlanName | nvarchar(255) |  |  |  |
| PlannedStart | date |  |  |  |
| PlannedEnd | date |  |  |  |
| OwnerUserId | bigint |  |  | → `core.AppUser` |
| Note | nvarchar(2000) | ✓ |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · PENDING_APPROVAL · APPROVED · IN_PROGRESS · COMPLETED · CANCELLED |
| SubmittedBy | bigint | ✓ |  |  |
| SubmittedAt | datetime2(3) | ✓ |  |  |
| ApprovedBy | bigint | ✓ |  | → `core.AppUser` |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| CloseReason | nvarchar(1000) | ✓ |  |  |
| SelfApproved | bit |  | 0 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, PlanNo)

**Check:** `PlannedEnd >= PlannedStart`; `ApprovedBy IS NULL OR ApprovedBy <> CreatedBy OR SelfApproved = 1`; `Status NOT IN ('APPROVED','IN_PROGRESS','COMPLETED') OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL)`; `Status <> 'CANCELLED' OR CloseReason IS NOT NULL`

### `hdo.HandoverItem` <sub>biz</sub>
Một lần bàn giao một căn (căn đã ký HĐ). Tối đa một lần đang hoạt động mỗi căn; chỉ lệnh hoàn tất chuyển HANDED_OVER. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| PlanId | bigint |  |  | → `hdo.HandoverPlan` |
| ProjectId | bigint |  |  | → `prj.Project` |
| PropertyId | bigint |  |  | → `prop.Property` |
| TransactionId | bigint |  |  | → `sal.Transaction` |
| ContractId | bigint |  |  | → `ctr.Contract` |
| CustomerId | bigint |  |  | → `crm.Customer` |
| AttemptNo | smallint |  | 1 |  |
| PlannedDate | date | ✓ |  |  |
| Status | nvarchar(30) |  | 'PENDING_ELIGIBILITY' | PENDING_ELIGIBILITY · NOT_ELIGIBLE · ELIGIBLE · AWAITING_REGISTRATION · SCHEDULED · NOTIFIED · INSPECTING · MINUTES_DRAFTING · HANDED_OVER_WITH_DEFECTS · HANDED_OVER · REFUSED · POSTPONED · APPOINTMENT_CANCELLED · WITHDRAWN |
| IsActive | bit |  | 1 |  |
| LatestEligibilityCheckId | bigint | ✓ |  |  |
| AppointmentAt | datetime2(3) | ✓ |  |  |
| AppointmentLocation | nvarchar(255) | ✓ |  |  |
| NoticeChannel | nvarchar(30) | ✓ |  | PAPER · EMAIL · SMS · ZALO · PORTAL |
| NoticeSentAt | datetime2(3) | ✓ |  |  |
| NoticeDocumentId | bigint | ✓ |  | → `doc.Document` |
| InspectionStartedAt | datetime2(3) | ✓ |  |  |
| InspectionNote | nvarchar(2000) | ✓ |  |  |
| ActualHandoverAt | datetime2(3) | ✓ |  |  |
| CompletedBy | bigint | ✓ |  | → `core.AppUser` |
| ReasonCode | nvarchar(50) | ✓ |  |  |
| Reason | nvarchar(1000) | ✓ |  |  |
| PostponedUntil | date | ✓ |  |  |
| ClosedAt | datetime2(3) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (PropertyId) WHERE IsActive = 1 AND IsDeleted = 0; (PropertyId, AttemptNo)

**Check:** `AttemptNo >= 1`; `IsActive = CASE WHEN Status IN ('HANDED_OVER','WITHDRAWN') THEN 0 ELSE 1 END`; `Status <> 'HANDED_OVER' OR (ActualHandoverAt IS NOT NULL AND CompletedBy IS NOT NULL)`; `Status NOT IN ('NOTIFIED','INSPECTING','MINUTES_DRAFTING','HANDED_OVER') OR (NoticeSentAt IS NOT NULL AND NoticeDocumentId IS NOT NULL)`; `Status NOT IN ('REFUSED','POSTPONED','APPOINTMENT_CANCELLED','WITHDRAWN') OR Reason IS NOT NULL`

### `hdo.HandoverItemStatusHistory` <sub>log</sub>
Lịch sử trạng thái của một lần bàn giao (chỉ ghi thêm). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ItemId | bigint |  |  | → `hdo.HandoverItem` |
| FromStatus | nvarchar(50) |  |  |  |
| ToStatus | nvarchar(50) |  |  |  |
| Reason | nvarchar(1000) | ✓ |  |  |
| SourceType | nvarchar(50) | ✓ |  |  |
| SourceId | bigint | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |

### `hdo.EligibilityCheck` <sub>biz</sub>
Một lần kiểm tra đủ điều kiện bàn giao (4 nhóm). Người lập ≠ người xác nhận; chỉ check CONFIRMED + PASS chuyển căn sang ELIGIBLE. Số liệu công nợ + phiên bản quy tắc chụp vào kết quả. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| ItemId | bigint |  |  | → `hdo.HandoverItem` |
| CheckNo | int |  |  |  |
| AsOfDate | date |  |  |  |
| Outcome | nvarchar(30) |  |  | PASS · FAIL · INCOMPLETE |
| ShortfallAmount | decimal(19,4) |  | 0 |  |
| FinancialRuleVersionId | bigint | ✓ |  | → `core.BusinessRuleVersion` |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · CONFIRMED · SUPERSEDED |
| ConfirmedBy | bigint | ✓ |  | → `core.AppUser` |
| ConfirmedAt | datetime2(3) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (ItemId, CheckNo)

**Check:** `CheckNo >= 1`; `ShortfallAmount >= 0`; `ConfirmedBy IS NULL OR ConfirmedBy <> CreatedBy`; `Status <> 'CONFIRMED' OR (ConfirmedBy IS NOT NULL AND ConfirmedAt IS NOT NULL)`

### `hdo.EligibilityCheckResult` <sub>line</sub>
Kết quả từng yêu cầu của một lần kiểm tra (AUTO do hệ thống tính, MANUAL do người lập ghi); bất biến. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CheckId | bigint |  |  | → `hdo.EligibilityCheck` |
| RequirementCode | nvarchar(50) |  |  |  |
| GroupCode | nvarchar(30) |  |  | CONTRACT · FINANCIAL · TECHNICAL · DOCUMENT |
| EvaluationMode | nvarchar(30) |  |  | AUTO · MANUAL |
| Result | nvarchar(30) |  |  | PASS · FAIL · NOT_CHECKED · NOT_APPLICABLE |
| Message | nvarchar(1000) | ✓ |  |  |
| EvidenceJson | nvarchar(max) | ✓ |  | JSON |
| EvidenceDocumentId | bigint | ✓ |  | → `doc.Document` |
| ShortfallAmount | decimal(19,4) | ✓ |  |  |
| Note | nvarchar(1000) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (CheckId, RequirementCode)

**Check:** `Result NOT IN ('FAIL','NOT_APPLICABLE') OR EvaluationMode = 'AUTO' OR Note IS NOT NULL`; `ShortfallAmount IS NULL OR ShortfallAmount >= 0`

### `hdo.HandoverMinutes` <sub>biz</sub>
Biên bản bàn giao đã ký (lát 1: ký tay + bản scan). Đại diện CĐT phải có thẩm quyền ký HANDOVER_MINUTES; tối đa một biên bản SIGNED mỗi lần bàn giao; sửa = VOID + biên bản mới. Ký biên bản KHÔNG làm căn thành đã bàn giao. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| MinutesNo | nvarchar(50) |  |  |  |
| ItemId | bigint |  |  | → `hdo.HandoverItem` |
| HandoverDate | date |  |  |  |
| HandoverAreaM2 | decimal(19,6) | ✓ |  |  |
| ElectricMeterReading | decimal(19,6) | ✓ |  |  |
| WaterMeterReading | decimal(19,6) | ✓ |  |  |
| KeysCount | smallint | ✓ |  |  |
| AccessCardsCount | smallint | ✓ |  |  |
| CustomerOpinion | nvarchar(4000) | ✓ |  |  |
| DeveloperOpinion | nvarchar(4000) | ✓ |  |  |
| DeveloperSignerUserId | bigint |  |  | → `core.AppUser` |
| SigningAuthorityId | bigint | ✓ |  | → `core.SigningAuthority` |
| SignatureMethod | nvarchar(30) |  | 'WET_SCANNED' | WET_SCANNED |
| SignedDocumentId | bigint |  |  | → `doc.Document` |
| DataSnapshotJson | nvarchar(max) |  |  | JSON |
| OutstandingDefectIdsJson | nvarchar(max) | ✓ |  | JSON |
| RemediationCommitment | nvarchar(4000) | ✓ |  |  |
| Status | nvarchar(30) |  | 'SIGNED' | SIGNED · VOIDED |
| VoidReason | nvarchar(1000) | ✓ |  |  |
| VoidedBy | bigint | ✓ |  |  |
| VoidedAt | datetime2(3) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, MinutesNo); (ItemId) WHERE Status = 'SIGNED' AND IsDeleted = 0

**Check:** `HandoverAreaM2 IS NULL OR HandoverAreaM2 > 0`; `KeysCount IS NULL OR KeysCount >= 0`; `AccessCardsCount IS NULL OR AccessCardsCount >= 0`; `Status <> 'VOIDED' OR (VoidReason IS NOT NULL AND VoidedBy IS NOT NULL)`; `OutstandingDefectIdsJson IS NULL OR OutstandingDefectIdsJson = '[]' OR RemediationCommitment IS NOT NULL`

### `hdo.DefectCategory` <sub>ten</sub>
Danh mục loại lỗi (Điện, Nước, Hoàn thiện, Cửa…) – mức độ và hạn xử lý mặc định; tenant tự khai báo (lát 2, ADR-023). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| CategoryCode | nvarchar(50) |  |  |  |
| CategoryName | nvarchar(255) |  |  |  |
| ParentCode | nvarchar(50) | ✓ |  |  |
| DefaultSeverity | nvarchar(30) |  | 'MINOR' | MINOR · MAJOR · CRITICAL |
| SlaDays | smallint | ✓ |  |  |
| IsActive | bit |  | 1 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, CategoryCode)

**Check:** `SlaDays IS NULL OR SlaDays BETWEEN 1 AND 365`; `ParentCode IS NULL OR ParentCode <> CategoryCode`

### `hdo.ChecklistTemplate` <sub>ten</sub>
Mẫu checklist kiểm tra hiện trạng (mã + phiên bản). DRAFT sửa được; ACTIVE bất biến (sửa = phiên bản mới); tối đa một phiên bản ACTIVE mỗi mã. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| TemplateCode | nvarchar(50) |  |  |  |
| VersionNo | int |  |  |  |
| TemplateName | nvarchar(255) |  |  |  |
| Purpose | nvarchar(30) |  |  | SITE_INSPECTION · PRE_HANDOVER_INTERNAL |
| ProjectId | bigint | ✓ |  | → `prj.Project` |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · ACTIVE · RETIRED |
| ActivatedBy | bigint | ✓ |  | → `core.AppUser` |
| ActivatedAt | datetime2(3) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, TemplateCode, VersionNo); (TenantId, TemplateCode) WHERE Status = 'ACTIVE' AND IsDeleted = 0

**Check:** `VersionNo >= 1`; `Status = 'DRAFT' OR (ActivatedBy IS NOT NULL AND ActivatedAt IS NOT NULL)`

### `hdo.ChecklistTemplateItem` <sub>line</sub>
Một hạng mục kiểm tra của mẫu: tiêu chí, kiểu kết quả, ngưỡng, yêu cầu ảnh. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| TemplateId | bigint |  |  | → `hdo.ChecklistTemplate` |
| SeqNo | smallint |  |  |  |
| AreaCode | nvarchar(50) |  |  |  |
| ItemCode | nvarchar(50) |  |  |  |
| ItemName | nvarchar(255) |  |  |  |
| Criteria | nvarchar(2000) | ✓ |  |  |
| ResultType | nvarchar(30) |  | 'PASS_FAIL' | PASS_FAIL · NUMBER · TEXT |
| Unit | nvarchar(20) | ✓ |  |  |
| MinValue | decimal(19,6) | ✓ |  |  |
| MaxValue | decimal(19,6) | ✓ |  |  |
| PhotoRequired | nvarchar(30) |  | 'ON_FAIL' | NEVER · ON_FAIL · ALWAYS |
| DefaultCategoryCode | nvarchar(50) | ✓ |  |  |
| IsMandatory | bit |  | 1 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (TemplateId, SeqNo); (TemplateId, ItemCode)

**Check:** `SeqNo >= 1`; `ResultType = 'NUMBER' OR (MinValue IS NULL AND MaxValue IS NULL)`; `MinValue IS NULL OR MaxValue IS NULL OR MaxValue >= MinValue`

### `hdo.Inspection` <sub>biz</sub>
Một lần kiểm tra hiện trạng theo mẫu checklist (nội bộ trước bàn giao hoặc cùng khách). COMPLETED/CANCELLED bất biến. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| InspectionNo | nvarchar(50) |  |  |  |
| ItemId | bigint |  |  | → `hdo.HandoverItem` |
| PropertyId | bigint |  |  | → `prop.Property` |
| TemplateId | bigint |  |  | → `hdo.ChecklistTemplate` |
| InspectionKind | nvarchar(30) |  |  | INTERNAL_PRE_HANDOVER · WITH_CUSTOMER |
| InspectorUserId | bigint |  |  | → `core.AppUser` |
| CustomerPresent | bit |  | 0 |  |
| StartedAt | datetime2(3) |  |  |  |
| CompletedAt | datetime2(3) | ✓ |  |  |
| Outcome | nvarchar(30) | ✓ |  | PASS · PASS_WITH_DEFECTS · FAIL |
| Status | nvarchar(30) |  | 'IN_PROGRESS' | IN_PROGRESS · COMPLETED · CANCELLED |
| Note | nvarchar(2000) | ✓ |  |  |
| CancelReason | nvarchar(1000) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, InspectionNo); (ItemId) WHERE Status = 'IN_PROGRESS' AND IsDeleted = 0

**Check:** `Status <> 'COMPLETED' OR (CompletedAt IS NOT NULL AND Outcome IS NOT NULL)`; `Status <> 'CANCELLED' OR CancelReason IS NOT NULL`; `InspectionKind <> 'WITH_CUSTOMER' OR CustomerPresent = 1`

### `hdo.InspectionResult` <sub>line</sub>
Kết quả một hạng mục của lần kiểm tra; người kiểm tra và thời điểm do máy chủ ghi; chỉ sửa khi lần kiểm tra đang diễn ra. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| InspectionId | bigint |  |  | → `hdo.Inspection` |
| TemplateItemId | bigint |  |  | → `hdo.ChecklistTemplateItem` |
| Result | nvarchar(30) |  |  | PASS · FAIL · NOT_CHECKED · NOT_APPLICABLE |
| NumericValue | decimal(19,6) | ✓ |  |  |
| TextValue | nvarchar(1000) | ✓ |  |  |
| Note | nvarchar(1000) | ✓ |  |  |
| CheckedBy | bigint |  |  | → `core.AppUser` |
| CheckedAt | datetime2(3) |  |  |  |
| DefectId | bigint | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (InspectionId, TemplateItemId)

**Check:** `Result <> 'FAIL' OR Note IS NOT NULL OR DefectId IS NOT NULL`; `Result <> 'NOT_APPLICABLE' OR Note IS NOT NULL`

### `hdo.Defect` <sub>biz</sub>
Lỗi / tồn tại phát hiện khi kiểm tra (punch list). BlocksHandover = 1 chặn lập biên bản và hoàn tất. Người nghiệm thu ≠ người sửa cuối. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| DefectNo | nvarchar(50) |  |  |  |
| PropertyId | bigint |  |  | → `prop.Property` |
| ProjectId | bigint |  |  | → `prj.Project` |
| ItemId | bigint | ✓ |  | → `hdo.HandoverItem` |
| Source | nvarchar(30) |  |  | INTERNAL_INSPECTION · HANDOVER_INSPECTION · OTHER |
| InspectionId | bigint | ✓ |  | → `hdo.Inspection` |
| InspectionResultId | bigint | ✓ |  | → `hdo.InspectionResult` |
| LocationArea | nvarchar(50) | ✓ |  |  |
| LocationDetail | nvarchar(255) | ✓ |  |  |
| CategoryCode | nvarchar(50) |  |  |  |
| Description | nvarchar(2000) |  |  |  |
| Severity | nvarchar(30) |  |  | MINOR · MAJOR · CRITICAL |
| BlocksHandover | bit |  | 0 |  |
| ResponsibleUserId | bigint | ✓ |  | → `core.AppUser` |
| DueDate | date | ✓ |  |  |
| Status | nvarchar(30) |  | 'NEW' | NEW · ASSIGNED · IN_PROGRESS · AWAITING_VERIFICATION · DONE · FAILED_VERIFICATION · ON_HOLD · CLOSED · CANCELLED |
| LastFixedBy | bigint | ✓ |  | → `core.AppUser` |
| VerifiedBy | bigint | ✓ |  | → `core.AppUser` |
| VerifiedAt | datetime2(3) | ✓ |  |  |
| ClosedAt | datetime2(3) | ✓ |  |  |
| CloseNote | nvarchar(1000) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, DefectNo)

**Check:** `VerifiedBy IS NULL OR LastFixedBy IS NULL OR VerifiedBy <> LastFixedBy`; `Status NOT IN ('ASSIGNED','IN_PROGRESS','AWAITING_VERIFICATION','DONE','FAILED_VERIFICATION') OR ResponsibleUserId IS NOT NULL`; `Status NOT IN ('AWAITING_VERIFICATION','DONE') OR LastFixedBy IS NOT NULL`; `Status <> 'DONE' OR (VerifiedBy IS NOT NULL AND VerifiedAt IS NOT NULL)`; `Status NOT IN ('CLOSED','CANCELLED') OR (ClosedAt IS NOT NULL AND CloseNote IS NOT NULL)`

### `hdo.DefectAction` <sub>log</sub>
Nhật ký xử lý lỗi (phân công, bắt đầu, sửa, nghiệm thu, đóng…) – chỉ ghi thêm. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| DefectId | bigint |  |  | → `hdo.Defect` |
| SeqNo | smallint |  |  |  |
| ActionType | nvarchar(30) |  |  | CREATE · ASSIGN · START · FIX · VERIFY_PASS · VERIFY_FAIL · HOLD · RESUME · CLOSE · CANCEL |
| FromStatus | nvarchar(50) | ✓ |  |  |
| ToStatus | nvarchar(50) |  |  |  |
| Note | nvarchar(2000) | ✓ |  |  |
| PerformedBy | bigint |  |  | → `core.AppUser` |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |

**Unique:** (DefectId, SeqNo)

### `hdo.Photo` <sub>log</sub>
Ảnh hiện trường gắn với kết quả kiểm tra, lỗi hoặc bước xử lý lỗi (tệp ở doc, bất biến) – chỉ ghi thêm. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| EntityType | nvarchar(30) |  |  | INSPECTION_RESULT · DEFECT · DEFECT_ACTION |
| EntityId | bigint |  |  |  |
| DocumentId | bigint |  |  | → `doc.Document` |
| Phase | nvarchar(30) |  |  | BEFORE · AFTER · EVIDENCE |
| Caption | nvarchar(500) | ✓ |  |  |
| CreatedBy | bigint |  |  | → `core.AppUser` |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |

## `pay` – Tiền vào (lát cắt 1): phiếu thu lập – xác nhận hai người; số đã phân bổ chỉ đổi qua thủ tục CSDL (đợt E3)

### `pay.ReceiptVoucher` <sub>biz</sub>
Phiếu thu tiền khách hàng (chuyển khoản, tiền mặt, POS): người lập ≠ người xác nhận; chỉ phiếu CONFIRMED được phân bổ (col.usp_AllocateReceipt). Chưa hạch toán sổ cái (E5). RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| ReceiptNo | nvarchar(50) |  |  |  |
| TransactionId | bigint | ✓ |  | → `sal.Transaction` |
| ProjectId | bigint | ✓ |  | → `prj.Project` |
| PayerCustomerId | bigint | ✓ |  | → `crm.Customer` |
| ReceiptChannel | nvarchar(30) |  |  | BANK_TRANSFER · VIRTUAL_ACCOUNT · CASH · POS · LOAN_DISBURSEMENT · OFFSET · OTHER |
| ReceivedDate | date |  |  |  |
| Amount | decimal(19,4) |  |  |  |
| AllocatedAmount | decimal(19,4) |  | 0 |  |
| CurrencyCode | nvarchar(3) |  | 'VND' |  |
| BankReference | nvarchar(100) | ✓ |  |  |
| Description | nvarchar(500) | ✓ |  |  |
| EvidenceDocumentId | bigint | ✓ |  | → `doc.Document` |
| Status | nvarchar(30) |  | 'PENDING_CONFIRMATION' | PENDING_CONFIRMATION · CONFIRMED · CANCELLED |
| ConfirmedBy | bigint | ✓ |  | → `core.AppUser` |
| ConfirmedAt | datetime2(3) | ✓ |  |  |
| CancelReason | nvarchar(1000) | ✓ |  |  |
| CashAccountId | bigint | ✓ |  | → `fin.CashAccount` |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, ReceiptNo); (TenantId, ReceiptChannel, BankReference) WHERE BankReference IS NOT NULL AND Status <> 'CANCELLED' AND IsDeleted = 0

**Check:** `Amount > 0`; `AllocatedAmount >= 0`; `AllocatedAmount <= Amount`; `CurrencyCode = 'VND'`; `ConfirmedBy IS NULL OR ConfirmedBy <> CreatedBy`; `Status <> 'CONFIRMED' OR (ConfirmedBy IS NOT NULL AND ConfirmedAt IS NOT NULL)`; `Status <> 'CANCELLED' OR (CancelReason IS NOT NULL AND AllocatedAmount = 0)`; `Status = 'CONFIRMED' OR AllocatedAmount = 0`; `ReceiptChannel <> 'BANK_TRANSFER' OR BankReference IS NOT NULL`

## `col` – Thu tiền (lát cắt 1): lịch thanh toán của giao dịch, đợt, phân bổ phiếu thu vào đợt – bắt đầu từ đợt đặt cọc (đợt E3)

### `col.PaymentSchedule` <sub>biz</sub>
Lịch thanh toán của giao dịch (một lịch hiện hành). Lịch đặt cọc có trước HĐ (ContractId NULL), được thay bằng lịch HĐ khi ký (E3 lát sau). RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| ScheduleNo | nvarchar(50) |  |  |  |
| TransactionId | bigint |  |  | → `sal.Transaction` |
| ProjectId | bigint |  |  | → `prj.Project` |
| SubdivisionId | bigint |  |  | → `prj.Subdivision` |
| SalesUserId | bigint |  |  | → `core.AppUser` |
| ContractId | bigint | ✓ |  |  |
| ScheduleKind | nvarchar(30) |  |  | DEPOSIT · CONTRACT |
| VersionNo | int |  | 1 |  |
| IsCurrent | bit |  | 1 |  |
| TotalAmount | decimal(19,4) |  |  |  |
| Status | nvarchar(30) |  | 'ACTIVE' | DRAFT · ACTIVE · SUPERSEDED · CLOSED |
| CloseReason | nvarchar(1000) | ✓ |  |  |
| ClosedAt | datetime2(3) | ✓ |  |  |
| PaymentPlanTemplateId | bigint | ✓ |  |  |
| PaymentMethodName | nvarchar(255) | ✓ |  |  |
| PenaltyPolicyId | bigint | ✓ |  | → `col.PenaltyPolicy` |
| PenaltyPolicyVersionNo | int | ✓ |  |  |
| AmendedFromScheduleId | bigint | ✓ |  | → `col.PaymentSchedule` |
| AmendmentEffectiveDate | date | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, ScheduleNo); (TransactionId) WHERE IsCurrent = 1 AND IsDeleted = 0

**Check:** `TotalAmount > 0`; `VersionNo >= 1`; `Status NOT IN ('CLOSED','SUPERSEDED') OR (IsCurrent = 0 AND CloseReason IS NOT NULL)`; `(PenaltyPolicyId IS NULL AND PenaltyPolicyVersionNo IS NULL) OR (PenaltyPolicyId IS NOT NULL AND PenaltyPolicyVersionNo >= 1)`; `ScheduleKind <> 'CONTRACT' OR ContractId IS NOT NULL`; `(AmendedFromScheduleId IS NULL AND AmendmentEffectiveDate IS NULL) OR (AmendedFromScheduleId IS NOT NULL AND AmendmentEffectiveDate IS NOT NULL)`

### `col.Installment` <sub>biz</sub>
Đợt phải thu. Số đã thu (AmountPaid) chỉ đổi qua col.usp_AllocateReceipt; đợt DEPOSIT sinh từ sal.Deposit. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| ScheduleId | bigint |  |  | → `col.PaymentSchedule` |
| TransactionId | bigint |  |  | → `sal.Transaction` |
| ProjectId | bigint |  |  | → `prj.Project` |
| SeqNo | smallint |  |  |  |
| InstallmentName | nvarchar(255) |  |  |  |
| Component | nvarchar(30) |  |  | DEPOSIT · PRINCIPAL · MAINTENANCE_FEE · CERTIFICATE_FEE · LATE_INTEREST · OTHER |
| TriggerType | nvarchar(30) |  |  | ON_SIGNING · DAYS_AFTER_SIGNING · FIXED_DATE · MILESTONE · ON_HANDOVER · ON_CERTIFICATE · ON_DEPOSIT · MANUAL |
| MilestoneCode | nvarchar(50) | ✓ |  |  |
| SourceDepositId | bigint | ✓ |  | → `sal.Deposit` |
| DueDate | date | ✓ |  |  |
| GraceDays | smallint |  | 0 |  |
| AmountDue | decimal(19,4) |  |  |  |
| PrincipalExVat | decimal(19,4) |  | 0 |  |
| VatAmount | decimal(19,4) |  | 0 |  |
| AmountPaid | decimal(19,4) |  | 0 |  |
| AmountWaived | decimal(19,4) |  | 0 |  |
| Status | nvarchar(30) |  | 'NOT_DUE' | NOT_DUE · DUE · PARTIALLY_PAID · PAID · OVERDUE · WAIVED · CANCELLED · SUPERSEDED |
| PaidAt | datetime2(3) | ✓ |  |  |
| ReminderSentAt | datetime2(3) | ✓ |  |  |
| DueTermText | nvarchar(500) | ✓ |  |  |
| SupersededOn | date | ✓ |  |  |
| PenaltyScheduleId | bigint | ✓ |  | → `col.PaymentSchedule` |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (ScheduleId, SeqNo)

**Check:** `AmountDue > 0`; `AmountPaid >= 0`; `AmountWaived >= 0`; `AmountPaid + AmountWaived <= AmountDue`; `GraceDays >= 0`; `Component <> 'DEPOSIT' OR (SourceDepositId IS NOT NULL AND TriggerType = 'ON_DEPOSIT')`; `Status <> 'PAID' OR AmountPaid + AmountWaived = AmountDue`; `Status <> 'SUPERSEDED' OR SupersededOn IS NOT NULL`

### `col.InstallmentAllocation` <sub>biz</sub>
Phân bổ một phần phiếu thu vào một đợt (chỉ ghi thêm; đảo bằng dòng âm ReversalOfId, mỗi dòng đảo một lần). Cách phân bổ: đợt cọc duy nhất, theo quy tắc COL_ALLOCATION_ORDER (phiên bản ghi lại), tay. Chỉ ghi qua col.usp_AllocateReceipt / col.usp_ReverseAllocation. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| ReceiptVoucherId | bigint |  |  | → `pay.ReceiptVoucher` |
| InstallmentId | bigint |  |  | → `col.Installment` |
| TransactionId | bigint |  |  | → `sal.Transaction` |
| ProjectId | bigint |  |  | → `prj.Project` |
| Amount | decimal(19,4) |  |  |  |
| AllocatedAt | datetime2(3) |  |  |  |
| ReversalOfId | bigint | ✓ |  | → `col.InstallmentAllocation` |
| Method | nvarchar(30) |  | 'MANUAL' | DEPOSIT_SINGLE · RULE · MANUAL · REVERSAL |
| RuleVersionId | bigint | ✓ |  | → `core.BusinessRuleVersion` |
| Note | nvarchar(1000) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (ReversalOfId) WHERE ReversalOfId IS NOT NULL

**Check:** `Amount <> 0`; `(ReversalOfId IS NULL AND Amount > 0) OR (ReversalOfId IS NOT NULL AND Amount < 0)`; `(Method = 'REVERSAL' AND ReversalOfId IS NOT NULL) OR (Method <> 'REVERSAL' AND ReversalOfId IS NULL)`; `Method <> 'REVERSAL' OR Note IS NOT NULL`; `Method <> 'RULE' OR RuleVersionId IS NOT NULL`

### `col.PenaltyPolicy` <sub>biz</sub>
Chính sách phạt chậm thanh toán theo pháp nhân / dự án, có phiên bản và hiệu lực; duyệt qua workflow LATE_PENALTY_POLICY, người lập ≠ người duyệt. Cơ sở: gốc quá hạn của đợt; không tính lãi chồng lãi. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| ProjectId | bigint | ✓ |  | → `prj.Project` |
| PolicyName | nvarchar(200) |  |  |  |
| VersionNo | int |  |  |  |
| RateType | nvarchar(30) |  |  | PCT_PER_DAY · PCT_PER_YEAR_ACT365 · FIXED_PER_DAY · NONE |
| RatePct | decimal(9,4) | ✓ |  |  |
| FixedAmountPerDay | decimal(19,4) | ✓ |  |  |
| ContractPenaltyPct | decimal(9,4) | ✓ |  |  |
| GraceDays | smallint |  | 0 |  |
| GraceSource | nvarchar(30) |  | 'POLICY' | POLICY · INSTALLMENT |
| StartRule | nvarchar(30) |  |  | AFTER_DUE · AFTER_GRACE |
| CapBasis | nvarchar(30) |  | 'NONE' | NONE · PCT_OF_OVERDUE · PCT_OF_CONTRACT_VALUE |
| CapPct | decimal(9,4) | ✓ |  |  |
| Components | nvarchar(200) |  | 'PRINCIPAL' |  |
| ContractTemplateCode | nvarchar(50) | ✓ |  |  |
| ClauseReference | nvarchar(500) | ✓ |  |  |
| LegalReference | nvarchar(500) | ✓ |  |  |
| EffectiveFrom | date |  |  |  |
| EffectiveTo | date | ✓ |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · PENDING_APPROVAL · APPROVED · REJECTED · RETIRED |
| SubmittedBy | bigint | ✓ |  |  |
| SubmittedAt | datetime2(3) | ✓ |  |  |
| ApprovedBy | bigint | ✓ |  | → `core.AppUser` |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| Note | nvarchar(1000) | ✓ |  |  |
| SelfApproved | bit |  | 0 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, LegalEntityId, ProjectId, VersionNo)

**Check:** `VersionNo >= 1`; `EffectiveTo IS NULL OR EffectiveTo >= EffectiveFrom`; `GraceDays BETWEEN 0 AND 365`; `(RateType = 'FIXED_PER_DAY' AND FixedAmountPerDay > 0 AND RatePct IS NULL) OR (RateType = 'NONE' AND RatePct IS NULL AND FixedAmountPerDay IS NULL AND ContractPenaltyPct IS NOT NULL) OR (RateType NOT IN ('FIXED_PER_DAY','NONE') AND RatePct > 0 AND FixedAmountPerDay IS NULL)`; `ContractPenaltyPct IS NULL OR (ContractPenaltyPct > 0 AND ContractPenaltyPct <= 100)`; `(CapBasis = 'NONE' AND CapPct IS NULL) OR (CapBasis <> 'NONE' AND CapPct > 0 AND CapPct <= 100)`; `Components NOT LIKE '%LATE_INTEREST%'`; `ApprovedBy IS NULL OR ApprovedBy <> CreatedBy OR SelfApproved = 1`; `Status <> 'APPROVED' OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL)`

### `col.PenaltyNotice` <sub>biz</sub>
Thông báo phạt chậm thanh toán của một giao dịch cho một kỳ (đến ngày PeriodTo), lập khi người dùng chạy Lập thông báo phạt: NHÁP → DUYỆT (người khác) → PHÁT HÀNH cho khách; miễn phạt có lý do và người duyệt khác. Không đổi công nợ, không bút toán. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| NoticeNo | nvarchar(50) |  |  |  |
| TransactionId | bigint |  |  | → `sal.Transaction` |
| ProjectId | bigint |  |  | → `prj.Project` |
| PeriodTo | date |  |  |  |
| TotalAmount | decimal(19,4) |  |  |  |
| LineCount | int |  |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · APPROVED · ISSUED · WAIVE_PENDING · WAIVED · CANCELLED |
| ApprovedBy | bigint | ✓ |  | → `core.AppUser` |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| IssuedBy | bigint | ✓ |  | → `core.AppUser` |
| IssuedAt | datetime2(3) | ✓ |  |  |
| WaiveFromStatus | nvarchar(50) | ✓ |  |  |
| WaiveRequestedBy | bigint | ✓ |  | → `core.AppUser` |
| WaiveRequestedAt | datetime2(3) | ✓ |  |  |
| WaiveReason | nvarchar(1000) | ✓ |  |  |
| WaiveApprovedBy | bigint | ✓ |  | → `core.AppUser` |
| WaiveApprovedAt | datetime2(3) | ✓ |  |  |
| CancelReason | nvarchar(1000) | ✓ |  |  |
| WaiveRequestAmount | decimal(19,4) | ✓ |  |  |
| WaivedAmount | decimal(19,4) |  | 0 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, NoticeNo)

**Check:** `TotalAmount > 0`; `LineCount > 0`; `ApprovedBy IS NULL OR ApprovedBy <> CreatedBy`; `Status NOT IN ('APPROVED','ISSUED') OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL)`; `Status <> 'ISSUED' OR (IssuedBy IS NOT NULL AND IssuedAt IS NOT NULL)`; `Status <> 'WAIVE_PENDING' OR (WaiveRequestedBy IS NOT NULL AND WaiveReason IS NOT NULL AND WaiveFromStatus IS NOT NULL)`; `Status <> 'WAIVED' OR (WaiveApprovedBy IS NOT NULL AND WaiveApprovedAt IS NOT NULL AND WaiveReason IS NOT NULL)`; `WaiveApprovedBy IS NULL OR WaiveApprovedBy <> WaiveRequestedBy`; `Status <> 'CANCELLED' OR CancelReason IS NOT NULL`; `WaivedAmount >= 0 AND WaivedAmount <= TotalAmount`; `Status <> 'WAIVED' OR WaivedAmount = TotalAmount`; `Status <> 'WAIVE_PENDING' OR (WaiveRequestAmount > 0 AND WaivedAmount + WaiveRequestAmount <= TotalAmount)`

### `col.PenaltyNoticeLine` <sub>line</sub>
Dòng thông báo phạt: một đợt, kỳ tính (từ – đến), số ngày, gốc quá hạn cuối kỳ, lũy kế (đã áp trần), đã lập trước, số phạt kỳ này, chi tiết tính theo đoạn số dư. Bất biến. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| NoticeId | bigint |  |  | → `col.PenaltyNotice` |
| InstallmentId | bigint |  |  | → `col.Installment` |
| PolicyId | bigint |  |  | → `col.PenaltyPolicy` |
| PeriodFrom | date |  |  |  |
| PeriodTo | date |  |  |  |
| AccrualDays | int |  |  |  |
| OverdueAtPeriodEnd | decimal(19,4) |  |  |  |
| CumulativeAmount | decimal(19,4) |  |  |  |
| PreviouslyAssessed | decimal(19,4) |  |  |  |
| Amount | decimal(19,4) |  |  |  |
| CapApplied | bit |  | 0 |  |
| DetailJson | nvarchar(max) |  |  | JSON |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (NoticeId, InstallmentId)

**Check:** `Amount > 0`; `PeriodTo >= PeriodFrom`; `AccrualDays >= 0`; `PreviouslyAssessed >= 0`; `CumulativeAmount = PreviouslyAssessed + Amount`

## `rpt` – BI Report Studio (lát cắt 1): báo cáo tự thiết kế lưu lại trên bộ dữ liệu khai báo trong mã (view rpt.vw_*), chỉ đọc (ADR-073) (đợt E9)

### `rpt.SavedReport` <sub>ten</sub>
Báo cáo tự thiết kế đã lưu: bộ dữ liệu (mã trong danh mục code) + định nghĩa JSON đã kiểm tra theo danh sách cột cho phép. Chỉ người tạo sửa / xóa mềm; SHARED = mọi người có quyền của bộ dữ liệu xem được, chạy theo phạm vi của người xem. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ReportName | nvarchar(200) |  |  |  |
| Description | nvarchar(1000) | ✓ |  |  |
| DatasetCode | nvarchar(50) |  |  |  |
| DefinitionJson | nvarchar(max) |  |  | JSON |
| OwnerUserId | bigint |  |  | → `core.AppUser` |
| Visibility | nvarchar(30) |  | 'PRIVATE' | PRIVATE · SHARED |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, OwnerUserId, ReportName)

### `rpt.Dashboard` <sub>ten</sub>
Dashboard động do người dùng tự dựng: lưới widget trên bộ dữ liệu Report Studio. Chỉ người tạo sửa / xóa mềm; SHARED = mọi người có rpt.report.view xem được, mỗi widget chạy theo quyền và phạm vi của người xem. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| DashboardName | nvarchar(200) |  |  |  |
| Description | nvarchar(1000) | ✓ |  |  |
| OwnerUserId | bigint |  |  | → `core.AppUser` |
| Visibility | nvarchar(30) |  | 'PRIVATE' | PRIVATE · SHARED_TARGETED · SHARED_ALL |
| TemplateCode | nvarchar(50) | ✓ |  |  |
| SourceDashboardId | bigint | ✓ |  | → `rpt.Dashboard` |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, OwnerUserId, DashboardName)

### `rpt.DashboardWidget` <sub>line</sub>
Widget của dashboard động: nguồn là báo cáo đã lưu HOẶC định nghĩa truy vấn studio (đã kiểm tra theo danh mục), cấu hình hiển thị JSON đã kiểm tra, vị trí lưới 12 cột. Lưu thay cả bộ cùng dashboard. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| DashboardId | bigint |  |  | → `rpt.Dashboard` |
| Title | nvarchar(200) |  |  |  |
| WidgetType | nvarchar(30) |  |  | KPI · BAR · LINE · PIE · TABLE |
| SavedReportId | bigint | ✓ |  | → `rpt.SavedReport` |
| DatasetCode | nvarchar(50) | ✓ |  |  |
| DefinitionJson | nvarchar(max) | ✓ |  | JSON |
| VisualJson | nvarchar(max) |  |  | JSON |
| GridX | smallint |  |  |  |
| GridY | smallint |  |  |  |
| GridW | smallint |  |  |  |
| GridH | smallint |  |  |  |
| SortOrder | smallint |  |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (DashboardId, SortOrder)

**Check:** `(SavedReportId IS NOT NULL AND DatasetCode IS NULL AND DefinitionJson IS NULL) OR (SavedReportId IS NULL AND DatasetCode IS NOT NULL AND DefinitionJson IS NOT NULL)`; `GridX BETWEEN 0 AND 11`; `GridW BETWEEN 1 AND 12`; `GridX + GridW <= 12`; `GridY BETWEEN 0 AND 500`; `GridH BETWEEN 1 AND 12`; `SortOrder >= 0`

### `rpt.DashboardShare` <sub>line</sub>
Người / vai trò / phòng ban được xem một dashboard chia sẻ có chọn lọc (SHARED_TARGETED, ADR-096). Lưu thay cả bộ cùng dashboard; dữ liệu widget vẫn theo quyền người xem. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| DashboardId | bigint |  |  | → `rpt.Dashboard` |
| TargetType | nvarchar(30) |  |  | USER · ROLE · DEPARTMENT |
| TargetId | bigint |  |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (DashboardId, TargetType, TargetId)

### `rpt.DashboardHome` <sub>line</sub>
Dashboard động người dùng chọn làm trang chủ (một dòng mỗi người dùng). RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| UserId | bigint |  |  | → `core.AppUser` |
| DashboardId | bigint |  |  | → `rpt.Dashboard` |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, UserId)

### `rpt.ReportSchedule` <sub>ten</sub>
Lịch gửi định kỳ một báo cáo đã lưu qua email (ADR-078): hằng ngày / tuần / tháng vào một giờ (giờ VN), tệp CSV hoặc XLSX, người nhận là người dùng nội bộ – mỗi người nhận số liệu theo quyền và phạm vi của chính mình. Mỗi báo cáo tối đa một lịch; chỉ người tạo báo cáo đặt lịch. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| SavedReportId | bigint |  |  | → `rpt.SavedReport` |
| OwnerUserId | bigint |  |  | → `core.AppUser` |
| Frequency | nvarchar(30) |  |  | DAILY · WEEKLY · MONTHLY |
| DayOfWeek | smallint | ✓ |  |  |
| DayOfMonth | smallint | ✓ |  |  |
| SendHour | smallint |  |  |  |
| Format | nvarchar(30) |  | 'XLSX' | CSV · XLSX |
| RecipientsJson | nvarchar(max) |  |  | JSON |
| IsEnabled | bit |  | 1 |  |
| NextRunAt | datetime2(3) |  |  |  |
| LastRunAt | datetime2(3) | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (SavedReportId)

**Check:** `SendHour BETWEEN 0 AND 23`; `DayOfWeek IS NULL OR DayOfWeek BETWEEN 1 AND 7`; `DayOfMonth IS NULL OR DayOfMonth BETWEEN 1 AND 28`; `Frequency <> 'WEEKLY' OR DayOfWeek IS NOT NULL`; `Frequency <> 'MONTHLY' OR DayOfMonth IS NOT NULL`

### `rpt.TargetPlan` <sub>biz</sub>
Một phiên bản kế hoạch chỉ tiêu của pháp nhân (mã kế hoạch + số phiên bản, kỳ tháng / quý / năm). Lập – trình workflow TARGET_PLAN – duyệt (không phải người lập); duyệt phiên bản mới thì phiên bản đang hiệu lực cùng mã thành SUPERSEDED. RLS: tenant + pháp nhân.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| LegalEntityId | bigint |  |  | → `core.LegalEntity` |
| PlanCode | nvarchar(50) |  |  |  |
| VersionNo | smallint |  |  |  |
| Title | nvarchar(255) |  |  |  |
| PeriodType | nvarchar(30) |  |  | MONTH · QUARTER · YEAR |
| Note | nvarchar(2000) | ✓ |  |  |
| Status | nvarchar(30) |  | 'DRAFT' | DRAFT · PENDING_APPROVAL · APPROVED · SUPERSEDED · CANCELLED |
| SubmittedBy | bigint | ✓ |  | → `core.AppUser` |
| SubmittedAt | datetime2(3) | ✓ |  |  |
| ApprovedBy | bigint | ✓ |  | → `core.AppUser` |
| ApprovedAt | datetime2(3) | ✓ |  |  |
| StatusReason | nvarchar(1000) | ✓ |  |  |
| SelfApproved | bit |  | 0 |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, LegalEntityId, PlanCode, VersionNo); (TenantId, LegalEntityId, PlanCode) WHERE Status = 'APPROVED' AND IsDeleted = 0

**Check:** `VersionNo >= 1`; `Status NOT IN ('APPROVED','SUPERSEDED') OR (ApprovedBy IS NOT NULL AND ApprovedAt IS NOT NULL)`; `ApprovedBy IS NULL OR ApprovedBy <> CreatedBy OR SelfApproved = 1`; `Status <> 'CANCELLED' OR StatusReason IS NOT NULL`

### `rpt.TargetLine` <sub>line</sub>
Dòng chỉ tiêu: mã chỉ số trong từ điển (07), phạm vi (cả pháp nhân, dự án, tùy chọn phòng ban bán hàng / đại lý), kỳ (ngày đầu – ngày cuối, đúng loại kỳ của kế hoạch), giá trị. Chỉ đổi khi kế hoạch còn nháp. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| PlanId | bigint |  |  | → `rpt.TargetPlan` |
| MetricCode | nvarchar(50) |  |  |  |
| ProjectId | bigint | ✓ |  | → `prj.Project` |
| DepartmentId | bigint | ✓ |  | → `hr.Department` |
| AgencyPartnerId | bigint | ✓ |  | → `agy.AgencyPartner` |
| PeriodStart | date |  |  |  |
| PeriodEnd | date |  |  |  |
| TargetValue | decimal(19,4) |  |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| RowVersion | rowversion |  |  |  |

**Unique:** (PlanId, MetricCode, ProjectId, DepartmentId, AgencyPartnerId, PeriodStart)

**Check:** `PeriodEnd >= PeriodStart`; `TargetValue >= 0`; `DepartmentId IS NULL OR AgencyPartnerId IS NULL`

### `rpt.ReportDelivery` <sub>log</sub>
Nhật ký từng lần gửi báo cáo định kỳ cho từng người nhận (ADR-078): đã gửi / bỏ qua (thiếu quyền, không có email…) / chưa gửi (chưa cấu hình email) / lỗi; không lưu nội dung tệp. RLS: tenant.

| Cột | Kiểu | Null | Mặc định | Tham chiếu / Ràng buộc |
|---|---|---|---|---|
| Id | bigint identity | | | PK |
| TenantId | bigint |  |  | → `core.Tenant` |
| ScheduleId | bigint |  |  | → `rpt.ReportSchedule` |
| SavedReportId | bigint |  |  | → `rpt.SavedReport` |
| RunAt | datetime2(3) |  |  |  |
| IsManual | bit |  | 0 |  |
| RecipientUserId | bigint |  |  | → `core.AppUser` |
| Status | nvarchar(30) |  |  | SENT · SKIPPED · NOT_SENT · FAILED |
| Reason | nvarchar(100) | ✓ |  |  |
| Format | nvarchar(30) |  |  | CSV · XLSX |
| RowCount | int | ✓ |  |  |
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |

**Unique:** (ScheduleId, RunAt, RecipientUserId)
