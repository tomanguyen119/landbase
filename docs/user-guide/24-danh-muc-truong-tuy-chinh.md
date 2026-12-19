# Danh mục và trường dữ liệu tuỳ chỉnh

- **Danh mục**: các danh sách nghiệp vụ doanh nghiệp tự điều chỉnh (tên hiển thị, thứ tự, màu, ngừng dùng), ví dụ: nguồn khách tiềm năng / kênh marketing, loại và kết quả hoạt động chăm sóc,
  phân khúc khách hàng, lý do mất lead, lý do lead không đạt, thẻ khách hàng, thẻ lead, nhóm / nhóm con yêu cầu CSKH, câu chữ gợi ý điều kiện đến hạn.
  Mã không đổi sau khi tạo; mục đã ngừng dùng bị ẩn khi nhập mới nhưng vẫn giữ trên hồ sơ cũ; chỉ xóa được mục chưa từng được dùng.
  Các danh sách có mã điều khiển nghiệp vụ (trạng thái, loại hủy, loại tài liệu…) **không** nằm ở đây.
- **Trường dữ liệu tuỳ chỉnh**: thêm trường riêng của doanh nghiệp cho dự án, sản phẩm, khách hàng, lead, hợp đồng – không cần lập trình.

## Ai sử dụng

| Việc | Quyền |
|---|---|
| Quản lý danh mục (thêm, đổi nhãn, sắp xếp, ngừng dùng, xóa mục chưa dùng) | `core.catalogue.manage` (quản trị doanh nghiệp có sẵn) |
| Khai báo trường tuỳ chỉnh (thêm / sửa / ngừng dùng trường và lựa chọn) | `core.customfield.manage` (quản trị doanh nghiệp có sẵn) |
| Xem / sửa giá trị trường đánh dấu **Nhạy cảm** | `core.customfield.sensitive.view` |
| Nhập giá trị trường trên hồ sơ | quyền sửa hồ sơ tương ứng (dự án, sản phẩm, khách hàng, lead, hợp đồng) |

## Màn hình chính

| Màn hình | Đường dẫn |
|---|---|
| **Danh mục** – **Loại danh mục** bên trái, các mục bên phải | Quản trị hệ thống → **Danh mục** (`/app/admin/catalogues`) |
| **Trường dữ liệu tuỳ chỉnh** – chọn **Loại đối tượng**, danh sách trường | Quản trị hệ thống → **Trường dữ liệu tuỳ chỉnh** (`/app/admin/custom-fields`) |
| Khối trường tuỳ chỉnh trên form / trang chi tiết hồ sơ | các màn hình dự án, sản phẩm, khách hàng, lead, hợp đồng |

## Các thao tác chính

### Thêm và sửa mục danh mục
1. Mở **Danh mục**, chọn loại ở **Loại danh mục**.
2. Bấm **Thêm mục**: **Mã** (chữ in hoa không dấu, số, `_ - .`; tối đa 50 ký tự; không đổi được), **Tên hiển thị**, **Thứ tự**, **Màu**; bấm **Lưu**.
3. Danh mục nhiều cấp: bấm **Thêm mục con** trên mục cha. Với danh mục có mục cấp 1 cố định (**Mục hệ thống**), chỉ đổi tên hiển thị và thêm mục con.
4. **Sửa** để đổi tên / thứ tự / màu.

### Ngừng dùng hoặc xóa mục
1. **Ngừng dùng**: mục ẩn khi nhập mới, vẫn giữ trên hồ sơ cũ; **Dùng lại** khi cần.
2. **Xóa**: chỉ với mục chưa từng được dùng (cột **Đã dùng**), không phải mục hệ thống và không có mục con.

### Thêm trường tuỳ chỉnh
1. Mở **Trường dữ liệu tuỳ chỉnh**, chọn **Loại đối tượng**, bấm **Thêm trường**.
2. Nhập **Mã trường** (không đổi được), **Tên hiển thị**, **Kiểu dữ liệu** (Văn bản ngắn, Văn bản dài, Số, Tiền (VND), Ngày, Có / Không, Chọn một, Chọn nhiều, Người dùng nội bộ),
   **Nhóm**, **Hướng dẫn nhập**.
3. Ràng buộc: **Bắt buộc**, **Số chữ số thập phân**, **Nhỏ nhất** / **Lớn nhất**, **Độ dài tối đa**, **Mẫu kiểm tra** (số điện thoại Việt Nam, e-mail, đường dẫn web, chỉ chữ số, mã),
   **Danh sách lựa chọn** (với kiểu chọn), **Giá trị mặc định**.
4. Phạm vi: **Chỉ áp dụng cho dự án**, **Chỉ áp dụng cho loại sản phẩm** (không chọn = tất cả). Với hợp đồng: **Khoá sau khi hợp đồng đã ký**.
5. Dữ liệu cá nhân: tích **Nhạy cảm** và ghi **Mục đích xử lý dữ liệu**. Không tạo trường chứa số CCCD / hộ chiếu, số tài khoản ngân hàng, số thẻ. Bấm **Lưu**.

### Sửa, sắp xếp, ngừng dùng trường
1. **Sửa** trường: trường đã có dữ liệu không đổi kiểu; lựa chọn đang dùng chỉ ngừng dùng, không xoá.
2. **Chuyển lên** / **Chuyển xuống** để đổi thứ tự hiển thị; cột **Số bản ghi có giá trị** cho biết mức sử dụng.
3. Không dùng nữa: đánh dấu **Ngừng dùng**.

## Phê duyệt và kiểm soát bốn mắt

Danh mục và trường tuỳ chỉnh không qua quy trình duyệt. Kiểm soát: mã không đổi, không xóa dữ liệu đã dùng, chặn khai báo dữ liệu định danh cá nhân,
trường nhạy cảm chỉ người có quyền riêng xem và không bao giờ gửi cho AI; thay đổi được ghi nhật ký kiểm toán.

## Lỗi thường gặp

| Mã lỗi | Thông báo trên màn hình | Cách xử lý |
|---|---|---|
| `CATALOGUE_CODE_EXISTS` | Mã này đã có trong danh mục. | Dùng mã khác. |
| `CATALOGUE_CHILDREN_NOT_ALLOWED` | Danh mục này chỉ có một cấp. | Thêm mục cấp 1. |
| `CATALOGUE_CUSTOM_NOT_ALLOWED` | Danh mục này không cho thêm mục cấp 1; hãy thêm mục con. | Thêm mục con. |
| `CATALOGUE_ITEM_IN_USE` | Mục đã được dùng (hoặc là mục hệ thống / có mục con) nên không xóa được… | Ngừng dùng thay vì xóa. |
| `CATALOGUE_SYSTEM_LOCKED` | Mục hệ thống này điều khiển nghiệp vụ nên không ngừng dùng được… | Chỉ đổi tên hiển thị. |
| `CF_CODE_EXISTS` | Mã trường đã được dùng cho loại đối tượng này (mã không dùng lại). | Dùng mã khác. |
| `CF_CODE_IMMUTABLE` | Mã trường và loại đối tượng không đổi được. | Tạo trường mới. |
| `CF_TYPE_LOCKED` | Trường đã có dữ liệu: không đổi kiểu dữ liệu. | Tạo trường mới, ngừng dùng trường cũ. |
| `CF_OPTION_IN_USE` | Lựa chọn đang được dùng: chỉ ngừng dùng, không xoá. | Bỏ tích **Đang dùng** của lựa chọn. |
| `CF_PII_NOT_ALLOWED` | Không khai báo số giấy tờ tuỳ thân, tài khoản ngân hàng… thành trường tuỳ chỉnh… | Dùng trường mã hoá có sẵn của CRM. |
| `CF_LOCKED_AFTER_SIGN` | Trường này đã khoá vì hợp đồng đã ký. | Sửa qua phụ lục hợp đồng. |

## Thiết lập cần làm trước

1. Rà soát các danh mục có sẵn (nguồn lead, phân khúc, lý do mất lead…) và đổi tên hiển thị cho phù hợp doanh nghiệp.
2. Xác định trường bổ sung cần thiết cho từng loại hồ sơ trước khi nhập liệu hàng loạt.

## Câu hỏi nghiệp vụ còn mở

- BQ-172 – từ khoá bị chặn cho trường tuỳ chỉnh.
- BQ-178 – xuất nhãn danh mục trong báo cáo.
- BQ-180 – danh mục lý do lead không đạt.
