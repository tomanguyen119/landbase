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
| **Sổ thửa đất** | Dự án & Pháp lý → **Sổ thửa đất** (`/app/land/parcels`) |
| **Phương án đầu tư** | Dự án & Pháp lý → **Phương án đầu tư** (`/app/ivm/cases`) |

## Các thao tác chính

### Thêm thửa đất
1. Mở **Sổ thửa đất**, bấm **Thêm thửa đất**.
2. Nhập **Mã thửa**, **Tên khu đất**; chọn **Tỉnh / Thành phố** và **Xã / Phường / Đặc khu** theo danh mục hành chính 2 cấp (từ 01/07/2025).
3. Nhập **Số tờ bản đồ**, **Số thửa**, **Diện tích (m²)**, **Mục đích SD (mã)**, **Thời hạn SD**, **Số GCN**, **Mã tài liệu GCN** (mã của tài liệu đã tải lên **Tài liệu**).
4. Bấm **Lưu**. Thửa mới ở trạng thái **Chưa xác minh**.

### Xác minh hoặc đánh dấu tranh chấp
1. Người thứ hai (không phải người nhập) mở **Sổ thửa đất**, lọc **Tình trạng pháp lý**.
2. Đối chiếu giấy tờ gốc, bấm **Xác minh** và xác nhận "Xác nhận đã đối chiếu thửa … với giấy tờ gốc?".
3. Nếu có tranh chấp: bấm **Đánh dấu tranh chấp**, nhập lý do (tối thiểu 5 ký tự).
4. Sửa thông tin pháp lý của thửa đã xác minh (qua API) làm thửa phải xác minh lại.

### Lập và trình phương án đầu tư
1. Mở **Phương án đầu tư**, bấm **Lập phương án**.
2. Nhập **Tên phương án**, **Tổng mức đầu tư (tỷ)**, **Doanh thu (tỷ)**, **Lợi nhuận (tỷ)**, **IRR (%)**, **Hoàn vốn (tháng)**, **Giả định chính**,
   **Mã tài liệu BCKT** (báo cáo khả thi đã tải lên); chọn **Thửa đất của phương án**. Bấm **Lưu nháp**.
3. Bấm **Trình duyệt**. Cần ít nhất một thửa và báo cáo khả thi.
4. Người duyệt xử lý trong **Hộp duyệt**. Phương án nháp / chờ duyệt có thể **Hủy** (kèm lý do).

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

## Thiết lập cần làm trước

- Nhập danh mục **Đơn vị hành chính** (34 tỉnh, 2 cấp) – xem [Quản trị hệ thống](25-quan-tri-he-thong.md).
- Định nghĩa quy trình phê duyệt cho loại chứng từ INVESTMENT_CASE.
- Tải giấy chứng nhận và báo cáo khả thi lên **Tài liệu** để lấy mã tài liệu.

## Câu hỏi nghiệp vụ còn mở

- BQ-150 – danh mục mục đích sử dụng đất, hình thức giao / thuê, hồ sơ đủ để xác minh.
- BQ-151 – hệ thống có tự tính tổng mức đầu tư, dòng tiền, IRR, NPV (hiện nhập tay; đang làm ở ADR-102).
- BQ-152 – có chặn trình / duyệt phương án khi thửa chưa xác minh hoặc đang tranh chấp.
