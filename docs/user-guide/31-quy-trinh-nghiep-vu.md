# Trung tâm quy trình nghiệp vụ và sơ đồ nghiệp vụ

**Trung tâm quy trình nghiệp vụ** cho biết LandCore đang vận hành những quy trình nào, theo bốn cấp:
**Doanh nghiệp → Phòng ban → Phân hệ → Giao dịch**. Mỗi quy trình có sơ đồ, và mỗi bước trả lời được: mình đang ở bước nào, phải làm gì tiếp,
dữ liệu lấy từ đâu và đi đâu, ai chịu trách nhiệm, điều kiện để hoàn thành.

Tình trạng hiện tại (cần đọc trước):

- Sơ đồ là **tài liệu mô tả** quy trình đã cài đặt trong phần mềm; quy tắc thật (trạng thái, phê duyệt, phân quyền) vẫn do máy chủ kiểm tra.
- Bước nào được mô tả theo giả định (chưa đối chiếu được với mã nguồn hoặc chưa được doanh nghiệp xác nhận) có nhãn
  **Giả định – chờ xác nhận nghiệp vụ**; phần phần mềm chưa có ghi **Chưa có trong hệ thống**. Không coi các ghi chú này là quy tắc bắt buộc.

## Ai sử dụng

| Việc | Ai | Quyền |
|---|---|---|
| Mở **Trung tâm quy trình nghiệp vụ**, xem sơ đồ, chi tiết bước, luồng dữ liệu | Mọi người dùng nội bộ (nhân viên mới, trưởng phòng, ban điều hành, quản trị) | không cần quyền riêng |
| Bấm **Mở màn hình** từ một bước | Người có quyền vào màn hình đó (giống menu) | quyền của màn hình đích |
| Nút **Sơ đồ nghiệp vụ** ở thanh trên cùng | Mọi người dùng nội bộ, trên màn hình có quy trình liên quan | không cần quyền riêng |

## Màn hình chính

| Màn hình | Đường dẫn |
|---|---|
| **Trung tâm quy trình nghiệp vụ** | Tổng quan → **Trung tâm quy trình nghiệp vụ** (`/app/processes`) |
| Một quy trình cụ thể | `/app/processes/<mã quy trình>` (đường dẫn có thể gửi cho đồng nghiệp) |
| **Sơ đồ nghiệp vụ** của màn hình đang xem | Nút **Sơ đồ nghiệp vụ** ở thanh trên cùng (chỉ hiện khi màn hình có quy trình) |

Các vùng của màn hình:

- **Chế độ xem**: **Quy trình** hoặc **Luồng dữ liệu liên module**.
- **Bộ lọc**: ô tìm kiếm (không cần gõ dấu), **Cấp**, **Phòng ban**, **Phân hệ**, **Loại hình doanh nghiệp** (chủ đầu tư, phát triển dự án,
  phân phối, sàn giao dịch, môi giới, quản lý – khai thác tài sản, cho thuê, đầu tư mua bán, tập đoàn). Quy trình không ghi loại hình áp dụng cho mọi loại hình.
- **Cây quy trình** bên trái: quy trình cấp doanh nghiệp ở gốc, bấm để đi sâu tới phòng ban, phân hệ, giao dịch.
- Bên phải: tên quy trình, vị trí trong cây (bấm để quay lên cấp trên), **Ai sử dụng**, **Dữ liệu đầu vào**, **Đầu ra**, **Phân hệ tham gia**,
  **Lưu ý** (Chưa có trong hệ thống / Giả định – chờ xác nhận / Quy tắc), **Quy trình con**, sơ đồ và **Chi tiết bước**.

Ký hiệu trên sơ đồ: hình viên thuốc – bắt đầu / kết thúc / sự kiện; chữ nhật – công việc; biểu tượng khiên – phê duyệt; hình thoi – điều kiện
rẽ nhánh; lục giác – song song; tam giác cảnh báo – ngoại lệ (hủy, hoàn tiền, tranh chấp…); viền đôi – quy trình con; viền nét đứt – bước
tùy chọn hoặc chỉ xảy ra khi có ngoại lệ. Mũi tên nét chấm là luồng dữ liệu, mũi tên đỏ nét đứt là nhánh ngoại lệ. Làn ngang là phòng ban / vai trò phụ trách.

## Các thao tác chính

### Tìm hiểu một quy trình
1. Mở Tổng quan → **Trung tâm quy trình nghiệp vụ**.
2. Chọn quy trình trong cây, hoặc gõ tên bước / phòng ban vào ô tìm kiếm, hoặc lọc theo **Phân hệ**.
3. Đọc phần đầu: ai dùng, dữ liệu vào, kết quả ra, phân hệ tham gia, lưu ý.
4. Trên sơ đồ, bấm một bước (hoặc dùng bàn phím: Tab vào sơ đồ, phím mũi tên chuyển bước, Enter mở) để xem **Chi tiết bước**: Mục đích,
   Người phụ trách, Điều kiện đầu vào, Thao tác, Dữ liệu tạo mới / cập nhật, Phân hệ tiếp nhận, Điều kiện chuyển bước, Tài liệu,
   Lỗi thường gặp và cách xử lý, Nguồn mô tả.
5. Bấm **Mở màn hình** để tới đúng màn hình làm bước đó (chỉ hiện khi bạn có quyền). Bước là quy trình con có nút **Mở quy trình con**.

### Phóng to, thu nhỏ, di chuyển sơ đồ
- Nút **Phóng to**, **Thu nhỏ**, **Vừa màn hình**, **Kích thước thật (100%)** ở góc trên bên phải sơ đồ.
- Giữ Ctrl (⌘ trên Mac) và cuộn chuột, hoặc chụm hai ngón trên bàn di chuột / màn hình cảm ứng.
- Kéo nền sơ đồ để di chuyển. Bàn phím: + / − phóng to / thu nhỏ, 0 vừa màn hình.

### Xem luồng dữ liệu giữa các phân hệ
1. Chọn chế độ xem **Luồng dữ liệu liên module**.
2. Mỗi ô là một phân hệ; mỗi mũi tên là dữ liệu phân hệ này chuyển cho phân hệ kia, nhãn ghi số bước tạo ra luồng đó.
3. Bấm một phân hệ để xem **Gửi dữ liệu tới** và **Nhận dữ liệu từ**, từng bước cụ thể; bấm tên quy trình để mở quy trình.
4. Bộ lọc (ví dụ **Loại hình doanh nghiệp**) áp dụng cho cả luồng dữ liệu.

### Xem sơ đồ nghiệp vụ ngay trên màn hình đang làm
1. Trên màn hình nghiệp vụ (ví dụ giao dịch, hợp đồng), bấm **Sơ đồ nghiệp vụ** ở thanh trên cùng.
2. Ngăn bên phải hiện sơ đồ và **hướng dẫn quy trình**: Phân hệ dùng để làm gì, Ai dùng, Dữ liệu đầu vào, Các bước, Đầu ra,
   Chuyển dữ liệu đến phân hệ, Điều kiện chuyển bước, Lỗi thường gặp và Hướng dẫn xử lý.
3. Nếu màn hình thuộc nhiều quy trình, chọn quy trình ở ô **Quy trình**. Bấm **Mở trong Trung tâm quy trình** để xem đầy đủ.

### Tiến trình nghiệp vụ của một hồ sơ
Trên trang chi tiết có thẻ **Tiến trình nghiệp vụ** (khi đã được gắn vào trang), mỗi bước có trạng thái kèm biểu tượng và chữ:
**Đã hoàn thành**, **Đang ở bước này**, **Chưa tới**, **Bị chặn**, **Lỗi / bị hủy**, **Bỏ qua / không áp dụng**. Trạng thái tính từ trạng thái
thật của hồ sơ trên máy chủ; nếu trạng thái chưa được ánh xạ, thẻ ghi rõ "chưa được ánh xạ vào sơ đồ" thay vì đoán.

## Phê duyệt và kiểm soát bốn mắt

- Trung tâm quy trình chỉ **đọc**: không tạo, sửa, duyệt hay xóa dữ liệu. Phê duyệt vẫn làm ở **Hộp duyệt** và các màn hình nghiệp vụ.
- Bước phê duyệt trên sơ đồ (biểu tượng khiên) mô tả kiểm soát bốn mắt mà máy chủ đang áp dụng; người tạo không tự duyệt hồ sơ của mình.
- Liên kết **Mở màn hình** theo đúng quyền menu của bạn; máy chủ vẫn kiểm tra quyền ở mọi thao tác.

## Lỗi thường gặp

| Thông báo | Nguyên nhân | Cách xử lý |
|---|---|---|
| Không thấy nút **Sơ đồ nghiệp vụ** | Màn hình đang xem chưa có quy trình trong danh mục. | Mở **Trung tâm quy trình nghiệp vụ** và tìm theo tên phân hệ. |
| Bạn chưa có quyền mở màn hình này. | Bước thuộc màn hình bạn không có quyền vào. | Đọc chi tiết bước; nếu cần làm bước đó, đề nghị quản trị cấp quyền theo vai trò. |
| Màn hình chi tiết – mở từ danh sách tương ứng. | Bước làm trên trang chi tiết của một hồ sơ cụ thể. | Mở danh sách (ví dụ Giao dịch), chọn hồ sơ. |
| Không tìm thấy quy trình này. | Đường dẫn cũ, danh mục quy trình đã đổi mã. | Chọn quy trình trong cây bên trái. |
| Trạng thái "…" chưa được ánh xạ vào sơ đồ | Danh mục quy trình chưa khai báo trạng thái này cho bước nào. | Báo quản trị để cập nhật danh mục quy trình. |

## Thiết lập cần làm trước

- Không cần thiết lập: danh mục quy trình đi kèm phần mềm (thư mục `web/src/platform/processes/catalog`), cập nhật theo phiên bản.
- Khi doanh nghiệp xác nhận một **giả định**, đội triển khai sửa danh mục (bỏ nhãn giả định, ghi nguồn) và phát hành lại.

## Câu hỏi nghiệp vụ còn mở

Các câu hỏi mới (chờ đánh số trong BUSINESS_QUESTIONS.md):

- Bộ lọc **Loại hình doanh nghiệp** có nên mặc định theo mô hình kinh doanh doanh nghiệp đã chọn khi khởi tạo không (cấu hình mô hình kinh doanh – ADR-112)?
- Doanh nghiệp có muốn tự sửa sơ đồ quy trình (thêm bước, đổi phòng ban) trên giao diện quản trị, hay chỉ xem danh mục chuẩn đi kèm phần mềm?
