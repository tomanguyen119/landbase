# CÂU HỎI NGHIỆP VỤ – Agent 03 – Sản phẩm & tồn kho

> Lập ngày 21/12/2026 bởi Agent 11 từ báo cáo của Agent tương ứng (docs/landcore-audit) và BUSINESS_QUESTIONS.md.
> Mẫu: QUESTION ID / Agent / Module / Vấn đề / Phương án / Cần làm rõ / Trả lời. Trạng thái quyết định: `../decisions/BUSINESS_DECISION_LOG.md`.

## LC-0301

- **QUESTION ID:** LC-0301
- **Agent:** Agent 03
- **Module:** Property
- **Vấn đề:** Căn đã bán bị tranh chấp / kê biên xử lý thế nào?
- **Phương án:** A. Đổi trạng thái căn thủ công; B. Lệnh phong tỏa pháp lý 4 mắt
- **Cần làm rõ:** Phạm vi chặn của phong tỏa?
- **Trả lời:** phương án B → **LD-014**

## LC-0302

- **QUESTION ID:** LC-0302
- **Agent:** Agent 03
- **Module:** Property
- **Vấn đề:** Mở khóa / tiếp tục bán (LOCKED/SUSPENDED → AVAILABLE) có phải qua guard mở bán?
- **Phương án:** A. Không; B. Có – cổng ≥ HOLD + giá hiệu lực
- **Cần làm rõ:** –
- **Trả lời:** phương án B (lỗi A03-L2) → **LD-015**

## LC-0303

- **QUESTION ID:** LC-0303
- **Agent:** Agent 03
- **Module:** Property
- **Vấn đề:** Tạm ngưng căn đang có giao dịch?
- **Phương án:** A. Cho phép; B. Chặn, trừ phong tỏa pháp lý
- **Cần làm rõ:** –
- **Trả lời:** phương án B → **LD-015, LD-014**

## LC-0304

- **QUESTION ID:** LC-0304
- **Agent:** Agent 03
- **Module:** Property
- **Vấn đề:** Ai được đổi trạng thái căn?
- **Phương án:** A. Mọi module; B. Property sở hữu, Sales yêu cầu qua Contracts
- **Cần làm rõ:** –
- **Trả lời:** phương án B → **LD-005**

## LC-0305

- **QUESTION ID:** LC-0305
- **Agent:** Agent 03
- **Module:** Property
- **Vấn đề:** "Booking" có phải là giữ chỗ có tiền?
- **Phương án:** A. Có; B. Không – không có tiền trước đủ điều kiện
- **Cần làm rõ:** Cách hiểu "booking" trên thị trường?
- **Trả lời:** phương án B (AS-01) → **LD-002, LD-013**

## LC-0306

- **QUESTION ID:** LC-0306
- **Agent:** Agent 03
- **Module:** Property
- **Vấn đề:** Thuộc tính căn (diện tích, tầng, hướng) sửa khi đã có giao dịch?
- **Phương án:** A. Sửa tự do; B. Chặn / cần duyệt + phụ lục
- **Cần làm rõ:** –
- **Trả lời:** phương án B → **LD-042**

## LC-0307

- **QUESTION ID:** LC-0307
- **Agent:** Agent 03
- **Module:** Property
- **Vấn đề:** Mở bán lại căn sau hủy (re-release)?
- **Phương án:** A. Tự động; B. Theo PROP_RERELEASE_POLICY + guard
- **Cần làm rõ:** –
- **Trả lời:** phương án B → **LD-015**

## LC-0308

- **QUESTION ID:** LC-0308
- **Agent:** Agent 03
- **Module:** Property
- **Vấn đề:** Căn SUSPENDED hiển thị trên bảng hàng / studio?
- **Phương án:** A. Ẩn; B. Hiện trạng thái riêng
- **Cần làm rõ:** –
- **Trả lời:** phương án B (đã thêm SUSPENDED) → **LD-015**
