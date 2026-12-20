# Tài sản cố định và khấu hao

Sổ tài sản của doanh nghiệp: đăng ký tài sản, điều chuyển / giao người giữ, đề nghị và duyệt thanh lý, khai báo khấu hao và tính **khấu hao theo tháng**
(đường thẳng: (nguyên giá − giá trị thu hồi) / số tháng sử dụng, tháng đầu tính đủ tháng). Kỳ khấu hao do người lập tính nháp, người thứ hai xác nhận,
sau đó lập bút toán nháp qua [Hạch toán tự động](19-ke-toan.md).

## Ai sử dụng

| Việc | Quyền |
|---|---|
| Xem sổ tài sản và nhật ký | `ast.asset.view` |
| Đăng ký, điều chuyển / giao người giữ, đề nghị thanh lý | `ast.asset.manage` (nhạy cảm) |
| Duyệt thanh lý (không phải người đề nghị) | `ast.disposal.approve` (trọng yếu) |
| Khai báo khấu hao, lập / tính lại kỳ khấu hao | `ast.depreciation.prepare` |
| Xác nhận kỳ khấu hao do người khác lập | `ast.depreciation.confirm` (trọng yếu, xác thực lại) |

## Màn hình chính

| Màn hình | Đường dẫn |
|---|---|
| **Sổ tài sản** – danh sách, tìm mã / tên / số serial, **Đăng ký tài sản** | Tài chính & Kế toán → **Sổ tài sản** (`/app/ast/assets`) |
| Chi tiết tài sản: thông tin, **Điều chuyển / giao người giữ**, **Đề nghị thanh lý**, **Khấu hao**, **Nhật ký tài sản** | `/app/ast/assets/{id}` |
| **Khấu hao** – **Tính khấu hao tháng**, **Các kỳ khấu hao** | Tài chính & Kế toán → **Khấu hao** (`/app/ast/depreciation`) |

## Các thao tác chính

### Đăng ký tài sản
1. Mở **Sổ tài sản**, bấm **Đăng ký tài sản**: **Mã tài sản**, **Tên tài sản**, **Nhóm (mã)**, **Nguyên giá**, **Ngày ghi tăng**, **Vị trí**, **Dự án**, **Người giữ**, **Số serial**; bấm **Đăng ký**.
2. Nguyên giá và ngày ghi tăng không sửa được sau khi đăng ký.

### Điều chuyển / giao người giữ
1. Mở tài sản, phần **Điều chuyển / giao người giữ**: chọn vị trí, dự án (hoặc **Không gắn dự án**), **Người giữ tài sản** (gõ tên để tìm), **Ghi chú**; bấm **Điều chuyển**.
2. Ô để trống nghĩa là bỏ vị trí / dự án / người giữ hiện tại. Mọi thay đổi ghi vào **Nhật ký tài sản**.

### Đề nghị và duyệt thanh lý
1. Mở tài sản, phần **Đề nghị thanh lý**: **Lý do thanh lý**, **Giá trị thu hồi dự kiến**; bấm **Trình duyệt thanh lý** (quy trình ASSET_DISPOSAL).
2. Người khác duyệt trong **Hộp duyệt**. Trong lúc chờ, tài sản không điều chuyển được; người đề nghị có thể **Rút đề nghị thanh lý** (lý do tối thiểu 5 ký tự).

### Khai báo khấu hao
1. Mở tài sản, phần **Khấu hao**: **Số tháng sử dụng**, **Bắt đầu khấu hao**, **Giá trị thu hồi**; bấm **Lưu khai báo**.
2. Xem **Khấu hao / tháng**, **Hao mòn lũy kế**, **Giá trị còn lại**. Tài sản đã được khấu hao thì không đổi khai báo.

### Tính và xác nhận kỳ khấu hao
1. Mở **Khấu hao**, chọn **Tháng**, bấm **Tính / tính lại**. Kỳ nháp hiện số tài sản, số khấu hao, chi tiết từng tài sản (**Tháng thứ**, **Lũy kế sau**).
2. Người khác bấm **Xác nhận** (xác thực lại). Kỳ sai: **Tính lại** hoặc **Hủy** (lý do).
3. Kỳ đã xác nhận: bấm **Lập bút toán khấu hao (Hạch toán tự động)** để tạo bút toán nháp theo quy tắc định khoản.

## Phê duyệt và kiểm soát bốn mắt

| Việc | Kiểm soát |
|---|---|
| Thanh lý tài sản | Quy trình ASSET_DISPOSAL; người duyệt khác người đề nghị |
| Kỳ khấu hao | Người xác nhận khác người lập; xác thực lại; lũy kế đã đổi thì phải tính lại |

## Lỗi thường gặp

| Mã lỗi | Thông báo trên màn hình | Cách xử lý |
|---|---|---|
| `WF_SELF_APPROVAL` | Không được tự duyệt hồ sơ của mình. | Người khác duyệt thanh lý. |
| `INVALID_TRANSITION` | Trạng thái hồ sơ không cho phép thao tác này. | Tải lại. |
| `LEGAL_ENTITY_FORBIDDEN` | Pháp nhân không thuộc ngữ cảnh làm việc. | Chọn đúng pháp nhân. |

Các lỗi riêng của tài sản (AST_…) chưa có bản dịch riêng, màn hình hiện thông báo máy chủ, ví dụ: "Người lập không tự xác nhận kỳ khấu hao." (AST_RUN_SELF_CONFIRM),
"Lũy kế đã thay đổi từ khi tính – hãy tính lại kỳ khấu hao." (AST_RUN_STALE), "Tài sản đang chờ thanh lý hoặc đã thanh lý." (AST_LOCKED), "Mã tài sản … đã tồn tại." (AST_CODE_EXISTS).

## Thiết lập cần làm trước

1. Quy trình ASSET_DISPOSAL.
2. Quy tắc định khoản cho khấu hao (xem [Kế toán](19-ke-toan.md)).
3. Danh mục nhóm tài sản thống nhất (đang nhập mã tự do).

## Câu hỏi nghiệp vụ còn mở

- BQ-144, BQ-154 – phương pháp và thời điểm bắt đầu khấu hao.
- BQ-145 – tiêu chuẩn ghi nhận tài sản cố định.
- BQ-146 – hội đồng và hạch toán thanh lý.
