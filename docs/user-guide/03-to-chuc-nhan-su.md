# Doanh nghiệp, pháp nhân và cơ cấu tổ chức

Một doanh nghiệp (tenant) trên LandCore gồm nhiều **pháp nhân** (công ty mẹ, công ty dự án, công ty phân phối…). Mọi chứng từ thuộc một
pháp nhân. **Sơ đồ tổ chức** khai báo phòng ban theo pháp nhân, chức danh và hồ sơ nhân viên; trưởng phòng và quản lý trực tiếp được
dùng làm người duyệt trong quy trình phê duyệt.

## Ai sử dụng

| Việc | Ai | Quyền |
|---|---|---|
| Xem pháp nhân | Mọi quản lý | `core.legalentity.view` |
| Tạo / sửa pháp nhân | Quản trị doanh nghiệp | `core.legalentity.manage` (trọng yếu, xác thực lại) |
| Xem gộp nhiều pháp nhân (**Toàn tập đoàn**) | Ban điều hành, kế toán tập đoàn | `core.legalentity.group_view` |
| Xem **Sơ đồ tổ chức** | Quản lý, nhân sự | `hr.org.view` |
| Quản lý phòng ban, chức danh, hồ sơ nhân viên | Nhân sự | `hr.org.manage` |

Quản trị doanh nghiệp có sẵn quyền pháp nhân, người dùng, vai trò mà không cần gán vai trò; không có sẵn quyền nghiệp vụ.

## Màn hình chính

| Màn hình | Đường dẫn |
|---|---|
| **Pháp nhân** | Quản trị hệ thống → **Pháp nhân** (`/app/admin/legal-entities`) |
| **Sơ đồ tổ chức** – các phần **Phòng ban**, **Nhân viên**, **Chức danh** | Quản trị hệ thống → **Sơ đồ tổ chức** (`/app/hr/org`) |
| Chọn pháp nhân làm việc | Ô **Không gian làm việc** đầu menu bên trái |

## Các thao tác chính

### Tạo pháp nhân
1. Mở **Pháp nhân**, bấm **Thêm mới**.
2. Nhập **Mã**, **Tên**, **Tên ngắn**, **Mã số thuế**; chọn **Loại** (HOLDING – công ty mẹ, PROJECT_COMPANY – công ty dự án,
   DISTRIBUTION – phân phối, OPERATIONS – vận hành, CONSTRUCTION – xây dựng, OTHER – khác); tích **Chủ đầu tư** nếu là chủ đầu tư dự án.
3. Bấm **Lưu**, xác thực lại khi được hỏi.


### Sửa thông tin pháp nhân
1. Mở **Pháp nhân**, bấm **Sửa** ở dòng pháp nhân (chỉ hiện với người có `core.legalentity.manage`).
2. Sửa **Tên**, **Tên ngắn**, **Mã số thuế**, **Số đăng ký doanh nghiệp**, **Địa chỉ trụ sở**, **Người đại diện theo pháp luật**,
   **Chức vụ người đại diện**, **Loại**, **Chủ đầu tư**, **Tổ chức kinh tế có vốn đầu tư nước ngoài**; bấm **Lưu** (hệ thống hỏi lại mật khẩu nếu
   lần xác thực gần nhất đã quá hạn).
3. **Mã** pháp nhân, đồng tiền hạch toán, chế độ kế toán và trạng thái không sửa ở đây. Ô để trống nghĩa là xoá giá trị cũ.
4. Đổi **Mã số thuế** hiện cảnh báo: thông tin này in trên hợp đồng, hoá đơn, chứng từ – chỉ đổi khi đã có giấy tờ thay đổi đăng ký thuế. Mã số thuế
   không được trùng pháp nhân khác.
5. Mỗi lần lưu ghi **Nhật ký hoạt động** chỉ các trường đã đổi (trước / sau); đổi mã số thuế ghi thao tác `UPDATE_TAX_CODE`. Thông tin mới dùng ngay cho
   tài liệu sinh sau đó; tài liệu đã sinh không đổi. Tài khoản ngân hàng của pháp nhân khai báo ở **Quỹ & ngân hàng** (kế toán), không ở đây.

### Khai báo phòng ban
1. Mở **Sơ đồ tổ chức** (đang chọn đúng pháp nhân ở ô **Không gian làm việc**), phần **Phòng ban**, bấm **Thêm phòng ban**.
2. Nhập **Mã**, **Tên**, chọn **Phòng ban cấp trên** (hoặc **(Cấp cao nhất)**), **Trưởng phòng** (gõ tên để tìm), **Thứ tự**, bấm **Lưu**.
3. Sửa: bấm **Sửa** trên dòng phòng ban. Phòng ban không dùng nữa: bỏ tích **Đang hoạt động**.

### Khai báo chức danh
1. Phần **Chức danh**, bấm **Thêm chức danh**, nhập **Mã**, **Tên**, **Mô tả**, bấm **Lưu**.
2. Chức danh không dùng: bấm **Ngừng**; dùng lại: **Kích hoạt**.

### Lập hồ sơ nhân viên
1. Phần **Nhân viên**, bấm **Thêm hồ sơ nhân viên**.
2. Chọn **Người dùng** (tài khoản nội bộ đang hoạt động), nhập **Mã nhân viên**, chọn **Phòng ban**, **Chức danh**, **Quản lý trực tiếp**, **Ngày vào làm**; bấm **Lưu**.
3. Nhân viên nghỉ việc: **Sửa hồ sơ nhân viên**, nhập **Ngày nghỉ việc** (trạng thái **Đã nghỉ việc**).
4. Lọc danh sách theo **Tất cả phòng ban**, **Tất cả trạng thái**, **Tìm theo mã nhân viên**.

## Phê duyệt và kiểm soát bốn mắt

- Tạo / sửa pháp nhân cần xác thực lại; không qua quy trình duyệt; mỗi lần sửa ghi nhật ký trước / sau.
- Phòng ban, chức danh, hồ sơ nhân viên không qua duyệt nhưng **xác định người duyệt**: trong **Quy trình phê duyệt**, người duyệt kiểu
  **Trưởng phòng của người trình** hoặc **Quản lý trực tiếp của người trình** lấy từ sơ đồ này. Người đó vẫn phải có quyền duyệt và khác người trình.

## Lỗi thường gặp

| Mã lỗi | Thông báo trên màn hình | Cách xử lý |
|---|---|---|
| `HR_DEPARTMENT_CODE_EXISTS` | Mã phòng ban đã tồn tại trong pháp nhân. | Dùng mã khác. |
| `HR_DEPARTMENT_PARENT_INVALID` | Phòng ban cấp trên phải đang hoạt động và cùng pháp nhân. | Chọn lại phòng ban cấp trên. |
| `HR_DEPARTMENT_CYCLE` | Không thể đặt phòng ban dưới chính nó hoặc phòng ban con của nó. | Chọn cấp trên khác. |
| `HR_DEPARTMENT_IN_USE` | Phòng ban còn phòng ban con hoặc nhân viên đang làm việc. | Chuyển nhân viên / phòng con trước khi ngừng. |
| `HR_DEPARTMENT_INVALID` | Phòng ban không hợp lệ hoặc đã ngừng. | Chọn phòng ban đang hoạt động. |
| `HR_POSITION_CODE_EXISTS` | Mã chức danh đã tồn tại. | Dùng mã khác. |
| `HR_POSITION_INVALID` | Chức danh không hợp lệ hoặc đã ngừng. | Kích hoạt hoặc chọn chức danh khác. |
| `HR_EMPLOYEE_EXISTS` | Người dùng đã có hồ sơ nhân viên hoặc mã nhân viên đã tồn tại. | Sửa hồ sơ có sẵn. |
| `HR_MANAGER_CYCLE` | Quản lý trực tiếp tạo vòng lặp trong chuỗi quản lý. | Chọn quản lý khác. |
| `HR_USER_INVALID` | Phải chọn người dùng nội bộ đang hoạt động. | Tạo / mở khóa tài khoản trước. |
| `LEGAL_ENTITY_FORBIDDEN` | Pháp nhân không thuộc ngữ cảnh làm việc. | Chọn đúng pháp nhân ở ô **Không gian làm việc**. |
| `CORE_TAX_CODE_DUPLICATE` | Mã số thuế đã được dùng cho pháp nhân khác. | Kiểm tra lại mã số thuế. |
| `CONCURRENCY_CONFLICT` | Bản ghi đã bị người khác thay đổi. Tải lại rồi thử lại. | Đóng hộp sửa, mở lại rồi sửa lại. |

## Thiết lập cần làm trước

1. Tạo các pháp nhân trước mọi dữ liệu khác (dự án, người dùng đều gắn pháp nhân).
2. Tạo người dùng nội bộ (xem [Quản trị hệ thống](25-quan-tri-he-thong.md)) trước khi lập hồ sơ nhân viên.
3. Khai báo chức danh, rồi phòng ban, rồi hồ sơ nhân viên.
4. Thẩm quyền ký của pháp nhân (giấy ủy quyền) khai báo ở **Thẩm quyền ký** – xem [Hợp đồng mua bán](12-hop-dong.md).

## Câu hỏi nghiệp vụ còn mở

- BQ-01 – cấu trúc tập đoàn thực tế (số pháp nhân, SPV, công ty phân phối).
- Đổi mã số thuế pháp nhân có cần người thứ hai duyệt (hiện chỉ cần quyền trọng yếu + xác thực lại + nhật ký)? Ai được ngừng hoạt động một pháp nhân
  và điều kiện là gì (chưa có chức năng)?
- BQ-03 – đồng bộ nhân sự / phòng ban từ HRM nào.
- BQ-164 – lương, BHXH, thuế TNCN, chấm công (chưa thuộc phạm vi).
- BQ-165 – có lưu dữ liệu cá nhân nhân viên (CCCD, tài khoản ngân hàng) không.
- BQ-166 – người duyệt khi trưởng phòng tự trình hoặc phòng ban không có trưởng phòng.
