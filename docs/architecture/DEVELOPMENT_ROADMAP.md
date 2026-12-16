# DEVELOPMENT_ROADMAP – Lộ trình phát triển LandBase

> Phase 1 – Deep Analysis · Phiên bản 0.1 · 16/12/2026
> Giả định lập kế hoạch: phương án **P3 (fork có kiểm soát nền tảng ConBase + modular hóa)** được duyệt (D-01); đội 6–8 kỹ sư
> (2 backend, 2 frontend, 1 fullstack/AI, 1 QA automation, 1 BA nghiệp vụ BĐS-kế toán, kiến trúc sư bán thời gian).
> Thời lượng là **ước lượng định hướng**, sẽ chốt lại sau Phase 2.

## 1. Nguyên tắc sắp thứ tự ưu tiên

1. **Lõi doanh thu trước**: Sản phẩm → Giao dịch → HĐ → Lịch thanh toán → Thu tiền là dòng tiền sống còn của CĐT và là phần ConBase không có.
2. **Nền tảng đúng trước khi nhân rộng**: Scope Resolver đa chiều, RLS, modular boundaries phải xong trước module nghiệp vụ đầu tiên
   (sửa sau rất đắt).
3. **Kế toán theo sau nghiệp vụ nguồn**: ghi nhận doanh thu/giá vốn BĐS chỉ làm khi chứng từ nguồn ổn định và câu hỏi kế toán đã được trả lời.
4. **AI theo từng lát dọc**: mỗi module ra mắt kèm công cụ AI chỉ đọc (L1) + Metric Dictionary; nâng cấp hành động khi eval đạt.
5. **Không màn hình giả**: một hạng mục chỉ "xong" khi đạt 12 tiêu chí nghiệm thu §12 của master prompt.

## 2. Lộ trình theo phase

### Phase 1 – Deep Analysis ✅ (tài liệu này)

### Phase 2 – System Design (3–4 tuần)
| # | Đầu ra | Ghi chú |
|---|---|---|
| 2.1 | Kiến trúc tổng thể + Architecture Decision Records (ADR) cho D-01…D-06 | |
| 2.2 | Mô hình dữ liệu nguồn `landbase.model` + ERD + DDL V001 (nền tảng + M06/M08/M09/M11/M12) | sinh tài liệu bảng tự động |
| 2.3 | Sơ đồ nghiệp vụ (BPMN) cho 8 luồng chính; máy trạng thái Sản phẩm/Giao dịch/HĐ/Đợt thanh toán | |
| 2.4 | Đặc tả Scope Resolver + RLS + ma trận vai trò/quyền/SoD | |
| 2.5 | API Specification (OpenAPI) cho module ưu tiên | |
| 2.6 | Business Metric Dictionary v1 được CFO/KTT/GĐKD ký duyệt | phụ thuộc BQ |
| 2.7 | UI/UX Design System (kế thừa design-system ConBase) + wireframe: giỏ hàng, booking mobile, hồ sơ khách 360, CEO dashboard, AI panel | |
| 2.8 | Thiết kế AI Platform chi tiết (Gateway, Orchestrator, RAG, guardrail) + danh mục công cụ v1 | |

**Cổng ra Phase 2:** các BQ mức *Chặn* (xem BUSINESS_QUESTIONS) đã có câu trả lời; D-01 đã duyệt.

### Phase 3 – Foundation (6–8 tuần)
| Ưu tiên | Hạng mục | Nguồn | Kích thước |
|---|---|---|---|
| F1 | Khởi tạo solution modular, CI (build/test/CodeQL/secret scan), Docker + compose (SQL Server, MinIO, Redis), Testcontainers | mới | M |
| F2 | Port SharedKernel, Data (Dapper, MigrationRunner, numbering), Audit | ConBase A | S |
| F3 | Identity (auth, MFA, passkey, phiên) – sửa SEC-02/03 | ConBase A | S |
| F4 | Organization: tập đoàn/pháp nhân (cha–con, tỷ lệ sở hữu theo hiệu lực), chi nhánh, phòng ban, kỳ kế toán | ConBase B | M |
| F5 | **Authorization v2**: Scope Resolver đa chiều, RLS, chính sách trường nhạy cảm, SoD | mới trên nền ConBase | **L** |
| F6 | Workflow: loại chứng từ đăng ký động, điều kiện mở rộng | ConBase B | M |
| F7 | Documents + `IFileStorage` (Local, S3) + ACL | ConBase B | M |
| F8 | Notifications: in-app realtime (SignalR), email, khung SMS/Zalo | ConBase B | M |
| F9 | Jobs có khóa phân tán, outbox/inbox sự kiện | ConBase C | M |
| F10 | Master data: đối tác (Partner), tiền tệ, đơn vị hành chính, danh mục dùng chung | ConBase B | S |
| F11 | AI Platform Foundation: Gateway đa nhà cung cấp (+Gemini, fallback, streaming), Prompt Registry, Policy Engine, Approval Center, Usage/Cost theo pháp nhân, Semantic Layer port | ConBase B | L |
| F12 | Web shell: layout, điều hướng, mobile nav, **AI panel toàn cục + AI Context**, i18n | ConBase B | M |

### Phase 4 – ERP Development (theo đợt; mỗi đợt kèm công cụ AI L1 + nguồn báo cáo + test)
| Đợt | Module | Phụ thuộc | Kích thước |
|---|---|---|---|
| **E1 – Giỏ hàng** | M04 Project (dự án, phase, phân khu, mốc) · **M06 Property** (sản phẩm, trạng thái, bảng giá phiên bản, chính sách, mẫu lịch thanh toán) · M05 Legal tối thiểu (Sales Gate do người xác nhận) | F* | L |
| **E2 – Bán hàng** | **M08 CRM** (khách cá nhân/tổ chức, PII mã hóa, đồng ý, lead, chống trùng) · **M09 Sales** (giữ chỗ, đặt cọc, báo giá, giao dịch, đổi căn, hủy, chuyển nhượng) · Cổng Sale mobile | E1 | L |
| **E3 – Hợp đồng & thu tiền** | **M11 Contract** phía bán (mẫu, trộn dữ liệu, kiểm tra nhất quán, ký số – tích hợp) · **M12 Collection** (lịch thanh toán, đợt theo mốc, trần thu, phiếu thu, VA/sao kê, lãi chậm trả, nhắc nợ, tuổi nợ) | E2 | L |
| **E4 – Phân phối** | **M10 Agency** (HĐ phân phối, phân giỏ, cổng đại lý, chính sách & đối soát hoa hồng) · M07 Marketing (chiến dịch, kênh, chi phí, nguồn lead) | E2 | M |
| **E5 – Kế toán BĐS** | M17: bộ TK BĐS, quy tắc định khoản cấu hình được, chiều phân tích trên bút toán, HĐĐT (tích hợp), doanh thu chưa thực hiện → ghi nhận khi bàn giao, thuế BĐS (theo BQ) | E3 | L |
| **E6 – Đầu tư & chi phí** | M03 Land & Investment (quỹ đất, thửa, GPMB, thẩm định, IRR/NPV/peak funding) · M04 ngân sách tổng mức đầu tư theo khoản mục · M15 Procurement/HĐ mua (port ConBase) · phân bổ chi phí → **giá vốn theo sản phẩm** · trích trước giá vốn | E5 | L |
| **E7 – Bàn giao & CSKH** | M13 (ticket, SLA, bàn giao, lỗi, hồ sơ GCN, quỹ bảo trì) · Cổng khách hàng · M14 giám sát thi công (port, mốc xác nhận kích hoạt đợt thanh toán) | E3, E6 | M |
| **E8 – Tài chính tập đoàn** | M18 Budget & Cash Flow (ngân sách phân kỳ, dự báo dòng tiền có thu theo lịch khách, khoản vay dự án) · M17 giao dịch nội bộ + **hợp nhất** · M16 Asset (port, BĐS đầu tư) | E5, E6 | L |
| **E9 – Điều hành** | M01 Executive Dashboard, M19 BI (nguồn + chỉ tiêu BĐS), M02/M20 hoàn thiện | E1–E8 | M |

### Phase 5 – AI Agents (chạy song song từ E2, đóng gói theo Agent)
Thứ tự đề xuất theo giá trị/rủi ro: **CRM → Sales → Collection → Executive → CFO → Contract → Property → Legal → Project → Investment → Accounting → Customer Service** (CS sau cùng vì đối mặt khách hàng bên ngoài – rủi ro cao nhất).
Mỗi Agent: system prompt có phiên bản, công cụ, quyền, guardrail, chính sách bộ nhớ, eval suite ≥ 20 ca trên CSDL thử, ngưỡng nâng cấp.

### Phase 6 – Integration Testing
Kịch bản xuyên suốt tự động (E2E + kiểm tra số liệu):
Quỹ đất→Dự án · Dự án→Sản phẩm · Marketing→Lead · Lead→Khách hàng · Khách hàng→Booking · Booking→HĐ · HĐ→Lịch thanh toán · Thu tiền→Kế toán ·
Chi phí dự án→Giá vốn sản phẩm · Doanh thu→Lợi nhuận · Tài chính→Executive Dashboard. Mỗi kịch bản kiểm tra **bất biến số liệu**
(vd Σ phân bổ phiếu thu = Σ đã thu các đợt; doanh số ký trên dashboard = Σ HĐ; Nợ = Có; tổng giá vốn phân bổ = tổng chi phí tập hợp).

### Phase 7 – Optimization & Production
Tối ưu SQL (kế hoạch truy vấn giỏ hàng/sổ cái), cache Redis, đo RLS, tối ưu chi phí AI (cache, định tuyến), kiểm thử tải (mở bán: 500 booking
đồng thời/phút – BQ-50), pentest, diễn tập sao lưu–khôi phục, tài liệu vận hành, đào tạo, chuyển đổi dữ liệu (BQ-52), UAT, go-live theo dự án thí điểm.

## 3. Danh sách công việc ưu tiên ngay sau Phase 1

| # | Việc | Người quyết định/thực hiện |
|---|---|---|
| 1 | Duyệt D-01 (phương án P3) và D-02…D-06 | Chủ sản phẩm / CTO |
| 2 | Trả lời các BQ mức *Chặn* | CFO, KTT, Pháp chế, GĐKD |
| 3 | Chọn dự án thí điểm (loại sản phẩm, quy mô, pháp nhân) | Ban điều hành |
| 4 | Xác nhận hạ tầng: on-prem/cloud, phiên bản SQL Server (2022/2025), nơi lưu dữ liệu, nhà cung cấp AI được phép | CTO, Pháp chế |
| 5 | Chọn nhà cung cấp tích hợp: HĐĐT, chữ ký số, SMS/Zalo ZNS, ngân hàng (VA) | CFO, CTO |
| 6 | Bắt đầu Phase 2 (thiết kế) cho nền tảng + E1–E3 | Đội kiến trúc |

## 4. Rủi ro dự án và biện pháp

| # | Rủi ro | Khả năng | Ảnh hưởng | Biện pháp |
|---|---|---|---|---|
| R1 | Quy tắc pháp lý/kế toán/thuế chưa chốt → làm lại | Cao | Cao | Business Questions + tham số hóa có hiệu lực theo thời gian; chuyên gia KTT/pháp chế ký duyệt đặc tả |
| R2 | Phạm vi 20 module quá lớn | Cao | Cao | Đi theo đợt E1–E9, giá trị sớm ở E1–E3; không làm song song quá 2 đợt |
| R3 | Fork lệch ConBase, lỗi bảo mật nền tảng phải sửa 2 nơi | Trung bình | Trung bình | Ghi rõ commit gốc; bảng theo dõi port; lộ trình P4 trích Base Platform |
| R4 | Chống trùng booking khi mở bán tải cao | Trung bình | Cao | Ràng buộc CSDL + khóa hàng + test tải + hàng đợi mở bán |
| R5 | AI trả lời sai số liệu làm mất niềm tin | Trung bình | Cao | Semantic Layer, grounding, eval numeric trước khi mở; nhãn loại số |
| R6 | Dữ liệu cá nhân & gửi ra nhà cung cấp AI nước ngoài | Trung bình | Cao | Chính sách dữ liệu theo tenant, che PII, tùy chọn mô hình nội bộ |
| R7 | Chuyển đổi dữ liệu từ hệ thống cũ (Excel, CRM cũ, phần mềm kế toán) | Cao | Trung bình | Bộ công cụ import có kiểm tra, chạy thử nhiều vòng, đối chiếu số dư |
| R8 | Tích hợp bên thứ ba (HĐĐT, ký số, ngân hàng) phụ thuộc hợp đồng & đặc tả | Cao | Trung bình | Adapter + môi trường sandbox; không đoán định dạng (nguyên tắc ConBase) |
| R9 | Hiệu năng RLS + Scope trên bảng lớn | Thấp | Trung bình | Đo từ Phase 3; chỉ mục phù hợp; readable secondary cho báo cáo |
| R10 | Thiếu người nghiệp vụ BĐS–kế toán trong đội | Trung bình | Cao | BA chuyên ngành bắt buộc; review định kỳ với KTT |

## 5. Định nghĩa "Xong" (áp cho mọi hạng mục)
CSDL thật + migration/rollback · API có kiểm tra đầu vào + quyền + phạm vi · frontend nối API (desktop + mobile khi áp dụng) · workflow phê duyệt
(nếu có) · audit · báo cáo/nguồn `rpt.vw_*` + chỉ tiêu trong Metric Dictionary · công cụ AI L1 · unit + integration + E2E · test vượt quyền ·
tài liệu người dùng + tài liệu kỹ thuật · không có dữ liệu giả trong luồng nghiệp vụ.
