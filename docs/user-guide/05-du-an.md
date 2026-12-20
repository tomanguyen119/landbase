# Dự án

Hồ sơ dự án là gốc của sản phẩm, bảng giá, giao dịch, hợp đồng, ngân sách, thi công và bàn giao. Mỗi dự án thuộc một pháp nhân, có
**Giai đoạn**, cây **Phân khu / tòa** (phân khu, block, tòa, dãy phố, nhóm tầng) và **Thành viên** (giới hạn phạm vi dữ liệu theo dự án được giao).

## Ai sử dụng

| Việc | Ai | Quyền |
|---|---|---|
| Xem dự án, giai đoạn, phân khu | Mọi phòng ban liên quan | `prj.project.view` |
| Tạo dự án | Phát triển dự án | `prj.project.create` |
| Sửa hồ sơ dự án | Phát triển dự án | `prj.project.update` |
| Đổi trạng thái dự án (đang bán, tạm dừng…) | Ban điều hành | `prj.project.status.change` |
| Giai đoạn, cây phân khu | Phát triển dự án | `prj.structure.manage` |
| Thành viên dự án | Quản lý dự án | `prj.member.manage` |

## Màn hình chính

| Màn hình | Đường dẫn |
|---|---|
| Danh sách **Dự án** | Dự án & Sản phẩm → **Dự án** (`/app/projects`) |
| Chi tiết dự án: số liệu chính và các thẻ **Tổng quan**, **Giai đoạn & phân khu**, **Pháp lý**, **Đầu tư & ngân sách**, **Thành viên**, nút **Đổi trạng thái**, **Mở bảng hàng** | `/app/projects/{id}` |

Trên trang chi tiết dự án:

- **Tổng quan**: thông tin chung, tiến độ (số giai đoạn đã hoàn thành và cơ cấu trạng thái bán của các căn, nếu bạn được xem bảng hàng), tóm tắt cổng bán hàng.
- **Giai đoạn & phân khu**: danh sách giai đoạn và cây phân khu / tòa, nút sửa và liên kết **Cổng bán hàng**.
- **Pháp lý**: số phân khu theo từng mức cổng bán hàng; **Hồ sơ pháp lý của dự án** (cần quyền xem hồ sơ pháp lý).
- **Đầu tư & ngân sách**: **Phương án đầu tư của dự án** (cần quyền xem phương án đầu tư) – số liệu lấy từ phương án đã duyệt gần nhất, các phương án không cộng dồn; so sánh ngân sách (cần quyền xem ngân sách).
  Cơ cấu vốn và giá trị đã giải ngân chưa có dữ liệu (đề xuất CR-UI-013).
- **Thành viên**: chỉ hiện với người có quyền quản lý thành viên dự án.

Thẻ đang mở được ghi trên đường dẫn (`?tab=legal`…), có thể gửi liên kết cho người khác. Trong danh sách dự án, chọn một dòng bằng chuột hoặc phím **Enter** để mở chi tiết.

## Các thao tác chính

### Tạo dự án
1. Mở **Dự án**, bấm **Tạo dự án**.
2. Nhập **Mã dự án**, chọn **Loại hình** (Căn hộ chung cư, Nhà ở thấp tầng, Đất nền, Hỗn hợp, Nghỉ dưỡng, Thương mại, Công nghiệp, Khác),
   **Tên dự án**, **Tên viết tắt**; chọn **Tỉnh/TP**, **Phường/xã** (danh mục 2 cấp); nhập **Địa chỉ**, **Diện tích đất**, **Tổng diện tích sàn**,
   **Số căn dự kiến**, **Khởi công**, **Bàn giao dự kiến**, **Mô tả**.
3. Bấm **Lưu**. Dự án gắn với pháp nhân đang chọn ở ô **Không gian làm việc**.

### Sửa dự án
1. Mở chi tiết dự án, bấm **Sửa dự án**, sửa thông tin, bấm **Lưu**.
2. Dự án tạo trước khi có danh mục hành chính mới hiện "Cần chọn lại khi chỉnh sửa": chọn lại tỉnh / xã.

### Khai báo giai đoạn
1. Trong chi tiết dự án, phần **Giai đoạn**, bấm **Thêm giai đoạn**.
2. Nhập **Mã giai đoạn**, **Tên giai đoạn**, **Thứ tự**, **Bắt đầu dự kiến**, **Kết thúc dự kiến**, trạng thái (Kế hoạch / Đang triển khai / Hoàn thành / Đã hủy), bấm **Lưu**.

### Khai báo phân khu / tòa
1. Phần **Phân khu / tòa**, bấm **Thêm phân khu / tòa**.
2. Nhập **Mã phân khu**, **Tên phân khu**, loại (Phân khu, Block, Tòa, Dãy phố, Nhóm tầng, Khác), **Thuộc phân khu** (cấp cha), **Giai đoạn**,
   **Số tầng**, **Số tầng hầm**, **Thứ tự**, **Trạng thái**; bấm **Lưu**.
3. Mức **Cổng bán hàng** của phân khu không sửa ở đây: chỉ quyết định cổng bán hàng đã duyệt mới đổi được (xem [Pháp lý](06-phap-ly.md)).

### Đổi trạng thái dự án
1. Mở chi tiết dự án, bấm **Đổi trạng thái** (cần quyền `prj.project.status.change`).
2. Chọn **Trạng thái mới** (Lập kế hoạch, Chuẩn bị đầu tư, Đang xây dựng, Đang bán, Đang bàn giao, Hoàn thành, Tạm dừng, Đã hủy), nhập **Lý do** (bắt buộc), bấm **Lưu**.
3. Dự án đã **Hoàn thành** hoặc **Đã hủy** không đổi trạng thái được nữa (nút không hiện). Lý do và trạng thái trước / sau được ghi nhật ký.

### Xóa dự án, thêm / bỏ thành viên
Chỉ có qua API (`DELETE /api/v1/prj/projects/{id}`, `POST`/`DELETE …/members`). Màn hình chi tiết chỉ hiển thị danh sách **Thành viên** (thẻ này chỉ hiện với người có quyền quản lý thành viên dự án).

## Phê duyệt và kiểm soát bốn mắt

- Hồ sơ dự án không qua quy trình duyệt; đổi trạng thái (bắt buộc lý do) và thành viên là quyền nhạy cảm, có ghi nhật ký.
- Mở bán (cổng bán hàng) luôn qua quyết định được duyệt ở phân hệ Pháp lý.
- Xóa mềm chỉ được khi dự án chưa có sản phẩm.

## Lỗi thường gặp

| Mã lỗi | Thông báo trên màn hình | Cách xử lý |
|---|---|---|
| `INVALID_TRANSITION` | Trạng thái hồ sơ không cho phép thao tác này. | Kiểm tra trạng thái dự án / giai đoạn hiện tại. |
| `CONCURRENCY_CONFLICT` | Dữ liệu vừa được người khác cập nhật. Hãy tải lại và thử lại. | Tải lại rồi sửa lại. |
| `ROW_VERSION_REQUIRED` | Thiếu phiên bản dữ liệu. Hãy tải lại trang. | Tải lại trang. |
| `LEGAL_ENTITY_FORBIDDEN` | Pháp nhân không thuộc ngữ cảnh làm việc. | Chọn đúng pháp nhân. |

## Thiết lập cần làm trước

- Pháp nhân chủ đầu tư (xem [03-to-chuc-nhan-su.md](03-to-chuc-nhan-su.md)).
- Danh mục **Đơn vị hành chính** đã nhập.
- **Trường dữ liệu tuỳ chỉnh** cho dự án nếu cần thêm thông tin (xem [24-danh-muc-truong-tuy-chinh.md](24-danh-muc-truong-tuy-chinh.md)).

## Câu hỏi nghiệp vụ còn mở

- BQ-76 – các bước chuyển trạng thái dự án hợp lệ (PLANNING → PRE_DEVELOPMENT → …).
- BQ-02 – dự án hợp tác (BCC, liên doanh): chia doanh thu / chi phí.
- BQ-14 – diện tích dùng tính giá theo loại sản phẩm.
