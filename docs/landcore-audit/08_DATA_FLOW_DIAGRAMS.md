# 08 – Sơ đồ luồng dữ liệu (Agent 08)

> Ký hiệu: mũi tên liền = gọi đồng bộ qua `*.Contracts` trong cùng giao dịch SQL (dữ liệu được cập nhật thật);
> mũi tên chấm `-.->` = chỉ đọc (Directory/Query); `x--x` / ghi chú "ĐỨT" = liên kết nghiệp vụ cần nhưng chưa có.
> Chi tiết từng liên kết và trạng thái: `06_API_INTEGRATION_MAP.md`.

## 1. Bức tranh tổng thể – vòng đời dự án của chủ đầu tư

```mermaid
flowchart LR
  subgraph DauVao[Đầu vào dự án]
    LAND[Đất đai<br/>land.Parcel]
    IVM[Đầu tư<br/>ivm.InvestmentCase]
    LGL[Pháp lý<br/>lgl.LegalDocument]
  end
  subgraph Goc[Dữ liệu gốc]
    PRJ[Dự án<br/>prj.Project / Subdivision]
    PROP[Sản phẩm<br/>prop.Property]
    PRICE[Giá & chính sách<br/>prop.PriceList…]
  end
  subgraph Ban[Kinh doanh]
    MKT[Marketing] --> CRM[CRM<br/>Lead / Customer / Opportunity]
    AGY[Đại lý]
    SAL[Giao dịch<br/>sal.Transaction]
    CTR[Hợp đồng<br/>ctr.Contract]
  end
  subgraph Tien[Tài chính]
    COL[Thu tiền<br/>col.* / pay.ReceiptVoucher]
    FIN[Chi / hoàn tiền<br/>fin.*]
    GL[Kế toán<br/>gl.JournalEntry]
    BUD[Ngân sách<br/>bud.Budget]
  end
  subgraph VanHanh[Vận hành]
    PUR[Mua sắm<br/>pur.*]
    OPS[Thi công<br/>ops.Milestone]
    HDO[Bàn giao<br/>hdo.*]
    CS[CSKH<br/>cs.Ticket]
  end

  LAND -. FK ProjectId (gán tay) .-> PRJ
  IVM x--x|ĐỨT: duyệt không tạo dự án/ngân sách| PRJ
  LGL -->|ISubdivisionSalesGateWriter| PRJ
  PRJ -.->|IProjectDirectory / IProjectAccess| PROP
  PRICE -->|PriceListActivation| PROP
  PROP -.->|IPropertySalesDirectory, IQuotationPricing| SAL
  CRM -.->|ICustomerDirectory| SAL
  AGY <-.->|IAgencyDirectory / IAgencySalesFeed| SAL
  SAL -->|IPropertyStatusService| PROP
  SAL -->|IPaymentSchedules lịch cọc| COL
  COL -->|IDepositCollection → DEPOSITED| SAL
  SAL -.->|ISalesTransactionDirectory| CTR
  CTR -->|ISalesContracting → CONTRACT_SIGNED| SAL
  CTR -->|IPaymentSchedules lịch HĐ| COL
  OPS -->|IPaymentSchedules đến hạn theo tiến độ| COL
  HDO -->|IPropertyStatusService, ISalesContracting| SAL
  HDO -->|đợt khi bàn giao| COL
  COL -.->|ICollectionQuery| HDO
  COL -->|IPostingSource → bút toán nháp| GL
  PUR -->|IPayables| FIN
  PUR -.->|IProcurementCommitments| BUD
  BUD -.->|IBudgetLookup| FIN
  FIN -->|IPostingSource| GL
  AGY -->|IPostingSource| GL
  HDO x--x|ĐỨT: doanh thu| GL
  HDO x--x|ĐỨT: bảo hành / tồn tại| CS
  MKT x--x|ĐỨT: chi phí| BUD
  SAL x--x|ĐỨT: hoàn cọc khi hủy| FIN
```

## 2. Luồng tiền khách hàng (từ giữ chỗ đến sổ cái)

```mermaid
sequenceDiagram
  autonumber
  actor KD as Nhân viên KD
  participant SAL as Sales
  participant PROP as Property
  participant COL as Collection
  participant CTR as Contract
  participant GL as Accounting
  KD->>SAL: Giữ chỗ (sal.transaction.hold)
  SAL->>PROP: SalesStatus AVAILABLE→HOLD (cùng giao dịch SQL)
  KD->>SAL: Báo giá → khách chấp nhận → phiếu cọc
  SAL->>PROP: HOLD→BOOKED
  SAL->>COL: Tạo lịch cọc (IPaymentSchedules)
  actor KT as Kế toán thu
  KT->>COL: Lập + xác nhận phiếu thu, phân bổ vào đợt cọc
  COL->>SAL: Cọc đủ (IDepositCollection) → DEPOSITED
  SAL->>PROP: BOOKED→DEPOSITED
  COL-->>GL: Chứng từ nguồn (IPostingSource) → bút toán NHÁP
  actor SA as Sale Admin
  SA->>CTR: Lập HĐ, 10 kiểm tra, pháp chế, duyệt SALE_CONTRACT
  SA->>CTR: Ghi nhận + xác minh bản ký (2 người)
  CTR->>SAL: CONTRACT_SIGNED (ISalesContracting)
  CTR->>COL: Lịch HĐ thay lịch cọc; cọc APPLIED
  SAL->>PROP: DEPOSITED→CONTRACT_SIGNED
  Note over COL: Job đến hạn / quá hạn; nhắc hạn; thông báo phạt (không thành khoản phải thu)
  Note over GL: Ghi sổ do người (lập ≠ ghi sổ); không có ghi sổ tự động
```

## 3. Luồng chi phí (ngân sách → mua sắm → chi → sổ cái)

```mermaid
flowchart LR
  BUD[Ngân sách APPROVED<br/>theo mã chi phí] -.->|mã chi phí| PR[Đề nghị mua<br/>PURCHASE_REQUEST]
  PR -->|duyệt| PO[Đơn mua ISSUED]
  PO --> GR[Nhận hàng / nghiệm thu]
  GR --> INV[Hóa đơn NCC<br/>đối chiếu 3 chiều]
  INV -->|IPayables| PAYREQ[Đề nghị thanh toán]
  PAYREQ -->|IBudgetLookup: WARN / BLOCK| CHECK{Ngân sách}
  CHECK -->|đạt| APR[Duyệt PAYMENT_REQUEST] --> PAY[Phiếu chi PAID]
  PAY -->|IPostingSource| JE[Bút toán nháp] --> POST[Ghi sổ – người]
  PO -.->|IProcurementCommitments: cam kết| BUD
  PR x--x|THIẾU: không kiểm tra ngân sách ở PR/PO| BUD
  PAY x--x|THIẾU: chi thực tế không quay lại báo cáo ngân sách| BUD
```

## 4. Luồng pháp lý → mở bán

```mermaid
flowchart LR
  DOC[Văn bản pháp lý DRAFT] -->|lgl.document.verify<br/>người khác người nhập| VER[VERIFIED]
  VER --> GATE[Hồ sơ cổng mở bán<br/>prepare → confirm → submit]
  GATE -->|SALES_GATE duyệt| SG[prj.Subdivision.SalesGateLevel<br/>CLOSED / HOLD / DEPOSIT / CONTRACT]
  SG -->|guard| HOLD[Giữ chỗ cần ≥ HOLD]
  SG -->|guard| DEP[Cọc cần ≥ DEPOSIT]
  SG -->|guard| CON[Lập HĐ cần = CONTRACT]
  VER -->|thu hồi / hết hiệu lực| REV[REVOKED / EXPIRED]
  REV x--x|ĐỨT: không tự hạ cổng, không cảnh báo| SG
  VER x--x|ĐỨT: không cập nhật chiều LEGAL của căn| PROP[prop.Property.LegalStatus]
```

## 5. Luồng bàn giao → sau bán

```mermaid
flowchart LR
  PLAN[Kế hoạch bàn giao<br/>HANDOVER_PLAN duyệt] --> ITEM[Hạng mục từng căn]
  CTR[HĐ SIGNED] -.->|IContractDirectory| ELIG{Đủ điều kiện?}
  COL[Đã thanh toán đến đợt bàn giao] -.->|ICollectionQuery| ELIG
  ITEM --> ELIG
  ELIG -->|đạt| APPT[Hẹn – thông báo – kiểm tra – biên bản]
  APPT --> DONE[HANDED_OVER / WITH_DEFECTS]
  DONE -->|ISalesContracting| SAL[sal.Transaction HANDED_OVER]
  DONE -->|IPropertyStatusService| PROP[Chiều HANDOVER của căn]
  DONE -->|IPaymentSchedules| DUE[Đợt khi bàn giao đến hạn]
  DONE --> DEF[hdo.Defect]
  DONE x--x|ĐỨT| WAR[Bảo hành – WarrantyStatus]
  DONE x--x|THIẾU| REV[Ghi nhận doanh thu]
  DEF x--x|ĐỨT| TK[cs.Ticket bảo hành]
```

## 6. Kênh đại lý và hoa hồng

```mermaid
flowchart LR
  P[Đối tác đại lý ACTIVE] --> AC[HĐ đại lý AGENCY_CONTRACT]
  AC --> AL[Phân giỏ căn]
  AL -.->|IAgencyDirectory| SAL[Giao dịch qua đại lý]
  SAL -.->|IAgencySalesFeed| CJ[CommissionJob]
  POL[Chính sách hoa hồng duyệt] --> CJ
  CJ --> ST[Bảng kê hoa hồng<br/>AGENCY_COMMISSION_STATEMENT]
  ST -->|IPostingSource| GL[Bút toán nháp]
  ST -->|agy.commission.statement.markpaid – ghi tay| PAID[Đã trả]
  ST x--x|ĐỨT: không qua đề nghị thanh toán| PR[fin.PaymentRequest]
```

## 7. Quy tắc dữ liệu gốc (master) – đề xuất

| Dữ liệu | Master duy nhất | Nơi chỉ đọc | Vấn đề hiện tại |
|---|---|---|---|
| Trạng thái bán của căn | `sal.Transaction` (nguồn) → `prop.Property.SalesStatus` (phản chiếu đồng bộ) | CRM, đại lý, báo cáo | `crm.Opportunity.Stage` HOLD/DEPOSIT nhập tay – đề xuất suy ra từ giao dịch |
| Khách hàng | `crm.Customer` | Sales, Contract (ảnh chụp lúc ký), CSKH | Có gộp trùng (`crm.customer.merge`) – OK |
| Giá | `prop.PriceList*` | Sales (khóa giá trên báo giá) | OK |
| Công nợ khách | `col.Installment` | Contract, Handover, báo cáo | Phạt nằm ngoài |
| Công nợ NCC | `pur.SupplierInvoice` → `IPayables` | Finance | OK |
| Tiến độ | `ops.Milestone` | Collection | Dự án / căn không đọc |
| Chi đã thực hiện | `fin.Payment` | Accounting | Ngân sách không đọc |
