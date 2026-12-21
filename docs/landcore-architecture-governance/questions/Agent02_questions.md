# CÂU HỎI NGHIỆP VỤ – Agent 02 – Dự án & vòng đời dự án

> Lập ngày 21/12/2026 bởi Agent 11 từ báo cáo của Agent tương ứng (docs/landcore-audit) và BUSINESS_QUESTIONS.md.
> Mẫu: QUESTION ID / Agent / Module / Vấn đề / Phương án / Cần làm rõ / Trả lời. Trạng thái quyết định: `../decisions/BUSINESS_DECISION_LOG.md`.

## LC-0201

- **QUESTION ID:** LC-0201
- **Agent:** Agent 02
- **Module:** Project
- **Vấn đề:** Trạng thái dự án và giai đoạn vòng đời có tự đổi lẫn nhau không?
- **Phương án:** A. Đồng bộ tự động; B. Độc lập
- **Cần làm rõ:** Điều kiện để dự án COMPLETED?
- **Trả lời:** phương án B → **LD-040**

## LC-0202

- **QUESTION ID:** LC-0202
- **Agent:** Agent 02
- **Module:** Project
- **Vấn đề:** Điều kiện chuyển dự án sang COMPLETED có cấu hình được không?
- **Phương án:** A. Cố định; B. Guard cấu hình theo pháp nhân
- **Cần làm rõ:** Ai duyệt?
- **Trả lời:** phương án B → **LD-040**

## LC-0203

- **QUESTION ID:** LC-0203
- **Agent:** Agent 02
- **Module:** Project
- **Vấn đề:** Mẫu giai đoạn có khác nhau theo loại dự án (căn hộ, đất nền, KCN, nghỉ dưỡng, cho thuê)?
- **Phương án:** A. Một mẫu chung; B. Mẫu theo loại dự án, tenant sửa được
- **Cần làm rõ:** –
- **Trả lời:** phương án B → **LD-041**

## LC-0204

- **QUESTION ID:** LC-0204
- **Agent:** Agent 02
- **Module:** Project
- **Vấn đề:** Giai đoạn đã đóng có mở lại được không? Có cần người duyệt thứ hai?
- **Phương án:** A. Mở lại tự do; B. Không mở lại, tạo giai đoạn điều chỉnh; requiresSecondApproval cấu hình
- **Cần làm rõ:** –
- **Trả lời:** phương án B → **LD-041, LD-042**

## LC-0205

- **QUESTION ID:** LC-0205
- **Agent:** Agent 02
- **Module:** Project
- **Vấn đề:** Thay đổi trạng thái dự án khi đang bán có ảnh hưởng giao dịch không?
- **Phương án:** A. Hủy giao dịch; B. Không ảnh hưởng giao dịch đã ký; chặn mở bán mới khi cần
- **Cần làm rõ:** –
- **Trả lời:** phương án B → **LD-040**

## LC-0206

- **QUESTION ID:** LC-0206
- **Agent:** Agent 02
- **Module:** Project
- **Vấn đề:** Dữ liệu phương án đầu tư (ivm) liên kết dự án theo phiên bản ra sao?
- **Phương án:** A. Sửa ngược dự án; B. Liên kết phiên bản, không hồi tố
- **Cần làm rõ:** –
- **Trả lời:** phương án B → **LD-042, LD-061**

## LC-0207

- **QUESTION ID:** LC-0207
- **Agent:** Agent 02
- **Module:** Project
- **Vấn đề:** Mốc giai đoạn có cần 4 mắt không?
- **Phương án:** A. Không; B. Cấu hình requiresSecondApproval
- **Cần làm rõ:** –
- **Trả lời:** phương án B → **LD-041**

## LC-0208

- **QUESTION ID:** LC-0208
- **Agent:** Agent 02
- **Module:** Project
- **Vấn đề:** Dự án có nhiều pháp nhân tham gia?
- **Phương án:** A. Một pháp nhân; B. Một CĐT chính + pháp nhân hợp tác có vai trò
- **Cần làm rõ:** Kế toán BCC?
- **Trả lời:** phương án B → **LD-051**
