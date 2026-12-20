# Bản đồ (GIS): lớp dữ liệu, tra cứu thửa, tọa độ, đo đạc

**Bản đồ** là không gian làm việc theo vị trí: bảng lớp dữ liệu bên trái, bản đồ ở giữa, bảng thông tin bên phải, thanh công cụ phía trên
và thanh tọa độ, thước tỷ lệ phía dưới.

Tình trạng hiện tại (cần đọc trước):

- Máy chủ LandCore **chưa lưu ranh giới thửa đất, dự án hay quy hoạch kèm hệ tọa độ**, nên bảng lớp dữ liệu hiện thông báo
  "Chưa có dữ liệu không gian". Bản đồ **không bao giờ** hiển thị dữ liệu mẫu hay dữ liệu đoán. Lớp dữ liệu sẽ xuất hiện khi yêu cầu thay đổi
  CR-UI-001 (API dữ liệu không gian) được triển khai.
- Dùng được ngay: tìm thửa trong sổ thửa đất theo mã, tên, số GCN, địa chỉ ghi trong hồ sơ; mở **Thông tin thửa đất**; đi tới một tọa độ;
  đo khoảng cách, đo diện tích; xuất ảnh PNG.
- Mọi tọa độ trên màn hình là **WGS 84 kinh độ/vĩ độ (EPSG:4326)**. Hệ thống **không** chuyển đổi từ VN-2000 và **không** vẽ dữ liệu
  không khai báo hệ tọa độ.

## Ai sử dụng

| Việc | Ai | Quyền |
|---|---|---|
| Mở **Bản đồ** | Phát triển dự án, pháp chế, kinh doanh, ban điều hành | một trong `land.parcel.view`, `prj.project.view`, `prop.property.view` |
| Tìm thửa, xem **Thông tin thửa đất** | Người xem sổ thửa | `land.parcel.view` |
| Xem hồ sơ pháp lý, dự án, phương án đầu tư, tài liệu GCN, lịch sử trong bảng thông tin | Theo từng loại dữ liệu | `lgl.document.view`, `prj.project.view`, `ivm.case.view`, `doc.document.view`, `core.audit.view` |
| Hỏi **Trợ lý AI** về thửa | Người dùng có trợ lý | `ai.assistant.use` |

Mỗi lớp dữ liệu (khi có) chỉ hiện với người có quyền xem loại dữ liệu đó; máy chủ kiểm tra lại quyền ở mọi yêu cầu.

## Màn hình chính

| Màn hình | Đường dẫn |
|---|---|
| **Bản đồ** | Tổng quan → **Bản đồ** (`/app/map`) |

Các vùng của màn hình:

- **Bảng lớp dữ liệu** (nút **Ẩn/hiện bảng lớp dữ liệu**): chọn **Bản đồ nền**, bật/tắt lớp theo nhóm (Thửa đất, Ranh giới hành chính, Quy hoạch,
  Giao thông, Công trình, Dự án, Hạ tầng, Địa hình, Ảnh vệ tinh, Lớp chuyên ngành – chỉ nhóm có dữ liệu thật mới hiện), **Chú giải**.
- **Thanh công cụ**: ô tìm kiếm; **Di chuyển bản đồ**, **Chọn đối tượng**, **Chọn nhiều đối tượng**, **Vẽ vùng để truy vấn**, **Đo khoảng cách**,
  **Đo diện tích**; **Phóng to**, **Thu nhỏ**, **Toàn màn hình**, **Xuất ảnh PNG khung nhìn hiện tại**.
- Nút tròn **Vị trí của tôi** ở góc dưới bên phải bản đồ (dễ bấm trên điện thoại).
- **Bảng thông tin** bên phải (không che bản đồ, đóng bằng nút X hoặc Esc). Trên điện thoại bảng thông tin trượt lên từ cạnh dưới.
- **Thanh trạng thái**: nhãn "WGS 84 (EPSG:4326)", kinh độ/vĩ độ tại con trỏ (bấm **Hiện độ-phút-giây** để đổi cách hiển thị), mức thu phóng,
  thước tỷ lệ.

## Các thao tác chính

### Tìm thửa đất và xem thông tin thửa
1. Gõ mã thửa, tên khu đất, số GCN hoặc một phần địa chỉ vào ô tìm kiếm, nhấn Enter.
2. Bảng **Kết quả tìm kiếm** liệt kê thửa trong sổ thửa đất của pháp nhân đang chọn (tối đa 50 dòng – gõ cụ thể hơn nếu nhiều hơn).
3. Bấm một thửa để mở **Thông tin thửa đất** gồm các mục: Thông tin thửa, Diện tích, Vị trí, Loại đất, Chủ sở hữu, Hồ sơ pháp lý, Quy hoạch,
   Dự án liên quan, Giao dịch, Lịch sử biến động, Tài liệu, Trợ lý AI.
4. Mục nào chưa có dữ liệu ghi rõ "Chưa có dữ liệu" và lý do (chưa có API, thiếu quyền, chưa ghi nhận). Ví dụ: **Quy hoạch** chờ CR-UI-002;
   **Chủ sở hữu** – sổ thửa chưa lưu chủ sử dụng đất; **Giao dịch** – chưa có liên kết thửa ↔ giao dịch.
5. **Hồ sơ pháp lý** là giấy tờ của **dự án** chứa thửa (sổ pháp lý lưu theo dự án). **Diện tích** là số theo hồ sơ, không tự tính lại.

Tìm theo địa chỉ dùng địa chỉ ghi trong hồ sơ thửa, không dùng dịch vụ định vị địa chỉ bên ngoài.

### Đi tới một tọa độ
1. Gõ cặp **vĩ độ, kinh độ** vào ô tìm kiếm, ví dụ `21.0285, 105.8542` hoặc `21°01'42.6"N 105°51'15"E`, nhấn Enter;
   hoặc mở kết quả tìm kiếm và dùng khung **Đi tới tọa độ** (ô **Vĩ độ**, ô **Kinh độ**, nút **Đi tới**).
2. Bản đồ bay tới điểm và đặt dấu **Vị trí tìm kiếm**; bảng **Vị trí tọa độ** hiện giá trị thập phân và độ-phút-giây.
3. Chấp nhận độ thập phân (dấu chấm hoặc dấu phẩy) và độ-phút-giây với ký hiệu N/S/E/W. Giá trị ngoài phạm vi (ví dụ tọa độ VN-2000 tính bằng mét)
   bị từ chối, không được đoán hay chuyển đổi.

### Xem vị trí của tôi (ngoài hiện trường)
1. Bấm nút **Vị trí của tôi** (góc dưới bên phải bản đồ). Chỉ khi bấm nút, trình duyệt mới hỏi quyền **Vị trí**; chọn **Cho phép**.
2. Bản đồ bay tới vị trí của bạn: một chấm xanh và **vòng tròn độ chính xác** (bán kính = sai số thiết bị báo, ví dụ ±12 m).
3. Bảng **Vị trí của tôi** hiện vĩ độ, kinh độ (WGS 84, đúng như thiết bị cung cấp, không chuyển đổi), **Độ chính xác**, **Thời điểm đọc**.
   Sai số trên 100 m có cảnh báo – ra chỗ thoáng rồi bấm lại.
4. **Vị trí chỉ hiển thị trên máy của bạn, không được gửi về máy chủ LandCore** và không được lưu. Bấm **Ẩn vị trí của tôi** (hoặc đóng bảng) để
   xóa chấm vị trí. Muốn cập nhật vị trí mới, bấm lại nút.
5. Vị trí thiết bị chỉ để định hướng, không thay số liệu đo đạc địa chính.

### Đo khoảng cách, đo diện tích
1. Bấm **Đo khoảng cách** (hoặc **Đo diện tích**), rồi bấm lên bản đồ để thêm điểm.
2. Kết thúc bằng bấm đúp, Enter hoặc nút **Hoàn tất**. **Xóa điểm cuối** (Backspace), **Xóa hình** (Esc).
3. Kết quả hiện theo m / km hoặc m² / ha / km², kèm chu vi. Phép đo dùng mô hình mặt cầu WGS 84, sai số dưới khoảng 0,5 % – chỉ để tham khảo,
   không thay số liệu đo đạc địa chính.
4. Hình vẽ **không được lưu** (chưa có API lưu hình học).

### Vẽ vùng để truy vấn
1. Bấm **Vẽ vùng để truy vấn**, vẽ vùng như khi đo diện tích, bấm **Hoàn tất**.
2. Bảng kết quả cho biết số đối tượng đang tải có điểm đại diện nằm trong vùng (khi đã có lớp dữ liệu). Vùng vẽ không được lưu.

### Chọn đối tượng trên bản đồ (khi đã có lớp dữ liệu)
1. Bấm **Chọn đối tượng** rồi bấm vào đối tượng; giữ Shift hoặc dùng **Chọn nhiều đối tượng** để chọn thêm / bỏ chọn.
2. Thửa đất mở **Thông tin thửa đất**; đối tượng khác hiện thuộc tính nguồn.
3. Nhóm điểm dày (cụm) được gộp thành vòng tròn; bấm vào cụm để phóng to.

### Đổi bản đồ nền, xuất ảnh
1. Trong **Bản đồ nền**, chọn một bản đồ đã cấu hình hoặc **Nền trung tính (không có bản đồ nền)**.
2. Bấm **Xuất ảnh PNG khung nhìn hiện tại**: ảnh có dòng ghi nguồn bản đồ nền (attribution), hệ tọa độ và thời điểm xuất.

## Phê duyệt và kiểm soát bốn mắt

- Bản đồ chỉ **đọc**: không tạo, sửa, xác minh hay xóa dữ liệu. Xác minh thửa đất vẫn làm trong **Sổ thửa đất** (người xác minh khác người nhập).
- Trợ lý AI trong bảng thông tin chỉ gợi ý; câu trả lời là **suy luận, cần xác minh** với dữ liệu nguồn, AI không kết luận tình trạng pháp lý.
- Dữ liệu không khai báo hệ tọa độ hoặc khai báo hệ khác WGS 84 không được vẽ; số đối tượng bị loại hiện ở thông báo
  "Không hiển thị được: N đối tượng (hệ tọa độ chưa xác nhận)".

## Lỗi thường gặp

| Thông báo | Nguyên nhân | Cách xử lý |
|---|---|---|
| Chưa có dữ liệu không gian | Máy chủ chưa cung cấp lớp dữ liệu có hệ tọa độ (CR-UI-001). | Dùng tìm thửa, tọa độ, đo đạc; chờ nâng cấp máy chủ. |
| Đang dùng nền trung tính | Chưa có tệp `map-config.json` hoặc không có bản đồ nền hợp lệ. | Quản trị / vận hành cấu hình bản đồ nền (xem Thiết lập). |
| … mục cấu hình bản đồ nền không hợp lệ đã bị bỏ qua | Thiếu attribution, URL không phải https, thiếu {z}/{x}/{y}. | Sửa `map-config.json`. |
| Không hiển thị được: N đối tượng (hệ tọa độ chưa xác nhận) | Dữ liệu không ở WGS 84 hoặc tọa độ ngoài phạm vi (ví dụ VN-2000 mét). | Báo quản trị; dữ liệu phải được máy chủ chuyển đổi theo quy trình đã duyệt. |
| Một phần bản đồ nền hoặc dữ liệu không tải được | Mất mạng, máy chủ ô bản đồ lỗi hoặc chưa được thêm vào CSP. | Kiểm tra mạng; vận hành kiểm tra CSP. |
| Không xuất được ảnh | Máy chủ ô bản đồ không cho tải chéo nguồn (CORS). | Dùng bản đồ nền khác hoặc nền trung tính. |
| Trình duyệt … không hỗ trợ WebGL | Máy hoặc trình duyệt tắt tăng tốc đồ họa. | Bật tăng tốc phần cứng hoặc dùng trình duyệt khác; tìm thửa vẫn dùng được. |
| Bạn đã chặn quyền truy cập vị trí | Đã bấm **Chặn** khi trình duyệt hỏi, hoặc trang bị tắt quyền Vị trí. | Mở cài đặt trang web của trình duyệt (biểu tượng ổ khóa cạnh địa chỉ), cho phép **Vị trí**, bấm lại **Vị trí của tôi**. Trên điện thoại kiểm tra thêm quyền Vị trí của trình duyệt trong Cài đặt máy. |
| Máy chủ LandCore đang tắt quyền định vị cho trang này | Cấu hình bảo mật máy chủ (tiêu đề Permissions-Policy) chưa cho phép định vị. | Báo quản trị hệ thống (xem Thiết lập); không cần đổi cài đặt trình duyệt. |
| Không xác định được vị trí lúc này | Thiết bị tắt định vị, không có GPS / mạng. | Bật định vị (GPS) trên máy, ra chỗ thoáng, thử lại. |
| Hết thời gian chờ tín hiệu vị trí (15 giây) | Tín hiệu GPS yếu (trong nhà, tầng hầm). | Ra chỗ thoáng, thử lại. |
| Trình duyệt chỉ cho phép định vị qua kết nối an toàn (HTTPS) | Đang mở LandCore bằng http://. | Mở bằng địa chỉ https://; vận hành bật HTTPS. |
| Trình duyệt hoặc thiết bị này không hỗ trợ định vị | Trình duyệt cũ hoặc bị chặn bởi chính sách công ty. | Dùng trình duyệt khác; tìm thửa, tọa độ vẫn dùng được. |
| Ngoài phạm vi (vĩ độ −90…90, kinh độ −180…180) | Nhập tọa độ sai hoặc nhập VN-2000 (mét). | Nhập WGS 84 độ thập phân hoặc độ-phút-giây. |

## Thiết lập cần làm trước

- **Bản đồ nền** (bộ phận vận hành): đổi tên `map-config.example.json` thành `map-config.json`, đặt cạnh `index.html`, điền dịch vụ bản đồ doanh
  nghiệp **có giấy phép**: `id`, `name`, `kind` (street / satellite / cadastral / other), `type` (raster với `tiles` chứa {z}/{x}/{y}, hoặc vector
  với `style`), `attribution` (bắt buộc), `maxZoom`; tùy chọn `initialView` (tâm kinh độ/vĩ độ, mức thu phóng). URL phải là https hoặc đường dẫn
  cùng máy chủ. Không có tệp → nền trung tính.
- **CSP**: thêm đúng tên máy chủ ô bản đồ (và máy chủ style, sprite, glyph của bản đồ vector) vào `img-src` và `connect-src` trong
  `deploy/nginx/templates/snippets/headers-web.conf.template` và `deploy/windows-iis/web.config` (hai tệp phải giống nhau). Không mở CSP cho mọi nguồn.
- **Vị trí của tôi**: máy chủ web phải cho phép định vị cho chính trang LandCore – tiêu đề `Permissions-Policy` dùng `geolocation=(self)` (không dùng
  `geolocation=()`), trong cả `deploy/nginx/templates/snippets/headers-web.conf.template` và `deploy/windows-iis/web.config`; trang phải chạy HTTPS.
- Phân quyền xem dữ liệu như các màn hình gốc (sổ thửa, dự án, pháp lý, tài liệu, nhật ký).

## Câu hỏi nghiệp vụ còn mở

Các câu hỏi mới (chờ đánh số trong BUSINESS_QUESTIONS.md):

- Chọn nhà cung cấp bản đồ nền và giấy phép sử dụng (đường phố, vệ tinh, địa chính).
- Hệ tọa độ của dữ liệu nguồn: VN-2000 múi chiếu nào, kinh tuyến trục tỉnh nào; ai duyệt quy trình và tham số chuyển đổi sang WGS 84.
- Nguồn dữ liệu địa chính (bản đồ địa chính, trích lục, hồ sơ đo đạc) và tần suất cập nhật.
- Ai được xem thông tin chủ sử dụng / chủ sở hữu trên bản đồ.
- Sổ quy hoạch: nguồn, số quyết định, ngày, cơ quan phê duyệt, trạng thái xác minh, lịch sử điều chỉnh (CR-UI-002).
