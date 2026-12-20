# Marketing

Màn hình **Chiến dịch marketing** quản lý chiến dịch theo kênh, chi phí đã ghi nhận theo hóa đơn / xác nhận nhà cung cấp, số lead gắn
chiến dịch và **Chi phí / lead**. Chi phí ở đây là **số quản trị**, không phải bút toán kế toán. Lead gắn chiến dịch khi được tạo.

## Ai sử dụng

| Việc | Ai | Quyền |
|---|---|---|
| Xem chiến dịch, chi phí, số lead | Marketing, kinh doanh, ban điều hành | `mkt.campaign.view` |
| Lập, chạy, tạm dừng, kết thúc, hủy chiến dịch | Marketing | `mkt.campaign.manage` |
| Ghi nhận / hủy chi phí chiến dịch | Marketing (theo hóa đơn) | `mkt.cost.manage` |

## Màn hình chính

| Màn hình | Đường dẫn |
|---|---|
| **Chiến dịch marketing** (danh sách, lọc **Trạng thái**, **Kênh**, ô tìm mã / tên / UTM) | Khách hàng & Giao dịch → **Chiến dịch marketing** (`/app/campaigns`) |
| Chi tiết chiến dịch: số liệu, **Chi phí đã ghi nhận** | `/app/campaigns/{id}` |

## Các thao tác chính

### Tạo chiến dịch
1. Mở **Chiến dịch marketing**, bấm **Tạo chiến dịch**.
2. Nhập **Mã chiến dịch**, **Tên chiến dịch**; chọn **Kênh** (Website, Facebook, Zalo, Google, TikTok, Sự kiện, Giới thiệu, Đại lý, Khách vãng lai, Hotline, Nhập file, Khác),
   **Dự án** (hoặc **— Toàn pháp nhân —**); nhập **Mã UTM campaign**, **Ngày bắt đầu**, **Ngày kết thúc**, **Ngân sách kế hoạch**, **Ghi chú**. Bấm **Lưu**.
3. Chiến dịch ở trạng thái **Nháp**. Ngân sách chỉ để theo dõi; duyệt ngân sách và chi trả theo quy trình tài chính.

### Chạy và điều khiển chiến dịch
1. Mở chi tiết, bấm **Chạy chiến dịch**. Khi cần: **Tạm dừng**, **Chạy lại**, **Kết thúc**, **Hủy** (**Tạm dừng** và **Hủy** mở hộp thoại hỏi lý do, tối thiểu 5 ký tự).
2. Lead chỉ gắn được với chiến dịch đang chạy.

### Ghi chi phí
1. Trong chi tiết chiến dịch, bấm **Ghi chi phí**: nhập **Ngày chi phí**, **Nội dung**, **Nhà cung cấp**, **Số tiền (VND)**, bấm **Lưu**.
2. Ghi nhầm: bấm **Hủy dòng** kèm lý do (dòng chuyển **Đã hủy**, không xóa).
3. **Chi phí / lead** = chi phí đã ghi (trừ dòng đã hủy) / số lead gắn chiến dịch.

## Phê duyệt và kiểm soát bốn mắt

Chiến dịch và chi phí không qua quy trình duyệt trong hệ thống; ngân sách chiến dịch duyệt ngoài hệ thống (BQ-129). Mọi thao tác hủy cần lý do
và được ghi nhật ký. Chi phí không tạo bút toán.

## Lỗi thường gặp

| Mã lỗi | Thông báo trên màn hình | Cách xử lý |
|---|---|---|
| `INVALID_TRANSITION` | Trạng thái hồ sơ không cho phép thao tác này. | Ví dụ không chạy lại chiến dịch đã kết thúc: tạo chiến dịch mới. |
| `LEGAL_ENTITY_FORBIDDEN` | Pháp nhân không thuộc ngữ cảnh làm việc. | Chọn đúng pháp nhân. |
| `CONCURRENCY_CONFLICT` | Dữ liệu vừa được người khác cập nhật… | Tải lại. |

## Thiết lập cần làm trước

- Dự án (nếu chiến dịch theo dự án).
- Danh mục nguồn lead ở **Danh mục** (xem [24-danh-muc-truong-tuy-chinh.md](24-danh-muc-truong-tuy-chinh.md)).
- Tin tiếp thị tự động cần mục đích đồng ý trong `CRM_CONSENT_PURPOSES` (xem [Tự động hoá](23-tu-dong-hoa.md)).

## Câu hỏi nghiệp vụ còn mở

- BQ-129 – ngân sách chiến dịch có cần duyệt trước khi chạy; vượt ngân sách xử lý thế nào.
- BQ-130 – chi phí marketing có là nguồn hạch toán.
- BQ-131 – đổi chiến dịch của lead đã gắn.
