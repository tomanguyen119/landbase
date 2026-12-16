# 01 – Kiến trúc tổng thể & sơ đồ phân hệ

> Phase 2 – System Design · 16/12/2026 · Căn cứ: ADR-001…010, tài liệu Phase 1 (`docs/architecture`).

## 1. Ngữ cảnh hệ thống (C4 – Level 1)

```mermaid
flowchart LR
  subgraph Users[Người dùng]
    EXE[Ban điều hành] --- FIN[Tài chính – Kế toán] --- INV[Đầu tư – Pháp lý – Dự án] --- SAL[Kinh doanh – Marketing – CSKH]
  end
  AG[Đại lý / sàn F1-F2] -->|Cổng đại lý| LB
  CU[Khách hàng] -->|Cổng khách hàng| LB
  Users -->|Web/PWA| LB[(LandBase ERP)]
  LB <--> BANK[Ngân hàng / SePay / VA]
  LB <--> EINV[Hóa đơn điện tử]
  LB <--> ESIGN[Chữ ký số]
  LB <--> MSG[SMS / Zalo ZNS / Email]
  LB <--> HR[HrOnline]
  LB <--> AI[Nhà cung cấp AI: Anthropic / OpenAI / Gemini / self-hosted]
  LB <--> ADS[Facebook / Zalo / Website forms – nguồn lead]
  LB -.tùy chọn.-> CB[ConBase – công ty xây dựng của tập đoàn]
```

## 2. Container (C4 – Level 2)

```mermaid
flowchart TB
  B[Browser SPA<br/>shell /app /agency /customer] -->|HTTPS JSON, SSE| RP[Reverse proxy<br/>Nginx / IIS]
  RP --> API[LandBase.Api<br/>ASP.NET Core 8]
  API --> DB[(SQL Server<br/>schema theo module + RLS)]
  API --> RD[(Redis<br/>cache quyền, rate-limit, SignalR backplane)]
  API --> OBJ[(Object storage S3/MinIO<br/>tài liệu, xuất tệp)]
  W[LandBase.Worker<br/>Hangfire jobs, outbox dispatcher,<br/>AI run worker, ingest RAG] --> DB
  W --> OBJ
  W --> RD
  API & W --> GW[AI Gateway → nhà cung cấp AI]
  API & W --> EXT[Adapter tích hợp: ngân hàng, HĐĐT, ký số, SMS/Zalo]
  API & W --> OTEL[OpenTelemetry → log/metrics/traces]
```

- **Api** và **Worker** là hai host của cùng một tập module (cùng DLL) – tách để mở rộng độc lập; Worker không phục vụ HTTP công khai
  (trừ webhook ngân hàng nếu cấu hình riêng).
- Không trạng thái trong tiến trình: cache quyền ở Redis (khắc phục SEC-07), job có khóa phân tán (ADR-009) → chạy nhiều instance.

## 3. Cấu trúc solution

```
LandBase.sln
├── src/
│   ├── BuildingBlocks/
│   │   └── LandBase.SharedKernel          AppException→HTTP, ApiResponse, ListQuery, Money, DateRange, StronglyTypedId,
│   │                                      IClock (UTC + giờ VN), Result, Guard
│   ├── Platform/
│   │   ├── LandBase.Platform.Abstractions ICurrentUser, IAuthorizationService, IScopeResolver, IAuditService, INumbering,
│   │   │                                  IOutbox, IBusinessRules, IFileStorage, INotifier, IWorkflow, IClock …
│   │   ├── LandBase.Platform.Data         Dapper connection factory (đặt SESSION_CONTEXT), UnitOfWork, MigrationRunner,
│   │   │                                  SqlBuilder an toàn (sort whitelist), RLS bootstrap
│   │   ├── LandBase.Platform.Identity     Auth, JWT, refresh, MFA, passkey, sessions, step-up    ← ConBase Auth/Identity
│   │   ├── LandBase.Platform.Authorization Permissions registry, roles, Scope Resolver đa chiều, field policy, SoD
│   │   ├── LandBase.Platform.Organization Tenant, LegalEntity, ownership, branch, department, fiscal period
│   │   ├── LandBase.Platform.Workflow     Định nghĩa/phiên bản, DocumentType registry, handler, SLA, ủy quyền
│   │   ├── LandBase.Platform.Documents    Folder, document, version, ACL, IFileStorage (Local/S3)
│   │   ├── LandBase.Platform.Notifications In-app (SignalR), email, SMS/Zalo adapter, template
│   │   ├── LandBase.Platform.Rules        Business Rule Registry (ADR-005)
│   │   ├── LandBase.Platform.Integration  Outbox/Inbox, webhook inbox, adapter registry
│   │   ├── LandBase.Platform.Jobs         Hangfire bootstrap, job registry
│   │   ├── LandBase.Platform.Analytics    Semantic Layer, Report/Dashboard Studio, Export    ← ConBase Analytics
│   │   └── LandBase.Platform.AI           Gateway, Orchestrator, Agents, Tools, Policy, RAG, Eval ← ConBase Ai/AiOs
│   ├── Modules/                           mỗi module = 2 project
│   │   ├── Land/          LandBase.Modules.Land.Contracts      + LandBase.Modules.Land
│   │   ├── Investment/    …Investment.Contracts                + …Investment
│   │   ├── Project/  Legal/  Property/  Marketing/  Crm/  Sales/  Agency/
│   │   ├── Contract/  Collection/  CustomerService/  Construction/  Procurement/  Asset/
│   │   └── Accounting/  Budget/  CashFlow/  Executive/
│   └── Hosts/
│       ├── LandBase.Api                   Program, middleware, controllers của module được nạp qua ApplicationPart
│       └── LandBase.Worker                Hangfire server, dispatcher
├── database/
│   ├── model/landbase.model.mjs + generate.mjs   (nguồn duy nhất – kế thừa DSL ConBase, mở rộng để sinh cả migration tăng dần)
│   ├── migrations/  rollback/  security/  seed/
├── web/                                    React SPA (shell /app, /agency, /customer)
├── tests/
│   ├── LandBase.UnitTests  · LandBase.IntegrationTests (Testcontainers SQL Server)
│   ├── LandBase.ArchitectureTests (NetArchTest + quét SQL)  · LandBase.AiEval  · web/e2e (Playwright)
├── deploy/  docker/ (Dockerfile api/worker/web, compose dev)  iis/ (kế thừa)
└── docs/    architecture/ (Phase 1)  design/ (Phase 2)
```

### 3.1. Cấu trúc bên trong một module

```
LandBase.Modules.Sales.Contracts/        ← thứ duy nhất module khác được tham chiếu
  ISalesQueries.cs, ISalesCommands.cs     interface công khai (DTO bất biến)
  Events/TransactionSigned.cs …           integration events (record, có Version)
  Permissions.cs                          hằng số quyền sal.*
LandBase.Modules.Sales/
  SalesModule.cs                          IModule: RegisterServices, RegisterPermissions, RegisterDocumentTypes,
                                          RegisterJobs, RegisterAiTools, RegisterReportSources
  Domain/      TransactionStatus (máy trạng thái), PriceCalculator (thuần, test được), …
  Application/ TransactionService, HoldService, QuotationService …  (EnsurePermission + Scope + Rules + Audit + Outbox)
  Infrastructure/ SalesRepository (Dapper, SQL chỉ schema sal), EventHandlers/…
  Api/         SalesController (mỏng)
  Ai/          Tools (sal.pipeline, sal.quote_calculate …)
  Sql/         V###__sal_*.sql sinh từ model
```

## 4. Danh mục module, schema và phụ thuộc

| Mã | Module | Schema | Đợt | Phụ thuộc (Contracts) | Nguồn |
|---|---|---|---|---|---|
| PL | Platform (nhiều project) | `core` `sec` `wf` `doc` `ai` `rpt` | F | – | ConBase A/B |
| M02 | Enterprise | `core` (LegalEntity, Ownership…) | F | – | ConBase B |
| M04 | Project | `prj` | E1 | M02 | ConBase B |
| M05 | Legal | `lgl` | E1 | M04 | mới |
| M06 | Property | `prop` | E1 | M04, M05 | mới |
| M08 | Crm | `crm` | E2 | M02 | mới (khung ConBase) |
| M09 | Sales | `sal` | E2 | M06, M08 | mới |
| M11 | Contract | `ctr` | E3 | M09, M08, M06 | mới (sale) / ConBase (mua, E6) |
| M12 | Collection | `col` (+ `pay` tiền) | E3 | M11, M09 | mới + ConBase pay |
| M10 | Agency | `agy` | E4 | M09, M12 | mới |
| M07 | Marketing | `mkt` | E4 | M08 | mới |
| M17 | Accounting | `gl` `fin` | E5 | sự kiện của M09/M11/M12/M13/M15 | ConBase B |
| M03 | Land & Investment | `land` `ivm` | E6 | M04 | mới |
| M15 | Procurement | `pur` `sup` | E6 | M04 | ConBase A |
| M21 | Handover & Warranty (bổ sung theo CR) | `hdo` | E7 (có thể kéo sớm sau E3) | M04, M06, M08, M09, M11, M12 | mới (tái dùng ConBase `acp`/`ops`/`sub.WarrantyClaim` qua sự kiện) – doc 10 |
| M13 | CustomerService | `cs` | E7 | M09, M11, M12, M21 | mới |
| M14 | Construction | `ops` `acp` | E7 | M04, M15 | ConBase A/B |
| M16 | Asset | `ast` | E8 | M17 | ConBase A |
| M18 | Budget & CashFlow | `bud` `cf` | E8 | M04, M12, M17 | ConBase B |
| M01/M19 | Executive & BI | `rpt` (view) | E9 | tất cả (chỉ qua view/semantic) | ConBase A |

```mermaid
flowchart LR
  M02[M02 Enterprise] --> M04[M04 Project] --> M05[M05 Legal] --> M06[M06 Property]
  M04 --> M06
  M02 --> M08[M08 CRM]
  M06 --> M09[M09 Sales]
  M08 --> M09
  M09 --> M11[M11 Contract] --> M12[M12 Collection]
  M09 --> M10[M10 Agency]
  M12 --> M10
  M08 --> M07[M07 Marketing]
  M09 & M11 & M12 -. events .-> M17[M17 Accounting]
  M04 --> M03[M03 Land&Invest]
  M04 --> M15[M15 Procurement] -. events .-> M17
  M09 & M11 & M12 --> M21[M21 Handover&Warranty]
  M21 --> M13[M13 CustomerService]
  M14 -. Construction.* .-> M21
  M21 -. Handover.Completed .-> M17
  M14[M14 Construction] -. Milestone.Confirmed .-> M12
  M17 --> M18[M18 Budget&CashFlow]
  M12 --> M18
```
Mũi tên liền = phụ thuộc Contracts (đồng bộ); nét đứt = chỉ sự kiện. **Cấm vòng phụ thuộc** (architecture test).

## 5. Đường đi của một request

```
HTTP → RP (TLS, HSTS) → Api
  1 ExceptionMiddleware (AppException → mã lỗi chuẩn, traceId; không lộ chi tiết nội bộ)
  2 RateLimiter (Redis) · 3 Authentication (JWT + security stamp + session)
  4 UserTypeGate (INTERNAL/AGENCY/CUSTOMER/VENDOR chỉ gọi nhóm route của mình)
  5 TenantContext (tid từ JWT) · 6 LegalEntityContext (header X-Legal-Entity-Id, kiểm tra thành viên; có thể "ALL" với quyền tập đoàn)
  7 MfaGate / MustChangePassword gate
→ Controller (mỏng) → Application Service:
     EnsurePermission(code) → ScopeResolver.For(entityType, permission) → Rules.Evaluate(...) khi cần
     → UnitOfWork.Begin (SqlConnection mở, sp_set_session_context: TenantId, LegalEntityIds, UserId)
     → Repository (SQL tham số + predicate scope) → Audit → Outbox → Commit
→ ApiResponse { success, data, error{code,message,details}, traceId }
```

## 6. Quy ước kỹ thuật chung (bắt buộc)

| Chủ đề | Quy ước |
|---|---|
| Ngôn ngữ | C# 12/.NET 8, `Nullable` + `TreatWarningsAsErrors` (kế thừa) |
| Truy cập dữ liệu | Dapper, SQL tham số hóa 100%; sort/filter qua whitelist; không EF (thống nhất với mã port) |
| Giao dịch | `IUnitOfWork` theo request lệnh; một lệnh nghiệp vụ = một transaction; outbox ghi cùng transaction |
| Đồng thời | `RowVersion` (409 `CONCURRENCY_CONFLICT`); thao tác tranh chấp (giữ chỗ, phân bổ tiền) dùng `UPDLOCK, ROWLOCK` + ràng buộc unique |
| Thời gian | Lưu UTC `datetime2(3)`; ngày nghiệp vụ `date` theo giờ VN (`IClock.TodayVn`); hạn chót tính theo giờ VN |
| Tiền | `decimal(19,4)`, kèm `CurrencyCode`; làm tròn VND theo quy tắc `PRICE_ROUNDING` (mặc định 0 chữ số, MidpointRounding.AwayFromZero – chờ KTT) |
| Mã lỗi | `MODULE_REASON` viết hoa (vd `SAL_PROPERTY_NOT_AVAILABLE`), thông điệp tiếng Việt từ tài nguyên i18n |
| Đánh số | `INumbering` theo (pháp nhân, mã chứng từ, năm); định dạng cấu hình được (mở rộng ConBase) |
| Xóa | Không xóa cứng chứng từ; danh mục xóa mềm có điều kiện; hủy = trạng thái + bút toán/ghi đảo |
| API | REST `/api/v1/{module}/{resource}`; danh sách có phân trang (`page`, `pageSize ≤ 200`), `sort`, bộ lọc khai báo; idempotency key cho POST tạo chứng từ tiền |
| Sự kiện | Tên `Domain.PastTense` (vd `Transaction.Signed`), payload có `EventId, Version, OccurredAt, TenantId, LegalEntityId, CorrelationId` |
| i18n | Chuỗi UI/lỗi trong tài nguyên (`vi` mặc định, `en` sau) |
| Bí mật | Không trong repo; biến môi trường/Key Vault; dev dùng user-secrets; fail-fast nếu khóa dev ở Production |

## 7. Triển khai & môi trường

| Môi trường | Mục đích | Dữ liệu |
|---|---|---|
| Dev (docker compose) | Phát triển: SQL Server, Redis, MinIO, mock LLM (kế thừa mock OpenAI của ConBase E2E), MailHog | Seed tất định |
| CI | Build, unit, integration (Testcontainers), architecture tests, AI eval (mock + định kỳ mô hình thật), E2E | Seed tất định |
| Test/UAT | Nghiệm thu nghiệp vụ | Dữ liệu thử + dữ liệu chuyển đổi ẩn danh |
| Production | Vận hành | Thật |

Production tham chiếu: 2+ instance Api, 1–2 Worker, SQL Server (Always On, readable secondary cho báo cáo), Redis, MinIO/S3, reverse proxy.
`Database:AutoMigrate=false`; migrate là bước pipeline riêng có sao lưu trước (khắc phục SEC-03).

## 8. Bảng theo dõi port từ ConBase (khởi tạo)

| Thành phần ConBase | Đích LandBase | Thay đổi bắt buộc khi port |
|---|---|---|
| `Conbase.Shared` | SharedKernel | Đổi namespace; thêm Money/StronglyTypedId |
| `Infrastructure/Security`, `Application/Auth`, `Identity` | Platform.Identity | Fail-fast khóa dev; UserType thêm AGENCY, CUSTOMER |
| `AuthorizationService`, `Domain/Permissions` | Platform.Authorization | Scope Resolver đa chiều (05-AUTHORIZATION), cache Redis, permission đăng ký bởi module |
| `Application/Admin` (org, kỳ) | Platform.Organization | Company → LegalEntity, thêm Ownership |
| `Application/Workflow` | Platform.Workflow | DocumentType registry động; bỏ truy vấn thẳng `prj.Project` (qua IScopeResolver/IProjectDirectory) |
| `Application/Documents`, `LocalFileStorage` | Platform.Documents | ACL, S3 storage |
| `Application/Notifications`, `OutboxDispatcher` | Platform.Notifications/Integration | SignalR, template, SMS/Zalo |
| `MigrationRunner`, `database/model` | Platform.Data, database/model | Generator sinh migration tăng dần + kiểm tra lệch |
| `Application/Analytics` (Semantic, Studio) | Platform.Analytics | Nguồn/chỉ tiêu BĐS; chiều LegalEntity |
| `Application/Ai`, `AiOs`, `Infrastructure/Ai` | Platform.AI | Gemini, fallback, streaming, RAG vector, guardrail chung, context |
| `Application/Accounting` (GL TT99) | Modules.Accounting (E5) | PostingRule cấu hình, chiều phân tích, BĐS |
| `pay.*` (phiếu thu, sao kê, SePay) | Modules.Collection (E3) | Liên kết đợt thanh toán, VA theo HĐ |
| Purchasing/Contracts/Construction/Equipment | Modules.Procurement/Construction/Asset (E6–E8) | Góc nhìn CĐT |
| `web/src/design-system`, layouts, `http.ts` | web | Header `X-Legal-Entity-Id`, 3 shell, AI panel |

## 9. Kiểm thử kiến trúc (chạy trong CI)
1. Module chỉ tham chiếu `*.Contracts` của module khác, không tham chiếu implementation.
2. Platform không tham chiếu Modules.
3. Không vòng phụ thuộc giữa Contracts.
4. Quét chuỗi SQL trong module: chỉ schema của mình (+ `core` danh mục chỉ đọc được khai báo).
5. Mọi bảng `biz`/`ten` có chính sách RLS (truy vấn `sys.security_predicates` trên CSDL test).
6. Mọi endpoint (trừ danh sách trắng công khai) có `[Authorize]` và service gọi `EnsurePermission` (kiểm tra bằng test chạy thật với user không quyền).
