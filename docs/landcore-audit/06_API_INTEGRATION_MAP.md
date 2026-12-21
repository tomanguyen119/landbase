# 06 – Bản đồ liên thông dữ liệu giữa các phân hệ (Agent 08 – Workflow & Data)

> Phạm vi: đọc toàn bộ `src/Modules/*` (Contracts, Application, Infrastructure), `database/model/landbase.model.mjs`, các job nền và
> `core.OutboxMessage`. Không sửa mã backend (A08 chỉ làm tài liệu + dữ liệu sơ đồ nghiệp vụ, xem ADR-119).
> Trạng thái liên kết: **OK** = có cơ chế và đã kiểm tra trong mã; **Đứt** = có ý định (cột/trạng thái/sự kiện) nhưng không ai ghi/nhận;
> **Thiếu** = nghiệp vụ thực tế cần mà hệ thống không có; **Thủ công** = người dùng tự nhập ở hai nơi.

## 1. Cơ chế liên thông có trong hệ thống

| Cơ chế | Cách hoạt động | Ghi chú |
|---|---|---|
| Gọi đồng bộ qua `*.Contracts` | Module A gọi interface do module B cài đặt, trong **cùng giao dịch SQL** (Dapper, `IUnitOfWork`). Ví dụ `IDepositCollection`, `ISalesContracting`, `IPaymentSchedules`, `ISubdivisionSalesGateWriter`. | Đây là cơ chế đồng bộ dữ liệu **duy nhất** thực sự cập nhật dữ liệu của module khác. Nhất quán mạnh, không có độ trễ. |
| Đọc qua Directory/Query | `IProjectDirectory`, `ICustomerDirectory`, `IPropertySalesDirectory`, `ICollectionQuery`, `IContractDirectory`… | Chỉ đọc; module nhận không lưu bản sao (trừ ảnh chụp có chủ đích như giá trên hợp đồng). |
| Nguồn hạch toán `IPostingSource` | Collection, Procurement, Agency, Asset cung cấp chứng từ; Accounting tạo **bút toán nháp** (`gl.JournalEntry` DRAFT) theo quy tắc `gl.PostingRule`. | Ghi sổ do người (hai người – lập/duyệt). Không có ghi sổ tự động. |
| Outbox `core.OutboxMessage` | Các module ghi sự kiện (`Contract.Signed`, `Receipt.Confirmed`, `Handover.Completed`…). `OutboxDispatcher` phát đi. | **Không có `IIntegrationEventHandler` nghiệp vụ nào** trong mã sản xuất: sự kiện chỉ được `AutomationEngine` dùng để gửi thông báo / tin nhắn / tạo việc. Không module nào đồng bộ dữ liệu bằng sự kiện. |
| Job nền | `HoldExpiry`, `PriceListActivation`, `PaymentSchedules` (đến hạn / quá hạn), `CommissionJob`, `WorkflowSlaJob`, `NotificationEmailJob`, `IdempotencyCleanup`, `OutboxDispatcher`, bộ lập lịch automation. | Không có job cho: hạn nộp cọc, hạn ký HĐ, hết hiệu lực văn bản pháp lý, bảo hành. |
| Workflow duyệt `wf.WorkflowInstance` | 27 loại chứng từ (`SALE_CONTRACT`, `PAYMENT_REQUEST`, `PURCHASE_REQUEST`, `BUDGET`, `SALES_GATE`, `PRICE_LIST`, `TRANSACTION_CANCEL`, `UNIT_SWAP`, `HANDOVER_PLAN`, `CUSTOMER_REFUND`, `INVESTMENT_CASE`…). Kết quả duyệt gọi lại module chủ chứng từ. | Trạng thái `PENDING / APPROVED / REJECTED / RETURNED / CANCELLED`. |

## 2. Sở hữu dữ liệu theo phân hệ (trả lời câu hỏi 1 của Agent 08)

Cột: **Tạo** (bản ghi gốc do module lập) · **Nhận** (dữ liệu từ module khác ghi vào / gọi vào) · **Kế thừa** (đọc, không lưu lại) ·
**Đồng bộ** (cơ chế) · **Tính toán** · **Duyệt** · **Master / Tổng hợp** · **Chủ sở hữu cuối** · **Ảnh hưởng khi thay đổi**.

| Phân hệ | Tạo | Nhận | Kế thừa | Đồng bộ | Tính toán | Duyệt (wf) | Master / Tổng hợp | Chủ sở hữu cuối | Ảnh hưởng khi thay đổi |
|---|---|---|---|---|---|---|---|---|---|
| Đất đai (land) | `land.Parcel`, hồ sơ thửa, liên kết thửa–dự án | – | Dự án (`IProjectDirectory`), mã chi phí (`IBudgetCostCodes`) | Đọc đồng bộ | – | Không (chỉ `land.parcel.verify`) | Master thửa đất | P. Phát triển quỹ đất | Đổi liên kết dự án không lan sang pháp lý/ngân sách |
| Đầu tư (ivm) | `ivm.InvestmentCase` + dòng tiền | – | Thửa đất | Đọc | Số liệu chính do người lập nhập (BQ-151); phân tích dòng tiền `ivm.AnalyticsSnapshot` | `INVESTMENT_CASE` | Tổng hợp (phương án) | Hội đồng đầu tư | APPROVED **không** tạo dự án / ngân sách (Thiếu) |
| Pháp lý (legal) | `lgl.LegalDocument`, loại văn bản, hồ sơ cổng mở bán | – | Dự án | Ghi đồng bộ `ISubdivisionSalesGateWriter` → `prj.Subdivision` | Hết hiệu lực (tính khi đọc) | `SALES_GATE` | Master văn bản pháp lý | P. Pháp chế | Thu hồi văn bản **không** tự đóng cổng mở bán |
| Dự án (project) | `prj.Project`, giai đoạn, phân khu, thành viên | Cổng mở bán (từ Legal) | – | – | – | Không (`prj.project.status.change`) | Master gốc của mọi module | Ban QLDA | Xóa mềm chỉ chặn khi còn sản phẩm |
| Sản phẩm (property) | `prop.Property` (7 chiều trạng thái), loại sản phẩm | Trạng thái SALES (Sales), CONSTRUCTION/HANDOVER (Handover), giá kích hoạt | Mốc thi công (`IMilestoneDirectory`) | Gọi đồng bộ `IPropertyStatusService` | Bộ đếm (`IPropertyCounters`) | `PRICE_LIST` (bảng giá) | Master sản phẩm | Quản lý sản phẩm | PAYMENT, LEGAL, WARRANTY không ai ghi (Đứt) |
| Giá & chính sách (pricing, thuộc Property) | `prop.PriceList*`, chính sách bán hàng, khuyến mãi, mẫu lịch thanh toán, phương thức thanh toán, chính sách phạt | – | – | Job `PriceListActivation` | Giá báo (`IQuotationPricing`) | `PRICE_LIST`, `SALES_POLICY`, `PAYMENT_PLAN_TEMPLATE`, `LATE_PENALTY_POLICY` | Master giá | GĐ kinh doanh | Kích hoạt bảng giá đổi giá chào, không đổi giá giao dịch đã khóa |
| Marketing | `mkt.Campaign`, chi phí chiến dịch | Thống kê lead (`ILeadStatistics`) | Dự án | Đọc | CPL | Không | Tổng hợp | Marketing | Chi phí **không** sang ngân sách / sổ cái (Thiếu, BQ-130) |
| CRM | `crm.Lead`, `crm.Customer`, `crm.Opportunity`, hoạt động, đồng ý | – | Chiến dịch (`IMarketingDirectory`) | Đọc | Chấm điểm, phát hiện trùng | Không | Master khách hàng | Kinh doanh | Giai đoạn cơ hội HOLD/DEPOSIT nhập tay, không theo giao dịch (Trùng) |
| Bán hàng (sales) | `sal.Transaction`, giữ chỗ, báo giá, phiếu cọc, hủy, đổi căn, bên giao dịch | Trạng thái DEPOSITED (Collection), CONTRACT_SIGNED (Contract), HANDED_OVER (Handover) | Sản phẩm, giá, khách hàng, đại lý | Gọi đồng bộ `IDepositCollection`, `ISalesContracting` | Giá sau chiết khấu | `QUOTATION_DISCOUNT`, `TRANSACTION_CANCEL`, `UNIT_SWAP` | Master giao dịch | Kinh doanh / Sale Admin | CERTIFIED, COMPLETED, TERMINATED không ai ghi (Đứt) |
| Đại lý (agency) | Đối tác, HĐ đại lý, phân giỏ, chính sách & bảng kê hoa hồng | Doanh số (`IAgencySalesFeed`) | Giao dịch, thu tiền (`ICollectionQuery`) | Đọc; job `CommissionJob` | Hoa hồng | `AGENCY_CONTRACT`, `AGENCY_COMMISSION_POLICY`, `AGENCY_COMMISSION_STATEMENT` | Tổng hợp hoa hồng | Quản lý kênh | "Đã trả" ghi tay trên bảng kê, không qua đề nghị thanh toán (Trùng) |
| Hợp đồng (contract) | `ctr.Contract`, phụ lục, mẫu HĐ, thẩm quyền ký, đổi phương thức | – | Giao dịch, khách, sản phẩm (ảnh chụp) | Gọi `ISalesContracting`, `IPaymentSchedules` khi xác minh ký | 10 kiểm tra trước duyệt | `SALE_CONTRACT`, `CONTRACT_TEMPLATE`, `PAYMENT_METHOD_CHANGE` | Master hợp đồng | Sale Admin / Pháp chế | LIQUIDATED/TERMINATED không có lệnh (Thiếu) |
| Thu tiền (collection) | `col.PaymentSchedule`, `col.Installment`, `pay.ReceiptVoucher`, phân bổ, nhắc hạn, thông báo phạt | Lịch từ Sales/Contract; ngày đến hạn từ Construction/Handover | Hợp đồng, giao dịch | Gọi đồng bộ; job đến hạn / quá hạn | Dư nợ, quá hạn, phạt | `LATE_PENALTY_POLICY` (qua pricing), miễn phạt | Master công nợ phải thu | Kế toán thu | Phạt không thành khoản phải thu → không phân bổ được |
| Tài chính (finance) | `fin.PaymentRequest`, `fin.Refund`, quỹ, sao kê | Công nợ phải trả (`IPayables`) | Ngân sách (`IBudgetLookup`) | Đọc | Kiểm tra ngân sách WARN/BLOCK | `PAYMENT_REQUEST`, `CUSTOMER_REFUND` | Master chi | Kế toán công nợ | Hoàn tiền không gắn với hủy giao dịch |
| Kế toán (accounting) | `gl.Account`, `gl.JournalEntry`, quy tắc hạch toán, kỳ | Chứng từ nguồn (`IPostingSource`) | Mọi chứng từ nguồn | Kéo theo yêu cầu (tạo nháp) | Cân đối thử | Ghi sổ hai người, khóa kỳ | Tổng hợp | Kế toán tổng hợp | Bàn giao không ghi nhận doanh thu (Thiếu) |
| Ngân sách (budget) | `bud.Budget` theo mã chi phí | Cam kết mua sắm (`IProcurementCommitments`) | Dự án | Đọc | Kế hoạch – cam kết | `BUDGET` | Tổng hợp | Ban QLDA / KTQT | Không tính chi thực tế, marketing, hoa hồng |
| Mua sắm (procurement) | NCC, `pur.PurchaseRequest`, `pur.PurchaseOrder`, nhận hàng, hóa đơn NCC | – | Dự án, ngân sách (mã chi phí) | Đọc | Đối chiếu 3 chiều | `PURCHASE_REQUEST`, đổi TK ngân hàng NCC | Master NCC | P. Mua sắm | Không chặn theo ngân sách ở PR/PO |
| Thi công (construction) | `ops.Milestone` | – | Dự án | Gọi đồng bộ `IPaymentSchedules` (ngày đến hạn đợt thu theo tiến độ) | – | Xác nhận mốc (`ops.milestone.confirm`) | Master tiến độ | Ban QLDA | Không cập nhật CONSTRUCTION của sản phẩm; không thu hồi mốc |
| Bàn giao (handover) | `hdo.HandoverPlan`, `hdo.HandoverItem`, biên bản, tồn tại | – | HĐ, thu tiền, sản phẩm, khách | Gọi đồng bộ `IPropertyStatusService`, `ISalesContracting`, `IPaymentSchedules` | Điều kiện bàn giao | `HANDOVER_PLAN` | Master bàn giao | Ban bàn giao | Không khởi động bảo hành (WARRANTY) |
| CSKH (customer-service) | `cs.Ticket`, cổng khách hàng | – | Khách, sản phẩm | Đọc | SLA | Không | Master yêu cầu | CSKH | Ticket bảo hành không nối `hdo.Defect` |
| Tài liệu & duyệt (documents/workflow) | `doc.*`, `wf.*` | Mọi chứng từ cần duyệt | – | Gọi lại module chủ | SLA (`WorkflowSlaJob`) | Định nghĩa bằng `wf.definition.manage` | Nền tảng | Quản trị hệ thống | – |

## 3. Ma trận liên thông

| # | Nguồn | Nhận | Dữ liệu | Cơ chế | API / bảng | Trạng thái |
|---|---|---|---|---|---|---|
| 1 | Đất đai | Dự án | Thửa thuộc dự án | Người dùng gán tay | `land.Parcel.ProjectId` (FK), `ivm.CaseParcel` | **Thủ công** – không bước "chuyển thửa thành dự án" |
| 2 | Đầu tư | Dự án / Ngân sách | Phương án đã duyệt → dự án + ngân sách ban đầu | – | `ivm.InvestmentCase` APPROVED | **Thiếu** |
| 3 | Pháp lý | Dự án | Quyết định cổng mở bán theo phân khu | Gọi đồng bộ `ISubdivisionSalesGateWriter` | `prj.Subdivision.SalesGateLevel` | **OK** |
| 4 | Pháp lý | Dự án | Văn bản hết hiệu lực / thu hồi → đóng cổng | – | `lgl.LegalDocument` EXPIRED/REVOKED | **Đứt** – EXPIRED chỉ tính khi đọc, không job, không đóng cổng |
| 5 | Pháp lý | Sản phẩm | Chiều LEGAL của căn | – | `prop.Property.LegalStatus` | **Đứt** – không ai ghi |
| 6 | Dự án | Sản phẩm | Dự án/phân khu gốc | FK + `IProjectDirectory` | `prop.Property.ProjectId` | **OK** |
| 7 | Dự án | Ngân sách | Dự án của ngân sách | FK + `IProjectDirectory` | `bud.Budget.ProjectId` | **OK** (đọc) |
| 8 | Dự án | Mọi module | Quyền theo dự án | `IProjectAccess` | `prj.ProjectMember` | **OK** |
| 9 | Mua sắm | Ngân sách | Cam kết theo mã chi phí | Đọc `IProcurementCommitments` | `pur.PurchaseOrder*` | **OK** |
| 10 | Ngân sách | Mua sắm | Chặn/ cảnh báo khi vượt | – | PR/PO | **Thiếu** – chỉ đề nghị thanh toán kiểm tra |
| 11 | Ngân sách | Tài chính | Kiểm tra ngân sách khi đề nghị chi | Đọc `IBudgetLookup` | `fin.PaymentRequest` | **OK** (WARN/BLOCK cấu hình) |
| 12 | Thi công | Dự án | Tiến độ dự án | – | `prj.Project.Status` | **Thủ công** – đổi trạng thái dự án không điều kiện |
| 13 | Thi công | Thu tiền | Ngày đến hạn đợt "theo tiến độ" | Gọi đồng bộ `IPaymentSchedules` | `col.Installment` | **OK** |
| 14 | Thi công | Sản phẩm | Chiều CONSTRUCTION | – | `prop.Property.ConstructionStatus` | **Đứt** – chỉ lệnh tay hoặc khi xác nhận đủ điều kiện bàn giao |
| 15 | Sản phẩm (giá) | Bán hàng | Giá, chính sách, khuyến mãi, phương thức | `IQuotationPricing`, `IPromotionCatalog`, `IPaymentMethodDirectory` | `prop.PriceList*` | **OK** |
| 16 | Sản phẩm | Bán hàng | Căn mở bán | `IPropertySalesDirectory` | `prop.Property.SalesStatus` | **OK** |
| 17 | Bán hàng | Sản phẩm | Trạng thái SALES (giữ, cọc, đã bán) | Gọi đồng bộ `IPropertyStatusService` | `prop.Property.SalesStatus` | **OK** |
| 18 | Marketing | CRM | Chiến dịch nguồn của lead | `IMarketingDirectory` | `crm.Lead.CampaignId` | **OK** |
| 19 | CRM | Marketing | Số lead, chuyển đổi | `ILeadStatistics` | `crm.Lead` | **OK** |
| 20 | CRM | Bán hàng | Khách hàng, cơ hội | `ICustomerDirectory`, `IOpportunityDealCheck` | `crm.Customer`, `crm.Opportunity` | **OK** (đọc) |
| 21 | Bán hàng | CRM | Giai đoạn cơ hội theo giao dịch | – | `crm.Opportunity.Stage` | **Đứt** – nhập tay hai nơi |
| 22 | Bán hàng | Thu tiền | Lịch cọc | Gọi đồng bộ `IPaymentSchedules` | `col.PaymentSchedule` | **OK** |
| 23 | Thu tiền | Bán hàng | Cọc đã đủ → DEPOSITED | Gọi đồng bộ `IDepositCollection` | `sal.Transaction.Status` | **OK** |
| 24 | Bán hàng | Hợp đồng | Giao dịch đủ điều kiện lập HĐ | `ISalesTransactionDirectory`, `ISalesDocumentData` | `ctr.Contract.TransactionId` | **OK** |
| 25 | Hợp đồng | Bán hàng | Ký xong → CONTRACT_SIGNED | Gọi đồng bộ `ISalesContracting` | `sal.Transaction.Status` | **OK** |
| 26 | Hợp đồng | Thu tiền | Lịch thanh toán theo HĐ thay lịch cọc; cọc APPLIED | Gọi đồng bộ `IPaymentSchedules` | `col.PaymentSchedule`, `col.Installment` | **OK** |
| 27 | Hợp đồng | Bán hàng / Thu tiền | Đổi phương thức thanh toán (phụ lục) | `ISalesPaymentMethodChange`, `IPaymentMethodRepricer` | lịch thanh toán | **OK** |
| 28 | Hợp đồng | Tài chính | Thanh lý / chấm dứt → hoàn tiền, phạt | – | `ctr.Contract` LIQUIDATED/TERMINATED | **Thiếu** – không có lệnh |
| 29 | Thu tiền | Tài chính / Kế toán | Phiếu thu → bút toán nháp | `IPostingSource`, `IReceiptLedger` | `gl.JournalEntry` | **OK** (nháp, ghi sổ do người) |
| 30 | Thu tiền | Sản phẩm | Chiều PAYMENT của căn | – | `prop.Property.PaymentStatus` | **Đứt** – không ai ghi |
| 31 | Tài chính | Kế toán | Đề nghị thanh toán đã chi → bút toán | `IPostingSource` (Procurement payables) | `gl.JournalEntry` | **OK** |
| 32 | Mua sắm | Tài chính | Hóa đơn NCC → công nợ phải trả | `IPayables` | `pur.SupplierInvoice` | **OK** |
| 33 | Đại lý | Kế toán | Hoa hồng → bút toán | `IPostingSource` | `agy.CommissionStatement` | **OK** (nháp) |
| 34 | Đại lý | Tài chính | Chi trả hoa hồng | – | `fin.PaymentRequest` | **Đứt** – đánh dấu "đã trả" thủ công |
| 35 | Marketing | Ngân sách / Kế toán | Chi phí chiến dịch | – | `mkt.CampaignCost` | **Thiếu** (BQ-130) |
| 36 | Hợp đồng | Bàn giao | HĐ đã ký là điều kiện bàn giao | `IContractDirectory` | `hdo.HandoverItem` | **OK** |
| 37 | Thu tiền | Bàn giao | Đã thanh toán đủ đợt trước bàn giao | `ICollectionQuery` | điều kiện bàn giao | **OK** |
| 38 | Bàn giao | Bán hàng / Sản phẩm | HANDED_OVER | Gọi đồng bộ `ISalesContracting`, `IPropertyStatusService` | `sal.Transaction`, `prop.Property.HandoverStatus` | **OK** |
| 39 | Bàn giao | Thu tiền | Đợt "khi bàn giao" đến hạn | Gọi đồng bộ `IPaymentSchedules` | `col.Installment` | **OK** |
| 40 | Bàn giao | Kế toán | Ghi nhận doanh thu khi bàn giao | – (sự kiện `Handover.Completed` không có người nhận) | `gl.JournalEntry` | **Thiếu** |
| 41 | Bàn giao | Sản phẩm | Bắt đầu bảo hành | – | `prop.Property.WarrantyStatus` | **Đứt** (BQ-55) |
| 42 | Bàn giao | CSKH | Tồn tại sau bàn giao ↔ ticket bảo hành | – | `hdo.Defect` ↔ `cs.Ticket` | **Đứt** – hai danh sách riêng |
| 43 | CSKH | CRM | Khách hàng của ticket | `ICustomerDirectory` | `cs.Ticket.CustomerId` | **OK** |
| 44 | Bán hàng | Tài chính | Hủy giao dịch đã thu tiền → hoàn tiền | – | `fin.Refund` | **Đứt** – hủy bị chặn khi đã thu tiền; hoàn tiền không gắn hủy |
| 45 | Bán hàng (GCN) | Sản phẩm / Pháp lý | Cấp GCN → CERTIFIED | – | `sal.Transaction` CERTIFIED | **Thiếu** |
| 46 | Pháp nhân | Mọi module | Sở hữu chéo pháp nhân | – | `core.LegalEntityOwnership` | **Đứt** – bảng không được dùng |
| 47 | Ngân hàng | Thu tiền | Sao kê / tài khoản ảo | Nhập sao kê tay | `fin.BankStatement` | **Thiếu** API ngân hàng |

## 4. Các dấu hiệu bất thường (yêu cầu của chủ dự án)

| Loại | Phát hiện | Bằng chứng | Mức |
|---|---|---|---|
| Master trùng | Giai đoạn cơ hội CRM (HOLD/DEPOSIT) song song trạng thái giao dịch | `crm.Opportunity.Stage` vs `sal.Transaction.Status` | M |
| Dữ liệu hai nơi không quy tắc đồng bộ | Hoa hồng "đã trả" trên bảng kê và chi thực tế (đề nghị thanh toán) | `agy.CommissionStatement` MarkPaid vs `fin.PaymentRequest` | M |
| | Tồn tại bàn giao và ticket bảo hành | `hdo.Defect` vs `cs.Ticket` | L/M |
| | Tiến độ thi công và trạng thái dự án / CONSTRUCTION của căn | `ops.Milestone` vs `prj.Project.Status`, `prop.Property.ConstructionStatus` | M |
| Bước hoàn tất không cập nhật dữ liệu liên quan | Bàn giao xong không ghi doanh thu, không bảo hành | sự kiện `Handover.Completed` không có handler | H |
| | Phương án đầu tư duyệt không tạo dự án/ngân sách | `ivm` | M |
| | Xác nhận mốc không cập nhật căn | `ops.Milestone` | M |
| | Phạt chậm trả không thành khoản phải thu | `col.PenaltyNotice` không sinh `col.Installment` | M |
| Chuyển trạng thái không điều kiện | Dự án: mọi trạng thái → mọi trạng thái (trừ từ COMPLETED/CANCELLED) | `ProjectService.ChangeStatusAsync` | M |
| Trạng thái có trong CSDL nhưng không ai ghi | `sal.Transaction` CERTIFIED/COMPLETED/TERMINATED; `ctr.Contract` CHECKING/SENT_FOR_SIGNING/LIQUIDATED/TERMINATED; `lgl.LegalDocument` EXPIRED; Property PAYMENT/LEGAL/WARRANTY | grep ghi trạng thái trong `src/Modules` | H |
| Xóa dữ liệu đã phát sinh | Xóa mềm dự án chỉ kiểm tra còn sản phẩm; không kiểm tra thửa, văn bản pháp lý, ngân sách, PR, lead, chiến dịch, phương án đầu tư | `ProjectHasPropertiesGuard` (`IProjectDeletionGuard` chỉ Property cài đặt) | M |
| Giao dịch treo | Không job cho hạn nộp cọc (BOOKED) và hạn ký HĐ (`SignContractBy`) | danh sách job | M |
| Hủy sau thu tiền | Giao dịch DEPOSITED (đã thu cọc) không hủy được | `CancellationService` – `SAL_CANCELLATION_REQUIRES_COLLECTION` | H |

## 5. Ghi chú

- Ma trận này là căn cứ cho ghi chú `gap` trong catalogue `web/src/platform/processes/catalog/*.ts` – màn hình "Sơ đồ nghiệp vụ" hiển thị
  đúng những chỗ đứt này cho người dùng, không che giấu.
- Không tự đặt quy tắc kế toán / pháp lý: thời điểm ghi nhận doanh thu, quy tắc hoàn cọc, điều kiện cấp GCN là **câu hỏi nghiệp vụ** (xem 03, mục 11).
