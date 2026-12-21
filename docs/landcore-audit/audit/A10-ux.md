# A10 – UX/UI & trải nghiệm người dùng ERP (Business Process Center)

Người lập: Agent 10. Ngày: 21/12/2026. Phạm vi sửa: `web/src/modules/processes/**`, `web/src/design-system/FlowDiagram*.ts(x)`, nút shell
"Sơ đồ nghiệp vụ", route + menu `/app/processes`, hướng dẫn `docs/user-guide/31-quy-trinh-nghiep-vu.md`, ADR-121 (`docs/design/adr-pending/ADR-121.md`).
Phần rà soát UX chung (mục 1–8) chỉ đọc mã, đề xuất cho các agent sở hữu từng module.

## 1. Nghiệp vụ hiện tại (as implemented)

| Khu vực | Hiện trạng | Tệp |
|---|---|---|
| Shell nội bộ | Sidebar 12 nhóm, thu gọn dạng rail, tìm menu không dấu, ⌘K, breadcrumb tự sinh, "Hướng dẫn" mở hướng dẫn của màn hình (ADR-098/109). Chưa có chỗ nào giải thích **quy trình** xuyên phân hệ. | `web/src/shells/internal/InternalShell.tsx`, `navigation.ts`, `shellModel.ts` |
| Trang chủ / dashboard | `HomePage` = `ExecutiveOverview` (KPI, dòng tiền, phê duyệt, thông báo, quỹ đất, dự án) + dashboard động được chọn làm trang chủ (ADR-077) + `DashboardPanel` lọc theo **dự án và khoảng ngày**. Không có lọc theo **phòng ban**, **pháp nhân trong tập đoàn** (chỉ qua bộ chọn pháp nhân của shell) hay **loại hình doanh nghiệp**. | `web/src/pages/HomePage.tsx`, `modules/reporting/home/ExecutiveOverview.tsx`, `modules/reporting/DashboardPanel.tsx` |
| Dashboard động | Người dùng tự thiết kế (Report Studio + Dashboards), có bộ lọc riêng (`dashboards/FilterBar.tsx`). | `modules/reporting/dashboards/*` |
| Danh sách / bộ lọc | 34 tệp module dùng `FilterBar` chung (tìm kiếm, chip bộ lọc, "Xóa bộ lọc", số kết quả); `DataTable` chung (ADR-111). Còn 20 tệp tự viết `<table>` (vd `sales/pages/TransactionDetailPage.tsx`, `collection/pages/LatePenaltiesPage.tsx`, `admin/pages/RulesPage.tsx`, `property/pages/PaymentPlansPage.tsx`). | `web/src/design-system/FilterBar.tsx`, `DataTable.tsx` |
| Trạng thái hồ sơ | Trang chi tiết (giao dịch, hợp đồng, bàn giao, đề nghị thanh toán) hiển thị trạng thái bằng badge + nút thao tác; **không có** hình ảnh "đang ở bước nào trong quy trình, bước tiếp theo là gì, ai làm". | ví dụ `modules/sales/pages/TransactionDetailPage.tsx` (`SalStatus`, `quotationActions`) |
| Quy trình phê duyệt | Định nghĩa workflow ở `admin/workflows`, hộp duyệt `approvals` – là quy trình duyệt kỹ thuật, không phải bản đồ nghiệp vụ. | `modules/admin/pages/WorkflowsPage.tsx`, `modules/workflow/pages/ApprovalInboxPage.tsx` |
| Hướng dẫn | 31 hướng dẫn theo màn hình (7 mục bắt buộc, kiểm thử `userGuides.test.ts`), không có hướng dẫn theo **quy trình** hay theo **vai trò** (A01 viết `roles/*.md`). | `docs/user-guide/*`, `web/src/platform/help/*` |

## 2. Nghiệp vụ chuẩn (thực tế ERP BĐS)

- Người dùng ERP BĐS làm việc theo **chuỗi**: quỹ đất → đầu tư → pháp lý → dự án → sản phẩm/giá → marketing → CRM → giữ chỗ/đặt cọc → HĐMB →
  thu tiền → thi công → bàn giao → CSKH/vận hành; kế toán, ngân sách, mua sắm chạy song song. Mỗi phòng ban cần thấy **đầu vào nhận từ ai, đầu ra
  giao cho ai**, và trạng thái của **một hồ sơ cụ thể** trên chuỗi đó.
- Dashboard thực tế được cắt theo: **dự án** (chủ đầu tư), **phòng ban / vai trò** (KD, KT, PC, ĐH), **pháp nhân / công ty con** (tập đoàn),
  **kênh / đại lý** (phân phối, sàn), **danh mục tài sản cho thuê** (quản lý – khai thác). Mô hình kinh doanh khác nhau thì trang chủ khác nhau.
- Mọi màn hình nghiệp vụ nên trả lời 6 câu: đang ở bước nào, làm gì tiếp, dữ liệu từ đâu, dữ liệu đi đâu, ai chịu trách nhiệm, điều kiện hoàn thành.

## 3. Logic sai (đã xác nhận)

Không phát hiện lỗi logic nghiệp vụ trong phạm vi UI của A10 (phạm vi là tính năng mới). Các vấn đề UX đã xác nhận (không phải lỗi dữ liệu):

| # | Vấn đề | Bằng chứng | Ảnh hưởng |
|---|---|---|---|
| U1 | Không có nơi nào hiển thị quy trình xuyên phân hệ, người dùng mới không biết bước tiếp theo / phân hệ nhận dữ liệu. | Không có route/thành phần nào trước ADR-121 (`grep -r "process" web/src/modules` chỉ ra workflow phê duyệt). | Đào tạo lâu, nhập sai thứ tự (vd tạo phiếu thu trước khi giao dịch có lịch thanh toán). **Đã xử lý** (Trung tâm quy trình + nút Sơ đồ nghiệp vụ). |
| U2 | Trạng thái hồ sơ chỉ là một badge, không có ngữ cảnh "bước". | `TransactionDetailPage.tsx`, `ContractDetailPage.tsx`, `HandoverItemPage.tsx`, `PaymentRequestsPage.tsx` | **Đã cung cấp** `ProcessStatusFlow`; integrator gắn vào 4 trang (mục 12). |
| U3 | Trang chủ không cá nhân hoá theo phòng ban / mô hình kinh doanh. | `HomePage.tsx` chỉ rẽ nhánh theo quyền `rpt.report.view` / `rpt.dashboard.view`. | Nhân viên kế toán và kinh doanh thấy cùng KPI tổng. Đề xuất mục 9. |
| U4 | 20 tệp còn tự viết `<table>` (không sắp xếp/cố định header/điều hướng bàn phím như `DataTable`). | danh sách ở mục 1 | Không nhất quán; đề xuất chuyển dần sang `DataTable`/`LedgerTable` (agent sở hữu module). |

## 4. Chức năng thiếu

- (Đã làm) Trung tâm quy trình 4 cấp, sơ đồ có thu phóng/bàn phím, chi tiết bước, luồng dữ liệu liên module, nút sơ đồ trên mọi màn hình có quy trình,
  lớp phủ trạng thái trực tiếp.
- (Chưa làm – ngoài phạm vi) Bộ lọc loại hình doanh nghiệp mặc định theo cấu hình mô hình kinh doanh của tenant (cần API ADR-112 của A01).
- (Chưa làm) Trang chủ theo vai trò / phòng ban; "Việc của tôi" gộp các bước `current` mà người dùng là người phụ trách (cần API tổng hợp hồ sơ
  đang chờ theo vai trò – mới có hộp duyệt).
- (Chưa làm) Biên tập sơ đồ quy trình trên giao diện quản trị (chờ quyết định – câu hỏi mục 11).

## 5. Dữ liệu thiếu

- Danh mục quy trình là dữ liệu tĩnh đi kèm mã (ADR-119) – không có bảng CSDL; đủ cho mục đích tài liệu. Nếu doanh nghiệp muốn tự sửa → cần bảng
  + API (chưa tạo, tránh trùng `wf` workflow definitions).
- Lớp phủ trực tiếp cần trạng thái thật của hồ sơ (đã có trong API chi tiết của từng module) – không cần API mới.

## 6. Trùng lặp

- `FlowDiagram` không trùng thành phần nào (design system chưa có đồ thị; `Timeline` là danh sách dọc). Không dùng lại `admin/workflows`
  (định nghĩa bước duyệt kỹ thuật) để tránh trộn hai khái niệm.
- Kiểm tra quyền "Mở màn hình" **tái sử dụng** `visibleNavigation`, `findNavItem` và bảng `PARENTS` của shell (chỉ thêm `export` cho `PARENTS`).

## 7. Vấn đề liên thông

- Chế độ **Luồng dữ liệu liên module** tổng hợp `nextModules` của mọi bước: phân hệ nào gửi dữ liệu cho phân hệ nào, qua bước nào. Chất lượng phụ thuộc
  danh mục A08 – kiểm thử hợp đồng `catalog.contract.test.ts` chặn tham chiếu gãy (bước/cạnh/quy trình con/route không tồn tại).
- Nút "Sơ đồ nghiệp vụ" dựa vào `routes` của quy trình: màn hình nào không có quy trình khai báo route thì nút ẩn (đúng yêu cầu), nhưng nghĩa là danh mục
  phải phủ đủ route để tính năng hữu ích.

## 8. Rủi ro

| Mức | Rủi ro | Giảm thiểu |
|---|---|---|
| M | Danh mục quy trình lệch với phần mềm khi code thay đổi (route đổi, trạng thái mới). | Kiểm thử hợp đồng route ↔ `router.tsx`; trạng thái không ánh xạ được hiện cảnh báo thay vì đoán. |
| M | Suy luận trạng thái bước không ánh xạ (done/skipped) có thể sai với quy trình rẽ nhánh phức tạp. | Quy tắc thuần, có kiểm thử, ghi trong ADR; danh mục nên ánh xạ trực tiếp bước quan trọng. |
| L | Bản tạm `catalog/index.ts` lọt vào nhánh chính. | Ghi rõ trong tệp, ADR, báo cáo: integrator lấy bản A08. |
| L | Hiệu năng sơ đồ lớn (> 150 nút). | Bố cục O(V·E) nhẹ; kiểm thử 40 nút < 25 ms bố cục; khung nhìn không vẽ lại khi đổi trạng thái. |

## 9. Đề xuất và phần đã triển khai

### Đã triển khai (A10)

| Hạng mục | Tệp |
|---|---|
| `FlowDiagram` – SVG, bố cục phân tầng + làn bơi (LR/TB), hình theo `StepKind`, nét theo `EdgeKind`, thu phóng (nút, Ctrl/⌘+cuộn, chụm), kéo, vừa màn hình, 100 %, bàn phím (tab dừng luân phiên, mũi tên theo không gian, Home/End, Enter/Space, + − 0), trạng thái bằng token + biểu tượng + chữ, chú giải, sáng/tối qua token, không `<style>` | `web/src/design-system/FlowDiagram.tsx`, `FlowDiagramLayout.ts` |
| Trung tâm quy trình `/app/processes(/:id)`: cây 4 cấp + đi sâu + đường dẫn cấp trên, tìm không dấu, lọc Cấp/Phòng ban/Phân hệ/Loại hình DN (URL), thẻ thông tin, ghi chú gap/assumption/rule, sơ đồ, chi tiết bước, chế độ Luồng dữ liệu liên module | `web/src/modules/processes/pages/ProcessCenterPage.tsx`, `model.ts` |
| Chi tiết bước (10 mục + quyền + nguồn, nhãn giả định), "Mở màn hình" theo quyền menu, "Mở quy trình con" | `components/StepDetails.tsx` |
| Nút **Sơ đồ nghiệp vụ** trên thanh trên cùng (ẩn khi không có quy trình), ngăn kéo Hướng dẫn quy trình | `components/ProcessGuideButton.tsx`, `ProcessGuidePanel.tsx`, `web/src/shells/internal/InternalShell.tsx` |
| Lớp phủ trực tiếp `ProcessStatusFlow` + `computeStepStates` | `components/ProcessStatusFlow.tsx`, `status.ts` |
| Nạp danh mục lười (chunk riêng) | `catalogLoader.ts` |
| Route, menu (Tổng quan → Trung tâm quy trình nghiệp vụ, `perms: []`), i18n `processes`, hướng dẫn 31 | `web/src/app/router.tsx`, `navigation.ts`, `vi.json`, `platform/help/guides.ts`, `docs/user-guide/31-quy-trinh-nghiep-vu.md`, `index.md` |
| **Bản tạm** danh mục (1 quy trình mẫu) để biên dịch | `web/src/platform/processes/catalog/index.ts` – **integrator lấy bản của A08** |

### Đề xuất UX cho các agent khác (không làm trong phạm vi A10)

1. **Trang chủ theo vai trò / phòng ban / mô hình** (A01 + reporting): chọn bộ thẻ KPI theo mô hình kinh doanh (chủ đầu tư: tồn kho, tỷ lệ hấp thụ,
   tiến độ pháp lý; phân phối/sàn: lead, booking, hoa hồng; cho thuê: tỷ lệ lấp đầy, công nợ thuê). Thêm bộ lọc **phòng ban** và **pháp nhân**
   (tập đoàn) vào `DashboardPanel` cạnh bộ lọc dự án.
2. **"Việc của tôi"**: thẻ trang chủ liệt kê hồ sơ đang ở bước `current` mà vai trò người dùng phụ trách (cần API – CR mới).
3. **Gắn `ProcessStatusFlow`** đầu trang chi tiết giao dịch, hợp đồng, hạng mục bàn giao, đề nghị thanh toán (mục 12).
4. **Bảng**: chuyển 20 tệp `<table>` tự viết sang `DataTable`/`LedgerTable` (sắp xếp, header cố định, bàn phím, mật độ).
5. **Biểu mẫu**: ở biểu mẫu nhiều bước (giao dịch, hợp đồng) hiển thị "điều kiện chuyển bước" ngay cạnh nút hành động (lấy từ `exitCriteria`),
   vô hiệu hoá nút kèm lý do thay vì để máy chủ trả lỗi.
6. **Bộ lọc**: lưu bộ lọc trên URL ở mọi danh sách (Trung tâm quy trình đã làm) để gửi đường dẫn cho đồng nghiệp; thêm "bộ lọc đã lưu" theo người dùng.
7. **Menu**: thêm từ khoá theo thuật ngữ thực tế (HĐMB, TTĐC, VAT đầu ra…) – tìm menu đã không dấu.

## 10. Test cases

Kiểm thử chạy bằng `npx vitest run` (vitest + Testing Library, jsdom). Chi tiết lần chạy: mục "Kết quả chạy" cuối tệp.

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

## 11. Giả định / Câu hỏi nghiệp vụ

- GĐ-1: "Phòng ban" trong bộ lọc = làn bơi (`lane`) của bước trong danh mục, không phải cây tổ chức HR của tenant (`hr/org`). Có cần ánh xạ làn ↔ phòng ban thật?
- GĐ-2: Bước tùy chọn chưa ánh xạ trạng thái nằm trước bước đã qua được hiển thị "Bỏ qua / không áp dụng" (không biết chắc đã làm hay chưa).
- CH-1: Bộ lọc **Loại hình doanh nghiệp** có mặc định theo mô hình kinh doanh khi khởi tạo tenant (ADR-112) không?
- CH-2: Doanh nghiệp có cần tự sửa sơ đồ (thêm bước, đổi phòng ban, đổi tên) không, hay dùng danh mục chuẩn theo phiên bản?
- CH-3: Trang chủ theo vai trò: bộ KPI nào cho từng mô hình (chủ đầu tư, phân phối, sàn, cho thuê, tập đoàn)?

## 12. Yêu cầu cho integrator / agent khác

1. **Lấy `web/src/platform/processes/catalog/index.ts` của Agent 08** (bản trong nhánh A10 là bản tạm). Giữ 3 export `PROCESSES`, `processById(id)`,
   `processesForRoute(pathname)`. Sau khi ghép chạy `npx vitest run src/modules/processes` – `catalog.contract.test.ts` kiểm danh mục thật.
2. Gắn lớp phủ trực tiếp (mỗi trang một dòng, đặt dưới `PageHeader`):
   - `modules/sales/pages/TransactionDetailPage.tsx`: `<ProcessStatusFlow processId="<id quy trình giao dịch của A08>" status={{ entity: 'SalesTransaction', value: tx.status }} />`
   - `modules/contract/pages/ContractDetailPage.tsx`, `modules/handover/pages/HandoverItemPage.tsx`, `modules/finance/pages/PaymentRequestsPage.tsx` (bảng chi tiết)
   – `entity` phải trùng `step.status.entity` trong danh mục A08. Import: `import { ProcessStatusFlow } from '../../processes/components/ProcessStatusFlow'`.
3. ADR-121 và dòng README trong `docs/design/adr-pending/ADR-121.md`. Câu hỏi CH-1..3 vào `BUSINESS_QUESTIONS.md`.
4. Nếu agent khác cũng thêm hướng dẫn số 31: đổi số tệp `31-quy-trinh-nghiep-vu.md` và cập nhật `guides.ts` / `index.md`.
5. Sau khi ghép `types.ts` mới (có `URBAN_INDUSTRIAL_PARK`): thêm giá trị này vào `ENTERPRISE_TYPES` trong `web/src/modules/processes/model.ts` (nhãn i18n đã có; bộ lọc vẫn hiện nó nếu danh mục dùng).
6. A01: khi có API mô hình kinh doanh, truyền loại hình mặc định vào bộ lọc `?ent=` của `/app/processes`.

## Kết quả chạy (21/12/2026, worktree A10)

- `npx tsc -b`: 0 lỗi.
- `npx vitest run` (toàn bộ web): **151 tệp, 1340 ca – đạt hết**. Lần chạy đầu có 2 ca của A10 hỏng (kiểm thử FlowDiagram import fixture
  từ `modules` – vi phạm `architecture.test.ts`; ca lọc của trang vượt 5 s khi máy quá tải) – đã sửa (fixture riêng trong tệp kiểm thử,
  timeout 30 s cho bộ kiểm thử trang); 2 ca khác (GIS, bàn giao) chỉ hết giờ do tải máy, chạy lại đạt.
- `npx vite build`: đạt; `ProcessCenterPage` 11,4 kB, danh mục là chunk riêng (nạp lười từ shell), shell không tăng đáng kể.
- Sau ghi chú integrator: thêm `errors.CONFLICT` (vi.json; `CONCURRENCY_CONFLICT` đã có sẵn, giữ nguyên), nhãn loại hình
  `URBAN_INDUSTRIAL_PARK`; bộ lọc loại hình tự thêm loại hình xuất hiện trong danh mục. Chạy lại `tsc -b` + 23 tệp kiểm thử liên quan: đạt.
- **Chưa chạy** `catalog.contract.test.ts` trên danh mục thật của A08 (chưa có trong worktree) – integrator chạy sau khi ghép.
