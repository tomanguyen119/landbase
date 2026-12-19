# Hợp đồng mua bán

Hợp đồng mua bán (HĐMB) được **soạn từ giao dịch đã nộp đủ cọc**; giá trị lấy từ báo giá khách đã chấp nhận, không nhập tay. Quy trình:
**Soạn** → **Chạy kiểm tra** (10 kiểm tra) → **Rà soát pháp lý** → **Duyệt** (Hộp duyệt) → **Ghi nhận đã ký** (ký tay, tải bản scan) →
**Xác nhận bản ký** (người khác) → hợp đồng có hiệu lực, giao dịch chuyển **Đã ký hợp đồng**, lịch thanh toán theo hợp đồng được lập.

Phân hệ còn có: **Mẫu hợp đồng** và mẫu tài liệu Word có trường trộn, **Thẩm quyền ký** của pháp nhân, **Đổi phương thức thanh toán** (trước ký: báo giá mới;
sau ký: phụ lục), và **tạo tài liệu (.docx)** từ mẫu đã duyệt.

## Ai sử dụng

| Việc | Quyền |
|---|---|
| Xem / soạn, trình, bỏ, ngừng dùng mẫu hợp đồng | `ctr.template.view` / `ctr.template.manage` |
| Duyệt mẫu hợp đồng (pháp chế) | `ctr.template.approve` (trọng yếu) |
| Duyệt mẫu tài liệu trộn trường | `doc.template.approve` (không phải người tải mẫu lên) |
| Xem hợp đồng, phiên bản, kết quả kiểm tra | `ctr.contract.view` |
| Soạn hợp đồng, lập phiên bản, chuyển rà soát, hủy hợp đồng chưa ký | `ctr.contract.create` |
| Chạy 10 kiểm tra | `ctr.contract.check` |
| Rà soát pháp lý (không phải người soạn) | `ctr.contract.legalreview` |
| Duyệt hợp đồng | `ctr.contract.approve` (trọng yếu) |
| Ghi nhận ngày ký và bản đã ký | `ctr.contract.sign.record` |
| Xác nhận bản ký khớp phiên bản đã duyệt | `ctr.contract.sign.verify` (trọng yếu) |
| Đề nghị / duyệt đổi phương thức thanh toán | `ctr.paymentmethod.change.request` / `ctr.paymentmethod.change.approve` |
| Xem / lập, duyệt, thu hồi thẩm quyền ký | `core.signingauthority.view` / `core.signingauthority.manage` |
| Tạo tài liệu .docx từ mẫu | `doc.document.generate`; chỉ phiếu báo thanh toán: `doc.paymentnotice.generate` |

## Màn hình chính

| Màn hình | Đường dẫn |
|---|---|
| **Hợp đồng mua bán** (danh sách) | Hợp đồng & Thu tiền → **Hợp đồng mua bán** (`/app/contracts`) |
| Chi tiết hợp đồng: **Giá trị hợp đồng**, **Kiểm tra hợp đồng**, **Phiên bản**, **Dấu vết xử lý**, **Thông tin bổ sung**, **Tài liệu đã tạo** | `/app/contracts/{id}` |
| Thẻ **Hợp đồng mua bán** và **Đổi phương thức thanh toán** trong chi tiết giao dịch | `/app/transactions/{id}` |
| **Mẫu hợp đồng**, mẫu tài liệu (.docx), **Danh mục trường trộn**, **Cách đọc số tiền bằng chữ** | Hợp đồng & Thu tiền → **Mẫu hợp đồng** (`/app/contract-templates`) |
| **Thẩm quyền ký** | Hợp đồng & Thu tiền → **Thẩm quyền ký** (`/app/signing-authorities`) |

## Các thao tác chính

### Khai báo thẩm quyền ký
1. Mở **Thẩm quyền ký**, bấm **Thêm thẩm quyền ký**: **Người được ủy quyền** (gõ tên để tìm), **Phạm vi** (HĐ mua bán, thỏa thuận đặt cọc, biên bản bàn giao, tất cả),
   dự án, **Hạn mức (VND, trống = không giới hạn)**, **Số giấy ủy quyền / quyết định**, **Hiệu lực**, **Bản scan giấy ủy quyền**; bấm **Lưu – chờ duyệt**.
2. Người khác bấm **Duyệt**. Thu hồi: **Thu hồi** kèm lý do. Không ai tự ủy quyền cho mình.

### Lập mẫu hợp đồng và mẫu tài liệu
1. Mở **Mẫu hợp đồng**, bấm **Thêm mẫu / phiên bản**: **Mã mẫu** (cùng mã = phiên bản mới), **Tên mẫu**, **Loại hợp đồng**, **Hiệu lực từ / đến**, **Tệp mẫu**; **Lưu nháp**, rồi trình duyệt (CONTRACT_TEMPLATE).
2. Mẫu Word có trường trộn: bấm **Tải mẫu tài liệu (.docx)**, chọn **Loại tài liệu** (HĐ mua bán, thỏa thuận đặt cọc, phiếu báo thanh toán, thông báo bàn giao, biên bản bàn giao…),
   tệp .docx (tối đa 5 MB), tuỳ chọn **Cho phép điền tay số liệu bàn giao còn thiếu**; **Lưu nháp** rồi trình duyệt (DOC_TEMPLATE). Xem **Danh mục trường trộn** để biết tên trường.
3. **Xem thử**: chọn hồ sơ lấy dữ liệu: mẫu hợp đồng mua bán – tìm **Hợp đồng** theo số; thỏa thuận đặt cọc – tìm **Giao dịch** theo số; loại chứng từ khác – nhập **Mã hồ sơ (ID) để lấy dữ liệu**, bấm **Tạo bản xem thử** (tải về máy, không lưu).
4. **Cách đọc số tiền bằng chữ**: chọn cách đọc, xem ví dụ, bấm **Lưu**.

### Soạn hợp đồng
1. Mở chi tiết giao dịch đã nộp đủ cọc, thẻ **Hợp đồng mua bán**, bấm **Soạn hợp đồng**.
2. Chọn **Chọn mẫu đã duyệt**, **Người ký (bên bán)** (người có thẩm quyền ký), **Ngày dự kiến ký**, tệp hợp đồng soạn từ mẫu; bấm **Tạo bản soạn**.
   Hệ thống lưu ảnh chụp dữ liệu (bên mua, giá, lịch thanh toán) của phiên bản.

### Kiểm tra và chuyển rà soát
1. Trong chi tiết hợp đồng, bấm **Chạy kiểm tra**. 10 kiểm tra: **Bên mua**, **Căn & giao dịch**, **Giá khớp báo giá**, **Chính sách bán hàng**, **Lịch thanh toán**,
   **Trần thu tiền**, **Cổng ký hợp đồng**, **Thẩm quyền ký**, **Người nước ngoài**, **Mẫu hợp đồng** – mỗi kiểm tra đạt / cảnh báo / không đạt.
2. Nếu dữ liệu giao dịch đổi (bên mua, lịch), bấm **Lập phiên bản mới**.
3. Bấm **Kiểm tra & chuyển rà soát**.

### Rà soát pháp lý
1. Pháp chế (không phải người soạn) bấm **Rà soát pháp lý**, chọn **Kết luận**: **Đạt – chuyển duyệt** hoặc **Yêu cầu sửa (trả về soạn)**; nhập **Nhận xét pháp lý** (bắt buộc khi có cảnh báo).
2. Bấm **Gửi kết quả rà soát**. Hệ thống chạy lại 10 kiểm tra trước khi chuyển duyệt.

### Duyệt, ký và xác nhận
1. Người duyệt xử lý trong **Hộp duyệt** (SALE_CONTRACT). Người soạn, người rà soát pháp lý và người bán không duyệt.
2. Sau khi ký tay: bấm **Ghi nhận đã ký**, nhập **Ngày ký**, tải **Bản hợp đồng đã ký (scan)**.
3. Người khác bấm **Xác nhận bản ký** sau khi đối chiếu bản scan với phiên bản đã duyệt. Hợp đồng có hiệu lực; lịch thanh toán theo HĐ được lập, cọc đã nộp trừ vào các đợt gốc theo thứ tự.
4. Hủy trước khi ký: **Hủy hợp đồng** kèm lý do (giao dịch trở về đã nộp cọc).

### Đổi phương thức thanh toán
1. Trong chi tiết giao dịch, thẻ **Đổi phương thức thanh toán**, bấm **Đổi phương thức thanh toán**.
2. Chọn **Phương thức mới**, bấm **Tính lại và so sánh**: xem **Hiện tại** / **Sau khi đổi**, **Đã thu (giữ nguyên)**, trần thu tiền theo luật trên giá mới.
3. Nhập **Lý do**, **Khách hàng đồng ý qua**, bấm **Trình duyệt** (PAYMENT_METHOD_CHANGE).
4. Trước ký: duyệt xong thay báo giá. Sau ký: duyệt xong ở trạng thái "Đã duyệt – chờ khách ký phụ lục"; in phụ lục, khi khách ký bấm **Ghi nhận đã ký**,
   nhập **Ngày ký ghi trên phụ lục**, bấm **Kiểm tra** để xem các đợt đến hạn ngay, rồi xác nhận. Lịch thanh toán mới có hiệu lực từ ngày ký.

### Tạo tài liệu từ mẫu
1. Ở thẻ **Tài liệu đã tạo** (hợp đồng, giao dịch, bàn giao, đợt thanh toán), bấm **Tạo tài liệu** / **Tạo phiếu**.
2. Mỗi lần tạo thêm một phiên bản, không ghi đè và không đổi trạng thái hồ sơ. Bấm **Tải về**.

## Phê duyệt và kiểm soát bốn mắt

| Hồ sơ | Quy trình / kiểm soát |
|---|---|
| Mẫu hợp đồng | CONTRACT_TEMPLATE (pháp chế, khác người soạn) |
| Mẫu tài liệu trộn trường | DOC_TEMPLATE (không phải người tải mẫu lên) |
| Thẩm quyền ký | Người duyệt khác người lập; không tự ủy quyền |
| Hợp đồng | Rà soát pháp lý khác người soạn; SALE_CONTRACT không cho người soạn / rà soát / bán duyệt; xác nhận bản ký khác người ghi nhận |
| Đổi phương thức thanh toán | PAYMENT_METHOD_CHANGE |

## Lỗi thường gặp

| Mã lỗi | Thông báo trên màn hình | Cách xử lý |
|---|---|---|
| `SAL_NO_ACCEPTED_QUOTATION` | Giao dịch chưa có báo giá được chấp nhận. | Hoàn tất báo giá trước. |
| `CTR_TEMPLATE_CODE_MISMATCH` | Mã mẫu đã dùng cho loại tài liệu / pháp nhân / dự án khác. | Dùng mã khác. |
| `COL_SCHEDULE_NOT_CONTRACT` | Giao dịch chưa có lịch thanh toán theo hợp đồng đang hiệu lực. | Xác nhận bản ký trước. |
| `RULE_NOT_CONFIGURED` | Chưa cấu hình quy tắc nghiệp vụ cần thiết. | Duyệt `SAL_DEPOSIT_OFFSET`. |
| `SOD_VIOLATION` | Vi phạm nguyên tắc 4 mắt… | Người khác rà soát / xác nhận. |
| `WF_SELF_APPROVAL` | Không được tự duyệt hồ sơ của mình. | Người khác duyệt. |
| `DOCGEN_TEMPLATE_NOT_DOCX` | Mẫu tài liệu phải là tệp Word .docx. | Lưu lại dưới dạng .docx. |
| `DOCGEN_MACRO_NOT_ALLOWED` | Không nhận tệp có macro (.docm, .dotm)… | Lưu thành .docx. |
| `DOCGEN_TEMPLATE_TOO_LARGE` | Tệp mẫu vượt quá dung lượng cho phép (5 MB). | Giảm dung lượng (ảnh). |
| `DOCGEN_TEMPLATE_INVALID` | Mẫu không hợp lệ – xem chi tiết bên dưới. | Sửa theo chi tiết. |
| `DOCGEN_UNKNOWN_FIELDS` | Mẫu có trường không có trong danh mục… | Đối chiếu **Danh mục trường trộn**. |
| `DOCGEN_SENSITIVE_FIELD` | Mẫu dùng trường tùy chỉnh nhạy cảm… | Bỏ trường nhạy cảm. |
| `DOCGEN_NO_TEMPLATE` | Chưa có mẫu tài liệu đã duyệt, còn hiệu lực cho hồ sơ này. | Duyệt mẫu cho loại tài liệu / dự án. |
| `DOCGEN_PII_FORBIDDEN` | Mẫu này in thông tin cá nhân của khách hàng… | Nhờ người có quyền xem PII. |
| `DOCGEN_REQUIRED_DATA_MISSING` | Thiếu số liệu bắt buộc để sinh biên bản… | Nhập đủ số liệu bàn giao. |
| `DOCGEN_SOURCE_MISSING` | Loại tài liệu chưa có nguồn dữ liệu. | Liên hệ quản trị. |
| `PMC_PENDING_EXISTS` | Giao dịch đã có một đề nghị đổi phương thức thanh toán đang chờ duyệt. | Chờ duyệt hoặc rút đề nghị. |
| `PMC_TRANSACTION_NOT_ELIGIBLE` | Chỉ đổi phương thức thanh toán cho giao dịch đang mở có báo giá đã chấp nhận. | – |
| `PMC_CONTRACT_NOT_DRAFT` | Hợp đồng đang rà soát / chờ duyệt / đã duyệt… | Trả hợp đồng về nháp hoặc hủy. |
| `PMC_CONTRACT_NOT_SIGNED` | Không tìm thấy hợp đồng đã ký có hiệu lực của giao dịch. | – |
| `PMC_AWAITING_SIGNATURE` | Giao dịch có phụ lục đổi phương thức đã duyệt đang chờ ký… | Ghi nhận ký hoặc hủy phụ lục. |
| `PMC_OPEN_OTHER_CHARGES` | Lịch hiện tại còn khoản phải thu khác… | Xử lý lãi chậm trả / phí trước. |
| `PMC_CREDIT_NOT_ALLOCATABLE` | Tiền đã thu của một khoản lớn hơn khoản tương ứng của phương thức mới… | Chọn phương thức khác. |
| `PMC_SCHEDULE_MISMATCH` | Lịch mới cộng tiền đã thu không bằng giá trị hợp đồng… | Kiểm tra lịch hiện tại. |
| `PMC_NEW_TOTAL_BELOW_COLLECTED` | Giá trị mới… thấp hơn số tiền khách đã thanh toán… | Chưa hỗ trợ hoàn tiền: không đổi. |
| `PMC_LEGAL_CAP_EXCEEDED` | Phương thức mới vượt trần thu tiền theo luật… | Chọn phương thức khác. |
| `PMC_STALE` | Dữ liệu đã thay đổi sau khi trình… | Từ chối rồi lập đề nghị mới. |
| `PMC_DOCUMENT_NOT_READY` | Chỉ in phụ lục cho đề nghị đổi phương thức sau ký đã được duyệt. | Chờ duyệt. |
| `PMC_SIGNED_DATE_IN_FUTURE` | Ngày ký phụ lục không được sau ngày hôm nay. | Sửa ngày ký. |
| `PMC_SIGNED_BEFORE_CONTRACT` | Ngày ký phụ lục không được trước ngày ký hợp đồng. | Sửa ngày ký. |
| `PMC_SIGNED_DATE_TOO_OLD` | Ngày ký phụ lục lùi quá số ngày doanh nghiệp cho phép. | Theo `CTR_PAYMENT_METHOD_CHANGE_SETTINGS`. |

## Thiết lập cần làm trước

1. **Thẩm quyền ký** đã duyệt cho người ký của từng pháp nhân / dự án.
2. Mẫu hợp đồng và mẫu tài liệu .docx đã duyệt; quy trình CONTRACT_TEMPLATE, DOC_TEMPLATE, SALE_CONTRACT, PAYMENT_METHOD_CHANGE.
3. Quy tắc `SAL_DEPOSIT_OFFSET` (trừ cọc vào lịch), `COL_PAYMENT_CAPS`, `CTR_PAYMENT_METHOD_CHANGE_SETTINGS` (số ngày tối đa ghi nhận lùi ngày ký phụ lục).
4. Cổng bán hàng của phân khu ở mức **Ký hợp đồng**.
5. Trường tuỳ chỉnh cho hợp đồng nếu cần (bị khóa sau khi ký).

## Câu hỏi nghiệp vụ còn mở

- BQ-13, BQ-108 – loại HĐ, mẫu và trường trộn.
- BQ-35, BQ-111 – điều kiện sở hữu của người nước ngoài (kiểm tra **Người nước ngoài** hiện không đạt khi có bên nước ngoài).
- BQ-65, BQ-112 – trừ cọc vào lịch HĐ.
- BQ-106 – ngưỡng giá trị HĐ cần thêm cấp CEO duyệt.
- BQ-107, BQ-40 – ký số hợp đồng.
- BQ-109 – tiêu chuẩn đối chiếu bản HĐ đã ký.
- BQ-179 – cách đọc số tiền bằng chữ.
- BQ-187..BQ-192, BQ-197, BQ-200, BQ-201, BQ-210 – đổi phương thức thanh toán sau ký và phụ lục.
