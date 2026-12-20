# Chăm sóc khách hàng (ticket yêu cầu, khiếu nại)

Ghi nhận và xử lý yêu cầu, khiếu nại của khách theo hạn phản hồi / hạn xử lý (SLA). Hạn được tính **một lần lúc tạo ticket** theo quy tắc `CS_TICKET_SLA` và không đổi về sau.
Ticket chỉ **đóng khi khách đã xác nhận** kết quả; hệ thống không tự đóng. Khách cũng có thể gửi yêu cầu từ [Cổng khách hàng](27-cong-khach-hang.md).

## Ai sử dụng

| Việc | Quyền |
|---|---|
| Xem ticket (trong phạm vi dự án được giao) | `cs.ticket.view` |
| Ghi nhận yêu cầu / khiếu nại mới | `cs.ticket.create` |
| Nhận xử lý, phân công, trả lời, chuyển trạng thái, đóng, hủy | `cs.ticket.manage` (nhạy cảm) |

## Màn hình chính

| Màn hình | Đường dẫn |
|---|---|
| **Yêu cầu & khiếu nại (CSKH)** – danh sách ticket, lọc trạng thái, loại, **Chỉ quá hạn** | Bàn giao & CSKH → **Yêu cầu & khiếu nại (CSKH)** (`/app/tickets`) |
| Chi tiết ticket: **Thông tin**, **Nhật ký xử lý**, **Trao đổi**, **Đóng ticket (khách đã xác nhận)** | `/app/tickets/{id}` |

Trạng thái: Mới → Đã phân công → Đang xử lý ↔ Chờ khách → Đã giải quyết → Đã đóng; có thể Đã hủy. Ticket đã giải quyết có thể **Mở lại**.

## Các thao tác chính

### Ghi nhận yêu cầu
1. Mở **Yêu cầu & khiếu nại (CSKH)**, bấm **Ghi nhận yêu cầu**.
2. Tìm và chọn khách (tối thiểu 2 ký tự), chọn **Loại** (Hỏi thông tin, Thanh toán, Hợp đồng, Hồ sơ giấy tờ, Bàn giao, Bảo hành, Khiếu nại, Bảo trì, Khác), **Phân loại chi tiết** (nếu doanh nghiệp đã khai báo danh mục),
   **Ưu tiên**, **Kênh** (Hotline, Email, Zalo, Tại quầy…), **Căn / sản phẩm (nếu liên quan)** – gõ mã căn để tìm, **Tiêu đề**, **Nội dung**; lưu.
3. Hệ thống tính **Hạn phản hồi** và **Hạn xử lý** theo SLA.

### Xử lý ticket
1. Mở ticket, bấm **Nhận xử lý** (hoặc người quản lý phân công qua API – màn hình chỉ có nút tự nhận).
2. Bấm **Bắt đầu xử lý**. Cần hỏi thêm khách: **Chờ khách** và ghi nội dung đã hỏi / hẹn.
3. Ở **Trao đổi**: nhập nội dung; tích **Nội bộ** nếu chỉ nhân viên được thấy (không tích = gửi khách, khách thấy trên cổng); bấm **Thêm**.
   **Soạn trả lời** tạo bản nháp do AI gợi ý – kiểm tra trước khi gửi.
4. Có kết quả: **Đã giải quyết**, nhập kết quả gửi khách.
   Trên điện thoại, các nút thao tác ticket nằm trên thanh cố định ở cuối màn hình; nội dung cần nhập hiện trong hộp thoại.

### Đóng, mở lại, hủy
1. Khi khách xác nhận kết quả: nhập **Kênh khách xác nhận**, **Khách đánh giá**, **Ý kiến khách**, bấm **Đóng ticket**.
2. Khách chưa hài lòng: **Mở lại** với lý do (tối thiểu 5 ký tự); **Số lần mở lại** được đếm.
3. Ghi nhầm / trùng: **Hủy** với lý do.

## Phê duyệt và kiểm soát bốn mắt

Ticket không qua quy trình duyệt. Kiểm soát dựa trên: hạn SLA cố định lúc tạo; đóng chỉ khi đã giải quyết và có kênh khách xác nhận; mọi bước ghi **Nhật ký xử lý**.
Có thể đặt [quy tắc tự động hoá](23-tu-dong-hoa.md) khi có ticket mới hoặc ticket sắp quá hạn xử lý.

## Lỗi thường gặp

Các mã lỗi riêng của CSKH (CS_TICKET_NOT_OPEN, CS_TICKET_NOT_RESOLVED, CS_TICKET_CLOSED) chưa có bản dịch riêng; màn hình hiện nguyên thông báo của máy chủ.

| Mã lỗi | Thông báo trên màn hình | Cách xử lý |
|---|---|---|
| (CS_TICKET_NOT_OPEN) | Ticket đã giải quyết, đóng hoặc hủy. | Mở lại ticket nếu cần xử lý tiếp. |
| (CS_TICKET_NOT_RESOLVED) | Chỉ đóng ticket đã giải quyết, khi khách đã xác nhận. | Bấm **Đã giải quyết** trước. |
| (CS_TICKET_CLOSED) | Yêu cầu đã đóng; vui lòng tạo yêu cầu mới. | Khách gửi yêu cầu mới trên cổng. |
| `INVALID_TRANSITION` | Trạng thái hồ sơ không cho phép thao tác này. | Tải lại ticket. |
| `LEGAL_ENTITY_FORBIDDEN` | Pháp nhân không thuộc ngữ cảnh làm việc. | Chọn đúng pháp nhân / dự án. |
| `FORBIDDEN` | Bạn không có quyền thực hiện thao tác này. | Xin quyền `cs.ticket.manage`. |

## Thiết lập cần làm trước

1. Quy tắc `CS_TICKET_SLA` (hạn phản hồi / xử lý theo mức ưu tiên) – chưa duyệt thì ticket không có hạn.
2. Danh mục phân loại chi tiết ticket (xem [Danh mục](24-danh-muc-truong-tuy-chinh.md)), nếu dùng.
3. Phân quyền dự án cho nhân viên CSKH; mở tài khoản cổng khách hàng.

## Câu hỏi nghiệp vụ còn mở

- BQ-132 – thời hạn SLA theo mức ưu tiên / loại.
- BQ-133 – đóng ticket khi khách không phản hồi.
- BQ-134 – khiếu nại có yếu tố pháp lý.
