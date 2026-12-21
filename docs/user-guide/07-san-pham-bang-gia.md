# Sản phẩm, bảng hàng, bảng giá, chính sách và phương thức thanh toán

Phân hệ sản phẩm quản lý từng căn / lô và mọi thứ quyết định giá bán:

- **Danh sách sản phẩm** và **Bảng hàng** (lưới căn theo tầng, tô màu theo trạng thái).
- **Bảng giá** có phiên bản; VAT, kinh phí bảo trì, làm tròn do máy tính theo quy tắc đã duyệt; duyệt xong mới **Mở bán**.
- **Chính sách bán hàng** (chiết khấu, ưu đãi, điều kiện) và màn hình **Khuyến mãi & mô phỏng**.
- **Phương thức thanh toán** (mẫu lịch thanh toán từng đợt, câu chữ thời hạn in vào hợp đồng, chính sách phạt chậm thanh toán, công thức giá theo phương thức).

Mỗi căn có nhiều chiều trạng thái độc lập: bán hàng, xây dựng, bàn giao, pháp lý, sử dụng, bảo hành. Trạng thái bán hàng chỉ đổi qua
nghiệp vụ (giữ chỗ, cọc, ký…) hoặc qua thao tác tay được cấu hình cho phép.

## Ai sử dụng

| Việc | Quyền |
|---|---|
| Xem bảng hàng, trạng thái sản phẩm | `prop.property.view` |
| Tạo / sửa sản phẩm | `prop.property.manage` |
| Nhập sản phẩm hàng loạt từ tệp | `prop.property.import` (nhạy cảm) |
| Khóa / mở khóa quỹ căn | `prop.property.lock` |
| Tạm ngưng / tiếp tục giao dịch căn chưa bán | `prop.property.suspend` (nhạy cảm) |
| Mở bán (cổng ≥ Giữ chỗ và có giá hiệu lực) | `prop.property.release` |
| Mở bán lại căn đã hủy | `prop.property.rerelease` (trọng yếu, xác thực lại) |
| Đổi tay một chiều trạng thái được phép (có lý do) | `prop.status.change` (xác thực lại) |
| Danh mục loại sản phẩm | `prop.propertytype.manage` |
| Xem bảng giá đang / đã hiệu lực | `prop.pricelist.view` |
| Xem bảng giá chưa công bố | `prop.pricelist.unreleased.view` |
| Lập / sửa bảng giá nháp, trình duyệt | `prop.pricelist.manage` |
| Duyệt bảng giá | `prop.pricelist.approve` (trọng yếu) |
| Xem / lập / duyệt chính sách bán hàng | `prop.salespolicy.view` / `.manage` / `.approve` |
| Xem / lập / duyệt phương thức thanh toán | `prop.paymentplan.view` / `.manage` / `.approve` |

## Màn hình chính

| Màn hình | Đường dẫn |
|---|---|
| **Bảng hàng** | Dự án & Sản phẩm → **Bảng hàng** (`/app/inventory`, `/app/inventory/{projectId}`) |
| **Danh sách sản phẩm**, chi tiết sản phẩm, **Nhập sản phẩm từ tệp** | Dự án & Sản phẩm → **Danh sách sản phẩm** (`/app/properties`, `/app/properties/{id}`) |
| **Bảng giá**, phiên bản bảng giá | Dự án & Sản phẩm → **Bảng giá** (`/app/price-lists`, `/app/price-list-versions/{id}`) |
| **Chính sách bán hàng** | Dự án & Sản phẩm → **Chính sách bán hàng** (`/app/sales-policies`) |
| **Khuyến mãi & mô phỏng** | Dự án & Sản phẩm → **Khuyến mãi & mô phỏng** (`/app/promotions`) |
| **Phương thức thanh toán** | Dự án & Sản phẩm → **Phương thức thanh toán** (`/app/payment-plans`) |
| **Loại sản phẩm** (danh mục) | Dự án & Sản phẩm → **Loại sản phẩm** (`/app/property-types`) |

## Các thao tác chính

### Khai báo loại sản phẩm
1. Mở **Loại sản phẩm**, bấm **Thêm loại sản phẩm**.
2. Nhập **Mã**, **Tên**; chọn **Nhóm sản phẩm** (Căn hộ, Shophouse, Nhà phố liền kề, Biệt thự, Đất nền, Officetel, Condotel, Mặt bằng thương mại,
   Chỗ đỗ xe, Khác, Văn phòng, Nhà xưởng, kho bãi); **Là nhà ở** được gợi ý theo nhóm và sửa được; chọn **Diện tích tính giá mặc định** (Thông thủy, Tim tường, Đất, Sàn, Giá trọn gói). Bấm **Lưu**.
3. Sửa: bấm biểu tượng bút. Loại đã có sản phẩm thì không đổi được nhóm sản phẩm.
4. Không dùng nữa: đặt **Trạng thái** = **Ngừng dùng** (không chọn được cho sản phẩm mới; sản phẩm cũ giữ loại).

### Thêm sản phẩm
1. Mở **Danh sách sản phẩm**, bấm **Thêm sản phẩm**.
2. Chọn dự án, **Phân khu / tòa**, **Chọn loại sản phẩm**; nhập **Mã căn**, **Số căn**, **Tầng**, **DT thông thủy**, **DT tim tường**, **DT đất**, **DT sàn**,
   **Cơ sở tính giá** (hoặc **Theo loại sản phẩm**), **Phòng ngủ**, **Phòng tắm**, **Hướng**, **View / tầm nhìn**; tích **Người nước ngoài được mua** nếu có.
3. Bấm **Lưu**. Sửa sau: chi tiết sản phẩm → **Sửa sản phẩm** (căn đang có giao dịch không đổi được loại, diện tích, cơ sở tính giá).

### Nhập sản phẩm từ tệp
1. Mở **Danh sách sản phẩm**, bấm **Nhập từ tệp** (cần `prop.property.import`). Bấm **Tải tệp mẫu** để lấy tệp CSV có sẵn tiêu đề cột.
2. Điền mỗi căn một dòng: **Mã sản phẩm**, **Mã phân khu**, **Mã loại sản phẩm** (bắt buộc); **Tầng**, **Số căn**, **Hướng** (N, S, E, W, NE, NW, SE, SW),
   **View**, **Phòng ngủ**, **Phòng tắm**, các diện tích (**Diện tích thông thủy**, **tim tường**, **đất**, **xây dựng**, **sàn** – số, dấu phẩy thập phân
   được), **Cơ sở tính giá** (NET, GROSS, LAND, FLOOR, LUMPSUM; trống = theo loại sản phẩm), **Thời hạn sử dụng đất** (Lâu dài / Có thời hạn),
   **Ngày hết hạn sử dụng đất** (dd/MM/yyyy), **Người nước ngoài được mua** (Có / Không). Lưu dạng .xlsx hoặc .csv, tối đa 2.000 dòng, 5 MB.
3. Chọn dự án, chọn tệp, bấm **Kiểm tra**. Hệ thống kiểm tra từng dòng như khi thêm từng căn (phân khu và loại theo mã, diện tích theo cơ sở tính giá,
   mã không trùng trong dự án và trong tệp) và **chưa lưu gì**.
4. Sửa tệp đến khi không còn dòng lỗi, chọn lại tệp, **Kiểm tra** lại, rồi bấm **Tạo sản phẩm**: mọi dòng được tạo cùng lúc; nếu có lỗi thì không dòng nào
   được tạo. Sản phẩm mới ở trạng thái ban đầu (**Chưa mở bán**); giá, mở bán và giai đoạn làm sau trên màn hình. Tệp chỉ **thêm mới**: căn đã có mã
   thì báo lỗi (sửa căn cũ ở chi tiết sản phẩm).

### Xem bảng hàng
1. Mở **Bảng hàng**, **Chọn dự án**, chọn **Phân khu / tòa** (hoặc **Tất cả phân khu**).
2. Chọn **Tô màu theo** (chiều trạng thái), xem **Chú giải** và tổng số căn. Đổi chiều trạng thái sẽ bỏ lọc trạng thái đang chọn.
3. Lọc: gõ mã căn vào ô tìm kiếm, chọn loại sản phẩm, hoặc bấm một trạng thái trong **Chú giải** để chỉ làm nổi các căn ở trạng thái đó (bấm lại để bỏ).
   Căn không khớp bộ lọc vẫn hiện nhưng mờ đi; **Xóa bộ lọc** để bỏ hết.
4. Chọn mật độ hiển thị (thoáng / gọn); lựa chọn được nhớ trên máy.
5. Bàn phím: phím **Tab** vào lưới, các phím mũi tên để di chuyển giữa các căn, **Home** / **End** về đầu / cuối tầng, **Enter** để mở.
6. Bấm một ô để xem **Chi tiết sản phẩm** ở khung bên phải (vẫn thao tác được trên lưới), **Xem chi tiết** để mở trang sản phẩm.

### Khóa nội bộ / cập nhật trạng thái tay
1. Chi tiết sản phẩm → **Khóa nội bộ**, nhập **Lý do khóa**; mở lại bằng **Mở khóa**.
2. **Cập nhật trạng thái**: chọn chiều trạng thái và **Trạng thái mới**, nhập **Lý do**, bấm **Kiểm tra trước**; nếu "Được phép chuyển", bấm **Xác nhận** (xác thực lại).
3. Mở bán lại căn đã hủy dùng cùng chức năng (chuyển sang mở bán) và cần quyền mở bán lại.
4. Xem **Lịch sử trạng thái**.

### Tạm ngưng / tiếp tục giao dịch
1. Dùng khi căn **chưa bán** (Chưa mở bán, Sẵn sàng mở bán, Đang mở bán, Khóa quỹ căn) gặp vướng mắc pháp lý hoặc kỹ thuật: tranh chấp,
   thế chấp chưa giải chấp, điều chỉnh thiết kế… Khác **Khóa nội bộ** (quyết định kinh doanh, mở khóa là bán lại ngay).
2. Chi tiết sản phẩm → **Tạm ngưng giao dịch**, nhập **Lý do**, **Xác nhận**. Căn chuyển **Tạm ngưng giao dịch**; không ai giữ chỗ, đặt cọc,
   khóa hay mở bán được căn này. Căn đang có giao dịch (giữ chỗ, đặt cọc, hợp đồng) không tạm ngưng được – xử lý giao dịch trước.
3. Hết vướng mắc: **Tiếp tục giao dịch**, nhập **Lý do**. Căn về **Sẵn sàng mở bán** nếu đã có giá hiệu lực (ngược lại về **Chưa mở bán**);
   muốn bán tiếp phải **Mở bán** lại (hệ thống kiểm tra lại cổng bán hàng và bảng giá).
4. Mỗi lần tạm ngưng / tiếp tục được ghi vào **Lịch sử trạng thái** (ai, lúc nào, lý do) và nhật ký thao tác.
5. **Bảng hàng** tự làm mới khoảng 30 giây một lần và khi quay lại thẻ trình duyệt; mọi thao tác giữ chỗ / khóa vẫn được máy chủ kiểm tra lại.

### Lập bảng giá và phiên bản
1. Mở **Bảng giá**, chọn dự án, bấm **Tạo bảng giá**: nhập **Mã bảng giá**, **Tên bảng giá**, **Phạm vi** (phân khu hoặc **Toàn dự án**).
2. Chọn bảng giá, bấm **Tạo phiên bản**: **Hiệu lực từ**, **Sao chép từ** phiên bản cũ hoặc **Phiên bản trống**, **Ghi chú định giá**.
   Khi sao chép, giá được tính lại theo quy tắc thuế / phí hiện hành; căn đã bán không được đưa vào.
3. Mở phiên bản, bấm **Thêm căn**, chọn căn, nhập **Đơn giá chưa VAT (đ/m²)** (căn tính theo diện tích) hoặc **Giá trọn gói chưa VAT (đ)**.
   VAT, phí bảo trì, làm tròn do máy tính.
4. Sửa đơn giá, **Bỏ dòng** (hệ thống hỏi xác nhận trước khi bỏ), **Tính lại** nếu quy tắc thuế / phí đổi. Xem **Tổng quan** và **Quy tắc đã dùng**.
5. Bấm **Trình duyệt**. Sau khi trình, số tiền bị khóa.

### Mở bán
1. Khi phiên bản bảng giá đã duyệt và cổng bán hàng của phân khu ≥ **Giữ chỗ**, mở phiên bản, bấm **Mở bán**, nhập **Lý do**, **Xác nhận**.
2. Căn chuyển sang mở bán; nếu không căn nào đủ điều kiện, hệ thống báo lỗi và không chuyển căn nào.

### Lập chính sách bán hàng
1. Mở **Chính sách bán hàng**, chọn dự án, bấm **Tạo chính sách**.
2. Nhập **Mã**, **Tên chính sách**, **Loại**, **Thứ tự ưu tiên**, **Nhóm loại trừ (tối đa 1/nhóm)**, **Trần giá trị (% giá bảng)**, **Cộng dồn với chính sách khác**,
   **Hiệu lực từ / đến**, **Mô tả**, **Điều kiện (JSON)** và **Cách tính (JSON)**; bấm **Kiểm tra** để máy chủ kiểm tra ngôn ngữ quy tắc.
3. **Lưu**, rồi **Trình duyệt**. Đổi chính sách đã duyệt: **Tạo phiên bản mới**. Dừng: **Ngừng áp dụng** kèm lý do.
4. **Xem thử áp dụng chính sách**: chọn **Sản phẩm**, **Giá bảng chưa VAT**, **Ngày báo giá**, dữ kiện khách hàng (JSON), bấm **Xem thử**.

### Mô phỏng khuyến mãi
1. Mở **Khuyến mãi & mô phỏng**, chọn **Dự án**, các căn, **Phương án thanh toán**, **Khách hàng** (hoặc khách mới), **Kênh bán**, **Đại lý**,
   **Ngày báo giá**, **Ngày dự kiến ký HĐMB**; tích **Thử cả phiên bản nháp/chờ duyệt** nếu cần.
2. Bấm **Chạy mô phỏng**: xem giá niêm yết, chiết khấu, giá sau chiết khấu, VAT, kinh phí bảo trì, quà tặng, lịch thanh toán dự kiến, cảnh báo cần duyệt.
   Mô phỏng chỉ xem: không tạo báo giá, không giữ suất.
3. Phần **Suất và ngân sách theo chính sách**: theo dõi suất đã giữ / xác nhận theo khoảng ngày.

### Lập phương thức thanh toán
1. Mở **Phương thức thanh toán**, chọn dự án, bấm **Tạo phương thức thanh toán**.
2. Nhập **Mã**, **Tên phương thức**, **Loại**, **Mô tả**, **Hiệu lực từ / đến**; chọn **Chính sách phạt chậm thanh toán** (chỉ chính sách đã duyệt)
   và **Công thức giá theo phương thức thanh toán** (hoặc **Không dùng công thức**).
3. Thêm đợt (**Thêm đợt**): **Đợt**, **Đến hạn khi**, **Số ngày sau ký** / **Ngày cố định** / **Mã mốc tiến độ**, **Cơ sở tính**, **Tỷ lệ %** hoặc **Số tiền**,
   **Ân hạn (ngày)**, **Thời hạn ghi trong hợp đồng** (bấm **Dùng câu gợi ý**). Cần đúng một đợt "Phần còn lại"; phí bảo trì là đợt riêng.
4. Xem bảng kiểm tra trần (**Trần**, **Đã thu đến mốc**, **Tối đa**, **Đạt** / **Vượt trần**); dùng **Thử lịch trên số liệu thật (không lưu)** → **Tính lịch**.
5. **Lưu**, **Trình duyệt**. Đổi phương thức đã duyệt: **Tạo phiên bản mới**; dừng: **Ngừng áp dụng**.
6. Phần **Thiết lập phương thức thanh toán của doanh nghiệp**: **Đề xuất bắt buộc** / **Đề xuất bỏ bắt buộc** gắn chính sách phạt, sửa **Câu chữ gợi ý điều kiện đến hạn**
   (gửi duyệt quy tắc `PROP_PAYMENT_METHOD_SETTINGS`, có hiệu lực khi người khác duyệt).

## Phê duyệt và kiểm soát bốn mắt

| Hồ sơ | Quy trình | Ghi chú |
|---|---|---|
| Phiên bản bảng giá | PRICE_LIST | Người lập không tự duyệt; AI không duyệt |
| Chính sách bán hàng | SALES_POLICY | |
| Phương thức thanh toán | PAYMENT_PLAN_TEMPLATE | Bị chặn nếu vượt trần `COL_PAYMENT_CAPS` hoặc thiếu chính sách phạt khi doanh nghiệp bắt buộc |
| Thiết lập phương thức thanh toán | Duyệt quy tắc nghiệp vụ | Người thứ hai duyệt ở **Quy tắc nghiệp vụ** |

## Lỗi thường gặp

| Mã lỗi | Thông báo trên màn hình | Cách xử lý |
|---|---|---|
| `PROP_CODE_DUPLICATE` | Mã đã tồn tại trong dự án. | Dùng mã khác. |
| `PROP_TYPE_CODE_DUPLICATE` | Mã loại sản phẩm đã tồn tại. | Dùng mã khác. |
| `PROP_TYPE_IN_USE` | Loại đã có sản phẩm: không đổi nhóm sản phẩm. | Tạo loại mới cho nhóm khác. |
| `PROP_IMPORT_HAS_ERRORS` | Tệp còn dòng lỗi: kiểm tra lại, sửa tệp rồi nhập lại (không dòng nào được tạo). | Bấm **Kiểm tra**, sửa các dòng lỗi trong tệp. |
| `PROPERTY_LOCKED` | Căn đang có giao dịch: không đổi loại, diện tích, tầng, hướng hoặc cơ sở tính giá. | Chờ giao dịch kết thúc / hủy; sai sót đo đạc → điều chỉnh có duyệt + phụ lục HĐ. |
| `PROP_STATUS_TRANSITION_NOT_ALLOWED` | Không được chuyển trạng thái theo cách này. | Xem trạng thái hiện tại: căn đang có giao dịch không khóa / tạm ngưng được; căn tạm ngưng phải **Tiếp tục giao dịch** rồi **Mở bán**. |
| `PROP_STATUS_STALE` | Trạng thái căn vừa thay đổi. Hãy tải lại. | Tải lại. |
| `PROP_PRICELIST_NOT_DRAFT` | Chỉ sửa được phiên bản nháp. | Tạo phiên bản mới. |
| `PROP_PRICELIST_EMPTY` | Phiên bản chưa có dòng giá. | Thêm căn trước khi trình. |
| `PROP_PRICELIST_INACTIVE` | Bảng giá đã ngừng dùng. | Dùng bảng giá khác. |
| `PROP_PRICE_AREA_MISSING` | Căn thiếu diện tích hoặc giá trọn gói. | Bổ sung diện tích / nhập giá trọn gói. |
| `PROP_PRICE_LINE_CONFLICT` | Có căn đang nằm trong bảng giá khác chờ duyệt/đang áp dụng. | Bỏ căn khỏi bảng giá kia hoặc chờ duyệt xong. |
| `PROP_RELEASE_FAILED` | Không mở bán được – không căn nào được chuyển. | Kiểm tra cổng bán hàng và giá hiệu lực. |
| `PROP_POLICY_NOT_DRAFT` | Chỉ sửa được phiên bản chính sách đang nháp. | **Tạo phiên bản mới**. |
| `PROP_POLICY_CONFLICT` | Chính sách này đang có phiên bản nháp hoặc chờ duyệt. | Hoàn tất phiên bản đang dở. |
| `PROP_POLICY_MANUAL_OUT_OF_BOUNDS` | Giá trị nhập tay nằm ngoài khoảng cho phép của chính sách. | Nhập trong khoảng cho phép. |
| `PROP_PAYMENT_PLAN_NOT_DRAFT` | Chỉ sửa được phương thức thanh toán đang nháp. | **Tạo phiên bản mới**. |
| `PROP_PAYMENT_PLAN_CONFLICT` | Phương thức thanh toán này đang có phiên bản nháp hoặc chờ duyệt. | Hoàn tất phiên bản đang dở. |
| `PROP_PAYMENT_PLAN_CAP_EXCEEDED` | Phương thức thanh toán vượt trần thu tiền theo quy định (COL_PAYMENT_CAPS). | Giảm tỷ lệ các đợt đầu. |
| `PROP_PAYMENT_PLAN_PENALTY_REQUIRED` | Doanh nghiệp yêu cầu phương thức thanh toán phải có chính sách phạt… | Chọn chính sách phạt đã duyệt. |
| `PROP_PAYMENT_PLAN_PENALTY_NOT_APPROVED` | Chính sách phạt chậm thanh toán chưa được duyệt hoặc chưa/không còn hiệu lực. | Duyệt chính sách phạt trước. |
| `PROP_PAYMENT_PLAN_PENALTY_INVALID` | Chính sách phạt chậm thanh toán không dùng được cho phương thức này… | Chọn chính sách cùng pháp nhân / dự án. |
| `PROP_PAYMENT_PLAN_FORMULA_INVALID` | Công thức giá không tồn tại, không thuộc nhóm "Tính giá theo phương thức thanh toán"… | Chọn công thức đúng nhóm. |
| `PROP_PAYMENT_PLAN_FORMULA_NOT_APPROVED` | Công thức giá của phương thức chưa có phiên bản đã xác nhận đang hiệu lực… | Xác nhận công thức ở **Công thức tính**. |
| `PROP_PRICE_FORMULA_OUT_OF_RANGE` | Công thức giá cho kết quả không hợp lệ… | Sửa công thức. |
| `PROP_PRICE_FORMULA_ABOVE_MAX_DISCOUNT` | Tổng chiết khấu (gồm phần do công thức giá tính) vượt mức tối đa… | Giảm chiết khấu hoặc sửa quy tắc cộng dồn. |
| `COL_SCHEDULE_OVER_100` | Tổng các đợt vượt quá giá bán. | Giảm tỷ lệ các đợt. |
| `COL_SCHEDULE_REMAINDER_ZERO` | Đợt còn lại (REMAINDER) bằng 0 hoặc âm. | Giảm các đợt khác. |
| `COL_DEPOSIT_EXCEEDS_PRICE` | Tiền cọc lớn hơn giá bán. | Kiểm tra số tiền cọc thử. |
| `RULE_NOT_CONFIGURED` | Chưa cấu hình quy tắc nghiệp vụ cần thiết. | Duyệt `TAX_VAT`, `MAINTENANCE_FUND`, `PRICE_ROUNDING`, `COL_PAYMENT_CAPS`. |
| `RULE_VALUE_INVALID` | Giá trị quy tắc nghiệp vụ không hợp lệ – liên hệ người quản trị quy tắc. | Sửa quy tắc. |
| `WF_SELF_APPROVAL` | Không được tự duyệt hồ sơ của mình. | Người khác duyệt. |

## Thiết lập cần làm trước

1. Quy tắc `TAX_VAT`, `MAINTENANCE_FUND`, `PRICE_ROUNDING` (bắt buộc để tính giá), `COL_PAYMENT_CAPS` (trần thu), `PROP_PROMOTION_STACKING`,
   `PROP_PAYMENT_METHOD_SETTINGS`, `PROP_PRICE_FORMULA_SETTINGS` – xem [Thiết lập ban đầu](00-thiet-lap-ban-dau.md).
2. Danh mục **Loại sản phẩm**.
3. Cổng bán hàng của phân khu ở mức ≥ Giữ chỗ trước khi mở bán.
4. Chính sách phạt chậm thanh toán đã duyệt (xem [Thu tiền](13-thu-tien.md)) và công thức giá đã xác nhận (xem [Công thức tính](22-cong-thuc.md)) nếu phương thức dùng.
5. Quy trình phê duyệt cho PRICE_LIST, SALES_POLICY, PAYMENT_PLAN_TEMPLATE.

## Câu hỏi nghiệp vụ còn mở

- BQ-14 – diện tích tính giá theo loại sản phẩm; BQ-20, BQ-194 – giá đất được trừ khi tính VAT.
- BQ-15, BQ-84 – loại chiết khấu, cộng dồn, thứ tự áp dụng; nhiều phiên bản chính sách cùng hiệu lực.
- BQ-16, BQ-17, BQ-85 – trần thu tiền, cọc có tính vào đợt đầu, kiểm tra trần bằng giá mẫu.
- BQ-21, BQ-81, BQ-110 – kinh phí bảo trì: cơ sở tính, đợt thu.
- BQ-80 – làm tròn `PRICE_ROUNDING` mức TOTAL đang áp cho từng dòng.
- BQ-82, BQ-83 – bỏ căn khỏi phiên bản bảng giá mới; đợt lệ phí cấp giấy chứng nhận.
- BQ-176 – khuyến mãi theo đợt trừ vào đợt hay tổng giá; BQ-198, BQ-211 – giá theo công thức cao hơn giá niêm yết.
- BQ-78 – đích cho phép khi mở bán lại căn đã hủy.
- A03-Q1..Q8 (ADR-114) – tạm ngưng căn đang có giao dịch, căn cho thuê, chuyển nhượng hợp đồng, giữ chỗ có thu tiền.
