# QUYẾT ĐỊNH VỀ CẤU HÌNH VÀ TÙY BIẾN

> Agent 11 · 21/12/2026 · Mẫu quyết định chuẩn. Ba lớp: **Core** (không tắt được) / **Configurable** (tham số, quy tắc, workflow có phiên bản) /
> **Custom Extension** (trường tùy biến, mẫu chứng từ, báo cáo, tích hợp – không sửa lõi). Xem `standards/CONFIGURABLE_WORKFLOW_STANDARD.md`.

---

## LD-030 – Danh mục mô hình kinh doanh (LC-0101)

**KẾT LUẬN:** Giữ danh mục 10 loại hình đã có trong `BusinessModelCatalogue` (DEVELOPER, PROJECT_DEVELOPMENT, DISTRIBUTOR, EXCHANGE, BROKERAGE,
ASSET_MANAGEMENT, LEASING, INVESTMENT, URBAN_INDUSTRIAL_PARK, CONGLOMERATE); tenant chọn **nhiều** loại hình, pháp nhân con được chọn riêng. Loại hình
chỉ **gợi ý** phân hệ, vai trò, mẫu quy trình – không cấp quyền, không đổi quy tắc lõi.

**CƠ SỞ NGHIỆP VỤ:** "Không được ép một doanh nghiệp môi giới phải sử dụng quy trình chủ đầu tư." Một tập đoàn có thể vừa là CĐT vừa phân phối vừa
cho thuê.

**LOGIC / WORKFLOW:** Thiết lập → chọn loại hình → hệ thống đề xuất (`RecommendAsync`) → quản trị áp dụng (lưu `BusinessConfigChange` có phiên bản).

**DATA MODEL:** Có `core.BusinessProfile`, `BusinessModuleSetting`, `BusinessConfigChange` (ADR-112).

**BUSINESS RULE:** Loại hình không làm thay đổi bất kỳ quy tắc lõi CR nào.

**CONFIGURATION:** Loại hình theo tenant và theo pháp nhân.

**PERMISSION:** `core.bizconfig.manage` (Critical).

**EXCEPTION:** Loại hình chưa có (ví dụ khu nghỉ dưỡng condotel) → chọn loại gần nhất + ghi chú; không tạo loại mới bằng code riêng.

**CROSS-MODULE IMPACT:** Shell (menu), Trang chủ (LD-055), Quy trình (LD-050).

**IMPLEMENTATION GUIDANCE:** Đã có.

**ACCEPTANCE CRITERIA:** Tenant BROKERAGE không thấy menu Xây dựng / Ngân sách sau khi áp đề xuất; dữ liệu không mất (TEST 02).

**CONFIDENCE:** High. **OPEN QUESTIONS:** Không.

---

## LD-031 – Tắt phân hệ đang có dữ liệu (LC-0102)

**KẾT LUẬN:** Tắt phân hệ **không xóa, không ẩn dữ liệu**. Khi tắt: (1) menu ẩn (đã có); (2) **server chặn tạo mới** chứng từ của phân hệ đó
(`MODULE_DISABLED`), (3) **vẫn cho đọc** và xuất dữ liệu cũ với người có quyền, (4) chứng từ đang dở (workflow đang chạy) **được chạy hết** – không
chặn duyệt / hủy / hoàn tiền; (5) nghĩa vụ tiền (công nợ, hoàn tiền) không bị chặn. Không cho tắt phân hệ **lõi** (`IsCore`) hoặc phân hệ mà phân hệ
khác đang bật phụ thuộc (`DependsOn`).

**CƠ SỞ NGHIỆP VỤ:** Dữ liệu kế toán, HĐ, thu tiền phải lưu trữ theo luật (Luật Kế toán 2015: lưu tối thiểu 5 / 10 năm tùy loại – KTT xác nhận) [L];
"Không tự ý xóa dữ liệu".

**LOGIC ĐỀ XUẤT:** `IModuleAvailability.EnsureCanCreate(moduleKey)` gọi ở các lệnh tạo mới; các lệnh tiếp tục / kết thúc chứng từ không gọi.

**WORKFLOW:** Yêu cầu tắt → hệ thống liệt kê dữ liệu đang mở (giữ chỗ còn hạn, HĐ chưa thanh lý, công nợ) → người cấu hình xác nhận có lý do → ghi
`BusinessConfigChange`.

**DATA MODEL:** Có `BusinessModuleSetting` (ghi rõ "Chỉ ẩn menu – không đổi quyền, không xóa dữ liệu").

**BUSINESS RULE:** CR-26 (cấu hình không xóa dữ liệu), CR-11 (chứng từ tài chính không xóa).

**CONFIGURATION:** Bật / tắt theo tenant (đã có).

**PERMISSION:** Không đổi quyền khi tắt phân hệ (tách biệt cấu hình và quyền).

**EXCEPTION:** Bật lại → dữ liệu cũ hiện nguyên vẹn, chứng từ mới tiếp tục số thứ tự.

**CROSS-MODULE IMPACT:** Mọi phân hệ nghiệp vụ.

**IMPLEMENTATION GUIDANCE:** **Đã làm (BQ-264):** `IModuleAvailability` (Platform, đọc `core.BusinessModuleSetting` một lần mỗi request) và bộ lọc endpoint
`.RequiresModuleEnabled("<module>")` (`src/Hosts/LandBase.Api/ModuleAvailabilityFilter.cs`) gắn trên các lệnh **tạo mới** → 409 `MODULE_DISABLED`;
không gắn trên đọc / xuất / duyệt / từ chối / hủy / hoàn tiền / xác nhận phiếu thu / hành động workflow. Không đổi route, API contract, quyền, CSDL.
Ranh giới danh sách và cổng bên ngoài: OI-18.

**ACCEPTANCE CRITERIA:** TEST 10 – tắt phân hệ có dữ liệu → dữ liệu đếm trước = sau; đọc được; tạo mới bị chặn (409 `MODULE_DISABLED`); chứng từ đang chạy vẫn xử lý; phân hệ khác không ảnh hưởng (TEST 10 / 10b – đạt).

**CONFIDENCE:** High. **OPEN QUESTIONS:** Thời hạn lưu trữ cụ thể từng loại chứng từ (KTT) – OI-07.

---

## LD-032 – Thay đổi cấu hình cần duyệt (LC-0103)

**KẾT LUẬN:** Cấu hình tác động **tiền / pháp lý / quyền** (quy tắc nghiệp vụ, workflow duyệt, chính sách cọc / chiết khấu / thanh toán, phân hệ)
đi qua **workflow duyệt** và có **phiên bản**; cấu hình hiển thị (nhãn, thứ tự cột, trường tùy biến không bắt buộc) chỉ cần lưu lịch sử. Công thức
tính toán: **không cần duyệt**, chỉnh xong xác nhận và lưu lịch sử phiên bản (theo chỉ đạo của người dùng – đã làm).

**CƠ SỞ:** Cân bằng kiểm soát [N] và tốc độ vận hành.

**DATA MODEL / WORKFLOW:** `core.BusinessRule*` có duyệt (đã có); `core.Formula*` có phiên bản, không duyệt (đã có).

**PERMISSION:** Người duyệt ≠ người lập (four-eyes).

**ACCEPTANCE CRITERIA:** Phiên bản quy tắc mới chưa duyệt không được áp dụng; công thức lưu tạo phiên bản mới, có thể xem lại phiên bản cũ.

**CONFIDENCE:** High. **OPEN QUESTIONS:** Không.

---

## LD-033 – Không có menu riêng theo pháp nhân (LC-0104)

**KẾT LUẬN:** Menu theo **tenant** (phân hệ bật) giao với **quyền** của người dùng; không cấu hình menu riêng cho từng pháp nhân. Pháp nhân con khác
nghiệp vụ → khác **quy tắc / workflow** (scope pháp nhân), không khác menu.

**CƠ SỞ:** Một người dùng có thể làm cho nhiều pháp nhân; đổi menu theo ngữ cảnh pháp nhân gây nhầm. Quyền đã giới hạn đủ.

**ACCEPTANCE CRITERIA:** TEST 05 – hai pháp nhân con có workflow duyệt khác nhau trong cùng tenant.

**CONFIDENCE:** Medium. **OPEN QUESTIONS:** Tập đoàn có nhu cầu "ẩn hẳn" phân hệ cho một pháp nhân không – OI-09.

---

## LD-034 – Lộ trình mô hình chưa hỗ trợ đủ (LC-0105, LC-1107)

**KẾT LUẬN:** Ghi nhận ba khoảng trống, không giả lập bằng dữ liệu giả:
- **G1 – Cho thuê / quản lý vận hành:** HĐ thuê, kỳ thu tiền thuê, đặt cọc thuê, gia hạn, bảo trì theo tài sản. Hiện chỉ có Tài sản (`ast`) và CSKH.
- **G2 – Phí phân phối** cho nhà phân phối nhiều CĐT (LD-035): doanh thu phí, đối soát với CĐT.
- **G3 – Giao dịch thứ cấp** (môi giới hàng đã có sổ): HĐ dịch vụ môi giới, phí môi giới, không có giữ chỗ / cổng CĐT.

**CƠ SỞ:** "Không tạo dữ liệu giả để thay thế nghiệp vụ thực"; "Không tạo module trùng lặp".

**IMPLEMENTATION GUIDANCE:** G1 tái dùng: Thu tiền (lịch thu), Workflow, CSKH, Tài sản; thêm `lse.*` (HĐ thuê). G2/G3 tái dùng Hoa hồng + Tài chính.

**ACCEPTANCE CRITERIA:** Kết quả TEST 04 ghi rõ phần nào chạy được, phần nào là khoảng trống.

**CONFIDENCE:** High. **OPEN QUESTIONS:** Thứ tự ưu tiên G1/G2/G3 (Ban TGĐ) – OI-10.

---

## LD-021 – Chiết khấu thanh toán sớm (LC-0603)

**KẾT LUẬN:** Chiết khấu thanh toán sớm là **chính sách bán hàng có phiên bản**, tính bằng Formula engine, được **chụp vào HĐ / phụ lục** khi khách chọn;
giảm trừ giá (trước thuế) chứ không phải chi phí tài chính – cách hạch toán do KTT quyết (Proposed phần kế toán).

**CONFIGURATION:** `SAL_EARLY_PAYMENT_DISCOUNT` (công thức, điều kiện số ngày / tỷ lệ thanh toán, phạm vi dự án).

**BUSINESS RULE:** Tổng thanh toán sau chiết khấu vẫn phải tuân thủ trần tiến độ (LD-009).

**ACCEPTANCE CRITERIA:** Đổi chính sách sau khi ký → HĐ cũ giữ chiết khấu đã chụp (LD-061).

**CONFIDENCE:** Medium. **OPEN QUESTIONS:** Hạch toán (KTT) – OI-05.

---

## LD-050 – Danh mục quy trình chuẩn + lớp ghi đè của tenant (LC-0801, LC-1001)

**KẾT LUẬN:** LandCore cung cấp **danh mục quy trình chuẩn** (BPMN mô tả: làn → phòng ban mẫu) theo loại hình; tenant **ghi đè** bằng cấu hình
(workflow duyệt, quy tắc, ánh xạ làn → phòng ban thật của họ), không sửa bản chuẩn. Bản chuẩn có phiên bản; nâng cấp bản chuẩn không ghi đè lớp tenant.

**DATA MODEL:** Danh mục quy trình (tài liệu / catalog web) + `wf.WorkflowDefinition` theo pháp nhân, `Variant` (đã có).

**ACCEPTANCE CRITERIA:** Hai tenant cùng quy trình chuẩn, khác bước duyệt (TEST 06).

**CONFIDENCE:** High. **OPEN QUESTIONS:** Không.

---

## LD-055 – KPI trang chủ theo mô hình (LC-1002, LC-1003)

**KẾT LUẬN:** Trang chủ hiển thị bộ KPI mặc định theo loại hình chính (`PrimaryEnterpriseType`) giao với quyền: CĐT – hàng tồn, cổng pháp lý, thu tiền
theo tiến độ; Phân phối / môi giới – phễu, giữ chỗ, hoa hồng; Cho thuê – tỷ lệ lấp đầy, công nợ thuê (khi có G1). KPI lấy theo từ điển KPI (07), không
tự đặt công thức mới.

**CONFIDENCE:** Medium. **OPEN QUESTIONS:** Không.

---

## LD-060 – Business Rule Engine (LC-1103)

**KẾT LUẬN:** **Không xây engine thứ tư.** Business Rule Engine của LandCore = ghép ba engine đã có, qua một khái niệm mới là **điểm mở rộng
(extension point)**:

| Thành phần | Engine có sẵn | Vai trò |
|---|---|---|
| Điều kiện IF (AND / OR / NOT, so sánh, giá trị, vai trò, dự án, loại sản phẩm, loại giao dịch, thời gian, trạng thái) | Formula engine (`LandBase.Platform.Formulas`) | Biểu thức boolean, có phiên bản, mô phỏng, ghi lại lần đánh giá |
| Phạm vi + hiệu lực + phiên bản + duyệt | Business rules (`core.BusinessRule*`, `RuleResolver`) | Chọn bộ quy tắc cụ thể nhất (pháp nhân / loại GD / loại SP / dự án), `EffectiveFrom/To` |
| THEN = cần duyệt | Workflow engine (`wf.*`) | Bước duyệt ANY / ALL, ngưỡng tiền, SLA, ủy quyền |

**Điểm mở rộng** là chỗ code lõi hỏi engine trước một hành động, ví dụ `SAL.HOLD.CREATE`, `SAL.DEPOSIT.CREATE`, `SAL.DISCOUNT.APPLY`,
`CTR.CONTRACT.SUBMIT`, `FIN.PAYMENT.REQUEST`, `BUD.OVERRUN`. Mỗi quy tắc: `IF <biểu thức> THEN <hành động>` với tập hành động **đóng**:
`ALLOW`, `WARN(message)`, `REQUIRE_APPROVAL(workflowCode)`, `BLOCK(code, message)`.

**CƠ SỞ NGHIỆP VỤ:** Tránh trùng lặp module (ràng buộc 10-agent); ba engine đã có phiên bản / duyệt / mô phỏng / nhật ký đủ yêu cầu đề bài.

**LOGIC ĐỀ XUẤT – thứ tự đánh giá:**
1. **Core trước** (CR, LegalLimit, cổng pháp lý) – nếu Core chặn thì dừng; quy tắc cấu hình **không thể** đổi BLOCK của Core thành ALLOW.
2. Lấy các quy tắc của điểm mở rộng theo phạm vi cụ thể nhất + đang hiệu lực tại thời điểm giao dịch.
3. Đánh giá tất cả; kết quả gộp = hành động **nghiêm nhất** (BLOCK > REQUIRE_APPROVAL > WARN > ALLOW); trùng mức thì theo `Priority`.
4. Ghi một dòng đánh giá (đầu vào, phiên bản quy tắc, kết quả) – append-only.

**Chống vòng lặp:** hành động không được gọi lại engine; `FORMULA()` tham chiếu tạo **đồ thị có hướng, kiểm không chu trình khi lưu** (đã có ở Formula
engine); một hành động REQUIRE_APPROVAL không tạo giao dịch mới. **Kiểm thử trước khi kích hoạt:** API `simulate` chạy quy tắc trên bộ dữ liệu mẫu do
người cấu hình nhập hoặc trên N giao dịch gần nhất (chỉ đọc), hiển thị hành động sẽ ra; quy tắc chỉ được kích hoạt sau khi có ít nhất một lần mô phỏng
và được duyệt (LD-032).

**WORKFLOW:** Soạn → Mô phỏng → Gửi duyệt → Duyệt → Hiệu lực từ ngày → (Phiên bản mới thay thế, giao dịch cũ giữ kết quả cũ – LD-061).

**DATA MODEL:** Tái dùng `core.BusinessRule` (thêm `ExtensionPoint`, `ActionJson`) + `core.FormulaEvaluation` cho nhật ký. Migration thêm cột nullable.

**BUSINESS RULE:** Không quy tắc cấu hình nào nới lỏng Core (mọi CR trong `standards/LANDCORE_CORE_RULES.md`).

**CONFIGURATION – ánh xạ ba công ty mẫu của đề bài:**

| Công ty | Yêu cầu | Quy tắc | Hiện trạng |
|---|---|---|---|
| **A** | Cọc tối thiểu 50 triệu, tối đa 5 % (không vượt trần luật) | `SAL.DEPOSIT.CREATE`: IF `amount < 50000000` THEN BLOCK("SAL_DEPOSIT_BELOW_MIN") | Trần % **có** (`maxPctOfPrice`); **G-A đã đóng:** `SAL_DEPOSIT_POLICY.minAmount` (tùy chọn) → `SAL_DEPOSIT_BELOW_MIN` |
| **A** | Chiết khấu > 3 % cần GĐ kinh doanh, > 5 % cần TGĐ | `SAL_DISCOUNT_APPROVAL` tiers [3 → SALES_DIRECTOR, 5 → GENERAL_DIRECTOR] | **Có** |
| **B** | Giữ chỗ phải trưởng nhóm duyệt; giữ chỗ VIP (giá > 10 tỷ) phải GĐ sàn duyệt | `SAL.HOLD.CREATE`: IF `price > 10e9` THEN REQUIRE_APPROVAL("SAL_HOLD_VIP") ELSE REQUIRE_APPROVAL("SAL_HOLD") | **G-B đã đóng:** `SAL_HOLD_POLICY.requireApproval` (LD-001) **hoặc** bộ quy tắc `SAL.HOLD.CREATE` (ADR-124) → duyệt `SAL_HOLD`; định tuyến VIP → GĐ sàn bằng định nghĩa `SAL_HOLD` có `MinAmount` (số tiền = giá niêm yết chưa VAT), xem OI-25 |
| **B** | Mỗi người bán tối đa 3 giữ chỗ | `SAL_HOLD_POLICY.maxActivePerSale = 3` | **Có** |
| **C** | Không dùng giữ chỗ – đặt cọc trực tiếp | `SAL_SALES_FLOW.skipHold = true` | **G-C đã đóng:** `POST /sal/deposits/direct` khi `skipHold` – giữ chỗ 0 phút CONVERTED tự sinh cùng transaction CSDL (LD-002, V174) |
| **C** | Cọc ngoài giờ hành chính cần duyệt | `SAL.DEPOSIT.CREATE`: IF `NOT(isBusinessHours(now))` THEN REQUIRE_APPROVAL("SAL_DEPOSIT") | `ISBUSINESSHOURS` có (ADR-123); `SAL.DEPOSIT.CREATE` đã gọi engine ở cả cọc chuẩn và cọc trực tiếp (ADR-124). **Chưa có quy trình duyệt cọc** → REQUIRE_APPROVAL hiện = từ chối `SAL_DEPOSIT_APPROVAL_REQUIRED` (OI-24) |

**PERMISSION:** Soạn quy tắc = `core.rule.manage`; duyệt = `core.rule.approve` (Critical, four-eyes); xem mô phỏng = người soạn + người duyệt.

**EXCEPTION:** Engine lỗi / quy tắc không đánh giá được → **fail-closed** cho BLOCK / REQUIRE_APPROVAL (coi như cần duyệt), không bao giờ fail-open
thành ALLOW ở hành động có tiền.

**CROSS-MODULE IMPACT:** Bán hàng, HĐ, Tài chính, Ngân sách, Workflow, Platform.

**IMPLEMENTATION GUIDANCE (theo thứ tự, mỗi bước có test):** (1) `IExtensionPoint` trong Platform.Rules + đăng ký điểm; (2) gọi tại 3 điểm Bán hàng
(HOLD, DEPOSIT, DISCOUNT); (3) đóng gap G-A, G-B, G-C; (4) màn hình soạn + mô phỏng. Không đổi API hiện có ngoài thêm mã lỗi / trạng thái chờ duyệt.

**ACCEPTANCE CRITERIA:** Ba bộ quy tắc A, B, C cùng chạy trên ba tenant (hoặc ba pháp nhân) và cho kết quả đúng bảng trên; một quy tắc tham chiếu
vòng bị từ chối khi lưu; quy tắc chưa mô phỏng không kích hoạt được.

**CONFIDENCE:** High (thiết kế), Medium (khối lượng). **OPEN QUESTIONS:** Danh sách điểm mở rộng giai đoạn 2 (HĐ, Tài chính).

---

## LD-061 – Ảnh chụp cấu hình, không hồi tố (LC-1104)

**KẾT LUẬN:** Khi một chứng từ có hiệu lực ràng buộc (giữ chỗ, cọc, HĐ, lịch thanh toán, workflow đang chạy) được tạo, hệ thống **chụp** phiên bản
quy tắc / công thức / workflow đã dùng; thay đổi cấu hình sau đó **chỉ áp cho chứng từ mới**. Muốn áp cho chứng từ cũ → nghiệp vụ riêng (phụ lục HĐ,
chuyển phiên bản có duyệt), không tự động.

**CƠ SỞ:** Hợp đồng đã ký không bị thay đổi đơn phương [L]; kiểm toán truy vết được.

**LOGIC:** Đã có: `wf.WorkflowInstance.DefinitionId` (instance ở lại phiên bản cũ), `core.FormulaEvaluation` (ảnh chụp append-only), quy tắc có
`EffectiveFrom/To`. Trường tùy biến: lựa chọn **ngừng dùng** thay vì xóa; đổi biểu mẫu giữ giá trị cũ (TEST 08).

**ACCEPTANCE CRITERIA:** TEST 07 (đổi workflow khi đang chạy: instance cũ kết thúc theo phiên bản cũ), TEST 08 (đổi form giữ lịch sử), TEST 09
(thêm bước duyệt chỉ áp cho chứng từ mới).

**CONFIDENCE:** High. **OPEN QUESTIONS:** Không.
