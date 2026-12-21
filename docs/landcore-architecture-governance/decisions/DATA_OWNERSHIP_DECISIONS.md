# QUYẾT ĐỊNH VỀ SỞ HỮU DỮ LIỆU (DATA OWNERSHIP)

> Agent 11 · 21/12/2026 · Mẫu quyết định chuẩn (PHẦN VII). Trạng thái / người duyệt: `BUSINESS_DECISION_LOG.md`.
> Nguyên tắc chung: **mỗi dữ liệu gốc có đúng một phân hệ chủ sở hữu** – chỉ chủ sở hữu được ghi; phân hệ khác đọc qua hợp đồng
> (`*.Contracts`) hoặc nhận sự kiện (outbox). Kiến trúc đã ép điều này: test kiến trúc cấm module A import module B (10/10 pass).

## 1. Bảng chủ sở hữu dữ liệu gốc

| Dữ liệu gốc | Chủ sở hữu (module / schema) | Ai được ghi | Ai được đọc (qua Contracts / sự kiện) | Ghi chú |
|---|---|---|---|---|
| Pháp nhân, tenant, người dùng, vai trò, quyền | Platform `core.*` | Quản trị hệ thống (step-up với quyền Critical) | Mọi module | AI không bao giờ đổi quyền (CR-25) |
| Mô hình kinh doanh, bật/tắt phân hệ | Platform `core.BusinessProfile`, `BusinessModuleSetting` | `core.bizconfig.manage` | Shell (menu), mọi module (LD-031) | Có lịch sử `BusinessConfigChange` |
| Quy tắc nghiệp vụ, công thức, ngưỡng pháp luật | Platform `core.BusinessRule*`, `core.Formula*`, `core.LegalLimit` | Người cấu hình + duyệt; `LegalLimit` chỉ qua migration | Mọi module (`IRuleResolver`, `ILegalLimits`) | LD-009, LD-060, LD-061 |
| Dự án, giai đoạn, phân khu, block | Project `prj.*` | Project | Sản phẩm, Bán hàng, Pháp lý, Xây dựng, Tài chính | LD-040, LD-041 |
| Sản phẩm (căn / lô / nền), thuộc tính, giá niêm yết, trạng thái hàng | Property `prop.*` | Property; trạng thái HOLD/BOOKED/SOLD do Sales yêu cầu qua `IPropertyStatusService` | Bán hàng, Đại lý, GIS, Báo cáo | CR-01, CR-02; LD-042 |
| Hồ sơ pháp lý, cổng mở bán, phong tỏa | Legal `lgl.*` | Pháp lý | Bán hàng / Sản phẩm / HĐ qua `ISalesGateEligibility` | LD-010, LD-011, LD-014 |
| Khách hàng, lead, cơ hội | CRM `crm.*` | CRM; Sales cập nhật giai đoạn qua sự kiện | Bán hàng, HĐ, Thu tiền, Cổng KH | LD-006, LD-007 |
| Giữ chỗ, booking, đặt cọc, giao dịch | Sales `sal.*` | Sales | HĐ, Thu tiền, Hoa hồng, CRM, Báo cáo | LD-002 |
| Hợp đồng mua bán, phụ lục, chuyển nhượng | Contract `ctr.*` | Hợp đồng | Thu tiền, Kế toán, Bàn giao, Cổng KH | LD-013 |
| Lịch thanh toán, phiếu thu, công nợ, lãi chậm trả | Collection `col.*` | Thu tiền (thủ quỹ xác nhận) | Kế toán, Bán hàng, HĐ, Cổng KH | LD-022 |
| Đề nghị thanh toán, hoàn tiền | Finance `fin.*` | Tài chính (duyệt theo workflow) | Kế toán, Xây dựng, Hoa hồng | LD-008, LD-020 |
| Ngân sách dự án, cam kết chi | Budget `bud.*` | Ngân sách (duyệt workflow) | Xây dựng, Mua sắm, Tài chính, Báo cáo | LD-020 |
| Bút toán, sổ cái, kỳ kế toán | Accounting `acc.*` | Kế toán (KTT khóa sổ) | Báo cáo | CR-11, CR-25; AI không ghi sổ |
| Chính sách hoa hồng, bảng tính, chi trả | Commission / Agency `com.*`, `agy.*` | Hoa hồng; chi qua `fin` | Đại lý, Kế toán | LD-008 |
| HĐ nhà thầu, khối lượng, nghiệm thu, mốc | Construction `cst.*` | Xây dựng | Tài chính (cam kết), Dự án (tiến độ) | LD-024..026 |
| Tài sản, khấu hao, thuê | Asset `ast.*` | Tài sản | Kế toán | LD-034 (G1) |
| Dữ liệu không gian (ranh, lớp bản đồ) | GIS `gis.*` | GIS | Sản phẩm, Dự án | Không đổi CRS / cấu trúc (ràng buộc UI) |
| Nhật ký kiểm toán, lịch sử trạng thái | Platform (append-only) | Hệ thống | Kiểm toán, Ban điều hành | LD-052 |

---

## LD-005 – Trạng thái cuối và chủ sở hữu trạng thái (LC-0502, LC-0802)

**KẾT LUẬN:** Mỗi đối tượng có **một máy trạng thái do module chủ sở hữu giữ**; module khác chỉ *yêu cầu* chuyển trạng thái qua Contracts, không
ghi cột Status của module khác. Trạng thái cuối (không quay lại): Giao dịch `COMPLETED, EXPIRED, RELEASED, CANCELLED, TERMINATED, SWAPPED_OUT`;
Giữ chỗ `CONVERTED, EXPIRED, RELEASED`; Cọc `APPLIED, REFUNDED, FORFEITED, CANCELLED`; HĐ `LIQUIDATED, TERMINATED, CANCELLED`; Hoàn tiền `PAID, CANCELLED`.

**CƠ SỞ NGHIỆP VỤ:** Một sự thật – một nơi ghi. Trạng thái cuối là căn cứ hạch toán và pháp lý, mở lại làm sai sổ và lịch sử.

**LOGIC ĐỀ XUẤT:** Muốn "mở lại" → tạo đối tượng mới liên kết đối tượng cũ (`ReplacesId`), không sửa trạng thái cuối.

**WORKFLOW:** Theo máy trạng thái ở `standards/REAL_ESTATE_BUSINESS_STANDARD.md` §2.

**DATA MODEL:** Có: bảng lịch sử trạng thái + kiểm tra chuyển hợp lệ trong service. Không cần bảng mới.

**BUSINESS RULE:** CR-22 (không chuyển trái máy trạng thái – trạng thái cuối bất biến), CR-21 (mọi chuyển có lịch sử, người, lý do).

**CONFIGURATION:** Không cấu hình được (Core). Tên hiển thị của trạng thái cấu hình được (nhãn), mã thì không.

**PERMISSION:** Không có quyền nào cho phép sửa trạng thái cuối, kể cả quản trị.

**EXCEPTION:** Nhập sai do người dùng → nghiệp vụ đảo (hủy + tạo lại) có duyệt, không UPDATE trực tiếp.

**CROSS-MODULE IMPACT:** Mọi module có trạng thái.

**IMPLEMENTATION GUIDANCE:** Đã đúng ở Sales / Contract / Finance. Kiểm thêm khi review: không có câu `UPDATE <schema khác>.… SET Status`.

**ACCEPTANCE CRITERIA:** Chuyển từ trạng thái cuối → `INVALID_TRANSITION` (đã có test cho Sales). Grep không thấy ghi chéo schema.

**CONFIDENCE:** High. **OPEN QUESTIONS:** Không.

---

## LD-006 – Hiển thị và bảo vệ khách hàng (LC-0504)

**KẾT LUẬN:** Khách hàng là dữ liệu của **doanh nghiệp (tenant)**, không của người bán. Mặc định: người bán thấy khách mình phụ trách; trưởng nhóm
thấy của nhóm; đại lý chỉ thấy khách do đại lý đưa vào. **Bảo vệ khách** (protection) theo cấu hình: khách đã được người bán A đăng ký và còn trong
thời hạn bảo vệ thì người khác không tạo giao dịch cho khách đó nếu chưa có chuyển giao có duyệt.

**CƠ SỞ NGHIỆP VỤ:** Tránh tranh chấp hoa hồng giữa người bán / đại lý – nguyên nhân tranh chấp phổ biến nhất trong phân phối BĐS [K].
Thông tin cá nhân của khách được bảo vệ theo NĐ 13/2023/NĐ-CP về bảo vệ dữ liệu cá nhân [L] → che số điện thoại / giấy tờ khi không có quyền.

**LOGIC ĐỀ XUẤT:** Khóa trùng khách = số giấy tờ định danh, nếu không có thì số điện thoại chuẩn hóa. Khi tạo lead trùng → báo "đã có người phụ trách",
không tiết lộ thông tin cá nhân của khách cho người không có quyền.

**WORKFLOW:** Đăng ký khách → Bảo vệ N ngày → (Giao dịch → bảo vệ kéo dài đến khi giao dịch kết thúc) | (Hết hạn → khách tự do) | Chuyển giao (duyệt).

**DATA MODEL:** `crm.Customer` (có), thêm `crm.CustomerProtection` (khách, người/đại lý, từ, đến, nguồn, trạng thái).

**BUSINESS RULE:** Quy tắc cấu hình `CRM_PROTECTION_POLICY`: `protectionDays`, `extendOnActivity`, `scope` (SALE | AGENCY | NONE).

**CONFIGURATION:** Phạm vi pháp nhân / dự án. Doanh nghiệp môi giới nhỏ có thể đặt `scope = NONE`.

**PERMISSION:** `crm.customer.view` (phạm vi toàn tenant – mới), `crm.customer.reassign` (đã có). Xem dữ liệu định danh đầy đủ = `crm.customer.pii.view`.

**EXCEPTION:** Khách tự liên hệ người khác và yêu cầu đổi → chuyển giao có duyệt + ghi lý do.

**CROSS-MODULE IMPACT:** Bán hàng (kiểm bảo vệ khi tạo giữ chỗ), Hoa hồng (người hưởng), Đại lý.

**IMPLEMENTATION GUIDANCE:** Sales gọi `ICustomerProtection.CanTransact(customerId, sellerId)`; CRM là chủ sở hữu.

**ACCEPTANCE CRITERIA:** Người bán B tạo giữ chỗ cho khách đang được A bảo vệ → `CUSTOMER_PROTECTED`; sau chuyển giao được duyệt → thành công.

**CONFIDENCE:** Medium (số ngày bảo vệ là lựa chọn kinh doanh). **OPEN QUESTIONS:** Số ngày mặc định; có bảo vệ theo dự án hay toàn tenant.

---

## LD-008 – Chi hoa hồng qua đề nghị thanh toán (LC-0510)

**KẾT LUẬN:** Module Hoa hồng **tính và duyệt bảng tính**; việc **chi tiền** luôn đi qua `fin.PaymentRequest` (Tài chính) và ghi sổ qua Kế toán.
Hoa hồng không có đường chi tiền riêng.

**CƠ SỞ NGHIỆP VỤ:** Một cửa chi tiền → một chỗ kiểm soát ngân sách, chứng từ, hóa đơn và thuế TNCN / GTGT của đại lý [N].

**LOGIC ĐỀ XUẤT:** Điều kiện ghi nhận hoa hồng theo chính sách (ký HĐ / thu đủ x %); bảng tính duyệt → tạo đề nghị thanh toán liên kết; trạng thái chi
quay về qua sự kiện `PaymentRequestPaid`.

**WORKFLOW:** Sự kiện đủ điều kiện → Bảng tính (DRAFT) → Duyệt → Đề nghị thanh toán → Duyệt chi → Chi → Hạch toán.

**DATA MODEL:** Có `com.*`; liên kết `PaymentRequestId` trên dòng chi.

**BUSINESS RULE:** CR-14 (không chi vượt căn cứ), CR-11 (không sửa chứng từ đã ghi sổ), giao dịch bị hủy sau khi đã chi → tạo khoản thu hồi (không xóa dòng đã chi).

**CONFIGURATION:** Chính sách hoa hồng theo dự án / đại lý / thời gian (đã có), điều kiện ghi nhận.

**PERMISSION:** Duyệt bảng tính ≠ người lập; duyệt chi theo workflow Tài chính.

**EXCEPTION:** Thu hồi hoa hồng khi hủy giao dịch: tạo công nợ phải thu đại lý, cấn trừ kỳ sau nếu chính sách cho phép.

**CROSS-MODULE IMPACT:** Đại lý, Tài chính, Kế toán, Bán hàng.

**IMPLEMENTATION GUIDANCE:** Giữ hiện trạng; bổ sung luồng thu hồi khi chưa có.

**ACCEPTANCE CRITERIA:** Không có API nào trong `com` tạo phiếu chi; mỗi lần chi có `PaymentRequestId`.

**CONFIDENCE:** High. **OPEN QUESTIONS:** Thuế khấu trừ cho cá nhân môi giới – KTT xác nhận (Proposed phần thuế).

---

## LD-020 – Định nghĩa ngân sách: Budget / Committed / Actual / Paid (LC-0601, LC-1108)

**KẾT LUẬN:** Bốn thước đo, một định nghĩa cho toàn hệ thống:
- **Budget** – ngân sách được duyệt (theo phiên bản);
- **Committed** – giá trị HĐ / PO đã ký còn hiệu lực (PO đóng → chỉ tính giá trị đã nhận);
- **Actual** – chi phí đã nghiệm thu / hóa đơn hợp lệ;
- **Paid** – tiền đã chi.
**Còn lại = Budget − max(Committed, Actual)**.

**CƠ SỞ NGHIỆP VỤ:** Tránh đếm hai lần (một HĐ vừa cam kết vừa thực tế) và tránh "còn tiền ảo" khi PO đã đóng. Xử lý mâu thuẫn A06 / A07 (LC-1108).

**LOGIC ĐỀ XUẤT:** Theo dòng ngân sách: Committed tăng khi ký HĐ nhà thầu / PO; Actual tăng khi nghiệm thu; Paid tăng khi chi. Vượt ngân sách → hành
động theo cấu hình (WARN / REQUIRE_APPROVAL / BLOCK, LD-060).

**WORKFLOW:** Lập → Duyệt ngân sách → Điều chỉnh (phiên bản mới, duyệt) → Khóa khi quyết toán dự án.

**DATA MODEL:** `bud.*` (có); số liệu tính từ chứng từ, không nhập tay.

**BUSINESS RULE:** BR-FIN-01..03 (BUSINESS_RULES.md).

**CONFIGURATION:** `FIN_BUDGET_CONTROL`: `overBudgetAction`, `tolerancePct`.

**PERMISSION:** `bud.budget.approve` (Critical – hiện chưa đòi step-up, xem LD-054); điều chỉnh cần người duyệt khác người lập.

**EXCEPTION:** Phát sinh khẩn cấp (an toàn) → cho ghi nhận và duyệt bổ sung sau, có cờ.

**CROSS-MODULE IMPACT:** Xây dựng, Mua sắm, Tài chính, Báo cáo.

**IMPLEMENTATION GUIDANCE:** Một hàm tính duy nhất trong module Ngân sách (`bud`); Xây dựng đọc qua Contracts.

**ACCEPTANCE CRITERIA:** Ví dụ Budget 100, HĐ 60, nghiệm thu 70 → còn 30; PO 20 đóng sau khi nhận 5 → Committed tính 5.

**CONFIDENCE:** High. **OPEN QUESTIONS:** Không.

---

## LD-023 – Thời điểm ghi nhận doanh thu bán BĐS (LC-0608)

**KẾT LUẬN (Proposed – cần KTT duyệt):** Doanh thu bán BĐS ghi nhận **khi bàn giao** (chuyển giao phần lớn rủi ro và lợi ích), không phải khi ký HĐ
hay khi thu tiền. Tiền thu trước bàn giao là **người mua trả tiền trước**. Booking / cọc **không phải doanh thu** (CR-12).

**CƠ SỞ NGHIỆP VỤ:** VAS 14 (điều kiện ghi nhận doanh thu bán hàng) và hướng dẫn tại TT 200/2014/TT-BTC về BĐS; điều kiện cụ thể (bàn giao, hoàn tất,
không còn nghĩa vụ đáng kể) phải KTT xác nhận theo chính sách kế toán của doanh nghiệp. Agent 11 không tự kết luận phần thuế GTGT / TNDN tạm nộp.

**LOGIC ĐỀ XUẤT:** Sự kiện `HandoverCompleted` → Kế toán lập bút toán doanh thu (bản nháp chờ KTT duyệt); thu tiền trước → TK người mua trả trước.

**WORKFLOW:** Thu tiền theo tiến độ → (Bàn giao) → Bút toán doanh thu nháp → KTT duyệt → Ghi sổ.

**DATA MODEL:** Không thêm; dùng bút toán và liên kết giao dịch.

**BUSINESS RULE:** CR-12, CR-25 (AI không ghi sổ), CR-20 (thẩm quyền duyệt).

**CONFIGURATION:** `ACC_REVENUE_RECOGNITION` (`trigger`: HANDOVER mặc định) – thay đổi cần KTT.

**PERMISSION:** Chỉ KTT ghi sổ; AI chỉ gợi ý bút toán.

**EXCEPTION:** Bán đất nền / chuyển nhượng QSDĐ, cho thuê dài hạn trả trước → quy tắc riêng, KTT quyết.

**CROSS-MODULE IMPACT:** Bàn giao, Kế toán, Báo cáo, Thuế.

**IMPLEMENTATION GUIDANCE:** Chưa làm tự động; chỉ làm sau khi KTT duyệt.

**ACCEPTANCE CRITERIA:** Không có bút toán doanh thu nào được tạo từ sự kiện ký HĐ / thu tiền.

**CONFIDENCE:** Medium. **OPEN QUESTIONS:** BQ về thuế GTGT trên tiền thu trước và TNDN tạm nộp (OPEN_ISSUES OI-05).

---

## LD-035 – Mô hình dữ liệu phân phối cho nhiều CĐT (LC-0106, LC-1106)

**KẾT LUẬN:** Nhà phân phối dùng **một tenant**; mỗi CĐT mà họ phân phối là một **đối tác (Principal)**, dự án được gắn `PrincipalId`. Sản phẩm, giá và
chính sách vẫn là của CĐT (bản sao có nguồn và thời điểm đồng bộ), nhà phân phối không được sửa giá niêm yết. Không chia sẻ dữ liệu giữa các tenant.

**CƠ SỞ NGHIỆP VỤ:** Nhà phân phối F1 bán cho nhiều CĐT với chính sách khác nhau; dữ liệu khách của nhà phân phối thuộc nhà phân phối.

**LOGIC ĐỀ XUẤT:** Giỏ hàng nhập từ CĐT (file / API đối tác hiện có) → `prop.*` với `SourceSystem`, `SourceAt`, `VerificationStatus` (yêu cầu "mọi
dữ liệu có nguồn, thời điểm, trạng thái xác minh"). Giữ chỗ trên hàng của CĐT = yêu cầu sang CĐT, trạng thái căn lấy từ CĐT là gốc.

**WORKFLOW:** Nhận giỏ hàng → Bán (giữ chỗ / yêu cầu khóa căn) → Xác nhận từ CĐT → Đặt cọc / HĐ (CĐT là bên bán) → Phí phân phối (G2, LD-034).

**DATA MODEL:** Thêm `core.Principal` (đối tác CĐT), `prj.Project.PrincipalId?`; `prop.*` thêm cột nguồn đồng bộ.

**BUSINESS RULE:** Không ghi đè giá nhận từ CĐT; mâu thuẫn trạng thái → trạng thái CĐT thắng, báo lệch.

**CONFIGURATION:** Chính sách bán của từng CĐT = quy tắc cấu hình phạm vi dự án (đã có scope Project).

**PERMISSION:** Người bán chỉ thấy dự án của CĐT được phân.

**EXCEPTION:** Mất kết nối CĐT → không cho giữ chỗ "cứng", chỉ ghi nhận yêu cầu.

**CROSS-MODULE IMPACT:** Dự án, Sản phẩm, Bán hàng, Hoa hồng, Tích hợp.

**IMPLEMENTATION GUIDANCE:** Lộ trình G2; cần migration mới (thêm cột nullable – không phá dữ liệu cũ) + rollback.

**ACCEPTANCE CRITERIA:** Hai dự án của hai CĐT trong một tenant có chính sách giữ chỗ khác nhau, áp đúng (xem TEST 03).

**CONFIDENCE:** Medium. **OPEN QUESTIONS:** Giao thức xác nhận khóa căn với CĐT (API / thủ công).

---

## LD-042 – Tầng, thuộc tính sản phẩm và liên kết phương án đầu tư (LC-0204, LC-0306)

**KẾT LUẬN:** Tầng / hướng / view / diện tích là **thuộc tính của sản phẩm** (Property); thuộc tính mở rộng dùng trường tùy biến (custom field) có
mã bất biến. Sản phẩm liên kết phương án đầu tư qua dự án / giai đoạn; khi phương án đổi phiên bản thì **không sửa ngược** sản phẩm đã bán.

**CƠ SỞ NGHIỆP VỤ:** Thuộc tính sản phẩm là dữ liệu được ghi vào HĐ – phải ổn định và truy vết được.

**LOGIC ĐỀ XUẤT:** Đổi thuộc tính của sản phẩm đã có giao dịch đang hoạt động → bị chặn hoặc cần duyệt (CR-05 – giao dịch đã chụp thuộc tính).

**WORKFLOW:** Tạo / nhập sản phẩm → Kiểm (Pháp lý / Kỹ thuật) → Mở bán.

**DATA MODEL:** Có `prop.Property` + custom field; lựa chọn ngừng dùng thay vì xóa (`CustomFieldOption`).

**BUSINESS RULE:** Không xóa giá trị trường tùy biến đã dùng (LD-061).

**CONFIGURATION:** Bộ trường theo loại sản phẩm.

**PERMISSION:** `prop.property.manage`; thuộc tính khóa khi có giao dịch.

**EXCEPTION:** Sai sót đo đạc → điều chỉnh có duyệt + phụ lục HĐ.

**CROSS-MODULE IMPACT:** Bán hàng, HĐ, GIS.

**IMPLEMENTATION GUIDANCE:** Không cần thay đổi lớn.

**ACCEPTANCE CRITERIA:** Sửa diện tích căn đang DEPOSITED → bị chặn (`PROPERTY_LOCKED`) hoặc cần duyệt.

**CONFIDENCE:** High. **OPEN QUESTIONS:** Không.

---

## LD-051 – Dự án nhiều pháp nhân (LC-0901)

**KẾT LUẬN:** Một dự án có **một pháp nhân chủ đầu tư chính**; có thể có thêm pháp nhân hợp tác (BCC / liên doanh) với vai trò được ghi rõ. Mỗi giao
dịch / HĐ / phiếu thu thuộc **đúng một pháp nhân bên bán** – sổ sách tách theo pháp nhân.

**CƠ SỞ NGHIỆP VỤ:** Hóa đơn, thuế, sổ kế toán gắn với pháp nhân; HĐ mua bán phải có một bên bán xác định [L].

**LOGIC ĐỀ XUẤT:** `prj.ProjectLegalEntity` (dự án, pháp nhân, vai trò, tỷ lệ, hiệu lực). Sản phẩm / giai đoạn chỉ ra pháp nhân bán.

**WORKFLOW:** Thiết lập dự án → gắn pháp nhân → mỗi giai đoạn chọn pháp nhân bán.

**DATA MODEL:** Thêm bảng liên kết nếu chưa có; giao dịch đã có `LegalEntityId`.

**BUSINESS RULE:** Không đổi pháp nhân bán của giao dịch đã có tiền.

**CONFIGURATION:** Quy tắc cấu hình phạm vi pháp nhân (đã có) → mỗi pháp nhân con có workflow riêng (TEST 05).

**PERMISSION:** Người dùng được phân theo pháp nhân (RLS).

**EXCEPTION:** Chia doanh thu BCC → KTT quyết, ngoài phạm vi Agent 11 (Proposed).

**CROSS-MODULE IMPACT:** Dự án, Bán hàng, Kế toán, Báo cáo hợp nhất.

**IMPLEMENTATION GUIDANCE:** Migration thêm bảng (không đổi cột cũ) + rollback.

**ACCEPTANCE CRITERIA:** Hai giai đoạn của một dự án do hai pháp nhân bán → phiếu thu / bút toán tách đúng pháp nhân.

**CONFIDENCE:** Medium. **OPEN QUESTIONS:** Kế toán BCC (KTT).

---

## LD-052 – Quyền xem kiểm toán cấp tập đoàn (LC-0902)

**KẾT LUẬN:** Kiểm toán nội bộ tập đoàn được **quyền đọc** nhật ký kiểm toán và báo cáo của mọi pháp nhân con trong tenant, **không có quyền ghi**,
và mọi lần xem dữ liệu nhạy cảm đều được ghi lại.

**CƠ SỞ NGHIỆP VỤ:** Kiểm soát nội bộ tập đoàn [N]; tách nhiệm vụ.

**LOGIC ĐỀ XUẤT:** Vai trò `GROUP_AUDITOR` với quyền `*.view` + `core.audit.view` (mở rộng phạm vi đa pháp nhân); RLS mở theo danh sách pháp nhân được phân.

**WORKFLOW:** Không có (chỉ đọc).

**DATA MODEL:** Không thêm; nhật ký append-only có sẵn.

**BUSINESS RULE:** CR-21 (lịch sử không ghi đè), CR-23 (phạm vi dữ liệu), CR-26.

**CONFIGURATION:** Danh sách pháp nhân được phân cho người kiểm toán.

**PERMISSION:** Không có quyền ghi; cấp vai trò này = quyền Critical (step-up, LD-054).

**EXCEPTION:** Không.

**CROSS-MODULE IMPACT:** Platform, Báo cáo.

**IMPLEMENTATION GUIDANCE:** Thêm vai trò mẫu trong seed vai trò (không đổi logic quyền hiện có).

**ACCEPTANCE CRITERIA:** Người kiểm toán gọi API ghi → 403; xem được nhật ký hai pháp nhân được phân, không xem được pháp nhân khác.

**CONFIDENCE:** High. **OPEN QUESTIONS:** Không.
