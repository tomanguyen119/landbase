# 03 – GIS Gap Analysis: dữ liệu không gian thực có trong LandCore

Mục đích: xác định **GIS Workspace hiển thị được gì với dữ liệu thật hôm nay** và phần nào cần backend (Change Request). Nguyên tắc (UI_BRIEF):
không biến đổi tọa độ, không sửa hình học, không giả định hệ tọa độ; dữ liệu không khai báo / chứng minh được CRS thì **không vẽ**.

## 1. Kết luận nhanh

| Câu hỏi | Trả lời | Bằng chứng |
|---|---|---|
| Web có thư viện bản đồ? | **Không** (không maplibre/leaflet/openlayers/deck.gl) | `web/package.json` |
| CSP cho phép tải ô bản đồ / font / style từ máy chủ ngoài? | **Không**: `img-src 'self' data: blob:`, `connect-src 'self'`, `style-src 'self'`, `worker-src` không khai báo (rơi về `default-src 'self'`) | `deploy/nginx/templates/snippets/headers-web.conf.template:4`, `deploy/windows-iis/web.config:152` |
| CSDL có cột hình học? | Chỉ **một** cột: `prop.Property.GeoJson nvarchar(max) NULL` | `database/model/landbase.model.mjs:583`, `database/migrations/V002__tables.sql:1912` |
| Có mã đọc/ghi `GeoJson`? | **Không** – `PropertyService` không SELECT/INSERT/UPDATE cột này; không API nào trả về | `grep -rn GeoJson src` (trừ bin/obj): 0 kết quả |
| Kiểu `geography`/`geometry`, SRID, NetTopologySuite, `Microsoft.SqlServer.Types`? | **Không có** ở đâu trong `src/`, model, migration | `grep -rniE "geography|geometry|srid|SqlGeography|NetTopologySuite" src database` |
| Lưu hệ tọa độ (CRS)? | **Không** – không cột, không cấu hình, không tài liệu nêu VN-2000/WGS84 | model, docs |
| Tọa độ điểm (lat/lng) dự án / thửa? | **Không** | model `prj.Project`, `land.Parcel` |
| Ranh giới đơn vị hành chính? | **Không** – `core.AdminUnit` chỉ có mã, tên, cấp, cha, hiệu lực, văn bản nguồn | model dòng 292–306 |

**⇒ Hôm nay không có dữ liệu nào đủ điều kiện để vẽ lên bản đồ.** Một GIS Workspace thật cần CR-UI-001 (API hình học chỉ đọc + khai báo CRS +
nguồn dữ liệu được phê duyệt) và một quyết định về nền bản đồ (tự host hay nhà cung cấp được duyệt, kèm sửa CSP).

## 2. Dữ liệu "không gian" phi hình học đang có (dùng được ngay)

| Bảng | Cột liên quan vị trí / diện tích | API web đang dùng | Ghi chú |
|---|---|---|---|
| `land.Parcel` (sổ thửa đất, ADR-035/093/104) | `Province`, `District?` (tên cũ), `Ward?`, `ProvinceCode?`, `CommuneCode?`, `Address?`, `MapSheetNo?` (số tờ bản đồ), `ParcelNo?` (số thửa), `AreaM2` (>0), `LandUsePurpose`, `UseTerm?`, `CertificateNo?`, `CertificateDocumentId?`, `LegalStatus` (UNVERIFIED/VERIFIED/DISPUTED, xác minh bởi người thứ hai) | `GET /land/parcels?legalStatus&projectId&q`, `GET /land/parcels/{id}` | Danh sách **không phân trang** – ổn với vài trăm thửa, không ổn với hàng chục nghìn. `addressCodeStatus` báo mã hành chính hợp lệ/không |
| `prj.Project` | `ProvinceCode`, `WardCode?`, `Address?`, `LandAreaM2?`, `GrossFloorAreaM2?`, `PlannedUnits?`, `Status` | `GET /prj/projects` | |
| `prj.Subdivision` | cây phân khu/block/tòa, `LandAreaM2?`, `SalesGateLevel` | qua chi tiết dự án | Không có hình |
| `prop.Property` | `LandAreaM2?`, `NetAreaM2?`, `GrossAreaM2?`, … ; `GeoJson` (không dùng) | `GET /prop/properties`, `/prop/inventory` | Bảng hàng = lưới tầng × căn (sơ đồ logic, **không** phải bản đồ) |
| `core.AdminUnit` / `AdminUnitRelease` | 2 cấp tỉnh/xã từ 01/7/2025, phiên bản theo hiệu lực, nguồn văn bản | `GET /core/admin-units…` | Không có ranh giới |
| `lgl.LegalDocument` + `LegalDocumentType.Category` (`PLANNING`, `LAND`, …) | Văn bản pháp lý theo dự án/phân khu, ngày ban hành/hiệu lực, trạng thái xác minh | `GET /lgl/legal-documents` | Văn bản quy hoạch có, chỉ tiêu quy hoạch không |

## 3. GIS Workspace giai đoạn 1 – làm được với dữ liệu thật (frontend only)

| Thành phần | Nguồn | Trạng thái hiển thị |
|---|---|---|
| Khung Workspace (panel trái: lớp/bộ lọc; vùng chính; panel phải: thuộc tính) | — | Vùng chính hiện **empty state trung thực**: "Chưa có dữ liệu hình học có khai báo hệ tọa độ – cần nâng cấp máy chủ (CR-UI-001)". Không nền bản đồ, không tọa độ giả |
| Cây hành chính Tỉnh → Xã với số dự án / số thửa / tổng diện tích | `/core/admin-units`, `/prj/projects`, `/land/parcels` (gom theo `ProvinceCode`/`CommuneCode`; thửa chỉ có tên tự do thì gom "chưa mã hoá") | Dữ liệu thật |
| Chỉ mục tờ bản đồ / số thửa (bảng sắp theo `MapSheetNo`, `ParcelNo`) | `/land/parcels` | Dữ liệu thật – đây là "định vị địa chính" dạng văn bản, không vẽ |
| Bảng thuộc tính thửa: diện tích (`tabular-nums`, m²), mục đích, thời hạn, GCN, trạng thái pháp lý + người/ngày xác minh | `/land/parcels/{id}` | Dữ liệu thật |
| Phân bố trạng thái pháp lý (VERIFIED/UNVERIFIED/DISPUTED) theo diện tích | `/land/parcels` | Dữ liệu thật |
| Văn bản quy hoạch liên quan dự án | `/lgl/legal-documents` lọc loại nhóm `PLANNING` | Hiện số hiệu, cơ quan ban hành, ngày, trạng thái xác minh – không diễn giải chỉ tiêu |
| Bảng hàng dạng sơ đồ (không địa lý) | `/prop/inventory` | Dữ liệu thật |

Không làm ở giai đoạn 1: tile nền OSM/Google/Mapbox (CSP + giấy phép + dữ liệu đi ra ngoài), đọc `GeoJson` (không có API), vẽ điểm theo địa chỉ
(geocoding = gửi địa chỉ ra dịch vụ ngoài + suy đoán tọa độ ⇒ vi phạm nguyên tắc), tự chuyển VN-2000 ↔ WGS84.

## 4. Cần backend (→ Change Request)

| Nhu cầu | CR |
|---|---|
| Lưu & trả hình học thửa / dự án / phân khu / sản phẩm, khai báo CRS, truy vấn bbox, giới hạn kích thước, quyền + RLS, vector tile về sau | CR-UI-001 |
| Sổ chỉ tiêu quy hoạch (khu chức năng, mật độ, tầng cao, hệ số SDĐ…) có nguồn, ngày, trạng thái xác minh | CR-UI-002 |
| Sổ chủ sở hữu / người sử dụng đất / đồng sở hữu gắn thửa | CR-UI-003 |
| API tổng hợp quỹ đất (khi số thửa lớn) và phân trang `GET /land/parcels` | ghi trong CR-UI-001 §2.6 |

## 5. Lưu ý kỹ thuật cho CR (SQL Server 2014 chế độ tương thích – ADR-106)

- Kiểu `geography`/`geometry` và chỉ mục không gian có từ SQL Server 2008, có ở bản Standard/Express ⇒ không cần Enterprise. **Phải kiểm chứng**
  trong CI SQL 2014: (a) chỉ mục không gian đi theo bảng khi migrator chuyển bảng sang schema bóng `<schema>_data` (`ALTER SCHEMA … TRANSFER`) và
  dựng view `WITH CHECK OPTION`; (b) view lọc RLS không cản trình tối ưu dùng chỉ mục không gian; (c) kế hoạch thực thi bbox với hàm RLS mô phỏng.
- `geography` trên 2014 có giới hạn: đa giác phải nằm trong một bán cầu, hướng vòng (ring orientation) bắt buộc; `geometry` không có giới hạn này nhưng
  không biết đơn vị/hệ quy chiếu ngoài số SRID. Hệ VN-2000 phẳng (TM-3, theo kinh tuyến trục từng tỉnh) **không** dùng được với `geography`.
- Không dùng `Microsoft.SqlServer.Types` (CLR, phụ thuộc Windows native) ở API .NET 8 trên Linux: đề xuất trả WKB/GeoJSON sinh phía máy chủ
  (`STAsBinary()`) hoặc lưu GeoJSON gốc + cột bbox số học (xem CR-UI-001 phương án).
- Hàm JSON trên 2014 là bản mô phỏng T-SQL chậm (`SQL2014.md` §5.3) ⇒ không phân tích GeoJSON trong SQL.

## 6. Câu hỏi nghiệp vụ mở (chuyển integrator → `BUSINESS_QUESTIONS.md`)

1. Nguồn hình học thửa: bản đồ địa chính số từ Văn phòng đăng ký đất đai, trích lục/trích đo trên GCN, hay bản vẽ DWG/SHP của chủ đầu tư? Ai chịu trách nhiệm xác minh?
2. Hệ tọa độ dữ liệu gốc: VN-2000 múi 3° kinh tuyến trục nào (theo tỉnh)? Có cần hiển thị trên nền WGS84 không – nếu có, phép chuyển đổi (7 tham số) do ai phê duyệt?
3. Nền bản đồ: được phép gửi vùng nhìn/tọa độ dự án ra nhà cung cấp bản đồ bên ngoài không (bảo mật thông tin dự án chưa công bố)? Hay bắt buộc tự host ô bản đồ?
4. Quy mô dự kiến: bao nhiêu thửa/tenant (hàng trăm, hàng chục nghìn, hàng triệu)? Quyết định có cần vector tile.
