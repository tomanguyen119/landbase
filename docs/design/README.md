# LandBase – Phase 2: System Design

> 16/12/2026 · Trạng thái: **bản thiết kế v0.1, chờ rà soát**. Phạm vi chi tiết: nền tảng + đợt E1–E3
> (Dự án, Pháp lý tối thiểu/Sales Gate, Sản phẩm & giá, CRM, Bán hàng, Hợp đồng, Thu tiền). Các module khác
> mới ở mức kiến trúc và danh mục, sẽ được thiết kế chi tiết theo từng đợt trong `DEVELOPMENT_ROADMAP.md`.
>
> Đầu vào: bộ phân tích Phase 1 tại [`docs/architecture`](../architecture/README.md) và phương án **P3**
> (fork có kiểm soát nền tảng ConBase + modular monolith), đã được duyệt ngày 16/12/2026.

## Danh mục tài liệu

| # | Tài liệu | Nội dung |
|---|---|---|
| 00 | [00-ADR.md](00-ADR.md) | 10 quyết định kiến trúc (ADR-001…010), trạng thái và điều kiện xem lại |
| 01 | [01-ARCHITECTURE.md](01-ARCHITECTURE.md) | C4 context/container, cấu trúc solution và module, phụ thuộc, request pipeline, quy ước, môi trường, kiểm thử kiến trúc |
| 02 | [02-DATA-MODEL.md](02-DATA-MODEL.md) | Mô hình dữ liệu nguồn chuẩn (`core`, `prj`, `lgl`, `prop`, `crm`, `sal`, `ctr`, `col`/`pay`), mã quy tắc, ERD, view `rpt`, chỉ mục |
| 03 | [03-BUSINESS-PROCESSES.md](03-BUSINESS-PROCESSES.md) | Quy trình nghiệp vụ E1–E3, máy trạng thái, ngôn ngữ chính sách bán hàng, danh mục sự kiện, sơ đồ liên thông dữ liệu |
| 05 | [05-AUTHORIZATION.md](05-AUTHORIZATION.md) | Công thức quyền, ScopeJson, Scope Resolver, RLS, quyền theo trường, danh mục quyền, vai trò mẫu, ma trận SoD |
| 06 | [06-API-SPEC.md](06-API-SPEC.md) · [openapi/landbase-e1-e3.yaml](openapi/landbase-e1-e3.yaml) | Quy ước API, mã lỗi, danh mục endpoint E1–E3, OpenAPI 3.1 |
| 07 | [07-METRIC-DICTIONARY.md](07-METRIC-DICTIONARY.md) | Từ điển chỉ số v1 (bản DRAFT, chờ ký duyệt), chiều phân tích, ánh xạ semantic layer |
| 08 | [08-UI-UX-DESIGN-SYSTEM.md](08-UI-UX-DESIGN-SYSTEM.md) | Nguyên tắc, design token, component, 3 shell, AI UX, wireframe màn hình chính |
| 09 | [09-AI-PLATFORM-DESIGN.md](09-AI-PLATFORM-DESIGN.md) | 24 thành phần AI, interface, vòng đời request, router/planner, grounding số liệu, danh mục tool, đặc tả agent, RAG, OCR, chi phí, đánh giá |
| 10 | [10-PROPERTY-LIFECYCLE-HANDOVER.md](10-PROPERTY-LIFECYCLE-HANDOVER.md) | **Change Request**: trạng thái sản phẩm 7 chiều độc lập (cấu hình, ràng buộc, lịch sử) và module M21 Bàn giao & Bảo hành (`hdo`): kế hoạch, điều kiện, lịch hẹn, kiểm tra hiện trạng, defect, biên bản, bảo hành, Agent HANDOVER |

> Số 04 để dành cho tài liệu quy trình của các đợt sau (E4+), được bổ sung khi tới đợt đó.

## Thứ tự ưu tiên khi các tài liệu mâu thuẫn

1. `BUSINESS_QUESTIONS.md`: câu trả lời đã ký của người có thẩm quyền luôn thắng.
2. `00-ADR.md`.
3. `02-DATA-MODEL.md`: nguồn chuẩn cho tên bảng, cột và trạng thái; riêng trạng thái sản phẩm và schema `hdo` thì `10-PROPERTY-LIFECYCLE-HANDOVER.md` là nguồn chuẩn.
4. Các tài liệu 03–09.

Phát hiện mâu thuẫn thì sửa tài liệu ở cấp thấp hơn và ghi vào nhật ký thay đổi bên dưới.

## Điều kiện kết thúc Phase 2 (exit gate)

Chưa được bắt đầu lập trình nghiệp vụ một module (Phase 3+) cho tới khi đủ các điều kiện sau:

- [ ] **D-01** (chiến lược repo) được duyệt chính thức.
- [ ] **D-02** (mô hình tenant) có quyết định. Nếu chưa, chỉ được làm phần không phụ thuộc mô hình tenant.
- [ ] Mọi câu hỏi mức **Chặn** của module đó trong `BUSINESS_QUESTIONS.md` đã có câu trả lời ký xác nhận. Hiện có 20 câu,
      gồm BQ-37, BQ-53, BQ-54, BQ-56, BQ-66 mới phát sinh.
- [ ] Giá trị cho các mã quy tắc của module (02 §2.1) đã được người có thẩm quyền nhập. Nếu thiếu, hệ thống báo
      `RULE_NOT_CONFIGURED`, không tự đặt giá trị mặc định.
- [ ] Từ điển chỉ số 07 được CFO/KTT/GĐKD ký phần liên quan.
- [ ] Rà soát bảo mật được thông qua cho 05 (RLS, SoD) và 09 (guardrail, chính sách dữ liệu gửi nhà cung cấp AI).

Phần **nền tảng** (Phase 3 – Foundation: fork, đổi tên, RLS, Rule Registry, AI Gateway đa nhà cung cấp, CI) không phụ
thuộc các BQ nghiệp vụ. Phần này có thể bắt đầu ngay khi D-01 được duyệt, và D-02 chỉ ảnh hưởng ở mức cấu hình.

## Nhật ký thay đổi

| Ngày | Phiên bản | Nội dung |
|---|---|---|
| 16/12/2026 | 0.1 | Bản thiết kế đầu tiên (00–03, 05–09). Bổ sung BQ-36…BQ-39 vào `BUSINESS_QUESTIONS.md`. |
| 16/12/2026 | 0.2 | Change Request trạng thái đa chiều + bàn giao/bảo hành: thêm doc 10, module M21, sửa 01/02; rà soát chéo 03/06/09 → sửa 02 (v0.2); BQ-53…BQ-70. |
