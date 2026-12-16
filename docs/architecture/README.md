# LandBase – Bộ tài liệu kiến trúc (Phase 1 – Deep Analysis)

> 16/12/2026 · Trạng thái: **hoàn thành phân tích, chờ phê duyệt quyết định D-01 và trả lời các câu hỏi mức "Chặn"**.
> Chưa có mã nguồn nào được viết (đúng yêu cầu Phase 1).

| Tài liệu | Nội dung |
|---|---|
| [SYSTEM_ANALYSIS.md](SYSTEM_ANALYSIS.md) | Hiện trạng (repo LandBase rỗng), đánh giá ConBase làm tài sản nguồn, ma trận tái sử dụng, 4 phương án xây dựng, kiến trúc mục tiêu, vấn đề phát hiện |
| [DATABASE_ANALYSIS.md](DATABASE_ANALYSIS.md) | CSDL ConBase (324 bảng/28 schema), khoảng trống tài chính BĐS, định hướng schema LandBase, ràng buộc toàn vẹn, PII, RLS, lineage |
| [BUSINESS_ANALYSIS.md](BUSINESS_ANALYSIS.md) | Chuỗi giá trị CĐT, phân tích 20 phân hệ, nghiệp vụ tài chính đặc thù, Metric Dictionary khởi điểm, sự kiện nghiệp vụ, ngoại lệ |
| [AI_ARCHITECTURE.md](AI_ARCHITECTURE.md) | Đánh giá AI OS ConBase theo 24 thành phần, kiến trúc AI Platform, Gateway đa nhà cung cấp, RAG có phân quyền, Semantic Query thay Text-to-SQL, 12 Agent, đánh giá |
| [SECURITY_ANALYSIS.md](SECURITY_ANALYSIS.md) | Cơ chế kế thừa, 12 khoảng trống/lỗ hổng, mô hình phân quyền đa chiều, bảo mật AI, tuân thủ |
| [DEVELOPMENT_ROADMAP.md](DEVELOPMENT_ROADMAP.md) | Phase 2–7, đợt module E1–E9 theo thứ tự ưu tiên, việc cần làm ngay, rủi ro |
| [BUSINESS_QUESTIONS.md](BUSINESS_QUESTIONS.md) | 6 quyết định kiến trúc + 35 câu hỏi pháp lý/kế toán/thuế/vận hành cần người có thẩm quyền trả lời |

## Tóm tắt điều hành

1. **Repository `landbase` đang rỗng** – LandBase là dự án mới, không có hệ thống/dữ liệu đang vận hành để phá vỡ.
2. **ConBase** (ERP xây dựng cùng chủ sở hữu) đã có ~80k dòng C#, ~53k dòng TS, 324 bảng, ~1.000 API, ~950 test, đúng ngăn xếp yêu cầu,
   với nền bảo mật (MFA, passkey, 4 mắt, audit append-only) và AI OS (Policy Engine, Approval Center, Semantic Layer, Eval) **khớp phần lớn
   nguyên tắc AI First của LandBase**. Ước tính 55–60% năng lực nền/hỗ trợ dùng lại được.
3. **Phần lõi BĐS phải xây mới**: quỹ đất & thẩm định, pháp lý & Sales Gate, sản phẩm/bảng giá/chính sách, CRM khách cá nhân, giữ chỗ–đặt cọc–giao
   dịch, HĐ bán, lịch thanh toán & thu tiền, đại lý & hoa hồng, bàn giao/GCN, doanh thu–giá vốn theo sản phẩm, hợp nhất.
4. **Khoảng trống kỹ thuật chính**: phạm vi dữ liệu neo cứng vào dự án xây dựng, không có RLS, chưa modular, không CI/Docker, RAG chỉ từ khóa,
   không OCR, không Gemini/fallback/streaming, trợ lý chưa hiểu ngữ cảnh màn hình.
5. **Đề xuất (D-01):** fork có kiểm soát nền tảng ConBase thành kiến trúc Modular Monolith mới, re-baseline CSDL, xây phân hệ BĐS theo thứ tự
   Giỏ hàng → Bán hàng → HĐ & Thu tiền → Phân phối → Kế toán BĐS → Đầu tư & Giá vốn → Bàn giao → Tài chính tập đoàn → Điều hành.
6. **Rủi ro lớn nhất là nghiệp vụ, không phải công nghệ**: 20 câu hỏi mức "Chặn" (gồm BQ-37, BQ-53, BQ-54, BQ-56, BQ-66 bổ sung ở Phase 2) về pháp lý, kế toán, thuế, dữ liệu cá nhân phải được trả lời
   trước khi lập trình các phân hệ liên quan.

Nguồn khảo sát: `tomanguyen119/conbase` commit `395a405` (chỉ đọc, không thay đổi).
