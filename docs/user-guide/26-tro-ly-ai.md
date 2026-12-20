# Trợ lý AI và quản trị AI

- **Trợ lý AI**: nút **Trợ lý AI** trên thanh đầu trang của ứng dụng nội bộ. Hỏi về dữ liệu bạn được phép xem; trợ lý **chỉ tra cứu và gợi ý, không duyệt, không ghi dữ liệu**,
  luôn theo đúng quyền của người hỏi. Câu trả lời chỉ để tham khảo – kiểm tra lại trên màn hình nghiệp vụ trước khi quyết định.
- **Bản nháp do AI gợi ý** trong nghiệp vụ: **Soạn trả lời** ticket CSKH, **Soạn tin nhắc nợ** ở công nợ. AI không gửi tin; người dùng kiểm tra, sửa rồi mới gửi.
- **Mỗi câu trả lời được tách làm ba phần có nhãn**: **Dữ liệu nguồn** (các nguồn hệ thống trợ lý đã tra cứu theo quyền của bạn và bản ghi đang mở,
  kèm liên kết **Mở bản ghi**), **AI suy luận** (văn bản do mô hình viết) và **Cần người xác minh** (cảnh báo đối chiếu số liệu, các số liệu chưa
  đối chiếu được – được tô đánh dấu ngay trong câu trả lời – và các lưu ý khác). Nhãn đối chiếu: **Số liệu đã đối chiếu**, **Một phần số liệu chưa đối chiếu**,
  **Số liệu chưa đối chiếu**, **Không có số liệu cần đối chiếu**.
- **Quản trị AI**: thẻ **Tổng quan** (trạng thái AI, nhà cung cấp đã cấu hình khóa API, ngân sách tháng, chi phí theo tác tử, lượt gọi theo ngày),
  công tắc bật / tắt, nhà cung cấp, mô hình, hồ sơ sử dụng, ngân sách tháng, chính sách dữ liệu, tác tử & prompt, chi phí theo tác tử.
  Khóa API **không bao giờ** hiển thị: chỉ có **Đã cấu hình** / **Chưa cấu hình**.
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
| **Quản trị AI** (Trí tuệ nhân tạo (AI)) – thẻ **Tổng quan**, **Bật/tắt**, **Nhà cung cấp**, **Mô hình**, **Hồ sơ sử dụng**, **Ngân sách & sử dụng**, **Chính sách dữ liệu**, **Tác tử & prompt**, **Chi phí theo tác tử** | AI Intelligence → **Trí tuệ nhân tạo (AI)** (`/app/admin/ai`) |

## Các thao tác chính

### Hỏi trợ lý AI
1. Bấm **Trợ lý AI**. Bảng hiển thị **Đang xem: …** (trợ lý biết màn hình bạn đang mở). Phím Esc đóng bảng.
2. Nhập câu hỏi, ví dụ "Công nợ quá hạn của dự án?", "Ticket nào sắp quá hạn?", bấm **Gửi** (Enter để gửi, Shift + Enter để xuống dòng).
   Hoặc bấm một **Gợi ý câu hỏi** (chỉ hiện gợi ý mà bạn có quyền xem dữ liệu): **Tìm thửa đất**, **Thửa đất đang tranh chấp**,
   **Văn bản pháp lý sắp hết hạn**, **Tìm tài liệu theo tiêu đề**, **Công nợ quá hạn**, **Tình trạng giỏ hàng**, **Việc chờ tôi duyệt**; gợi ý cần từ khóa
   được đặt vào ô nhập để bạn gõ tiếp. **Tìm tài liệu theo tiêu đề** chỉ tìm theo tiêu đề / nhóm – trợ lý không đọc nội dung tệp.
3. Câu trả lời ghi **Trả lời bởi**, phiên bản prompt và nhãn đối chiếu số liệu, rồi ba phần **Dữ liệu nguồn**, **AI suy luận**, **Cần người xác minh**.
   Số liệu được tô đánh dấu là số **chưa đối chiếu** được với dữ liệu hệ thống: kiểm tra trên màn hình nghiệp vụ trước khi dùng.
   Câu bị từ chối (thao tác cấm) hiện nhãn từ chối, không phải câu trả lời. Thông tin cá nhân có thể bị che.
4. **Cuộc trò chuyện mới** để bắt đầu lại; xem lại ở **Lịch sử trò chuyện** (lịch sử không lưu nguồn dữ liệu của từng câu – hỏi lại để xem nguồn).

### Dùng bản nháp do AI gợi ý
1. Trong ticket CSKH bấm **Soạn trả lời**; ở **Công nợ theo đợt** bấm **Soạn tin nhắc nợ**.
2. Đọc kỹ bản nháp (nhãn "Bản nháp do AI gợi ý – kiểm tra trước khi gửi" và dấu **AI đề xuất – cần người xác minh**), sửa, rồi gửi bằng thao tác thông thường hoặc **Sao chép**.

### Khai báo nhà cung cấp và mô hình
1. Thẻ **Nhà cung cấp**, **Thêm nhà cung cấp**: **Tên**, **Tên bí mật chứa khóa API**, **Nơi xử lý dữ liệu**, **Địa chỉ API (tùy chọn, https)**; bấm **Tạo**.
   Không nhập khóa API ở đây: quản trị hạ tầng lưu khóa trong kho bí mật của máy chủ. Cột **Khóa API** cho biết đã có trong kho bí mật hay chưa.
2. Thẻ **Mô hình**, **Thêm mô hình**: **Nhà cung cấp**, **Mã mô hình**, **Số token đầu ra tối đa**, giá đầu vào / đầu ra / cache theo 1 triệu token, **Tiền tệ**, **Khả năng (JSON)**. **Ngừng** / **Bật** từng mô hình.

### Cấu hình hồ sơ sử dụng
1. Thẻ **Hồ sơ sử dụng**: **Mã hồ sơ**, **Mô hình chính**, **Mức dữ liệu tối đa** được gửi, **Mô hình dự phòng**, **Thời gian chờ (giây)**; bấm **Tạo / cập nhật hồ sơ**.

### Xem tổng quan và chất lượng AI
1. Thẻ **Tổng quan** (cần `ai.usage.view`): trạng thái AI, số nhà cung cấp **đã cấu hình** khóa API, mô hình đang dùng, chi phí tháng, thanh ngân sách
   (đã dùng, giữ chỗ, ngưỡng cảnh báo) và biểu đồ chi phí theo tác tử, lượt gọi theo ngày. **Lịch sử yêu cầu**: máy chủ hiện chỉ có số liệu tổng hợp
   (theo ngày, tác tử, người dùng, tính năng, mô hình), chưa có nhật ký từng yêu cầu.
2. **Chất lượng AI (đánh giá)**: lần chạy gần nhất theo chế độ, bảng **Theo Agent**, **Theo nhóm kiểm thử**, các ca không đạt, biểu đồ **Tỷ lệ đạt qua các lần chạy**
   và danh sách **Các lần chạy gần đây**.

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
