# NHẬT KÝ QUYẾT ĐỊNH NGHIỆP VỤ (BUSINESS DECISION LOG)

> Chủ sở hữu: Agent 11 – Chief Business Architect. Ngày lập: **21/12/2026**. Phiên bản nhật ký: **1.1**.
> Vòng đời trạng thái: `Proposed → Under Review → Approved → Implemented → Verified` (hoặc `Rejected`, `Superseded`).
> Quy tắc thẩm quyền: `standards/APPROVAL_STANDARD.md`. **Agent 11 chỉ tự duyệt** mô hình dữ liệu, chủ sở hữu dữ liệu, luồng, máy trạng thái, cơ chế
> cấu hình và mặc định **không liên quan tiền / pháp lý**. Con số pháp lý → **PC**; kế toán / thuế → **KTT**; quyền, bảo mật, CSDL production → **IT**;
> định hướng sản phẩm → **Ban TGĐ**. "Verified" chỉ khi có kiểm thử thật đã chạy (xem `tests/CUSTOMIZATION_TESTS.md`).
>
> Cột **Hiện trạng code**: Có = đã có trong code trước quyết định; Một phần = có cơ chế nhưng thiếu phần quyết định yêu cầu; Chưa = cần làm.

| ID | Câu hỏi | Agent yêu cầu | Module | Vấn đề | Phương án chọn | Trạng thái | Người duyệt | Hiện trạng code | File |
|---|---|---|---|---|---|---|---|---|---|
| LD-001 | LC-1105 | A05, A11 | Bán hàng | Giữ chỗ trùng | C – khóa ngay khi tạo, có hạn; `requireApproval` | Implemented | Agent 11 | Có – gap G-B: `SAL_HOLD_POLICY.requireApproval` (mặc định false), `sal.Hold.ApprovalStatus` (V173), workflow `SAL_HOLD`, quyền `sal.hold.approve`, cọc bị chặn khi chờ duyệt (`SAL_HOLD_APPROVAL_PENDING`); test `SalesTests.HoldApproval_off_when_absent_or_false_keeps_todays_behaviour`, `SalesTests.HoldApproval_required_locks_the_unit_at_once_and_approval_decides` (modern + legacy) | WORKFLOW |
| LD-002 | LC-0305, 0404, 0508, 1101 | A03, A04, A05 | Bán hàng / Pháp lý / KT | Tách giữ chỗ / booking / cọc / HĐ / doanh thu | 5 đối tượng; không tiền trước đủ điều kiện | Implemented (cơ chế, gồm G-C); trần 5 % → Proposed | Agent 11; PC (số liệu) | Có – G-C: `POST /sal/deposits/direct` khi `SAL_SALES_FLOW.skipHold`, giữ chỗ 0 phút CONVERTED cùng transaction CSDL, lịch sử HOLD → BOOKED, cổng ≥ DEPOSIT vẫn kiểm (V174; test `Deposit_minimum_and_direct_offer_without_a_hold_keep_the_gate_and_the_history`) | CROSS_MODULE |
| LD-003 | LC-0503 | A05 | Bán hàng | Cọc quá hạn | Tự hết hạn khi chưa có tiền; không tự hủy khi đã thu | Approved; nhánh (1) Implemented | Agent 11 | Một phần – (1) có: `paymentGraceHours` (mặc định 0), `autoExpireUnpaid` (mặc định true), job `sal-deposit-expiry` hỏi Thu tiền qua `IUnpaidDepositCollection` (không tiền, không phiếu chờ) → cọc CANCELLED, GD EXPIRED, căn AVAILABLE, lịch sử "SYSTEM: quá hạn nộp cọc" (V174; test `Unpaid_deposit_offers_expire_after_the_due_date_but_never_with_money_or_a_receipt_waiting`). (2) chưa: `signExtensionMaxDays`, `sal.DepositExtension`, `sal.deposit.extend`, việc leo thang; cơ hội CRM chưa lùi về OPPORTUNITY | WORKFLOW |
| LD-004 | LC-0501, 0605 | A05, A06 | Bán hàng / Tài chính | Hủy có tiền, chấm dứt, thanh lý | Quyết toán chấm dứt dùng chung; số tiền từ điều khoản đã chụp | Approved (cơ chế); tỷ lệ phạt → theo HĐ | Agent 11 | Một phần | WORKFLOW |
| LD-005 | LC-0502, 0802 | A05, A08 | Toàn hệ thống | Trạng thái cuối, chủ sở hữu trạng thái | Một module sở hữu; trạng thái cuối bất biến | Approved | Agent 11 | Có | DATA_OWNERSHIP |
| LD-006 | LC-0504 | A05 | CRM | Hiển thị / bảo vệ khách | Khách thuộc tenant; bảo vệ cấu hình | Verified (cơ chế); số ngày → doanh nghiệp | Agent 11 | Có (bảo vệ): `CRM_PROTECTION_POLICY` {scope NONE\|SALE\|AGENCY, protectionDays 1–365, extendOnActivity}, không cấu hình = NONE; bảng `crm.CustomerProtection` (V176, RLS tenant, không xóa / không sửa người được bảo vệ); tạo khi đăng ký khách / chuyển lead / đổi người phụ trách (`crm.customer.reassign` kết thúc dòng cũ, mở dòng mới); hết hạn theo thời gian; `ICustomerProtection.CanTransactAsync` – Sales từ chối giữ chỗ `CUSTOMER_PROTECTED` (không lộ PII). Kiểm thử: `CrmProtectionTests` (NONE, SALE chặn người khác, sau reassign, hết hạn). Chưa: kéo dài bảo vệ đến khi giao dịch kết thúc; quyền `crm.customer.view` toàn tenant / che theo nhóm | DATA_OWNERSHIP |
| LD-007 | LC-0505, 0508, 0509 | A05 | CRM | Phân bổ lead, WON, phễu | Thủ công mặc định; WON khi ký HĐ; phễu theo sự kiện | (b) Verified; (a), (c) Approved | Agent 11 | (b) Có: CRM nhận sự kiện outbox `Contract.Signed` (Worker, `crm.opportunity-won-on-contract-signed`) → cơ hội gắn giao dịch thành WON, `CloseNote` "CONTRACT_SIGNED …", audit CLOSE_WON, idempotent (inbox + chỉ cơ hội đang mở); giữ chỗ / cọc không bao giờ WON; tắt bằng `CRM_OPPORTUNITY_AUTO_WON` {enabled:false}. Kiểm thử `LD007_…`. (a) phân bổ tự động: chưa; (c) phễu theo sự kiện: có | WORKFLOW |
| LD-008 | LC-0510 | A05, A06 | Hoa hồng / Tài chính | Đường chi hoa hồng | Qua `fin.PaymentRequest` | Approved; thuế khấu trừ → KTT | Agent 11; KTT | Có | DATA_OWNERSHIP |
| LD-009 | LC-0602, 1102 | A06, A11 | Platform | Ngưỡng pháp luật | `core.LegalLimit` có hiệu lực; tenant chỉ chặt hơn | Approved (cơ chế); 4 dòng mới → **Proposed** | Agent 11; **PC** | Một phần (3 dòng có) | CROSS_MODULE |
| LD-010 | LC-0401, 0402 | A04 | Pháp lý | Loại điều kiện cổng | LEGAL_MANDATORY / INTERNAL theo loại DA × SP | Approved; danh mục hồ sơ → PC | Agent 11; PC | Một phần | CROSS_MODULE |
| LD-011 | LC-0403, 1109 | A03, A04 | Pháp lý / SP / Bán hàng | Mức cổng WARN vs RESTRICT | RESTRICT lõi cho pháp lý | Approved | Agent 11 | Một phần (`onLapse=WARN` cần giới hạn) | CROSS_MODULE |
| LD-012 | LC-0405 | A04 | Pháp lý | Cảnh báo hết hạn | 90/30/7 ngày cấu hình; hết hạn mới hạ cổng | Approved | Agent 11 | Có | CROSS_MODULE |
| LD-013 | LC-0305, 0407, 0603 | A03, A04, A06 | HĐ | Chuyển nhượng HĐ | Quy trình riêng, giữ số HĐ | **Proposed** | **PC** | Chưa | WORKFLOW |
| LD-014 | LC-0301 | A03 | Pháp lý / SP | Phong tỏa căn đã bán | Lệnh phong tỏa 4 mắt | Implemented (ADR-122; chờ kiểm thử nghiệp vụ để Verified) | Agent 11 | Có – `lgl.LegalHold` (V175), luồng `LGL_HOLD` đặt / gỡ 4 mắt, `ILegalHoldQuery` chặn đổi căn, hoàn tiền, ký HĐ / phụ lục, bàn giao, mở bán lại với `LEGAL_HOLD_ACTIVE`; chuyển nhượng HĐ chưa có (LD-013); OI-19…OI-23 | WORKFLOW |
| LD-015 | LC-0302, 0303, 0308 | A03 | Sản phẩm | Mở khóa không qua guard | Mở khóa đi qua cùng guard mở bán | Implemented | Agent 11 | Có – `GovernanceInventoryTests.LD015_unlock_passes_the_release_guard_and_LD042_physical_attributes_are_locked_while_a_deal_is_active`, `AuditInventoryRulesTests.Unlocking_passes_the_same_guard_as_release_LD015` (sửa A03-L2; (c)(d) reviewDate / danh mục lý do chưa làm) | WORKFLOW |
| LD-020 | LC-0601, 1108 | A06, A07 | Ngân sách | Định nghĩa ngân sách | Budget − max(Committed, Actual) | Approved | Agent 11 | Một phần | DATA_OWNERSHIP |
| LD-021 | LC-0603 | A06 | Bán hàng / KT | Chiết khấu thanh toán sớm | Chính sách có phiên bản, chụp vào HĐ | Approved (cơ chế); hạch toán → **Proposed** | Agent 11; KTT | Chưa | CONFIGURATION |
| LD-022 | LC-0606 | A06 | Thu tiền | Lãi chậm trả | TRACK_ONLY mặc định; trần 20 % | Approved (cơ chế); ghi nhận → **Proposed** | Agent 11; KTT | Có (trần) | CROSS_MODULE |
| LD-023 | LC-0608 | A06 | Kế toán | Thời điểm doanh thu | Khi bàn giao | **Proposed** | **KTT** | Chưa | DATA_OWNERSHIP |
| LD-024 | LC-0701..0704 | A07 | Xây dựng | VAT, tạm ứng, giữ lại | Trước thuế + VAT; tỷ lệ theo HĐ | **Proposed** | **KTT**, PC | Một phần | CROSS_MODULE |
| LD-025 | LC-0705, 0706 | A07 | Xây dựng | Duyệt HĐ nhà thầu / phát sinh | Workflow theo ngưỡng | Approved | Agent 11 | Một phần | WORKFLOW |
| LD-026 | LC-0708, 0709 | A07 | Xây dựng | Mốc → trạng thái căn | Bảng ánh xạ cấu hình; không thu hồi | Approved | Agent 11 | Có – V179: `ops.MilestoneStatusMap` (block/tầng/danh sách căn); xác nhận 2 người → đẩy trạng thái thi công qua `IPropertyStatusService`; mốc đã xác nhận không thu hồi, sửa = mốc điều chỉnh mới (`CorrectsMilestoneId`); TEST `MilestoneUnitMapStageTemplateTests` | WORKFLOW |
| LD-027 | LC-0710, 0711 | A07 | Bàn giao / CSKH | Bảo hành | Từ ngày bàn giao, theo hạng mục; thời hạn → **Proposed** | Approved (cơ chế); thời hạn → PC | Agent 11; PC | Một phần | WORKFLOW |
| LD-030 | LC-0101 | A01 | Platform | Danh mục loại hình | 10 loại, chọn nhiều | Verified | Agent 11 | Có – TEST 02 | CONFIGURATION |
| LD-031 | LC-0102 | A01 | Platform | Tắt phân hệ có dữ liệu | Không xóa; chặn tạo mới phía server; giữ đọc | Verified | Agent 11 | Có – TEST 10 / 10b: dữ liệu giữ nguyên, đọc được; tạo mới → 409 `MODULE_DISABLED` (`RequiresModuleEnabled`, 30 lệnh tạo); chứng từ đang chạy vẫn xử lý; phân hệ khác không ảnh hưởng. Còn mở: OI-18 | CONFIGURATION |
| LD-032 | LC-0103 | A01 | Platform | Cấu hình cần duyệt | Tiền / pháp lý / quyền → duyệt; công thức → phiên bản | Verified | Agent 11 | Có – TEST 05, 07, 09 (quy tắc/workflow qua duyệt, có phiên bản) | CONFIGURATION |
| LD-033 | LC-0104 | A01 | Shell | Menu theo pháp nhân | Không; khác biệt bằng quy tắc | Verified | Agent 11 | Có – TEST 05 | CONFIGURATION |
| LD-034 | LC-0105, 1107 | A01, A11 | Lộ trình | Cho thuê, phí phân phối, thứ cấp | G1/G2/G3; không giả lập | Approved; ưu tiên → **Ban TGĐ** | Agent 11; Ban TGĐ | Chưa – TEST 04 xác nhận không có HĐ thuê | CONFIGURATION |
| LD-035 | LC-0106, 1106 | A01, A11 | Dự án / SP | Phân phối nhiều CĐT | `Principal` + dữ liệu nguồn | Approved | Agent 11 | Chưa – TEST 03 xác nhận không gắn được CĐT bên thứ ba | DATA_OWNERSHIP |
| LD-040 | LC-0201, 0202, 0205 | A02 | Dự án | Trạng thái dự án vs vòng đời | Độc lập; guard COMPLETED cấu hình | Approved | Agent 11 | Có | WORKFLOW |
| LD-041 | LC-0203, 0204, 0207 | A02 | Dự án | Mẫu giai đoạn | Theo loại dự án; không mở lại | Implemented | Agent 11 | Có – V179: `prj.StageTemplate` theo loại dự án (tenant sửa được); giai đoạn đã đóng không mở lại (51662), sửa = giai đoạn điều chỉnh; cờ `RequiresSecondApproval` → đóng qua luồng duyệt `PROJECT_STAGE_CLOSE` (`prj.lifecycle.approve`, người thứ hai); TEST `MilestoneUnitMapStageTemplateTests` | WORKFLOW |
| LD-042 | LC-0204, 0306 | A02, A03 | Sản phẩm | Thuộc tính, tầng | Thuộc tính SP + custom field; khóa khi có GD | Implemented | Agent 11 | Có – `GovernanceInventoryTests.LD015_unlock_passes_the_release_guard_and_LD042_physical_attributes_are_locked_while_a_deal_is_active` (`PROPERTY_LOCKED` qua `ISalesTransactionDirectory.ActiveForPropertyAsync`) | DATA_OWNERSHIP |
| LD-050 | LC-0801, 1001 | A08, A10 | Quy trình | Quy trình chuẩn + ghi đè | Danh mục chuẩn + lớp tenant | Approved | Agent 11 | Một phần – lớp ghi đè workflow/quy tắc theo pháp nhân và tenant đã kiểm (TEST 05, 06) | CONFIGURATION |
| LD-051 | LC-0901 | A09 | Dự án / KT | Dự án nhiều pháp nhân | Một bên bán / giao dịch | Approved; BCC → KTT | Agent 11; KTT | Chưa | DATA_OWNERSHIP |
| LD-052 | LC-0902 | A09 | Platform | Kiểm toán tập đoàn | Chỉ đọc, ghi nhật ký | Approved | Agent 11 | Một phần | DATA_OWNERSHIP |
| LD-053 | LC-0903 | A09 | CSDL | RCSI | Bật cho CSDL mới; production cần duyệt | **Proposed** | **IT** | Chưa | CROSS_MODULE |
| LD-054 | LC-0904 | A09 | Bảo mật | Step-up 6 quyền Critical | Thêm step-up, nâng 2 quyền | **Proposed** | **IT / ATTT** | Chưa | CROSS_MODULE |
| LD-055 | LC-1002, 1003 | A10 | Trang chủ | KPI theo mô hình | Bộ KPI theo loại hình chính | Implemented (web, một phần) | Agent 11 | Một phần – `web/src/modules/reporting/home/homeKpis.ts`: CĐT / PTDA = hàng tồn + thu tiền (`/rpt/dashboard`) + cổng pháp lý (`/lgl/risk-dashboard`); Phân phối / Sàn / Môi giới = phễu + giữ chỗ; QL tài sản / Cho thuê = tài sản (`/ast/assets`) + yêu cầu bảo trì (`/cs/tickets`), không KPI thuê; loại khác = mặc định. Thiếu: loại hình chính chỉ đọc được khi có `core.bizconfig.view` (người khác thấy bộ mặc định – cần máy chủ trả `primaryEnterpriseType` ở `/core/business-model/modules`); `AGY_COMMISSION_PAYABLE` và `COL_RATE` chưa có nguồn (ô "chưa có dữ liệu" / dùng `COL_DUE`, `COL_OVERDUE_RATIO`) | CONFIGURATION |
| LD-060 | LC-1103 | A11 | Platform | Business Rule Engine | Ghép 3 engine + điểm mở rộng | Approved; **engine Implemented** (ADR-123); G-A, G-B, G-C Implemented | Agent 11 | Một phần – engine, 6 điểm mở rộng (chỉ khai báo), mô phỏng bắt buộc, `ISBUSINESSHOURS`, nhật ký append-only; G-A (`SAL_DEPOSIT_POLICY.minAmount` → `SAL_DEPOSIT_BELOW_MIN`), G-B (`SAL_HOLD_POLICY.requireApproval`), G-C (`SAL_SALES_FLOW.skipHold`) chạy bằng tham số BizConfig. **Quy tắc Bán hàng chưa chạy qua engine** | CONFIGURATION |
| LD-061 | LC-1104 | A11 | Platform | Đổi cấu hình khi đang chạy | Ảnh chụp, không hồi tố | Verified | Agent 11 | Có – TEST 07, 08, 09 | CONFIGURATION |

## Thống kê

- Tổng: **40 quyết định**. Approved toàn phần: **23** (trong đó 5 đã Verified). Approved có điều kiện (cơ chế duyệt, phần số liệu / kế toán / ưu tiên chờ PC, KTT, Ban TGĐ
  hoặc phần triển khai còn gap): **12** (LD-002, 004, 006, 008, 009, 010, 021, 022, 027, 034, 051, 060). **Proposed** toàn phần: **5** (LD-013, 023,
  024, 053, 054).
- **Verified (1.1):** LD-030, LD-032, LD-033, LD-061 – bằng TEST 01–10 chạy thật (11/11 đạt ở SQL hiện đại và SQL 2014, `tests/CUSTOMIZATION_TESTS.md`).
  TEST 03, 04 xác nhận các khoảng trống của LD-035, LD-034 (không phải lỗi; là chức năng chưa có).
- **Verified (1.2):** LD-031 – khoảng trống BQ-264 đã làm: server chặn tạo mới khi phân hệ tắt (409 `MODULE_DISABLED`); TEST 10 / 10b đạt ở cả hai chế độ SQL.

## Lịch sử phiên bản nhật ký

| Phiên bản | Ngày | Thay đổi | Người |
|---|---|---|---|
| 1.0 | 21/12/2026 | Lập 40 quyết định từ câu hỏi của A01–A10 và Agent 11 | Agent 11 |
| 1.1 | 21/12/2026 | Cập nhật theo TEST 01–10: 4 quyết định Verified, 3 khoảng trống được xác nhận; thêm OI-15..17 | Agent 11 |
| 1.2 | 21/12/2026 | Triển khai gap G-A, G-C (LD-060, LD-002) và nhánh (1) của LD-003 – migration V174, có test tích hợp | Agent 11 |
