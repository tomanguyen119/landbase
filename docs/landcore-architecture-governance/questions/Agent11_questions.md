# CÂU HỎI NGHIỆP VỤ – Agent 11 – Chief Business Architect (câu hỏi tự phát hiện)

> Lập ngày 21/12/2026 bởi Agent 11 từ báo cáo của Agent tương ứng (docs/landcore-audit) và BUSINESS_QUESTIONS.md.
> Mẫu: QUESTION ID / Agent / Module / Vấn đề / Phương án / Cần làm rõ / Trả lời. Trạng thái quyết định: `../decisions/BUSINESS_DECISION_LOG.md`.

## LC-1101

- **QUESTION ID:** LC-1101
- **Agent:** Agent 11
- **Module:** Toàn hệ thống
- **Vấn đề:** Thuật ngữ BOOKED trong hệ thống khác "booking" thị trường
- **Phương án:** A. Đổi tên trạng thái; B. Giữ mã, định nghĩa rõ, không có tiền
- **Cần làm rõ:** –
- **Trả lời:** phương án B → **LD-002**

## LC-1102

- **QUESTION ID:** LC-1102
- **Agent:** Agent 11
- **Module:** Toàn hệ thống
- **Vấn đề:** Trần pháp luật đang do tenant cấu hình, có thể vượt luật
- **Phương án:** A. Giữ; B. Neo core.LegalLimit
- **Cần làm rõ:** –
- **Trả lời:** phương án B → **LD-009**

## LC-1103

- **QUESTION ID:** LC-1103
- **Agent:** Agent 11
- **Module:** Toàn hệ thống
- **Vấn đề:** Cần Business Rule Engine mới?
- **Phương án:** A. Engine mới; B. Ghép 3 engine + điểm mở rộng
- **Cần làm rõ:** –
- **Trả lời:** phương án B → **LD-060**

## LC-1104

- **QUESTION ID:** LC-1104
- **Agent:** Agent 11
- **Module:** Toàn hệ thống
- **Vấn đề:** Đổi cấu hình khi giao dịch đang chạy
- **Phương án:** A. Áp cho tất cả; B. Ảnh chụp, không hồi tố
- **Cần làm rõ:** –
- **Trả lời:** phương án B → **LD-061**

## LC-1105

- **QUESTION ID:** LC-1105
- **Agent:** Agent 11
- **Module:** Toàn hệ thống
- **Vấn đề:** Chống giữ chỗ trùng (mẫu LC-001 đề bài)
- **Phương án:** A. Không hạn; B. Nhiều người cùng giữ; C. Có hạn, khóa khi tạo
- **Cần làm rõ:** –
- **Trả lời:** phương án C → **LD-001**

## LC-1106

- **QUESTION ID:** LC-1106
- **Agent:** Agent 11
- **Module:** Toàn hệ thống
- **Vấn đề:** Phân phối nhiều CĐT
- **Phương án:** A. Nhiều tenant; B. Principal
- **Cần làm rõ:** –
- **Trả lời:** phương án B → **LD-035**

## LC-1107

- **QUESTION ID:** LC-1107
- **Agent:** Agent 11
- **Module:** Toàn hệ thống
- **Vấn đề:** Cho thuê / vận hành
- **Phương án:** A. Giả lập; B. Lộ trình G1
- **Cần làm rõ:** –
- **Trả lời:** phương án B → **LD-034**

## LC-1108

- **QUESTION ID:** LC-1108
- **Agent:** Agent 11
- **Module:** Toàn hệ thống
- **Vấn đề:** Mâu thuẫn định nghĩa ngân sách A06 vs A07
- **Phương án:** A. Theo A06; B. Theo A07; C. max(Committed, Actual)
- **Cần làm rõ:** –
- **Trả lời:** phương án C → **LD-020**

## LC-1109

- **QUESTION ID:** LC-1109
- **Agent:** Agent 11
- **Module:** Toàn hệ thống
- **Vấn đề:** Mâu thuẫn mức cổng A03 vs A04
- **Phương án:** A. WARN; B. RESTRICT pháp lý, INTERNAL cấu hình
- **Cần làm rõ:** –
- **Trả lời:** phương án B → **LD-011**
