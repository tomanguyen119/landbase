# Ghi chú triển khai – đợt chuyển đổi giao diện LandCore (ADR-108..111)

> Trạng thái: **chưa deploy production**. Mọi bước dưới đây chỉ thực hiện sau khi được phê duyệt (xem mục 4).

## 1. Thay đổi gì khi cài bản này

| Thành phần | Thay đổi | Cần làm khi cài |
|---|---|---|
| Web (tệp tĩnh) | Toàn bộ giao diện mới, chunk có hash; thêm `theme-init.js` (chặn nháy nền sáng ở chế độ tối), worker bản đồ `.js` cùng nguồn | Chép thư mục build như mọi bản – không đổi cách cài |
| API | Duy nhất một sửa lỗi: `GET /fin/payment-requests` (thiếu khoảng trắng trong câu SQL, trước đây luôn trả 500). Không đổi hợp đồng API | Không |
| Cơ sở dữ liệu | **Không có migration mới** từ đợt giao diện | Không |
| CSP | **Không đổi** (bản đồ đóng gói cùng nguồn, không `blob:` / `unsafe-*`) | Chỉ khi cấu hình bản đồ nền ngoài: thêm máy chủ ô bản đồ vào `img-src` + `connect-src` |
| Permissions-Policy | `geolocation=()` → `geolocation=(self)` (nginx `headers-web.conf.template`, IIS `web.config`) để nút "Vị trí của tôi" trên bản đồ/di động hoạt động | **Chờ phê duyệt** (BQ-255). Nếu chưa duyệt: giữ `geolocation=()` – mọi tính năng khác vẫn chạy, nút định vị báo không có quyền |
| Bản đồ nền | Tùy chọn: `map-config.json` cạnh `index.html` (mẫu `map-config.example.json`); không có → nền trung tính | Xem `deploy/windows-iis/HUONG-DAN-CAI-DAT-WS2016-SQL2014.md` mục bản đồ nền |

## 2. Bộ nhớ đệm trình duyệt
- `index.html`, `theme-init.js`, `map-config.json`: không cache dài (đã cấu hình `no-cache` cho `index.html`; giữ như cũ).
- `assets/*` có hash: cache dài được. Sau khi cài, người dùng đang mở trang cũ có thể gặp lỗi tải chunk – route gốc có màn hình "Tải lại" (errorElement), bấm tải lại là xong.

## 3. Kiểm tra sau khi cài (smoke test)
1. Mở `/auth/login` sáng / tối – không lỗi CSP trong console.
2. Đăng nhập, mở `/app`, `/app/map` (bản đồ có chiều cao, bảng lớp hiện trạng thái rỗng CR-UI-001), `/app/admin`, `/app/notifications`.
3. Mở `/app/fin/payment-requests` (người có quyền `fin.payment.view`) – danh sách hiện, không còn hộp lỗi.
4. Điện thoại: thanh tab dưới, đổi giao diện tối; nếu đã duyệt geolocation – bấm "Vị trí của tôi", trình duyệt hỏi quyền.

## 4. Cần phê duyệt trước khi deploy production
- Deploy bản giao diện mới (thay đổi lớn về trải nghiệm – nên thông báo người dùng, kèm hướng dẫn `docs/user-guide`).
- Đổi Permissions-Policy cho phép định vị (BQ-255).
- Change Request backend chưa làm: CR-UI-001..004, 003b, 011, 013, 016, 017.

## 5. Quay lui
Chép lại thư mục web của bản trước (không có migration nên không cần quay lui CSDL). Sửa lỗi API payment-requests có thể giữ độc lập.
