# Đất đai và phương án đầu tư

- **Sổ thửa đất**: danh sách thửa đất / khu đất của pháp nhân, kèm số giấy chứng nhận, vị trí theo đơn vị hành chính chuẩn mới,
  tình trạng pháp lý (**Chưa xác minh**, **Đã xác minh**, **Tranh chấp**).
- **Phương án đầu tư**: hồ sơ phương án gắn thửa đất và báo cáo khả thi, trình duyệt qua quy trình INVESTMENT_CASE.

Hệ thống / AI **không** kết luận tình trạng pháp lý của thửa đất và **không tự tính** IRR, NPV, hoàn vốn: số liệu nhập từ báo cáo khả thi.

## Ai sử dụng

| Việc | Ai | Quyền |
|---|---|---|
| Xem sổ thửa đất | Phát triển dự án, pháp chế, ban điều hành | `land.parcel.view` |
| Thêm / sửa thửa đất | Phát triển dự án | `land.parcel.manage` |
| Xác minh với giấy tờ gốc, đánh dấu tranh chấp | Pháp chế (khác người nhập) | `land.parcel.verify` (trọng yếu, xác thực lại) |
| Xem phương án đầu tư | Ban điều hành, đầu tư | `ivm.case.view` (nhạy cảm) |
| Lập, trình, hủy phương án | Bộ phận đầu tư | `ivm.case.manage` |
| Duyệt phương án | Ban điều hành (khác người lập) | `ivm.case.approve` |

## Màn hình chính

| Màn hình | Đường dẫn |
|---|---|
| **Sổ thửa đất** – thẻ **Danh sách thửa**: bảng **Mã thửa**, **Số tờ**, **Số thửa**, **Diện tích (m²)**, **Mục đích SD (mã)**, **Vị trí**, **Số GCN**, **Tình trạng pháp lý**, **Ngày xác minh**, **Dự án**; bấm (hoặc Enter) trên một dòng để mở bảng **xem nhanh** bên phải | Đất đai & Quỹ đất → **Sổ thửa đất** (`/app/land/parcels`) |
| **Quản lý quỹ đất** – thẻ thứ hai của **Sổ thửa đất**: tổng số thửa, tổng diện tích theo hồ sơ (m², ha), diện tích đã xác minh / tranh chấp, nhóm theo mục đích sử dụng, tình trạng pháp lý, dự án, tỉnh / thành phố; số thửa thuộc phương án đầu tư | `/app/land/parcels?view=bank` |
| **Phương án đầu tư** | Đất đai & Quỹ đất → **Phương án đầu tư** (`/app/ivm/cases`) |

## Các thao tác chính

### Xem nhanh một thửa và mở trên bản đồ
1. Trong **Danh sách thửa**, bấm vào dòng thửa (hoặc dùng Tab tới dòng rồi bấm Enter). Bảng **Thửa …** mở bên phải, danh sách vẫn giữ nguyên.
2. Các mục: **Thông tin thửa**, **Diện tích**, **Vị trí**, **Loại đất**, **Pháp lý và xác minh**, **Dự án liên quan** (kèm phương án đầu tư có thửa),
   **Lịch sử biến động** (từ nhật ký hoạt động, cần `core.audit.view`), **Tài liệu** (GCN, cần `doc.document.view`), **Trợ lý AI**. Mục nào chưa có dữ liệu
   hoặc bạn chưa có quyền xem thì hiện "Chưa có dữ liệu – …" kèm lý do.
3. Bấm **Xem trên bản đồ** để mở **Bản đồ** (`/app/map`). Sổ thửa đất chưa lưu ranh giới / tọa độ (CR-UI-001), nên trên bản đồ hãy tìm thửa theo mã.
4. Ở cuối bảng có **Sửa**, **Xác minh**, **Đánh dấu tranh chấp** như trên dòng (theo quyền).

### Xem quỹ đất (Quản lý quỹ đất)
1. Mở **Sổ thửa đất**, chọn thẻ **Quản lý quỹ đất**.
2. Số liệu tính từ sổ thửa đất bạn được xem: diện tích theo hồ sơ (không theo hình học), nhóm theo mục đích sử dụng, tình trạng pháp lý, dự án, tỉnh / thành phố.
3. **Giá trị quỹ đất**, **Tình trạng khai thác** và **Chủ sở hữu / người sử dụng đất** hiện "Chưa có dữ liệu": máy chủ chưa lưu các thông tin này
   (Yêu cầu thay đổi CR-UI-003, CR-UI-003b). Hệ thống không ước tính.

### Thêm thửa đất
1. Mở **Sổ thửa đất**, bấm **Thêm thửa đất** (góc trên bên phải; mở hộp thoại).
2. Nhập **Mã thửa**, **Tên khu đất**; chọn **Tỉnh / Thành phố** và **Xã / Phường / Đặc khu** theo danh mục hành chính 2 cấp (từ 01/07/2025).
3. Nhập **Số tờ bản đồ**, **Số thửa**, **Diện tích (m²)**, **Mục đích SD (mã)**, **Thời hạn SD**, **Số GCN**, **Tài liệu GCN** (gõ tên để tìm tài liệu đã tải lên **Tài liệu**).
4. Bấm **Lưu**. Thửa mới ở trạng thái **Chưa xác minh**.

### Xác minh hoặc đánh dấu tranh chấp
1. Người thứ hai (không phải người nhập) mở **Sổ thửa đất**, lọc **Tình trạng pháp lý**.
2. Đối chiếu giấy tờ gốc, bấm **Xác minh**; hộp thoại hỏi "Xác nhận đã đối chiếu thửa … với giấy tờ gốc?" – bấm **Xác minh** để xác nhận hoặc **Hủy**.
3. Nếu có tranh chấp: bấm **Đánh dấu tranh chấp**, nhập lý do (tối thiểu 5 ký tự) trong hộp thoại; nút xác nhận chỉ bật khi đã nhập lý do.
4. Sửa thông tin pháp lý của thửa đã xác minh làm thửa phải xác minh lại (xem **Sửa thửa đất**).

### Sửa thửa đất
1. Trong **Sổ thửa đất**, bấm **Sửa** trên dòng thửa (cần `land.parcel.manage`). **Mã thửa** không sửa được.
2. Sửa **Tên khu đất**, **Địa chỉ**, **Tỉnh / Thành phố** → **Xã / Phường / Đặc khu**, số tờ / số thửa, diện tích, mục đích, thời hạn, số GCN,
   **Mã tài liệu GCN**, **Ghi chú**; bấm **Lưu**.
3. Nếu thửa **Đã xác minh** mà bạn sửa diện tích, mục đích, thời hạn, số tờ / số thửa, số GCN hoặc tài liệu GCN, màn hình cảnh báo trước: sau khi lưu
   thửa về **Chưa xác minh** và người thứ hai phải xác minh lại. Sửa tên, địa chỉ, vị trí không làm mất xác minh.
4. Không còn ô **Quận / huyện** (đơn vị hành chính 2 cấp từ 01/07/2025). Thửa nhập trước đó có quận / huyện vẫn hiện "Quận / huyện (dữ liệu cũ, chỉ đọc)"
   và được giữ nguyên khi sửa; trong danh sách hiện kèm chữ "(cũ)".

### Sửa phương án đầu tư
1. Trong **Phương án đầu tư**, bấm **Sửa** trên phương án **Nháp** (cần `ivm.case.manage`).
2. Sửa tên, số liệu (tỷ đồng), IRR, hoàn vốn, giả định, mã tài liệu BCKT và **Thửa đất của phương án**; bấm **Lưu**.
3. Phương án **Chờ duyệt**, **Đã duyệt** hoặc **Đã hủy** bị khóa: không có nút **Sửa**.

### Lập và trình phương án đầu tư
1. Mở **Phương án đầu tư**, bấm **Lập phương án** (góc trên bên phải; mở hộp thoại).
2. Nhập **Tên phương án**, **Tổng mức đầu tư (tỷ)**, **Doanh thu (tỷ)**, **Lợi nhuận (tỷ)**, **IRR (%)**, **Hoàn vốn (tháng)**, **Giả định chính**,
   **Tài liệu BCKT** (gõ tên để tìm báo cáo khả thi đã tải lên); chọn **Thửa đất của phương án**. Bấm **Lưu nháp**.
3. Bấm **Trình duyệt**. Cần ít nhất một thửa và báo cáo khả thi.
4. Người duyệt xử lý trong **Hộp duyệt**. Phương án nháp / chờ duyệt có thể **Hủy** (nhập lý do trong hộp thoại).

### Phân tích hiệu quả đầu tư (NPV, IRR, hoàn vốn)
1. Trong danh sách phương án đầu tư, bấm vào **mã phương án** (hoặc vào dòng, hoặc Enter trên dòng) để mở màn hình **Phân tích đầu tư** (`/app/ivm/cases/{id}/analytics`).
2. Nhập thiết lập: đơn vị kỳ, ngày bắt đầu, **suất chiết khấu** (năm), lãi vay và lãi tái đầu tư (nếu muốn MIRR), tổng số căn.
3. Nhập dòng tiền theo kịch bản (cơ sở / lạc quan / bi quan), kỳ, thu / chi, hạng mục, số tiền – trên lưới hoặc nhập Excel/CSV. Hạng mục chi dùng mã chi phí ngân sách; mã chưa có trong ngân sách được đánh dấu.
4. Bấm **Tính**: NPV, IRR (báo rõ khi không có nghiệm hoặc nhiều nghiệm), MIRR, hoàn vốn, hoàn vốn chiết khấu, lợi nhuận, biên lợi nhuận, ROI, nhu cầu vốn đỉnh, điểm hòa vốn; bảng độ nhạy giá × tốc độ bán do người dùng nhập bước.
5. Trình duyệt cần lần tính mới nhất; duyệt sẽ khóa lần tính đó. Chọn nhiều phương án trong danh sách để so sánh (tối đa 10).

## Phê duyệt và kiểm soát bốn mắt

- Xác minh thửa đất: người xác minh khác người nhập (hai người).
- Phương án đầu tư: quy trình **INVESTMENT_CASE** (định nghĩa ở **Quy trình phê duyệt**); người lập không tự duyệt.
- Trạng thái phương án: **Nháp** → **Chờ duyệt** → **Đã duyệt** / **Đã hủy**.

## Lỗi thường gặp

| Mã lỗi | Thông báo trên màn hình | Cách xử lý |
|---|---|---|
| `WF_SELF_APPROVAL` | Không được tự duyệt hồ sơ của mình. | Người khác xác minh / duyệt. |
| `SELF_APPROVAL_FORBIDDEN` | Người lập không được tự duyệt (nguyên tắc bốn mắt). | Người khác duyệt. |
| `INVALID_TRANSITION` | Trạng thái hồ sơ không cho phép thao tác này. | Tải lại; chỉ trình / hủy được phương án ở trạng thái phù hợp. |
| `WF_NO_APPROVER` | Không có người duyệt hợp lệ cho bước này… | Quản trị gán quyền `ivm.case.approve` cho người khác hoặc sửa quy trình. |
| `LEGAL_ENTITY_FORBIDDEN` | Pháp nhân không thuộc ngữ cảnh làm việc. | Chọn đúng pháp nhân. |
| `IVM_CASE_LOCKED` | Chỉ sửa được phương án nháp. | Tải lại; phương án đã trình không sửa được. |
| `LAND_PARCEL_EXISTS` | Mã thửa đất đã tồn tại. | Dùng mã khác. |
| `IVM_ANALYTICS_STALE` | Dòng tiền đã đổi từ lần tính gần nhất – bấm Tính lại trước khi trình. | Bấm Tính lại. |
| `IVM_ANALYTICS_INPUT_MISSING` | Nhập đơn vị kỳ, suất chiết khấu và dòng tiền kịch bản cơ sở trước khi tính. | Bổ sung thiết lập. |

## Thiết lập cần làm trước

- Nhập danh mục **Đơn vị hành chính** (34 tỉnh, 2 cấp) – xem [Quản trị hệ thống](25-quan-tri-he-thong.md).
- Định nghĩa quy trình phê duyệt cho loại chứng từ INVESTMENT_CASE.
- Tải giấy chứng nhận và báo cáo khả thi lên **Tài liệu** để lấy mã tài liệu.

## Câu hỏi nghiệp vụ còn mở

- BQ-150 – danh mục mục đích sử dụng đất, hình thức giao / thuê, hồ sơ đủ để xác minh.
- BQ-151 – hệ thống có tự tính tổng mức đầu tư, dòng tiền, IRR, NPV (hiện nhập tay; đang làm ở ADR-102).
- BQ-152 – có chặn trình / duyệt phương án khi thửa chưa xác minh hoặc đang tranh chấp.
- Quản lý quỹ đất: giá trị quỹ đất (giá gốc hay định giá, ai định giá, kỳ nào), danh mục tình trạng khai thác, và "chủ sở hữu" là người sử dụng đất của thửa
  nguồn hay chủ sở hữu sản phẩm sau bán – chờ quyết định nghiệp vụ (CR-UI-003, CR-UI-003b).
