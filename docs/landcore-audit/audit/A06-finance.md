# A06 – Rà soát Tài chính, Kế toán và Dòng tiền dự án

Agent 06 (Tài chính – Kế toán – Dòng tiền). Phạm vi: `src/Modules/{Contract,Collection,Accounting,Budget}`, `web/src/modules/{contract,collection,finance,accounting,budget}`.
Đề xuất kiến trúc: `docs/design/adr-pending/ADR-117.md`. Kiểm thử: `tests/LandBase.IntegrationTests/AuditFinanceTests.cs`.
Không có thay đổi CSDL (V170 không dùng, không cần script rollback).

Nguyên tắc: không tự đặt quy tắc kế toán. Câu hỏi kế toán chuyển sang danh sách BQ (mục 11), chờ Kế toán trưởng (KTT).

## 1. Nghiệp vụ hiện tại

| Luồng | Hiện trạng trong mã | Nguồn |
|---|---|---|
| HĐ mua bán → Lịch thanh toán | Lịch cọc (DEPOSIT) được thay bằng lịch HĐ khi ký; đợt cọc chuyển sang lịch mới, tổng = giá trị HĐ gồm VAT. Phụ lục (ADR-090) đánh dấu đợt chưa thu `SUPERSEDED`, đợt có tiền đi theo | `Collection/PaymentSchedules.cs` |
| Lịch → Phải thu | Phải thu = `AmountDue − AmountPaid − AmountWaived` theo đợt; trạng thái PENDING / PARTIALLY_PAID / PAID / OVERDUE / WAIVED | `pay.Installment`, `rpt.vw_Installment` |
| Phải thu → Phiếu thu | Phiếu thu lập → người thứ hai xác nhận (bốn mắt); kênh OFFSET dùng cho cấn trừ | `Collection/ReceiptService.cs` |
| Phiếu thu → Phân bổ | Tự phân bổ theo thứ tự đợt nếu có quy tắc `COL_ALLOCATION_ORDER`; không có thì tiền nằm chưa phân bổ, phân bổ tay qua `POST /pay/receipts/{id}/allocations` | `ReceiptService.cs` |
| Đối chiếu ngân hàng, hoàn tiền | Sao kê, đối chiếu, hoàn tiền khách hàng qua `fin.Payment` (PayeeType CUSTOMER) | `Accounting/Finance/*` (V161) |
| → Sổ cái | Quy tắc định khoản (ADR-041) lập bút toán **nháp** từ chứng từ nguồn (RECEIPT, CUSTOMER_REFUND, GOODS_RECEIPT, SUPPLIER_PAYMENT, …); ghi sổ cần người thứ hai | `PostingService.cs`, `PostingSources.cs`, `LedgerService.cs` |
| → Báo cáo | Bảng điều hành tách `SAL_CONTRACT_VALUE` / `COL_CASH_IN` / `FIN_REV_RECOGNIZED`; dòng tiền kế hoạch – thực tế `rpt.vw_CashPlan` / `vw_CashActual` | `DashboardService.cs`, `CashFlowService.cs`, `07-METRIC-DICTIONARY.md` |
| Ngân sách → Cam kết → Thực tế | Ngân sách theo phiên bản, duyệt bốn mắt; so sánh với cam kết đơn mua (M18, trước VAT); đề nghị thanh toán kiểm tra ngân sách theo số đã đề nghị (gồm VAT) | `Budget/BudgetService.cs`, `Procurement/PurchaseService.cs`, `Finance/Payments.cs` |

## 2. Nghiệp vụ chuẩn (chủ đầu tư dự án BĐS Việt Nam)

- **Bảy con số không được cộng lẫn**: giá trị HĐ (cam kết pháp lý) · doanh thu ghi nhận (kế toán, thường khi bàn giao – chờ KTT, BQ-27) ·
  tiền đã thu · phải thu còn lại · chi phí phát sinh (đã nhận hàng / nghiệm thu) · chi phí đã trả · ngân sách còn lại.
- **Tiền cọc, tiền thu theo tiến độ trước bàn giao không phải doanh thu**: là khoản người mua trả trước (tài khoản do KTT chọn).
- **Phiếu giữ chỗ, đặt cọc, HĐ đã ký** không phát sinh bút toán doanh thu.
- Phải thu phân theo tuổi nợ: chưa đến hạn / trong ân hạn / quá hạn; lãi phạt chậm trả theo điều khoản HĐ.
- Chi phí: ngân sách → cam kết (HĐ thầu, đơn mua) → phát sinh (nghiệm thu) → thanh toán → quyết toán; ngân sách còn lại so với cam kết, không so với tiền đã trả.
- Dự án: tổng mức đầu tư, cơ cấu vốn (vốn chủ / vay / tiền khách hàng), lợi nhuận dự án = doanh thu ghi nhận − giá vốn phân bổ.

## 3. Logic sai

| Mã | Mức | Mô tả | Bằng chứng | Xử lý |
|---|---|---|---|---|
| AUD06-F01 | **H** | Quy tắc định khoản `RECEIPT` được phép ghi Có tài khoản loại REVENUE mà không cảnh báo → mọi phiếu thu cọc / tiến độ thành doanh thu khi lập bút toán tự động | `PostingService.CreateRuleAsync` chỉ kiểm tra tài khoản chi tiết, không kiểm tra loại | **Đã sửa**: từ chối `GL_RULE_CUSTOMER_MONEY_AS_REVENUE` (cả `CUSTOMER_REFUND` ghi Nợ doanh thu) trừ khi KTT xác nhận (`confirmRevenueAccount`), có ghi nhật ký; UI cảnh báo + ô xác nhận. Test AUD06-03 |
| AUD06-F02 | M | Đơn mua `CLOSED` khi mới nhận một phần vẫn tính **toàn bộ** giá trị vào cam kết → ngân sách còn lại thấp hơn thực tế (100 tr thay vì 150 tr trong test) và lệch với `rpt.vw_BudgetCommitment` | `ProcurementCommitments.ForProjectAsync` / `ByCostCodeAsync` (`Procurement/PurchaseService.cs`); test AUD06-09 | **Không sửa** (ngoài phạm vi – A07). Yêu cầu ở mục 12 |
| AUD06-F03 | M | Ba định nghĩa "ngân sách còn lại": M18 (ngân sách − đơn mua trước VAT), `Payments.BudgetAsync` (ngân sách − đề nghị thanh toán gồm VAT), `vw_BudgetCommitment` | Đọc mã | Ghi nhận; giữ M18 trên API mới; BQ-256 |
| AUD06-F04 | L | `rpt.vw_CashPlan` (chiều thu) bỏ phần đã thu của đợt `SUPERSEDED` và vẫn tính phần miễn giảm → kế hoạch thu lệch với thực thu khi có phụ lục / miễn giảm | Đọc view | Ghi nhận, không sửa (view báo cáo – A07/A08) |
| AUD06-F05 | L | Mô tả agent CFO nói "chưa có dòng tiền thực", trong khi `vw_CashActual` và công cụ `fin.cash_position` đã có (ADR-097) | `src/Platform/LandBase.Platform.AI/Agents.cs` | Yêu cầu A09 |
| AUD06-F06 | **H** | Trạng thái HĐ `CHECKING`, `SENT_FOR_SIGNING`, `LIQUIDATED`, `TERMINATED` có trong danh mục nhưng **không lệnh nào ghi** các trạng thái này (đã kiểm chứng theo ghi chú của A08). HĐ đã ký không thể thanh lý / chấm dứt; lịch thu có tiền không hủy được (`COL_SCHEDULE_HAS_MONEY`) | `Contract/Common.cs` (danh mục), không có `UPDATE ... Status = 'LIQUIDATED'/'TERMINATED'` trong `src/Modules/Contract` | **Không làm**: xử lý tiền đã thu, phạt, hoàn, mất cọc khi chấm dứt là quy tắc pháp lý / kế toán chưa chốt (BQ-96, BQ-260). Đề xuất quy trình ở mục 9 |
| AUD06-F07 | M | Lãi chậm trả / phạt vi phạm chỉ là **thông báo** (`col.PenaltyNotice`: duyệt, phát hành, miễn giảm) – không thành khoản phải thu trên lịch, nên không phân bổ được tiền thu vào khoản phạt; thành phần `LATE_INTEREST` của đợt có trong danh mục nhưng không được thông báo tạo ra, phân bổ tự động cũng loại trừ nó | `PenaltyNotices.cs`, `AllocationPlanner.cs` (dòng 13) | **Không làm**: thời điểm ghi nhận (khi phát hành hay khi thu), tài khoản (BQ-207), thứ tự phân bổ (BQ-63) chờ KTT. Đề xuất: khi phát hành thông báo, tạo đợt `LATE_INTEREST` **tùy cấu hình** – BQ-261 |
| AUD06-F08 | M | Đề nghị mua / đơn mua **không kiểm tra ngân sách** (mã chi phí không được xác thực, chỉ hiện "ngoài ngân sách" trong so sánh); kiểm soát ngân sách chỉ có ở đề nghị thanh toán (WARN/BLOCK theo cấu hình) – tức là sau khi đã cam kết với nhà cung cấp | `Procurement/PurchaseService.cs` dòng 10; `Finance/Payments.cs` dòng 49 | Thuộc Procurement – yêu cầu A07 (mục 12), dùng lại `IBudgetLookup` và cùng chế độ WARN/BLOCK |
| AUD06-F09 | M | So sánh ngân sách (M18) chỉ có cam kết đơn mua: không có chi phí thực tế (nghiệm thu, hóa đơn, đã chi), không có chi phí marketing, hoa hồng đại lý, chi phí trực tiếp | `Budget/BudgetService.cs`; không có tham chiếu hoa hồng / marketing trong module Budget | **Làm một phần**: API tình hình dự án đặt cạnh nhau ngân sách, cam kết, đã nhận, đã chi NCC. Đưa hoa hồng / marketing vào ngân sách cần mã chi phí và thời điểm ghi nhận (BQ-262) |

Đã kiểm chứng **đúng** (không lỗi): ký HĐ không tạo doanh thu; phiếu thu chưa xác nhận không tính tiền thu; tiền chưa phân bổ không giảm phải thu;
bảng điều hành dùng `SAL_CONTRACT_VALUE` trước VAT và không có KPI doanh thu ghi nhận khi chưa có bút toán (AUD06-04).

## 4. Chức năng thiếu

| Mã | Chức năng | Ghi chú |
|---|---|---|
| M-01 | Tổng hợp tài chính một dự án (các con số đặt cạnh nhau) | **Đã làm** – `GET /api/v1/fin/projects/{id}/position`, bảng trên **Dòng tiền kế hoạch – thực tế** |
| M-02 | Thanh lý / chấm dứt HĐ (TERMINATED / LIQUIDATED) kèm xử lý tiền đã thu, phạt | Chỉ có trạng thái, không có chuyển trạng thái (BQ-96). Hủy lịch có tiền bị chặn `COL_SCHEDULE_HAS_MONEY` |
| M-03 | Chuyển nhượng HĐ (đổi bên mua, chuyển công nợ / tiền đã thu) | Chưa có |
| M-04 | Chiết khấu thanh toán sớm | Chưa có; cần chính sách (BQ-257) |
| M-05 | Kế hoạch vốn, vốn chủ / vay, lãi vay | Chưa có (BQ-23) |
| M-06 | Lợi nhuận dự án, giá vốn | Chưa có (BQ-26) |
| M-07 | Chứng từ nguồn ghi nhận doanh thu (bàn giao) cho bút toán tự động | Chưa có (BQ-27, BQ-136) |
| M-08 | Lệnh thanh lý / chấm dứt HĐ (F06) | Chưa có – BQ-96, BQ-260 |
| M-09 | Lãi phạt thành khoản phải thu, phân bổ tiền thu vào lãi phạt (F07) | Chưa có – BQ-261 |
| M-10 | Kiểm tra ngân sách khi duyệt đề nghị mua / phát hành đơn mua (F08) | Chưa có – A07 |
| M-11 | Ngân sách so với thực chi gồm marketing, hoa hồng (F09) | Một phần (API tình hình dự án) – BQ-262 |

## 5. Dữ liệu thiếu

- Không có trường tổng mức đầu tư / cơ cấu vốn được duyệt gắn với ngân sách (chỉ có trong hồ sơ đầu tư – dữ liệu kế hoạch, A02).
- Chi phí không qua đơn mua (hóa đơn nhà thầu nội bộ có mã chi phí, chi trực tiếp) không vào cam kết M18.
- Dòng bút toán doanh thu phụ thuộc người lập gắn `ProjectId`; không có ràng buộc bắt buộc với tài khoản doanh thu.

## 6. Trùng lặp

- Ba cách tính ngân sách còn lại (F03).
- Hai nguồn "tiền thu": `pay.ReceiptVoucher` (Collection) và `vw_CashActual` (báo cáo) – nhất quán trong test (AUD06-02: 300 tr cả hai), chỉ khác cách lọc kênh cấn trừ.

## 7. Vấn đề liên thông

- Contract → Collection → Accounting: liên thông đúng; doanh thu chỉ có khi ghi sổ thủ công hoặc theo quy tắc KTT khai báo.
- Procurement → Budget: cam kết đơn mua đóng (F02) làm lệch số giữa module Budget, công cụ AI `bud.budget_comparison` và báo cáo.
- API mới chỉ dùng giao diện liên module (`IContractPortfolio`, `ICollectionPosition`, `IBudgetPosition`, `IProcurementCommitments`) – không truy vấn chéo schema.

## 8. Rủi ro

| Mức | Rủi ro | Trạng thái |
|---|---|---|
| H | Tiền khách hàng được ghi thành doanh thu qua quy tắc định khoản | Đã giảm thiểu (F01) |
| M | Ngân sách còn lại sai khi đóng đơn mua nhận một phần | Mở – A07 |
| M | Người dùng hiểu nhầm giá trị HĐ / tiền thu là doanh thu | Giảm thiểu: bảng tách lớp, ghi nguồn từng dòng |
| M | Thiếu quy trình thanh lý / chuyển nhượng HĐ có tiền | Mở – chờ BQ-96 |
| H | HĐ không thể thanh lý / chấm dứt trong hệ thống (F06) – xử lý ngoài hệ thống, số liệu HĐ đang hiệu lực bị thổi phồng | Mở – BQ-260 |
| M | Lãi phạt đã phát hành không theo dõi được thu (F07) | Mở – BQ-261 |
| M | Cam kết vượt ngân sách mà không cảnh báo tại đơn mua (F08) | Mở – A07 |
| L | Kế hoạch thu lệch thực thu khi có phụ lục / miễn giảm | Mở |
| L | Mô tả agent AI lỗi thời | Mở – A09 |

## 9. Đề xuất và đã thực hiện

Đã thực hiện (chưa merge, nhánh `worktree-agent-a4bbc38fe2433dd07`):
1. **API tình hình tài chính dự án** (ADR-117): `ProjectFinancePositionService` + `GET /api/v1/fin/projects/{projectId}/position?asOf=`. Cần `rpt.dashboard.view`
   và phạm vi dự án; mỗi phần theo quyền nguồn, phần thiếu quyền là `null` và đếm `hiddenCount`; `notAvailable` ghi lợi nhuận / doanh thu / vốn chưa tính kèm BQ.
2. Giao diện liên module (chỉ thêm): `IContractPortfolio`, `ICollectionPosition`, `IBudgetPosition`.
3. **Chặn quy tắc định khoản ghi tiền khách hàng thành doanh thu** (`GL_RULE_CUSTOMER_MONEY_AS_REVENUE`, trường tùy chọn `confirmRevenueAccount`, ghi nhật ký).
4. Giao diện: cảnh báo + ô xác nhận KTT ở **Hạch toán tự động**; bảng "Tình hình tài chính dự án – các con số không cộng lẫn" ở **Dòng tiền kế hoạch – thực tế**.
5. i18n `audit06.*`, `errors.GL_RULE_CUSTOMER_MONEY_AS_REVENUE`; hướng dẫn sử dụng 19 (kế toán) và 29 (công nợ – quỹ) thêm mục.

Đề xuất (chưa làm): sửa F02 (A07); thống nhất định nghĩa ngân sách còn lại sau BQ-256; chứng từ nguồn ghi nhận doanh thu sau BQ-27;
thanh lý / chuyển nhượng HĐ sau BQ-96 / BQ-258.

Đề xuất quy trình thanh lý / chấm dứt HĐ (F06, chờ BQ-260 – chưa làm): `SIGNED → TERMINATION_PENDING → TERMINATED` (bốn mắt, lý do bắt buộc); khi duyệt:
đợt chưa thu → `CANCELLED`, đợt có tiền giữ nguyên; số hoàn / giữ lại / phạt lấy từ quy tắc cấu hình theo loại chấm dứt (không mặc định);
khoản hoàn đi qua `fin.Payment` (CUSTOMER) có sẵn; căn hộ trả về kho chỉ khi tiền đã xử lý xong. `SIGNED → LIQUIDATED` khi đã bàn giao và hết công nợ.

## 10. Test case

Chạy trên SQL Server cục bộ (container test), `dotnet test tests/LandBase.IntegrationTests --filter "FullyQualifiedName~Audit_finance"`.
Test 1 = `SalesTests.Audit_finance_deposit_is_cash_not_revenue_signing_creates_receivables_not_revenue_and_allocation_reduces_outstanding`;
Test 2 = `SalesTests.Audit_finance_budget_remaining_is_budget_minus_committed_and_paid_cost_is_a_separate_figure`.

| Test ID | Tiền điều kiện | Dữ liệu | Các bước | Kết quả mong đợi | Kết quả thực tế | Pass/Fail | Lỗi | Hướng xử lý |
|---|---|---|---|---|---|---|---|---|
| AUD06-01 | Dự án mới | — | GET position; người không có `rpt.dashboard.view`; dự án không tồn tại | Mọi số = 0; FORBIDDEN; NOT_FOUND | Đúng (Test 1) | Pass | — | — |
| AUD06-02 | Căn mở bán | Cọc 300 tr | Lập phiếu thu cọc, chưa xác nhận rồi xác nhận | Chờ: tiền thu 0, pending 300 tr. Sau xác nhận: tiền thu 300 tr, phân bổ cọc 300 tr, HĐ 0, phải thu còn 0, **doanh thu 0**; plan-actual actualIn 300 tr | Đúng (Test 1) | Pass | — | — |
| AUD06-03 | TK 1121, 131KH (LIABILITY), 5117 (REVENUE) | Quy tắc RECEIPT→5117, CUSTOMER_REFUND Nợ 5117, RECEIPT→131; bút toán tay 5 tr | Khai báo quy tắc, lập bút toán tự động, trình, ghi sổ | Hai quy tắc doanh thu bị từ chối `GL_RULE_CUSTOMER_MONEY_AS_REVENUE`; ghi sổ RECEIPT→131 doanh thu vẫn 0; bút toán tay nháp → notPostedYet 5 tr; ghi sổ → recognised 5 tr | Đúng (Test 1) | Pass | F01 (đã sửa) | — |
| AUD06-04 | Có cọc | HĐ giá trị gồm VAT = incVat | Mẫu HĐ, cấn trừ cọc, thẩm quyền ký, kiểm tra, pháp lý, duyệt, ký, xác minh | HĐ đã ký 1, exVat/incVat đúng; phải thu = incVat, đã thu 300 tr, còn = incVat − 300 tr, tổng nhóm tuổi nợ = còn; **doanh thu vẫn 5 tr**, tiền thu vẫn 300 tr; dashboard `SAL_CONTRACT_VALUE` = exVat, không có KPI doanh thu ghi nhận | Đúng (Test 1) | Pass | — | — |
| AUD06-05 | HĐ đã ký | Phiếu thu 100 tr | Xác nhận, không có quy tắc phân bổ; phân bổ tay | Trước phân bổ: tiền thu +100 tr, chưa phân bổ 100 tr, phải thu không đổi. Sau: còn = incVat − 400 tr, đợt PARTIALLY_PAID | Đúng (Test 1) | Pass | — | — |
| AUD06-06 | — | Người chỉ có `pay.receipt.view` (+ dashboard) | GET position | Chỉ phần tiền thu có số; phần khác `null`; hiddenCount = 5 | Đúng (Test 1) | Pass | — | — |
| AUD06-07 | Dự án mới | Ngân sách 200 tr, đơn mua 100 tr | Duyệt ngân sách, phát hành đơn mua | Ngân sách 200, cam kết 100, còn 100; khớp `/bud/projects/{p}/comparison` | Đúng (Test 2) | Pass | — | — |
| AUD06-08 | AUD06-07 | Nhận 5/10, hóa đơn 50 tr + VAT 5 tr, chi 55 tr | Nhận hàng, hóa đơn, đề nghị, chi | Cam kết 100, đã nhận 50, đã chi NCC 55, còn lại 100 (chi tiền không đổi ngân sách còn lại) | Đúng (Test 2) | Pass | — | — |
| AUD06-09 | AUD06-08 | — | Đóng đơn mua | Ghi nhận hiện trạng: Budget/position còn lại = 100 tr; `vw_BudgetCommitment` = 150 tr | Đúng như mô tả (Test 2 khẳng định cả hai số để làm bằng chứng lệch) | Pass | F02 | A07 sửa cam kết đơn đóng; khi sửa, đổi khẳng định 100 → 150 |
| AUD06-W1 | — | `customerMoneyAsRevenue`, cờ xác nhận | Vitest `web/src/modules/accounting/api.test.ts` | Phát hiện đúng cặp loại tài khoản; chỉ gửi `confirmRevenueAccount` khi chọn | Đúng (vitest 144 tệp / 1283 test pass) | Pass | — | — |
| AUD06-W2 | — | Vị trí có phần ẩn | Vitest `web/src/modules/finance/api.test.ts` (`positionRows`) | Phần ẩn là `null`, không phải 0 | Đúng (vitest 144 tệp / 1283 test pass) | Pass | — | — |

Hồi quy (đã chạy 21/12/2026): `dotnet build` 0 lỗi 0 cảnh báo; ArchitectureTests 10/10 pass; UnitTests 671/671 pass; tích hợp 6/6 pass – 2 test Audit_finance (15 s, 19 s) và 4 test có khai báo quy tắc định khoản
(`Payables_are_paid_after_three_way_match…`, `Purchases_go_from_approved_request…`, `Commission_accounting_events_defer…`, `Assets_are_registered_transferred…`) để chứng minh chặn F01 không ảnh hưởng loại chứng từ khác.
Web: `tsc -b` pass, `vitest run` 1283/1283 pass (gồm `userGuides.test.ts`), `vite build` pass. Không chạy toàn bộ bộ tích hợp (máy chung, thời gian) – integrator chạy khi hợp nhất.

## 11. Giả định / Câu hỏi

Giả định (không biến thành quy tắc): giá trị HĐ tính theo `SignedDate`; tiền thu theo ngày tiền về; doanh thu = mọi tài khoản loại REVENUE gắn dự án;
ngân sách còn lại theo M18 (trước VAT). Câu hỏi đã có, liên quan: BQ-23, BQ-26, BQ-27, BQ-96, BQ-103, BQ-136, BQ-142.

Câu hỏi mới (đề nghị integrator ghi vào `BUSINESS_QUESTIONS.md`; số tạm – đánh lại nếu trùng với agent khác):

| Mã | Câu hỏi | Đề xuất mặc định | Người quyết | Mức |
|---|---|---|---|---|
| BQ-256 | "Ngân sách còn lại" chuẩn là ngân sách − cam kết (đơn mua / HĐ thầu) hay − đề nghị thanh toán? Trước hay sau VAT (VAT được khấu trừ)? Chi phí không qua đơn mua tính vào cam kết thế nào? | Ngân sách − cam kết, trước VAT khấu trừ được; chi phí không qua đơn mua tính khi duyệt chi | KTT + Ban QLDA | Cao |
| BQ-257 | Có áp dụng chiết khấu thanh toán sớm / trước hạn không? Giảm giá bán (giảm doanh thu, xuất HĐ điều chỉnh) hay chi phí tài chính? | Cấu hình theo chính sách bán hàng; hạch toán do KTT chọn | KTT + Kinh doanh | Trung bình |
| BQ-258 | Chuyển nhượng HĐ mua bán: tiền đã thu, phải thu, lãi phạt chuyển cho bên nhận thế nào; phí chuyển nhượng; xuất hóa đơn? | Chuyển nguyên lịch và tiền đã thu sang bên nhận; phí chuyển nhượng là khoản thu riêng | Pháp chế + KTT | Cao |
| BQ-259 | Đơn mua đóng khi mới nhận một phần: cam kết còn lại có được giải phóng về ngân sách không? | Có – cam kết = giá trị đã nhận | KTT + Ban QLDA | Trung bình |
| BQ-260 | Chấm dứt / thanh lý HĐ mua bán đã ký: các loại chấm dứt (khách vi phạm, CĐT vi phạm, thỏa thuận), số tiền hoàn / giữ lại / phạt từng loại, ai duyệt, xuất hóa đơn điều chỉnh, thời điểm trả căn về kho; điều kiện thanh lý (đã bàn giao + hết công nợ + cấp GCN?) | Cấu hình theo loại chấm dứt, bốn mắt; thanh lý khi bàn giao xong và hết công nợ | Pháp chế + KTT | **Cao** |
| BQ-261 | Lãi chậm trả / phạt vi phạm đã phát hành: ghi nhận phải thu khi phát hành hay chỉ khi thu tiền? Thu chung phiếu với gốc và thứ tự phân bổ (BQ-63)? Có xuất hóa đơn không? | Cấu hình: mặc định chỉ theo dõi, ghi nhận khi thu (BQ-207) | KTT | Cao |
| BQ-262 | Ngân sách dự án có gồm chi phí bán hàng (marketing, hoa hồng đại lý) không, theo mã chi phí nào, so với số nào (bảng kê duyệt / đã chi / phân bổ)? | Có, mã chi phí riêng; so với bảng kê đã duyệt | KTT + Kinh doanh | Trung bình |

## 12. Yêu cầu cho integrator / agent khác

- **A07 (Mua sắm)**: `ProcurementCommitments.ForProjectAsync` / `ByCostCodeAsync` tính giá trị đã thực hiện cho đơn `CLOSED` (khớp `vw_BudgetCommitment`); sau đó đổi
  khẳng định AUD06-09 trong `AuditFinanceTests.cs` từ 100 tr sang 150 tr. Xem BQ-259.
- **A07 (Mua sắm)**: kiểm tra ngân sách khi duyệt đề nghị mua / phát hành đơn mua (F08) qua `IBudgetLookup` có sẵn, cùng chế độ WARN/BLOCK của đề nghị thanh toán.
- **A04 / A05 (Hợp đồng – Bán hàng)** và integrator: quy trình chấm dứt / thanh lý HĐ (F06) sau khi có BQ-260; A06 sẵn sàng làm phần lịch thu / hoàn tiền.
- **A09 (AI)**: cập nhật mô tả agent CFO trong `Agents.cs` – dòng tiền thực đã có (`fin.cash_position`, `vw_CashActual`); có thể thêm công cụ đọc API tình hình
  dự án (chỉ đọc).
- **A08 / báo cáo**: xem F04 (`vw_CashPlan`).
- **Integrator**: chuyển ADR-117 vào `00-ADR.md` + dòng README; thêm BQ-256..259; merge i18n namespace `audit06`. Không có migration.
- **A01 / A10**: nếu muốn mục menu riêng cho "Tình hình tài chính dự án" thì thêm (A06 không thêm menu).
