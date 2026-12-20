# Thi công: mốc tiến độ

Quản lý **mốc tiến độ thi công** của dự án (ví dụ: xong móng, cất nóc). Mốc được dùng để làm **đến hạn các đợt thu theo tiến độ** trong lịch thanh toán hợp đồng:
khi mốc được người thứ hai **xác nhận**, các đợt thu gắn mã mốc đó **đến hạn từ ngày xác nhận** (BQ-148). Mã mốc phải khớp mã mốc trong mẫu lịch thanh toán
(xem [Phương thức thanh toán](07-san-pham-bang-gia.md)). Hệ thống chưa quản lý khối lượng, nhật ký công trường, nghiệm thu chi tiết.

## Ai sử dụng

| Việc | Quyền |
|---|---|
| Xem mốc tiến độ | `ops.milestone.view` |
| Lập / sửa / hủy mốc kế hoạch | `ops.milestone.manage` (nhạy cảm) |
| Báo cáo mốc đã đạt kèm biên bản nghiệm thu | `ops.milestone.report` (nhạy cảm) |
| Xác nhận mốc (người thứ hai) | `ops.milestone.confirm` (trọng yếu, xác thực lại, chỉ người thật) |

## Màn hình chính

| Màn hình | Đường dẫn |
|---|---|
| **Mốc tiến độ thi công** – chọn dự án, bảng mốc: **Mã mốc**, **Tên mốc**, **Kế hoạch**, **Ngày đạt**, **Biên bản**, **Đợt thu đến hạn**, trạng thái | Thi công & Mua sắm → **Mốc tiến độ thi công** (`/app/ops/milestones`) |

Trạng thái mốc: Kế hoạch → Chờ xác nhận → Đã xác nhận; hoặc Đã hủy. Mốc bị **Trả lại** quay về Kế hoạch.

## Các thao tác chính

### Thêm mốc kế hoạch
1. Mở **Mốc tiến độ thi công**, chọn **Dự án**.
2. Bấm **Thêm mốc kế hoạch** (góc trên bên phải, hiện khi đã chọn dự án); trong hộp thoại nhập **Mã mốc** (đúng mã dùng trong mẫu lịch thanh toán), **Tên mốc**, ngày **Kế hoạch**; bấm **Thêm**.
3. Chỉ sửa / hủy được mốc đang ở trạng thái Kế hoạch.

### Báo cáo mốc đã đạt
1. Tải biên bản nghiệm thu lên mục **Tài liệu** (thuộc pháp nhân của dự án).
2. Trên dòng mốc bấm **Báo cáo đạt**; trong hộp thoại chọn **Ngày đạt** và **Biên bản nghiệm thu** (gõ tên để tìm tài liệu đã tải lên), bấm **Báo cáo đạt**.

### Xác nhận hoặc trả lại mốc
1. Người khác người báo cáo mở mốc **Chờ xác nhận**, kiểm tra biên bản.
2. Bấm **Xác nhận**, đồng ý trong hộp thoại xác nhận, xác thực lại. Các đợt thu theo mốc này của mọi hợp đồng trong phạm vi đến hạn từ hôm nay; cột **Đợt thu đến hạn** cho biết số đợt.
3. Chưa đạt: **Trả lại** với lý do (tối thiểu 5 ký tự, nhập trong hộp thoại). Mốc không còn dùng: **Hủy** với lý do.

## Phê duyệt và kiểm soát bốn mắt

| Việc | Kiểm soát |
|---|---|
| Xác nhận mốc | Người xác nhận khác người báo cáo; xác thực lại; bắt buộc có biên bản là tài liệu của pháp nhân dự án |

## Lỗi thường gặp

Các mã lỗi riêng của mốc tiến độ (OPS_…) chưa có bản dịch riêng; màn hình hiện thông báo của máy chủ.

| Mã lỗi | Thông báo trên màn hình | Cách xử lý |
|---|---|---|
| (OPS_SELF_CONFIRM) | Người báo cáo không tự xác nhận mốc. | Người khác xác nhận. |
| (OPS_EVIDENCE_INVALID) | Biên bản phải là tài liệu của pháp nhân dự án. | Tải biên bản vào đúng pháp nhân, dùng mã tài liệu đó. |
| (OPS_MILESTONE_EXISTS) | Mốc … đã có cho phạm vi này. | Dùng mã khác hoặc sửa mốc đang có. |
| (OPS_MILESTONE_LOCKED) | Chỉ sửa mốc đang kế hoạch. | Trả lại mốc trước khi sửa. |
| `SOD_VIOLATION` | Vi phạm nguyên tắc 4 mắt… | Người khác thực hiện. |
| `INVALID_TRANSITION` | Trạng thái hồ sơ không cho phép thao tác này. | Tải lại trang. |

## Thiết lập cần làm trước

1. Dự án và phân quyền dự án cho người lập / báo cáo / xác nhận.
2. Mẫu lịch thanh toán có đợt theo mốc tiến độ, cùng mã mốc.
3. Hợp đồng đã ký có hiệu lực (đợt thu chỉ đến hạn với lịch theo hợp đồng).

## Câu hỏi nghiệp vụ còn mở

- BQ-147 – căn cứ pháp lý xác nhận mốc thu tiền theo tiến độ.
- BQ-148 – đợt thu đến hạn khi nào (ngày xác nhận hay sau thông báo N ngày).
- BQ-149 – mốc theo phân khu / tòa.
