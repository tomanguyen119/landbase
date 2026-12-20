# 30 – Báo cáo kiểm thử QA giao diện (vòng cuối)

Agent 20 (QA) · 21/12/2026 · mã nguồn tại HEAD `45736af` (đã gộp ADR-108 design system, ADR-109 shell, ADR-110 GIS, ADR-111 module + hiệu năng,
gộp component) + bản sửa QA `1ab8588`. Kiểm thử chỉ đọc: không duyệt, không xóa, không ghi nhận dữ liệu nghiệp vụ nào qua giao diện; hộp thoại xác nhận
được mở rồi bấm Hủy / Esc.

## 1. Môi trường

| Thành phần | Cấu hình |
|---|---|
| API | `LandBase.Api` build Release từ worktree, `ASPNETCORE_ENVIRONMENT=Development`, cổng 5140 |
| CSDL | SQL Server trong container `lb-sql`, CSDL `LandBase_qa`. CSDL QA của vòng trước đã không còn, nên được dựng lại bằng `LandBase.Migrator` (61 migration), `--bootstrap` (tenant DEMO + `admin`), `--add-admin` (`admin2`) |
| Dữ liệu thử | Tạo qua API: 1 pháp nhân, 2 dự án, 1 tòa, 40 căn, 3 thửa đất. Vai trò `QA_FULL3` gồm toàn bộ quyền không thuộc nhóm "trọng yếu" (169/234), do `admin2` gán cho `admin`. Quyền trọng yếu cần workflow duyệt hai người chưa cấu hình (`WF_NOT_CONFIGURED`). Thành viên pháp nhân của hai tài khoản quản trị được thêm trực tiếp bằng SQL (chỉ trên CSDL thử). Không tạo được khách hàng: thiếu quy tắc `CRM_CONSENT_PURPOSES` (`RULE_NOT_CONFIGURED`) |
| Web | `vite build` (bản production) phục vụ bằng máy chủ tĩnh nhỏ, gắn **đúng header CSP production** lấy từ `deploy/nginx/templates/snippets/headers-web.conf.template` (giống `deploy/windows-iis/web.config`), proxy `/api` sang 5140 |
| Trình duyệt | Chromium headless (Playwright), WebGL qua SwiftShader, locale `vi-VN`, múi giờ Asia/Ho_Chi_Minh |
| Khung nhìn | 1440×900 (sáng + tối), 390×844 điện thoại (sáng + tối, touch) |

Cách đo tự động trên mỗi trang: lỗi console, `pageerror`, vi phạm CSP (sự kiện `securitypolicyviolation`), request lỗi ≥ 400, hộp thoại gốc của
trình duyệt (`dialog` event), tràn ngang (`scrollWidth > innerWidth`), độ tương phản chữ (tính WCAG trên màu thực tế của từng nút chữ hiển thị và nền
đã trộn alpha), chuỗi giống khóa i18n chưa dịch (đối chiếu với namespace trong `vi.json`). Ảnh chụp được xem lại bằng mắt.

## 2. Phạm vi đã kiểm thử

1. **Toàn bộ 72 mục menu** trong `navigation.ts` + 4 trang ngoài menu (`/app/admin/security`, `/app/notifications`, `/app/help`, `/app/security`) ở 1440 px
   sáng và tối (76 × 2 trang).
2. **Điện thoại 390 px** (sáng + tối): trang chủ, bản đồ (+ bảng lớp), hộp duyệt, thông báo (+ bảng chuông), khách hàng, chi tiết dự án, kế hoạch bàn
   giao, trang chủ quản trị, người dùng, công nợ phải trả, bảng menu.
3. **Trang mới**: `/app/admin`, `/app/admin/security`, `/app/notifications` – breadcrumb, mục menu đang chọn, liên kết hướng dẫn.
4. **GIS `/app/map`**: chiều cao canvas, trạng thái rỗng trung thực của bảng lớp, tìm thửa, đi tới tọa độ, đo khoảng cách, đo diện tích, chuyển giao
   diện, bố cục điện thoại.
5. **Giao diện**: sáng / tối / theo hệ thống; không nháy sáng khi tải lại ở chế độ tối; đổi theo hệ thống khi đang mở.
6. **Bàn phím**: bảng lệnh Ctrl K, vòng focus khi Tab, bẫy focus trong một hộp thoại (hộp "Đặt lại mật khẩu" của `admin2` – mở rồi Hủy/Esc).
7. Trang ngoài đăng nhập: đăng nhập sáng/tối/điện thoại, quên mật khẩu, chuyển hướng khi chưa đăng nhập, 404.

## 3. Kết quả theo hạng mục

| Hạng mục | Kết quả | Ghi chú |
|---|---|---|
| 76 trang × sáng/tối – console, CSP | **Đạt** | 0 vi phạm CSP, 0 `pageerror`, 0 hộp thoại gốc trình duyệt |
| 76 trang – request lỗi | **Đạt có ngoại lệ** | `/app/fin/payment-requests`: API trả 500 (lỗi máy chủ, xem P1-01); giao diện hiện hộp lỗi có mã truy vết. `/app/admin/api-keys`, `/app/admin/security`: 403 `STEP_UP_REQUIRED` – đúng thiết kế, hiện hộp "Xác thực lại" |
| Tràn ngang | **Đạt** | 0 trang tràn ở 1440 và 390 px (bảng rộng cuộn trong thẻ) |
| Tương phản AA | **Đạt sau sửa** | Trước sửa: ô tìm kiếm trên thanh trên 4,03:1, chú thích trang chủ 4,16:1, "Powered by" trang đăng nhập điện thoại 4,16:1. Sau sửa: 0 vi phạm ở cả hai chế độ |
| Khóa i18n chưa dịch | **Đạt** | Không có. Mã quyền (`land.parcel.view`) ở trang Vai trò và tên thực thể (`land.Parcel`, `core.AppUser`) ở Nhật ký là dữ liệu kỹ thuật có chủ đích, không phải khóa dịch (xem P3-03) |
| window.confirm / prompt | **Đạt** | Không còn lời gọi trong màn hình; 0 hộp thoại gốc khi chạy. Chỉ còn phương án dự phòng trong `ConfirmProvider` khi không có provider (P3-05) |
| `/app/admin` | **Đạt sau sửa** | Breadcrumb trước sửa "Quản trị hệ thống › Quản trị hệ thống" (P3-01, đã sửa). Menu "Quản trị hệ thống" được chọn; liên kết Hướng dẫn → `25-quan-tri-he-thong` |
| `/app/admin/security` | **Đạt** | Breadcrumb "Quản trị hệ thống › Trung tâm bảo mật" (nút đầu là liên kết). Hướng dẫn → `25-quan-tri-he-thong`. Mở trang bật ngay hộp xác thực lại (P3-02); Hủy → thẻ khóa API ghi "Không tải được" (trung thực) |
| `/app/notifications` | **Đạt** | Tiêu đề, bộ lọc Tất cả / Chưa đọc, trạng thái rỗng; hướng dẫn → `01-chuc-nang-chung`. Trang ngoài menu nên chỉ có một bước breadcrumb và shell ẩn breadcrumb một bước (giống Trợ giúp, Bảo mật) |
| GIS – canvas | **Đạt** | 1440 px: vùng bản đồ 896×711 CSS px; 390 px: 390×501. Canvas WebGL được tạo |
| GIS – bảng lớp | **Đạt** | "Chưa có dữ liệu không gian" + dẫn CR-UI-001; bản đồ nền: "Chưa cấu hình… map-config.json", dải báo "nền trung tính". Không có dữ liệu mẫu |
| GIS – tìm thửa / tọa độ | **Đạt** | Enter với "TD-01" → 2 thửa trong sổ; "10.8503, 106.7719" → đi tới, thanh trạng thái hiện `10,850300 · 10°51'1,1"N` |
| GIS – đo | **Đạt** | Khoảng cách: 2 đoạn hiển thị chiều dài; diện tích: 15,3023 ha / 153.023 m² kèm lời miễn trừ WGS 84 |
| GIS – chuyển giao diện | **Đạt sau sửa** | Trước sửa: đổi sang Tối khi đang mở bản đồ, nền bản đồ vẫn màu sáng (P2-01). Sau sửa: nền đổi `rgb(238,240,243)` ↔ `rgb(31,37,46)` |
| GIS – điện thoại | **Đạt** | Thanh công cụ gọn, bảng lớp mở thành ngăn, thanh trạng thái xuống hai dòng, không tràn |
| Giao diện tối không nháy | **Đạt** | Lưu "Tối", tải lại: lớp `dark` có trên `<html>` ngay từ `readyState=interactive` (theme-init.js chạy trước React, hợp lệ với CSP) |
| Theo hệ thống | **Đạt** | Hệ thống tối → tối; đổi media sang sáng khi đang mở → chuyển sáng ngay |
| Bảng lệnh Ctrl K | **Đạt** | Mở, focus vào ô nhập; "khach hang" (không dấu) ra Khách hàng, Nghi trùng…; ↓ chọn; Esc đóng |
| Vòng focus | **Đạt** | 8 điểm Tab đầu (liên kết bỏ qua, logo, chọn pháp nhân, tìm menu, nhóm, mục menu) đều có vòng focus nhìn thấy |
| Bẫy focus hộp thoại | **Đạt** | Tab / Shift+Tab chỉ đi vòng trong hộp (ô nhập → Hủy → Đóng); Esc đóng và trả focus về nút "Đặt lại mật khẩu". Không gửi gì |
| Thanh tab điện thoại | **Đạt sau sửa** | Nhãn "Thông báo" thấp hơn các tab khác ~6 px (P3-04, đã sửa); bảng chuông mở phía trên thanh tab, rộng toàn màn hình |
| Trang đăng nhập / quên mật khẩu / 404 / chưa đăng nhập | **Đạt** | Sau sửa tương phản dòng "Powered by" |

## 4. Vấn đề theo mức độ

| Mã | Mức | Mô tả | Trạng thái |
|---|---|---|---|
| P1-01 | P1 | `GET /api/v1/fin/payment-requests` luôn trả 500 (`Incorrect syntax near '.'`): trong `Payments.cs` `ListAsync` chuỗi SELECT kết thúc bằng `r.CreatedAt` được nối thẳng với `FROM …` (raw string không có xuống dòng cuối) → `r.CreatedAtFROM`. Màn hình Đề nghị thanh toán không bao giờ hiện danh sách. Lỗi máy chủ – ngoài phạm vi frontend | **Đã sửa** khi tích hợp: thêm khoảng trắng trước `FROM` (không đổi hợp đồng API); test tích hợp `Payables_are_paid…` gọi danh sách – trả 500 khi chưa sửa, đạt sau khi sửa |
| P2-01 | P2 | Đổi sáng/tối khi đang ở bản đồ: nền MapLibre giữ màu chế độ cũ. Nguyên nhân: lớp `dark` được gắn trong `useEffect` của gốc ứng dụng, chạy **sau** effect của `MapCanvas` (effect con chạy trước) nên bản đồ đọc biến CSS cũ | **Đã sửa** – `main.tsx` dùng `useLayoutEffect` |
| P2-02 | P2 | Tương phản dưới AA: `text-ink-subtle` (#717782) trên canvas (4,16:1) và surface-2 (4,03:1) – ô tìm kiếm thanh trên (mọi trang), chú thích trang chủ, "Powered by" đăng nhập điện thoại | **Đã sửa** – đổi sang `text-ink-muted` ở 4 chỗ. Token `ink-subtle` chỉ được kiểm AA trên `surface`; xem đề xuất P3-06 |
| P3-01 | P3 | Breadcrumb lặp "Quản trị hệ thống › Quản trị hệ thống" ở `/app/admin` và `/app/admin/security` (nhóm và mục trang chủ quản trị cùng tên) | **Đã sửa** – `breadcrumbFor` bỏ bước nhóm khi trùng nhãn mục; thêm test |
| P3-02 | P3 | Mở Trung tâm bảo mật bật ngay hộp "Xác thực lại" vì thẻ khóa API gọi `/core/api-clients` (cần step-up). Trang tổng quan nên chỉ hỏi khi người dùng chủ động mở thẻ khóa API | Mở (thay đổi hành vi, cần quyết định UX) |
| P3-03 | P3 | Nhật ký hoạt động / Trung tâm bảo mật hiển thị tên thực thể kỹ thuật (`core.AppUser #1`, `land.Parcel`) thay vì tên tiếng Việt | Mở (cần bảng ánh xạ tên thực thể) |
| P3-04 | P3 | Thanh tab điện thoại: nhãn "Thông báo" lệch xuống do padding của nút chuông | **Đã sửa** |
| P3-05 | P3 | `ConfirmProvider` có phương án dự phòng `window.confirm/prompt` khi component nằm ngoài provider. Ứng dụng luôn bọc provider ở gốc nên không gặp khi chạy | Ghi nhận |
| P3-06 | P3 | Token `ink-subtle` không đạt 4,5:1 trên `canvas`/`surface-2`; `tokens.test.ts` chỉ kiểm cặp `ink-subtle`/`surface`. Đề xuất: hoặc chỉ dùng trên surface, hoặc chỉnh độ sáng (#6B717C đạt trên canvas) và thêm cặp vào test | Mở (quyết định design system) |
| P3-07 | P3 | Thanh bên: mục đang chọn ở cuối nhóm dài (vd. Tài chính › Đề nghị thanh toán) không tự cuộn vào tầm nhìn | Mở |
| P3-08 | P3 | Tab "Thông báo" trên điện thoại không có trạng thái đang chọn khi ở `/app/notifications` (tab là nút mở bảng chuông, không phải liên kết) | Mở |
| P3-09 | P3 | Ở 1440 px khi mở cả bảng lớp và bảng đo, vùng bản đồ chỉ còn 512 px rộng | Ghi nhận |
| P3-10 | P3 | API (chỉ gặp khi tạo dữ liệu thử): `POST /core/roles` với mã quyền `null` trả 500 (`ArgumentNullException`) thay vì 400 | Mở – lỗi API |

Không phát hiện: vi phạm CSP, lỗi JavaScript, khóa i18n chưa dịch, tràn ngang, hộp thoại gốc trình duyệt.

## 5. Chưa kiểm chứng được ở môi trường này

- **Điện thoại thật** (iOS Safari, Android Chrome): chỉ giả lập 390 px + touch trong Chromium; chưa kiểm safe-area, bàn phím ảo, cuộn quán tính.
- **IIS thật / nginx thật**: CSP được tái tạo trong máy chủ thử từ cùng chuỗi header; chưa chạy qua IIS (rewrite, nén, cache, HTTPS + `upgrade-insecure-requests`).
- **MapLibre với dữ liệu không gian thật**: máy chủ chưa có API dữ liệu không gian (CR-UI-001) nên không có lớp nào để vẽ; WebGL chạy bằng SwiftShader (phần mềm), chưa đo hiệu năng GPU thật.
- **Bản đồ nền thật**: chưa có `map-config.json`; chỉ kiểm nền trung tính.
- **Cổng khách hàng / đại lý / nhà cung cấp**: không có tài khoản cổng; không tạo được khách hàng vì thiếu quy tắc `CRM_CONSENT_PURPOSES`.
- **Trang bàn giao trên điện thoại** (`/app/handover-items/:id`): không có kế hoạch/căn bàn giao trong CSDL thử; chỉ kiểm danh sách kế hoạch bàn giao ở 390 px.
- **Màn hình cần quyền trọng yếu** (vd. khóa API khi đã xác thực lại, các thao tác cần workflow duyệt): vai trò thử không gồm 65 quyền trọng yếu.
- Luồng ghi dữ liệu (duyệt, ghi nhận, xóa): cố ý không thực hiện (QA chỉ đọc).

## 6. Kiểm thử đơn vị và build (thư mục `web/`)

| Lệnh | Kết quả |
|---|---|
| `npx tsc -b` | Đạt, 0 lỗi |
| `npx vitest run` | **144 tệp, 1280 test – tất cả đạt** (1279 trước vòng này + 1 test breadcrumb mới) |
| `npx vite build` | Đạt |

## 7. Ảnh chụp

Thư mục `scratchpad/ui-final/` (không commit): ảnh "sau" độ phân giải ×2 cùng tên với `ui-before/` (`01-login-light-1440` … `07-not-found`) và với
vòng QA trước `ui-after-wave1/` (`02-home`, `05-palette-search`, `10-map` … `10j-map-dark`, `11-theme-dark-home`, `11j-theme-system-dark`,
`16-skip-link-focus`, `21-m-home` … `28-m-menu-sheet`); ảnh mới `17-dialog-focus-trap`, `31…36-m-*` (kèm bản `-dark`), `32b-m-bell-panel`,
`50-admin-home`, `51-admin-security`, `51a-admin-security-stepup`, `52-notifications`; `crawl/` chứa 152 ảnh 1440 px (sáng/tối) của mọi trang menu.
