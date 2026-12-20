# Ngân sách dự án và dòng tiền dự kiến

- **Ngân sách dự án**: các phiên bản ngân sách theo **mã chi phí**, có duyệt; so sánh ngân sách đã duyệt với **cam kết mua hàng** (đơn mua đã phát hành, tiền hàng trước thuế).
- **Dòng tiền dự kiến**: thu dự kiến (số còn phải thu của các đợt thanh toán theo ngày đến hạn) và chi đã cam kết (đơn mua chưa nhận hàng) theo tháng.
  Không gồm số dư tiền, lương, thuế hay chi phí khác; chưa áp tỷ lệ thu hồi, chưa tính tạm ứng và giữ lại bảo hành (BQ-159).

## Ai sử dụng

| Việc | Quyền |
|---|---|
| Xem ngân sách và so sánh ngân sách – cam kết | `bud.budget.view` |
| Lập, trình, hủy phiên bản ngân sách | `bud.budget.manage` (nhạy cảm) |
| Duyệt phiên bản ngân sách (không phải người lập) | `bud.budget.approve` (trọng yếu) |
| Mở màn hình dòng tiền dự kiến | `rpt.dashboard.view` |
| Thấy dòng thu / dòng chi trên dòng tiền | thêm `col.schedule.view` / `pur.request.view` cho dự án |

## Màn hình chính

| Màn hình | Đường dẫn |
|---|---|
| **Ngân sách dự án** – chọn dự án, **Ngân sách so với cam kết mua hàng**, **Các phiên bản** | Tài chính & Kế toán → **Ngân sách dự án** (`/app/bud/budgets`) |
| Chi tiết phiên bản ngân sách: **Dòng ngân sách**, **Trình duyệt**, **Hủy** | `/app/bud/budgets/{id}` |
| **Dòng tiền dự kiến** – theo dự án, **Kỳ xem** (số tháng) | Tài chính & Kế toán → **Dòng tiền dự kiến** (`/app/cash-flow`) |

## Các thao tác chính

### Lập phiên bản ngân sách
1. Mở **Ngân sách dự án**, chọn **Dự án**, bấm **Phiên bản ngân sách mới**.
2. Nhập **Tên ngân sách**, **Ghi chú**; **Thêm dòng**: **Mã chi phí** (không lặp), **Nội dung**, **Số tiền**; bấm **Lưu nháp**.
3. Mỗi dự án chỉ có một phiên bản nháp hoặc chờ duyệt tại một thời điểm.

### Trình và duyệt ngân sách
1. Mở phiên bản nháp, bấm **Trình duyệt** (quy trình BUDGET). Người lập không tự duyệt.
2. Người duyệt xử lý trong **Hộp duyệt**. Phiên bản được duyệt thành **Đang hiệu lực**; phiên bản cũ thành **Đã thay thế**.
3. Phiên bản không dùng: **Hủy** với lý do (tối thiểu 5 ký tự).

### So sánh ngân sách với cam kết
1. Chọn dự án, xem bảng **Ngân sách so với cam kết mua hàng**: **Ngân sách đã duyệt**, **Đã cam kết (đơn mua)**, **Đã nhận hàng**, **Còn lại** theo tổng dự án và mã chi phí.
2. Dòng "(chưa gắn mã)" hoặc "không có trong ngân sách" cho biết đơn mua dùng mã chi phí chưa có ngân sách; cảnh báo "Cam kết mua hàng đã vượt ngân sách đã duyệt" khi vượt.

### Xem dòng tiền dự kiến
1. Mở **Dòng tiền dự kiến**, chọn **Dự án** (hoặc **Tất cả dự án trong phạm vi**) và **Kỳ xem**.
2. Bảng theo **Tháng**: **Thu dự kiến**, **Chi đã cam kết**, **Chênh lệch**, **Lũy kế**; dòng **Quá hạn** gom các khoản trước tháng này chưa thu / chưa nhận.
3. Nếu thiếu quyền xem lịch thu hoặc mua sắm, màn hình báo không hiển thị dòng tương ứng.

## Phê duyệt và kiểm soát bốn mắt

| Việc | Kiểm soát |
|---|---|
| Phiên bản ngân sách | Quy trình BUDGET; người duyệt khác người lập |
| Dòng tiền | Chỉ xem, không có thao tác ghi |

## Lỗi thường gặp

| Mã lỗi | Thông báo trên màn hình | Cách xử lý |
|---|---|---|
| `WF_SELF_APPROVAL` | Không được tự duyệt hồ sơ của mình. | Người khác duyệt. |
| `INVALID_TRANSITION` | Trạng thái hồ sơ không cho phép thao tác này. | Tải lại. |

Lỗi riêng chưa có bản dịch (hiện thông báo máy chủ): BUD_OPEN_VERSION "Dự án đang có phiên bản ngân sách nháp hoặc chờ duyệt.", BUD_EMPTY "Ngân sách cần ít nhất một dòng có giá trị.",
BUD_LOCKED "Chỉ sửa ngân sách nháp.".

## Thiết lập cần làm trước

1. Quy trình BUDGET.
2. Danh mục mã chi phí thống nhất giữa ngân sách và đề nghị / đơn mua (ô **Mã chi phí** gợi ý các mã đã khai trong ngân sách, vẫn cho nhập mã mới).
3. Số ngày thanh toán trên đơn mua (**Thanh toán sau (ngày)**) để dòng chi đúng tháng.

## Câu hỏi nghiệp vụ còn mở

- BQ-141, BQ-142, BQ-153 – cam kết và danh mục mã chi phí.
- BQ-143, BQ-159 – phạm vi dòng tiền dự án, điều khoản thanh toán nhà cung cấp.
