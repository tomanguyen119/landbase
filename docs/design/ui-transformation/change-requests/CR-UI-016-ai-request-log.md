# CR-UI-016 – Nhật ký từng yêu cầu AI cho quản trị, và tham chiếu bản ghi trong câu trả lời trợ lý

| Mục | Nội dung |
|---|---|
| Trạng thái | ĐỀ XUẤT – chưa thực hiện, cần phê duyệt |
| Liên quan | Platform.AI (`ai.UsageLog`, `ai.Message`, `ChatService`), ADR-049, ADR-099, ADR-100; màn hình Quản trị AI, bảng Trợ lý AI (Agent 16, wave 2) |

## 1. Hiện trạng đã kiểm tra

- `ai.UsageLog` (kind `log`) đã ghi **mỗi lần gọi mô hình**: người dùng, pháp nhân, hội thoại, tính năng, hồ sơ, nhà cung cấp, mô hình, dự phòng,
  token, chi phí, độ trễ, `StopReason`, `TraceId`, `AgentCode`.
- API chỉ đọc bản **tổng hợp**: `GET /ai/admin/usage` (theo tính năng × mô hình) và `GET /ai/admin/usage/report` (gộp theo agent / user / legalEntity /
  feature / model / day). Không có endpoint liệt kê từng yêu cầu.
- `POST /ai/chat` trả `toolsUsed` (mã công cụ) nhưng **không** trả các bản ghi công cụ đã đọc (id / loại), nên câu trả lời chỉ liên kết được bản ghi
  đang mở (`contextStatus = VERIFIED`). Lịch sử (`GET /ai/conversations/{id}/messages`) không lưu `toolsUsed` và số liệu chưa đối chiếu.

⇒ UI hiện tại: thẻ **Tổng quan** ghi rõ "chưa có nhật ký từng yêu cầu … cần nâng cấp máy chủ" và dẫn tới **Chi phí theo tác tử** (gộp theo ngày);
phần **Dữ liệu nguồn** của câu trả lời chỉ liệt kê tên công cụ + liên kết bản ghi đang mở; câu trả lời mở từ lịch sử ghi "Nguồn dữ liệu không được lưu".
Không dữ liệu giả.

## 2. Đề xuất

1. `GET /ai/admin/usage/log?periodMonth=&agentCode=&userId=&feature=&status=&page=&pageSize=` (quyền `ai.usage.view`): đọc `ai.UsageLog`, phân trang
   `OFFSET/FETCH`, mới nhất trước; trả `createdAt, userId (+ tên qua Platform.Identity), agentCode, feature, model, fallbackFromModel, tokensIn, tokensOut,
   cost, latencyMs, stopReason, traceId`. **Không** trả nội dung câu hỏi / câu trả lời (nội dung nằm ở `ai.Message` theo chính sách lưu nội dung).
   Không cần bảng mới, không đổi lược đồ (đã có chỉ mục `TenantId, CreatedAt`).
2. (Tuỳ chọn) `ChatReply.sources: { toolCode, entityType, entityId, label }[]` – các bản ghi công cụ đã trả về trong lượt (tối đa 20), lấy từ kết quả
   công cụ phía máy chủ (không do mô hình khai báo), đã lọc theo quyền như kết quả công cụ. Web hiển thị thành liên kết trong **Dữ liệu nguồn**.
3. (Tuỳ chọn) Trả `UngroundedNumbersJson` (cột `ai.Message` đã có) trong `MessageDto` để lịch sử tô lại số liệu chưa đối chiếu – cột này chỉ có giá trị
   khi chính sách cho phép lưu nội dung. Lưu mã công cụ đã dùng của lượt cần **một cột mới** (`ai.Message.ToolCodes str1000?`) – thay đổi CSDL, cần duyệt riêng.

## 3. Tác động

Platform.AI: một truy vấn đọc + endpoint; (tuỳ chọn) mở rộng DTO trả lời. Không đổi CSDL cho mục 1, 2 và phần `UngroundedNumbersJson` của mục 3; riêng lưu mã công cụ (mục 3) cần thêm một cột.
Web: bảng **Lịch sử yêu cầu** (DataTable phân trang máy chủ) trong Quản trị AI; liên kết bản ghi trong câu trả lời.

## 4. Rủi ro

Lộ hoạt động của người dùng khác ⇒ chỉ `ai.usage.view`, ghi audit khi xem nhật ký theo người dùng; không trả nội dung. Tham chiếu bản ghi có thể lộ tên
bản ghi người hỏi không được xem ⇒ chỉ lấy từ kết quả công cụ đã chạy dưới quyền người hỏi. Bảng log lớn ⇒ bắt buộc lọc theo tháng + phân trang.

## 5. Kiểm thử

Người không có `ai.usage.view` nhận 403; tenant khác không thấy; phân trang và lọc theo tác tử / người dùng / tính năng; không có trường nội dung trong
phản hồi; (mục 2) bản ghi người hỏi không có quyền không xuất hiện trong `sources`; (mục 3) chính sách `NONE` ⇒ không trả số liệu chưa đối chiếu.
