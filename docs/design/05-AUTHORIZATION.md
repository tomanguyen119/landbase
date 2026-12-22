# 05 – Phân quyền, phạm vi dữ liệu & RLS

> Phase 2 – System Design · 16/12/2026 · Căn cứ: `SECURITY_ANALYSIS.md` §3–§5, ADR-002, `01-ARCHITECTURE.md` §5, `02-DATA-MODEL.md`
> (tên bảng/cột chuẩn). Nguồn tái sử dụng: ConBase `AuthorizationService.cs`, `Domain/Permissions.cs`, `Domain/Constants.cs`
> (`DataScopeTypes`), `V027__runtime_least_privilege.sql`, `ReportEngine.cs` (EXECUTE AS principal báo cáo).
> Khắc phục: SEC-01 (RLS), SEC-04 (phạm vi đa chiều), SEC-05 (che trường), SEC-07 (cache quyền phân tán).
> Mọi DDL trong tài liệu là **phác thảo thiết kế (design sketch)**: tên/chữ ký có thể đổi khi generator `landbase.model.mjs` sinh mã ở Phase 3.

## 1. Nguyên tắc & các lớp kiểm soát

| # | Lớp | Ở đâu | Từ chối trả về | Ghi chú |
|---|---|---|---|---|
| L1 | Xác thực + phiên | Middleware 3 (`01 §5`) | 401 | JWT + security stamp + `sec.UserSession` (kế thừa) |
| L2 | Cổng `UserType` | Middleware 4 `UserTypeGate` | 403 `AUTH_PORTAL_MISMATCH` | Mỗi loại người dùng chỉ gọi nhóm route của mình (§6) |
| L3 | Pháp nhân ngữ cảnh | Middleware 6 `LegalEntityContext` | 403 `AUTH_LEGAL_ENTITY_DENIED` | `X-Legal-Entity-Id` ∈ `core.UserLegalEntity` của người dùng, hoặc `ALL` |
| L4 | Quyền chức năng (RBAC) | `EnsurePermission(code)` trong service | 403 `AUTH_FORBIDDEN` | Không suy quyền từ token; nạp từ CSDL + cache (§3.6) |
| L5 | Phạm vi dữ liệu | `IScopeResolver` → predicate SQL | **404** `NOT_FOUND` | Ngoài phạm vi = không tồn tại (§3.7) |
| L6 | RLS CSDL | `SECURITY POLICY` trên `SESSION_CONTEXT` | (dòng biến mất / lỗi ghi) | Lớp phòng thủ thứ hai: tenant + pháp nhân (§4) |
| L7 | Chính sách trường | Serializer DTO, export, semantic, AI | Giá trị bị che | `PII`, `FINANCIAL_CONFIDENTIAL`, `PRICING_UNRELEASED`, `LEGAL_CONFIDENTIAL` (§5) |
| L8 | Step-up & SoD | Service + workflow + CHECK CSDL | 403 `AUTH_STEP_UP_REQUIRED` / 409 `SOD_VIOLATION` | §5.5, §9 |
| L9 | Audit | `IAuditService` + `core.AuditLog` (append-only, V027) | – | Ghi cả lần bị từ chối ở L4/L5/L8 cho thao tác nhạy cảm |

Nguyên tắc bắt buộc:
1. **Fail-closed**: thiếu dữ kiện (không có ScopeJson hợp lệ, chiều không neo được, Redis lỗi + CSDL lỗi, `SESSION_CONTEXT` rỗng) ⇒ từ chối / 0 dòng.
2. Quyền là **mã trong code**, module đăng ký qua `IModule.RegisterPermissions` và đồng bộ vào `core.Permission` khi khởi động (kế thừa `Permissions.All()`).
3. Không có luật "deny"; thu hẹp quyền bằng cách thu hẹp phạm vi phân công. SoD là kiểm tra riêng (§9).
4. **Quản trị tenant không mặc nhiên có quyền nghiệp vụ** (khác ConBase: `IsTenantAdmin` → toàn bộ `core.Permission`). Trong LandBase
   `IsTenantAdmin` chỉ ngầm có nhóm quyền `core.*`/`sec.*`/`wf.definition.*` (vai trò `SYSTEM_ADMIN`), không có `crm/sal/col/pay/ctr…`.
5. Quy ước mã quyền: `{schema}.{resource}.{action}` chữ thường, có thể có tài nguyên con (`sal.transaction.cancel.approve`,
   `crm.customer.pii.view`). `{schema}` = schema sở hữu dữ liệu (`02`), riêng cổng dùng tiền tố module cổng (`agy.portal.*`, `cs.portal.*`).

## 2. Công thức quyền hiệu lực

```
A(u)            = { a ∈ core.RoleAssignment | (a.UserId = u ∨ a.GroupId ∈ Groups(u)) ∧ ¬a.IsDeleted
                    ∧ (a.ValidFrom IS NULL ∨ a.ValidFrom ≤ TodayVn) ∧ (a.ValidTo IS NULL ∨ a.ValidTo ≥ TodayVn) }
A_p(u)          = { a ∈ A(u) | p ∈ Permissions(Role(a)) }
Perm(u, p)      ⇔ Active(u) ∧ Gate(UserType(u), p) ∧ A_p(u) ≠ ∅
LE_ctx(u)       = (Header = ALL ? UserLegalEntities(u) : {Header}) ∩ UserLegalEntities(u)
Access(u, p, e) ⇔ Perm(u, p) ∧ RLS(e) ∧ LegalEntity(e) ∈ LE_ctx(u)  ∧  ⋁_{a ∈ A_p(u)} Match(Scope(a), Anchors(e), u)
Match(S, x, u)  = ⋀_{d ∈ Dims(S)} Cond_d          (AND trong một phân công; OR giữa các phân công)
FieldVisible(u, f, e) ⇔ Class(f) = NONE ∨ Access(u, Unmask(f), e)
```

- `Active(u)`: `AppUser.Status = ACTIVE`, không khóa, không xóa; phiên hợp lệ.
- `Gate(t, p)`: permission được khai báo `AllowedUserTypes` (mặc định `INTERNAL`, `SYSTEM`); quyền cổng chỉ `AGENCY`/`CUSTOMER` (§6).
- **Agent AI chạy thay người dùng**: `Perm(agentRun, p) = Perm(agentIdentity, p) ∧ Perm(requester, p)`; phạm vi lấy giao của hai bên
  (kế thừa nguyên tắc ConBase "công cụ chạy với `ICurrentUser` của người hỏi"). Agent nền không có người yêu cầu chỉ dùng quyền của
  danh tính SYSTEM của nó (quyền tối thiểu, không bao giờ có `*.approve`, `*.confirm`, `crm.customer.pii.view`).
- `RLS(e)`: dòng nhìn thấy được dưới `SESSION_CONTEXT` hiện hành (§4) – độc lập với ứng dụng.

## 3. Phạm vi dữ liệu (ScopeJson) & Scope Resolver

### 3.1. Lược đồ `core.RoleAssignment.ScopeJson` (v1)

```json
{
  "$id": "landbase:scope:v1",
  "type": "object",
  "additionalProperties": false,
  "minProperties": 2,
  "required": ["v"],
  "properties": {
    "v":                { "const": 1 },
    "all":              { "const": true },
    "legalEntityIds":   { "$ref": "#/$defs/ids" },
    "projectIds":       { "$ref": "#/$defs/ids" },
    "subdivisionIds":   { "$ref": "#/$defs/ids" },
    "departmentIds":    { "$ref": "#/$defs/ids" },
    "salesChannels":    { "type": "array", "items": { "enum": ["DIRECT", "AGENCY"] }, "minItems": 1, "uniqueItems": true },
    "agencyPartnerIds": { "$ref": "#/$defs/ids" },
    "own":              { "const": true },
    "assignedProjects": { "const": true }
  },
  "$defs": { "ids": { "type": "array", "items": { "type": "integer", "minimum": 1 }, "minItems": 1, "maxItems": 500, "uniqueItems": true } }
}
```

Quy tắc ngữ nghĩa:

| Chiều | Điều kiện `Cond_d` trên thực thể `x` | Ghi chú |
|---|---|---|
| `all: true` | TRUE (toàn tenant, vẫn bị `LE_ctx` và RLS giới hạn) | **Không kết hợp** với khóa nào khác (validator từ chối). Thay `TENANT` của ConBase |
| `legalEntityIds` | `x.LegalEntityId ∈ S.legalEntityIds` | Còn bị giao với `LE_ctx(u)` |
| `projectIds` | `x.ProjectId ∈ S.projectIds` | |
| `subdivisionIds` | `x.SubdivisionId ∈ Descendants(S.subdivisionIds)` | Mở rộng cây `prj.Subdivision` lúc phân giải; phase dùng phân khu (không có `phaseIds` ở v1) |
| `departmentIds` | `x.Owner ∈ Users(Descendants(S.departmentIds))` | "Phạm vi nhóm": bản ghi do người trong phòng ban (và phòng con) phụ trách. Không thực thể E1–E3 nào có `DepartmentId` ⇒ neo qua người phụ trách |
| `salesChannels` | `x.SalesChannel ∈ S.salesChannels` | |
| `agencyPartnerIds` | `x.AgencyPartnerId ∈ S.agencyPartnerIds` | Bản ghi `DIRECT` (AgencyPartnerId NULL) không khớp |
| `own: true` | `x.Owner = u` | Owner do thực thể khai báo (SalesUserId, OwnerUserId, AssignedUserId, CreatedBy…) |
| `assignedProjects: true` | `x.ProjectId ∈ AssignedProjects(u)` | `prj.ProjectMember` hiệu lực hôm nay ∪ `prj.Project.ProjectDirectorUserId = u` |

- **AND trong một phân công, OR giữa các phân công** (của cùng permission). Danh sách trong một chiều là OR (IN).
- `{}` hoặc `{"v":1}` không hợp lệ (`minProperties: 2`) – không có "phạm vi rỗng = tất cả".
- Validator khi lưu: id tồn tại trong tenant; `projectIds`/`subdivisionIds` thuộc `legalEntityIds` nếu cùng có; người gán phải có phạm vi
  bao trùm phạm vi được gán (không cấp vượt quyền mình) – kiểm tra bằng `ScopeSet.IsSubsetOf`.
- Cột chỉ mục hóa (02 §2): `ScopeLegalEntityId` = phần tử duy nhất của `legalEntityIds` khi mảng có đúng 1 phần tử, ngược lại NULL; tương
  tự `ScopeProjectId`. Dùng cho truy vấn ngược "ai có quyền X trên dự án P" (tìm người duyệt workflow) – trường hợp nhiều phần tử dùng
  `OPENJSON(ScopeJson,'$.projectIds')` (bảng nhỏ). Generator sinh cột tính toán thay vì service ghi tay (đề xuất, §11).

### 3.2. Ví dụ

```jsonc
// 1. CEO / CFO tập đoàn – toàn tenant
{ "v": 1, "all": true }

// 2. Kế toán trưởng công ty dự án A (LE 10)
{ "v": 1, "legalEntityIds": [10] }

// 3. GĐ Kinh doanh phụ trách 2 dự án của LE 10
{ "v": 1, "legalEntityIds": [10], "projectIds": [101, 102] }

// 4. Trưởng nhóm Sale: giao dịch của nhóm mình (phòng 7 + phòng con) trong dự án 101
{ "v": 1, "projectIds": [101], "departmentIds": [7] }

// 5. Sale: chỉ bản ghi của mình trong dự án 101, kênh trực tiếp
{ "v": 1, "projectIds": [101], "own": true, "salesChannels": ["DIRECT"] }

// 6. Sale Admin phụ trách kênh đại lý: mọi giao dịch qua đại lý 501, 502 ở phân khu 3001 (gồm block con)
{ "v": 1, "subdivisionIds": [3001], "salesChannels": ["AGENCY"], "agencyPartnerIds": [501, 502] }

// 7. GĐ Dự án / Kỹ sư giám sát: dự án được phân công
{ "v": 1, "assignedProjects": true }
```

Người dùng có phân công (3) **và** (5) cho `sal.transaction.view` ⇒ thấy `(LE=10 ∧ Project∈{101,102}) ∨ (Project=101 ∧ Owner=u ∧ Channel=DIRECT)`.

### 3.3. Neo thực thể (anchor) do module đăng ký

Mỗi loại thực thể có dữ liệu theo phạm vi phải đăng ký **neo** cho các chiều; chiều không neo ⇒ phân công có ràng buộc chiều đó **không
cấp gì** cho loại thực thể này (fail-closed), trừ khi thực thể khai báo **thô hóa** (coarsen) tường minh, vd `Subdivision → Project`.

```csharp
public enum ScopeDimension { LegalEntity, Project, Subdivision, Department, SalesChannel, AgencyPartner, Owner, AssignedProject, Customer,
                             AssignedPartner /* chỉ phạm vi ngầm VENDOR (hdo) */ }

public abstract record AnchorExpr
{
    /// Cột của bảng gốc, {a} = alias. Vd Column("{a}.ProjectId").
    public sealed record Column(string Sql) : AnchorExpr;
    /// Biểu thức EXISTS trong CÙNG schema module; @ids là tham số JSON mảng id do resolver bơm vào.
    public sealed record Exists(string SqlTemplate) : AnchorExpr;
    /// Kế thừa phạm vi của thực thể cha (cùng module): {a}.FkColumn IN (SELECT p.Id FROM parent p WHERE <predicate cha>).
    public sealed record Inherit(string ParentEntityType, string FkColumn) : AnchorExpr;
}

public sealed record EntityScopeDescriptor(
    string EntityType,                 // "sal.Transaction"
    string TableSql,                   // "sal.[Transaction]"
    IReadOnlyDictionary<ScopeDimension, AnchorExpr> Anchors,
    IReadOnlyDictionary<ScopeDimension, ScopeDimension> Coarsen,   // vd {Subdivision: Project}
    string NotDeletedSql = "{a}.IsDeleted = 0");

public interface IScopeAnchorRegistry
{
    void Register(EntityScopeDescriptor d);          // gọi trong IModule.RegisterScopes; trùng EntityType => lỗi khởi động
    EntityScopeDescriptor Get(string entityType);
}
```

Đăng ký trong `SalesModule` (ví dụ):

```csharp
scopes.Register(new("sal.Transaction", "sal.[Transaction]", new Dictionary<ScopeDimension, AnchorExpr>
{
    [ScopeDimension.LegalEntity]     = new AnchorExpr.Column("{a}.LegalEntityId"),
    [ScopeDimension.Project]         = new AnchorExpr.Column("{a}.ProjectId"),
    [ScopeDimension.AssignedProject] = new AnchorExpr.Column("{a}.ProjectId"),
    [ScopeDimension.Subdivision]     = new AnchorExpr.Column("{a}.SubdivisionId"),
    [ScopeDimension.SalesChannel]    = new AnchorExpr.Column("{a}.SalesChannel"),
    [ScopeDimension.AgencyPartner]   = new AnchorExpr.Column("{a}.AgencyPartnerId"),
    [ScopeDimension.Owner]           = new AnchorExpr.Column("{a}.SalesUserId"),
    [ScopeDimension.Department]      = new AnchorExpr.Column("{a}.SalesUserId"),      // Users(dept) so với SalesUserId
    [ScopeDimension.Customer]        = new AnchorExpr.Exists(
        "EXISTS (SELECT 1 FROM sal.TransactionParty tp WHERE tp.TransactionId = {a}.Id AND tp.ValidTo IS NULL AND tp.CustomerId = @__me_customer)"),
}, Coarsen: new Dictionary<ScopeDimension, ScopeDimension>()));

scopes.Register(new("sal.Hold", "sal.Hold", new Dictionary<ScopeDimension, AnchorExpr>
{
    [ScopeDimension.LegalEntity] = new AnchorExpr.Column("{a}.LegalEntityId"),
    // mọi chiều còn lại kế thừa giao dịch
    [ScopeDimension.Project] = new AnchorExpr.Inherit("sal.Transaction", "TransactionId"),
    /* … tương tự cho Subdivision, SalesChannel, AgencyPartner, Owner, Department, Customer */
}, new Dictionary<ScopeDimension, ScopeDimension>()));
```

Bảng neo E1–E3 (bắt buộc đăng ký trước khi module lên production; architecture test §10 kiểm tra mọi bảng `biz` có descriptor):

| Thực thể | LegalEntity | Project | Subdivision | SalesChannel / Agency | Owner (own, department) | Customer (cổng) | Coarsen |
|---|---|---|---|---|---|---|---|
| `prj.Project` | LegalEntityId | Id | – | – | ProjectDirectorUserId | – | Subdivision→Project |
| `prj.Subdivision`, `prj.Milestone` | LegalEntityId | ProjectId | Id / SubdivisionId | – | – | – | Milestone: Subdivision NULL ⇒ khớp mọi phân khu của dự án |
| `lgl.LegalDocument`, `lgl.SalesGate*` | LegalEntityId | ProjectId (Gate: qua Subdivision) | SubdivisionId | – | CreatedBy / PreparedBy | – | |
| `prop.Property` | LegalEntityId | ProjectId | SubdivisionId | Agency: qua `agy.DistributionAllocation` (E4, §6.2) | – | – | |
| `prop.PriceList*`, `prop.SalesPolicy`, `prop.PaymentPlanTemplate` | LegalEntityId | ProjectId | PriceList.SubdivisionId (NULL ⇒ cả dự án) | – | CreatedBy | – | Subdivision→Project cho Policy/Template |
| `crm.Customer` (`ten`) | EXISTS `crm.CustomerEntityLink` | EXISTS `crm.CustomerProjectLink` (**đề xuất bổ sung**, §11) | – | Agency: OwnerAgencyPartnerId | OwnerUserId ∨ EXISTS Opportunity.OwnerUserId ∨ EXISTS Lead.AssignedUserId | Id = @__me_customer | Subdivision→Project |
| `crm.Lead` | LegalEntityId | ProjectId (NULL ⇒ chỉ khớp phân công không ràng buộc dự án) | – | Agency: AgencyPartnerId | AssignedUserId | – | Subdivision→Project |
| `crm.Opportunity` | LegalEntityId | ProjectId | – | Agency: AgencyPartnerId | OwnerUserId | – | Subdivision→Project |
| `crm.Activity` | LegalEntityId | Inherit Opportunity/Lead | – | – | OwnerUserId | – | |
| `sal.Transaction` | LegalEntityId | ProjectId | SubdivisionId | SalesChannel / AgencyPartnerId | SalesUserId | TransactionParty hiện hành | – |
| `sal.Hold/Quotation/Deposit/Cancellation/ContractTransfer` | LegalEntityId | Inherit Transaction (Quotation: ProjectId trực tiếp khi TransactionId NULL) | Inherit | Inherit | Inherit | Inherit | |
| `sal.UnitSwap` | LegalEntityId | Inherit `FromTransactionId` **và** `ToTransactionId` (phải trong phạm vi cả hai) | Inherit | Inherit | Inherit | – | |
| `ctr.Contract` | LegalEntityId | ProjectId | Inherit Transaction (PURCHASE: không) | Inherit Transaction | CreatedBy ∨ Inherit SalesUserId | qua TransactionId, chỉ `Status ∈ {SIGNED, LIQUIDATED}` | |
| `col.PaymentSchedule`, `col.Installment` (qua Schedule), `col.VirtualAccount`, `col.Waiver`, `col.DunningAction`, `col.LateInterestAccrual` | LegalEntityId (Installment: qua cha) | Inherit Transaction | Inherit | Inherit | Inherit | Inherit | |
| `pay.ReceiptVoucher` | LegalEntityId | Inherit TransactionId (NULL ⇒ chỉ khớp phân công không ràng buộc dự án: phiếu treo) | Inherit | Inherit | CreatedBy | PayerCustomerId | |

> Neo chéo schema (vd `ctr.Contract` kế thừa `sal.Transaction`) **không** được viết SQL tham chiếu `sal.*` trong module Contract (ADR-002).
> Cách làm: module Contract đăng ký descriptor với cột phi chuẩn hóa đã có trên `ctr.Contract` (`ProjectId`, `LegalEntityId`); các chiều
> Subdivision/SalesChannel/Agency/Owner được giải bằng `ISalesScopeContract.TransactionIdsInScope(permission)` – trả về **tập id** đã lọc
> (cache theo request) và resolver sinh `{a}.TransactionId IN (SELECT value FROM OPENJSON(@__s0_txn))`. Nếu tập > 5.000 id ⇒ dùng bảng tạm
> `#scope_ids` nạp bằng TVP. Tương tự cho `col`/`pay`. Đề xuất dài hạn: phi chuẩn hóa `SubdivisionId, SalesUserId, AgencyPartnerId` lên
> `ctr.Contract`, `col.PaymentSchedule` (§11).

### 3.4. Giao diện Scope Resolver

```csharp
public interface IScopeResolver
{
    /// Phân công hiệu lực cho permission, đã chuẩn hóa & mở rộng (dept→users, cây phân khu, dự án được phân công). 403 nếu rỗng.
    Task<ResolvedScope> ResolveAsync(string permission, CancellationToken ct = default);

    /// Predicate SQL tham số hóa cho một loại thực thể; alias do repository truyền.
    Task<ScopePredicate> PredicateAsync(string entityType, string permission, string alias, CancellationToken ct = default);

    /// 404 nếu thực thể không tồn tại HOẶC ngoài phạm vi (cùng thông điệp).
    Task EnsureInScopeAsync(string entityType, long id, string permission, CancellationToken ct = default);

    /// Lọc hàng loạt: trả về tập con id trong phạm vi (dùng cho bulk action, AI tool nhận danh sách id).
    Task<IReadOnlySet<long>> FilterInScopeAsync(string entityType, IReadOnlyCollection<long> ids, string permission, CancellationToken ct = default);

    /// Kiểm tra khi TẠO/ĐỔI neo (chưa có dòng trong CSDL): giá trị neo dự kiến có nằm trong phạm vi không – đánh giá trong bộ nhớ.
    Task EnsureCanPlaceAsync(string entityType, string permission, AnchorValues target, CancellationToken ct = default);
}

public sealed record ScopePredicate(string Sql, DynamicParameters Parameters, bool MatchesNothing, bool MatchesAllInContext);

public sealed record AnchorValues(long LegalEntityId, long? ProjectId = null, long? SubdivisionId = null, string? SalesChannel = null,
    long? AgencyPartnerId = null, long? OwnerUserId = null, long? CustomerId = null);

public sealed record ResolvedScope(string Permission, IReadOnlyList<long> ContextLegalEntityIds, IReadOnlyList<ScopeSet> Sets)
{
    public bool Allows(AnchorValues v, IReadOnlyDictionary<long, long> subdivisionToProject) => /* OR các Set, AND trong Set */ default;
}

public sealed record ScopeSet(long AssignmentId, bool All, IReadOnlyList<long>? LegalEntityIds, IReadOnlyList<long>? ProjectIds,
    IReadOnlyList<long>? SubdivisionIdsExpanded, IReadOnlyList<long>? DepartmentUserIds, IReadOnlyList<string>? SalesChannels,
    IReadOnlyList<long>? AgencyPartnerIds, bool Own, IReadOnlyList<long>? AssignedProjectIds);
```

Thuật toán `PredicateAsync(entityType, permission, alias)`:
1. `ResolveAsync(permission)` (cache §3.6). Không có phân công ⇒ `ForbiddenException` (403).
2. Lấy descriptor; với mỗi `ScopeSet`: nếu `All` ⇒ mệnh đề TRUE. Ngược lại, với mỗi chiều có ràng buộc: có neo ⇒ sinh điều kiện; không neo
   nhưng có `Coarsen` ⇒ đổi tập (vd SubdivisionIds → ProjectIds chứa chúng) rồi sinh; không neo, không coarsen ⇒ Set = FALSE (bỏ, ghi
   `authz.scope.unanchored` vào log chẩn đoán).
3. OR các Set còn lại. Không còn Set ⇒ `MatchesNothing = true` (repository trả rỗng, không chạy SQL).
4. Luôn AND thêm `{a}.LegalEntityId IN (@__ctx_le)` (với thực thể có neo LegalEntity) và `NotDeletedSql`.
5. Mọi tập id truyền bằng **một tham số JSON** (`nvarchar(max)`) + `OPENJSON` → số hình dạng SQL ít, kế hoạch truy vấn tái dùng được;
   không nối chuỗi giá trị vào SQL.

### 3.5. SQL sinh ra – ví dụ

Người dùng `u=55` có 3 phân công cho `sal.transaction.view`: A1 `{legalEntityIds:[10], projectIds:[101,102]}`, A2 `{subdivisionIds:[3001],
salesChannels:["AGENCY"], agencyPartnerIds:[501]}`, A3 `{projectIds:[101], departmentIds:[7]}` (phòng 7 + con có user 55, 56, 57);
header `X-Legal-Entity-Id: ALL`, `UserLegalEntities = {10, 11}`. Cây: phân khu 3001 có con 3002, 3003.

```sql
SELECT t.Id, t.TransactionNo, t.Status, t.ProjectId, t.PropertyId, t.SalesUserId
FROM sal.[Transaction] t
WHERE t.TenantId = @TenantId                                   -- vẫn viết tường minh (RLS là lớp thứ hai)
  AND t.IsDeleted = 0
  AND t.LegalEntityId IN (SELECT CAST([value] AS bigint) FROM OPENJSON(@__ctx_le))          -- [10,11]
  AND (
        ( t.LegalEntityId IN (SELECT CAST([value] AS bigint) FROM OPENJSON(@__s0_le))        -- A1: [10]
      AND t.ProjectId     IN (SELECT CAST([value] AS bigint) FROM OPENJSON(@__s0_prj)) )     --     [101,102]
   OR ( t.SubdivisionId   IN (SELECT CAST([value] AS bigint) FROM OPENJSON(@__s1_sub))       -- A2: [3001,3002,3003]
      AND t.SalesChannel  IN (SELECT [value] FROM OPENJSON(@__s1_ch))                          --     ["AGENCY"]
      AND t.AgencyPartnerId IN (SELECT CAST([value] AS bigint) FROM OPENJSON(@__s1_agy)) )    --     [501]
   OR ( t.ProjectId       IN (SELECT CAST([value] AS bigint) FROM OPENJSON(@__s2_prj))       -- A3: [101]
      AND t.SalesUserId   IN (SELECT CAST([value] AS bigint) FROM OPENJSON(@__s2_dept)) )    --     [55,56,57]
  )
ORDER BY t.StatusChangedAt DESC
OFFSET @Skip ROWS FETCH NEXT @Take ROWS ONLY;
```

`EnsureInScopeAsync("sal.Transaction", 9001, "sal.transaction.cancel")`:

```sql
SELECT CASE WHEN EXISTS (SELECT 1 FROM sal.[Transaction] t WHERE t.Id = @Id AND t.TenantId = @TenantId AND <predicate như trên>)
            THEN 1 ELSE 0 END;
-- 0 ⇒ NotFoundException("Giao dịch", 9001) – không phân biệt "không có" và "không được thấy".
```

Lệnh ghi dùng cùng predicate trong `WHERE` của `UPDATE` (kèm `RowVersion`): 0 dòng ⇒ đọc lại không predicate **chỉ** để phân biệt 409
`CONCURRENCY_CONFLICT` (dòng tồn tại, trong phạm vi, RowVersion lệch) với 404.

### 3.6. Cache & thu hồi (Redis – khắc phục SEC-07)

| Khóa Redis | Nội dung | TTL |
|---|---|---|
| `lb:authz:tv:{tid}` | Phiên bản quyền của tenant (INCR) | – |
| `lb:authz:uv:{tid}:{uid}` | Phiên bản quyền của người dùng (INCR) | – |
| `lb:authz:grants:{tid}:{uid}:{tv}:{uv}:{yyyyMMdd}` | Danh sách `(PermissionCode, AssignmentId, ScopeJson)` đã kiểm tra hợp lệ | 300 s |
| `lb:authz:dir:{tid}:{dv}` | Thư mục mở rộng: phòng ban→user (đệ quy), cây phân khu, phân khu→dự án, dự án được phân công theo user | 300 s |
| `lb:authz:resolved:{tid}:{uid}:{tv}:{uv}:{dv}:{perm}:{leCtx}` | `ResolvedScope` đã mở rộng | 120 s |

- Bộ nhớ trong tiến trình (L1, `IMemoryCache`) 15 s trước Redis. Ngày trong khóa ⇒ `ValidFrom/ValidTo` có hiệu lực từ 00:00 giờ VN.
- **Thu hồi**: service thay đổi dữ liệu quyền gọi `IAuthzInvalidator` **sau commit** (qua outbox nội bộ để không mất khi lỗi):
  `INCR` khóa phiên bản + `PUBLISH lb:authz:inval {tid, uid?, kind}` ⇒ mọi instance xóa L1. Nguồn kích hoạt:

| Sự kiện | Phạm vi INCR |
|---|---|
| `RoleAssignment` thêm/sửa/xóa; `UserGroupMember` đổi | `uv` của user (hoặc mọi user của nhóm) |
| `Role`/`RolePermission` đổi; đồng bộ `core.Permission` khi khởi động | `tv` |
| `AppUser` khóa/đổi `UserType`/`PartnerId`/`CustomerId`/`DepartmentId`; `UserLegalEntity` đổi | `uv` (+ thu hồi phiên qua security stamp) |
| `prj.ProjectMember`, `Project.ProjectDirectorUserId`, `prj.Subdivision` (cây), `core.Department` (cây/thành viên) | `dv` (directory version) |
| `agy.DistributionAllocation` đổi (E4) | `dv` |

- **Redis không sẵn sàng**: đọc thẳng CSDL, L1 TTL giảm còn 5 s, phát cảnh báo; **không bao giờ** "cho qua khi lỗi".
- Kiểm tra quyền nhạy cảm (`risk = critical`, §7) **bỏ qua cache L1/L2 cho grants** – đọc CSDL mỗi lần (tần suất thấp).

### 3.7. Quy tắc 404 khi ngoài phạm vi

1. Có permission nhưng bản ghi ngoài phạm vi ⇒ **404 `NOT_FOUND`**, thông điệp và thời gian phản hồi như bản ghi không tồn tại.
2. Không có permission cho loại tài nguyên ⇒ 403 `AUTH_FORBIDDEN` (không tiết lộ gì về id cụ thể).
3. Thấy được (`*.view`) nhưng không được sửa ⇒ 403 cho hành động sửa.
4. Thao tác hàng loạt: nếu bất kỳ id nào ngoài phạm vi ⇒ 404 cho cả lô, **không liệt kê** id nào bị loại.
5. Tham chiếu gián tiếp trong body (vd `propertyId`, `customerId` khi tạo giao dịch) cũng kiểm tra phạm vi với permission đọc tương ứng ⇒ 404
   với `details.field` = tên trường (không lộ lý do).
6. Danh sách/tìm kiếm/đếm/autocomplete/xuất tệp/semantic/AI tool **dùng cùng predicate** – không có đường đọc "nhẹ" bỏ qua phạm vi.

## 4. Row-Level Security (RLS)

### 4.1. Khóa `SESSION_CONTEXT` (đặt cho mọi kết nối)

| Khóa | Kiểu | Giá trị | Đặt bởi |
|---|---|---|---|
| `TenantId` | bigint | `me.TenantId` | `DbConnectionFactory` ngay sau `Open()` |
| `LegalEntityIds` | nvarchar(4000) | Danh sách **phân tách bằng dấu phẩy, không khoảng trắng**, đã sắp xếp: `LE_ctx(u)` (§2). Tối đa ~400 id | như trên |
| `UserId` | bigint | `me.UserId` (agent: id danh tính agent) | như trên |
| `IsSystem` | bit | 1 chỉ với tác vụ hạ tầng liên tenant của Worker (§4.4); API **luôn** 0 | như trên |
| `CorrelationId` | nvarchar(64) | traceId – để audit/trigger log | như trên |

```sql
-- Phác thảo: một batch duy nhất trước mọi lệnh của unit of work
EXEC sys.sp_set_session_context @key = N'TenantId',       @value = @TenantId,       @read_only = 1;
EXEC sys.sp_set_session_context @key = N'LegalEntityIds', @value = @LegalEntityIds, @read_only = 1;   -- vd N'10,11'
EXEC sys.sp_set_session_context @key = N'UserId',         @value = @UserId,         @read_only = 1;
EXEC sys.sp_set_session_context @key = N'IsSystem',       @value = @IsSystem,       @read_only = 1;
EXEC sys.sp_set_session_context @key = N'CorrelationId',  @value = @CorrelationId,  @read_only = 1;
```

- `@read_only = 1`: mã chạy sau trong cùng phiên (kể cả SQL bị chèn) không đổi được ngữ cảnh. Kết nối pool được `sp_reset_connection` xóa
  ngữ cảnh khi trả về pool – **test bắt buộc** xác nhận (§4.7, T-RLS-05); nếu ngữ cảnh rỗng thì predicate trả 0 dòng (fail-closed).
- Chọn chuỗi phân tách (không dùng JSON) vì `STRING_SPLIT` rẻ hơn `OPENJSON` trong predicate được gọi cho từng dòng; JSON chỉ dùng cho
  tham số Scope Resolver (§3.5).
- Một request = một `UnitOfWork` = một kết nối; không chia sẻ kết nối giữa người dùng. Đổi `X-Legal-Entity-Id` = request mới.

### 4.2. Hàm predicate (inline TVF, schema `sec`)

```sql
-- PHÁC THẢO THIẾT KẾ – Phase 3 sinh từ landbase.model.mjs; kiểm chứng STRING_SPLIT/IS_ROLEMEMBER trong hàm SCHEMABINDING ở spike F5.
CREATE FUNCTION sec.fn_rls_tenant (@TenantId bigint)
RETURNS TABLE WITH SCHEMABINDING
AS RETURN
    SELECT 1 AS ok
    WHERE @TenantId = CAST(SESSION_CONTEXT(N'TenantId') AS bigint)
       OR ( CAST(SESSION_CONTEXT(N'IsSystem') AS bit) = 1
            AND IS_ROLEMEMBER(N'landbase_system') = 1
            AND (SESSION_CONTEXT(N'TenantId') IS NULL OR @TenantId = CAST(SESSION_CONTEXT(N'TenantId') AS bigint)) );
GO
CREATE FUNCTION sec.fn_rls_tenant_le (@TenantId bigint, @LegalEntityId bigint)
RETURNS TABLE WITH SCHEMABINDING
AS RETURN
    SELECT 1 AS ok
    WHERE ( @TenantId = CAST(SESSION_CONTEXT(N'TenantId') AS bigint)
            AND @LegalEntityId IN (SELECT CAST(s.value AS bigint)
                                   FROM STRING_SPLIT(CAST(SESSION_CONTEXT(N'LegalEntityIds') AS nvarchar(4000)), N',') s) )
       OR ( CAST(SESSION_CONTEXT(N'IsSystem') AS bit) = 1
            AND IS_ROLEMEMBER(N'landbase_system') = 1
            AND (SESSION_CONTEXT(N'TenantId') IS NULL OR @TenantId = CAST(SESSION_CONTEXT(N'TenantId') AS bigint)) );
GO
```

Hai điều kiện cho đường vượt hệ thống (`IsSystem = 1` **và** principal CSDL thuộc role `landbase_system`) ⇒ một lỗi ứng dụng ở API không
thể tự cấp quyền vượt vì login của API không thuộc role đó (§4.4).

### 4.3. Security policy

Mỗi schema một policy để migration của module tự thêm bảng của mình (generator sinh theo loại bảng ở `02 §1.2`):

```sql
-- PHÁC THẢO THIẾT KẾ
CREATE SECURITY POLICY sec.rls_sal
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON sal.[Transaction],
    ADD BLOCK  PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON sal.[Transaction] AFTER INSERT,
    ADD BLOCK  PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON sal.[Transaction] AFTER UPDATE,
    ADD FILTER PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON sal.Hold,
    ADD BLOCK  PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON sal.Hold AFTER INSERT,
    ADD BLOCK  PREDICATE sec.fn_rls_tenant_le(TenantId, LegalEntityId) ON sal.Hold AFTER UPDATE,
    -- line: chỉ tenant
    ADD FILTER PREDICATE sec.fn_rls_tenant(TenantId) ON sal.TransactionParty,
    ADD BLOCK  PREDICATE sec.fn_rls_tenant(TenantId) ON sal.TransactionParty AFTER INSERT,
    ADD BLOCK  PREDICATE sec.fn_rls_tenant(TenantId) ON sal.TransactionParty AFTER UPDATE
    -- … mọi bảng còn lại của schema sal
WITH (STATE = ON, SCHEMABINDING = ON);
GO
-- module sau thêm bảng: ALTER SECURITY POLICY sec.rls_sal ADD FILTER PREDICATE … ON sal.NewTable, ADD BLOCK PREDICATE …;
```

| Loại bảng (02 §1.2) | FILTER | BLOCK AFTER INSERT / AFTER UPDATE | Ghi chú |
|---|---|---|---|
| `biz` | `fn_rls_tenant_le` | `fn_rls_tenant_le` | Không cho chèn/chuyển dòng sang tenant/pháp nhân ngoài ngữ cảnh. BEFORE UPDATE/DELETE không cần: FILTER đã làm dòng vô hình với UPDATE/DELETE |
| `ten`, `line`, `log` | `fn_rls_tenant` | `fn_rls_tenant` | `log` còn bị DENY UPDATE/DELETE (V027) |
| `sys` | – | – | Danh mục toàn cục |
| Định danh: `core.AppUser`, `core.RefreshToken`, `sec.UserSession`, passkey/MFA | **Miễn trừ có danh sách** | – | Đăng nhập cần tìm user trước khi biết tenant. Chỉ repository trong `Platform.Identity` được truy vấn (architecture test §10) |
| `core.OutboxMessage`/`InboxMessage` | `fn_rls_tenant` | `fn_rls_tenant` | Dispatcher liên tenant chạy với `IsSystem` (§4.4) |

### 4.4. Tác vụ nền, actor hệ thống, agent

| Ngữ cảnh | Login CSDL | `TenantId` | `LegalEntityIds` | `IsSystem` |
|---|---|---|---|---|
| API (người dùng, agent chạy thay người dùng) | `landbase_api` (role `landbase_runtime`) | tenant của người dùng | `LE_ctx(u)` | 0 |
| Job nghiệp vụ theo tenant (hết hạn giữ chỗ, đến hạn đợt, lãi chậm trả, quét pháp lý) | `landbase_worker` | lặp từng tenant | **mọi** pháp nhân ACTIVE của tenant | 0 |
| Agent nền (UserType `SYSTEM`) | `landbase_worker` | tenant của agent | pháp nhân trong phân công của danh tính agent | 0 |
| Hạ tầng liên tenant: liệt kê tenant, outbox dispatcher, inbox dọn dẹp, Hangfire storage | `landbase_worker` (thành viên `landbase_system`) | NULL | NULL | 1 |
| Migration | `landbase_migrator` (db_owner, không sysadmin) | – | – | – (policy không áp cho db_owner? **Có áp**; migration dữ liệu phải đặt ngữ cảnh hoặc dùng `IsSystem`) |

- `UserType = SYSTEM` (danh tính agent/job trong `core.AppUser`) **khác** cờ phiên `IsSystem`. Agent không bao giờ có `IsSystem = 1`.
- Job nghiệp vụ ghi dữ liệu dưới `UserId` = danh tính job (`SYSTEM` user mỗi tenant, vd `job.sales-hold-expiry`) để audit truy được.
- Hangfire dùng schema riêng `hangfire` (không RLS); payload job chỉ chứa id, không chứa dữ liệu nghiệp vụ.

### 4.5. Tương tác với principal báo cáo (EXECUTE AS)

Kế thừa ConBase `ReportEngine`: truy vấn semantic/report chạy trên kết nối riêng với `EXECUTE AS USER = 'landbase_report_reader'`
(chỉ SELECT trên `rpt.vw_*`, V027 `GRANT IMPERSONATE`). Bổ sung cho LandBase:
1. Kết nối báo cáo **cũng đặt `SESSION_CONTEXT`** (TenantId, LegalEntityIds, UserId, IsSystem=0) **trước** `EXECUTE AS`; ngữ cảnh gắn với
   phiên nên vẫn còn sau khi đổi principal. RLS áp lên bảng gốc dù truy cập qua view (ownership chaining không bỏ qua RLS).
2. `IS_ROLEMEMBER('landbase_system')` dưới principal báo cáo luôn = 0 ⇒ báo cáo không bao giờ đi đường vượt.
3. Phân giải phạm vi (phòng ban→user, dự án được phân công) chạy **trước** bằng kết nối thường; kết quả truyền vào SQL báo cáo dạng tham số
   JSON (principal báo cáo không đọc được `prj.*`, `core.*` – giống ConBase).
4. Mỗi `rpt.DataSource` khai báo các cột neo (`TenantColumn`, `LegalEntityColumn` – đổi tên từ `CompanyColumn`, `ProjectColumn` và bổ sung
   `SubdivisionColumn`, `AgencyPartnerColumn`, `OwnerColumn`, `SalesChannelColumn`) ⇒ Scope Resolver sinh predicate trên view như một thực thể
   (`EntityType = "rpt.vw_Transaction"`, quyền = `RequiredPermission` của nguồn).
5. Phân phối báo cáo định kỳ (Worker) chạy với ngữ cảnh **của người nhận** (hoặc chủ báo cáo nếu gửi cùng một bản) – không chạy `IsSystem`.
6. Readable secondary (Always On) dùng cùng cơ chế; `SESSION_CONTEXT` hoạt động trên secondary.

### 4.6. Hiệu năng & giới hạn

- Hàm inline, không scalar UDF, không truy cập bảng ⇒ optimizer nhúng vào kế hoạch như một bộ lọc; chi phí chính là `STRING_SPLIT`
  (ước lượng cố định ~50 dòng) – chấp nhận được với ≤ 400 pháp nhân.
- Chỉ mục: mọi chỉ mục nóng (02 §12) bắt đầu bằng cột chọn lọc nghiệp vụ (ProjectId…) và RLS là residual predicate; bảng lớn
  (`prop.Property`, `sal.Transaction`, `col.Installment`, `pay.ReceiptVoucher`, `core.AuditLog`) thêm `TenantId, LegalEntityId` vào khóa
  hoặc INCLUDE để tránh key lookup chỉ để đánh giá predicate.
- Mục tiêu đo ở spike F5 (dữ liệu 200.000 SP / 50 pháp nhân – BQ-50): overhead RLS ≤ 10% p95 trên truy vấn giỏ hàng, danh sách giao
  dịch, job đến hạn; giữ chỗ cạnh tranh không tăng deadlock.
- **Giới hạn của RLS cần nhớ**: không tạo được indexed view trên bảng có security policy (dùng bảng tổng hợp do job ghi thay thế); kênh
  rò rỉ qua lỗi (side-channel chia cho 0) chỉ khai thác được khi chạy SQL tùy ý – hệ thống không cho phép SQL tự do (ADR-006);
  Change Tracking/CDC (nếu bật sau) bỏ qua RLS ⇒ chỉ cho principal tích hợp riêng.
- RLS **không** thay Scope Resolver: dự án/phân khu/kênh/đại lý/own vẫn ở ứng dụng (DATABASE_ANALYSIS §3.5).

### 4.7. Triển khai & kiểm thử RLS

1. Migration `V00x__sec_rls_functions.sql` tạo role `landbase_system`, hai hàm; mỗi migration schema tạo/ALTER policy của schema với
   `STATE = OFF` trên môi trường dev đầu tiên → bật `ON` khi bộ test xanh. Production luôn `ON` từ migration đầu.
2. Rollback: `ALTER SECURITY POLICY … WITH (STATE = OFF)` chỉ được chạy bởi migrator kèm phiếu sự cố; có cảnh báo giám sát khi
   `sys.security_policies.is_enabled = 0`.
3. Test (Testcontainers SQL Server, chạy trong CI):

| Mã | Kịch bản | Kỳ vọng |
|---|---|---|
| T-RLS-01 | Seed 2 tenant × 2 pháp nhân; kết nối với `TenantId=1, LegalEntityIds='10'`, `SELECT COUNT(*)` từng bảng `biz` | Chỉ thấy dòng (1,10) |
| T-RLS-02 | `INSERT` dòng `TenantId=2` hoặc `LegalEntityId=11` | Lỗi block predicate |
| T-RLS-03 | `UPDATE … SET LegalEntityId = 11` | Lỗi block AFTER UPDATE |
| T-RLS-04 | Không đặt ngữ cảnh | 0 dòng mọi bảng `biz/ten/line/log` |
| T-RLS-05 | Mở kết nối pool, đặt ngữ cảnh tenant 1, đóng; mở lại (cùng pool) không đặt | `SESSION_CONTEXT(N'TenantId') IS NULL`, 0 dòng |
| T-RLS-06 | `IsSystem=1` từ login `landbase_api` | Vẫn 0 dòng ngoài tenant (role check) |
| T-RLS-07 | Báo cáo dưới `EXECUTE AS landbase_report_reader` với ngữ cảnh LE 10 | View chỉ trả dòng LE 10 |
| T-RLS-08 | Quét `sys.tables` × `sys.security_predicates` | Mọi bảng `biz/ten/line/log` (trừ danh sách miễn trừ) có 1 FILTER + 2 BLOCK |
| T-RLS-09 | Benchmark spike F5 (§4.6) | Đạt ngưỡng hiệu năng |

## 5. Chính sách trường (field-level)

### 5.1. Phân loại

| Lớp | Ví dụ trường (02) | Quyền bỏ che | Step-up |
|---|---|---|---|
| `PII` – liên hệ | `crm.CustomerContactPoint.Value*` (PHONE, EMAIL, ZALO), `crm.Lead.Phone*/Email*` | `crm.customer.contact.view` | Không (audit lần mở) |
| `PII` – định danh | `crm.CustomerIdentity.IdNumber*`, `crm.Customer.DateOfBirthEnc`, `CustomerContactPoint` ADDRESS, `Customer.TaxCode` (cá nhân), ảnh CCCD (`doc.Document` gắn `CustomerIdentity`) | `crm.customer.pii.view` | **Có** |
| `FINANCIAL_CONFIDENTIAL` | `pay.BankAccount` số TK, `pay.BankConnection` (không bao giờ trả khóa), `prop.PriceListLine.LandValueDeductible`, `prop.PriceFactor.Coefficient`, `sal.SalesTarget.*`, giá vốn/biên lợi nhuận (E6), tỷ lệ hoa hồng (E4) | `rpt.sensitive.view` (báo cáo) / quyền module (`pay.bank.view`, `prop.pricelist.manage`) | Không |
| `PRICING_UNRELEASED` | `prop.PriceListVersion`/`PriceListLine` trạng thái ≠ `ACTIVE`; giá của SP `SalesStatus ∈ {NOT_RELEASED, READY_FOR_SALE}`; `prop.SalesPolicy` chưa tới `EffectiveFrom` hoặc chưa `APPROVED` | `prop.pricelist.unreleased.view` | Không |
| `LEGAL_CONFIDENTIAL` | `lgl.LegalDocument` có cờ mật (Summary, tệp), `doc.Document.Confidentiality = LEGAL_CONFIDENTIAL`, hồ sơ quỹ đất/đàm phán (E6) | `lgl.document.confidential.view` / `doc.document.confidential.view` | Không (tải tệp: có watermark) |

Khai báo trong code (nguồn duy nhất), đồng bộ ra catalog báo cáo:

```csharp
public sealed record CustomerIdentityDto(
    long Id, string IdType,
    [property: Classified(DataClass.PiiIdentity, Unmask = "crm.customer.pii.view", Masked = nameof(IdNumberMasked))] string? IdNumber,
    string IdNumberMasked, DateOnly? IssuedDate);
```

### 5.2. Hành vi che theo kênh

| Kênh | PII | FINANCIAL_CONFIDENTIAL | PRICING_UNRELEASED | LEGAL_CONFIDENTIAL |
|---|---|---|---|---|
| API DTO (danh sách) | Luôn bản che `*Masked` (kể cả người có quyền – danh sách không bao giờ giải mã hàng loạt) | `null` + `meta.maskedFields` | **Bản ghi bị loại** khỏi danh sách | Metadata (loại, số, ngày) hiện; `Summary`, tệp ẩn |
| API DTO (chi tiết) | Che; người có quyền gọi endpoint riêng `POST …/reveal` (audit; step-up với định danh) trả giá trị đầy đủ 1 lần, không cache phía client | `null` nếu thiếu quyền | 404 nếu thiếu quyền | Như danh sách |
| Xuất tệp (Excel/CSV) | Chỉ bản che; xuất có PII đầy đủ cần `crm.customer.export` + step-up + watermark người xuất + giới hạn dòng + audit | Cột bị bỏ nếu thiếu quyền | Không có trong nguồn xuất | Không xuất nội dung |
| Báo cáo / semantic (`rpt.DataSourceField.IsSensitive`) | View `rpt` **không chứa** cột `*Enc` (02 §11); chỉ trường che hoặc không có | `IsSensitive = 1` ⇒ cần `rpt.sensitive.view` (kế thừa ConBase; tenant chỉnh ở `rpt.FieldPolicy`) | View chỉ đọc giá `ACTIVE` | Không có trong view |
| AI tool | Kết quả công cụ đi qua cùng serializer với quyền **giao** (agent ∩ người hỏi); PII định danh không bao giờ trả cho mô hình; liên hệ được thay token `⟦PHONE_1⟧` khi tenant cấm gửi PII ra nhà cung cấp ngoài (BQ-45). `ai.data.pii` chỉ cấp cho danh tính agent được duyệt, không bỏ qua `crm.customer.pii.view` | Như báo cáo | Như API | Tài liệu mật chỉ xử lý bằng mô hình nội bộ (AI_ARCHITECTURE) |
| Thông báo/email/Zalo | Chỉ tới chính chủ thể dữ liệu; nội bộ dùng bản che | Không đưa số liệu mật vào nội dung | – | – |
| Log/trace/audit | Không ghi giá trị PII/bí mật; audit ghi "đã xem trường X của bản ghi Y" | – | – | – |
| Tìm kiếm | Theo `*Hash` (HMAC) khớp chính xác; không tìm gần đúng trên PII | – | – | – |

Định dạng che: SĐT `09******78` (giữ 2 đầu + 2 cuối), email `n***@g***.com`, CCCD/hộ chiếu `0791******34` (đã lưu `IdNumberMasked`), ngày
sinh `**/**/1985`, địa chỉ chỉ còn tỉnh/thành, số tài khoản `••••1234` (kế thừa `SecretProtector`).

Thêm cột `rpt.DataSourceField.Classification nvarchar(30) NULL` (`IsSensitive` = `Classification IS NOT NULL` theo mặc định, tenant ghi đè ở
`rpt.FieldPolicy` như ConBase) – đề xuất thay đổi catalog báo cáo.

### 5.3. Step-up (MFA lại cho thao tác nhạy cảm)

Permission có cờ `RequiresStepUp`; middleware đòi xác thực lại nếu lần MFA gần nhất của phiên quá cửa sổ (cấu hình tenant, đề xuất 5 phút;
riêng nhóm **tiền** luôn đòi lại cho mỗi chứng từ). Thất bại ⇒ 403 `AUTH_STEP_UP_REQUIRED` + challenge (kế thừa luồng step-up ConBase).

Danh sách step-up v1: `ctr.contract.approve`, `ctr.contract.terminate`, `ctr.template.approve`, `prop.pricelist.approve`,
`prop.salespolicy.approve`, `prop.paymentplan.approve`, `lgl.salesgate.confirm`, `lgl.salesgate.approve`, `prj.milestone.confirm`,
`prj.milestone.revoke`, `sal.quotation.approve`, `sal.transaction.cancel.approve`, `sal.unitswap.approve`, `sal.contracttransfer.approve`,
`col.waiver.approve`, `col.allocation.reverse`, `prop.status.config.manage`, `prop.property.rerelease`, `prop.status.change` (bổ sung sprint 6 –
đổi tay trạng thái là ngoại lệ, luôn có lý do và lịch sử), `hdo.eligibility.confirm`,
`hdo.minutes.sign`, `hdo.minutes.approve`, `hdo.handover.complete`, `pay.refund.approve`, `pay.receipt.cancel`, `pay.bank.manage`, `crm.customer.pii.view`
(mỗi lần reveal), `crm.customer.export`, `crm.customer.anonymize`, `crm.ownership.override`, `core.role.manage`, `core.roleassignment.manage`,
`core.user.manage` (đổi `UserType`/khóa/reset MFA), `core.rule.approve`, `core.signingauthority.manage`, `core.period.reopen`,
`core.integration.manage`, `sec.policy.manage`, `ai.provider.manage`, `ai.agent.manage` (nâng cấp hành động), `rpt.report.export` khi có
trường `IsSensitive`. `ai.killswitch.manage` cho phép MFA gần nhất ≤ 15 phút (dừng khẩn cấp không bị chậm).

**AI không bao giờ thực hiện được hành động step-up** (Policy Engine chặn cứng; agent không có phiên MFA).

## 6. Cổng theo `UserType`

### 6.1. Nhóm route

| UserType | Route được gọi | Shell (ADR-010) | Nguồn quyền | Ghi chú |
|---|---|---|---|---|
| `INTERNAL` | `/api/v1/{module}/…`, `/api/v1/auth/*`, `/api/v1/me/*` | `/app` | Vai trò nội bộ + ScopeJson | Không gọi `/agency`, `/customer`, `/vendor` |
| `AGENCY` | `/api/v1/agency/…` + auth/me | `/agency` | Vai trò cổng `AGENCY_*` (chỉ quyền `agy.portal.*`) | **Phạm vi ngầm** `AgencyPartnerId = me.PartnerId`, không có ScopeJson tự do |
| `CUSTOMER` | `/api/v1/customer/…` + auth/me | `/customer` | Vai trò cổng `CUSTOMER_PORTAL` (`cs.portal.*`) | **Phạm vi ngầm** `CustomerId = me.CustomerId` |
| `VENDOR` | `/api/v1/vendor/…` (E6–E7) | `/vendor` (cổng NCC port ConBase) | `sup.portal.*` (E6), vai trò `CONTRACTOR` (`hdo.portal.*`, E7) | **Phạm vi ngầm** `AssignedPartnerId = me.PartnerId`: nhà thầu chỉ thấy lỗi/yêu cầu bảo hành giao cho mình + thông tin căn tối thiểu (mã căn, vị trí, lịch tiếp cận); không thấy tên/liên hệ khách (liên hệ qua CSKH), giá, giao dịch |
| `SYSTEM` | Không đăng nhập tương tác; không HTTP | – | Phân công của danh tính agent/job | Token mang UserType SYSTEM bị API từ chối |

- `UserType` đọc từ bản ghi phiên/cache (không tin claim tự khai); kiểm tra ở middleware **và** `Gate(t,p)` trong `EnsurePermission`
  (phòng trường hợp controller đặt sai nhóm route).
- Quyền nội bộ có `AllowedUserTypes = {INTERNAL, SYSTEM}`; quyền cổng chỉ `{AGENCY}` hoặc `{CUSTOMER}`. Validator gán vai trò từ chối gán
  quyền sai loại người dùng (như ConBase chỉ cấp grant cho INTERNAL/SYSTEM).
- Controller cổng là **lớp API riêng** (DTO riêng, tối giản); không tái dùng endpoint nội bộ với cờ.

### 6.2. Đại lý (AGENCY) – chỉ sau E4

- **Trước E4**: cổng đại lý **không hoạt động** (feature flag `Portal.Agency.Enabled = false`; không tạo được AppUser AGENCY). Giao dịch qua
  đại lý do Sale Admin nội bộ nhập với `SalesChannel = AGENCY, AgencyPartnerId` (phạm vi `salesChannels/agencyPartnerIds`, §3.2 ví dụ 6).
- **Từ E4**, người dùng đại lý thấy:

| Dữ liệu | Điều kiện |
|---|---|
| Sản phẩm | Có `agy.DistributionAllocation` hiệu lực cho `PartnerId` (thiết kế ở E4) **và** `SalesStatus = AVAILABLE`, hoặc đang HOLD/BOOKED/DEPOSITED bởi chính đại lý. Không thấy SP chưa phân bổ, kể cả biết id (404) |
| Giá & chính sách | Chỉ bảng giá `ACTIVE`; chính sách có kênh áp dụng gồm `AGENCY`; không bao giờ `PRICING_UNRELEASED`, không `LandValueDeductible` |
| Khách hàng | Khách do đại lý đăng ký (`OwnerAgencyPartnerId = PartnerId`) – thấy liên hệ đầy đủ (dữ liệu do chính họ thu thập), định danh che. Không thấy khách nội bộ/đại lý khác; trùng khách trả về "khách đã được bảo vệ" không lộ chủ sở hữu (BQ-30) |
| Giao dịch, lịch TT | `AgencyPartnerId = PartnerId`; lịch thanh toán chỉ trạng thái/tỷ lệ phục vụ đối soát hoa hồng, không chi tiết phiếu thu |
| Hoa hồng (E4) | Của chính đại lý |

Trong một đại lý: vai trò `AGENCY_ADMIN` (thấy mọi dữ liệu của partner) và `AGENCY_SALES` (thêm điều kiện `own`).

### 6.3. Khách hàng (CUSTOMER) – E7

- `CustomerId` **chỉ** lấy từ phiên (`AppUser.CustomerId`), không nhận từ tham số/route/mô hình AI (SECURITY §5). Khách bị gộp
  (`Status = MERGED`) ⇒ phiên bị thu hồi, đăng nhập lại ánh xạ sang `MergedIntoCustomerId`.
- Thấy: giao dịch có `sal.TransactionParty` hiện hành (`ValidTo IS NULL`) với `CustomerId = me` và `PartyRole ∈ {BUYER, CO_BUYER,
  AUTHORIZED_PERSON}`; HĐ `SIGNED/LIQUIDATED` của các giao dịch đó; lịch thanh toán hiện hành, đợt, số đã thu; phiếu thu đã phân bổ; tài liệu
  được đánh dấu `CustomerVisible`; ticket của mình.
- Không thấy: Lead/Opportunity/Activity, ghi chú nội bộ, chính sách nội bộ, sale khác, bên mua khác ngoài tên (đồng sở hữu chỉ thấy tên + vai trò).
- Sau chuyển nhượng HĐ, bên chuyển nhượng mất quyền xem từ `ValidTo`; lịch sử thanh toán trước đó vẫn của giao dịch (thuộc bên nhận) – chính
  sách hiển thị lịch sử cho bên cũ chờ pháp chế (§11).

## 7. Danh mục quyền (Platform + E1–E3)

Cột **Rủi ro**: `N` normal · `S` sensitive (audit chi tiết, MFA nhóm) · `C` critical (step-up hoặc đọc grants không cache, ghi audit cả
khi bị từ chối). **SU** = step-up. Vai trò mặc định dùng mã ở §8.

### 7.1. Platform

| Mã | Mô tả | Rủi ro | SU | Vai trò mặc định |
|---|---|---|---|---|
| `core.legalentity.view` | Xem pháp nhân, cơ cấu sở hữu | N | | mọi vai trò nội bộ |
| `core.legalentity.manage` | Tạo/sửa pháp nhân, `LegalEntityOwnership` | C | ✔ | SYSTEM_ADMIN (đề xuất), CFO |
| `core.signingauthority.view` | Xem thẩm quyền ký (ADR-020) | N | | LEGAL, CEO, SALES_ADMIN |
| `core.signingauthority.manage` | Quản lý thẩm quyền ký (`core.SigningAuthority`) | C | ✔ | CEO, LEGAL (lập); người duyệt ≠ người lập (ADR-020) |
| `core.department.manage` | Cây phòng ban, thành viên (ảnh hưởng phạm vi nhóm) | S | | SYSTEM_ADMIN |
| `core.user.view` | Xem người dùng | N | | SYSTEM_ADMIN, INTERNAL_CONTROL |
| `core.user.manage` | Tạo/khóa người dùng, đổi UserType, reset MFA | C | ✔ | SYSTEM_ADMIN |
| `core.role.view` | Xem vai trò, quyền | N | | SYSTEM_ADMIN, INTERNAL_CONTROL |
| `core.role.manage` | Định nghĩa vai trò (nội dung quyền) | C | ✔ | SYSTEM_ADMIN |
| `core.roleassignment.manage` | Gán vai trò + ScopeJson | C | ✔ | SYSTEM_ADMIN (vai trò có quyền C cần duyệt `ROLE_ASSIGNMENT`, §9) |
| `core.roleassignment.approve` | Duyệt gán vai trò có quyền C (workflow `ROLE_ASSIGNMENT`, người thứ hai) – HumanOnly | C | ✔ | SYSTEM_ADMIN khác người gán (ngầm cho quản trị tenant, ADR-011; BQ-72) |
| `core.partner.view` / `core.partner.manage` | Đối tác (đại lý, NCC, ngân hàng) | N / S | | mọi nội bộ / SALES_ADMIN, ACCOUNTANT |
| `core.lookup.manage` | Danh mục dùng chung | N | | SYSTEM_ADMIN |
| `core.numbering.manage` | Mẫu đánh số chứng từ | S | | CHIEF_ACCOUNTANT |
| `core.period.manage` / `core.period.reopen` | Khóa kỳ / mở lại kỳ | S / C | – / ✔ | CHIEF_ACCOUNTANT |
| `core.integration.manage` | Tích hợp ngân hàng, HĐĐT, ký số, SMS/Zalo | C | ✔ | SYSTEM_ADMIN |
| `core.audit.view` | Nhật ký audit | S | | INTERNAL_CONTROL, SYSTEM_ADMIN |
| `core.rule.view` | Xem Business Rule Registry | N | | CFO, CHIEF_ACCOUNTANT, LEGAL, SALES_DIRECTOR, INTERNAL_CONTROL |
| `core.rule.manage` | Lập/sửa phiên bản quy tắc DRAFT | S | | LEGAL, CHIEF_ACCOUNTANT, SALES_DIRECTOR (theo `Category`) |
| `core.rule.approve` | Duyệt phiên bản quy tắc (workflow `BUSINESS_RULE`) | C | ✔ | CEO, CFO |
| `sec.policy.manage` | Chính sách MFA, phiên, IP allow-list | C | ✔ | SYSTEM_ADMIN |
| `sec.monitor.view` | Bảng điều khiển & sự kiện bảo mật | S | | SYSTEM_ADMIN, INTERNAL_CONTROL |
| `sec.incident.manage` | Xử lý cảnh báo, thu hồi phiên người khác | C | | SYSTEM_ADMIN |
| `wf.definition.view` / `wf.definition.manage` | Định nghĩa workflow | N / C | – / ✔ | SYSTEM_ADMIN (manage, đổi định nghĩa phê duyệt tiền cần CFO xác nhận) |
| `wf.instance.view` | Xem phiên phê duyệt của chứng từ trong phạm vi | N | | mọi nội bộ |
| `wf.instance.admin` | Chuyển người duyệt, hủy phiên kẹt | C | | SYSTEM_ADMIN |
| `wf.delegation.manage` | Ủy quyền duyệt (của chính mình; của người khác = C) | S | | mọi người duyệt |
| `doc.document.view` / `doc.document.upload` / `doc.document.manage` | Tài liệu theo ACL + phạm vi thực thể gốc | N / N / S | | mọi nội bộ / mọi nội bộ / LEGAL, SALES_ADMIN |
| `doc.document.confidential.view` | Tài liệu `LEGAL_CONFIDENTIAL` | S | | CEO, LEGAL, INVESTMENT_DIRECTOR |
| `doc.document.share` | Tạo link chia sẻ ra ngoài có hạn | S | | LEGAL, SALES_ADMIN, CUSTOMER_CARE |
| `ai.assistant.use` | Dùng trợ lý AI (công cụ vẫn kiểm quyền) | N | | mọi nội bộ |
| `ai.action.confirm` | Xác nhận đề xuất hành động AI của người khác | S | | trưởng bộ phận |
| `ai.agent.view` / `ai.agent.manage` | Command Center / tạo, nâng cấp agent | S / C | – / ✔ | INTERNAL_CONTROL, SYSTEM_ADMIN / SYSTEM_ADMIN |
| `ai.run.control` / `ai.automation.manage` / `ai.knowledge.manage` / `ai.eval.run` | Điều khiển run, automation, kho tri thức, đánh giá | S | | SYSTEM_ADMIN |
| `ai.provider.manage` | Nhà cung cấp AI, ngân sách, khóa | C | ✔ | SYSTEM_ADMIN |
| `ai.killswitch.manage` | Dừng AI toàn tenant | C | (15') | SYSTEM_ADMIN, CEO, INTERNAL_CONTROL |
| `ai.data.pii` | (chỉ danh tính agent) kết quả công cụ không che liên hệ | C | | – (cấp từng agent qua duyệt) |
| `rpt.report.view` / `rpt.dashboard.view` | Chạy báo cáo/dashboard được chia sẻ | N | | mọi nội bộ |
| `rpt.report.manage` / `rpt.dashboard.manage` | Thiết kế báo cáo/dashboard | N | | CFO, CHIEF_ACCOUNTANT, SALES_DIRECTOR, MARKETING |
| `rpt.report.export` | Xuất kết quả báo cáo | S | ✔ nếu có trường nhạy cảm | quản lý cấp phòng trở lên |
| `rpt.semantic.query` | Hỏi dữ liệu qua semantic layer (UI/AI) | N | | mọi nội bộ có `ai.assistant.use` |
| `rpt.datasource.manage` | Xem catalog kỹ thuật | S | | SYSTEM_ADMIN |
| `rpt.model.manage` | Lập/sửa chỉ tiêu (DRAFT) | S | | CFO, CHIEF_ACCOUNTANT, SALES_DIRECTOR |
| `rpt.metric.approve` | Ký duyệt phiên bản chỉ tiêu (07 §7) | C | ✔ | CFO, CHIEF_ACCOUNTANT, SALES_DIRECTOR (theo nhóm chỉ tiêu) |
| `rpt.sensitive.view` | Dùng trường `IsSensitive` trong báo cáo/AI | S | | CEO, CFO, CHIEF_ACCOUNTANT, SALES_DIRECTOR |
| `rpt.querylog.view` | Nhật ký truy vấn semantic | S | | INTERNAL_CONTROL |

### 7.2. Dự án (`prj`) & Pháp lý (`lgl`)

| Mã | Mô tả | Rủi ro | SU | Vai trò mặc định |
|---|---|---|---|---|
| `prj.project.view` | Xem dự án, phase, phân khu | N | | mọi nội bộ |
| `prj.project.create` / `prj.project.update` | Tạo/sửa hồ sơ dự án | S / N | | PROJECT_DIRECTOR, INVESTMENT_DIRECTOR |
| `prj.project.status.change` | Đổi trạng thái dự án (SELLING, SUSPENDED…) | S | | CEO, PROJECT_DIRECTOR |
| `prj.structure.manage` | Phase, phân khu (cây), `SortOrder` – không gồm `SalesGateLevel` | N | | PROJECT_DIRECTOR, SALES_ADMIN |
| `prj.member.manage` | Thành viên dự án (ảnh hưởng `assignedProjects`) | S | | PROJECT_DIRECTOR |
| `prj.milestone.view` | Xem mốc | N | | mọi nội bộ |
| `prj.milestone.report` | Báo cáo mốc đạt (`REPORTED`) | S | | SITE_ENGINEER, PROJECT_DIRECTOR |
| `prj.milestone.confirm` | Xác nhận mốc (`CONFIRMED` ⇒ kích hoạt đợt thanh toán) | C | ✔ | PROJECT_DIRECTOR |
| `prj.milestone.revoke` | Thu hồi mốc đã xác nhận (BQ-19) | C | ✔ | PROJECT_DIRECTOR + duyệt CEO |
| `lgl.document.view` | Xem hồ sơ pháp lý (không mật) | N | | LEGAL, PROJECT_DIRECTOR, SALES_DIRECTOR, CEO |
| `lgl.document.manage` | Nhập/sửa hồ sơ DRAFT | N | | LEGAL |
| `lgl.document.verify` | Xác minh hồ sơ (`VERIFIED`) | S | | LEGAL (≠ người nhập – CHECK) |
| `lgl.document.confidential.view` | Hồ sơ mật | S | | CEO, LEGAL, INVESTMENT_DIRECTOR |
| `lgl.doctype.manage` | Danh mục loại hồ sơ | N | | LEGAL |
| `lgl.salesgate.view` | Xem trạng thái cổng mở bán | N | | mọi nội bộ |
| `lgl.salesgate.prepare` | Lập/cập nhật `SalesGateCheck` | S | | LEGAL |
| `lgl.salesgate.confirm` | Xác nhận một yêu cầu `SATISFIED/NOT_APPLICABLE` | C | ✔ | LEGAL (trưởng pháp chế) |
| `lgl.salesgate.submit` | Trình `SalesGateDecision` | S | | LEGAL |
| `lgl.salesgate.approve` | Duyệt mở/đóng cổng (workflow `SALES_GATE`) | C | ✔ | CEO (BQ-11) |

### 7.3. Sản phẩm, giá, chính sách (`prop`)

| Mã | Mô tả | Rủi ro | SU | Vai trò mặc định |
|---|---|---|---|---|
| `prop.property.view` | Giỏ hàng, trạng thái SP | N | | mọi nội bộ kinh doanh, CEO, CFO, PROJECT_DIRECTOR |
| `prop.property.manage` | Tạo/sửa thuộc tính SP | N | | SALES_ADMIN |
| `prop.property.import` | Nhập SP hàng loạt | S | | SALES_ADMIN |
| `prop.property.lock` | Khóa/mở khóa SP (`LOCKED`) | S | | SALES_DIRECTOR |
| `prop.property.release` | `NOT_RELEASED → READY_FOR_SALE → AVAILABLE` (cần cổng ≥ HOLD) | S | | SALES_DIRECTOR |
| `prop.propertytype.manage` | Loại SP | N | | SALES_ADMIN |
| `prop.status.change` | Đổi thủ công một chiều trạng thái được phép đổi tay (theo cấu hình chuyển trạng thái của `10-PROPERTY-LIFECYCLE-HANDOVER.md`); chiều do giao dịch/thu tiền/bàn giao suy ra **không** đổi tay được | S | ✔ | SALES_ADMIN (Sales), HANDOVER_MANAGER (Construction/Handover/Occupancy), LEGAL (Legal) – kiểm tra chiều theo vai trò ở service. Sprint 6: chỉ cho chuyển trạng thái cấu hình là lệnh của M06 (CONSTRUCTION, LEGAL); chưa tách quyền theo chiều |
| `prop.status.config.manage` | Cấu hình máy trạng thái đa chiều, quy tắc suy ra, nhãn hiển thị | C | ✔ | SALES_DIRECTOR + HANDOVER_MANAGER (đồng duyệt) |
| `prop.property.rerelease` | Đưa SP đã `CANCELLED`/thanh lý trở lại `READY_FOR_SALE` (sau hủy/thanh lý HĐ) | C | ✔ | SALES_DIRECTOR |
| `prop.pricelist.view` | Bảng giá `ACTIVE` | N | | SALES, SALES_LEAD, SALES_ADMIN, SALES_DIRECTOR, CEO, CFO, CHIEF_ACCOUNTANT |
| `prop.pricelist.unreleased.view` | Phiên bản chưa `ACTIVE`, giá SP chưa mở bán | S | | SALES_DIRECTOR, CEO, CFO, SALES_ADMIN |
| `prop.pricelist.manage` | Lập/trình phiên bản bảng giá, hệ số giá | S | | SALES_ADMIN, SALES_DIRECTOR |
| `prop.pricelist.approve` | Duyệt bảng giá (workflow `PRICE_LIST`) | C | ✔ | CEO, CFO |
| `prop.salespolicy.view` / `.manage` / `.approve` | Chính sách bán hàng | N / S / C | – / – / ✔ | kinh doanh / SALES_DIRECTOR, SALES_ADMIN / CEO, CFO |
| `prop.paymentplan.view` / `.manage` / `.approve` | Mẫu lịch thanh toán (kiểm `COL_PAYMENT_CAPS`) | N / S / C | – / – / ✔ | kinh doanh, kế toán / SALES_ADMIN / CFO, LEGAL (đồng duyệt) |

### 7.4. CRM (`crm`)

| Mã | Mô tả | Rủi ro | SU | Vai trò mặc định |
|---|---|---|---|---|
| `crm.customer.view` | Hồ sơ khách (bản che) | N | | SALES, SALES_LEAD, SALES_ADMIN, SALES_DIRECTOR, CUSTOMER_CARE, MARKETING (giới hạn), ACCOUNTANT |
| `crm.customer.create` / `crm.customer.update` | Tạo/sửa khách | N | | SALES, SALES_ADMIN, CUSTOMER_CARE |
| `crm.customer.contact.view` | SĐT/email đầy đủ (reveal, audit) | S | | SALES (own), SALES_LEAD, CUSTOMER_CARE, SALES_ADMIN |
| `crm.customer.pii.view` | CCCD, ngày sinh, địa chỉ đầy đủ | C | ✔ | SALES_ADMIN, LEGAL, CUSTOMER_CARE (trưởng) |
| `crm.customer.export` | Xuất danh sách khách | C | ✔ | SALES_DIRECTOR, MARKETING (chỉ khách có đồng ý mục đích marketing) |
| `crm.customer.merge` | Gộp khách trùng | S | | SALES_ADMIN |
| `crm.customer.anonymize` | Ẩn danh theo yêu cầu chủ thể (BQ-31) | C | ✔ | LEGAL (DPO) |
| `crm.consent.view` / `crm.consent.manage` | Đồng ý xử lý dữ liệu | N / S | | kinh doanh, CSKH / SALES_ADMIN, CUSTOMER_CARE |
| `crm.ownership.override` | Quyết định tranh chấp "khách thuộc về ai" (BQ-30) | C | ✔ | SALES_DIRECTOR |
| `crm.lead.view` / `crm.lead.create` / `crm.lead.manage` | Lead | N | | SALES, SALES_LEAD, MARKETING / mọi kinh doanh / SALES_LEAD, MARKETING |
| `crm.lead.assign` | Phân công lead | N | | SALES_LEAD, MARKETING |
| `crm.lead.import` | Nhập lead hàng loạt | S | | MARKETING |
| `crm.duplicate.resolve` | Xử lý ứng viên trùng | S | | SALES_ADMIN |
| `crm.opportunity.view` / `crm.opportunity.manage` | Cơ hội | N | | SALES, SALES_LEAD, SALES_DIRECTOR |
| `crm.activity.view` / `crm.activity.manage` | Hoạt động chăm sóc | N | | SALES, SALES_LEAD, CUSTOMER_CARE |

### 7.5. Bán hàng (`sal`)

| Mã | Mô tả | Rủi ro | SU | Vai trò mặc định |
|---|---|---|---|---|
| `sal.transaction.view` | Xem giao dịch | N | | SALES, SALES_LEAD, SALES_ADMIN, SALES_DIRECTOR, ACCOUNTANT, CUSTOMER_CARE, CFO, CEO |
| `sal.transaction.hold` | Giữ chỗ (tạo Transaction HOLD + Hold) | S | | SALES, SALES_ADMIN |
| `sal.hold.release` | Hủy giữ chỗ của người khác / trước hạn | S | | SALES_LEAD, SALES_ADMIN |
| `sal.hold.extend` | Gia hạn giữ chỗ vượt `SAL_HOLD_POLICY` | S | | SALES_DIRECTOR |
| `sal.quotation.view` / `sal.quotation.create` | Báo giá | N | | SALES, SALES_ADMIN |
| `sal.quotation.approve` | Duyệt báo giá vượt ngưỡng chiết khấu (`SAL_DISCOUNT_APPROVAL`) | C | ✔ | SALES_DIRECTOR, CEO (theo bậc) |
| `sal.deposit.create` | Lập thỏa thuận đặt cọc | S | | SALES_ADMIN |
| `sal.transaction.party.manage` | Bên mua/đồng sở hữu | S | | SALES_ADMIN |
| `sal.transaction.reassign` | Đổi Sale/đại lý phụ trách (ảnh hưởng hoa hồng) | C | | SALES_DIRECTOR |
| `sal.transaction.cancel` | Đề nghị hủy/thanh lý giao dịch | S | | SALES, SALES_ADMIN |
| `sal.transaction.cancel.approve` | Duyệt hủy (workflow `TRANSACTION_CANCEL`) | C | ✔ | SALES_DIRECTOR, CFO (khi có tiền phạt/hoàn) |
| `sal.unitswap.request` / `sal.unitswap.approve` | Đổi căn | S / C | – / ✔ | SALES_ADMIN / SALES_DIRECTOR |
| `sal.contracttransfer.request` / `sal.contracttransfer.approve` | Chuyển nhượng HĐ | S / C | – / ✔ | SALES_ADMIN, CUSTOMER_CARE / LEGAL + SALES_DIRECTOR |
| `sal.target.view` / `sal.target.manage` | Chỉ tiêu bán hàng (`FINANCIAL_CONFIDENTIAL`) | S | | SALES_LEAD (nhóm), SALES_DIRECTOR / SALES_DIRECTOR |
| `sal.kpi.view` | KPI theo Sale (dữ liệu hiệu suất cá nhân) | S | | SALES (của mình – `own`), SALES_LEAD, SALES_DIRECTOR |

### 7.6. Hợp đồng (`ctr`)

| Mã | Mô tả | Rủi ro | SU | Vai trò mặc định |
|---|---|---|---|---|
| `ctr.template.view` / `ctr.template.manage` | Mẫu HĐ | N / S | | kinh doanh, LEGAL / LEGAL |
| `ctr.template.approve` | Duyệt mẫu (workflow `CONTRACT_TEMPLATE`) | C | ✔ | LEGAL (trưởng), CEO |
| `ctr.contract.view` | Xem HĐ | N | | SALES (own), SALES_ADMIN, LEGAL, ACCOUNTANT, CUSTOMER_CARE, CFO, CEO |
| `ctr.contract.create` / `ctr.contract.update` | Soạn HĐ từ giao dịch, sửa nháp | S | | SALES_ADMIN |
| `ctr.contract.check` | Chạy kiểm tra nhất quán (`ContractCheck`) | N | | SALES_ADMIN, LEGAL |
| `ctr.contract.legalreview` | Kết luận rà soát pháp lý | S | | LEGAL |
| `ctr.contract.approve` | Duyệt HĐ | C | ✔ | SALES_DIRECTOR, CEO (theo giá trị) |
| `ctr.contract.sign.send` | Phát hành ký số | C | ✔ | SALES_ADMIN (sau duyệt; người ký phải có `SigningAuthority`) |
| `ctr.contract.sign.record` | Ghi nhận HĐ ký tay, tải bản ký | S | | SALES_ADMIN |
| `ctr.contract.sign.verify` | Xác nhận bản ký khớp phiên bản đã duyệt ⇒ HĐ hiệu lực, lập lịch theo HĐ (≠ người ghi nhận; ADR-020) | C | ✔ | LEGAL, SALES_DIRECTOR |
| `ctr.appendix.manage` | Phụ lục | S | | SALES_ADMIN, LEGAL |
| `ctr.contract.terminate` | Chấm dứt/thanh lý HĐ | C | ✔ | LEGAL + duyệt CEO |

### 7.7. Lịch thanh toán, công nợ, tiền (`col`, `pay`)

| Mã | Mô tả | Rủi ro | SU | Vai trò mặc định |
|---|---|---|---|---|
| `col.schedule.view` | Lịch thanh toán, đợt | N | | SALES (own), SALES_ADMIN, ACCOUNTANT, CUSTOMER_CARE, CHIEF_ACCOUNTANT |
| `col.schedule.manage` | Tạo/thay lịch (phiên bản mới) | S | | ACCOUNTANT, SALES_ADMIN |
| `col.installment.view` | Đợt, tuổi nợ | N | | như `col.schedule.view` |
| `col.receipt.allocate` | Phân bổ tay phiếu thu vào đợt (không phải người bán của giao dịch – ADR-021) | S | | ACCOUNTANT |
| `col.allocation.reverse` | Đảo phân bổ (dòng âm, lý do; ≠ người đã phân bổ, ≠ người bán; không đảo đợt cọc – ADR-021) | C | ✔ | CHIEF_ACCOUNTANT |
| `col.lateinterest.view` / `col.lateinterest.bill` | Lãi chậm trả / lập thành đợt phải thu | N / S | | ACCOUNTANT / CHIEF_ACCOUNTANT |
| `col.waiver.request` / `col.waiver.approve` | Miễn giảm (workflow `COLLECTION_WAIVER`) | S / C | – / ✔ | ACCOUNTANT, CUSTOMER_CARE / CFO |
| `col.dunning.view` / `col.dunning.manage` / `col.dunning.approve` | Nhắc nợ | N / S / S | | CUSTOMER_CARE, ACCOUNTANT / CUSTOMER_CARE / CHIEF_ACCOUNTANT |
| `col.virtualaccount.manage` | Cấp/đóng VA theo giao dịch | S | | ACCOUNTANT |
| `pay.receipt.view` | Phiếu thu | N | | ACCOUNTANT, CASHIER, CHIEF_ACCOUNTANT, CFO |
| `pay.receipt.create` | Lập phiếu thu (tiền mặt/chuyển khoản) | S | | CASHIER, ACCOUNTANT |
| `pay.receipt.confirm` | Xác nhận phiếu thu của người khác (đối chiếu sao kê/quỹ) – phân bổ vào đợt; ≠ người lập, ≠ người bán của giao dịch (ADR-019) | C | ✔ | ACCOUNTANT, CHIEF_ACCOUNTANT |
| `pay.receipt.cancel` | Hủy phiếu thu đã ghi | C | ✔ | CHIEF_ACCOUNTANT |
| `pay.statement.view` / `pay.statement.import` | Sao kê | N / S | | ACCOUNTANT |
| `pay.statement.match` | Xác nhận khớp sao kê ↔ phiếu thu | S | | ACCOUNTANT (≠ người lập phiếu, §9) |
| `pay.refund.create` / `pay.refund.approve` | Hoàn tiền (`pay.ReceiptRefund`) | S / C | – / ✔ | ACCOUNTANT / CFO |
| `pay.bank.view` / `pay.bank.manage` | Tài khoản/kết nối ngân hàng | S / C | – / ✔ | CHIEF_ACCOUNTANT, CFO / CFO |
| `pay.cashvoucher.manage` | Phiếu chi tiền mặt (port) | S | | CASHIER |

### 7.8. Bàn giao & bảo hành (`hdo`, module M21 – thiết kế ở `10-PROPERTY-LIFECYCLE-HANDOVER.md`)

| Mã | Mô tả | Rủi ro | SU | Vai trò mặc định |
|---|---|---|---|---|
| `hdo.dashboard.view` | Bảng điều khiển bàn giao/bảo hành | N | | HANDOVER_MANAGER, PROJECT_DIRECTOR, CUSTOMER_CARE, SALES_DIRECTOR, CEO |
| `hdo.plan.view` / `hdo.plan.manage` | Kế hoạch, đợt bàn giao | N / S | | HANDOVER_STAFF, CUSTOMER_CARE / HANDOVER_MANAGER |
| `hdo.eligibility.prepare` | Lập hồ sơ đủ điều kiện bàn giao (thanh toán, kỹ thuật, pháp lý) | S | | HANDOVER_STAFF |
| `hdo.eligibility.confirm` | Xác nhận đủ điều kiện | C | ✔ | HANDOVER_MANAGER (≠ người lập) |
| `hdo.appointment.manage` | Lịch hẹn bàn giao với khách | N | | HANDOVER_STAFF, CUSTOMER_CARE |
| `hdo.inspection.perform` | Kiểm tra căn, ghi nhận lỗi | S | | HANDOVER_STAFF, TECHNICIAN |
| `hdo.defect.view` | Xem lỗi (snag) | N | | HANDOVER_*, TECHNICIAN, PROJECT_DIRECTOR, CONTRACTOR (chỉ lỗi giao cho `PartnerId` của mình) |
| `hdo.defect.manage` | Giao xử lý, cập nhật tiến độ sửa, ghi nhận đã sửa | S | | HANDOVER_STAFF, TECHNICIAN, CONTRACTOR (lỗi của mình) |
| `hdo.defect.verify` | Nghiệm thu lỗi đã sửa (đóng lỗi) | S | | HANDOVER_MANAGER, TECHNICIAN (≠ người ghi nhận sửa, §9) |
| `hdo.minutes.draft` | Soạn biên bản bàn giao | S | | HANDOVER_STAFF |
| `hdo.minutes.sign` | Ghi nhận ký biên bản (đại diện CĐT; chữ ký khách qua ký số/bản ký; lát 1 ký tay + scan, người ký phải có thẩm quyền `HANDOVER_MINUTES` – ADR-022) | C | ✔ | HANDOVER_MANAGER (người có `core.SigningAuthority`) |
| `hdo.minutes.approve` | Duyệt biên bản trước khi ký/phát hành | C | ✔ | HANDOVER_MANAGER, PROJECT_DIRECTOR |
| `hdo.handover.complete` | Hoàn tất bàn giao (phát `Handover.Completed` ⇒ ghi nhận doanh thu E5; ≠ người ghi biên bản, chạy lại điều kiện tại ngày bàn giao – ADR-022) | C | ✔ | HANDOVER_MANAGER – chỉ khi biên bản đã ký (§9) |
| `hdo.warranty.view` / `hdo.warranty.manage` | Yêu cầu bảo hành | N / S | | CUSTOMER_CARE, HANDOVER_*, TECHNICIAN / HANDOVER_STAFF, TECHNICIAN, CONTRACTOR (của mình) |
| `hdo.config.manage` | Danh mục lỗi, checklist kiểm tra, SLA, thời hạn bảo hành | S | | HANDOVER_MANAGER |

Neo phạm vi `hdo`: `LegalEntityId`, `ProjectId`, `SubdivisionId`, `PropertyId` (mọi bảng `biz` của `hdo` phi chuẩn hóa sẵn từ SP) ·
Owner = `AssignedUserId` (cán bộ bàn giao/kỹ thuật) · **AssignedPartner** = `AssignedPartnerId` của lỗi/yêu cầu bảo hành (chiều mới
`ScopeDimension.AssignedPartner`, chỉ dùng cho phạm vi ngầm của VENDOR) · Customer = khách của giao dịch hiện hành (cổng khách hàng xem
lịch hẹn, biên bản, yêu cầu bảo hành của mình – E7).

### 7.9. Quyền cổng (khai báo trước để thiết kế vai trò; bật theo đợt)

| Mã | Đợt | Mô tả | UserType |
|---|---|---|---|
| `agy.portal.inventory.view` | E4 | Giỏ hàng được phân bổ | AGENCY |
| `agy.portal.hold.create` | E4 | Giữ chỗ trên SP được phân bổ | AGENCY |
| `agy.portal.customer.register` | E4 | Đăng ký khách (bảo vệ khách) | AGENCY |
| `agy.portal.transaction.view` | E4 | Giao dịch của đại lý | AGENCY |
| `agy.portal.commission.view` | E4 | Hoa hồng của đại lý | AGENCY |
| `cs.portal.contract.view` / `cs.portal.schedule.view` / `cs.portal.payment.view` | E7 | HĐ, lịch, thanh toán của chính khách | CUSTOMER |
| `cs.portal.ticket.create` | E7 | Tạo yêu cầu | CUSTOMER |
| `hdo.portal.defect.view` / `hdo.portal.defect.update` | E7 | Nhà thầu xem/cập nhật lỗi & yêu cầu bảo hành **được giao cho `PartnerId` của mình** (ảnh hiện trường, đã sửa) – không đóng lỗi | VENDOR |
| `hdo.portal.appointment.view` / `hdo.portal.warranty.create` | E7 | Khách xem lịch hẹn/biên bản, tạo yêu cầu bảo hành cho căn của mình | CUSTOMER |


### 7.10. Quyền bổ sung theo ADR-076 … ADR-088 (Phase 3, đồng bộ với mã nguồn)

Nguồn sự thật là danh mục khai báo trong mã (`PlatformPermissions.All()` ở `src/Platform/LandBase.Platform.Abstractions/Authorization.cs` và
`Permissions()` của từng module), đồng bộ vào `core.Permission` lúc khởi động. Bảng dưới liệt kê **mọi quyền mới** của ADR-076 … ADR-088; cột
**HO** = `HumanOnly` (AI / agent không bao giờ được cấp, kể cả khi vai trò có quyền). Không quyền nào dưới đây cho phép chuyển tiền, ghi sổ hay xoá
dữ liệu – hệ thống chỉ tính, lập chứng từ nháp và lưu bằng chứng. Vai trò mặc định: chỉ những quyền ghi "ngầm cho quản trị tenant" được cấp sẵn;
còn lại doanh nghiệp tự gán qua vai trò (§8 là gợi ý).

| Mã | Mô tả | Rủi ro | SU | HO | ADR | Ghi chú / SoD |
|---|---|---|---|---|---|---|
| `agy.commission.view` | Xem chính sách, dòng, bảng kê hoa hồng đại lý; báo cáo thuế & hạch toán hoa hồng; tham số thuế đã duyệt; tập dữ liệu studio `COMMISSION_LINES` | N | | | 076, 080, 084 | Phạm vi theo dự án / đối tác của quyền |
| `agy.commission.policy.manage` | Lập chính sách hoa hồng (nháp, phiên bản mới), thử chính sách, trình duyệt | S | | | 076 | |
| `agy.commission.policy.approve` | Duyệt (workflow `AGENCY_COMMISSION_POLICY`) / ngừng áp dụng chính sách hoa hồng | C | ✔ | ✔ | 076 | Người lập và người trình không duyệt (CHECK + workflow) |
| `agy.commission.statement.manage` | Tính lại hoa hồng, lập / điều chỉnh / trình / hủy bảng kê, nhập hóa đơn đại lý, xuất HROnline, ghi đã chi (ngoài hệ thống), cập nhật sự kiện hạch toán | S | | | 076, 080 | Ghi đã chi chỉ lưu số chứng từ / ngày / hình thức – không chuyển tiền; sự kiện hạch toán chỉ thành bút toán **nháp** |
| `agy.commission.statement.approve` | Duyệt bảng kê hoa hồng (workflow `AGENCY_COMMISSION_STATEMENT`) | C | ✔ | ✔ | 076 | Người lập / trình không duyệt; bảng kê đang bị đại lý khiếu nại không duyệt được |
| `automation.rule.view` | Xem quy tắc tự động hoá, danh mục sự kiện / hành động, nhật ký thực thi | N | | | 081 | |
| `automation.rule.manage` | Soạn / sửa / trình / tạm dừng quy tắc tự động hoá, chạy thử (dry-run, không tác dụng phụ) | S | | ✔ | 081 | Không kích hoạt được |
| `automation.rule.activate` | Kích hoạt phiên bản đã trình, từ chối (có lý do), chạy lại sau tạm dừng | C | ✔ | ✔ | 081 | Người thứ hai: người soạn / sửa / trình phiên bản không kích hoạt (`SOD_VIOLATION`) |
| `core.catalogue.manage` | Quản lý danh mục động của tenant: thêm, đổi nhãn, sắp xếp, ngưng dùng, xoá mục chưa dùng (mã không đổi) | S | | | 082, 088 | Ngầm cho quản trị tenant; đọc mục danh mục: mọi người dùng nội bộ |
| `col.penalty.view` | Xem chính sách phạt chậm thanh toán, tính thử, thông báo phạt | N | | | 082 | |
| `col.penalty.policy.manage` | Lập / gửi duyệt phiên bản chính sách phạt (chưa áp dụng khi chưa duyệt) | S | | | 082 | |
| `col.penalty.policy.approve` | Duyệt (workflow `LATE_PENALTY_POLICY`) / ngưng chính sách phạt | C | ✔ | ✔ | 082 | Người duyệt ≠ người lập (`COL_PENALTY_SELF_APPROVAL`) |
| `col.penalty.notice.manage` | Lập thông báo phạt cho một kỳ, phát hành thông báo đã duyệt, hủy nháp, đề nghị miễn phạt | S | | | 082 | Không tự thu, không ghi sổ |
| `col.penalty.notice.approve` | Duyệt thông báo phạt do người khác lập | C | ✔ | ✔ | 082 | Người duyệt ≠ người lập |
| `col.penalty.waive.approve` | Duyệt / từ chối miễn phạt do người khác đề nghị | C | ✔ | ✔ | 082 | Người duyệt ≠ người đề nghị |
| `core.customfield.manage` | Khai báo trường dữ liệu tuỳ chỉnh (thêm / sửa / ngừng dùng trường và lựa chọn, sắp xếp) | S | | | 079 | Ngầm cho quản trị tenant; giá trị trường đọc / ghi theo quyền xem / sửa của đối tượng chủ |
| `core.customfield.sensitive.view` | Xem / sửa giá trị trường tuỳ chỉnh đánh dấu nhạy cảm | S | | | 079 | Không mặc định; trường nhạy cảm không thành cột báo cáo (ADR-084) |
| `doc.template.approve` | Duyệt mẫu tài liệu trộn trường `.docx` (workflow `DOC_TEMPLATE`) | C | ✔ | ✔ | 085 | Người tải mẫu lên không duyệt (`WF_SELF_APPROVAL`) |
| `doc.document.generate` | Tạo tài liệu `.docx` từ mẫu đã duyệt cho hồ sơ mình được xem – không đổi trạng thái nghiệp vụ | S | | ✔ | 085 | Mẫu có trường PII cần thêm `crm.customer.pii.view` + step-up (`DOCGEN_PII_FORBIDDEN` / `STEP_UP_REQUIRED`) |
| `crm.lead.reopen` | Mở lại lead đã mất (ghi audit) | N | | | 088 | Đóng mất lead dùng `crm.lead.update` |
| `crm.opportunity.reopen` | Mở lại cơ hội đã đóng thắng / thua (bắt buộc lý do, ghi audit) | N | | | 088 | Đóng thắng / thua dùng `crm.opportunity.manage` |
| `doc.paymentnotice.generate` | Chỉ tạo phiếu báo thanh toán `.docx` (nhân viên kinh doanh) | S | | ✔ | 096 | Hợp đồng, thoả thuận cọc, biên bản vẫn cần `doc.document.generate` |
| `pur.supplier.bank.request` | Đề nghị đổi tài khoản ngân hàng nhà cung cấp | S | | | 096 | Chỉ có hiệu lực khi người khác duyệt |
| `pur.supplier.bank.approve` | Duyệt / từ chối đổi tài khoản ngân hàng nhà cung cấp | C | ✔ | ✔ | 096 | Không phải người đề nghị (`SOD_VIOLATION`), không phải người đã tạo tài khoản cổng của nhà cung cấp đó (`SOD_PORTAL_ACCOUNT_CREATOR`) |

**ADR không thêm quyền mới** (dùng lại quyền sẵn có):

| ADR | Quyền dùng lại |
|---|---|
| 077 – Dashboard động | `rpt.report.view` (xem, xem trước, trang chủ), `rpt.report.manage` (tạo, sửa, xoá của mình, nhân bản, tạo từ mẫu), `rpt.report.export` (CSV từng widget); thêm quyền nguồn của từng bộ dữ liệu |
| 078 – Report Studio lát 2 | `rpt.report.export` (Excel), `rpt.report.manage` + `rpt.report.export` (lịch gửi email); mỗi bộ dữ liệu mới có quyền nguồn riêng (`cs.ticket.view`, `col.schedule.view`, `pur.request.view`, `bud.budget.view`, `hdo.plan.view`, `mkt.campaign.view`, `sal.transaction.view`) |
| 080 – Thuế & hạch toán hoa hồng | Hồ sơ thuế người nhận: `agy.partner.view` / `agy.partner.manage`; giấy tờ cá nhân là tài liệu PII (`crm.customer.pii.view` + step-up); 5 quy tắc thuế duyệt qua `core.rule.manage` / `core.rule.approve`; bút toán nháp ghi sổ theo quyền `gl.*` sẵn có (người thứ hai) |
| 083 – Khuyến mãi | `prop.salespolicy.view` (mô phỏng, báo cáo sử dụng) / `.manage` / `.approve`; quy tắc `PROP_PROMOTION_STACKING` qua `core.rule.*` |
| 084 – Studio nâng cấp | `prj.project.view` để thấy cột trường tuỳ chỉnh; `agy.commission.view` cho `COMMISSION_LINES` |
| 085 – Tạo tài liệu | Tải mẫu / xem thử: `ctr.template.manage`; danh mục trường trộn: `ctr.template.view`; danh sách tài liệu đã tạo: `doc.document.view` |
| 088 – Lý do mất, thẻ khách | `crm.lead.update` (đóng mất lead), `crm.opportunity.manage` (đóng thắng / thua), `crm.customer.update` (gắn / gỡ thẻ), `core.catalogue.manage` (danh mục `CRM_LOST_REASON`, `CRM_CUSTOMER_TAG`) |
| 096 – Theo khuyến nghị chuyên gia | Chia sẻ dashboard theo người / vai trò / phòng ban: `rpt.report.manage` (chủ dashboard); ngưỡng tuổi nợ: xem `rpt.report.view`, đổi `core.rule.manage`; giờ yên lặng / hạn mức tin tự động: xem `automation.rule.view`, đổi `automation.rule.activate`; cách đọc số bằng chữ: xem `ctr.template.view`, đổi `ctr.template.manage`; lý do lead không đạt: `crm.lead.update` + danh mục `CRM_LEAD_UNQUALIFIED_REASON` (`core.catalogue.manage`); rà soát tài khoản cổng: `core.user.view` |
| Đồng ý dữ liệu (sau ADR-088) | `GET /crm/customers/{id}/consent-purposes` – danh sách mục đích của `CRM_CONSENT_PURPOSES` đã duyệt cho biểu mẫu ghi nhận: `crm.consent.view` |

**Gán vai trò mẫu theo ADR-096 (chuyên gia kinh doanh BĐS khuyến nghị; vai trò do tenant tạo, đây là mẫu gợi ý – chờ tenant xác nhận):**

| Vai trò mẫu | Quyền thêm |
|---|---|
| SALES_ADMIN (nhân viên hợp đồng), LEGAL | `doc.document.generate` (mọi loại tài liệu; hợp đồng mua bán sinh ra luôn là **bản dự thảo** `DRAFT_GENERATED`) |
| SALES (nhân viên kinh doanh) | `doc.paymentnotice.generate` – chỉ phiếu báo thanh toán |
| SALES_LEAD (trưởng nhóm), SALES_DIRECTOR (giám đốc sàn) | `crm.lead.reopen` (mở lại lead đã mất / không đạt – bắt buộc lý do, đếm số lần mở lại) |
| CHIEF_ACCOUNTANT, CFO | `pur.supplier.bank.approve`; người tạo tài khoản cổng nhà cung cấp (thường SYSTEM_ADMIN / mua hàng) không được giữ quyền này cho chính nhà cung cấp đó |
| PURCHASING | `pur.supplier.bank.request` |
| INTERNAL_CONTROL, SYSTEM_ADMIN | `core.user.view` – rà soát định kỳ tài khoản cổng (`GET /core/portal-users/review`) |

Cổng đại lý (ADR-076): `GET /agency/me/commission/*`, `POST .../statements/{id}/confirm|dispute` – chỉ người dùng `AGENCY`, phạm vi ngầm là
`PartnerId` của tài khoản (không cần mã quyền riêng, giống ADR-044). Cổng khách hàng (ADR-082): `GET /customer/me/penalty-notices` – chỉ
thông báo phạt **đã phát hành** của giao dịch của chính khách.

## 8. Vai trò mẫu × nhóm quyền

Nhóm quyền: **G1** quản trị nền tảng (`core.user/role/roleassignment`, `sec`, `core.integration`, `ai.provider/agent`) · **G2** tổ chức &
quy tắc (`core.legalentity`, `core.rule.*`, `core.period`) · **G3** dự án & mốc · **G4** pháp lý & Sales Gate · **G5** sản phẩm ·
**G6** giá/chính sách/mẫu lịch · **G7** CRM · **G8** PII & xuất khách hàng · **G9** giao dịch · **G10** duyệt bán hàng (`sal.*.approve`) ·
**G11** hợp đồng · **G12** lịch & công nợ (`col`) · **G13** tiền & ngân hàng (`pay`) · **G14** báo cáo (`rpt`) · **G15** AI (`ai.assistant.use`).

Ký hiệu: `—` không · `V` xem · `C` tạo/thao tác · `M` quản lý · `X` xác nhận/xác minh · `A` duyệt · `R` xem kể cả nhạy cảm/chưa phát hành.

| Vai trò (mã) | Phạm vi mặc định | G1 | G2 | G3 | G4 | G5 | G6 | G7 | G8 | G9 | G10 | G11 | G12 | G13 | G14 | G15 |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Chủ tịch/CEO (`CEO`) | `all` | — | A | A | A | V | R·A | V | — | V | A | A | V | V | R | ✔ |
| CFO (`CFO`) | `all` | — | M·A | V | V | V | R·A | V | — | V | A | V | A | A·M | R·M | ✔ |
| Kế toán trưởng (`CHIEF_ACCOUNTANT`) | `legalEntityIds` | — | M | V | — | V | V | V | — | V | — | V | M·A | M | R·M | ✔ |
| Kế toán (`ACCOUNTANT`) | `legalEntityIds` | — | V | — | — | V | V | V | — | V | — | V | M | C | V | ✔ |
| Thủ quỹ (`CASHIER`) | `legalEntityIds` | — | — | — | — | — | — | — | — | V | — | — | V | C | V | — |
| GĐ Đầu tư (`INVESTMENT_DIRECTOR`) | `all` | — | V | M | V·R | V | V | — | — | V | — | — | — | — | V | ✔ |
| Chuyên viên đầu tư (`INVESTMENT_ANALYST`) | `assignedProjects` | — | — | V | V | V | — | — | — | — | — | — | — | — | V | ✔ |
| Pháp chế (`LEGAL`) | `legalEntityIds` | — | M | V | M·X | V | V·A¹ | V | R | V | A² | M·X | V | — | V | ✔ |
| GĐ Dự án (`PROJECT_DIRECTOR`) | `assignedProjects` | — | — | M·X | V | V | — | — | — | V | — | — | V | — | V | ✔ |
| Kỹ sư giám sát (`SITE_ENGINEER`) | `assignedProjects` | — | — | C | — | V | — | — | — | — | — | — | — | — | — | ✔ |
| GĐ Kinh doanh (`SALES_DIRECTOR`) | `legalEntityIds` hoặc `projectIds` | — | M³ | V | V | M | R·M | M | C⁴ | M | A | A | V | — | R·M | ✔ |
| Trưởng nhóm Sale (`SALES_LEAD`) – gói 2 phân công | `projectIds` (G5/G6) + `projectIds ∧ departmentIds` | — | — | V | V | V | V | M | C⁵ | M | — | V | V | — | V | ✔ |
| Sale (`SALES`) – gói 2 phân công | `projectIds` (G5/G6) + `projectIds ∧ own` | — | — | V | V | V | V | C | C⁵ | C | — | V | V | — | V | ✔ |
| Sale Admin (`SALES_ADMIN`) | `projectIds` hoặc `legalEntityIds` | — | — | M | V | M | R·M | M | R | M | — | M | C | — | V | ✔ |
| Marketing (`MARKETING`) | `legalEntityIds` | — | — | V | — | V | V | M (lead) | C⁶ | — | — | — | — | — | M | ✔ |
| CSKH (`CUSTOMER_CARE`) | `legalEntityIds` | — | — | V | — | V | — | M | C⁵·R⁷ | V | — | V | M (nhắc nợ) | — | V | ✔ |
| Kiểm soát nội bộ (`INTERNAL_CONTROL`) | `all` (chỉ đọc) | V | V | V | V | V | R | V | — | V | — | V | V | V | V + querylog | ✔ |
| Quản trị hệ thống (`SYSTEM_ADMIN`) | `all` (chỉ G1) | M | V | — | — | — | — | — | — | — | — | — | — | — | — | — |
| Đại lý (`AGENCY_ADMIN`/`AGENCY_SALES`) – E4 | ngầm `PartnerId` (+ `own`) | — | — | — | — | `agy.portal.*` | | | | | | | | | | — |
| Khách hàng (`CUSTOMER_PORTAL`) – E7 | ngầm `CustomerId` | — | — | — | — | — | — | — | — | `cs.portal.*` | | | | | | — |

¹ đồng duyệt mẫu lịch thanh toán (trần thu) · ² `sal.contracttransfer.approve` · ³ `core.rule.manage` nhóm `SALES` · ⁴ `crm.customer.export`,
`crm.ownership.override` · ⁵ `crm.customer.contact.view` · ⁶ xuất chỉ khách có đồng ý marketing · ⁷ trưởng CSKH có `crm.customer.pii.view`.

Vai trò bàn giao & bảo hành (M21, E7) – nhóm quyền **G16** = `hdo.*`, `prop.status.change` (chiều Construction/Handover/Occupancy):

| Vai trò (mã) | Phạm vi mặc định | G3 | G5 | G7 | G8 | G9 | G12 | G16 | Ghi chú |
|---|---|---|---|---|---|---|---|---|---|
| Trưởng bộ phận bàn giao (`HANDOVER_MANAGER`) | `projectIds` / `assignedProjects` | V | V + đổi trạng thái | V | C⁵ | V | V | M·X·A (eligibility.confirm, defect.verify, minutes.approve/sign, handover.complete, config) | Cần `core.SigningAuthority` để ký biên bản |
| Cán bộ bàn giao (`HANDOVER_STAFF`) | `projectIds ∧ own` (+ gói `projectIds` để xem kế hoạch) | V | V | V | C⁵ | V | V | C (plan.view, eligibility.prepare, appointment, inspection, defect.manage, minutes.draft, warranty.manage) | Không confirm/verify/complete |
| Kỹ thuật viên (`TECHNICIAN`) | `assignedProjects` | V | V | — | — | — | — | C·X (inspection, defect.manage, defect.verify – lỗi không do mình ghi nhận sửa, warranty.manage) | Không thấy giá/thanh toán |
| Nhà thầu (`CONTRACTOR`, UserType `VENDOR`) | ngầm `AssignedPartnerId = PartnerId` | — | — | — | — | — | — | `hdo.portal.defect.*` | Chỉ lỗi/bảo hành giao cho mình |

- **Gói vai trò** (role bundle): vì ScopeJson gắn với phân công (áp cho mọi quyền của vai trò), Sale cần 2 vai trò với 2 phạm vi:
  `SALES_CATALOG` (`prop.*.view`, `prj.project.view`, `lgl.salesgate.view` – phạm vi dự án) và `SALES` (CRM/giao dịch – phạm vi `own`). UI
  gán gói tạo 2 phân công trong một thao tác. `prop.Property` không có neo `Owner` nên phân công `own` không cấp được giỏ hàng (đúng ý đồ).
- Tenant được sửa vai trò mẫu; thay đổi vai trò có quyền `C` đi qua workflow `ROLE_ASSIGNMENT` (§9).

## 9. Phân tách nhiệm vụ (SoD)

**Động (theo chứng từ)** – cùng một bản ghi không được cùng một người làm hai bước:

| # | Bước 1 | Bước 2 (xung đột) | Điểm thực thi | Ghi chú |
|---|---|---|---|---|
| 1 | Lập/trình bảng giá (`CreatedBy` của `PriceListVersion`) | `prop.pricelist.approve` | Workflow loại trừ người trình + **CHECK `ApprovedBy <> CreatedBy`** (đề xuất thêm, §11) | |
| 2 | Lập chính sách / mẫu lịch | `.approve` tương ứng | Workflow + CHECK (đề xuất) | |
| 3 | `core.rule.manage` lập phiên bản | `core.rule.approve` | Workflow + CHECK `ApprovedBy <> CreatedBy` trên `core.BusinessRuleVersion` | 02 §2 nêu quy tắc, chưa có CHECK |
| 4 | Nhập hồ sơ pháp lý | Xác minh | **DB CHECK `VerifiedBy <> CreatedBy`** (đã có ở 02) | |
| 5 | `lgl.salesgate.prepare` | `lgl.salesgate.confirm` | **DB CHECK `ConfirmedBy <> PreparedBy`** (đã có) | |
| 6 | Người xác nhận bất kỳ `SalesGateCheck` của phân khu | Người duyệt `SalesGateDecision` | Service (so với `ChecksSnapshotJson`) + workflow | Đề xuất |
| 7 | Báo cáo mốc | Xác nhận mốc | **DB CHECK `ConfirmedBy <> ReportedBy`** (đã có) | |
| 8 | Lập báo giá / Sale phụ trách giao dịch | `sal.quotation.approve` | Workflow loại trừ `CreatedBy` và `Transaction.SalesUserId` | |
| 9 | Đề nghị hủy / Sale phụ trách | `sal.transaction.cancel.approve` | Workflow loại trừ | |
| 10 | Soạn HĐ / Sale phụ trách | `ctr.contract.approve` | Workflow loại trừ | |
| 11 | Lập phiếu thu | `pay.statement.match` cho chính phiếu đó | Service (`ReceiptVoucher.CreatedBy ≠ me`) | SECURITY §4 |
| 12 | Phân bổ phiếu thu | Đảo phân bổ | Service + step-up | |
| 13 | Lập hoàn tiền / miễn giảm | Duyệt | Workflow loại trừ | |
| 14 | Tính hoa hồng (E4) | Duyệt chi hoa hồng | Workflow + CHECK | Khai báo trước |
| 15 | Người được gán vai trò | Người gán | Service: không tự sửa phân công của mình; vai trò có quyền `C` cần người duyệt thứ hai (workflow `ROLE_ASSIGNMENT`) | |
| 16 | `hdo.eligibility.prepare` (người lập hồ sơ đủ điều kiện) | `hdo.eligibility.confirm` | **DB CHECK `ConfirmedBy <> PreparedBy`** trên `hdo.EligibilityCheck` | |
| 17 | Người ghi nhận lỗi đã sửa (`hdo.DefectAction` FIX `PerformedBy`/`PerformedByPartnerId`, kể cả nhà thầu) | `hdo.defect.verify` | **Service + trigger kiểm tra: `hdo.Defect.VerifiedBy` ≠ `PerformedBy` của action FIX cuối** (khác bảng nên không dùng CHECK cột) + service: người verify cũng ≠ người tạo lỗi khi tenant bật chế độ nghiêm | |
| 18 | – | `hdo.handover.complete` | **Điều kiện cứng** (service + CHECK trạng thái): chỉ hoàn tất khi biên bản ở trạng thái đã ký (chữ ký CĐT + khách, có `SignedDocumentId`) và hồ sơ đủ điều kiện đã `CONFIRMED`; người soạn biên bản ≠ người duyệt biên bản (workflow) | Không phải cặp người, là ràng buộc trình tự |
| 19 | Danh tính AI | Mọi `*.approve`, `*.confirm`, `*.verify` | Registry đánh dấu `HumanOnly`; gán vào user `SYSTEM` bị từ chối; Policy Engine chặn | AI không bao giờ duyệt |

**Tĩnh (theo vai trò, kiểm tra khi gán)** – cảnh báo (W) hoặc chặn (B), tenant có thể nâng W thành B:

| Cặp quyền trên cùng một người, cùng pháp nhân | Mức |
|---|---|
| `pay.receipt.create` + `pay.statement.match` | W |
| `pay.bank.manage` + `pay.receipt.create` | B |
| `pay.refund.create` + `pay.refund.approve` | W (động #13 vẫn chặn) |
| `sal.transaction.hold` + `col.receipt.allocate` | B (Sale không phân bổ tiền) |
| `core.roleassignment.manage` + bất kỳ quyền nghiệp vụ `C` | B |
| `prop.pricelist.manage` + `prop.pricelist.approve` | W |

Vi phạm SoD động ⇒ 409 `SOD_VIOLATION` (mã chính xác đồng bộ với `06-API-SPEC.md`), audit `sec.SecurityEvent`.

**Tự duyệt theo quy trình (ADR-129).** Các cặp "Workflow loại trừ" ở bảng động (#1–#3 trừ quy tắc nghiệp vụ, #6, #8–#10, #13, #14, phần duyệt biên bản ở #18 và mọi loại chứng từ khác đi qua `wf`) chỉ là mặc định: định nghĩa quy trình có thể bật `AllowSelfApproval`, khi đó người trình / người liên quan được duyệt chính chứng từ của mình (giá trị chụp lại lúc trình; một người vẫn chỉ duyệt một cấp; vẫn cần quyền `.approve`, step-up, HumanOnly). Lịch sử đánh dấu `IsSelfApproval`, CHECK của bảng chứng từ chấp nhận `SelfApproved = 1`.
- **Không bao giờ bật được:** `ROLE_ASSIGNMENT` (#15), `AI_DATA_POLICY`, `BUSINESS_RULE` (#3) → `WF_SELF_APPROVAL_NOT_ALLOWED_FOR_TYPE`.
- **Không chịu ảnh hưởng** (kiểm soát hai người ngoài quy trình): #4, #5, #7, #11, #12, #16, #17, ghi sổ / đảo bút toán, khấu hao, đổi tài khoản ngân hàng nhà cung cấp, phát hành đơn mua (`PUR_SELF_ISSUE`), đối soát và các kiểm tra SoD tĩnh ở bảng dưới.

## 10. Chiến lược kiểm thử phân quyền

| Lớp | Nội dung | Công cụ |
|---|---|---|
| Unit | `ScopeJson` validator (mọi ví dụ §3.2 + ca sai), `ResolvedScope.Allows`, biên dịch predicate (snapshot SQL), phân loại trường, ma trận SoD tĩnh | xUnit |
| Integration – tenant thứ hai | Seed chuẩn 2 tenant × 2 pháp nhân × 2 dự án × 2 phòng × đại lý; **mọi repository** chạy với ngữ cảnh tenant 1 không trả dòng tenant 2 – kể cả khi xóa điều kiện `TenantId` trong SQL (RLS bắt) | Testcontainers |
| Integration – ngoài phạm vi | Với mỗi endpoint có `{id}`: user có quyền nhưng sai phạm vi ⇒ 404 cùng body với id không tồn tại; user không quyền ⇒ 403; tham chiếu gián tiếp sai phạm vi ⇒ 404 | Test sinh từ danh mục endpoint (OpenAPI) |
| Integration – RLS | T-RLS-01…09 (§4.7) | Testcontainers |
| Field policy | Snapshot JSON của DTO theo 3 hồ sơ quyền (không quyền / contact / pii); xuất tệp; semantic với trường nhạy cảm; AI tool output | xUnit + Verify |
| Step-up & SoD | Mỗi quyền SU bị từ chối khi MFA cũ; mỗi cặp SoD động ⇒ 409 | Integration |
| Cache | Thu hồi phân công ⇒ request kế tiếp trên instance khác bị từ chối trong ≤ 1 s (2 instance API + Redis trong compose test) | Integration |
| Architecture | (1) Mọi bảng `biz` có `EntityScopeDescriptor`; (2) mọi repository đọc bảng có descriptor gọi `PredicateAsync`/`EnsureInScopeAsync` (phân tích Roslyn + quét SQL); (3) bảng miễn RLS chỉ được truy vấn trong `Platform.Identity`; (4) mọi permission có `Risk`, `AllowedUserTypes`, mô tả i18n; mọi quyền `.approve/.confirm/.verify` có `HumanOnly`; (5) mọi endpoint có `[Authorize]` + nhóm route khớp `UserType` | NetArchTest, quét SQL |
| E2E | Cổng đại lý/khách hàng: đổi id trên URL sang đối tượng không được cấp ⇒ trang 404 | Playwright |
| Pentest/DAST | IDOR, leo thang dọc/ngang, header `X-Legal-Entity-Id` giả | Trước go-live (SECURITY §8) |

## 11. Thay đổi so với ConBase & điểm cần cập nhật ở tài liệu khác

| # | Nội dung | Tác động |
|---|---|---|
| 1 | `ScopeType` đơn (TENANT/COMPANY/BRANCH/DEPARTMENT/PROJECT/ASSIGNED_PROJECTS/OWN) → `ScopeJson` đa chiều; `DEPARTMENT` không còn bị gộp vào ASSIGNED_PROJECTS (lỗi ConBase `AuthorizationService.cs:97`) | Port `AuthorizationService` |
| 2 | `IsTenantAdmin` không còn = mọi quyền | Port + migration dữ liệu vai trò |
| 3 | Cache `IMemoryCache` + `TenantVersions` tĩnh → Redis + pub/sub | SEC-07 |
| 4 | `Branch` (có trong SECURITY §4) **không** là chiều phạm vi v1 vì `prj.Project` không có `BranchId` | Thêm khi có nhu cầu |
| 5 | Đề xuất **bổ sung `crm.CustomerProjectLink`** (`line`: CustomerId, ProjectId, LegalEntityId, LinkReason, FirstLinkedAt; U(CustomerId, ProjectId)), duy trì từ Lead/Opportunity và sự kiện `Transaction.Created` – để neo phạm vi dự án cho khách hàng | 02 §6 |
| 6 | Đề xuất CHECK `ApprovedBy IS NULL OR ApprovedBy <> CreatedBy` trên `prop.PriceListVersion`, `prop.SalesPolicy`, `prop.PaymentPlanTemplate`, `core.BusinessRuleVersion`, `ctr.ContractTemplate` | 02 |
| 7 | Đề xuất phi chuẩn hóa `SubdivisionId`, `SalesUserId`, `SalesChannel`, `AgencyPartnerId` lên `ctr.Contract` và `col.PaymentSchedule`; thêm `LegalEntityId` cho `col.Installment` và `col.InstallmentAllocation` (bảng tiền đang là `line` ⇒ RLS chỉ tenant) | 02 §8–§9 |
| 8 | `rpt.DataSource`: đổi `CompanyColumn` → `LegalEntityColumn`, thêm cột neo phạm vi (§4.5); `rpt.DataSourceField.Classification` (§5.2) | Port Analytics |
| 9 | Chính sách hiển thị lịch sử giao dịch cho bên đã chuyển nhượng HĐ (cổng khách hàng) | BQ-71 |
