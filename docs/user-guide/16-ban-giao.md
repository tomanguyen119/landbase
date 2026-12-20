# Bàn giao căn hộ / sản phẩm

Bàn giao đi theo chuỗi: **Kế hoạch bàn giao** (được duyệt) → thêm căn đã ký hợp đồng → **kiểm tra đủ điều kiện** (người thứ hai xác nhận) → mời / hẹn lịch, ghi nhận thông báo →
**kiểm tra hiện trạng** cùng khách, ghi nhận **lỗi tồn tại** → **biên bản bàn giao đã ký** → người khác **Hoàn tất bàn giao**.
Gửi thông báo hay ghi nhận biên bản **không** làm căn thành đã bàn giao; chỉ lệnh **Hoàn tất bàn giao** làm việc đó (hệ thống kiểm tra lại mọi điều kiện tại ngày bàn giao).

## Ai sử dụng

| Việc | Quyền |
|---|---|
| Xem kế hoạch, căn bàn giao, kết quả kiểm tra, biên bản | `hdo.plan.view` |
| Lập, trình, hủy kế hoạch; thêm căn vào kế hoạch đã duyệt | `hdo.plan.manage` |
| Duyệt kế hoạch | `hdo.plan.approve` (trọng yếu, xác thực lại) |
| Lập kiểm tra đủ điều kiện | `hdo.eligibility.prepare` |
| Xác nhận kiểm tra đủ điều kiện (không phải người lập) | `hdo.eligibility.confirm` (trọng yếu) |
| Mời đăng ký, hẹn lịch, ghi nhận thông báo, hoãn, hủy lịch | `hdo.appointment.manage` |
| Kiểm tra hiện trạng cùng khách, ghi nhận khách từ chối nhận | `hdo.inspection.perform` |
| Ghi nhận / hủy biên bản đã ký | `hdo.minutes.sign` (trọng yếu) |
| Hoàn tất bàn giao (không phải người ghi nhận biên bản) | `hdo.handover.complete` (trọng yếu) |
| Xem / xử lý lỗi; nghiệm thu, đóng, hủy lỗi | `hdo.defect.view`, `hdo.defect.manage`, `hdo.defect.verify` |
| Danh mục loại lỗi, mẫu checklist kiểm tra | `hdo.config.manage` |

## Màn hình chính

| Màn hình | Đường dẫn |
|---|---|
| **Kế hoạch bàn giao** – danh sách, tiến độ số căn đã bàn giao | Bàn giao & CSKH → **Kế hoạch bàn giao** (`/app/handover-plans`) |
| Chi tiết kế hoạch: **Căn trong kế hoạch**, **Lịch sử kế hoạch** | `/app/handover-plans/{id}` |
| **Bàn giao căn**: **Tiến trình**, **Kiểm tra đủ điều kiện**, **Biên bản bàn giao**, **Kiểm tra theo checklist**, **Lỗi tồn tại**, **Lịch sử trạng thái** | `/app/handover-items/{id}` |
| **Mẫu checklist kiểm tra** | Bàn giao & CSKH → **Mẫu checklist kiểm tra** (`/app/checklist-templates`) |
| Thẻ **Bàn giao** trong chi tiết sản phẩm | `/app/properties/{id}` |

## Các thao tác chính

### Lập và trình duyệt kế hoạch bàn giao
1. Mở **Kế hoạch bàn giao**, bấm **Lập kế hoạch**: chọn **Dự án**, nhập **Tên kế hoạch**, **Từ ngày**, **Đến ngày**, **Ghi chú**. Bạn là người phụ trách; người duyệt phải là người khác.
2. Mở kế hoạch, bấm **Trình duyệt** (quy trình HANDOVER_PLAN, duyệt trong **Hộp duyệt**). Kế hoạch đã qua ngày kết thúc phải sửa ngày trước khi trình.

### Thêm căn vào kế hoạch
1. Trên kế hoạch đã duyệt, bấm **Thêm căn**, gõ số giao dịch vào ô **Giao dịch (căn) cần bàn giao** rồi chọn (chỉ hiện giao dịch của dự án trong kế hoạch), nhập **Ngày dự kiến**.
2. Chỉ thêm được căn của giao dịch đã ký hợp đồng đang hiệu lực; căn chuyển sang **Chờ kiểm tra điều kiện**.

### Kiểm tra đủ điều kiện bàn giao
1. Mở **Bàn giao căn**, bấm **Lập kiểm tra điều kiện**. Yêu cầu tự động (tài chính theo `HDO_FINANCIAL_CONDITIONS`, hợp đồng…) do hệ thống tính;
   yêu cầu nhập tay cần **Ghi chú / đối chiếu** hoặc **Chứng từ** khi đạt, ghi chú khi không đạt / không áp dụng.
2. Người khác bấm **Xác nhận kiểm tra** (xác thực lại); hệ thống tính lại yêu cầu tự động. Số liệu đã đổi thì phải lập lại.
3. Kết quả **Còn thiếu** hiển thị các yêu cầu chưa đạt; khắc phục rồi **Kiểm tra lại điều kiện**.

### Mời, hẹn lịch và thông báo
1. **Mời đăng ký lịch** → **Hẹn lịch** (ngày giờ, **Địa điểm**).
2. **Ghi nhận thông báo**: **Kênh gửi**, **Thời điểm gửi**, **Bản thông báo đã gửi**.
3. Khi cần: **Tạm hoãn** (hoãn đến ngày, lý do), **Hủy lịch hẹn**.

### Kiểm tra hiện trạng và ghi nhận lỗi
1. Bấm **Bắt đầu kiểm tra hiện trạng** cùng khách; kết thúc bằng **Kết thúc kiểm tra** với ghi chú.
2. Ở **Lỗi tồn tại**, bấm **Ghi nhận lỗi**: hạng mục (loại lỗi), mức độ, mô tả, **Vị trí**, **Ảnh hiện trạng**, tích **Lỗi chặn bàn giao** nếu phải khắc phục trước khi lập biên bản.
   Hạng mục, mức độ, tính chặn không sửa được sau khi ghi.
3. Xử lý lỗi: **Giao xử lý** → **Bắt đầu sửa** → **Báo đã sửa** (bắt buộc **Ảnh sau khắc phục**) → người khác **Nghiệm thu đạt** / **Nghiệm thu không đạt** → **Đóng lỗi** khi khách xác nhận.
   Ghi nhầm: người khác người ghi **Hủy lỗi**. Lỗi đã nằm trong biên bản không hủy được, phải khắc phục và đóng.
4. Khách không nhận: **Khách từ chối nhận** với lý do.
   Trên điện thoại, **Ảnh hiện trạng** / **Ảnh sau khắc phục** có nút **Chụp ảnh** để chụp trực tiếp bằng camera.

### Ghi kết quả kiểm tra theo checklist
1. Trên **Bàn giao căn**, phần **Kiểm tra theo checklist**, bấm **Bắt đầu kiểm tra theo checklist** (cần `hdo.inspection.perform`): chọn **Loại kiểm tra**
   (**Kiểm tra nội bộ** trước khi khách đến, hoặc **Kiểm tra cùng khách** khi căn đang ở bước kiểm tra hiện trạng) và **Mẫu checklist** đang dùng của dự án.
   Mỗi căn chỉ có một lần kiểm tra đang làm.
2. Bấm **Ghi kết quả**. Với từng hạng mục chọn **Kết quả** (**Đạt**, **Không đạt**, **Không áp dụng**, **Chưa kiểm tra**), nhập **Giá trị đo / ghi nhận**
   (hạng mục đo có ngưỡng: ngoài ngưỡng thì phải là **Không đạt**), **Ghi chú** và chọn ảnh khi mẫu yêu cầu. **Không đạt** cần ghi chú hoặc tích **Ghi nhận lỗi**
   (chọn loại lỗi, mức độ, **Lỗi chặn bàn giao**) – lỗi được tạo ngay vào **Lỗi tồn tại**; **Không áp dụng** cần ghi lý do. Dòng còn thiếu hiện lý do màu đỏ.
3. Bấm **Lưu kết quả** (lưu được nhiều lần; chỉ dòng đã đổi được gửi). Hạng mục đã sinh lỗi không sửa kết quả được nữa.
4. Khi mọi hạng mục bắt buộc (dấu *) đã có kết quả, bấm **Hoàn tất kiểm tra**: kết quả **Đạt**, **Đạt, còn lỗi** hoặc **Không đạt** (còn lỗi chặn chưa đóng). Sau khi hoàn tất không sửa được.
5. Bắt đầu nhầm: **Hủy lần kiểm tra** với lý do (kết quả và lỗi đã ghi được giữ).

> **Trên điện thoại (hiện trường):** mỗi hạng mục là một thẻ, **Kết quả** chọn bằng nút bấm lớn; số **Đã kiểm x/y** hiện ở đầu danh sách.
> Ở ô ảnh có hai nút: **Chụp ảnh** (mở camera sau) và **Chọn tệp** (chọn từ máy); ảnh được tải lên như khi chọn tệp trên máy tính.
> Các nút thao tác của căn (**Lưu kết quả**, **Hoàn tất kiểm tra**, …) nằm trên thanh cố định ở cuối màn hình.

### Ghi nhận biên bản và hoàn tất bàn giao
1. Bấm **Ghi nhận biên bản đã ký**: **Ngày bàn giao**, **Người ký phía chủ đầu tư** (gõ tên để tìm) (phải có thẩm quyền ký biên bản bàn giao còn hiệu lực – xem **Thẩm quyền ký**),
   **Bản scan đã ký**, **Diện tích bàn giao (m²)**, **Số chìa khóa**, **Chỉ số điện**, **Chỉ số nước**, **Số thẻ ra vào**, **Ý kiến khách hàng**, cam kết khắc phục lỗi còn tồn tại.
2. Người khác người ghi nhận biên bản bấm **Hoàn tất bàn giao** (xác thực lại). Căn, giao dịch, lịch thanh toán (đợt theo bàn giao) được cập nhật; không hoàn tác.
3. Biên bản sai trước khi hoàn tất: **Hủy biên bản** với lý do, lập lại.

### Quản lý mẫu checklist kiểm tra
1. Mở **Mẫu checklist kiểm tra**, bấm **Mẫu mới**: **Mã mẫu**, **Tên mẫu**, **Mục đích**; **Thêm hạng mục** (khu vực, mã, tên, kiểu kết quả, ảnh, bắt buộc, tiêu chí, ĐVT, loại lỗi mặc định); **Lưu nháp**.
2. **Kích hoạt** (phiên bản đang dùng); muốn đổi: **Sửa nháp** phiên bản mới; không dùng nữa: **Ngừng dùng**.

## Phê duyệt và kiểm soát bốn mắt

| Việc | Kiểm soát |
|---|---|
| Kế hoạch bàn giao | Quy trình HANDOVER_PLAN; người duyệt khác người lập |
| Kiểm tra đủ điều kiện | Người xác nhận khác người lập; xác thực lại |
| Hoàn tất bàn giao | Khác người ghi nhận biên bản; kiểm tra lại điều kiện tại ngày bàn giao |
| Lỗi | Người nghiệm thu khác người sửa; người hủy khác người ghi |

## Lỗi thường gặp

Các mã lỗi bàn giao (HDO_…) chưa có bản dịch riêng; màn hình hiện thông báo của máy chủ.

| Mã lỗi | Thông báo trên màn hình | Cách xử lý |
|---|---|---|
| (HDO_DEAL_NOT_CONTRACTED) | Chỉ bàn giao căn của giao dịch đã ký hợp đồng và đang hiệu lực. | Hoàn tất ký hợp đồng trước. |
| (HDO_PLAN_NOT_APPROVED) | Chỉ thêm căn vào kế hoạch đã duyệt. | Trình duyệt kế hoạch. |
| (HDO_PLAN_EXPIRED) | Kế hoạch đã qua ngày kết thúc – sửa ngày trước khi trình. | Sửa ngày. |
| (HDO_ITEM_EXISTS) | Căn đang có một lần bàn giao chưa kết thúc. | Mở lần bàn giao đang có. |
| (HDO_CHECK_STALE) | Số liệu đã thay đổi từ lúc lập kiểm tra – lập lại kiểm tra điều kiện. | Lập kiểm tra mới. |
| (HDO_NOT_ELIGIBLE) | Không có lần kiểm tra điều kiện đã xác nhận đạt. / Điều kiện bàn giao không còn đạt tại ngày … | Kiểm tra lại điều kiện. |
| (HDO_BLOCKING_DEFECTS) | Còn lỗi chặn bàn giao chưa khắc phục: … | Khắc phục và nghiệm thu lỗi. |
| (HDO_MINUTES_REQUIRED) | Chưa có biên bản bàn giao đã ký. | Ghi nhận biên bản. |
| (HDO_MINUTES_OUTDATED) | Có lỗi mới ghi nhận sau biên bản – hủy biên bản và lập lại. | Hủy biên bản, lập lại. |
| (HDO_SIGNER_NOT_AUTHORIZED) | Người ký không có thẩm quyền ký biên bản bàn giao. | Khai báo thẩm quyền ký hoặc chọn người khác. |
| `SOD_VIOLATION` | Vi phạm nguyên tắc 4 mắt… | Người khác thực hiện. |
| `INVALID_TRANSITION` | Trạng thái hồ sơ không cho phép thao tác này. | Tải lại trang. |
| `HDO_INSPECTION_OPEN` | Đang có một lần kiểm tra chưa kết thúc. | Mở lần kiểm tra đang làm, hoàn tất hoặc hủy. |
| `HDO_INSPECTION_INCOMPLETE` | Chưa kiểm tra hết hạng mục bắt buộc. | Ghi kết quả các hạng mục bắt buộc. |
| `HDO_RESULT_HAS_DEFECT` | Hạng mục đã sinh lỗi – không sửa kết quả. | Xử lý lỗi ở **Lỗi tồn tại**. |

## Thiết lập cần làm trước

1. Quy tắc `HDO_FINANCIAL_CONDITIONS` (khoản phải thu đủ trước bàn giao; không mặc định 100%).
2. Quy trình phê duyệt HANDOVER_PLAN.
3. Thẩm quyền ký biên bản bàn giao (**Thẩm quyền ký**).
4. Danh mục loại lỗi (hiện chỉ qua API) và mẫu checklist kiểm tra đã kích hoạt.

## Câu hỏi nghiệp vụ còn mở

- BQ-53, BQ-115 – điều kiện bàn giao theo mẫu hợp đồng / loại sản phẩm.
- BQ-54 – bàn giao còn tồn tại có coi là đã bàn giao.
- BQ-56, BQ-116 – thông báo bàn giao, khách không đến nhận.
- BQ-59, BQ-119 – chênh lệch diện tích, cập nhật dữ liệu căn từ biên bản.
- BQ-62, BQ-118 – biên bản ký điện tử.
- BQ-117 – đợt thanh toán khi bàn giao đến hạn khi nào.
- BQ-121, BQ-122 – hủy lỗi; duyệt checklist.
