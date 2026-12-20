# Bảng điều hành

Trang chủ của ứng dụng nội bộ (`/app`, menu Tổng quan → **Trang chủ**) có tiêu đề **Tổng quan điều hành** và gồm các phần sau, mỗi phần chỉ
hiện khi bạn có quyền xem nguồn dữ liệu của nó (không có quyền thì phần đó bị ẩn, không hiện số 0):

1. **Chỉ số chính** – hàng thẻ đầu trang: Doanh số ký (trước VAT), Tiền thực thu (theo HĐ), Nợ quá hạn, Sản phẩm đang mở bán còn trống (kỳ mặc định:
   từ đầu tháng đến hôm nay), cùng **Số thửa đất**, **Tổng diện tích quỹ đất** (ha, tính từ diện tích đã nhập trong sổ thửa đất) và
   **Giá trị quỹ đất** – thẻ này ghi "Chưa có dữ liệu" vì sổ thửa đất chưa lưu giá trị / định giá (đề xuất nâng cấp CR-UI-017). Các thẻ không có
   mũi tên tăng/giảm vì máy chủ chưa trả số kỳ trước.
2. **Dòng tiền dự kiến 6 tháng tới** – thu dự kiến và chi đã cam kết theo tháng (như màn hình **Dòng tiền dự kiến**), có nút xem dạng bảng.
3. **Chờ tôi duyệt** – năm việc đầu trong hộp thư duyệt, tổng số việc, nhãn **Quá hạn**; bấm để mở hộp thư duyệt.
4. **Thông báo chưa đọc** – các thông báo chưa đọc của chuông thông báo (đánh dấu đã đọc trong chuông).
5. **Quỹ đất** – diện tích theo tình trạng pháp lý và theo tỉnh / thành phố, cộng từ sổ thửa đất (`land.parcel.view`).
6. **Dự án** – số dự án theo trạng thái (`prj.project.view`; tính trên tối đa 200 dự án đầu, màn hình ghi rõ khi danh sách dài hơn).
7. **Dashboard trang chủ** – dashboard động mà bạn chọn **Đặt làm trang chủ** (xem [Báo cáo tự thiết kế và dashboard động](21-bao-cao-bi.md)).
8. **Bảng điều hành** – toàn bộ chỉ số (KPI) chuẩn theo từ điển chỉ số, lọc theo dự án và kỳ.
9. Chân trang: "Các module đã triển khai hiện trên menu theo quyền của bạn" và loại tài khoản bạn đang đăng nhập.

## Ai sử dụng

| Vai trò | Quyền | Thấy gì |
|---|---|---|
| Ban điều hành, giám đốc kinh doanh, kế toán trưởng | `rpt.dashboard.view` | **Bảng điều hành** với các chỉ số mà họ có quyền xem nguồn dữ liệu |
| Người dùng có quyền báo cáo | `rpt.report.view` | Dashboard đã đặt làm trang chủ |
| Lọc theo dự án | `prj.project.view` | Ô **Dự án** trong bảng điều hành; phần **Dự án** theo trạng thái |
| Người xem sổ thửa đất | `land.parcel.view` | Thẻ **Số thửa đất**, **Tổng diện tích quỹ đất** và phần **Quỹ đất** |
| Mọi người dùng nội bộ | – | **Chờ tôi duyệt**, **Thông báo chưa đọc** |

Mỗi chỉ số cần **thêm** quyền xem nguồn dữ liệu của nó (ví dụ chỉ số thu tiền cần quyền xem công nợ). Chỉ số không đủ quyền bị ẩn và
màn hình báo "{{count}} chỉ số bị ẩn vì bạn không có quyền xem nguồn dữ liệu".

## Màn hình chính

| Màn hình | Đường dẫn | Ghi chú |
|---|---|---|
| Trang chủ / **Bảng điều hành** | Tổng quan → **Trang chủ** (`/app`) | Ô **Dự án** (mặc định **Tất cả dự án được phép xem**), **Từ ngày**, **Đến ngày** |
| Dashboard trang chủ | Cùng trang, nút **Mở dashboard** | Nguồn: dashboard động |

Các chỉ số của bảng điều hành (mã chỉ số theo từ điển 07-METRIC-DICTIONARY):

| Nhóm | Chỉ số |
|---|---|
| Kho hàng | Tổng số sản phẩm; Sản phẩm đang mở bán còn trống; Sản phẩm đang giao dịch chưa ký; Sản phẩm đã ký HĐ (lũy kế); Sản phẩm đã bán đang quá hạn thanh toán |
| Bán hàng | Lượt giữ chỗ; Giao dịch đặt cọc; Tỷ lệ giữ chỗ → cọc; Giao dịch hủy / chấm dứt; Số sản phẩm bán (ký HĐ); Doanh số ký (trước VAT); HĐ chờ ký |
| CRM | Lead mới; Lead chưa liên hệ |
| Thu tiền | Tiền thực thu (theo HĐ); Tổng tiền đã thu & phân bổ; Phải thu đến hạn (dư nợ); Nợ quá hạn; Tỷ lệ quá hạn |
| Bàn giao | Sản phẩm đến hạn bàn giao; Sản phẩm đã bàn giao; Lỗi bàn giao đang mở |

## Các thao tác chính

### Xem chỉ số của một dự án trong kỳ
1. Mở **Trang chủ**.
2. Chọn **Dự án** (hoặc để **Tất cả dự án được phép xem**).
3. Chọn **Từ ngày**, **Đến ngày**. Mặc định là từ đầu tháng đến hôm nay; số dư (công nợ, tồn kho) tính tại ngày cuối kỳ.
4. Đọc dòng "Kỳ … → … · số dư tại …" để biết số liệu tính cho kỳ nào.

### Đổi dashboard hiển thị ở trang chủ
1. Mở Tài liệu & Báo cáo → **Dashboard động**, chọn dashboard.
2. Bấm **Đặt làm trang chủ**. Muốn bỏ, bấm **Bỏ khỏi trang chủ**.

### Xem theo pháp nhân hoặc toàn tập đoàn
1. Chọn pháp nhân ở ô **Không gian làm việc** (đầu menu bên trái).
2. Chọn **Toàn tập đoàn** để xem gộp (cần quyền xem gộp nhiều pháp nhân).

### Lập kế hoạch chỉ tiêu và so với thực tế
1. Mở **Kế hoạch chỉ tiêu** (`/app/targets`, quyền `rpt.target.view`; lập cần `rpt.target.manage`, duyệt cần `rpt.target.approve`).
2. Tạo kế hoạch theo mã, thêm dòng: chỉ số trong từ điển, phạm vi (pháp nhân / dự án / phòng ban / đại lý), kỳ (tháng / quý / năm), giá trị mục tiêu; hoặc nhập từ Excel/CSV (dự án theo mã).
3. Trình duyệt; người lập không tự duyệt. Duyệt phiên bản mới thì phiên bản cũ thành **Đã thay thế**; kế hoạch đã duyệt chỉ sửa bằng phiên bản mới.
4. Bảng điều hành, widget KPI và Report Studio hiện **mục tiêu, thực tế, % đạt, chênh lệch**; kỳ chưa hết không chia theo ngày. Chỉ tiêu theo phòng ban / đại lý lưu được nhưng chưa so sánh.

## Phê duyệt và kiểm soát bốn mắt

Bảng điều hành chỉ đọc: không có thao tác duyệt. Số liệu luôn tính theo quyền và phạm vi dự án của người xem; người xem không thấy
số liệu của dự án / pháp nhân ngoài phạm vi.

## Lỗi thường gặp

| Mã lỗi | Thông báo trên màn hình | Cách xử lý |
|---|---|---|
| `FORBIDDEN` | Bạn không có quyền thực hiện thao tác này. | Đề nghị quản trị gán vai trò có `rpt.dashboard.view`. |
| `LEGAL_ENTITY_FORBIDDEN` | Pháp nhân không thuộc ngữ cảnh làm việc. | Chọn pháp nhân bạn được gán. |
| `NETWORK` | Không kết nối được máy chủ. | Kiểm tra mạng, bấm **Thử lại**. |

Khi không có chỉ số nào: "Bạn chưa có quyền xem nguồn dữ liệu của chỉ số nào." – cần quyền xem nguồn (giao dịch, công nợ, lead…).
| `RPT_TARGET_OVERLAP` | Chỉ tiêu trùng kỳ / phạm vi với một kế hoạch đã duyệt khác. | Sửa kỳ / phạm vi hoặc dùng phiên bản mới của cùng kế hoạch. |
| `RPT_TARGET_LOCKED` | Chỉ sửa kế hoạch nháp; kế hoạch đã duyệt sửa bằng phiên bản mới. | Tạo phiên bản mới. |

## Thiết lập cần làm trước

- Gán vai trò có `rpt.dashboard.view` và quyền xem nguồn dữ liệu cho người xem.
- Gán người dùng vào dự án (thành viên dự án) nếu vai trò giới hạn theo dự án được giao.
- Tạo dashboard động mẫu cho ban điều hành và chia sẻ cho vai trò / phòng ban (xem [21-bao-cao-bi.md](21-bao-cao-bi.md)).
- Chưa có màn hình nhập **kế hoạch / chỉ tiêu** để so sánh "so với kế hoạch" (đang làm ở ADR-102).
- **Giá trị quỹ đất** chưa có nguồn dữ liệu (CR-UI-017): trang chủ chỉ hiện thông báo "Chưa có dữ liệu", không ước tính.

## Câu hỏi nghiệp vụ còn mở

- BQ-126 – "Doanh số" lấy giá trị HĐ ký trước VAT sau chiết khấu (đang dùng) hay giá trị khác.
- BQ-127 – "Tiền thực thu" theo ngày tiền về hay ngày xác nhận phiếu thu.
- BQ-128 – ngưỡng cảnh báo đỏ / vàng cho tỷ lệ quá hạn, tồn kho, giữ chỗ → cọc.
