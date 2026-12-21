# DANH MỤC QUY TẮC NGHIỆP VỤ (BUSINESS RULES)

> Agent 11 · 21/12/2026. Hai loại: **Core** (CR – không cấu hình tắt được, xem `standards/LANDCORE_CORE_RULES.md`) và **Configurable** (BR – tham số
> hoặc quy tắc có phạm vi / phiên bản / duyệt). Cột **Thực thi**: Enforced = code đã chặn và có test; Partial = có một phần; Gap = chưa có.
> Mã quy tắc cấu hình là `RuleCode` trong `core.BusinessRule*` (đã có) hoặc đề xuất mới (ghi "mới").

## 1. Quy tắc lõi (CR) – trạng thái thực thi

Nội dung đầy đủ và nơi cưỡng chế: `standards/LANDCORE_CORE_RULES.md` (18 quy tắc: CR-01..05, CR-10..15, CR-20..26). Bảng dưới chỉ tóm tắt những quy tắc
**chưa thực thi đủ** và quyết định xử lý; các quy tắc còn lại ở trạng thái Enforced.

| Mã | Nội dung (rút gọn) | Thực thi | Quyết định xử lý |
|---|---|---|---|
| CR-03 | Không bán ở mức cổng pháp lý chưa mở; mức hiệu lực = min(đã duyệt, hồ sơ hiện tại) | Partial | LD-011 |
| CR-04 | Không mở bán / mở lại khi thiếu giá hiệu lực đã duyệt | Enforced (mở bán + mở khóa cùng guard) | LD-015 |
| CR-12 | Tiền thu trước bàn giao không là doanh thu | Enforced (chặn); bút toán doanh thu khi bàn giao: Gap | LD-023 |
| CR-13 | Thu tiền không vượt trần pháp luật có hiệu lực tại ngày thu | Partial (tenant có thể cấu hình vượt luật) | LD-009 |
| CR-15 | Số tiền hoàn / phạt / mất cọc tính từ dữ liệu | Partial (hủy có tiền chưa có) | LD-004 |
| CR-24 | Thao tác Critical cần người thật + xác thực lại | Partial (6 quyền chưa step-up) | LD-054 |
| CR-26 | Cấu hình không bao giờ xóa dữ liệu | Enforced (đọc); chặn tạo mới khi tắt phân hệ: Enforced (`MODULE_DISABLED`, TEST 10) | LD-031 |

## 2. Quy tắc cấu hình (BR)

| Mã | Module | Quy tắc / tham số | Phạm vi | Mặc định | Ai duyệt khi đổi | Thực thi | LD |
|---|---|---|---|---|---|---|---|
| BR-SAL-01 | Bán hàng | `SAL_HOLD_POLICY` – thời hạn, số giữ chỗ / người bán / đại lý, gia hạn | Pháp nhân, dự án | Theo seed | Workflow BUSINESS_RULE | Enforced | LD-001 |
| BR-SAL-02 | Bán hàng | `SAL_HOLD_POLICY.requireApproval` (mới) | Pháp nhân, dự án | false | Workflow | Enforced (G-B) | LD-001, LD-060 |
| BR-SAL-03 | Bán hàng | `SAL_HOLD_POLICY.allowMoney` – chỉ bật khi cổng ≥ DEPOSIT | Dự án | false | Workflow + PC | Partial | LD-002 |
| BR-SAL-04 | Bán hàng | `SAL_QUOTATION_POLICY.validityHours` | Pháp nhân, dự án | Theo seed | Workflow | Enforced | – |
| BR-SAL-05 | Bán hàng | `SAL_DISCOUNT_APPROVAL` – bậc % → cấp duyệt | Pháp nhân, dự án, loại SP | Theo seed | Workflow | Enforced | LD-060 (công ty A) |
| BR-SAL-06 | Bán hàng | `SAL_DEPOSIT_POLICY` – cơ sở tính, % tối đa, hạn nộp, hạn ký, định danh | Pháp nhân, dự án | Theo seed | Workflow | Enforced | LD-002 |
| BR-SAL-07 | Bán hàng | `SAL_DEPOSIT_POLICY.minAmount` (VND, số nguyên ≥ 0; tùy chọn) – dưới mức → `SAL_DEPOSIT_BELOW_MIN` | Pháp nhân, dự án | không (không có = như cũ) | Workflow | Enforced (G-A) | LD-060 |
| BR-SAL-08 | Bán hàng | `SAL_DEPOSIT_POLICY.paymentGraceHours` (0–720), `autoExpireUnpaid` – job `sal-deposit-expiry` (5 phút) hủy đề nghị cọc chưa thu tiền sau hết ngày hạn nộp + ân hạn, theo chính sách đang hiệu lực; không đụng cọc có tiền / phiếu thu chờ xác nhận. `signExtensionMaxDays` (mới) | Pháp nhân, dự án | 0 / true / – | Workflow | Enforced (`paymentGraceHours`, `autoExpireUnpaid`); Gap (`signExtensionMaxDays`) | LD-003 |
| BR-SAL-09 | Bán hàng | `SAL_SALES_FLOW.skipHold` – đặt cọc trực tiếp từ báo giá tham khảo đã phát hành (`POST /sal/deposits/direct`), giữ chỗ 0 phút tự sinh; cổng ≥ DEPOSIT, trần cọc, khách hàng, định danh vẫn kiểm | Pháp nhân, dự án | false (không có dòng) | Workflow | Enforced (G-C) | LD-002, LD-060 |
| BR-SAL-10 | Bán hàng | Bộ quy tắc engine `BRE.SAL.HOLD.CREATE`, `BRE.SAL.DEPOSIT.CREATE`, `BRE.SAL.DISCOUNT.APPLY` (IF / THEN, ADR-123/124) – chạy **sau** kiểm tra lõi, chỉ thêm WARN / REQUIRE_APPROVAL / BLOCK. PRICE = giá niêm yết chưa VAT; `AMOUNT_PCT_OF_PRICE` = cọc / PRICE × 100; `OCCURRED_AT` = giờ máy chủ. Cọc + REQUIRE_APPROVAL = từ chối `SAL_DEPOSIT_APPROVAL_REQUIRED` (OI-24) | Pháp nhân, dự án, loại SP | không có bộ quy tắc = ALLOW (như cũ) | Workflow BUSINESS_RULE (SALES) + mô phỏng bắt buộc | Enforced | LD-060 |
| BR-PROP-01 | Sản phẩm | `PROP_RERELEASE_POLICY` | Dự án | Theo seed | Workflow | Enforced | LD-015 |
| BR-LGL-01 | Pháp lý | `LGL_EXPIRY_ALERT_DAYS` (+ `onLapse` chỉ cho INTERNAL) | Tenant, dự án | 90/30/7, RESTRICT | Workflow + PC | Partial | LD-011, LD-012 |
| BR-LGL-02 | Pháp lý | `LGL_GATE_INTERNAL_ACTION` (mới) | Dự án | WARN | Workflow | Gap | LD-011 |
| BR-CRM-01 | CRM | `CRM_LEAD_ASSIGNMENT` | Pháp nhân, dự án | NONE (thủ công) | Workflow | Partial | LD-007 |
| BR-CRM-02 | CRM | `CRM_PROTECTION_POLICY` {`scope` NONE \| SALE \| AGENCY, `protectionDays` 1–365, `extendOnActivity`} – khách trong hạn bảo vệ của người bán / đại lý khác: giữ chỗ bị từ chối `CUSTOMER_PROTECTED`; chuyển giao qua `crm.customer.reassign` | Pháp nhân, dự án | không cấu hình = scope NONE (không bảo vệ) | Workflow | Enforced (`crm.CustomerProtection`, V176; Sales gọi `ICustomerProtection`) | LD-006 |
| BR-COL-01 | Thu tiền | `COL_PAYMENT_CAPS` | Pháp nhân | Theo seed | Workflow + PC | Partial | LD-009 |
| BR-COL-02 | Thu tiền | Chính sách phạt / lãi (`col.PenaltyPolicy`) ≤ `LegalLimit` | Pháp nhân, dự án | – | Workflow | Enforced | LD-022 |
| BR-COL-03 | Thu tiền | `COL_LATE_INTEREST_MODE` (mới) | Pháp nhân | TRACK_ONLY | KTT | Gap | LD-022 |
| BR-FIN-01 | Ngân sách | Còn lại = Budget − max(Committed, Actual). Budget = phiên bản đã duyệt; Committed = đơn mua (PO đóng: chỉ phần đã nhận) và HĐ nhà thầu còn hiệu lực (đã quyết toán: giá trị nghiệm thu); Actual = hàng đã nhận / khối lượng nghiệm thu đã duyệt / hóa đơn đã chấp nhận; Paid = phiếu chi nhà cung cấp, nhà thầu đã chi. Một định nghĩa: view `bud.vw_BudgetMeasure` (V178), module khác đọc qua `IBudgetMeasures` | – (Core của module) | – | – | Enforced | LD-020 |
| BR-FIN-02 | Ngân sách | `FIN_BUDGET_CONTROL.overBudgetAction` (ALLOW / WARN / REQUIRE_APPROVAL / BLOCK), `tolerancePct` (0–100): khi phát hành đơn mua, cho hiệu lực HĐ nhà thầu hoặc duyệt phát sinh làm Committed > Budget × (1 + tolerance). REQUIRE_APPROVAL = người duyệt chứng từ ghi lý do chấp thuận vượt (5–1000 ký tự; màn hình hỏi "Lý do vượt ngân sách"). Kiểm tra tuần tự theo dự án (khóa ứng dụng trong giao dịch) – hai cam kết đồng thời không cùng vượt được giới hạn | Pháp nhân, dự án | WARN, 0 (chưa cấu hình – không chặn, ghi nhật ký `BUDGET_WARN`) | Workflow BUSINESS_RULE (ACCOUNTING) | Enforced | LD-020, LD-060 |
| BR-FIN-03 | Tài chính | Chi hoa hồng chỉ qua đề nghị thanh toán | Core | – | – | Enforced | LD-008 |
| BR-CST-01 | Xây dựng | Duyệt HĐ nhà thầu / phát sinh theo ngưỡng (`PUR_CONTRACT`, `PUR_VARIATION`) | Pháp nhân | 1 cấp | Workflow | Partial | LD-025 |
| BR-CST-02 | Xây dựng | Ánh xạ loại mốc → trạng thái thi công căn | Dự án | – | Workflow | Partial | LD-026 |
| BR-HDO-01 | Bàn giao | Hạng mục / thời hạn bảo hành | Dự án, loại SP | **không có mặc định** (PC) | Workflow + PC | Partial | LD-027 |
| BR-PRJ-01 | Dự án | Guard COMPLETED (điều kiện hoàn thành dự án) | Pháp nhân | Theo A02 | Workflow | Enforced | LD-040 |
| BR-PRJ-02 | Dự án | Mẫu giai đoạn theo loại dự án, `requiresSecondApproval` | Tenant | Theo mẫu | Workflow | Partial | LD-041 |
| BR-ACC-01 | Kế toán | `ACC_REVENUE_RECOGNITION.trigger` | Pháp nhân | HANDOVER (Proposed) | **KTT** | Gap | LD-023 |

## 3. Quy tắc khi thêm quy tắc mới

1. Thuộc lớp nào (Core / Configurable / Custom)? Nếu là luật → `core.LegalLimit` hoặc CR, không phải BR.
2. Có điểm mở rộng tương ứng chưa (LD-060)? Không có → đề xuất điểm mới, không viết `if (tenant == …)` trong code.
3. Có ảnh hưởng tiền / pháp lý / quyền → bắt buộc workflow duyệt + mô phỏng trước khi kích hoạt.
4. Mặc định phải **an toàn** (fail-closed) và không làm đổi hành vi của tenant đang chạy.
5. Ghi vào bảng này + `BUSINESS_DECISION_LOG.md`.
