# Trợ lý AI và quản trị AI

- **Trợ lý AI**: nút **Trợ lý AI** trên thanh đầu trang của ứng dụng nội bộ. Hỏi về dữ liệu bạn được phép xem; trợ lý **chỉ tra cứu và gợi ý, không duyệt, không ghi dữ liệu**,
  luôn theo đúng quyền của người hỏi. Câu trả lời chỉ để tham khảo – kiểm tra lại trên màn hình nghiệp vụ trước khi quyết định.
- **Bản nháp do AI gợi ý** trong nghiệp vụ: **Soạn trả lời** ticket CSKH, **Soạn tin nhắc nợ** ở công nợ. AI không gửi tin; người dùng kiểm tra, sửa rồi mới gửi.
- **Quản trị AI**: công tắc bật / tắt, nhà cung cấp, mô hình, hồ sơ sử dụng, ngân sách tháng, chính sách dữ liệu.
  AI chỉ chạy khi **đang bật**, có **chính sách dữ liệu đã duyệt** và **còn ngân sách tháng**.

## Ai sử dụng

| Việc | Quyền |
|---|---|
| Dùng trợ lý AI | `ai.assistant.use` |
| Bật / tắt AI, nhà cung cấp, mô hình, hồ sơ, ngân sách | `ai.admin.manage` (trọng yếu, xác thực lại) |
| Lập chính sách dữ liệu gửi tới nhà cung cấp AI | `ai.datapolicy.manage` |
| Duyệt chính sách dữ liệu AI (quy trình AI_DATA_POLICY) | `ai.datapolicy.approve` (trọng yếu) |
| Xem chi phí và nhật ký sử dụng AI | `ai.usage.view` |

## Màn hình chính

| Màn hình | Đường dẫn |
|---|---|
| Bảng **Trợ lý AI**: **Cuộc trò chuyện mới**, **Lịch sử trò chuyện**, ô **Nhập câu hỏi…** | nút **Trợ lý AI** ở đầu trang (mọi màn hình nội bộ) |
| **Quản trị AI** (Trí tuệ nhân tạo (AI)) – thẻ **Bật/tắt**, **Nhà cung cấp**, **Mô hình**, **Hồ sơ sử dụng**, **Ngân sách & sử dụng**, **Chính sách dữ liệu** | Quản trị hệ thống → **Trí tuệ nhân tạo (AI)** (`/app/admin/ai`) |

## Các thao tác chính

### Hỏi trợ lý AI
1. Bấm **Trợ lý AI**. Bảng hiển thị **Đang xem: …** (trợ lý biết màn hình bạn đang mở).
2. Nhập câu hỏi, ví dụ "Công nợ quá hạn của dự án?", "Ticket nào sắp quá hạn?", bấm **Gửi**.
3. Câu trả lời ghi **Trả lời bởi** và **Nguồn dữ liệu**. Thông tin cá nhân có thể bị che. **Cuộc trò chuyện mới** để bắt đầu lại; xem lại ở **Lịch sử trò chuyện**.

### Dùng bản nháp do AI gợi ý
1. Trong ticket CSKH bấm **Soạn trả lời**; ở **Công nợ theo đợt** bấm **Soạn tin nhắc nợ**.
2. Đọc kỹ bản nháp (nhãn "Bản nháp do AI gợi ý – kiểm tra trước khi gửi"), sửa, rồi gửi bằng thao tác thông thường hoặc **Sao chép**.

### Khai báo nhà cung cấp và mô hình
1. Thẻ **Nhà cung cấp**, **Thêm nhà cung cấp**: **Tên**, **Tên bí mật chứa khóa API**, **Nơi xử lý dữ liệu**, **Địa chỉ API (tùy chọn, https)**; bấm **Tạo**.
   Không nhập khóa API ở đây: quản trị hạ tầng lưu khóa trong kho bí mật của máy chủ. Cột **Khóa API** cho biết đã có trong kho bí mật hay chưa.
2. Thẻ **Mô hình**, **Thêm mô hình**: **Nhà cung cấp**, **Mã mô hình**, **Số token đầu ra tối đa**, giá đầu vào / đầu ra / cache theo 1 triệu token, **Tiền tệ**, **Khả năng (JSON)**. **Ngừng** / **Bật** từng mô hình.

### Cấu hình hồ sơ sử dụng
1. Thẻ **Hồ sơ sử dụng**: **Mã hồ sơ**, **Mô hình chính**, **Mức dữ liệu tối đa** được gửi, **Mô hình dự phòng**, **Thời gian chờ (giây)**; bấm **Tạo / cập nhật hồ sơ**.

### Đặt ngân sách và theo dõi chi phí
1. Thẻ **Ngân sách & sử dụng**: chọn **Tháng**, **Hạn mức**, **Ngưỡng cảnh báo (%)**; bấm **Đặt ngân sách**. Chưa đặt ngân sách thì AI bị chặn.
2. Xem **Chi phí sử dụng** theo **Tính năng**, **Mô hình**, **Lượt gọi**, **Chi phí**.

### Lập và duyệt chính sách dữ liệu AI
1. Thẻ **Chính sách dữ liệu**, **Lập chính sách mới**: **Mức dữ liệu**, **Ghi nội dung**, **Lưu hội thoại (ngày)**, **Ghi chú**; **Lưu nháp**, rồi **Gửi duyệt**.
2. Người khác có quyền duyệt phê duyệt trong **Hộp duyệt**; người lập và người gửi không tự duyệt.

### Bật / tắt AI toàn doanh nghiệp
1. Thẻ **Bật/tắt**: nhập **Lý do**, bấm **Tắt AI** hoặc **Bật AI** (xác thực lại).

## Phê duyệt và kiểm soát bốn mắt

| Việc | Kiểm soát |
|---|---|
| Chính sách dữ liệu AI | Quy trình AI_DATA_POLICY; người duyệt khác người lập / gửi |
| Trợ lý AI | Chỉ đọc theo quyền người hỏi; không duyệt, không ghi; dữ liệu nhạy cảm và trường tuỳ chỉnh nhạy cảm không gửi cho AI |
| Bật / tắt, nhà cung cấp, ngân sách | Quyền trọng yếu, xác thực lại; có lý do |

## Lỗi thường gặp

| Mã lỗi | Thông báo trên màn hình | Cách xử lý |
|---|---|---|
| `INVALID_TRANSITION` | Trạng thái hồ sơ không cho phép thao tác này. | Tải lại. |
| `FORBIDDEN` | Bạn không có quyền thực hiện thao tác này. | Xin quyền `ai.assistant.use`. |

Các lỗi AI (AI_…) chưa có bản dịch riêng; màn hình hiện thông báo máy chủ:

| Mã (máy chủ) | Thông báo | Cách xử lý |
|---|---|---|
| AI_DISABLED | Trợ lý AI đang tắt cho doanh nghiệp này | Quản trị viên bật AI. |
| AI_DATA_POLICY_NOT_CONFIGURED | (chưa có chính sách dữ liệu đã duyệt) | Lập và duyệt chính sách dữ liệu. |
| AI_BUDGET_NOT_CONFIGURED | Chưa đặt ngân sách AI cho tháng … | Đặt ngân sách tháng. |
| AI_BUDGET_EXCEEDED | Đã dùng hết ngân sách AI tháng … | Điều chỉnh ngân sách hoặc chờ tháng sau. |
| AI_PROFILE_NOT_CONFIGURED | Chưa cấu hình hồ sơ mô hình AI '…'. | Tạo hồ sơ sử dụng. |
| AI_DATA_CLASS_NOT_ALLOWED | Hồ sơ AI '…' không được gửi dữ liệu mức … | Nâng mức dữ liệu tối đa (nếu chính sách cho phép). |
| AI_CONVERSATION_CLOSED | Hội thoại đã đóng; hãy mở hội thoại mới. | Bấm **Cuộc trò chuyện mới**. |
| AI_PROVIDER_ERROR / AI_PROVIDER_UNAVAILABLE | Nhà cung cấp AI từ chối / không phản hồi | Kiểm tra cấu hình, thử lại sau; báo quản trị hạ tầng kèm mã truy vết. |

## Thiết lập cần làm trước

1. Quản trị hạ tầng lưu khóa API của nhà cung cấp trong kho bí mật máy chủ.
2. Khai báo nhà cung cấp, mô hình, hồ sơ sử dụng.
3. Lập và duyệt chính sách dữ liệu (quy trình AI_DATA_POLICY).
4. Đặt ngân sách tháng; bật AI; gán quyền `ai.assistant.use`.

## Câu hỏi nghiệp vụ còn mở

- BQ-45 – gửi dữ liệu nghiệp vụ / cá nhân tới nhà cung cấp AI nước ngoài.
- BQ-169 – phạm vi dữ liệu dùng cho bản nháp AI.
