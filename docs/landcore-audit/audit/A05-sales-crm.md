# A05 – Rà soát Bán hàng & CRM (Lead → Hậu mãi)

Người thực hiện: AGENT 05 (Real Estate Sales & CRM). Phạm vi: `src/Modules/{Crm,Sales,Agency,Marketing}`, `web/src/modules/{crm,sales,agency,marketing}`.
Hợp đồng (A06) chỉ rà soát điểm bàn giao. ADR: `docs/design/adr-pending/ADR-116.md`. Migration: V169 (+ rollback).

## 1. Nghiệp vụ hiện tại

| Bước | Hiện trạng trong mã | Đánh giá |
|---|---|---|
| Lead | `crm.Lead`: tạo, gán, SLA (quy tắc), chuyển trạng thái NEW→CONTACTED→QUALIFIED→CONVERTED / LOST / UNQUALIFIED / DUPLICATE; chống trùng theo hash điện thoại / email trong dự án | Đủ, trừ phân bổ tự động |
| Khách hàng | `crm.Customer` mã hóa dữ liệu cá nhân; chống trùng theo giấy tờ / liên hệ, gộp thận trọng; cột chủ sở hữu `OwnerUserId`, `OwnerAgencyPartnerId`, `ProtectedUntil` | Cột chủ sở hữu **không có cách đặt / đổi** (trước sửa) |
| Cơ hội | `crm.Opportunity` có giai đoạn NEW…DEPOSIT, WON/LOST, lý do thua (ADR-096) | Chỉ sinh khi chuyển đổi lead, **không chuyển giai đoạn được** (trước sửa) |
| Tư vấn / Xem nhà | `crm.Activity` có loại `SITE_VISIT`, cột `OpportunityId` | `OpportunityId` gửi lên **bị bỏ qua** (trước sửa) |
| Chọn căn | Không có danh sách căn quan tâm | Thiếu (đã bổ sung) |
| Giữ chỗ | `sal.Transaction` + `sal.Hold`; unique lọc `PropertyId WHERE IsActive=1` + `UPDLOCK` ở dịch vụ trạng thái căn; cổng mở bán (A04) qua `SALES_GATE_HOLD`; căn LOCKED / tạm ngưng (A03) bị từ chối vì phải AVAILABLE | Đúng; test đua đã có |
| Báo giá / chính sách giá | Báo giá do máy tính giá M06 sinh, bảng giá duyệt qua workflow, chiết khấu bậc qua `QUOTATION_DISCOUNT`, sổ khuyến mãi (RESERVED/CONFIRMED) | Đúng; giá chốt khi chấp nhận báo giá |
| Đặt cọc | `sal.Deposit` theo `SAL_DEPOSIT_POLICY`, cổng `SALES_GATE_DEPOSIT`, tiền chỉ từ thu tiền M12 | Đúng; cờ quá hạn thanh toán có, quá hạn ký HĐ không có (đã bổ sung cờ) |
| Hủy / Đổi căn | `sal.Cancellation` (workflow `TRANSACTION_CANCEL`), `sal.Swap` (duyệt) | Hủy giao dịch đã thu tiền bị chặn có chủ đích (BQ-96) |
| Hợp đồng (A06) | `ISalesContracting`: StartDrafting / StopDrafting / MarkSigned / MarkHandedOver | Bàn giao đúng; CERTIFIED / COMPLETED / TERMINATED không ai ghi |
| Đại lý | `agy.Partner`, hợp đồng đại lý, phân bổ giỏ hàng (`AGY_NOT_ALLOCATED`), cổng đại lý chỉ thấy giao dịch của mình, bộ tính hoa hồng, bảng kê | Đúng; "đã chi" ghi tay |
| Marketing | Chiến dịch, nguồn lead, thống kê chuyển đổi chiến dịch | Đủ |
| Báo cáo | Dashboard KPI, `rpt.TargetPlan` | Thiếu phễu bán hàng / tỷ lệ theo người bán (đã bổ sung) |

## 2. Nghiệp vụ chuẩn

Lead (nguồn, chiến dịch) → đánh giá → khách hàng (một người – nhiều cơ hội, nhiều giao dịch) → cơ hội theo dự án (nhu cầu → xem nhà → đàm phán)
→ chọn căn (danh sách quan tâm, không khóa căn) → giữ chỗ có thời hạn (một người thắng) → báo giá theo chính sách hiệu lực tại thời điểm chốt →
đặt cọc (hạn thanh toán, hạn ký HĐ) → HĐMB (A06) → thu tiền theo tiến độ → bàn giao → cấp giấy chứng nhận → hậu mãi. Chủ sở hữu khách (nhân viên /
đại lý / công ty) có thời hạn bảo vệ theo quy chế; đổi chủ phải có lý do và nhật ký. Đại lý chỉ thấy khách / giao dịch của mình. Báo cáo phễu và
tỷ lệ chuyển đổi theo dự án, người bán, kỳ.

## 3. Logic sai (đã xác nhận và đã sửa)

| # | Lỗi | Bằng chứng | Sửa |
|---|---|---|---|
| L1 | Tạo hoạt động có `opportunityId` → giá trị bị bỏ, hoạt động không gắn cơ hội | `LeadService.CreateActivityAsync` không ghi cột | Ghi `OpportunityId`, khách lấy từ cơ hội, từ chối khách / lead lệch; lọc `?opportunityId=` |
| L2 | Giữ chỗ nhận `opportunityId` bất kỳ (cơ hội của khách khác / dự án khác / đã đóng) | `TransactionService.PlaceHoldAsync` | `SAL_OPPORTUNITY_MISMATCH`, `SAL_OPPORTUNITY_CLOSED`, không tồn tại → VALIDATION_ERROR |
| L3 | Quy tắc bảo vệ khách được kiểm khi giữ chỗ nhưng không có cách đặt chủ sở hữu / hạn bảo vệ → không bao giờ có hiệu lực | Không có endpoint ghi `OwnerUserId/ProtectedUntil` | `POST /crm/customers/{id}/owner` (quyền Sensitive `crm.customer.reassign`), audit `REASSIGN_OWNER` |
| L4 | Khách đã có không tạo được cơ hội mới; giai đoạn cơ hội không chuyển được; giai đoạn HOLD/DEPOSIT không theo giao dịch | Chỉ có convert / close | `POST /crm/opportunities`, `POST …/stage`, `IOpportunityDeals` tiến HOLD/DEPOSIT trong cùng giao dịch CSDL |
| L5 | Nhật ký `RECALCULATE` của bộ tính hoa hồng không có pháp nhân (người xem nhật ký mọi pháp nhân đều thấy) – A09 báo | `CommissionEngine.cs:220` | Ghi một mục / pháp nhân có dòng thay đổi |

## 4. Chức năng thiếu

- Đã bổ sung: tạo cơ hội cho khách cũ; chuyển giai đoạn; danh sách căn quan tâm; đổi chủ sở hữu khách; phễu bán hàng (`/app/sales-funnel`); cờ
  "Quá hạn ký hợp đồng" trên đặt cọc.
- Chưa làm (cần quyết định, xem §11): phân bổ lead tự động; đặt chỗ trực tuyến (cổng đại lý / khách chỉ đọc); hủy giao dịch đã thu tiền kèm hoàn /
  phạt cọc; job xử lý cọc quá hạn; trạng thái CERTIFIED / COMPLETED / TERMINATED; "đã chi hoa hồng" qua đề nghị thanh toán; cơ cấu đội bán hàng
  trong CRM (đang dùng `hr.Department`).

## 5. Dữ liệu thiếu

- `crm.OpportunityInterest` (mới, biz, RLS pháp nhân, unique (OpportunityId, PropertyId) lọc IsDeleted=0, DENY DELETE + DENY UPDATE cột khóa – V169).
- Không có cột "đội bán hàng" trên giao dịch / khách; không có ngày cấp GCN trên giao dịch; không có bảng phân bổ lead (vòng / trọng số).

## 6. Trùng lặp

- Không tạo bảng lịch xem nhà (dùng hoạt động `SITE_VISIT`), không tạo bảng KPI riêng (đã có `rpt.TargetPlan`), không tạo luồng hoàn tiền mới
  (đã có `fin.Refund` – ADR-097).
- Chống trùng lead (hash liên hệ / dự án) và khách (giấy tờ / liên hệ + gộp) đã có – không viết lại.

## 7. Vấn đề liên thông

| Điểm | Trạng thái |
|---|---|
| CRM ↔ Sales (cơ hội ↔ giao dịch) | Đã nối: giữ chỗ / cọc / đổi căn được duyệt → giai đoạn HOLD / DEPOSIT; khi còn giao dịch hiệu lực không chuyển tay (`CRM_OPPORTUNITY_HAS_ACTIVE_DEAL`). WON vẫn đóng tay (chỉ khi đã cọc – ADR-096) |
| Sales ↔ Property (A03) / Legal gate (A04) | Đúng: hold phải AVAILABLE, cổng `SALES_GATE_HOLD/DEPOSIT` → `SAL_SALES_GATE_CLOSED` |
| Sales ↔ Contract (A06) | StartDrafting / MarkSigned / MarkHandedOver đúng. Hợp đồng TERMINATED không đổi giao dịch (vẫn CONTRACT_SIGNED) |
| Sales ↔ Finance (hoàn tiền) | `fin.Refund` liên kết giao dịch nhưng hủy giao dịch đã thu tiền bị chặn → hai luồng không gặp nhau |
| Agency ↔ Finance | Bảng kê hoa hồng "đã chi" ghi tay (tham chiếu, ngày), không qua đề nghị thanh toán |
| Báo cáo | Phễu lấy số CRM qua `ICrmFunnelSource` (không truy vấn chéo schema) |

## 8. Rủi ro

| Mức | Rủi ro |
|---|---|
| H | Giao dịch đã thu cọc không hủy được trong hệ thống (khách rút / vi phạm) → xử lý ngoài hệ thống, căn kẹt BOOKED/DEPOSITED |
| H | Hợp đồng chấm dứt không chấm dứt giao dịch → căn không mở bán lại được qua luồng chuẩn, báo cáo đếm như đã ký |
| M | Không có job / cảnh báo cọc quá hạn (đã có cờ hiển thị, chưa có xử lý) |
| M | Quyền xem CRM theo pháp nhân, không theo chủ sở hữu → nhân viên thấy khách của người khác trong cùng pháp nhân |
| M | "Đã chi hoa hồng" ghi tay → lệch với chứng từ chi |
| L | Đổi căn từ cơ hội ở DEPOSIT giữ DEPOSIT trong khi giao dịch mới là HOLD (quy tắc chỉ tiến) |
| L | Phễu đếm sự kiện trong kỳ, không theo cohort – tỷ lệ có thể > 100 % khi kỳ ngắn |

## 9. Đề xuất và đã triển khai

Backend: `OpportunityService.cs`, `OpportunityDeals.cs` (+ `CrmFunnelSource`), `LeadService.cs`, `CustomerService.cs`, `CrmModule.cs`,
`CrmContracts.cs` (thêm), `TransactionService.cs`, `DepositService.cs` (cờ `IsSignOverdue`), `SwapService.cs`, `SalesIntegration.cs`,
`SalesFunnelService.cs`, `SalesModule.cs`, `SalesContracts.cs`, `CommissionEngine.cs` (audit theo pháp nhân), `CrmEndpoints.cs`, `SalesEndpoints.cs`.
CSDL: `landbase.model.mjs` (+`crm.OpportunityInterest`), V002–V004 sinh lại, `V169__crm_opportunity_interest_sales_audit.sql` + rollback.
Web: `crm/pages/OpportunityTools.tsx`, `opportunityRules.ts(+test)`, `CustomerDetailPage.tsx`, `sales/pages/SalesFunnelPage.tsx`,
`TransactionsPage.tsx`, `TransactionDetailPage.tsx`, `router.tsx`, `vi.json` (namespace `audit05` + 5 mã lỗi). Hướng dẫn: `09-crm.md`, `10-ban-hang.md`.
Endpoint mới (chỉ thêm): `POST /crm/opportunities`, `GET /crm/opportunities/{id}`, `POST /crm/opportunities/{id}/stage`,
`GET|POST /crm/opportunities/{id}/interests`, `DELETE /crm/opportunities/{id}/interests/{interestId}`, `POST /crm/customers/{id}/owner`,
`GET /sal/reports/funnel`. Quyền mới: `crm.customer.reassign` (Sensitive), `sal.report.view`.

## 10. Test case và kết quả thực tế (chạy 2026-12-21 trong worktree)

| Test | Nội dung | Kết quả |
|---|---|---|
| `SalesTests.Audit_A05_opportunity_shortlist_activities_and_stage_follow_the_deal` | Tạo cơ hội cho khách cũ, căn quan tâm (trùng → CRM_INTEREST_EXISTS, bỏ = xóa mềm, căn vẫn AVAILABLE), hoạt động SITE_VISIT gắn cơ hội (khách lệch → VALIDATION_ERROR), giai đoạn tay, giữ chỗ → HOLD, cọc → DEPOSIT, chặn chuyển tay khi có giao dịch, cơ hội lệch → SAL_OPPORTUNITY_MISMATCH, cơ hội đã đóng → SAL_OPPORTUNITY_CLOSED | PASS |
| `SalesTests.Audit_A05_accepted_price_survives_a_policy_change_and_cancel_or_swap_keep_the_opportunity_consistent` | Đổi chính sách giá sau khi chấp nhận báo giá không đổi giá giao dịch; hủy booking; đổi căn được duyệt nối cơ hội sang giao dịch mới | PASS |
| `SalesTests.Audit_A05_customer_ownership_is_audited_protected_and_agencies_see_only_their_own_deals` | Đổi chủ có lý do + audit trước/sau; bảo vệ khách → CRM_CUSTOMER_PROTECTED; đại lý F1 không thấy giao dịch F2; AGY_NOT_ALLOCATED | PASS |
| `SalesTests.Audit_A05_funnel_report_counts_leads_opportunities_holds_and_deposits` | LEAD 3, QUALIFIED 1, CONVERTED 1, OPPORTUNITY 1, SITE_VISIT 1, HOLD 2, DEPOSIT 1, CONTRACT 0; leadToCustomer 33,33; holdToDeposit 50; opportunityWin null; giá trị cọc 4.178.000.000 | PASS |
| Hồi quy liên quan: `Holds_quotations_and_deposits_…` (đua giữ chỗ), `Cancellation_and_unit_swap_…`, `Agency_partners_…`, `Opportunity_stage_changed_trigger_…`, `Deposit_money_is_recorded_…`, `Customers_keep_personal_data_…`, `Leads_close_lost_…`, `Commission_rule_forms_…`, `Commission_on_a_real_agency_deal_…`, `Sale_contract_is_drafted_…` | | PASS (tất cả) |
| `dotnet build LandBase.sln` | | 0 lỗi, 0 cảnh báo |
| `LandBase.ArchitectureTests` | | 10/10 PASS |
| `LandBase.UnitTests` | | 671/671 PASS |
| Web `tsc -b` / `vitest run` / `vite build` | | 0 lỗi / 145 tệp, 1288 test PASS / build OK |
| `node database/model/generate.mjs --check` | | Up to date |

Ghi chú: một lần chạy integration trước đó lỗi trong `ArrangeAsync` do tải máy (6 phút, ngoài phần mã A05); chạy lại đạt. Cờ `isSignOverdue`
chưa có test integration riêng (cần đồng hồ giả qua hạn ký) – đã kiểm qua build + hồi quy đặt cọc.

## 11. Giả định / Câu hỏi cần xác nhận

1. **Hủy giao dịch đã thu tiền (BQ-96)**: khả thi theo kiểu bổ sung – đề nghị hủy biến thể `WITH_MONEY` → khi duyệt: giao dịch CANCELLED, cọc
   `REFUND_PENDING` (trạng thái đã có trong mô hình), căn chờ mở bán; số hoàn / phạt do kế toán lập ở `fin.Refund` (ReasonType CANCELLATION, đã có);
   hoàn xong → cọc REFUNDED / FORFEITED. Cần chốt: tỷ lệ phạt cọc theo loại hủy, ai quyết định, căn mở bán trước hay sau khi hoàn tiền. Chưa làm.
2. **TERMINATED / CERTIFIED / COMPLETED**: đề xuất `ISalesContracting.MarkTerminatedAsync` do A06 gọi khi hợp đồng chấm dứt (căn về trạng thái nào –
   A03 quyết); CERTIFIED khi có GCN (A04/A07?); COMPLETED khi nào (thu đủ + GCN?). Cần chủ sở hữu nghiệp vụ.
3. **Cọc quá hạn**: cọc chưa thu quá `DueDate` có tự hủy / trả căn không, có ân hạn không; cọc đã thu quá `SignContractBy` xử lý thế nào. Hiện chỉ
   hiển thị cờ.
4. **Quyền xem khách theo chủ sở hữu** (nhân viên chỉ thấy khách của mình / đội mình) hay theo pháp nhân như hiện tại.
5. **Phân bổ lead tự động** (vòng tròn, theo dự án, theo tải) – có cần không, theo quy tắc nào.
6. **Thời hạn bảo vệ khách mặc định** (BQ-30) và có tự đặt khi tạo lead / giữ chỗ không.
7. **Đặt chỗ trực tuyến** cho đại lý / khách: có cho phép không, có thu tiền giữ chỗ không (BQ-12).
8. **Phễu**: theo sự kiện trong kỳ (đang làm) hay cohort.
9. **Cơ hội đóng WON** tự động khi ký HĐMB hay giữ đóng tay (ADR-096); cơ hội ở DEPOSIT khi đổi căn có lùi về HOLD không.
10. **Hoa hồng "đã chi"**: nối với đề nghị thanh toán của Finance (PayeeType đại lý) thay cho ghi tay – cần A07 cung cấp sự kiện "đã chi".

## 12. Yêu cầu cho integrator / agent khác

- Integrator: chép ADR-116 vào `docs/design/00-ADR.md`, thêm dòng "README row" vào `README.md`; áp V169 sau V168.
- A01/A10: thêm mục điều hướng cho `/app/sales-funnel` (hiện vào từ nút trên màn hình Giao dịch).
- A06: gọi `ISalesContracting` khi hợp đồng TERMINATED (sau khi chốt câu hỏi 2).
- A07 (Finance): luồng hoàn tiền khi hủy có tiền (câu hỏi 1) và sự kiện đề nghị thanh toán đã chi cho hoa hồng (câu hỏi 10).
- A08: sơ đồ quy trình cơ hội ↔ giao dịch (HOLD/DEPOSIT tự tiến) và đổi chủ sở hữu khách.
- A09: kiểm tra đồng thời chung; mục audit hoa hồng đã có pháp nhân.
