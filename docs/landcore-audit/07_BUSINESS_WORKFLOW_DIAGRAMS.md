# 07 – Sơ đồ quy trình và máy trạng thái (Agent 08)

> Tập trạng thái lấy từ ràng buộc CHECK trong `database/model/landbase.model.mjs` (nguồn duy nhất). Mũi tên **nét đứt / ghi chú "chưa có"** =
> trạng thái có trong CSDL nhưng **không có lệnh nào ghi** (đã tìm trong `src/Modules`). Cùng dữ liệu được hiển thị trong ứng dụng qua
> catalogue `web/src/platform/processes/catalog` (ADR-119); test `catalog.test.ts` bảo đảm mọi giá trị trạng thái ở đó tồn tại trong mô hình.
> Sơ đồ chi tiết từng quy trình lớn: `workflows/*.md`.

## 1. Căn hộ / sản phẩm – 7 chiều trạng thái (`prop.Property`)

Chỉ chiều **SALES** có máy trạng thái đầy đủ. Các chiều khác:

| Chiều | Ai ghi | Hiện trạng |
|---|---|---|
| SALES | Property (mở bán, khóa, thả lại), Sales (giữ, cọc, ký) qua `IPropertyStatusService` | OK |
| CONSTRUCTION | Lệnh tay; Handover khi xác nhận đủ điều kiện (HANDOVER_READY) | Không theo mốc thi công |
| HANDOVER | Handover | OK |
| PAYMENT | **không ai** (có quy tắc, không module nào gọi) | luôn `NONE` |
| LEGAL | **không ai** | luôn DOSSIER_INCOMPLETE |
| WARRANTY | **không ai** (BQ-55) | luôn `NOT_STARTED` |
| OCCUPANCY | lệnh tay | LEASED không có quy trình cho thuê |

```mermaid
stateDiagram-v2
  [*] --> NOT_RELEASED
  NOT_RELEASED --> READY_FOR_SALE: Sự kiện – bảng giá kích hoạt (job PriceListActivation)
  READY_FOR_SALE --> AVAILABLE: Mở bán (prop.property.release)\nguard: cổng phân khu ≥ HOLD + có giá hiệu lực
  AVAILABLE --> LOCKED: Khóa, bắt buộc lý do (prop.property.lock)
  LOCKED --> AVAILABLE: Mở khóa, bắt buộc lý do
  AVAILABLE --> HOLD: Giữ chỗ (Sales) – guard cổng ≥ HOLD
  HOLD --> AVAILABLE: Trả chỗ (lệnh) / hết hạn (job HoldExpiry)
  HOLD --> BOOKED: Phiếu cọc (Sales) – guard cổng ≥ DEPOSIT
  BOOKED --> DEPOSITED: Thu đủ cọc – guard cổng ≥ DEPOSIT
  BOOKED --> AVAILABLE: Hủy / trả căn
  BOOKED --> CANCELLED
  DEPOSITED --> CANCELLED: Quy tắc cho phép, nhưng Sales chặn hủy khi đã thu tiền
  DEPOSITED --> CONTRACT_SIGNED: Xác minh bản ký HĐ
  CONTRACT_SIGNED --> LIQUIDATING: Có quy tắc – Sales CHƯA có lệnh thanh lý
  LIQUIDATING --> CANCELLED
  LIQUIDATING --> CONTRACT_SIGNED
  CANCELLED --> AVAILABLE: Mở bán lại (prop.property.rerelease)\nguard: chính sách mở bán lại + có giá
  CANCELLED --> LOCKED: Mở bán lại ở trạng thái khóa
  CANCELLED --> NOT_RELEASED
```

> Quy tắc chuyển trạng thái được khai báo tập trung trong `src/Modules/Property/LandBase.Modules.Property/PropertyStatusRules.cs`
> (chiều, từ, đến, loại Command/Event/Job, module được phép, quyền, guard, bắt buộc lý do). Giá trị mặc định các chiều chưa ai ghi:
> PAYMENT = `NONE`, LEGAL = `DOSSIER_INCOMPLETE`, WARRANTY = `NOT_STARTED`.

## 2. Giao dịch bán (`sal.Transaction.Status`)

```mermaid
stateDiagram-v2
  [*] --> QUEUED: Xếp hàng chờ căn
  [*] --> HOLD: Giữ chỗ
  QUEUED --> HOLD: Đến lượt
  HOLD --> EXPIRED: Job HoldExpiry
  HOLD --> RELEASED: Trả chỗ (sal.hold.release)
  HOLD --> BOOKED: Báo giá chấp nhận + lập phiếu cọc
  HOLD --> SWAPPED_OUT: Đổi căn (UNIT_SWAP)
  BOOKED --> DEPOSITED: Thu đủ cọc (Collection)
  BOOKED --> CANCELLED: Hủy (TRANSACTION_CANCEL) – chưa thu tiền
  BOOKED --> SWAPPED_OUT: Đổi căn
  DEPOSITED --> CONTRACT_DRAFTING: Lập hợp đồng
  DEPOSITED --> CANCELLED: Hủy – BỊ CHẶN nếu đã thu tiền (SAL_CANCELLATION_REQUIRES_COLLECTION)
  CONTRACT_DRAFTING --> CONTRACT_SIGNED: Xác minh bản ký (Contract)
  CONTRACT_SIGNED --> HANDED_OVER: Hoàn tất bàn giao (Handover)
  HANDED_OVER --> CERTIFIED: Cấp GCN – CHƯA CÓ lệnh
  CERTIFIED --> COMPLETED: Hoàn tất – CHƯA CÓ lệnh
  CONTRACT_SIGNED --> TERMINATED: Chấm dứt – CHƯA CÓ lệnh
  EXPIRED --> [*]
  RELEASED --> [*]
  CANCELLED --> [*]
  SWAPPED_OUT --> [*]
  COMPLETED --> [*]
  TERMINATED --> [*]
```

Điều kiện chính: giữ chỗ cần cổng mở bán phân khu ≥ HOLD (`prj.Subdivision.SalesGateLevel`), căn AVAILABLE, giới hạn giữ chỗ/khách;
cọc cần cổng ≥ DEPOSIT; lập HĐ cần cổng = CONTRACT. Quyền: `sal.transaction.hold`, `sal.quotation.*`, `sal.deposit.create`,
`sal.cancellation.create/approve`, `sal.swap.create/approve`.

## 3. Hợp đồng mua bán (`ctr.Contract.Status`)

```mermaid
stateDiagram-v2
  [*] --> DRAFT: Lập từ giao dịch (ctr.contract.create)
  DRAFT --> LEGAL_REVIEW: 10 kiểm tra đạt (ctr.contract.check)
  LEGAL_REVIEW --> DRAFT: Pháp chế yêu cầu sửa
  LEGAL_REVIEW --> PENDING_APPROVAL: Pháp chế đồng ý (ctr.contract.legalreview)
  PENDING_APPROVAL --> APPROVED: Workflow SALE_CONTRACT duyệt
  PENDING_APPROVAL --> DRAFT: Từ chối / trả lại
  APPROVED --> SIGNED: Ghi nhận bản ký + xác minh (ctr.contract.sign.record / sign.verify)
  DRAFT --> CANCELLED
  APPROVED --> CANCELLED
  SIGNED --> LIQUIDATED: Thanh lý – CHƯA CÓ lệnh
  SIGNED --> TERMINATED: Chấm dứt – CHƯA CÓ lệnh
  note right of DRAFT: CHECKING, SENT_FOR_SIGNING có trong CSDL nhưng không được ghi (không có ký điện tử)
```

Kiểm tra của người: người xác minh bản ký khác người ghi nhận (hai người). Thẩm quyền ký theo `ctr.SigningAuthority`.

## 4. Phiếu thu (`pay.ReceiptVoucher.Status`)

```mermaid
stateDiagram-v2
  [*] --> PENDING_CONFIRMATION: Lập phiếu (pay.receipt.create)
  PENDING_CONFIRMATION --> CONFIRMED: Kế toán xác nhận tiền về (pay.receipt.confirm)
  PENDING_CONFIRMATION --> CANCELLED: Hủy
  CONFIRMED --> CONFIRMED: Phân bổ / đảo phân bổ (col.receipt.allocate, col.allocation.reverse)
  CONFIRMED --> [*]
```

Sau xác nhận, song song: phân bổ vào đợt (`col.Installment` → PARTIALLY_PAID / PAID), đối chiếu sao kê, Accounting tạo bút toán nháp.
Phân bổ vào đợt cọc gọi `IDepositCollection` → giao dịch DEPOSITED.

## 5. Đợt phải thu (`col.Installment.Status`)

```mermaid
stateDiagram-v2
  [*] --> NOT_DUE
  NOT_DUE --> DUE: Job đến hạn / mốc thi công xác nhận / bàn giao
  DUE --> PARTIALLY_PAID: Phân bổ một phần
  DUE --> OVERDUE: Job quá hạn
  PARTIALLY_PAID --> PAID
  OVERDUE --> PAID
  DUE --> PAID
  NOT_DUE --> SUPERSEDED: Lịch cọc thay bằng lịch HĐ / đổi phương thức
  DUE --> WAIVED: Miễn (có duyệt)
  NOT_DUE --> CANCELLED: Hủy giao dịch
```

## 6. Đề nghị thanh toán (`fin.PaymentRequest.Status`) – cùng khuôn với Hoàn tiền (`fin.Refund`)

```mermaid
stateDiagram-v2
  [*] --> DRAFT: Lập (fin.payment.request)
  DRAFT --> PENDING_APPROVAL: Trình – kiểm tra ngân sách (WARN / BLOCK)
  PENDING_APPROVAL --> APPROVED: Workflow PAYMENT_REQUEST
  PENDING_APPROVAL --> DRAFT: Trả lại / từ chối
  APPROVED --> PAID: Lập phiếu chi (fin.payment.execute)
  DRAFT --> CANCELLED
  PAID --> APPROVED: Đảo phiếu chi (phiếu chi bị đảo, đề nghị chi lại)
```

> Hoàn tiền khách (`fin.Refund`, workflow `CUSTOMER_REFUND`) dùng cùng chuỗi trạng thái nhưng **không gắn với hủy giao dịch / thanh lý HĐ**.

## 7. Đơn mua hàng (`pur.PurchaseOrder.Status`)

```mermaid
stateDiagram-v2
  [*] --> DRAFT: Lập từ đề nghị mua đã duyệt (pur.order.create)
  DRAFT --> ISSUED: Phát hành (pur.order.issue)
  ISSUED --> PARTIALLY_RECEIVED: Nhận một phần (pur.receipt.manage)
  PARTIALLY_RECEIVED --> RECEIVED: Nhận đủ
  ISSUED --> RECEIVED
  RECEIVED --> CLOSED: Đóng sau hóa đơn
  DRAFT --> CANCELLED
  ISSUED --> CANCELLED
```

Đề nghị mua (`pur.PurchaseRequest`): DRAFT → PENDING_APPROVAL → APPROVED → CLOSED / CANCELLED (workflow `PURCHASE_REQUEST`).
**Không kiểm tra ngân sách ở PR/PO** (chỉ ở đề nghị thanh toán).

## 8. Bàn giao một căn (`hdo.HandoverItem.Status`)

```mermaid
stateDiagram-v2
  [*] --> PENDING_ELIGIBILITY: Kế hoạch bàn giao được duyệt (HANDOVER_PLAN)
  PENDING_ELIGIBILITY --> NOT_ELIGIBLE: Thiếu điều kiện (HĐ, thanh toán, pháp lý)
  NOT_ELIGIBLE --> PENDING_ELIGIBILITY: Kiểm tra lại
  PENDING_ELIGIBILITY --> ELIGIBLE: Xác nhận đủ điều kiện (hdo.eligibility.confirm)
  ELIGIBLE --> AWAITING_REGISTRATION: Mời khách đăng ký lịch
  AWAITING_REGISTRATION --> SCHEDULED
  ELIGIBLE --> SCHEDULED: Hẹn lịch (hdo.appointment.manage)
  SCHEDULED --> NOTIFIED: Gửi thông báo bàn giao
  NOTIFIED --> INSPECTING: Kiểm tra hiện trạng (hdo.inspection.perform)
  INSPECTING --> MINUTES_DRAFTING: Lập biên bản
  MINUTES_DRAFTING --> HANDED_OVER: Ký biên bản + hoàn tất (hdo.handover.complete)
  MINUTES_DRAFTING --> HANDED_OVER_WITH_DEFECTS: Hoàn tất còn tồn tại
  HANDED_OVER_WITH_DEFECTS --> HANDED_OVER: Khắc phục xong (hdo.defect.verify)
  INSPECTING --> REFUSED: Khách từ chối nhận
  SCHEDULED --> POSTPONED: Hoãn
  SCHEDULED --> APPOINTMENT_CANCELLED: Hủy hẹn
  PENDING_ELIGIBILITY --> WITHDRAWN: Rút khỏi kế hoạch
  POSTPONED --> SCHEDULED
  APPOINTMENT_CANCELLED --> SCHEDULED
  REFUSED --> SCHEDULED
```

Hoàn tất → giao dịch HANDED_OVER, chiều HANDOVER của căn, đợt "khi bàn giao" đến hạn. **Không** ghi nhận doanh thu, **không** bắt đầu bảo hành.

## 9. Văn bản pháp lý (`lgl.LegalDocument.Status`)

```mermaid
stateDiagram-v2
  [*] --> DRAFT: Nhập văn bản (lgl.document.manage)
  DRAFT --> VERIFIED: Đối chiếu bản gốc – người khác người nhập (lgl.document.verify)
  VERIFIED --> SUPERSEDED: Có văn bản thay thế
  VERIFIED --> REVOKED: Thu hồi
  VERIFIED --> EXPIRED: Hết hiệu lực – chỉ tính khi đọc, KHÔNG ghi, không job
```

Cổng mở bán phân khu (`SALES_GATE`): chuẩn bị hồ sơ → xác nhận → trình → duyệt → ghi `prj.Subdivision.SalesGateLevel`
(CLOSED / HOLD / DEPOSIT / CONTRACT). Văn bản bị thu hồi **không tự hạ cổng**.

## 10. Ticket CSKH (`cs.Ticket.Status`)

```mermaid
stateDiagram-v2
  [*] --> NEW: Khách / nhân viên tạo (cổng khách hàng hoặc nội bộ)
  NEW --> ASSIGNED
  ASSIGNED --> IN_PROGRESS
  IN_PROGRESS --> WAITING_CUSTOMER
  WAITING_CUSTOMER --> IN_PROGRESS
  IN_PROGRESS --> RESOLVED
  RESOLVED --> CLOSED: Khách xác nhận
  RESOLVED --> IN_PROGRESS: Khách không đồng ý
  NEW --> CANCELLED
  ASSIGNED --> CANCELLED
```

## 11. Các trạng thái khác

| Thực thể | Chuỗi | Ghi chú |
|---|---|---|
| `prj.Project` | PLANNING, PRE_DEVELOPMENT, UNDER_CONSTRUCTION, SELLING, HANDING_OVER, COMPLETED, SUSPENDED, CANCELLED | Mọi → mọi (trừ từ COMPLETED/CANCELLED), **không điều kiện** |
| `ivm.InvestmentCase` | DRAFT → PENDING_APPROVAL → APPROVED / CANCELLED | APPROVED không tạo dự án / ngân sách |
| `bud.Budget` | DRAFT → PENDING_APPROVAL → APPROVED → SUPERSEDED; CANCELLED | Phiên bản mới thay phiên bản cũ |
| `ops.Milestone` | PLANNED → REPORTED → CONFIRMED; CANCELLED | Không thu hồi được mốc đã xác nhận |
| `gl.JournalEntry` | DRAFT → SUBMITTED → POSTED; CANCELLED | Ghi sổ hai người (người lập ≠ người ghi sổ); khóa kỳ; điều chỉnh bằng bút toán đảo |
| `wf.WorkflowInstance` | PENDING → APPROVED / REJECTED / RETURNED / CANCELLED | Chung cho 27 loại chứng từ |

## 12. Quy trình duyệt (workflow) – khuôn chung

```mermaid
flowchart LR
  A[Người lập: chứng từ DRAFT] -->|Trình| B{wf.WorkflowInstance PENDING}
  B -->|Bước 1..n theo wf.definition| C[Người duyệt / người được ủy quyền]
  C -->|Duyệt bước cuối| D[APPROVED → gọi lại module chủ]
  C -->|Trả lại| E[RETURNED → chứng từ về DRAFT]
  C -->|Từ chối| F[REJECTED]
  B -->|Quá SLA| G[WorkflowSlaJob: nhắc / leo thang]
  A -.->|Người lập không được tự duyệt| C
```

Áp dụng cho: SALE_CONTRACT, PAYMENT_REQUEST, CUSTOMER_REFUND, PURCHASE_REQUEST, BUDGET, SALES_GATE, PRICE_LIST, SALES_POLICY,
PAYMENT_PLAN_TEMPLATE, LATE_PENALTY_POLICY, QUOTATION_DISCOUNT, TRANSACTION_CANCEL, UNIT_SWAP, PAYMENT_METHOD_CHANGE, HANDOVER_PLAN,
INVESTMENT_CASE, AGENCY_CONTRACT, AGENCY_COMMISSION_POLICY, AGENCY_COMMISSION_STATEMENT, ASSET_DISPOSAL, CONTRACT_TEMPLATE, DOC_TEMPLATE,
TARGET_PLAN, BUSINESS_RULE, AI_DATA_POLICY, FORMULA_VERSION, ROLE_ASSIGNMENT.

## 13. Xử lý ngoại lệ (đã có / chưa có)

| Ngoại lệ | Hiện trạng | Sơ đồ |
|---|---|---|
| Giữ chỗ hết hạn | Job HoldExpiry → EXPIRED, căn về AVAILABLE | §2 |
| Khách không nộp đủ cọc đúng hạn | **Không có job** → giao dịch BOOKED treo | §2 |
| Hủy giao dịch đã thu tiền | **Bị chặn**; không có quy trình hoàn cọc gắn hủy | §2, §6 |
| Đổi căn | UNIT_SWAP → SWAPPED_OUT, giao dịch mới | §2 |
| Quá hạn ký HĐ (`SignContractBy`) | **Không có job** | §2 |
| Khách chậm thanh toán | Job OVERDUE, nhắc hạn, thông báo phạt; phạt **không** thành khoản phải thu | §5 |
| Thanh lý / chấm dứt HĐ | **Không có lệnh** | §3 |
| Khách từ chối / hoãn bàn giao | REFUSED / POSTPONED / APPOINTMENT_CANCELLED → hẹn lại | §8 |
| Văn bản pháp lý bị thu hồi | REVOKED; cổng mở bán không tự đóng | §9 |
| Phiếu chi sai | Đảo phiếu chi, chi lại | §6 |
