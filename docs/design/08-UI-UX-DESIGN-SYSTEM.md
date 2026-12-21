# 08 – UI/UX & Design System

> Phase 2 – System Design · 16/12/2026 · Căn cứ: ADR-010 (một SPA, ba shell, PWA), `AI_ARCHITECTURE.md` §1, §3.2, §5,
> `BUSINESS_ANALYSIS.md` §1.1, §3, §4.3, §4.6, `02-DATA-MODEL.md` (tên bảng), `10-PROPERTY-LIFECYCLE-HANDOVER.md` (trạng thái sản phẩm đa chiều, M21),
> `01-ARCHITECTURE.md` §6, §8.
> Nền kế thừa: frontend ConBase (`web/`, React 18 + TS + Vite + Tailwind 3.4 + React Query 5 + Zustand 4 + React Router 7 +
> lucide-react + recharts). Tài liệu này **không** sửa ConBase; mọi thay đổi chỉ áp dụng ở bản fork LandBase (ADR-001).

---

## 1. Nguyên tắc thiết kế

| # | Nguyên tắc | Hệ quả cụ thể |
|---|---|---|
| U1 | **Doanh nghiệp, dày dữ liệu nhưng điềm tĩnh** | Bảng mật độ "compact" (hàng 36px) mặc định ở desktop, "comfortable" (44px) ở tablet/mobile; tối đa 1 màu nhấn mạnh trên mỗi vùng; màu chỉ dùng để mang nghĩa (trạng thái, cảnh báo), không trang trí; nền `canvas` xám rất nhạt, thẻ trắng viền mảnh |
| U2 | **Số liệu là công dân hạng nhất** | Mọi số tiền căn phải, `tabular-nums`; mỗi KPI có `DataProvenance` (loại số + nguồn + thời điểm); không bao giờ hiển thị số giả lập/placeholder; `—` cho "chưa có", `0` chỉ khi thực sự bằng 0 |
| U3 | **AI có mặt nhưng không lấn át** | AI ở 3 điểm cố định: nút `Sparkles` trên header (Ctrl+J), nút `AiActionButton` trong thanh hành động của màn hình, thẻ gợi ý gập được. Không popup tự bật, không chiếm vùng nội dung chính, không tự gõ vào form |
| U4 | **AI không bao giờ ghi âm thầm** | Mọi hành động AI đề xuất mở **form/phê duyệt bình thường** đã điền sẵn; người dùng bấm nút của form; nhóm hành động cấm (P4) không bao giờ được render thành nút |
| U5 | **Mobile-first cho Sale, khách hàng, phê duyệt** | Các luồng `/app/sale/*`, `/app/approvals`, `/agency/*`, `/customer/*` thiết kế từ 360px trước; vùng chạm ≥ 44×44px; hành động chính ở vùng ngón cái (thanh dưới cố định); desktop-first cho kế toán/tài chính/cấu hình |
| U6 | **Tiếp cận WCAG 2.2 AA** | Tương phản chữ ≥ 4.5:1, thành phần phi văn bản ≥ 3:1; không truyền đạt chỉ bằng màu (màu + icon + nhãn); focus nhìn thấy và không bị che (2.4.11); mục tiêu chạm ≥ 24px (2.5.8), khuyến nghị 44px; thay thế kéo-thả bằng nút (2.5.7); không yêu cầu nhập lại thông tin đã nhập trong cùng luồng (3.3.7); xác thực không dựa vào giải đố nhận thức (3.3.8 – passkey/OTP) |
| U7 | **An toàn theo thiết kế** | Dữ liệu nhạy cảm che mặc định (`MaskedField`); không đặt PII vào URL/localStorage; nút xuất dữ liệu có quyền riêng + step-up; ẩn nút theo quyền chỉ là UX – API luôn kiểm tra lại (kế thừa `Can`) |
| U8 | **Trung thực về trạng thái** | Không "optimistic" cho thao tác tiền/giữ chỗ (chờ server xác nhận); hiển thị rõ dữ liệu cũ (offline, cache) kèm thời điểm; lỗi có mã + traceId để hỗ trợ |
| U9 | **Quy tắc là dữ liệu, giao diện nói rõ căn cứ** | Số tính theo quy tắc (VAT, phí bảo trì, trần thu, lãi chậm trả) luôn kèm `RuleVersionBadge`; khi `RULE_NOT_CONFIGURED` → trạng thái chặn có giải thích, không tự dùng mặc định |

### 1.1. Định dạng Việt Nam (module `platform/format`, kế thừa và sửa `utils/format.ts` của ConBase)

| Loại | Quy tắc | Ví dụ |
|---|---|---|
| Tiền VND | `Intl.NumberFormat('vi-VN')`, 0 chữ số thập phân (theo quy tắc `ROUNDING`), ký hiệu `₫` **sau** số, cách bằng NBSP | `1.234.567.890 ₫` |
| Tiền rút gọn | Chỉ ở ô KPI/biểu đồ; luôn có giá trị đầy đủ trong `title` + `sr-only` | `1,23 tỷ` · `850 tr` |
| Tiền ngoại tệ | Mã ISO sau số, 2 chữ số | `12.500,00 USD` |
| Số âm | Dấu trừ Unicode `−`; màn hình kế toán dùng ngoặc đơn theo thông lệ | `−5.000.000 ₫` / `(5.000.000)` |
| Số thường / diện tích | Dấu `.` phân nghìn, `,` thập phân; đơn vị `m²` | `75,5 m²` · `1.250 căn` |
| Phần trăm | Tối đa 1–2 số lẻ, không khoảng trắng | `12,5%` |
| Ngày | `dd/MM/yyyy`; ngày nghiệp vụ (`date`) hiển thị **không** đổi múi giờ | `16/12/2026` |
| Ngày giờ | `dd/MM/yyyy HH:mm` 24h, **luôn** `timeZone: 'Asia/Ho_Chi_Minh'` (ConBase dùng múi giờ trình duyệt → sửa); hạn chót hiển thị kèm "giờ VN" khi người dùng ở múi giờ khác | `16/12/2026 17:30` |
| Thời gian tương đối | Chỉ cho sự kiện < 24h, có tooltip giá trị tuyệt đối | `5 phút trước` |
| Đếm ngược giữ chỗ | `còn 23:41:05`; < 1h chuyển màu cảnh báo; hết hạn lấy theo **giờ server** (bù lệch đồng hồ từ header `Date`) | |
| Số điện thoại | Nhóm `0912 345 678`; che `0912 ••• 678` | |
| CCCD/Hộ chiếu | Luôn che `079•••••••123` trừ khi reveal | |
| Số tiền bằng chữ | Dưới `MoneyInput` và trong báo giá/HĐ: `Một tỷ hai trăm ba mươi bốn triệu… đồng` (hàm `docSoTien`, test với bộ ca chuẩn) | |
| Tìm kiếm | So khớp không dấu và có dấu (`normalizeVi`: bỏ dấu, `đ→d`) – kế thừa `keywords` không dấu của `navigation.ts` | `nguyen van a` ↔ `Nguyễn Văn A` |
| Sắp xếp tên | Do server (collation `Vietnamese_100_CI_AI`); client không tự sắp tên tiếng Việt | |

Nhập liệu: `parseNumber` của ConBase giữ nguyên ("1.250.000" hoặc "1250000,5"). Bổ sung hậu tố `tỷ`/`tr`/`k` trong `MoneyInput`
(§3.2) – luôn hiển thị giá trị đã quy đổi trước khi lưu.

---

## 2. Design tokens

Token định nghĩa 2 tầng: **primitive** (bảng màu) → **semantic** (vai trò) dưới dạng CSS variable (`rgb` không alpha, để Tailwind
dùng `<alpha-value>`), có bộ giá trị `:root` (sáng) và `.dark` (tối). Component chỉ dùng token semantic. Tên Tailwind giữ tương thích
ConBase (`primary`, `canvas`, `surface`, `line`, `ink`, `success`…), nên mã port không phải sửa class.

### 2.1. Màu vai trò

| Token | Sáng | Tối | Dùng cho |
|---|---|---|---|
| `canvas` | `#F8FAFC` | `#0B1220` | Nền ứng dụng |
| `surface` / `surface-2` | `#FFFFFF` / `#F1F5F9` | `#111A2E` / `#18233A` | Thẻ, bảng / nền phụ, header bảng |
| `line` / `line-strong` | `#E2E8F0` / `#CBD5E1` | `#26324A` / `#3A4866` | Viền, kẻ bảng / viền ô nhập (≥ 3:1 với nền) |
| `ink` / `ink-muted` / `ink-subtle` | `#172033` / `#526079` / `#64748B` | `#E6EAF2` / `#A6B0C3` / `#8A96AD` | Chữ chính / phụ (≥ 4.5:1) / chú thích lớn |
| `primary` (+`dark`, `soft`) | `#2563EB` / `#1D4ED8` / `#EFF6FF` | `#60A5FA` / `#93C5FD` / `#172554` | Hành động chính, liên kết, focus ring |
| `navy` | `#172B4D` | `#0A1428` | Header cổng, sidebar thương hiệu |
| `success` `warning` `danger` `info` (+`soft`) | giữ ConBase (`#16A34A`, `#D97706`, `#DC2626`, `#0284C7`); **chữ** trên nền soft dùng sắc độ 800 | sắc độ 400 trên nền 950 | Phản hồi hệ thống |
| `ai` (+`soft`) | `#4F46E5` / `#EEF2FF` | `#A5B4FC` / `#1E1B4B` | Chỉ cho bề mặt AI (viền trái câu trả lời, icon Sparkles, chip ngữ cảnh). Không dùng cho trạng thái nghiệp vụ |
| `kind-actual` `kind-confirmed` `kind-plan` `kind-forecast` `kind-inferred` | slate-700 / green-800 / sky-800 / amber-800 (+ nét đứt) / violet-800 | sắc độ 300 | Nhãn loại số (§3.2 `DataProvenance`); series Dự báo trong biểu đồ luôn nét đứt |
| `entity-*` | 8 màu nhận diện pháp nhân (chọn khi khai báo pháp nhân) | | Chấm màu cạnh tên pháp nhân trong switcher và header – chống thao tác nhầm pháp nhân |

> Quy tắc chữ trên nền màu: luôn dùng cặp token đã kiểm tra (`*-fg` trên `*-bg`). CI có test tính tỷ lệ tương phản WCAG cho **mọi** cặp
> token khai báo trong `tokens.ts` (sáng + tối); cặp nào < 4.5:1 (chữ) hoặc < 3:1 (viền/icon) làm hỏng build.

### 2.2. Màu trạng thái sản phẩm – đa chiều

> Cập nhật theo quyết định thiết kế đã duyệt: trạng thái sản phẩm **đa chiều** (7 chiều độc lập) và module mới **M21 Bàn giao & Bảo hành**
> (schema `hdo`). Đặc tả máy trạng thái và màn hình bàn giao ở [`10-PROPERTY-LIFECYCLE-HANDOVER.md`](10-PROPERTY-LIFECYCLE-HANDOVER.md);
> tài liệu này chỉ định nghĩa token hiển thị và cách frontend dùng chúng. Nếu khác `02-DATA-MODEL` (bản cũ chỉ có một `SalesStatus`),
> tài liệu 10 là nguồn chuẩn.

**Nguyên tắc chung**

- **Nhãn, màu, icon, mã ngắn là cấu hình theo tenant và loại sản phẩm** (`prop.PropertyStatusDefinition`) – frontend **không hard-code
  nhãn**. Khi khởi động shell, gọi `GET /api/v1/prop/status-definitions?propertyTypeId=…` (cache React Query 1 ngày, làm mới khi nhận sự
  kiện `PropertyStatusDefinition.Changed`) → `{dimension, code, label, shortLabel, icon, colorToken, sortOrder, isTerminal}`.
- Frontend chỉ giữ **bảng token mặc định** (dưới đây) làm palette cho `colorToken` và fallback khi định nghĩa thiếu màu. Tenant chỉ được
  chọn `colorToken` trong palette đã kiểm tương phản (không nhập mã hex tự do) → mọi tổ hợp vẫn đạt WCAG AA. Icon chọn trong danh sách
  lucide cho phép. Mã trạng thái lạ (chưa có định nghĩa) hiển thị nhãn = mã, tone `neutral` (không vỡ giao diện).
- Mỗi trạng thái hiển thị = **màu + icon + nhãn/mã ngắn** – không truyền đạt chỉ bằng màu.
- **Màu chính của ô bảng hàng = `SalesStatus`**. Các chiều khác là badge/icon phụ nhỏ trên ô và trong `PropertyStatusStrip`, hoặc thành
  màu chính khi người dùng đổi **Lens** ("Tô màu theo") trên bảng hàng (§3.2).

**Chiều chính – `SalesStatus` (màu mặc định của bảng hàng)**

| Code | Nhãn mặc định (vi) | Mã ngắn | Icon | `colorToken` | Sáng `fg` / `bg` / `border` | Tối `fg` / `bg` |
|---|---|---|---|---|---|---|
| `NOT_RELEASED` | Chưa mở bán | CM | `EyeOff` | `slate` (+ nền sọc) | `#475569` / `#F1F5F9` / `#94A3B8` | `#CBD5E1` / `#1E293B` |
| `READY_FOR_SALE` | Sẵn sàng mở bán | SS | `CircleDashed` | `sky` | `#075985` / `#F0F9FF` / `#38BDF8` | `#7DD3FC` / `#082F49` |
| `AVAILABLE` | Đang mở bán | MB | `CircleCheck` | `green` | `#166534` / `#F0FDF4` / `#22C55E` | `#86EFAC` / `#052E16` |
| `LOCKED` | Khóa nội bộ | KH | `Lock` | `zinc` | `#3F3F46` / `#E4E4E7` / `#52525B` | `#D4D4D8` / `#27272A` |
| `HOLD` | Đang giữ chỗ | GC | `Clock` | `amber` | `#92400E` / `#FFFBEB` / `#F59E0B` | `#FCD34D` / `#3B2604` |
| `BOOKED` | Đã đăng ký mua | DK | `Bookmark` | `orange` | `#9A3412` / `#FFF7ED` / `#F97316` | `#FDBA74` / `#431407` |
| `DEPOSITED` | Đã đặt cọc | DC | `HandCoins` | `purple` | `#6B21A8` / `#FAF5FF` / `#A855F7` | `#D8B4FE` / `#2E1065` |
| `CONTRACT_SIGNED` | Đã ký HĐ | HĐ | `FileCheck2` | `indigo` (2026-12: trước là `rose` – đỏ/hồng chỉ cho quá hạn / lỗi) | `#3730A3` / `#EEF2FF` / `#6366F1` | `#A5B4FC` / `#1E1B4B` |
| `LIQUIDATING` | Đang thanh lý HĐ | TL | `FileX2` | `red` (+ viền nét đứt) | `#991B1B` / `#FEF2F2` / `#EF4444` | `#FCA5A5` / `#450A0A` |
| `CANCELLED` | Đã hủy | HY | `Ban` | `stone` (+ chữ gạch) | `#57534E` / `#F5F5F4` / `#A8A29E` | `#D6D3D1` / `#292524` |

Ghi chú: `HOLD` hiện đếm ngược (< 1h viền nhấp nháy 1 lần, tắt khi reduced-motion); `LOCKED` tooltip `LockReason` nếu có quyền;
`NOT_RELEASED` nền sọc chéo nhạt để phân biệt với `CANCELLED` khi in đen trắng.

**Các chiều phụ** – dùng cùng palette `colorToken` (thang ngữ nghĩa: xám = chưa bắt đầu/không áp dụng, xanh dương/sky = đang tiến hành,
vàng/cam = chờ/cần chú ý, đỏ = vấn đề, xanh lá = hoàn tất, tím = hoàn tiền/ngoại lệ):

| Chiều (`dimension`) | Icon chiều | Code → `colorToken` mặc định |
|---|---|---|
| `PaymentStatus` | `Wallet` | `NONE` slate · `AWAITING_PAYMENT` sky · `PARTIALLY_PAID` amber · `ON_TRACK` blue · `OVERDUE` red · `FULLY_PAID` green · `REFUND_PROCESSING` purple · `REFUNDED` stone |
| `ConstructionStatus` | `HardHat` | `NOT_STARTED` slate · `FOUNDATION` / `STRUCTURE` / `FINISHING` sky (icon tiến độ 1/3–3/3) · `INTERNAL_INSPECTION` blue · `AWAITING_ACCEPTANCE` amber · `TECHNICALLY_ACCEPTED` teal · `HANDOVER_READY` green · `NOT_HANDOVER_READY` red |
| `HandoverStatus` | `KeyRound` | `NOT_PLANNED` slate · `PENDING_ELIGIBILITY` amber · `ELIGIBLE` sky · `AWAITING_REGISTRATION` / `SCHEDULED` / `NOTIFIED` blue · `INSPECTING` / `MINUTES_DRAFTING` indigo · `HANDED_OVER_WITH_DEFECTS` orange · `HANDED_OVER` green · `REFUSED` red · `POSTPONED` amber · `APPOINTMENT_CANCELLED` stone |
| `LegalStatus` | `Scale` | `DOSSIER_INCOMPLETE` red … (các bước trung gian sky/blue/amber theo định nghĩa) … `CERTIFICATE_DELIVERED` green – danh sách đầy đủ ở tài liệu 10 |
| `OccupancyStatus` | `Home` | theo định nghĩa tenant (vd trống slate · đang ở green · cho thuê teal) |
| `WarrantyStatus` | `ShieldCheck` | theo định nghĩa tenant (vd chưa bắt đầu slate · trong bảo hành green · có yêu cầu mở amber · hết hạn stone) |

- Token palette (`slate, zinc, stone, sky, blue, indigo, teal, green, amber, orange, red, rose, purple`) mỗi token có bộ `fg/bg/border`
  sáng + tối như bảng trên; test CI kiểm tra tương phản cho **toàn bộ palette**, nên mọi cấu hình tenant hợp lệ đều đạt AA.
- Map runtime ở `domain-ui/propertyStatus.ts`: `usePropertyStatusMeta(dimension, code, propertyTypeId) → {label, short, icon, token}`
  (đọc định nghĩa từ API, fallback palette). `StatusBadge`, `PropertyStatusStrip`, `InventoryGrid`, chú giải, biểu đồ tồn kho và xuất PDF
  bảng hàng đều dùng hook này.
- Trạng thái giao dịch (`sal.Transaction.Status`), hợp đồng, đợt thanh toán (`col.Installment.Status`), workflow dùng **tone** chung
  (`neutral/info/success/warning/danger/primary`) qua `LabelBadge` của ConBase – không tạo thêm bảng màu riêng. Riêng
  `Installment.Status`: `NOT_DUE` neutral, `DUE` info, `PARTIALLY_PAID` warning, `PAID` success, `OVERDUE` danger, `WAIVED`/`CANCELLED` neutral gạch ngang.

### 2.3. Typography

Font: **Inter Variable** (giữ `@fontsource-variable/inter`, nạp subset `latin` + `latin-ext` + `vietnamese`), số `tabular-nums` mặc định
trong bảng/ô tiền. Font mono `JetBrains Mono` chỉ cho mã kỹ thuật (traceId, mã quy tắc).

| Token | Cỡ / dòng | Độ đậm | Dùng cho |
|---|---|---|---|
| `text-2xs` | 11/16 | 500 | Nhãn bottom nav, mã ngắn trạng thái trên ô bảng hàng |
| `text-xs` | 12/18 | 400–500 | Chú thích, badge, provenance |
| `text-sm` | 14/20 | 400 | **Mặc định** nội dung, bảng compact |
| `text-base` | 16/24 | 400 | Nội dung mobile, ô nhập trên mobile (tránh iOS zoom) |
| `text-lg` | 18/28 | 600 | Tiêu đề thẻ, modal |
| `text-xl` | 20/28 | 600 | Tiêu đề trang mobile |
| `text-2xl` | 24/32 | 600 | Tiêu đề trang desktop, giá trị KPI |
| `text-3xl` | 30/38 | 700 | Tổng tiền trên báo giá/cổng khách hàng |

Quy tắc tiếng Việt: line-height tối thiểu 1.4 cho chữ thường (dấu chồng `Ỗ`, `Ẫ` không bị cắt); **bỏ `uppercase tracking-wide` ở header
bảng** của ConBase (chữ hoa có dấu khó đọc, cao) → dùng chữ thường đậm 600 màu `ink-muted`; `line-clamp` luôn kèm `title`; không cắt chữ
giữa từ ghép (`hyphens: none`).

### 2.4. Spacing, radius, elevation, motion

| Nhóm | Token |
|---|---|
| Spacing | Thang 4px của Tailwind; quy ước: khoảng trong thẻ `p-4 sm:p-5` (ConBase), giữa thẻ `gap-4 lg:gap-6`, form dọc `space-y-4`, hàng nút `gap-2` |
| Kích thước | `sidebar 248px` / `sidebar-collapsed 72px` (ConBase); `ai-panel 420px` (mở rộng 640px); `bottom-nav 64px + safe-area`; ô bảng hàng `inv-cell 88×56px` (compact `64×40px`) |
| Radius | `sm 6px` (ô nhập nhỏ, chip), `md 8px` (nút, input – `rounded-lg` ConBase), `card 12px`, `sheet 16px` (bottom sheet mobile), `full` (badge) |
| Elevation | `shadow-card` (ConBase), `shadow-pop` (menu, popover), `shadow-panel` (`-8px 0 24px rgba(15,23,42,.10)` – AI panel/drawer), `shadow-sticky` (thanh hành động dưới) – tối: thay bóng bằng viền `line-strong` |
| Z-index | `header 20` · `sticky-bar 25` · `bottom-nav 30` · `drawer/ai-panel 40` · `modal 50` · `toast 60` · `skip-link 70` |
| Motion | `duration-fast 120ms` (hover), `base 200ms` (drawer, panel), `slow 320ms` (sheet); easing `cubic-bezier(.2,0,0,1)`; giữ rule `prefers-reduced-motion` của ConBase; không animate số tiền (đếm số chạy); cập nhật realtime ô bảng hàng = viền sáng 1 lần 600ms |

### 2.5. Ánh xạ Tailwind (`tailwind.config.ts` – thay `tailwind.config.js` ConBase)

```ts
// web/tailwind.config.ts (trích)
const v = (name: string) => `rgb(var(--${name}) / <alpha-value>)`;
export default {
  darkMode: 'class',                                   // ConBase chưa có dark mode
  content: ['./index.html', './src/**/*.{ts,tsx}'],
  theme: {
    screens: { sm: '640px', md: '768px', lg: '1024px', xl: '1280px', '2xl': '1440px' },   // giữ ConBase
    extend: {
      fontFamily: { sans: ['"Inter Variable"', 'Inter', 'system-ui', 'sans-serif'], mono: ['"JetBrains Mono"', 'ui-monospace'] },
      fontSize: { '2xs': ['11px', '16px'] },
      colors: {
        canvas: v('canvas'), surface: { DEFAULT: v('surface'), 2: v('surface-2') },
        line: { DEFAULT: v('line'), strong: v('line-strong') },
        ink: { DEFAULT: v('ink'), muted: v('ink-muted'), subtle: v('ink-subtle') },
        primary: { DEFAULT: v('primary'), dark: v('primary-dark'), soft: v('primary-soft') },
        success: { DEFAULT: v('success'), soft: v('success-soft'), fg: v('success-fg') }, /* warning, danger, info tương tự */
        ai: { DEFAULT: v('ai'), soft: v('ai-soft') },
        // palette trạng thái: tenant chọn colorToken trong danh sách này (prop.PropertyStatusDefinition), không nhập hex tự do
        st: Object.fromEntries(['slate','zinc','stone','sky','blue','indigo','teal','green','amber','orange','red','rose','purple']
              .map(t => [t, { fg: v(`st-${t}-fg`), bg: v(`st-${t}-bg`), border: v(`st-${t}-border`) }])),
        kind: { actual: v('kind-actual'), confirmed: v('kind-confirmed'), plan: v('kind-plan'), forecast: v('kind-forecast'), inferred: v('kind-inferred') },
      },
      width: { sidebar: '248px', 'sidebar-collapsed': '72px', 'ai-panel': '420px', 'ai-panel-wide': '640px' },
      borderRadius: { card: '12px', sheet: '16px' },
      boxShadow: { card: '…ConBase…', pop: '…ConBase…', panel: '-8px 0 24px rgba(15,23,42,.10)', sticky: '0 -4px 12px rgba(15,23,42,.06)' },
      zIndex: { header: '20', sticky: '25', nav: '30', panel: '40', modal: '50', toast: '60' },
      transitionTimingFunction: { std: 'cubic-bezier(.2,0,0,1)' },
    },
  },
};
```
Giá trị CSS variable nằm ở `src/design-system/tokens.css` (sinh từ `tokens.ts` để test tương phản dùng chung một nguồn). Theme: theo hệ
thống mặc định, người dùng chọn Sáng/Tối/Theo hệ thống trong hồ sơ. Cổng khách hàng cho phép tenant đặt logo + màu `primary` riêng;
màu được kiểm tra tương phản khi lưu (từ chối nếu < 4.5:1 với chữ trắng).

### 2.6. Bộ biểu tượng LandCore (Icon set, 12/2026)

Bộ icon riêng theo nhận diện thương hiệu, nằm ở `web/src/design-system/icons/` (113 icon, vẽ mới hoàn toàn – không sao chép bộ icon bên thứ ba). Chuẩn đầy đủ, ánh xạ nghiệp vụ và danh mục: `ui-transformation/13-ICON-SYSTEM.md`.

| Hạng mục | Quy ước |
|---|---|
| Lưới | 24 × 24, vùng an toàn 2 px; `viewBox="0 0 24 24"` |
| Nét | `strokeWidth` 1,75 (dùng được 1,5–2), đầu nét & góc nối tròn, `fill="none"`, màu `currentColor` → tự đúng trên sidebar navy, nền trắng, dark mode |
| DNA thương hiệu | Ô đất isometric (hình thoi tỉ lệ 2 : 1) của logo: mặt phẳng đất chia 4 lô bởi hai "con đường" (`LcOverview`), các lớp xếp chồng (`LcLandBank`), khối isometric (`LcProject`, `LcAsset`), "tile bullet" (`LcUnits`, `LcTree`), lõi hình thoi đặc (core) |
| Hai tông | `tone="mono"` (mặc định) một màu; `tone="brand"` tô chi tiết nhấn bằng vàng thương hiệu qua CSS var `--lc-icon-accent` (mặc định `rgb(var(--gold))`). Chỉ dùng `brand` cho hero, empty state, onboarding, ảnh marketing – không dùng trong bảng / form |
| Kích thước | Sidebar 18 px, top bar & menu 16 px, tab bar mobile 20 px, hero 40–48 px (khi ≥ 40 px nên hạ nét còn 1,5) |
| Đặt tên | Component `Lc` + PascalCase theo **nghĩa nghiệp vụ**, không theo hình (`LcReceivable`, `LcHandover`, `LcSalesGate`); sprite id dạng kebab `lc-land-bank` |
| Tiếp cận | Mặc định `aria-hidden` + `focusable="false"` (icon đi kèm nhãn); truyền `title` khi icon đứng một mình mang nghĩa → `role="img"` + `aria-label` |
| Tree-shaking | Mỗi icon là một named export `/*#__PURE__*/`; chỉ import đúng icon cần (`import { LcProject } from '…/design-system/icons'`), không `import *` ngoài Gallery |

**Khi nào dùng icon LandCore, khi nào dùng lucide-react:**
- **LandCore** – điều hướng & khung ứng dụng: sidebar, icon rail, drawer, bottom tab bar, top bar (trợ giúp, AI, thông báo, tài khoản), cổng khách hàng / đại lý / nhà cung cấp; tiêu đề module, empty state, hero, tài liệu marketing. Mọi mục menu mới **phải** có icon LandCore (thêm vào `paths.ts` nếu chưa có).
- **lucide-react** – glyph thao tác chung trong trang module: chevron, đóng (x), tìm kiếm, thêm, sửa, xoá, tải xuống, sắp xếp, lọc, mũi tên… Không trộn hai bộ trong cùng một nhóm nút.
- Kiểu prop của khung (`Sidebar`, `MobileTabBar`, `Topbar`, `CommandPalette`) là `IconComponent` – nhận cả icon LandCore lẫn lucide.

**Tài sản đi kèm:** `public/brand/landcore-icons.svg` – sprite SVG cho trang tĩnh / email (`<svg><use href="/brand/landcore-icons.svg#lc-project"/></svg>`), sinh bằng
`node --experimental-strip-types scripts/build-icon-sprite.ts` (nguồn duy nhất: `icons/paths.ts`). App icon từ logo mark (brand board): `favicon.svg`,
`apple-touch-icon.png` (180), `icon-192.png`, `icon-512.png`, `icon-maskable-512.png` + `manifest.webmanifest`. Gallery (`DesignSystemGallery`) có mục
"Biểu tượng LandCore"; test `icons/icons.test.tsx` kiểm tra mọi icon render `<svg viewBox="0 0 24 24" aria-hidden>` và nằm trong lưới.

---

## 3. Danh mục component

### 3.1. Tái sử dụng từ ConBase (port nguyên hoặc sửa nhẹ)

| Nhóm | Thành phần ConBase | Dùng lại | Thay đổi khi port |
|---|---|---|---|
| Primitive (`design-system/`) | `Button`, `IconButton`, `Badge` (`Tone`), `Card`/`CardHeader`/`CardBody`, `Field`/`Input`/`Select`/`Textarea`/`Checkbox` + `fieldContext`, `Modal` (focus trap, bottom sheet mobile), `Tabs`/`GroupedTabs`, `Toast`/`toastStore`, `Spinner`/`Skeleton`/`PageLoader`, `EmptyState`/`ErrorState`/`Alert`/`ProgressBar`, `cx` | ✅ | Chuyển màu sang CSS variable (dark mode); `Modal` thêm biến thể `Drawer` (phải, desktop) và `Sheet` (full-screen mobile); `ErrorState` hiện mã lỗi + traceId + nút sao chép; `IconButton` mặc định 44px trên mobile |
| Composite (`components/`) | `DataTable` + `Pagination` (server paging/sort, `mobileCard`, `caption`, `aria-sort`), `ConfirmDialog` (`requireReason`), `EntityPicker`, `PartnerPicker`, `PageHeader`, `SearchBox`, `StatCard`, `StatusBadge`/`LabelBadge`, `Can`, `QrCode` | ✅ | `DataTable`: thêm column chooser, mật độ, chọn hàng, sticky cột đầu, xuất có quyền, chế độ ảo hóa (§7.2); bỏ `uppercase` header. `StatCard` → thêm slot `provenance`. `PartnerPicker` → `CustomerPicker` (che PII) |
| Layout (`layouts/`) | `AppLayout`, `Sidebar`, `Header`, `NavMenu` (tùy chỉnh menu), `MobileMenu`, `BottomNav`, `Breadcrumb`, `navigation.ts` (`NavGroup`/`NavItem` + `perms` + `keywords` không dấu), `PortalLayout`, `ClientLayout` | 🟡 | `CompanySwitcher` → `LegalEntitySwitcher` (có "Toàn tập đoàn"); `Header` thêm slot AI panel + nút chuông realtime (SignalR thay polling 60s); `BottomNav` cấu hình theo vai trò; `PortalLayout` → `AgencyShell`; `ClientLayout` → `CustomerShell` |
| AI | `CommandBox`/`CommandDialog` (Ctrl+J, không ghi, `safeRoute`), `Provenance`/`KindBadge` (`DataKind` ACTUAL/CONFIRMED/PLAN/FORECAST/INFERRED), `ProposalCard` (AssistantPage: "chưa có gì được thực hiện", hết hạn, xác nhận bởi người) | 🟡 | `CommandDialog` (modal) → `AiPanel` (panel/sheet, streaming, ngữ cảnh); `Provenance` → `DataProvenance`; `ProposalCard` → `AiProposalCard` dùng chung cho Approval Center |
| Hook/Util | `useListState` (trạng thái danh sách trên URL), `useDebounce`, `useMediaQuery`/`useIsDesktop`, `useCan`, `useLookup`, `utils/format` (`fmtMoney`, `fmtCompactMoney`, `fmtDate`, `parseNumber`), `utils/validation`, `services/http.ts` (`HttpError.fieldErrors`, refresh single-flight + Web Locks, `withStepUp`, `download`) | ✅ | `format`: cố định múi giờ VN; `http`: xem §8.3 |

Không port: `three`, `web-ifc`, `jsqr` (BIM/QR hiện trường) cho tới đợt E7 (M14) – giảm bundle.

### 3.2. Component mới

Đặt tại `src/domain-ui/` (component nghiệp vụ BĐS dùng chung nhiều module) và `src/platform/ai/` (AI).

**`InventoryGrid` – bảng hàng dạng chồng tầng**
- Props: `projectId`, `subdivisionId` (tòa/phân khu), `units: InventoryCell[]` (projection gọn: `id, code, floorNo, stackNo, typeCode,
  netAreaM2, bedrooms, direction, listPriceIncVat?, propertyTypeId, statuses: {sales, payment?, construction?, handover?, legal?,
  occupancy?, warranty?}, holdExpiresAt?, isAllocatedToMe?` – chiều không có quyền xem thì server không trả), `mode: 'stack' | 'list' | 'plot'`,
  `lens: StatusDimension = 'SalesStatus'`, `secondaryIcons: StatusDimension[]` (mặc định `PaymentStatus` khi có `OVERDUE`,
  `HandoverStatus`), `density`, `filters`, `onSelect(unitId)`, `selectable?` (chọn nhiều để phân giỏ/xuất), `audience: 'internal' | 'agency'`.
- **Lens ("Tô màu theo")**: segmented control `Bán hàng | Thanh toán | Xây dựng | Bàn giao | Pháp lý | Sử dụng | Bảo hành` (chỉ hiện chiều
  người dùng có quyền; mobile = `Select`). Đổi lens → màu ô + chú giải/bộ lọc chuyển sang chiều đó (định nghĩa đọc từ API); mã ngắn
  `SalesStatus` vẫn in nhỏ góc ô để không mất ngữ cảnh bán hàng. Lens lưu trên URL (`?lens=handover`) và gửi vào AI context (`filters.lens`).
  Bộ lọc có thể kết hợp nhiều chiều (vd `SalesStatus=CONTRACT_SIGNED` ∧ `PaymentStatus=OVERDUE`).
- Hành vi: hàng = tầng (cao → thấp), cột = trục căn; ô trống cho vị trí không có căn; tầng kỹ thuật/thương mại gập lại được. Chú giải
  trạng thái = **bộ lọc** (chip có số lượng, bấm để bật/tắt). Ảo hóa 2 chiều (`@tanstack/react-virtual`) khi > 400 ô. Realtime: nhận
  sự kiện `Property.StatusChanged` qua SignalR → cập nhật ô trong cache React Query (không tải lại cả lưới). Bàn phím: `role="grid"`, mũi
  tên di chuyển, `Enter` mở chi tiết, `Home/End` đầu/cuối tầng; mỗi ô có `aria-label` "Căn A-12-05, 2PN, 75,5 m², 3,25 tỷ, Đang mở bán".
  Không hiển thị tên khách trên ô (kể cả căn đã bán). Chế độ `plot` (đất nền/liền kề) vẽ SVG từ `GeoJson` khi có, fallback về `list`.

**`PropertyStatusStrip`** – dải trạng thái 7 chiều gọn, dùng chung (chi tiết căn, `PropertyCard`, drawer bảng hàng, Customer 360,
giao dịch, kết quả AI, màn hình bàn giao của tài liệu 10). Props: `statuses: Partial<Record<StatusDimension, string>>`, `propertyTypeId`,
`variant: 'compact' | 'full'`, `dimensions?` (thứ tự/tập con, mặc định 7 chiều theo `sortOrder` định nghĩa), `onDimensionClick?(dim)`
(vd mở tab Thanh toán/Bàn giao). Hành vi: `compact` = hàng 7 chip icon-chiều + mã ngắn tô màu (cao 24px, cuộn ngang trên mobile);
`full` = lưới 2 cột "Tên chiều: nhãn trạng thái" kèm thời điểm đổi gần nhất. Chiều không có quyền xem hiển thị ổ khóa "Ẩn theo quyền",
chiều chưa áp dụng hiển thị `—`. Mỗi chip có `aria-label` đầy đủ ("Thanh toán: Quá hạn"); toàn dải là `role="list"`. Nhãn/màu từ
`usePropertyStatusMeta` (không hard-code).

**`PropertyCard`** – thẻ căn cho danh sách/mobile/kết quả AI. Props: `property`, `price?`, `actions?` (`Giữ chỗ`, `Báo giá`, `So sánh`),
`compact?`. Hiện mã, loại, diện tích + cơ sở tính giá (`PriceAreaBasis`), hướng, view, giá niêm yết inc VAT + đơn giá/m², `StatusBadge`
(`SalesStatus`) + `PropertyStatusStrip compact` (khi căn đã có giao dịch),
đếm ngược nếu `HOLD` của chính người xem.

**`PriceBreakdown`** – trình bày kết quả `QuotationCalculator`. Props: `quotation` (các trường tiền của `sal.Quotation`), `ruleVersions`,
`calcEngineVersion`, `showLandDeduction`. Dòng: Giá trước VAT → từng chính sách chiết khấu (tên, phiên bản, giá trị) → Giá sau CK → Giá
trị QSDĐ được trừ → VAT (`RuleVersionBadge`) → Phí bảo trì (`RuleVersionBadge`) → **Tổng thanh toán** (+ bằng chữ). Client **không tính**
bất kỳ con số nào; chỉ hiển thị. Chân thẻ: "Tính bởi engine v{x} lúc {giờ VN} · hiệu lực đến {ValidUntil}".

**`PaymentScheduleTimeline`** – lịch thanh toán. Props: `installments` (`col.Installment`), `mode: 'plan' | 'actual'`, `capCheck?`
(`CapCheckJson`), `onInstallmentClick`. Trục dọc (mobile) / ngang (desktop ≥ xl); mỗi đợt: tên, điều kiện (ngày/mốc `MilestoneId` +
trạng thái mốc), % và số tiền, đã thu/còn lại, trạng thái; lũy kế % theo từng mốc với đường giới hạn trần từ quy tắc (badge quy tắc,
không ghi cứng 70%/95%).

**`StatusTimeline`** – lịch sử trạng thái (giao dịch, HĐ, sản phẩm, mốc). Props: `events: {at, from, to, actor, reason?, source?}[]`,
`current`, `nextSteps?` (các trạng thái kế tiếp hợp lệ – lấy từ server). Nguồn sự kiện bấm được (phiếu thu, quyết định, biên bản).

**`MoneyInput`** – Props: `value: string | null` (chuỗi thập phân chuẩn, tránh sai số float), `onChange`, `currency='VND'`, `min`,
`max`, `allowNegative=false`, `showInWords=true`. Hành vi: tự nhóm dấu `.` khi gõ, giữ vị trí con trỏ; chấp nhận `1,5 tỷ` / `850tr` /
`200k` → quy đổi và **hiện giá trị đầy đủ + bằng chữ** bên dưới; `inputMode="decimal"`; dán "1,234,567" kiểu Anh → hỏi xác nhận; căn
phải; ô có `aria-describedby` trỏ tới dòng bằng chữ.

**`MaskedField`** – Props: `masked: string`, `fieldCode` (vd `crm.Customer.IdNumber`), `entityId`, `canReveal` (từ field policy),
`stepUp=true`. Hành vi: hiện giá trị che; nút "Hiện" → gọi `POST /reveal` qua `withStepUp` (server ghi audit, có thể yêu cầu lý do) →
hiển thị 60 giây rồi tự che lại; không đưa vào clipboard tự động; giá trị reveal không lưu vào cache React Query.

**`ApprovalBar`** – thanh hành động phê duyệt dính dưới (sticky). Props: `documentType`, `documentId`, `rowVersion`, `step` (bước, người
duyệt, SLA), `actions` (`approve/reject/return/delegate` – server quyết định), `sodReason?`. Hành vi: hiện "Bước 2/3 · Hạn 17:00
17/12/2026"; từ chối/trả lại bắt buộc lý do (`ConfirmDialog requireReason`); nếu SoD chặn → nút ẩn, thay bằng dòng "Bạn là người lập
chứng từ này – không thể tự duyệt"; step-up khi chính sách yêu cầu; mobile: full-width 2 nút lớn, các lựa chọn khác trong menu "⋯".

**`RuleVersionBadge`** – Props: `ruleCode`, `versionNo`, `effectiveFrom`, `status`, `legalReference?`. Hiển thị `VAT_RATE · v3 · từ
01/07/2026`; bấm → popover căn cứ pháp lý + link mở quy tắc (nếu có quyền). Biến thể `missing` (đỏ, icon `ShieldAlert`): "Chưa cấu hình
quy tắc `SAL_HOLD_POLICY` – thao tác bị chặn".

**`DataProvenance`** – mở rộng `Provenance` ConBase. Props: `kind: DataKind`, `asOf`, `source` (tên chỉ tiêu/màn hình), `metricCode?`,
`metricVersion?`, `queryLogId?`, `route?`, `compact?`. Chip `Thực tế · 16/12 17:00 · SAL_CONTRACT_VALUE v1`; bấm mở popover lineage:
định nghĩa chỉ tiêu, bộ lọc đã áp, phạm vi pháp nhân, link "Xem dữ liệu nguồn" (drill-down tới danh sách chứng từ).

**`AiPanel`, `AiActionButton`, `AiAnswer`, `ChartSpecRenderer`** – đặc tả ở §5.

**Khác:** `LegalEntitySwitcher`, `LegalEntityGuard` (bọc nút tạo chứng từ khi đang ở "Toàn tập đoàn"), `CountdownBadge`, `CustomerPicker`
(tìm theo SĐT/tên không dấu, kết quả che PII), `DocumentViewer` (PDF theo trang, highlight trích dẫn), `ConflictDialog` (§7.4),
`OfflineBanner`, `FilterBar` (bộ lọc khai báo, lưu bộ lọc), `ExportButton`, `KpiTile` (= `StatCard` + `DataProvenance`),
`SalesGateChecklist`.

---

## 4. App shell & điều hướng

### 4.1. Ba shell (ADR-010)

| Shell | Route gốc | `UserType` | Layout | Ghi chú |
|---|---|---|---|---|
| Nội bộ | `/app/*` | `INTERNAL` | Sidebar + Header + AI panel + BottomNav theo vai trò | Đầy đủ 21 module (M01–M21) (chỉ hiện module đã triển khai – không màn hình giả) |
| Đại lý | `/agency/*` | `AGENCY` | Header gọn + tab trên (desktop) / BottomNav (mobile) | Chỉ giỏ hàng được phân bổ, booking, khách của đại lý, hoa hồng |
| Khách hàng | `/customer/*` | `CUSTOMER` | Header thương hiệu CĐT + BottomNav | Dữ liệu của chính khách hàng; AI CSKH phạm vi hẹp |
| Công khai | `/auth/*`, `/q/:token` | – | Tối giản | Đăng nhập/OTP; xem báo giá được chia sẻ (token hết hạn, che PII, không lộ căn khác) |

Mỗi shell là một chunk riêng (`lazy`), tài khoản đại lý/khách hàng **không tải** mã nội bộ. Guard client chuyển hướng theo `UserType`
(kế thừa `isPortalUser`/`isClientUser`), server chặn bằng `UserTypeGate` (01 §5).

### 4.2. Cây menu nội bộ (nhóm theo chuỗi giá trị)

```
Tổng quan        Bảng điều khiển (M01) · Việc của tôi · Phê duyệt · Thông báo
Quỹ đất & Đầu tư Cơ hội quỹ đất · Thẩm định · Mô hình tài chính & kịch bản                       (M03, E6)
Dự án & Pháp lý  Dự án · Phân khu/tòa · Mốc tiến độ · Hồ sơ pháp lý · Sales Gate                  (M04, M05)
Sản phẩm         Bảng hàng · Danh sách sản phẩm · Bảng giá · Chính sách bán hàng ·                (M06)
                 Phương thức thanh toán · Giỏ hàng phân phối
Marketing        Chiến dịch · Nguồn lead & hiệu quả kênh                                          (M07, E4)
Khách hàng       Lead · Khách hàng · Trùng lặp cần xử lý · Lịch chăm sóc                          (M08)
Kinh doanh       Giao dịch · Giữ chỗ · Báo giá · Đặt cọc · Hủy/Đổi căn/Chuyển nhượng · KPI & phễu (M09)
Đại lý           Đại lý · HĐ phân phối · Chính sách hoa hồng · Đối soát hoa hồng                  (M10, E4)
Hợp đồng         HĐ bán · Kiểm tra HĐ · Ký số · Mẫu hợp đồng                                      (M11)
Thu tiền         Bàn làm việc thu nợ · Lịch thanh toán · Phiếu thu · Sao kê & TK ảo ·             (M12)
                 Lãi chậm trả · Miễn giảm · Nhắc nợ
Bàn giao & BH    Tổng quan bàn giao · Kanban · Lịch hẹn · Biên bản · Lỗi/khiếm khuyết · Bảo hành   (M21 `hdo` – xem 10)
CSKH             Yêu cầu/khiếu nại · Hồ sơ GCN                                                     (M13, E7)
Phát triển DA    Thi công · Mua sắm & NCC · Tài sản                                               (M14–M16, E6–E8)
Tài chính        Kế toán (GL TT99) · Hóa đơn · Ngân sách · Dòng tiền                              (M17, M18)
Phân tích        Báo cáo · Dashboard Studio · Từ điển chỉ số                                      (M19)
AI               AI Command Center (§5.6)
Quản trị         Tập đoàn & pháp nhân (M02) · Người dùng & vai trò · Quy tắc nghiệp vụ ·          (M02, M20)
                 Quy trình duyệt · Tích hợp · Bảo mật · Nhật ký
```
Giữ mô hình `NavGroup/NavItem` + `perms` + `keywords` không dấu + "Tùy chỉnh menu" của ConBase; nhóm rỗng (do quyền) bị ẩn.

### 4.3. Header & thanh công cụ toàn cục

```
┌──────────────────────────────────────────────────────────────────────────────────────────────────────┐
│ ☰ LANDBASE │ ● CTCP Dự án Sông Xanh ▾ │ [🔍 Tìm căn, khách hàng, HĐ… Ctrl+K ] │ ✦ AI Ctrl+J │ 🔔3 │ (NA) ▾ │
└──────────────────────────────────────────────────────────────────────────────────────────────────────┘
```
- **LegalEntitySwitcher**: danh sách pháp nhân người dùng là thành viên, chấm màu `entity-*`; mục đầu "**Toàn tập đoàn**" chỉ hiện khi
  có quyền phạm vi tập đoàn → header `X-Legal-Entity-Id: ALL`. Ở chế độ ALL: màn hình đọc/báo cáo hoạt động bình thường (có cột Pháp
  nhân); nút **tạo chứng từ** được bọc `LegalEntityGuard` → mở bước chọn pháp nhân trước (không bao giờ tạo chứng từ "của tập đoàn").
  Đổi pháp nhân: `queryClient.invalidateQueries()`, cập nhật AI context, nếu đang ở trang chi tiết thuộc pháp nhân khác → về danh sách.
- **Tìm kiếm toàn cục (Ctrl+K)**: command palette – nhóm kết quả: Sản phẩm (mã căn), Khách hàng (che PII, khớp SĐT 4 số cuối), Giao
  dịch/HĐ (số chứng từ), Dự án, Màn hình (từ `navigation.ts`), Lệnh ("Tạo báo giá", "Giữ chỗ căn…"). Server tìm theo phạm vi quyền;
  không lưu lịch sử tìm có PII.
- **AI (Ctrl+J)**: mở/đóng `AiPanel` (§5). `Esc` đóng, focus trả về nút gọi.
- **Thông báo realtime**: SignalR (`/hubs/notifications`) → tăng badge, `aria-live="polite"`; chỉ toast cho sự kiện khẩn (giữ chỗ của tôi
  sắp hết hạn, được giao phê duyệt, thanh toán vào tài khoản ảo của KH tôi phụ trách); không cướp focus; mất kết nối → tự nối lại có
  giãn cách, hiện chấm xám "Mất kết nối realtime".

### 4.4. Bottom nav mobile theo vai trò (≤ `lg`)

| Vai trò (role template) | Mục 1 | Mục 2 | Mục 3 | Mục 4 | Mục 5 |
|---|---|---|---|---|---|
| Sale nội bộ | Bảng hàng | Khách hàng | **＋ Tạo nhanh** (giữ chỗ/báo giá/lead) | Giao dịch | Menu |
| Quản lý KD / CEO | Tổng quan | Phê duyệt (badge) | Bảng hàng | AI | Menu |
| Thu nợ / CSKH | Việc hôm nay | Đến hạn | Khách hàng | Phê duyệt | Menu |
| Bàn giao (M21) | Lịch hẹn hôm nay | Checklist kiểm tra | Lỗi/khiếm khuyết | Phê duyệt | Menu (màn hình: tài liệu 10) |
| Pháp lý / KT / khác | Tổng quan | Phê duyệt | Thông báo | AI | Menu |
| Đại lý (`/agency`) | Giỏ hàng | Booking | Khách của tôi | Hoa hồng | Tài khoản |
| Khách hàng (`/customer`) | Trang chủ | Hợp đồng | Thanh toán | Hỗ trợ | Tài khoản |

Cấu hình bằng `bottomNav.ts` theo `roleTemplate` (người dùng nhiều vai trò chọn bộ mặc định trong hồ sơ). Mục bị thiếu quyền tự thay
bằng mục kế tiếp trong danh sách ưu tiên.

---

## 5. AI UX

### 5.1. Global AI Assistant

| | Desktop (≥ lg) | Mobile |
|---|---|---|
| Vị trí | Panel phải `420px` (kéo rộng 640px), **đẩy** nội dung (không phủ) khi màn ≥ 1440px, phủ dạng drawer khi < 1440px | Sheet toàn màn hình, nút quay lại; mở từ nút ✦ header hoặc bottom nav (vai trò có mục AI) |
| Bố cục | Header (tên trợ lý, chip ngữ cảnh, menu: hội thoại mới/lịch sử/mở Command Center) · luồng tin nhắn · gợi ý câu hỏi theo màn hình · ô nhập (Enter gửi, Shift+Enter xuống dòng, nút Dừng khi đang chạy) | Như desktop; ô nhập dính đáy trên bàn phím (`visualViewport`) |
| Trạng thái | Giữ khi chuyển trang (Zustand `aiStore`), hội thoại lưu server | Như desktop |
| Kill switch / không quyền | Nút ✦ ẩn khi người dùng không có quyền AI; khi tenant tắt AI: panel hiện "AI đang tạm dừng bởi quản trị" | |

```
┌─ ✦ Trợ lý LandBase ──────────────────── ⋯ ✕ ┐
│ [📍 Bảng hàng · Tòa A · lọc: MB, 2PN  ✕]      │  ← chip ngữ cảnh, bấm xem chi tiết, ✕ để bỏ
│ ─────────────────────────────────────────────│
│ Bạn: Còn bao nhiêu căn 2PN hướng Đông Nam?   │
│ ✦ Tòa A còn **18** căn 2PN hướng ĐN đang mở  │
│   bán, giá từ **3,05 tỷ** đến **3,62 tỷ**.   │
│   [Thực tế · 16/12 17:02 · INV_UNITS_AVAILABLE]
│   ┌ bảng 5 dòng · Xem tất cả ─────────────┐   │
│   [Lọc bảng hàng theo kết quả] [Tạo báo giá…]│  ← hành động = mở màn hình/form
│ ─────────────────────────────────────────────│
│ Gợi ý: · Căn nào giữ chỗ sắp hết hạn?        │
│ [ Hỏi về dữ liệu bạn đang xem…        ] [➤]  │
└──────────────────────────────────────────────┘
```

### 5.2. Giao thức AI Context ở frontend

Màn hình khai báo ngữ cảnh bằng hook; `AiPanel` đọc từ `aiContextStore`. Chỉ gửi **định danh và bộ lọc**, không gửi dữ liệu dòng/PII –
server tự nạp thực thể qua `context.get_current_entity` sau khi kiểm tra quyền (`AI_ARCHITECTURE` §3.2).

```ts
// src/platform/ai/context.ts
export interface AiContext {
  screen: AiScreenCode;                 // 'prop.inventory' | 'sal.transaction.detail' | … (registry khai báo, có kiểm tra kiểu)
  entityType?: AiEntityType;            // 'Project' | 'Property' | 'Customer' | 'Transaction' | 'Contract' | 'Installment' | 'PriceListVersion' …
  entityId?: string;
  legalEntityId: string | 'ALL';        // lấy từ LegalEntitySwitcher, không do màn hình tự đặt
  projectId?: string;
  filters?: Record<string, string | number | boolean | string[]>;   // chỉ key nằm trong whitelist của screen
  selection?: { entityType: AiEntityType; ids: string[] };          // tối đa 200 id
  label: string;                        // văn bản cho chip: "Căn A-12-05 · Dự án Sông Xanh"
}
export function useAiContext(ctx: Omit<AiContext, 'legalEntityId'> | null, deps: unknown[]): void;
// Đăng ký khi mount, cập nhật khi deps đổi, gỡ khi unmount (route lồng: route sâu nhất thắng).
```
- Gửi kèm mỗi tin nhắn: `ChatRequest { message, conversationId, context }` (context = snapshot lúc gửi; lưu theo tin nhắn để xem lại).
- **Minh bạch & kiểm soát**: chip ngữ cảnh luôn hiển thị nội dung sẽ gửi (bấm → popover liệt kê screen, thực thể, bộ lọc, số mục đã chọn);
  nút ✕ bỏ ngữ cảnh cho tin nhắn kế tiếp; công tắc "Tự gửi ngữ cảnh màn hình" trong cài đặt cá nhân (mặc định bật).
- Server từ chối ngữ cảnh ngoài phạm vi → tin nhắn hệ thống "Không dùng ngữ cảnh *Căn A-12-05*: bạn không có quyền xem" (không lộ chi tiết).
- Cổng khách hàng: context chỉ có `contractId` của chính khách; cổng đại lý: chỉ id trong giỏ được phân bổ.

### 5.3. Streaming & hiển thị câu trả lời

SSE (`POST /api/v1/ai/chat/stream`, đọc bằng `fetch` + `ReadableStream` để gửi header `Authorization`) với các sự kiện:

| Sự kiện | Hiển thị |
|---|---|
| `meta` | `conversationId`, `runId` – link "Xem lượt chạy" (người có quyền) |
| `status` | Dòng tiến trình thân thiện: "Đang tra cứu bảng hàng…", "Đang đọc HĐ trang 12…" (tên công cụ map sang tiếng Việt) |
| `delta` | Văn bản dần dần ở trạng thái **chờ kiểm chứng** (chữ `ink-muted`, số chưa có chip nguồn) |
| `block` | Khối cấu trúc: bảng, `ChartSpec`, danh sách thực thể (`PropertyCard` gọn), trích dẫn, hành động đề xuất |
| `final` | Bản đã qua Guardrail-Out thay thế bản stream: số được gắn `NumberRef`, câu bị loại do không grounding hiện ghi chú "Đã lược 1 câu không kiểm chứng được nguồn" |
| `error` | `ErrorState` gọn trong luồng, có traceId; `refusal` → thông điệp lịch sự + gợi ý màn hình phù hợp |

Truy cập: vùng tin nhắn `role="log"`, `aria-live="polite"` cập nhật **theo câu** (không theo token); nút "Dừng" (AbortController); tôn
trọng reduced-motion (không hiệu ứng gõ chữ).

**`AiAnswer`** – Props: `message` (`segments`: text/numberRef/citation/table/chart/entityList/actions), `provenance[]`, `citations[]`.
- `NumberRef`: số in đậm gạch chân chấm; bấm → `DataProvenance` popover (chỉ tiêu, loại số, thời điểm, bộ lọc, phạm vi, "Xem dữ liệu
  nguồn" → drill-down). Ba lớp doanh thu (§4.3 BA) luôn hiển thị tên chỉ tiêu đầy đủ, không viết tắt "doanh thu" chung chung.
- Trích dẫn `[1]`: chân câu trả lời liệt kê (tài liệu, phiên bản, trang, đoạn trích nguyên văn); bấm → `DocumentViewer` mở đúng trang,
  highlight đoạn trích.
- Markdown giới hạn (đậm, nghiêng, danh sách, bảng); **không** render HTML thô; link chỉ nội bộ qua `safeRoute` (kế thừa ConBase).

**`ChartSpecRenderer`** – Props: `spec: ChartSpec` (JSON đã kiểm schema bằng zod: `type: 'bar'|'line'|'area'|'stackedBar'|'kpi'|'table'`,
`series[] {key, label, dataKind}`, `rows`, `unit`, `xKey`), `height`. Render bằng recharts (lazy chunk); series `FORECAST/PLAN` nét đứt;
nút "Xem dạng bảng" (bảng dữ liệu tương đương cho trình đọc màn hình); không thực thi mã/biểu thức từ spec.

### 5.4. Hành động đề xuất (AI không ghi âm thầm)

```ts
interface AiSuggestedAction {
  id: string; label: string;              // "Tạo báo giá nháp cho căn A-12-05"
  kind: 'OPEN_SCREEN' | 'OPEN_FORM' | 'PROPOSAL';
  route: string;                          // qua safeRoute
  prefill?: Record<string, unknown>;      // chỉ id + giá trị gợi ý; form tự tải lại dữ liệu chuẩn từ server
  level: 'L2' | 'L3' | 'L4';
  proposalId?: number;                    // kind = PROPOSAL (ActionProposal đã được server tạo, trạng thái PROPOSED)
}
```
- `OPEN_SCREEN`: điều hướng (vd bảng hàng đã lọc). `OPEN_FORM`: mở form chuẩn (drawer) đã điền sẵn, có băng ✦ "Điền sẵn bởi AI – kiểm tra
  trước khi lưu", các trường do AI điền có viền `ai` cho tới khi người dùng sửa/xác nhận; lưu = API bình thường với quyền người dùng.
  `PROPOSAL` (L4): `AiProposalCard` – "Chưa có gì được thực hiện"; người có quyền bấm Xác nhận trong Approval Center/inbox.
- **Không bao giờ** render nút cho nhóm cấm P4: duyệt HĐ, chuyển tiền, ghi sổ chính thức, xác nhận Sales Gate, phê duyệt bảng giá,
  phát hành BCTC, đổi quyền. Nếu người dùng yêu cầu, AI trả lời và đưa link tới màn hình để **tự** thao tác.
- L5 (tự động, đã bật theo tenant) chỉ hiện dưới dạng nhật ký "Đã tự tạo lịch chăm sóc…" có nút Hoàn tác khi nghiệp vụ cho phép.

### 5.5. Hành động AI theo màn hình (`AiActionButton`)

`AiActionButton` – Props: `actions: {code, label, prompt, requiresSelection?}[]`; nút ✦ "Hỏi AI" + menu gợi ý theo màn hình; chọn một
mục = mở `AiPanel` với prompt soạn sẵn + context hiện tại (người dùng có thể sửa trước khi gửi). Không tự chạy khi mở trang.

| Màn hình (đợt) | Hành động AI (cấp) |
|---|---|
| Khách hàng 360 (E2) | Tóm tắt lịch sử tương tác (L1) · Gợi ý căn phù hợp `prop.match_for_customer` (L2) · Kiểm tra trùng (L1) · Soạn lịch chăm sóc (L3/L5) |
| Giao dịch (E2) | Giải thích trạng thái & bước tiếp theo (L1) · Rủi ro hết hạn giữ chỗ/cọc (L1) · Soạn báo giá nháp với phương thức TT khác (L3) · So sánh 2 báo giá (L1) |
| Hợp đồng (E3) | Kiểm tra nhất quán KH–SP–giá–chính sách–lịch TT `ctr.consistency_check` (L1) · So sánh với mẫu đã duyệt/phiên bản trước (L1) · Soạn HĐ nháp từ mẫu (L3) – **không duyệt, không phát hành ký** |
| Đợt thanh toán / Thu nợ (E3) | Danh sách ưu tiên gọi theo `col.risk_score` (L2) · Soạn nhắc nợ theo giai đoạn (L3 → L4 gửi sau duyệt) · Đối chiếu kế hoạch–thực thu (L1) |
| Bàn giao & BH (M21) | Xem tài liệu 10 (gợi ý lịch hẹn, tóm tắt lỗi tồn – chỉ đọc/nháp) |
| Bảng hàng (E1) | Phân tích tồn theo loại/tầng/hướng (L1) · Tốc độ hấp thụ (L1) · Căn giữ chỗ sắp hết hạn/xung đột (L1) · Lọc bảng hàng bằng ngôn ngữ tự nhiên → `OPEN_SCREEN` (L2) |
| Bảng giá (E1) | Giải thích chênh lệch giữa 2 phiên bản (L1) · Giá tham khảo theo hệ số/lịch sử bán (L2) – **không phê duyệt** |
| Sales Gate (E1) | Đối chiếu hồ sơ với danh mục yêu cầu, trích dẫn trang (L1) · Văn bản sắp hết hiệu lực (L1) – **không xác nhận cổng** |
| CEO dashboard (E9, bản sớm từ E3) | "Vì sao tiền thu tháng này giảm?" (L1, đa Agent) · Báo cáo tuần nháp (L3) |
| Module sau (E4–E9) | Đại lý: đối soát hoa hồng (L1), soạn thông báo (L3) · Marketing: CPL/CPA bất thường (L1) · Kế toán: bút toán nháp (L3) · CFO: dự báo dòng tiền, khoảng thiếu vốn (L1/L3) · Đầu tư: kịch bản IRR/NPV nháp (L3) · CSKH (cổng): tra HĐ/lịch/bàn giao của tôi, tạo yêu cầu (L3) |

### 5.6. AI Command Center (`/app/ai/*`)

| Màn hình | Nội dung | Quyền chính |
|---|---|---|
| Chat | Hội thoại toàn trang (cùng engine với panel), danh sách hội thoại, ghim, chia sẻ nội bộ (không chia sẻ ra ngoài) | `ai.chat` |
| Agents | Danh sách 12 Agent: phiên bản, mức (L1–L5), công cụ, danh tính SYSTEM, ngân sách, điểm eval; kích hoạt/tạm dừng (quản trị) | `ai.agent.view/manage` |
| Tasks | Lượt chạy nền (AgentRun): trạng thái, bước, công cụ, thời gian, chi phí; chạy lại khi lỗi | `ai.run.view` |
| Workflow | Tự động hóa theo sự kiện (trigger → điều kiện → Agent → cổng duyệt → thông báo), trình soạn dạng danh sách bước (không kéo-thả bắt buộc) | `ai.workflow.manage` |
| Knowledge | Nguồn tri thức (kho `doc.*`), trạng thái index/OCR, phiên bản hiệu lực, ACL, thử truy hồi có trích dẫn | `ai.kb.manage` |
| History | Nhật ký hỏi–đáp, công cụ đã gọi, quyết định policy, nội dung đã che PII; lọc theo người/Agent/pháp nhân | `ai.audit.view` |
| Approval | Hàng chờ `ActionProposal` (`AiProposalCard`), 4 mắt, hết hạn 7 ngày, thực thi bằng quyền người xác nhận; cũng xuất hiện trong Phê duyệt chung | `ai.proposal.confirm` |
| Analytics | Sử dụng & chi phí theo người/Agent/pháp nhân/dự án, tỷ lệ grounding, từ chối, fallback nhà cung cấp, kết quả eval theo thời gian | `ai.usage.view` |
| Settings | Nhà cung cấp & hồ sơ mô hình (key chỉ hiện `••••1234`), chuỗi dự phòng, ngân sách, chính sách dữ liệu (PII ra nước ngoài), bật L5 theo công cụ, kill switch (xác nhận + step-up) | `ai.admin` |

---

## 6. Đặc tả màn hình chính

Ký hiệu: `[Nút]`, `▾` chọn, `◉/○` trạng thái, `▮` ô bảng hàng, `✦` AI, `ⓘ` provenance.

### 6.1. CEO dashboard (`/app` – vai trò điều hành)

```
┌ Tổng quan · ● Toàn tập đoàn ▾ · Kỳ: Tháng 12/2026 ▾ · Dữ liệu chốt 16/12/2026 17:00 ────── [✦ Hỏi AI] [⤓ Xuất] ┐
│ ┌ Doanh số ký ─────┐ ┌ Tiền thực thu ───┐ ┌ Nợ quá hạn ──────┐ ┌ Tồn kho SP ──────┐ ┌ Tốc độ hấp thụ ──┐ │
│ │ 412,6 tỷ   ▲8%   │ │ 287,1 tỷ   ▼3%   │ │ 38,4 tỷ  (126 đợt)│ │ 1.248 căn        │ │ 6,2%/tháng       │ │
│ │ ⓘ Thực tế·HĐ ký  │ │ ⓘ Thực tế·phiếu  │ │ ⓘ Thực tế·>30 ngày│ │ ⓘ Thực tế·MB     │ │ ⓘ Thực tế        │ │
│ └──────────────────┘ └──────────────────┘ └──────────────────┘ └──────────────────┘ └──────────────────┘ │
│ ┌ Doanh số ký vs Tiền thu vs DT ghi nhận (12 tháng) ──────┐ ┌ Cảnh báo cần xử lý ─────────────────────┐ │
│ │ ▇ ▇ ▇ ▇ ▇ ▇ ▇ ▇ ▇ ▇ ▇ ▇  (3 series, DT dự báo nét đứt)  │ │ ⚠ DA Sông Xanh: 14 căn giữ chỗ hết hạn 24h│ │
│ │ [Xem dạng bảng]                                          │ │ ⚠ Pháp lý: GPXD tòa B hết hạn 05/01/2027  │ │
│ └──────────────────────────────────────────────────────────┘ │ ⚠ Quy tắc COL_LATE_INTEREST chưa cấu hình │ │
│ ┌ Theo dự án ─────────────────────────────────────────────────────────────────────────────────────────┐ │
│ │ Dự án        Pháp nhân   Đã bán/Tổng   Doanh số ký   Đã thu    Quá hạn   Gate     Tiến độ TC  LN dự kiến│ │
│ │ Sông Xanh    SXG         812/1.200     3.120 tỷ      1.940 tỷ  21,3 tỷ   ◉HĐ      ▓▓▓▓░ 72%   ⓘ Dự báo │ │
│ └─────────────────────────────────────────────────────────────────────────────────────────────────────┘ │
└─────────────────────────────────────────────────────────────────────────────────────────────────────────┘
```
- KPI dùng mã chỉ tiêu `07-METRIC-DICTIONARY` (SAL_CONTRACT_VALUE, COL_CASH_IN, COL_OVERDUE, INV_UNITS_AVAILABLE, SAL_ABSORPTION); bấm KPI
  → drill-down danh sách nguồn. Thẻ không có quyền → ẩn với lý do ("Không có quyền xem lợi nhuận"), không hiện 0.
- Mobile: KPI cuộn ngang 2 cột, biểu đồ 1 cột, bảng dự án → thẻ; mục "Phê duyệt chờ tôi" lên đầu.

### 6.2. Bảng hàng (`/app/inventory/:projectId`)

```
┌ Bảng hàng · Dự án Sông Xanh ▾ · Tòa A ▾ ─────────── Chế độ: [Lưới tầng] [Danh sách] [Mặt bằng] ── [✦] [⤓] ┐
│ Tô màu theo: [Bán hàng] Thanh toán  Xây dựng  Bàn giao  Pháp lý  Sử dụng  Bảo hành     (Lens)             │
│ Lọc: Loại ▾  PN ▾  Hướng ▾  Diện tích 50–90 m²  Giá ≤ 4 tỷ  + Chiều khác ▾ [Lưu bộ lọc] · realtime ●       │
│ Chú giải/lọc: [✓CM 40][✓SS 20][✓MB 166][✓KH 6][✓GC 12][✓DK 4][✓DC 31][✓HĐ 512][✓TL 2][✓HY 7]             │
├──────┬────────┬────────┬────────┬────────┬────────┬────────┬────────┬────────┬──────────────────────────┤
│ Tầng │   01   │   02   │   03   │   04   │   05   │   06   │   07   │   08   │ ┌ Căn A-25-05 ─────────✕┐ │
│ 25   │▮HĐ 💳! │▮HĐ     │▮MB 2PN │▮GC ⏱3h │▮MB 3PN │▮HĐ 🔑  │▮DC     │▮SS     │ │ ◉ Đang mở bán          │ │
│      │        │        │ 75,5m² │ 68,2m² │ 98,0m² │        │        │        │ │ 2PN · 75,5 m² TT · ĐN  │ │
│      │        │        │ 3,25 tỷ│        │ 4,10 tỷ│        │        │        │ │ View sông · Tầng 25    │ │
│ 24   │▮HĐ     │▮MB     │▮MB     │▮KH 🔒  │▮HĐ     │▮TL     │▮MB     │▮DC     │ │ 3.250.000.000 ₫ (gồm   │ │
│ …    │  (cuộn ảo hóa – 5.000 căn)                                            │ │ VAT, PBT) · 43,0 tr/m² │ │
│ 03   │▮CM     │▮CM     │▮CM     │▮CM     │▮CM     │▮CM     │▮CM     │▮CM     │ │ Bảng giá BG-A v4 ⓘ     │ │
├──────┴────────┴────────┴────────┴────────┴────────┴────────┴────────┴────────┤ │ [Giữ chỗ] [Báo giá]    │ │
│ Tổng 800 căn · Mở bán 186 · Giá trị tồn (giá niêm yết) 612,4 tỷ ⓘ             │ │ [Lịch sử trạng thái]   │ │
└───────────────────────────────────────────────────────────────────────────────┘ └────────────────────────┘ │
```
- **Giữ chỗ**: drawer form → `CustomerPicker` (hoặc tạo nhanh lead), thời hạn theo `SAL_HOLD_POLICY` (`RuleVersionBadge`; thiếu quy tắc →
  chặn), tiền giữ chỗ chỉ hiện khi `allowMoney`; gửi kèm `Idempotency-Key`; nút chuyển `loading` tới khi server trả. Thành công → ô
  chuyển `GC` + đếm ngược, toast "Đã giữ chỗ A-25-05 đến 17/12/2026 17:30". Xung đột (`409 SAL_PROPERTY_NOT_AVAILABLE`) → Alert "Căn
  vừa được giữ bởi giao dịch khác lúc 17:29" + ô được làm mới + gợi ý 3 căn tương tự (cùng loại/hướng, tầng gần).
- Ô ở lens Bán hàng có tối đa 2 icon phụ (vd `💳!` = Thanh toán quá hạn, `🔑` = Bàn giao đã lên lịch); drawer chi tiết căn hiển thị
  `PropertyStatusStrip compact` đủ 7 chiều. Dữ liệu và thao tác bàn giao (lịch, checklist, lỗi, biên bản) thuộc tài liệu 10.
- Gate: phân khu có `SalesGateLevel=CLOSED` → nút Giữ chỗ disabled, giải thích "Phân khu chưa mở cổng giữ chỗ" + link Sales Gate.
- Chọn nhiều (Shift/Ctrl hoặc checkbox ở chế độ danh sách) cho: phân giỏ đại lý, khóa/mở khóa (quyền riêng, bắt buộc lý do), xuất PDF.
- Mobile: chọn tòa → danh sách tầng dạng accordion, mỗi tầng một hàng ô cuộn ngang; bộ lọc ở sheet; chi tiết căn ở sheet.

### 6.3. Chi tiết sản phẩm (`/app/properties/:id`)

```
┌ ← Căn A-25-05 · Dự án Sông Xanh / Tòa A / Tầng 25 ─────────── ◉ Đang mở bán ── [Giữ chỗ] [Báo giá] [⋯] [✦] ┐
│ PropertyStatusStrip: [◉MB Bán] [— TT] [🏗 Hoàn thiện] [— Bàn giao] [⚖ Đang xin GCN] [— Sử dụng] [— BH]      │
│ Tabs: Tổng quan | Giá & chính sách | Giao dịch | Thanh toán | Bàn giao & BH (→ 10) | Pháp lý | Tài liệu | Lịch sử │
│ ┌ Thông số ───────────────────────┐ ┌ Giá hiện hành (BG-A v4, hiệu lực 01/12/2026) ─────────────────────┐ │
│ │ Loại: Căn hộ 2PN · 2WC           │ │ Giá trước VAT          2.818.181.818 ₫                              │ │
│ │ DT thông thủy 75,5 · tim tường 81│ │ VAT [VAT_RATE v3]        ...  ₫ (đã trừ QSDĐ [SAL_VAT_LAND v1])      │ │
│ │ Hướng ĐN · View sông             │ │ Phí bảo trì [MAINT_FEE v2] ... ₫                                   │ │
│ │ Cơ sở tính giá: Thông thủy       │ │ Tổng                   3.250.000.000 ₫                              │ │
│ │ Xây dựng: Đang thi công          │ │ Chính sách áp dụng được: CK TT nhanh 5% · Quà nội thất (2)         │ │
│ │ Người nước ngoài: Được mua       │ └───────────────────────────────────────────────────────────────────┘ │
│ └──────────────────────────────────┘ ┌ Giao dịch hiện hành: — (chưa có) · Lịch sử 2 giao dịch đã đóng ─────┐ │
└──────────────────────────────────────────────────────────────────────────────────────────────────────────────┘
```
Sửa thông số (quyền `prop.edit`) dùng `rowVersion`; không chiều trạng thái nào sửa tay trên màn hình này – mỗi chiều chỉ đổi qua nghiệp vụ
sở hữu (giao dịch/khóa có lý do, thu tiền, mốc thi công, bàn giao, pháp lý – xem tài liệu 10). Bấm chip trong dải trạng thái → tab tương ứng.

### 6.4. Sale mobile: tìm căn → giữ chỗ → báo giá → gửi khách

```
① Tìm căn                  ② Giữ chỗ                  ③ Báo giá                   ④ Gửi khách
┌───────────────────────┐ ┌───────────────────────┐ ┌───────────────────────┐ ┌───────────────────────┐
│ ← Tìm căn   Sông Xanh▾│ │ ← Giữ chỗ A-25-05     │ │ ← Báo giá A-25-05     │ │ ← Gửi báo giá BG-0912 │
│ [🔍 2PN đông nam <3,5t]│ │ Khách hàng *          │ │ PT thanh toán *       │ │ Kênh: ◉Zalo ○SMS ○Email│
│ Chip: 2PN ✕ ĐN ✕ ≤3,5t│ │ [🔍 SĐT/tên khách   ] │ │ ◉ Chuẩn ○ Nhanh ○ Vay │ │ Tới: Nguyễn V. A       │
│ 18 căn · sắp: giá ↑   │ │ + Tạo khách mới       │ │ Chính sách:           │ │      0912 ••• 678      │
│┌─────────────────────┐│ │ Thời hạn: 48 giờ      │ │ ☑ CK TT nhanh 5%      │ │ Nội dung (mẫu đã duyệt)│
││A-25-05 ◉MB  2PN ĐN  ││ │ [SAL_HOLD_POLICY v2]  │ │ ☐ Quà nội thất        │ │ "Kính gửi anh A, …"    │
││75,5m² · 3,25 tỷ     ││ │ Ghi chú               │ │ ┌ PriceBreakdown ───┐ │ │ Liên kết xem báo giá   │
││[Giữ chỗ] [Báo giá]  ││ │ [                   ] │ │ │Tổng 3.087.500.000₫│ │ │ hết hạn 23/12/2026     │
│└─────────────────────┘│ │ ⚠ Giữ chỗ không thu   │ │ │ + lịch 6 đợt  ▾   │ │ │ ☑ Đính kèm PDF         │
│┌ A-24-02 ◉MB … ──────┐│ │   tiền (theo quy tắc) │ │ └───────────────────┘ │ │ Khách đã đồng ý nhận  │
│                       ││ │                       │ │ Hiệu lực đến 18/12    │ │ tin qua Zalo ✓ (L91)   │
│[✦ Gợi ý căn cho khách]││ │                       │ │                       │ │                        │
├───────────────────────┤│ ├───────────────────────┤ ├───────────────────────┤ ├───────────────────────┤
│ Bảng hàng Khách ＋ GD ☰││ │ [   Xác nhận giữ chỗ ]│ │ [Lưu nháp] [Phát hành]│ │ [      Gửi      ]      │
└───────────────────────┘ └───────────────────────┘ └───────────────────────┘ └───────────────────────┘
```
- ① Tìm bằng bộ lọc hoặc ngôn ngữ tự nhiên (AI chuyển thành bộ lọc hiển thị dạng chip – người dùng thấy và sửa được). ② Sau giữ chỗ:
  màn hình kết quả có đếm ngược và CTA "Tạo báo giá". ③ Mọi số do server tính khi đổi lựa chọn (debounce 300ms, hiển thị skeleton trên
  `PriceBreakdown`, không hiển thị số cũ như số mới); báo giá cần duyệt (`RequiresApproval`) → nút "Trình duyệt" thay "Phát hành".
  ④ Chỉ gửi qua kênh khách đã đồng ý (BQ-31); nội dung từ mẫu đã duyệt; liên kết `/q/:token` (hết hạn theo `ValidUntil`, không chứa PII
  trong URL); ghi nhận tương tác vào CRM tự động.
- Toàn luồng giữ được trạng thái khi app chuyển nền (lưu nháp phiên trong `sessionStorage`, không chứa PII chưa che).

### 6.5. Khách hàng 360 (`/app/customers/:id`)

```
┌ ← Nguyễn Văn A · KH-000812 · Cá nhân · VN ────────── Chủ sở hữu: Trần B (Sale) · Bảo vệ đến 30/12 ── [✦] [⋯] ┐
│ SĐT 0912 ••• 678 [Hiện🔒]  · CCCD 079•••••••123 [Hiện🔒] · Email a•••@gmail.com · Đồng ý XLDL: ✓ 02/11/2026   │
│ Tabs: Tổng quan | Giao dịch (2) | Hợp đồng (1) | Thanh toán | Tương tác | Tài liệu | Đồng ý dữ liệu          │
│ ┌ Tài chính khách hàng ──────────────┐ ┌ Hoạt động gần đây ───────────────────┐ ┌ ✦ Gợi ý (gập được) ───────┐ │
│ │ Giá trị HĐ  6.420.000.000 ₫        │ │ 15/12 Gọi điện – hẹn xem nhà mẫu     │ │ Khách quan tâm 3PN tầng   │ │
│ │ Đã thu      2.568.000.000 ₫ (40%)  │ │ 10/12 Thanh toán đợt 3 – 642 tr      │ │ cao: 4 căn phù hợp        │ │
│ │ Quá hạn     0 ₫                    │ │ 02/11 Ký HĐ A-12-08                  │ │ [Xem căn] [Bỏ qua]        │ │
│ │ ⓘ Thực tế · 16/12 17:00            │ │ [+ Ghi tương tác]                    │ └───────────────────────────┘ │
│ └────────────────────────────────────┘ └──────────────────────────────────────┘                               │
└──────────────────────────────────────────────────────────────────────────────────────────────────────────────┘
```
Trùng lặp nghi ngờ → banner "Có 1 hồ sơ có thể trùng (khớp SĐT)" + link xử lý (quyền riêng). Người đồng sở hữu/đại diện hiển thị trong
tab Giao dịch theo `TransactionParty`.

### 6.6. Chi tiết giao dịch (`/app/transactions/:id`)

```
┌ ← GD-2026-00412 · A-12-08 · Nguyễn Văn A ─────── ◉ Đã ký HĐ ─── Kênh: Đại lý F1 Sao Việt ── [Hành động ▾] [✦] ┐
│ ┌ StatusTimeline ──────────────────────────────────────────────────────────────────────────────────────────┐ │
│ │ ● Giữ chỗ 01/11 09:12 ─ ● Đăng ký 01/11 15:40 ─ ● Đặt cọc 03/11 ─ ● Soạn HĐ 08/11 ─ ◉ Đã ký 12/11 ─ ○ Bàn giao│ │
│ │   Trần B                 Trần B                  PT-0091 (phiếu thu)  HĐ-…            Ký số ✓           │ │
│ └──────────────────────────────────────────────────────────────────────────────────────────────────────────┘ │
│ ┌ Báo giá được chấp nhận BG-0877 ─────────┐ ┌ Lịch thanh toán (v2 – hiện hành) ─────────────────────────────┐ │
│ │ PriceBreakdown (rút gọn) [Xem đủ]       │ │ PaymentScheduleTimeline: Đ1 ✓ Đ2 ✓ Đ3 ◐ Đ4 ○(mốc cất nóc) …    │ │
│ └──────────────────────────────────────────┘ └───────────────────────────────────────────────────────────────┘ │
│ Tabs: Các bên | Tài liệu | Hủy/Đổi căn/Chuyển nhượng | Hoa hồng | Nhật ký                                      │
└──────────────────────────────────────────────────────────────────────────────────────────────────────────────┘
```
Menu "Hành động" chỉ chứa chuyển trạng thái hợp lệ do server trả (`allowedActions`), mỗi hành động mở form/quy trình duyệt tương ứng
(Hủy → `TRANSACTION_CANCEL`, Đổi căn → `UNIT_SWAP`).

### 6.7. Kết quả kiểm tra hợp đồng (`/app/contracts/:id/check`)

```
┌ HĐ-SXG-2026-0198 · Kiểm tra trước trình duyệt ─────── Trạng thái: CHECKING ── Chạy lúc 16/12 16:40 [Chạy lại] ┐
│ Tổng: ✖ 1 lỗi chặn · ⚠ 2 cảnh báo · ✓ 14 đạt                                                                  │
│ ┌ Hạng mục ────────────────┬ Kết quả ┬ Trong HĐ (trang)            ┬ Dữ liệu hệ thống          ┬ Nguồn ────────┐ │
│ │ Giá trị HĐ trước VAT     │ ✓ Khớp  │ 2.818.181.818 ₫ (tr.3)       │ BG-0877: 2.818.181.818 ₫  │ ctr.check v1  │ │
│ │ Lịch TT – đợt 4 (% lũy kế)│ ✖ Lệch │ 75% trước bàn giao (tr.7)    │ Trần COL_PAYMENT_CAPS v1  │ [quy tắc]     │ │
│ │ Tên bên mua              │ ⚠ Khác  │ "Nguyễn Van A" (tr.1)        │ "Nguyễn Văn A"            │ crm KH-000812 │ │
│ │ Điều khoản phạt chậm TT  │ ⚠ AI    │ "…0,05%/ngày…" (tr.9) [trích]│ COL_LATE_INTEREST: chưa CH│ ✦ cần người xem│ │
│ └──────────────────────────┴─────────┴──────────────────────────────┴───────────────────────────┴──────────────┘ │
│ ✖ Có lỗi chặn – không thể trình duyệt. [Mở lịch thanh toán] [Mở bản HĐ trang 7]                                │
└──────────────────────────────────────────────────────────────────────────────────────────────────────────────┘
```
Kiểm tra tất định (máy so khớp) và kiểm tra AI tách nhãn rõ (`✦`); kết quả AI chỉ là cảnh báo, không bao giờ là "đạt". Bấm trang → `DocumentViewer`.

### 6.8. Bàn làm việc thu nợ (`/app/collection/workspace`)

```
┌ Thu tiền · Sông Xanh ▾ · Hôm nay 16/12/2026 ────────────────────────────────────────────────── [✦] [⤓] ┐
│ ┌ Tuổi nợ (COL_OVERDUE) ⓘ ──────────────────────────────────────────┐ ┌ Đến hạn 7 ngày tới ───────────┐ │
│ │ 1–30 ngày ▇▇▇▇▇ 12,1 tỷ │ 31–60 ▇▇▇ 8,4 tỷ │ 61–90 ▇▇ 6,0 │ >90 ▇ 11,9│ │ 214 đợt · 96,2 tỷ             │ │
│ └────────────────────────────────────────────────────────────────────┘ └───────────────────────────────┘ │
│ Tabs: [Đến hạn] [Quá hạn] [Nhắc nợ chờ duyệt (18)] [Đề xuất phân bổ sao kê (5)]                         │
│ ┌──┬ HĐ / Căn ─────┬ Khách ──────┬ Đợt ─┬ Hạn ──────┬ Còn phải thu ─┬ Rủi ro ✦ ┬ Lần nhắc cuối ┬──────┐ │
│ │☐ │ HĐ-0198 A-12-08│ Nguyễn V. A │ Đ3   │ 10/12/2026│ 642.000.000 ₫ │ Trung bình│ 12/12 Zalo    │ [⋯]  │ │
│ └──┴────────────────┴─────────────┴──────┴───────────┴───────────────┴──────────┴───────────────┴──────┘ │
│ Tab "Nhắc nợ chờ duyệt": mỗi dòng = DunningAction (Stage, Channel, nội dung xem trước, ✦ soạn bởi AI)   │
│   [Xem] [Sửa] → chọn nhiều → [Duyệt & gửi (n)] [Từ chối]   (người soạn ≠ người duyệt – SoD)             │
└─────────────────────────────────────────────────────────────────────────────────────────────────────────┘
```
Điểm rủi ro AI có tooltip giải thích yếu tố (không phải hộp đen) và nhãn `Suy luận`. Lãi chậm trả hiển thị ở trạng thái `ACCRUED` (chưa
là khoản phải thu) cho tới khi được lập Installment. Mobile: danh sách thẻ "Việc hôm nay" + nút gọi/Zalo một chạm + ghi kết quả.

### 6.9. So sánh & phê duyệt phiên bản bảng giá (`/app/price-lists/:id/versions/compare?a=3&b=4`)

```
┌ Bảng giá BG-A · So sánh v3 (ACTIVE) ↔ v4 (PENDING_APPROVAL) ─────── Hiệu lực dự kiến 01/01/2027 00:00 (giờ VN) ┐
│ Tóm tắt: 800 dòng · đổi giá 214 · thêm 0 · bỏ 0 · Tổng giá trị trước VAT +2,8% (2.184 → 2.245 tỷ) ⓘ            │
│ Lọc: [Chỉ dòng thay đổi ✓] Tầng ▾ Loại ▾ |Δ| ≥ 3% ▾                                    [✦ Giải thích chênh lệch] │
│ ┌ Căn ──────┬ Trạng thái ┬ v3 trước VAT ───┬ v4 trước VAT ───┬ Δ ────────┬ Δ% ──┬ Đơn giá/m² v4 ┬ Ghi chú ────┐ │
│ │ A-25-05   │ ◉ MB       │ 2.736.000.000 ₫ │ 2.818.181.818 ₫ │ +82.181.818│ +3,0%│ 37,3 tr       │ hệ số tầng  │ │
│ │ A-12-08   │ ◉ HĐ       │ —  (đã ký HĐ: giá HĐ không đổi)                                                    │ │
│ └───────────┴────────────┴─────────────────┴─────────────────┴───────────┴──────┴───────────────┴────────────┘ │
├──────────────────────────────────────────────────────────────────────────────────────────────────────────────┤
│ ApprovalBar: Bước 2/2 – CEO · SLA 18/12 17:00 · Người lập: Lê C      [Trả lại] [Từ chối] [   Phê duyệt   ]     │
└──────────────────────────────────────────────────────────────────────────────────────────────────────────────┘
```
Căn đã có giao dịch hiệu lực được đánh dấu "không ảnh hưởng" (giá chốt theo báo giá). Phê duyệt có thể yêu cầu step-up. AI chỉ giải thích.

### 6.10. Sales Gate checklist (`/app/subdivisions/:id/sales-gate`)

```
┌ Sales Gate · Tòa B · Hiện tại: ◉ CLOSED ─── Mục tiêu: [HOLD] [DEPOSIT] [CONTRACT ✓] ── Quy tắc SAL_GATE_REQUIREMENTS v1 ┐
│ ┌ Yêu cầu ──────────────────────────┬ Hồ sơ pháp lý ───────────────┬ Trạng thái ───┬ Lập / Xác nhận ───────────┐ │
│ │ GPXD còn hiệu lực                 │ GPXD 112/GP-SXD (hết 05/01/27)│ ✓ SATISFIED   │ Pháp lý D · ✓ Pháp chế E  │ │
│ │ Nghiệm thu móng                   │ BB-NT-07 [xem]                │ ◐ Chờ xác nhận│ Pháp lý D · —  [Xác nhận] │ │
│ │ Bảo lãnh ngân hàng nghĩa vụ bàn giao│ —                           │ ○ PENDING     │ [Gắn hồ sơ]               │ │
│ │ Thông báo đủ điều kiện của SXD    │ —                             │ ○ PENDING     │                           │ │
│ └───────────────────────────────────┴──────────────────────────────┴──────────────┴───────────────────────────┘ │
│ ⚠ 1 văn bản hết hạn trong 30 ngày.  ✦ Đối chiếu hồ sơ (chỉ gợi ý, có trích dẫn trang)                          │
│ [Trình mở cổng CONTRACT] – disabled: còn 3 yêu cầu chưa đạt                                                      │
└──────────────────────────────────────────────────────────────────────────────────────────────────────────────┘
```
"Xác nhận" chỉ hiện cho người khác người lập (CHECK `ConfirmedBy <> PreparedBy`); quyết định mở cổng qua workflow `SALES_GATE`; không
có điểm chạm AI nào xác nhận yêu cầu hay trình cổng.

### 6.11. Hộp phê duyệt mobile (`/app/approvals`)

```
┌───────────────────────┐ ┌───────────────────────┐
│ Phê duyệt (7)    ⚙ ▾ │ │ ← Bảng giá BG-A v4    │
│ [Tất cả][Giá][HĐ][Tiền]│ │ Lê C trình · 15/12    │
│┌─────────────────────┐│ │ SLA còn 1 ngày 6 giờ  │
││🏷 Bảng giá BG-A v4  ││ │ ┌ Tóm tắt ──────────┐ │
││Sông Xanh · +2,8%    ││ │ │214 căn đổi giá    │ │
││Hạn 18/12 · ⏱ 1n6g   ││ │ │Tổng +2,8% ⓘ       │ │
│└─────────────────────┘│ │ └───────────────────┘ │
│┌─────────────────────┐│ │ [Xem chi tiết so sánh]│
││📄 Hủy GD-00398      ││ │ Ý kiến                │
││Hoàn 320 tr · phạt 0 ││ │ [                   ] │
│└─────────────────────┘│ ├───────────────────────┤
│┌ ✦ Đề xuất AI (2) ───┐│ │ [Từ chối] [Phê duyệt] │
├───────────────────────┤ └───────────────────────┘
│ Tổng quan Duyệt BH AI☰│
└───────────────────────┘
```
Không có vuốt-để-duyệt (tránh duyệt nhầm, WCAG 2.5.7); thông báo đẩy (PWA) mở thẳng chi tiết; danh sách cần mạng – offline chỉ xem cache, nút duyệt disabled.

### 6.12. Cổng đại lý – giỏ hàng (`/agency/inventory`)

```
┌ ĐẠI LÝ SAO VIỆT · Cổng phân phối ──────────────────────────── Giỏ hàng | Booking | Khách của tôi | Hoa hồng ┐
│ Dự án Sông Xanh ▾ · Đợt phân phối 3 (đến 31/12/2026) · Được phân bổ 120 căn · Còn 64                        │
│ InventoryGrid (audience=agency): căn của giỏ mình đủ màu; căn khác: xám "Không thuộc giỏ" không giá, không   │
│ trạng thái chi tiết · Giá theo chính sách áp dụng cho đại lý · Không hiện khách/đại lý khác                  │
│ [Đặt chỗ] → form: khách (đại lý nhập SĐT → hệ thống kiểm tra trùng, chỉ trả "đã thuộc kênh khác" không lộ tên) │
│ Hoa hồng tạm tính hiện cạnh căn (nhãn Dự kiến) · Quy tắc bảo vệ khách hiển thị hạn bảo vệ                    │
└─────────────────────────────────────────────────────────────────────────────────────────────────────────────┘
```

### 6.13. Cổng khách hàng (`/customer`)

```
┌ [Logo CĐT]  Xin chào anh A ───────────┐ ┌ ← Lịch thanh toán A-12-08 ┐ ┌ ← Thanh toán đợt 4 ───────┐
│ ┌ Căn A-12-08 · Sông Xanh ──────────┐ │ │ Đã thanh toán 40%  ▓▓▓▓░░ │ │ Số tiền 642.000.000 ₫     │
│ │ HĐ-0198 · Đã ký 12/11/2026         │ │ │ ✓ Đ1 Cọc     200.000.000 ₫ │ │ (Sáu trăm bốn mươi hai    │
│ │ Đợt tới: Đ4 · 642.000.000 ₫        │ │ │ ✓ Đ2 …                     │ │  triệu đồng)              │
│ │ Hạn 10/01/2027 (khi cất nóc)       │ │ │ ◐ Đ3 còn 0 ₫ (đã thu đủ)   │ │ Chuyển khoản tới TK riêng │
│ │ [Thanh toán] [Xem HĐ]              │ │ │ ○ Đ4 khi cất nóc – dự kiến │ │ của căn: 9704…2211 [Chép] │
│ └────────────────────────────────────┘ │ │   10/01/2027               │ │ QR VietQR [ảnh] [Lưu]     │
│ Tiến độ dự án: cất nóc tòa A (dự kiến)│ │ Biên lai: PT-0091 [PDF] …  │ │ Hệ thống tự ghi nhận khi  │
│ Bàn giao: dự kiến Q4/2027 [Đăng ký lịch]│ │                            │ │ ngân hàng báo có (vài phút)│
│ [✦ Hỏi về hợp đồng của tôi]            │ └───────────────────────────┘ └───────────────────────────┘
├ Trang chủ  Hợp đồng  Thanh toán  Hỗ trợ  Tài khoản ┤
```
Chỉ dữ liệu của chính khách (mọi id kiểm tra lại server); không hiện thông tin nội bộ (người duyệt, giá vốn, ghi chú nội bộ); bàn giao (đăng ký lịch hẹn,
biên bản, lỗi, bảo hành – màn hình đặc tả ở tài liệu 10, M21); GCN: trạng thái hồ sơ (`LegalStatus`). Không có thanh toán trong app nếu chưa có cổng thanh toán (chỉ hướng dẫn chuyển khoản VA).

---

## 7. Mẫu tương tác

### 7.1. Form & kiểm tra hợp lệ
- Thư viện: **react-hook-form + zod** (mới so với ConBase – ConBase quản lý state thủ công) cho form phức tạp (báo giá, HĐ, lịch thanh toán,
  quy tắc); schema zod sinh từ OpenAPI (`06-API-SPEC`) để đồng bộ ràng buộc độ dài/bắt buộc. Form đơn giản vẫn dùng mẫu ConBase.
- Kiểm tra: khi rời ô (blur) và khi gửi; không báo lỗi khi đang gõ lần đầu. Lỗi server (`HttpError.fieldErrors`) gán vào đúng ô; lỗi chung
  hiện `Alert` đầu form + tóm tắt lỗi có link nhảy tới ô (focus ô lỗi đầu tiên).
- Bắt buộc đánh dấu `*` + `aria-required`; trợ giúp dưới ô (`hint`); đơn vị trong ô (m², ₫, %).
- Form tiền: số tiền tổng do server tính; ô nhập tiền dùng `MoneyInput`; nút gửi khóa tới khi có phản hồi; `Idempotency-Key` sinh **một lần
  cho mỗi lần mở form** (giữ khi người dùng bấm lại sau lỗi mạng) → server trả lại kết quả cũ, không tạo trùng.
- Rời trang khi form bẩn → hộp xác nhận; form dài (HĐ) tự lưu nháp lên server (không lưu cục bộ dữ liệu có PII).
- Trạng thái chặn bởi quy tắc (`RULE_NOT_CONFIGURED`) / Sales Gate / SoD hiển thị **trước** khi người dùng nhập, không phải sau khi gửi.

### 7.2. Bảng dữ liệu
- Phân trang, sắp xếp, lọc **ở server** (giữ nguyên nguyên tắc `DataTable`; `pageSize ≤ 200`); trạng thái trên URL (`useListState`).
- Column chooser (lưu theo người dùng + màn hình ở server), mật độ compact/comfortable, cột đầu dính, tổng ở chân bảng do server trả.
- Cột nhạy cảm theo field policy: không có quyền → server không trả, cột hiển thị "Ẩn theo quyền" ở header (không chỉ ẩn ở client).
- Xuất (`ExportButton`): chỉ hiện với quyền `*.export`; hộp thoại xác nhận phạm vi (bộ lọc hiện tại, số dòng, cột bị che); `withStepUp`;
  > 5.000 dòng → job nền, thông báo khi xong, tệp hết hạn 24h, có watermark người xuất + thời điểm; mọi lần xuất được audit.
- Mobile: thẻ (`mobileCard`) – không cuộn ngang bảng rộng.
- Danh sách lớn chỉ đọc (bảng giá 5.000 dòng, so sánh phiên bản): chế độ ảo hóa hàng (`@tanstack/react-virtual`) trên trang dữ liệu lớn (≤ 5.000).

### 7.3. Trạng thái rỗng / lỗi / đang tải (không dữ liệu giả)
| Trạng thái | Mẫu |
|---|---|
| Đang tải lần đầu | `Skeleton` đúng hình bố cục (không spinner toàn trang trừ khi chuyển shell) |
| Đang tải lại | Giữ dữ liệu cũ + mờ 60% + thanh tiến trình mảnh ở đầu vùng (kế thừa `keepPreviousData`) |
| Rỗng do chưa có dữ liệu | `EmptyState` với hành động đầu tiên hợp lý ("Nhập danh sách sản phẩm từ Excel") nếu có quyền |
| Rỗng do bộ lọc | "Không có kết quả với bộ lọc hiện tại" + [Xóa bộ lọc] |
| Không có quyền | `ErrorState` 403 (khóa) – không hiển thị số 0 hay bảng rỗng thay thế |
| Thiếu quy tắc / cổng đóng | Thẻ chặn màu `danger-soft` + mã quy tắc + link (nếu có quyền) |
| Lỗi | Thông điệp tiếng Việt theo mã lỗi (i18n) + traceId [Sao chép] + [Thử lại] |
| Dữ liệu cũ | Badge "Dữ liệu lúc 14:05" khi offline hoặc khi realtime mất kết nối > 60s |

Không bao giờ hiển thị dữ liệu mẫu/mock trong production, kể cả trên dashboard trống.

### 7.4. Xung đột đồng thời (409)
- `CONCURRENCY_CONFLICT` (RowVersion): `ConflictDialog` – "Chứng từ đã được **Lê C** cập nhật lúc 16:42". Hiển thị bảng khác biệt các trường
  (Giá trị của bạn / Giá trị hiện tại). Lựa chọn: **[Tải bản mới & áp lại thay đổi của tôi]** (giữ giá trị người dùng ở các trường không
  xung đột, trường xung đột để người dùng chọn) · **[Hủy thay đổi của tôi]**. Không có "Ghi đè" cho chứng từ tiền/giá/HĐ.
- Xung đột nghiệp vụ (`SAL_PROPERTY_NOT_AVAILABLE`, phân bổ tiền đã được phân bổ, đợt đã thu): thông điệp cụ thể + làm mới đối tượng + gợi
  ý bước tiếp; không thử lại tự động.
- Phê duyệt đồng thời (người khác đã duyệt): ApprovalBar chuyển thành trạng thái kết quả, toast thông tin.

### 7.5. Ngoại tuyến (PWA, mobile)
- Service worker (Workbox qua `vite-plugin-pwa`): cache app shell + font; cache **chỉ đọc** (stale-while-revalidate, TTL 24h) cho: bảng hàng
  dự án đang theo dõi (projection không PII), danh sách khách của tôi (đã che), giao dịch của tôi, hộp phê duyệt (tóm tắt), cổng khách hàng
  (HĐ/lịch của chính khách).
- Offline: `OfflineBanner` "Bạn đang ngoại tuyến – dữ liệu lúc 14:05"; **mọi thao tác ghi bị vô hiệu**: giữ chỗ, báo giá, đặt cọc, thu tiền,
  phê duyệt, gửi khách – nút disabled kèm lý do; không xếp hàng gửi sau (no background sync cho thao tác tiền/trạng thái). Ghi chú tương tác
  có thể soạn và giữ trên màn hình nhưng chỉ gửi khi người dùng bấm lại lúc có mạng.
- Bảo mật cache: không cache dữ liệu reveal/PII chưa che; xóa toàn bộ cache + IndexedDB khi đăng xuất/hết phiên/đổi người dùng; cache theo
  khóa `tenant:user:legalEntity`.

---

## 8. Thay đổi kiến trúc frontend so với ConBase

### 8.1. Cấu trúc thư mục

ConBase tách `pages/` (180+ trang), `services/*Api.ts`, `types/*.ts` theo chiều ngang. LandBase gom **theo module** (khớp module backend) để
mỗi đợt E1–E9 thêm một thư mục, có thể tách chunk và chủ sở hữu mã rõ ràng.

```
web/src/
├── app/                main.tsx, providers (QueryClient, i18n, theme, realtime), router.tsx (3 shell), ErrorBoundary
├── shells/
│   ├── internal/       InternalShell (AppLayout ConBase), navigation.ts, bottomNav.ts
│   ├── agency/         AgencyShell (từ PortalLayout), routes
│   └── customer/       CustomerShell (từ ClientLayout), routes, theming CĐT
├── platform/           auth/ (authStore, tokenStore, step-up) · http/ (client, sse, idempotency, errors) · realtime/ (SignalR)
│                       ai/ (AiPanel, AiAnswer, ChartSpecRenderer, context, aiStore) · i18n/ · format/ · permissions/ (Can, useCan)
│                       legal-entity/ (switcher, guard, store) · pwa/ (offline, cache policy)
├── design-system/      tokens.ts → tokens.css, primitive ConBase (đã chuyển CSS variable), Drawer, Sheet
├── components/         composite không nghiệp vụ: DataTable, FilterBar, ExportButton, ConflictDialog, DocumentViewer, MoneyInput, MaskedField…
├── domain-ui/          nghiệp vụ BĐS dùng chung: propertyStatus.ts, InventoryGrid, PropertyCard, PriceBreakdown, PaymentScheduleTimeline,
│                       PropertyStatusStrip, StatusTimeline, ApprovalBar, RuleVersionBadge, DataProvenance, CustomerPicker
├── modules/<code>/     project · legal · property · crm · sales · contract · collection · agency · … (mỗi module:)
│     api.ts  types.ts (sinh từ OpenAPI)  routes.tsx  nav.ts  pages/  components/  ai.ts (screen codes + contextual actions)
│     i18n/vi.json  i18n/en.json  __tests__/
└── test/               setup, mocks (MSW), axe helpers
```
Quy tắc import (eslint `no-restricted-imports`/boundaries): `modules/a` không import `modules/b` (dùng `domain-ui` hoặc link route);
`platform` và `design-system` không import `modules`.

### 8.2. Routing
- React Router 7 data router; `router.tsx` ghép `routes.tsx` của các module đã bật (feature flag theo tenant/đợt) vào shell tương ứng.
- Mỗi route khai báo `handle: { perm, screen (AI), breadcrumb, shell }`; guard dùng `perm` (UX) – server vẫn kiểm tra.
- Lazy theo route; prefetch chunk khi hover/focus link menu; `/agency` và `/customer` là entry chunk riêng.
- URL tiếng Anh, ổn định (`/app/inventory/:projectId`, `/app/transactions/:id`); không đặt PII trong path/query.

### 8.3. API client (`platform/http`, từ `services/http.ts`)

| Thay đổi | Chi tiết |
|---|---|
| Base & header nhận diện | `/api/v1`; `X-Conbase-Client` → `X-LandBase-Client: web` (refresh token HttpOnly giữ nguyên cơ chế) |
| Pháp nhân | `X-Company-Id` → **`X-Legal-Entity-Id`** (`<guid>` hoặc `ALL`) lấy từ `legalEntityStore`; query key React Query luôn chứa `legalEntityId` |
| Idempotency | `http.post(path, body, { idempotencyKey })`; hook `useIdempotencyKey()` sinh UUID v4 một lần mỗi phiên form; bắt buộc cho POST tạo chứng từ tiền/giữ chỗ/báo giá |
| Đồng thời | Gửi `rowVersion` (body hoặc `If-Match`); `HttpError` 409 `CONCURRENCY_CONFLICT` → `ConflictDialog` (kèm bản hiện tại nếu server trả) |
| SSE | `http.stream(path, body, { signal, onEvent })` dùng `fetch` + parser SSE (hỗ trợ refresh token trước khi mở, tự kết thúc khi abort); không dùng `EventSource` (không gửi được Authorization) |
| Realtime | `@microsoft/signalr` – `accessTokenFactory` dùng `tokenStore`, nhóm theo tenant/pháp nhân/dự án; sự kiện cập nhật cache React Query (`setQueryData`) hoặc `invalidateQueries` theo khóa |
| Lỗi | Map `error.code` → thông điệp i18n (`errors:SAL_PROPERTY_NOT_AVAILABLE`), fallback `error.message` server; giữ `traceId`; giữ `withStepUp`, single-flight refresh + Web Locks (đổi tên khóa `landbase-refresh`) |
| Ngôn ngữ | `Accept-Language: vi` (theo cài đặt người dùng) |
| Kiểu dữ liệu | Types sinh từ OpenAPI (`openapi-typescript`); tiền nhận dạng `number` cho VND nguyên, `string` cho giá trị có phần lẻ (theo `06-API-SPEC`); client không tự cộng tiền để hiển thị tổng chứng từ |

### 8.4. i18n
**Khuyến nghị: `react-i18next` (i18next)** – namespace theo module nạp lười cùng chunk route, hệ sinh thái lớn, hỗ trợ số nhiều/ngữ cảnh,
dùng được ngoài React (thông điệp lỗi trong `http`). Lựa chọn khác: FormatJS/`react-intl` (ICU mạnh nhưng nặng hơn), Lingui (trích xuất
biên dịch, gọn nhưng thêm bước build). Quy ước: khóa tiếng Anh dạng `module.screen.element` (vd `sales.hold.submit`), `vi` mặc định, `en`
sau; nhãn enum lấy từ `enums:<EnumName>.<VALUE>` (thay `utils/labels.ts` của ConBase); **định dạng số/ngày không qua i18next** mà qua
`platform/format` (một nguồn, test riêng); lint chặn chuỗi tiếng Việt cứng trong JSX ở mã mới (`i18next/no-literal-string`, cho phép
trong test). Port dần: mã ConBase giữ chuỗi cứng tới khi module tương ứng được viết lại.

### 8.5. State
| Loại | Công cụ | Ghi chú |
|---|---|---|
| Server state | **React Query 5** (giữ) | Khóa `[module, resource, legalEntityId, params]`; `staleTime` theo loại (danh mục 1 ngày, bảng hàng 30s + realtime, KPI 5 phút); không cache phản hồi reveal |
| UI/global client state | **Zustand 4** (giữ) | `authStore`, `uiStore`, `navStore` (ConBase) + `legalEntityStore`, `aiStore` (panel, hội thoại hiện tại), `aiContextStore`, `realtimeStore` |
| URL state | `useListState` (giữ) | Bộ lọc, trang, sắp xếp, tab, chế độ bảng hàng |
| Form state | react-hook-form (mới) | |

### 8.6. Kiểm thử
| Tầng | Công cụ | Phạm vi bắt buộc |
|---|---|---|
| Unit/component | **Vitest + Testing Library** (giữ, jsdom) + **MSW** (mới) | `platform/format` (tiền, ngày giờ VN, số bằng chữ, parse), `usePropertyStatusMeta` (định nghĩa từ API, fallback mã lạ, đủ 7 chiều), `PropertyStatusStrip`, Lens bảng hàng, `MoneyInput`, `MaskedField`, `useAiContext`, parser SSE, idempotency key |
| Tương phản token | Vitest | Mọi cặp `fg/bg` trong `tokens.ts` (sáng/tối) ≥ ngưỡng WCAG |
| A11y | **vitest-axe** (component) + **@axe-core/playwright** (trang) | 0 vi phạm `serious/critical` trên mọi màn hình §6; kiểm tra bàn phím `InventoryGrid` |
| E2E | **@playwright/test** (chuyển từ script `e2e/*.e2e.cjs` ConBase, giữ mock LLM tất định) | Project desktop (1440) + mobile (Pixel 7, iPhone 14); luồng: Sale giữ chỗ→báo giá→gửi; 2 người giữ cùng căn (1 thành công, 1 nhận 409); duyệt bảng giá; offline chặn ghi; AI đề xuất mở form không tự lưu; shell isolation (đại lý gọi API nội bộ → 403) |
| Hình ảnh | Playwright screenshot | Bảng hàng (mỗi Lens), PropertyStatusStrip, PriceBreakdown, badge trạng thái (sáng/tối) |
| Tiêu chí lỗi (kế thừa ConBase) | | Fail khi có lỗi console, 5xx, hoặc tràn ngang trên mobile |

### 8.7. Ngân sách hiệu năng (đo trong CI bằng Lighthouse CI + `size-limit`)

| Chỉ số | Ngân sách |
|---|---|
| LCP (p75, Android tầm trung, 4G) | ≤ 2,5 s cho `/app/sale/*`, `/customer/*`, `/app/approvals`; ≤ 3,0 s cho màn hình desktop nặng |
| INP / CLS | ≤ 200 ms / ≤ 0,1 |
| JS khởi tạo (gzip) | Shell nội bộ ≤ 220 KB · đại lý ≤ 160 KB · khách hàng ≤ 140 KB; mỗi chunk route ≤ 150 KB; recharts, PDF viewer, SignalR tải lười |
| Bảng hàng 5.000 căn | API projection gọn (≈ 60 byte/căn, gzip ≤ 80 KB, ETag); render lần đầu ≤ 300 ms sau khi có dữ liệu; cuộn 60 fps (ảo hóa 2 chiều, ≤ 600 ô DOM cùng lúc); cập nhật realtime 1 ô không render lại cả lưới (memo theo ô, selector theo id); lọc client trên projection ≤ 50 ms |
| AI panel | Ký tự đầu tiên (TTFT) hiển thị ≤ 1,5 s sau gửi (phụ thuộc mô hình – đo riêng); panel mở ≤ 100 ms (chunk preload khi rảnh) |
| Font | Inter variable subset `vietnamese` + `latin`, `font-display: swap`, preload 1 tệp |

---

## 9. Việc mở / phụ thuộc
- Màu nhận diện và logo LandBase chính thức (hiện giữ bảng màu ConBase làm cơ sở).
- Danh mục `roleTemplate` cuối cùng phụ thuộc `05-AUTHORIZATION`; quy tắc gửi tin cho khách phụ thuộc BQ-31 (đồng ý dữ liệu).
- Chế độ `plot` của bảng hàng (đất nền) cần dữ liệu `GeoJson` – xác nhận nguồn bản vẽ với khối dự án.
- Thanh toán trực tuyến trong cổng khách hàng (cổng thanh toán) chưa nằm trong phạm vi E3.
