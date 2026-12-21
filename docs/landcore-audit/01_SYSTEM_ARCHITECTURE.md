# 01 – KIẾN TRÚC HỆ THỐNG HIỆN TẠI (Agent 09 – ERP Software Architect & Database)

> Phạm vi: bản đồ kiến trúc **như đang chạy** (as-implemented) của LandCore (mã LandBase) tại nhánh audit, đối chiếu với các nguyên tắc ERP
> (đa công ty, đa dự án, audit trail, phân quyền, nhất quán dữ liệu). Mọi con số dưới đây lấy từ code / CSDL thật (lệnh đã chạy được ghi ở §9).
> Phát hiện chi tiết về CSDL: `05_DATABASE_AUDIT.md`; ma trận quyền: `10_PERMISSION_MATRIX.md`; rủi ro kỹ thuật: `13_RISK_REGISTER.md`.

## 1. Tổng quan

| Hạng mục | Hiện trạng (bằng chứng) |
|---|---|
| Kiểu kiến trúc | **Modular monolith** .NET 8 (`LandBase.sln`): 3 host (`src/Hosts/LandBase.Api`, `LandBase.Worker`, `LandBase.Migrator`), 14 project nền tảng (`src/Platform/*`), 1 shared kernel (`src/BuildingBlocks/LandBase.SharedKernel`), 19 phân hệ nghiệp vụ (`src/Modules/*`, mỗi phân hệ có project `*.Contracts` để phân hệ khác tham chiếu). |
| Truy cập dữ liệu | Dapper + SQL viết tay, `RepositoryBase` (`src/Platform/LandBase.Platform.Data/RepositoryBase.cs`) luôn truyền transaction hiện hành; một kết nối / một scope (`DbSession`). Không dùng ORM ⇒ không có lazy-load N+1 ẩn, nhưng mọi truy vấn là trách nhiệm từng phân hệ. |
| CSDL | SQL Server (2016+; chế độ tương thích 2014 – ADR-106). **207 bảng / 31 schema**, 1.048 FK, 931 index (361 unique, 137 unique có lọc), 903 CHECK, 87 trigger, 23 view, 12 stored procedure, 27 sequence, 26 security policy RLS. Schema sinh từ `database/model/landbase.model.mjs` (V001–V004) + 61 migration viết tay V100–V164. |
| Frontend | React 18 + Vite + TypeScript + TanStack Query + Zustand (`web/`); 28 thư mục phân hệ `web/src/modules/*`, nền tảng UI `web/src/platform/*`, design system `web/src/design-system`, 3 cổng ngoài (khách hàng, đại lý, nhà cung cấp). |
| API | REST `/api/v1/{schema}/…`, envelope chuẩn (`Envelope.Ok/Created`, lỗi `ApiResponse.Fail`). **699 endpoint** (286 GET, 335 POST, 66 PUT, 12 DELETE) khai báo trong `src/Hosts/LandBase.Api/*Endpoints.cs`. |
| Xử lý nền | Hangfire trên SQL Server (schema `hangfire`), chỉ chạy trong Worker; job định kỳ (`outbox-dispatch` mỗi phút, `workflow-sla` 15 phút, `idempotency-cleanup` hằng giờ, `sal-hold-expiry`, `col-installment-status`, `prop-price-activation`, `agy-commission-recalc`, `notification-email`, …) qua `ScheduledJobRunner` (`[DisableConcurrentExecution]`, không retry – job idempotent). |
| Tích hợp nội bộ | Transactional **Outbox** (`core.OutboxMessage`) + **Inbox** (`core.InboxMessage`) – giao ít nhất một lần, handler idempotent theo (Handler, EventId) (`src/Platform/LandBase.Platform.Integration/OutboxDispatcher.cs`). |
| AI | `Platform.AI*`: gateway, guardrails, công cụ chỉ đọc + nháp; AI không ghi CSDL nghiệp vụ, không duyệt (quyền `HumanOnly`). |

## 2. Sơ đồ thành phần

```mermaid
flowchart LR
  subgraph Client["Trình duyệt"]
    SPA["SPA nội bộ (React)\nweb/src/shells/internal"]
    CP["Cổng khách hàng"]
    AP["Cổng đại lý"]
    VP["Cổng nhà cung cấp"]
  end
  subgraph API["LandBase.Api (ASP.NET Core)"]
    MW1["ExceptionHandler\n(AppExceptionHandler + SqlErrorTranslator – ADR-120)"]
    MW2["RateLimiter · JWT / X-Api-Key"]
    MW3["RequestContextMiddleware\nphiên DB · UserType gate · pháp nhân (X-Legal-Entity-Id)"]
    MW4["IdempotencyMiddleware\n(POST: Idempotency-Key)"]
    EP["699 endpoint\n/api/v1/{schema}/…"]
    MW1 --> MW2 --> MW3 --> MW4 --> EP
  end
  subgraph Mods["Phân hệ nghiệp vụ (src/Modules)"]
    M["M02…M21: Project, Land, Legal, Property, Crm, Sales, Agency, Marketing,\nContract, Collection, Accounting/Finance, Budget, Procurement,\nConstruction, Asset, Handover, CustomerService, Hr, Reporting"]
  end
  subgraph Plat["Nền tảng (src/Platform)"]
    AUTHZ["Authorization\nPermissionChecker · scope · SoD"]
    ID["Identity\nphiên, MFA, step-up, API key"]
    RULES["Rules\nquy tắc nghiệp vụ có phiên bản + duyệt"]
    WF["Workflow\nduyệt 4 mắt, SLA"]
    DATA["Data\nDbSession → SESSION_CONTEXT · AuditWriter · Migrator"]
    INT["Integration\nOutbox / Inbox"]
    DOC["Documents\nlưu trữ, quét mã độc, mẫu DOCX"]
    NOTI["Notifications\nemail, SMS, Zalo, realtime, automation"]
    FORM["Formulas\nđộng cơ công thức"]
    AI["AI\ngateway, guardrails"]
  end
  DB[("SQL Server\nRLS tenant + pháp nhân\n207 bảng / 31 schema")]
  W["LandBase.Worker\nHangfire jobs"]
  MIG["LandBase.Migrator\n(chỉ thành phần được đổi schema)"]
  Client --> API
  EP --> Mods
  Mods --> Plat
  Mods -- "*.Contracts" --> Mods
  Plat --> DB
  Mods --> DB
  W --> INT --> Mods
  W --> DB
  MIG --> DB
```

## 3. Phân lớp & ranh giới (đã kiểm chứng)

| Lớp | Quy tắc | Cách cưỡng chế |
|---|---|---|
| Host | Chỉ ghép nối, middleware, đăng ký endpoint. Không chứa nghiệp vụ. | Review; endpoint gọi service (`Envelope.Ok(http, await svc…)`). |
| Phân hệ | Chỉ truy vấn **schema của mình**; tham chiếu phân hệ khác qua `*.Contracts` (interface/DTO/sự kiện). `core.AppUser` chỉ do `Platform.Identity` truy vấn. | `tests/LandBase.ArchitectureTests` (kiểm tra chuỗi SQL theo schema). |
| Nền tảng | Không phụ thuộc phân hệ; phân hệ đăng ký quyền / quy tắc / loại chứng từ workflow vào `IModuleRegistry`. | `ModuleRegistry` kiểm tra lúc khởi động (approve ⇒ HumanOnly; loại chứng từ ⇒ quyền duyệt Critical + HumanOnly). |
| CSDL | Bất biến nghiệp vụ cuối cùng: CHECK, unique có lọc ("một X đang hiệu lực"), trigger chuyển trạng thái, stored procedure tiền (phân bổ, hoàn), RLS. | Migration; test tích hợp trên SQL Server thật. |

**Logic đặt sai lớp (phát hiện):** không thấy nghiệp vụ trong host. Ngược lại, một số bất biến **chỉ có ở CSDL** (ví dụ `col.usp_AllocateReceipt` THROW 51094) nhưng ứng dụng không dịch lỗi ⇒ người thua cuộc đua nhận 500 (đã sửa ở nền tảng – §6). Hàm tiện ích nhập liệu `Input` bị nhân bản ở **16 phân hệ** (`*/Common.cs`, 17 bản `RowVersion(string)`) – trùng lặp, nguy cơ lệch quy tắc kiểm tra; đề xuất gom về SharedKernel (ghi ở 13_RISK_REGISTER R-09).

## 4. Luồng một yêu cầu ghi (POST) – điểm kiểm soát

```mermaid
sequenceDiagram
  autonumber
  participant U as Người dùng (SPA)
  participant API as API pipeline
  participant ID as Identity / Authorization
  participant S as Service phân hệ
  participant DB as SQL Server
  U->>API: POST + Bearer + X-Legal-Entity-Id + Idempotency-Key
  API->>ID: kiểm phiên trong DB (thu hồi / stamp / khóa), UserType gate, MFA/đổi mật khẩu
  ID-->>API: CurrentUser + LE_ctx = header ∩ membership (ghi: đúng 1 pháp nhân)
  API->>DB: core.IdempotencyRecord (tenant, user, key) – chiếm khóa, hash(path+query+LE+body)
  API->>S: gọi service
  S->>ID: permissions.Ensure(quyền) (+ step-up nếu Critical)
  S->>DB: InTransaction: SELECT … WITH (UPDLOCK) / UPDATE … WHERE RowVersion=@rv / INSERT (unique có lọc)
  DB-->>DB: RLS: FILTER + BLOCK theo SESSION_CONTEXT (TenantId, LegalEntityIds) read-only
  S->>DB: core.AuditLog + core.OutboxMessage (cùng transaction)
  S-->>API: DTO
  API->>DB: lưu phản hồi 2xx 24h (phát lại cho cùng khóa)
  API-->>U: 201/200 (hoặc lỗi chuẩn: 4xx có mã nghiệp vụ, 500 chỉ trace id)
```

## 5. Đa tenant – đa pháp nhân – đa dự án

- **Tenant (tập đoàn / khách hàng thuê phần mềm)**: mọi bảng nghiệp vụ có `TenantId`; 180/184 bảng có TenantId được RLS lọc (4 ngoại lệ có lý do ghi trong model: `core.AppUser`, `core.UserSession`, `core.ApiClient` – tra cứu trước khi biết tenant; `doc.ShareLink` – liên kết ẩn danh). Phiên SQL ghi `SESSION_CONTEXT` **read-only** ngay khi mở kết nối (`DbSession.cs`), không có ngữ cảnh ⇒ không thấy dòng nào (fail-closed). Bypass hệ thống cần **đồng thời** cờ `IsSystem` và login thuộc role `landbase_system` (chỉ Worker).
- **Pháp nhân (công ty dự án / công ty con)**: 85 bảng có `LegalEntityId`, 72 bảng RLS theo (tenant, pháp nhân). Ngữ cảnh pháp nhân = header `X-Legal-Entity-Id` (phải thuộc membership, nếu không ⇒ `LEGAL_ENTITY_FORBIDDEN`); không header = pháp nhân mặc định của người dùng; `ALL` (xem gộp) chỉ cho yêu cầu đọc và cần quyền `core.legalentity.group_view`; ghi luôn đúng một pháp nhân (`LegalEntityContext.cs`, kiểm chứng T-A09-03). 13 bảng có LegalEntityId nhưng chỉ RLS theo tenant (danh sách và lý do ở 05 §4) – dịch vụ lọc thêm.
- **Dự án**: phạm vi dự án ở lớp ứng dụng (`RoleAssignment.ScopeJson` → `ProjectAccess` của từng phân hệ), không ở RLS.
- **Đa mô hình kinh doanh**: hiện chưa có cấu hình "mô hình doanh nghiệp" ở nền tảng – A01 bổ sung (ADR-112). Kiến trúc hiện tại cho phép tùy biến qua: quy tắc nghiệp vụ có phiên bản (`core.BusinessRuleVersion`), workflow cấu hình theo loại chứng từ/biến thể, danh mục tenant (ADR-082), trường tùy chỉnh (ADR-079/096), công thức (ADR-091), automation (ADR-081).

## 6. Nhất quán & đồng thời (concurrency) – hiện trạng và điều chỉnh

| Cơ chế | Hiện trạng | Đánh giá |
|---|---|---|
| Optimistic (rowversion) | 162/207 bảng có `rowversion`; cập nhật yêu cầu `rowVersion` (thiếu ⇒ 428 `ROW_VERSION_REQUIRED`, lệch ⇒ 409 `CONCURRENCY_CONFLICT`). | Tốt. PUT không cần Idempotency-Key vì đã có rowVersion. |
| Pessimistic | `WITH (UPDLOCK, ROWLOCK)` khi đọc-để-sửa (~140 chỗ), `HOLDLOCK` cho "kiểm tra rồi chèn", `sp_getapplock` cho hạn mức (giữ chỗ theo nhân viên/đại lý). | Tốt; không dùng SERIALIZABLE toàn transaction. |
| Unique có lọc "một X đang hiệu lực" | 137 index (ví dụ `sal.Transaction(PropertyId) WHERE IsActive=1` – một giao dịch sống/căn; `sal.Hold`, `sal.Deposit`, `ctr.Contract`, `col.PaymentSchedule IsCurrent`, `prop.PriceListVersion ACTIVE`, `wf.WorkflowInstance PENDING`, `fin.Payment PAID`…). | Tốt – CSDL là trọng tài cuối cùng khi hai người tranh cùng căn. |
| Tiền | Phân bổ/hoàn qua stored procedure với UPDATE có điều kiện (`AllocatedAmount + @x <= Amount`), CHECK `AmountPaid+AmountWaived <= AmountDue`. | Không thể phân bổ vượt kể cả khi ứng dụng sai. |
| Lỗi CSDL khi tranh chấp | **Trước audit**: THROW 5xxxx / deadlock 1205 / unique 2601-2627 không được phân hệ bắt ⇒ **500 INTERNAL_ERROR** và khóa Idempotency bị treo "đang xử lý" 24h. | **Đã sửa (ADR-120)**: `SqlErrorTranslator` (Platform.Data) + 1 dòng trong `AppExceptionHandler`: THROW "MÃ: …" ⇒ 422 với mã đó, 1205 ⇒ 409 `CONCURRENCY_CONFLICT`, 2601/2627 ⇒ 409 `CONFLICT`; mọi lỗi khác vẫn 500. Kiểm chứng bằng T-A09-04. |
| Idempotency | Mọi POST đã đăng nhập (trừ auth/security/AI) bắt buộc khóa (428 nếu thiếu); khóa theo (tenant, user); request hash gồm path, query, pháp nhân, body; 2xx lưu 24h và phát lại; khác body ⇒ 422 `IDEMPOTENCY_KEY_REUSED`; gửi trùng đồng thời ⇒ 409 `IDEMPOTENCY_IN_PROGRESS`; lỗi nghiệp vụ nhả khóa. | Tốt – kiểm chứng T-A09-01. |
| Outbox | Giao ít nhất một lần, inbox chống xử lý lặp, lease 300s, back-off mũ, FAILED sau 10 lần (giữ cho vận hành). | Không bảo đảm **thứ tự** theo aggregate khi có lỗi/ retry ⇒ handler phải chịu được đảo thứ tự (R-05). |
| Isolation | READ COMMITTED (RCSI **tắt** – đã kiểm `sys.databases`). | Người đọc chờ người ghi; báo cáo dài có thể chặn OLTP; deadlock có thể xảy ra ⇒ nay trả 409 thay vì 500 (R-06). |

## 7. Bảo mật & audit trail

- Xác thực: JWT ngắn hạn + refresh cookie `HttpOnly; Secure; SameSite=Strict`, phiên kiểm trong DB mỗi request (thu hồi tức thì), MFA theo vai trò, step-up cho quyền Critical, khóa API cho hệ thống đối tác (chỉ route nội bộ), rate-limit đăng nhập/khóa API/liên kết chia sẻ.
- Phân quyền 6 lớp (05-AUTHORIZATION): UserType gate → quyền chức năng (`permissions.Ensure`) → phạm vi (pháp nhân/dự án) → RLS. 234 quyền (65 Critical, 62 step-up, 68 HumanOnly), 26 loại chứng từ có duyệt 4 mắt – xem `10_PERMISSION_MATRIX.md`.
- SQL injection: quét toàn bộ chuỗi SQL nội suy/ghép (script ở 05 §6): **không** có giá trị từ người dùng được ghép vào SQL; tên cột/bảng động đều lấy từ whitelist (`PropertyStatusRules.Columns`, `SortColumns`, switch trong `AiAdministration`, Studio compiler). Các chỗ ghép `Select + where` đã kiểm khoảng trắng (lỗi kiểu payment-list đã sửa trước đó không còn lặp lại).
- Audit: `core.AuditLog` append-only (runtime bị `DENY UPDATE, DELETE` – V100), ghi trong cùng transaction nghiệp vụ, có CorrelationId; người xem audit chỉ thấy dòng thuộc pháp nhân trong ngữ cảnh **hoặc** dòng không gắn pháp nhân (115/413 lời gọi `audit.WriteAsync` không truyền `legalEntityId` – phần lớn là dữ liệu cấp tenant hợp lệ; các chỗ nên gắn pháp nhân được chuyển cho chủ phân hệ, xem 05 §7).
- Lỗi: 500 không bao giờ trả thông điệp/stack/SQL, chỉ trace id (`ErrorHandling.cs`).

## 8. Hiệu năng & cache

- Không có cache phân tán; quyền được đọc **một lần mỗi request** (truy vấn đồng bộ trong `PermissionChecker.LoadGrants`), quy tắc nghiệp vụ đọc mỗi lần dùng – đúng (thu hồi có hiệu lực ngay) nhưng tốn round-trip; chấp nhận được ở quy mô hiện tại (R-08).
- Mọi FK (trừ cột kỹ thuật TenantId/CreatedBy/UpdatedBy) đều có index hỗ trợ (0 FK thiếu index – truy vấn catalog ở 05 §3). Danh sách phân trang `OFFSET/FETCH` + `COUNT` riêng.
- N+1: các danh sách nạp chi tiết theo lô (`WHERE Id IN @ids`), không thấy vòng lặp truy vấn theo dòng trên đường nóng đã đọc (Sales, Collection, Property). Các job (commission recalc, installment status) duyệt theo tenant – chấp nhận được.

## 9. Bằng chứng / lệnh đã chạy

- Đếm bảng/FK/index/RLS: CSDL tạo bằng `LandBase.Migrator` (61 migration, cơ sở `a09_audit` trên SQL Server test) + truy vấn catalog (`sys.tables`, `sys.foreign_keys`, `sys.indexes`, `sys.security_predicates`).
- Danh mục quyền: `docs/landcore-audit/tools/permdump` (gọi `LandBaseModules.Build()`), sinh ma trận bằng `tools/gen_permission_matrix.py`.
- Endpoint: đếm `Map{Get,Post,Put,Delete}(` trong `src/Hosts/LandBase.Api`; danh sách GET thật lấy từ `EndpointDataSource` trong T-A09-02.
- Kiểm thử chéo phân hệ: `tests/LandBase.IntegrationTests/AuditPlatformTests.cs` – kết quả ở `05_DATABASE_AUDIT.md` §8.
