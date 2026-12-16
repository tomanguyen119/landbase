# 03 – Quy trình nghiệp vụ, máy trạng thái & liên thông dữ liệu

> Phase 2 – System Design · 16/12/2026 · Phạm vi chi tiết: đợt E1–E3 (M04, M05 tối thiểu, M06, M08, M09, M11, M12); E4–E9 chỉ ở
> mức sự kiện/điểm nối. Căn cứ: ADR-002/003/004/005/009, `01-ARCHITECTURE.md`, **`02-DATA-MODEL.md` (bảng, cột, trạng thái là chuẩn)**,
> Phase 1 `BUSINESS_ANALYSIS §3, §6, §7`, `AI_ARCHITECTURE §5`, `SECURITY_ANALYSIS §4`.
> Mọi giá trị pháp lý/thuế/kế toán đọc từ Business Rule Registry (`core.BusinessRuleVersion`, mã ở `02 §2.1`); thiếu quy tắc hiệu lực →
> `RULE_NOT_CONFIGURED` (không mặc định ngầm). Điểm phụ thuộc câu hỏi chưa trả lời đánh dấu **⚠BQ-xx**.

## 1. Quy ước

| Chủ đề | Quy ước |
|---|---|
| Tác nhân | `SALE` Sale nội bộ · `AGY` người dùng đại lý (UserType AGENCY, cổng `/agency`) · `SADM` Sale Admin · `GDKD` GĐ Kinh doanh · `LGL` Pháp chế · `PMO` GĐ/Ban QLDA · `KT` Kế toán công nợ · `KTT` Kế toán trưởng · `CEO` TGĐ · `CUS` khách hàng (cổng `/customer`) · `SYS` hệ thống (job/handler, danh tính SYSTEM) · `AI` Agent (quyền của người yêu cầu hoặc SYSTEM, cấp L1–L5 theo `AI_ARCHITECTURE §5`) |
| Mã quyền | `{schema}.{resource}.{action}` – đề xuất ở tài liệu này, đăng ký chính thức trong `05-AUTHORIZATION` (module khai báo trong `Permissions.cs`). Mọi quyền đi kèm phạm vi (pháp nhân/dự án/phân khu/kênh–đại lý/owner) |
| Mã lỗi | `MODULE_REASON` (01 §6). Lỗi chung: `RULE_NOT_CONFIGURED`, `CONCURRENCY_CONFLICT` (409), `SOD_VIOLATION`, `INVALID_STATE_TRANSITION` |
| Sự kiện | `Domain.PastTense`, ghi `core.OutboxMessage` **cùng transaction** (ADR-003); payload luôn có `EventId, Version, OccurredAt, TenantId, LegalEntityId, CorrelationId` (01 §6) – danh mục §6 chỉ liệt kê trường nghiệp vụ |
| Chuyển trạng thái | Chỉ qua service sở hữu bảng; mỗi lệnh = một transaction CSDL; mọi bảng có `RowVersion` → lệnh nhận `RowVersion` từ client, lệch → 409 |
| Trạng thái sản phẩm | **Đa chiều** (đặc tả đầy đủ: `10-PROPERTY-LIFECYCLE-HANDOVER.md`): 7 cột độc lập `SalesStatus` (sal/prop), `PaymentStatus` (col, suy ra), `ConstructionStatus` (prj), `HandoverStatus`, `OccupancyStatus`, `WarrantyStatus` (M21 `hdo`), `LegalStatus` (lgl). Mỗi cột chỉ ghi qua `PropertyStatusService.Change(propertyId, dimension, toStatus, reason, source)` (Contract M06) **trong transaction của bên gọi**, kiểm tra theo `prop.PropertyStatusTransition` + `prop.PropertyStatusConstraint`; lịch sử `prop.PropertyStatusHistory(DimensionCode)`; sự kiện `Property.StatusChanged`. Tài liệu này chỉ đặc tả chiều `SalesStatus` (§3.1) và cách M12 cấp dữ liệu cho `PaymentStatus` |
| AI | AI không bao giờ gọi lệnh thuộc danh mục cấm cứng (`APPROVE`, `PAYMENT`, `CONTRACT_SIGN`, `POSTING`, `SALES_GATE_CONFIRM`…). Kết quả AI ghi vào bản nháp/`ai.ActionProposal`; bảng nghiệp vụ lưu `Source=AI_PROPOSAL`, `AiProposalId` hoặc `CheckedByType=AI_AGENT` |
| Số liệu ví dụ | Mọi con số ở tài liệu này là **ví dụ minh họa**, không phải giá trị quy tắc đã duyệt |

---

## 2. Bản đồ quy trình

### 2.1. P-A · Lập dự án → phân khu → sản phẩm → bảng giá → mở cổng bán (E1)

```mermaid
flowchart TB
  subgraph PMO["Ban QLDA / Dự án"]
    A1["Tạo prj.Project, ProjectPhase"] --> A2["Tạo Subdivision (cây)"] --> A3["Khai báo Milestone"]
  end
  subgraph SADM["Sale Admin / Kinh doanh"]
    B1["Nhập prop.Property (import/biểu mẫu)"] --> B2["Lập PriceListVersion DRAFT + PriceListLine"]
    B2 --> B3["Trình PRICE_LIST"]
    B6["Mở bán: SalesStatus NOT_RELEASED→READY_FOR_SALE→AVAILABLE"]
  end
  subgraph LGL["Pháp chế"]
    C1["Tải LegalDocument"] --> C2["Xác minh VERIFIED (người thứ 2)"]
    C2 --> C3["Chuẩn bị SalesGateCheck (PreparedBy)"] --> C4["Xác nhận SalesGateCheck (ConfirmedBy ≠ PreparedBy)"]
    C4 --> C5["Trình SalesGateDecision"]
  end
  subgraph AIL["AI (LEGAL / PROPERTY Agent)"]
    X1["Trích xuất văn bản → LegalDocument DRAFT"]
    X2["Đối chiếu yêu cầu ↔ văn bản, cảnh báo thiếu/hết hạn"]
    X3["Gợi ý giá tham khảo (L2)"]
  end
  subgraph APR["Người duyệt (GĐKD/CFO/CEO theo workflow)"]
    D1["Duyệt PRICE_LIST"] ; D2["Duyệt SALES_GATE"]
  end
  subgraph SYS["Hệ thống"]
    S1["PriceCalculator: VAT, bảo trì, làm tròn"] ; S2["Job kích hoạt phiên bản ACTIVE"] ; S3["Cập nhật Subdivision.SalesGateLevel"]
  end
  A2 --> B1
  C1 -.-> X1 -.-> C2
  X2 -.-> C3
  B2 --> S1 --> B3 --> D1 --> S2
  X3 -.-> B2
  C5 --> D2 --> S3
  S2 & S3 --> B6
```

| # | Tác nhân | Hành động hệ thống | Quyền | Kiểm tra | Quy tắc | Sự kiện | Ngoại lệ |
|---|---|---|---|---|---|---|---|
| 1 | PMO | Tạo `prj.Project` (`Status=PLANNING`), `ProjectPhase`, `Subdivision` (`SalesGateLevel=CLOSED`) | `prj.project.create`, `prj.subdivision.manage` | `ProjectCode` unique/tenant; `LegalEntityId` có `IsDeveloper=1`; cây phân khu không vòng | – | `Project.Created` | Trùng mã → `PRJ_CODE_DUPLICATE` |
| 2 | PMO | Khai báo `Milestone` (`PLANNED`) theo bộ mốc mẫu loại dự án | `prj.milestone.manage` | U(ProjectId, SubdivisionId, MilestoneCode) | – | – | – |
| 3 | SADM | Import `prop.Property` (`NOT_RELEASED`) theo lô, báo lỗi từng dòng, ghi toàn bộ hoặc không | `prop.property.manage` | Phân khu thuộc dự án; ≥1 diện tích > 0 khi `PriceAreaBasis<>LUMPSUM`; mã unique | – | `Property.Created` (lô) | File lỗi → trả bảng lỗi, không ghi |
| 4 | LGL / AI | Tải văn bản → `lgl.LegalDocument DRAFT`; AI trích số, ngày, cơ quan, hiệu lực (L3, trích dẫn trang) | `lgl.document.create` | `DocumentId` bắt buộc | – | – | AI không chắc → để trống trường |
| 5 | LGL (người 2) | `DRAFT→VERIFIED` | `lgl.document.verify` | `VerifiedBy <> CreatedBy` (CHECK) | – | `LegalDocument.Verified` | Sai → sửa DRAFT |
| 6 | LGL | Sinh danh sách `SalesGateCheck` từ `SAL_GATE_REQUIREMENTS` theo `PropertyType` của phân khu × mức; gắn văn bản; `PreparedBy` | `lgl.gatecheck.prepare` | Văn bản `VERIFIED`, còn hiệu lực đến ngày dự kiến mở | `SAL_GATE_REQUIREMENTS` ⚠BQ-10 | – | Thiếu quy tắc → `RULE_NOT_CONFIGURED` |
| 7 | AI | Đối chiếu yêu cầu ↔ văn bản, cảnh báo (L1/L3 ghi chú vào `Note` nháp qua proposal). **Không** đặt `SATISFIED` | (quyền người gọi) | – | – | – | – |
| 8 | LGL (người 2) | `SalesGateCheck PENDING→SATISFIED/NOT_APPLICABLE/REJECTED` | `lgl.gatecheck.confirm` | `ConfirmedBy <> PreparedBy` (CHECK); AI/SYSTEM bị cấm | – | – | – |
| 9 | LGL | Tạo `SalesGateDecision` (`PENDING_APPROVAL`, `ChecksSnapshotJson`, `RuleVersionId`) → workflow `SALES_GATE` | `lgl.gatedecision.submit` | Mở tới mức L: mọi check mức ≤ L là `SATISFIED/NOT_APPLICABLE`; đóng cổng không cần điều kiện | `SAL_GATE_REQUIREMENTS` | `SalesGateDecision.Submitted` | Còn check PENDING → `LGL_GATE_REQUIREMENTS_UNMET` |
| 10 | CEO (theo ⚠BQ-11) | Duyệt → `APPROVED`; cập nhật `prj.Subdivision.SalesGateLevel=ToLevel`, `SalesGateChangedAt` (qua Contract M04, cùng UoW) | `lgl.gatedecision.approve` | Kiểm tra lại snapshot còn đúng (văn bản chưa hết hạn/thu hồi giữa chừng) | – | `Subdivision.SalesGateChanged` | Lệch snapshot → `LGL_GATE_SNAPSHOT_STALE`, phải trình lại |
| 11 | SADM | `PriceList` + `PriceListVersion DRAFT`; nhập/sinh `PriceListLine` (PriceFactor gợi ý, AI L2 giá tham khảo) | `prop.pricelist.edit` | Một dòng/sản phẩm; `LandValueDeductible` từ bảng do KTT duyệt ⚠BQ-20 | – | – | – |
| 12 | SYS | `PriceCalculator` tính `VatBase, VatAmount, PriceIncVat, MaintenanceFee, TotalPrice`; ghi `core.BusinessRuleEvaluation`; cập nhật `LineCount, TotalValueExVat` | – | CHECK ở `02 §5` | `TAX_VAT` ⚠BQ-20, `MAINTENANCE_FUND` ⚠BQ-21, `PRICE_ROUNDING` | – | Thiếu quy tắc → chặn trình |
| 13 | SADM → duyệt | `DRAFT→PENDING_APPROVAL→APPROVED` (workflow `PRICE_LIST`) | `prop.pricelist.submit` / `prop.pricelist.approve` (step-up MFA) | Người lập ≠ người duyệt | – | `PriceListVersion.Approved` | Từ chối → `REJECTED`, sửa bằng phiên bản mới |
| 14 | SYS (job) | Tại `EffectiveFrom`: `APPROVED→ACTIVE`, phiên bản ACTIVE cũ `→SUPERSEDED` (`EffectiveTo` = thời điểm) trong 1 transaction | – | Unique lọc 1 ACTIVE/PriceList | – | `PriceListVersion.Activated` | – |
| 15 | SADM | Tương tự cho `SalesPolicy` (`SALES_POLICY`) và `PaymentPlanTemplate` (`PAYMENT_PLAN_TEMPLATE`; kiểm tra trần thu khi trình) | `prop.policy.*`, `prop.paymentplan.*` | Lược đồ JSON §5; trần thu §2.6.2 | `COL_PAYMENT_CAPS` ⚠BQ-16/17 | `SalesPolicy.Approved`, `PaymentPlanTemplate.Approved` | Vượt trần → `COL_CAP_EXCEEDED` |
| 16 | SADM | Chuẩn bị: `NOT_RELEASED→READY_FOR_SALE` (dữ liệu đủ, có `PriceListLine` thuộc phiên bản ACTIVE); mở bán (lô): `READY_FOR_SALE→AVAILABLE` | `prop.property.release` | Dòng giá ACTIVE; `Subdivision.SalesGateLevel ≥ HOLD` (khi → AVAILABLE) | – | `Property.StatusChanged` (Dimension=SALES) | Không đạt → danh sách lỗi từng sản phẩm |

**Cổng mở bán khi đang bán.** `Subdivision.SalesGateLevel` được kiểm tra ở **mỗi lệnh** (giữ chỗ ≥ HOLD, đặt cọc ≥ DEPOSIT, lập/ký HĐ ≥
CONTRACT), không đổi `SalesStatus` hàng loạt khi cổng đóng. Job `lgl.ExpiryScan` (hằng ngày) phát `LegalDocument.Expiring` (T-30/T-7)
và khi văn bản là căn cứ của check đã `SATISFIED` hết hạn → tạo `SalesGateDecision` đóng cổng `PENDING_APPROVAL` + cảnh báo; **không
tự đóng** ⚠BQ-38.

### 2.2. P-B · Tiếp nhận lead → chống trùng → chấm điểm → phân công → lịch chăm sóc (E2 – ví dụ 1 của master prompt)

```mermaid
flowchart LR
  subgraph SRC["Nguồn"]
    W["Website form"] ; F["Facebook Lead Ads"] ; Z["Zalo OA"] ; I["Import Excel / CRM cũ"] ; G["Cổng đại lý"]
  end
  subgraph INT["Platform.Integration"]
    H["Webhook inbox: xác thực chữ ký, lưu thô, 200 OK"] --> N["Chuẩn hóa: SĐT E.164, email lower, họ tên"]
  end
  subgraph CRM["M08 CRM (SYS)"]
    U["Upsert theo (ExternalSource, ExternalRef)"] --> D["Chống trùng: PhoneHash / EmailHash / ContactPoint"]
    D -->|"khớp chắc chắn"| DU["Lead DUPLICATE + Activity vào lead gốc"]
    D -->|"khớp mờ"| DC["DuplicateCandidate OPEN"]
    D -->|"mới"| P["Kiểm tra bảo vệ khách CRM_CUSTOMER_PROTECTION"]
    P --> S["Chấm điểm"] --> A["Phân công"] --> C["Lịch chăm sóc"]
  end
  subgraph AIA["CRM Agent"]
    AS["crm.lead_score (L2)"] ; AC["crm.care_schedule_draft (L3 / L5 nếu bật)"]
  end
  subgraph HUM["Người"]
    SL["Sale nhận lead, gọi trong SLA"] ; MG["GĐKD xử lý tranh chấp, gộp trùng"]
  end
  W & F & Z & G --> H
  I --> N
  N --> U
  AS -.-> S
  AC -.-> C
  C --> SL
  DC & P -.->|"xung đột"| MG
```

| # | Tác nhân | Hành động hệ thống | Quyền | Kiểm tra | Quy tắc | Sự kiện | Ngoại lệ |
|---|---|---|---|---|---|---|---|
| 1 | SYS | Webhook nhận → kiểm chữ ký/nguồn → lưu thô (`core.InboxMessage`, U(Handler, EventId)) → xử lý bất đồng bộ | (API key nguồn) | Chữ ký HMAC; rate-limit | – | – | Chữ ký sai → 401, cảnh báo bảo mật |
| 2 | SADM | Import file: mỗi dòng `ExternalSource='IMPORT:{SourceSystem}'`, `ExternalRef` = mã gốc hoặc SHA-256 của dòng chuẩn hóa | `crm.lead.import` | Lược đồ cột; tối đa N dòng/lô | – | – | Lỗi dòng → báo cáo lỗi, dòng hợp lệ vẫn nhập (lead không phải chứng từ tiền) |
| 3 | SYS | Upsert `crm.Lead` theo U(TenantId, ExternalSource, ExternalRef): đã tồn tại → cập nhật trường cho phép, **không** tạo mới (idempotent) | – | – | – | `Lead.Created` (chỉ lần đầu) | Đụng unique đồng thời → đọc lại, coi như tồn tại |
| 4 | SYS | Mã hóa `PhoneEnc/EmailEnc`, tính `PhoneHash/EmailHash` (HMAC trên giá trị chuẩn hóa), `PhoneMasked` | – | SĐT hợp lệ VN/quốc tế | – | – | SĐT sai định dạng → giữ lead, gắn cờ |
| 5 | SYS | Đồng ý xử lý dữ liệu: form mang `consentVersion` → `crm.Consent`; nguồn không có đồng ý → chỉ được liên hệ phản hồi yêu cầu | – | – | ⚠BQ-31 | – | – |
| 6 | SYS | Chống trùng: (a) `CustomerContactPoint (Channel, ValueHash)` khớp → `Lead.CustomerId`; (b) lead mở cùng dự án cùng `PhoneHash` → lead mới `DUPLICATE`, `DuplicateOfLeadId`, thêm `Activity` vào lead gốc; (c) khớp mờ (tên chuẩn hóa + email/SĐT gần) → `DuplicateCandidate OPEN` | – | CHECK LeftId < RightId | `CRM_CUSTOMER_PROTECTION.matchKeys` ⚠BQ-30 | `Lead.DuplicateDetected` | – |
| 7 | SYS | Bảo vệ khách: khách đã có `ProtectedUntil > now` thuộc owner khác (Sale/đại lý) → lead không giao cho bên gửi, ghi nhận nguồn, tạo việc cho GĐKD | – | `requireInteractionWithinDays` | `CRM_CUSTOMER_PROTECTION` ⚠BQ-30 | `Lead.OwnershipConflict` | – |
| 8 | SYS + AI | `Score` = điểm quy tắc tất định (nguồn, đủ thông tin, hành vi) ± điều chỉnh mô hình AI; lưu `ScoreModelVersion` | – | 0–100 | – | `Lead.Scored` | AI lỗi → chỉ điểm quy tắc |
| 9 | SYS | Phân công: lead từ đại lý → `AGY` của đại lý đó; còn lại vòng tròn có trọng số theo đội dự án, tải hiện tại, ca trực | `crm.lead.assign` (thủ công) | Người nhận có phạm vi dự án | đề xuất `CRM_LEAD_ASSIGNMENT` (mới) | `Lead.Assigned` | Không ai trong ca → hàng đợi trưởng nhóm |
| 10 | AI / SYS | Tạo `crm.Activity` lịch chăm sóc (gọi lần đầu trong SLA, nhắn Zalo D+1, mời tham quan D+3…) `Source=AI_PROPOSAL`: **L5** nếu tenant bật cho tác vụ này, ngược lại L3 chờ Sale xác nhận | (SYSTEM) | Không vượt giờ liên hệ cho phép; đồng ý còn hiệu lực | – | `Activity.Scheduled` | – |
| 11 | SALE | Liên hệ: `NEW→CONTACTING`; chất lượng → `QUALIFIED`; chuyển đổi → tạo/khớp `crm.Customer` + `CustomerEntityLink` + `Opportunity` → `CONVERTED` | `crm.lead.update`, `crm.customer.create` | Khách trùng → bắt buộc chọn khách sẵn có | – | `Lead.Converted` | Quá SLA chưa liên hệ → `Lead.SlaBreached`, tái phân công |
| 12 | GDKD | Giải quyết `DuplicateCandidate` (MERGED/DISMISSED), gộp khách (`CustomerMerge`) | `crm.duplicate.resolve` | Không gộp khách đã có giao dịch của pháp nhân khác ngoài phạm vi | – | `Customer.Merged` | – |

### 2.3. P-C · Giữ chỗ → đặt cọc (E2)

```mermaid
flowchart TB
  subgraph SL["Sale / Đại lý"]
    H1["Chọn căn AVAILABLE, chọn khách"] --> H2["Lệnh giữ chỗ"]
    Q1["Báo giá → khách chấp nhận"] --> D1["Lập Deposit"]
  end
  subgraph SYS["M09 Sales + M06 + M12"]
    H3{"UPDLOCK Property<br/>Status=AVAILABLE?<br/>Gate ≥ HOLD? hạn mức?"}
    H3 -->|"có"| H4["INSERT Transaction HOLD (IsActive=1) + Hold ACTIVE<br/>Property→HOLD"]
    H3 -->|"không / unique vi phạm"| H5["SAL_PROPERTY_NOT_AVAILABLE"]
    J1["Job hết hạn (mỗi phút)"] --> J2["Hold EXPIRED, Transaction EXPIRED, Property AVAILABLE<br/>hoặc đẩy hàng đợi"]
    D2["Transaction BOOKED, Property BOOKED<br/>PaymentSchedule đặt cọc ACTIVE + VA"]
    D3["Tiền về → phân bổ → Deposit PAID<br/>Transaction/Property DEPOSITED"]
  end
  subgraph CU["Khách hàng"]
    P1["Chuyển khoản vào VA"]
  end
  H2 --> H3
  H4 --> Q1
  D1 --> D2 --> P1 --> D3
```

| # | Tác nhân | Hành động hệ thống | Quyền | Kiểm tra | Quy tắc | Sự kiện | Ngoại lệ |
|---|---|---|---|---|---|---|---|
| 1 | SALE/AGY | Lệnh `PlaceHold(PropertyId, CustomerId, idempotencyKey)` | `sal.hold.create` (phạm vi: dự án, đại lý được phân giỏ – E4) | Khách có đồng ý hợp lệ; khách không bị bảo vệ bởi owner khác ⚠BQ-30 | – | – | Idempotency key trùng → trả kết quả cũ |
| 2 | SYS | Trong 1 transaction: `SELECT … FROM prop.Property WITH (UPDLOCK, ROWLOCK) WHERE Id=@p` | – | `SalesStatus='AVAILABLE'`; `Subdivision.SalesGateLevel ≥ HOLD`; người nước ngoài: `ForeignBuyerEligible=1` + hạn mức ⚠BQ-35 | `SAL_GATE_REQUIREMENTS`, `SAL_FOREIGN_OWNERSHIP` | – | Không AVAILABLE → `SAL_PROPERTY_NOT_AVAILABLE`; cổng → `SAL_GATE_CLOSED` |
| 3 | SYS | Hạn mức: `sp_getapplock('hold-quota:{SalesUserId|AgencyPartnerId}')` rồi đếm Hold ACTIVE | – | `maxActivePerSale`, `maxActivePerAgency` | `SAL_HOLD_POLICY` ⚠BQ-36 | – | `SAL_HOLD_QUOTA_EXCEEDED` |
| 4 | SYS | INSERT `sal.Transaction(Status='HOLD', IsActive=1, SalesChannel, AgencyPartnerId, PriceListLineId=dòng ACTIVE)`, `TransactionParty(BUYER, 100%)`, `sal.Hold(ExpiresAt=now+durationHours, QueuePosition=1, HoldAmount=0)`; `PropertyStatusService.Change(p, SALES, HOLD, …, source=Transaction)` (ghi `ActiveTransactionId`, `PropertyStatusHistory`) | – | Unique lọc `U(PropertyId) WHERE IsActive=1` là chốt chặn cuối: lỗi 2601/2627 → `SAL_PROPERTY_NOT_AVAILABLE` | `SAL_HOLD_POLICY.allowMoney` ⚠BQ-12 (mặc định không thu tiền) | `Hold.Created`, `Transaction.StatusChanged`, `Property.StatusChanged` | – |
| 5 | SYS (job `sal.HoldExpiry`, mỗi phút, Hangfire khóa phân tán) | Lấy lô ≤500 `Hold ACTIVE, QueuePosition=1, ExpiresAt ≤ now`; mỗi hold một transaction: khóa Property, đọc lại Hold (có thể đã CONVERTED), `Hold→EXPIRED`, `Transaction→EXPIRED` (IsActive=0), Property `→AVAILABLE` hoặc đẩy hàng đợi (bước 6) | – | Idempotent: chỉ xử lý khi Hold vẫn ACTIVE | – | `Hold.Expired` (→ thông báo Sale/đại lý) | Lỗi một hold không chặn lô |
| 6 | SYS | **Hàng đợi (chỉ khi `queueEnabled`)** ⚠BQ-36: hold vị trí ≥2 không chiếm Transaction active; khi vị trí 1 kết thúc → vị trí 2 được kích hoạt trong cùng transaction: Transaction `→HOLD/IsActive=1`, `HeldAt=now`, `ExpiresAt` tính lại, `QueuePosition` giảm 1 cho cả hàng | – | Xem §9 sửa 02 (trạng thái chờ của Transaction) | `SAL_HOLD_POLICY.queueEnabled` | `Hold.Promoted` | Khách vị trí 2 hết nhu cầu → RELEASED |
| 7 | SALE | Báo giá → khách chấp nhận (§2.4) | `sal.quotation.*` | – | – | `Quotation.Accepted` | – |
| 8 | SALE | `CreateDeposit`: `sal.Deposit(PENDING_PAYMENT, Amount, DueDate, SignContractBy)`, Hold `→CONVERTED`, Transaction `HOLD→BOOKED` (hoặc tạo thẳng BOOKED nếu căn AVAILABLE – qua bước 2–4), Property `→BOOKED`; M12 tạo `col.PaymentSchedule` (ContractId NULL, ACTIVE) với `Installment(Component=DEPOSIT)`, `col.VirtualAccount` | `sal.deposit.create` | Gate ≥ DEPOSIT; `AcceptedQuotationId` còn hiệu lực; `Amount ≤ maxPctOfPrice`; hồ sơ khách đủ (CCCD đã xác minh) | `SAL_DEPOSIT_POLICY` ⚠BQ-12/17, `COL_PAYMENT_CAPS.depositCountsInFirst` | `Deposit.Created`, `Transaction.StatusChanged` | – |
| 9 | LGL/SADM | Nếu dùng thỏa thuận đặt cọc: `ctr.Contract(ContractKind=DEPOSIT_AGREEMENT)` theo P-E rút gọn (checks áp dụng: PARTY_MATCH, PROPERTY_AVAILABLE, PRICE_MATCH_QUOTATION, SALES_GATE_CONTRACT→mức DEPOSIT, SIGNING_AUTHORITY, TEMPLATE_CURRENT) | `ctr.contract.*` | `Deposit.AgreementContractId` | – | `Contract.Signed` (kind DEPOSIT_AGREEMENT) | – |
| 10 | SYS | Thu tiền cọc (§2.6.4) → `Deposit.PaidAmount`; khi `PaidAmount = Amount` → `Deposit PAID`, Transaction/Property `→DEPOSITED` | – | Đủ 100% (đề xuất; ⚠BQ-65) | – | `Deposit.Paid` | Thiếu → giữ PENDING_PAYMENT |
| 11 | SYS (job hằng ngày) | Deposit quá `DueDate` chưa đủ tiền, hoặc quá `SignContractBy` chưa ký HĐ → nhắc Sale/GĐKD + tạo **đề xuất** `Cancellation` (DRAFT) – không tự hủy | – | – | `SAL_DEPOSIT_POLICY.forfeitRule` | `Deposit.Overdue`, `Deposit.SignDeadlinePassed` | – |

**Tranh chấp cùng giây (BUSINESS_ANALYSIS §7.1).** Hai đại lý A, B gửi `PlaceHold` cùng căn: transaction của A lấy `UPDLOCK` trên dòng
`prop.Property` trước; B chờ khóa (≤ `LOCK_TIMEOUT` 5 s). A commit → B đọc `SalesStatus='HOLD'` → rollback, trả 409
`SAL_PROPERTY_NOT_AVAILABLE` (thông điệp: "Sản phẩm vừa được giữ chỗ bởi kênh khác", **không** lộ tên đại lý A). Nếu một đường mã thiếu khóa,
unique lọc trên `sal.Transaction(PropertyId)` vẫn chặn. Bị hết thời gian chờ khóa → `SAL_PROPERTY_BUSY` (client thử lại). Test tải
bắt buộc: 50 yêu cầu song song/căn → đúng 1 thành công (Phase 1 BQ-50: 500 booking/phút).

### 2.4. P-D · Báo giá (`QuotationCalculator`)

Máy tính **thuần, tất định** (`Domain/QuotationCalculator`, phiên bản `CalcEngineVersion`), đầu vào là snapshot dữ liệu đã đọc; số tiền
không bao giờ nhận từ client hay AI (`sal.quote_calculate` của AI gọi chính máy tính này ở chế độ xem trước, L3 tạo DRAFT).

| Bước | Thao tác | Nguồn | Ghi ra |
|---|---|---|---|
| 1 | Lấy dòng giá: `PriceListLine` của phiên bản **ACTIVE tại thời điểm báo giá** (hoặc của báo giá còn hạn nếu đang giữ giá – §8 #6) | `prop.PriceListLine` | `PriceListLineId`, `PriceExVat`, `LandValueDeductible` |
| 2 | Tập dữ kiện (facts) §5.2 | Property, Subdivision, Customer, Transaction nhóm, kế hoạch thanh toán, ngày, kênh | – |
| 3 | Lọc chính sách: `SalesPolicy.Status=APPROVED`, hiệu lực tại ngày báo giá, `ConditionJson` đúng | `prop.SalesPolicy` | danh sách ứng viên |
| 4 | Sắp xếp theo `Priority` tăng dần, rồi `PolicyCode`; áp luật cộng dồn §5.5; tính từng chính sách theo `CalculationJson`; trần từng chính sách (`MaxValuePct`, `cap`) | §5 | `QuotationPolicyLine(ApplyOrder, BaseAmount, Amount)` |
| 5 | `DiscountTotal = Σ Amount` của chính sách `effect=PRICE_REDUCTION`; `NetPriceExVat = PriceExVat − DiscountTotal` (≥ 0) | – | `DiscountTotal`, `NetPriceExVat` |
| 6 | VAT: `VatBase = NetPriceExVat − LandValueDeductible` (≥ 0); `VatAmount = round(VatBase × ratePct)` | `TAX_VAT` ⚠BQ-20 (chiết khấu có làm giảm giá đất được trừ? mặc định **không**) | `VatAmount` |
| 7 | Phí bảo trì: `MaintenanceFee = round(NetPriceExVat × pctOfPriceExVat)` | `MAINTENANCE_FUND` ⚠BQ-21 (tính trên giá trước hay sau chiết khấu – mặc định sau) | `MaintenanceFee` |
| 8 | Làm tròn theo `PRICE_ROUNDING.level` (LINE: từng bước 5–7; TOTAL: chỉ tổng); `TotalPrice = NetPriceExVat + VatAmount + MaintenanceFee` | `PRICE_ROUNDING` | `TotalPrice` |
| 9 | Lịch xem trước: chạy thuật toán §2.6.1 với `PaymentPlanTemplate` đã chọn + kiểm tra trần §2.6.2 | `COL_PAYMENT_CAPS` | `ScheduleJson` |
| 10 | Duyệt chiết khấu: `pct = DiscountTotal / PriceExVat × 100`; tìm bậc đầu tiên trong `SAL_DISCOUNT_APPROVAL` có `maxPct ≥ pct`; `approverRole="NONE"` → không cần duyệt; vượt bậc cuối → `SAL_DISCOUNT_EXCEEDS_LIMIT`; có chính sách `MANUAL_BOUNDED` → luôn duyệt ≥ bậc 2 | `SAL_DISCOUNT_APPROVAL` ⚠BQ-15/56 | `RequiresApproval` |
| 11 | Ghi `RuleVersionsJson` (mọi `BusinessRuleVersion.Id` + `SalesPolicy(Id, VersionNo)` đã dùng), `ValidUntil = now + quotationValidityHours` ⚠BQ-70 | – | – |

| # | Tác nhân | Hành động | Quyền | Kiểm tra | Sự kiện | Ngoại lệ |
|---|---|---|---|---|---|---|
| 1 | SALE/AGY/AI(L3) | Tạo `Quotation DRAFT` | `sal.quotation.create` | Property có Transaction active của chính người tạo, hoặc AVAILABLE (báo giá tham khảo, `TransactionId` NULL) | – | Không có phiên bản ACTIVE → `PROP_NO_ACTIVE_PRICE` |
| 2 | SALE | Phát hành: không cần duyệt → `ISSUED`; cần duyệt → `PENDING_APPROVAL` (workflow `QUOTATION_DISCOUNT`, người duyệt = `approverRole`) | `sal.quotation.issue` | Tính lại toàn bộ khi phát hành (không tin bản nháp cũ) | `Quotation.Issued` / `Quotation.Submitted` | Kết quả lệch bản nháp → trả bản mới để xác nhận |
| 3 | GDKD/CEO | Duyệt/từ chối | `sal.discount.approve` (step-up) | Người duyệt ≠ người lập; bậc vai trò ≥ yêu cầu | `Quotation.Approved` | Từ chối → `REJECTED` |
| 4 | SALE | Khách chấp nhận → `ACCEPTED`; `Transaction.AcceptedQuotationId`; báo giá ISSUED khác của cùng giao dịch → `SUPERSEDED` | `sal.quotation.accept` | `now ≤ ValidUntil`; giao dịch còn active | `Quotation.Accepted` | Hết hạn → `SAL_QUOTATION_EXPIRED` |

### 2.5. P-E · Xử lý hợp đồng (E3 – ví dụ 2 của master prompt)

```mermaid
flowchart TB
  subgraph SA["Sale Admin"]
    E1["Tạo HĐ từ mẫu (Transaction DEPOSITED)"] --> E2["Chạy kiểm tra"]
    E6["Phát hành ký / ghi nhận ký tay"]
  end
  subgraph AIC["CONTRACT Agent"]
    AI1["ctr.consistency_check (WARN, giải thích)"] ; AI2["ctr.compare_versions"]
  end
  subgraph LG["Pháp chế"]
    E3["Rà soát pháp lý"]
  end
  subgraph AP["Người duyệt / Người ký"]
    E4["Duyệt HĐ (workflow SALE_CONTRACT)"] ; E7["Ký (SigningAuthority)"]
  end
  subgraph CUS["Khách hàng"]
    K1["Ký số qua nhà cung cấp / ký tay"]
  end
  subgraph SYS["Hệ thống"]
    S1["Trộn dữ liệu → ContractVersion (SHA-256)"] ; S2["ContractCheck ×10"] ; S5["CONTRACT_SIGNED → lịch TT ACTIVE → sự kiện"]
  end
  E1 --> S1 --> E2 --> S2
  S2 -->|"còn FAIL"| E1
  S2 -->|"PASS/WARN"| E3
  AI1 -.-> E3
  E3 -->|"yêu cầu sửa"| E1
  E3 --> E4 --> E6 --> K1 --> E7 --> S5
```

| # | Tác nhân | Hành động hệ thống | Quyền | Kiểm tra | Quy tắc | Sự kiện | Ngoại lệ |
|---|---|---|---|---|---|---|---|
| 1 | SADM / AI(L3) | `ctr.Contract DRAFT` (`ContractKind` theo loại SP, `TemplateId` = mẫu APPROVED hiệu lực, `QuotationId` = báo giá ACCEPTED, giá trị copy từ báo giá); `ContractNo` qua `INumbering`; Transaction `DEPOSITED→CONTRACT_DRAFTING`, Property `SalesStatus` giữ `DEPOSITED` (mapping §3.1) | `ctr.contract.draft` | Gate ≥ CONTRACT; U(TransactionId, ContractKind) với HĐ chưa hủy | – | `Contract.Drafted` | Đã có HĐ hiệu lực → `CTR_DUPLICATE_CONTRACT` |
| 2 | SYS | Trộn `MergeFieldsJson` (bên mua hiện hành từ `TransactionParty`, SP, giá, lịch §2.6.1) → `ContractVersion(VersionNo, DocumentId, ContentSha256)`; `GeneratedDocumentId` | – | Mọi trường bắt buộc của mẫu có dữ liệu | – | – | Thiếu trường → `CTR_MERGE_FIELD_MISSING` (liệt kê) |
| 3 | SYS | `DRAFT→CHECKING`; chạy 10 `ContractCheck` (bảng dưới) cho `VersionNo` hiện tại; mọi FAIL → về `DRAFT` | `ctr.contract.check` | – | xem bảng | `Contract.Checked` | – |
| 4 | AI | `ctr.consistency_check`: đối chiếu văn bản đã trộn ↔ dữ liệu (điều khoản tay sửa), ghi `ContractCheck(CheckedByType=AI_AGENT)` **tối đa WARN**, có trích dẫn | (quyền người gọi) | – | – | – | – |
| 5 | LGL | `CHECKING→LEGAL_REVIEW→PENDING_APPROVAL` (hoặc trả về DRAFT kèm ghi chú). Sửa nội dung = `ContractVersion` mới → chạy lại checks | `ctr.contract.legal_review` | Không còn FAIL cho version hiện tại; WARN phải có ghi chú xử lý | – | – | – |
| 6 | Người duyệt | Workflow `SALE_CONTRACT` → `APPROVED` | `ctr.contract.approve` (step-up) | Người duyệt ≠ người lập ≠ người rà soát pháp lý (SoD); version được duyệt = version sẽ ký (SHA-256) | – | `Contract.Approved` | Từ chối → DRAFT |
| 7a | SADM | Ký số: `SignatureRequest(CREATED→SENT)`, Contract `→SENT_FOR_SIGNING`; webhook nhà cung cấp cập nhật `PARTIALLY_SIGNED/COMPLETED/DECLINED/EXPIRED` | `ctr.contract.send_sign` | `SignerUserId` có `core.SigningAuthority` (DocumentScope SALE_CONTRACT/ALL, `MaxAmount ≥ ContractValueIncVat`, dự án, hiệu lực) | ⚠BQ-40 | `SignatureRequest.Completed` | DECLINED/EXPIRED → về APPROVED, gửi lại |
| 7b | SADM + KT | Ký tay: tải bản scan `SignedDocumentId`, nhập `SignedDate`; người thứ hai đối chiếu bản scan với version đã duyệt rồi xác nhận | `ctr.contract.record_signed` / `ctr.contract.verify_signed` | Người ghi ≠ người xác nhận | – | – | Bản scan khác version → không xác nhận |
| 8 | SYS | Một transaction: Contract `→SIGNED` (`SignedDate, EffectiveDate, SignatureMethod`); Transaction `→CONTRACT_SIGNED` (`ContractId`), Property `SalesStatus→CONTRACT_SIGNED`, `PaymentStatus` do projector M12 tính (`AWAITING_PAYMENT`/`ON_TRACK`…); Deposit `PAID→APPLIED`; M12 sinh lịch HĐ (§2.6.1) `VersionNo+1, IsCurrent=1, ACTIVE`, lịch đặt cọc `→SUPERSEDED` (đợt cọc đã thu chuyển sang lịch mới) | – | Kiểm tra trần lần 2 trên lịch thực | `COL_PAYMENT_CAPS` | `Contract.Signed`, `Transaction.StatusChanged`, `PaymentSchedule.Activated` | Lỗi sinh lịch → rollback toàn bộ, HĐ giữ trạng thái trước |
| 9 | Handler | `Contract.Signed` → M10 (E4) hoa hồng dự kiến; M17 (E5) nhật ký doanh số, chưa ghi doanh thu; M21 (`hdo`) tạo `HandoverItem` `NOT_PLANNED` (doc 10); M08 Opportunity `WON`; thông báo khách (cổng) | – | Inbox chống trùng | – | – | – |

**Danh mục `ContractCheck` (mã ở `02 §8`).** Kết quả hệ thống là chuẩn; FAIL chặn trình duyệt.

| CheckCode | Nội dung kiểm | FAIL khi | WARN khi |
|---|---|---|---|
| `PARTY_MATCH` | Bên mua trong HĐ = `TransactionParty` hiện hành; CCCD đã xác minh; tổng `OwnershipPct` = 100 | Lệch tên/số giấy tờ, thiếu bên | Giấy tờ sắp hết hạn |
| `PROPERTY_AVAILABLE` | `Property.ActiveTransactionId = Contract.TransactionId` và Transaction active | Khác | – |
| `PRICE_MATCH_QUOTATION` | `ContractValueExVat/VatAmount/MaintenanceFee/LandValueDeductible` = Quotation ACCEPTED | Lệch bất kỳ | – |
| `POLICY_VALID` | Mọi `QuotationPolicyLine` còn là phiên bản đã duyệt; báo giá chấp nhận trong hạn | Chính sách bị RETIRED/REJECTED trước khi báo giá chấp nhận | Chính sách hết hiệu lực sau ngày chấp nhận (được giữ) |
| `SCHEDULE_MATCH` | Lịch trộn trong HĐ = kết quả §2.6.1 tái tính | Lệch số/ngày | – |
| `PAYMENT_CAPS` | §2.6.2 trên lịch HĐ, quy tắc hiệu lực tại ngày ký dự kiến | Vượt trần | Cách trần < 0,5 điểm % |
| `SALES_GATE_CONTRACT` | `Subdivision.SalesGateLevel = CONTRACT` (với DEPOSIT_AGREEMENT: ≥ DEPOSIT) | Chưa đạt | Văn bản căn cứ hết hạn ≤ 30 ngày |
| `SIGNING_AUTHORITY` | `SigningAuthority` của người ký dự kiến | Không có/hết hạn/vượt `MaxAmount` | – |
| `FOREIGN_ELIGIBILITY` | Bên mua `IsForeigner=1` → `ForeignBuyerEligible`, hạn mức tòa/khu | Vượt hạn mức ⚠BQ-35 | Còn < 5% hạn mức |
| `TEMPLATE_CURRENT` | Mẫu APPROVED và hiệu lực tại ngày ký dự kiến | RETIRED | Có phiên bản mới hơn đang chờ duyệt |

### 2.6. P-F · Lịch thanh toán & thu tiền (E3 – ví dụ 3 của master prompt)

#### 2.6.1. Thuật toán sinh lịch (tất định)

Đầu vào: `NetPriceExVat (N)`, `VatAmount (V)`, `MaintenanceFee (M)`, `SignedDate` (hoặc ngày dự kiến khi xem trước), dòng
`PaymentPlanTemplateLine` theo `SeqNo`, danh sách `Deposit` đã thu, quy tắc `PRICE_ROUNDING`. Đầu ra: danh sách `col.Installment`.

```text
function GenerateSchedule(tpl, N, V, M, signDate, depositsPaid, rounding):
  lines = tpl.Lines.OrderBy(SeqNo)
  assert count(lines where BasisType=REMAINDER and Component=PRINCIPAL) == 1          // CHECK 02 §5
  out = []; sumEx = 0; sumVat = 0
  for L in lines where BasisType ∉ {REMAINDER, MAINTENANCE_FEE}:
     switch L.BasisType:
       PCT_OF_PRICE_EX_VAT : ex = round(N × L.Pct/100);  vat = round(V × L.Pct/100)       // VAT phân bổ cùng tỷ lệ
       PCT_OF_PRICE_INC_VAT: gross = round((N+V) × L.Pct/100); ex = round(gross × N/(N+V)); vat = gross − ex
       FIXED_AMOUNT        : gross = L.Amount;  ex = round(gross × N/(N+V)); vat = gross − ex
     out.add(Inst(L, ex, vat)); sumEx += ex; sumVat += vat
  R = lines.Single(REMAINDER)
  exR = N − sumEx; vatR = V − sumVat
  if exR < 0 or vatR < 0: fail COL_SCHEDULE_OVER_100
  if exR + vatR > 0: out.add(Inst(R, exR, vatR))  else: fail COL_SCHEDULE_REMAINDER_ZERO  // AmountDue > 0 (CHECK)
  for L in lines where BasisType = MAINTENANCE_FEE: out.add(Inst(L, M, 0))           // Component MAINTENANCE_FEE, không VAT
  // Khấu trừ tiền cọc (⚠BQ-65, mặc định: vào các đợt PRINCIPAL theo SeqNo cho tới khi hết)
  credit = Σ depositsPaid.Amount
  prepend Inst(SeqNo=0, Component=DEPOSIT, AmountDue=credit, AmountPaid=credit, Status=PAID)  // mang phân bổ cũ sang
  for I in out where Component=PRINCIPAL order by SeqNo while credit > 0:
     d = min(credit, I.AmountDue); I.AmountDue −= d; credit −= d                       // đợt về 0 → bỏ đợt, ghi chú
  for I in out: I.DueDate = ResolveDueDate(I, signDate)   // ON_SIGNING: signDate; DAYS_AFTER_SIGNING: signDate+DaysOffset;
                                                          // FIXED_DATE: FixedDate; MILESTONE/ON_HANDOVER/ON_CERTIFICATE: NULL
                                                          // (PlannedDueDate = ForecastDate của Milestone nếu có, chỉ để dự báo dòng tiền)
  I.Status = NOT_DUE for all; TotalAmount = Σ AmountDue (+ credit DEPOSIT)
  assert Σ(principal ex) = N and Σ(principal vat) = V            // bất biến kiểm tra trong transaction
  return out
```

- Làm tròn: `round` = `PRICE_ROUNDING` (VND 0 chữ số, AWAY_FROM_ZERO – chờ KTT); chênh lệch làm tròn **luôn dồn vào dòng REMAINDER** ⇒ tổng
  khớp tuyệt đối.
- `MilestoneId` của đợt MILESTONE: tìm `prj.Milestone` theo `(ProjectId, MilestoneCode)` ưu tiên `SubdivisionId` của sản phẩm, rồi
  phân khu cha, rồi cấp dự án (`SubdivisionId` NULL). Không tìm thấy → `COL_MILESTONE_NOT_DEFINED` (chặn tạo lịch).
- Lịch xem trước trong báo giá dùng cùng hàm (`ScheduleJson`); `SCHEDULE_MATCH` so sánh lại khi ký.
- ⚠ `col.Installment` hiện chỉ có `AmountDue` (gồm VAT); phần `ex/vat` cần lưu để lập hóa đơn và kiểm trần theo `PRICE_EX_VAT` → đề xuất
  thêm cột ở §9.

Ví dụ minh họa (dùng kết quả §5.6: N = 3.261.750.000, V = 291.175.000, M = 65.235.000, cọc đã thu 100.000.000; mẫu STANDARD):

| SeqNo | Trigger | Basis | Ex VAT | VAT | AmountDue |
|---|---|---|---|---|---|
| 0 | – | DEPOSIT (đã thu) | – | – | 100.000.000 (PAID) |
| 1 | ON_SIGNING | 30% ex VAT | 978.525.000 | 87.352.500 | 1.065.877.500 − 100.000.000 = **965.877.500** |
| 2 | MILESTONE `TOP_OUT` | 20% | 652.350.000 | 58.235.000 | 710.585.000 |
| 3 | DAYS_AFTER_SIGNING 180 | 20% | 652.350.000 | 58.235.000 | 710.585.000 |
| 4 | ON_HANDOVER | 25% | 815.437.500 | 72.793.750 | 888.231.250 |
| 5 | ON_HANDOVER | MAINTENANCE_FEE | – | – | 65.235.000 |
| 6 | ON_CERTIFICATE | REMAINDER | 163.087.500 | 14.558.750 | 177.646.250 |
| | | **Tổng gốc** | **3.261.750.000** | **291.175.000** | 3.552.925.000 + 65.235.000 bảo trì |

#### 2.6.2. Kiểm tra trần thu `COL_PAYMENT_CAPS` ⚠BQ-16/17

```text
function CheckCaps(installments, rule, contract, asOf):   // rule = phiên bản hiệu lực tại ngày ký (lập lịch) hoặc asOf (khi DUE)
  basis = rule.basis == "PRICE_EX_VAT" ? contract.N : contract.N + contract.V
  amt(I) = rule.basis == "PRICE_EX_VAT" ? I.PrincipalExVat : I.AmountDue
  eligible = installments where Component ∉ (rule.maintenanceFeeExcluded ? {MAINTENANCE_FEE, LATE_INTEREST} : {LATE_INTEREST})
                         and Status ≠ CANCELLED
  first   = Σ amt over eligible with TriggerType = ON_SIGNING  (+ DEPOSIT nếu rule.depositCountsInFirst)
  preHO   = Σ amt over eligible with TriggerType ∉ {ON_HANDOVER, ON_CERTIFICATE}   (+ DEPOSIT)
  preCert = Σ amt over eligible with TriggerType ≠ ON_CERTIFICATE                  (+ DEPOSIT)
  violations = []
  if first   > basis × rule.firstPaymentMaxPct/100      : violations += FIRST
  if preHO   > basis × rule.beforeHandoverMaxPct/100    : violations += BEFORE_HANDOVER
  if preCert > basis × rule.beforeCertificateMaxPct/100 : violations += BEFORE_CERTIFICATE
  return violations   // ghi PaymentSchedule.CapCheckJson {ruleVersionId, basis, first, preHO, preCert, violations}
```

| Thời điểm | Hành vi |
|---|---|
| Trình duyệt `PaymentPlanTemplate` | Chạy với giá giả định 1.000.000.000 → vi phạm = chặn trình (`COL_CAP_EXCEEDED`) |
| Báo giá / ký HĐ (`PAYMENT_CAPS`) | Vi phạm = FAIL |
| **Đợt chuyển `NOT_DUE→DUE`** | Tính lũy kế đến hạn: `dueSoFar = Σ amt(I đã DUE/PAID/PARTIALLY_PAID/OVERDUE) + amt(đợt này)`. Nếu Transaction chưa `HANDED_OVER` (tức `HandoverStatus` chưa `HANDED_OVER`/`HANDED_OVER_WITH_DEFECTS`) và `dueSoFar > trần trước bàn giao` (tương tự trước GCN khi chưa `CERTIFIED`) → đợt giữ `NOT_DUE`, ghi cảnh báo `COL_CAP_BLOCKED` (sự kiện `Installment.CapBlocked`, giao KT + LGL); tự thử lại khi Transaction đổi trạng thái hoặc quy tắc đổi phiên bản |

#### 2.6.3. Đến hạn theo mốc và thu hồi mốc (BQ-19)

| # | Tác nhân | Hành động | Quyền | Kiểm tra | Sự kiện | Ghi chú |
|---|---|---|---|---|---|---|
| 1 | PMO (E3: nhập tay; E7: từ M14) | `Milestone PLANNED→REPORTED` (`ActualDate`, `EvidenceDocumentId`) | `prj.milestone.report` | Bằng chứng bắt buộc | – | – |
| 2 | PMO (người 2) | `REPORTED→CONFIRMED` | `prj.milestone.confirm` | `ConfirmedBy <> ReportedBy` (CHECK); AI cấm | `Milestone.Confirmed` | – |
| 3 | SYS (handler M12) | Mọi `Installment` NOT_DUE có `MilestoneId` này: `DueDate = ActualDate + DaysOffset` (≥ ngày xác nhận nếu ActualDate lùi về quá khứ – tránh quá hạn tức thì: `DueDate = max(ActualDate + offset, ConfirmedAt(VN) + noticeDays)`) → nếu `DueDate ≤ today` chạy §2.6.2 rồi `→DUE` | – | Trần thu | `Installment.DueDateSet`, `Installment.Due` | Thông báo khách (cổng/Zalo) |
| 4 | PMO | `CONFIRMED→REVOKED` (`RevokedReason`) | `prj.milestone.revoke` (step-up) | – | `Milestone.Revoked` | – |
| 5 | SYS | Theo `COL_MILESTONE_REVOCATION.action="ALERT_ONLY"`: **không** đổi đợt đã DUE/PAID; đợt NOT_DUE có DueDate tương lai → bỏ `DueDate`; tạo cảnh báo + danh sách đợt ảnh hưởng cho KT/KTT; dừng nhắc nợ & tính lãi cho đợt chưa thanh toán gắn mốc này cho tới khi người xử lý quyết định (hủy đến hạn qua `col.Waiver` hoặc giữ nguyên) | – | – | `Installment.MilestoneRevokedAlert` | ⚠BQ-19 – mọi hành động khác ngoài ALERT_ONLY chưa được thiết kế |

#### 2.6.4. Thu tiền và phân bổ

```mermaid
flowchart LR
  subgraph IN["Nguồn tiền"]
    VA["Sao kê về VA (SePay/ngân hàng)"] ; ST["Sao kê tài khoản thường"] ; CA["Tiền mặt / quầy"] ; BL["Ngân hàng giải ngân vay (HĐ 3 bên)"]
  end
  subgraph M12["M12 Collection"]
    M1["Khớp: VA → Transaction (chắc chắn)<br/>nội dung CK → gợi ý (AI L2)"] --> R1["pay.ReceiptVoucher (TransactionId, PayerCustomerId)"]
    R1 --> AL["Phân bổ theo COL_ALLOCATION_ORDER"]
    AL --> UP["Installment.AmountPaid / Status<br/>Deposit.PaidAmount"]
    M1 -->|"không khớp"| SU["Treo: phiếu chưa phân bổ / dòng sao kê UNMATCHED"]
  end
  subgraph HUM["Kế toán công nợ"]
    K1["Xác nhận khớp không chắc chắn"] ; K2["Xử lý tiền treo, thừa/thiếu"]
  end
  VA --> M1
  ST & BL --> M1
  CA --> R1
  M1 -.-> K1 -.-> R1
  SU --> K2 --> R1
```

| # | Tác nhân | Hành động hệ thống | Quyền | Kiểm tra | Quy tắc | Sự kiện | Ngoại lệ |
|---|---|---|---|---|---|---|---|
| 1 | SYS | Webhook SePay/ngân hàng → `pay.BankWebhookEvent` (U theo mã giao dịch ngân hàng) → `pay.BankStatementLine` | – | Chữ ký webhook; trùng mã → bỏ qua | – | `BankStatementLine.Imported` | – |
| 2 | SYS | Khớp chắc chắn: tiền vào `col.VirtualAccount` ACTIVE → `TransactionId`; ngược lại AI/quy tắc đọc nội dung CK (mã HĐ, SĐT…) → đề xuất (L2) | – | VA CLOSED → không tự khớp | – | – | – |
| 3 | SYS / KT | Tạo `pay.ReceiptVoucher` (khớp chắc chắn: tự động; đề xuất: KT xác nhận) | `pay.receipt.create`, `col.allocation.confirm` | Người lập phiếu thủ công ≠ người xác nhận sao kê (SoD) | – | `Receipt.Recorded` | Không khớp → treo (§8 #8) |
| 4 | SYS | Phân bổ (dưới): mỗi phần là `col.InstallmentAllocation`; UPDATE `Installment SET AmountPaid += @x WHERE Id=@i AND AmountPaid+@x+AmountWaived ≤ AmountDue` (0 dòng → đọc lại, phân bổ tiếp); `ReceiptVoucher.AllocatedAmount += @x` | – | Σ phân bổ ≤ `Amount` (CHECK) | `COL_ALLOCATION_ORDER` (mới, ⚠BQ-63) | `Receipt.Allocated` | – |
| 5 | SYS | Tính lại trạng thái đợt (§3.8); đợt DEPOSIT → cập nhật `Deposit.PaidAmount` (P-C #10); đóng đoạn lãi đang mở tại ngày thu (§2.6.5) | – | – | – | `Installment.Paid` / `Installment.PartiallyPaid` | – |
| 6 | SYS | Thu thừa (phiếu còn `Amount − AllocatedAmount > 0`): **không** tự phân bổ vào đợt NOT_DUE trừ khi quy tắc cho phép; giữ là tiền trả trước chưa phân bổ của giao dịch | – | – | `COL_ALLOCATION_ORDER.allowPrepayNotDue` | `Receipt.Unallocated` | Hoàn tiền thừa → `pay.ReceiptRefund` (workflow `RECEIPT_REFUND`) |
| 7 | KT | Đảo phân bổ (sai khớp): dòng âm `ReversalOfId`, giảm `AmountPaid`, trạng thái đợt tính lại | `col.allocation.reverse` | Kỳ kế toán của phiếu mở (E5) | – | `Allocation.Reversed` | – |

**Thứ tự phân bổ mặc định** (`COL_ALLOCATION_ORDER`, cấu hình được, ⚠BQ-63): (1) chỉ các đợt `DUE/OVERDUE/PARTIALLY_PAID` của đúng giao dịch;
(2) sắp `DueDate` tăng dần, rồi `SeqNo`; (3) `LATE_INTEREST` đặt **sau** gốc cùng hạn (bảo vệ khách – chờ xác nhận); (4) `MAINTENANCE_FEE` chỉ nhận
tiền nếu khoản thu chỉ định rõ hoặc đợt bảo trì là đợt duy nhất còn nợ (tài khoản thu hộ riêng – ⚠BQ-21). **Bắt buộc người xác nhận** khi: khớp
không qua VA; số tiền không bằng tổng một tập đợt liền nhau; có đợt bị `COL_CAP_BLOCKED`/thu hồi mốc; người nộp khác bên mua hiện hành.

#### 2.6.5. Lãi chậm trả (job `col.LateInterest`, 01:00 giờ VN hằng ngày) ⚠BQ-18/54

```text
for I in Installment where Status=OVERDUE and Component ≠ LATE_INTEREST:
  rule = COL_LATE_INTEREST hiệu lực (phạm vi HĐ) tại từng ngày; startDate = I.DueDate + 1 (hoặc + graceDays nếu ân hạn "dời ngày" – ⚠BQ-64)
  open = LateInterestAccrual cuối của I (ToDate)
  // Tạo đoạn mới tại: cuối tháng, ngày có phân bổ (đóng theo dư nợ cũ), ngày đổi phiên bản quy tắc / lãi suất tham chiếu
  seg = [max(startDate, open.ToDate+1), breakpoint]; Days = ToDate − FromDate + 1 (ACT/365)
  Amount = round(OutstandingAmountTrongĐoạn × AnnualRatePct/100 × Days/365); áp capPctOfOverdue nếu có
  INSERT LateInterestAccrual(ACCRUED, RuleVersionId)   // U(InstallmentId, FromDate) ⇒ chạy lại không trùng
```
Lãi **chưa là khoản phải thu** cho tới khi KT lập `Installment(Component=LATE_INTEREST)` gom các đoạn ACCRUED (workflow
`LATE_INTEREST_BILLING`) → đoạn `BILLED`. Miễn giảm qua `col.Waiver` (`COLLECTION_WAIVER`) → `WAIVED`.

#### 2.6.6. Nhắc nợ (dunning)

| Stage | Mốc mặc định (ví dụ, cấu hình ở `COL_DUNNING_POLICY` – mới, ⚠BQ-68) | Kênh | Mặc định tự chủ |
|---|---|---|---|
| `PRE_DUE` | D−7 | ZALO/EMAIL | L5 nếu tenant bật (rủi ro thấp) |
| `DUE` | D0 | ZALO/SMS | L4 |
| `OVERDUE_1` | D+7 | ZALO/SMS/CALL | L4 |
| `OVERDUE_2` | D+30 | CALL/LETTER | L4 |
| `FINAL_NOTICE` | D+60 | LETTER (pháp chế duyệt nội dung) | L4, cấm L5 |

Job hằng ngày tạo `col.DunningAction(PLANNED)` (U(InstallmentId, Stage, Channel) chống trùng); COLLECTION Agent soạn nội dung từ
`TemplateCode` (`col.reminder_draft`, che PII, không bịa số – số lấy từ Installment) → `ContentSnapshot`, `AiProposalId`. Stage được bật L5:
`PLANNED→APPROVED` (người duyệt = SYSTEM theo chính sách) `→SENT`; còn lại `→PENDING_APPROVAL` chờ `col.dunning.approve`. Huỷ tự động khi đợt
đã PAID/WAIVED hoặc bị dừng do thu hồi mốc. Khách rút đồng ý kênh marketing **không** chặn thông báo nghĩa vụ hợp đồng (⚠BQ-31 xác nhận).

### 2.7. P-G · Hủy giao dịch, đổi căn, chuyển nhượng HĐ

| Nghiệp vụ | Bảng / workflow | Bước chính | Dòng tiền | Hệ quả hạ nguồn |
|---|---|---|---|---|
| **Hủy giữ chỗ** | `Cancellation(CancelType=HOLD_RELEASE)` hoặc lệnh trực tiếp `sal.hold.release` | Hold `→RELEASED`, Transaction `→RELEASED` | Không (BQ-12) | `Hold.Released` |
| **Hủy trước HĐ** (BOOKED/DEPOSITED/CONTRACT_DRAFTING) | `Cancellation` → `TRANSACTION_CANCEL` | DRAFT (SALE/hệ thống đề xuất) → PENDING_APPROVAL → APPROVED: Transaction `→CANCELLED`; Deposit `→FORFEITED` hoặc `REFUND_PENDING`; Contract chưa ký `→CANCELLED`; lịch `→CLOSED`, đợt chưa thu `→CANCELLED`; VA `→CLOSED`; Dunning `PLANNED/PENDING_APPROVAL→CANCELLED`; Property `SalesStatus→CANCELLED`, rồi lệnh mở bán lại tường minh theo `PROP_RERELEASE_POLICY` (§3.1) | `CollectedAmount` = Σ phân bổ ròng; `PenaltyAmount` theo `SAL_DEPOSIT_POLICY.forfeitRule`; `RefundAmount` → `pay.ReceiptRefund` (`RECEIPT_REFUND`, người lập ≠ người duyệt ≠ thủ quỹ chi) → Deposit `REFUNDED`, Cancellation `COMPLETED` | `Transaction.Cancelled` → E4 đảo hoa hồng dự kiến; E5 phân loại lại tiền giữ lại thành thu nhập phạt |
| **Thanh lý HĐ** (vi phạm/thỏa thuận) | `Cancellation(PAYMENT_DEFAULT/CUSTOMER_REQUEST/DEVELOPER_DECISION)` + HĐ con `ContractKind=LIQUIDATION` | Như trên nhưng Property `SalesStatus→LIQUIDATING` từ khi `Cancellation` vào PENDING_APPROVAL tới khi COMPLETED (rồi `CANCELLED` + mở bán lại theo `PROP_RERELEASE_POLICY`); Transaction `→TERMINATED`, Contract `→TERMINATED` (rồi `LIQUIDATED` khi biên bản thanh lý ký); lãi ACCRUED `→CANCELLED` hoặc chuyển thành phạt | Phạt theo điều khoản HĐ (giá trị nhập + duyệt); hoàn phần còn lại | `Contract.Terminated`, `Transaction.Terminated` → E4 thu hồi hoa hồng đã chi (⚠BQ-33), E5 đảo doanh số/ghi nhận, M01 trừ doanh số ký kỳ hủy (không sửa kỳ cũ – §8 #12) |
| **Đổi căn** (§8 #2, ⚠BQ-39 trước HĐ) | `UnitSwap` → `UNIT_SWAP` | (1) Tạo Transaction đích ở căn mới `HOLD` (giữ căn trong thời gian duyệt, P-C #2–4) + `UnitSwap DRAFT`; (2) báo giá căn mới; (3) APPROVED: một transaction CSDL: Transaction nguồn `→SWAPPED_OUT`, đích `→` trạng thái tương ứng (BOOKED nếu nguồn đã cọc; CONTRACT_DRAFTING nếu nguồn đã ký – HĐ mới + thanh lý HĐ cũ), `SwappedFromTransactionId`; Property nguồn `SalesStatus→CANCELLED` (mở bán lại theo `PROP_RERELEASE_POLICY`), đích theo mapping §3.1 | `TransferredAmount` = Σ phân bổ ròng nguồn − phí đổi: tạo dòng phân bổ âm (`ReversalOfId`) trên đợt nguồn và dòng dương vào lịch đích **từ cùng `ReceiptVoucher`** (không ra/vào quỹ); phần dư > nghĩa vụ đích → tiền trả trước chưa phân bổ | `UnitSwap.Completed` → E4 đảo hoa hồng giao dịch nguồn, tính lại cho đích; E5 bút toán chuyển công nợ giữa hai giao dịch |
| **Chuyển nhượng HĐ** (§8 #3) | `ContractTransfer` → `CONTRACT_TRANSFER`; HĐ con `TRANSFER_AGREEMENT` | Guard: Transaction `CONTRACT_SIGNED`, không có đợt OVERDUE (đề xuất, ⚠BQ-69), khách mới qua chống trùng + đồng ý; APPROVED + văn bản chuyển nhượng ký → COMPLETED: `TransactionParty` cũ `ValidTo=EffectiveAt`, bên mới `ValidFrom=EffectiveAt, ContractTransferId`; **giữ nguyên** Transaction, lịch, lịch sử phân bổ | `TransferFee` → đợt `Component=OTHER` trên lịch hiện hành (phiên bản lịch mới) | `ContractTransfer.Completed` → cổng khách: thu quyền người cũ, cấp người mới; E5 đổi đối tượng công nợ; M13 cập nhật hồ sơ GCN |

### 2.8. P-H · Bàn giao → ghi nhận doanh thu & giá vốn (chỉ điểm nối; quy trình bàn giao/bảo hành thuộc `10-PROPERTY-LIFECYCLE-HANDOVER.md`, module M21 `hdo`)

```mermaid
flowchart LR
  MS["Milestone HANDOVER CONFIRMED (M04)<br/>ConstructionStatus → HANDOVER_READY"] --> DU["M12: đợt ON_HANDOVER → DUE (qua kiểm tra trần)"]
  MS --> HD["M21 hdo: đủ điều kiện → lịch hẹn → kiểm tra → biên bản (doc 10)"]
  DU -.->|"PaymentStatus là một điều kiện EligibilityCheck"| HD
  HD -->|"chênh lệch diện tích (BQ-14)"| APX["M11: phụ lục APPENDIX → M12 lịch phiên bản mới"]
  HD --> EV(("Handover.Completed"))
  EV --> TX["M09: Transaction CONTRACT_SIGNED → HANDED_OVER<br/>(SalesStatus giữ CONTRACT_SIGNED)"]
  EV --> GL["E5: ghi nhận doanh thu (BQ-27) + hóa đơn (BQ-28)"]
  EV --> CO["E6: giá vốn theo sản phẩm + trích trước (BQ-26)"]
  EV --> MF["Quỹ bảo trì thu hộ → chuyển BQT (BQ-21)"]
  LG["lgl: LegalStatus → CERTIFICATE_ISSUED"] --> CT["M09: Transaction CERTIFIED → đợt ON_CERTIFICATE DUE → COMPLETED khi hết nợ"]
```

- M09 chỉ **phản ứng** sự kiện: `Handover.Completed` (M21) → `Transaction→HANDED_OVER`; `LegalStatus→CERTIFICATE_ISSUED` (sự kiện
  `Property.StatusChanged`, Dimension=LEGAL) → `Transaction→CERTIFIED`. `HandoverStatus`, `OccupancyStatus`, `WarrantyStatus`, `LegalStatus` do
  M21/lgl ghi, không do M09.
- Trước khi M21 vận hành, bàn giao được ghi nhận bằng lệnh tạm `sal.transaction.mark_handed_over` (bằng chứng biên bản, 4 mắt); khi M21 vận hành, lệnh
  này bị tắt. Doanh thu/giá vốn **không** được tính ở E1–E3; `rpt.vw_Transaction` chỉ có doanh số ký và tiền thu.
- M12 cung cấp cho projector `PaymentStatus` (owner col): `NONE` (chưa có lịch) · `AWAITING_PAYMENT` (có lịch, chưa thu, chưa đợt nào quá hạn) ·
  `PARTIALLY_PAID`/`ON_TRACK` · `OVERDUE` (≥1 đợt OVERDUE) · `FULLY_PAID` (mọi đợt PAID/WAIVED) · `REFUND_PROCESSING`/`REFUNDED` (Cancellation có
  hoàn tiền); quy tắc suy ra chính xác ở doc 10. Projector chạy trong cùng transaction với phân bổ/đổi trạng thái đợt.

---

## 3. Máy trạng thái

Mọi chuyển trạng thái ghi bảng `*History` tương ứng (nếu có) + `core.AuditLog`; chuyển không có trong bảng → `INVALID_STATE_TRANSITION`.

### 3.1. `prop.Property.SalesStatus` (một trong 7 chiều – doc 10 là chuẩn cho các chiều khác và cho bảng cấu hình chuyển trạng thái)

```mermaid
stateDiagram-v2
  [*] --> NOT_RELEASED
  NOT_RELEASED --> READY_FOR_SALE: chuẩn bị (giá ACTIVE)
  READY_FOR_SALE --> NOT_RELEASED: rút
  READY_FOR_SALE --> AVAILABLE: release (gate ≥ HOLD)
  AVAILABLE --> READY_FOR_SALE: unrelease
  AVAILABLE --> LOCKED: lock
  LOCKED --> AVAILABLE: unlock
  AVAILABLE --> HOLD: Transaction HOLD
  AVAILABLE --> BOOKED: Transaction BOOKED trực tiếp
  HOLD --> AVAILABLE: hold EXPIRED / RELEASED
  HOLD --> BOOKED
  BOOKED --> DEPOSITED
  DEPOSITED --> CONTRACT_SIGNED: Contract SIGNED
  HOLD --> CANCELLED: SWAPPED_OUT
  BOOKED --> CANCELLED: CANCELLED / SWAPPED_OUT
  DEPOSITED --> CANCELLED: CANCELLED / SWAPPED_OUT
  CONTRACT_SIGNED --> LIQUIDATING: hủy/thanh lý HĐ đã ký đang xử lý
  LIQUIDATING --> CONTRACT_SIGNED: đề nghị bị từ chối/rút
  LIQUIDATING --> CANCELLED: Cancellation COMPLETED
  CONTRACT_SIGNED --> CANCELLED: SWAPPED_OUT
  CANCELLED --> AVAILABLE: re-release (PROP_RERELEASE_POLICY)
  CANCELLED --> LOCKED: re-release
  CANCELLED --> NOT_RELEASED: re-release
```

**Ánh xạ chính xác `sal.Transaction.Status` → `prop.Property.SalesStatus`** (ghi trong cùng transaction qua `PropertyStatusService.Change`;
`ActiveTransactionId` = giao dịch khi IsActive=1, NULL khi đóng):

| Transaction.Status / sự kiện | IsActive | Property.SalesStatus |
|---|---|---|
| `HOLD` | 1 | `HOLD` |
| `BOOKED` | 1 | `BOOKED` |
| `DEPOSITED`, `CONTRACT_DRAFTING` | 1 | `DEPOSITED` |
| `CONTRACT_SIGNED`, `HANDED_OVER`, `CERTIFIED`, `COMPLETED` | 1 | `CONTRACT_SIGNED` (tiến trình sau ký thể hiện ở chiều Handover/Legal/Payment) |
| `Cancellation` của giao dịch đã ký vào `PENDING_APPROVAL` → tới `COMPLETED` (Transaction có thể đã `TERMINATED`) | 1→0 | `LIQUIDATING` |
| `EXPIRED`, `RELEASED` (hold) | 0 | `AVAILABLE` trực tiếp (nếu hàng đợi được đẩy lên → `HOLD` với giao dịch mới) |
| `CANCELLED`, `TERMINATED` (sau COMPLETED), `SWAPPED_OUT` | 0 | `CANCELLED` → chờ lệnh **mở bán lại tường minh** |

Chuyển **ngoài giao dịch** (chỉ khi `ActiveTransactionId IS NULL`):

| Từ | Đến | Lệnh | Quyền | Guard | Tác dụng phụ |
|---|---|---|---|---|---|
| NOT_RELEASED | READY_FOR_SALE | `PrepareForSale` (lô) | `prop.property.release` | Dữ liệu bắt buộc đủ; dòng giá thuộc phiên bản ACTIVE | `Property.StatusChanged` |
| READY_FOR_SALE | AVAILABLE | `Release` (lô) | `prop.property.release` | Gate ≥ HOLD | `Property.StatusChanged` |
| AVAILABLE / READY_FOR_SALE | READY_FOR_SALE / NOT_RELEASED | `Unrelease` | `prop.property.release` | Không có giao dịch active | – |
| AVAILABLE | LOCKED | `Lock(reason)` | `prop.property.lock` | Không có giao dịch active | `LockReason, LockedBy` |
| LOCKED | AVAILABLE | `Unlock` | `prop.property.lock` | Dòng giá ACTIVE; gate ≥ HOLD | – |
| CANCELLED | AVAILABLE / LOCKED / NOT_RELEASED | `ReRelease(target)` | `prop.property.rerelease` | `target` được phép bởi `PROP_RERELEASE_POLICY` ⚠BQ-57; người ra lệnh ≠ người duyệt hủy; → AVAILABLE cần dòng giá ACTIVE + gate | `Property.StatusChanged` |

Ràng buộc chéo chiều (vd không `AVAILABLE` khi `HandoverStatus`/`OccupancyStatus` ≠ trạng thái đầu) do `prop.PropertyStatusConstraint` kiểm tra – doc 10.

### 3.2. `sal.Transaction`

```mermaid
stateDiagram-v2
  [*] --> HOLD: PlaceHold
  [*] --> BOOKED: CreateDeposit trực tiếp
  HOLD --> BOOKED: CreateDeposit
  HOLD --> EXPIRED: job hết hạn
  HOLD --> RELEASED: release
  BOOKED --> DEPOSITED: Deposit PAID
  DEPOSITED --> CONTRACT_DRAFTING: DraftContract
  CONTRACT_DRAFTING --> DEPOSITED: HĐ nháp hủy
  CONTRACT_DRAFTING --> CONTRACT_SIGNED: Contract SIGNED
  CONTRACT_SIGNED --> HANDED_OVER: Handover
  HANDED_OVER --> CERTIFIED: GCN cấp
  CERTIFIED --> COMPLETED: hết nợ
  BOOKED --> CANCELLED
  DEPOSITED --> CANCELLED
  CONTRACT_DRAFTING --> CANCELLED
  CONTRACT_SIGNED --> TERMINATED
  HOLD --> SWAPPED_OUT
  BOOKED --> SWAPPED_OUT
  DEPOSITED --> SWAPPED_OUT
  CONTRACT_DRAFTING --> SWAPPED_OUT
  CONTRACT_SIGNED --> SWAPPED_OUT
```

| Từ | Đến | Trigger | Quyền | Guard | Tác dụng phụ |
|---|---|---|---|---|---|
| – | HOLD | `PlaceHold` | `sal.hold.create` | P-C #2–4 | Hold ACTIVE; Property HOLD |
| – / HOLD | BOOKED | `CreateDeposit` | `sal.deposit.create` | Gate ≥ DEPOSIT; báo giá ACCEPTED | Deposit, lịch cọc, VA; Hold CONVERTED |
| HOLD | EXPIRED | job | SYSTEM | `Hold.ExpiresAt ≤ now` | Property AVAILABLE / đẩy hàng đợi |
| HOLD | RELEASED | `ReleaseHold` | `sal.hold.release` (chủ hold hoặc SADM) | – | như trên |
| BOOKED | DEPOSITED | handler `Deposit.Paid` | SYSTEM | `PaidAmount = Amount` | `Transaction.StatusChanged` |
| DEPOSITED | CONTRACT_DRAFTING | `DraftContract` | `ctr.contract.draft` | Gate CONTRACT | Contract DRAFT |
| CONTRACT_DRAFTING | DEPOSITED | Contract `CANCELLED` trước ký | `ctr.contract.cancel` | Không có SignatureRequest đang SENT | – |
| CONTRACT_DRAFTING | CONTRACT_SIGNED | handler `Contract.Signed` | SYSTEM | Contract SIGNED | Lịch HĐ ACTIVE, Deposit APPLIED |
| CONTRACT_SIGNED | HANDED_OVER | handler `Handover.Completed` (M21) / lệnh tạm `mark_handed_over` trước khi có M21 | SYSTEM / `sal.transaction.handover` | Biên bản xác nhận 4 mắt (`hdo.handover.complete`) | `Transaction.StatusChanged`; SalesStatus giữ CONTRACT_SIGNED |
| HANDED_OVER | CERTIFIED | handler `Property.StatusChanged` (Dimension=LEGAL, To=CERTIFICATE_ISSUED) | SYSTEM | `LegalStatus` do lgl ghi (số GCN + tài liệu) | Đợt ON_CERTIFICATE → kiểm tra DUE |
| CERTIFIED | COMPLETED | job/handler | SYSTEM | Mọi đợt PAID/WAIVED/CANCELLED, lãi không còn ACCRUED | Lịch CLOSED, VA CLOSED |
| BOOKED/DEPOSITED/CONTRACT_DRAFTING | CANCELLED | `Cancellation.Approved` | SYSTEM (sau `TRANSACTION_CANCEL`) | Không có phân bổ đang chờ xác nhận | P-G |
| CONTRACT_SIGNED | TERMINATED | `Cancellation.Approved` | SYSTEM | như trên | P-G |
| HOLD…CONTRACT_SIGNED | SWAPPED_OUT | `UnitSwap.Approved` | SYSTEM (sau `UNIT_SWAP`) | Transaction đích tồn tại, active | P-G |

### 3.3. `sal.Hold`

```mermaid
stateDiagram-v2
  [*] --> ACTIVE
  ACTIVE --> CONVERTED: CreateDeposit
  ACTIVE --> EXPIRED: job (QueuePosition=1, ExpiresAt≤now)
  ACTIVE --> RELEASED: release / hủy / override
```

| Từ | Đến | Trigger | Quyền | Guard | Tác dụng phụ |
|---|---|---|---|---|---|
| – | ACTIVE | `PlaceHold` | `sal.hold.create` | P-C | `QueuePosition=1` hoặc cuối hàng (queueEnabled) |
| ACTIVE | CONVERTED | `CreateDeposit` | `sal.deposit.create` | QueuePosition=1 | – |
| ACTIVE | EXPIRED | job | SYSTEM | QueuePosition=1, `ExpiresAt ≤ now` | đẩy hàng đợi |
| ACTIVE | RELEASED | `ReleaseHold` / `OverrideHold` | `sal.hold.release` / `sal.hold.override` (GDKD, lý do bắt buộc) | – | `ReleasedBy, ReleaseReason`; giảm QueuePosition các hold sau |

### 3.4. `sal.Quotation`

```mermaid
stateDiagram-v2
  [*] --> DRAFT
  DRAFT --> ISSUED: issue (không cần duyệt)
  DRAFT --> PENDING_APPROVAL: issue (cần duyệt)
  PENDING_APPROVAL --> ISSUED: approve
  PENDING_APPROVAL --> REJECTED: reject
  ISSUED --> ACCEPTED: accept
  ISSUED --> EXPIRED: job ValidUntil
  ISSUED --> SUPERSEDED: báo giá khác được chấp nhận / phát hành lại
  DRAFT --> CANCELLED
  PENDING_APPROVAL --> CANCELLED
  ISSUED --> CANCELLED
```

| Từ | Đến | Trigger | Quyền | Guard | Tác dụng phụ |
|---|---|---|---|---|---|
| DRAFT | ISSUED / PENDING_APPROVAL | `Issue` | `sal.quotation.issue` | Tính lại; `RequiresApproval` | Workflow `QUOTATION_DISCOUNT` nếu cần |
| PENDING_APPROVAL | ISSUED / REJECTED | workflow | `sal.discount.approve` | SoD | `Quotation.Approved` |
| ISSUED | ACCEPTED | `Accept` | `sal.quotation.accept` | `now ≤ ValidUntil`, giao dịch active | `Transaction.AcceptedQuotationId`; báo giá ISSUED khác → SUPERSEDED |
| ISSUED | EXPIRED | job | SYSTEM | `ValidUntil < now` | – |
| * (không kết thúc) | CANCELLED | `Cancel` / giao dịch đóng | `sal.quotation.create` / SYSTEM | – | – |

### 3.5. `sal.Deposit`

```mermaid
stateDiagram-v2
  [*] --> PENDING_PAYMENT
  PENDING_PAYMENT --> PAID: đủ tiền
  PENDING_PAYMENT --> CANCELLED: hủy giao dịch, chưa thu
  PAID --> APPLIED: HĐ ký
  PAID --> FORFEITED: hủy, mất cọc toàn bộ
  PAID --> REFUND_PENDING: hủy, có hoàn
  PENDING_PAYMENT --> REFUND_PENDING: hủy, đã thu một phần
  REFUND_PENDING --> REFUNDED: phiếu chi hoàn hoàn tất
```

| Từ | Đến | Trigger | Quyền | Guard | Tác dụng phụ |
|---|---|---|---|---|---|
| PENDING_PAYMENT | PAID | phân bổ | SYSTEM | `PaidAmount = Amount` | Transaction DEPOSITED |
| PAID | APPLIED | `Contract.Signed` | SYSTEM | – | Đợt DEPOSIT mang sang lịch HĐ |
| PAID / PENDING_PAYMENT | FORFEITED / REFUND_PENDING / CANCELLED | `Cancellation.Approved` | SYSTEM | `RefundAmount + PenaltyAmount ≤ CollectedAmount` | Lập `pay.ReceiptRefund` khi RefundAmount > 0 |
| REFUND_PENDING | REFUNDED | `Refund.Paid` | SYSTEM | Phiếu chi hoàn đã chi | Cancellation COMPLETED (nếu hết việc) |

### 3.6. `ctr.Contract` (Direction SALE)

```mermaid
stateDiagram-v2
  [*] --> DRAFT
  DRAFT --> CHECKING: run checks
  CHECKING --> DRAFT: có FAIL
  CHECKING --> LEGAL_REVIEW: không FAIL
  LEGAL_REVIEW --> DRAFT: yêu cầu sửa
  LEGAL_REVIEW --> PENDING_APPROVAL: trình
  PENDING_APPROVAL --> APPROVED: duyệt
  PENDING_APPROVAL --> DRAFT: từ chối
  APPROVED --> SENT_FOR_SIGNING: ký số
  SENT_FOR_SIGNING --> APPROVED: từ chối ký / hết hạn
  SENT_FOR_SIGNING --> SIGNED: hoàn tất
  APPROVED --> SIGNED: ghi nhận ký tay (4 mắt)
  SIGNED --> TERMINATED: thanh lý do vi phạm/thỏa thuận
  SIGNED --> LIQUIDATED: biên bản thanh lý
  TERMINATED --> LIQUIDATED
  DRAFT --> CANCELLED
  CHECKING --> CANCELLED
  LEGAL_REVIEW --> CANCELLED
  PENDING_APPROVAL --> CANCELLED
  APPROVED --> CANCELLED
```

| Từ | Đến | Trigger | Quyền | Guard | Tác dụng phụ |
|---|---|---|---|---|---|
| DRAFT | CHECKING | `RunChecks` | `ctr.contract.check` | Có ContractVersion | 10 ContractCheck |
| CHECKING | LEGAL_REVIEW / DRAFT | kết quả checks | SYSTEM | FAIL = 0 | – |
| LEGAL_REVIEW | PENDING_APPROVAL / DRAFT | `SubmitForApproval` / `RequestChanges` | `ctr.contract.legal_review` | WARN có ghi chú | Workflow `SALE_CONTRACT` |
| PENDING_APPROVAL | APPROVED / DRAFT | workflow | `ctr.contract.approve` | SoD, SHA-256 version | `Contract.Approved` |
| APPROVED | SENT_FOR_SIGNING | `SendForSigning` | `ctr.contract.send_sign` | SigningAuthority; checks chạy lại nếu > 24h | SignatureRequest |
| SENT_FOR_SIGNING / APPROVED | SIGNED | webhook COMPLETED / `RecordWetSigned`+`VerifySigned` | SYSTEM / `ctr.contract.record_signed` + `ctr.contract.verify_signed` | Version ký = version duyệt | P-E #8 |
| SIGNED | TERMINATED | `Cancellation.Approved` | SYSTEM | – | P-G |
| SIGNED / TERMINATED | LIQUIDATED | HĐ con LIQUIDATION SIGNED | SYSTEM | – | – |
| trước SIGNED | CANCELLED | `CancelContract` / hủy giao dịch | `ctr.contract.cancel` | Không có SignatureRequest SENT | Transaction về DEPOSITED (nếu không hủy giao dịch) |

Phụ lục (`ParentContractId`, `ContractKind=APPENDIX`) đi cùng vòng đời; phụ lục làm đổi giá trị/lịch → khi SIGNED sinh `PaymentSchedule` phiên bản mới.

### 3.7. `col.PaymentSchedule`

```mermaid
stateDiagram-v2
  [*] --> DRAFT
  DRAFT --> ACTIVE: activate
  ACTIVE --> SUPERSEDED: phiên bản mới (ký HĐ, phụ lục, đổi căn, phí chuyển nhượng)
  ACTIVE --> CLOSED: giao dịch COMPLETED / CANCELLED / TERMINATED / SWAPPED_OUT
  DRAFT --> CLOSED: hủy trước kích hoạt
```

| Từ | Đến | Trigger | Quyền | Guard | Tác dụng phụ |
|---|---|---|---|---|---|
| DRAFT | ACTIVE | `CreateDeposit` / `Contract.Signed` / phụ lục SIGNED | SYSTEM (`col.schedule.activate` cho lịch CUSTOM) | Trần thu; Σ khớp giá trị | Bản cũ IsCurrent=0, `SUPERSEDED` (cùng transaction – unique `IsCurrent`) |
| ACTIVE | SUPERSEDED | phiên bản mới | SYSTEM | – | Đợt có `AmountPaid>0` mang sang (giữ phân bổ bằng đảo + phân bổ lại cùng phiếu); đợt chưa thu `CANCELLED` |
| ACTIVE | CLOSED | trạng thái giao dịch kết thúc | SYSTEM | – | Đợt chưa thu `CANCELLED` |

### 3.8. `col.Installment`

Trạng thái được **tính lại** sau mỗi thay đổi số tiền/ngày theo hàm tất định:

```text
if Status = CANCELLED: giữ
elif Outstanding = 0: Status = (AmountWaived = AmountDue ? WAIVED : PAID)
elif DueDate is null or DueDate > today or CapBlocked: Status = NOT_DUE
elif today > DueDate + GraceDays: Status = OVERDUE                 // GraceDays: xem §9 (thiếu cột)
elif AmountPaid > 0: Status = PARTIALLY_PAID
else: Status = DUE
```

```mermaid
stateDiagram-v2
  [*] --> NOT_DUE
  NOT_DUE --> DUE: DueDate ≤ hôm nay và qua kiểm tra trần
  NOT_DUE --> PAID: trả trước (nếu cho phép)
  DUE --> PARTIALLY_PAID
  DUE --> PAID
  PARTIALLY_PAID --> PAID
  DUE --> OVERDUE: quá DueDate + ân hạn
  PARTIALLY_PAID --> OVERDUE
  OVERDUE --> PAID
  OVERDUE --> WAIVED: Waiver APPROVED
  DUE --> WAIVED
  PAID --> DUE: đảo phân bổ
  PAID --> OVERDUE: đảo phân bổ
  NOT_DUE --> CANCELLED: lịch SUPERSEDED/CLOSED, chưa thu
  DUE --> CANCELLED
  OVERDUE --> CANCELLED: chỉ khi AmountPaid = 0 và hủy giao dịch
```

| Từ | Đến | Trigger | Quyền | Guard | Tác dụng phụ |
|---|---|---|---|---|---|
| NOT_DUE | DUE | job `col.DueScan` 00:15 VN / `Milestone.Confirmed` | SYSTEM | Trần thu (§2.6.2) | `Installment.Due`; DunningAction DUE |
| DUE/PARTIALLY_PAID | OVERDUE | job | SYSTEM | `today > DueDate + GraceDays` | `Installment.Overdue`; bắt đầu tính lãi |
| * | PARTIALLY_PAID/PAID | phân bổ | SYSTEM / `col.allocation.confirm` | điều kiện UPDATE | `Installment.Paid` |
| * | WAIVED | `Waiver.Approved` | SYSTEM (sau `COLLECTION_WAIVER`) | `AmountPaid + AmountWaived = AmountDue` | – |
| PAID | DUE/OVERDUE | `Allocation.Reversed` | `col.allocation.reverse` | – | – |
| NOT_DUE/DUE/OVERDUE | CANCELLED | lịch SUPERSEDED/CLOSED | SYSTEM | `AmountPaid = 0` | Lãi ACCRUED `CANCELLED`, Dunning `CANCELLED` |

### 3.9. `prop.PriceListVersion`

```mermaid
stateDiagram-v2
  [*] --> DRAFT
  DRAFT --> PENDING_APPROVAL: submit
  PENDING_APPROVAL --> APPROVED: approve
  PENDING_APPROVAL --> REJECTED: reject
  PENDING_APPROVAL --> DRAFT: rút lại
  APPROVED --> ACTIVE: tới EffectiveFrom
  ACTIVE --> SUPERSEDED: phiên bản mới ACTIVE / tới EffectiveTo
  APPROVED --> SUPERSEDED: bị thay trước khi hiệu lực
```

| Từ | Đến | Trigger | Quyền | Guard | Tác dụng phụ |
|---|---|---|---|---|---|
| DRAFT | PENDING_APPROVAL | `Submit` | `prop.pricelist.submit` | `LineCount>0`; mọi dòng CHECK hợp lệ; quy tắc thuế hiệu lực tại `EffectiveFrom` | Workflow `PRICE_LIST` |
| PENDING_APPROVAL | APPROVED/REJECTED | workflow | `prop.pricelist.approve` | Người duyệt ≠ người lập (SoD); step-up | Bất biến từ đây |
| APPROVED | ACTIVE | job `prop.PriceActivation` (mỗi 5 phút) | SYSTEM | `EffectiveFrom ≤ now` | Bản ACTIVE cũ → SUPERSEDED; `PriceListVersion.Activated`; giao dịch đang mở **giữ** `PriceListLineId` cũ |
| ACTIVE | SUPERSEDED | như trên / `EffectiveTo ≤ now` | SYSTEM | – | Không có bản ACTIVE → không báo giá mới |

### 3.10. `lgl.SalesGateDecision`

```mermaid
stateDiagram-v2
  [*] --> PENDING_APPROVAL: submit (người) / job hết hạn văn bản
  PENDING_APPROVAL --> APPROVED: duyệt
  PENDING_APPROVAL --> REJECTED: từ chối
  PENDING_APPROVAL --> CANCELLED: người trình rút
```

| Từ | Đến | Trigger | Quyền | Guard | Tác dụng phụ |
|---|---|---|---|---|---|
| – | PENDING_APPROVAL | `Submit` / job `lgl.ExpiryScan` (chỉ đề nghị **đóng**) | `lgl.gatedecision.submit` / SYSTEM | Mở: check đủ; một quyết định PENDING/phân khu | Workflow `SALES_GATE` |
| PENDING_APPROVAL | APPROVED | workflow | `lgl.gatedecision.approve` (step-up) | Snapshot còn đúng; người duyệt ≠ người trình; **không** principal AI/SYSTEM | `Subdivision.SalesGateLevel`; `Subdivision.SalesGateChanged` |
| PENDING_APPROVAL | REJECTED / CANCELLED | workflow / `Cancel` | `lgl.gatedecision.approve` / người trình | – | – |

### 3.11. `prj.Milestone`

```mermaid
stateDiagram-v2
  [*] --> PLANNED
  PLANNED --> REPORTED: report
  REPORTED --> PLANNED: từ chối
  REPORTED --> CONFIRMED: confirm (người 2)
  CONFIRMED --> REVOKED: revoke
  REVOKED --> REPORTED: báo cáo lại
```

| Từ | Đến | Trigger | Quyền | Guard | Tác dụng phụ |
|---|---|---|---|---|---|
| PLANNED / REVOKED | REPORTED | `Report` | `prj.milestone.report` | `ActualDate ≤ today`; bằng chứng | MilestoneHistory |
| REPORTED | CONFIRMED / PLANNED | `Confirm` / `Reject` | `prj.milestone.confirm` | `ConfirmedBy <> ReportedBy`; không AI | `Milestone.Confirmed` → M12 §2.6.3 |
| CONFIRMED | REVOKED | `Revoke` | `prj.milestone.revoke` (step-up) | Lý do bắt buộc | `Milestone.Revoked` → M12 ALERT_ONLY ⚠BQ-19 |

### 3.12. `crm.Lead`

```mermaid
stateDiagram-v2
  [*] --> NEW
  NEW --> DUPLICATE: trùng chắc chắn / gộp
  NEW --> CONTACTING: hoạt động đầu tiên
  CONTACTING --> QUALIFIED
  CONTACTING --> UNQUALIFIED
  QUALIFIED --> CONVERTED: tạo Customer + Opportunity
  NEW --> LOST
  CONTACTING --> LOST
  QUALIFIED --> LOST
  UNQUALIFIED --> CONTACTING: mở lại
  LOST --> CONTACTING: mở lại
```

| Từ | Đến | Trigger | Quyền | Guard | Tác dụng phụ |
|---|---|---|---|---|---|
| NEW | DUPLICATE | dedupe / `crm.duplicate.resolve` | SYSTEM / người | `DuplicateOfLeadId` NOT NULL | Activity sang lead gốc |
| NEW | CONTACTING | Activity DONE đầu tiên | SYSTEM | – | dừng đồng hồ SLA |
| CONTACTING | QUALIFIED / UNQUALIFIED / LOST | `Qualify` / `Disqualify` / `MarkLost` | `crm.lead.update` | Lý do cho UNQUALIFIED/LOST | – |
| QUALIFIED | CONVERTED | `Convert` | `crm.lead.update` + `crm.customer.create` | Khách đã qua chống trùng; đồng ý hợp lệ | `CustomerEntityLink`, `Opportunity`; `Lead.Converted` |
| UNQUALIFIED / LOST | CONTACTING | `Reopen` | `crm.lead.update` | Lead mới cùng SĐT đến → tự mở lại thay vì tạo trùng | – |

---

## 4. Đăng ký loại chứng từ workflow (DocumentType) E1–E3

Định nghĩa trong `Platform.Workflow` (module gọi `RegisterDocumentTypes`). "Người duyệt gợi ý" là mặc định seed, tenant cấu hình lại; SoD được kiểm
tra ở engine (không cấu hình tắt được).

| DocumentType | Module · bảng | Người duyệt gợi ý | Ngưỡng / quy tắc | Ràng buộc SoD |
|---|---|---|---|---|
| `BUSINESS_RULE` | PL · `core.BusinessRuleVersion` | LEGAL/TAX: Pháp chế → TGĐ; TAX/ACCOUNTING: KTT → CFO; SALES/COLLECTION: GĐKD → CFO | `Category` quyết định chuỗi duyệt | Người nhập ≠ người duyệt; người duyệt phải có vai trò sở hữu Category |
| `SALES_GATE` | M05 · `lgl.SalesGateDecision` | Pháp chế trưởng → TGĐ ⚠BQ-11 | Mở cổng: 2 cấp; đóng cổng: 1 cấp | Người trình ≠ người duyệt; người duyệt ≠ người `ConfirmedBy` các check; AI/SYSTEM không duyệt |
| `PRICE_LIST` | M06 · `prop.PriceListVersion` | GĐKD → CFO → TGĐ | Thêm cấp TGĐ khi `TotalValueExVat` thay đổi > X% so với bản ACTIVE (ví dụ 5%) | Người lập ≠ người duyệt (SEC §4) |
| `SALES_POLICY` | M06 · `prop.SalesPolicy` | GĐKD → CFO | `MaxValuePct` > bậc 1 của `SAL_DISCOUNT_APPROVAL` → thêm TGĐ | Người lập ≠ người duyệt |
| `PAYMENT_PLAN_TEMPLATE` | M06 · `prop.PaymentPlanTemplate` | GĐKD → KTT (+ Pháp chế nếu có đợt FIXED_DATE trước mốc) | Kiểm trần bắt buộc trước khi vào workflow | Người lập ≠ người duyệt |
| `CONTRACT_TEMPLATE` | M11 · `ctr.ContractTemplate` | Pháp chế trưởng → TGĐ | – | Người soạn ≠ người duyệt |
| `QUOTATION_DISCOUNT` | M09 · `sal.Quotation` | `approverRole` theo bậc `SAL_DISCOUNT_APPROVAL` | % chiết khấu ⚠BQ-15/56 | Người duyệt ≠ Sale lập; không cùng đại lý với người lập |
| `SALE_CONTRACT` | M11 · `ctr.Contract` | Trưởng phòng Sale Admin → người có `SigningAuthority` | `ContractValueIncVat` > ngưỡng → thêm TGĐ | Lập ≠ rà soát pháp lý ≠ duyệt |
| `TRANSACTION_CANCEL` | M09 · `sal.Cancellation` | GĐKD (+ KTT nếu `RefundAmount>0`; + Pháp chế nếu TERMINATED) | `PenaltyAmount` ≠ giá trị theo quy tắc → thêm CFO | Người đề nghị ≠ người duyệt; Sale phụ trách không duyệt |
| `UNIT_SWAP` | M09 · `sal.UnitSwap` | GĐKD → KTT | Đích giá thấp hơn nguồn → thêm CFO | như trên |
| `CONTRACT_TRANSFER` | M09 · `sal.ContractTransfer` | Sale Admin → Pháp chế → GĐKD | – | Người lập ≠ người duyệt |
| `COLLECTION_WAIVER` | M12 · `col.Waiver` | KTT → CFO | `Amount` > ngưỡng → thêm TGĐ (ví dụ > 50 triệu) | Người đề nghị ≠ người duyệt; người thu nợ phụ trách không duyệt |
| `LATE_INTEREST_BILLING` | M12 · `col.Installment` (LATE_INTEREST) | KTT | – | Người lập ≠ người duyệt |
| `RECEIPT_REFUND` | M12 · `pay.ReceiptRefund` | KTT → CFO | Hoàn > ngưỡng → thêm TGĐ | Người lập ≠ người duyệt ≠ người chi (thủ quỹ/ủy nhiệm chi) |
| `DUNNING_ACTION` | M12 · `col.DunningAction` | Trưởng thu hồi nợ (Stage `FINAL_NOTICE`: + Pháp chế) | Stage bật L5 → bỏ qua workflow | AI soạn ≠ người duyệt (luôn) |

---

## 5. Ngôn ngữ quy tắc chính sách bán hàng (`SalesPolicy.ConditionJson` / `CalculationJson`)

### 5.1. Nguyên tắc
- JSON khai báo, kiểm tra bằng JSON Schema khi lưu và khi trình duyệt; **không** biểu thức tự do, không script, không tham chiếu bảng/SQL.
- Bộ đánh giá thuần (`PolicyEvaluator`) trong M06 Domain, dùng chung cho `QuotationCalculator` và AI (`sal.quote_calculate` xem trước).
- Mọi số học dùng `decimal`; làm tròn theo `PRICE_ROUNDING` sau mỗi chính sách.
- Phiên bản ngôn ngữ: trường `"v": 1` bắt buộc ở cả hai JSON.

### 5.2. Dữ kiện (facts) có sẵn

| Fact | Kiểu | Nguồn |
|---|---|---|
| `property.typeCode`, `property.typeCategory` | code | `prop.PropertyType` |
| `property.subdivisionCode`, `property.subdivisionPath` (mảng mã từ gốc) | code / code[] | `prj.Subdivision` |
| `property.phaseCode`, `property.floorNo`, `property.direction` | code / str / enum | `prop.Property` |
| `property.areaM2` (theo `PriceAreaBasis`), `property.netAreaM2`, `property.grossAreaM2`, `property.landAreaM2` | number | `prop.Property` |
| `property.listPriceExVat` | money | `PriceListLine.PriceExVat` |
| `plan.type`, `plan.code` | enum / code | `PaymentPlanTemplate.PlanType/PlanCode` |
| `customer.segment`, `customer.type`, `customer.isForeigner`, `customer.isExistingBuyer` (đã có giao dịch CONTRACT_SIGNED trong tenant) | code / enum / bool / bool | `crm.Customer`, `sal.Transaction` |
| `customer.isEmployee` | bool | liên kết `core.AppUser`/HR (⚠ cần nguồn – E2) |
| `channel` (`DIRECT`/`AGENCY`), `agency.partnerCode` | enum / code | `sal.Transaction` |
| `date.quote` (ngày VN báo giá), `date.sign` (ngày ký dự kiến – chỉ trong preview) | date | `IClock.TodayVn` |
| `deal.unitCount`, `deal.totalListPriceExVat` | int / money | Số giao dịch active cùng nhóm mua (⚠ cần `DealGroupId` – §9) |
| `quotation.hasPolicy` (mã chính sách đã chọn trước trong lần đánh giá) | code[] | trạng thái đánh giá |

### 5.3. `ConditionJson`

```json
{ "v": 1,
  "all": [
    { "fact": "property.typeCategory", "op": "in", "value": ["APARTMENT", "OFFICETEL"] },
    { "fact": "plan.type", "op": "eq", "value": "FAST" },
    { "any": [ { "fact": "channel", "op": "eq", "value": "DIRECT" },
               { "fact": "agency.partnerCode", "op": "in", "value": ["F1-001", "F1-002"] } ] },
    { "not": { "fact": "customer.isForeigner", "op": "eq", "value": true } },
    { "fact": "date.quote", "op": "between", "value": ["2027-01-01", "2027-03-31"] }
  ] }
```

- Nút: `all` / `any` (mảng, không rỗng), `not` (một nút), lá `{fact, op, value}`; độ sâu tối đa 5, tối đa 50 lá. `{}` hoặc `{"v":1}` = luôn đúng.
- Toán tử: `eq, ne, in, nin, gt, gte, lt, lte, between` (đóng hai đầu), `exists`, `containsAny` (fact mảng, vd `subdivisionPath`), `startsWith` (code).
- Kiểu `value` phải khớp kiểu fact (kiểm tra lúc lưu); fact không có giá trị → lá **sai** (trừ `exists:false`).
- Ngày so sánh theo ngày VN ISO `YYYY-MM-DD`; hiệu lực chính sách (`EffectiveFrom/To`) kiểm tra trước, độc lập với điều kiện.

### 5.4. `CalculationJson`

```json
{ "v": 1,
  "effect": "PRICE_REDUCTION",
  "type": "TIERED",
  "base": "RUNNING_PRICE_EX_VAT",
  "tierFact": "deal.unitCount",
  "tiers": [ { "from": 2, "to": 2, "pct": 1.0 }, { "from": 3, "pct": 2.0 } ],
  "cap": { "maxAmount": 100000000, "maxPctOfList": 3.0 } }
```

| Trường | Giá trị | Ý nghĩa |
|---|---|---|
| `effect` | `PRICE_REDUCTION` | Trừ vào giá trước VAT (vào `DiscountTotal`) |
| | `NON_PRICE_BENEFIT` | Quà tặng, hỗ trợ lãi suất, cam kết thuê – ghi `QuotationPolicyLine` để theo dõi chi phí bán hàng, **không** giảm giá HĐ |
| | `PAYMENT_TERM` | Chỉ ràng buộc/chọn kế hoạch thanh toán (Amount = 0) |
| `type` | `PCT_OF_BASE` (`pct`) · `FIXED_AMOUNT` (`amount`) · `PER_M2` (`amountPerM2`, `areaFact` mặc định `property.areaM2`) · `TIERED` (`tierFact`, `tiers[{from,to?,pct|amount|amountPerM2}]`, chọn **một** bậc chứa giá trị fact – không lũy tiến) · `MANUAL_BOUNDED` (`min`, `max` theo % hoặc số tiền; Sale nhập, luôn cần duyệt §2.4 bước 10) | Cách tính |
| `base` | `LIST_PRICE_EX_VAT` (giá bảng) · `RUNNING_PRICE_EX_VAT` (giá sau các chính sách đã áp trước – cascade) | Cơ sở tính cho `PCT_OF_BASE`/`TIERED pct` |
| `cap` | `maxAmount`, `maxPctOfList` | Trần riêng chính sách; cột `SalesPolicy.MaxValuePct` là trần bắt buộc thứ hai (lấy nhỏ hơn) |

Không có cơ sở "giá sau VAT" cho chiết khấu ở v1 (⚠BQ-15: chiết khấu trước hay sau VAT – nếu cần sẽ thêm `LIST_PRICE_INC_VAT` và quy đổi về ex VAT).

### 5.5. Thứ tự đánh giá & cộng dồn
1. Ứng viên = chính sách APPROVED, hiệu lực tại `date.quote`, cùng `ProjectId`, `ConditionJson` đúng.
2. Sắp xếp `Priority` tăng dần, rồi `PolicyCode` (tất định).
3. Duyệt lần lượt; với `effect=PRICE_REDUCTION`:
   - đã chọn một chính sách `Stackable=0` → bỏ qua mọi chính sách sau;
   - chính sách hiện tại `Stackable=0` và đã có chính sách khác được chọn → bỏ qua;
   - cùng `StackGroup` với chính sách đã chọn → bỏ qua (mỗi nhóm tối đa một, chính sách Priority nhỏ hơn thắng).
   `NON_PRICE_BENEFIT`/`PAYMENT_TERM` chỉ chịu luật `StackGroup`.
4. Tính `Amount`, áp `cap`/`MaxValuePct`, làm tròn; `RUNNING` giảm theo `Amount`; `RUNNING` không âm (Amount bị cắt).
5. Sau cùng: tổng % chiết khấu so với bậc cuối `SAL_DISCOUNT_APPROVAL` → vượt = lỗi, không phát hành.
6. Không có tối ưu "tổ hợp tốt nhất cho khách" (⚠BQ-15) – thứ tự là quyết định của người cấu hình `Priority`.

Mỗi chính sách bị bỏ qua được ghi lý do (`SKIPPED_STACK`, `SKIPPED_GROUP`, `CONDITION_FALSE`) vào `core.BusinessRuleEvaluation` để giải thích
cho Sale/AI.

### 5.6. Ví dụ tính (số liệu **ví dụ minh họa**)

Căn hộ 70 m² thông thủy (`PriceAreaBasis=NET`), `PriceExVat = 3.500.000.000`, `LandValueDeductible = 350.000.000`; giả định quy tắc ví dụ:
VAT 10%, bảo trì 2% trên giá sau chiết khấu, làm tròn đồng. Khách mua 2 căn cùng nhóm, chọn kế hoạch `FAST`, kênh DIRECT, ngày báo giá 15/02/2027.

| PolicyCode | Priority | Stackable / Group | Điều kiện | Tính |
|---|---|---|---|---|
| `CK_TT_NHANH` | 10 | 1 / `PAYMENT` | `plan.type = FAST` | PCT_OF_BASE 5% × LIST |
| `CK_VAY_NH` | 15 | 1 / `PAYMENT` | `plan.type = BANK_LOAN` | PCT_OF_BASE 3% × LIST |
| `CK_SO_LUONG` | 20 | 1 / – | `deal.unitCount ≥ 2` | TIERED trên RUNNING: 2 căn 1%, ≥3 căn 2% |
| `HT_RA_MAT` | 30 | 1 / – | `date.quote` 01/01–31/03/2027 | PER_M2 500.000 đ/m², cap `maxAmount` 30.000.000 |
| `QUA_NOI_THAT` | 40 | 1 / – | `property.typeCategory = APARTMENT` | NON_PRICE_BENEFIT FIXED 50.000.000 |

| Thứ tự | Chính sách | Kết quả | Base | Amount | RUNNING sau |
|---|---|---|---|---|---|
| – | Giá bảng | – | – | – | 3.500.000.000 |
| 1 | `CK_TT_NHANH` | áp | 3.500.000.000 (LIST) | 175.000.000 | 3.325.000.000 |
| 2 | `CK_VAY_NH` | `CONDITION_FALSE` | – | 0 | 3.325.000.000 |
| 3 | `CK_SO_LUONG` (bậc 2 căn: 1%) | áp | 3.325.000.000 (RUNNING) | 33.250.000 | 3.291.750.000 |
| 4 | `HT_RA_MAT` | áp, bị cap (70 × 500.000 = 35.000.000 → 30.000.000) | 70 m² | 30.000.000 | 3.261.750.000 |
| 5 | `QUA_NOI_THAT` | áp, không giảm giá | – | (50.000.000 lợi ích) | 3.261.750.000 |

| Chỉ tiêu | Công thức | Giá trị |
|---|---|---|
| `DiscountTotal` | 175.000.000 + 33.250.000 + 30.000.000 | 238.250.000 (6,807% giá bảng) |
| `NetPriceExVat` | 3.500.000.000 − 238.250.000 | 3.261.750.000 |
| `VatBase` | 3.261.750.000 − 350.000.000 | 2.911.750.000 |
| `VatAmount` | 2.911.750.000 × 10% | 291.175.000 |
| `MaintenanceFee` | 3.261.750.000 × 2% | 65.235.000 |
| `TotalPrice` | 3.261.750.000 + 291.175.000 + 65.235.000 | **3.618.160.000** |
| Duyệt | Bậc ví dụ `[{maxPct:5, NONE}, {maxPct:8, SALES_DIRECTOR}, {maxPct:12, CEO}]` → 6,807% | `RequiresApproval=1`, GĐKD duyệt |

Nếu khách chọn `BANK_LOAN`: `CK_TT_NHANH` sai điều kiện, `CK_VAY_NH` áp 105.000.000 (cùng nhóm `PAYMENT` nên không thể có cả hai).

---

## 6. Danh mục integration event E1–E3

Tất cả qua outbox (ADR-003). Consumer ghi `core.InboxMessage` U(Handler, EventId); **khóa idempotency nghiệp vụ** dùng để handler bỏ qua sự kiện
tương đương phát lại sau khôi phục (cột cuối). "AI" = AI Platform (ingest ngữ cảnh/đề xuất), "Notif" = Platform.Notifications, "Rpt" = làm mới
cache báo cáo/semantic.

| Sự kiện | Producer | Payload nghiệp vụ | Consumers | Khóa idempotency |
|---|---|---|---|---|
| `Project.Created` | M04 | ProjectId, ProjectCode, LegalEntityId, ProjectType | M06, Rpt, E6 M03 (liên kết hồ sơ đầu tư) | `ProjectId` |
| `Subdivision.SalesGateChanged` | M05 (ghi qua M04) | SubdivisionId, FromLevel, ToLevel, DecisionId, RuleVersionId | M06 (cảnh báo giỏ hàng), M09 (cache cổng), Notif, AI, E4 M10 (mở phân giỏ) | `DecisionId` |
| `LegalDocument.Verified` / `.Expiring` | M05 | LegalDocumentId, TypeCode, ExpiryDate, DaysLeft | Notif, AI (Legal agent), M05 job gate | `LegalDocumentId:{Status|DaysLeft}` |
| `Milestone.Confirmed` | M04 | MilestoneId, ProjectId, SubdivisionId, MilestoneCode, ActualDate, ConfirmedAt | **M12** (đến hạn), M04 (`ConstructionStatus` của SP thuộc phân khu – doc 10), M21 (điều kiện bàn giao), Notif (khách), E8 M18 (dự báo thu) | `MilestoneId:CONFIRMED:{ConfirmedAt}` |
| `Milestone.Revoked` | M04 | MilestoneId, RevokedReason | M12 (ALERT_ONLY), Notif | `MilestoneId:REVOKED:{RevokedAt}` |
| `PriceListVersion.Approved` / `.Activated` | M06 | PriceListId, VersionId, VersionNo, EffectiveFrom, TotalValueExVat | M09 (cache giá), E4 M10 (cổng đại lý), AI, Rpt | `VersionId:{Status}` |
| `SalesPolicy.Approved` / `PaymentPlanTemplate.Approved` | M06 | PolicyId/TemplateId, Code, VersionNo, hiệu lực | M09, E4 M10, AI | `Id:{VersionNo}` |
| `Property.StatusChanged` | M06 (`PropertyStatusService`, mọi chiều) | PropertyId, Dimension (SALES/PAYMENT/CONSTRUCTION/HANDOVER/LEGAL/OCCUPANCY/WARRANTY), From, To, SourceType, SourceId | Rpt (`vw_PropertyStatusEvent`), E4 M10 (giỏ đại lý – SALES), M09 (LEGAL→CERTIFIED), M21 (điều kiện bàn giao – PAYMENT/CONSTRUCTION/LEGAL), AI, SignalR giỏ hàng | `PropertyStatusHistory.Id` |
| `Lead.Created` / `.Scored` / `.Assigned` / `.Converted` | M08 | LeadId, ProjectId, SourceChannel, CampaignId, AgencyPartnerId, AssignedUserId, Score, CustomerId? (**không** PII) | AI (CRM agent), Notif, E4 M07 (CPL/CPA), E4 M10 (lead đại lý) | `LeadId:{EventName}` (`Assigned`: `+AssignedAt`) |
| `Lead.OwnershipConflict` / `Customer.Merged` | M08 | LeadId/CustomerId, owner cũ–mới, MatchKeys | GĐKD (Notif), E4 M10 (tranh chấp hoa hồng) | `LeadId` / `MergedId` |
| `Consent.Withdrawn` | M08 | CustomerId, PurposeCode | M12 (dunning kênh marketing), E4 M07, AI (xóa ngữ cảnh) | `ConsentId` |
| `Hold.Created` / `.Expired` / `.Released` / `.Promoted` | M09 | HoldId, TransactionId, PropertyId, AgencyPartnerId, ExpiresAt | Notif, E4 M10, AI (`sal.hold_conflicts`), Rpt | `HoldId:{Status}` |
| `Transaction.StatusChanged` | M09 | TransactionId, PropertyId, FromStatus, ToStatus, SalesChannel, AgencyPartnerId, SalesUserId | M06 (đã đồng bộ trong tx – chỉ để kiểm tra), M08 (Opportunity), E4 M10, E5 M17, E7 M13, Rpt | `TransactionStatusHistory.Id` |
| `Quotation.Issued` / `.Accepted` | M09 | QuotationId, TransactionId, NetPriceExVat, DiscountTotal, RuleVersionsJson | AI, E4 M10 (giá cơ sở hoa hồng dự kiến) | `QuotationId:{Status}` |
| `Deposit.Created` / `.Paid` / `.Overdue` / `.Forfeited` | M09 | DepositId, TransactionId, Amount, PaidAmount, SignContractBy | M12 (lịch cọc), Notif, E5 M17 (nhận cọc – BQ-27), E4 M10 | `DepositId:{Status}` |
| `Contract.Approved` / `.Signed` | M11 | ContractId, ContractKind, TransactionId, VersionNo, SignedDate, ContractValueExVat, VatAmount, MaintenanceFee, LandValueDeductible | **M09**, **M12** (lịch), M08, E4 M10 (hoa hồng dự kiến), E5 M17 (doanh số, không doanh thu), E7 M13, Notif, Rpt | `ContractId:SIGNED:{VersionNo}` |
| `Contract.Terminated` | M11 | ContractId, TransactionId, CancellationId | M12, E4 M10 (thu hồi), E5 M17 | `ContractId:TERMINATED` |
| `PaymentSchedule.Activated` | M12 | ScheduleId, TransactionId, VersionNo, TotalAmount, CapCheckJson | Notif (khách), E8 M18 (dự báo dòng tiền), Rpt | `ScheduleId` |
| `Installment.Due` / `.Overdue` / `.CapBlocked` / `.MilestoneRevokedAlert` | M12 | InstallmentId, TransactionId, Component, DueDate, OutstandingAmount | Notif, AI (Collection agent), E4 M10 (điều kiện hoa hồng), E8 M18 | `InstallmentId:{EventName}:{DueDate}` |
| `Receipt.Recorded` | M12 (pay) | ReceiptVoucherId, Amount, ReceivedDate, TransactionId?, Channel (VA/STATEMENT/CASH/BANK_LOAN) | E5 M17 (bút toán tiền), E8 M18 | `ReceiptVoucherId` |
| `Receipt.Allocated` / `Allocation.Reversed` | M12 | AllocationId, ReceiptVoucherId, InstallmentId, Component, Amount, ReversalOfId? | M09 (Deposit), E4 M10 (đủ điều kiện hoa hồng – BQ-33), E5 M17 (công nợ khách; hóa đơn GTGT – BQ-28; tạm nộp TNDN – BQ-29), Rpt | `AllocationId` |
| `Installment.Paid` | M12 | InstallmentId, TransactionId, PaidAt | M09 (COMPLETED check), Notif, AI | `InstallmentId:PAID:{RowVersion}` |
| `LateInterest.Billed` / `Waiver.Approved` | M12 | AccrualIds, InstallmentId, Amount | E5 M17, Notif | `InstallmentId` / `WaiverId` |
| `Refund.Paid` | M12 (pay) | ReceiptRefundId, TransactionId, Amount | M09 (Deposit REFUNDED, Cancellation COMPLETED), E5 M17 | `ReceiptRefundId` |
| `Transaction.Cancelled` / `.Terminated` | M09 | TransactionId, CancellationId, CollectedAmount, PenaltyAmount, RefundAmount | M12 (đóng lịch), M11, **E4 M10 (đảo/thu hồi hoa hồng)**, E5 M17 (đảo, thu nhập phạt), Rpt | `CancellationId` |
| `UnitSwap.Completed` | M09 | SwapId, FromTransactionId, ToTransactionId, TransferredAmount | M12 (chuyển phân bổ), **E4 M10 (đảo + tính lại)**, E5 M17 | `SwapId` |
| `ContractTransfer.Completed` | M09 | TransferId, TransactionId, FromParties, ToParties, TransferFee, EffectiveAt | M12 (đợt phí, VA), cổng khách (quyền), E5 M17 (đối tượng công nợ), M21, E7 M13 | `TransferId` |
| `Handover.Completed` (+ `Handover.DefectRecorded`, `Warranty.Activated` – doc 10) | M21 `hdo` (trước M21: M09 lệnh tạm) | TransactionId, PropertyId, HandoverDate, AreaAdjusted, MinutesId | **M09** (Transaction HANDED_OVER),  M12 (đợt ON_HANDOVER), **E5 M17 (ghi nhận DT – BQ-27)**, **E6 (giá vốn – BQ-26)**, Rpt | `TransactionId:HANDED_OVER` |

---

## 7. Sơ đồ liên thông dữ liệu & lineage

### 7.1. Liên thông 20 phân hệ (+ M21 Handover & Warranty theo thay đổi đã duyệt) (mũi tên = dữ liệu/sự kiện bàn giao chính)

```mermaid
flowchart LR
  M02["M02 Enterprise<br/>LegalEntity, SigningAuthority"]
  M20["M20 System Admin<br/>user, role, scope, rule, AI"]
  M03["M03 Land & Investment"]
  M04["M04 Project<br/>Project, Subdivision, Milestone"]
  M05["M05 Legal<br/>LegalDocument, SalesGate"]
  M06["M06 Property<br/>Property, PriceList, Policy, PlanTemplate"]
  M07["M07 Marketing"]
  M08["M08 CRM<br/>Customer, Lead, Consent"]
  M09["M09 Sales<br/>Transaction, Hold, Quotation, Deposit"]
  M10["M10 Agency"]
  M11["M11 Contract"]
  M12["M12 Collection<br/>Schedule, Installment, Receipt"]
  M13["M13 Customer Service"]
  M21["M21 Handover & Warranty (hdo)"]
  M14["M14 Construction"]
  M15["M15 Procurement"]
  M16["M16 Asset"]
  M17["M17 Accounting"]
  M18["M18 Budget & CashFlow"]
  M19["M19 BI & Analytics"]
  M01["M01 Executive"]
  M20 -->|"quyền, phạm vi, BusinessRule"| M02
  M02 -->|"pháp nhân CĐT"| M04
  M03 -->|"hồ sơ đầu tư duyệt → dự án, thửa đất"| M04
  M04 -->|"phân khu"| M05
  M05 -->|"SalesGateLevel"| M06
  M04 -->|"phân khu, phase"| M06
  M07 -->|"chiến dịch, UTM"| M08
  M10 -->|"lead đại lý"| M08
  M06 -->|"giỏ hàng, giá, chính sách"| M09
  M08 -->|"khách, cơ hội"| M09
  M06 -->|"phân giỏ"| M10
  M09 -->|"booking đại lý ↔ giao dịch"| M10
  M09 -->|"báo giá chấp nhận, bên mua"| M11
  M11 -->|"Contract.Signed"| M12
  M04 -->|"Milestone.Confirmed"| M12
  M14 -->|"mốc thi công xác nhận"| M04
  M12 -->|"tiền thu đủ điều kiện"| M10
  M12 -->|"phiếu thu, phân bổ, lãi"| M17
  M09 -->|"hủy/đổi/chuyển nhượng"| M17
  M10 -->|"hoa hồng phải trả"| M17
  M21 -->|"Handover.Completed"| M09
  M21 -->|"bàn giao → DT"| M17
  M12 -->|"PaymentStatus"| M21
  M14 -->|"nghiệm thu kỹ thuật"| M21
  M21 -->|"bảo hành, khiếu nại"| M13
  M15 -->|"HĐ mua, nghiệm thu → chi phí đầu tư"| M17
  M15 -->|"cam kết chi phí"| M04
  M14 -->|"khối lượng/nghiệm thu"| M15
  M16 -->|"khấu hao, BĐS đầu tư"| M17
  M17 -->|"sổ cái, giá vốn"| M18
  M12 -->|"lịch thu dự kiến"| M18
  M04 -->|"ngân sách TMĐT"| M18
  M09 & M12 & M17 & M18 & M06 -->|"rpt.vw_*"| M19
  M19 -->|"Metric Dictionary, semantic"| M01
```

### 7.2. Chuỗi lineage từ KPI điều hành về chứng từ gốc

**KPI `COL_CASH_IN` (Tiền thực thu kỳ) trên M01:**

```text
M01 thẻ KPI (QueryLogId)
 → Metric Dictionary COL_CASH_IN v{n} (định nghĩa, loại số Actual, chủ sở hữu KTT)
 → rpt.vw_CollectionReceipt (grain: 1 dòng/phân bổ; lọc Component ∉ {MAINTENANCE_FEE}, kỳ theo ngày thu)
 → col.InstallmentAllocation (Id, Amount, ReversalOfId)  ──→ col.Installment (SeqNo, Component, DueDate)
 → pay.ReceiptVoucher (số phiếu, ngày, kênh) → pay.BankStatementLine / pay.BankWebhookEvent (mã GD ngân hàng) | col.VirtualAccount
 → col.PaymentSchedule (VersionNo, CapCheckJson, RuleVersionId) → ctr.Contract (ContractNo, ContractVersion SHA-256, bản ký)
 → sal.Transaction (TransactionNo, kênh, đại lý) → sal.Quotation (RuleVersionsJson, QuotationPolicyLine)
 → prop.Property → prj.Subdivision → prj.Project → core.LegalEntity
```

**KPI `SAL_CONTRACT_VALUE` (Doanh số ký):** `rpt.vw_Transaction` (ContractValueExVat, ngày ký) → `ctr.Contract` (SIGNED, không gồm phí bảo trì)
→ `sal.Quotation` → `prop.PriceListLine` (phiên bản bảng giá đã duyệt, `ApprovedBy`) + `prop.SalesPolicy` (phiên bản) → `core.BusinessRuleEvaluation`
(VAT/làm tròn đã áp) → `prop.Property` → … → `core.LegalEntity`. Hủy/thanh lý xuất hiện như dòng âm ở kỳ hủy (không sửa kỳ ký).

Mỗi mắt xích là khóa ngoại hoặc `SourceType/SourceId` (Phase 1 `DATABASE_ANALYSIS §3.6`); AI trả lời số liệu phải dẫn `QueryLogId` và cho phép
drill-through theo đúng chuỗi trên với quyền của người hỏi.

---

## 8. Ma trận ngoại lệ (Phase 1 `BUSINESS_ANALYSIS §7`)

| # | Tình huống | Xử lý trong thiết kế | Phụ thuộc |
|---|---|---|---|
| 1 | Hai đại lý giữ chỗ cùng căn cùng giây | `UPDLOCK, ROWLOCK` trên `prop.Property` + unique lọc `sal.Transaction(PropertyId) WHERE IsActive=1`; bên thua 409 `SAL_PROPERTY_NOT_AVAILABLE`, không lộ bên thắng; test tải (§2.3) | – |
| 2 | Đổi căn sau cọc/ký HĐ | `UnitSwap` (P-G): giao dịch đích giữ căn trong lúc duyệt; nguồn `SWAPPED_OUT`; chuyển tiền bằng phân bổ đảo/phân bổ lại cùng phiếu thu; `UnitSwap.Completed` → E4 đảo hoa hồng | ⚠BQ-39 (trước HĐ) |
| 3 | Chuyển nhượng HĐ | `ContractTransfer`: đóng/mở `TransactionParty` theo `ValidFrom/To`, giữ Transaction & lịch sử thu; HĐ con TRANSFER_AGREEMENT; phí thành đợt OTHER | ⚠BQ-69 |
| 4 | Thanh lý do vi phạm | `Cancellation` (PAYMENT_DEFAULT) → TERMINATED, phạt/hoàn có duyệt, Property `LIQUIDATING→CANCELLED` rồi mở bán lại theo `PROP_RERELEASE_POLICY`, sự kiện đảo doanh số/hoa hồng; không xóa | ⚠BQ-18, BQ-33, BQ-57 |
| 5 | Chênh lệch diện tích khi bàn giao | Phụ lục HĐ (`APPENDIX`) tính lại giá trị theo công thức HĐ → lịch phiên bản mới; đợt đã thu giữ nguyên, chênh lệch dồn vào đợt ON_HANDOVER/REMAINDER | ⚠BQ-14 (E7) |
| 6 | Bảng giá đổi sau báo giá | Báo giá lưu `PriceListLineId` + `RuleVersionsJson`, giữ giá đến `ValidUntil`; giao dịch mở giữ `PriceListLineId`; `POLICY_VALID` chấp nhận chính sách hết hiệu lực sau ngày chấp nhận | ⚠BQ-70 |
| 7 | Mốc tiến độ bị lùi/sửa | `Milestone → REVOKED`; `COL_MILESTONE_REVOCATION=ALERT_ONLY`: không tự hủy đến hạn, dừng nhắc/lãi, cảnh báo người xử lý | ⚠BQ-19 |
| 8 | Thanh toán thiếu/thừa/không nội dung | Thiếu → PARTIALLY_PAID; thừa → phần chưa phân bổ trên phiếu (tiền trả trước), không tự vào đợt chưa đến hạn; không nhận diện → dòng sao kê UNMATCHED, KT xử lý; hoàn qua `RECEIPT_REFUND` | ⚠BQ-63 |
| 9 | Khách nước ngoài | `Customer.IsForeigner`, `Property.ForeignBuyerEligible`, `SAL_FOREIGN_OWNERSHIP` kiểm tra khi giữ chỗ, đặt cọc và `FOREIGN_ELIGIBILITY` khi ký; đếm hạn mức theo giao dịch active có bên mua nước ngoài (khóa applock theo phân khu) | ⚠BQ-35 |
| 10 | Đồng sở hữu, ủy quyền, thừa kế | `TransactionParty` nhiều vai trò, `OwnershipPct` = 100; thừa kế xử lý như `ContractTransfer` loại đặc biệt (văn bản thừa kế làm căn cứ, phí 0) | ⚠ thêm loại thừa kế – BQ-69 |
| 11 | Ngân hàng giải ngân theo HĐ ba bên | Dòng sao kê từ tài khoản ngân hàng cho vay → khớp theo HĐ ba bên (tham chiếu ngoài) → phiếu thu kênh BANK_LOAN, `PayerCustomerId` = bên mua; luôn KT xác nhận | E3 cần trường tham chiếu khoản vay (§9) |
| 12 | Kỳ kế toán đã khóa | E1–E3 không ghi sổ; đảo phân bổ/hủy sinh sự kiện mới có ngày hiện tại → E5 ghi điều chỉnh kỳ hiện tại (`EnsurePeriodOpen`) | E5 |
| 13 | Tỷ lệ sở hữu pháp nhân đổi giữa kỳ | Ngoài E1–E3: `core.LegalEntityOwnership` theo hiệu lực, hợp nhất E8 | BQ-34 |
| + | Cổng mở bán bị đóng khi đang có giao dịch | Giao dịch hiện có không bị hủy; lệnh tiến tiếp (cọc/ký) bị chặn theo mức; cảnh báo GĐKD | ⚠BQ-38 |
| + | Phân bổ đồng thời hai phiếu vào một đợt | UPDATE có điều kiện `AmountPaid+@x+AmountWaived ≤ AmountDue`; 0 dòng → đọc lại, phân bổ phần còn lại sang đợt kế | – |

---

## 9. Điểm cần chỉnh ở `02-DATA-MODEL.md` & câu hỏi mới

### 9.1. Đề xuất sửa 02 (phát hiện khi thiết kế quy trình)

| # | Vấn đề | Đề xuất |
|---|---|---|
| 1 | Hàng đợi giữ chỗ: `sal.Hold.TransactionId` NOT NULL nhưng hold xếp hàng không được tạo Transaction active, và CHECK `IsActive` không có trạng thái "chờ" | Thêm `QUEUED` vào `sal.Transaction.Status` và vào danh sách `IsActive=0` của CHECK; kích hoạt = `QUEUED→HOLD` |
| 2 | `col.Installment` không có `GraceDays` (chỉ ở `PaymentPlanTemplateLine`) | Thêm `GraceDays smallint=0` copy từ mẫu khi sinh lịch |
| 3 | `col.Installment` không tách ex VAT/VAT → không kiểm trần theo `PRICE_EX_VAT`, không lập hóa đơn theo đợt | Thêm `PrincipalExVat money=0, VatAmount money=0` (CHECK `PrincipalExVat + VatAmount = AmountDue` cho PRINCIPAL/DEPOSIT) |
| 4 | Chưa có khái niệm nhóm mua nhiều căn cho fact `deal.unitCount` | Thêm `sal.Transaction.DealGroupId id?` (hoặc bảng `sal.DealGroup`) |
| 5 | Mã quy tắc dùng ở 03 nhưng chưa có trong `02 §2.1` | `COL_ALLOCATION_ORDER`, `COL_DUNNING_POLICY`, `CRM_LEAD_ASSIGNMENT`; bổ sung `quotationValidityHours` vào `SAL_DEPOSIT_POLICY` hoặc mã `SAL_QUOTATION_POLICY`; `offsetMode` khấu trừ cọc vào `SAL_DEPOSIT_POLICY` |
| 6 | `PaymentPlanTemplateLine.Component` thiếu `DEPOSIT` trong khi `Installment.Component` có – cần nêu rõ đợt cọc chỉ sinh từ `sal.Deposit` | Ghi chú ở 02 §5/§9 (không đổi enum) |
| 7 | Kiểm tra cạnh tranh hạn mức người nước ngoài/hạn mức hold cần khóa ngoài dòng Property | Ghi nhận dùng `sp_getapplock` (02 §12) |
| 8 | `pay.ReceiptVoucher` chưa có kênh thu và tham chiếu khoản vay HĐ ba bên | Thêm `ReceiptChannel enum(VA,STATEMENT,CASH,BANK_LOAN,INTERNAL_TRANSFER)`, `ExternalLoanRef str100?` |
| 9 | Căn trả về sau hủy/đổi căn | Đã giải quyết bởi thay đổi đa chiều: `SalesStatus=CANCELLED` + lệnh mở bán lại theo quy tắc `PROP_RERELEASE_POLICY` (doc 10) – giá trị quy tắc chờ BQ-57 |
| 10 | `crm.Lead` không có `SlaDueAt` cho đo SLA liên hệ đầu | Thêm `FirstContactDueAt dt?`, `FirstContactedAt dt?` |
| 11 | `02 §7 sal.Transaction` có `ContractId` đơn nhưng một giao dịch có thể có HĐ đặt cọc + HĐMB | Ghi rõ `ContractId` = HĐ mua bán chính (không phải DEPOSIT_AGREEMENT) |

### 9.2. Câu hỏi nghiệp vụ mới (đề xuất bổ sung `BUSINESS_QUESTIONS`)

| ID | Câu hỏi | Giả định tạm | Người trả lời | Mức |
|---|---|---|---|---|
| BQ-63 | Thứ tự phân bổ tiền thu: FIFO theo hạn? lãi phạt trước hay sau gốc? phí bảo trì có tài khoản/phiếu thu riêng? có cho trả trước đợt chưa đến hạn? | FIFO theo `DueDate, SeqNo`; lãi sau gốc; bảo trì chỉ khi chỉ định | KTT, Pháp chế | Cao |
| BQ-64 | Ân hạn thanh toán: trả trong ân hạn có miễn lãi hoàn toàn hay chỉ dời ngày tính lãi? Lãi tính trên dư nợ gồm VAT hay không? | Miễn lãi nếu trả trong ân hạn; lãi trên dư nợ gồm VAT | Pháp chế, KTT | Cao |
| BQ-65 | Cọc được khấu trừ vào đợt nào khi ký HĐ? Phải nộp đủ 100% cọc mới coi là "đã cọc"? | Khấu trừ đợt gốc đầu tiên; đủ 100% | GĐKD, KTT | Cao |
| BQ-66 | Ngưỡng duyệt chiết khấu so trên tổng chiết khấu hay chỉ phần ngoài chính sách đã duyệt? | Tổng chiết khấu | GĐKD, CFO | **Chặn** (cùng BQ-15) |
| BQ-67 | Chiết khấu mua nhiều căn: định nghĩa "nhóm mua"; hủy một căn thì các căn còn lại có bị tính lại chiết khấu không? | Nhóm = cùng bên mua chính, giữ chỗ trong 7 ngày; không tính lại sau ký HĐ | GĐKD | Cao |
| BQ-68 | Kịch bản nhắc nợ: mốc ngày, kênh, nội dung theo giai đoạn; giai đoạn nào cho phép gửi tự động? | Bảng §2.6.6; chỉ PRE_DUE tự động | CSKH, KTT | Cao |
| BQ-69 | Điều kiện chuyển nhượng HĐ (không nợ quá hạn? tỷ lệ đã thanh toán?), phí, thủ tục xác nhận CĐT; thừa kế xử lý thế nào? | Không có đợt quá hạn; phí theo dự án; thừa kế phí 0 | Pháp chế, GĐKD | Cao |
| BQ-70 | Thời hạn hiệu lực báo giá; báo giá có giữ giá khi bảng giá/chính sách thay đổi trong thời hạn? | 72 giờ, giữ giá | GĐKD | Cao |
