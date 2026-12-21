# 13 – Hệ biểu tượng LandCore (Icon system)

> Phạm vi: bộ icon thương hiệu ở `web/src/design-system/icons/` (113 icon, 12/2026). Tài liệu này là chuẩn đầy đủ; tóm tắt ở
> `docs/design/08-UI-UX-DESIGN-SYSTEM.md` §2.6. Token màu: `10-DESIGN-SYSTEM.md`; vị trí icon trong khung ứng dụng: `11-APP-SHELL.md`.
> Mọi icon là bản vẽ gốc của LandCore – không sao chép hình học của bộ icon hay nhãn hiệu bên thứ ba.

## 1. Lưới, nét, màu

| Hạng mục | Quy ước |
|---|---|
| Lưới | 24 × 24, `viewBox="0 0 24 24"`, vùng an toàn 2 px (nội dung trong khoảng 2–22). Test kiểm tra mọi toạ độ tuyệt đối nằm trong 0–24. |
| Nét | `strokeWidth` 1,75 (vẽ cho dải 1,5–2), `stroke-linecap` / `stroke-linejoin` tròn, `fill="none"`. Icon ≥ 40 px nên hạ còn 1,5. |
| Màu | Nét cơ sở luôn `currentColor` → đổi màu bằng class chữ ngữ nghĩa (`text-ink`, `text-ink-muted`, `text-primary`, `text-success`…), tự đúng ở light / dark và trên sidebar navy. **Không** viết mã hex trong component. |
| Hai tông | Dữ liệu mỗi icon có 3 lớp: `b` nét cơ sở, `a` nét nhấn, `f` hình nhấn tô đặc. `tone="mono"` (mặc định) vẽ tất cả bằng `currentColor`; `tone="brand"` tô `a` / `f` bằng vàng thương hiệu qua `--lc-icon-accent` (mặc định `rgb(var(--gold))`). `brand` chỉ dùng cho hero, empty state, onboarding, marketing – không dùng trong bảng / form. |
| DNA thương hiệu | Ô đất isometric (hình thoi 2 : 1) của logo: mặt đất chia lô (`LcOverview`, `LcParcel`), lớp xếp chồng (`LcLandBank`), khối isometric (`LcProject`, `LcAsset`), "lõi" hình thoi đặc (lỗ khoá của `LcUnitLock`, đồng xu đặt trên lô của `LcDeposit`, ô điều kiện của `LcRuleEngine`). |
| Kích thước dùng | Sidebar 18 px, top bar / menu 16 px, ô bảng hàng 12 px, tab bar mobile 20 px, hero 40–48 px. Vẽ đủ rõ ở 16 px (kiểm tra trên contact sheet 16 / 48 px trước khi thêm). |

## 2. API

```tsx
import { LcCertificate, LcDeposit } from '../design-system/icons';

<LcDeposit className="h-4 w-4 text-ink-muted" />            // trang trí: aria-hidden="true", focusable="false"
<LcCertificate title="Giấy chứng nhận" className="h-5 w-5" /> // đứng một mình: role="img", aria-label + <title>
<LcProject tone="brand" className="h-10 w-10" strokeWidth={1.5} />
```

- Props: mọi thuộc tính SVG + `size` (mặc định 24; class `h-*`/`w-*` ghi đè), `strokeWidth` (1,75), `tone` (`mono` | `brand`), `title`.
- Kiểu: `LcIcon` (forwardRef, có `iconName`). Khung (`Sidebar`, `MobileTabBar`, `Topbar`, `CommandPalette`) nhận `IconComponent` – cả icon LandCore lẫn lucide.
- Tree-shaking: mỗi icon là một named export `/*#__PURE__*/`. Chỉ `DesignSystemGallery` và test được `import *`.
- Nguồn duy nhất: `icons/paths.ts` (dữ liệu thuần, không React). Từ đó sinh component (`icons/index.tsx`) và sprite
  `public/brand/landcore-icons.svg` (`node --experimental-strip-types scripts/build-icon-sprite.ts`; id kebab, vd `#lc-unit-lock`).

## 3. Đặt tên

- Component `Lc` + PascalCase theo **nghĩa nghiệp vụ**, không theo hình: `LcDeposit` (đặt cọc), không phải `LcCoinOnTile`.
- Khoá dữ liệu trong `paths.ts` = camelCase (`unitLock`), sprite id = kebab (`lc-unit-lock`).
- Icon trạng thái mang tiền tố `Status` khi không có đối tượng nghiệp vụ riêng (`LcStatusAvailable`); trạng thái có đối tượng thì dùng đối tượng
  (`LOCKED` → `LcUnitLock`, `DEPOSITED` → `LcDeposit`).

## 4. Quy tắc sử dụng

- **LandCore** cho điều hướng & khung: mọi mục menu và nhóm menu (`shells/internal/navigation.ts`), icon module (`MODULE_ICONS` trong
  `platform/businessModel/navModules.ts`, hiện ở tab "Phân hệ" của trang Mô hình kinh doanh), icon chiều trạng thái và trạng thái bán hàng
  (`domain-ui/propertyStatus.ts`), cổng khách hàng / đại lý / nhà cung cấp, tiêu đề module, empty state, hero.
- **lucide-react** cho glyph thao tác chung trong trang: chevron, đóng (x), tìm kiếm, thêm, sửa, xoá, tải xuống, sắp xếp, lọc, mũi tên. Không trộn
  hai bộ trong cùng một nhóm nút.
- Mục menu mới **phải** có icon LandCore; thiếu thì thêm vào `paths.ts` (theo §1), export ở `index.tsx`, chạy lại script sprite.
- Icon không bao giờ là kênh duy nhất của thông tin: trạng thái luôn có nhãn / mã ngắn và màu token đi kèm.
- Không dùng quốc huy, con dấu nhà nước hay nhãn hiệu của tổ chức khác (vd `LcCertificate` chỉ là sổ có con dấu chung chung).

## 5. Ánh xạ nghiệp vụ

**Chiều trạng thái căn (`dimensionIcon`)**: SALES `LcPriceTag` · PAYMENT `LcPaymentPlan` · CONSTRUCTION `LcConstruction` · HANDOVER `LcHandover` ·
LEGAL `LcCertificate` · OCCUPANCY `LcHome` · WARRANTY `LcSecurity`.

**Trạng thái bán hàng (`defaults.SALES`)**: NOT_RELEASED `LcStatusUnreleased` · READY_FOR_SALE `LcStatusReady` · AVAILABLE `LcStatusAvailable` ·
LOCKED `LcUnitLock` · SUSPENDED `LcStatusPaused` · HOLD `LcHold` · BOOKED `LcBooking` · DEPOSITED `LcDeposit` · CONTRACT_SIGNED `LcContractSigned` ·
LIQUIDATING `LcContractEnd` · CANCELLED `LcStatusCancelled` · mã chưa biết `LcStatusUnknown`.

**Phân hệ (`MODULE_ICONS`)**: land `LcParcel` · investment `LcInvestment` · legal `LcCertificate` · project `LcProject` · property `LcInventory` ·
pricing `LcPriceTag` · marketing `LcCampaign` · crm `LcCustomers` · sales `LcTransaction` · agency `LcAgency` · contract `LcContract` ·
collection `LcPaymentPlan` · finance `LcCash` · accounting `LcLedger` · budget `LcBudget` · procurement `LcPurchase` · construction `LcConstruction` ·
handover `LcHandover` · customer-service `LcSupport` · asset `LcAsset` · hr `LcOrgChart` · documents `LcFolder` · workflow `LcApproval` ·
reporting `LcReport` · ai `LcAi` · admin `LcSettings` · gis `LcMap` · portals `LcUser`.

**Menu**: mỗi mục trong `navigation.ts` dùng một icon LandCore (vd thửa đất `LcParcel`, bảng hàng `LcInventory`, giữ chỗ `LcHold`, quy tắc nghiệp vụ
`LcRuleEngine`, quy trình phê duyệt `LcWorkflow`). Test `icons.test.tsx` bảo đảm mọi mục / nhóm menu, mọi phân hệ, mọi chiều và trạng thái bán hàng
đều dùng icon LandCore.

## 6. Danh mục đầy đủ (113)

★ = thêm ở đợt mở rộng 12/2026 (19 icon).

| Nhóm | Icon |
|---|---|
| 1 · Tổng quan, bản đồ, phê duyệt | `LcOverview`, `LcHome`, `LcMap`, `LcRegion`, `LcApproval`, `LcDelegate`, `LcProcess` |
| 2 · Đất đai | `LcParcel`, `LcLandBank`, `LcInvestment` |
| 3 · Pháp lý | `LcLegalDoc`, `LcSalesGate`, `LcLegalRisk`, `LcTree`, `LcCertificate` ★ (sổ đỏ / sổ hồng) |
| 4 · Dự án & sản phẩm | `LcProject` (tháp căn hộ trên lô), `LcInventory`, `LcUnits`, `LcUnitTypes`, `LcPriceTag`, `LcPolicy`, `LcPromotion`, `LcPaymentPlan` (lịch thanh toán / đợt), `LcVilla` ★, `LcTownhouse` ★, `LcShophouse` ★, `LcFloorPlan` ★, `LcUnitLock` ★ (khoá căn) |
| 5 · Khách hàng & giao dịch | `LcUser`, `LcLead`, `LcCustomers`, `LcDuplicate`, `LcHold`, `LcTransaction`, `LcFunnel`, `LcAgency` (đại lý / môi giới), `LcCampaign`, `LcCommission`, `LcBooking` ★, `LcDeposit` ★ |
| 6 · Hợp đồng & công nợ | `LcContract`, `LcContractTemplate`, `LcReceipt`, `LcReceivable`, `LcPayout`, `LcReminder`, `LcPenalty`, `LcSignAuthority`, `LcInvoice`, `LcPayable`, `LcContractSigned` ★, `LcContractEnd` ★ (thanh lý) |
| 7 · Bàn giao & CSKH | `LcKey`, `LcHandover` (nhà + chìa), `LcChecklist`, `LcSupport`, `LcChat` |
| 8 · Tài liệu & báo cáo | `LcFolder`, `LcReport`, `LcDashboard`, `LcTarget`, `LcFile` |
| 9 · AI | `LcAi`, `LcAssistant`, `LcAiChip` |
| 10 · Thi công & mua sắm | `LcConstruction`, `LcMilestone`, `LcContractorContract`, `LcPurchase`, `LcSupplier` |
| 11 · Tài chính & kế toán | `LcLedger`, `LcBalance`, `LcFlow`, `LcAutomation`, `LcCalculator`, `LcFormula`, `LcCash`, `LcRefund`, `LcPlanActual`, `LcWallet`, `LcBudget`, `LcAsset`, `LcPackage`, `LcDepreciation` |
| 12 · Quản trị | `LcSettings`, `LcSliders`, `LcCompany`, `LcUsers`, `LcRole`, `LcSecurity`, `LcAudit`, `LcOrgChart`, `LcCustomField`, `LcWorkflow` (quy trình phê duyệt), `LcModules`, `LcApi`, `LcRuleEngine` ★ |
| 13 · Vận hành tài sản | `LcLease` ★ (cho thuê), `LcMaintenance` ★ (bảo trì) |
| Trạng thái căn | `LcStatusUnreleased` ★, `LcStatusReady` ★, `LcStatusAvailable` ★, `LcStatusPaused` ★, `LcStatusCancelled` ★, `LcStatusUnknown` ★ |
| Khung ứng dụng | `LcBell`, `LcHelp`, `LcLogout`, `LcMenu`, `LcSun`, `LcMoon`, `LcRailCollapse`, `LcRailExpand` |

## 7. Xem & kiểm thử

- Showcase: `DesignSystemGallery` (`web/src/design-system/Gallery.tsx`), mục "Biểu tượng LandCore" – liệt kê tự động mọi export `Lc*` ở light và dark,
  kèm hàng hero `tone="brand"`. Không có route riêng.
- Test: `web/src/design-system/icons/icons.test.tsx` – mỗi icon render `<svg viewBox="0 0 24 24" stroke="currentColor" aria-hidden focusable="false">`;
  có `title` thì `role="img"` + tên truy cập; `tone="brand"` mới tô vàng; mọi toạ độ trong lưới; số component = số bản vẽ; danh sách icon miền
  bắt buộc có mặt; menu, phân hệ, chiều / trạng thái căn đều dùng icon LandCore.
- Tài sản thương hiệu (logo mark, `favicon.svg`, `apple-touch-icon.png`, `icon-192.png`, `icon-512.png`, `icon-maskable-512.png`,
  `manifest.webmanifest`) đã có từ đợt trước và không đổi trong đợt này.
