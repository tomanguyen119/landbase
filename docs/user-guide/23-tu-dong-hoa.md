# Tự động hoá: tin nhắn định kỳ và quy tắc tự động hoá

Hai công cụ:

- **Tự động hoá tin nhắn**: ba loại tin định kỳ có sẵn – chúc mừng sinh nhật khách hàng, nhắc lịch thanh toán, nhắc lịch hẹn bàn giao nhà – gửi mỗi ngày một lần vào giờ đã chọn qua SMS / Zalo.
  Mỗi khách chỉ nhận một tin cho mỗi dịp và chỉ khi đã đồng ý nhận tin. Tin nhắn không thay đổi công nợ hay trạng thái bàn giao.
- **Quy tắc tự động hoá**: "Khi [sự kiện] và [điều kiện] thì [hành động]". Hành động chỉ gồm **gửi tin cho khách**, **thông báo trong ứng dụng**, **tạo việc cần làm**
  và **cập nhật trường** trong danh sách cho phép (mức ưu tiên lead, gắn nhãn lead, ghi chú hệ thống) – không bao giờ duyệt, đổi giá, ghi sổ, chuyển tiền, đổi trạng thái căn hay xoá dữ liệu.
  Quy tắc chỉ chạy sau khi **một người khác người soạn kích hoạt**.

## Ai sử dụng

| Việc | Quyền |
|---|---|
| Cấu hình và chạy tin nhắn định kỳ; xem kết nối SMS / Zalo, gửi tin thử | `core.messaging.manage` (nhạy cảm, chỉ người thật) |
| Xem quy tắc tự động hoá và nhật ký thực thi | `automation.rule.view` |
| Soạn / sửa / trình / tạm dừng quy tắc, chạy thử với dữ liệu gần đây | `automation.rule.manage` |
| Kích hoạt (khác người soạn / trình), từ chối, chạy lại quy tắc | `automation.rule.activate` (trọng yếu) |

## Màn hình chính

| Màn hình | Đường dẫn |
|---|---|
| **Tự động hoá tin nhắn** (Tự động hoá tin nhắn SMS / Zalo) | Quản trị hệ thống → **Tự động hoá tin nhắn** (`/app/admin/automations`) |
| **Quy tắc tự động hoá** – danh sách, **Giờ yên lặng và giới hạn gửi tin**, chi tiết quy tắc, **Nhật ký thực thi** | Quản trị hệ thống → **Quy tắc tự động hoá** (`/app/admin/automation-rules`) |

## Các thao tác chính

### Bật tin nhắn định kỳ
1. Mở **Tự động hoá tin nhắn**, chọn dịp (sinh nhật, nhắc lịch thanh toán, nhắc lịch hẹn bàn giao).
2. Tích **Bật tự động gửi**, chọn **Kênh**, **Giờ gửi**; nhập **Nội dung SMS** (đúng mẫu brandname đã đăng ký) hoặc **Mã mẫu ZNS đã được Zalo duyệt**; dùng **Biến điền sẵn**; bấm **Lưu**.
3. Muốn gửi ngay cho khách đến hạn hôm nay: **Chạy ngay** (mỗi khách vẫn chỉ nhận một lần). Xem kết quả đã gửi / lỗi / bỏ qua.

### Cấu hình giờ yên lặng và giới hạn gửi
1. Ở **Quy tắc tự động hoá**, phần **Giờ yên lặng và giới hạn gửi tin**: đặt giờ bắt đầu (18–22 giờ), kết thúc (6–9 giờ), số tin tối đa mỗi giờ (1–1000),
   tích **Cho phép tin chăm sóc (không quảng cáo) trong giờ yên lặng** nếu cần; bấm **Lưu**. Tin quảng cáo không bao giờ gửi trong giờ yên lặng.

### Tạo quy tắc tự động hoá
1. Bấm **Tạo quy tắc**: **Tên quy tắc**, **Mô tả**, phạm vi pháp nhân / dự án (không đổi được sau khi tạo).
2. **Khi**: chọn **Sự kiện** (theo phân hệ: Khách hàng tiềm năng, Bán hàng, Hợp đồng, Thu tiền, Chăm sóc khách hàng, Bàn giao, Sản phẩm). Sự kiện theo lịch được kiểm tra mỗi phút.
3. **Và điều kiện**: **Thêm điều kiện** (**Trường**, **Phép so sánh**, **Giá trị**) hoặc **Thêm nhóm điều kiện**, chọn **Cách kết hợp** (VÀ / HOẶC). Không có điều kiện: chạy với mọi sự kiện.
4. **Thì**: **Thêm hành động** – **Gửi tin cho khách** (kênh, **Mục đích** Chăm sóc / dịch vụ hoặc Tiếp thị, mẫu), **Thông báo trong ứng dụng** (**Người nhận**: người phụ trách, quản lý trực tiếp,
   một người dùng, mọi người có vai trò), **Tạo việc cần làm** (tiêu đề, nội dung, **Hạn xử lý (giờ)**), **Cập nhật trường**. Mỗi hành động có thể **Chờ** (tối đa 30 ngày); khi đến giờ điều kiện được kiểm tra lại.
5. Đặt **Tối đa số lần chạy mỗi giờ**, **Ghi chú thay đổi**; bấm **Lưu bản nháp**.

### Chạy thử, trình và kích hoạt
1. **Thử với dữ liệu gần đây**: chọn **Khoảng thời gian**, bấm **Thử ngay**. Chỉ đánh giá điều kiện trên sự kiện đã xảy ra – không gửi tin, không tạo việc.
2. Bấm **Trình kích hoạt**. Người khác (không soạn, sửa hoặc trình phiên bản này) bấm **Kích hoạt** hoặc **Từ chối** (lý do).
3. Khi cần: **Tạm dừng** / **Chạy lại**. Sửa quy tắc đang chạy sẽ tạo phiên bản nháp mới; phiên bản hiện tại vẫn chạy cho đến khi phiên bản mới được kích hoạt.

### Theo dõi nhật ký thực thi
1. Mở quy tắc, xem **Nhật ký thực thi**: **Thời điểm**, **Đối tượng**, **Kết quả** (Đã chạy, Bỏ qua – điều kiện / chưa đồng ý / vượt giới hạn / chống lặp, Lỗi).
2. Danh sách quy tắc hiện thống kê **24 giờ qua** (đã chạy / lỗi).

## Phê duyệt và kiểm soát bốn mắt

| Việc | Kiểm soát |
|---|---|
| Kích hoạt quy tắc tự động hoá | Người kích hoạt khác người soạn / sửa / trình; mọi thao tác ghi nhật ký kiểm toán |
| Gửi tin | Chỉ khi khách đồng ý mục đích tương ứng (`CRM_CONSENT_PURPOSES`); giờ yên lặng; giới hạn mỗi giờ |

## Lỗi thường gặp

| Mã lỗi | Thông báo trên màn hình | Cách xử lý |
|---|---|---|
| `AUTOMATION_DISABLED` | Hãy bật tự động hoá này trước khi chạy. | Tích **Bật tự động gửi**, lưu. |
| `AUTOMATION_ACTION_NOT_ALLOWED` | Hành động này không được phép trong quy tắc tự động hoá. | Chọn một trong các hành động an toàn. |
| `AUTOMATION_FIELD_NOT_ALLOWED` | Tự động hoá chỉ được cập nhật mức ưu tiên, nhãn hoặc ghi chú của lead. | Bỏ trường không cho phép. |
| `AUTOMATION_SCOPE_FIXED` | Không đổi pháp nhân / dự án của quy tắc; hãy tạo quy tắc mới. | Tạo quy tắc mới. |
| `AUTOMATION_VERSION_SUBMITTED` | Phiên bản đang chờ kích hoạt; cần từ chối trước khi sửa. | Nhờ người kích hoạt từ chối. |
| `AUTOMATION_TRIGGER_UNAVAILABLE` | Sự kiện không còn trong danh mục. | Chọn sự kiện khác. |
| `AUTOMATION_NOT_AVAILABLE` | Máy chủ chưa cài phân hệ xử lý tự động hoá này. | Báo đơn vị vận hành. |
| `MARKETING_CONSENT_NOT_CONFIGURED` | Chưa khai báo mục đích đồng ý cho tin tiếp thị tự động. | Khai báo mục đích AUTOMATION_MARKETING trong `CRM_CONSENT_PURPOSES`. |
| `SOD_VIOLATION` | Vi phạm nguyên tắc 4 mắt… | Người khác kích hoạt. |

## Thiết lập cần làm trước

1. Kết nối SMS brandname / Zalo OA (xem [Quản trị hệ thống](25-quan-tri-he-thong.md)).
2. Quy tắc `CRM_CONSENT_PURPOSES` có mục đích AUTOMATION_SERVICE / AUTOMATION_MARKETING; ghi nhận đồng ý của khách.
3. Danh mục nhãn lead (nếu dùng hành động gắn nhãn).

## Câu hỏi nghiệp vụ còn mở

- BQ-41 – kênh liên lạc khách hàng.
- BQ-161 – nhắc hạn thanh toán tự động.
- BQ-174 – mục đích đồng ý cho tự động hoá.
