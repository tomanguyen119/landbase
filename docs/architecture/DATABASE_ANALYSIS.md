# DATABASE_ANALYSIS – Phân tích CSDL hiện trạng & định hướng mô hình dữ liệu LandBase

> Phase 1 – Deep Analysis · Phiên bản 0.1 · 16/12/2026
> LandBase chưa có CSDL. Mục 1–2 phân tích CSDL ConBase (tài sản nguồn, đã kiểm chứng trên migration). Mục 3 trở đi là
> **định hướng** mô hình dữ liệu LandBase; thiết kế chi tiết (DDL, ERD đầy đủ) thuộc Phase 2.

## 1. CSDL ConBase – số liệu đo được

| Chỉ số | Giá trị |
|---|---|
| Hệ quản trị | SQL Server 2019+ (docker dev dùng 2022) |
| Số bảng | **324** (`CREATE TABLE` duy nhất trên toàn bộ migration) |
| Số schema | **28** |
| Migration | V001–V063. V001–V003 sinh từ `database/model/conbase.model.mjs` (162 bảng); V004–V063 viết tay, idempotent (`IF OBJECT_ID … IS NULL`, `COL_LENGTH`) |
| Rollback | 38 script `.down.sql` (V026–V063); một số từ chối chạy khi đã có dữ liệu (V053–V055) |
| Runner | `MigrationRunner.cs`: nhúng script, tách `GO`, một transaction/script, checksum SHA-256 trong `dbo.SchemaVersion`, lệch checksum → dừng |

Số bảng theo schema: `core` 34 · `ai` 26 · `fin` 23 · `rpt` 23 · `pay` 19 · `ctr` 18 · `pur` 17 · `tnd` 13 · `sec` 13 · `prj` 12 ·
`gl` 12 · `eqp` 12 · `inv` 12 · `cpt` 11 · `mat` 11 · `bim` 9 · `ops` 9 · `acp` 6 · `bmk` 6 · `wf` 6 · `doc` 5 · `est` 5 · `esg` 5 ·
`intel` 5 · `sup` 5 · `sub` 4 · `crm` 3 (+ `dbo`).

### 1.1. Quy ước cột chuẩn (giữ nguyên cho LandBase)

| Loại bảng | Cột |
|---|---|
| `biz` (chứng từ của pháp nhân) | `Id bigint identity, TenantId, CompanyId, CreatedAt, CreatedBy, UpdatedAt, UpdatedBy, IsDeleted, RowVersion` (+ `Status` khi có vòng đời) |
| `ten` (danh mục cấp tenant) | như `biz`, không có `CompanyId` |
| `line` (dòng chi tiết) | khóa cha; không xóa mềm riêng |
| `log` (append-only) | `Id, TenantId, CreatedAt` – không UPDATE/DELETE |
| `sys` | dữ liệu hệ thống dùng chung |

- Enum: `nvarchar(30)` + `CHECK`. Tiền: `decimal(19,4)`. Unique có lọc `WHERE IsDeleted = 0`. Mọi FK có chỉ mục.
- Bút toán bất biến (`gl.JournalEntry/Line`) không có `UpdatedAt/IsDeleted` – sai thì đảo.

### 1.2. Dữ liệu tài chính – điểm tái sử dụng và khoảng trống

| Khu vực | Hiện có | Khoảng trống với nghiệp vụ CĐT |
|---|---|---|
| Hệ thống tài khoản | `gl.Account` – bộ mặc định 98 TK theo **TT99/2025** (`gl.Setting.Regime CHECK IN ('TT99')`), nạp theo yêu cầu | Thiếu TK đặc thù BĐS (1557 thành phẩm BĐS, 217 BĐS đầu tư, 3387 doanh thu chưa thực hiện theo sản phẩm…); bộ TK nghiêng xây lắp (5112, 621–627, 337) |
| Định khoản | 40 **vai trò định khoản** → TK theo công ty (`gl.AccountRole`); 12 loại chứng từ nguồn; idempotent theo `(CompanyId, SourceType, SourceId, SourceKey)` | Quy tắc định khoản viết **cứng bằng SQL** trong `GlRepository.cs` (803 dòng) – thêm loại chứng từ = viết SQL mới. LandBase cần **bảng quy tắc định khoản cấu hình được** |
| Chiều phân tích trên dòng bút toán | `PartnerId, ProjectId, BankAccountId`, ngoại tệ | **Thiếu** Phase, Subdivision, Property, CostCategory, Department, Contract, CounterpartyEntity (nội bộ) |
| Kết chuyển & BCTC | FX → 621–627→154 → 154→632 (**giá vốn nhập tay theo dự án**) → VAT → TNDN → 911 → 4212; B01/B02/B03-DN | Giá vốn theo sản phẩm, trích trước giá vốn, ghi nhận doanh thu khi bàn giao |
| Thuế | 01/GTGT, TNDN tạm nộp quý, 03/TNDN dạng nháp tính trong ứng dụng | Không có XML/HTKK, không HĐĐT; GTGT trừ giá đất, TNDN tạm nộp trên tiền thu BĐS |
| Đa tiền tệ | `gl.ExchangeRate`, quy đổi, đánh giá lại cuối kỳ (V057–V059) | Đủ dùng |
| Liên công ty / hợp nhất | Không có (TK 136/336 chỉ có trong danh mục) | Phải xây mới |
| Phải thu | `fin.Receivable` (một hạn/khoản, `ProjectId NOT NULL`), `fin.ArInvoice`, `pay.ReceiptVoucher` + `ReceiptAllocation`, tiền chưa xác định, hoàn tiền, sao kê, SePay | Thiếu lịch thanh toán khách hàng theo đợt có trạng thái, lãi chậm trả, liên kết sản phẩm/HĐ bán |
| Sổ chi phí dự án | `fin.ProjectLedger` COST/REVENUE × COMMITTED/INCURRED/SETTLED, append-only | Dùng được; thêm chiều Phase/Subdivision/CostCategory |
| Phân bổ chi phí | `fin.CostAllocation` (VALUE/RATIO/QUANTITY/TIME/FACTOR, có phiên bản), đích WBS/CostCode, tính khi đọc (`fin.fn_ProjectCostAllocated`) | **Chưa có đích là sản phẩm**, chưa ghi sổ phần phân bổ |
| Ngân sách | `fin.Budget` (ORIGINAL/REVISED, workflow), dòng theo CostCode + WBS | Không phân kỳ theo thời gian, không ngân sách cấp công ty/phòng ban |
| Dòng tiền | `fin.CashflowItem/Scenario/Adjustment`, dự báo tính khi yêu cầu | Thiếu nguồn thu từ lịch thanh toán khách, khoản vay dự án |

### 1.3. Lớp phân tích (Semantic Layer) – tái sử dụng gần như nguyên vẹn

- 15 view `rpt.vw_*` được kiểm duyệt; danh mục `rpt.DataSource/DataSourceField` (trường có cờ nhạy cảm).
- `rpt.Measure` + `rpt.MeasureVersion` = **Metric Dictionary có phiên bản** (34 chỉ tiêu hệ thống, 9 dạng công thức); 10 chiều
  (`rpt.Dimension/DimensionBinding`); quan hệ (`rpt.DataSourceJoin`).
- Truy vấn chạy dưới `EXECUTE AS USER conbase_report_reader` (chỉ SELECT trên `rpt.vw_*`), timeout, giới hạn dòng, mọi lần chạy
  ghi `rpt.QueryLog`, trả về **lineage** (chỉ tiêu, phiên bản, công thức, nguồn).
- Đây chính là nền cho yêu cầu §3.4 (NL→dữ liệu an toàn) của master prompt.

### 1.4. Không có trong ConBase (xác nhận bằng tìm kiếm toàn mã)
Không có bất kỳ khái niệm: quỹ đất, thửa đất, sản phẩm/căn, bảng giá, chính sách bán hàng, giữ chỗ, đặt cọc, HĐ mua bán,
đại lý/hoa hồng, bàn giao, GCN, quỹ bảo trì, khách hàng cá nhân có CCCD/KYC, hợp nhất.

## 2. Đánh giá chiến lược CSDL

| Phương án | Đánh giá |
|---|---|
| Sao chép nguyên 63 migration của ConBase | **Không** – mang theo ~25 schema xây dựng không cần, lịch sử V004–V063 viết tay khó đọc |
| **Re-baseline** (đề xuất) | Tạo lại mô hình nguồn duy nhất (`database/model/landbase.model.*`) cho các schema nền tảng lấy từ ConBase (core, sec, wf, doc, ai, rpt, gl, fin, pay) đã chỉnh sửa + schema BĐS mới; sinh `V001` sạch. Từ đó migration tăng dần, **mọi migration phải sinh/kiểm tra từ mô hình** để tài liệu không lệch CSDL (khắc phục điểm yếu V004+ của ConBase) |

Không có rủi ro dữ liệu production vì LandBase chưa vận hành.

## 3. Định hướng mô hình dữ liệu LandBase

### 3.1. Schema đề xuất (theo ranh giới module)

| Schema | Module | Bảng chính (định hướng) |
|---|---|---|
| `core` | Platform | Tenant, LegalEntity (≈ Company + mã số thuế, đại diện PL, đồng tiền, cha–con, tỷ lệ sở hữu theo hiệu lực), Branch, Department, AppUser, Role, Permission, RoleAssignment(+ScopeDimensions), Partner, NumberSequence, FiscalPeriod, AuditLog, Notification, Outbox/Inbox |
| `sec` | Platform | MFA, Passkey, Session, SecurityEvent, IP allow-list |
| `wf` | Platform | WorkflowDefinition/Step/Instance/Task/History, Delegation, DocumentTypeRegistry |
| `doc` | Platform | Document, DocumentVersion, Folder, Link, **DocumentAcl**, StorageObject |
| `ai` | Platform | Provider, ModelProfile, Agent/AgentVersion, Tool/ToolSetting, Conversation/Message, AgentRun/Step, ToolExecution, ActionProposal, KnowledgeSource/Document/Chunk/**Embedding**, Memory, Eval*, UsageLog, Budget, PromptTemplate/Version, GuardrailEvent |
| `rpt` | Analytics | DataSource/Field/Join, Dimension, Measure/Version (Metric Dictionary), Report, Dashboard, QueryLog, InsightRun |
| `land` | M03 | LandOpportunity, LandParcel, ParcelCertificate, ParcelOwner, Compensation(Case/Household/Payment), LandObligation |
| `inv` *(đổi tên → `ivm` để tránh nhầm kho)* | M03 | InvestmentCase, Appraisal(Version), Assumption, Scenario, CashflowLine, Result(IRR/NPV/ROI/Payback/PeakFunding) |
| `prj` | M04 | Project, ProjectPhase, Subdivision (khu/tòa/block), Milestone, ProjectMember, PlanningIndicator, Budget/BudgetLine/Version, CostCategory |
| `lgl` | M05 | LegalProcedureTemplate/Step, ProjectLegalItem, LegalDocument(+ hiệu lực, điều kiện, nghĩa vụ), SalesGateRule, SalesGateCheck(xác nhận bởi người) |
| `prop` | M06 | Property (unit), PropertyType, PropertyArea, PropertyStatusHistory (append-only), PriceList/PriceListVersion/PriceListLine, PriceFactor, SalesPolicy/PolicyRule, PaymentPlanTemplate/Line, DistributionAllocation |
| `mkt` | M07 | Campaign, Channel, CampaignBudget/Cost, LeadSource, UtmMapping |
| `crm` | M08 | Customer (cá nhân/tổ chức; PII mã hóa), CustomerIdentity (CCCD/hộ chiếu – mã hóa + hash tìm kiếm), CustomerContactPoint, Consent, Lead, Opportunity, Activity, CareSchedule, DuplicateCandidate |
| `sal` | M09 | Hold, Booking, Deposit, Quotation (giá + chính sách + lịch dự kiến, có hạn), Transaction (giao dịch bán – trung tâm), TransactionParty (đồng sở hữu), Transfer (chuyển nhượng), UnitSwap, Cancellation, SalesTarget |
| `agy` | M10 | AgencyContract, CommissionPolicy/Tier, AgencyAllocation, CommissionAccrual, CommissionSettlement |
| `ctr` | M11 | Contract (bán & mua – cột `Direction`), ContractTemplate/Version, ContractParty, Appendix, ContractCheck (kết quả đối chiếu), SignatureRequest |
| `col` | M12 | PaymentSchedule, Installment (trạng thái, mốc kích hoạt, hạn), InstallmentAllocation, LateInterest(Run/Line), Waiver, DunningPlan/Action, CapRule (trần thu theo pháp luật, có hiệu lực) |
| `cs` | M13 | Ticket, TicketSla, Handover(Schedule/Record/Defect), CertificateDossier (GCN), MaintenanceFundTransfer |
| `ops`, `pur`, `sup`, `acp`, `eqp`, `ast` | M14–M16 | Mang từ ConBase khi đến Phase tương ứng (đã có mô hình) |
| `gl` | M17 | Account (+ bộ TK BĐS), AccountRole, **PostingRule (cấu hình)**, JournalEntry/Line (+ chiều phân tích), Closing, TaxReturn, ExchangeRate, **IntercompanyMatch**, **ConsolidationGroup/Run/Elimination** |
| `fin`, `pay` | M17–M18 | Receivable/Payable, ProjectLedger, CostAllocation(+đích Property), ProductCost(Snapshot), Receipt/Payment vouchers, Bank*, VirtualAccount, Loan/Drawdown/Covenant, CashflowForecast |

### 3.2. Thực thể trung tâm và quan hệ cốt lõi

```mermaid
erDiagram
  LegalEntity ||--o{ Project : "là CĐT"
  LandParcel }o--o{ Project : "thuộc"
  InvestmentCase ||--o| Project : "được phê duyệt thành"
  Project ||--o{ ProjectPhase : ""
  ProjectPhase ||--o{ Subdivision : ""
  Subdivision ||--o{ Property : ""
  Project ||--o{ LegalDocument : ""
  Subdivision ||--o{ SalesGateCheck : "điều kiện mở bán"
  PriceListVersion ||--o{ PriceListLine : ""
  Property ||--o{ PriceListLine : ""
  Customer ||--o{ Lead : ""
  Customer ||--o{ TransactionParty : ""
  Property ||--o{ Transaction : "tối đa 1 đang hiệu lực"
  Transaction ||--o{ Booking : ""
  Transaction ||--o| Contract : "HĐ bán"
  Contract ||--|| PaymentSchedule : ""
  PaymentSchedule ||--o{ Installment : ""
  Installment ||--o{ InstallmentAllocation : ""
  ReceiptVoucher ||--o{ InstallmentAllocation : ""
  Transaction ||--o{ CommissionAccrual : ""
  Partner ||--o{ CommissionAccrual : "đại lý"
  Milestone ||--o{ Installment : "kích hoạt"
  Property ||--o{ ProductCost : "giá vốn"
  JournalLine }o--o| Property : "chiều phân tích"
```

**Giao dịch (`sal.Transaction`) là trục** của vòng bán hàng: giữ chỗ → đặt cọc → HĐ → lịch thanh toán → thu tiền → hoa hồng →
bàn giao → doanh thu/giá vốn đều tham chiếu `TransactionId`, nhờ đó lineage từ báo cáo về sản phẩm là một đường thẳng.

### 3.3. Ràng buộc toàn vẹn bắt buộc ở CSDL (không chỉ ở ứng dụng)

| Quy tắc | Cơ chế |
|---|---|
| Một sản phẩm chỉ có tối đa một giao dịch đang hiệu lực | Unique có lọc `sal.Transaction(PropertyId) WHERE Status IN (<trạng thái hiệu lực>) AND IsDeleted = 0` + `UPDLOCK` khi giữ chỗ |
| Trạng thái sản phẩm chỉ đổi theo máy trạng thái | Chỉ service `PropertyStatusService` được UPDATE (quyền CSDL theo schema module); lịch sử `prop.PropertyStatusHistory` append-only |
| Tổng phân bổ ≤ số tiền phiếu thu; đã thu ≤ phải thu đợt | `CHECK` + cập nhật có điều kiện như ConBase (`Paid + Scheduled ≤ Amount`) |
| Tổng % các đợt = 100% giá trị HĐ (± làm tròn) | Kiểm tra trong transaction tạo lịch + ràng buộc trigger-less (bảng tổng hợp có CHECK) |
| Trần thu theo pháp luật | `col.CapRule` có hiệu lực; kiểm tra khi lập lịch **và** khi xác nhận đến hạn (BQ-16/17) |
| Bảng giá đã duyệt không sửa | Phiên bản bất biến; sửa = phiên bản mới |
| Bút toán cân Nợ = Có | Kiểm tra trong transaction ghi sổ + kiểm tra định kỳ |
| Không ghi vào kỳ khóa | `EnsurePeriodOpen` (ConBase) |
| Giao dịch nội bộ phải có đối ứng | `CounterpartyEntityId` bắt buộc với TK nội bộ; bảng đối chiếu |

### 3.4. Dữ liệu cá nhân và nhạy cảm
- CCCD/hộ chiếu, ngày sinh, địa chỉ, số tài khoản: mã hóa cấp cột (Always Encrypted hoặc mã hóa ứng dụng AES-GCM như ConBase
  đang dùng cho API key) + **cột hash HMAC** để tìm kiếm/chống trùng mà không giải mã.
- Phân loại dữ liệu trên `rpt.DataSourceField.IsSensitive` và trên DTO → che theo quyền `crm.customer.pii.view`.
- Thời hạn lưu trữ & xóa/ẩn danh khi khách rút đồng ý (BQ-31) – lưu ý xung đột với nghĩa vụ lưu chứng từ kế toán.

### 3.5. Row-Level Security (lớp phòng thủ thứ hai)
- Ứng dụng đặt `sp_set_session_context 'TenantId'`, `'LegalEntityIds'` (danh sách được phép) khi mở kết nối.
- `CREATE SECURITY POLICY` với predicate function trên mọi bảng `biz`: lọc `TenantId` và `CompanyId IN (…)`.
- Lọc theo dự án/phân khu/đại lý vẫn ở ứng dụng (Scope Resolver) vì động và phức tạp; RLS chặn lớp rò rỉ nghiêm trọng nhất
  (chéo tenant, chéo pháp nhân). Cần đo ảnh hưởng hiệu năng ở Phase 7.

### 3.6. Data Lineage
1. **Lineage cấu trúc**: Metric Dictionary → nguồn `rpt.vw_*` → bảng gốc (khai báo trong `rpt.DataSource.Lineage`).
2. **Lineage bản ghi**: mỗi dòng sổ (`gl.JournalLine`, `fin.ProjectLedger`) mang `SourceType/SourceId/SourceLineId` +
   `TransactionId/PropertyId/ContractId/ProjectId` → từ một số trên báo cáo, drill-through tới chứng từ gốc.
3. **Lineage truy vấn**: `rpt.QueryLog` (ai hỏi, chỉ tiêu nào, phiên bản công thức, bộ lọc, thời điểm dữ liệu) – AI trả lời
   phải dẫn `QueryLogId`.

### 3.7. Hiệu năng và quy mô (giả định – BQ-50)
- Quy mô tham chiếu: 50 pháp nhân, 100 dự án, 200.000 sản phẩm, 2 triệu khách hàng/lead, 10 triệu bút toán/năm.
- Chỉ mục phủ cho truy vấn giỏ hàng theo trạng thái/phân khu; phân vùng (partition) bảng log/bút toán theo năm khi vượt ngưỡng.
- Đọc báo cáo nặng từ **bản sao chỉ đọc** (Always On readable secondary) khi triển khai lớn.
- Phiên bản SQL Server: khuyến nghị **2022+**; nếu dùng tìm kiếm vector trong SQL Server cần **2025** (xem AI_ARCHITECTURE §5).
