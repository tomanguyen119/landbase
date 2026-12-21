# 05 – KIỂM TOÁN CƠ SỞ DỮ LIỆU (Agent 09)

> Nguồn số liệu: CSDL tạo mới bằng `LandBase.Migrator` (V001–V004 sinh từ `database/model/landbase.model.mjs` + 61 migration V100–V164) trên
> SQL Server 2022 (máy kiểm thử), truy vấn catalog `sys.*`. Mọi con số dưới đây là kết quả chạy thật, không ước lượng.

## 1. Nghiệp vụ hiện tại (as-implemented) – bản đồ schema

| Schema | Bảng | Có TenantId | Có LegalEntityId | Có rowversion | Có RLS | RLS theo pháp nhân | Nội dung |
|---|---:|---:|---:|---:|---:|---:|---|
| core | 42 | 34 | 6 | 29 | 31 | 2 | tenant, pháp nhân, người dùng, vai trò/quyền, quy tắc, audit, outbox/inbox, idempotency, danh mục, trường tùy chỉnh, công thức, automation, đơn vị hành chính |
| wf | 6 | 6 | 2 | 5 | 6 | 0 | định nghĩa / phiên / nhiệm vụ duyệt, ủy quyền |
| doc | 4 | 4 | 2 | 2 | 3 | 1 | tài liệu, phiên bản, link chia sẻ |
| ai | 15 | 15 | 3 | 9 | 15 | 0 | hội thoại, công cụ, chi phí, chính sách dữ liệu, đánh giá |
| land / ivm | 1 / 4 | 5 | 2 | 5 | 5 | 2 | thửa đất, phương án đầu tư, dòng tiền |
| prj | 4 | 4 | 3 | 4 | 4 | 3 | dự án, giai đoạn, phân khu, thành viên |
| lgl | 4 | 4 | 3 | 4 | 4 | 3 | hồ sơ pháp lý, cổng mở bán (sales gate) |
| prop | 11 | 9 | 5 | 8 | 9 | 5 | sản phẩm, trạng thái đa chiều, bảng giá, chính sách bán hàng, phương thức thanh toán |
| crm | 14 | 14 | 5 | 12 | 14 | 3 | khách hàng (PII mã hóa), đồng ý, lead, cơ hội, trùng lặp |
| sal | 10 | 10 | 7 | 9 | 10 | 7 | giao dịch, giữ chỗ, báo giá, đặt cọc, hủy, đổi căn, khuyến mãi |
| agy | 7 | 7 | 5 | 7 | 7 | 5 | đại lý, hợp đồng phân phối, phân giỏ, hoa hồng |
| mkt | 2 | 2 | 1 | 2 | 2 | 1 | chiến dịch, chi phí |
| ctr | 6 | 6 | 6 | 6 | 6 | 6 | hợp đồng, phiên bản, kiểm tra, mẫu, tài liệu sinh |
| col / pay | 6 / 1 | 7 | 6 | 7 | 7 | 6 | lịch thanh toán, đợt, phân bổ, phạt chậm; phiếu thu |
| fin / gl | 7 / 5 | 12 | 9 | 12 | 12 | 9 | đề nghị chi, chi, quỹ/ngân hàng, sao kê, hoàn tiền; sổ cái |
| bud | 2 | 2 | 1 | 2 | 2 | 1 | ngân sách |
| pur | 10 | 10 | 7 | 10 | 10 | 7 | NCC, đề nghị mua, PO, nhận hàng, hóa đơn NCC |
| ops | 1 | 1 | 1 | 1 | 1 | 1 | mốc thi công |
| ast | 4 | 4 | 2 | 4 | 4 | 2 | tài sản, khấu hao |
| hdo | 14 | 14 | 6 | 11 | 14 | 6 | bàn giao, kiểm tra, lỗi, biên bản |
| cs | 2 | 2 | 1 | 2 | 2 | 1 | ticket CSKH |
| hr | 3 | 3 | 1 | 3 | 3 | 0 | phòng ban, chức danh, hồ sơ nhân viên |
| rpt | 9 | 9 | 1 | 8 | 9 | 1 | dashboard, báo cáo lưu, lịch gửi, mục tiêu |
| hangfire / dbo / sec | 11 / 1 / 1 | 0 | 0 | 0 | 0 | 0 | hạ tầng job, version migration, danh sách miễn RLS |
| **Tổng** | **207** | **184** | **85** | **162** | **180** | **72** | |

Đối tượng khác: **1.048 FK**, **931 index** (361 unique, **137 unique có lọc**), **903 CHECK**, **87 trigger** (chủ yếu chặn chuyển trạng thái / bất
biến tiền / bất biến phiên bản), **23 view** (`rpt.vw_*` cho báo cáo, `crm.vw_CustomerDocumentReference`), **12 stored procedure** (phân bổ / hoàn phân bổ
tiền, chuyển đợt cọc, áp trạng thái sản phẩm, cổng mở bán…), **27 sequence** (số chứng từ), **26 security policy**.

## 2. Nghiệp vụ chuẩn – tiêu chí đánh giá CSDL ERP BĐS

1. Mỗi chứng từ nghiệp vụ có: trạng thái + CHECK miền giá trị, chuyển trạng thái được cưỡng chế (trigger/UPDATE có điều kiện), người tạo/sửa, thời điểm, rowversion, lịch sử.
2. "Một X đang hiệu lực" (một giao dịch sống/căn, một bảng giá ACTIVE/phiên bản, một lịch thanh toán hiện hành/giao dịch, một hợp đồng chưa hủy/giao dịch…) phải là ràng buộc CSDL, không chỉ là kiểm tra ứng dụng.
3. Tiền: kiểu thập phân cố định, không âm, tổng phân bổ ≤ số tiền, đợt không thu vượt, không xóa – chỉ đảo (reversal).
4. Đa công ty: mọi bảng giao dịch mang pháp nhân; cô lập dữ liệu ở CSDL; số chứng từ duy nhất trong tenant.
5. Audit: append-only, không sửa/xóa được bằng tài khoản ứng dụng.
6. Index hỗ trợ mọi FK và mọi đường truy vấn nóng (danh sách, hàng đợi job).

## 3. Kết quả kiểm tra theo tiêu chí

| # | Kiểm tra | Kết quả | Đánh giá |
|---|---|---|---|
| 3.1 | FK thiếu index hỗ trợ (cột đầu index = cột FK, hoặc sau TenantId) – trừ TenantId/CreatedBy/UpdatedBy/DeletedBy | **0** | Đạt |
| 3.2 | Kiểu tiền: cột `*Amount*`/`*Price*` thập phân | 98 cột `decimal(19,4)`, 2 cột `decimal(21,4)`; **0** cột float/real trong bảng người dùng | Đạt |
| 3.3 | Cột `*Json` có `CHECK ISJSON` | 70/74; thiếu: `core.CustomFieldDefinition.DefaultValueJson`, `prop.Property.GeoJson`, `core.AuditLog.BeforeJson/AfterJson` (AuditLog do serializer ghi) | Nhẹ (R-11) |
| 3.4 | Bảng có `CreatedAt` | 193/200 bảng nghiệp vụ; 7 bảng danh mục hệ thống không có (`core.Permission`, `core.BusinessRuleDefinition`, `core.CatalogueType`, `core.IntegrationToken`, `core.AdminUnitRelease`, `prop.PropertyStatusCode/Dimension`) | Chấp nhận (danh mục từ code) |
| 3.5 | Bảng không có rowversion | 32 – đều là nhật ký/lịch sử append-only (`*History`, `*Log`, `ai.Message`, `doc.DocumentVersion`, `core.AuditLog`…) + `core.Tenant`, `core.LegalLimit` | Chấp nhận; `core.Tenant` sửa qua Migrator |
| 3.6 | Bảng có TenantId nhưng không có RLS | 4: `core.AppUser`, `core.UserSession`, `core.ApiClient` (tra cứu trước khi biết tenant – chỉ Platform.Identity truy vấn, kiến trúc test), `doc.ShareLink` (link ẩn danh) – có lý do trong model (`rls: false, rlsReason`) và test `Every_table_with_TenantId_has_a_policy_or_a_documented_exemption` | Đạt |
| 3.7 | Bảng có LegalEntityId nhưng RLS chỉ theo tenant | 13: `ai.Conversation/ToolExecution/UsageLog`, `core.AuditLog`, `core.AutomationExecution`, `core.OutboxMessage`, `wf.WorkflowDefinition/Instance` (LegalEntityId **nullable** – dòng cấp tenant), `core.UserLegalEntity`, `crm.CustomerEntityLink`, `crm.CustomerProjectLink` (bảng liên kết – khách hàng cấp tenant, BQ-37), `doc.ShareLink`, `hr.Department` (workflow cần tra trưởng phòng ở pháp nhân khác – ghi trong model) | Chấp nhận có điều kiện: dịch vụ phải lọc (AuditLogViewer lọc `LegalEntityId IS NULL OR IN @Les`) |
| 3.8 | Unique có lọc "một X đang hiệu lực" | 33 index theo trạng thái (danh sách §3.9) + 104 index unique có lọc `IsDeleted = 0` cho mã/số chứng từ | Đạt |
| 3.9 | Tiền không thể phân bổ vượt | `pay.ReceiptVoucher CHECK (AllocatedAmount <= Amount)`, `col.Installment CHECK (AmountPaid + AmountWaived <= AmountDue)`, trigger `TR_Installment_Insert` (đợt mới không mang tiền), `col.usp_AllocateReceipt` UPDLOCK + UPDATE có điều kiện | Đạt – kiểm chứng T-A09-04 |
| 3.10 | Audit append-only | `DENY UPDATE, DELETE ON core.AuditLog TO landbase_runtime` (V100); test `Runtime_account_cannot_change_schema_security_or_logs` | Đạt |
| 3.11 | FK tham chiếu bảng có TenantId mà **không** gồm TenantId | **855/1.048** FK (184 FK có TenantId) | Rủi ro M (R-03): FK không đi qua RLS, nên toàn vẹn "cùng tenant" của tham chiếu dựa vào việc dịch vụ tra cứu bản ghi cha dưới RLS trước khi ghi. T-A09-02 kiểm mẫu (tạo phân khu dưới dự án tenant khác ⇒ 404, không ghi) |
| 3.12 | Isolation | READ COMMITTED, `READ_COMMITTED_SNAPSHOT = OFF` | Rủi ro M (R-06) |

**3.9 – Index "một X đang hiệu lực" (trích):** `sal.Transaction(PropertyId) WHERE IsActive=1` · `sal.Hold(TransactionId) WHERE Status='ACTIVE'` ·
`sal.Deposit … IN ('PENDING_PAYMENT','PAID')` · `sal.Quotation … ACCEPTED` · `sal.Cancellation / sal.UnitSwap … IN ('DRAFT','PENDING_APPROVAL')` ·
`ctr.Contract … Status<>'CANCELLED'` · `ctr.PaymentMethodChange … PENDING_APPROVAL` · `col.PaymentSchedule … IsCurrent=1` ·
`prop.PriceListVersion … ACTIVE` · `lgl.SalesGateDecision … PENDING_APPROVAL` · `agy.AgencyContract … đang hiệu lực` · `fin.Payment … PAID` ·
`fin.BankStatementLine … MATCHED` · `pay.ReceiptVoucher(BankReference) … chưa hủy` (chống ghi trùng sao kê) · `gl.JournalEntry(SourceId) / (ReversalOfEntryId)` (một bút toán/nguồn, một bút đảo) ·
`hdo.HandoverMinutes … SIGNED` · `hdo.Inspection … IN_PROGRESS` · `bud.Budget … APPROVED` · `rpt.TargetPlan … APPROVED` · `wf.WorkflowInstance … PENDING` ·
`pur.SupplierBankChange … PENDING` · `pur.SupplierInvoice … <> 'REJECTED'` · `ai.AgentPrompt / ai.DataPolicy … ACTIVE/APPROVED`.

**Index trên đường nóng nền tảng (đã kiểm):** `core.OutboxMessage(Status, NextAttemptAt)` + `UX(EventId)`; `core.InboxMessage UX(Handler, EventId)`;
`core.IdempotencyRecord UX(TenantId, UserId, IdemKey)` + `(ExpiresAt)`; `core.AuditLog (TenantId, EntityName, EntityId)`, `(TenantId, CreatedAt)`;
`wf.WorkflowTask (AssigneeUserId, Status)`, `(Status, DueAt)`; `core.RoleAssignment (UserId, Status)`; `sal.Hold (Status, ExpiresAt)`; `col.Installment (Status, DueDate)`.
Không phát hiện thiếu index trên đường nóng.

## 4. Quan hệ – trùng lặp dữ liệu – trường thiếu

**Quan hệ:** mô hình phân cấp đúng nghiệp vụ chủ đầu tư: Tenant → Pháp nhân (`core.LegalEntityOwnership` cho sở hữu chéo / tập đoàn) → Dự án
(`prj.Project.LegalEntityId` – **một** pháp nhân/dự án) → Giai đoạn / Phân khu → Sản phẩm → Giao dịch (giữ chỗ → báo giá → cọc → hợp đồng) →
Lịch thanh toán → Đợt → Phiếu thu / phân bổ → Bút toán; Bàn giao gắn sản phẩm + giao dịch. Khách hàng ở cấp tenant, nhìn thấy theo pháp nhân qua
`crm.CustomerEntityLink` (hợp lý cho tập đoàn nhiều công ty dự án dùng chung khách).

**Trùng lặp (phi chuẩn hóa có chủ ý):** `TenantId/LegalEntityId/ProjectId` lặp ở bảng con (ví dụ `col.Installment.ProjectId`, `TransactionId`) để
RLS và truy vấn không cần join – chấp nhận được vì các stored procedure kiểm khớp (`@ile <> @le`, `@itx <> @rtx` ⇒ THROW). `col.Installment.Status` là
giá trị dẫn xuất (từ số tiền & ngày) được job `col-installment-status` cập nhật – có CHECK nhất quán với số tiền (`Status<>'PAID' OR …=AmountDue`).
Không phát hiện bảng trùng chức năng (đã đối chiếu danh sách 207 bảng).

**Dữ liệu / chức năng thiếu so với thực tế kinh doanh BĐS đa mô hình** (đề xuất, chủ phân hệ quyết định – không tự tạo bảng):

| # | Thiếu | Ảnh hưởng | Chủ |
|---|---|---|---|
| D1 | Hóa đơn bán ra (hóa đơn điện tử GTGT cho khách mua) – chỉ có `pur.SupplierInvoice` (đầu vào); quy tắc `TAX_VAT.invoiceTiming` tồn tại nhưng không có bảng hóa đơn | Không theo dõi được nghĩa vụ xuất hóa đơn theo tiến độ thu | A06 |
| D2 | Hợp đồng thuê / lịch tiền thuê / đặt cọc thuê (mô hình cho thuê, quản lý khai thác) | Mô hình 6, 8 (A01) chưa phục vụ được | A01 → A06/A03 |
| D3 | Tin đăng / ký gửi của chủ nhà (môi giới thứ cấp, sàn giao dịch) – `sal.Transaction` chỉ cho hàng sơ cấp của chủ đầu tư | Mô hình 4, 5 chưa phục vụ được | A01 → A05 |
| D4 | Bảo lãnh ngân hàng cho bán nhà hình thành trong tương lai; khoản vay ngân hàng của khách (đã có kênh thu `LOAN_DISBURSEMENT` nhưng không có hồ sơ vay / ngân hàng bảo lãnh) | Điều kiện mở bán & theo dõi giải ngân – **cần đối chiếu văn bản gốc** (Luật KD BĐS 2023) | A04 / A06 |
| D5 | Dự án hợp tác nhiều pháp nhân (BCC / liên doanh): `prj.Project.LegalEntityId` là một giá trị | Phân chia doanh thu/chi phí giữa các bên không mô hình hóa được | A02 (câu hỏi nghiệp vụ) |
| D6 | Hồ sơ cấp Giấy chứng nhận (sổ) cho khách – chỉ có mốc `ON_CERTIFICATE` trong lịch thanh toán | Không theo dõi được tiến độ làm sổ, đợt thu cuối | A04 / A07 |

## 5. Logic sai / đặt sai lớp (xác nhận bằng bằng chứng)

| # | Phát hiện | Bằng chứng | Mức | Xử lý |
|---|---|---|---|---|
| L1 | Kẻ thua khi tranh chấp chạm chốt chặn CSDL nhận **500** (và khóa idempotency treo 24h) thay vì mã nghiệp vụ | `ErrorHandling.cs` chỉ ánh xạ `AppException`; `col.usp_AllocateReceipt` THROW 51094; `ReceiptService.AllocateAsync` kiểm tra trước bằng đọc không khóa (`OpenInstallmentsAsync`, `src/Modules/Collection/LandBase.Modules.Collection/ReceiptService.cs:211-218`) | **Cao** (UX + vận hành: báo động giả "lỗi hệ thống") | **Đã sửa** (ADR-120): `SqlErrorTranslator` + hook trong `AppExceptionHandler`; T-A09-04 |
| L2 | Các bất biến chỉ ở CSDL mà không có mã lỗi trong i18n web | 209 mã THROW (vd. `COL_ALLOCATION_EXCEEDS`, `COL_ALLOCATION_INVALID`…) nay đến được client | Thấp | Đề nghị A10/chủ phân hệ bổ sung `errors.*` trong `vi.json` cho các mã hay gặp |
| L3 | Hàm nhập liệu `Input` nhân bản ở 16 phân hệ (17 bản `RowVersion(string)`) | `src/Modules/*/…/Common.cs` | Thấp | R-09 – đề xuất gom về SharedKernel ở đợt sau |

## 6. SQL injection, nối chuỗi SQL, N+1

- Script quét (chạy lại được): `python3 docs/landcore-audit/tools/sqlscan.py src /tmp/holes.json` – liệt kê mọi lỗ nội suy `{…}` trong chuỗi `$"…"` / `$"""…"""` có từ khóa SQL
  (346 lỗ tại thời điểm kiểm). Phân loại: hằng chuỗi SELECT/cột (`Select`, `Columns`, `where` xây từ mảnh hằng), `SqlCompat.*`, và tên cột/bảng từ whitelist:
  `PropertyService.cs:173-194` (`PropertyStatusRules.Columns`, `SortColumns`), `PropertyService.cs:380`, `AiAdministration.cs:327-339` (switch),
  `WorkflowSlaJob.cs:86` (2 hằng), `PurchaseService.cs:461` (tham số nội bộ), `StudioCompiler.cs:292` / `DashboardService.cs:125` /
  `DynamicDashboardService.cs:582` (kế hoạch truy vấn từ danh mục metric/dataset đã duyệt), `CustomFieldQuery.cs` (tham số `@f{i}`).
  **Không có giá trị người dùng nào được nối vào SQL** – giá trị đều qua tham số Dapper; `LIKE` qua `RepositoryBase.Like` (escape `[ % _`).
- Ghép `Select + where` (dạng lỗi payment-list "SELECT … FROM x" + "WHERE" thiếu khoảng trắng): đã kiểm 30 chỗ ghép bằng `+`
  (`AssetService.cs:198-199`, `OrgService.cs:257-258`, `Payments.cs:206,473`, `PurchaseService.cs:165-166`, …): mảnh `where` đều bắt đầu bằng
  khoảng trắng/xuống dòng ⇒ hợp lệ. Thêm vào đó T-A09-02 gọi **mọi** GET không tham số với người dùng đủ quyền ⇒ không 5xx (bắt được lớp lỗi này khi chạy thật).
- N+1: các danh sách nạp chi tiết theo lô (`IN @ids`); không phát hiện truy vấn trong vòng lặp trên đường nóng đã đọc (Sales, Collection, Property,
  Authorization). Job hoa hồng / trạng thái đợt chạy theo tenant – chấp nhận.

## 7. Audit trail – dòng audit không gắn pháp nhân

115/413 lời gọi `audit.WriteAsync` không truyền `legalEntityId` ⇒ mọi người có `core.audit.view` trong tenant (ở bất kỳ pháp nhân nào) đều
thấy dòng đó. Phần lớn hợp lệ (dữ liệu cấp tenant: vai trò, người dùng, khách hàng, danh mục). Các chỗ **nên** gắn pháp nhân (dữ liệu thuộc dự án/pháp nhân):

| File:dòng | Hành động | Chủ |
|---|---|---|
| `src/Modules/Legal/LandBase.Modules.Legal/SalesGateService.cs:258` | WITHDRAW quyết định cổng mở bán | A04 |
| `src/Modules/Property/LandBase.Modules.Property/PriceListService.cs:404` | RELEASE sản phẩm (mở bán) | A03 |
| `src/Modules/Handover/LandBase.Modules.Handover/InspectionService.cs:204` | COMPLETE kiểm tra bàn giao | A07 |
| `src/Modules/Collection/LandBase.Modules.Collection/PenaltyPolicies.cs:315` | duyệt/hủy chính sách phạt | A06 |
| `src/Modules/Agency/LandBase.Modules.Agency/Commission/CommissionEngine.cs:220` | RECALCULATE hoa hồng | A05 |

## 8. Kiểm thử (đã chạy thật trên SQL Server)

Lớp `tests/LandBase.IntegrationTests/AuditPlatformTests.cs`, lọc `FullyQualifiedName~AuditPlatform_`.

| Test ID | Tiền điều kiện | Dữ liệu | Các bước | Kết quả mong đợi | Kết quả thực tế | Pass/Fail | Lỗi | Hướng xử lý |
|---|---|---|---|---|---|---|---|---|
| T-A09-01 | Tenant + 2 quản trị (step-up) | vai trò `IDEM_*` | POST cùng khóa 2 lần; khác body; lỗi nghiệp vụ rồi sửa; 2 POST đồng thời cùng khóa; quản trị 2 dùng lại khóa | Phát lại cùng id, 1 bản ghi; `IDEMPOTENCY_KEY_REUSED`; lỗi nhả khóa; đồng thời ⇒ 1 bản ghi (kia `IDEMPOTENCY_IN_PROGRESS`/phát lại); khóa theo người dùng | `AuditPlatform_idempotency_key_replays_without_a_second_effect_and_refuses_another_body`: Passed (2 s) – lần chạy 2026-12-21 | Pass | – | – |
| T-A09-02 | 2 tenant, mỗi tenant 1 người dùng giữ **mọi** quyền nội bộ (Critical được quản trị 2 duyệt), step-up | dấu `AUDITMARK…` ở pháp nhân, vai trò, người dùng, dự án, phân khu của tenant A | Tenant A & B gọi mọi GET không tham số (danh sách thật từ `EndpointDataSource`); B đọc/ghi id của A; B gửi header pháp nhân của A | B không bao giờ thấy dấu; không 5xx; 404 khi đọc/ghi id của A, không có dòng chèn chéo; `LEGAL_ENTITY_FORBIDDEN` | `AuditPlatform_tenant_B_never_sees_tenant_A_data_through_any_list_endpoint_and_no_endpoint_answers_500`: Passed (15 s) – 0 rò rỉ, 0 câu trả lời 5xx trên toàn bộ GET không tham số, 404 khi đọc/ghi id tenant A | Pass | – | – |
| T-A09-03 | Tenant, pháp nhân LE1 + LE2, vai trò dự án | dự án P1 (LE1), P2 (LE2) | Người chỉ LE1: header LE2, không header, GET P2, POST với header LE2; người cả hai: không header, header LE2, `ALL`; người có `group_view`: `ALL` đọc và ghi | Từ chối header ngoài membership; không header = pháp nhân mặc định; `ALL` cần `group_view`, chỉ đọc (`LEGAL_ENTITY_REQUIRED` khi ghi) | `AuditPlatform_legal_entity_context_limits_rows_and_refuses_foreign_headers`: Passed (5 s) – lần chạy đầu Fail do **giả định sai của test** (không header ≠ mọi pháp nhân); test sửa theo đúng thiết kế `LegalEntityContext` | Pass | – | – |
| T-A09-04 | Bảng giá duyệt, căn mở bán (cổng HOLD), SAL_HOLD_POLICY, 2 nhân viên bán, 2 thủ quỹ (không phải người bán – SoD), 2 khách | 3 căn; lịch + 1 đợt 100 tr; 2 phiếu thu đã xác nhận | 3 vòng: 2 nhân viên giữ chỗ cùng căn cùng lúc (`Task.WhenAll`); 2 thủ quỹ phân bổ 2 phiếu 100 tr vào cùng đợt cùng lúc; lặp với 60 tr + 60 tr / đợt 100 tr | Mỗi căn đúng 1 giao dịch sống, kẻ thua 409 `SAL_PROPERTY_NOT_AVAILABLE`; phân bổ: đúng 1 thành công, kẻ thua 4xx `COL_ALLOCATION_INVALID` hoặc `COL_ALLOCATION_EXCEEDS`, `AmountPaid` = 100 tr / 60 tr, không vượt | `AuditPlatform_concurrent_holds_and_concurrent_receipt_allocations_never_double_book_or_over_allocate`: **Trước sửa** (dll build 00:50, trước ADR-120): giữ chỗ Pass 3/3 vòng, phân bổ đồng thời ⇒ kẻ thua nhận `500 INTERNAL_ERROR`. **Sau sửa**: Passed (7 s) – kẻ thua nhận 422 `COL_ALLOCATION_INVALID` (đợt đã đủ tiền) / `COL_ALLOCATION_EXCEEDS` (60+60), `AmountPaid` = 100 tr / 60 tr | Fail → Pass | L1 (500 cho kẻ thua) | ADR-120 `SqlErrorTranslator` |
| T-A09-05 | SQL Server thật | `THROW 51094 'COL_ALLOCATION_EXCEEDS: …'`, vi phạm PK, THROW không mã, vi phạm CHECK, lỗi không phải CSDL | Gọi `SqlErrorTranslator.Translate` trên lỗi thật | 422 đúng mã, không lộ văn bản CSDL; unique ⇒ 409 `CONFLICT`; bọc trong exception khác vẫn nhận; THROW không mã / CHECK / lỗi khác ⇒ null (giữ 500) | `AuditPlatform_database_guard_errors_map_to_business_answers_and_others_stay_internal`: Passed (35 ms) | Pass | – | – |
| Hồi quy | – | – | `SalesTests.Holds_quotations_and_deposits_follow_the_rules_and_the_database_serialises_the_property`, `RowLevelSecurityTests.T_RLS_01…07`, `LandBase.ArchitectureTests`, `LandBase.UnitTests` | Không đổi hành vi | Passed: 1 + 7 tích hợp; kiến trúc 10/10; unit 671/671 | Pass | – | – |

## 9. Đề xuất + đã thực hiện

- **Đã thực hiện:** `src/Platform/LandBase.Platform.Data/SqlErrorTranslator.cs` (mới) + 6 dòng trong `src/Hosts/LandBase.Api/ErrorHandling.cs`
  (file host dùng chung – ghi rõ cho integrator); `tests/LandBase.IntegrationTests/AuditPlatformTests.cs` (4 test); tài liệu 01/05/10/13 + công cụ sinh ma trận quyền.
- **Không cần migration V172:** không phát hiện thiếu index/ràng buộc trên đường nóng; các thay đổi lược đồ còn lại (D1–D6, ISJSON 3.3) thuộc
  phân hệ của agent khác hoặc phải đi qua `landbase.model.mjs` (sinh lại V001–V004), không viết tay.
- **Đề xuất đợt sau:** bật RCSI sau khi rà các chỗ dựa vào đọc bị chặn (R-06); FK kép (TenantId, Id) cho bảng tiền (R-03); gom `Input` về SharedKernel (R-09);
  thêm mã lỗi CSDL thường gặp vào i18n web (L2).

## 10. Yêu cầu cho integrator / agent khác

| Gửi | Nội dung | Bằng chứng |
|---|---|---|
| Integrator | File host chung đã sửa: `src/Hosts/LandBase.Api/ErrorHandling.cs` (thêm 6 dòng gọi `SqlErrorTranslator` đầu `TryHandleAsync`). Gộp cùng ADR-120. | diff |
| Integrator | Môi trường: Docker daemon trên máy kiểm thử đã dừng sau khởi động lại; A09 đã khởi động lại `dockerd` và `docker start lb-sql` để chạy test. | – |
| A06 | (1) `ReceiptService.AllocateAsync` kiểm tra số còn phải thu bằng đọc không khóa rồi mới gọi proc – nay kẻ thua nhận 422 đúng mã, nhưng có thể khóa đợt `WITH (UPDLOCK)` trong `OpenInstallmentsAsync` khi phân bổ để kiểm tra trước chính xác (`ReceiptService.cs:211-218, 287-293`). (2) D1 hóa đơn bán ra. (3) Audit không gắn pháp nhân `PenaltyPolicies.cs:315`. | §5, §7 |
| A03 | `PriceListService.cs:404` audit RELEASE không gắn pháp nhân; `prop.Property.GeoJson` thiếu `CHECK ISJSON` (qua model). | §3.3, §7 |
| A04 | `SalesGateService.cs:258` audit không gắn pháp nhân; D4 bảo lãnh ngân hàng, D6 hồ sơ cấp sổ (cần đối chiếu văn bản gốc). | §4, §7 |
| A05 | `CommissionEngine.cs:220` audit không gắn pháp nhân; D3 tin đăng/ký gửi cho mô hình sàn/môi giới. | §4, §7 |
| A07 | `InspectionService.cs:204` audit không gắn pháp nhân; D6. | §7 |
| A02 | D5 dự án nhiều pháp nhân (BCC) – câu hỏi nghiệp vụ. | §4 |
| A01 | D2/D3 – mô hình cho thuê, môi giới thứ cấp chưa có dữ liệu nền; gói vai trò gợi ý theo mô hình (10_PERMISSION_MATRIX §6). | §4 |
| A02 / A06 / A07 / integrator | 5 quyền duyệt Critical **không** đòi step-up (khác mọi quyền duyệt tiền còn lại): `ivm.case.approve` (A02), `bud.budget.approve` (A06), `ast.disposal.approve`, `pur.request.approve` (A07), `rpt.target.approve` (Reporting – integrator). Xác nhận chủ ý hay bổ sung `RequiresStepUp: true`. `hdo.defect.verify`, `lgl.document.verify` là HumanOnly nhưng không Critical – xác nhận. | 10_PERMISSION_MATRIX §6 |
| A10 | Mã lỗi từ CSDL (`COL_ALLOCATION_EXCEEDS`, `CONCURRENCY_CONFLICT`, `CONFLICT`…) cần câu chữ thân thiện trong `vi.json` `errors.*`. | §5 L2 |

## 11. Giả định / câu hỏi nghiệp vụ

- Q-A09-1: Một dự án có thể thuộc nhiều pháp nhân (hợp tác kinh doanh) không? Nếu có, cần mô hình tỷ lệ phân chia (D5).
- Q-A09-2: Người xem nhật ký audit ở một công ty con có được thấy thao tác cấp tập đoàn (dòng không gắn pháp nhân) không? Hiện tại: có.
- Q-A09-3: Có chấp nhận chuyển sang READ_COMMITTED_SNAPSHOT (giảm chặn giữa báo cáo và giao dịch) không? Cần thử tải trước khi bật.
