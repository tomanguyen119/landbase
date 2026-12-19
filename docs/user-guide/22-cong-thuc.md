# Công thức tính động

Mọi công thức tính giá, thuế, tiền sử dụng đất, tiền thuê đất, chiết khấu, phân bổ chi phí… được cấu hình tại màn hình **Công thức tính**, không viết cứng trong phần mềm.
Hệ thống **không cài sẵn công thức pháp lý**: tạo mới hoặc chép từ **Mẫu tham khảo** rồi kiểm tra với kế toán / pháp chế.

Mỗi công thức có nhiều **phiên bản** theo ngày hiệu lực và phạm vi (toàn doanh nghiệp, pháp nhân, dự án). Theo quyết định của doanh nghiệp (ADR-092),
phiên bản **không qua quy trình duyệt**: người có quyền quản lý sửa bản nháp rồi bấm **Xác nhận**; phiên bản áp dụng ngay theo ngày hiệu lực, hệ thống lưu người và thời điểm xác nhận
trong **Lịch sử phiên bản**. Chứng từ đã tính giữ nguyên kết quả cũ (lưu nguyên văn công thức, đầu vào và từng bước tính).

## Ai sử dụng

| Việc | Quyền |
|---|---|
| Xem công thức, từ điển biến, phiên bản, kết quả đã lưu | `core.formula.view` |
| Kiểm tra cú pháp, tính thử, so sánh phiên bản, kiểm tra trường hợp biên | `core.formula.simulate` |
| Khai báo biến, lập / sửa / xóa bản nháp, xác nhận, cho hết hiệu lực (kèm lý do), khôi phục | `core.formula.manage` (trọng yếu) |

## Màn hình chính

| Màn hình | Đường dẫn |
|---|---|
| **Công thức tính** – thẻ **Công thức**, **Từ điển biến**, **Kết quả đã lưu** | Quản trị hệ thống → **Công thức tính** (`/app/admin/formulas`) |
| Trình soạn công thức: **Lịch sử phiên bản**, **Bảng chọn** (phép toán, biến số, hàm, gọi công thức khác), **Mô phỏng** | `/app/admin/formulas/{id}` |

## Các thao tác chính

### Tạo công thức
1. Mở **Công thức tính**, bấm **Tạo công thức** (hoặc mở **Mẫu tham khảo** → **Chép thành bản nháp**).
2. Nhập **Mã**, **Tên**, **Nhóm nghiệp vụ**, **Kiểu kết quả**, **Đơn vị tính**, **Mô tả**; bấm **Lưu**. Mã và kiểu kết quả không đổi được sau khi tạo.

### Khai báo biến trong từ điển
1. Thẻ **Từ điển biến**, bấm **Thêm biến**: mã, tên, kiểu dữ liệu, **Nguồn dữ liệu** (**Nhập** – do người dùng / chứng từ cung cấp; **Dữ liệu hệ thống** – chọn **Trường dữ liệu hệ thống**),
   **Giá trị mặc định**, **Giá trị cho phép**, **Bắt buộc**, **Quyền xem giá trị** (để trống: ai xem được công thức đều xem được giá trị).
2. Biến không dùng nữa: **Ngừng dùng** (có thể **Dùng lại**). Kiểu dữ liệu không đổi được sau khi tạo.

### Soạn phiên bản nháp
1. Mở công thức, bấm **Phiên bản mới**.
2. Viết **Biểu thức** (bấm các mục trong **Bảng chọn** để chèn; ngày viết #2027-01-31#, chuỗi viết "FAST", 10% = 0,1). Hệ thống báo "Cú pháp hợp lệ" hoặc lỗi theo dòng, cột.
3. Tùy chọn: **Điều kiện áp dụng**, **Hiệu lực từ ngày** / **Hiệu lực đến ngày**, **Chỉ áp dụng cho pháp nhân (mã)** / **dự án (mã)**, **Số chữ số làm tròn** và **Cách làm tròn**
   (không chọn: làm tròn lên, mặc định cho tiền VND), **Căn cứ pháp lý**, **Ghi chú thay đổi**; bấm **Lưu bản nháp**.

### Tính thử, so sánh, kiểm tra trường hợp biên
1. Thẻ **Mô phỏng**: chọn **Công thức**, **Ngày tính**, nhập **Dữ liệu đầu vào** (hoặc mã đối tượng để lấy dữ liệu hệ thống), bấm **Chạy tính thử**.
2. Xem **Kết quả**, **Các bước tính**, **Bản hệ thống sẽ chọn theo ngày**.
3. **So sánh với phiên bản…** để thấy chênh lệch; **Kiểm tra trường hợp biên** để chạy các tình huống biên. Tính thử không được lưu.

### Xác nhận phiên bản
1. Kiểm tra bản nháp, bấm **Xác nhận**. Phiên bản áp dụng ngay theo ngày hiệu lực và không sửa được nữa.
2. Bản nháp không dùng: **Xóa**.

### Cho hết hiệu lực hoặc khôi phục
1. **Hết hiệu lực**: chọn **Thôi áp dụng từ ngày** (hôm nay hoặc sau), nhập **Lý do**. Không cho hết hiệu lực khi công thức còn được dùng mà chưa có phiên bản kế tiếp đã xác nhận.
2. **Khôi phục**: tạo bản nháp mới giống phiên bản cũ; bản nháp đó cần **Xác nhận** lại. Phiên bản cũ giữ nguyên.

### Đối chiếu kết quả đã lưu
1. Thẻ **Kết quả đã lưu**: chọn một lần tính theo chứng từ, bấm **Tính lại**.
2. Hệ thống báo "Tính lại khớp kết quả đã lưu" hoặc "KHÔNG khớp" để kiểm toán.

## Phê duyệt và kiểm soát bốn mắt

Phiên bản công thức **không có bước duyệt bốn mắt** (ADR-092): chỉ người có quyền `core.formula.manage` (quyền trọng yếu) được xác nhận; mọi lần xác nhận, hết hiệu lực, khôi phục
được ghi lại (người, thời điểm, lý do). Kiểm soát bù: tính thử / so sánh trước khi xác nhận và **Tính lại** kết quả đã lưu.

## Lỗi thường gặp

| Mã lỗi | Thông báo trên màn hình | Cách xử lý |
|---|---|---|
| `FORMULA_SYNTAX` | Biểu thức sai cú pháp. | Xem dòng, cột được báo. |
| `FORMULA_UNDECLARED_VARIABLE` | Biến chưa khai báo trong từ điển. | Thêm biến vào **Từ điển biến**. |
| `FORMULA_UNKNOWN_FUNCTION` | Hàm không được hỗ trợ. | Chọn hàm trong **Bảng chọn**. |
| `FORMULA_UNKNOWN_REFERENCE` | Công thức được gọi không tồn tại. | Kiểm tra mã công thức trong FORMULA("…"). |
| `FORMULA_CYCLE` | Công thức gọi vòng tròn (tham chiếu đệ quy). | Bỏ lời gọi vòng. |
| `FORMULA_TYPE_MISMATCH` | Kiểu dữ liệu không khớp. | Sửa biểu thức cho đúng kiểu. |
| `FORMULA_RESULT_TYPE_MISMATCH` | Công thức không trả về kiểu dữ liệu cần dùng (giá phải là số). | Sửa biểu thức. |
| `FORMULA_DIVIDE_BY_ZERO` | Phép chia cho 0. | Thêm điều kiện IF tránh chia 0. |
| `FORMULA_INPUT_MISSING` | Thiếu dữ liệu đầu vào bắt buộc. | Nhập đủ dữ liệu. |
| `FORMULA_VARIABLE_FORBIDDEN` | Bạn không có quyền xem giá trị của một biến trong công thức. | Xin quyền ghi trong **Quyền xem giá trị**. |
| `FORMULA_VERSION_OVERLAP` | Khoảng hiệu lực trùng với một phiên bản đã duyệt khác. | Sửa ngày hiệu lực / phạm vi. |
| `FORMULA_VERSION_IMMUTABLE` | Phiên bản đã trình hoặc đã duyệt không sửa được… | Tạo phiên bản mới. |
| `FORMULA_RETIRE_IN_USE` | Công thức còn đang được dùng mà chưa có phiên bản kế tiếp đã xác nhận… | Xác nhận phiên bản mới trước. |
| `FORMULA_NOT_CONFIGURED` | Chưa có phiên bản công thức được duyệt và còn hiệu lực cho ngày này. | Xác nhận phiên bản có hiệu lực cho ngày đó. |
| `FORMULA_NOT_APPLICABLE` | Không phiên bản nào thỏa điều kiện áp dụng. | Bổ sung phiên bản không điều kiện. |
| `FORMULA_ROUND_DIGITS` | Số chữ số làm tròn phải từ -12 đến 10. | Sửa số chữ số. |
| `FORMULA_CODE_EXISTS` | Đã có công thức cùng mã. | Dùng mã khác. |

## Thiết lập cần làm trước

1. Từ điển biến cho các dữ liệu đầu vào.
2. Công thức giá theo phương thức thanh toán (nếu dùng) và quy tắc `PROP_PRICE_FORMULA_SETTINGS`.
3. Phân quyền `core.formula.manage` cho số ít người có trách nhiệm.

## Câu hỏi nghiệp vụ còn mở

- BQ-193 – thay đổi từ điển biến: doanh nghiệp đã trả lời không cần duyệt, ghi nhật ký (chờ cập nhật trạng thái trong sổ câu hỏi).
- BQ-195 – làm tròn mặc định cho VND: đã trả lời làm tròn lên.
- BQ-196 – lưu lịch sử tính thử: đã trả lời không cần.
- BQ-198, BQ-199 – công thức giá theo phương thức.
- BQ-202 – ai được kết thúc hiệu lực phiên bản.
