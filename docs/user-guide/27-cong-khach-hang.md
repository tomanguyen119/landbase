# Cổng khách hàng

Cổng web dành cho khách mua (`/portal`). Khách chỉ xem dữ liệu **của chính mình**: căn hộ / giao dịch, lịch thanh toán, các khoản đã thanh toán (chỉ khoản chủ đầu tư đã xác nhận),
thông báo phạt chậm thanh toán đã phát hành, bàn giao, và gửi **yêu cầu hỗ trợ**. Khách **không** tự đăng ký tài khoản; nhân viên mở tài khoản cho khách.

## Ai sử dụng

| Người dùng | Quyền / điều kiện |
|---|---|
| Khách hàng (người mua, đồng sở hữu, người đại diện, người được ủy quyền, người bảo lãnh) | tài khoản cổng loại khách hàng, gắn với hồ sơ khách trong CRM |
| Nhân viên mở tài khoản cổng cho khách | `core.user.manage` (trọng yếu, xác thực lại) |
| Nhân viên CSKH trả lời yêu cầu | `cs.ticket.manage` (xem [Chăm sóc khách hàng](14-cham-soc-khach-hang.md)) |

## Màn hình chính

| Màn hình | Đường dẫn |
|---|---|
| **Tài sản của tôi** – **Căn hộ / giao dịch**, **Lịch thanh toán**, **Khoản đã thanh toán**, **Thông báo phạt chậm thanh toán**, **Bàn giao** | `/portal` |
| **Yêu cầu hỗ trợ** – danh sách, **Gửi yêu cầu mới** | `/portal/tickets` |
| Chi tiết yêu cầu: **Kết quả giải quyết**, **Nhật ký xử lý**, **Gửi tin nhắn** | `/portal/tickets/{id}` |
| **Bảo mật tài khoản** – đổi mật khẩu, xác thực hai bước | `/portal/security` |
| **Hướng dẫn** | `/portal/help` |

## Các thao tác chính

> Trên điện thoại, menu của cổng là thanh thẻ cố định ở cuối màn hình (**Tài sản của tôi**, **Yêu cầu hỗ trợ**, **Bảo mật tài khoản**); trên máy tính menu nằm ở thanh trên cùng.


### Mở tài khoản cổng cho khách (nhân viên)
1. Mở hồ sơ khách (Khách hàng & Giao dịch → **Khách hàng** → chi tiết), khách phải đang hoạt động.
2. Bấm **Mở tài khoản cổng**: tên đăng nhập, Email, **Họ tên hiển thị**, **Mật khẩu ban đầu**; bấm **Tạo tài khoản** (xác thực lại).
3. Gửi tên đăng nhập và mật khẩu ban đầu cho khách qua kênh an toàn. Khách phải đổi mật khẩu ở lần đăng nhập đầu.

### Đăng nhập lần đầu
1. Khách đăng nhập bằng tên đăng nhập và mật khẩu ban đầu, hệ thống yêu cầu **Đổi mật khẩu**.
2. Nên bật xác thực hai bước ở **Bảo mật tài khoản** (xem [Chức năng chung](01-chuc-nang-chung.md)).

### Xem giao dịch, lịch thanh toán và khoản đã trả
1. Mở **Tài sản của tôi**: mỗi căn hiện **Số giao dịch**, **Vai trò**, trạng thái, **Còn phải thanh toán**.
2. **Lịch thanh toán**: từng **Đợt**, **Hạn**, **Phải thu**, **Đã thu**, **Còn lại**; kèm mục **Phương thức thanh toán và phạt chậm thanh toán**.
3. **Khoản đã thanh toán**: chỉ hiển thị phiếu thu chủ đầu tư đã xác nhận (số phiếu, ngày nhận tiền, hình thức, số tiền).
4. **Thông báo phạt chậm thanh toán**: các thông báo chủ đầu tư đã phát hành (số thông báo, tính đến ngày, số tiền phạt). Cần giải thích: gửi yêu cầu hỗ trợ.
5. **Bàn giao**: lịch hẹn, thời điểm đã bàn giao, số lỗi đang được xử lý.

### Gửi yêu cầu hỗ trợ
1. Mở **Yêu cầu hỗ trợ**, bấm **Gửi yêu cầu mới**: chọn **Loại**, nhập **Tiêu đề**, **Nội dung**; bấm **Gửi yêu cầu**.
2. Theo dõi trạng thái; nhân viên trả lời hiện là **Chủ đầu tư**, tin của khách là **Bạn**.
3. Trao đổi thêm: nhập nội dung, bấm **Gửi tin nhắn**. Yêu cầu đã đóng không nhắn được nữa – gửi yêu cầu mới.

## Phê duyệt và kiểm soát bốn mắt

Cổng không có thao tác duyệt. Kiểm soát: khách chỉ thấy dữ liệu của chính mình; chỉ hiển thị tiền thu đã xác nhận và thông báo phạt đã phát hành; tài khoản do nhân viên mở,
quản trị viên rà soát định kỳ (**Rà soát tài khoản cổng** trong [Quản trị hệ thống](25-quan-tri-he-thong.md)).

## Lỗi thường gặp

| Mã lỗi | Thông báo trên màn hình | Cách xử lý |
|---|---|---|
| `AUTH_RESET_TOKEN_INVALID` | Liên kết đặt lại mật khẩu không hợp lệ hoặc đã hết hạn. | Yêu cầu đặt lại mật khẩu lần nữa. |
| `FORBIDDEN` | Bạn không có quyền thực hiện thao tác này. | Liên hệ chủ đầu tư. |
| (CS_TICKET_CLOSED – chưa có bản dịch riêng) | Yêu cầu đã đóng; vui lòng tạo yêu cầu mới. | Gửi yêu cầu mới. |

## Thiết lập cần làm trước

1. Hồ sơ khách trong CRM ở trạng thái hoạt động, gắn với giao dịch.
2. Tài khoản cổng cho khách; kênh an toàn để gửi mật khẩu ban đầu.
3. Quy tắc `CS_TICKET_SLA` để yêu cầu của khách có hạn xử lý.

## Câu hỏi nghiệp vụ còn mở

- BQ-155 – khách tự đăng ký hay chủ đầu tư mở tài khoản; xem / tải tài liệu.
