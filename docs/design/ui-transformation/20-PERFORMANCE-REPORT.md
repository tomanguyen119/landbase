# 20 – Báo cáo hiệu năng web và GIS (Agent 19, đợt 3)

Phạm vi: chỉ frontend (`web/`). Không đổi API, route, quyền, dữ liệu không gian hay hệ toạ độ. Mọi route giữ nguyên đường dẫn và màn hình.
Quy trình: đo → sửa → đo lại. Số liệu dưới đây là số đo thật trên máy CI dùng chung (4 CPU, nhiều agent chạy song song), không làm tròn có lợi.

## 1. Cách đo

| Phép đo | Cách làm |
|---|---|
| Kích thước bundle | `npx vite build --manifest` vào thư mục tạm, một script Node đọc `dist/.vite/manifest.json` và cộng các chunk JS trong **bao đóng import tĩnh** của từng đường đi (entry; entry + `InternalShell` + `HomePage`; + `MapWorkspacePage` + `maplibreEngine`). KiB = 1024 byte; gzip mức 9. |
| Thành phần chunk chính | Build có sourcemap, cộng byte theo file nguồn bằng `source-map-js` (có sẵn trong `node_modules`). |
| Trình duyệt thật | Build → máy chủ tĩnh Node nhỏ (fallback SPA, gửi đúng CSP production `script-src 'self'; style-src 'self'`, `/api/*` trả 401 vì không chạy API) → Chromium (Playwright) mở `/auth/login` và `/app`, đếm file JS đã tải đến khi form đăng nhập hiện, ghi lỗi CSP trong console. Máy chủ được tắt sau mỗi lần đo. |
| DataTable 5.000 dòng | `web/src/design-system/DataTable.perf.test.tsx` (vitest + jsdom). Cùng bài test chạy trên `DataTable.tsx` cũ (git HEAD) để có số "trước". |
| Bộ kiểm tra CRS 100.000 thửa | `web/src/modules/gis/data/perf.test.ts` (polygon 5 đỉnh, WGS 84, một polygon VN-2000 mét giấu giữa). |

## 2. Trước / sau

| Chỉ số | Trước | Sau | Ghi chú |
|---|---|---|---|
| Chunk entry (`index-*.js`) | **720,5 KiB** (223,3 KiB gz) | **46,7 KiB** (11,0 KiB gz) | Mục tiêu < 250 KiB cho chunk entry: đạt. |
| JS trên đường đăng nhập `/auth/login` (bao đóng tĩnh) | 720,5 KiB / 223,3 KiB gz, 1 file | 726,6 KiB / 225,0 KiB gz, 9 file | **Tổng byte không giảm** – xem §3.1. Phần lớn nay là chunk vendor/i18n bền cache. |
| JS khi mở `/app` (entry + shell + trang chủ) | 812,1 KiB / 257,7 KiB gz, 39 file | 823,9 KiB / 258,2 KiB gz, 19 file | Ít request hơn một nửa (icon gom chunk). |
| JS khi mở `/app/map` (thêm workspace + MapLibre) | 1.847,1 KiB / 532,1 KiB gz, 44 file | 1.839,1 KiB / 524,5 KiB gz, 18 file | |
| Chunk bản đồ `maplibreEngine-*.js` | 979,1 KiB / 257,2 KiB gz | 979,3 KiB / 257,3 KiB gz | Vẫn lazy: chỉ tải khi bản đồ hiện. Worker MapLibre là file riêng cùng origin (CSP). |
| Tổng JS trong `dist` | 3.607,1 KiB / 1.081,6 KiB gz, 246 file | 3.623,5 KiB / 1.083,2 KiB gz, 207 file | |
| Chromium: `/auth/login` | 2 file JS (gồm `theme-init.js`), 721 KiB, form hiện sau 268 ms | 10 file JS, 727 KiB, form hiện sau 218 ms | Máy chủ cục bộ không nén, không độ trễ mạng – chỉ so sánh tương đối. 0 lỗi CSP cả hai. |
| Chromium: `/app` khi chưa đăng nhập (chuyển về login) | 40 file JS, 813 KiB | 20 file JS, 825 KiB | 0 lỗi CSP. |
| `dist/index.html` | 1 `<script src>` ngoài, không inline | như cũ: không `<script>`/`<style>` inline | Vite 8/rolldown không chèn polyfill modulepreload inline (chỉ thêm `<link rel="modulepreload">`). |
| DataTable 5.000 dòng – render lần đầu (cửa sổ) | 43 ms | 42 ms | Đã cửa sổ hoá từ trước: ≤ 30 dòng trong DOM. |
| DataTable – sắp xếp 5.000 dòng theo diện tích (click → render) | 62–70 ms | 25–32 ms | |
| DataTable – sắp xếp 5.000 dòng theo mã chữ tiếng Việt | **289–306 ms** | **41–47 ms** | `localeCompare` với options tạo collator mới mỗi lần so sánh. |
| DataTable – số lần đọc `value()` mỗi lần sắp xếp | 98.170 | 5.000 | |
| DataTable – đọc lại `value()` khi cha render lại với mảng `columns` mới (cùng dữ liệu) | 98.170 (sắp xếp lại mỗi lần render) | 0 | |
| DataTable – số ô render lại khi cuộn trong cùng một dòng | 44 | 0 | |
| CRS validator – 100.000 polygon | — (chưa có phép đo) | 124–131 ms | Ngưỡng test 1.500 ms. Không tối ưu thêm (xem §5). |
| `loadSources` 50.010 đối tượng (kiểm tra + cắt 50.000) | — | 54–61 ms | |

## 3. Đã thay đổi

### 3.1 Bundle (`web/vite.config.ts`, `web/src/app/router.tsx`)
- **Route lazy.** `HomePage` (kéo theo `DashboardPanel` và cả bộ biểu đồ) và `NotFoundPage` chuyển sang `lazy` của route. Chỉ đường đăng nhập
  (đăng nhập, đổi / quên / đặt lại mật khẩu) còn nằm trong entry. Mọi `path` giữ nguyên; `*` ngoài cùng có thêm `errorElement` (`RouteError`)
  để lỗi tải chunk sau khi phát hành bản mới hiện nút "Thử lại" thay vì trang lỗi mặc định.
- **Chia chunk có tên** (`build.rolldownOptions.output.codeSplitting.groups`, Vite 8 dùng rolldown – `manualChunks` đã lỗi thời):
  `vendor-react` (react, react-dom, scheduler, react-router, zustand – 232 KiB), `vendor-data` (@tanstack/query, i18next, react-i18next –
  93 KiB), `i18n-vi` (vi.json – 274 KiB), `icons` (icon lucide dùng ở ≥ 2 chunk – 26 KiB). Biểu đồ (tự viết, không thư viện) đã thành chunk
  `charts` riêng do import graph, không cần nhóm. MapLibre vẫn chỉ nằm trong chunk lazy `maplibreEngine`.
- **Vì sao tổng byte đường đăng nhập không giảm.** Thành phần chunk chính trước đây: vi.json ≈ 236 KiB, react-dom 125 KiB, react-router 90 KiB,
  i18next 50 KiB, query-core 32 KiB, biểu đồ + DataTable + Widgets ≈ 20 KiB, còn lại là mã app. Trang đăng nhập thực sự cần React, router,
  i18n và QueryClient, nên ≈ 600 KiB trong số đó vẫn phải tải. Lợi ích thật: (1) entry 47 KiB; (2) chunk vendor (325 KiB, 103 KiB gz) không đổi
  hash khi chỉ mã ứng dụng / bản dịch đổi → sau mỗi lần phát hành người dùng chỉ tải lại phần đã đổi, trước đây phải tải lại cả 720 KiB;
  (3) các chunk tải song song qua `modulepreload`; (4) biểu đồ không còn tải ở màn đăng nhập. Nhóm `icons` thêm ≈ 17 KiB vào đường đăng nhập
  nhưng bỏ 87 chunk icon < 1,5 KiB (39 → 19 request khi vào `/app`) – chấp nhận có chủ đích.
- **vi.json không tách.** Tách theo namespace cần đổi `web/src/platform/i18n/index.ts` (và `main.tsx` phải chờ tải bản dịch) – ngoài phạm vi sở hữu
  và đụng API i18n đồng bộ mà 53 file test import trực tiếp. Xem khuyến nghị §5.1. Thử `json.stringify` của Vite: rolldown bỏ qua, không tác dụng – đã hoàn lại.

### 3.2 Runtime
- **QueryClient (`main.tsx`) – giữ nguyên.** `staleTime` 30 s, `refetchOnWindowFocus: false`, `gcTime` mặc định 5 phút, `retry` bỏ qua 4xx.
  Đã rà: chỉ 3 truy vấn có `refetchInterval` (giữ chỗ 60 s, chuông thông báo 60 s / 5 phút, dashboard theo cấu hình) và React Query mặc định không
  poll khi tab ẩn; `invalidateQueries()` toàn cục (đổi pháp nhân, sau phê duyệt) chỉ refetch truy vấn đang hiển thị. Không thấy "bão refetch".
- **Gộp GET trùng đang bay (`platform/http/client.ts`).** Hai lời gọi `http.get` cùng URL + query + token + pháp nhân, cùng lúc, dùng chung một
  request; xong là xoá (không phải cache). Không gộp khi có `AbortSignal` (huỷ của người này không được huỷ request của người kia), không gộp
  POST/PUT/DELETE, không đổi hình dạng request. Có lợi cho 117 lời gọi `http.get` không truyền signal (picker, danh mục dùng ở nhiều ô cùng lúc);
  263 lời gọi qua React Query có signal và vốn đã được React Query khử trùng theo query key. Test: `platform/http/dedupe.test.ts`.
- **DataTable (`design-system/DataTable.tsx`, cùng props).** Một `Intl.Collator('vi', { numeric, sensitivity: 'base' })` dùng chung (cùng thứ tự
  như `localeCompare` cũ – có test so sánh); mỗi giá trị chỉ đọc một lần khi sắp xếp; memo sắp xếp phụ thuộc vào hàm `value` của cột đang sắp xếp
  thay vì cả mảng `columns` (các trang khai báo `columns` inline nên trước đây sắp xếp lại mỗi lần render); trạng thái cửa sổ là "dòng đầu tiên"
  thay vì `scrollTop` (cuộn trong một dòng không render lại); chiều cao khung cập nhật theo `ResizeObserver`. Test: `DataTable.perf.test.tsx`
  (5.000 dòng: chỉ một cửa sổ trong DOM, cửa sổ dịch đúng khi cuộn, số lần đọc giá trị, không render lại khi cuộn trong dòng).

### 3.3 GIS
- **Đã xác minh (đã có sẵn, nay có test):** tải theo bbox chỉ khi `moveend` với debounce 250 ms, huỷ lượt trước bằng `AbortController`
  (`MapWorkspacePage`); không gọi nguồn dưới `minZoom`; cắt `MAX_FEATURES_PER_SOURCE` = 50.000 và báo `truncated`; chọn đối tượng bằng
  `feature-state` (không `setData` khi click); nguồn được tái dùng (`setData` trên source có sẵn); `destroy` huỷ rAF, `ResizeObserver`, listener và `map.remove()`.
- **`data/loader.ts`:** phản hồi về sau khi lượt đã bị huỷ (bản đồ đã di chuyển) bị bỏ **trước** khi kiểm tra CRS – không tốn main thread cho dữ liệu
  sẽ không vẽ. Chính sách CRS không đổi.
- **`engine/maplibreEngine.ts`:** `pointermove` gộp một sự kiện mỗi khung hình (trang render lại toạ độ và nét vẽ đo đạc theo con trỏ – trước đây
  theo mọi `mousemove`); một lần di chuyển đang chờ bị huỷ khi con trỏ rời bản đồ; click chỉ `queryRenderedFeatures` trên các lớp cluster đang hiện của
  LandCore (trước đây truy vấn mọi lớp, kể cả lớp nền vector), không truy vấn khi không có lớp điểm.
- **Test mới:** `modules/gis/engine/maplibreEngine.test.ts` (MapLibre giả – jsdom không có WebGL) và `modules/gis/data/perf.test.ts`.

## 4. Kiểm tra

`npm ci` → `npx tsc -b` (sạch) → `npx vitest run` (toàn bộ, gồm 4 file test mới) → `npx vite build` (thành công; cảnh báo > 500 kB chỉ còn của chunk
lazy MapLibre, đã có từ trước). `dist/index.html` không có script/style inline; trang đăng nhập chạy dưới CSP production không lỗi.

## 5. Khuyến nghị còn lại (chưa làm)

1. **Tách vi.json theo namespace** (lớn nhất còn lại trên đường đăng nhập: 274 KiB / 85 KiB gz). Đề xuất: entry chỉ nhúng các namespace đăng nhập
   (`app`, `auth`, `mfa`, `errors`, `ds` ≈ 30 KiB); bản đầy đủ nạp bằng `import()` và `i18n.addResourceBundle(..., deep=true)` trong loader `lazy` của
   các shell (`/app`, `/portal`, `/agency`, `/vendor`) trước khi shell render – API `t()` giữ nguyên, test vẫn import bản đồng bộ. Ước tính đường đăng
   nhập giảm ≈ 245 KiB (≈ 75 KiB gz). Cần chủ sở hữu `platform/i18n` + một dòng trong `main.tsx`.
2. **Vector tiles cho bản đồ (CR-UI-001).** Bbox GeoJSON + cắt 50.000 đối tượng là giới hạn trên của cách hiện tại; kiểm tra CRS 100.000 polygon tốn
   ≈ 125 ms trên main thread. Khi có dữ liệu thật quy mô tỉnh: phục vụ MVT (đã chuyển đổi bằng quy trình được duyệt) hoặc chuyển kiểm tra CRS vào Web Worker.
3. **Phân trang phía máy chủ** cho danh sách đang tải toàn bộ (endpoint trả mảng, không `Paged`), theo module docs và mã:
   - `GET /land/parcels` – sổ thửa (a07-a08: "không phân trang, API trả cả danh sách"; 03-GIS-GAP-ANALYSIS), tổng hợp quỹ đất làm ở trình duyệt từ
     danh sách đầy đủ (a06-a17 → CR-UI-017), cũng là nguồn tìm thửa trên bản đồ.
   - `GET /ivm/cases`, `/crm/opportunities`, `/crm/duplicates`, `/col/reminders`, `/col/schedules`, `/ctr/documents`, `/ctr/payment-method-changes`,
     `/pur/suppliers`, `/bud/budgets`, `/ops/milestones`, `/ast/depreciation-runs`, `/core/user-directory`, `/automation/executions`, `/ai/conversations`.
   - Danh mục cấu hình nhỏ (tài khoản GL, loại BĐS, mẫu checklist, chính sách bán hàng…) không cần phân trang.
   - Ngược lại: đề nghị thanh toán, bút toán, tài sản, đề nghị mua đã có `Paged` nhưng UI chỉ hiện trang đầu (a14b, câu hỏi mở) – cần `Pagination`.
4. **Không tải shell khi chưa đăng nhập.** Router dữ liệu tải song song các chunk `lazy` của route khớp (shell + trang chủ ≈ 97 KiB) trước khi
   `RequireAuth` chuyển về trang đăng nhập. Một `loader` kiểm tra phiên ở `/app` sẽ tránh việc này nhưng chạm luồng xác thực – để chủ sở hữu auth quyết.
5. **Đổi theme bản đồ** đang xoá và tạo lại mọi source/layer (dữ liệu giữ trong bộ nhớ, không gọi lại API). Có thể chuyển sang `setPaintProperty`
   nếu đổi theme trở nên thường xuyên.
6. **Ngân sách bundle trong CI:** thêm bước so sánh kích thước entry / vendor với ngưỡng (script đọc manifest như §1) để chặn hồi quy.

Không thêm dependency npm nào.
