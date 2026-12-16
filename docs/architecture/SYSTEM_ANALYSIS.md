# SYSTEM_ANALYSIS – Phân tích hiện trạng hệ thống

> Phase 1 – Deep Analysis · Phiên bản 0.1 · 16/12/2026

## 1. Hiện trạng mã nguồn LandBase

| Hạng mục | Kết quả khảo sát |
|---|---|
| Repository | `tomanguyen119/landbase` – **rỗng** (chưa có commit, chưa có nhánh) tại thời điểm khảo sát |
| Database LandBase | Không có (không có script, migration, chuỗi kết nối) |
| API / UI / Hạ tầng | Không có |

**Kết luận:** LandBase là dự án **greenfield**. Không có hệ thống đang vận hành nên không có rủi ro phá vỡ chức năng hiện tại
hay dữ liệu production của LandBase.

Tuy nhiên cùng chủ sở hữu có **ConBase** (`tomanguyen119/conbase`) – ERP cho doanh nghiệp xây dựng, cùng đúng ngăn xếp công nghệ
mà master prompt đề xuất (ASP.NET Core 8, SQL Server, Dapper, React + TypeScript + Tailwind) và đã có phần lớn nền tảng mà
LandBase cần. Master prompt yêu cầu "xác định các thành phần có thể tái sử dụng", vì vậy toàn bộ phần còn lại của tài liệu
đánh giá ConBase như **tài sản nguồn** cho LandBase. ConBase chỉ được đọc, **không bị thay đổi**.

> Phương pháp: đọc tài liệu `docs/01–18` của ConBase, sau đó **kiểm chứng bằng mã nguồn** (src, database/migrations, tests,
> web). Khi tài liệu và mã lệch nhau, lấy mã làm chuẩn. Commit được khảo sát: `395a405` (một commit duy nhất, đã squash).

## 2. Tổng quan ConBase (đo trên mã)

| Chỉ số | Giá trị |
|---|---|
| Backend | 287 tệp C#, ~78.700 dòng; 5 project: `Api`, `Application`, `Domain`, `Infrastructure`, `Shared` (.NET 8, `TreatWarningsAsErrors`) |
| Frontend | React 18.3, TS 5.6, Vite, Tailwind 3.4, React Query 5, Zustand 4, React Router 7, recharts; 241 tệp `.tsx`, ~52.600 dòng TS/TSX; ~187 route lazy-load |
| CSDL | SQL Server 2019+, **324 bảng / 28 schema**, 63 migration (V001–V063), 38 script rollback (V026–V063) |
| API | ~106 controller, ~1.015 endpoint, ~109 service, 77 repository |
| Quyền | 151 mã quyền dạng `module.feature.action`, 502 lời gọi `EnsurePermissionAsync` |
| Kiểm thử | xUnit 488 (Unit 198, Integration 283 trên SQL Server thật, Database 7); Vitest 403; 54 kịch bản E2E Playwright |
| Hạ tầng | Triển khai Windows Server + IIS (PowerShell). **Không có Dockerfile, không có CI** |

### 2.1. Kiến trúc

```
web (React SPA) ──HTTPS/JWT──► Conbase.Api (controller mỏng, middleware: lỗi chuẩn, rate-limit, tenant/company, security stamp, MFA gate)
                                   └─► Conbase.Application (service: nghiệp vụ + EnsurePermission + scope + audit + workflow)
                                         └─► Conbase.Infrastructure (Dapper repository, SQL tham số hóa, jobs, LLM client, storage)
                                               └─► SQL Server (28 schema)  · Local file storage
```

Điểm mạnh kiến trúc (giữ lại cho LandBase):
1. **Kiểm tra quyền ở service**, không phụ thuộc UI; ngoài phạm vi trả 404.
2. **Ràng buộc nghiệp vụ nằm trong CSDL** (unique có lọc, CHECK, FK) – chống ghi trùng ngay cả khi ứng dụng lỗi.
3. **Sổ chỉ-ghi-thêm** (audit, sổ kho, sổ chi phí, bút toán) và bút toán đảo thay cho sửa/xóa.
4. Đánh số chứng từ không nhảy số; khóa kỳ kế toán; khóa lạc quan `RowVersion`.
5. AI không chạy SQL tùy ý, không tự duyệt/chuyển tiền/ghi sổ (cấm cứng ở Policy Engine).
6. Không có màn hình giả: mỗi phân hệ có API + UI + test.

Điểm yếu kiến trúc (phải xử lý nếu tái sử dụng):
1. **Không thực sự modular**: một project `Application` (~50.600 dòng, 35 thư mục, 205 đăng ký DI) chứa lẫn lõi nền tảng và
   nghiệp vụ xây dựng. Master prompt yêu cầu Modular Monolith có ranh giới rõ → phải tái cấu trúc.
2. **Phạm vi dữ liệu neo cứng vào `prj.Project`** (`ScopeSql.ProjectPredicate` giả định alias `p` = `prj.Project`, dùng ở 37 chỗ;
   workflow truy vấn thẳng `prj.Project/ProjectMember`). LandBase cần phạm vi theo pháp nhân, dự án, phân khu, kênh phân phối.
3. **Danh mục cứng** trong `Domain/Constants.cs`: `DocumentTypes`, `ProjectRoles`, `DocumentCategories` mang nghĩa xây dựng.
4. Schema V002 là một tệp sinh tự động khối lớn; từ V004 trở đi viết tay → mô hình `conbase.model.mjs` **không còn phản ánh
   toàn bộ schema**.
5. Cache quyền/công ty trong bộ nhớ tiến trình (`static ConcurrentDictionary`), 17 job nền tự viết, phần lớn không có khóa
   đa instance → **chưa chạy được nhiều instance** sau load balancer.
6. Lưu trữ tệp chỉ có ổ đĩa cục bộ.

## 3. Ma trận tái sử dụng theo năng lực

Thang đánh giá: **A** dùng nguyên (đổi tên) · **B** dùng lại, cần tổng quát hóa/mở rộng · **C** dùng làm mẫu, viết lại · **D** không dùng.

### 3.1. Nền tảng (Platform)

| Năng lực | ConBase (đã kiểm chứng) | Mức | Việc cần làm cho LandBase |
|---|---|---|---|
| Xác thực | JWT HS256 15', refresh xoay vòng theo họ + phát hiện dùng lại, PBKDF2 210k, khóa 5 lần, MFA (TOTP, email OTP, passkey/WebAuthn, mã khôi phục), step-up, QR login, thiết bị tin cậy, phiên thu hồi được | **A** | Thêm SSO OIDC/SAML (chưa có) nếu khách hàng cần – BQ-42 |
| Phân quyền | Vai trò × phạm vi (TENANT/COMPANY/BRANCH/DEPARTMENT/PROJECT/ASSIGNED_PROJECTS/OWN), hiệu lực từ–đến, không tự duyệt | **B** | Tổng quát hóa thành *Scope Resolver* nhiều chiều (pháp nhân, dự án, phân khu, đại lý, khách hàng); DEPARTMENT hiện bị gộp vào ASSIGNED_PROJECTS (`AuthorizationService.cs:97`) |
| Đa tenant / pháp nhân | TenantId từ JWT, `X-Company-Id` kiểm tra với `core.UserCompany`, cây công ty `ParentCompanyId`, chi nhánh, phòng ban dạng cây | **B** | Thêm tỷ lệ sở hữu, quan hệ công ty mẹ–con theo thời gian (hợp nhất), cờ pháp nhân CĐT |
| Workflow phê duyệt | Định nghĩa theo loại chứng từ + ngưỡng tiền + phạm vi; bước ANY/ALL, SLA, leo thang, ủy quyền; `IWorkflowDocumentHandler` | **B** | Đăng ký loại chứng từ động (bỏ danh sách cứng), điều kiện mở rộng (chiết khấu %, loại SP, kênh) |
| Audit | `core.AuditLog` before/after, append-only ở CSDL (DENY UPDATE/DELETE) | **A** | – |
| Tài liệu | Thư mục, phiên bản SHA-256, liên kết đối tượng, mức mật | **B** | Thêm lưu trữ S3/MinIO/Azure Blob; ACL tài liệu dùng chung cho RAG |
| Thông báo | In-app (polling), email qua outbox SMTP | **B** | Realtime (SignalR), SMS/Zalo ZNS, mẫu thông báo (bảng có nhưng chưa dùng) |
| Đánh số chứng từ | `PREFIX-YYYY-00001`, không nhảy số | **A** | Cấu hình định dạng theo pháp nhân/dự án (mã căn, số HĐ) |
| Kỳ kế toán | Mở/khóa theo thứ tự, mở lại cần quyền + lý do | **A** | – |
| Job nền | 17 `BackgroundService` tự viết | **C** | Chuyển sang bộ lập lịch có khóa phân tán (Hangfire hoặc Quartz cluster, hoặc bảng job + `READPAST`) |
| Migration | Runner riêng, checksum SHA-256, một transaction/script | **A** | Re-baseline cho LandBase |
| Tích hợp HrOnline | Đồng bộ phòng ban/nhân viên, khóa người nghỉ | **A** | Giữ nếu doanh nghiệp dùng HrOnline – BQ-03 |
| Ngân hàng | Sao kê, MT940, SePay webhook + lấy bù | **A** | Thêm tài khoản ảo theo khách hàng/HĐ (VA) – rất hợp nghiệp vụ thu tiền BĐS |
| Cổng bên ngoài | Cổng NCC, cổng CĐT (tài khoản loại riêng, chỉ gọi API cổng, 403/404 chặt) | **B** | Làm mẫu cho **Cổng đại lý** và **Cổng khách hàng** |

### 3.2. Nghiệp vụ

| Phân hệ LandBase | Nguồn ConBase | Mức |
|---|---|---|
| M01 Executive Dashboard | S9 Unified Intelligence, CEO 360, rủi ro 15 yếu tố | B (đổi nguồn dữ liệu) |
| M02 Enterprise | Org, kỳ kế toán, ủy quyền, HrOnline | A/B |
| M03 Land & Investment | – | D (mới) |
| M04 Project | `prj.Project`, WBS/CBS, ngân sách phiên bản, sổ chi phí 3 giai đoạn, EAC | B |
| M05 Legal | S2 đọc tài liệu + trích dẫn kiểm chứng; tài liệu | C |
| M06 Property Inventory | – | D (mới) |
| M07 Marketing | – | D (mới) |
| M08 CRM | `crm.Opportunity` (B2B đấu thầu), `core.Partner` (có INDIVIDUAL nhưng không có CCCD/KYC) | C |
| M09 Sales | – | D (mới) |
| M10 Agency | Mẫu cổng NCC | C |
| M11 Contract | `ctr.Contract` (REVENUE/COST, phụ lục, phát sinh, bảo lãnh) – phía mua dùng được; phía bán phải làm mới | B (mua) / D (bán) |
| M12 Collection | Phiếu thu, phân bổ, tiền chưa xác định, sao kê, SePay; `ctr.PaymentTerm` (không lãi chậm trả, không trạng thái đợt) | B |
| M13 Customer Service | Mẫu cổng CĐT | C |
| M14 Construction | Toàn bộ phân hệ thi công, nghiệm thu, BIM | A/B (góc nhìn giám sát) |
| M15 Procurement | PR → RFQ niêm phong → PO/HĐ, cổng NCC | A |
| M16 Asset | Tài sản, khấu hao, thanh lý, kiểm kê (V047–V051) | A (+ BĐS đầu tư 217) |
| M17 Financial Accounting | GL TT99/2025 theo vai trò định khoản, kết chuyển, B01/B02/B03, tờ khai nháp, ngoại tệ | B (thiếu doanh thu/giá vốn BĐS, chiều sản phẩm, hợp nhất) |
| M18 Budget & Cash Flow | Ngân sách phiên bản, dự báo dòng tiền S3, kịch bản | B |
| M19 BI & Analytics | Report Studio + Semantic Layer (15 nguồn, 34 chỉ tiêu, 10 chiều, lineage, QueryLog) | A (thêm nguồn) |
| M20 System Admin | Quản trị, bảo mật, MFA, giám sát | A |

Ước lượng: **~55–60% năng lực nền tảng và nghiệp vụ hỗ trợ** có sẵn; **phần lõi kinh doanh BĐS (M03, M06–M10, M12 phía khách,
M13) phải xây mới**.

## 4. Các phương án xây dựng LandBase

| PA | Mô tả | Ưu | Nhược |
|---|---|---|---|
| **P1 – Greenfield** | Viết lại từ đầu | Sạch, tự do thiết kế | Lãng phí ~80k dòng đã kiểm thử; 12–18 tháng mới đạt mức nền tảng ConBase đang có |
| **P2 – Thêm module BĐS vào ConBase** | Một sản phẩm, bật tắt theo tenant | Một mã nguồn, CĐT có công ty xây dựng dùng chung | Làm ConBase phình to, rủi ro phá ConBase đang chạy; vẫn phải tái cấu trúc phạm vi neo `prj.Project`; định vị sản phẩm lẫn lộn |
| **P3 – Fork có kiểm soát + modular hóa** *(đề xuất)* | Tạo LandBase từ lõi nền tảng ConBase tại commit cố định, tách thành các project Platform/Module, bỏ phân hệ xây dựng không cần, re-baseline CSDL, xây phân hệ BĐS mới | Tận dụng nền đã kiểm thử; không đụng ConBase; đạt kiến trúc modular ngay từ đầu | Hai mã nguồn lệch dần; sửa lỗi bảo mật nền tảng phải áp hai nơi |
| **P4 – Trích "Base Platform" dùng chung** | Tách lõi thành gói NuGet/npm dùng cho cả ConBase và LandBase | Một nguồn sự thật cho nền tảng | Phải sửa ConBase đang chạy; chi phí ban đầu cao nhất |

**Đề xuất: P3 ngay bây giờ, chuẩn bị đường đi sang P4.** Lớp Platform của LandBase được viết sao cho không phụ thuộc phân hệ
nghiệp vụ, để sau khi LandBase ổn định có thể trích thành gói dùng chung và đưa ConBase sang dùng (quyết định riêng, có phân
tích tác động lên ConBase). Đây là quyết định kiến trúc có ảnh hưởng lớn nên được ghi là **D-01 cần chủ đầu tư sản phẩm phê
duyệt** (xem BUSINESS_QUESTIONS.md).

Lưu ý pháp lý–sở hữu: ConBase và LandBase cùng chủ sở hữu repository. Thư viện bên thứ ba của ConBase có
`THIRD-PARTY-NOTICES.md` (web-ifc MPL-2.0, three MIT…) – nếu không mang phân hệ BIM sang thì không kéo theo MPL.

## 5. Kiến trúc mục tiêu (tóm tắt – chi tiết ở Phase 2)

```
LandBase.sln
├── src/Platform/                       ← lớp nền, không biết gì về BĐS
│   ├── LandBase.SharedKernel           (lỗi chuẩn, Result, ListQuery, Money, Period, Id kiểu mạnh)
│   ├── LandBase.Platform.Identity      (auth, MFA, phiên, người dùng)   ← từ ConBase Auth/Identity
│   ├── LandBase.Platform.Authorization (quyền, vai trò, Scope Resolver đa chiều, RLS session context)
│   ├── LandBase.Platform.Organization  (tập đoàn, pháp nhân, chi nhánh, phòng ban, kỳ kế toán)
│   ├── LandBase.Platform.Workflow      (phê duyệt, ủy quyền, SLA; loại chứng từ đăng ký động)
│   ├── LandBase.Platform.Documents     (tài liệu, phiên bản, ACL, IFileStorage: Local/S3/Azure)
│   ├── LandBase.Platform.Notifications (in-app realtime, email, SMS/Zalo, mẫu)
│   ├── LandBase.Platform.Audit · Numbering · Jobs · Integration(outbox/inbox) · Data(Dapper, migrations)
│   └── LandBase.Platform.AI            (Gateway, Orchestrator, Agents, Tools, Policy, RAG, Semantic, Eval)
├── src/Modules/                        ← mỗi module: Contracts (DTO, interface công khai) + Core (service, repo, SQL)
│   ├── Land · Investment · Project · Legal · Property · Marketing · Crm · Sales · Agency
│   ├── Contract · Collection · CustomerService · Construction · Procurement · Asset
│   └── Accounting · Budget · CashFlow · Analytics
├── src/Hosts/LandBase.Api  ·  src/Hosts/LandBase.Worker
├── web/  (app nội bộ) · web-portal-agency · web-portal-customer  (hoặc một SPA tách layout)
├── database/  (model → migration, rollback, security, demo)
└── tests/  (Unit, Integration (Testcontainers SQL Server), Architecture tests, AI Eval, E2E)
```

Quy tắc ranh giới module: module chỉ gọi module khác qua **interface trong `*.Contracts`** hoặc **sự kiện nghiệp vụ** (outbox);
không JOIN chéo schema trong repository (trừ view báo cáo `rpt.*`). Kiểm tra tự động bằng **architecture tests**
(NetArchTest) trong CI.

## 6. Vấn đề phát hiện ở ConBase cần sửa khi mang sang (không sửa ConBase)

| # | Vấn đề | Vị trí | Mức | Xử lý trong LandBase |
|---|---|---|---|---|
| S-01 | Mật khẩu/khóa dev trong repo (`sa` `Conbase@Dev2026`, khóa JWT dev, admin `Admin@123456`) | `appsettings.Development.json`, `TestHost.cs`, `smoke.e2e.cjs` | Trung bình (chỉ dev) | Dùng user-secrets / biến môi trường; Testcontainers sinh mật khẩu ngẫu nhiên |
| S-02 | Khóa dạng `dev-only/change-me` ở production chỉ bị **cảnh báo** | `ConfigurationChecks.cs:32,57` | Cao | Từ chối khởi động ở môi trường Production |
| S-03 | `Database:AutoMigrate: true` mặc định | `appsettings.json:6` | Cao | Mặc định `false`; migrate là bước triển khai riêng có sao lưu |
| S-04 | Không có Row-Level Security – một câu SQL thiếu `TenantId` là lộ dữ liệu | toàn bộ repository | Cao | RLS SQL Server theo `SESSION_CONTEXT` (tenant, pháp nhân) làm lớp phòng thủ thứ hai |
| S-05 | Phạm vi DEPARTMENT = ASSIGNED_PROJECTS; người duyệt REQUESTER_MANAGER = DEPARTMENT_HEAD | `AuthorizationService.cs:97`, `WorkflowService.cs:316` | Trung bình | Cài đặt đúng nghĩa |
| S-06 | Cache quyền trong tiến trình, job không khóa đa instance | `AuthorizationService.cs:45`, `BackgroundJobs.cs` | Trung bình | Redis + pub/sub invalidation; job có khóa phân tán |
| S-07 | Chat assistant không dùng bộ lọc injection/PII của Agent OS | `AiToolbox` | Trung bình | Một pipeline guardrail chung cho mọi lối vào AI |
| S-08 | Không có CI, không có Docker | – | Trung bình | GitHub Actions + Dockerfile + compose ngay ở Phase 3 |
| S-09 | Lưu tệp ổ đĩa cục bộ | `LocalFileStorage` | Trung bình | S3-compatible (MinIO on-prem) |
| S-10 | i18n không có, chuỗi tiếng Việt viết cứng cả backend | toàn bộ | Thấp | Tài nguyên ngôn ngữ từ đầu (vi mặc định, en sau) |

## 7. Kết luận

1. LandBase hiện **chưa có mã nguồn**. Phase 1 vì vậy phân tích tài sản tái sử dụng (ConBase) và nghiệp vụ mục tiêu.
2. ConBase là nền tảng **chất lượng cao, đúng ngăn xếp, nhiều nguyên tắc an toàn trùng khớp yêu cầu LandBase** (AI không tự
   thực thi, không SQL tùy ý, metric dictionary, lineage, 4 mắt, sổ append-only).
3. Đề xuất **P3 – fork có kiểm soát và modular hóa**, chờ phê duyệt D-01.
4. Phần lõi kinh doanh BĐS phải xây mới; các quy tắc pháp lý/kế toán/thuế phải được nghiệp vụ trả lời trước khi lập trình.
