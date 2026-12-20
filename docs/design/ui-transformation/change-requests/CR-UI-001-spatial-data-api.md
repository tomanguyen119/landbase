# CR-UI-001 – API dữ liệu không gian chỉ đọc (hình học thửa / dự án / phân khu / sản phẩm)

| Mục | Nội dung |
|---|---|
| Trạng thái | ĐỀ XUẤT – **chưa được thực hiện**, cần phê duyệt của chủ sản phẩm + kiến trúc sư trưởng + DBA |
| Người lập | Agent 01 + 03 (UI/UX transformation, Phase 1) |
| Liên quan | `03-GIS-GAP-ANALYSIS.md`, ADR-035 (sổ thửa), ADR-093 (đơn vị hành chính), ADR-106 (SQL 2014) |

## 1. Nhu cầu

GIS Workspace / "Tổng quan bản đồ" trong menu chủ sản phẩm cần vẽ ranh thửa đất, ranh dự án/phân khu và (tùy chọn) vị trí sản phẩm thấp tầng. Hiện
không có dữ liệu hình học nào đọc được (cột `prop.Property.GeoJson` không có mã đọc/ghi), không lưu CRS. Frontend **không** được tự tạo hay suy đoán tọa độ.

## 2. Đề xuất

### 2.1 Mô hình dữ liệu (một bảng mới, không sửa bảng cũ – đối chiếu model trước khi tạo, không trùng bảng)

`geo.Feature` (kind `biz`, RLS tenant + pháp nhân) – một hình học có nguồn gốc cho một đối tượng nghiệp vụ:

| Cột | Ý nghĩa |
|---|---|
| `EntityType enum(LAND_PARCEL,PROJECT,SUBDIVISION,PROPERTY)`, `EntityId id` | Đối tượng (tham chiếu logic; module sở hữu kiểm tồn tại) |
| `GeometryType enum(POINT,POLYGON,MULTIPOLYGON)` | |
| `SourceGeoJson text` | Hình học **nguyên văn như được cung cấp** (không biến đổi) |
| `CrsCode str50` | Bắt buộc, ví dụ `EPSG:4326`, `EPSG:9210`… hoặc mã nội bộ đã đăng ký (bảng `geo.CrsDefinition` sys: mã, tên, WKT/proj string, nguồn) |
| `MinX, MinY, MaxX, MaxY decimal(18,8)` | Hộp bao trong **chính CRS nguồn** (máy chủ tính từ tọa độ, không chuyển hệ) – dùng cho truy vấn bbox, chạy được cả 2014 không cần chỉ mục không gian |
| `VertexCount int`, `SizeBytes int` | Kiểm soát kích thước |
| `SourceType enum(CADASTRAL_MAP,SURVEY,CERTIFICATE_EXTRACT,DESIGN_DRAWING,OTHER)`, `SourceDocumentId id? >doc.Document`, `SourceDate date` | Nguồn gốc |
| `Status enum(DRAFT,VERIFIED,SUPERSEDED)`, `VerifiedBy`, `VerifiedAt` | Xác minh bởi người thứ hai (VerifiedBy ≠ CreatedBy), như `land.Parcel` |
| `SupersededById id?` | Lịch sử, không ghi đè |

Phương án B (khi đã kiểm chứng trên SQL 2014): thêm cột `Shape geometry` + chỉ mục không gian, sinh từ `SourceGeoJson` ở tầng ứng dụng (không trong SQL).
Phương án A (bbox số học) được đề xuất cho lát cắt 1 vì không phụ thuộc CLR/kiểu không gian và chạy giống nhau trên 2014/2016+.

Cột `prop.Property.GeoJson` hiện có: **không xóa** (không đổi schema ngoài phạm vi); đánh dấu không dùng trong tài liệu; nếu có dữ liệu thật thì di trú
sang `geo.Feature` bằng migration có báo cáo, chỉ khi CRS được người dùng khai báo.

### 2.2 API (chỉ đọc cho UI; ghi tách riêng, có quyền riêng)

| Endpoint | Mô tả |
|---|---|
| `GET /api/v1/geo/features?entityType&projectId&bbox=minX,minY,maxX,maxY&crs=…&limit` | Trả FeatureCollection; `bbox` bắt buộc khi không có `projectId`; `crs` phải trùng CRS lưu (máy chủ **không** chuyển hệ) – khác ⇒ 400 `GEO_CRS_MISMATCH` |
| `GET /api/v1/geo/features/{id}` | Một hình học + nguồn + trạng thái xác minh |
| `GET /api/v1/geo/crs` | Danh mục CRS đã đăng ký |
| `GET /api/v1/land/summary?groupBy=province|commune|legalStatus|project` | Tổng hợp quỹ đất (đếm, tổng `AreaM2`) – để UI không phải tải toàn bộ thửa |
| (ghi, giai đoạn sau) `POST /geo/features`, `POST /geo/features/{id}/verify` | Nhập GeoJSON có khai báo CRS, xác minh hai người, audit |

Thêm phân trang cho `GET /land/parcels` (`page`, `pageSize`, mặc định giữ hành vi cũ khi không truyền để không phá client hiện tại).

### 2.3 Giới hạn

- Tối đa 2 000 feature/lần, 5 MB/phản hồi, 10 000 đỉnh/feature (cấu hình được); vượt ⇒ 413/400 có mã lỗi tiếng Việt.
- Toạ độ trả nguyên văn; độ chính xác thập phân giữ nguyên nguồn.
- Về sau (hàng triệu feature): vector tile MVT `/geo/tiles/{z}/{x}/{y}.pbf` sinh trước bởi Worker theo CRS hiển thị đã phê duyệt – CR riêng.

### 2.4 Quyền & bảo mật

Quyền mới `geo.feature.view` (đọc), `geo.feature.manage` (ghi), `geo.feature.verify`; ngoài ra phải có quyền xem đối tượng gốc (`land.parcel.view`,
`prj.project.view`, `prop.property.view`) – kiểm ở service. RLS tenant + pháp nhân như mọi bảng `biz`. Audit khi ghi/xác minh. AI chỉ đọc (L1), không ghi.

## 3. Đánh giá tác động

| Hạng mục | Tác động |
|---|---|
| Module | Module mới `Geo` (hoặc trong Land) + đọc chéo qua contract của Land/Project/Property (kiến trúc: module chỉ truy vấn schema của mình) |
| Migration | 1–2 bảng mới (`geo.Feature`, `geo.CrsDefinition` sys), quyền mới, seed CRS; không sửa bảng cũ |
| Web | Thêm thư viện bản đồ (Agent GIS), sửa CSP: `worker-src 'self' blob:` (maplibre), `img-src`/`connect-src` cho nguồn ô nền nếu dùng bên ngoài |
| Hiệu năng | Truy vấn bbox trên 4 cột số + chỉ mục `(TenantId, EntityType, MinX, MinY)`; trên 2014 thêm chi phí RLS mô phỏng (`SQL2014.md` §5.3) – cần đo |
| SQL 2014 | Phương án A không dùng kiểu không gian ⇒ tương thích. Phương án B: kiểm chứng chỉ mục không gian với cơ chế bảng `_data` + view; khóa chỉ mục ≤ 900 byte |
| Bảo mật | Ranh dự án chưa công bố là thông tin nhạy cảm: không gửi ra dịch vụ bản đồ ngoài nếu chưa có quyết định (BQ GIS-3) |

## 4. Rủi ro

- Dữ liệu nguồn sai CRS (ví dụ VN-2000 nhập như WGS84) ⇒ ranh lệch hàng trăm mét. Giảm thiểu: CRS bắt buộc, kiểm tra miền giá trị (lat/lng trong khoảng Việt Nam cho EPSG:4326; X/Y hợp lý cho TM-3), xác minh hai người, hiển thị nhãn CRS + nguồn trên bản đồ.
- Người dùng hiểu ranh trên bản đồ là pháp lý ⇒ nhãn "tham khảo – căn cứ pháp lý là GCN/trích lục".
- Kích thước GeoJSON lớn làm chậm API ⇒ giới hạn §2.3.

## 5. Kế hoạch kiểm thử

Integration: đọc theo bbox/project; sai CRS ⇒ 400; vượt giới hạn ⇒ 413; không quyền đối tượng gốc ⇒ 403; tenant/pháp nhân khác ⇒ không thấy (RLS);
xác minh bởi chính người tạo ⇒ từ chối; tọa độ trả về giống hệt đầu vào (so byte). Chạy cả chế độ 2016+ và SQL 2014 (CI `sql-server-compat`).
Web: không vẽ feature thiếu CRS; empty state khi không có dữ liệu.

## 6. Câu hỏi nghiệp vụ mở

Xem `03-GIS-GAP-ANALYSIS.md` §6 (nguồn hình học, CRS gốc + phép chuyển đổi được duyệt, nền bản đồ ngoài/tự host, quy mô).
