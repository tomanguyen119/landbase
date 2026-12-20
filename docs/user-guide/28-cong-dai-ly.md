# Cổng đại lý

Cổng web dành cho đại lý phân phối (`/agency`). Đại lý xem **hợp đồng phân phối đã duyệt**, **giỏ hàng được phân**, **giao dịch qua đại lý** và **hoa hồng** của mình;
xác nhận hoặc khiếu nại bảng kê hoa hồng. **Giữ chỗ / đặt cọc do nhân viên kinh doanh của chủ đầu tư thực hiện**; đại lý không tự giữ chỗ trên cổng.

## Ai sử dụng

| Người dùng | Quyền / điều kiện |
|---|---|
| Nhân viên đại lý | tài khoản cổng loại đại lý, gắn với đối tác đại lý |
| Nhân viên mở tài khoản cổng cho đại lý | `core.user.manage` (trọng yếu, xác thực lại) |
| Nhân viên quản lý hoa hồng | xem [Đại lý & hoa hồng](11-dai-ly-hoa-hong.md) |

## Màn hình chính

| Màn hình | Đường dẫn |
|---|---|
| **Hợp đồng & giỏ hàng** – **Hợp đồng phân phối**, **Giỏ hàng được phân** | `/agency` |
| **Giao dịch qua đại lý** | `/agency/deals` |
| **Hoa hồng** (Hoa hồng của tôi) – **Bảng kê hoa hồng**, **Dòng hoa hồng** | `/agency/commission` |
| **Bảo mật tài khoản** | `/agency/security` |

## Các thao tác chính

> Trên điện thoại, menu của cổng là thanh thẻ cố định ở cuối màn hình (các mục của cổng đại lý); trên máy tính menu nằm ở thanh trên cùng.
> Mở một bảng kê hoa hồng sẽ hiện chi tiết trong bảng bên phải; nút xác nhận / khiếu nại nằm ở cuối bảng đó.


### Mở tài khoản cổng cho đại lý (nhân viên)
1. Mở Khách hàng & Giao dịch → **Đại lý & HĐ phân phối**, chọn đối tác đang hoạt động.
2. Bấm **Mở tài khoản cổng**: tên đăng nhập, Email, **Họ tên hiển thị**, **Mật khẩu ban đầu**; bấm **Tạo tài khoản**. Gửi thông tin qua kênh an toàn.

### Xem hợp đồng và giỏ hàng
1. Mở **Hợp đồng & giỏ hàng**: **Hợp đồng phân phối** (số hợp đồng, **Hiệu lực**, **Giữ chỗ tối đa**, **Độc quyền**).
2. **Giỏ hàng được phân**: các căn được phân cho hợp đồng đang hiệu lực hôm nay; tích **Chỉ căn đang mở bán** để lọc.

### Theo dõi giao dịch
1. Mở **Giao dịch qua đại lý**: **Số giao dịch**, **Căn**, **Khách hàng**, trạng thái, **Cập nhật**.

### Xác nhận hoặc khiếu nại bảng kê hoa hồng
1. Mở **Hoa hồng**, chọn bảng kê trong **Bảng kê hoa hồng** (tính trước thuế GTGT).
2. Xem **Dòng hoa hồng**. Đúng: bấm **Xác nhận bảng kê**. Chưa đúng: nhập **Ghi chú** (bắt buộc, tối thiểu 5 ký tự), bấm **Khiếu nại**.

## Phê duyệt và kiểm soát bốn mắt

Đại lý không duyệt gì trên cổng. Bảng kê đang bị khiếu nại thì chủ đầu tư chưa duyệt được; bảng kê đã chi thì không phản hồi được nữa.

## Lỗi thường gặp

| Mã lỗi | Thông báo trên màn hình | Cách xử lý |
|---|---|---|
| `AGY_COMMISSION_STATEMENT_CLOSED` | Bảng kê đã chi, không phản hồi được nữa. | Liên hệ chủ đầu tư. |
| `AGY_COMMISSION_STATEMENT_DISPUTED` | Đại lý đang khiếu nại bảng kê, chưa duyệt được. | (phía chủ đầu tư) xử lý khiếu nại trước. |
| `FORBIDDEN` | Bạn không có quyền thực hiện thao tác này. | Liên hệ chủ đầu tư. |
| `AUTH_RESET_TOKEN_INVALID` | Liên kết đặt lại mật khẩu không hợp lệ hoặc đã hết hạn. | Yêu cầu đặt lại lần nữa. |

## Thiết lập cần làm trước

1. Đối tác đại lý đang hoạt động, hợp đồng phân phối đã duyệt, giỏ hàng được phân.
2. Chính sách hoa hồng đã duyệt (xem [Đại lý & hoa hồng](11-dai-ly-hoa-hong.md)).
3. Tài khoản cổng cho đại lý.

## Câu hỏi nghiệp vụ còn mở

- BQ-156 – đại lý có được tự giữ chỗ / đăng ký khách trên cổng.
- BQ-173 – sản lượng bậc / thưởng hoa hồng.
