# 09 – Kiến trúc tùy biến: Enterprise Business Configuration

> Agent 01 – Real Estate Business Strategy Architect. ADR: [docs/design/adr-pending/ADR-112.md](../design/adr-pending/ADR-112.md).
> Migration: `database/migrations/V165__core_business_model_config.sql` (rollback: `database/rollback/V165__core_business_model_config.rollback.sql`).
> Phân tích mô hình: [02_BUSINESS_MODEL_ANALYSIS.md](02_BUSINESS_MODEL_ANALYSIS.md).

## A. Chuỗi cấu hình

```
Enterprise Type ─► Business Model ─► Business Module ─► Business Process ─► Workflow Configuration ─► Role & Permission ─► Dashboard & Reporting
(chọn ở tenant,     (catalogue BMC,    (bật / tắt theo      (catalogue quy trình   (wf.WorkflowDefinition    (core.Role do tenant    (mẫu dashboard,
 nhiều loại cho      phiên bản trong   tenant, có lý do,     A08 – lọc theo        do tenant định nghĩa –    tạo; catalogue chỉ      bộ dữ liệu báo cáo –
 tập đoàn; riêng     mã nguồn)         lịch sử)              EnterpriseType)       chỉ GỢI Ý loại chứng từ)  GỢI Ý mã vai trò mẫu)   GỢI Ý)
 theo pháp nhân)
```

| Tầng | Lưu ở đâu | Ai đổi | Ghi chú |
|---|---|---|---|
| Enterprise Type | `core.BusinessProfile` (dòng `ScopeLegalEntityId IS NULL` = tenant; dòng có pháp nhân = loại hình riêng của pháp nhân) | `core.bizconfig.manage` | Nhiều loại hình; một loại hình chính |
| Business Model | `BusinessModelCatalogue` (C#, phiên bản `BMC-2026.12.1`), giống nhau cho mọi tenant | Đội sản phẩm (sửa mã + test) | Không có nội dung riêng của một công ty |
| Business Module | `core.BusinessModuleSetting` (không có dòng = bật) | `core.bizconfig.manage` | Chỉ ẩn / hiện menu; kiểm tra phụ thuộc |
| Business Process | `web/src/platform/processes/catalog/**` (A08) | Đội sản phẩm | `processEnterpriseTypes()` ánh xạ KĐT/KCN → DEVELOPER |
| Workflow | `wf.WorkflowDefinition` (đã có, ADR-068) | `wf.definition.manage` | Catalogue chỉ liệt kê loại chứng từ nên định nghĩa |
| Role & Permission | `core.Role`, `core.RoleAssignment` (đã có) | `core.role.manage`, duyệt 4 mắt khi gán quyền trọng yếu | Khuyến nghị **không** tạo vai trò, **không** cấp quyền |
| Dashboard & Report | `rpt.*` (đã có) | người dùng có `rpt.*` | Catalogue chỉ gợi ý mẫu / bộ dữ liệu |

### A.1. API (`/api/v1/core/business-model`)
| Method | Đường dẫn | Quyền | Mô tả |
|---|---|---|---|
| GET | `` | `core.bizconfig.view` | Cấu hình hiện tại: phiên bản, loại hình, trạng thái từng phân hệ (lý do, thời điểm), loại hình theo pháp nhân |
| GET | `/catalogue` | `core.bizconfig.view` | Catalogue: 10 loại hình, 28 phân hệ (nhóm menu, phụ thuộc, workflow / dashboard / báo cáo), vai trò mẫu |
| GET | `/modules` | mọi người dùng nội bộ | `{ versionNo, disabledModules }` – để vỏ ứng dụng lọc menu |
| GET | `/recommendation?types=A,B` | `core.bizconfig.view` | Khuyến nghị **chỉ đọc**: mức từng phân hệ (CORE/REQUIRED/RECOMMENDED/OPTIONAL, vì loại hình nào), nhóm menu, vai trò mẫu (đã có trong tenant chưa, link `/app/admin/roles`), loại chứng từ cần workflow, dashboard, báo cáo, khoảng trống |
| GET | `/history?page&pageSize` | `core.bizconfig.view` | Lịch sử phiên bản: loại thay đổi, trước / sau, lý do, người đổi, thời điểm |
| PUT | `/profile` | `core.bizconfig.manage` | Đổi loại hình (bắt buộc `reason`, `expectedVersionNo`) |
| PUT | `/legal-entities/{id}/profile` | `core.bizconfig.manage` | Loại hình riêng của pháp nhân (rỗng = theo tenant) |
| PUT | `/modules/{key}` | `core.bizconfig.manage` | Bật / tắt phân hệ (lõi không tắt; kiểm tra phụ thuộc hai chiều) |
| POST | `/apply-recommendation` | `core.bizconfig.manage` | Đặt loại hình + bật phân hệ khuyến nghị (kèm phụ thuộc); tùy chọn tắt phân hệ không khuyến nghị; đánh dấu đã thiết lập |

`core.bizconfig.manage`: **Critical, xác thực lại (step-up), chỉ người** – cùng mức với `core.role.manage`, `wf.definition.manage`, `ai.admin.manage`.
Không cần người thứ hai: thay đổi chỉ ẩn / hiện menu, không cấp quyền, không đụng tiền / sổ cái / quy tắc (so sánh: quy tắc nghiệp vụ và gán vai trò
trọng yếu thì **có** 4 mắt vì đổi hành vi / quyền). Mỗi thay đổi: lý do bắt buộc, kiểm tra phiên bản đang xem (409 `BIZCONFIG_VERSION_CONFLICT`),
một phiên bản mới trong `core.BusinessConfigChange` (chỉ ghi thêm – CSDL chặn sửa / xoá), một dòng `core.AuditLog`.

### A.2. Có chặn API khi tắt phân hệ không? – **Không (chỉ giao diện)**
Quyết định: tắt phân hệ **chỉ ẩn menu**. API vẫn trả dữ liệu theo quyền như cũ. Lý do: (1) dữ liệu lịch sử cần cho kiểm toán / kế toán / báo cáo
không được bị chặn; (2) liên thông giữa phân hệ (ví dụ thu tiền đọc giao dịch, bàn giao đọc thanh toán) không được gãy vì một menu bị ẩn; (3) quyền
vẫn là cổng kiểm soát duy nhất ở server. Test chứng minh: `Business_model_profile_recommendation_apply_modules_and_history` gọi
`GET /api/v1/land/parcels` sau khi tắt `land` → 200. Câu hỏi nghiệp vụ BQ-A01-2 (mục 11) hỏi có cần chặn **ghi mới** ở server hay không.

### A.3. Giao diện
- Màn hình `/app/admin/business-model` (`web/src/modules/admin/pages/BusinessModelPage.tsx`), menu **Quản trị → Mô hình kinh doanh**: thẻ
  **Thiết lập theo mô hình** (trình hướng dẫn 3 bước, tự mở khi chưa thiết lập), **Phân hệ**, **Theo pháp nhân**, **Lịch sử thay đổi**.
- Lọc menu: `web/src/platform/businessModel/navModules.ts` – `moduleForRoute()`, `filterNavigationByModules()`; hook `useDisabledModules()` ở
  `platform/businessModel/api.ts`. **Integrator** nối: `filterNavigationByModules(visibleNavigation(perms), disabled)` trong vỏ ứng dụng.

## B. Phân loại logic: lõi – cấu hình – mở rộng

### B.1. Core business logic – không bao giờ cấu hình được
| Quy tắc | Nơi thực thi |
|---|---|
| Không bán trùng một sản phẩm (một giao dịch hoạt động / căn; trạng thái bán đi theo máy trạng thái) | `sal.Transaction` CHECK `IsActive`, unique lọc; `prop` máy trạng thái 7 chiều + CHECK chéo (V002/V003, `PROPERTY_STATUS`) |
| Không mở bán khi Sales Gate chưa đạt | `lgl.SalesGateDecision`, workflow `SALES_GATE`, `sales` phụ thuộc `legal` |
| Bốn mắt với tiền: phiếu thu lập – xác nhận hai người; đề nghị thanh toán duyệt; bút toán lập – ghi sổ hai người; hoàn tiền duyệt | `pay`, `fin`, `gl` (CHECK người duyệt ≠ người lập, workflow) |
| Toàn vẹn sổ cái: Nợ = Có, kỳ đã khoá không ghi, bút toán đã ghi chỉ đảo | `gl` |
| Lịch sử / nhật ký chỉ ghi thêm | `core.AuditLog`, `core.FormulaEvaluation`, `core.BusinessConfigChange` (DENY UPDATE/DELETE) |
| Cô lập tenant / pháp nhân (RLS) | V004 security policy |
| Quyền là cổng kiểm soát ở server; AI không ghi / duyệt / chuyển tiền | `IPermissionChecker`, Platform.AI |
| Phân hệ lõi `admin`, `workflow`, `documents` luôn bật | `BusinessModelService.SetModuleAsync` (`BIZCONFIG_CORE_MODULE`) |

### B.2. Configurable logic – doanh nghiệp tự cấu hình (đã có + mới)
| Cơ chế | ADR | Ví dụ |
|---|---|---|
| Quy tắc nghiệp vụ có phiên bản, duyệt 4 mắt | ADR-005 | Thời hạn giữ chỗ, ngưỡng chiết khấu |
| Workflow phê duyệt theo loại chứng từ / số tiền / pháp nhân | ADR-068 | Chuỗi duyệt HĐ, đề nghị thanh toán |
| Trường dữ liệu tùy chỉnh | ADR-079 | Chứng chỉ môi giới trên hồ sơ |
| Danh mục doanh nghiệp | ADR-082 | Nguồn lead, lý do không đạt |
| Công thức tính | ADR-091/092 | Giá theo phương thức, tiền sử dụng đất |
| Tự động hoá | ADR-081 | Nhắc hạn, chúc mừng sinh nhật |
| Thiết lập theo tenant (`core.TenantSetting`) | ADR-096 | Nhóm tuổi nợ, cách đọc số |
| Vai trò, phạm vi dữ liệu | 05 | Vai trò mẫu §8 |
| **Mô hình kinh doanh + bật / tắt phân hệ** (mới) | **ADR-112** | Công ty môi giới chỉ thấy CRM, marketing, bán hàng |

### B.3. Custom extension – mở rộng cần phát triển
Nghiệp vụ mà cấu hình không tạo ra được (khoảng trống G1–G8 ở 02 §4): giao dịch thuê, phí phân phối phải thu, nguồn hàng thứ cấp, hợp nhất BCTC,
hóa đơn dịch vụ định kỳ, chiều mua tài sản… Nguyên tắc: phân hệ mới có ModuleKey mới trong catalogue (thêm cả ở `MODULE_KEYS` web – test so khớp),
dùng lại lõi (khách hàng, sản phẩm, thu tiền, sổ cái), có ADR riêng. Không bao giờ hard-code quy trình của một công ty.

---

# Báo cáo Agent 01 (mục 1–12 theo AUDIT_BRIEF)

## 1. Nghiệp vụ hiện tại
- Không có khái niệm "loại hình doanh nghiệp": mọi tenant thấy cùng ~60 mục menu thiết kế cho chủ đầu tư (`web/src/shells/internal/navigation.ts`);
  lọc menu chỉ theo quyền (`visibleNavigation`).
- `core.LegalEntity.EntityType`, `IsDeveloper` được lưu nhưng không điều khiển nghiệp vụ nào (chỉ hiện nhãn ở `LegalEntitiesPage.tsx`).
- `web/src/platform/processes/types.ts` đã có `EnterpriseType` (9 giá trị) cho catalogue quy trình nhưng chưa có nơi lưu loại hình của tenant.
- Cấu hình đã có: quy tắc, workflow, trường tùy chỉnh, danh mục, công thức, tự động hoá, `core.TenantSetting` – không cái nào nói "doanh nghiệp này
  làm mô hình gì".

## 2. Nghiệp vụ chuẩn
Xem [02](02_BUSINESS_MODEL_ANALYSIS.md) §2: mười mô hình có quy trình, tổ chức, đầu vào / đầu ra khác nhau; một tập đoàn chạy nhiều mô hình ở các pháp
nhân khác nhau. Khi khởi tạo hệ thống, doanh nghiệp chọn mô hình để chỉ thấy phân hệ phù hợp và biết khoảng trống.

## 3. Logic sai (đã xác nhận)
| # | Vấn đề | Bằng chứng | Xử lý |
|---|---|---|---|
| L1 | Thiết lập ban đầu không phân biệt mô hình: doanh nghiệp môi giới / cho thuê bị buộc dùng menu bán sơ cấp, dễ dùng sai phân hệ (ví dụ ghi HĐ thuê thành giao dịch bán) | `navigation.ts` chỉ lọc theo quyền | **Đã sửa**: cấu hình mô hình + lọc menu + khoảng trống hiện rõ |
| L2 | Dữ liệu `IsDeveloper` / `EntityType` không có tác dụng – người dùng tưởng đã "cấu hình" | grep `IsDeveloper` chỉ ở `AccessAdministration.cs` | Ghi nhận; ánh xạ gợi ý ở 02 §5; không đổi để giữ tương thích |
| L3 | Catalogue quy trình thiếu loại hình KĐT/KCN | `types.ts` `EnterpriseType` | `BizEnterpriseType` + `processEnterpriseTypes()`; đề nghị A08 bổ sung |

## 4. Chức năng thiếu
Cấu hình mô hình kinh doanh (đã làm). Còn thiếu: G1–G8 ở 02 §4.

## 5. Dữ liệu thiếu
Loại hình doanh nghiệp của tenant / pháp nhân; trạng thái bật / tắt phân hệ; lịch sử thay đổi cấu hình (đã thêm 3 bảng). Còn thiếu: chứng chỉ hành
nghề môi giới, HĐ thuê, phí dịch vụ.

## 6. Trùng lặp
- Không tạo bảng trùng: đã kiểm tra `core.TenantSetting` (khoá + JSON, không có phiên bản / lịch sử riêng, không ràng buộc theo pháp nhân) – không đủ
  cho yêu cầu "lịch sử trước / sau theo phiên bản" và loại hình theo pháp nhân, nên dùng bảng riêng nhưng **cùng mô hình kiểm toán**.
- `LegalEntity.EntityType` (vai trò pháp nhân trong tập đoàn) ≠ loại hình kinh doanh; giữ cả hai, ghi rõ ánh xạ.
- Vai trò mẫu: không seed `core.Role`; chỉ gợi ý mã của 05 §8.

## 7. Vấn đề liên thông
| Từ | Đến | Dữ liệu | Ghi chú |
|---|---|---|---|
| Cấu hình mô hình | Vỏ ứng dụng (menu) | `disabledModules` | Integrator nối `filterNavigationByModules` |
| Cấu hình mô hình | Trung tâm quy trình (A10) | loại hình đã chọn | Lọc `ProcessDefinition.enterpriseTypes` bằng `processEnterpriseTypes()` |
| Catalogue | Workflow / Report / Dashboard | mã | Test tích hợp đối chiếu với hệ thống đang chạy |
| Tắt phân hệ | Phân hệ khác | – | Không chặn API ⇒ không gãy liên thông; phụ thuộc kiểm tra hai chiều |

## 8. Rủi ro
| Rủi ro | Mức | Giảm thiểu |
|---|---|---|
| Quản trị tắt nhầm phân hệ đang dùng → người dùng "mất" menu | M | Lý do bắt buộc, lịch sử, bật lại tức thì; dữ liệu không mất; API không chặn |
| Hiểu nhầm "tắt phân hệ = thu hồi quyền" | M | Ghi rõ ở màn hình, hướng dẫn; quyền vẫn là cổng kiểm soát |
| Catalogue lệch với mã nguồn (workflow / báo cáo bị đổi tên) | L | Test `Business_model_catalogue_references_only_existing_workflows_reports_and_modules` và vitest so khóa |
| Hai quản trị sửa cùng lúc | L | `expectedVersionNo` + applock + trigger không cho phiên bản lùi |
| Doanh nghiệp thuê / vận hành dùng sai phân hệ bán | H | Khoảng trống hiện trên màn hình khuyến nghị; đề xuất G1/G5 |

## 9. Đề xuất và phần đã làm
**Đã làm (ADR-112):**
- Model: `core.BusinessProfile`, `core.BusinessModuleSetting`, `core.BusinessConfigChange` (`database/model/landbase.model.mjs`, V002–V004 sinh lại).
- `V165__core_business_model_config.sql`: DENY sửa / xoá lịch sử, DENY xoá cấu hình, DENY đổi cột định danh, trigger không cho phiên bản lùi.
  Rollback giữ dữ liệu.
- Backend: `src/Platform/LandBase.Platform.Rules/BusinessModel/{BusinessModelCatalogue,BusinessModelService}.cs`, endpoints
  `src/Hosts/LandBase.Api/BusinessModelEndpoints.cs`, quyền `core.bizconfig.view` / `core.bizconfig.manage` (ngầm định cho quản trị tenant).
- Web: `web/src/platform/businessModel/{navModules,api}.ts`, `web/src/modules/admin/pages/BusinessModelPage.tsx`, route + menu, i18n `bizModel`,
  mã lỗi `BIZCONFIG_*`, mục hướng dẫn trong `docs/user-guide/25-quan-tri-he-thong.md`.
- Tài liệu: 02, 09, `roles/*.md` (9 vai trò).

**Đề xuất tiếp:** G1 (giao dịch thuê) và G2 (phí phân phối phải thu) là ưu tiên nếu mở rộng thị trường; quyết định BQ-A01-2 về chặn ghi ở server.

## 10. Test cases
| Test ID | Tiền điều kiện | Dữ liệu | Các bước | Kết quả mong đợi | Kết quả thực tế | Pass/Fail | Lỗi | Hướng xử lý |
|---|---|---|---|---|---|---|---|---|
| A01-01 | Tenant mới | – | GET cấu hình, GET /modules bằng user thường | v0, mọi phân hệ bật, không có phân hệ tắt | Đúng (`Business_model_profile_recommendation_apply_modules_and_history`) | Pass | – | – |
| A01-02 | Chưa có hồ sơ | types=DEVELOPER,CONGLOMERATE | GET recommendation | sales/budget REQUIRED, admin CORE, handover RECOMMENDED; vai trò CEO "chưa tạo"; có SALE_CONTRACT, RECEIVABLE_AGING, khoảng trống hợp nhất; không đổi phiên bản, không thêm vai trò | Đúng (cùng test) | Pass | – | – |
| A01-03 | v0 | thiếu lý do / rỗng / loại chính sai / thiếu phiên bản | PUT profile | VALIDATION_ERROR | Đúng (cùng test) | Pass | – | – |
| A01-04 | v0 | BROKERAGE | PUT profile, rồi PUT với phiên bản cũ, rồi PUT trùng | v1; 409 BIZCONFIG_VERSION_CONFLICT; không tăng phiên bản | Đúng (cùng test) | Pass | – | – |
| A01-05 | v1 | BROKERAGE, tắt phân hệ không khuyến nghị | POST apply-recommendation | v2; tắt land, construction; không tắt admin, sales, pricing; số vai trò và quyền của user không đổi; setupCompletedAt có giá trị | Đúng (cùng test) | Pass | – | – |
| A01-06 | land đã tắt | user có land.parcel.view | GET /api/v1/land/parcels | 200 (không chặn API) | Đúng (cùng test) | Pass | – | – |
| A01-07 | v2 | admin off / project off / handover on / key lạ / lý do ngắn | PUT modules | BIZCONFIG_CORE_MODULE / _REQUIRED_BY / _DEPENDENCY_DISABLED / 404 / VALIDATION_ERROR | Đúng (cùng test) | Pass | – | – |
| A01-08 | v2 | construction on | PUT modules | v3; lý do lưu; /modules không còn construction | Đúng (cùng test) | Pass | – | – |
| A01-09 | v3 | pháp nhân lạ; LE1 = DISTRIBUTOR; LE1 = [] | PUT legal-entities/{id}/profile | 404; v4 có hồ sơ pháp nhân; v5 xoá hồ sơ pháp nhân, tenant vẫn BROKERAGE | Đúng (cùng test) | Pass | – | – |
| A01-10 | v5 | – | GET history (trang 1, trang 2), audit-log | 5 phiên bản giảm dần, đúng loại, trước / sau, lý do, tên người đổi; 5 dòng audit | Đúng (cùng test) | Pass | – | – |
| A01-11 | Có lịch sử | tài khoản runtime | UPDATE/DELETE BusinessConfigChange, DELETE ModuleSetting, lùi ConfigVersionNo | Bị từ chối; BIZCONFIG_VERSION_BACKWARDS | Đúng (cùng test) | Pass | – | – |
| A01-12 | 3 user: không quyền / view / manage chưa step-up | – | GET / PUT / POST | không quyền: FORBIDDEN (GET /modules vẫn 200); view: GET 200, ghi FORBIDDEN; manage: STEP_UP_REQUIRED rồi 200 sau xác thực lại | Đúng (`Business_model_permissions_step_up_and_tenant_isolation`) | Pass | – | – |
| A01-13 | 2 tenant | – | Tenant B đọc cấu hình, lịch sử, sửa pháp nhân của A, tắt asset | B: v0, land bật, lịch sử rỗng, 404 với pháp nhân A, phiên bản riêng; A không đổi | Đúng (cùng test) | Pass | – | – |
| A01-14 | – | catalogue | So mã workflow / dataset / dashboard / phụ thuộc / vai trò với hệ thống | Mọi mã tồn tại, không vòng phụ thuộc, quyền manage Critical + step-up + human-only | Đúng (`Business_model_catalogue_references_only_existing_workflows_reports_and_modules`) – lần chạy đầu phát hiện `FORMULA_VERSION` không phải loại chứng từ workflow (ADR-092), đã bỏ | Pass | Đã sửa | – |
| A01-15 | – | navigation | vitest `navModules.test.ts` | Khoá phân hệ web = backend; mọi menu có phân hệ (trừ `/app`, `/app/signing-authorities`); tiền tố dài nhất; lõi không bị ẩn | Đúng | Pass | – | – |
| A01-16 | – | màn hình | vitest `BusinessModelPage.test.tsx` | Trình hướng dẫn mở khi chưa thiết lập; khuyến nghị có khoảng trống, vai trò "chưa tạo"; áp dụng gửi lý do + phiên bản; người chỉ xem không gạt được công tắc; phân hệ lõi không có công tắc | Đúng | Pass | – | – |
| A01-17 | – | toàn bộ web | `npx vitest run` | Không hỏng test cũ | 1213/1217 lần 1 (4 test khác phân hệ quá thời gian khi máy tải nặng); chạy lại 4 tệp đó: 13/13 đạt | Pass | – | – |
| A01-18 | – | backend | build, ArchitectureTests, UnitTests, MigrationTests + RowLevelSecurityTests | 0 lỗi; 10/10; 671/671; 17/17 | Đúng | Pass | – | – |

## 11. Giả định / Câu hỏi nghiệp vụ (đề nghị đưa vào BUSINESS_QUESTIONS.md)
- **BQ-A01-1** – Danh sách "cần có / nên có" theo từng loại hình (catalogue `BMC-2026.12.1`) là giả định của chuyên gia, chờ GĐKD / CEO khách hàng
  xác nhận. Đổi danh sách = sửa catalogue (không cần migration).
- **BQ-A01-2** – Tắt phân hệ hiện **chỉ ẩn menu**. Có cần server từ chối **tạo mới** chứng từ của phân hệ đã tắt (vẫn cho đọc) không? Nếu có, cần
  danh sách thao tác "tạo mới" từng phân hệ và xác nhận của KTT rằng không chặn nghiệp vụ kế toán đang dở.
- **BQ-A01-3** – Thay đổi cấu hình mô hình có cần người thứ hai duyệt không? Hiện: critical + xác thực lại + lý do + lịch sử, không 4 mắt (vì không
  đổi quyền / tiền). Nếu kiểm soát nội bộ yêu cầu, có thể đưa qua workflow như `BUSINESS_RULE`.
- **BQ-A01-4** – Có cần menu khác nhau **theo pháp nhân** (pháp nhân phân phối thấy menu khác pháp nhân dự án) không? Hiện loại hình theo pháp nhân chỉ
  là thông tin + khuyến nghị; menu theo tenant.
- **BQ-A01-5** – Ưu tiên phát triển khoảng trống: giao dịch thuê (G1), phí phân phối phải thu (G2), nguồn hàng thứ cấp (G3)?
- **BQ-A01-6** – Điều kiện kinh doanh dịch vụ sàn, niêm yết / xác nhận giao dịch qua sàn, chứng chỉ môi giới theo Luật KDBĐS 2023 – cần pháp chế đối
  chiếu văn bản gốc trước khi làm.

## 12. Yêu cầu cho integrator / agent khác
- **Integrator:** (1) chép ADR-112 vào `00-ADR.md` và dòng README; (2) nối lọc menu trong vỏ ứng dụng:
  `filterNavigationByModules(visibleNavigation(permissions), useDisabledModules().data?.disabledModules ?? [])` (nơi đang gọi `visibleNavigation`,
  `web/src/shells/internal/*`, và `adminSections` của `AdminHomePage.tsx`); (3) thêm mục `/app/admin/business-model` vào nhóm `business` của
  `ADMIN_SECTIONS` (hiện rơi vào nhóm "Khác") và mô tả `admin.home.desc.admin_business_model`; (4) đưa BQ-A01-1..6 vào BUSINESS_QUESTIONS.md;
  (5) thêm `core.bizconfig.*` vào bảng 05-AUTHORIZATION §7.1 / 10_PERMISSION_MATRIX (A09).
- **A08:** thêm `URBAN_INDUSTRIAL_PARK` vào `EnterpriseType` hoặc dùng `processEnterpriseTypes()`; gắn `enterpriseTypes` cho quy trình chỉ áp dụng
  một số mô hình (thuê, phân phối).
- **A10:** Trung tâm quy trình lọc theo loại hình đã chọn (`GET /core/business-model` → `enterpriseTypes`) và ẩn quy trình của phân hệ đã tắt.
- **A05 / A06:** cân nhắc G2 (phí phân phối phải thu) và G1 (giao dịch thuê) trong báo cáo của mình; không tự làm khi chưa có quyết định BQ-A01-5.
- **A09:** thêm 3 bảng mới vào 05_DATABASE_AUDIT; `core.BusinessConfigChange` là bảng chỉ ghi thêm.
