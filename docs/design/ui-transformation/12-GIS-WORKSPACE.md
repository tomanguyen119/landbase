# 12 – GIS Workspace (Bản đồ) – kiến trúc, tương tác, chính sách hệ tọa độ

Agent 04 (GIS Experience Architect) + Agent 09 (GIS & Interactive Map) + Agent 10 (Planning & Zoning – chỉ phân tích). Quyết định: ADR-110.
Yêu cầu thay đổi phía máy chủ do nhóm Audit viết: **CR-UI-001** (API dữ liệu không gian), **CR-UI-002** (sổ quy hoạch). Tài liệu này chỉ tham chiếu theo mã.

## 1. Hiện trạng dữ liệu (đã kiểm tra trong mã nguồn)

| Dữ liệu | Hiện trạng | Hệ quả cho bản đồ |
|---|---|---|
| `land.Parcel` (src/Modules/Land, web/src/modules/land) | Mã thửa, số tờ, số thửa, địa chỉ hành chính, diện tích **nhập tay**, mục đích SD, GCN. **Không có hình học, không có tọa độ.** | Không vẽ được thửa. Tra cứu theo mã / địa chỉ hồ sơ và bảng thông tin thửa dùng được ngay. |
| `prop.Property.GeoJson` (database/model/landbase.model.mjs) | Cột `text` nullable; **không có mã C# nào đọc**, không có API trả về; không lưu hệ tọa độ. | Không dùng. Không được đoán hệ tọa độ của dữ liệu cũ trong cột này. |
| Dự án, phân khu, pháp lý, tài liệu, nhật ký | Có API đọc, không có vị trí. | Dùng cho bảng thông tin thửa. |
| Quy hoạch | Không có bảng, không có API. | Không có màn hình quy hoạch (xem §9). |
| Hệ tọa độ (CRS) | Không lưu ở đâu. | Không vẽ gì cho đến khi nguồn khai báo CRS (§4). |

## 2. Kiến trúc frontend (`web/src/modules/gis`)

```
pages/MapWorkspacePage.tsx       route /app/map (lazy chunk)
engine/index.ts                  createMapEngine() – dynamic import → chunk riêng chứa MapLibre GL
engine/maplibreEngine.ts         triển khai MapEngine bằng MapLibre GL (BSD-3, không cần API key)
engine/types.ts                  giao diện MapEngine (nguồn, lớp, feature-state, hit-test, sketch, xuất PNG, destroy)
engine/theme.ts                  màu vẽ lấy từ design token (CSS variables) – không mã màu cứng
data/types.ts                    hợp đồng SpatialSource, nhóm lớp, Bbox
data/crs.ts                      bộ kiểm tra hệ tọa độ (§4)
data/registry.ts                 SPATIAL_SOURCES (RỖNG có chủ đích) + lọc theo quyền
data/loader.ts                   tải theo khung nhìn (bbox), minZoom, trần số đối tượng, hủy vòng cũ
data/mapConfig.ts                đọc /map-config.json (bản đồ nền) lúc chạy
data/parcelApi.ts                gọi GET có sẵn (land, prj, lgl, ivm, doc, core/audit-log) – không API mới
geo/measure.ts, coords.ts, scale.ts   đo trắc địa, nhập tọa độ, thước tỷ lệ (thuần TypeScript, có kiểm thử)
state/sketch.ts                  công cụ vẽ / đo / truy vấn vùng
components/*                     LayerPanel, MapLegend, MapToolbar, StatusBar, CoordinateInput, ParcelInfoPanel, SidePanels, MapCanvas
```

- **Ranh giới module (08 §8.1)**: `modules/gis` không import `modules/land`, `modules/legal`…; bảng thông tin gọi lại **cùng endpoint GET** mà các màn hình
  đó dùng (`architecture.test.ts` chặn import chéo). Trợ lý AI dùng `domain-ui/AiContextActions` + `platform/ai-context` (đã hỗ trợ `land.Parcel`).
- **Tách engine**: mọi thành phần chỉ biết `MapEngine`. jsdom không có WebGL → kiểm thử thay `createMapEngine` bằng engine giả.
- **Kích thước gói** (vite build, 20/12/2026): bundle chính `index-*.js` 652,67 kB → 663,12 kB (+10,4 kB, toàn bộ là chuỗi tiếng Việt `gis.*` trong vi.json;
  không có mã bản đồ). Chunk route `MapWorkspacePage` 50,5 kB (gzip 15,3 kB). Chunk engine MapLibre 1 002 kB (gzip 266 kB) + CSS 71 kB, chỉ tải khi mở
  bản đồ. Worker MapLibre 506 kB (tệp `.js` riêng, nạp trong Web Worker).
- **Giải phóng bộ nhớ**: `MapCanvas` tạo engine một lần; khi rời trang gọi `destroy()` → `map.remove()` (WebGL context, worker tile, listener),
  ngắt ResizeObserver, xóa listener. Đổi bản đồ nền / giao diện sáng-tối đẩy vào engine đang sống, không tạo lại.

## 3. Bố cục và tương tác

- **Trên**: tiêu đề + mô tả; thanh công cụ nổi (kính mờ nhẹ): ẩn/hiện bảng lớp, ô tìm kiếm (mã thửa / địa chỉ hồ sơ / tọa độ), nhóm công cụ
  (Di chuyển, Chọn, Chọn nhiều, Vẽ vùng, Đo khoảng cách, Đo diện tích – nút bật/tắt `aria-pressed`), Phóng to, Thu nhỏ, Toàn màn hình, Xuất PNG.
- **Trái**: Bảng lớp dữ liệu – bản đồ nền (radio), nhóm lớp theo thứ tự cố định (Thửa đất, Ranh giới hành chính, Quy hoạch, Giao thông, Công trình, Dự án,
  Hạ tầng, Địa hình, Ảnh vệ tinh, Lớp chuyên ngành); **chỉ hiện nhóm có nguồn thật và người dùng có quyền**; không có → trạng thái rỗng trung thực nêu CR-UI-001.
  Dưới cùng: Chú giải. Trên màn hình < 1024 px bảng trượt đè lên bản đồ, mặc định đóng.
- **Giữa**: bản đồ; thông báo nổi: nền trung tính, số đối tượng bị loại do hệ tọa độ, lỗi tải.
- **Phải**: bảng thông tin không chặn (non-modal) – thông tin thửa, kết quả tìm, vị trí tọa độ, kết quả đo, thuộc tính đối tượng. Điện thoại: bảng trượt từ dưới.
- **Dưới**: nhãn **WGS 84 (EPSG:4326)**, kinh độ/vĩ độ con trỏ (thập phân 6 chữ số hoặc độ-phút-giây), mức thu phóng, thước tỷ lệ.
- **Bàn phím**: mọi nút có nhãn tiếng Việt và viền focus; bản đồ nhận phím mũi tên, +/−; khi vẽ: Enter hoàn tất, Backspace xóa điểm cuối, Esc hủy.
- **Chọn**: bấm = chọn một; Shift+bấm hoặc công cụ Chọn nhiều = thêm/bớt; chọn hiển thị bằng `feature-state` (không tải lại dữ liệu).
  Một thửa (`entityType = land.Parcel`) mở bảng thông tin thửa; đối tượng khác hiện thuộc tính nguồn.
- **Vẽ vùng**: chỉ để đo và truy vấn đối tượng đang tải (điểm đại diện nằm trong vùng); **không lưu** – chưa có API lưu hình học, giao diện nói rõ.

## 4. Chính sách hệ tọa độ (bắt buộc)

1. Mỗi `SpatialSource` **khai báo** `crs`. Chỉ `EPSG:4326` / `OGC:CRS84` (và các URN tương đương) được vẽ.
2. Không khai báo → loại (`CRS_MISSING`). Khai báo hệ khác (VN-2000 `EPSG:3405…`, `EPSG:9205…`, `EPSG:4756`, Web Mercator `EPSG:3857`…) → loại
   (`CRS_NOT_ACCEPTED`). Bộ sưu tập có thành phần `crs` (GeoJSON 2008) khác WGS 84 → loại (`CRS_MISMATCH`).
3. Từng đối tượng: mọi tọa độ phải là số hữu hạn, |kinh độ| ≤ 180, |vĩ độ| ≤ 90, đúng cấu trúc GeoJSON; tọa độ mét (VN-2000) khai báo nhầm là 4326 → loại (`OUT_OF_RANGE`).
4. Số bị loại hiện ở thông báo "Không hiển thị được: N đối tượng (hệ tọa độ chưa xác nhận)". **Không bao giờ chuyển đổi tọa độ ở trình duyệt.**
5. Dữ liệu VN-2000 chỉ lên bản đồ khi **máy chủ** trả hình học đã chuyển sang WGS 84 bằng quy trình và tham số được phê duyệt (múi chiếu, kinh tuyến trục
   theo tỉnh, 7 tham số) và lưu kèm nguồn gốc chuyển đổi (CR-UI-001). Câu hỏi nghiệp vụ ở §10.
6. Nhập tọa độ: chỉ độ WGS 84 (thập phân, dấu chấm hoặc phẩy; độ-phút-giây với N/S/E/W); giá trị mét bị từ chối.
7. Đo đạc: mặt cầu bán kính trung bình 6 371 008,8 m (haversine; diện tích theo Chamberlain & Duquette 2007), sai số dưới khoảng 0,5 % so với ellipsoid –
   chỉ tham khảo, ghi rõ trên giao diện; diện tích theo hồ sơ thửa không bị thay thế.

## 5. Bản đồ nền (cấu hình lúc chạy)

- Không có dịch vụ bản đồ bên thứ ba nào được viết cứng. Tệp `/map-config.json` do vận hành đặt cạnh `index.html`; mẫu `web/public/map-config.example.json`
  (URL `.invalid`, không phải dịch vụ thật).
- Trường: `basemaps[] {id, name, kind street|satellite|cadastral|other, type raster|vector, tiles[] ({z}/{x}/{y}) | style, tileSize, attribution (bắt buộc), maxZoom}`,
  `initialView {center [lon, lat], zoom}`. URL chỉ `https://` hoặc đường dẫn cùng máy chủ. Mục sai bị bỏ và đếm.
- Thiếu tệp, máy chủ trả `index.html` (SPA fallback) hoặc JSON hỏng → nền trung tính + ghi chú. Không có bản đồ nền mặc định từ Internet.
- Ghi nguồn: attribution hiển thị bằng điều khiển attribution của MapLibre và được vẽ vào ảnh PNG xuất ra cùng nhãn hệ tọa độ, thời điểm.
- CSP: không đổi giá trị (worker là tệp `.js` cùng nguồn, CSS đóng gói; MapLibre không dùng `eval` trong đường chạy của LandCore – hàm
  `importScriptInWorkers` có `eval` nhưng không được gọi). Khi cấu hình bản đồ nền, vận hành thêm **đúng** máy chủ vào `img-src` và `connect-src` ở cả
  nginx và IIS (hướng dẫn trong `deploy/windows-iis/HUONG-DAN-CAI-DAT-WS2016-SQL2014.md` và chú thích `headers-web.conf.template`).
- Hạn chế vận hành: IIS mỗi bản phát hành là thư mục mới → phải chép lại `map-config.json` và sửa CSP sau mỗi lần nâng cấp; Docker: gắn
  `map-config.json` vào `/usr/share/nginx/html/` bằng volume chỉ đọc. Đề nghị chủ sở hữu deploy giữ cấu hình này tự động (ngoài phạm vi agent này).

## 6. Hiệu năng (hàng nghìn → hàng triệu đối tượng)

| Quy mô | Cách làm | Trạng thái |
|---|---|---|
| ≤ ~50 000 đối tượng / lớp / khung nhìn | GeoJSON source, tải theo **bbox** khung nhìn, `minZoom` từng nguồn, hủy vòng tải cũ (AbortController, trễ 250 ms), `promoteId` + `feature-state` cho chọn, điểm gom cụm (`cluster`), đơn giản hóa (`tolerance`) | Đã làm ở frontend |
| > 50 000 | Cắt bớt tại `MAX_FEATURES_PER_SOURCE`, hiện "Hiển thị N đối tượng đầu tiên – phóng to"; | Đã làm |
| Hàng triệu | **Vector tiles** (MVT) do máy chủ phát: `/api/v1/gis/tiles/{layer}/{z}/{x}/{y}.mvt` có kiểm tra quyền, lọc pháp nhân/tenant, cache theo phiên bản dữ liệu; engine thêm nguồn `type: vector` | Một phần của CR-UI-001 |

Gợi ý máy chủ (CR-UI-001): cột `geometry` SQL Server (SRID 4326) + chỉ mục không gian; truy vấn `STIntersects` theo bbox; trả GeoJSON có `crs`, `bbox`,
`idProperty`; RLS như bảng hiện có.

## 7. Bảng thông tin thửa – nguồn từng mục

| Mục | Nguồn hiện tại | Khi không có |
|---|---|---|
| Thông tin thửa | `GET /land/parcels/{id}` | — |
| Diện tích | Diện tích hồ sơ (nhập tay) | Diện tích hình học: chưa có ranh giới (CR-UI-001) |
| Vị trí | Số tờ, số thửa, địa chỉ, xã, tỉnh (huyện cũ chỉ đọc) | Tọa độ / ranh giới: CR-UI-001 |
| Loại đất | Mã mục đích SD + thời hạn | — |
| Chủ sở hữu | — | Sổ thửa chưa lưu chủ sử dụng; quyền xem chờ quyết định |
| Hồ sơ pháp lý | `GET /lgl/legal-documents?projectId=` (theo dự án, ghi rõ) | Thửa chưa gắn dự án / thiếu `lgl.document.view` |
| Quy hoạch | — | CR-UI-002 |
| Dự án liên quan | `GET /prj/projects/{id}`; phương án đầu tư có thửa (`GET /ivm/cases`) | Thiếu quyền / chưa gắn |
| Giao dịch | — | Chưa có liên kết thửa ↔ giao dịch |
| Lịch sử biến động | `GET /core/audit-log?entityName=land.Parcel&entityId=` | Thiếu `core.audit.view` |
| Tài liệu | `GET /doc/documents/{certificateDocumentId}`, mở bằng link ký có hạn | Chưa gắn GCN / thiếu quyền |
| Trợ lý AI | `AiAskButtons` + `useAiContext({type:'land.Parcel'})` | Thiếu `ai.assistant.use`; câu trả lời gắn nhãn "suy luận, cần xác minh" |

Mỗi truy vấn chỉ chạy khi người dùng có quyền mà máy chủ sẽ kiểm tra; giao diện không ghi gì.

## 8. Cái gì chạy được bây giờ / sau khi có máy chủ

| Chức năng | Bây giờ | Sau CR-UI-001 / CR-UI-002 |
|---|---|---|
| Mở bản đồ, nền trung tính hoặc bản đồ nền cấu hình | Có | — |
| Tìm thửa theo mã / tên / số GCN / địa chỉ hồ sơ, bảng thông tin thửa | Có | Thêm bay tới ranh thửa |
| Đi tới tọa độ, tọa độ con trỏ, thước tỷ lệ | Có | — |
| Đo khoảng cách / diện tích, vẽ vùng | Có (không lưu) | Lưu vùng nếu có API |
| Lớp thửa, dự án, ranh giới… | Trạng thái rỗng trung thực | Đăng ký `SpatialSource` trong `data/registry.ts` |
| Chọn / chọn nhiều / truy vấn vùng | Mã có, kiểm thử với nguồn giả trong test | Hoạt động với dữ liệu thật |
| Quy hoạch | Không có màn hình | Sau CR-UI-002 |

## 9. Quy hoạch & phân vùng (Agent 10 – phân tích, không làm màn hình)

Không có backend quy hoạch nên **không có màn hình quy hoạch giả**; bảng thông tin thửa ghi "Chưa có dữ liệu – CR-UI-002". Mọi giá trị quy hoạch hiển thị
sau này phải đến từ dữ liệu lưu trữ có nguồn, ngày và trạng thái xác minh. Sổ quy hoạch tối thiểu cần (đề xuất cho CR-UI-002):

| Nhóm | Trường |
|---|---|
| Định danh | mã hồ sơ quy hoạch, tên đồ án, loại quy hoạch (chung / phân khu 1/2000 / chi tiết 1/500 / sử dụng đất…), cấp quy hoạch, pháp nhân, dự án liên quan |
| Căn cứ pháp lý | **nguồn** (cơ quan, cổng thông tin, bản giấy), **số quyết định phê duyệt**, **ngày ký**, ngày hiệu lực, **cơ quan phê duyệt**, người ký, tệp quyết định + bản vẽ (tài liệu, mã băm) |
| Nội dung theo ô / lô | mã ô quy hoạch, chức năng sử dụng đất (mã theo danh mục), mật độ xây dựng tối đa, hệ số sử dụng đất, tầng cao tối đa / tối thiểu, chỉ giới đường đỏ / xây dựng, khoảng lùi, diện tích ô (ghi theo hồ sơ) |
| Hình học | ranh ô quy hoạch, **hệ tọa độ gốc** (VN-2000, múi chiếu, kinh tuyến trục), bản WGS 84 do máy chủ chuyển đổi + tham số và người duyệt chuyển đổi |
| Xác minh | **trạng thái xác minh** (chưa xác minh / đã đối chiếu bản gốc / có sai khác), người nhập, người xác minh (khác người nhập – bốn mắt), thời điểm, ghi chú sai khác |
| Lịch sử | **lịch sử điều chỉnh**: mỗi lần điều chỉnh là bản ghi mới (số QĐ điều chỉnh, ngày, cơ quan, phạm vi, bản thay thế), không ghi đè; quan hệ thay thế / bị thay thế; nhật ký audit |
| Liên kết | thửa đất ↔ ô quy hoạch (tỷ lệ diện tích giao nhau do máy chủ tính trên WGS 84 hoặc hệ gốc – cần quyết định), hiệu lực theo ngày |

Hiển thị đề xuất: lớp "Quy hoạch" chỉ khi có bản ghi **đã xác minh**; mỗi ô hiện số QĐ, ngày, cơ quan, trạng thái xác minh; bản chưa xác minh có nhãn
cảnh báo; AI chỉ tóm tắt từ bản ghi, không kết luận "được xây / không được xây".

## 10. Câu hỏi nghiệp vụ (chờ đánh số)

1. Nhà cung cấp bản đồ nền (đường phố, vệ tinh, địa chính) và giấy phép / điều khoản ghi nguồn, giới hạn lượt tải, được phép xuất ảnh hay không.
2. Hệ tọa độ dữ liệu nguồn: VN-2000 múi 3° hay 6°, kinh tuyến trục theo từng tỉnh; tham số chuyển đổi sang WGS 84 do ai cung cấp và phê duyệt.
3. Nguồn dữ liệu địa chính (bản đồ địa chính số, trích lục, đơn vị đo đạc), tần suất cập nhật, ai chịu trách nhiệm đối chiếu.
4. Ai được xem thông tin chủ sử dụng / chủ sở hữu trên bản đồ (dữ liệu cá nhân, Nghị định 13/2023), có che một phần hay không.
5. Sổ quy hoạch: nguồn chính thức nào được chấp nhận, ai xác minh, có cần lưu bản vẽ gốc.
6. Vùng vẽ trên bản đồ có cần lưu (ví dụ khoanh vùng nghiên cứu đầu tư) không – nếu có cần API và quyền riêng.
