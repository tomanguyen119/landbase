# 11 – Application Shell & Navigation (Agent 05, ADR-109)

Khung ứng dụng nội bộ `/app/*` của LandCore sau đợt chuyển đổi giao diện. Mã: `web/src/shells/internal/` (khung, menu, logic thuần) và
`web/src/design-system/shell/` (thành phần dùng lại).

## 1. Bố cục

```
┌──────────────┬──────────────────────────────────────────────────────────────┐
│ Logo         │ [Tìm chức năng, thao tác…  Ctrl K]   Hướng dẫn  AI  🔔  ☾  (●) │  ← thanh đầu trang kính mờ, sticky, 48 px
│ Không gian   ├──────────────────────────────────────────────────────────────┤
│ làm việc  ▾  │ Nhóm › Mục › Chi tiết                                         │  ← đường dẫn trang (tự sinh)
│ [Tìm…]       │ <PageHeader của trang>                                        │
│ Tổng quan ▾  │ nội dung (max 1600 px; hẹp 4xl cho đọc; bản đồ tràn màn hình)  │
│  • Trang chủ │                                                              │
│ Đất đai … ▸  │                                                              │
│ …            │                                                              │
│ ⇤ Thu gọn    │                                                              │
└──────────────┴──────────────────────────────────────────────────────────────┘
```

| Cỡ màn hình | Menu | Thanh dưới |
|---|---|---|
| ≥ 1024 px (máy tính) | Mở rộng 256 px (mặc định) hoặc cột biểu tượng 64 px theo lựa chọn đã lưu | – |
| 640–1023 px (máy tính bảng) | Cột biểu tượng mặc định; người dùng mở rộng được (lưu lại) | – |
| < 640 px (điện thoại) | Không có; **Menu** mở trang toàn màn hình | Tổng quan · Bản đồ* · Phê duyệt · Thông báo · Menu |

\* chỉ khi menu có `/app/map` và người dùng có quyền.

## 2. Kiến trúc thông tin (12 nhóm)

| Nhóm (khoá i18n) | Mục |
|---|---|
| Tổng quan (`nav.overview`) | Trang chủ, Hộp duyệt, Ủy quyền duyệt, *(Bản đồ – phân hệ GIS thêm)* |
| Đất đai & Quỹ đất (`nav.landGroup`) | Sổ thửa đất, Phương án đầu tư |
| Pháp lý (`nav.legalGroup`) | Giấy tờ pháp lý, Loại giấy tờ pháp lý, Cổng bán hàng |
| Dự án & Sản phẩm (`nav.projectProductGroup`) | Dự án, Bảng hàng, Danh sách sản phẩm, Loại sản phẩm, Bảng giá, Chính sách bán hàng, Khuyến mãi & mô phỏng, Phương thức thanh toán |
| Khách hàng & Giao dịch (`nav.customerDealGroup`) | Khách tiềm năng, Khách hàng, Nghi trùng, Giữ chỗ, Giao dịch, Chiến dịch marketing, Đại lý & HĐ phân phối, Hoa hồng đại lý |
| Hợp đồng & Công nợ (`nav.contractDebtGroup`) | Hợp đồng mua bán, Phiếu thu, Công nợ theo đợt, Nhắc hạn, Phạt chậm thanh toán, Mẫu hợp đồng, Thẩm quyền ký |
| Bàn giao & CSKH (`nav.handoverGroup`) | Kế hoạch bàn giao, Mẫu checklist, Yêu cầu & khiếu nại |
| Tài liệu & Báo cáo (`nav.docsReportsGroup`) | Tài liệu, Báo cáo tự thiết kế, Dashboard động, Kế hoạch chỉ tiêu |
| AI Intelligence (`nav.aiGroup`) | Trí tuệ nhân tạo (AI) – trang quản trị AI (quyền `ai.usage.view` / `ai.datapolicy.manage` / `ai.prompt.manage`) |
| Thi công & Mua sắm (`nav.procurementGroup`) | Mốc tiến độ thi công, Đề nghị & đơn mua, Nhà cung cấp |
| Tài chính & Kế toán (`nav.accountingGroup`) | Bút toán … Khấu hao (13 mục, không đổi) |
| Quản trị hệ thống (`nav.adminGroup`) | Người dùng … Khoá API đối tác (15 mục) |

Quy tắc: mục di chuyển giữa nhóm được, **không** đổi `to` / nhãn / quyền / xoá. Kiểm thử `navigation.test.ts` đóng băng 70 mục trước ADR-109.
Trợ lý AI dạng hội thoại không phải là trang: mở bằng nút **Trợ lý AI** hoặc Tìm nhanh → *Mở Trợ lý AI*.

## 3. Thành phần (`web/src/design-system/shell/`)

| Tệp | Xuất | Ghi chú |
|---|---|---|
| `Sidebar.tsx` | `SidebarFrame`, `SidebarSearch`, `SidebarNav`, `SidebarRail`, kiểu `SidebarGroup` | Nhận dữ liệu đã dịch + lọc; rail dùng bảng nổi `position: fixed` để không bị cắt khi cuộn |
| `Topbar.tsx` | `TopbarFrame`, `TopbarButton`, `TopbarSearchButton`, `UserMenu`, `topbarToolsCls` | `topbarToolsCls` đổi hover của các nút cũ (viết cho nền navy) |
| `Breadcrumb.tsx` | `Breadcrumb`, `Crumb` | `nav` + `ol`, bước cuối `aria-current="page"`, cuộn ngang thay vì làm rộng trang |
| `CommandPalette.tsx` | `CommandPalette`, `PaletteSection`, `PaletteEntry` | Có điều khiển (controlled); combobox + listbox, `aria-activedescendant` |
| `MobileTabBar.tsx` | `MobileTabBar`, `MobileTab` | Thẻ là liên kết, nút, hoặc ô tuỳ biến (chuông) |
| `useMediaQuery.ts` | `useMediaQuery`, `PHONE_QUERY`, `TABLET_QUERY` | Không có `matchMedia` (kiểm thử) → bố cục máy tính |

Logic thuần (`web/src/shells/internal/shellModel.ts`): `breadcrumbFor`, `findNavItem`, `contentWidth`, `mobileTabKeys`, `quickActionKeys`,
`storedRail` / `writeRail` (`landcore-sidebar-rail`).

## 4. Bàn phím & truy cập

| Thao tác | Phím |
|---|---|
| Bỏ qua tới nội dung | Tab đầu tiên → "Bỏ qua tới nội dung chính" |
| Tìm nhanh | Ctrl + K / ⌘ + K (bấm lại để đóng); ↑ ↓ chọn, Enter mở, Esc đóng; Tab không thoát khỏi hộp thoại |
| Nhóm menu | Enter / Space trên tên nhóm (`aria-expanded`) |
| Cột biểu tượng | Tab tới biểu tượng (hiện chú thích), Enter mở bảng nổi (focus mục đầu), Esc đóng và trả focus |
| Menu tài khoản | Enter / ↓ mở, ↑ ↓ di chuyển, Esc đóng và trả focus |
| Menu toàn màn hình (điện thoại) | Esc hoặc nút Đóng |
| Đổi trang | focus chuyển về `main` (trình đọc màn hình đọc trang mới) |

Chuyển động chỉ dùng `motion-safe:` (tôn trọng `prefers-reduced-motion`). Màu chỉ qua token ngữ nghĩa (`canvas`, `surface`, `surface-2`, `line`, `ink*`,
`primary*`); thiết kế cho bảng màu LandCore (nền #F5F6F8, bề mặt trắng, primary #2563EB) do nhóm design system đặt vào token.

## 5. Điểm nối với các nhóm khác

- **GIS**: thêm mục `{ to: '/app/map', … }` vào nhóm `nav.overview` (chú thích sẵn trong `navigation.ts`). Khung tự: hiện thẻ **Bản đồ** trên điện thoại,
  bỏ lề / đường dẫn cho `/app/map` (tràn màn hình). Đường dẫn trang của các trang con `/app/map/...` vẫn tràn màn hình.
- **Design system**: thay nút sáng / tối bằng ThemeMenu tại chỗ đánh dấu `ThemeMenu slot` trong `InternalShell.tsx`. Khi `NotificationBell`,
  `AssistantPanel`, `HelpLink`, `LegalEntitySwitcher` được làm lại theo nền sáng, xoá `topbarToolsCls`, `workspaceCls` và lớp bọc chuông.
- **Trang**: tiếp tục dùng `PageHeader` (tiêu đề, mô tả, nút chính); khung không lặp lại tiêu đề.

## 6. Kiểm thử

- `navigation.test.ts`: đóng băng 70 mục (đường dẫn, nhãn, quyền), không trùng đường dẫn, 12 nhóm có biểu tượng, lọc quyền, tìm không dấu.
- `shellModel.test.ts`: đường dẫn trang (mục, chi tiết, trang chi tiết ngoài đường dẫn, trang ngoài menu, mục thêm sau như bản đồ), độ rộng nội dung,
  thẻ điện thoại theo quyền, thao tác nhanh theo quyền, lưu lựa chọn thu gọn.
- `InternalShell.test.tsx`: landmark + skip link + `aria-current`, đường dẫn trang theo route, thu gọn / mở rộng và nhớ lựa chọn, rail mặc định trên
  máy tính bảng, Ctrl+K / ⌘+K mở, lọc không dấu, chỉ chức năng có quyền, Enter điều hướng, ↑ ↓, Esc, trạng thái rỗng, thanh dưới điện thoại theo quyền,
  menu toàn màn hình, menu tài khoản.

## 7. Còn mở

- Chưa có trang "Thông báo" riêng (chỉ có chuông) – nếu cần lịch sử thông báo đầy đủ trên điện thoại, cần màn hình mới (API `/me/notifications` đã có).
- Trang **Đổi mật khẩu** hiện câu "Bạn cần đổi mật khẩu trước khi tiếp tục" (viết cho đổi bắt buộc) cả khi mở tự nguyện từ menu tài khoản – không thuộc
  phạm vi khung; đề nghị trang đó ẩn câu khi không bắt buộc.
- Hồ sơ `/me` không có họ tên / email nên menu tài khoản chỉ hiện "Người dùng #id".
- Chưa chụp ảnh trước / sau (không chạy máy chủ trong môi trường này).
