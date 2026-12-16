# 07 – Business Metric Dictionary v1

> Phase 2 – System Design · 16/12/2026 · **Trạng thái: DRAFT – chờ ký duyệt** (mọi chỉ tiêu `Status = DRAFT` cho tới khi người ở §8 ký).
> Căn cứ: `BUSINESS_ANALYSIS.md` §4.3, §5; `AI_ARCHITECTURE.md` §3.5; `02-DATA-MODEL.md` §11 (view `rpt`); `05-AUTHORIZATION.md` (mã quyền,
> phân loại trường); `10-PROPERTY-LIFECYCLE-HANDOVER.md` (trạng thái đa chiều của SP, module M21 `hdo`). Nguồn tái sử dụng: ConBase
> `V019__studio_semantic_layer.sql` (`rpt.Measure`, `rpt.MeasureVersion`, `rpt.Dimension`, `rpt.DimensionBinding`, `rpt.FieldPolicy`) và
> `Application/Analytics/Semantic` (`Formula.cs`: `IF, ROUND, ABS, MIN, MAX, COALESCE, DIVIDE, PCT`).
> Công thức trong tài liệu là **định nghĩa nghiệp vụ đề xuất**; giá trị quy tắc pháp lý/kế toán (trần thu, ghi nhận doanh thu, nhóm tuổi nợ)
> vẫn do Business Rule Registry và các BQ quyết định – không lập trình cứng.

## 1. Nguyên tắc

1. **Ba lớp doanh thu tách biệt, không cộng/trừ lẫn nhau, không thay thế cho nhau** (BA §4.3):

   | Lớp | Mã chỉ tiêu gốc | Sự kiện tạo | Loại số | Có nguồn từ |
   |---|---|---|---|---|
   | Doanh số ký (contracted value) | `SAL_CONTRACT_VALUE` (+ `_INC_VAT`, `_NET`) | HĐ bán chuyển `SIGNED` | Confirmed | E3 |
   | Tiền thực thu (cash collected) | `COL_CASH_IN` (+ `COL_CASH_IN_TOTAL`) | Phiếu thu được phân bổ vào đợt | Actual | E3 |
   | Doanh thu kế toán (recognized revenue) | `FIN_REV_RECOGNIZED` | Bút toán Có 511x (sau `Handover.Completed`) | Actual | **E5** |

   Trước E5, `FIN_REV_RECOGNIZED` ở trạng thái `NOT_SOURCEABLE`: semantic layer/AI trả lời "chưa có nguồn số liệu", **không** dùng chỉ tiêu
   khác thay thế. Công thức (FORMULA) không được tham chiếu chéo hai lớp trừ các tỷ lệ được liệt kê tường minh (vd `COL_PCT_OF_CONTRACT`).
2. **Nhãn loại số** bắt buộc trên mọi chỉ tiêu và hiển thị cạnh giá trị (UI, xuất tệp, câu trả lời AI): `Actual` (đã xảy ra, ghi nhận từ
   chứng từ), `Confirmed` (cam kết pháp lý đã ký/duyệt nhưng chưa thành tiền/doanh thu), `Plan` (chỉ tiêu, kế hoạch, lịch theo HĐ),
   `Forecast` (ước tính/dự báo có giả định).
3. **Cơ sở VAT ghi trong tên/mô tả**: mặc định giá trị tiền là **trước VAT, sau chiết khấu, không gồm phí bảo trì**; biến thể gồm VAT có hậu tố `_INC_VAT`.
4. **Một trường thời gian chính cho mỗi nguồn** (time key): `rpt.DimensionBinding` của ConBase chỉ gắn một trường cho mỗi cặp (chiều, nguồn).
   Vì vậy chỉ tiêu theo sự kiện khác nhau (giữ chỗ, cọc, ký, hủy) dùng **view sự kiện** có `EventDate` duy nhất (§3) thay vì một view nhiều cột ngày.
5. **Chỉ tiêu thời điểm (snapshot, semi-additive)** – tồn kho, dư nợ – không được cộng dồn theo thời gian: chỉ cho phép chiều thời gian ở
   grain khai báo (§2 `Additivity`). Giá trị "hiện tại" tính theo **ngày nghiệp vụ giờ VN** (`IClock.TodayVn`).
6. Không có chiều/trường định danh khách hàng (tên, SĐT, CCCD) trong semantic layer; drill-through tới danh sách giao dịch đi qua API module
   (che PII theo `05 §5`).
7. Mỗi kết quả trả về mang lineage: mã chỉ tiêu, **phiên bản** (`rpt.MeasureVersion`), nguồn, bộ lọc, thời điểm dữ liệu, `QueryLogId`.

## 2. Lược đồ thuộc tính chỉ tiêu

| Thuộc tính | Kiểu / giá trị | Bắt buộc | Lưu ở |
|---|---|---|---|
| `Code` | `[A-Z0-9_]`, tiền tố theo nhóm: `INV_` tồn kho, `SAL_` bán hàng, `CRM_`, `CTR_`, `COL_`, `HDO_` bàn giao, `FIN_`, `PRJ_`, `IVM_` đầu tư, `CF_` dòng tiền, `AGY_` đại lý, `MKT_` | ✔ | `rpt.Measure.MeasureCode` |
| `NameVi` | Tên hiển thị tiếng Việt | ✔ | `DisplayName` |
| `Definition` | Một câu định nghĩa nghiệp vụ không mơ hồ | ✔ | `Description` |
| `Formula` | Công thức nghiệp vụ; với BASE: nguồn + trường + phép gộp + bộ lọc; với FORMULA: biểu thức `[CODE]` | ✔ | `Kind/DataSourceId/FieldId/Aggregate/FilterJson/Expression` |
| `Unit` | `VND`, `COUNT`, `PERCENT`, `DAYS`, `M2`, `VND_PER_M2`, `MONTHS`, `HOURS` | ✔ | `Unit` (mở rộng CHECK – §7.1) |
| `Grain` | Mức chi tiết nhỏ nhất của nguồn (vd 1 dòng/HĐ) | ✔ | `rpt.DataSource.Grain` |
| `TimeKey` | Trường thời gian của nguồn được gắn chiều thời gian (vd `signedDate`) hoặc `AS_OF` (snapshot hiện tại) | ✔ | `TimeKeyField` (mới) |
| `Additivity` | `ADDITIVE` · `SEMI_ADDITIVE` (không cộng theo thời gian) · `NON_ADDITIVE` (tỷ lệ, trung bình) | ✔ | `Additivity` (mới) |
| `AllowedDimensions` | Danh sách mã chiều §4 | ✔ | suy ra từ `rpt.DimensionBinding` + danh sách chặn `DeniedDimensions` (mới) |
| `Source` | `rpt.vw_*` | ✔ | `DataSourceId` |
| `Filters` | Bộ lọc cố định (JSON kiểu `QueryFilter` ConBase: `EQ, NE, GT, GTE, LT, LTE, IN, NOT_IN, …`) | | `FilterJson` |
| `ValueType` | `ACTUAL` · `CONFIRMED` · `PLAN` · `FORECAST` | ✔ | `ValueType` (mới) |
| `Sensitivity` | `NONE` · `FINANCIAL_CONFIDENTIAL` · `PRICING_UNRELEASED` (không chỉ tiêu nào dùng PII) | ✔ | `Sensitivity` (mới); trường nguồn `IsSensitive` |
| `RequiredPermission` | Mã quyền `05 §7` (quyền của nguồn; thêm `rpt.sensitive.view` nếu nhạy cảm) | ✔ | `rpt.DataSource.RequiredPermission` |
| `OwnerRole` | Vai trò sở hữu định nghĩa (§8) | ✔ | `OwnerUserId` + `OwnerRole` (mới) |
| `Version` | Số nguyên tăng; mỗi thay đổi định nghĩa = phiên bản mới | ✔ | `Version` + `rpt.MeasureVersion` |
| `Status` | `DRAFT` → `PENDING_SIGNOFF` → `ACTIVE` → `RETIRED`; `NOT_SOURCEABLE` (khai báo trước, chưa có nguồn) | ✔ | `Status` (mở rộng CHECK) |
| `AvailableFrom` | Đợt có nguồn: E1…E9 | ✔ | `AvailableFromWave` (mới) |
| `SynonymGroup` | Nhóm từ đồng nghĩa mơ hồ (§6) | | `SynonymGroup` (mới) |
| `RelatedBQ` | Câu hỏi nghiệp vụ chi phối định nghĩa | | `ScopeNote` |
| `NullRule` | `ZERO` / `NULL` (kế thừa) | ✔ | `NullRule` |

Ví dụ đặc tả đầy đủ (định dạng nguồn trong `database/seed/metrics/*.yaml`, generator sinh MERGE vào `rpt.Measure`):

```yaml
code: SAL_CONTRACT_VALUE
nameVi: Doanh số ký (trước VAT)
definition: Tổng giá trị trước VAT, sau chiết khấu, không gồm phí bảo trì của các HĐ bán chính (không phải phụ lục, không phải thỏa thuận đặt cọc) có ngày ký trong kỳ.
kind: BASE
source: rpt.vw_TransactionEvent
field: valueExVatDelta
aggregate: SUM
filters: [{ field: eventType, op: EQ, value: CONTRACT_SIGNED }]
unit: VND
grain: 1 dòng/sự kiện giao dịch
timeKey: eventDate
additivity: ADDITIVE
allowedDimensions: [LEGAL_ENTITY, PROJECT, PHASE, SUBDIVISION, PROPERTY_TYPE, SALES_CHANNEL, AGENCY, SALES_USER, CUSTOMER_SEGMENT, TIME_*]
valueType: CONFIRMED
sensitivity: NONE
requiredPermission: sal.transaction.view
ownerRole: [SALES_DIRECTOR, CFO]
version: 1
status: DRAFT
availableFrom: E3
synonymGroup: DOANH_THU
relatedBQ: [BQ-13, BQ-27]
```

## 3. Nguồn dữ liệu (`rpt.vw_*`)

Mọi view có `TenantId, LegalEntityId, ProjectId` (02 §11) và các cột neo phạm vi `05 §4.5` (`SubdivisionId`, `SalesChannel`,
`AgencyPartnerId`, `SalesUserId`/`OwnerUserId`) khi áp dụng; loại bản ghi xóa mềm; không chứa cột `*Enc`.

### 3.1. View đã có ở 02 §11 (cần bổ sung cột)

| View | Grain | Time key | Quyền nguồn | Cột cần bổ sung cho từ điển này |
|---|---|---|---|---|
| `rpt.vw_Property` | 1/SP (hiện tại) | `AS_OF` | `prop.property.view` | `SubdivisionId, PhaseId, PropertyTypeCategory, PriceAreaBasis, PriceAreaM2` (diện tích theo cơ sở tính giá), 7 cột trạng thái (`SalesStatus, PaymentStatus, ConstructionStatus, HandoverStatus, LegalStatus, OccupancyStatus, WarrantyStatus`), `OpenDefectCount, OpenWarrantyRequestCount`, `ListPriceExVat` (chỉ bảng giá `ACTIVE`), `ReleasedDate` |
| `rpt.vw_PropertyStatusEvent` | 1/lần đổi trạng thái một chiều | `eventDate` | `prop.property.view` | `StatusDimension` (SALES/PAYMENT/…), `FromStatus, ToStatus` |
| `rpt.vw_Lead` | 1/lead | `createdDate` | `crm.lead.view` | `FirstContactAt, ConvertedAt, CampaignId, IsDuplicate` |
| `rpt.vw_Transaction` | 1/giao dịch | `holdDate` (ngày mở giao dịch) | `sal.transaction.view` | `SubdivisionId, PhaseId, PropertyTypeId, CustomerSegment, ListPriceExVat, DiscountTotal, NetPriceExVat, PriceAreaM2, DepositSignContractBy, HoursHoldToSign` |
| `rpt.vw_Contract` | 1/HĐ | `signedDate` | `ctr.contract.view` | `IsMainSaleContract` (SALE, không phụ lục, không DEPOSIT_AGREEMENT), `ApprovedDate, SentForSigningDate` |
| `rpt.vw_Installment` | 1/đợt của lịch **hiện hành** | `dueDate` | `col.installment.view` | `LegalEntityId` (lấy từ lịch), `Component, PlannedDueDate, OverdueDays, AgingBucket, PaidOnTimeAmount` (phân bổ có ngày phiếu thu ≤ `DueDate + GraceDays`), `TransactionActive` |
| `rpt.vw_CollectionReceipt` | 1/dòng phân bổ (kể cả dòng đảo âm) | `receiptDate` (ngày tiền về, không phải ngày phân bổ) | `pay.receipt.view` | `Component, IsReversal, ReceiptChannel` |

### 3.2. View mới đề xuất (bổ sung vào 02 §11)

| View | Grain | Time key | Quyền nguồn | Nguồn bảng | Đợt |
|---|---|---|---|---|---|
| `rpt.vw_TransactionEvent` | 1/sự kiện bán hàng: `HOLD_CREATED, BOOKED, DEPOSITED, CONTRACT_SIGNED, CONTRACT_TERMINATED, CANCELLED, EXPIRED, RELEASED, SWAPPED_OUT, SWAPPED_IN` | `eventDate` | `sal.transaction.view` | `sal.TransactionStatusHistory` + giá trị HĐ; cột `UnitDelta` (+1 ký, −1 chấm dứt/đổi ra), `ValueExVatDelta`, `ValueIncVatDelta` (âm khi đảo) | E2/E3 |
| `rpt.vw_PropertyDailyStatus` | 1/SP/ngày chốt | `snapshotDate` (+ cờ `IsMonthStart`, `IsMonthEnd`) | `prop.property.view` | Bảng chốt hằng đêm `prop.PropertyStatusDaily` (log; **chưa có trong 02**) | E1 |
| `rpt.vw_Opportunity` | 1/cơ hội | `createdDate` (+ `closedDate` ở `vw_OpportunityClose`? – dùng `vw_TransactionEvent` cho thắng) | `crm.opportunity.view` | `crm.Opportunity` | E2 |
| `rpt.vw_Activity` | 1/hoạt động đã làm | `doneDate` | `crm.activity.view` | `crm.Activity` (không có `Content`) | E2 |
| `rpt.vw_SalesTarget` | 1/chỉ tiêu (chủ thể × tháng) | `periodMonth` | `sal.target.view` (+ `rpt.sensitive.view`) | `sal.SalesTarget` | E2 |
| `rpt.vw_Receipt` | 1/phiếu thu | `receiptDate` | `pay.receipt.view` | `pay.ReceiptVoucher` (`Amount, AllocatedAmount, Unallocated`) | E3 |
| `rpt.vw_Refund` | 1/khoản hoàn | `refundDate` | `pay.receipt.view` | `pay.ReceiptRefund` | E3 |
| `rpt.vw_LateInterest` | 1/kỳ tính lãi | `toDate` | `col.installment.view` | `col.LateInterestAccrual`, `col.Waiver` | E3 |
| `rpt.vw_HandoverItem` | 1/SP trong kế hoạch bàn giao | `plannedDate` (+ `handedOverDate`) | `hdo.dashboard.view` | `hdo.*` (theo 10) | **E7** |
| `rpt.vw_HandoverDefect` | 1/lỗi | `reportedDate` | `hdo.defect.view` | `hdo.*` | **E7** |
| `rpt.vw_WarrantyRequest` | 1/yêu cầu bảo hành | `requestedDate` | `hdo.warranty.view` | `hdo.*` | **E7** |
| `rpt.vw_Commission` | 1/khoản hoa hồng | `eligibleDate` | `agy.commission.view` | `agy.*` | E4 |
| `rpt.vw_GlLine` | 1/dòng bút toán | `postingDate` | `gl.ledger.view` | `gl.*` | E5 |
| `rpt.vw_ProjectCost` / `rpt.vw_ProjectBudget` | 1/dòng sổ chi phí / dòng ngân sách | `postingDate` / `versionDate` | `fin.projectcost.view` | `fin.*`, `bud.*` | E6 |
| `rpt.vw_InvestmentCase` / `rpt.vw_CashflowForecast` | 1/kịch bản / 1/kỳ dự báo | `scenarioDate` / `periodMonth` | `ivm.case.view` / `cf.forecast.view` | `ivm.*`, `cf.*` | E6 / E8 |

> Quyền `agy.*`, `gl.*`, `fin.*`, `ivm.*`, `cf.*` là khai báo trước; danh mục chi tiết được bổ sung vào `05 §7` khi thiết kế đợt tương ứng.

## 4. Danh mục chiều phân tích

| Mã chiều | Tên | Kiểu | Trường khóa / nhãn | Phân cấp | Ghi chú |
|---|---|---|---|---|---|
| `LEGAL_ENTITY` | Pháp nhân | ATTRIBUTE | `legalEntityId` / `legalEntityShortName` | Tập đoàn → pháp nhân | Luôn bị giới hạn bởi `LE_ctx` (05 §2) |
| `PROJECT` | Dự án | ATTRIBUTE | `projectId` / `projectCode – projectName` | Pháp nhân → dự án | |
| `PHASE` | Giai đoạn | ATTRIBUTE | `phaseId` / `phaseCode` | Dự án → phase | |
| `SUBDIVISION` | Phân khu | ATTRIBUTE | `subdivisionId` / `subdivisionCode` | Dự án → phân khu (cây) | Gộp theo nút lá; báo cáo cấp cha dùng `subdivisionRootCode` |
| `PROPERTY_TYPE` | Loại SP | ATTRIBUTE | `propertyTypeId` / `typeName`; nhóm `PropertyType.Category` | Category → loại | |
| `PRICE_AREA_BASIS` | Cơ sở diện tích tính giá | ATTRIBUTE | `priceAreaBasis` | – | **Bắt buộc** cho chỉ tiêu `VND_PER_M2`, `M2` |
| `SALES_STATUS` · `PAYMENT_STATUS` · `CONSTRUCTION_STATUS` · `HANDOVER_STATUS` · `LEGAL_STATUS` · `OCCUPANCY_STATUS` · `WARRANTY_STATUS` | 7 chiều trạng thái SP (10) | ATTRIBUTE | cột tương ứng trên `vw_Property`/`vw_PropertyDailyStatus` | – | Giá trị theo 10; chỉ dùng với nguồn SP |
| `SALES_CHANNEL` | Kênh bán | ATTRIBUTE | `salesChannel` (`DIRECT`, `AGENCY`) | – | |
| `AGENCY` | Đại lý | ATTRIBUTE | `agencyPartnerId` / `agencyName` | – | Người dùng đại lý chỉ thấy chính mình |
| `SALES_USER` | Nhân viên kinh doanh | ATTRIBUTE | `salesUserId` / `salesUserName` | Phòng ban → user | Dữ liệu hiệu suất cá nhân: cần `sal.kpi.view` |
| `SALES_TEAM` | Nhóm/phòng kinh doanh | ATTRIBUTE | `salesDepartmentId` | Cây phòng ban | Theo phòng ban của Sale **tại thời điểm sự kiện** |
| `CUSTOMER_SEGMENT` | Phân khúc khách | ATTRIBUTE | `customerSegment` (`crm.Customer.SegmentCode`), `customerType`, `isForeigner` | – | Không có chiều khách hàng cá nhân |
| `TIME_DATE` · `TIME_WEEK` · `TIME_MONTH` · `TIME_QUARTER` · `TIME_YEAR` | Thời gian | TIME | time key của nguồn | Năm → quý → tháng → tuần ISO → ngày | Theo **giờ VN**; năm dương lịch (năm tài chính ≠ dương lịch: chờ KTT) |
| `AGING_BUCKET` | Nhóm tuổi nợ | ATTRIBUTE | `agingBucket` trên `vw_Installment` | – | Mặc định `NOT_DUE, 0_30, 31_60, 61_90, 91_180, 181_365, GT_365` theo số ngày quá hạn sau ân hạn; ngưỡng là quy tắc `COL_AGING_BUCKETS` (**mã quy tắc mới**, KTT duyệt) |
| `INSTALLMENT_COMPONENT` | Thành phần đợt | ATTRIBUTE | `component` (`DEPOSIT, PRINCIPAL, MAINTENANCE_FEE, CERTIFICATE_FEE, LATE_INTEREST, OTHER`) | – | |
| `LEAD_SOURCE` | Nguồn lead | ATTRIBUTE | `sourceChannel` (`crm.Lead.SourceChannel`) | – | |
| `CAMPAIGN` | Chiến dịch | ATTRIBUTE | `campaignId` / `campaignName` | – | Nhãn từ `mkt.Campaign` – **E4**; trước E4 chỉ có id |
| `TRANSACTION_EVENT` | Loại sự kiện bán hàng | ATTRIBUTE | `eventType` | – | Chỉ `vw_TransactionEvent` |
| `CONTRACT_KIND` | Loại HĐ | ATTRIBUTE | `contractKind` | – | |
| `HANDOVER_TEAM` · `CONTRACTOR` · `DEFECT_CATEGORY` | Đội bàn giao, nhà thầu xử lý, nhóm lỗi | ATTRIBUTE | trên view `hdo` | – | **E7** |

## 4.1. Bảng chiều cho phép theo nguồn (chiều không có trong cột = không cho phép)

| Nguồn | LE | PRJ | PHASE | SUB | PTYPE | Trạng thái SP | CHANNEL | AGENCY | SALES_USER/TEAM | SEGMENT | TIME | AGING | COMPONENT | LEAD_SOURCE/CAMPAIGN |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| `vw_Property`, `vw_PropertyDailyStatus` | ✔ | ✔ | ✔ | ✔ | ✔ | ✔ | — | — | — | — | snapshot | — | — | — |
| `vw_TransactionEvent`, `vw_Transaction` | ✔ | ✔ | ✔ | ✔ | ✔ | — | ✔ | ✔ | ✔ | ✔ | ✔ | — | — | — |
| `vw_Contract` | ✔ | ✔ | ✔ | ✔ | ✔ | — | ✔ | ✔ | ✔ | ✔ | ✔ | — | — | — |
| `vw_Lead`, `vw_Opportunity`, `vw_Activity` | ✔ | ✔ | — | — | — | — | ✔ | ✔ | ✔ | — | ✔ | — | — | ✔ |
| `vw_Installment`, `vw_CollectionReceipt`, `vw_LateInterest` | ✔ | ✔ | ✔ | ✔ | ✔ | — | ✔ | ✔ | ✔ | ✔ | ✔ | ✔ (Installment) | ✔ | — |
| `vw_HandoverItem/Defect`, `vw_WarrantyRequest` (E7) | ✔ | ✔ | ✔ | ✔ | ✔ | ✔ | — | — | — | — | ✔ | ✔ (tuổi lỗi) | — | — + `HANDOVER_TEAM, CONTRACTOR, DEFECT_CATEGORY` |

## 5. Danh mục chỉ tiêu v1

Cột: **Loại** A=Actual, C=Confirmed, P=Plan, F=Forecast · **Add.** ADD/SEMI/NON · **Nhạy cảm** – = NONE, FC = FINANCIAL_CONFIDENTIAL,
PU = PRICING_UNRELEASED. Quyền = quyền nguồn (§3) trừ khi ghi khác; nhạy cảm FC thêm `rpt.sensitive.view`. Mọi chỉ tiêu `Status = DRAFT v1`.

### 5.1. Tồn kho / giỏ hàng (`INV_`) – chủ sở hữu: GĐ Kinh doanh

| Mã | Tên | Định nghĩa / công thức | Đơn vị | Nguồn · bộ lọc · time key | Loại | Add. | Nhạy cảm | BQ |
|---|---|---|---|---|---|---|---|---|
| `INV_UNITS_TOTAL` | Tổng số SP | COUNT SP chưa xóa | COUNT | `vw_Property` · – · AS_OF | A | SEMI | – | |
| `INV_UNITS_UNRELEASED` | SP chưa mở bán | COUNT `SalesStatus IN (NOT_RELEASED, READY_FOR_SALE)` | COUNT | `vw_Property` · AS_OF | A | SEMI | – | BQ-10 |
| `INV_UNITS_AVAILABLE` | SP đang mở bán còn trống | COUNT `SalesStatus = AVAILABLE` (**không** gồm LOCKED, chưa mở bán) | COUNT | `vw_Property` · AS_OF | A | SEMI | – | BA §5 (câu hỏi "+CHUA_MO_BAN?" được tách thành `INV_UNITS_UNRELEASED`) |
| `INV_UNITS_LOCKED` | SP bị khóa | COUNT `SalesStatus = LOCKED` | COUNT | `vw_Property` · AS_OF | A | SEMI | – | |
| `INV_UNITS_IN_PROCESS` | SP đang trong giao dịch chưa ký | COUNT `SalesStatus IN (HOLD, BOOKED, DEPOSITED)` | COUNT | `vw_Property` · AS_OF | A | SEMI | – | |
| `INV_UNITS_SOLD` | SP đã ký HĐ (lũy kế) | COUNT `SalesStatus IN (CONTRACT_SIGNED, LIQUIDATING)` | COUNT | `vw_Property` · AS_OF | C | SEMI | – | `LIQUIDATING` còn tính là đã bán đến khi `CANCELLED` – cần GĐKD xác nhận |
| `INV_LIST_VALUE_AVAILABLE` | Giá trị niêm yết hàng còn trống | SUM `ListPriceExVat` với `SalesStatus = AVAILABLE` (bảng giá ACTIVE) | VND | `vw_Property` · AS_OF | P | SEMI | FC | |
| `INV_AVG_LIST_PRICE_M2` | Giá niêm yết bình quân/m² | FORMULA `DIVIDE([INV_LIST_VALUE_AVAILABLE], [INV_AREA_AVAILABLE_M2])`; **bắt buộc** chiều `PRICE_AREA_BASIS` | VND_PER_M2 | – | P | NON | FC | BQ-14 |
| `INV_AREA_AVAILABLE_M2` | Diện tích tính giá còn trống | SUM `PriceAreaM2`, `SalesStatus = AVAILABLE`; bắt buộc `PRICE_AREA_BASIS` | M2 | `vw_Property` · AS_OF | A | SEMI | – | BQ-14 |
| `INV_UNITS_AVAILABLE_MONTH_START` | SP còn trống đầu tháng | COUNT `SalesStatus = AVAILABLE AND IsMonthStart = 1`; chỉ grain `TIME_MONTH` | COUNT | `vw_PropertyDailyStatus` · `snapshotDate` | A | SEMI | – | |
| `INV_UNITS_RELEASED_IN_PERIOD` | SP mở bán mới trong kỳ | SUM `UnitDelta` của sự kiện `SALES: READY_FOR_SALE→AVAILABLE` lần đầu | COUNT | `vw_PropertyStatusEvent` · `eventDate` | A | ADD | – | |
| `INV_MONTHS_OF_SUPPLY` | Số tháng tồn kho | FORMULA `DIVIDE([INV_UNITS_AVAILABLE], [SAL_UNITS_SOLD_3M_AVG])` | MONTHS | – | F | NON | – | Giả định tốc độ bán 3 tháng gần nhất |
| `INV_UNITS_BY_STATUS_DIM` | Số SP theo trạng thái đa chiều | COUNT SP; dùng **cùng** một trong 7 chiều trạng thái (vd `HANDOVER_STATUS`, `LEGAL_STATUS`) – tạo ma trận Sales × Payment × Handover | COUNT | `vw_Property` · AS_OF | A | SEMI | – | 10 |
| `INV_UNITS_PAYMENT_OVERDUE` | SP đã bán đang quá hạn thanh toán | COUNT `PaymentStatus = OVERDUE` | COUNT | `vw_Property` · AS_OF | A | SEMI | – | |
| `INV_UNITS_HANDOVER_READY` | SP sẵn sàng bàn giao về kỹ thuật | COUNT `ConstructionStatus = HANDOVER_READY` | COUNT | `vw_Property` · AS_OF | A | SEMI | – | 10 |

### 5.2. Bán hàng (`SAL_`) – chủ sở hữu: GĐ Kinh doanh (+ CFO với chỉ tiêu giá trị)

Chiều mặc định: `LEGAL_ENTITY, PROJECT, PHASE, SUBDIVISION, PROPERTY_TYPE, SALES_CHANNEL, AGENCY, SALES_USER, SALES_TEAM, CUSTOMER_SEGMENT, TIME_*`.

| Mã | Tên | Định nghĩa / công thức | Đơn vị | Nguồn · bộ lọc · time key | Loại | Add. | Nhạy cảm | BQ |
|---|---|---|---|---|---|---|---|---|
| `SAL_HOLDS_CREATED` | Lượt giữ chỗ | COUNT `eventType = HOLD_CREATED` | COUNT | `vw_TransactionEvent` · `eventDate` | A | ADD | – | BQ-12, BQ-36 |
| `SAL_DEPOSITS` | Số giao dịch đặt cọc | COUNT `eventType = DEPOSITED` (đã nhận đủ tiền cọc) | COUNT | `vw_TransactionEvent` | A | ADD | – | BQ-12 |
| `SAL_HOLD_TO_DEPOSIT_RATE` | Tỷ lệ giữ chỗ → cọc | FORMULA `PCT([SAL_DEPOSITS], [SAL_HOLDS_CREATED])` – tỷ lệ cùng kỳ, **không** theo cohort | PERCENT | – | A | NON | – | |
| `SAL_UNITS_SOLD` | Số SP bán (ký HĐ) | SUM `UnitDelta`, `eventType = CONTRACT_SIGNED` (HĐ bán chính) | COUNT | `vw_TransactionEvent` | C | ADD | – | BA §5 |
| `SAL_UNITS_SOLD_NET` | Số SP bán ròng | SUM `UnitDelta`, `eventType IN (CONTRACT_SIGNED, CONTRACT_TERMINATED, SWAPPED_OUT)` – đảo ghi ở **kỳ chấm dứt**, không sửa kỳ cũ | COUNT | `vw_TransactionEvent` | C | ADD | – | |
| `SAL_UNITS_SOLD_3M_AVG` | Bình quân SP bán 3 tháng | `SAL_UNITS_SOLD` của 3 tháng kết thúc ở tháng chọn / 3 – tính bởi bộ biên dịch (cửa sổ trượt, **mở rộng semantic** §7.3) | COUNT | – | A | NON | – | |
| `SAL_CONTRACT_VALUE` | **Doanh số ký** (trước VAT) | SUM `ValueExVatDelta`, `eventType = CONTRACT_SIGNED` – sau chiết khấu, không VAT, không phí bảo trì | VND | `vw_TransactionEvent` | C | ADD | – | BQ-13, BQ-27 |
| `SAL_CONTRACT_VALUE_INC_VAT` | Doanh số ký (gồm VAT) | như trên với `ValueIncVatDelta` (VAT theo `TAX_VAT` – giá đất được trừ) | VND | `vw_TransactionEvent` | C | ADD | – | BQ-20 |
| `SAL_CONTRACT_VALUE_NET` | Doanh số ký ròng | SUM `ValueExVatDelta`, `eventType IN (CONTRACT_SIGNED, CONTRACT_TERMINATED, SWAPPED_OUT)` | VND | `vw_TransactionEvent` | C | ADD | – | BA §5 ("trừ HĐ thanh lý?") |
| `SAL_LIST_VALUE_SOLD` | Giá niêm yết của SP đã ký | SUM `ListPriceExVat`, `eventType = CONTRACT_SIGNED` | VND | `vw_TransactionEvent` | C | ADD | FC | |
| `SAL_DISCOUNT_TOTAL` | Tổng chiết khấu | SUM `DiscountTotal` (báo giá được chấp nhận), `eventType = CONTRACT_SIGNED` | VND | `vw_TransactionEvent` | C | ADD | FC | BQ-15 |
| `SAL_DISCOUNT_RATE` | Tỷ lệ chiết khấu | FORMULA `PCT([SAL_DISCOUNT_TOTAL], [SAL_LIST_VALUE_SOLD])` | PERCENT | – | C | NON | FC | BQ-15 |
| `SAL_AVG_PRICE_M2` | Giá bán bình quân/m² | FORMULA `DIVIDE([SAL_CONTRACT_VALUE], [SAL_AREA_SOLD_M2])`; bắt buộc `PRICE_AREA_BASIS` | VND_PER_M2 | – | C | NON | – | BQ-14 |
| `SAL_AREA_SOLD_M2` | Diện tích tính giá đã ký | SUM `PriceAreaM2`, `eventType = CONTRACT_SIGNED` | M2 | `vw_TransactionEvent` | C | ADD | – | |
| `SAL_ABSORPTION` | Tốc độ hấp thụ (tháng) | FORMULA `PCT([SAL_UNITS_SOLD], [INV_UNITS_AVAILABLE_MONTH_START] + [INV_UNITS_RELEASED_IN_PERIOD])`; chỉ grain `TIME_MONTH` | PERCENT | – | C | NON | – | BA §5 (mẫu số "SP mở bán đầu kỳ" được làm rõ: + SP mở mới trong kỳ). **Phương án thay thế** chờ GĐKD: tử số = `SAL_DEPOSITS` |
| `SAL_CANCELLATIONS` | Số giao dịch hủy/chấm dứt | COUNT `eventType IN (CANCELLED, CONTRACT_TERMINATED)`; chiều phụ `fromStatus` để biết hủy ở giai đoạn nào | COUNT | `vw_TransactionEvent` | A | ADD | – | |
| `SAL_CANCEL_RATE` | Tỷ lệ hủy sau ký | FORMULA `PCT([SAL_CONTRACTS_TERMINATED], [SAL_UNITS_SOLD])` | PERCENT | – | A | NON | – | |
| `SAL_CONTRACTS_TERMINATED` | Số HĐ bán chấm dứt | COUNT `eventType = CONTRACT_TERMINATED` | COUNT | `vw_TransactionEvent` | A | ADD | – | |
| `SAL_CYCLE_DAYS` | Chu kỳ bán bình quân | AVG `HoursHoldToSign / 24` của giao dịch ký trong kỳ | DAYS | `vw_Transaction` · `contractSignedDate`* | A | NON | – | *nguồn cần time key ngày ký → đặt ở `vw_TransactionEvent` cột `HoursHoldToSign` trên dòng CONTRACT_SIGNED |
| `SAL_TARGET_VALUE` | Chỉ tiêu doanh số | SUM `TargetValue` | VND | `vw_SalesTarget` · `periodMonth` | P | ADD | FC | |
| `SAL_TARGET_UNITS` | Chỉ tiêu số SP | SUM `TargetUnits` | COUNT | `vw_SalesTarget` | P | ADD | FC | |
| `SAL_TARGET_ACHIEVEMENT` | Tỷ lệ đạt chỉ tiêu doanh số | FORMULA `PCT([SAL_CONTRACT_VALUE], [SAL_TARGET_VALUE])` | PERCENT | – | C | NON | FC | Chiều chỉ những chiều có ở cả hai nguồn: `PROJECT, SALES_USER/AGENCY (OwnerType), TIME_MONTH+` |

### 5.3. CRM (`CRM_`) – chủ sở hữu: GĐ Kinh doanh + Marketing

| Mã | Tên | Định nghĩa / công thức | Đơn vị | Nguồn · time key | Loại | Add. | BQ |
|---|---|---|---|---|---|---|---|
| `CRM_LEADS_NEW` | Lead mới | COUNT lead `Status ≠ DUPLICATE` | COUNT | `vw_Lead` · `createdDate` | A | ADD | |
| `CRM_LEADS_DUPLICATE` | Lead trùng | COUNT `Status = DUPLICATE` | COUNT | `vw_Lead` · `createdDate` | A | ADD | BQ-30 |
| `CRM_LEAD_DUPLICATE_RATE` | Tỷ lệ lead trùng | FORMULA `PCT([CRM_LEADS_DUPLICATE], [CRM_LEADS_NEW] + [CRM_LEADS_DUPLICATE])` | PERCENT | – | A | NON | |
| `CRM_LEADS_CONVERTED` | Lead chuyển đổi (cohort) | COUNT `Status = CONVERTED` của lead **tạo** trong kỳ | COUNT | `vw_Lead` · `createdDate` | A | ADD | |
| `CRM_LEAD_CONVERSION_RATE` | Tỷ lệ chuyển đổi lead (cohort tháng tạo) | FORMULA `PCT([CRM_LEADS_CONVERTED], [CRM_LEADS_NEW])` – số của cohort cũ còn tăng khi lead chuyển đổi muộn | PERCENT | – | A | NON | |
| `CRM_LEAD_RESPONSE_HOURS` | Thời gian phản hồi lead | AVG giờ từ `CreatedAt` tới `FirstContactAt` (hoạt động CALL/ZALO/SMS/MEETING đầu tiên); lead chưa liên hệ không tính (đếm riêng) | HOURS | `vw_Lead` · `createdDate` | A | NON | |
| `CRM_LEADS_UNCONTACTED` | Lead chưa liên hệ | COUNT `FirstContactAt IS NULL AND Status IN (NEW)` | COUNT | `vw_Lead` · AS_OF | A | SEMI | |
| `CRM_SITE_VISITS` | Lượt tham quan dự án | COUNT `ActivityType = SITE_VISIT` đã làm | COUNT | `vw_Activity` · `doneDate` | A | ADD | |
| `CRM_OPPORTUNITIES_OPEN` | Cơ hội đang mở | COUNT `Stage NOT IN (WON, LOST)` | COUNT | `vw_Opportunity` · AS_OF | A | SEMI | |
| `CRM_PIPELINE_VALUE` | Giá trị pipeline | SUM `ExpectedValue` cơ hội đang mở (do Sale ước tính) | VND | `vw_Opportunity` · AS_OF | **F** | SEMI | |
| `CRM_WIN_RATE` | Tỷ lệ thắng | FORMULA `PCT([CRM_OPP_WON], [CRM_OPP_WON] + [CRM_OPP_LOST])` theo ngày đóng | PERCENT | `vw_Opportunity` (cần `closedDate` làm time key của biến thể đóng) | A | NON | |

### 5.4. Hợp đồng (`CTR_`) – chủ sở hữu: Pháp chế + GĐ Kinh doanh

| Mã | Tên | Định nghĩa / công thức | Đơn vị | Nguồn · time key | Loại | Add. | BQ |
|---|---|---|---|---|---|---|---|
| `CTR_SIGNED_COUNT` | Số HĐ ký theo loại | COUNT `SignedDate NOT NULL`; chiều `CONTRACT_KIND` (gồm thỏa thuận đặt cọc, phụ lục) | COUNT | `vw_Contract` · `signedDate` | C | ADD | BQ-13 |
| `CTR_PENDING_SIGN_COUNT` | HĐ chờ ký | COUNT `Status IN (APPROVED, SENT_FOR_SIGNING)` | COUNT | `vw_Contract` · AS_OF | A | SEMI | |
| `CTR_PENDING_SIGN_VALUE` | Giá trị HĐ chờ ký | SUM `ContractValueExVat` cùng bộ lọc | VND | `vw_Contract` · AS_OF | C | SEMI | |
| `CTR_DEPOSIT_SIGN_OVERDUE` | Cọc quá hạn ký HĐ | COUNT giao dịch `Status = DEPOSITED` và `DepositSignContractBy < TodayVn` | COUNT | `vw_Transaction` · AS_OF | A | SEMI | BQ-17 |
| `CTR_DAYS_DEPOSIT_TO_SIGN` | Số ngày từ cọc đến ký | AVG ngày từ sự kiện DEPOSITED tới CONTRACT_SIGNED của HĐ ký trong kỳ | DAYS | `vw_TransactionEvent` (cột `DaysFromDeposit` trên dòng CONTRACT_SIGNED) | A | NON | |
| `CTR_CHECK_FAIL_RATE` | Tỷ lệ HĐ có kiểm tra FAIL khi trình | PCT HĐ có ≥1 `ContractCheck.Result = FAIL` ở lần kiểm tra đầu / HĐ được kiểm tra | PERCENT | `vw_Contract` (cột `FirstCheckFailed`) · `createdDate` | A | NON | |

### 5.5. Thu tiền & công nợ (`COL_`) – chủ sở hữu: Kế toán trưởng (+ CFO)

Chiều mặc định: `LEGAL_ENTITY, PROJECT, PHASE, SUBDIVISION, PROPERTY_TYPE, SALES_CHANNEL, AGENCY, CUSTOMER_SEGMENT, INSTALLMENT_COMPONENT, TIME_*`.

| Mã | Tên | Định nghĩa / công thức | Đơn vị | Nguồn · bộ lọc · time key | Loại | Add. | BQ |
|---|---|---|---|---|---|---|---|
| `COL_CASH_IN` | **Tiền thực thu** (theo HĐ) | SUM `Amount` phân bổ (gồm dòng đảo âm), `Component IN (DEPOSIT, PRINCIPAL)` – không gồm phí bảo trì, lệ phí GCN, thu hộ, lãi chậm trả | VND | `vw_CollectionReceipt` · `receiptDate` | A | ADD | BQ-21, BQ-27 |
| `COL_CASH_IN_TOTAL` | Tổng tiền đã thu & phân bổ | SUM `Amount`, mọi `Component` | VND | `vw_CollectionReceipt` · `receiptDate` | A | ADD | |
| `COL_MAINTENANCE_FEE_COLLECTED` | Phí bảo trì đã thu (thu hộ) | SUM `Amount`, `Component = MAINTENANCE_FEE` | VND | `vw_CollectionReceipt` | A | ADD | BQ-21 |
| `COL_LATE_INTEREST_COLLECTED` | Lãi chậm trả đã thu | SUM `Amount`, `Component = LATE_INTEREST` | VND | `vw_CollectionReceipt` | A | ADD | BQ-18 |
| `COL_RECEIPTS_UNALLOCATED` | Tiền đã nhận chưa phân bổ | SUM `Amount − AllocatedAmount` phiếu thu đã ghi sổ (gồm tiền treo) | VND | `vw_Receipt` · AS_OF | A | SEMI | |
| `COL_REFUNDED` | Tiền đã hoàn khách | SUM khoản hoàn hoàn tất | VND | `vw_Refund` · `refundDate` | A | ADD | |
| `COL_SCHEDULED_DUE` | Phải thu theo lịch trong kỳ | SUM `AmountDue` đợt có `DueDate` trong kỳ (đợt theo mốc chưa có `DueDate` dùng biến thể `_PLANNED` theo `PlannedDueDate`) | VND | `vw_Installment` · `dueDate` | **P** | ADD | BQ-19 |
| `COL_SCHEDULED_DUE_PLANNED` | Phải thu dự kiến theo mốc kế hoạch | SUM `AmountDue`, `DueDate IS NULL`, theo `PlannedDueDate` | VND | `vw_Installment` (time key phụ → view con `vw_InstallmentPlanned`) | **F** | ADD | BQ-19 |
| `COL_DUE` | Phải thu đến hạn (dư nợ) | SUM `OutstandingAmount`, `DueDate ≤ TodayVn`, `Status IN (DUE, PARTIALLY_PAID, OVERDUE)` | VND | `vw_Installment` · AS_OF | A | SEMI | BA §5 |
| `COL_OVERDUE` | Nợ quá hạn | SUM `OutstandingAmount`, `OverdueDays > 0` (sau `GraceDays`); chiều `AGING_BUCKET` | VND | `vw_Installment` · AS_OF | A | SEMI | BQ-18 |
| `COL_OVERDUE_RATIO` | Tỷ lệ quá hạn | FORMULA `PCT([COL_OVERDUE], [COL_DUE])` | PERCENT | – | A | NON | |
| `COL_OUTSTANDING_SCHEDULE` | Dư nợ còn lại theo HĐ (chưa đến hạn + đến hạn) | SUM `OutstandingAmount` của lịch hiện hành, giao dịch còn hiệu lực | VND | `vw_Installment` · AS_OF | C | SEMI | |
| `COL_RATE` | Tỷ lệ thu đúng hạn | FORMULA `PCT([COL_PAID_ON_TIME], [COL_SCHEDULED_DUE])` – đợt có hạn trong kỳ | PERCENT | – | A | NON | BA §5 |
| `COL_PAID_ON_TIME` | Số đã thu đúng hạn | SUM `PaidOnTimeAmount` của đợt có hạn trong kỳ | VND | `vw_Installment` · `dueDate` | A | ADD | |
| `COL_PCT_OF_CONTRACT` | Tỷ lệ đã thu trên giá trị HĐ | FORMULA `PCT([COL_CASH_IN_CUM], [CTR_ACTIVE_CONTRACT_VALUE])` – lũy kế tới ngày; tham chiếu cho kiểm soát trần thu (không thay kiểm tra `COL_PAYMENT_CAPS`) | PERCENT | – | A | NON | BQ-16, BQ-17 |
| `COL_LATE_INTEREST_ACCRUED` | Lãi chậm trả đã tính | SUM `Amount`, `Status IN (ACCRUED, BILLED, PAID)` | VND | `vw_LateInterest` · `toDate` | A | ADD | BQ-18 |
| `COL_WAIVED` | Số đã miễn giảm | SUM `AmountWaived` + lãi miễn giảm được duyệt | VND | `vw_LateInterest`/`vw_Installment` · ngày duyệt | A | ADD | BQ-18 |
| `COL_EXPECTED_INFLOW` | Dòng tiền thu dự báo | Lịch phải thu điều chỉnh theo xác suất trễ hạn (mô hình rủi ro) | VND | `vw_CashflowForecast` | F | ADD | **E8**, `NOT_SOURCEABLE` |

`COL_CASH_IN_CUM` và `CTR_ACTIVE_CONTRACT_VALUE` là BASE phụ trợ (ẩn khỏi danh mục người dùng, `IsHelper`): lũy kế phân bổ thành phần
DEPOSIT+PRINCIPAL đến ngày; tổng `ContractValueExVat` HĐ bán chính `SIGNED`.

### 5.6. Bàn giao & bảo hành (`HDO_`) – **E7**, chủ sở hữu: Trưởng bộ phận bàn giao (+ GĐ Dự án)

Nguồn `rpt.vw_HandoverItem`, `rpt.vw_HandoverDefect`, `rpt.vw_WarrantyRequest` (§3.2) – `Status = NOT_SOURCEABLE` tới E7; tên trường theo
`10-PROPERTY-LIFECYCLE-HANDOVER.md`, cột dưới đây là tên logic.

| Mã | Tên | Định nghĩa / công thức | Đơn vị | Nguồn · time key | Loại | Add. |
|---|---|---|---|---|---|---|
| `HDO_UNITS_DUE` | SP đến hạn bàn giao | COUNT SP trong kế hoạch có hạn bàn giao theo HĐ/kế hoạch trong kỳ | COUNT | `vw_HandoverItem` · `plannedDate` | P | ADD |
| `HDO_ELIGIBLE` | SP đủ điều kiện bàn giao | COUNT có `hdo.EligibilityCheck` `CONFIRMED`, PASS (4 nhóm hợp đồng, tài chính, kỹ thuật, hồ sơ – doc 10 §8.2) | COUNT | `vw_HandoverItem` · AS_OF | A | SEMI |
| `HDO_NOT_ELIGIBLE` | SP chưa đủ điều kiện | COUNT đến hạn nhưng chưa đủ điều kiện; chiều phụ `blockingGroup` (CONTRACT/FINANCIAL/TECHNICAL/DOCUMENT) | COUNT | `vw_HandoverItem` · AS_OF | A | SEMI |
| `HDO_HANDED_OVER` | SP đã bàn giao | COUNT `HandoverStatus IN (HANDED_OVER, HANDED_OVER_WITH_DEFECTS)` theo ngày bàn giao | COUNT | `vw_HandoverItem` · `handedOverDate`* | A | ADD |
| `HDO_HANDOVER_RATE` | Tỷ lệ bàn giao | FORMULA `PCT([HDO_HANDED_OVER_OF_DUE], [HDO_UNITS_DUE])` theo dự án/phân khu (cohort hạn bàn giao) | PERCENT | – | A | NON |
| `HDO_REFUSED` | Lượt khách từ chối nhận | COUNT `HandoverStatus = REFUSED` | COUNT | `vw_HandoverItem` | A | ADD |
| `HDO_OPEN_DEFECTS` | Lỗi đang mở | COUNT lỗi chưa đóng (chưa verify) | COUNT | `vw_HandoverDefect` · AS_OF | A | SEMI |
| `HDO_DEFECT_AGING` | Tuổi lỗi bình quân | AVG ngày từ ghi nhận tới hôm nay (lỗi mở) hoặc tới ngày verify (lỗi đóng); chiều `AGING_BUCKET` (ngưỡng riêng `HDO_DEFECT_AGING_BUCKETS`) | DAYS | `vw_HandoverDefect` | A | NON |
| `HDO_WARRANTY_OPEN` | Yêu cầu bảo hành đang mở | COUNT yêu cầu chưa đóng | COUNT | `vw_WarrantyRequest` · AS_OF | A | SEMI |
| `HDO_TEAM_THROUGHPUT` | Năng suất đội bàn giao | COUNT bàn giao hoàn tất / đội / tuần; chiều `HANDOVER_TEAM` | COUNT | `vw_HandoverItem` · `handedOverDate` | A | ADD |
| `HDO_CONTRACTOR_OPEN_DEFECTS` | Lỗi mở theo nhà thầu | `HDO_OPEN_DEFECTS` với chiều bắt buộc `CONTRACTOR`; nhà thầu (VENDOR) chỉ thấy của mình | COUNT | `vw_HandoverDefect` · AS_OF | A | SEMI |
| `HDO_REPAIR_COST` | Chi phí sửa chữa | SUM chi phí sửa ghi nhận trên lỗi/bảo hành (do CĐT chịu hoặc trừ nhà thầu – chiều `costBearer`) | VND | `vw_HandoverDefect` + `vw_WarrantyRequest` · ngày ghi nhận | A | ADD |
| `HDO_NOT_HANDED_OVER` | SP đến hạn chưa bàn giao | `HDO_UNITS_DUE` − `HDO_HANDED_OVER_OF_DUE` (cùng cohort) | COUNT | – | A | NON |
| `HDO_HANDED_OVER_OF_DUE` | SP đã bàn giao trong cohort đến hạn | COUNT SP thuộc cohort `HDO_UNITS_DUE` đã `HANDED_OVER/HANDED_OVER_WITH_DEFECTS` | COUNT | `vw_HandoverItem` | A | ADD |
| `HDO_PLANNED` | SP kế hoạch bàn giao | COUNT item theo ngày dự kiến – chiều `PLAN_BASELINE` (GỐC/HIỆN HÀNH) | COUNT | `vw_HandoverItem` · `plannedDate` | P | ADD |
| `HDO_WITH_OPEN_DEFECTS` | SP có tồn tại cần khắc phục | COUNT DISTINCT SP có ≥1 lỗi mở | COUNT | `vw_HandoverDefect` · AS_OF | A | SEMI |
| `HDO_TEAM_FIRST_PASS_RATE` | Tỷ lệ bàn giao lần đầu thành công | PCT(item hoàn tất không qua REFUSED/POSTPONED, item hoàn tất) theo đội | PERCENT | `vw_HandoverEvent` | A | NON |

\* `vw_HandoverItem` có hai ngày; theo nguyên tắc §1.4 tách biến thể sự kiện `vw_HandoverEvent` khi thiết kế E7 (ghi nhận để 10 cân nhắc).
Quyền: nguồn `hdo.dashboard.view` / `hdo.defect.view` / `hdo.warranty.view`; `HDO_REPAIR_COST` là FC.

### 5.7. Tài chính, dự án, đầu tư, đại lý – khai báo trước (`NOT_SOURCEABLE`)

| Mã | Tên | Định nghĩa sơ bộ (chờ xác nhận) | Đơn vị | Nguồn dự kiến | Loại | Đợt | Chủ sở hữu | BQ |
|---|---|---|---|---|---|---|---|---|
| `FIN_REV_RECOGNIZED` | **Doanh thu kế toán** | Σ phát sinh Có 511x (trừ giảm trừ doanh thu) theo GL, theo pháp nhân; BĐS: ghi nhận khi bàn giao | VND | `vw_GlLine` | A | E5 | KTT | BQ-27 |
| `FIN_COGS` | Giá vốn | Σ phát sinh Nợ 632 | VND | `vw_GlLine` | A | E5 | KTT | BQ-26 |
| `FIN_GROSS_PROFIT` | Lợi nhuận gộp | FORMULA `[FIN_REV_RECOGNIZED] - [FIN_COGS]` | VND | – | A | E5 | CFO | |
| `FIN_GROSS_MARGIN` | Biên lợi nhuận gộp | FORMULA `PCT([FIN_GROSS_PROFIT], [FIN_REV_RECOGNIZED])` | PERCENT | – | A | E5 | CFO | |
| `FIN_CUSTOMER_ADVANCES` | Khách hàng trả trước (số dư) | Số dư Có TK phải thu khách hàng/doanh thu chưa thực hiện theo chính sách | VND | `vw_GlLine` | A | E5 | KTT | BQ-27 |
| `PRJ_TMDT` | Tổng mức đầu tư | Tổng ngân sách phiên bản hiện hành đã duyệt | VND | `vw_ProjectBudget` | P | E6 | CFO + GĐ Dự án | BQ-22 |
| `PRJ_COST_ACTUAL` | Chi phí đầu tư thực tế | Σ sổ chi phí `INCURRED` | VND | `vw_ProjectCost` | A | E6 | GĐ Dự án | BQ-22, BQ-23 |
| `PRJ_COST_COMMITTED` | Chi phí cam kết | Σ HĐ/PO đã duyệt chưa phát sinh | VND | `vw_ProjectCost` | C | E6 | GĐ Dự án | |
| `PRJ_COST_VARIANCE` | Chênh lệch ngân sách | FORMULA `[PRJ_COST_ACTUAL] + [PRJ_COST_COMMITTED_REMAINING] - [PRJ_TMDT]` | VND | – | F | E6 | GĐ Dự án | |
| `PRJ_EXPECTED_PROFIT` | Lợi nhuận dự kiến dự án | `SAL_CONTRACT_VALUE_NET` lũy kế + `INV_LIST_VALUE_AVAILABLE` + giá trị dự kiến SP chưa mở bán − TMĐT dự báo | VND | đa nguồn | F | E6 | CFO | |
| `IVM_IRR` / `IVM_NPV` | IRR / NPV dự án | Engine tài chính trên dòng tiền kế hoạch/dự báo của kịch bản được chọn | PERCENT / VND | `vw_InvestmentCase` | F | E6 | CFO | (BA dùng mã `INV_IRR/INV_NPV` – đổi tên, §9) |
| `CF_PEAK_FUNDING` | Đỉnh vốn | Min lũy kế dòng tiền ròng kế hoạch | VND | `vw_CashflowForecast` | F | E8 | CFO | |
| `AGY_COMMISSION_PAYABLE` | Hoa hồng phải trả | Σ hoa hồng đủ điều kiện − đã chi | VND | `vw_Commission` | C | E4 | GĐKD + KTT | BQ-33 |
| `MKT_COST_PER_LEAD` | Chi phí/lead | FORMULA chi phí chiến dịch / `CRM_LEADS_NEW`; chiều `CAMPAIGN` | VND | `mkt` | A | E4 | Marketing | |

Mọi chỉ tiêu nhóm này có `Sensitivity = FINANCIAL_CONFIDENTIAL` trừ `MKT_COST_PER_LEAD`.

## 6. Quy tắc mơ hồ cho AI & người dùng

| `SynonymGroup` | Cụm từ kích hoạt (VI, không dấu cũng khớp) | Ứng viên (luôn hiển thị kèm nhãn loại số) |
|---|---|---|
| `DOANH_THU` | "doanh thu", "revenue", "thu được bao nhiêu" (khi không rõ tiền/HĐ) | `SAL_CONTRACT_VALUE` (Confirmed) · `COL_CASH_IN` (Actual) · `FIN_REV_RECOGNIZED` (Actual, E5) |
| `DOANH_SO` | "doanh số" | `SAL_CONTRACT_VALUE` (mặc định) – **hỏi lại** nếu câu có "căn"/"sản phẩm" (→ `SAL_UNITS_SOLD`) |
| `BAN_DUOC` | "bán được", "chốt được" | `SAL_DEPOSITS` · `SAL_UNITS_SOLD` (ký HĐ) |
| `TON_KHO` | "tồn kho", "còn hàng", "giỏ hàng còn" | `INV_UNITS_AVAILABLE` · `INV_UNITS_UNRELEASED` · `INV_UNITS_LOCKED` |
| `CONG_NO` | "công nợ", "nợ", "phải thu" | `COL_DUE` · `COL_OVERDUE` · `COL_OUTSTANDING_SCHEDULE` |
| `LOI_NHUAN` | "lợi nhuận", "lãi" (không phải "lãi chậm trả") | `FIN_GROSS_PROFIT` (E5) · `PRJ_EXPECTED_PROFIT` (F, E6) |
| `BAN_GIAO` | "bàn giao được", "đã giao nhà" | `HDO_HANDED_OVER` · `HDO_HANDOVER_RATE` (E7) |

Quy tắc bắt buộc (Metric Resolver, AI_ARCHITECTURE §3.5; eval "Metric disambiguation" 100%):
1. Cụm từ thuộc một `SynonymGroup` có > 1 ứng viên và câu hỏi không có từ khóa phân định ("ký", "HĐ", "tiền về", "đã thu", "kế toán",
   "hạch toán", "ghi nhận") ⇒ **không tự chọn**. Theo cấu hình tenant `ai.metric.ambiguity_mode`: `ASK` (hỏi lại, đưa danh sách lựa chọn) hoặc
   `PRESENT_ALL` (mặc định đề xuất: trả **cả** các ứng viên có nguồn, mỗi dòng: tên, giá trị, nhãn loại số, cơ sở VAT, định nghĩa một câu).
2. Không bao giờ cộng, trừ, so sánh tỷ lệ giữa các lớp doanh thu trừ khi chỉ tiêu FORMULA đã ký duyệt tồn tại (vd `COL_PCT_OF_CONTRACT`).
3. Ứng viên `NOT_SOURCEABLE` được nêu tên với câu "chưa có nguồn số liệu (dự kiến đợt E5)" – không thay bằng chỉ tiêu khác.
4. Chỉ tiêu `DRAFT`/`PENDING_SIGNOFF` được dùng nhưng câu trả lời ghi "định nghĩa chưa ký duyệt"; sau go-live chỉ `ACTIVE` được dùng trong
   dashboard điều hành (cấu hình).
5. Mọi con số trong câu trả lời phải đối chiếu được với kết quả semantic query (Guardrail-Out) và có `QueryLogId`.
6. Người dùng không có quyền nguồn của một ứng viên ⇒ ứng viên đó được nêu "không có quyền xem" (không lộ giá trị), các ứng viên khác vẫn trả.

## 7. Ánh xạ vào Semantic Layer (ConBase `rpt.Measure` / `rpt.MeasureVersion`)

### 7.1. Mở rộng bảng `rpt.Measure` (đề xuất migration LandBase)

| Cột mới / thay đổi | Kiểu | Ghi chú |
|---|---|---|
| `Unit` CHECK | thêm `AREA_M2`, `MONEY_PER_M2`, `MONTHS`, `HOURS` | ConBase chỉ có `MONEY, PERCENT, COUNT, NUMBER, DAYS`; `VND` ↔ `MONEY` + `CurrencyCode` của nguồn |
| `ValueType` | enum(`ACTUAL`,`CONFIRMED`,`PLAN`,`FORECAST`) NOT NULL | Hiển thị nhãn |
| `Additivity` | enum(`ADDITIVE`,`SEMI_ADDITIVE`,`NON_ADDITIVE`) | Compiler chặn gộp sai theo thời gian |
| `TimeKeyFieldId` | bigint NULL > `rpt.DataSourceField` | NULL = `AS_OF` |
| `AllowedTimeGrains` | str50 NULL | vd `MONTH` cho `SAL_ABSORPTION` |
| `RequiredDimensions` / `DeniedDimensions` | str200 NULL | vd `PRICE_AREA_BASIS` bắt buộc |
| `Sensitivity` | enum(`NONE`,`FINANCIAL_CONFIDENTIAL`,`PRICING_UNRELEASED`) | Ngoài `IsSensitive` của trường |
| `SynonymGroup` | code NULL | §6 |
| `OwnerRole` | code NULL | ngoài `OwnerUserId` |
| `AvailableFromWave` | str5 | `E1`…`E9` |
| `IsHelper` | bit = 0 | Ẩn khỏi danh mục người dùng/AI |
| `Status` CHECK | `DRAFT, PENDING_SIGNOFF, ACTIVE, RETIRED, NOT_SOURCEABLE` | ConBase: `ACTIVE, RETIRED` |
| `SignedOffBy`, `SignedOffAt` | id?, dt? | Người ký phiên bản hiện hành (`rpt.metric.approve`); CHECK `SignedOffBy <> UpdatedBy` (người sửa ≠ người ký) |

Chỉ tiêu hệ thống: `IsSystem = 1, TenantId = NULL` (seed từ YAML); tenant có thể **thêm** chỉ tiêu riêng nhưng không sửa định nghĩa hệ thống
(sửa = tạo chỉ tiêu tenant mã khác, vd `T_` tiền tố). Mỗi thay đổi tăng `Version` và ghi `rpt.MeasureVersion.DefinitionJson` (snapshot toàn bộ
thuộc tính §2); `rpt.QueryLog` lưu cặp (mã, phiên bản) cho lineage.

### 7.2. Ví dụ BASE và FORMULA

```sql
-- PHÁC THẢO seed (generator sinh từ YAML): BASE
-- SAL_CONTRACT_VALUE
Kind = N'BASE', DataSource = N'TRANSACTION_EVENT' (rpt.vw_TransactionEvent), Field = N'valueExVatDelta', Aggregate = N'SUM',
FilterJson = N'[{"field":"eventType","op":"EQ","value":"CONTRACT_SIGNED"}]',
Unit = N'MONEY', DecimalPlaces = 0, NullRule = N'ZERO', ValueType = N'CONFIRMED', Additivity = N'ADDITIVE',
TimeKeyField = N'eventDate', SynonymGroup = N'DOANH_THU', Status = N'DRAFT'

-- COL_CASH_IN
Kind = N'BASE', DataSource = N'COLLECTION_RECEIPT', Field = N'amount', Aggregate = N'SUM',
FilterJson = N'[{"field":"component","op":"IN","values":["DEPOSIT","PRINCIPAL"]}]',
Unit = N'MONEY', ValueType = N'ACTUAL', Additivity = N'ADDITIVE', TimeKeyField = N'receiptDate', SynonymGroup = N'DOANH_THU'

-- COL_OVERDUE (semi-additive, AS_OF)
Kind = N'BASE', DataSource = N'INSTALLMENT', Field = N'outstandingAmount', Aggregate = N'SUM',
FilterJson = N'[{"field":"overdueDays","op":"GT","value":"0"},{"field":"transactionActive","op":"EQ","value":"true"}]',
Unit = N'MONEY', ValueType = N'ACTUAL', Additivity = N'SEMI_ADDITIVE', TimeKeyField = NULL

-- INV_UNITS_AVAILABLE
Kind = N'BASE', DataSource = N'PROPERTY', Field = NULL, Aggregate = N'COUNT',
FilterJson = N'[{"field":"salesStatus","op":"EQ","value":"AVAILABLE"}]', Unit = N'COUNT', ValueType = N'ACTUAL', Additivity = N'SEMI_ADDITIVE'
```

```sql
-- FORMULA (Expression dùng ngữ pháp Formula.cs; tham chiếu [CODE], hàm PCT/DIVIDE an toàn chia 0)
SAL_DISCOUNT_RATE      : Expression = N'PCT([SAL_DISCOUNT_TOTAL], [SAL_LIST_VALUE_SOLD])',                Unit = N'PERCENT', NullRule = N'NULL'
SAL_ABSORPTION         : Expression = N'PCT([SAL_UNITS_SOLD], [INV_UNITS_AVAILABLE_MONTH_START] + [INV_UNITS_RELEASED_IN_PERIOD])',
                         AllowedTimeGrains = N'MONTH'
COL_RATE               : Expression = N'PCT([COL_PAID_ON_TIME], [COL_SCHEDULED_DUE])'
COL_OVERDUE_RATIO      : Expression = N'PCT([COL_OVERDUE], [COL_DUE])'
SAL_AVG_PRICE_M2       : Expression = N'DIVIDE([SAL_CONTRACT_VALUE], [SAL_AREA_SOLD_M2])',  RequiredDimensions = N'PRICE_AREA_BASIS'
FIN_GROSS_MARGIN (E5)  : Expression = N'PCT([FIN_REV_RECOGNIZED] - [FIN_COGS], [FIN_REV_RECOGNIZED])'
```

`rpt.MeasureVersion.DefinitionJson` (ví dụ phiên bản 1 của `SAL_CONTRACT_VALUE`):

```json
{ "code": "SAL_CONTRACT_VALUE", "version": 1, "kind": "BASE", "source": "TRANSACTION_EVENT", "field": "valueExVatDelta", "aggregate": "SUM",
  "filters": [{ "field": "eventType", "op": "EQ", "value": "CONTRACT_SIGNED" }], "unit": "MONEY", "valueType": "CONFIRMED",
  "additivity": "ADDITIVE", "timeKey": "eventDate", "vatBasis": "EX_VAT_AFTER_DISCOUNT_EXCL_MAINTENANCE", "status": "DRAFT",
  "signedOffBy": null, "changeNote": "Khởi tạo từ 07 v1" }
```

### 7.3. Ràng buộc compiler cần bổ sung (mở rộng `SemanticQuery.cs`)

1. FORMULA tham chiếu các BASE từ **nguồn khác nhau** (vd `SAL_TARGET_ACHIEVEMENT`): chỉ cho chiều có binding ở mọi nguồn (ConBase đã gộp ở
   cùng độ chi tiết – giữ nguyên) và báo lỗi rõ khi người dùng chọn chiều chỉ có ở một nguồn.
2. `SEMI_ADDITIVE` + chiều thời gian ⇒ chỉ cho phép khi nguồn là snapshot (`vw_PropertyDailyStatus`) với grain khớp `AllowedTimeGrains`.
3. Cửa sổ trượt (`SAL_UNITS_SOLD_3M_AVG`) – chức năng mới `ROLLING_AVG(measure, n, grain)` trong compiler (không trong `Formula.cs` vì cần
   truy vấn nhiều kỳ). Đến khi có: chỉ tiêu ở trạng thái `NOT_SOURCEABLE`.
4. Phạm vi: compiler áp predicate Scope Resolver của nguồn (`05 §4.5`) **trước** khi gộp; người không có `rpt.sensitive.view` không chạy
   được chỉ tiêu `Sensitivity ≠ NONE` (trả "không có quyền", không trả 0).

## 8. Ký duyệt

| Nhóm chỉ tiêu | Mã | Người lập định nghĩa | Người ký (bắt buộc) | Tham vấn | BQ phải trả lời trước | Trạng thái | Ngày ký |
|---|---|---|---|---|---|---|---|
| Tồn kho | `INV_*` | BA + Sale Admin | **GĐ Kinh doanh** | CFO (`INV_LIST_VALUE_*`) | BQ-10, BQ-14 | DRAFT | |
| Bán hàng – số lượng, phễu | `SAL_HOLDS_*, SAL_DEPOSITS, SAL_UNITS_*, SAL_ABSORPTION, SAL_CANCEL*, SAL_CYCLE_DAYS` | BA | **GĐ Kinh doanh** | – | BQ-12, BQ-36 | DRAFT | |
| Bán hàng – giá trị | `SAL_CONTRACT_VALUE*, SAL_DISCOUNT_*, SAL_AVG_PRICE_M2, SAL_TARGET_*` | BA | **GĐ Kinh doanh + CFO** | KTT (cơ sở VAT) | BQ-13, BQ-15, BQ-20, BQ-27 | DRAFT | |
| CRM | `CRM_*` | BA + Marketing | **GĐ Kinh doanh** | Marketing | BQ-30 | DRAFT | |
| Hợp đồng | `CTR_*` | BA | **Pháp chế + GĐ Kinh doanh** | – | BQ-13, BQ-17 | DRAFT | |
| Thu tiền & công nợ | `COL_*` | BA + Kế toán | **Kế toán trưởng + CFO** | Pháp chế (`COL_PCT_OF_CONTRACT`, trần thu) | BQ-16…BQ-19, BQ-21, BQ-27; quy tắc `COL_AGING_BUCKETS` | DRAFT | |
| Bàn giao & bảo hành (E7) | `HDO_*` | BA + Trưởng bộ phận bàn giao | **Trưởng bộ phận bàn giao + GĐ Dự án** | KTT (`HDO_REPAIR_COST`), CSKH | theo 10 | DRAFT | |
| Tài chính (E5) | `FIN_*` | KTT | **Kế toán trưởng + CFO** | Kiểm toán (nếu có) | BQ-26, BQ-27, BQ-28 | NOT_SOURCEABLE | |
| Dự án & đầu tư (E6/E8) | `PRJ_*, IVM_*, CF_*` | CFO | **CFO + GĐ Đầu tư + GĐ Dự án** | KTT | BQ-22, BQ-23 | NOT_SOURCEABLE | |
| Đại lý & marketing (E4) | `AGY_*, MKT_*` | BA | **GĐ Kinh doanh + KTT** | Marketing | BQ-24, BQ-33 | NOT_SOURCEABLE | |
| Quy tắc mơ hồ AI (§6) | `SynonymGroup` | Đội AI + BA | **CFO + GĐ Kinh doanh** | – | – | DRAFT | |

Quy trình: người lập (`rpt.model.manage`) chuyển `DRAFT → PENDING_SIGNOFF`; người ký (`rpt.metric.approve`, step-up, ≠ người lập) chuyển
`ACTIVE` và ghi `SignedOffBy/At`; bản giấy/biên bản họp đính kèm `doc.Document`. Sửa chỉ tiêu `ACTIVE` = phiên bản mới, lặp lại ký duyệt; phiên
bản cũ giữ trong `rpt.MeasureVersion`, báo cáo đã phát hành ghi rõ phiên bản dùng.

## 9. Vấn đề mở & điểm lệch với tài liệu khác

| # | Vấn đề | Đề xuất |
|---|---|---|
| 1 | BA §5 dùng tiền tố `INV_` cho cả **tồn kho** (`INV_UNITS_AVAILABLE`) và **đầu tư** (`INV_IRR`, `INV_NPV`) | Đầu tư đổi sang `IVM_` (theo schema `ivm`); cập nhật BA |
| 2 | BA §5 dùng trạng thái tiếng Việt (`MO_BAN`, `CHUA_MO_BAN`, `DA_KY`); 02/10 dùng mã tiếng Anh | Dùng mã 10 (`AVAILABLE`, `NOT_RELEASED/READY_FOR_SALE`, `CONTRACT_SIGNED`) |
| 3 | 02 §11 view nhiều cột ngày (`vw_Transaction`: ngày giữ chỗ/cọc/ký) trong khi semantic layer gắn một time key/nguồn | Thêm `rpt.vw_TransactionEvent` (§3.2) |
| 4 | Chưa có bảng chốt trạng thái hằng ngày cho tồn kho lịch sử | Thêm `prop.PropertyStatusDaily` (log) + job chốt 00:30 giờ VN; hoặc tái dựng từ `PropertyStatusHistory` (đắt) |
| 5 | Ý nghĩa `LIQUIDATING`/thanh lý HĐ: thanh lý sau hoàn tất hay chấm dứt do vi phạm – ảnh hưởng `INV_UNITS_SOLD`, `SAL_*_NET` | GĐKD + Pháp chế xác nhận |
| 6 | `col.Installment` là `line` (02 §9) – không có `LegalEntityId` trực tiếp cho view/RLS | Thêm `LegalEntityId` (xem 05 §11 #7) |
| 7 | Nhóm tuổi nợ, năm tài chính, tử số tốc độ hấp thụ (ký HĐ hay đặt cọc) chưa có người quyết | Mã quy tắc mới `COL_AGING_BUCKETS`, `HDO_DEFECT_AGING_BUCKETS`; câu hỏi cho KTT/GĐKD |
| 8 | `crm.Lead.CampaignId` chưa có FK tới `mkt.Campaign` tới E4 | Chiều `CAMPAIGN` chỉ có id trước E4 |
