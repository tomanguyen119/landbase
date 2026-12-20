# 01 – UI/UX Audit giao diện web LandCore (PHASE 1 – Discovery)

Người lập: Agent 01 (Chief Product & UX Architect) + Agent 03 (Frontend Architecture). Ngày: 20/12/2026. Phạm vi: `web/src` tại commit `b4d6a2a`.
Tài liệu chỉ đọc mã – không sửa mã ứng dụng. Số liệu đếm bằng `grep` trên mã nguồn (không tính tệp `*.test.*`).

## 1. Tóm tắt điều hành

| Chỉ số | Giá trị |
|---|---|
| Shell | 4: nội bộ (`/app`), khách hàng (`/portal`), đại lý (`/agency`), nhà cung cấp (`/vendor`) |
| Route | 116 mục trong `router.tsx` (94 dưới `/app`, 70 có trên menu) – xem `02-INVENTORY.md` |
| Module web | 27 thư mục `web/src/modules/*`, 106 trang `*Page*.tsx`, ~27 700 dòng TS/TSX (module) |
| Menu nội bộ | 9 nhóm, 70 mục (`navigation.ts`) |
| Design system | 7 thành phần (`Button, Card, Loading, EmptyState, ErrorState, Field, Dialog, PageHeader`) + `Combobox` + bộ biểu đồ (ADR-077) |
| Màu hard-code | Gần như sạch: 0 lớp palette thô Tailwind (`bg-blue-500`, `text-gray-…`), hex chỉ ở `Logo.tsx` (6) và `CataloguesPage.tsx` (1) |
| Bản đồ / GIS | **Không có** thư viện bản đồ, không có API hình học (xem `03-GIS-GAP-ANALYSIS.md`) |

**Đánh giá chung.** Nền móng kỹ thuật tốt (token ngữ nghĩa, kiểm thử tương phản, i18n, lazy route, phân quyền menu, trạng thái Loading/Empty/Error gần như
ở mọi trang). Điểm yếu nằm ở **lớp trình bày**: bảng màu hiện tại (navy + vàng gold, nền tối xanh navy) khác hẳn bảng màu chủ sản phẩm yêu cầu;
thiếu thành phần cấp cao (DataTable, Toolbar, FormField cho select/textarea, Tabs, Badge, Breadcrumb, Drawer, Toast, ConfirmDialog) nên mỗi trang tự viết
bảng/form/tab; shell chưa có Global Search, Quick Actions, breadcrumb, sidebar thu gọn dạng icon; không có GIS.

## 2. Phát hiện ưu tiên

P1 = chặn mục tiêu hoặc rủi ro chất lượng/tuân thủ; P2 = ảnh hưởng nhất quán/UX rõ; P3 = tinh chỉnh.

| # | Mức | Phát hiện | Bằng chứng (tệp) | Đề xuất / Agent |
|---|---|---|---|---|
| F01 | **P1** | **CSP production chặn token màu.** `applyTokens()` và `ensureChartStyles()` chèn thẻ `<style>` lúc chạy; CSP của nginx/IIS là `style-src 'self'` (không `unsafe-inline`). Đã tái hiện bằng Chromium với cùng CSP: thẻ `<style>` bị chặn, biến `--canvas` rỗng, console báo vi phạm CSP. Hệ quả có thể: bản deploy mất toàn bộ màu ngữ nghĩa và màu biểu đồ. Cần kiểm chứng trên bản deploy thật. | `design-system/tokens.ts` (`applyTokens`), `design-system/charts/palette.ts:37`, `deploy/nginx/templates/snippets/headers-web.conf.template:4`, `deploy/windows-iis/web.config:152` | Agent 02: sinh `tokens.css` tĩnh lúc build (vite plugin hoặc file CSS sinh từ `tokens.ts` + test đồng bộ), bỏ chèn `<style>` lúc chạy. Không nới CSP. |
| F02 | **P1** | **Bảng màu lệch yêu cầu.** Primary sáng là navy `#0B1F3B` (yêu cầu `#2563EB`), nhấn gold `#D4AF6B`, dark mode nền `#07152A` ánh xanh navy (yêu cầu trung tính `#101318/#191E26/#232A35`), header đặc `bg-navy`. | `design-system/tokens.ts`, `shells/*/…Shell.tsx` (`bg-navy text-white`) | Agent 02 thay giá trị token (giữ tên token để không phải sửa 100+ trang), thêm `elevated`, `map-accent`. |
| F03 | **P1** | **Tương phản chữ trạng thái không đạt AA.** 257 chỗ dùng `text-warning/text-success/text-danger` làm màu chữ (thay vì `*-fg`): warning `#D97706` trên `#FFFBEB` = 3,07:1; success trên soft = 3,15:1; danger trên soft = 4,41:1. `tokens.test.ts` chỉ kiểm cặp khai báo nên không bắt được. | 48 tệp `text-warning`, 42 `text-success`, 52 `text-danger`; ví dụ `modules/land/pages/ParcelsPage.tsx:12` (`tone`), `modules/assistant/AssistantPanel.tsx` | Agent 02: thành phần `Badge/StatusPill` dùng `*-fg`; thêm lint/test cấm `text-{warning,success,danger}` cho chữ; bổ sung cặp `warning-fg/surface`… vào `textPairs`. |
| F04 | **P1** | **Bảng màu chủ sản phẩm có cặp không đạt AA** nếu dùng cho chữ: text secondary `#747B86` trên background `#F5F6F8` = 3,95:1 (trên `#FFF` = 4,27:1); warning `#E9A23B` trên trắng 2,17:1; success `#16A36A` 3,24:1; danger `#DC4545` 4,22:1; map accent `#0EA5A4` 3,03:1; `#2563EB` trên surface tối `#191E26` = 3,24:1. Trắng trên `#2563EB` = 5,17:1 (đạt). | Tính bằng công thức của `tokens.ts#contrast` | Theo UI_BRIEF: giữ hue, chỉnh độ sáng tối thiểu cho token dùng làm chữ (`ink-muted`, `*-fg`, `primary` dark mode), ghi sai lệch vào ADR. Màu gốc dùng cho nền/viền/icon lớn. |
| F05 | **P1** | **Không có GIS / bản đồ** dù định hướng "map-first". Không thư viện bản đồ, không endpoint hình học; cột `prop.Property.GeoJson` có trong CSDL nhưng không API nào đọc/ghi; không lưu CRS. | `web/package.json`, `database/model/landbase.model.mjs:583` | `03-GIS-GAP-ANALYSIS.md`, CR-UI-001. GIS Workspace giai đoạn 1 chỉ hiển thị dữ liệu thật dạng danh sách/hành chính + empty state trung thực. |
| F06 | P2 | **Không có DataTable dùng chung.** 143 thẻ `<table>` trong 87 trang, mỗi trang tự viết `thead/tr`; ~32 trang tự xử lý phân trang, 9 trang có sắp xếp; không cố định header (2 chỗ `sticky`), không chọn cột, không mật độ hiển thị. | `modules/*/pages/*.tsx`; `app/index.css` (padding `th/td` toàn cục, cuộn ngang trên mobile) | Agent 02/06: `DataTable` (header sticky, sắp xếp, phân trang server, empty/loading/error tích hợp, `tabular-nums` cho cột số, responsive → card list < 640px). Di chuyển dần từng module. |
| F07 | P2 | **Form control lặp lại.** Hằng `inputCls` giống hệt nhau khai báo 22 lần ở 22 tệp `shared.tsx`; 229 `<input>`, 199 `<select>`, 22 `<textarea>` thô, chỉ `Field` (input) có trong DS. Chuỗi class này **không có style focus riêng** (dựa vào outline mặc định trình duyệt), khác `Field` (`focus:outline-primary`). | `modules/*/pages/shared.tsx`, `domain-ui/CatalogueSelect.tsx`, `domain-ui/AdminUnitPicker.tsx` | DS: `Input`, `Select`, `Textarea`, `FormField` (label/hint/error), `inputCls` export từ DS để module thay import một dòng. |
| F08 | P2 | **Tabs, badge, segmented control tự chế.** 24 `role="tab"` trong 12 tệp, nhiều kiểu (`bg-primary text-white` vs `bg-primary-soft`); `text-white` trên `bg-primary` thiếu `dark:text-navy` ở 4 chỗ (dark mode: chữ trắng trên `#5EC8E5` = tương phản thấp). | `modules/admin/pages/AiAdminPage.tsx:38`, `AiEvalPage.tsx:26`, `land/pages/InvestmentAnalyticsPage.tsx:80`, `project/pages/ProjectDetailPage.tsx:103`, `vendor-portal/pages/VendorInvoicesPage.tsx:14` | DS: `Tabs`, `SegmentedControl`, `Badge`, `LinkButton`. |
| F09 | P2 | **Hộp thoại trình duyệt.** 17 lần `window.confirm`/`window.prompt` ở 15 tệp (xác minh thửa đất, nhập lý do tranh chấp…): không theo theme, không i18n tiêu đề, khó dùng trên mobile, không kiểm thử được. | ví dụ `modules/land/pages/ParcelsPage.tsx:57-59` | DS: `ConfirmDialog` + `ReasonDialog` (lý do bắt buộc). |
| F10 | P2 | **Shell nội bộ thiếu khung Apple-like.** Không có breadcrumb (0 chỗ), không Global Search (chỉ tìm menu), không Quick Actions / command palette (⌘K), sidebar không thu gọn dạng icon trên desktop, header đặc màu navy. Trên mobile menu là khối `block` trong luồng flex (đẩy nội dung), không phải drawer phủ có nền mờ và bẫy focus. | `shells/internal/InternalShell.tsx:62-121` | Agent 05: shell mới (sidebar thu gọn + nhóm + tìm kiếm, topbar kính mờ nhẹ, breadcrumb sinh từ route, drawer mobile, ⌘K). Giữ `navigation.ts` là nguồn. |
| F11 | P2 | **PageHeader tối giản.** 102/106 trang dùng `PageHeader` (tốt) nhưng chỉ có title + actions + children; không có mô tả chuẩn, breadcrumb, toolbar ngữ cảnh; trang chủ chỉ "Xin chào" + gợi ý. | `design-system/index.tsx` (`PageHeader`), `pages/HomePage.tsx` | Mở rộng `PageHeader` (eyebrow/breadcrumb, description, primary/secondary actions, toolbar slot) – tương thích ngược prop cũ. |
| F12 | P2 | **Hàng bảng bấm được không truy cập bằng bàn phím.** 6 `<tr onClick>` không `tabIndex`/`role`/xử lý phím. | `admin/pages/FormulasPage.tsx:87`, `admin/pages/AutomationRulesPage.tsx:60`, `asset/pages/DepreciationPage.tsx:42`, `finance/pages/PaymentRequestsPage.tsx:40`, `finance/pages/CashAccountsPage.tsx:30,136` | DataTable hỗ trợ hàng chọn được bằng phím (link trong ô đầu hoặc `aria-selected`). |
| F13 | P2 | **Typography chưa thành thang.** 887 `text-sm`, 620 `text-xs`, 17 `text-[11px]`, 2 `text-[10px]`; tiêu đề trang `text-xl`, thẻ `text-sm`; không có token cỡ chữ. Font hiển thị `Sora` chỉ dùng cho logo. `tabular-nums` có ở 35 trang nhưng không bắt buộc cho tiền/diện tích; định dạng số rải rác (`toLocaleString('vi-VN')` 14 chỗ). | toàn bộ `modules/*` | Agent 02: thang chữ (display/title/headline/body/callout/caption), lớp `num` (tabular + căn phải), hàm định dạng tiền/diện tích/tọa độ dùng chung. |
| F14 | P2 | **Dark mode chỉ dựa vào token.** Chỉ 4 chỗ `dark:`; ổn nhờ token nhưng các chỗ `text-white`/`bg-black/50`/hex trong Logo và chỗ F08 lệch. Không có "theo hệ thống" (chỉ bật/tắt; giá trị đầu lấy từ hệ thống rồi lưu cố định), nút đổi theme có `aria-label` tiếng Anh `'Light'/'Dark'`. | `platform/theme.ts`, `shells/internal/InternalShell.tsx:67` | Theme 3 trạng thái (Sáng/Tối/Theo hệ thống), nhãn tiếng Việt. |
| F15 | P2 | **AI Assistant:** tách nguồn đã có một phần (`toolsUsed` → "Nguồn", cảnh báo grounding, disclaimer) nhưng chưa phân biệt trực quan **dữ liệu nguồn / suy luận AI / cần người xác minh** như UI_BRIEF yêu cầu; disclaimer `text-[11px]`. | `modules/assistant/AssistantPanel.tsx:127-180`, `domain-ui/AiDraft.tsx` | Agent AI-UI: khối trả lời 3 vùng có nhãn + biểu tượng, không chỉ dựa vào màu. |
| F16 | P3 | Bo góc / đổ bóng không thống nhất: `rounded` 155, `rounded-md` 99, `rounded-lg` 33; shadow hầu như không dùng (10 chỗ). | toàn bộ | Token radius (sm 6 / md 10 / lg 14 / xl 20) và elevation (0–3). |
| F17 | P3 | 4 shell dùng 4 header tự viết giống nhau (`bg-navy`, nút đăng xuất, HelpLink). | `shells/customer|agency|vendor/*Shell.tsx` | `PortalShell` dùng chung, nhận danh sách link. |
| F18 | P3 | Không có skeleton (0 `animate-pulse`), chỉ spinner "Đang tải…". | `design-system/index.tsx` (`Loading`) | `Skeleton` cho bảng/thẻ; tôn trọng `prefers-reduced-motion` (đã có trong `index.css`). |
| F19 | P3 | `index.html` thiếu `theme-color`, tiêu đề "Real Estate Operating System" (định vị mới: Land & Real Estate Intelligence Platform). | `web/index.html`, `design-system/Logo.tsx:25` | Agent 02 (meta), chủ sản phẩm duyệt câu định vị. |
| F20 | P3 | Hex trong `CataloguesPage.tsx` (giá trị mặc định ô chọn màu) – chấp nhận được nếu là dữ liệu, nên lấy từ `palette`. | `modules/admin/pages/CataloguesPage.tsx` | Agent 02. |

## 3. Shell và điều hướng hiện tại

| Shell | Tệp | Cấu trúc | Ghi chú |
|---|---|---|---|
| Nội bộ | `shells/internal/InternalShell.tsx` (127 dòng) | Header navy 48px: logo, chọn pháp nhân, Help, AI, chuông, đổi theme, bảo mật, đăng xuất. Sidebar 240px, ô tìm chức năng, 9 nhóm gập/mở (lưu `localStorage`), item active có vạch gold. | Skip link có. Không breadcrumb, không thu gọn desktop. |
| Khách hàng | `shells/customer/CustomerShell.tsx` | Header navy + 3 link ngang, `max-w-5xl` | Không có theme toggle |
| Đại lý | `shells/agency/AgencyShell.tsx` | như trên, 3 link | |
| Nhà cung cấp | `shells/vendor/VendorShell.tsx` | như trên | |

Điều hướng nội bộ (`navigation.ts`): 9 nhóm theo chuỗi giá trị – Tổng quan (7), Dự án & Pháp lý (6), Sản phẩm & Bảng giá (7), Khách hàng & Bán hàng (8),
Hợp đồng & Thu tiền (7), Bàn giao & CSKH (3), Thi công & Mua sắm (3), Tài chính – Kế toán (13), Quản trị hệ thống (16). `perms` chỉ là UX (máy chủ kiểm
mọi request); tìm kiếm bỏ dấu qua `keywords`. Kiến trúc thông tin mới đề xuất ở `02-INVENTORY.md` §4.

## 4. Design system hiện tại

| Hạng mục | Hiện trạng | Khoảng trống |
|---|---|---|
| Token màu | `tokens.ts`: 29 token ngữ nghĩa light/dark → CSS var → Tailwind (`tailwind.config.js`); palette trạng thái 13 màu; test WCAG | Giá trị lệch yêu cầu (F02); chèn bằng `<style>` (F01); thiếu `elevated`, `map-accent`, `focus-ring`, `overlay` |
| Typography | Inter Variable + Sora Variable (fontsource, tự host) | Không có thang chữ/token (F13) |
| Spacing/Radius/Shadow | Mặc định Tailwind | Không có token (F16) |
| Thành phần | Button (4 biến thể), Card, Loading, EmptyState, ErrorState (hiển thị mã lỗi + traceId), Field, Dialog (focus trap cơ bản, Esc), PageHeader, Combobox, charts (Bar/Line/Pie/KPI/Table, có bảng thay thế) | Thiếu: DataTable, Input/Select/Textarea, FormField, Tabs, Badge, Toolbar, Breadcrumb, Drawer/Sheet, Toast, ConfirmDialog, Skeleton, Tooltip, Avatar, SegmentedControl, DescriptionList (cặp nhãn–giá trị trang chi tiết), StatCard |
| domain-ui | `StatusBadge`, `PropertyStatusStrip`, `InventoryGrid`, `ApprovalTrail`, `AiDraft`, `AiContextActions`, `NotificationBell`, `UserPicker`, `AdminUnitPicker`… | Tốt – giữ, chỉ đổi lớp trình bày |

## 5. Mẫu trang theo module (tóm tắt)

| Mẫu | Số trang | Mô tả hiện tại | Đích |
|---|---|---|---|
| Danh sách (list) | ~55 | `PageHeader` + hàng filter tự viết (select/input `inputCls`) + `Card` chứa `<table>` + form tạo mới ở `Card` dưới bảng | Toolbar filter chuẩn, DataTable, nút "Tạo" mở Sheet/Dialog |
| Chi tiết (detail) | ~25 | Nhiều `Card` xếp dọc, cặp nhãn–giá trị tự viết, tab tự chế, slot mở rộng (`registerSlot`) | Header đối tượng (mã, trạng thái, hành động), DescriptionList, Tabs DS, timeline duyệt |
| Bảng điều hành | 6 | Dashboard động, KPI, biểu đồ ADR-077 | Giữ thư viện chart, đổi chrome |
| Cấu hình (admin) | 21 | Bảng + dialog | Kiểu "Settings" (danh sách nhóm trái, nội dung phải) |
| Bảng hàng (`InventoryPage`) | 1 | Lưới tầng × căn, ống kính trạng thái | Giữ, áp token; ứng viên cho "sơ đồ" không cần GIS |

Trạng thái: `Loading` 101/106 trang, `ErrorState` 104/106, `EmptyState` 81/106 – mức phủ tốt, chỉ cần nâng thiết kế (minh họa, hành động gợi ý).

## 6. Responsive

- Breakpoint dùng ở 54/106 trang (136 lần). Bảng trên < 640px được `index.css` biến thành vùng cuộn ngang (giải pháp tạm, đọc khó trên điện thoại).
- Menu mobile không phải drawer (F10). Lưới bảng hàng cuộn ngang trên 390px (e2e trước đây kiểm tra không tràn trang).
- Ảnh "before" 390px chụp được cho trang đăng nhập (không tràn ngang). Các trang trong app chưa chụp được (xem §9).

## 7. Accessibility

| Có | Thiếu |
|---|---|
| Skip link; `aria-label` 246 chỗ; nhãn bọc input (330 `<label>`); Dialog có `aria-modal`, Esc, trả focus; `aria-live` ở AI; `prefers-reduced-motion`; test tương phản token | F03/F04 tương phản chữ trạng thái; F12 hàng bấm được; F09 `window.prompt`; nhãn theme tiếng Anh; Dialog chưa bẫy Tab trong hộp thoại (chỉ focus phần tử đầu); không có `aria-current` tùy biến ngoài NavLink mặc định; biểu tượng trạng thái chỉ bằng màu ở một số badge |

## 8. Việc cần chủ sản phẩm quyết định

1. Chấp nhận chỉnh độ sáng các màu trong bảng màu yêu cầu khi dùng làm chữ (F04) – giữ nguyên hue.
2. Câu định vị trên logo/tiêu đề: "Land & Real Estate Intelligence Platform" thay "Real Estate Operating System"?
3. Thứ tự ưu tiên module redesign sau shell (đề xuất: Dự án → Thửa đất → Bảng hàng → Giao dịch/Hợp đồng → còn lại).
4. GIS: nguồn hình học (bản đồ địa chính số? file DWG/SHP của chủ đầu tư?), hệ tọa độ (VN-2000 kinh tuyến trục nào?) – xem CR-UI-001.

## 9. Ảnh chụp "before"

Lưu ngoài repo tại `/tmp/claude-0/s/314957255395/scratchpad/ui-before/` (deviceScaleFactor 2): đăng nhập sáng/tối 1440px, đăng nhập 390px sáng/tối,
chuyển hướng khi chưa đăng nhập, quên mật khẩu, 404. **Chưa chụp** các trang trong app (home, danh sách, chi tiết, bảng hàng, thửa đất, admin, AI, dark mode
trong app): SQL Server thử nghiệm (cổng 14333) và Docker daemon không chạy trong phiên này nên không khởi động được API với dữ liệu thật; không dùng dữ
liệu giả để chụp. Cần chụp lại khi môi trường e2e sẵn sàng (kịch bản `scratchpad/e2e2/shots.cjs`).
