# A02 – Vòng đời dự án của chủ đầu tư (Developer & Project Management)

Phạm vi: `src/Modules/Project` (M04 – `prj.*`), `src/Modules/Land` (M03 – `land.*`, `ivm.*`), `web/src/modules/project`, `web/src/modules/land`.
Migration `V166__prj_lifecycle_stages.sql` (+ `database/rollback/V166__prj_lifecycle_stages.rollback.sql`), ADR-113 (`docs/design/adr-pending/ADR-113.md`).
Test tích hợp: `tests/LandBase.IntegrationTests/AuditProjectLifecycleTests.cs`.

## 1. Nghiệp vụ hiện tại (as implemented)

| Bước vòng đời | Có? | Bảng / API / màn hình / test | Dữ liệu từ đâu → đi đâu | Trạng thái & chuyển trạng thái |
|---|---|---|---|---|
| Nghiên cứu thị trường | Không (trước A02) | – ; nay: mục `MARKET_RESEARCH` của `prj.ProjectStage` | Báo cáo tải lên `doc.Document` → làm tài liệu chứng minh mục kiểm tra | Theo giai đoạn vòng đời (mới) |
| Tìm kiếm quỹ đất | Có (một phần) | `land.Parcel`, `/api/v1/land/parcels`, `ParcelsPage`, `LandTests` | Người nhập → thửa; `Parcel.ProjectId` gắn tay với dự án | Không có trạng thái "nguồn đất" (đang tiếp cận / đàm phán / đã có) – chỉ trạng thái pháp lý |
| Thẩm định pháp lý đất | Có | `land.Parcel.LegalStatus` UNVERIFIED → VERIFIED (người thứ hai, có GCN, step-up) / DISPUTED; trigger V125 | GCN `doc.Document` → xác minh | Cưỡng chế ở service + trigger 51200 |
| Phân tích hiệu quả đầu tư | Có | `ivm.InvestmentCase`, `ivm.CashFlowLine`, `ivm.AnalyticsSnapshot` (ADR-035, ADR-102), `/api/v1/ivm/cases…`, `CasesPage`, `InvestmentAnalyticsPage` | Thửa đất (`ivm.CaseParcel`) + báo cáo khả thi → NPV/IRR → snapshot đóng băng khi duyệt | DRAFT → PENDING_APPROVAL → APPROVED / CANCELLED qua workflow `INVESTMENT_CASE`, trigger 51201 |
| Phương án đầu tư | Có | như trên | – | như trên |
| Chấp thuận chủ trương đầu tư | Một phần | Văn bản pháp lý `lgl.LegalDocument` loại `INVESTMENT` (A04) ; nay: mục `INVESTMENT_POLICY` | – | Không có bước riêng trước A02 |
| Quy hoạch 1/500, thiết kế | Một phần | `lgl.LegalDocument` loại `PLANNING` ; nay: mục `PLANNING_DESIGN` | – | – |
| Giấy phép (môi trường, PCCC, GPXD) | Một phần | `lgl.LegalDocument` loại `ENVIRONMENT`/`FIRE`/`CONSTRUCTION` ; nay: mục `PERMITS` | – | – |
| Tổng mức đầu tư | Một phần | `ivm.InvestmentCase.TotalInvestment` (số nhập từ báo cáo khả thi); không có phiên bản "tổng mức đầu tư được phê duyệt" độc lập | – | – |
| Ngân sách dự án | Có (A06) | `bud.Budget/BudgetLine` (ADR-032/040) theo mã chi phí, workflow BUDGET | Mã chi phí dùng chung với dòng tiền phương án (ADR-102) | DRAFT → … → APPROVED → SUPERSEDED |
| Lựa chọn nhà thầu | Một phần (A07) | `pur.Supplier`, `pur.PurchaseRequest/Order`; **không có** hợp đồng thầu / đấu thầu | – | – |
| Thi công, tiến độ | Một phần (A07) | `ops.Milestone` (mốc, báo cáo – xác nhận 4 mắt) | Mốc → đặt hạn đợt thu theo tiến độ | PLANNED → REPORTED → CONFIRMED |
| Chi phí | Một phần | cam kết đơn mua vs ngân sách (`/bud/projects/{id}/comparison`); không có chi phí thực tế theo dự án | – | – |
| Chất lượng, nghiệm thu | Không (dự án) | Chỉ có kiểm tra hiện trạng căn khi bàn giao (`hdo.Inspection`, `hdo.Defect`) | – | – |
| Mở bán | Có | `prj.Subdivision.SalesGateLevel`, `lgl.SalesGateCheck/Decision` (workflow SALES_GATE), bảng giá `prop.PriceList*` | Quyết định duyệt → `prj.usp_SetSalesGateLevel` | CLOSED → HOLD → DEPOSIT → CONTRACT |
| Bàn giao | Có (A07) | `hdo.HandoverPlan/Item/Minutes…` | – | Kế hoạch có duyệt, 4 mắt |
| Bảo hành | Một phần | `prop.Property.WarrantyStatus`, `OpenWarrantyRequestCount`, phiếu CSKH `cs.Ticket` | – | – |
| Quyết toán | Không | – ; nay: mục `SETTLEMENT` | – | – |
| Đóng dự án | Một phần | `prj.Project.Status = COMPLETED` (trước A02 đổi tự do) | – | nay: máy trạng thái (mục 9) |

Phân cấp: một pháp nhân chủ đầu tư (`core.LegalEntity`) → nhiều dự án (`prj.Project.LegalEntityId`) → giai đoạn đầu tư / mở bán (`prj.ProjectPhase`) →
cây phân khu (`prj.Subdivision`: `ZONE`, `BLOCK`, `TOWER`, `STREET`, `FLOOR_GROUP`, `OTHER`, cha – con không giới hạn cấp, chống vòng lặp) → sản phẩm
(`prop.Property.SubdivisionId` bắt buộc, `PhaseId`, `FloorNo` dạng chữ, `UnitNo`). Tầng **không** là thực thể riêng. Lịch sử sản phẩm: chỉ có
**lịch sử trạng thái** (`prop.PropertyStatusHistory`, 7 chiều); **không có phiên bản thông tin sản phẩm** (diện tích, hướng… sửa đè).
Lịch sử giao dịch của căn: `sal.Transaction` + `sal.TransactionStatusHistory` theo `PropertyId`.

## 2. Nghiệp vụ chuẩn (thực tế chủ đầu tư Việt Nam)

Vòng đời điển hình (thứ tự gần đúng, nhiều bước chồng lấn): nghiên cứu thị trường → tìm và tiếp cận quỹ đất (nhận chuyển nhượng, đấu giá, đấu thầu
dự án, hợp tác) → thẩm định pháp lý đất và quy hoạch → báo cáo tiền khả thi / khả thi, phương án đầu tư nội bộ (hội đồng đầu tư) → chấp thuận chủ
trương đầu tư / chấp thuận nhà đầu tư → quy hoạch chi tiết 1/500 (hoặc tổng mặt bằng) → giao đất / cho thuê đất, nghĩa vụ tài chính về đất →
thiết kế cơ sở, thẩm định; môi trường; PCCC; giấy phép xây dựng (hoặc miễn phép) → tổng mức đầu tư được phê duyệt → ngân sách dự án → lựa chọn nhà
thầu, hợp đồng → khởi công, thi công, quản lý tiến độ – chi phí – chất lượng, nghiệm thu từng phần → đủ điều kiện kinh doanh, mở bán → nghiệm thu
hoàn thành, (kiểm tra công tác nghiệm thu của cơ quan nhà nước nếu thuộc diện) → bàn giao → bảo hành → quyết toán hợp đồng, quyết toán vốn đầu tư,
cấp giấy chứng nhận cho khách hàng → đóng dự án. Các thủ tục cụ thể và điều kiện áp dụng theo Luật Đầu tư, Luật Đất đai 2024, Luật Xây dựng, Luật
Nhà ở 2023, Luật Kinh doanh BĐS 2023 – **cần đối chiếu văn bản gốc / pháp chế**; hệ thống không mã hóa các điều kiện pháp lý này.
Mỗi bước cần: ai chịu trách nhiệm, đầu vào, sản phẩm đầu ra (văn bản / quyết định), điều kiện để coi là xong, ngày dự kiến – thực tế.

## 3. Logic sai (đã xác nhận, có bằng chứng)

| # | Lỗi | Bằng chứng | Mức | Xử lý |
|---|---|---|---|---|
| L1 | Trạng thái dự án đổi tự do giữa mọi trạng thái không cuối (PLANNING → COMPLETED, HANDING_OVER → CANCELLED…) | `ProjectService.ChangeStatusAsync` chỉ chặn trùng và trạng thái cuối (BQ-76 giả định) | M | **Đã sửa**: máy trạng thái chuẩn + quy tắc cấu hình `PRJ_STATUS_TRANSITIONS` |
| L2 | Xóa mềm dự án chỉ xét sản phẩm; thửa đất / phương án đầu tư còn trỏ tới dự án đã xóa, sau đó không lưu được thửa / phương án (`LAND_PROJECT_INVALID`, `IVM_PROJECT_INVALID`) | `ProjectService.DeleteAsync` + chỉ có `ProjectHasPropertiesGuard` | M | **Đã sửa**: `ProjectHasLandRecordsGuard` (`PRJ_HAS_PARCELS`, `PRJ_HAS_INVESTMENT_CASES`) |
| L3 | Phương án đầu tư đã duyệt trước khi có hồ sơ dự án không bao giờ gắn được vào dự án (trigger V125 khóa mọi UPDATE của phương án APPROVED; UpdateAsync chỉ cho DRAFT) → đứt liên kết đất → phương án → dự án | `ivm.TR_InvestmentCase_Write` (V125), `InvestmentService.UpdateAsync` | M | **Đã sửa**: `POST /ivm/cases/{id}/link-project` (một lần), V166 nới trigger đúng cho thay đổi này |
| L4 | Trùng mã thửa đất trả mã lỗi là câu tiếng Việt (tham số `ConflictException` bị đảo) | `ParcelService.CreateAsync`: `new ConflictException("LAND_PARCEL_EXISTS", $"…")` – chữ ký là `(message, code)` | L | **Đã sửa**, test hồi quy |
| L5 | Giai đoạn (`prj.ProjectPhase`) COMPLETED / CANCELLED có thể quay lại PLANNED / ACTIVE không lý do | `ProjectService.SavePhaseAsync` | L | **Đã sửa** (giả định giống trạng thái cuối của dự án – xem câu hỏi Q3) |
| L6 | Trang dự án tải **toàn bộ** phương án đầu tư rồi lọc phía trình duyệt | `useProjectInvestmentCases` (comment "endpoint has no projectId filter") | L | **Đã sửa**: `GET /ivm/cases?projectId=` |

Cùng lỗi L4 (đảo tham số `ConflictException`) ở module khác – không sửa (ngoài phạm vi): `AssetService.cs:65`, `DepreciationService.cs:125` (A07 Asset),
`MilestoneService.cs:50,77` (A07 Construction).

## 4. Chức năng thiếu

Đã làm (A02): theo dõi **vòng đời dự án theo giai đoạn + danh mục kiểm tra cổng** (mục 9). Còn thiếu (đề xuất, chưa làm):
1. Trạng thái nguồn đất / đàm phán quỹ đất (pipeline thương vụ đất: tiếp cận → đàm phán → đặt cọc → nhận chuyển nhượng), chi phí đất, đền bù GPMB.
2. Phiên bản "tổng mức đầu tư được phê duyệt" độc lập với phương án nội bộ; điều chỉnh tổng mức đầu tư.
3. Hợp đồng nhà thầu, đấu thầu / chào giá, nghiệm thu khối lượng, thanh toán nhà thầu, bảo lãnh – giữ lại bảo hành (A07).
4. WBS / Gantt, tiến độ cơ sở vs thực tế, cảnh báo chậm (A07 / M04 đợt sau).
5. Chi phí thực tế theo dự án / mã chi phí, quyết toán vốn đầu tư (A06).
6. Quản lý chất lượng, nghiệm thu hoàn thành công trình (A07).
7. Tự động gợi ý hoàn thành mục kiểm tra từ dữ liệu module khác (thửa đất đã xác minh, phương án đã duyệt, ngân sách đã duyệt, cổng mở bán đã mở,
   kế hoạch bàn giao đã duyệt) – cần hợp đồng đọc từng module.
8. Điều kiện đóng dự án (chặn COMPLETED khi còn công nợ, khiếu nại, bảo hành mở) – **chưa có quy tắc**, câu hỏi Q1.
9. Tạo dự án từ phương án đầu tư đã duyệt (sao chép tên, diện tích, tổng mức đầu tư) – hiện chỉ gắn.

## 5. Dữ liệu thiếu

- Đã thêm: `prj.ProjectStage`, `prj.ProjectStageCheck` (V002–V004 sinh lại + V166).
- Còn thiếu: thực thể tầng (không cần nếu dùng `FLOOR_GROUP` + `FloorNo`, xem mục 9); phiên bản thông tin sản phẩm (A03); `land.Parcel` thiếu
  trạng thái thương vụ, giá / chi phí đất, nghĩa vụ tài chính đất; `prj.Project` thiếu tổng vốn đầu tư được duyệt, hình thức đầu tư (tự làm / BCC /
  liên doanh – BQ-02), mã số dự án theo văn bản chấp thuận.

## 6. Trùng lặp

- `prj.ProjectPhase` (giai đoạn đầu tư / mở bán, dùng cho sản phẩm, khuyến mãi ADR-083) ≠ `prj.ProjectStage` (giai đoạn vòng đời quản lý dự án).
  Hai khái niệm khác nhau, giữ cả hai; giao diện đặt tên "Giai đoạn" và "Vòng đời" để tránh nhầm. Không tạo bảng trùng với `lgl.LegalDocument`:
  mục kiểm tra chỉ dẫn tới tài liệu (`doc.Document`), văn bản pháp lý vẫn quản lý ở A04.
- `ivm.InvestmentCase.TotalInvestment` vs ngân sách `bud.Budget.TotalAmount`: hai con số khác bản chất (phương án vs ngân sách thực hiện); không trùng.

## 7. Vấn đề liên thông

| Gửi | Nhận | Dữ liệu | Tình trạng |
|---|---|---|---|
| `land.Parcel` | `prj.Project` | `ProjectId` (FK thật, gắn tay) | Có; nay chặn xóa dự án khi còn thửa |
| `ivm.InvestmentCase` | `prj.Project` | `ProjectId` (FK thật) | Trước A02 không gắn được sau khi duyệt → **đã sửa** |
| `ivm.CaseParcel` | `land.Parcel` | FK thật | Có |
| `ivm.CashFlowLine.CategoryCode` | `bud.BudgetLine.CostCode` | mã chi phí (chuỗi, không FK) | Có cảnh báo mã chưa có trong ngân sách (ADR-102) |
| `prj.Project` | `bud.Budget` | `ProjectId` FK | Có; ngân sách không tham chiếu phương án đầu tư đã duyệt (nên có `InvestmentCaseId` – A06) |
| `prj.Project`/`Subdivision` | `ops.Milestone` | FK | Có |
| `prj.Subdivision` | `prop.Property` | `SubdivisionId` FK bắt buộc | Có |
| `prj.Subdivision.SalesGateLevel` | `prop` / `sal` | chỉ đổi qua quyết định lgl đã duyệt | Có |
| `prj.ProjectStage` | các module | Mục kiểm tra chưa tự đọc dữ liệu module khác | Thiếu (mục 4.7) |
| `prj.Project.Status` | `prj.ProjectStage` | Không tự đồng bộ | Cố ý (Q2) |

## 8. Rủi ro

| Rủi ro | Mức | Giảm thiểu |
|---|---|---|
| Máy trạng thái chuẩn không khớp mô hình doanh nghiệp (cho thuê, môi giới, đất nền) → bị chặn | M | Quy tắc `PRJ_STATUS_TRANSITIONS` cấu hình được theo pháp nhân / dự án (duyệt 4 mắt), không cấu hình thì dùng chuẩn |
| Danh mục mẫu bị hiểu là nghĩa vụ pháp lý | M | Ghi rõ "gợi ý", mọi mục đặt Không áp dụng (ghi chú) / không bắt buộc được; không có cảnh báo pháp lý tự động |
| Nới trigger `ivm.TR_InvestmentCase_Write` | L | Chỉ cho ProjectId NULL → giá trị khi APPROVED, các cột duyệt / số liệu không đổi; test `Audit_land_records…` kiểm tra số liệu vẫn bị khóa (51201) |
| Hoàn thành giai đoạn không qua 4 mắt | L | Nhật ký đầy đủ; câu hỏi Q4 |
| Rollback V166 làm mất dữ liệu vòng đời | L | Script rollback chỉ xóa bảng khi rỗng |
| Category quy tắc là `PROPERTY` (enum `core.BusinessRuleDefinition.Category` chưa có `PROJECT`) | L | Yêu cầu A09 thêm `PROJECT` |

## 9. Đề xuất và phần ĐÃ LÀM

**Đã làm (code + test):**
1. **Vòng đời dự án** – `ProjectLifecycleService` (`src/Modules/Project/LandBase.Modules.Project/ProjectLifecycleService.cs`), bảng
   `prj.ProjectStage` / `prj.ProjectStageCheck` (model + V002–V004 sinh lại), V166 (DENY DELETE, DENY UPDATE cột khóa, trigger 51660 / 51661),
   quyền `prj.lifecycle.manage`, API `GET /prj/projects/{id}/lifecycle`, `POST …/lifecycle/init`, `POST|PUT …/lifecycle/stages[/{id}]`,
   `POST …/stages/{id}/transition`, `POST|PUT …/stages/{id}/checks[/{id}]`, `POST …/checks/{id}/status`. Danh mục mẫu 17 giai đoạn (`LifecycleTemplate`).
   Quy tắc: START / COMPLETE (không còn mục bắt buộc PENDING) / SKIP (lý do) / REOPEN (lý do); mục DONE cần tài liệu cùng pháp nhân nếu
   `RequiresEvidence`; NOT_APPLICABLE cần ghi chú; khóa mục khi giai đoạn xong / bỏ qua; chỉ đọc khi dự án COMPLETED / CANCELLED; nhật ký mọi thao tác.
   Web: thẻ **Vòng đời** (`web/src/modules/project/components/ProjectLifecycle.tsx`, `lifecycle.ts`), chọn tài liệu bằng `DocumentPicker`.
2. **Máy trạng thái dự án** (L1) – `ProjectCatalog.StandardTransitions` + quy tắc `PRJ_STATUS_TRANSITIONS` (không chặn khi thiếu); lỗi
   `PRJ_STATUS_TRANSITION_NOT_ALLOWED`; `GET /prj/projects/{id}/status-targets`; hộp thoại Đổi trạng thái chỉ hiện bước được phép; nhật ký ghi
   phiên bản quy tắc đã áp dụng. Máy chuẩn:
   PLANNING → PRE_DEVELOPMENT | SUSPENDED | CANCELLED; PRE_DEVELOPMENT → PLANNING | UNDER_CONSTRUCTION | SELLING | SUSPENDED | CANCELLED;
   UNDER_CONSTRUCTION → SELLING | HANDING_OVER | SUSPENDED | CANCELLED; SELLING → UNDER_CONSTRUCTION | HANDING_OVER | SUSPENDED | CANCELLED;
   HANDING_OVER → SELLING | COMPLETED | SUSPENDED; SUSPENDED → mọi trạng thái đang làm | CANCELLED; COMPLETED / CANCELLED: cuối.
3. **Chặn xóa dự án** còn thửa đất / phương án chưa hủy (L2) – `ProjectHasLandRecordsGuard` trong `LandModule.cs`.
4. **Gắn phương án đã duyệt vào dự án** (L3) – `InvestmentService.LinkProjectAsync`, `POST /ivm/cases/{id}/link-project`, V166 trigger; nút
   **Gắn dự án** ở `CasesPage`. Lọc `GET /ivm/cases?projectId=` (L6).
5. Sửa mã lỗi trùng thửa đất (L4); giai đoạn COMPLETED / CANCELLED không đổi trạng thái (L5).
6. Hướng dẫn `docs/user-guide/05-du-an.md` (vòng đời, máy trạng thái, mã lỗi mới), i18n `audit02.*` + `errors.*`, ADR-113.

**Phân cấp block / tầng – thiết kế (không thêm bảng):** cây `prj.Subdivision` đã đủ biểu diễn dự án → phân khu (`ZONE`) → block / tòa (`BLOCK`,
`TOWER`) → nhóm tầng (`FLOOR_GROUP`, tùy chọn) → sản phẩm (`SubdivisionId`, `FloorNo`). Một bảng tầng riêng chỉ cần khi quản lý mặt bằng tầng /
hệ số giá theo tầng; khi đó thêm bổ sung `prj.Floor` (SubdivisionId, FloorCode, FloorIndex, mặt bằng `doc.Document`) và `prop.Property.FloorId`
**nullable** điền dần từ `FloorNo` – đề xuất, chưa làm (Q6).

**Đề xuất tiếp:** mục 4.

## 10. Test cases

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

## 11. Giả định / Câu hỏi nghiệp vụ (cho BUSINESS_QUESTIONS.md)

- Q1 – Điều kiện để chuyển dự án sang **Hoàn thành**: phải xong quyết toán, bàn giao 100 %, hết bảo hành, không còn công nợ / khiếu nại? Ai duyệt?
  (Giả định: không chặn; chỉ máy trạng thái.)
- Q2 – Trạng thái dự án có tự đổi theo giai đoạn vòng đời (ví dụ hoàn thành `SALES_LAUNCH` → SELLING) không? (Giả định: không, hai thứ độc lập.)
- Q3 – Giai đoạn đầu tư / mở bán (`ProjectPhase`) đã hoàn thành / hủy có được mở lại không? (Giả định: không, như dự án – BQ-76.)
- Q4 – Hoàn thành giai đoạn vòng đời có cần người thứ hai duyệt (4 mắt) với các giai đoạn pháp lý (chủ trương đầu tư, giấy phép)? (Giả định: không.)
- Q5 – Máy trạng thái chuẩn (mục 9.2) có phù hợp? Đặc biệt: cho PRE_DEVELOPMENT → SELLING (đất nền / bán khi đủ điều kiện trước khởi công);
  cấm HANDING_OVER → CANCELLED; COMPLETED chỉ sau HANDING_OVER (dự án cho thuê / môi giới cấu hình riêng). Cập nhật BQ-76.
- Q6 – Có cần thực thể **tầng** (mặt bằng tầng, hệ số giá theo tầng) hay `FloorNo` + nhóm tầng là đủ?
- Q7 – Danh mục giai đoạn mẫu (17 giai đoạn) và mục nào **bắt buộc / cần tài liệu** – pháp chế và Ban QLDA xác nhận; có cần mẫu theo loại dự án
  (căn hộ, đất nền, khu công nghiệp)?
- Q8 – Một phương án đầu tư đã duyệt có được gắn lại sang dự án khác (tách / gộp dự án)? (Giả định: không, gắn một lần.)

## 12. Yêu cầu cho integrator / agent khác

- **Integrator**: gộp ADR-113 vào `00-ADR.md` + dòng README; thêm Q1–Q8 vào `BUSINESS_QUESTIONS.md` (cập nhật BQ-76 theo máy trạng thái mới);
  chạy toàn bộ integration suite và `SqlServer2014*` (trigger mới dùng `CREATE OR ALTER TRIGGER` như V164 – qua `LegacyMigrationRewriter`).
- **A09**: thêm `PROJECT` vào enum `core.BusinessRuleDefinition.Category` (hiện dùng `PROPERTY` cho `PRJ_STATUS_TRANSITIONS`); sửa lỗi đảo
  tham số `ConflictException` có hệ thống (cân nhắc analyzer / test kiến trúc).
- **A07**: `ConflictException` đảo tham số ở `AssetService.cs:65`, `DepreciationService.cs:125`, `MilestoneService.cs:50,77`; hợp đồng nhà thầu,
  nghiệm thu hoàn thành, WBS – có thể đọc vòng đời (`prj.ProjectStage` qua hợp đồng đọc M04, chưa có) để gợi ý mục kiểm tra.
- **A03**: (1) **phiên bản thông tin sản phẩm** (`prop.PropertyRevision` chỉ ghi thêm: diện tích, hướng, tầng, thuộc tính – ai, lúc, lý do) vì hiện
  sửa đè; (2) kiểm `FloorNo` ≤ `FloorsAbove` của tòa cha; (3) nếu Q6 = cần tầng: `prop.Property.FloorId` nullable điền dần.
- **A06**: `bud.Budget` nên tham chiếu phương án đầu tư / tổng mức đầu tư đã duyệt (`InvestmentCaseId` nullable); chi phí thực tế theo dự án.
- **A04**: mục kiểm tra `INVESTMENT_POLICY`, `PLANNING_DESIGN`, `PERMITS` có thể dẫn tới `lgl.LegalDocument` đã xác minh (cần hợp đồng đọc của M05).
- **A08 / A10**: sơ đồ quy trình "Vòng đời dự án" có thể lấy từ `LifecycleTemplate` (17 giai đoạn); thẻ **Vòng đời** là nơi người dùng biết
  "đang ở bước nào, cần gì để xong, ai chịu trách nhiệm".
- **A01**: mẫu vòng đời theo mô hình doanh nghiệp (chủ đầu tư / phát triển KCN / cho thuê) – hiện một mẫu chung, doanh nghiệp bỏ qua / thêm giai đoạn.
