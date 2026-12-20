# 10 – LandCore Design System (ADR-108)

> Nguồn duy nhất: `web/src/design-system/tokens.ts` (màu, bóng, chuyển động) → sinh `web/src/design-system/tokens.css` (tĩnh, được
> `web/src/app/index.css` import) và Tailwind (`web/tailwind.config.js`) ánh xạ tên ngữ nghĩa. `tokens.test.ts` kiểm tra WCAG AA cho mọi cặp
> chữ / nền khai báo; `tokensCss.test.ts` kiểm tra `tokens.css` khớp mã nguồn. Thư viện sống: `DesignSystemGallery` (`design-system/Gallery.tsx`,
> chưa gắn route – người tích hợp quyết định).

## 1. Nguyên tắc

- Chỉ dùng **class ngữ nghĩa** (`bg-surface`, `text-ink-muted`, `border-line`, `text-primary` …) – không thêm mã hex trong component.
- Tối giản cao cấp: nền `canvas`, thẻ `surface` + viền mảnh `line` + bóng mềm `shadow-card`; lớp nổi (popover, drawer, dialog) dùng
  `surface-elevated` + `shadow-popover` / `shadow-overlay`. Kính mờ (`.glass`) **chỉ** cho thanh trên cùng và bảng nổi trên bản đồ.
- Ý nghĩa không bao giờ chỉ bằng màu: nhãn trạng thái luôn có chữ; mức tăng/giảm luôn có mũi tên + chữ.
- Không bao giờ đổi tên hoặc xoá khoá token cũ (200+ màn hình dùng). Khoá mới chỉ thêm.

## 2. Token màu (giá trị cuối cùng)

| Token | Sáng | Tối |
|---|---|---|
| `canvas` | #F5F6F8 | #101318 |
| `surface` | #FFFFFF | #191E26 |
| `surface-2` | #EEF0F3 | #1F252E |
| `surface-elevated` | #FFFFFF | #232A35 |
| `line` | #E5E7EB | #343D49 |
| `line-strong` | #C9CED6 | #4A5462 |
| `ink` | #17191C | #F5F7FA |
| `ink-muted` | #666C76 | #9AA4B2 |
| `ink-subtle` | #717782 | #8792A1 |
| `primary` | #2563EB | #6B9BFA |
| `primary-dark` | #1D4ED8 | #9BBCFF |
| `primary-soft` | #EAF0FE | #1B2A45 |
| `on-primary` | #FFFFFF | #0B0F15 |
| `focus` | #2563EB | #7AA7FF |
| `navy` | #121A2B | #0B0F15 |
| `on-navy` | #FFFFFF | #F5F7FA |
| `gold` | #C9A35F | #D4AF6B |
| `teal` | #0EA5A4 | #2DC4C2 |
| `map-accent` | #0EA5A4 | #2DC4C2 |
| `map-accent-soft` | #E3F5F5 | #0E2E2F |
| `map-accent-fg` | #0A6E6D | #5EE0DD |
| `success` | #117D52 | #34C88A |
| `success-soft` | #E8F6EF | #0F2A1F |
| `success-fg` | #0F6E47 | #4ADE9A |
| `warning` | #986111 | #F0B35A |
| `warning-soft` | #FDF4E4 | #33250E |
| `warning-fg` | #8A560D | #F5C470 |
| `danger` | #D22828 | #F07070 |
| `danger-soft` | #FDEDED | #3A1618 |
| `danger-fg` | #B02E2E | #FF8F8F |
| `on-danger` | #FFFFFF | #0B0F15 |
| `info` | #0273AE | #4FB3F0 |
| `info-soft` | #EAF4FB | #0D2638 |
| `info-fg` | #0B6FA8 | #6CC3F5 |
| `ai` | #4F46E5 | #A5B4FC |
| `ai-soft` | #EFEEFD | #221F4D |
| `overlay` | #0B0F15 | #000000 |

Khoá mới (ADR-108): `surface-elevated`, `on-primary`, `focus`, `on-navy`, `map-accent`, `map-accent-soft`, `map-accent-fg`, `on-danger`, `overlay`.
Tailwind: `bg-surface-elevated`, `text-on-primary`, `outline-focus` / `ring-focus`, `text-on-navy`, `bg-map-accent`, `bg-map-accent-soft`,
`text-map-accent-fg`, `text-on-danger`, `bg-overlay/45`.

Vai trò cũ được ánh xạ lại: **navy** = mực thương hiệu đậm cho bề mặt thương hiệu (thanh đầu cũ của các shell, tooltip) – chữ trên đó dùng `on-navy`;
**gold** giữ nhưng giảm vai trò (chỉ dấu nhấn nhỏ); **teal** = màu nhấn bản đồ `#0EA5A4` (trùng `map-accent`).

### Sai lệch so với bảng màu của chủ sản phẩm (giữ sắc độ, chỉ chỉnh độ sáng tối thiểu để đạt AA)

| Mục | Giá trị gốc | Giá trị dùng | Lý do |
|---|---|---|---|
| Text secondary (sáng) → `ink-muted` | #747B86 | #666C76 | #747B86 chỉ 3,95:1 trên #F5F6F8 (4,27:1 trên trắng). Cần ≥ 4,5:1 trên canvas, surface, surface-2. |
| Text secondary (sáng) → `ink-subtle` | #747B86 | #717782 | Chữ phụ nhỏ trên surface (≥ 4,5:1 trên trắng). |
| Success (sáng) | #16A36A | #117D52 | `text-success` được dùng làm **chữ** ở ~80 chỗ (3,24:1 → ≥ 4,5:1 trên surface, canvas, surface-2 và `success-soft`). |
| Warning (sáng) | #E9A23B | #986111 | `text-warning` dùng làm chữ ở ~84 chỗ; #E9A23B chỉ 2,17:1 trên trắng. |
| Danger (sáng) | #DC4545 | #D22828 | `text-danger` dùng làm chữ ở ~94 chỗ (4,22:1 → ≥ 4,5:1); chữ trắng trên nút nguy hiểm đạt 5,1:1. |
| Primary (tối) | (không có) | #6B9BFA | Cùng sắc #2563EB; đạt ≥ 5,3:1 làm chữ trên mọi bề mặt tối; chữ nút `on-primary` #0B0F15 đạt 7,0:1. |
| Map accent | #0EA5A4 | #0EA5A4 (giữ) | Chỉ dùng cho nét / vùng bản đồ (≥ 3:1 trên trắng, 1.4.11). Chữ dùng `map-accent-fg` #0A6E6D. |

Giá trị gốc được lưu trong `brandReference` (tokens.ts) để tham chiếu. Màu bản đồ / biểu đồ cần độ tươi có thể dùng `map-accent` và bảng 8 màu
biểu đồ (ADR-077); không dùng màu trạng thái cơ sở cho vùng tô lớn.

### Cặp được kiểm tra (tokens.test.ts)
- ≥ 4,5:1 (chữ): ink / ink-muted trên canvas, surface, surface-2, surface-elevated; ink-subtle trên surface; primary trên surface, canvas,
  surface-elevated; on-primary trên primary và primary-dark; on-navy trên navy; on-danger trên danger; success / warning / danger / info trên surface,
  canvas, surface-2, tint `-soft` của chính nó (và surface-elevated cho 3 màu đầu); \*-fg trên \*-soft; primary-dark trên primary-soft;
  map-accent-fg trên map-accent-soft; ai trên ai-soft và surface. Cả sáng và tối.
- ≥ 3:1 (thành phần giao diện): focus trên surface / canvas, map-accent trên surface, primary trên surface-2.
- Bảng màu trạng thái bất động sản (`palette`, 13 token) giữ nguyên kiểm tra cũ.

### CSP
Trang chạy với `style-src 'self'` (Nginx / IIS). `<style>` chèn lúc chạy bị chặn, nên biến màu và biến biểu đồ được phát hành dưới dạng tệp CSS
tĩnh `design-system/tokens.css` (sinh từ `tokensCss()` + `chartCss()`). Sinh lại: `LC_WRITE_TOKENS=1 npx vitest run src/design-system/tokensCss.test.ts`.
`applyTokens()` / `ensureChartStyles()` chỉ còn cho kiểm thử / tương thích; `main.tsx` và `charts/common.tsx` không gọi nữa.

## 3. Thang đo

### Chữ (Inter cho mọi cấp – bỏ Sora; `font-display` vẫn tồn tại và trỏ về Inter)
| Class | Cỡ / dòng | Dùng cho |
|---|---|---|
| `text-display` | 36 / 48, 600 | Số liệu lớn trên trang tổng quan, màn hình chào |
| `text-title` | 24 / 32, 600 | Giá trị KPI, tiêu đề trang lớn |
| `text-title-sm` | 20 / 28, 600 | Tiêu đề trang (tương đương `text-xl` hiện dùng) |
| `text-headline` | 17 / 24, 600 | Tiêu đề dialog, drawer, nhóm |
| `text-body` | 14 / 22 | Nội dung (mặc định của `body`) |
| `text-callout` | 13 / 20 | Mô tả phụ |
| `text-caption` | 12 / 18 | Nhãn, tiêu đề cột bảng, chip |
| `text-footnote` | 11 / 16 | Thời gian, chú thích nguồn |

Chiều cao dòng ≥ 1,33 cho tiêu đề để dấu tiếng Việt chồng (Ễ, Ấ, Ộ) không bị cắt. Số tiền, diện tích, tọa độ, mã: class **`.num`**
(`tabular-nums lining-nums`) và căn phải trong bảng.

### Bo góc
`rounded-sm` 6px (chip, ô nhập nhỏ) · `rounded-md` 10px (nút, ô nhập) · `rounded-lg` 14px (thẻ, dialog) · `rounded-xl` 20px (sheet, panel bản đồ).
Lưu ý: định nghĩa lại `sm/md/lg/xl` của Tailwind nên các màn hình đang dùng `rounded-md` / `rounded-lg` tự tròn hơn – có chủ đích.

### Bóng mềm
`shadow-card` (thẻ, nút nổi) · `shadow-popover` (popover, tooltip, thanh công cụ nổi) · `shadow-overlay` (dialog, drawer, toast).
Ở chế độ tối, bóng đậm hơn và có viền sáng 1px rất nhẹ để lớp nổi không chìm.

### Khoảng cách (nhịp 4px)
- Bên trong control: 6–8px dọc, 12px ngang. Giữa các control trong một hàng: `gap-2` (8px).
- Thẻ: `p-4` (16px), widget dày đặc `p-3`. Giữa các thẻ / khối: `gap-4` (16px) trên điện thoại, `gap-6` (24px) trên màn hình rộng.
- Giữa các phần trong trang: `gap-8` (32px). Lề nội dung chính: 16px (điện thoại) → 24px (≥ md) → 32px (≥ xl).

### Chuyển động
`duration-fast` 120ms (hover, màu) · `duration-base` 200ms (mở popover, dialog) · `duration-slow` 320ms (drawer, sheet);
`ease-standard`, `ease-emphasized`, `ease-exit`. Hoạt ảnh: `animate-fade-in`, `animate-scale-in`, `animate-slide-in-right|left|bottom`,
`animate-toast-in` – luôn đặt sau `motion-safe:`. Dưới `prefers-reduced-motion` mọi hoạt ảnh / chuyển tiếp gần như bằng 0 và biến thời lượng = 0.

### Theme
`platform/theme.ts`: `{ preference: 'light' | 'dark' | 'system', resolved, mode (= resolved), setPreference, toggle }`; theo dõi
`prefers-color-scheme` khi ở chế độ hệ thống; lưu ở khoá cũ `landbase-theme` (phiên bản 1), giá trị cũ `{ mode }` được chuyển thành lựa chọn
tương ứng. `ThemeMenu` (Sáng / Tối / Theo hệ thống) để shell đặt vào menu người dùng.

## 4. Thành phần (`import { … } from 'design-system'`)

| Thành phần | API chính | Ghi chú a11y |
|---|---|---|
| `Button` | `variant` primary · secondary · ghost · danger · soft; `size` sm · md (mặc định, giữ kích thước cũ) · lg; `loading`, `icon` | `aria-busy` khi tải |
| `IconButton` | `label` (bắt buộc), `icon`, `variant`, `size`, `pressed` | `aria-label`, `aria-pressed`, 44px trên màn cảm ứng |
| `Card` | `title`, `actions`, `description`, `footer`, `padding` none · sm · md, `tone` raised · flat | tiêu đề h2 như cũ |
| `PageHeader` | `title`, `actions`, `children` (cũ) + `description`, `breadcrumb`, `eyebrow`, `toolbar` | h1 |
| `Loading`, `Skeleton` | `label`; `className`, `lines` | `role=status`; skeleton `aria-hidden` |
| `EmptyState` | `children` (cũ) hoặc `icon`, `title`, `description`, `action`, `size` | lời trung thực, không số giả |
| `ErrorState` | `error`, `onRetry` | `role=alert`, mã lỗi + traceId |
| `Field` (cũ) · `Input` · `Textarea` · `Select` · `FormField` | `label`, `hint`, `error`, `hideLabel`, `required`; Input: `prefix`, `suffix`, `numeric` | nhãn gắn `for`, `aria-invalid`, `aria-describedby` |
| `SearchInput` | `value`, `onChange(string)`, `label`, `shortcut` | `role=searchbox`, Esc xoá |
| `DatePicker` | `value` / `onChange` ISO `yyyy-mm-dd`, `min`, `max` | input date gốc; gợi ý "dd/mm/yyyy" |
| `Checkbox`, `Switch` | `label`, `description`, `indeterminate`; Switch `checked` / `onChange` | `aria-checked=mixed`; `role=switch` |
| `Badge`, `Avatar` | `tone` neutral · primary · success · warning · danger · info · ai · map, `dot`, `icon`; Avatar `name`, `src`, `size` | chữ viết tắt kiểu Việt (họ + tên) |
| `Tabs` | `items`, `value`, `onChange`, `label`, `variant` line · pill, `children` = panel | ←/→/Home/End, chỉ tab chọn trong thứ tự Tab |
| `SegmentedControl` | `options`, `value`, `onChange`, `label`, `size` | `radiogroup` + phím mũi tên |
| `Dialog` | `open`, `title`, `onClose`, `size` sm · md · lg · wide, `description`, `footer`, `initialFocus` | bẫy focus, Esc, trả focus |
| `Drawer` / `Sheet` | `side` right · left · bottom, `size` md (420px) · lg (640px), `modal`, `footer` | như Dialog; `modal=false` không bẫy Tab |
| `Popover` | `trigger`, `children` (hoặc `close => …`), `label`, `align`, `side`, `open` / `onOpenChange` | `aria-expanded`, Esc + click ngoài đóng |
| `Tooltip` | `content`, `side`, `delay` | hiện khi focus, `aria-describedby`, Esc ẩn |
| `Toolbar`, `ToolbarSeparator` | `label`, `variant` plain · floating (kính) | `role=toolbar`, ←/→ |
| `FilterBar` | `search`, `onSearch`, `children`, `active` (chip), `onClearAll`, `resultCount`, `actions` | `role=search`, số kết quả `aria-live` |
| `Pagination` | `page` (từ 1), `pageSize`, `total`, `onPageChange`, `onPageSizeChange` | `nav`, `aria-current=page` |
| `DataTable<T>` | `columns` (`value`, `cell`, `numeric`, `sortable`, `width`), `rows`, `rowKey`, `caption`, `sort` / `onSortChange` (máy chủ) hoặc `defaultSort` (cục bộ), `onRowClick`, `rowLabel`, `selectedKey`, `loading`, `error`, `empty`, `density`, `maxHeight`, `virtualize` | `aria-sort`, header dính, Enter mở dòng, `aria-rowcount`; > 500 dòng tự cửa sổ hoá |
| `ToastProvider` / `useToast` | `show({ title, description, tone, duration, action })`, `dismiss(id)` | vùng `aria-live=polite`; lỗi `role=alert` |
| `NotificationItem` | `title`, `body`, `at` (UTC → giờ VN), `unread`, `tone`, `icon` / `actor`, `onClick`, `actions` | chấm "Chưa đọc" có tên |
| `DashboardWidget`, `Delta`, `Stat` | widget: `title`, `subtitle` (nguồn / kỳ), `value`, `delta`, `sparkline`, trạng thái ChartFrame; Stat bọc `KpiCard` | mũi tên + chữ, không chỉ màu |
| `ThemeMenu` | `size`, `iconOnly` | radiogroup "Giao diện" |
| `useFocusTrap`, `useOutsidePointer` | hook dùng chung cho lớp phủ tự viết | |
| `ConfirmProvider` / `useConfirm` | `confirm({ title, message, tone })`, `prompt({ …, label, required, maxLength, minLength })` | Dialog; `minLength` khoá nút xác nhận, gợi ý + lỗi qua `aria-describedby` |
| `LedgerTable<T>` (wave 3) | `columns` (`numeric`), `rows`, `rowKey`, `caption`, `groups` (tiêu đề nhóm), `leading` / `totals` (dòng đầu kỳ / cộng trong `tfoot`), `detail`, `onRowClick`, `selectedKey` | caption ẩn, Enter mở dòng, không sắp xếp lại sổ |
| `Timeline` (wave 3) | `items` (`title`, `meta`, `body`, `aside`, `tone`, `icon`), `label`, `variant` dot · icon, `empty` | `ol` có tên; không tự định dạng / suy diễn dữ liệu |
| `ContactCard`, `PersonCell` (wave 3) | `name`, `subtitle`, `badges`, `lines`, `actions`; PersonCell `name`, `sub` | vùng có tên; giá trị che giữ nguyên |
| `ButtonLink` (wave 3) | `to`, `variant` primary · secondary · ghost, `icon` | liên kết thật (chuột giữa, sao chép địa chỉ); cần Router |
| `ActionBar` (wave 3) | `label`, `testId`, `children` | `role=toolbar`, nút 44px, dính đáy trên điện thoại |
| `ChartCard`, `ChartCardHeader`, `chartCardCls` (wave 3) | `title`, `subtitle`, `actions`, `table` (chuyển biểu đồ ⇄ bảng), `footer`, `bodyClassName` | nút chuyển có `aria-pressed` |
| `DetailSection`, `DetailRows`, `SourceNote` (wave 3) | `id`, `title`; rows `[nhãn, giá trị]` (trống → "—") | section gắn tiêu đề |
| `PhotoPicker`, `ToggleGroup` (wave 3) | PhotoPicker `label`, `files`, `onChange`, `accept`, `hint`, `compact`; ToggleGroup `label`, `value`, `options` (`tone`), `onChange` | input file gốc (camera sau); radio gốc 44px |

Biểu đồ (`design-system/charts`, ADR-077) và `Combobox` (ADR-105) giữ nguyên API.

## 5. Quy tắc sử dụng

**Dialog vs Drawer vs Sheet vs Popover**
- **Dialog**: quyết định ngắn, chặn (xác nhận, lý do từ chối, form ≤ 6 trường). Một hành động chính.
- **Drawer (phải)**: xem / sửa chi tiết bản ghi **cạnh** danh sách hoặc bản đồ – người dùng cần giữ ngữ cảnh (thửa đất đang chọn, hồ sơ pháp lý, bảng AI).
  `modal={false}` cho bảng thông tin nổi trên bản đồ (bản đồ vẫn dùng được).
- **Sheet (dưới)**: trên điện thoại – bộ lọc, hành động nhanh, chi tiết thửa khi chạm trên bản đồ.
- **Popover**: tuỳ chọn nhỏ không chặn (bộ lọc nhanh, chọn cột, cài đặt lớp). Không đặt form dài trong popover.

**Bảng**
- `density="regular"` (40px/dòng) mặc định; `compact` (32px) cho bảng số liệu dày (sổ cái, bảng giá, danh sách thửa > 50 dòng).
- Cột số: `numeric: true` (căn phải + `.num`). Định dạng bằng `web/src/platform/format`: `formatVnd` (tiền, "1.250.000 ₫"),
  `formatArea` ("120,5 m²"), `formatNumber`, `formatDate` (dd/MM/yyyy, không lệch múi giờ), `formatDateTime` (giờ Việt Nam). Biểu đồ / KPI rút gọn
  dùng `formatCompact` (tỷ / triệu) của `design-system/charts`. Không tự viết `toLocaleString` trong màn hình.
- Tọa độ: hiển thị nguyên giá trị đã lưu kèm hệ tọa độ do dữ liệu khai báo; **không** chuyển đổi, không làm tròn khác nguồn.
- Danh sách phân trang ở máy chủ: dùng `sort` + `onSortChange` (bảng không tự sắp xếp) và `Pagination`.
- Rỗng: lời trung thực ("Chưa có dữ liệu …", "Cần nâng cấp máy chủ để hiển thị …") – không dữ liệu mẫu trong production.

**Nút**: tối đa một nút `primary` mỗi vùng; hành động phá huỷ dùng `danger` + Dialog xác nhận; thanh công cụ dùng `IconButton` (có `label`).

**Focus**: control tự viết dùng `focusRing` (export) hoặc class `.focus-ring`.
