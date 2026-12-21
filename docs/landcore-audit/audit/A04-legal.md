# A04 – Rà soát Pháp lý & Tuân thủ bất động sản (Việt Nam)

Phạm vi: `src/Modules/Legal`, `web/src/modules/legal`, migration V168, ADR-115 (`docs/design/adr-pending/ADR-115.md`).
Văn bản pháp luật được nhắc dưới đây (Luật Kinh doanh BĐS 2023, Luật Nhà ở 2023, Luật Đất đai 2024, các nghị định hướng dẫn) chỉ để định hướng –
**cần đối chiếu văn bản gốc**; phần mềm không mã hóa điều kiện pháp luật, doanh nghiệp tự cấu hình danh mục (pháp chế lập, người thứ hai duyệt).

## 1. Nghiệp vụ hiện tại (as implemented)

| Năng lực | Hiện trạng | Bằng chứng |
|---|---|---|
| Quản lý giấy tờ pháp lý | Có. Loại giấy tờ (10 nhóm: chủ trương/đầu tư, đất đai, quy hoạch, xây dựng, môi trường, PCCC, đủ điều kiện kinh doanh, bảo lãnh, giấy chứng nhận, khác), giấy tờ theo dự án/phân khu, tệp ở `doc.Document` (nhóm LEGAL, mức mật), DRAFT → VERIFIED (người thứ hai, có tệp, còn hạn) → EXPIRED/SUPERSEDED/REVOKED. Nội dung đã xác minh bất biến (trigger). | `LegalDocumentService.cs`; bảng `lgl.LegalDocumentType`, `lgl.LegalDocument`; trigger `lgl.TR_LegalDocument_Guard` (V106) |
| Phê duyệt pháp lý | Bốn mắt ở 3 tầng: xác minh giấy tờ (≠ người nhập), xác nhận mục hồ sơ (≠ người chuẩn bị, step-up), quyết định cổng qua workflow `SALES_GATE` (≠ người trình; người xác nhận hồ sơ bị loại khỏi người duyệt). | `SalesGateService.cs`, `SalesGateWorkflowHandler`; `LegalModule.Permissions()` (HumanOnly) |
| Danh mục điều kiện mở bán (checklist) | Quy tắc nghiệp vụ `SAL_GATE_REQUIREMENTS` theo pháp nhân/dự án, có phiên bản + phê duyệt; không có mặc định ⇒ chưa cấu hình thì cổng không mở. Cấp cộng dồn HOLD → DEPOSIT → CONTRACT. | `SalesGateRules.cs`, `LegalModule.Register` |
| Cổng bán hàng | Mức lưu ở `prj.Subdivision.SalesGateLevel`, chỉ đổi qua `prj.usp_SetSalesGateLevel` do handler `SALES_GATE` gọi khi duyệt; bằng chứng đóng băng (snapshot) và so lại lúc duyệt (`LGL_GATE_SNAPSHOT_STALE`). | V105/V106; `ProjectModule.SubdivisionSalesGateWriter` |
| Bán hàng tiêu thụ cổng | Property guard: mở bán (READY_FOR_SALE→AVAILABLE) và giữ chỗ cần ≥ HOLD; BOOKED/DEPOSITED cần ≥ DEPOSIT; Contract checker `SALES_GATE_CONTRACT` (FAIL chặn rà soát/duyệt/ký) cần = CONTRACT. Sales gọi `IPropertyStatusService` cho mọi chuyển trạng thái. | `PropertyStatusRules.cs` (GuardSalesGateHold/Deposit), `ContractChecker.cs` L167, `TransactionService.cs` L488, `SalesIntegration.cs` L63 |
| Cảnh báo hết hạn | Chỉ bị động: cảnh báo trên màn cổng (≤ 30 ngày), lọc "sắp hết hạn", công cụ AI đọc. Không có job, trạng thái EXPIRED không bao giờ được ghi. | `SalesGateService.GetAsync` (warnings), `LegalDocumentService.ListAsync` |
| Bảng rủi ro pháp lý | Không có. | – |

## 2. Nghiệp vụ chuẩn (thực tế VN – cần đối chiếu văn bản gốc)

- **Hồ sơ pháp lý dự án**: chủ trương đầu tư / chấp thuận nhà đầu tư; quyết định giao/cho thuê đất, GCN QSDĐ; quy hoạch chi tiết 1/500; thẩm định
  thiết kế, giấy phép xây dựng (hoặc miễn phép); ĐTM; thẩm duyệt PCCC; nghiệm thu.
- **Điều kiện đưa BĐS hình thành trong tương lai vào kinh doanh** (Luật KDBĐS 2023 – cần đối chiếu): đủ giấy tờ đất + quy hoạch + GPXD; nghiệm thu hạ
  tầng / phần móng theo loại sản phẩm; **văn bản của cơ quan quản lý nhà ở cấp tỉnh (Sở Xây dựng) xác nhận nhà ở đủ điều kiện được bán/cho thuê mua**;
  **bảo lãnh ngân hàng** nghĩa vụ tài chính của chủ đầu tư; giới hạn tiền đặt cọc / thanh toán trước bàn giao và trước cấp GCN.
- Phân biệt rõ **điều kiện pháp luật bắt buộc** (không thể "bỏ qua" bằng ghi chú) và **bước nội bộ** (duyệt chính sách bán hàng, duyệt giá…).
- Theo dõi **thời hạn** giấy tờ (bảo lãnh, giấy phép có thời hạn, thời hạn khởi công), nhắc trước nhiều mốc, xử lý khi hết hạn/thu hồi.
- Hợp đồng: đặt cọc, mua bán/thuê mua theo mẫu, thuê, hợp tác đầu tư/góp vốn; **chuyển nhượng hợp đồng** mua bán nhà ở hình thành trong tương lai
  (có xác nhận của chủ đầu tư); **công chứng/chứng thực** khi luật yêu cầu; hồ sơ thanh toán và bàn giao, hồ sơ cấp GCN cho người mua.

## 3. Logic sai (đã xác nhận, có bằng chứng)

| # | Lỗi | Bằng chứng | Mức | Trạng thái |
|---|---|---|---|---|
| L1 | Mọi mục danh mục mở bán đều được "Không áp dụng" (ghi chú + người thứ hai), kể cả điều kiện pháp luật bắt buộc ⇒ cổng có thể mở mà không có giấy tờ bắt buộc. Không có khái niệm LEGAL_MANDATORY vs INTERNAL. | `SalesGateRules.ItemProblem` cũ: NOT_APPLICABLE + confirmed ⇒ null; `SalesGateService.PrepareAsync` chỉ đòi ghi chú. Unit test cũ `ItemProblem(Item("DEPOSIT","FOUND",status:"NOT_APPLICABLE"))` = null (Nghiệm thu móng). | H | **Đã sửa** (ADR-115) |
| L2 | Cấp cổng mà quy tắc không khai báo được coi là đáp ứng: quy tắc chỉ có HOLD ⇒ "Hồ sơ đáp ứng đến mức Ký hợp đồng", và trình mở CONTRACT được chấp nhận chỉ với hồ sơ HOLD. | Chạy thật: `Audit_legal_gate_stays_closed…` lần đầu trả `readyLevel = CONTRACT` khi rule chỉ có HOLD (kết quả thực tế trước khi sửa: `Expected HOLD, Actual CONTRACT`). | H | **Đã sửa**: cấp không khai báo ⇒ gap `LEVEL_NOT_CONFIGURED`; muốn "không cần thêm" phải khai báo `[]` tường minh. |
| L3 | Giấy tờ căn cứ hết hạn/bị thu hồi sau khi cổng mở: cổng vẫn ở mức cũ, Property/Sales/Contract vẫn cho bán; chỉ có cảnh báo trên màn cổng. | `PropertyStatusRules.CheckGuard` chỉ đọc `SalesGateLevel`; `ContractChecker` L167 cũng vậy. | H | **Một phần**: Legal cung cấp `ISalesGateEligibility` (mức hiệu lực), thông báo khi thu hồi, job hết hạn, rủi ro H. Việc guard bán hàng dùng mức hiệu lực thuộc A03/A05/A06 và chờ BQ-38/79 (mục 12). |
| L5 | Nhật ký rút quyết định cổng (`WITHDRAW`, `SalesGateService.CancelDecisionAsync`) không ghi pháp nhân ⇒ người xem nhật ký của mọi pháp nhân trong tenant đều thấy (yêu cầu từ A09). | `audit.WriteAsync("WITHDRAW", …)` không có `legalEntityId` | M | **Đã sửa**, có test (A04-IT-01 kiểm `core.AuditLog.LegalEntityId`). |
| L4 | Trạng thái `EXPIRED` có trong mô hình/trigger nhưng không bao giờ được ghi; lọc "sắp hết hạn" chỉ lấy VERIFIED. | `LegalCatalog.DocumentStatuses`; không có code nào SET 'EXPIRED' (grep). | M | **Đã sửa**: job ghi VERIFIED→EXPIRED (có nhật ký); lọc gồm EXPIRED. |

**Kết luận về quy tắc tối quan trọng** "không bao giờ tự động đủ điều kiện mở bán": đã kiểm chứng bằng test chạy thật – hồ sơ đầy đủ + xác nhận nhưng
chưa duyệt quyết định ⇒ `currentLevel = CLOSED`, `effectiveLevel = CLOSED`; quyết định đã trình nhưng chưa duyệt ⇒ vẫn CLOSED; chỉ sau khi người có
thẩm quyền duyệt mới HOLD. Không tìm thấy đường nào trong Sales mở bán vượt cổng lưu trữ (mọi chuyển trạng thái đi qua `IPropertyStatusService`
có guard; hợp đồng có check FAIL chặn ký). Lỗ hổng còn lại là L3 (cổng lưu trữ không phản ánh hồ sơ mất hiệu lực sau khi mở).

## 4. Chức năng thiếu

| Chức năng | Ghi chú / thuộc ai |
|---|---|
| Phân loại điều kiện bắt buộc pháp lý / nội bộ; danh mục theo loại dự án | **Đã làm** (`kind`, `allowNotApplicable`, `projectTypes` trong `SAL_GATE_REQUIREMENTS`). Danh mục theo **loại sản phẩm** (căn hộ/đất nền/BĐS du lịch) trong cùng một phân khu chưa có – cổng tính theo phân khu. |
| Nhắc hạn chủ động nhiều mốc | **Đã làm** (job `lgl-expiry-alert`, `LGL_EXPIRY_ALERT_DAYS`). Email đi theo cơ chế thông báo hiện có. |
| Bảng rủi ro pháp lý | **Đã làm** (`/api/v1/lgl/risk-dashboard`, `/app/legal-risk`, quyền `lgl.risk.view`). Chưa có mục menu (A10). |
| Mức được bán hiệu lực cho phân hệ khác | **Đã làm** phía Legal (`ISalesGateEligibility`, `/sales-eligibility`). Chưa được Property/Sales/Contract dùng (A03/A05/A06). |
| Bảo lãnh ngân hàng **theo từng hợp đồng** (thư bảo lãnh cấp cho người mua) | Chưa có (A06 – Contract). Hiện chỉ có giấy tờ nhóm GUARANTEE cấp dự án. |
| Chuyển nhượng hợp đồng mua bán (có xác nhận chủ đầu tư, thuế TNCN, công chứng) | Chưa có – `ctr.Contract` không có loại/luồng chuyển nhượng (A06). |
| Hồ sơ công chứng/chứng thực (số công chứng, tổ chức, ngày) | Chưa có ở hợp đồng (A06). |
| Hợp đồng thuê, thuê mua, hợp tác đầu tư/góp vốn | `ContractKind` chỉ có SALE_APARTMENT, SALE_HOUSE, LAND_USE_TRANSFER, DEPOSIT_AGREEMENT, APPENDIX, LIQUIDATION (A06, A01 cho mô hình cho thuê). |
| Điều kiện giao GCN (sổ hồng) cho người mua | Guard `GuardCertDelivery` yêu cầu `LGL_CERT_DELIVERY_CONDITIONS` nhưng chưa có định nghĩa/màn hình (ngoài phạm vi lần này – đề xuất slice sau của Legal). |
| Ngày thu hồi/thay thế giấy tờ trên dòng thời gian | Chưa lưu cột riêng (đang suy ra từ nhật ký) – nhỏ, để sau. |

## 5. Dữ liệu thiếu

- Loại điều kiện (LEGAL_MANDATORY/INTERNAL) – **đã thêm** trong giá trị quy tắc (không cần cột mới, tương thích ngược).
- Nhật ký nhắc hạn – **đã thêm** bảng `lgl.LegalExpiryAlert` (log, RLS tenant, duy nhất theo giấy tờ + mốc, chỉ ghi thêm).
- Hợp đồng: số/ngày/tổ chức công chứng; thư bảo lãnh theo hợp đồng; bên nhận chuyển nhượng – chưa có (A06).
- Giấy tờ: căn cứ pháp lý của loại giấy tờ (điều luật) – không thêm (tránh tự đặt luật).

## 6. Trùng lặp

- Không tạo bảng trùng: tái dùng `lgl.*`, `core.BusinessRule*` (danh mục, mốc nhắc), `core.Notification` qua `INotificationSink`,
  `IPermissionDirectory`, `IProjectDirectory`, job framework (ADR-009).
- Cảnh báo hết hạn trên màn cổng (`warnings`) và bảng rủi ro dùng cùng dữ liệu; không có chỗ thứ hai tính "đủ điều kiện" – mức hiệu lực tính bằng
  đúng `SalesGateRules.Gaps/ReadyLevel` như khi trình/duyệt.

## 7. Vấn đề liên thông

| Gửi | Nhận | Dữ liệu | Tình trạng |
|---|---|---|---|
| Legal (`SALES_GATE` handler) | Project (`usp_SetSalesGateLevel`) | mức cổng đã duyệt | OK |
| Project (`Subdivision.SalesGateChanged` outbox) | Property/Sales | mức cổng | OK |
| Property guard / Contract checker | – | đọc `SalesGateLevel` lưu trữ | **Đứt** khi giấy tờ mất hiệu lực sau mở bán (L3) → dùng `ISalesGateEligibility` (yêu cầu A03/A05/A06) |
| Legal (thu hồi, job hết hạn) | Thông báo người dùng | `LEGAL_GATE_AT_RISK`, `LEGAL_EXPIRY` | **Mới** |
| Legal | Worker | job `lgl-expiry-alert` | **Mới** (Worker `Program.cs` thêm `AddLegalJobs` + `IPermissionDirectory`) |
| Legal | Contract (bảo lãnh/công chứng/chuyển nhượng) | – | Chưa có (A06) |

## 8. Rủi ro

| Rủi ro | Mức | Xử lý |
|---|---|---|
| Bán khi giấy tờ căn cứ đã hết hạn/bị thu hồi (cổng lưu trữ chưa đóng) | H | Mức hiệu lực + thông báo + rủi ro H đã có; cần A03/A05/A06 chặn theo mức hiệu lực sau khi trả lời BQ-38/79. |
| Danh mục do doanh nghiệp cấu hình thiếu điều kiện luật | H | Không thể tự động – quy tắc có phê duyệt bốn mắt + `legalReference`; đề nghị pháp chế đối chiếu văn bản gốc khi lập. |
| Mặc định `kind` = LEGAL_MANDATORY làm mục đã "Không áp dụng" trước đây thành thiếu | M | Có chủ đích (fail-closed). Cổng đang mở không tự đổi; chỉ lần trình mở tiếp theo bị chặn. Pháp chế sửa quy tắc (`kind: INTERNAL` hoặc `allowNotApplicable`). |
| Quy tắc cũ chỉ khai báo HOLD: trình mở DEPOSIT/CONTRACT nay bị chặn `LEVEL_NOT_CONFIGURED` | M | Có chủ đích; khai báo cấp (kể cả `[]`). |
| Job hết hạn ghi EXPIRED làm quyết định đang chờ duyệt thành "stale" | L | Đúng nghiệp vụ (bằng chứng đã đổi) – trình lại. |
| Nhắc hạn trùng khi nhiều Worker | L | Khóa phân tán của job + unique (TenantId, LegalDocumentId, AlertKey) + NOT EXISTS. |

## 9. Đề xuất + ĐÃ THỰC HIỆN

**Backend**
- `SalesGateRules.cs`: `GateRequirement` thêm `Kind` / `AllowNotApplicable` / `ProjectTypes`; `GateRequirementList.DeclaredLevels`;
  `ItemProblem(c, requirement, today)` (MANDATORY_NOT_APPLICABLE); `Gaps` thêm `LEVEL_NOT_CONFIGURED`; `Applicable(...)`, `EffectiveLevel(...)`;
  schema JSON của `SAL_GATE_REQUIREMENTS` mở rộng (kind enum, allowNotApplicable, projectTypes).
- `SalesGateService.cs`: lọc theo loại dự án ở xem/đồng bộ/trình/duyệt; từ chối N/A (chuẩn bị và xác nhận) cho mục bắt buộc
  (`LGL_GATE_MANDATORY_NOT_APPLICABLE`); DTO thêm `requirementKind`, `notApplicableAllowed`, `kind…`, `effectiveLevel`, `projectType` (chỉ thêm trường);
  `EligibilityAsync`.
- Xử lý khi hồ sơ mất hiệu lực sau mở bán là cấu hình (yêu cầu A08, BQ-38/79): `LGL_EXPIRY_ALERT_DAYS.onLapse` = `RESTRICT` (mặc định, fail-closed –
  mức hiệu lực hạ ngay) | `WARN` (giữ mức đã duyệt, chỉ cảnh báo + `dossierLapsed`). Không có lựa chọn tự đóng cổng (giá trị khác bị từ chối).
  Giấy tờ hết hạn (theo ngày hoặc trạng thái EXPIRED) luôn làm mục LEGAL_MANDATORY "chưa đạt" khi đánh giá cổng.
- `LegalCompliance.cs` (mới): `SalesGateEligibilityService : ISalesGateEligibility`; `LegalRiskService`; `LegalExpiryAlerter`; `LegalExpiryAlertJob`.
- `LegalDocumentService.cs`: thu hồi ⇒ thông báo người trình/duyệt cổng khi cổng đang mở dựa trên giấy tờ; lọc sắp hết hạn gồm EXPIRED.
- `LegalContracts.cs`: quyền `lgl.risk.view`, mã `LGL_EXPIRY_ALERT_DAYS`, `SalesEligibility`, `ISalesGateEligibility`.
- `LegalModule.cs`: quyền mới, định nghĩa quy tắc `LGL_EXPIRY_ALERT_DAYS` (không chặn khi thiếu), DI, `AddLegalJobs()`.
- API (`LegalEndpoints.cs`, chỉ thêm): `GET /api/v1/lgl/subdivisions/{sid}/sales-eligibility`, `GET /api/v1/lgl/risk-dashboard?projectId&withinDays`.
- Worker (`Program.cs`, `.csproj`, chỉ thêm): `IPermissionDirectory`, `AddLegalJobs()`.

**Database**: model thêm `lgl.LegalExpiryAlert` (V002–V004 sinh lại); `V168__lgl_expiry_alert.sql` (DENY UPDATE/DELETE cho runtime – chỉ ghi thêm);
rollback `database/rollback/V168__lgl_expiry_alert.rollback.sql`. Không đổi/xóa dữ liệu cũ.

**Web**: `api.ts` (kiểu + `useLegalRiskDashboard`, `canMarkNotApplicable`); `SalesGatePage.tsx` (nhãn loại điều kiện, ẩn "Không áp dụng" cho mục
bắt buộc, dòng **Mức được bán hiệu lực** + cảnh báo đỏ, hiển thị `LEVEL_NOT_CONFIGURED`); `LegalRiskDashboardPage.tsx` (mới, route `/app/legal-risk`);
nút **Bảng rủi ro pháp lý** trên **Giấy tờ pháp lý**; i18n `legal.*` + `errors.LGL_GATE_MANDATORY_NOT_APPLICABLE`; hướng dẫn `docs/user-guide/06-phap-ly.md`.

**Test**: `tests/LandBase.IntegrationTests/AuditLegalTests.cs` (3 test), `tests/LandBase.UnitTests/AuditLegalRulesTests.cs` (5 test),
`web/src/modules/legal/pages/LegalRiskDashboardPage.test.tsx` (2 test).

## 10. Test cases

| Test ID | Tiền điều kiện | Dữ liệu | Các bước | Kết quả mong đợi | Kết quả thực tế | Pass/Fail | Lỗi | Hướng xử lý |
|---|---|---|---|---|---|---|---|---|
| A04-IT-01 | Tenant mới, vai trò pháp chế/trưởng PC/GĐ, workflow SALES_GATE | Quy tắc HOLD: INVEST (LEGAL_MANDATORY), POLICY (INTERNAL), LANDPLOT (projectTypes LAND_PLOT); dự án RESIDENTIAL_APARTMENT | Đồng bộ; trình HOLD; N/A INVEST; N/A POLICY + xác nhận; trình lại; gắn giấy tờ xác minh + xác nhận; xem cổng & mức hiệu lực; trình; duyệt; thu hồi giấy tờ; xem rủi ro | Chỉ 2 mục; UNMET; `LGL_GATE_MANDATORY_NOT_APPLICABLE`; N/A nội bộ OK; ready HOLD nhưng current/effective CLOSED trước duyệt và khi chờ duyệt; sau duyệt HOLD; thu hồi ⇒ effective CLOSED, problems `HOLD/INVEST:DOCUMENT_NOT_VERIFIED`, thông báo `LEGAL_GATE_AT_RISK` cho người trình và GĐ; rủi ro H `GATE_ABOVE_DOSSIER`, `DOCUMENT_REVOKED` | Như mong đợi – `Audit_legal_gate_stays_closed_until_mandatory_documents_and_approval_then_drops_when_a_document_is_revoked` | Pass | Lần chạy đầu Fail: `readyLevel` = CONTRACT với quy tắc chỉ có HOLD (L2) | Đã sửa L2 |
| A04-IT-02 | Như trên | Loại giấy tờ có thời hạn; giấy tờ hết hạn sau 5 ngày | Chạy job `lgl-expiry-alert` 2 lần; chạy alerter tenant với đồng hồ +10 ngày 2 lần; xem giấy tờ, lọc sắp hết hạn; gắn vào mục cổng | 1 thông báo D30 cho người nhập + người xác minh; lần 2 không thêm; +10 ngày ⇒ (alerts 1, expired 1), lần 2 (0,0); trạng thái EXPIRED; tổng 2 thông báo; vẫn trong lọc 30 ngày; gắn bị từ chối `LGL_DOCUMENT_NOT_VERIFIED` | Như mong đợi – `Audit_legal_expiry_alert_is_sent_once_per_milestone_and_marks_the_document_expired` | Pass | Lần chạy đầu Fail: UPDATE bị DENY (V168) trên `LegalExpiryAlert` | Ghi dòng nhắc một lần đầy đủ (không UPDATE) – chứng minh DENY hoạt động |
| A04-IT-03 | Như trên | Quy tắc `kind: OPTIONAL`; `LGL_EXPIRY_ALERT_DAYS` 900 / [90,30,7] | Tạo phiên bản quy tắc; xem mức hiệu lực khi chưa có quy tắc; gọi API thiếu quyền | `RULE_SCHEMA_INVALID` ×2; [90,30,7] duyệt được; effective CLOSED, ruleConfigured false; `FORBIDDEN` cho risk-dashboard (không `lgl.risk.view`) và sales-eligibility (không `lgl.salesgate.view`) | Như mong đợi – `Audit_legal_checklist_config_is_validated_and_the_risk_views_need_permissions` | Pass | – | – |
| A04-IT-04 (hồi quy) | Luồng cổng + bảng giá có sẵn | – | `Legal_dossier_opens_the_gate_and_an_approved_price_list_allows_release` | Không đổi hành vi | Pass | Pass | – | – |
| A04-UT-01..05 | – | Giá trị quy tắc mẫu | `AuditLegalRulesTests` (kind mặc định/không hợp lệ; N/A bắt buộc; cấp không khai báo; lọc loại dự án + mức hiệu lực; mốc nhắc) | Như mô tả | Pass (UnitTests 676/676) | Pass | Lần đầu 1 Fail do kỳ vọng sai về L2 | Sửa L2 + kỳ vọng |
| A04-WEB-01/02 | jsdom | Dữ liệu giả của API | `LegalRiskDashboardPage.test.tsx` | Bảng rủi ro theo mức, liên kết tới cổng; `canMarkNotApplicable` | Pass | Pass | – | – |

**Kết quả chạy cuối (2026-12-21, worktree A04):** build 0 lỗi; IntegrationTests lọc `Audit_legal|Legal_dossier_opens_the_gate|ProjectPropertyTests|Ai`:
42 Pass, 1 Skip (không liên quan), 0 Fail; UnitTests 676/676 Pass; ArchitectureTests 10/10 Pass; web `tsc -b` OK, `vitest run` 145 tệp / 1285 test Pass,
`vite build` OK; `node generate.mjs --check` OK. A04-IT-01 còn kiểm: `onLapse=WARN` ⇒ effective HOLD, `dossierLapsed=true`, rủi ro H vẫn hiện;
nhật ký WITHDRAW ghi đúng pháp nhân. A04-IT-03 kiểm `onLapse = "CLOSE"` bị từ chối (`RULE_SCHEMA_INVALID`).

## 11. Giả định / Câu hỏi nghiệp vụ (cho BUSINESS_QUESTIONS.md)

1. **Giả định**: khi quy tắc không ghi `kind`, mục là LEGAL_MANDATORY (fail-closed). Pháp chế xác nhận? Mục nào được phép "Không áp dụng" (ví dụ bảo
   lãnh ngân hàng khi bán nhà ở đã hoàn thành) – nên khai báo `allowNotApplicable` hay tách danh mục theo `projectTypes`?
2. BQ-38/BQ-79 (đang mở): khi giấy tờ căn cứ mất hiệu lực, Property/Sales/Contract **chặn theo mức hiệu lực** (đề xuất của A04 với mục bắt buộc) hay chỉ
   cảnh báo? Có bắt buộc trình đóng cổng trong N ngày không?
3. Danh mục có cần theo **loại sản phẩm** trong cùng phân khu (căn hộ vs shophouse) thay vì theo loại dự án?
4. `onLapse` mặc định RESTRICT (hạ mức hiệu lực) – pháp chế chọn RESTRICT hay WARN? Có cần thêm "tự tạo đề nghị đóng cổng chờ duyệt" (đề xuất ở BQ-38)?
5. Mốc nhắc hạn mặc định 30 ngày (khi không cấu hình) – chấp nhận? Ai nhận nhắc ngoài pháp chế (GĐ dự án, kế toán cho bảo lãnh)?
6. Đặt cọc/giữ chỗ trước khi đủ điều kiện kinh doanh (BQ-12) – Luật KDBĐS 2023 (cần đối chiếu văn bản gốc) có cho thu tiền "giữ chỗ" trước thông báo
   đủ điều kiện của Sở Xây dựng không? Ảnh hưởng mức cổng HOLD.
7. Chuyển nhượng hợp đồng, công chứng, thư bảo lãnh theo hợp đồng: quy trình chuẩn của doanh nghiệp (ai xác nhận, mẫu văn bản) để A06 thiết kế.

## 12. Yêu cầu cho integrator / agent khác

- **A03 (Property)** – `PropertyStatusRules`/`PropertyStatusService`: guard `SALES_GATE_HOLD/DEPOSIT` nên dùng `ISalesGateEligibility.EvaluateAsync(subdivisionId)`
  (`Allows("HOLD")`/`Allows("DEPOSIT")`) thay cho `SalesGateLevel` lưu trữ, sau khi BQ-38/79 được trả lời (ít nhất cho mục LEGAL_MANDATORY).
  Cần thêm reference `LandBase.Modules.Legal.Contracts` và đăng ký `AddLegalModule` ở Worker nếu job Property dùng (đã có `SalesGateEligibilityService`).
- **A05 (Sales)**: không phát hiện đường bán vượt cổng (mọi chuyển trạng thái qua `IPropertyStatusService`). Đề nghị hiển thị `effectiveLevel`
  ở màn bán hàng/giỏ hàng; xác nhận BQ-77.
- **A06 (Contract)**: `ContractChecker.SalesGateContract` nên dùng `ISalesGateEligibility.Allows("CONTRACT")`; bổ sung chuyển nhượng HĐ, công chứng,
  thư bảo lãnh theo HĐ, loại HĐ thuê/hợp tác đầu tư (mục 4).
- **A10 (UX)**: thêm mục menu "Bảng rủi ro pháp lý" (`/app/legal-risk`, quyền `lgl.risk.view`, nhóm Pháp lý, nhãn `legal.risk.title`).
- **A09 (Architecture)**: rà `Worker/Program.cs` – đã thêm `IPermissionDirectory` (PermissionDirectory) + `AddLegalJobs()`.
- **Integrator**: gộp ADR-115 (`docs/design/adr-pending/ADR-115.md`) + README row; thêm câu hỏi mục 11 vào BUSINESS_QUESTIONS.md; gán vai trò mẫu
  quyền `lgl.risk.view` cho pháp chế/ban giám đốc nếu có seed vai trò.
