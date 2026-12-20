# Báo cáo tự thiết kế và dashboard động

Hai màn hình phân tích dữ liệu không cần lập trình:

- **Báo cáo tự thiết kế** (Report Studio): chọn bộ dữ liệu, chiều, chỉ số, điều kiện lọc → xem trước, lưu, xuất CSV / Excel, đặt lịch gửi email.
- **Dashboard động**: tự dựng lưới widget (biểu đồ, bảng, thẻ số) từ bộ dữ liệu hoặc báo cáo đã lưu; chia sẻ; đặt làm trang chủ.

Dữ liệu luôn tính theo quyền và phạm vi của **người xem**, kể cả khi báo cáo / dashboard do người khác tạo và chia sẻ.

## Ai sử dụng

| Việc | Quyền |
|---|---|
| Chạy truy vấn, xem báo cáo đã lưu / được chia sẻ, xem dashboard | `rpt.report.view` + quyền xem nguồn của từng bộ dữ liệu |
| Lưu, sửa, xóa báo cáo của mình | `rpt.report.manage` (chỉ người dùng thật) |
| Xuất CSV / Excel, đặt lịch gửi định kỳ | `rpt.report.export` (nhạy cảm, có ghi nhật ký) |

Các bộ dữ liệu: **Bảng hàng theo trạng thái**, **Sự kiện giao dịch bán hàng**, **Hợp đồng**, **Công nợ theo đợt thanh toán**,
**Tiền đã thu và phân bổ**, **Lead**, **Ticket chăm sóc khách hàng**, **Tuổi nợ phải thu**, **Đơn mua hàng và cam kết**,
**Ngân sách so với cam kết theo mã chi phí**, **Bàn giao căn**, **Chiến dịch marketing và phễu lead**, **Bán hàng qua đại lý**,
**Khuyến mãi đã áp dụng**, **Dòng hoa hồng đại lý**. Mỗi bộ cần quyền xem của module nguồn; không có quyền thì bộ đó không hiện.
Bộ dữ liệu không chứa tên, số điện thoại, email khách hàng.

## Màn hình chính

| Màn hình | Đường dẫn |
|---|---|
| **Báo cáo tự thiết kế** | Tài liệu & Báo cáo → **Báo cáo tự thiết kế** (`/app/report-studio`) |
| **Dashboard động** – danh sách (**Dashboard của tôi**, **Được chia sẻ**, **Mẫu dashboard**) | Tài liệu & Báo cáo → **Dashboard động** (`/app/dashboards`) |
| Một dashboard | `/app/dashboards/{id}` |
| **Nhóm tuổi nợ phải thu** (mốc ngày quá hạn) | Thẻ ở cuối màn hình Báo cáo tự thiết kế |

## Các thao tác chính

### Thiết kế và lưu một báo cáo
1. Mở **Báo cáo tự thiết kế**, phần **Thiết kế**, chọn **Bộ dữ liệu**.
2. Chọn **Chiều (nhóm theo)**; với cột ngày chọn **Gộp ngày theo** (ngày / tháng / quý…). Chọn **Chỉ số**.
3. Thêm **Điều kiện lọc** (**Cột lọc**, **Phép lọc**, **Giá trị lọc**; nhiều giá trị cách nhau dấu phẩy).
4. Tuỳ chọn: **Sắp xếp**, **Số dòng tối đa** (tối đa 5000), **Chỉ lấy top**, **Xoay cột theo** (pivot), **Chỉ số tính toán**
   (**Chỉ số thứ nhất**, **Phép tính**, **Chỉ số thứ hai hoặc hằng số**, **Định dạng**; chia cho 0 cho kết quả trống).
5. Bấm **Xem trước**; đổi **Kiểu biểu đồ** nếu cần.
6. Bấm **Lưu báo cáo**, nhập **Tên báo cáo**, **Mô tả**, **Chia sẻ** (**Riêng tôi** / **Chia sẻ**).

### Xuất dữ liệu
1. Mở báo cáo đã lưu trong **Báo cáo đã lưu**.
2. Bấm **Xuất CSV** hoặc **Xuất Excel**; tích **Xuất kèm mã** nếu cần cột mã để nhập vào phần mềm khác.

### Đặt lịch gửi báo cáo qua email
1. Trên báo cáo đã lưu, bấm **Lịch gửi**.
2. Chọn **Tần suất**, **Thứ** / **Ngày trong tháng**, **Giờ gửi** (giờ Việt Nam), **Định dạng tệp**, **Người nhận**; tích **Đang bật**; bấm **Lưu lịch**.
3. Bấm **Gửi ngay** để thử; xem **Nhật ký gửi** (gửi / bỏ qua / chưa gửi / lỗi kèm lý do).
4. Mỗi người nhận chỉ nhận số liệu trong quyền và phạm vi của chính họ; người không còn quyền bị bỏ qua.

### Tạo dashboard động
1. Mở **Dashboard động**, bấm **Tạo dashboard trống** hoặc **Tạo từ mẫu** (mẫu chỉ lấy widget phù hợp quyền của bạn).
2. Bấm **Sửa bố cục** → **Thêm widget**: nhập **Tiêu đề**, chọn **Nguồn dữ liệu** (**Bộ dữ liệu** hoặc **Báo cáo đã lưu**), **Chiều**, **Chỉ số**,
   **Điều kiện lọc của widget**, **Kiểu hiển thị**; tuỳ chọn **So với kỳ trước cùng độ dài**, **Tăng là** tốt / xấu. Bấm **Áp dụng**.
3. Kéo biểu tượng ⠿ để di chuyển, kéo góc phải dưới để đổi cỡ (bàn phím: mũi tên / Shift + mũi tên). Bấm **Lưu**.
4. **Thông tin & chia sẻ**: chia sẻ theo **Vai trò** hoặc **Phòng ban**.
5. Dùng **Bộ lọc dashboard** (**Thời gian**, **Dự án**, **Pháp nhân**) và **Tự làm mới** khi trình chiếu.

### Đặt nhóm tuổi nợ
1. Ở thẻ **Nhóm tuổi nợ phải thu**, nhập các mốc ngày quá hạn tăng dần (ví dụ 30, 60, 90, 180), bấm **Lưu**.

## Phê duyệt và kiểm soát bốn mắt

- Không có bước duyệt. Chỉ người tạo sửa / xóa báo cáo, dashboard của mình; người khác **Tạo bản sao**.
- Chia sẻ không mở rộng quyền: người được chia sẻ thấy bố cục, số liệu vẫn theo phạm vi của họ.
- Xuất tệp và lịch gửi đều ghi nhật ký.

## Lỗi thường gặp

| Mã lỗi | Thông báo trên màn hình | Cách xử lý |
|---|---|---|
| `RPT_REPORT_EXISTS` | Bạn đã có báo cáo cùng tên. | Đặt tên khác. |
| `RPT_REPORT_NOT_OWNER` | Chỉ người tạo báo cáo được sửa hoặc xóa báo cáo. | Lưu thành báo cáo mới của bạn. |
| `RPT_DASHBOARD_EXISTS` | Bạn đã có dashboard cùng tên. | Đặt tên khác. |
| `RPT_DASHBOARD_NOT_OWNER` | Chỉ người tạo dashboard được sửa hoặc xóa; bạn có thể tạo bản sao. | Bấm **Tạo bản sao**. |
| `RPT_TEMPLATE_NO_DATASET` | Bạn chưa có quyền xem nguồn dữ liệu nào của mẫu này. | Chọn mẫu khác hoặc xin quyền nguồn. |
| `RPT_CALC_OVERFLOW` | Chỉ số tính toán vượt giới hạn số – kiểm tra lại công thức. | Sửa chỉ số tính toán. |
| `RPT_SCHEDULE_REQUIRED` | Báo cáo chưa có lịch gửi. | Lưu lịch trước khi **Gửi ngay**. |

## Thiết lập cần làm trước

- Gán `rpt.report.view` (và `rpt.report.manage`, `rpt.report.export` cho người lập báo cáo) cùng quyền xem nguồn của từng module.
- Email gửi lịch báo cáo dùng cấu hình email của máy chủ (vận hành).
- Đặt **Nhóm tuổi nợ phải thu** nếu không dùng mốc mặc định.

## Câu hỏi nghiệp vụ còn mở

- BQ-167 – lead chưa gắn dự án có hiện cho người có phạm vi theo dự án.
- BQ-170 – dashboard chia sẻ cho mọi người có quyền hay cho người / nhóm cụ thể.
- BQ-171 – tuổi nợ tính từ ngày đến hạn hay sau ân hạn; định nghĩa nhóm tuổi nợ.
- BQ-178 – xuất CSV / XLSX theo nhãn danh mục hay mã.
