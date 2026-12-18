# 02 – Mô hình dữ liệu (Nền tảng + đợt E1–E3)

> Phase 2 – System Design · 16/12/2026. Phạm vi chi tiết: thay đổi nền tảng (`core`) và các schema `prj`, `lgl` (tối thiểu), `prop`, `crm`,
> `sal`, `ctr` (phía bán), `col`/`pay`. Các schema đợt E4–E9 chỉ ở mức danh sách bảng (Phase 1 `DATABASE_ANALYSIS §3.1`) và sẽ được thiết kế
> chi tiết trước đợt tương ứng.
> Tài liệu này là đặc tả cho `database/model/landbase.model.mjs` (Phase 3) – generator sinh DDL, rollback và danh mục bảng từ đó.

## 1. Quy ước

### 1.1. DSL cột (kế thừa ConBase)
`"Tên kiểu[?] [=mặc định] [>schema.Bảng]"` · `?` nullable · `>` khóa ngoại (tự tạo chỉ mục) · Kiểu: `id` bigint · `int` · `smallint` · `bit` ·
`date` · `dt` datetime2(3) UTC · `money` decimal(19,4) · `qty` decimal(19,6) · `pct` decimal(9,4) (0–100) · `code` nvarchar(50) ·
`name` nvarchar(255) · `strN` · `text` nvarchar(max) · `json` nvarchar(max) + `CHECK ISJSON()=1` · `binN` varbinary(N) · `enum(A,B)` nvarchar(30)+CHECK.

### 1.2. Loại bảng & cột chuẩn (đổi so với ConBase: `CompanyId` → `LegalEntityId`)

| Loại | Cột chuẩn | RLS |
|---|---|---|
| `biz` | `Id, TenantId, LegalEntityId, CreatedAt, CreatedBy, UpdatedAt, UpdatedBy, IsDeleted, RowVersion` | tenant + pháp nhân |
| `ten` | như `biz` không có `LegalEntityId` | tenant |
| `line` | `Id, TenantId, CreatedAt, CreatedBy, UpdatedAt, UpdatedBy, RowVersion` + khóa cha | tenant (+ pháp nhân qua cha ở ứng dụng) |
| `log` | `Id, TenantId, CreatedAt` – append-only (DENY UPDATE/DELETE cho principal runtime) | tenant |
| `sys` | `Id` – danh mục toàn cục | – |

- Unique trên bảng có `IsDeleted` luôn lọc `WHERE IsDeleted = 0`.
- Bảng có vòng đời có `Status` (enum + CHECK); chuyển trạng thái chỉ qua service sở hữu (máy trạng thái ở `03-BUSINESS-PROCESSES.md`).
- Bảng cấu hình có phiên bản dùng bộ cột: `VersionNo int, EffectiveFrom dt, EffectiveTo dt?, Status enum(DRAFT,PENDING_APPROVAL,APPROVED,ACTIVE,SUPERSEDED,REJECTED,RETIRED)`,
  `ApprovedBy id? >core.AppUser, ApprovedAt dt?`. Bản ghi `APPROVED/ACTIVE` **bất biến** (service từ chối UPDATE; sửa = phiên bản mới).
- Dữ liệu cá nhân nhạy cảm: cột `*Enc bin(…)` (AES-256-GCM, khóa theo tenant, `IDataProtector`) + `*Hash bin32` (HMAC-SHA256 trên giá trị
  chuẩn hóa, khóa riêng) để tìm kiếm/chống trùng + `*Masked str` để hiển thị mặc định.

## 2. Thay đổi nền tảng – schema `core`

| Bảng | Loại | Cột (ngoài cột chuẩn) | Ràng buộc / ghi chú |
|---|---|---|---|
| `LegalEntity` | ten | `LegalEntityCode code, LegalName name, ShortName str100?, TaxCode str20?, EnterpriseRegNo str50?, RegisteredAddress str500?, LegalRepName str150?, LegalRepTitle str100?, BaseCurrencyCode str3='VND', EntityType enum(HOLDING,PROJECT_COMPANY,DISTRIBUTION,OPERATIONS,CONSTRUCTION,OTHER), IsDeveloper bit=0, HasForeignInvestment bit=0, AccountingRegime enum(TT99)='TT99', Status enum(ACTIVE,INACTIVE)` | U(TenantId, LegalEntityCode); U(TenantId, TaxCode) lọc NOT NULL. Thay `core.Company` của ConBase. `HasForeignInvestment` được quy tắc trần thu tham chiếu (BQ-16) |
| `LegalEntityOwnership` | ten | `ParentEntityId id >core.LegalEntity, ChildEntityId id >core.LegalEntity, OwnershipPct pct, VotingPct pct, ConsolidationMethod enum(FULL,EQUITY,NONE), EffectiveFrom date, EffectiveTo date?` | CHECK Parent≠Child; không chồng hiệu lực (service); phục vụ hợp nhất (E8) |
| `SigningAuthority` | biz | `UserId id >core.AppUser, DocumentScope enum(SALE_CONTRACT,DEPOSIT_AGREEMENT,PURCHASE_CONTRACT,HANDOVER_MINUTES,ALL), MaxAmount money?, ProjectId id? >prj.Project, AuthorizationDocNo str100?, DocumentId id? >doc.Document, ValidFrom date, ValidTo date?` | Ai được ký HĐ của pháp nhân nào (Phase 1 §3.2) |
| `UserLegalEntity` | line | `UserId id >core.AppUser, LegalEntityId id >core.LegalEntity, IsDefault bit=0` | Thay `core.UserCompany` |
| `AppUser` (sửa) | ten | thêm `UserType enum(INTERNAL,AGENCY,CUSTOMER,VENDOR,SYSTEM)`, `PartnerId id?` (AGENCY/VENDOR), `CustomerId id?` (CUSTOMER) | CHECK: AGENCY/VENDOR ⇒ PartnerId NOT NULL; CUSTOMER ⇒ CustomerId NOT NULL |
| `RoleAssignment` (sửa) | ten | bỏ `ScopeType/CompanyId/BranchId/ProjectId` đơn lẻ → `ScopeJson json` (tập điều kiện đa chiều, xem 05-AUTHORIZATION) + cột chỉ mục hóa `ScopeLegalEntityId id?`, `ScopeProjectId id?` | Hiệu lực `ValidFrom/ValidTo` giữ nguyên |
| `BusinessRuleDefinition` | sys | `RuleCode code, Category enum(LEGAL,TAX,ACCOUNTING,SALES,COLLECTION,CRM,SYSTEM), Name name, Description text, ValueSchemaJson json, AllowedScopes str200, OwnerModule code, BlockingWhenMissing bit=1` | U(RuleCode). Đăng ký từ mã module khi khởi động |
| `BusinessRuleVersion` | ten | `DefinitionId id >core.BusinessRuleDefinition, ScopeLegalEntityId id?, ScopeProjectId id?, ScopePropertyTypeId id?, ScopeTransactionKind code?, ValueJson json, LegalReference str500?, VersionNo int, EffectiveFrom date, EffectiveTo date?, Status enum(DRAFT,PENDING_APPROVAL,APPROVED,RETIRED), ApprovedBy id?, ApprovedAt dt?, ChangeNote str1000?` | Giải quyết: phạm vi cụ thể nhất thắng, hiệu lực tại **ngày nghiệp vụ** (vd ngày ký HĐ); workflow `BUSINESS_RULE`; người lập ≠ người duyệt |
| `BusinessRuleEvaluation` | log | `RuleCode code, VersionId id?, ContextJson json, ResultJson json, EntityType code, EntityId id` | Bằng chứng: quy tắc nào, phiên bản nào đã áp cho chứng từ nào |
| `IdempotencyRecord` | ten | `IdemKey str100, UserId id, Method str10, Path str300, RequestHash bin32, StatusCode smallint, ResponseJson json, ExpiresAt dt` | U(TenantId, UserId, IdemKey). Ghi cùng transaction với thay đổi nghiệp vụ (06 §1) |
| `Operation` | ten | `OperationType code, Status enum(QUEUED,RUNNING,SUCCEEDED,FAILED,CANCELLED), InputDocumentId id?, ResultJson json?, Progress pct=0, StartedAt dt?, FinishedAt dt?` | Tác vụ bất đồng bộ / import 2 bước (06) |
| `OutboxMessage` / `InboxMessage` | log | (kế thừa ConBase) + `CorrelationId guid, EventVersion int` | Inbox U(Handler, EventId) chống xử lý trùng |

### 2.1. Danh mục mã quy tắc khởi tạo (giá trị do người có thẩm quyền nhập – ADR-005)

| RuleCode | Lược đồ giá trị (tóm tắt) | BQ |
|---|---|---|
| `SAL_GATE_REQUIREMENTS` | `{ HOLD:[reqCode…], DEPOSIT:[…], CONTRACT:[…] }` theo loại SP | BQ-10 |
| `SAL_HOLD_POLICY` | `{ durationHours, maxActivePerSale, maxActivePerAgency, allowMoney:false, queueEnabled }` | BQ-12, BQ-36 |
| `SAL_DEPOSIT_POLICY` | `{ maxPctOfPrice?, daysToSignContract, forfeitRule }` | BQ-12, BQ-17 |
| `SAL_FOREIGN_OWNERSHIP` | `{ eligible:bool, maxPctPerBuilding?, maxUnitsPerArea? }` | BQ-35 |
| `SAL_DISCOUNT_APPROVAL` | `[ {maxPct, approverRole} … ]` | BQ-15 |
| `COL_PAYMENT_CAPS` | `{ firstPaymentMaxPct, beforeHandoverMaxPct, beforeCertificateMaxPct, depositCountsInFirst:bool, maintenanceFeeExcluded:bool, basis:"PRICE_EX_VAT"|"TOTAL" }` | BQ-16, BQ-17 |
| `COL_LATE_INTEREST` | `{ method:"FIXED"|"REFERENCE_RATE", annualRatePct?, referenceRateCode?, spreadPct?, dayCount:"ACT/365", graceDays, capPctOfOverdue? }` | BQ-18 |
| `COL_MILESTONE_REVOCATION` | `{ action:"ALERT_ONLY" }` | BQ-19 |
| `PRICE_ROUNDING` | `{ currency:"VND", decimals:0, mode:"AWAY_FROM_ZERO", level:"LINE"|"TOTAL" }` | – |
| `TAX_VAT` | `{ ratePct, landDeductionMethod, invoiceTiming:"ON_COLLECTION" }` | BQ-20, BQ-28 |
| `TAX_CIT_PREPAY` | `{ pctOfCollection, period:"QUARTER" }` | BQ-29 |
| `MAINTENANCE_FUND` | `{ pctOfPriceExVat, collectedAtInstallment:"HANDOVER" }` | BQ-21 |
| `COL_ALLOCATION_ORDER` | `{ order:["DUE_DATE","SEQ_NO"], interestFirst:bool, allowPrepayment:bool }` | BQ-63 |
| `COL_DUNNING_POLICY` | `[ {stage, offsetDays, channels, autonomous:bool} … ]` | BQ-68 |
| `SAL_QUOTATION_VALIDITY` | `{ validityHours, holdsPrice:bool }` | BQ-70 |
| `SAL_DEPOSIT_OFFSET` | `{ offsetInto:"FIRST_PRINCIPAL"|…, paidThresholdPct }` | BQ-65 |
| `CRM_LEAD_ASSIGNMENT` | `{ method:"ROUND_ROBIN"|"SCORE_BASED"|…, firstContactSlaMinutes }` | – |
| Mã của doc 10 §8.8 | `PROP_RERELEASE_POLICY`, `PROP_PAYMENT_STATUS_POLICY`, `HDO_*`, `LGL_CERT_DELIVERY_CONDITIONS` | BQ-53…60 |
| `CRM_CUSTOMER_PROTECTION` | `{ matchKeys:["PHONE","NATIONAL_ID"], protectionDays, requireInteractionWithinDays }` | BQ-30 |

## 3. Schema `prj` – Dự án (M04, đợt E1)

| Bảng | Loại | Cột | Ràng buộc |
|---|---|---|---|
| `Project` | biz | `ProjectCode code, ProjectName name, ShortName str100?, ProjectType enum(RESIDENTIAL_APARTMENT,LANDED_HOUSING,LAND_PLOTS,MIXED_USE,RESORT,COMMERCIAL,INDUSTRIAL,OTHER), ProvinceCode str10, WardCode str10?, Address str500?, LandAreaM2 qty?, GrossFloorAreaM2 qty?, PlannedUnits int?, ProjectDirectorUserId id? >core.AppUser, StartDate date?, ExpectedHandoverDate date?, Status enum(PLANNING,PRE_DEVELOPMENT,UNDER_CONSTRUCTION,SELLING,HANDING_OVER,COMPLETED,SUSPENDED,CANCELLED)='PLANNING', Description text?` | U(TenantId, ProjectCode). `LegalEntityId` = pháp nhân CĐT. Không xóa khi đã có sản phẩm/giao dịch |
| `ProjectParticipant` | line | `ProjectId id >prj.Project, LegalEntityId id? >core.LegalEntity, PartnerId id? >core.Partner, ParticipationType enum(CO_DEVELOPER,BCC_PARTNER,JV_PARTNER,INVESTOR), SharePct pct?, ValidFrom date, ValidTo date?` | BQ-02; CHECK đúng một trong LegalEntityId/PartnerId |
| `ProjectPhase` | biz | `ProjectId id >prj.Project, PhaseCode code, PhaseName name, SortOrder int=0, PlannedStart date?, PlannedEnd date?, Status enum(PLANNED,ACTIVE,COMPLETED,CANCELLED)` | U(ProjectId, PhaseCode) |
| `Subdivision` | biz | `ProjectId id >prj.Project, PhaseId id? >prj.ProjectPhase, ParentSubdivisionId id? >prj.Subdivision, SubdivisionCode code, SubdivisionName name, SubdivisionType enum(ZONE,BLOCK,TOWER,STREET,FLOOR_GROUP,OTHER), FloorsAbove smallint?, FloorsBelow smallint?, LandAreaM2 qty?, SortOrder int=0, SalesGateLevel enum(CLOSED,HOLD,DEPOSIT,CONTRACT)='CLOSED', SalesGateChangedAt dt?, Status enum(ACTIVE,INACTIVE)` | U(ProjectId, SubdivisionCode); cây không vòng (service). `SalesGateLevel` chỉ do M05 cập nhật (§4) |
| `Milestone` | biz | `ProjectId id >prj.Project, PhaseId id?, SubdivisionId id? >prj.Subdivision, MilestoneCode code, MilestoneName name, MilestoneType enum(LEGAL,CONSTRUCTION,SALES,HANDOVER,FINANCIAL), PlannedDate date?, ForecastDate date?, ActualDate date?, Status enum(PLANNED,REPORTED,CONFIRMED,REVOKED)='PLANNED', ReportedBy id?, ConfirmedBy id?, ConfirmedAt dt?, RevokedReason str1000?, EvidenceDocumentId id? >doc.Document` | U(ProjectId, SubdivisionId, MilestoneCode). CHECK `ConfirmedBy <> ReportedBy` (4 mắt). `CONFIRMED` phát `Milestone.Confirmed` → kích hoạt đợt thanh toán |
| `MilestoneHistory` | log | `MilestoneId id, FromStatus, ToStatus, ActualDate date?, ChangedBy id, Reason str1000?` | |
| `ProjectMember` | line | `ProjectId id >prj.Project, UserId id >core.AppUser, ProjectRole code, ValidFrom date, ValidTo date?` | Phục vụ phạm vi `ASSIGNED_PROJECTS` |

## 4. Schema `lgl` – Pháp lý tối thiểu cho Sales Gate (M05, đợt E1)

| Bảng | Loại | Cột | Ràng buộc |
|---|---|---|---|
| `LegalDocumentType` | ten | `TypeCode code, TypeName name, Category enum(INVESTMENT,LAND,PLANNING,CONSTRUCTION,ENVIRONMENT,FIRE,SALES_ELIGIBILITY,GUARANTEE,CERTIFICATE,OTHER), HasExpiry bit=0` | U(TenantId, TypeCode) |
| `LegalDocument` | biz | `ProjectId id >prj.Project, SubdivisionId id? >prj.Subdivision, TypeId id >lgl.LegalDocumentType, DocumentNo str100, IssuedBy str255, IssuedDate date, EffectiveFrom date?, ExpiryDate date?, Summary str2000?, DocumentId id >doc.Document, Status enum(DRAFT,VERIFIED,EXPIRED,SUPERSEDED,REVOKED)='DRAFT', VerifiedBy id?, VerifiedAt dt?, SupersededById id? >lgl.LegalDocument` | CHECK `VerifiedBy <> CreatedBy`. AI trích xuất chỉ tạo DRAFT |
| `SalesGateCheck` | biz | `SubdivisionId id >prj.Subdivision, GateLevel enum(HOLD,DEPOSIT,CONTRACT), RequirementCode code, LegalDocumentId id? >lgl.LegalDocument, Status enum(PENDING,SATISFIED,NOT_APPLICABLE,REJECTED)='PENDING', PreparedBy id?, PreparedAt dt?, ConfirmedBy id?, ConfirmedAt dt?, Note str2000?` | U(SubdivisionId, GateLevel, RequirementCode). CHECK `ConfirmedBy <> PreparedBy`. Danh mục yêu cầu lấy từ `SAL_GATE_REQUIREMENTS` |
| `SalesGateDecision` | biz | `SubdivisionId id, FromLevel, ToLevel, Status enum(PENDING_APPROVAL,APPROVED,REJECTED,CANCELLED), RuleVersionId id >core.BusinessRuleVersion, ChecksSnapshotJson json, Reason str2000?` | Mở/đóng cổng qua workflow `SALES_GATE` (BQ-11). Chỉ khi APPROVED mới cập nhật `prj.Subdivision.SalesGateLevel`. **Không có công cụ AI nào ghi bảng này** |

Quy tắc: cổng chỉ mở tới mức L khi mọi yêu cầu của mọi mức ≤ L là `SATISFIED/NOT_APPLICABLE`; tài liệu căn cứ hết hạn → job quét tạo
`SalesGateDecision` đóng cổng chờ duyệt + cảnh báo (không tự đóng ⇒ BQ-38 – cần xác nhận có tự đóng hay không).

## 5. Schema `prop` – Sản phẩm, bảng giá, chính sách (M06, đợt E1)

| Bảng | Loại | Cột | Ràng buộc |
|---|---|---|---|
| `PropertyType` | ten | `TypeCode code, TypeName name, Category enum(APARTMENT,SHOPHOUSE,TOWNHOUSE,VILLA,LAND_PLOT,OFFICETEL,CONDOTEL,COMMERCIAL_UNIT,PARKING,OTHER), IsResidential bit, DefaultAreaBasis enum(NET,GROSS,LAND,FLOOR,LUMPSUM)` | U(TenantId, TypeCode) |
| `Property` | biz | `ProjectId id >prj.Project, PhaseId id? >prj.ProjectPhase, SubdivisionId id >prj.Subdivision, PropertyCode code, PropertyTypeId id >prop.PropertyType, FloorNo str10?, UnitNo str20?, Direction enum(N,S,E,W,NE,NW,SE,SW)?, ViewDescription str255?, Bedrooms smallint?, Bathrooms smallint?, NetAreaM2 qty?, GrossAreaM2 qty?, LandAreaM2 qty?, ConstructionAreaM2 qty?, FloorAreaM2 qty?, PriceAreaBasis enum(NET,GROSS,LAND,FLOOR,LUMPSUM), LandUseTerm enum(LONG_TERM,FIXED_TERM)?, LandUseExpiry date?, **7 cột trạng thái đa chiều** `SalesStatus, PaymentStatus, ConstructionStatus, HandoverStatus, LegalStatus, OccupancyStatus, WarrantyStatus` (+ `*At`, `StatusVersion`, bộ đếm `OpenDefectCount/OpenWarrantyRequestCount/OpenComplaintCount`, `EligibilityFailed`, `ActualHandoverDate`, `HandoverAreaM2`) – đặc tả đầy đủ ở `10-PROPERTY-LIFECYCLE-HANDOVER.md` §2, §7.1, ActiveTransactionId id?, LockReason str500?, LockedBy id?, ForeignBuyerEligible bit=1, AttributesJson json?, GeoJson text?` | U(ProjectId, PropertyCode). Chỉ mục (ProjectId, SubdivisionId, SalesStatus) INCLUDE(PropertyTypeId, NetAreaM2). Các cột trạng thái và `ActiveTransactionId` chỉ `PropertyStatusService.ChangeAsync` ghi (doc 10 §4), trong cùng transaction với chứng từ nguồn (ADR-004). CHECK ít nhất một diện tích > 0 khi `PriceAreaBasis <> LUMPSUM` |
| `PropertyStatusHistory` | log | Theo doc 10 §7.1 (thêm `DimensionCode`, nguồn, `EffectiveAt`, `ChangeKind`, phiên bản cấu hình) | Append-only |
| `PropertyStatusDimension/Code/Definition/Transition/Constraint`, `StatusBulkRun(Item)`, `StatusDrift`, `StatusReason` | sys/ten | Doc 10 §7.1 | Cấu hình trạng thái theo loại SP/loại dự án |
| `PriceList` | biz | `ProjectId id >prj.Project, PriceListCode code, PriceListName name, SubdivisionId id? >prj.Subdivision, CurrencyCode str3='VND', Status enum(ACTIVE,INACTIVE)` | U(ProjectId, PriceListCode) |
| `PriceListVersion` | biz | `PriceListId id >prop.PriceList, VersionNo int, EffectiveFrom dt, EffectiveTo dt?, Status enum(DRAFT,PENDING_APPROVAL,APPROVED,ACTIVE,SUPERSEDED,REJECTED)='DRAFT', ApprovedBy id?, ApprovedAt dt?, PricingNote str2000?, LineCount int=0, TotalValueExVat money=0` | U(PriceListId, VersionNo). Tối đa một `ACTIVE`/PriceList (unique lọc). Workflow `PRICE_LIST` |
| `PriceListLine` | line | `PriceListVersionId id >prop.PriceListVersion, PropertyId id >prop.Property, UnitPriceExVat money?, PriceExVat money, LandValueDeductible money=0, VatBase money, VatAmount money, PriceIncVat money, MaintenanceFee money=0, TotalPrice money, FactorsJson json?` | U(VersionId, PropertyId). CHECK `PriceIncVat = PriceExVat + VatAmount`, `TotalPrice = PriceIncVat + MaintenanceFee`, `VatBase = PriceExVat - LandValueDeductible`, mọi số ≥ 0. Tính bởi `PriceCalculator` theo `TAX_VAT`, `MAINTENANCE_FUND`, `PRICE_ROUNDING` (snapshot phiên bản quy tắc trong `core.BusinessRuleEvaluation`) |
| `PriceFactor` | biz | `ProjectId id, FactorCode code, FactorType enum(FLOOR,DIRECTION,VIEW,CORNER,POSITION,OTHER), MatchJson json, Coefficient qty, Status` | Hỗ trợ lập bảng giá; giá cuối luôn được duyệt theo dòng |
| `SalesPolicy` | biz | `ProjectId id >prj.Project, PolicyCode code, PolicyName name, PolicyType enum(DISCOUNT,GIFT,INTEREST_SUPPORT,LEASEBACK,PAYMENT_METHOD,LOYALTY,INTERNAL,OTHER), VersionNo int, EffectiveFrom dt, EffectiveTo dt?, Priority int=100, Stackable bit=0, StackGroup code?, ConditionJson json, CalculationJson json, MaxValuePct pct?, Status enum(DRAFT,PENDING_APPROVAL,APPROVED,RETIRED,REJECTED)` | U(ProjectId, PolicyCode, VersionNo). Workflow `SALES_POLICY`. Ngôn ngữ điều kiện/tính toán đặc tả ở `03 §5` (không thực thi mã) |
| `PaymentPlanTemplate` | biz | `ProjectId id >prj.Project, PlanCode code, PlanName name, PlanType enum(STANDARD,FAST,BANK_LOAN,CUSTOM), VersionNo int, EffectiveFrom dt, EffectiveTo dt?, Status enum(DRAFT,PENDING_APPROVAL,APPROVED,RETIRED,REJECTED)` | U(ProjectId, PlanCode, VersionNo). Kiểm tra `COL_PAYMENT_CAPS` khi trình duyệt |
| `PaymentPlanTemplateLine` | line | `TemplateId id >prop.PaymentPlanTemplate, SeqNo smallint, LineName str255, TriggerType enum(ON_SIGNING,DAYS_AFTER_SIGNING,FIXED_DATE,MILESTONE,ON_HANDOVER,ON_CERTIFICATE), DaysOffset int?, FixedDate date?, MilestoneCode code?, BasisType enum(PCT_OF_PRICE_EX_VAT,PCT_OF_PRICE_INC_VAT,FIXED_AMOUNT,MAINTENANCE_FEE,REMAINDER), Pct pct?, Amount money?, Component enum(PRINCIPAL,MAINTENANCE_FEE,CERTIFICATE_FEE,OTHER)='PRINCIPAL', GraceDays smallint=0` | U(TemplateId, SeqNo). CHECK theo `TriggerType` (MILESTONE ⇒ MilestoneCode NOT NULL…); đúng một dòng `REMAINDER` cho Component PRINCIPAL |

## 6. Schema `crm` – Khách hàng (M08, đợt E2)

| Bảng | Loại | Cột | Ràng buộc |
|---|---|---|---|
| `Customer` | ten | `CustomerCode code, CustomerType enum(INDIVIDUAL,ORGANIZATION), FullName name, FullNameNormalized name, DateOfBirthEnc bin64?, Gender enum(M,F,O)?, NationalityCode str2?, IsForeigner bit=0, TaxCode str20?, PartnerId id? >core.Partner, OwnerUserId id? >core.AppUser, OwnerAgencyPartnerId id? >core.Partner, ProtectedUntil dt?, SegmentCode code?, SourceChannel code?, Status enum(ACTIVE,INACTIVE,MERGED,ANONYMIZED)='ACTIVE', MergedIntoCustomerId id? >crm.Customer` | U(TenantId, CustomerCode). Customer cấp tenant (dùng chung giữa pháp nhân) nhưng **chỉ nhìn thấy qua `CustomerEntityLink` + phạm vi** (BQ-37). `PartnerId` tạo khi cần công nợ/kế toán |
| `CustomerIdentity` | line | `CustomerId id >crm.Customer, IdType enum(CCCD,CMND,PASSPORT,BUSINESS_REG,OTHER), IdNumberEnc bin128, IdNumberHash bin32, IdNumberMasked str30, IssuedDate date?, IssuedPlace str255?, ExpiryDate date?, IsPrimary bit=0, VerifiedBy id?, VerifiedAt dt?, DocumentId id? >doc.Document` | U(TenantId, IdType, IdNumberHash). Xem đầy đủ cần `crm.customer.pii.view` + step-up + audit |
| `CustomerContactPoint` | line | `CustomerId id >crm.Customer, Channel enum(PHONE,EMAIL,ZALO,ADDRESS), AddressType enum(PERMANENT,CONTACT,BILLING)?, ValueEnc bin1024, ValueHash bin32, ValueMasked str255, IsPrimary bit=0, IsVerified bit=0` | Chỉ mục (TenantId, Channel, ValueHash). SĐT chuẩn hóa E.164 trước khi băm |
| `CustomerProjectLink` | line | `CustomerId id >crm.Customer, ProjectId id >prj.Project, LegalEntityId id >core.LegalEntity, LinkReason enum(LEAD,OPPORTUNITY,TRANSACTION,SERVICE,IMPORT), FirstLinkedAt dt` | U(CustomerId, ProjectId). Neo phạm vi dự án cho khách (05 §3) – ghi bởi CRM khi nhận sự kiện từ sal/hdo, không truy vấn chéo schema |
| `CustomerEntityLink` | line | `CustomerId id >crm.Customer, LegalEntityId id >core.LegalEntity, LinkReason enum(LEAD,OPPORTUNITY,TRANSACTION,SERVICE,IMPORT), FirstLinkedAt dt` | U(CustomerId, LegalEntityId) |
| `Consent` | ten | `CustomerId id >crm.Customer, PurposeCode code, PolicyVersion str20, Granted bit, Channel enum(WEB_FORM,PAPER,APP,CALL_RECORDED,OTHER), EvidenceDocumentId id?, GrantedAt dt, WithdrawnAt dt?, WithdrawnChannel code?` | Không sửa: rút đồng ý = cập nhật `WithdrawnAt` một lần (service), lịch sử ở AuditLog. BQ-31 |
| `Lead` | biz | `LeadCode code, ProjectId id? >prj.Project, CustomerId id? >crm.Customer, FullName name, PhoneEnc bin256?, PhoneHash bin32?, PhoneMasked str30?, EmailEnc bin512?, EmailHash bin32?, EmailMasked str255?, FirstContactDueAt dt?, FirstContactedAt dt?, SourceChannel enum(WEBSITE,FACEBOOK,ZALO,GOOGLE,TIKTOK,EVENT,REFERRAL,AGENCY,WALK_IN,HOTLINE,IMPORT,OTHER), CampaignId id?, AgencyPartnerId id? >core.Partner, UtmJson json?, InterestJson json?, Score int?, ScoreModelVersion str20?, AssignedUserId id?, AssignedAt dt?, Status enum(NEW,CONTACTING,QUALIFIED,UNQUALIFIED,CONVERTED,DUPLICATE,LOST)='NEW', DuplicateOfLeadId id?, ExternalSource code?, ExternalRef str200?` | U(TenantId, ExternalSource, ExternalRef) lọc NOT NULL – nhập lead idempotent. Chỉ mục (TenantId, PhoneHash). `CampaignId` FK tới `mkt.Campaign` khi có E4 |
| `Opportunity` | biz | `OpportunityCode code, CustomerId id >crm.Customer, ProjectId id >prj.Project, OwnerUserId id, AgencyPartnerId id?, Stage enum(NEW,NEEDS_IDENTIFIED,SITE_VISIT,NEGOTIATION,HOLD,DEPOSIT,WON,LOST)='NEW', ExpectedValue money?, ExpectedCloseDate date?, LostReasonCode code?, TransactionId id?` | |
| `Activity` | biz | `CustomerId id?, LeadId id?, OpportunityId id?, ActivityType enum(CALL,MEETING,SITE_VISIT,ZALO,EMAIL,SMS,NOTE,TASK), Subject str255, Content text?, DueAt dt?, DoneAt dt?, OwnerUserId id, OutcomeCode code?, Source enum(USER,SYSTEM,AI_PROPOSAL)='USER', AiProposalId id?` | CHECK ít nhất một trong Customer/Lead/Opportunity |
| `LeadSource` | ten | `SourceCode code, SourceName name, Channel code, ApiKeyHash bin32?, ApiKeyPrefix str12?, AllowedOriginsJson json?, RateLimitPerMinute int=60, IsActive bit` | Nguồn nhận lead công khai (06) |
| `DuplicateCandidate` | ten | `EntityType enum(LEAD,CUSTOMER), LeftId id, RightId id, MatchKeys str200, Score pct, Status enum(OPEN,MERGED,DISMISSED)='OPEN', ResolvedBy id?, ResolvedAt dt?` | U(EntityType, LeftId, RightId), CHECK LeftId < RightId |
| `CustomerMerge` | log | `SurvivorId id, MergedId id, FieldDecisionsJson json, MergedBy id` | Gộp có lịch sử, không xóa |

## 7. Schema `sal` – Bán hàng (M09, đợt E2)

| Bảng | Loại | Cột | Ràng buộc |
|---|---|---|---|
| `Transaction` | biz | `TransactionNo code, ProjectId id >prj.Project, SubdivisionId id >prj.Subdivision, PropertyId id >prop.Property, PrimaryCustomerId id >crm.Customer, SalesChannel enum(DIRECT,AGENCY), AgencyPartnerId id? >core.Partner, SalesUserId id >core.AppUser, OpportunityId id?, Status enum(QUEUED,HOLD,BOOKED,DEPOSITED,CONTRACT_DRAFTING,CONTRACT_SIGNED,HANDED_OVER,CERTIFIED,COMPLETED,EXPIRED,RELEASED,CANCELLED,TERMINATED,SWAPPED_OUT), IsActive bit, DealGroupId id?, StatusChangedAt dt, PriceListLineId id? >prop.PriceListLine, AcceptedQuotationId id?, ContractId id?, SwappedFromTransactionId id? >sal.Transaction, CurrencyCode str3='VND', CloseReason str1000?` | U(TenantId, TransactionNo). **U(PropertyId) WHERE IsActive = 1 AND IsDeleted = 0** (ADR-004). CHECK `IsActive = CASE WHEN Status IN ('QUEUED','EXPIRED','RELEASED','CANCELLED','TERMINATED','SWAPPED_OUT') THEN 0 ELSE 1 END` – danh sách inactive gồm cả `QUEUED` (giữ chỗ xếp hàng, BQ-36). `ContractId` = HĐ mua bán chính (không phải thỏa thuận cọc). `DealGroupId` nhóm giao dịch mua nhiều căn (BQ-67). CHECK `SalesChannel='AGENCY' ⇔ AgencyPartnerId IS NOT NULL` |
| `TransactionStatusHistory` | log | `TransactionId id, FromStatus, ToStatus, Reason str1000?, ChangedBy id, SourceType code?, SourceId id?` | |
| `TransactionParty` | line | `TransactionId id >sal.Transaction, CustomerId id >crm.Customer, PartyRole enum(BUYER,CO_BUYER,REPRESENTATIVE,AUTHORIZED_PERSON,GUARANTOR), OwnershipPct pct?, ValidFrom dt, ValidTo dt?, ContractTransferId id?` | Bên hiện hành = `ValidTo IS NULL`; tổng `OwnershipPct` của BUYER+CO_BUYER hiện hành = 100 (service) |
| `Hold` | biz | `TransactionId id >sal.Transaction, HoldNo code, HeldAt dt, ExpiresAt dt, QueuePosition smallint=1, HoldAmount money=0, Status enum(ACTIVE,CONVERTED,EXPIRED,RELEASED)='ACTIVE', ReleasedBy id?, ReleaseReason str500?` | CHECK `ExpiresAt > HeldAt`; `HoldAmount > 0` chỉ khi `SAL_HOLD_POLICY.allowMoney` (kiểm tra service). Hàng đợi giữ chỗ chỉ khi `queueEnabled` (BQ-36) – hold xếp hàng gắn Transaction trạng thái `QUEUED` (IsActive = 0), chuyển `HOLD` khi lên vị trí 1 |
| `Quotation` | biz | `QuotationNo code, TransactionId id?, ProjectId id, PropertyId id >prop.Property, CustomerId id?, PriceListLineId id >prop.PriceListLine, PaymentPlanTemplateId id >prop.PaymentPlanTemplate, PriceExVat money, DiscountTotal money, NetPriceExVat money, LandValueDeductible money, VatAmount money, MaintenanceFee money, TotalPrice money, ScheduleJson json, RuleVersionsJson json, CalcEngineVersion str20, ValidUntil dt, RequiresApproval bit=0, AcceptedAt dt?, AcceptedChannel enum(IN_PERSON,PORTAL,EMAIL,ZALO)?, AcceptanceEvidenceDocumentId id?, Status enum(DRAFT,PENDING_APPROVAL,ISSUED,ACCEPTED,EXPIRED,SUPERSEDED,CANCELLED,REJECTED)='DRAFT'` | CHECK `NetPriceExVat = PriceExVat - DiscountTotal ≥ 0`, `TotalPrice = NetPriceExVat + VatAmount + MaintenanceFee`. Số tiền chỉ do `QuotationCalculator` sinh (không nhận từ client) |
| `QuotationPolicyLine` | line | `QuotationId id >sal.Quotation, SalesPolicyId id >prop.SalesPolicy, PolicyVersionNo int, ApplyOrder smallint, BaseAmount money, Amount money, Description str500` | |
| `Deposit` | biz | `TransactionId id >sal.Transaction, DepositNo code, AgreementContractId id? >ctr.Contract, Amount money, DueDate date, SignContractBy date, PaidAmount money=0, Status enum(PENDING_PAYMENT,PAID,APPLIED,REFUND_PENDING,REFUNDED,FORFEITED,CANCELLED)='PENDING_PAYMENT'` | CHECK `PaidAmount ≤ Amount`. Tiền thực nhận đi qua `pay.ReceiptVoucher` + `col.InstallmentAllocation` (đợt cọc là Installment đặc biệt – §9) |
| `Cancellation` | biz | `CancellationNo code, TransactionId id >sal.Transaction, CancelType enum(CUSTOMER_REQUEST,PAYMENT_DEFAULT,DEVELOPER_DECISION,SWAP,HOLD_RELEASE,OTHER), Reason str2000, CollectedAmount money, PenaltyAmount money=0, RefundAmount money=0, Status enum(DRAFT,PENDING_APPROVAL,APPROVED,REJECTED,COMPLETED)='DRAFT', ApprovedAt dt?` | CHECK `RefundAmount + PenaltyAmount ≤ CollectedAmount`. Workflow `TRANSACTION_CANCEL`. Hoàn tiền thực hiện ở M12 |
| `UnitSwap` | biz | `SwapNo code, FromTransactionId id >sal.Transaction, ToTransactionId id >sal.Transaction, TransferredAmount money, Status enum(DRAFT,PENDING_APPROVAL,APPROVED,REJECTED,COMPLETED)` | Workflow `UNIT_SWAP` |
| `ContractTransfer` | biz | `TransferNo code, TransactionId id >sal.Transaction, ToPartiesJson json, TransferFee money=0, EffectiveAt dt?, DocumentId id?, Status enum(DRAFT,PENDING_APPROVAL,APPROVED,REJECTED,COMPLETED)` | Chuyển nhượng HĐ: giữ nguyên Transaction và lịch sử thanh toán; đóng `TransactionParty` cũ, mở mới |
| `SalesTarget` | biz | `ProjectId id?, OwnerType enum(USER,TEAM,AGENCY), OwnerRef code, PeriodYm int, TargetUnits int?, TargetValue money?` | U(LegalEntityId, ProjectId, OwnerType, OwnerRef, PeriodYm) |

## 8. Schema `ctr` – Hợp đồng phía bán (M11, đợt E3)

| Bảng | Loại | Cột | Ràng buộc |
|---|---|---|---|
| `ContractTemplate` | ten | `TemplateCode code, TemplateName name, ContractKind enum(DEPOSIT_AGREEMENT,SALE_APARTMENT,SALE_HOUSE,LAND_USE_TRANSFER,LEASE,LEASE_PURCHASE,TRANSFER_AGREEMENT,APPENDIX,LIQUIDATION), PropertyTypeId id?, ProjectId id?, VersionNo int, DocumentId id >doc.Document, MergeFieldsJson json, EffectiveFrom date, EffectiveTo date?, Status enum(DRAFT,PENDING_APPROVAL,APPROVED,RETIRED,REJECTED)` | U(TenantId, TemplateCode, VersionNo). Pháp chế duyệt (workflow `CONTRACT_TEMPLATE`) |
| `Contract` | biz | `ContractNo code, Direction enum(SALE,PURCHASE)='SALE', ContractKind enum(DEPOSIT_AGREEMENT,SALE_APARTMENT,SALE_HOUSE,LAND_USE_TRANSFER,LEASE,LEASE_PURCHASE,TRANSFER_AGREEMENT,APPENDIX,LIQUIDATION), SubdivisionId id?, SalesUserId id?, AgencyPartnerId id?, TransactionId id? >sal.Transaction, ProjectId id >prj.Project, PropertyId id? >prop.Property, ParentContractId id? >ctr.Contract, TemplateId id? >ctr.ContractTemplate, QuotationId id?, ContractValueExVat money, LandValueDeductible money=0, VatAmount money, MaintenanceFee money=0, ContractValueIncVat money, SignedDate date?, EffectiveDate date?, SignatureMethod enum(WET,DIGITAL)?, SignerUserId id?, CurrentVersionNo int=1, GeneratedDocumentId id?, SignedDocumentId id?, Status enum(DRAFT,CHECKING,LEGAL_REVIEW,PENDING_APPROVAL,APPROVED,SENT_FOR_SIGNING,SIGNED,LIQUIDATED,TERMINATED,CANCELLED)='DRAFT'` | U(LegalEntityId, ContractNo). Với SALE (không phải phụ lục): **U(TransactionId, ContractKind) WHERE Status NOT IN ('CANCELLED') AND ParentContractId IS NULL**. CHECK `ContractValueIncVat = ContractValueExVat + VatAmount`. `SignerUserId` phải có `core.SigningAuthority` hiệu lực (service) |
| `ContractVersion` | line | `ContractId id >ctr.Contract, VersionNo int, DocumentId id >doc.Document, ContentSha256 bin32, ChangeNote str1000?` | U(ContractId, VersionNo) |
| `ContractCheck` | log | `ContractId id, VersionNo int, CheckCode code, Result enum(PASS,WARN,FAIL), DetailJson json, CheckedByType enum(SYSTEM,USER,AI_AGENT), CheckedById id?` | Mã kiểm tra: `PARTY_MATCH, PROPERTY_AVAILABLE, PRICE_MATCH_QUOTATION, POLICY_VALID, SCHEDULE_MATCH, PAYMENT_CAPS, SALES_GATE_CONTRACT, SIGNING_AUTHORITY, FOREIGN_ELIGIBILITY, TEMPLATE_CURRENT`. Không trình duyệt được khi còn FAIL |
| `SignatureRequest` | biz | `ContractId id >ctr.Contract, ProviderCode code, ExternalRef str200?, Status enum(CREATED,SENT,PARTIALLY_SIGNED,COMPLETED,DECLINED,EXPIRED,FAILED), SentAt dt?, CompletedAt dt?` | Tích hợp ký số (BQ-40) |

## 9. Schema `col` & `pay` – Lịch thanh toán và thu tiền (M12, đợt E3)

`pay` (port ConBase: `BankAccount`, `BankConnection`, `BankStatement/Line`, `BankWebhookEvent`, `ReceiptVoucher`, `ReceiptRefund`, `CashVoucher`)
thuộc quyền sở hữu module Collection. Bổ sung:

| Bảng | Loại | Cột | Ràng buộc |
|---|---|---|---|
| `col.PaymentSchedule` | biz | `ScheduleNo code, ContractId id? >ctr.Contract, TransactionId id >sal.Transaction, ProjectId id, SubdivisionId id, SalesUserId id, AgencyPartnerId id?, VersionNo int, IsCurrent bit, TemplateId id?, TemplateVersionNo int?, TotalAmount money, CapCheckJson json, Status enum(DRAFT,ACTIVE,SUPERSEDED,CLOSED)='DRAFT', SupersedeReason str1000?` | **U(TransactionId) WHERE IsCurrent = 1**. Lịch đặt cọc tạo trước HĐ (ContractId NULL), thay bằng lịch HĐ khi ký (đợt cọc được chuyển sang lịch mới với số đã thu) |
| `col.Installment` | line | `ScheduleId id >col.PaymentSchedule, LegalEntityId id, ProjectId id, SeqNo smallint, InstallmentName str255, Component enum(DEPOSIT,PRINCIPAL,MAINTENANCE_FEE,CERTIFICATE_FEE,LATE_INTEREST,OTHER), TriggerType enum(ON_SIGNING,DAYS_AFTER_SIGNING,FIXED_DATE,MILESTONE,ON_HANDOVER,ON_CERTIFICATE,ON_DEPOSIT,MANUAL), MilestoneId id? >prj.Milestone, PlannedDueDate date?, DueDate date?, GraceDays smallint=0, AmountDue money, PrincipalExVat money=0, VatAmount money=0, AmountPaid money=0, AmountWaived money=0, OutstandingAmount AS (AmountDue - AmountPaid - AmountWaived) PERSISTED, Status enum(NOT_DUE,DUE,PARTIALLY_PAID,PAID,OVERDUE,WAIVED,CANCELLED)='NOT_DUE', InvoiceRequired bit=1, ArInvoiceId id?` | U(ScheduleId, SeqNo). CHECK `AmountPaid + AmountWaived ≤ AmountDue`, `AmountDue > 0`; với Component PRINCIPAL: `PrincipalExVat + VatAmount = AmountDue` (phục vụ trần thu theo giá chưa VAT và hóa đơn từng đợt). Đợt `DEPOSIT` chỉ sinh từ `sal.Deposit` (TriggerType ON_DEPOSIT). Chỉ mục (Status, DueDate) INCLUDE(OutstandingAmount) cho job đến hạn/quá hạn |
| `col.InstallmentAllocation` | line | `ReceiptVoucherId id >pay.ReceiptVoucher, LegalEntityId id, ProjectId id, InstallmentId id >col.Installment, Amount money, AllocatedAt dt, ReversalOfId id? >col.InstallmentAllocation` | Append-only về nghĩa (đảo bằng dòng âm). Cập nhật `AmountPaid` có điều kiện `WHERE AmountPaid + @x + AmountWaived ≤ AmountDue` (kế thừa mẫu ConBase). Σ phân bổ ≤ số tiền phiếu thu (CHECK qua cột tổng trên phiếu) |
| `col.VirtualAccount` | biz | `BankConnectionId id >pay.BankConnection, AccountNo str50, TransactionId id >sal.Transaction, CustomerId id, Status enum(ACTIVE,CLOSED)` | U(BankConnectionId, AccountNo). Sao kê về VA → tự gợi ý phân bổ (người xác nhận nếu chưa khớp chắc chắn) |
| `col.LateInterestAccrual` | biz | `InstallmentId id >col.Installment, FromDate date, ToDate date, Days int, BaseAmount money, AnnualRatePct pct, Amount money, RuleVersionId id, Status enum(ACCRUED,BILLED,WAIVED,PAID,CANCELLED)='ACCRUED', BilledInstallmentId id?` | U(InstallmentId, FromDate). Không chồng khoảng (service). Lãi chỉ thành khoản phải thu khi được lập thành Installment `LATE_INTEREST` (người duyệt) |
| `col.Waiver` | biz | `WaiverNo code, InstallmentId id?, LateInterestAccrualId id?, Amount money, Reason str2000, Status enum(DRAFT,PENDING_APPROVAL,APPROVED,REJECTED)` | Workflow `COLLECTION_WAIVER`; CHECK đúng một mục tiêu |
| `col.DunningAction` | biz | `InstallmentId id >col.Installment, Stage enum(PRE_DUE,DUE,OVERDUE_1,OVERDUE_2,FINAL_NOTICE), Channel enum(SMS,ZALO,EMAIL,CALL,LETTER), TemplateCode code, ContentSnapshot text?, ScheduledAt dt, SentAt dt?, Status enum(PLANNED,PENDING_APPROVAL,APPROVED,SENT,FAILED,CANCELLED), ApprovedBy id?, AiProposalId id?, Outcome code?` | U(InstallmentId, Stage, Channel). Gửi tự động chỉ với Stage được tenant bật L5 |
| `pay.ReceiptVoucher` (mở rộng) | biz | + `PayerCustomerId id?, TransactionId id?, VirtualAccountId id?, ReceiptChannel enum(BANK_TRANSFER,VIRTUAL_ACCOUNT,CASH,POS,LOAN_DISBURSEMENT,OFFSET,OTHER), LoanDisbursementRef str100?, AllocatedAmount money=0` | CHECK `AllocatedAmount ≤ Amount` |

Quy tắc trần thu (`COL_PAYMENT_CAPS`) được kiểm tra: (1) khi duyệt mẫu lịch; (2) khi tạo lịch cho HĐ; (3) **khi một đợt chuyển `DUE`** – nếu
đến hạn làm vượt trần do mốc bàn giao/GCN chưa đạt, đợt giữ `NOT_DUE` và sinh cảnh báo `COL_CAP_BLOCKED`.

## 10. ERD tổng quan E1–E3

```mermaid
erDiagram
  LegalEntity ||--o{ Project : "CĐT"
  Project ||--o{ ProjectPhase : ""
  Project ||--o{ Subdivision : ""
  Subdivision ||--o{ Subdivision : "con"
  Project ||--o{ Milestone : ""
  Subdivision ||--o{ SalesGateCheck : ""
  Subdivision ||--o{ SalesGateDecision : ""
  LegalDocument }o--|| Project : ""
  SalesGateCheck }o--o| LegalDocument : "căn cứ"
  Subdivision ||--o{ Property : ""
  PropertyType ||--o{ Property : ""
  PriceList ||--o{ PriceListVersion : ""
  PriceListVersion ||--o{ PriceListLine : ""
  Property ||--o{ PriceListLine : ""
  Project ||--o{ SalesPolicy : ""
  PaymentPlanTemplate ||--o{ PaymentPlanTemplateLine : ""
  Customer ||--o{ CustomerIdentity : ""
  Customer ||--o{ CustomerContactPoint : ""
  Customer ||--o{ CustomerEntityLink : ""
  Customer ||--o{ Consent : ""
  Customer ||--o{ Lead : ""
  Customer ||--o{ Opportunity : ""
  Property ||--o{ Transaction : "≤1 IsActive"
  Customer ||--o{ TransactionParty : ""
  Transaction ||--o{ TransactionParty : ""
  Transaction ||--o{ Hold : ""
  Transaction ||--o{ Quotation : ""
  Quotation ||--o{ QuotationPolicyLine : ""
  Transaction ||--o{ Deposit : ""
  Transaction ||--o{ Contract : ""
  Contract ||--o{ ContractVersion : ""
  Contract ||--o{ ContractCheck : ""
  Transaction ||--o{ PaymentSchedule : "1 IsCurrent"
  PaymentSchedule ||--o{ Installment : ""
  Milestone ||--o{ Installment : "kích hoạt"
  ReceiptVoucher ||--o{ InstallmentAllocation : ""
  Installment ||--o{ InstallmentAllocation : ""
  Installment ||--o{ LateInterestAccrual : ""
  Installment ||--o{ DunningAction : ""
  Transaction ||--o{ Cancellation : ""
```

## 11. View báo cáo (`rpt`) cho E1–E3

Mỗi view có `TenantId, LegalEntityId, ProjectId` (bắt buộc cho phạm vi), loại bản ghi xóa mềm, không chứa cột `*Enc`.

| View | Grain | Trường chính |
|---|---|---|
| `rpt.vw_Property` | 1 dòng/sản phẩm | dự án, phân khu, loại, diện tích, 7 chiều trạng thái (doc 10), giá niêm yết hiện hành (ex/inc VAT), ngày mở bán |
| `rpt.vw_PropertyStatusEvent` | 1 dòng/lần đổi trạng thái | từ–đến, ngày, giao dịch → tính hấp thụ/tồn theo thời điểm |
| `rpt.vw_Lead` | 1 dòng/lead | nguồn, chiến dịch, đại lý, trạng thái, ngày tạo/chuyển đổi, người phụ trách (không SĐT) |
| `rpt.vw_Transaction` | 1 dòng/giao dịch | kênh, đại lý, sale, trạng thái, ngày giữ chỗ/cọc/ký, giá trị HĐ ex/inc VAT, chiết khấu |
| `rpt.vw_Contract` | 1 dòng/HĐ | loại, ngày ký, giá trị, trạng thái, phụ lục |
| `rpt.vw_Installment` | 1 dòng/đợt | thành phần, hạn, phải thu, đã thu, miễn giảm, còn lại, số ngày quá hạn, nhóm tuổi nợ |
| `rpt.vw_CollectionReceipt` | 1 dòng/phân bổ | ngày thu, số tiền, đợt, giao dịch, kênh thu |

Chỉ tiêu tương ứng: `07-METRIC-DICTIONARY.md`.

## 12. Chỉ mục & hiệu năng trọng yếu

| Truy vấn nóng | Chỉ mục |
|---|---|
| Giỏ hàng theo dự án/phân khu/trạng thái | `prop.Property (TenantId, ProjectId, SubdivisionId, SalesStatus) INCLUDE (PropertyCode, PropertyTypeId, NetAreaM2, Direction)` |
| Giữ chỗ cạnh tranh | unique lọc `sal.Transaction(PropertyId) WHERE IsActive=1` + `UPDLOCK, ROWLOCK` trên `prop.Property` |
| Job hết hạn giữ chỗ | `sal.Hold (Status, ExpiresAt)` lọc `Status='ACTIVE'` |
| Job đến hạn/quá hạn | `col.Installment (Status, DueDate)` INCLUDE (OutstandingAmount) |
| Chống trùng khách | `crm.CustomerContactPoint (TenantId, Channel, ValueHash)`, `crm.CustomerIdentity` unique hash, `crm.Lead (TenantId, PhoneHash)` |
| Phân bổ tiền | `col.InstallmentAllocation (InstallmentId)`, `(ReceiptVoucherId)` |

## 13. Nhật ký thay đổi

| Ngày | Phiên bản | Nội dung |
|---|---|---|
| 16/12/2026 | 0.8 (Phase 3 sprint 7) | Schema `lgl` lát 1: `LegalDocumentType` (ten), `LegalDocument` (biz; trạng thái DRAFT/VERIFIED/EXPIRED/SUPERSEDED/REVOKED, `DocumentId` tệp scan, người xác minh), `SalesGateCheck` (biz; một dòng cho mỗi mức × mã yêu cầu của phân khu, người chuẩn bị/xác nhận), `SalesGateDecision` (biz; mức nguồn/đích, snapshot danh mục, phiên bản quy tắc). `prop`: `PriceList` (biz), `PriceListVersion` (biz; hiệu lực, tổng, `RuleVersionsJson`), `PriceListLine` (line; đơn giá, giá chưa VAT, giá trị QSDĐ được trừ, cơ sở VAT, VAT, giá gồm VAT, phí bảo trì, tổng). V106: quyền theo đối tượng (DENY DELETE trừ dòng giá), trigger bất biến/chuyển trạng thái cho văn bản, quyết định cổng, phiên bản giá, dòng giá; thủ tục `prj.usp_SetSalesGateLevel` |
| 16/12/2026 | 0.9 (Phase 3 sprint 8) | `prop`: `SalesPolicy` (biz; mã/phiên bản theo dự án, loại, hiệu lực ngày, ưu tiên, cộng dồn/nhóm, `ConditionJson`/`CalculationJson` theo DSL 03 §5, `MaxValuePct`, trình/duyệt/ngừng), `PaymentPlanTemplate` (biz; loại STANDARD/FAST/BANK_LOAN/CUSTOM, hiệu lực, `CapCheckJson`, trình/duyệt/ngừng), `PaymentPlanTemplateLine` (line; thời điểm đến hạn, cơ sở tính, tỷ lệ/số tiền, thành phần, ân hạn; CHECK theo loại). V107: DENY DELETE, trigger chuyển trạng thái/bất biến sau DRAFT, dòng mẫu chỉ ghi khi nháp |
| 16/12/2026 | 1.0 (Phase 3 sprint 9) | Schema `crm` lát 1 (ADR-016): `Customer`, `CustomerIdentity`, `CustomerContactPoint` (+`IsActive`: ngừng dùng thay vì xóa), `CustomerProjectLink`, `CustomerEntityLink`, `Consent`, `Lead` (+`StatusReason`, `Note`; FK `AssignedUserId`, `DuplicateOfLeadId`; CHECK bộ ba Enc/Hash/Masked đi cùng nhau, lý do khi UNQUALIFIED/LOST), `Opportunity` (+`LeadId`), `Activity`, `DuplicateCandidate`, `PiiReveal` (log, mới – hạn mức xem PII). `PartnerId`/`OwnerAgencyPartnerId`/`AgencyPartnerId` chưa có FK (chưa có `core.Partner`). V108: grant, DENY DELETE, DENY UPDATE cột bản mã/băm, trigger rút đồng ý một lần và máy trạng thái lead, sequence mã KH/LD/CH. Chưa tạo `LeadSource`, `CustomerMerge` |
| 16/12/2026 | 1.1 (Phase 3 sprint 10) | Schema `sal` lát 1 (ADR-017): `Transaction` (biz; U(PropertyId) WHERE IsActive=1 AND IsDeleted=0; CHECK kênh ⇔ đại lý, VND, đã đóng phải có lý do), `TransactionStatusHistory` (log), `TransactionParty` (line; U đang hiệu lực theo khách+vai trò), `Hold` (+`ExtendedCount`, `ClosedAt`, `RuleVersionId`), `Quotation` (+`DiscountPctOfList`, `InputJson`, `ScheduleJson`, `CapCheckJson`, `RuleVersionsJson`, `CalculatedAt`, `ValidUntil`, `ApproverRole`, người/thời điểm phát hành/duyệt/chấp nhận, `CancelReason`; CHECK đồng nhất số tiền; U một báo giá ACCEPTED mỗi giao dịch), `QuotationPolicyLine` (line), `Deposit` (+`QuotationId`, `RuleVersionId`; `SignContractBy ≥ DueDate`; U một cọc PENDING_PAYMENT/PAID mỗi giao dịch). V109: grant, DENY DELETE/UPDATE cột, trigger 51080–51086, sequence GD/GC/BG/DC; `prop.usp_ApplyPropertyStatus` thêm `@TransactionId` (51034). Chưa tạo `HoldQueue`, `DepositSchedule`, `Swap/Transfer` |
| 16/12/2026 | 1.2 (Phase 3 sprint 11) | Schema `sal` lát 3 (ADR-018): `Cancellation` (biz; số HG, loại hủy, trạng thái lúc lập, `CollectedAmount/PenaltyAmount/RefundAmount` chỉ M12 ghi; U một đề nghị mở mỗi giao dịch; CHECK phạt+hoàn ≤ đã thu, người duyệt ≠ người lập) và `UnitSwap` (biz; số DCN, giao dịch/căn nguồn – đích, giá nguồn đã chấp nhận, báo giá và giá đích, biến thể duyệt, `TransferredAmount`; U giao dịch đích, U một đề nghị mở mỗi nguồn). V110: DENY DELETE/UPDATE cột, trigger 51087–51090, sequence `CancellationNo`/`SwapNo`, `TR_Transaction_Transition` thêm HOLD → SWAPPED_OUT |
| 16/12/2026 | 1.3 (Phase 3 sprint 12) | Schema `pay` và `col` lát 1 (ADR-019): `pay.ReceiptVoucher` (biz; số PT, kênh, ngày nhận, số tiền, đã phân bổ, mã giao dịch ngân hàng duy nhất theo kênh khi chưa hủy, CHECK người xác nhận ≠ người lập, chỉ phiếu CONFIRMED có phân bổ), `col.PaymentSchedule` (biz; số LT, loại DEPOSIT/CONTRACT, phiên bản, U một lịch hiện hành mỗi giao dịch), `col.Installment` (biz; thành phần, mốc, đợt cọc gắn `SourceDepositId`, đã thu + miễn ≤ phải thu), `col.InstallmentAllocation` (biz; dòng âm khi đảo). V111: DENY DELETE, DENY UPDATE cột tiền/định danh, DENY ghi phân bổ; trigger 51091–51092; thủ tục `col.usp_AllocateReceipt`, `sal.usp_SyncDepositPaid`; sequence `pay.ReceiptNo`, `col.ScheduleNo` |
| 16/12/2026 | 1.4 (Phase 3 sprint 13) | Schema `ctr` lát 1 (ADR-020): `ctr.ContractTemplate` (mã + phiên bản, loại HĐ, hiệu lực, tệp, DRAFT/PENDING_APPROVAL/APPROVED/REJECTED/RETIRED), `ctr.Contract` (số HĐ, giao dịch, giá trị chép từ báo giá – `ContractValueIncVat` = chưa VAT + VAT, không gồm phí bảo trì; phiên bản hiện hành/đã duyệt; dấu vết người soạn/rà soát/duyệt/ghi nhận/xác nhận ký; một HĐ đang mở mỗi giao dịch), `ctr.ContractVersion` (tệp, ảnh chụp JSON, SHA-256; chỉ ghi thêm), `ctr.ContractCheck` (lần chạy, mã, kết quả, ngày tính). `core.SigningAuthority` thêm trạng thái/duyệt/thu hồi. V112: DENY UPDATE `ContractVersion`/`ContractCheck`, DENY cột giá trị; trigger 51096–51101; sequence `ctr.ContractNo`; thủ tục `col.usp_MoveDepositInstallments` |
| 17/12/2026 | 1.5 (Phase 3 sprint 14) | `col.InstallmentAllocation` thêm `Method` (DEPOSIT_SINGLE/RULE/MANUAL/REVERSAL), `RuleVersionId` (bắt buộc với RULE), `Note` (bắt buộc với REVERSAL), U lọc `ReversalOfId` (mỗi dòng đảo một lần) – ADR-021. V113: trigger 51092 cho đợt PAID mở lại khi bị đảo, `col.usp_AllocateReceipt` nhận cách phân bổ và chỉ nhận đợt của lịch hiện hành, thủ tục `col.usp_ReverseAllocation` (51102) |
| 17/12/2026 | 1.6 (Phase 3 sprint 15) | Schema `hdo` lát 1 (ADR-022, theo 10 §7.2): `HandoverPlan` (biz; số KHBG, dự án, khoảng ngày, DRAFT/PENDING_APPROVAL/APPROVED/IN_PROGRESS/COMPLETED/CANCELLED, CHECK người duyệt ≠ người lập), `HandoverItem` (biz; kế hoạch, căn, giao dịch, HĐ, khách, lần thứ, trạng thái theo 10 §8.1, hẹn/thông báo/kiểm tra, U(PropertyId) WHERE IsActive=1), `HandoverItemStatusHistory` (log), `EligibilityCheck` (biz; số lần, ngày tính, PASS/FAIL/INCOMPLETE, số thiếu, phiên bản quy tắc tài chính, CHECK người xác nhận ≠ người lập), `EligibilityCheckResult` (line; bất biến), `HandoverMinutes` (biz; số BBBG, số liệu bàn giao, người ký CĐT + thẩm quyền ký, `WET_SCANNED`, tệp đã ký, ảnh chụp dữ liệu, U một biên bản SIGNED mỗi lần). V114: sequence, trigger 51110–51115, DENY DELETE/UPDATE cột bất biến |
| 18/12/2026 | 1.7 (Phase 3 sprint 16) | Schema `hdo` lát 2 (ADR-023, V115): `DefectCategory`, `ChecklistTemplate`/`ChecklistTemplateItem` (phiên bản, sửa khi DRAFT), `Inspection`/`InspectionResult`, `Defect` (9 trạng thái, CHECK người nghiệm thu ≠ người sửa cuối), `DefectAction` (log), `Photo` (log); `HandoverMinutes` + `OutstandingDefectIdsJson`, `RemediationCommitment`; trạng thái `HANDED_OVER_WITH_DEFECTS`; thủ tục `prop.usp_AdjustOpenDefectCount`. | Claude |
| 18/12/2026 | 1.8 (Phase 3 sprint 17) | Schema `agy` lát 1 (ADR-024, V116): `AgencyPartner` (ten; MST duy nhất, kích hoạt ≠ người lập), `AgencyContract` (biz; U(PartnerId, ProjectId) khi còn sống, điều khoản hoa hồng JSON đóng băng khi trình, duyệt workflow `AGENCY_CONTRACT`), `DistributionAllocation` (line; căn hoặc phân khu, độc quyền, thu hồi thay vì xóa). | Claude |
| 18/12/2026 | 1.9 (Phase 3 sprint 18) | Schema `rpt` (ADR-025, V117): chỉ view đọc cho bảng điều hành (`vw_Property`, `vw_TransactionEvent`, `vw_Contract`, `vw_Installment`, `vw_CollectionReceipt`, `vw_Lead`, `vw_HandoverItem`, `vw_HandoverDefect`), không bảng, không PII; runtime chỉ SELECT. | Claude |
| 18/12/2026 | 2.0 (Phase 3 sprint 19) | Schema `mkt` lát 1 (ADR-026, V118): `Campaign` (biz; mã + UTM duy nhất, DRAFT → ACTIVE ⇄ PAUSED → ENDED / CANCELLED, ngân sách kế hoạch chỉ theo dõi), `CampaignCost` (line; chi phí quản trị, chỉ hủy, không bút toán); `crm.Lead.CampaignId` có FK + chỉ mục, gán khi tạo và không đổi (trigger 51132, DENY UPDATE cột). | Claude |
| 18/12/2026 | 2.1 (Phase 3 sprint 20) | Schema `cs` lát 1 (ADR-027, V119): `Ticket` (biz; khách của pháp nhân, dự án/căn tùy chọn, hạn SLA cố định khi tạo, đóng cần kênh xác nhận của khách, mở lại có đếm; trigger 51140), `TicketActivity` (line, chỉ thêm); thủ tục `prop.usp_AdjustOpenComplaintCount`. | Claude |
| 18/12/2026 | 2.2 (Phase 3 sprint 23) | Schema `gl` lát 1 (ADR-030, V120): `Account` (biz; tài khoản do doanh nghiệp khai báo, cây cấp trên tổng hợp, khóa loại khi đã dùng – 51150), `FiscalPeriod` (biz; tháng, không chồng lấn, khóa là cuối cùng – 51151), `JournalEntry` (biz; DRAFT → SUBMITTED → POSTED, ghi sổ bởi người thứ hai, kỳ mở, cân đối – 51152..51154; đảo bút toán duy nhất), `JournalLine` (line; chỉ đổi khi nháp – 51155); sequence `gl.EntryNo`. | Claude |
| 18/12/2026 | 2.3 (Phase 3 sprint 24) | Schema `pur` lát 1 (ADR-031, V121): `Supplier` (biz; MST duy nhất trong pháp nhân, chặn có lý do), `PurchaseRequest` (biz; workflow PURCHASE_REQUEST, nội dung cố định khi trình – 51160), `PurchaseRequestLine` (line; 51161), `PurchaseOrder` (biz; từ đề nghị đã duyệt, phát hành bởi người thứ hai, NCC đang hoạt động, trong dự toán – 51162..51164), `PurchaseOrderLine` (line; số đã nhận chỉ tăng – 51165), `GoodsReceipt` + `GoodsReceiptLine` (chỉ thêm); sequence `pur.DocNo`. | Claude |
| 18/12/2026 | 2.4 (Phase 3 sprint 25) | Schema `bud` lát 1 (ADR-032, V122): `Budget` (biz; phiên bản theo dự án, workflow BUDGET, tối đa một APPROVED / dự án – unique lọc, duyệt bản mới thì bản cũ SUPERSEDED – 51170), `BudgetLine` (line; mã chi phí duy nhất trong phiên bản, chỉ đổi khi nháp – 51171); sequence `bud.DocNo`. | Claude |
| 18/12/2026 | 2.5 (Phase 3 sprint 26) | Schema `ast` lát 1 (ADR-033, V123): `Asset` (biz; mã duy nhất trong pháp nhân, nguyên giá / ngày ghi tăng / đơn mua không sửa (DENY UPDATE cột), ACTIVE → PENDING_DISPOSAL → DISPOSED | ACTIVE, người duyệt ≠ người đề nghị – 51180), `AssetMovement` (line; nhật ký chỉ thêm). | Claude |
| 18/12/2026 | 2.6 (Phase 3 sprint 27) | Schema `ops` lát 1 (ADR-034, V124): `Milestone` (biz; mã mốc duy nhất theo dự án / phân khu khi chưa hủy, PLANNED → REPORTED (ngày đạt + biên bản) → CONFIRMED bởi người khác người báo cáo – 51190). `col.Installment` thêm `MilestoneCode` (null; chép từ dòng lịch HĐ). | Claude |
| 18/12/2026 | 2.7 (Phase 3 sprint 28) | Schema `land` + `ivm` lát 1 (ADR-035, V125): `land.Parcel` (biz; mã duy nhất trong pháp nhân, xác minh bởi người khác người nhập với tài liệu GCN, sửa dữ liệu pháp lý khi đã xác minh phải bỏ xác minh – 51200), `ivm.InvestmentCase` (biz; workflow INVESTMENT_CASE, số liệu cố định khi trình – 51201), `ivm.CaseParcel` (line; 51202); sequence `ivm.DocNo`. | Claude |
| 16/12/2026 | 0.7 (Phase 3 sprint 6) | Schema `prj` lát 1: `Project` (biz), `ProjectPhase` (biz), `Subdivision` (biz; cây cha–con, CHECK không tự trỏ; `SalesGateLevel` mặc định `CLOSED`, chỉ M05 đổi – DENY UPDATE cho login ứng dụng), `ProjectMember` (line, xóa được khi chưa hiệu lực). Schema `prop` lát 1 theo tài liệu 10: `PropertyType` (ten), `Property` (biz; 7 cột trạng thái + `StatusVersion`, các mốc `*At`, bộ đếm lỗi/bảo hành/khiếu nại, `LockReason`, `ActiveTransactionId`; CHECK mã trạng thái và ràng buộc chéo C01, C02, C05, C06), danh mục hệ thống `PropertyStatusDimension`, `PropertyStatusCode` (seed V105), `PropertyStatusHistory` (log, chỉ ghi thêm). V105: quyền theo đối tượng, trigger trạng thái đầu, thủ tục `prop.usp_ApplyPropertyStatus` là đường ghi trạng thái duy nhất. Chưa có: `PropertyStatusConfig` theo tenant, bảng giá, chính sách bán hàng, mốc tiến độ dự án |
| 16/12/2026 | 0.6 (Phase 3 sprint 5) | Schema `ai` lát 1 (rút gọn từ 09 §2): `Setting` (công tắc tắt AI theo tenant, mặc định tắt), `Provider` (`ApiKeySecretName` – tên bí mật, không phải khóa; `DataResidency`), `ModelCatalog` (`CapabilitiesJson`, đơn giá/MTok, tiền tệ), `ModelProfile` + `ModelProfileFallback` (line; xóa được để thay chuỗi), `DataPolicy` (DRAFT→PENDING_APPROVAL→APPROVED/REJECTED→RETIRED; unique lọc theo bản APPROVED mỗi mức; CHECK người duyệt ≠ người lập; trigger bất biến V104; chưa có cột `LegalEntityId`, `PSEUDONYMIZE`, `AllowedOcrEngines` của 09), `UsageBudget` (giữ chỗ/đã dùng), `Conversation`, và các bảng log chỉ ghi thêm `Message`, `ToolExecution`, `UsageLog`, `GuardrailEvent` |
| 16/12/2026 | 0.5 (Phase 3 sprint 4) | Schema `doc` (nền tảng, thay phần M16 của ConBase ở mức tối thiểu): `Document` (biz – thuộc một pháp nhân; `Category`, `Confidentiality` INTERNAL/PII/LEGAL_CONFIDENTIAL theo 05 §6.3, `CurrentVersionNo`, `Status`), `DocumentVersion` (log – chỉ ghi thêm, DENY UPDATE/DELETE ở V103; `StorageKey` mờ do hệ thống sinh, `Sha256`, `ScanStatus` NOT_SCANNED/CLEAN). Không có bảng liên kết chung: module nghiệp vụ tham chiếu `DocumentId` (như 02 §3–§5 đã thiết kế); `Folder`/`DocumentAccess` của ConBase chưa port. `wf.WorkflowTask` thêm `RemindedAt`, `EscalatedAt` và index (Status, DueAt); `wf.WorkflowHistory.Action` thêm `REMIND`, `ESCALATE` (job SLA, actor rỗng). Schema `[hangfire]` (V103, bảng do Migrator cài qua Hangfire) chỉ login Worker dùng được |
| 16/12/2026 | 0.4 (Phase 3 sprint 3) | Schema `wf` (port ConBase M17, đổi: `Variant` thay chiều chi nhánh/dự án, `LegalEntityId` thay `CompanyId`, `ApproverType` chỉ `ROLE`/`USER`/`TENANT_ADMIN` – chưa có phòng ban/QLDA; `ExcludedUserIdsJson` lưu người bị loại trừ theo SoD; trạng thái nhiệm vụ thêm `DELEGATED`; lịch sử thêm `WITHDRAW`, `COMPLETE`): `WorkflowDefinition`, `WorkflowStep`, `WorkflowInstance`, `WorkflowTask`, `WorkflowHistory` (chỉ ghi thêm – DENY UPDATE/DELETE), `ApprovalDelegation`; định nghĩa đã lưu bất biến trừ ngừng áp dụng (trigger V102). `core.RoleAssignment` thêm `Status` (PENDING_APPROVAL/ACTIVE/REJECTED/CANCELLED), `ApprovedBy`, `ApprovedAt`, CHECK người duyệt ≠ người gán ≠ người được gán. `core.Notification` (thông báo trong ứng dụng). Trước bản phát hành đầu tiên V001–V004 vẫn được sinh lại toàn bộ; CSDL dev cũ cần tạo lại |
| 16/12/2026 | 0.3 (Phase 3 sprint 2) | `core.UserSession` (thay `sec.UserSession` của ConBase; miễn RLS vì refresh token được tra trước khi biết tenant, chỉ Platform.Identity truy vấn): refresh token lưu băm SHA-256, xoay vòng một hàng/phiên với `PreviousTokenHash` để phát hiện dùng lại, `StepUpUntil`, `SecurityStamp`. `core.Permission` thêm `AllowedUserTypes`, `HumanOnly`, `RegisteredAt` (05 §2, §9 #19). `core.AppUser` thêm `PasswordChangedAt` |
| 16/12/2026 | 0.2b | Theo rà soát 05/07: `crm.CustomerProjectLink`; sao chép cột neo phạm vi (`LegalEntityId`, `ProjectId`, `SubdivisionId`, `SalesUserId`, `AgencyPartnerId`) xuống `ctr.Contract`, `col.PaymentSchedule`, `col.Installment`, `col.InstallmentAllocation` để RLS theo pháp nhân áp được trên bảng tiền (bảng `line` có cột neo được áp policy như `biz`); `Contract.ContractKind` thành enum. Quy ước: mọi bảng có nhãn "người lập ≠ người duyệt" (PriceListVersion, SalesPolicy, PaymentPlanTemplate, BusinessRuleVersion, ContractTemplate) có CHECK `ApprovedBy <> CreatedBy` |
| 16/12/2026 | 0.2 | Thay `Property.SalesStatus`/`ConstructionStatus` đơn bằng 7 chiều (doc 10); thêm `QUEUED`, `DealGroupId` cho Transaction; `GraceDays`, `PrincipalExVat`, `VatAmount` cho Installment; cột chấp nhận báo giá; `EmailMasked`/SLA lead; `ReceiptChannel`; bảng `core.IdempotencyRecord`, `core.Operation`, `crm.LeadSource`; mã quy tắc mới. Theo rà soát chéo các tài liệu 03, 06, 09, 10 |

## 14. Câu hỏi mới phát sinh khi thiết kế (đã thêm vào BUSINESS_QUESTIONS)
- **BQ-36** Có hàng đợi giữ chỗ (nhiều khách xếp hàng một căn) hay chỉ một người giữ tại một thời điểm?
- **BQ-37** Khách hàng có dùng chung giữa các pháp nhân trong tập đoàn không (CRM tập đoàn) – cần căn cứ đồng ý xử lý dữ liệu?
- **BQ-38** Khi văn bản căn cứ của cổng mở bán hết hiệu lực, hệ thống tự đóng cổng hay chỉ cảnh báo chờ người quyết định?
- **BQ-39** Đặt cọc: một thỏa thuận đặt cọc có thể chuyển thành HĐ của căn khác (đổi căn trước khi ký) không; tiền cọc xử lý thế nào?
