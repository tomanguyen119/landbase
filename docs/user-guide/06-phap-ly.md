# Pháp lý dự án và cổng bán hàng

- **Giấy tờ pháp lý**: hồ sơ pháp lý của dự án / phân khu (quyết định chủ trương, giấy phép xây dựng, giấy chứng nhận…), có tệp scan,
  ngày hiệu lực, hết hạn, mức mật; giấy tờ phải được **xác minh** bởi người thứ hai.
- **Cổng bán hàng**: mỗi phân khu / tòa có mức mở bán **Đóng** → **Giữ chỗ** → **Đặt cọc** → **Ký hợp đồng**. Lên mức nào phải đủ danh mục hồ sơ
  theo quy tắc `SAL_GATE_REQUIREMENTS`; một người chuẩn bị, người khác xác nhận; quyết định mở / thu hẹp / đóng phải được duyệt.

Giữ chỗ, đặt cọc, ký hợp đồng ở phân hệ Bán hàng / Hợp đồng đều bị chặn nếu cổng của phân khu chưa ở mức tương ứng.

## Ai sử dụng

| Việc | Ai | Quyền |
|---|---|---|
| Xem giấy tờ pháp lý | Pháp chế, kinh doanh | `lgl.document.view` |
| Xem nội dung / tệp giấy tờ mật | Pháp chế | `lgl.document.confidential.view` |
| Nhập / sửa giấy tờ nháp | Pháp chế | `lgl.document.manage` |
| Xác minh, thu hồi, thay thế giấy tờ | Pháp chế (người thứ hai) | `lgl.document.verify` |
| Danh mục loại giấy tờ | Pháp chế | `lgl.doctype.manage` |
| Xem cổng bán hàng | Pháp chế, kinh doanh | `lgl.salesgate.view` |
| Chuẩn bị mục hồ sơ mở bán | Pháp chế | `lgl.salesgate.prepare` |
| Xác nhận mục hồ sơ (người thứ hai) | Trưởng pháp chế | `lgl.salesgate.confirm` (trọng yếu) |
| Trình quyết định mở / thu hẹp / đóng cổng | Pháp chế | `lgl.salesgate.submit` |
| Duyệt quyết định cổng bán hàng | Tổng giám đốc / người có thẩm quyền | `lgl.salesgate.approve` (trọng yếu) |
| Xem bảng rủi ro pháp lý | Pháp chế, ban giám đốc | `lgl.risk.view` |

Mọi bước xác minh, xác nhận, duyệt đều chỉ người thật làm được (AI không xác minh / không duyệt).

## Màn hình chính

| Màn hình | Đường dẫn |
|---|---|
| **Giấy tờ pháp lý** | Pháp lý → **Giấy tờ pháp lý** (`/app/legal-documents`) |
| **Cổng bán hàng** | Pháp lý → **Cổng bán hàng** (`/app/sales-gate`) |
| **Loại giấy tờ pháp lý** (danh mục) | Pháp lý → **Loại giấy tờ pháp lý** (`/app/legal-document-types`) |
| **Bảng rủi ro pháp lý** | Menu **Pháp lý → Bảng rủi ro pháp lý**, hoặc **Giấy tờ pháp lý** → nút **Bảng rủi ro pháp lý** (`/app/legal-risk`) |

## Các thao tác chính

### Nhập giấy tờ pháp lý
1. Mở **Giấy tờ pháp lý**, **Chọn dự án**, bấm **Thêm giấy tờ**.
2. Chọn **Loại giấy tờ**, **Phân khu / tòa** (hoặc **Toàn dự án**); nhập **Số hiệu**, **Cơ quan cấp**, **Ngày cấp**, **Hiệu lực từ**, **Hết hạn**, **Tóm tắt**.
3. Chọn **Tệp scan**; tích **Tệp mật** nếu chỉ người có quyền xem tài liệu mật được xem. Bấm **Lưu**. Giấy tờ ở trạng thái **Nháp**.
4. Sửa giấy tờ nháp: **Sửa giấy tờ**. Giấy tờ đã xác minh không sửa được.

### Xác minh hoặc thu hồi giấy tờ
1. Người thứ hai lọc **Trạng thái**, chọn giấy tờ, đối chiếu bản gốc.
2. Bấm **Xác minh** (giấy tờ phải có tệp scan và còn hạn), hoặc **Thu hồi** kèm **Lý do** khi cơ quan cấp đã hủy.
3. Lọc **Sắp hết hạn (60 ngày)** để theo dõi gia hạn. Cột **Hết hạn** đánh dấu **Quá hạn** (đỏ) và **Sắp hết hạn** (còn ≤ 30 ngày, vàng) – chỉ với giấy tờ có ngày hết hạn.
4. Bấm vào một dòng (hoặc Enter) để mở chi tiết giấy tờ: trạng thái, thông tin và **Dòng thời gian** (ngày cấp, hiệu lực, nhập, xác minh, hết hạn).
   Hệ thống chưa lưu ngày thu hồi / thay thế nên các mốc này hiện không có ngày.

### Chuẩn bị và xác nhận hồ sơ mở bán
1. Mở **Cổng bán hàng**, **Chọn dự án**, **Chọn phân khu / tòa**. Xem **Trạng thái cổng**, **Mức hiện tại**, **Hồ sơ đáp ứng đến mức**.
   Khung **Hồ sơ còn thiếu để mở mức …** liệt kê các mục máy chủ tính là chưa đạt cho mức kế tiếp (thiếu mục, chưa gắn giấy tờ, giấy tờ hết hạn, chưa xác nhận…).
2. Bấm **Bổ sung mục theo quy tắc** để tạo **Danh mục hồ sơ** theo quy tắc đã duyệt.
3. Trên từng mục, bấm **Chuẩn bị**: chọn **Tình trạng** (Đạt / Không áp dụng / Không đạt), **Giấy tờ** (chọn giấy tờ đã xác minh), **Ghi chú**, bấm **Lưu**.
   Mọi thay đổi xóa xác nhận cũ.
4. Người thứ hai bấm **Xác nhận** trên từng mục.

### Trình quyết định mở / đóng cổng
1. Khi hồ sơ đủ, bấm **Trình quyết định**, chọn **Chuyển sang mức**, nhập **Lý do**, bấm **Trình duyệt**.
2. Người có thẩm quyền duyệt trong **Hộp duyệt** (loại SALES_GATE). Khi duyệt, mức cổng của phân khu đổi.
3. Người trình có thể **Rút quyết định** khi còn chờ duyệt. Xem **Lịch sử quyết định**.

### Khai báo danh mục loại giấy tờ pháp lý
1. Mở **Loại giấy tờ pháp lý**, bấm **Thêm loại giấy tờ**.
2. Nhập **Mã**, **Tên**, chọn **Nhóm** (Chủ trương / đầu tư, Đất đai, Quy hoạch, Xây dựng, Môi trường, Phòng cháy chữa cháy, Đủ điều kiện kinh doanh,
   Bảo lãnh, Giấy chứng nhận, Khác); tích **Có thời hạn hiệu lực** nếu loại giấy tờ có ngày hết hạn. Bấm **Lưu**.
3. Sửa: bấm biểu tượng bút. Loại đã có giấy tờ thì không đổi được mã.
4. Không dùng nữa: bấm **Ngừng dùng** (giấy tờ đã nhập vẫn giữ loại; loại ngừng dùng không chọn được khi nhập giấy tờ mới). Bấm **Dùng lại** để mở lại.
   Bỏ tích **Hiện cả loại đã ngừng dùng** để chỉ xem loại đang dùng.

### Điều kiện pháp lý bắt buộc và quy trình nội bộ (ADR-115)
1. Mỗi mục trong quy tắc `SAL_GATE_REQUIREMENTS` có **loại**: **Bắt buộc pháp lý** (mặc định khi quy tắc không ghi) hoặc **Quy trình nội bộ**.
   Cột **Mục hồ sơ** của **Danh mục hồ sơ** hiện nhãn loại.
2. Mục **Bắt buộc pháp lý** chỉ đạt khi gắn giấy tờ đã xác minh, còn hiệu lực và được người thứ hai xác nhận – không chọn được **Không áp dụng**
   (trừ khi pháp chế ghi rõ `allowNotApplicable` cho mục đó trong quy tắc). Mục **Quy trình nội bộ** được đánh dấu **Không áp dụng** kèm lý do.
3. Một mục có thể chỉ áp dụng cho một số loại dự án (`projectTypes` trong quy tắc); dự án loại khác không có mục đó trong danh mục.
4. Nội dung danh mục là cấu hình của doanh nghiệp (pháp chế lập, người thứ hai duyệt) – phần mềm không tự đặt điều kiện pháp luật.

### Theo dõi mức được bán hiệu lực, rủi ro và nhắc hạn
1. Trên **Cổng bán hàng**, dòng **Mức được bán hiệu lực** = mức cổng đã được duyệt, giới hạn bởi hồ sơ còn hiệu lực hôm nay. Khi giấy tờ căn cứ
   hết hạn hoặc bị thu hồi, mức này giảm ngay và màn hình báo đỏ; mức cổng đã duyệt chỉ đổi khi có quyết định mới được duyệt.
2. Khi giấy tờ căn cứ của một cổng đang mở bị **Thu hồi**, người trình và người duyệt quyết định cổng nhận thông báo ngay.
3. Mỗi sáng hệ thống nhắc hạn giấy tờ có ngày hết hạn theo mốc của `LGL_EXPIRY_ALERT_DAYS` (mặc định trước 30 ngày) và khi đã hết hạn; mỗi mốc
   chỉ nhắc một lần. Giấy tờ quá ngày hết hạn chuyển sang **Hết hiệu lực**.
4. Mở **Bảng rủi ro pháp lý**: chọn dự án, **Cảnh báo hết hạn trong** (30–180 ngày). Xem số **Rủi ro cao / trung bình / Cần theo dõi**,
   **Danh sách rủi ro** (bấm vào dòng có phân khu để mở cổng bán hàng) và bảng **Theo dự án**.

### Thay thế giấy tờ
Chỉ có qua API: `POST /api/v1/lgl/legal-documents/{id}/supersede`.

## Phê duyệt và kiểm soát bốn mắt

- Giấy tờ: người xác minh khác người nhập.
- Mục hồ sơ cổng: người xác nhận khác người chuẩn bị.
- Quyết định cổng: quy trình **SALES_GATE**; người xác nhận hồ sơ không tự duyệt. Nếu hồ sơ thay đổi sau khi trình, phải trình lại.

## Lỗi thường gặp

| Mã lỗi | Thông báo trên màn hình | Cách xử lý |
|---|---|---|
| `LGL_SAME_VERIFIER` | Người xác minh phải khác người nhập giấy tờ. | Người khác xác minh. |
| `LGL_DOCUMENT_FILE_MISSING` | Giấy tờ chưa có tệp scan. | Tải tệp scan rồi xác minh. |
| `LGL_DOCUMENT_EXPIRED` | Giấy tờ đã hết hạn. | Nhập giấy tờ mới còn hiệu lực. |
| `LGL_DOCUMENT_IMMUTABLE` | Giấy tờ đã xác minh không sửa được. | Nhập giấy tờ mới và thay thế. |
| `LGL_DOCUMENT_NOT_VERIFIED` | Chỉ dùng được giấy tờ đã xác minh. | Xác minh giấy tờ trước khi gắn vào mục cổng. |
| `LGL_SUPERSEDE_INVALID` | Giấy tờ thay thế không hợp lệ. | Chọn giấy tờ cùng dự án đã xác minh. |
| `LGL_CODE_DUPLICATE` | Mã đã tồn tại. | Dùng mã khác. |
| `LGL_TYPE_IN_USE` | Loại giấy tờ đang được dùng. | Không xóa loại đang dùng. |
| `LGL_GATE_SAME_CONFIRMER` | Người xác nhận phải khác người chuẩn bị. | Người khác xác nhận. |
| `LGL_GATE_DECISION_PENDING` | Đã có quyết định đang chờ duyệt cho phân khu này. | Chờ duyệt hoặc rút quyết định cũ. |
| `LGL_GATE_REQUIREMENTS_UNMET` | Hồ sơ chưa đủ để mở cổng ở mức này. | Hoàn tất các mục còn thiếu (xem cột lỗi của danh mục). |
| `LGL_GATE_SNAPSHOT_STALE` | Hồ sơ đã thay đổi kể từ lúc trình – hãy trình lại. | Rút và trình lại. |
| `LGL_GATE_RULE_INVALID` | Quy tắc hồ sơ cổng bán hàng không hợp lệ. | Sửa quy tắc `SAL_GATE_REQUIREMENTS`. |
| `LGL_GATE_MANDATORY_NOT_APPLICABLE` | Điều kiện pháp lý bắt buộc không được đánh dấu "Không áp dụng". | Gắn giấy tờ đã xác minh, hoặc pháp chế sửa danh mục cho loại dự án. |
| `RULE_NOT_CONFIGURED` | Chưa cấu hình quy tắc nghiệp vụ cần thiết. | Duyệt quy tắc `SAL_GATE_REQUIREMENTS`. |
| `WF_SELF_APPROVAL` | Không được tự duyệt hồ sơ của mình. | Người khác duyệt. |

## Thiết lập cần làm trước

1. Quy tắc **SAL_GATE_REQUIREMENTS** (danh mục hồ sơ điều kiện mở bán theo cấp cổng) – lập và duyệt ở **Quy tắc nghiệp vụ**.
   Khi chưa có, màn hình báo "Chưa có quy tắc hồ sơ cổng bán hàng (SAL_GATE_REQUIREMENTS) được duyệt – cổng không thể mở".
2. Danh mục **Loại giấy tờ pháp lý**.
3. Quy trình phê duyệt cho SALES_GATE.
4. Dự án đã có phân khu / tòa.
5. (Tùy chọn) Quy tắc **LGL_EXPIRY_ALERT_DAYS** – các mốc nhắc hạn, ví dụ `{"daysBefore":[90,30,7]}`; không cấu hình thì nhắc trước 30 ngày.
6. Vai trò có quyền `lgl.risk.view` cho người theo dõi rủi ro pháp lý.

## Câu hỏi nghiệp vụ còn mở

- BQ-10 – danh mục điều kiện mở giữ chỗ / đặt cọc / ký HĐ theo loại sản phẩm.
- BQ-11 – ai xác nhận "đủ điều kiện mở bán", mấy cấp.
- BQ-12 – có thu tiền giữ chỗ trước khi đủ điều kiện kinh doanh.
- BQ-38, BQ-79 – văn bản căn cứ hết hiệu lực / bị thu hồi: tự đóng cổng hay chỉ cảnh báo. Hiện tại (ADR-115): mức cổng đã duyệt không tự đổi;
  hệ thống hạ **Mức được bán hiệu lực**, nhắc và ghi rủi ro cao – việc các phân hệ bán hàng có chặn theo mức hiệu lực hay không chờ trả lời.
- BQ-77 – mức cổng nào cho ghi nhận đăng ký mua và đặt cọc.
