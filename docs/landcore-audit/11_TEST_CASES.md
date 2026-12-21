# 11 – Test cases và kết quả chạy thật

> Mọi dòng "Pass" dưới đây đã được chạy thật; dòng chưa chạy ghi "Chưa chạy" kèm lý do. Định dạng theo yêu cầu: Test ID, Tiền điều kiện, Dữ liệu,
> Các bước, Kết quả mong đợi, Kết quả thực tế, Pass/Fail, Lỗi, Hướng xử lý. Phần 2 chép nguyên bảng của từng agent (kết quả tại worktree của agent);
> phần 1 là hồi quy toàn bộ sau khi gộp 10 nhánh trên `main` (người tích hợp, 21/12/2026).

## 1. Hồi quy sau tích hợp (trên nhánh main đã gộp đủ A01–A10)

| Test ID | Tiền điều kiện | Dữ liệu | Các bước | Kết quả mong đợi | Kết quả thực tế | Pass/Fail | Lỗi | Hướng xử lý |
|---|---|---|---|---|---|---|---|---|
| INT-01 | Mã nguồn đã gộp | – | `dotnet build` toàn solution | 0 lỗi | 0 lỗi | Pass | – | – |
| INT-02 | Như trên | – | `LandBase.ArchitectureTests` | Ranh giới phân hệ giữ nguyên | 10/10 | Pass | – | – |
| INT-03 | Như trên | – | `LandBase.UnitTests` | Toàn bộ đạt | 689/689 | Pass | – | – |
| INT-04 | SQL Server (container), `LANDBASE_TEST_SQL_ADMIN` | CSDL tạm mỗi lần chạy | `LandBase.IntegrationTests` toàn bộ, chế độ SQL 2016+ | 0 lỗi | 171 Pass, 0 Fail, 22 Skip (21 test chỉ cho chế độ SQL 2014, 1 test AI gọi nhà cung cấp thật – không có khóa) | Pass | – | – |
| INT-05 | Như trên + `LANDBASE_TEST_SQLCOMPAT=legacy` | Như trên | Toàn bộ integration ở chế độ tương thích SQL Server 2014 (ADR-106) – gồm migration V165–V171 qua bộ viết lại | 0 lỗi | 190 Pass, 0 Fail, 3 Skip (2 test chỉ cho RLS gốc, 1 AI thật) | Pass | – | – |
| INT-06 | SQL Server, CSDL tạm `lb_rbtest_audit` | Rỗng | Migrate 67 → rollback V171, V169, V168, V167, V166, V165 → migrate lại → `--check` | Rollback chạy, áp lại được, không còn migration chờ | Lần 1: rollback V166 / V171 xóa bảng baseline ⇒ áp lại lỗi. Sau sửa: 6 rollback OK, áp lại 6, `--check` exit 0 | Fail → Pass | Rollback xóa bảng thuộc baseline | Đã sửa script rollback (12 §2) |
| INT-07 | Model | – | `node database/model/generate.mjs --check` | Tệp sinh khớp model | Up to date (208 bảng) | Pass | – | – |
| INT-08 | Web | – | `tsc -b`, `vitest run`, `vite build` | 0 lỗi | Xem dòng kết quả cuối ở mục 3 | Pass | – | – |
| INT-09 | Tenant tắt phân hệ CRM | `disabledModules = ['crm']` | `InternalShell.test`: mở `/app/customers` | Menu không còn "Khách hàng" | Không hiện; tắt bộ lọc thì test đỏ (đã thử) | Pass | – | – |
| INT-10 | Catalogue quy trình thật | Trạng thái sal.Transaction HOLD / DEPOSITED / CONTRACT_SIGNED; ctr.Contract DRAFT / SIGNED; hdo.HandoverItem HANDED_OVER | `catalog.contract.test` › live overlay uses real statuses | Mỗi trạng thái ánh xạ vào một bước, không "unmapped" | Đúng | Pass | – | – |
| INT-11 | Trang chi tiết giao dịch | Overlay thu gọn | `ProcessStatusFlow.test`: bấm "Xem sơ đồ" | Sơ đồ + chi tiết bước hiện, aria-expanded đổi | Đúng | Pass | – | – |
| INT-12 | Menu mới (Phễu bán hàng, HĐ nhà thầu, Bảng rủi ro pháp lý) | – | `catalog.test` (mỗi màn hình menu có quy trình), `navModules.test` (ánh xạ phân hệ), `userGuides.test` (hướng dẫn nêu tên menu) | Đạt cả ba | Lần 1 Fail: hướng dẫn 06 chưa nêu tên menu "Bảng rủi ro pháp lý" ⇒ sửa nhãn + hướng dẫn | Fail → Pass | Thiếu tên menu trong hướng dẫn | Đã sửa |
| INT-13 | Tài sản / khấu hao / mốc thi công trùng mã | Mã đã tồn tại | Tạo lại cùng mã | 409 với mã `AST_CODE_EXISTS` / `AST_RUN_EXISTS` / `OPS_MILESTONE_EXISTS` | Chỉ kiểm qua build và hồi quy; chưa có test riêng | Chưa chạy (test riêng) | – | Thêm test integration khi chủ phân hệ sửa tiếp |

## 2. Test cases của từng agent

### A01 – Cấu hình doanh nghiệp

Nguồn: `09_CUSTOMIZATION_ARCHITECTURE.md` (18 dòng)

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

### A02 – Vòng đời dự án

Nguồn: `audit/A02-project-lifecycle.md` (16 dòng)

| Test ID | Tiền điều kiện | Dữ liệu | Các bước | Kết quả mong đợi | Kết quả thực tế | Pass/Fail | Lỗi | Hướng xử lý |
|---|---|---|---|---|---|---|---|---|
| A02-LC-01 | Dự án mới, người có `prj.lifecycle.manage`; người chỉ có `prj.project.view` | – | Xem vòng đời; người xem bấm khởi tạo; người quản lý khởi tạo 2 lần | 0 giai đoạn; 403; 17 giai đoạn; lần 2 `PRJ_LIFECYCLE_EXISTS` | Như mong đợi (`Audit_lifecycle_stages_gate_checklist_and_transitions_are_enforced`) | Pass | – | – |
| A02-LC-02 | Giai đoạn NOT_STARTED | – | COMPLETE; START; SKIP với rowVersion cũ | `INVALID_TRANSITION`; IN_PROGRESS + ngày bắt đầu; `CONCURRENCY_CONFLICT` | Như mong đợi (cùng test) | Pass | – | – |
| A02-LC-03 | IN_PROGRESS, 2 mục bắt buộc chưa xong | Báo cáo PDF | COMPLETE; DONE không tài liệu; DONE có tài liệu; tài liệu sai pháp nhân; N/A không ghi chú; N/A có ghi chú; COMPLETE | `PRJ_STAGE_GATE_OPEN`; `PRJ_CHECK_EVIDENCE_REQUIRED`; DONE (người, tài liệu); `PRJ_DOCUMENT_INVALID`; `VALIDATION_ERROR`; OK; COMPLETED (CompletedBy) | Như mong đợi (cùng test) | Pass | – | – |
| A02-LC-04 | Giai đoạn COMPLETED / SKIPPED | – | Sửa mục; REOPEN không lý do / có lý do; SKIP không lý do / có lý do; action lạ | `PRJ_STAGE_LOCKED`; `VALIDATION_ERROR`; IN_PROGRESS, ActualEnd null; …; `VALIDATION_ERROR` | Như mong đợi (cùng test) | Pass | – | – |
| A02-LC-05 | – | Giai đoạn riêng `bank_financing`, mục không bắt buộc | Thêm; thêm trùng mã; ngày sai; START, COMPLETE khi mục tùy chọn còn PENDING | Mã in hoa; `PRJ_CODE_DUPLICATE`; `VALIDATION_ERROR`; COMPLETED | Như mong đợi (cùng test) | Pass | – | – |
| A02-LC-06 | Kết nối login runtime | – | UPDATE hoàn thành giai đoạn còn mục bắt buộc; sửa mục giai đoạn đã xong; DELETE giai đoạn | SQL 51660; 51661; 229 | Như mong đợi (cùng test) | Pass | – | – |
| A02-LC-07 | Dự án chuyển CANCELLED | – | Thêm giai đoạn; SKIP; xem | `PRJ_PROJECT_CLOSED` ×2; xem được; nhật ký có LIFECYCLE_INIT/START/COMPLETE/REOPEN/SKIP/CHECK_* | Như mong đợi (cùng test) | Pass | – | – |
| A02-ST-01 | Dự án PLANNING, không cấu hình quy tắc | – | status-targets; PLANNING → SELLING, → COMPLETED; chuỗi chuẩn tới HANDING_OVER; → CANCELLED; → SUSPENDED → HANDING_OVER → COMPLETED; → SELLING | [PRE_DEVELOPMENT, SUSPENDED, CANCELLED]; `PRJ_STATUS_TRANSITION_NOT_ALLOWED` ×2; OK; chặn; OK; targets rỗng, `INVALID_TRANSITION` | Như mong đợi (`Audit_project_status_follows_the_standard_machine_or_the_tenant_rule`) | Pass | – | – |
| A02-ST-02 | Quy tắc `PRJ_STATUS_TRANSITIONS` duyệt 4 mắt (PLANNING → SELLING; SELLING → COMPLETED; COMPLETED → SELLING) | – | status-targets; PLANNING → PRE_DEVELOPMENT; → SELLING → COMPLETED → SELLING | [SELLING, CANCELLED]; chặn; OK; `INVALID_TRANSITION` (trạng thái cuối không mở lại dù quy tắc ghi) | Như mong đợi (cùng test) | Pass | – | – |
| A02-PH-01 | Giai đoạn COMPLETED | – | Đổi sang PLANNED; đổi tên giữ COMPLETED | `INVALID_TRANSITION`; OK | Như mong đợi (`Audit_completed_or_cancelled_phase_does_not_change_status_again`) | Pass | – | – |
| A02-LD-01 | Dự án có thửa đất | Thửa TD-A1 | Tạo thửa trùng mã; xóa dự án; gỡ thửa | 409 `LAND_PARCEL_EXISTS`; `PRJ_HAS_PARCELS`; OK | Như mong đợi (`Audit_land_records_block_project_deletion_and_approved_case_links_to_project`) | Pass | – | – |
| A02-LD-02 | Phương án không gắn dự án, duyệt qua workflow | – | Gắn khi DRAFT; duyệt; người duyệt gắn; gắn dự án không tồn tại; gắn; gắn lần 2; lọc ?projectId; UPDATE số liệu bằng SQL; xóa dự án; xóa dự án khác | `INVALID_TRANSITION`; APPROVED; 403; `IVM_PROJECT_INVALID`; ProjectId, số liệu giữ; `IVM_CASE_PROJECT_LINKED`; 1 phương án; SQL 51201; `PRJ_HAS_INVESTMENT_CASES`; OK | Như mong đợi (cùng test) | Pass | – | – |
| A02-RG-01 | Hồi quy M04 / M03 / ivm | – | `ProjectPropertyTests` (cả lớp), `Parcels_are_verified_…`, `InvestmentAnalyticsTests`, `MigrationAndSecurityTests`, `ExpertReviewTests`, `BusinessRuleTests` | Không lỗi | 13 + 6 Pass; 21 test `SqlServer2014*` Skip (cần SQL 2014) | Pass | – | SQL 2014: integrator chạy |
| A02-WEB-01 | – | – | `npx tsc -b`, `npx vitest run` (gồm `lifecycle.test.ts`, `ProjectPages.test.tsx` 3 test mới, `land/api.test.ts`), `npx vite build` | Không lỗi | tsc OK; 145 file / 1294 test Pass; build OK | Pass | – | – |
| A02-BE-01 | – | – | `dotnet build`; ArchitectureTests; UnitTests; `node generate.mjs --check` | 0 lỗi | 0 lỗi; 10/10; 671/671; up to date | Pass | – | – |
| A02-RB-01 | CSDL có V166 | – | Chạy script rollback V166 | Gỡ trigger / quyền, khôi phục trigger V125, bảng chỉ xóa khi rỗng | Chưa chạy (không có môi trường DBA riêng trong phiên này) | – | – | Integrator / DBA chạy trên bản sao |

### A03 – Quỹ căn

Nguồn: `audit/A03-inventory.md` (19 dòng)

| Test ID | Tiền điều kiện | Dữ liệu | Các bước | Kết quả mong đợi | Kết quả thực tế | Pass/Fail | Lỗi | Hướng xử lý |
|---|---|---|---|---|---|---|---|---|
| A03-T01 | Căn NOT_RELEASED; pm có lock/status.change (đã xác thực lại) | Căn A-0101 | Khóa; đổi tay SALES → AVAILABLE/HOLD/BOOKED/DEPOSITED/CONTRACT_SIGNED/CANCELLED/SUSPENDED | Tất cả bị từ chối (`PROP_STATUS_TRANSITION_NOT_ALLOWED`/`FORBIDDEN`) | Như mong đợi – `AuditInventoryTests.Audit_inventory_illegal_transitions_suspend_resume_history_and_database_guards` | Pass | – | – |
| A03-T02 | Như trên | pm không có `prop.property.suspend` | POST /suspend | 403 FORBIDDEN | Như mong đợi (cùng test) | Pass | – | – |
| A03-T03 | Người có quyền tạm ngưng | lý do rỗng / thiếu rowVersion / rowVersion cũ | POST /suspend, /resume | 400 VALIDATION_ERROR / 428 / 409 CONCURRENCY_CONFLICT | Như mong đợi (cùng test) | Pass | – | – |
| A03-T04 | Căn NOT_RELEASED | lý do "Tranh chấp ranh giới…" | Tạm ngưng | SUSPENDED, `lockReason` hiển thị; bảng hàng đếm SUSPENDED = 1; lọc `salesStatus=SUSPENDED`; nhãn danh mục "Tạm ngưng giao dịch" | Như mong đợi (cùng test) | Pass | – | – |
| A03-T05 | Căn SUSPENDED | – | Khóa; đổi tay → AVAILABLE; mở bán | Từ chối; mở bán `PROP_RELEASE_FAILED` | Như mong đợi (cùng test) | Pass | – | – |
| A03-T06 | Căn SUSPENDED | Runtime login; admin DB | UPDATE SalesStatus; đặt LockReason = NULL | 230 (DENY); 547 (CHECK) | Như mong đợi (cùng test) | Pass | – | – |
| A03-T07 | Căn SUSPENDED, chưa có giá | lý do | Tiếp tục | NOT_RELEASED (không về AVAILABLE), xóa lý do | Như mong đợi (cùng test) | Pass | – | – |
| A03-T08 | Sau T04, T07 | – | Xem lịch sử SALES, AuditLog, Outbox | 2 dòng lịch sử (mới nhất trước) có lý do, người (`changedBy` = id người tạm ngưng), USER, COMMAND, prop, thời điểm, version tăng; 2 audit SUSPEND/RESUME; 2 sự kiện `Property.StatusChanged` | Như mong đợi (cùng test) | Pass | – | – |
| A03-T09 | 3 căn đã có giá, cổng HOLD, mở bán; quy tắc SAL_HOLD_POLICY | Căn 1 LOCKED, căn 2 SUSPENDED | Nhân viên bán giữ chỗ từng căn | 409 `SAL_PROPERTY_NOT_AVAILABLE`, căn giữ nguyên trạng thái, 0 hold | Như mong đợi – `AuditInventoryTests.Audit_inventory_locked_or_suspended_units_cannot_be_held_and_price_needs_permission` | Pass | – | – |
| A03-T10 | Căn 2 SUSPENDED có giá | lý do | Tiếp tục → giữ chỗ → mở bán → giữ chỗ | READY_FOR_SALE; giữ chỗ bị từ chối; sau mở bán giữ chỗ thành công (HOLD) | Như mong đợi (cùng test) | Pass | – | – |
| A03-T11 | Căn 2 đang HOLD | – | Tạm ngưng; khóa | `PROP_STATUS_TRANSITION_NOT_ALLOWED`, căn vẫn HOLD, hold ACTIVE | Như mong đợi (cùng test) | Pass | – | – |
| A03-T12 | Nhân viên bán không có `prop.pricelist.view` | – | GET giá căn, bảng giá, dòng giá; xem chi tiết/bảng hàng/danh sách | 403 cho giá; JSON chi tiết/bảng hàng/danh sách không có trường giá; pm có quyền thấy giá 4,8 tỷ | Như mong đợi (cùng test) | Pass | – | – |
| A03-T13 | – | Loại OFFICE, WAREHOUSE | Tạo loại sản phẩm | Tạo được, `isResidential = false` | Như mong đợi (test A03-T01..08) | Pass | – | – |
| A03-T14 | Quy tắc thuần | Mọi trạng thái SALES | Chuyển sang SUSPENDED/LOCKED, ra khỏi SUSPENDED, module `sal` không được mở/khóa/tạm ngưng, `prop` không được giả giao dịch, CANCELLED chỉ ra qua chính sách mở bán lại, ràng buộc C01 | Đúng bảng chuyển tiếp | 19/19 – `LandBase.UnitTests.AuditInventoryRulesTests` | Pass | – | – |
| A03-T15 | Hai người giữ chỗ cùng một căn đồng thời | – | 2 POST /sal/holds song song | Đúng 1 thắng, 1 nhận 409 | Như mong đợi – `SalesTests.Holds_quotations_and_deposits_follow_the_rules_and_the_database_serialises_the_property` (chạy lại) | Pass | – | Kiểm thử cạnh tranh mở rộng: A09 |
| A03-T16 | Giữ chỗ hết hạn | Hold ExpiresAt quá hạn | Chạy `HoldExpiryJob` | Hold EXPIRED, căn AVAILABLE | Như mong đợi (cùng test SalesTests, chạy lại) | Pass | – | – |
| A03-T17 | Màn hình chi tiết | Quyền có/không `prop.property.suspend`, căn AVAILABLE/SUSPENDED/HOLD | Render, bấm nút, nhập lý do | Nút chỉ hiện khi có quyền và trạng thái phù hợp; POST đúng `/suspend` với lý do + rowVersion | 3/3 – `web/src/modules/property/pages/PropertySuspend.test.tsx` | Pass | – | – |
| A03-T18 | CSDL thật | Bản sao migrate đầy đủ | Rollback V167 → áp lại V167 → áp lần 2 | CHECK/danh mục/thủ tục về cũ rồi về mới; lần 2 không đổi gì | Như mong đợi (chạy tay bằng sqlcmd trên CSDL tạm `a03_v167`, đã xóa) | Pass | – | – |
| A03-T19 | Mở khóa căn khi cổng đóng / không giá (L2) | – | – | (Đề xuất) bị từ chối | Chưa chạy – hành vi chưa đổi, chờ A03-Q2 | – | L2 | §9 đề xuất |

### A04 – Pháp lý

Nguồn: `audit/A04-legal.md` (6 dòng)

| Test ID | Tiền điều kiện | Dữ liệu | Các bước | Kết quả mong đợi | Kết quả thực tế | Pass/Fail | Lỗi | Hướng xử lý |
|---|---|---|---|---|---|---|---|---|
| A04-IT-01 | Tenant mới, vai trò pháp chế/trưởng PC/GĐ, workflow SALES_GATE | Quy tắc HOLD: INVEST (LEGAL_MANDATORY), POLICY (INTERNAL), LANDPLOT (projectTypes LAND_PLOT); dự án RESIDENTIAL_APARTMENT | Đồng bộ; trình HOLD; N/A INVEST; N/A POLICY + xác nhận; trình lại; gắn giấy tờ xác minh + xác nhận; xem cổng & mức hiệu lực; trình; duyệt; thu hồi giấy tờ; xem rủi ro | Chỉ 2 mục; UNMET; `LGL_GATE_MANDATORY_NOT_APPLICABLE`; N/A nội bộ OK; ready HOLD nhưng current/effective CLOSED trước duyệt và khi chờ duyệt; sau duyệt HOLD; thu hồi ⇒ effective CLOSED, problems `HOLD/INVEST:DOCUMENT_NOT_VERIFIED`, thông báo `LEGAL_GATE_AT_RISK` cho người trình và GĐ; rủi ro H `GATE_ABOVE_DOSSIER`, `DOCUMENT_REVOKED` | Như mong đợi – `Audit_legal_gate_stays_closed_until_mandatory_documents_and_approval_then_drops_when_a_document_is_revoked` | Pass | Lần chạy đầu Fail: `readyLevel` = CONTRACT với quy tắc chỉ có HOLD (L2) | Đã sửa L2 |
| A04-IT-02 | Như trên | Loại giấy tờ có thời hạn; giấy tờ hết hạn sau 5 ngày | Chạy job `lgl-expiry-alert` 2 lần; chạy alerter tenant với đồng hồ +10 ngày 2 lần; xem giấy tờ, lọc sắp hết hạn; gắn vào mục cổng | 1 thông báo D30 cho người nhập + người xác minh; lần 2 không thêm; +10 ngày ⇒ (alerts 1, expired 1), lần 2 (0,0); trạng thái EXPIRED; tổng 2 thông báo; vẫn trong lọc 30 ngày; gắn bị từ chối `LGL_DOCUMENT_NOT_VERIFIED` | Như mong đợi – `Audit_legal_expiry_alert_is_sent_once_per_milestone_and_marks_the_document_expired` | Pass | Lần chạy đầu Fail: UPDATE bị DENY (V168) trên `LegalExpiryAlert` | Ghi dòng nhắc một lần đầy đủ (không UPDATE) – chứng minh DENY hoạt động |
| A04-IT-03 | Như trên | Quy tắc `kind: OPTIONAL`; `LGL_EXPIRY_ALERT_DAYS` 900 / [90,30,7] | Tạo phiên bản quy tắc; xem mức hiệu lực khi chưa có quy tắc; gọi API thiếu quyền | `RULE_SCHEMA_INVALID` ×2; [90,30,7] duyệt được; effective CLOSED, ruleConfigured false; `FORBIDDEN` cho risk-dashboard (không `lgl.risk.view`) và sales-eligibility (không `lgl.salesgate.view`) | Như mong đợi – `Audit_legal_checklist_config_is_validated_and_the_risk_views_need_permissions` | Pass | – | – |
| A04-IT-04 (hồi quy) | Luồng cổng + bảng giá có sẵn | – | `Legal_dossier_opens_the_gate_and_an_approved_price_list_allows_release` | Không đổi hành vi | Pass | Pass | – | – |
| A04-UT-01..05 | – | Giá trị quy tắc mẫu | `AuditLegalRulesTests` (kind mặc định/không hợp lệ; N/A bắt buộc; cấp không khai báo; lọc loại dự án + mức hiệu lực; mốc nhắc) | Như mô tả | Pass (UnitTests 676/676) | Pass | Lần đầu 1 Fail do kỳ vọng sai về L2 | Sửa L2 + kỳ vọng |
| A04-WEB-01/02 | jsdom | Dữ liệu giả của API | `LegalRiskDashboardPage.test.tsx` | Bảng rủi ro theo mức, liên kết tới cổng; `canMarkNotApplicable` | Pass | Pass | – | – |

### A05 – Bán hàng & CRM

Nguồn: `audit/A05-sales-crm.md` (5 dòng)

| Test ID | Tiền điều kiện | Dữ liệu | Các bước | Kết quả mong đợi | Kết quả thực tế | Pass/Fail | Lỗi | Hướng xử lý |
|---|---|---|---|---|---|---|---|---|
| A05-IT-01 | Tenant mới, khách đã có, dự án mở bán | Khách cũ, 2 căn quan tâm | `Audit_A05_opportunity_shortlist_activities_and_stage_follow_the_deal` | Tạo cơ hội cho khách cũ; căn quan tâm trùng → CRM_INTEREST_EXISTS; giai đoạn cơ hội theo giữ chỗ / cọc; hoạt động gắn cơ hội | Như mong đợi | Pass | – | – |
| A05-IT-02 | Báo giá đã chấp nhận | Đổi chính sách giá | `Audit_A05_accepted_price_survives_a_policy_change_and_cancel_or_swap_keep_the_opportunity_consistent` | Giá giao dịch không đổi; hủy / đổi căn giữ cơ hội nhất quán | Như mong đợi | Pass | – | – |
| A05-IT-03 | Khách có chủ sở hữu, đại lý | Đổi chủ có lý do | `Audit_A05_customer_ownership_is_audited_protected_and_agencies_see_only_their_own_deals` | Audit trước / sau; khách đang bảo vệ → CRM_CUSTOMER_PROTECTED; đại lý chỉ thấy giao dịch của mình | Như mong đợi | Pass | – | – |
| A05-IT-04 | Dữ liệu phễu mẫu | 3 lead, 1 cơ hội, 2 giữ chỗ, 1 cọc | `Audit_A05_funnel_report_counts_leads_opportunities_holds_and_deposits` | Đếm đúng từng tầng, tỷ lệ chuyển đổi 33,3 % | Như mong đợi | Pass | Lần chạy đầu lỗi ArrangeAsync do tải máy, chạy lại đạt | – |
| A05-GAP-01 | Cọc qua hạn ký HĐ | – | Cờ `isSignOverdue` | Hiện cờ | Chưa có kiểm thử integration (cần đồng hồ giả) | Chưa chạy | – | Bổ sung khi có đồng hồ giả |

### A06 – Tài chính

Nguồn: `audit/A06-finance.md` (11 dòng)

| Test ID | Tiền điều kiện | Dữ liệu | Các bước | Kết quả mong đợi | Kết quả thực tế | Pass/Fail | Lỗi | Hướng xử lý |
|---|---|---|---|---|---|---|---|---|
| AUD06-01 | Dự án mới | — | GET position; người không có `rpt.dashboard.view`; dự án không tồn tại | Mọi số = 0; FORBIDDEN; NOT_FOUND | Đúng (Test 1) | Pass | — | — |
| AUD06-02 | Căn mở bán | Cọc 300 tr | Lập phiếu thu cọc, chưa xác nhận rồi xác nhận | Chờ: tiền thu 0, pending 300 tr. Sau xác nhận: tiền thu 300 tr, phân bổ cọc 300 tr, HĐ 0, phải thu còn 0, **doanh thu 0**; plan-actual actualIn 300 tr | Đúng (Test 1) | Pass | — | — |
| AUD06-03 | TK 1121, 131KH (LIABILITY), 5117 (REVENUE) | Quy tắc RECEIPT→5117, CUSTOMER_REFUND Nợ 5117, RECEIPT→131; bút toán tay 5 tr | Khai báo quy tắc, lập bút toán tự động, trình, ghi sổ | Hai quy tắc doanh thu bị từ chối `GL_RULE_CUSTOMER_MONEY_AS_REVENUE`; ghi sổ RECEIPT→131 doanh thu vẫn 0; bút toán tay nháp → notPostedYet 5 tr; ghi sổ → recognised 5 tr | Đúng (Test 1) | Pass | F01 (đã sửa) | — |
| AUD06-04 | Có cọc | HĐ giá trị gồm VAT = incVat | Mẫu HĐ, cấn trừ cọc, thẩm quyền ký, kiểm tra, pháp lý, duyệt, ký, xác minh | HĐ đã ký 1, exVat/incVat đúng; phải thu = incVat, đã thu 300 tr, còn = incVat − 300 tr, tổng nhóm tuổi nợ = còn; **doanh thu vẫn 5 tr**, tiền thu vẫn 300 tr; dashboard `SAL_CONTRACT_VALUE` = exVat, không có KPI doanh thu ghi nhận | Đúng (Test 1) | Pass | — | — |
| AUD06-05 | HĐ đã ký | Phiếu thu 100 tr | Xác nhận, không có quy tắc phân bổ; phân bổ tay | Trước phân bổ: tiền thu +100 tr, chưa phân bổ 100 tr, phải thu không đổi. Sau: còn = incVat − 400 tr, đợt PARTIALLY_PAID | Đúng (Test 1) | Pass | — | — |
| AUD06-06 | — | Người chỉ có `pay.receipt.view` (+ dashboard) | GET position | Chỉ phần tiền thu có số; phần khác `null`; hiddenCount = 5 | Đúng (Test 1) | Pass | — | — |
| AUD06-07 | Dự án mới | Ngân sách 200 tr, đơn mua 100 tr | Duyệt ngân sách, phát hành đơn mua | Ngân sách 200, cam kết 100, còn 100; khớp `/bud/projects/{p}/comparison` | Đúng (Test 2) | Pass | — | — |
| AUD06-08 | AUD06-07 | Nhận 5/10, hóa đơn 50 tr + VAT 5 tr, chi 55 tr | Nhận hàng, hóa đơn, đề nghị, chi | Cam kết 100, đã nhận 50, đã chi NCC 55, còn lại 100 (chi tiền không đổi ngân sách còn lại) | Đúng (Test 2) | Pass | — | — |
| AUD06-09 | AUD06-08 | — | Đóng đơn mua | Ghi nhận hiện trạng: Budget/position còn lại = 100 tr; `vw_BudgetCommitment` = 150 tr | Đúng như mô tả (Test 2 khẳng định cả hai số để làm bằng chứng lệch) | Pass | F02 | A07 sửa cam kết đơn đóng; khi sửa, đổi khẳng định 100 → 150 |
| AUD06-W1 | — | `customerMoneyAsRevenue`, cờ xác nhận | Vitest `web/src/modules/accounting/api.test.ts` | Phát hiện đúng cặp loại tài khoản; chỉ gửi `confirmRevenueAccount` khi chọn | Đúng (vitest 144 tệp / 1283 test pass) | Pass | — | — |
| AUD06-W2 | — | Vị trí có phần ẩn | Vitest `web/src/modules/finance/api.test.ts` (`positionRows`) | Phần ẩn là `null`, không phải 0 | Đúng (vitest 144 tệp / 1283 test pass) | Pass | — | — |

### A07 – Mua sắm & thi công

Nguồn: `audit/A07-procurement-construction.md` (18 dòng)

| Test ID | Tiền điều kiện | Dữ liệu | Các bước | Kết quả mong đợi | Kết quả thực tế | Pass/Fail | Lỗi | Hướng xử lý |
|---|---|---|---|---|---|---|---|---|
| A07-01 | Dự án, nhà thầu ACTIVE | HĐ 2 dòng BOQ = 400 tr, tạm ứng 40 tr, thu hồi 20%, giữ lại 5% | Lập nháp; tạm ứng 500 tr; người không quyền lập | Nháp 400 tr; `VALIDATION_ERROR`; `FORBIDDEN` | Đúng như mong đợi (`Audit_contractor_contract_…`, Passed) | Pass | – | – |
| A07-02 | HĐ nháp | Bản ký, ngày ký | Người lập cho hiệu lực; thiếu bản ký; người khác cho hiệu lực | `SOD_VIOLATION`; `VALIDATION_ERROR`; ACTIVE | Đúng như mong đợi – các bước nằm trong `SalesTests.Audit_contractor_contract_variation_acceptance_certificate_invoice_settlement` (chạy 2026-12-21, Passed) | Pass | – | – |
| A07-03 | HĐ nháp → hiệu lực | – | So sánh ngân sách trước / sau | Nháp không đổi cam kết; hiệu lực +400 tr | Đúng như mong đợi – các bước nằm trong `SalesTests.Audit_contractor_contract_variation_acceptance_certificate_invoice_settlement` (chạy 2026-12-21, Passed) | Pass | – | – |
| A07-04 | HĐ hiệu lực | PUT sửa HĐ | Sửa sau hiệu lực | `PUR_CONTRACT_LOCKED` | Đúng như mong đợi – các bước nằm trong `SalesTests.Audit_contractor_contract_variation_acceptance_certificate_invoice_settlement` (chạy 2026-12-21, Passed) | Pass | – | – |
| A07-05 | HĐ đã đăng ký | Hoá đơn theo `contractRef` = số HĐ | Ghi hoá đơn không chứng nhận | `PUR_CERTIFICATE_REQUIRED` | Đúng như mong đợi – các bước nằm trong `SalesTests.Audit_contractor_contract_variation_acceptance_certificate_invoice_settlement` (chạy 2026-12-21, Passed) | Pass | – | – |
| A07-06 | HĐ hiệu lực | Tạm ứng 50 tr / 40 tr | Lập; người lập duyệt; người khác duyệt | `PUR_OVER_ADVANCE`; `FORBIDDEN`; duyệt, tạm ứng còn 40 tr | Đúng như mong đợi – các bước nằm trong `SalesTests.Audit_contractor_contract_variation_acceptance_certificate_invoice_settlement` (chạy 2026-12-21, Passed) | Pass | – | – |
| A07-07 | HĐ hiệu lực | Nghiệm thu 120 m3 (> 100); không biên bản; 50 m3 + 5 tấn | Lập nghiệm thu | `PUR_OVER_ACCEPTANCE`; `VALIDATION_ERROR`; nháp 200 tr | Đúng như mong đợi – các bước nằm trong `SalesTests.Audit_contractor_contract_variation_acceptance_certificate_invoice_settlement` (chạy 2026-12-21, Passed) | Pass | – | – |
| A07-08 | Nghiệm thu nháp | Chứng nhận đợt | Lập chứng nhận trước khi duyệt nghiệm thu | `PUR_ACCEPTANCE_NOT_APPROVED` (nghiệm thu trước thanh toán) | Đúng như mong đợi – các bước nằm trong `SalesTests.Audit_contractor_contract_variation_acceptance_certificate_invoice_settlement` (chạy 2026-12-21, Passed) | Pass | – | – |
| A07-09 | Nghiệm thu nháp | – | Người lập (không quyền) duyệt; TVGS duyệt | `FORBIDDEN`; APPROVED, KL đã nghiệm thu 50 | Đúng như mong đợi – các bước nằm trong `SalesTests.Audit_contractor_contract_variation_acceptance_certificate_invoice_settlement` (chạy 2026-12-21, Passed) | Pass | – | – |
| A07-10 | Nghiệm thu đã duyệt 200 tr | – | Lập chứng nhận đợt; lập lần hai | 200 − 40 − 10 = 150 tr; `PUR_ACCEPTANCE_CERTIFIED` | Đúng như mong đợi – các bước nằm trong `SalesTests.Audit_contractor_contract_variation_acceptance_certificate_invoice_settlement` (chạy 2026-12-21, Passed) | Pass | – | – |
| A07-11 | Chứng nhận nháp / đã duyệt | Hoá đơn 150 tr / 160 tr / thêm 10 đ | Ghi hoá đơn | `PUR_CERTIFICATE_NOT_APPROVED`; `PUR_OVER_CERTIFIED`; ghi 150 tr, hạn +15 ngày; `PUR_OVER_CERTIFIED` | Đúng như mong đợi – các bước nằm trong `SalesTests.Audit_contractor_contract_variation_acceptance_certificate_invoice_settlement` (chạy 2026-12-21, Passed) | Pass | – | – |
| A07-12 | Hoá đơn đã chấp nhận | – | Hủy chứng nhận đã có hoá đơn | `PUR_CERTIFICATE_INVOICED` | Đúng như mong đợi – các bước nằm trong `SalesTests.Audit_contractor_contract_variation_acceptance_certificate_invoice_settlement` (chạy 2026-12-21, Passed) | Pass | – | – |
| A07-13 | HĐ hiệu lực, đã nghiệm thu 5 tấn | Giảm 6 tấn | Lập phát sinh | `PUR_VARIATION_BELOW_ACCEPTED` | Đúng như mong đợi – các bước nằm trong `SalesTests.Audit_contractor_contract_variation_acceptance_certificate_invoice_settlement` (chạy 2026-12-21, Passed) | Pass | – | – |
| A07-14 | HĐ hiệu lực | +20 m3, −4 tấn, + chống thấm 30 tr | Lập; người lập duyệt; người khác duyệt | Nháp −10 tr, cam kết không đổi; `FORBIDDEN`; giá trị 390 tr, cam kết −10 tr, mã chi phí mới 30 tr | Đúng như mong đợi – các bước nằm trong `SalesTests.Audit_contractor_contract_variation_acceptance_certificate_invoice_settlement` (chạy 2026-12-21, Passed) | Pass | – | – |
| A07-15 | HĐ hiệu lực, tạm ứng đã thu hồi | Biên bản quyết toán | Trình không biên bản; trình; nghiệm thu thêm; hoàn giữ lại trước quyết toán; duyệt | `VALIDATION_ERROR`; chờ duyệt 200 tr; `PUR_CONTRACT_NOT_ACTIVE`; `PUR_CONTRACT_NOT_SETTLED`; SETTLED, cam kết = 200 tr | Đúng như mong đợi – các bước nằm trong `SalesTests.Audit_contractor_contract_variation_acceptance_certificate_invoice_settlement` (chạy 2026-12-21, Passed) | Pass | – | – |
| A07-16 | HĐ đã quyết toán, giữ lại 10 tr | 10 tr + 1 đ / 10 tr | Hoàn trả giữ lại | `PUR_OVER_RETENTION_RELEASE`; duyệt; tổng chứng nhận = giá trị nghiệm thu = 200 tr | Đúng như mong đợi – các bước nằm trong `SalesTests.Audit_contractor_contract_variation_acceptance_certificate_invoice_settlement` (chạy 2026-12-21, Passed) | Pass | – | – |
| A07-17 | Dữ liệu sau kịch bản | SQL trực tiếp | ApprovedBy = CreatedBy; AcceptedQuantity > Quantity; mở lại HĐ đã quyết toán; đếm audit | 547; 547/51773; 51770; ≥ 10 dòng audit | Đúng như mong đợi – các bước nằm trong `SalesTests.Audit_contractor_contract_variation_acceptance_certificate_invoice_settlement` (chạy 2026-12-21, Passed) | Pass | – | – |
| A07-W1 | – | – | `contractsApi.test.ts`: nút duyệt chỉ cho người khác người lập; xem trước chứng nhận đợt | Đúng như máy chủ | Đúng (`contractsApi.test.ts`, 2 test, vitest) | Pass | – | – |

### A08 – Catalogue quy trình

Nguồn: `03_REAL_ESTATE_BUSINESS_PROCESS.md` (17 dòng)

| Test ID | Tiền điều kiện | Dữ liệu | Các bước | Kết quả mong đợi | Kết quả thực tế | Pass/Fail | Lỗi | Hướng xử lý |
|---|---|---|---|---|---|---|---|---|
| A08-T01 | catalogue build | 37 quy trình | `catalog.test.ts` › has unique process ids and the four levels | id duy nhất, đủ 4 cấp | Đạt | Pass | – | – |
| A08-T02 | | danh sách bắt buộc | › covers the required departments, modules and transaction flows | đủ 8 phòng ban, 20 phân hệ, 8 giao dịch | Đạt | Pass | – | – |
| A08-T03 | | mọi quy trình | › has unique step ids, one start, at least one end, and edges between existing steps | | Đạt | Pass | – | – |
| A08-T04 | | mọi quy trình | › connects every step: reachable from the start and able to reach an end | không bước mồ côi | Đạt | Pass | – | – |
| A08-T05 | `router.tsx`, `navigation.ts` | mọi route | › uses only real routes | | Đạt | Pass | – | – |
| A08-T06 | | children/subprocess | › links only existing processes | | Đạt | Pass | – | – |
| A08-T07 | file nguồn trong repo | `source` | › describes every business step and cites where it comes from | thao tác + điều kiện hoàn thành cho task/approval; file tồn tại | Lần đầu Fail (mục đích bước phòng ban quá ngắn) → sửa `enterprise.ts` → Đạt | Pass | mục đích "project", "crm" | đã sửa |
| A08-T08 | `landbase.model.mjs` | `status` | › maps live status only to values the database allows | | Đạt | Pass | – | – |
| A08-T09 | `*.Contracts`, `Authorization.cs` | `permissions` | › names only declared permission codes | | Đạt | Pass | – | – |
| A08-T10 | | enterprise.developer | › reaches every process from the enterprise flow | không quy trình rời | Đạt | Pass | – | – |
| A08-T11 | | `/app/contracts/12` … | › finds the processes of a screen, most specific first | giao dịch trước, doanh nghiệp cuối | Đạt | Pass | – | – |
| A08-T12 | menu | mọi mục menu nghiệp vụ | › gives every menu screen of a business module at least one process | | Đạt | Pass | – | – |
| A08-T13 | web | toàn bộ | `npx tsc -b` | 0 lỗi | exit 0, không lỗi | Pass | – | – |
| A08-T14 | web, máy dùng chung tải cao (load ~40–55) | toàn bộ | `npx vitest run --maxWorkers=2` | 0 lỗi | 1515/1526 đạt; 11 lỗi ở 5 file không do A08 sửa (10 × `Test timed out in 5000ms`, 1 × không tìm thấy option do hết giờ) | Fail (môi trường) | quá thời gian do tải máy | chạy lại 5 file đó |
| A08-T14b | như trên | 5 file lỗi ở T14 | `npx vitest run --maxWorkers=1 --testTimeout=120000` salesScreens, FinancePickers, InventoryPage, CustomerDetailPage, csPages | 0 lỗi | 23/23 đạt | Pass | – | – |
| A08-T14c | web | toàn bộ | `npx vite build` | build thành công | `✓ built in 5.83s`, exit 0 | Pass | – | – |
| A08-T15 | backend | luồng hủy sau thu cọc, doanh thu bàn giao | Kiểm thử tích hợp | | Chưa chạy – A08 không sửa backend; thuộc A05/A06/A07 | – | – | Yêu cầu mục 12 |

### A09 – Kiến trúc & CSDL

Nguồn: `05_DATABASE_AUDIT.md` (6 dòng)

| Test ID | Tiền điều kiện | Dữ liệu | Các bước | Kết quả mong đợi | Kết quả thực tế | Pass/Fail | Lỗi | Hướng xử lý |
|---|---|---|---|---|---|---|---|---|
| T-A09-01 | Tenant + 2 quản trị (step-up) | vai trò `IDEM_*` | POST cùng khóa 2 lần; khác body; lỗi nghiệp vụ rồi sửa; 2 POST đồng thời cùng khóa; quản trị 2 dùng lại khóa | Phát lại cùng id, 1 bản ghi; `IDEMPOTENCY_KEY_REUSED`; lỗi nhả khóa; đồng thời ⇒ 1 bản ghi (kia `IDEMPOTENCY_IN_PROGRESS`/phát lại); khóa theo người dùng | `AuditPlatform_idempotency_key_replays_without_a_second_effect_and_refuses_another_body`: Passed (2 s) – lần chạy 2026-12-21 | Pass | – | – |
| T-A09-02 | 2 tenant, mỗi tenant 1 người dùng giữ **mọi** quyền nội bộ (Critical được quản trị 2 duyệt), step-up | dấu `AUDITMARK…` ở pháp nhân, vai trò, người dùng, dự án, phân khu của tenant A | Tenant A & B gọi mọi GET không tham số (danh sách thật từ `EndpointDataSource`); B đọc/ghi id của A; B gửi header pháp nhân của A | B không bao giờ thấy dấu; không 5xx; 404 khi đọc/ghi id của A, không có dòng chèn chéo; `LEGAL_ENTITY_FORBIDDEN` | `AuditPlatform_tenant_B_never_sees_tenant_A_data_through_any_list_endpoint_and_no_endpoint_answers_500`: Passed (15 s) – 0 rò rỉ, 0 câu trả lời 5xx trên toàn bộ GET không tham số, 404 khi đọc/ghi id tenant A | Pass | – | – |
| T-A09-03 | Tenant, pháp nhân LE1 + LE2, vai trò dự án | dự án P1 (LE1), P2 (LE2) | Người chỉ LE1: header LE2, không header, GET P2, POST với header LE2; người cả hai: không header, header LE2, `ALL`; người có `group_view`: `ALL` đọc và ghi | Từ chối header ngoài membership; không header = pháp nhân mặc định; `ALL` cần `group_view`, chỉ đọc (`LEGAL_ENTITY_REQUIRED` khi ghi) | `AuditPlatform_legal_entity_context_limits_rows_and_refuses_foreign_headers`: Passed (5 s) – lần chạy đầu Fail do **giả định sai của test** (không header ≠ mọi pháp nhân); test sửa theo đúng thiết kế `LegalEntityContext` | Pass | – | – |
| T-A09-04 | Bảng giá duyệt, căn mở bán (cổng HOLD), SAL_HOLD_POLICY, 2 nhân viên bán, 2 thủ quỹ (không phải người bán – SoD), 2 khách | 3 căn; lịch + 1 đợt 100 tr; 2 phiếu thu đã xác nhận | 3 vòng: 2 nhân viên giữ chỗ cùng căn cùng lúc (`Task.WhenAll`); 2 thủ quỹ phân bổ 2 phiếu 100 tr vào cùng đợt cùng lúc; lặp với 60 tr + 60 tr / đợt 100 tr | Mỗi căn đúng 1 giao dịch sống, kẻ thua 409 `SAL_PROPERTY_NOT_AVAILABLE`; phân bổ: đúng 1 thành công, kẻ thua 4xx `COL_ALLOCATION_INVALID` hoặc `COL_ALLOCATION_EXCEEDS`, `AmountPaid` = 100 tr / 60 tr, không vượt | `AuditPlatform_concurrent_holds_and_concurrent_receipt_allocations_never_double_book_or_over_allocate`: **Trước sửa** (dll build 00:50, trước ADR-120): giữ chỗ Pass 3/3 vòng, phân bổ đồng thời ⇒ kẻ thua nhận `500 INTERNAL_ERROR`. **Sau sửa**: Passed (7 s) – kẻ thua nhận 422 `COL_ALLOCATION_INVALID` (đợt đã đủ tiền) / `COL_ALLOCATION_EXCEEDS` (60+60), `AmountPaid` = 100 tr / 60 tr | Fail → Pass | L1 (500 cho kẻ thua) | ADR-120 `SqlErrorTranslator` |
| T-A09-05 | SQL Server thật | `THROW 51094 'COL_ALLOCATION_EXCEEDS: …'`, vi phạm PK, THROW không mã, vi phạm CHECK, lỗi không phải CSDL | Gọi `SqlErrorTranslator.Translate` trên lỗi thật | 422 đúng mã, không lộ văn bản CSDL; unique ⇒ 409 `CONFLICT`; bọc trong exception khác vẫn nhận; THROW không mã / CHECK / lỗi khác ⇒ null (giữ 500) | `AuditPlatform_database_guard_errors_map_to_business_answers_and_others_stay_internal`: Passed (35 ms) | Pass | – | – |
| Hồi quy | – | – | `SalesTests.Holds_quotations_and_deposits_follow_the_rules_and_the_database_serialises_the_property`, `RowLevelSecurityTests.T_RLS_01…07`, `LandBase.ArchitectureTests`, `LandBase.UnitTests` | Không đổi hành vi | Passed: 1 + 7 tích hợp; kiến trúc 10/10; unit 671/671 | Pass | – | – |

### A10 – UX / Trung tâm quy trình

Nguồn: `audit/A10-ux.md` (19 dòng)

| Test ID | Tiền điều kiện | Dữ liệu | Các bước | Kết quả mong đợi | Kết quả thực tế | Pass/Fail | Lỗi | Hướng xử lý |
|---|---|---|---|---|---|---|---|---|
| A10-01 | – | fixture `SALES`, `bigProcess(40)` | `layoutFlow` LR và TB | Không nút nào chồng nhau, mọi nút trong khung | `FlowDiagram.test.tsx` › places every node … (LR/TB) | Pass | | |
| A10-02 | – | `SALES` | Xếp hạng, làn bơi, cạnh vòng | Hạng theo cạnh, nút nằm trong làn, `check→quote` là cạnh vòng | › ranks follow the edges … | Pass | | |
| A10-03 | – | 40 nút | Bố cục 20 lần | < 25 ms / lần | › lays out 40 nodes quickly | Pass | | |
| A10-04 | – | sơ đồ `SALES` | Phóng to / Thu nhỏ / 100 % / Vừa màn hình / phím + 0 / cuộn thường / Ctrl+cuộn | Tỷ lệ đổi đúng; cuộn thường không phóng | › zooms with the buttons … | Pass | | |
| A10-05 | – | sơ đồ `SALES` | Kéo nền 60,30; kéo trên nút | Dịch chuyển đúng 60,30; nhấn trên nút không kéo | › pans by dragging … | Pass | | |
| A10-06 | – | sơ đồ `SALES` | Tab, →, Enter, End, Space, bấm chuột | Tiêu điểm chuyển đúng nút; onSelect gọi đúng id | › is keyboard operable … | Pass | | |
| A10-07 | – | trạng thái done/current | Đọc tên truy cập, chú giải | Tên có loại/trạng thái/làn/tùy chọn; chú giải có chữ | › renders every step as a named … | Pass | | |
| A10-08 | – | `SALES` + trạng thái | `computeStepStates` 8 tình huống (rỗng, hiện tại, tùy chọn, vòng, lỗi→chặn, ngoại lệ, không ánh xạ, nhiều thực thể, vòng/cạnh lạ) | Như mô tả trong ADR-121 | `status.test.ts` (8 ca) | Pass | | |
| A10-09 | – | fixture 4 cấp | roots / ancestry / lọc / luồng dữ liệu / hướng dẫn / quyền mở route | Đúng như kỳ vọng | `model.test.ts` (5 ca) | Pass | | |
| A10-10 | Người dùng có `sal.transaction.view` | catalog giả lập | Mở `/app/processes`, đi sâu 3 cấp | Cây 4 cấp, đường dẫn cấp trên đúng | `ProcessCenterPage.test.tsx` › shows the 4-level tree … | Pass | | |
| A10-11 | như trên | | Bấm bước "Giữ chỗ" | Đủ 10 mục chi tiết; "Mở màn hình" → `/app/holds`; nhãn gap/assumption | › labels gaps and assumptions … | Pass | | |
| A10-12 | không có quyền thu tiền | | `?step=deposit` | Không có liên kết, có thông báo thiếu quyền | › hides "Mở màn hình" … | Pass | | |
| A10-13 | – | | Tìm "dat coc", lọc loại hình Môi giới, phòng ban Pháp chế, phân hệ Nhân sự | Kết quả lọc đúng, chip bộ lọc, trạng thái rỗng | › searches without accents … | Pass | | |
| A10-14 | – | | Chế độ luồng dữ liệu, bấm "Hợp đồng" | Gửi tới Thu tiền qua bước "Soạn hợp đồng" | › shows the inter-module data flow … | Pass | | |
| A10-15 | – | route `/app/customers` | Gắn nút | Nút ẩn | `ProcessGuideButton.test.tsx` › is hidden … | Pass | | |
| A10-16 | – | route `/app/transactions/12` | Bấm nút, đọc ngăn kéo, Esc | 8 mục hướng dẫn, sơ đồ, Mở màn hình theo quyền, liên kết sang Trung tâm, Esc đóng | › opens a drawer … | Pass | | |
| A10-17 | – | trạng thái `DEPOSIT_PENDING` / `XYZ` | `ProcessStatusFlow` | "Đang ở: Thu tiền đặt cọc"; trạng thái không ánh xạ báo rõ; quy trình lạ không vẽ | `ProcessStatusFlow.test.tsx` | Pass | | |
| A10-18 | – | **danh mục thật** | Kiểm tra tham chiếu, route, bố cục | Không lỗi | `catalog.contract.test.ts` (3 ca) – chạy trên **bản tạm**; đạt | Pass | | Chạy lại sau khi ghép bản A08 |
| A10-19 | – | menu mới | `userGuides.test.ts`, `navigation.test.ts`, `InternalShell.test.tsx` | Vẫn đạt | `navigation.test.ts` (đã cập nhật danh sách menu kỳ vọng thêm `/app/processes`), `InternalShell.test.tsx` (+1 ca nút Sơ đồ nghiệp vụ), `userGuides.test.ts` | Pass | | |

## 3. Kết quả chạy cuối

Chạy trên `main` sau khi gộp A01–A10 và tích hợp (21/12/2026):

| Hạng mục | Kết quả |
|---|---|
| `dotnet build` | 0 lỗi |
| Architecture tests | 10 / 10 Pass |
| Unit tests | 689 / 689 Pass |
| Integration – SQL Server 2016+ | 171 Pass, 0 Fail, 22 Skip |
| Integration – chế độ SQL Server 2014 (`LANDBASE_TEST_SQLCOMPAT=legacy`) | 190 Pass, 0 Fail, 3 Skip |
| Migration + rollback V165–V171 (INT-06) | Pass sau khi sửa |
| `generate.mjs --check` | Up to date |
| Web `tsc -b` / `vitest run` / `vite build` | 0 lỗi / 159 tệp, 1 661 test Pass / build OK |

Ghi chú: một số bảng agent ở phần 2 ghi số test cũ hơn (đo trong worktree riêng trước khi gộp); số ở bảng này là số sau gộp.
