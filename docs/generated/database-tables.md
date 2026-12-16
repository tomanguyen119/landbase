# LANDBASE – Danh mục bảng (tự sinh)

> Sinh từ `database/model/landbase.model.mjs`. Không sửa tay.

**Tổng quan:** 18 bảng · 58 khóa ngoại · 36 unique/index · 33 CHECK · 13 bảng có RLS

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
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Unique:** (TenantId, UserName); (TenantId, NormalizedEmail)

**Check:** `UserType NOT IN ('AGENCY','VENDOR') OR PartnerId IS NOT NULL`; `UserType <> 'CUSTOMER' OR CustomerId IS NOT NULL`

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
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Check:** `ValidTo IS NULL OR ValidFrom IS NULL OR ValidTo >= ValidFrom`

### `core.SigningAuthority` <sub>biz</sub>
Thẩm quyền ký chứng từ của pháp nhân. RLS: tenant + pháp nhân.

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
| CreatedAt | datetime2(3) |  | sysutcdatetime() |  |
| CreatedBy | bigint | ✓ |  | → `core.AppUser` |
| UpdatedAt | datetime2(3) | ✓ |  |  |
| UpdatedBy | bigint | ✓ |  | → `core.AppUser` |
| IsDeleted | bit |  | 0 |  |
| RowVersion | rowversion |  |  |  |

**Check:** `ValidTo IS NULL OR ValidTo >= ValidFrom`; `MaxAmount IS NULL OR MaxAmount > 0`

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
