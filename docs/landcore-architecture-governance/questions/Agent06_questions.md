# CÂU HỎI NGHIỆP VỤ – Agent 06 – Tài chính, thu tiền, kế toán

> Lập ngày 21/12/2026 bởi Agent 11 từ báo cáo của Agent tương ứng (docs/landcore-audit) và BUSINESS_QUESTIONS.md.
> Mẫu: QUESTION ID / Agent / Module / Vấn đề / Phương án / Cần làm rõ / Trả lời. Trạng thái quyết định: `../decisions/BUSINESS_DECISION_LOG.md`.

## LC-0601

- **QUESTION ID:** LC-0601
- **Agent:** Agent 06
- **Module:** Finance / Collection / Accounting
- **Vấn đề:** "Đã dùng ngân sách" tính thế nào?
- **Phương án:** A. Committed + Actual; B. max(Committed, Actual)
- **Cần làm rõ:** –
- **Trả lời:** phương án B → **LD-020**

## LC-0602

- **QUESTION ID:** LC-0602
- **Agent:** Agent 06
- **Module:** Finance / Collection / Accounting
- **Vấn đề:** Trần thanh toán theo luật đặt ở đâu?
- **Phương án:** A. Chính sách tenant; B. core.LegalLimit có hiệu lực
- **Cần làm rõ:** Con số chính xác?
- **Trả lời:** phương án B (OI-01) → **LD-009**

## LC-0603

- **QUESTION ID:** LC-0603
- **Agent:** Agent 06
- **Module:** Finance / Collection / Accounting
- **Vấn đề:** Chiết khấu thanh toán sớm / chuyển nhượng ảnh hưởng lịch thu?
- **Phương án:** A. Sửa lịch cũ; B. Chính sách có phiên bản, chụp vào HĐ / phụ lục
- **Cần làm rõ:** Hạch toán?
- **Trả lời:** phương án B (OI-05) → **LD-021, LD-013**

## LC-0604

- **QUESTION ID:** LC-0604
- **Agent:** Agent 06
- **Module:** Finance / Collection / Accounting
- **Vấn đề:** Hoàn tiền đi qua đâu?
- **Phương án:** A. Bán hàng chi; B. fin.Refund có duyệt
- **Cần làm rõ:** –
- **Trả lời:** phương án B → **LD-004**

## LC-0605

- **QUESTION ID:** LC-0605
- **Agent:** Agent 06
- **Module:** Finance / Collection / Accounting
- **Vấn đề:** Thanh lý HĐ: ai tính số tiền?
- **Phương án:** A. Kế toán nhập; B. Quyết toán chấm dứt từ dữ liệu
- **Cần làm rõ:** –
- **Trả lời:** phương án B → **LD-004**

## LC-0606

- **QUESTION ID:** LC-0606
- **Agent:** Agent 06
- **Module:** Finance / Collection / Accounting
- **Vấn đề:** Lãi chậm trả: theo dõi hay ghi nhận công nợ?
- **Phương án:** A. Luôn ghi công nợ; B. TRACK_ONLY mặc định, RECEIVABLE_ON_ISSUE cấu hình
- **Cần làm rõ:** Chính sách kế toán?
- **Trả lời:** phương án B (OI-05) → **LD-022**

## LC-0607

- **QUESTION ID:** LC-0607
- **Agent:** Agent 06
- **Module:** Finance / Collection / Accounting
- **Vấn đề:** Đảo phân bổ tiền khi hủy?
- **Phương án:** A. Xóa phân bổ; B. Đảo bằng chứng từ ngược
- **Cần làm rõ:** –
- **Trả lời:** phương án B → **LD-005, LD-004**

## LC-0608

- **QUESTION ID:** LC-0608
- **Agent:** Agent 06
- **Module:** Finance / Collection / Accounting
- **Vấn đề:** Doanh thu bán BĐS ghi nhận khi nào?
- **Phương án:** A. Khi ký HĐ; B. Khi thu tiền; C. Khi bàn giao
- **Cần làm rõ:** Chính sách KTT?
- **Trả lời:** phương án C – Proposed → **LD-023**
