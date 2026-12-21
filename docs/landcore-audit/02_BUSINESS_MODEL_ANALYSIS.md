# 02 – Phân tích mô hình kinh doanh bất động sản và đối chiếu với LandCore

> Agent 01 – Real Estate Business Strategy Architect. Ngày rà soát: 21/12/2026. Phạm vi: 10 loại hình doanh nghiệp BĐS, quy trình, cơ cấu tổ
> chức, nghiệp vụ đặc thù, đầu vào / đầu ra, điểm bàn giao giữa phòng ban – đối chiếu với phân hệ hiện có của LandCore
> (`web/src/shells/internal/navigation.ts`, `src/Modules/*`, `database/model/landbase.model.mjs`).
> Kiến trúc cấu hình theo mô hình: [09_CUSTOMIZATION_ARCHITECTURE.md](09_CUSTOMIZATION_ARCHITECTURE.md). Hướng dẫn theo vai trò: [roles/](roles/).
>
> Quy ước: căn cứ pháp lý chỉ nêu tên luật, **cần đối chiếu văn bản gốc** (Luật Kinh doanh BĐS 2023, Luật Đất đai 2024, Luật Nhà ở 2023 có hiệu
> lực từ 2025). Không có quy tắc pháp lý / kế toán nào được tự đặt ra trong tài liệu này.

## 1. Bản đồ phân hệ LandCore hiện có (as-implemented)

| ModuleKey (web) | Schema / module (backend) | Menu (nhóm) | Nghiệp vụ chính đã có | Workflow duyệt đã đăng ký |
|---|---|---|---|---|
| `land` | `land` – M03 `src/Modules/Land` | Đất đai | Sổ thửa đất, GCN, xác minh pháp lý bởi người thứ hai | – |
| `investment` | `ivm` – M03 | Đất đai | Hồ sơ cơ hội / phương án đầu tư, phân tích, dòng tiền dự kiến | `INVESTMENT_CASE` |
| `legal` | `lgl` – M05 `src/Modules/Legal` | Pháp lý | Văn bản pháp lý, loại văn bản, Sales Gate (điều kiện mở bán) | `SALES_GATE` |
| `project` | `prj` – M04 | Dự án & sản phẩm | Dự án, giai đoạn, phân khu, thành viên | – |
| `property` | `prop` – M06 | Dự án & sản phẩm | Quỹ căn, loại sản phẩm, 7 chiều trạng thái, lịch sử trạng thái | – |
| `pricing` | `prop` – M06 | Dự án & sản phẩm | Bảng giá có phiên bản, chính sách, khuyến mãi, mẫu lịch thanh toán | `PRICE_LIST`, `SALES_POLICY`, `PAYMENT_PLAN_TEMPLATE` |
| `crm` | `crm` – M08 | Khách hàng & giao dịch | Khách hàng (PII mã hoá), lead, cơ hội, hoạt động, nghi trùng / gộp | – |
| `marketing` | `mkt` – M07 | Khách hàng & giao dịch | Chiến dịch, chi phí, lead theo chiến dịch | – |
| `sales` | `sal` – M09 | Khách hàng & giao dịch | Giữ chỗ, báo giá, đặt cọc, hủy, đổi căn | `QUOTATION_DISCOUNT`, `TRANSACTION_CANCEL`, `UNIT_SWAP` |
| `agency` | `agy` – M10 | Khách hàng & giao dịch | Đối tác đại lý, hợp đồng phân phối, phân giỏ hàng, hoa hồng **phải trả** | `AGENCY_CONTRACT`, `AGENCY_COMMISSION_POLICY`, `AGENCY_COMMISSION_STATEMENT` |
| `contract` | `ctr` – M11 | Hợp đồng & công nợ | Mẫu HĐ, HĐ mua bán từ giao dịch đã cọc, ký 4 mắt, đổi phương thức | `SALE_CONTRACT`, `CONTRACT_TEMPLATE`, `DOC_TEMPLATE`, `PAYMENT_METHOD_CHANGE` |
| `collection` | `col`, `pay` – M12 | Hợp đồng & công nợ | Lịch thanh toán, phiếu thu 2 người, phân bổ, nhắc nợ, phạt chậm trả | `LATE_PENALTY_POLICY` |
| `handover` | `hdo` – M21 | Bàn giao & CSKH | Kế hoạch, đủ điều kiện 4 mắt, hẹn, kiểm tra, lỗi, biên bản, bảo hành | `HANDOVER_PLAN` |
| `customer-service` | `cs` – M13 | Bàn giao & CSKH | Ticket yêu cầu / khiếu nại, SLA | – |
| `construction` | `ops` – M14 | Thi công & mua sắm | Mốc tiến độ, xác nhận người thứ hai, đợt thu theo tiến độ | – |
| `procurement` | `pur` – M15 | Thi công & mua sắm | NCC, đề nghị mua, đơn mua, nhận hàng, hóa đơn NCC, cổng NCC | `PURCHASE_REQUEST` |
| `accounting` | `gl` – M17 | Tài chính & kế toán | Hệ thống TK, kỳ, bút toán 2 người, hạch toán tự động, cân đối thử | – |
| `finance` | `fin` – M17 | Tài chính & kế toán | Phải trả, đề nghị thanh toán, quỹ / ngân hàng, hoàn tiền, dòng tiền | `PAYMENT_REQUEST`, `CUSTOMER_REFUND` |
| `budget` | `bud` – M18 | Tài chính & kế toán | Ngân sách dự án theo mã chi phí, so với cam kết | `BUDGET` |
| `asset` | `ast` – M16 | Tài chính & kế toán | Sổ tài sản, điều chuyển, khấu hao, thanh lý | `ASSET_DISPOSAL` |
| `hr` | `hr` – M02 | Quản trị | Phòng ban, chức danh, quản lý trực tiếp (nguồn người duyệt) | – |
| `reporting` | `rpt` – M19 | Tài liệu & báo cáo | Report Studio (15 bộ dữ liệu), dashboard động (4 mẫu), chỉ tiêu | `TARGET_PLAN` |
| `documents` | `doc` – nền tảng | Tài liệu & báo cáo | Tài liệu có phiên bản, chia sẻ có hạn, sinh tài liệu từ mẫu | – |
| `workflow` | `wf` – nền tảng | Tổng quan | Hộp duyệt, ủy quyền, định nghĩa chuỗi duyệt | – |
| `admin` | `core` – nền tảng | Quản trị | Người dùng, vai trò, pháp nhân, quy tắc, danh mục, trường tùy chỉnh, công thức, tự động hoá | `ROLE_ASSIGNMENT`, `BUSINESS_RULE` |
| `ai` | `ai` – nền tảng | AI | Trợ lý chỉ đọc / gợi ý | `AI_DATA_POLICY` |
| `gis` | – | Tổng quan | Bản đồ thửa / dự án / sản phẩm | – |
| `portals` | cổng `cs.portal`, `agy.portal`, `pur.portal` | (ngoài menu nội bộ) | Cổng khách hàng, đại lý, nhà cung cấp | – |

Nhận xét chung: LandCore được thiết kế **từ góc nhìn chủ đầu tư bán sơ cấp** (sản phẩm luôn thuộc một dự án; giao dịch đi từ giữ chỗ → cọc → HĐ mua
bán → thu theo tiến độ → bàn giao). Đây là lõi mạnh và nhất quán. Các mô hình khác dùng lại được phần lớn lõi, nhưng có **khoảng trống thật**
(mục 4) – được ghi rõ trong catalogue (`BusinessModelCatalogue.EnterpriseTypes[].Gaps`) và hiện lên màn hình khuyến nghị, không giả lập.

## 2. Mười loại hình doanh nghiệp – quy trình, tổ chức, đầu vào / đầu ra, đối chiếu

Mã loại hình là mã trong catalogue `src/Platform/LandBase.Platform.Rules/BusinessModel/BusinessModelCatalogue.cs` (trùng `EnterpriseType` của
`web/src/platform/processes/types.ts`, cộng thêm `URBAN_INDUSTRIAL_PARK`).

### 2.1. Chủ đầu tư dự án (`DEVELOPER`)
- **Quy trình lõi:** quỹ đất → chủ trương / phê duyệt đầu tư → pháp lý dự án (quy hoạch, GPXD, nghiệm thu móng, đủ điều kiện bán / huy động vốn –
  cần đối chiếu văn bản gốc) → mở bán (Sales Gate) → giữ chỗ / cọc → HĐ mua bán → thu theo tiến độ → thi công → bàn giao → cấp GCN → bảo hành / vận hành.
- **Tổ chức:** HĐQT / Ban TGĐ; Đầu tư – phát triển dự án; Pháp chế; Ban QLDA / thi công; Kinh doanh (GĐKD, sàn nội bộ, sale admin); Marketing;
  Kế toán – tài chính (KTT, kế toán công nợ, thủ quỹ); Mua sắm; CSKH – bàn giao; Kiểm soát nội bộ; IT.
- **Đầu vào:** quỹ đất, vốn, phê duyệt, thiết kế, giá vốn; **đầu ra:** sản phẩm bán / cho thuê mua, HĐ, dòng tiền thu, biên bản bàn giao, GCN.
- **Bàn giao giữa phòng ban:** Pháp chế → Kinh doanh (Sales Gate mở) · Kinh doanh → Kế toán (cọc, đợt thu) · Kinh doanh → Pháp chế (HĐ rà soát) ·
  Thi công → Kế toán (mốc tiến độ sinh đợt thu) · Kế toán → CSKH (đủ điều kiện bàn giao: đã thanh toán đủ) · CSKH → Pháp chế (hồ sơ GCN).
- **LandCore:** phủ gần đủ. Cần có: legal, project, property, pricing, crm, sales, contract, collection, accounting, finance.
- **Khoảng trống:** GPMB (ngoài phạm vi theo quyết định chủ DN); tiến độ thi công chi tiết (WBS / khối lượng) – chỉ có mốc.

### 2.2. Doanh nghiệp phát triển dự án (`PROJECT_DEVELOPMENT`)
- **Quy trình:** tìm quỹ đất → thẩm định → lập dự án, xin chủ trương → quản lý thiết kế, thi công → chuyển nhượng dự án / hợp tác (BCC, góp vốn)
  hoặc tự kinh doanh.
- **Tổ chức:** Đầu tư; Pháp lý dự án; QLDA – kỹ thuật; Tài chính dự án; Mua sắm / đấu thầu.
- **LandCore:** land, investment, legal, project, budget, procurement, construction, accounting, finance.
- **Khoảng trống:** chuyển nhượng dự án / hợp tác đầu tư chưa có phân hệ; hợp đồng tư vấn / tổng thầu thanh toán theo khối lượng chưa có.

### 2.3. Công ty phân phối (`DISTRIBUTOR`)
- **Quy trình:** ký HĐ phân phối với CĐT (nhận quỹ căn, chính sách, phí) → triển khai bán qua đội ngũ và đại lý F2 → giữ chỗ / cọc (thường tiền vào
  tài khoản CĐT) → đối soát doanh số với CĐT → nghiệm thu, thu phí phân phối → chi hoa hồng cho sale / F2.
- **Tổ chức:** GĐ kinh doanh, các sàn / đội, sale admin, marketing, kế toán.
- **LandCore:** project, property, pricing, crm, sales, marketing (+ agency cho F2).
- **Khoảng trống:** **phí phân phối phải thu từ CĐT và đối soát với CĐT** (hệ thống chỉ có hoa hồng phải trả); HĐ phân phối theo chiều nhận.

### 2.4. Sàn giao dịch (`EXCHANGE`)
- **Quy trình:** nhận ủy quyền / niêm yết sản phẩm của nhiều CĐT, chủ sở hữu → kiểm tra pháp lý sản phẩm đưa vào kinh doanh → giới thiệu, dẫn khách
  → tổ chức giao dịch, xác nhận giao dịch qua sàn (cần đối chiếu văn bản gốc) → thu phí dịch vụ.
- **LandCore:** project, property, pricing, legal, crm, sales, marketing.
- **Khoảng trống:** niêm yết và xác nhận giao dịch qua sàn; chứng chỉ hành nghề môi giới của nhân viên.

### 2.5. Công ty môi giới (`BROKERAGE`)
- **Quy trình:** khai thác nguồn hàng (chủ nhà ký gửi, CĐT) và nguồn khách → tư vấn, dẫn xem → đàm phán → hỗ trợ ký → thu phí môi giới → chia hoa hồng.
- **LandCore:** crm, marketing là lõi; project / property / sales dùng được cho hàng dự án.
- **Khoảng trống:** nguồn hàng thứ cấp (sản phẩm không thuộc dự án), HĐ dịch vụ môi giới, phí môi giới phải thu, chứng chỉ hành nghề.

### 2.6. Quản lý và khai thác BĐS (`ASSET_MANAGEMENT`)
- **Quy trình:** tiếp nhận bàn giao từ CĐT → vận hành (an ninh, vệ sinh, kỹ thuật) → dịch vụ cư dân, yêu cầu / khiếu nại → bảo trì tài sản kỹ thuật →
  thu phí dịch vụ định kỳ → báo cáo chủ sở hữu / ban quản trị.
- **LandCore:** property, customer-service, asset, accounting, finance (+ handover cho bảo hành, procurement, budget).
- **Khoảng trống:** hóa đơn phí dịch vụ / điện nước định kỳ; kinh phí bảo trì phần sở hữu chung; ban quản trị (cần đối chiếu văn bản gốc).

### 2.7. Cho thuê BĐS (`LEASING`)
- **Quy trình:** marketing mặt bằng → khách thuê → đàm phán → HĐ thuê (kỳ hạn, cọc thuê, điều chỉnh giá, gia hạn) → bàn giao mặt bằng →
  hóa đơn tiền thuê định kỳ → gia hạn / chấm dứt / hoàn cọc.
- **LandCore:** property, crm, customer-service, accounting, finance.
- **Khoảng trống:** **chưa có giao dịch thuê** – bán hàng / thu tiền theo mô hình mua bán; trạng thái `OccupancyStatus = LEASED` có nhưng không có
  nghiệp vụ sinh ra nó. Đây là khoảng trống lớn nhất nếu khách hàng mục tiêu là doanh nghiệp cho thuê.

### 2.8. Đầu tư và mua bán BĐS (`INVESTMENT`)
- **Quy trình:** tìm cơ hội → thẩm định, định giá → quyết định đầu tư → mua (đặt cọc, HĐ mua, thanh toán cho bên bán) → nắm giữ / khai thác →
  bán lại → đánh giá hiệu quả danh mục.
- **LandCore:** land, investment, legal, accounting, finance, reporting.
- **Khoảng trống:** chiều **mua** tài sản và danh mục đầu tư có định giá lại.

### 2.9. Phát triển KĐT / KCN (`URBAN_INDUSTRIAL_PARK`)
- **Quy trình:** như CĐT nhưng quy mô nhiều giai đoạn, hạ tầng kỹ thuật lớn; bán nền / sản phẩm (KĐT) hoặc cho thuê lại đất có hạ tầng (KCN),
  thu phí hạ tầng, quản lý nhà đầu tư thứ cấp.
- **LandCore:** gần như toàn bộ phân hệ CĐT + construction, procurement, budget.
- **Khoảng trống:** cho thuê lại đất KCN (trả một lần / hằng năm), phí sử dụng hạ tầng, nhà đầu tư thứ cấp.

### 2.10. Tập đoàn đa công ty, đa dự án (`CONGLOMERATE`)
- **Quy trình:** công ty mẹ điều hành vốn, chiến lược, nhân sự chủ chốt; các pháp nhân con mỗi nơi một mô hình (công ty dự án, phân phối, vận hành,
  thi công); báo cáo hợp nhất, giao dịch nội bộ.
- **LandCore:** đa pháp nhân có sẵn (`core.LegalEntity`, `LegalEntityOwnership`, RLS theo pháp nhân, xem gộp `X-Legal-Entity-Id: ALL`).
  Cấu hình mới cho phép **loại hình riêng theo pháp nhân** (`core.BusinessProfile.ScopeLegalEntityId`).
- **Khoảng trống:** hợp nhất BCTC, loại trừ giao dịch nội bộ (GAP_AUDIT P3 #25); ngân sách cấp tập đoàn / công ty / phòng ban.

## 3. Ma trận loại hình × phân hệ (từ catalogue `BMC-2026.12.1`)

C = cần có · N = nên có · · = tùy chọn. Phân hệ lõi (`admin`, `workflow`, `documents`) luôn bật. Phụ thuộc được cộng tự động (ví dụ chọn `sales`
thì `property`, `pricing`, `crm`, `legal` thành cần có).

| Phân hệ | DEV | PDEV | DIST | EXCH | BROK | AM | LEAS | INV | KĐT/KCN | GROUP |
|---|---|---|---|---|---|---|---|---|---|---|
| land | N | C | · | · | · | · | · | C | C | N |
| investment | N | C | · | · | · | · | · | C | C | N |
| legal | C | C | (C)¹ | C | (N)¹ | · | · | C | C | C |
| project | C | C | C | C | N | N | N | N | C | C |
| property | C | N | C | C | N | C | C | N | C | N |
| pricing | C | · | C | C | (N)¹ | · | N | · | C | N |
| crm | C | · | C | C | C | N | C | N | C | N |
| marketing | N | · | C | C | C | · | N | · | N | · |
| sales | C | · | C | C | N | · | · | N | C | N |
| agency | N | · | N | N | · | · | · | · | N | · |
| contract | C | · | N | N | · | · | · | N | C | N |
| collection | C | · | · | N | · | · | · | N | C | N |
| handover | N | · | · | · | · | N | N | · | N | · |
| customer-service | N | · | N | N | N | C | C | · | N | · |
| construction | N | C | · | · | · | · | · | · | C | · |
| procurement | N | C | · | · | · | N | · | · | C | · |
| budget | N | C | · | · | · | N | · | N | C | C |
| accounting | C | C | N | N | N | C | C | C | C | C |
| finance | C | C | N | N | N | C | C | C | C | C |
| asset | N | N | · | · | · | C | N | N | N | N |
| reporting / hr / ai | N | N | N | N | N | N | N | C/N | N | C |

¹ Do phụ thuộc (sales cần legal, pricing).

## 4. Đối chiếu nghiệp vụ chuẩn – LandCore: khoảng trống theo mức độ

| # | Khoảng trống | Loại hình bị ảnh hưởng | Mức | Đề xuất |
|---|---|---|---|---|
| G1 | Giao dịch thuê (HĐ thuê, cọc thuê, kỳ thu, gia hạn) | LEASING, AM, KĐT/KCN | Cao | Phân hệ "Cho thuê" mới dùng lại prop/crm/col; cần thiết kế ADR riêng |
| G2 | Phí / hoa hồng phải thu từ CĐT, đối soát với CĐT | DISTRIBUTOR, EXCHANGE, BROKERAGE | Cao | Mở rộng `agy` theo chiều nhận hoặc phân hệ "Doanh thu dịch vụ" |
| G3 | Nguồn hàng thứ cấp (sản phẩm không thuộc dự án) | BROKERAGE, EXCHANGE, INVESTMENT | Trung bình | Cho phép "dự án ảo" / nguồn hàng ký gửi – cần quyết định nghiệp vụ |
| G4 | Hợp nhất BCTC, giao dịch nội bộ | CONGLOMERATE | Cao (tập đoàn) | GAP_AUDIT P3 #25 – chờ KTT tập đoàn |
| G5 | Hóa đơn dịch vụ định kỳ (phí quản lý, điện nước) | AM, KĐT/KCN | Trung bình | Dùng chung với G1 (kỳ thu định kỳ) |
| G6 | Chiều mua tài sản, danh mục đầu tư | INVESTMENT | Trung bình | Mở rộng `ivm` |
| G7 | Chuyển nhượng dự án / BCC | PROJECT_DEVELOPMENT | Trung bình | Hồ sơ trong `ivm` + `lgl` |
| G8 | Chứng chỉ hành nghề môi giới, niêm yết qua sàn | EXCHANGE, BROKERAGE | Trung bình | Trường tùy chỉnh trên hồ sơ nhân viên (dùng `core.CustomField`) + chờ pháp chế |
| G9 | Không có cấu hình theo mô hình: mọi tenant thấy đủ 40+ menu của CĐT | tất cả | Trung bình (UX) | **Đã làm** – ADR-112 (xem 09) |

## 5. Dữ liệu tổ chức đã có và cách dùng lại
- `core.LegalEntity.EntityType` (HOLDING / PROJECT_COMPANY / DISTRIBUTION / OPERATIONS / CONSTRUCTION / OTHER) mô tả **vai trò pháp nhân trong tập
  đoàn**; `IsDeveloper` đánh dấu chủ đầu tư. Hai trường này **được lưu nhưng không điều khiển nghiệp vụ nào** (chỉ hiện nhãn ở màn hình pháp nhân).
  Cấu hình mới không thay chúng: loại hình kinh doanh của pháp nhân chỉ ghi khi khác doanh nghiệp. Gợi ý ánh xạ cho người dùng:
  PROJECT_COMPANY/IsDeveloper → DEVELOPER, DISTRIBUTION → DISTRIBUTOR, OPERATIONS → ASSET_MANAGEMENT, HOLDING → CONGLOMERATE.
- `hr.Department` / `hr.EmployeeProfile` là nguồn người duyệt theo tổ chức (DEPARTMENT_HEAD / DIRECT_MANAGER) – dùng cho mọi mô hình.
- Vai trò mẫu ở `docs/design/05-AUTHORIZATION.md` §8 – catalogue chỉ **gợi ý** mã vai trò, tenant tự tạo.

## 6. Kết luận
LandCore phục vụ tốt **chủ đầu tư, KĐT, tập đoàn có công ty dự án**; phục vụ được phần lớn **phân phối / sàn / môi giới hàng dự án**; chưa phục vụ
được lõi nghiệp vụ của **cho thuê, vận hành tòa nhà, đầu tư mua bán thứ cấp**. Cấu hình doanh nghiệp (ADR-112) giúp mỗi doanh nghiệp chỉ thấy phân
hệ phù hợp và **thấy rõ khoảng trống** thay vì dùng sai phân hệ bán sơ cấp cho nghiệp vụ thuê / dịch vụ.
