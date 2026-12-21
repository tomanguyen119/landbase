# Kinh doanh / Sales (GĐKD, trưởng nhóm, nhân viên, Sale Admin, Marketing)

> Hướng dẫn theo vai trò (Agent 01, ADR-112). Menu nào hiện còn tùy quyền được gán và phân hệ doanh nghiệp bật ở **Quản trị → Mô hình kinh doanh**.
> Chi tiết thao tác: `docs/user-guide/`. Quyền mẫu: `docs/design/05-AUTHORIZATION.md` §8.

Vai trò mẫu: `SALES_DIRECTOR, SALES_LEAD, SALES, SALES_ADMIN, MARKETING`.

## Dùng màn hình nào
- Lead (`/app/leads`), Khách hàng (`/app/customers`), Nghi trùng (`/app/crm-duplicates`)
- Bảng hàng (`/app/inventory`), Sản phẩm (`/app/properties`), Bảng giá, Chính sách, Khuyến mãi, Lịch thanh toán
- Giữ chỗ (`/app/holds`), Giao dịch (`/app/transactions`), Chiến dịch (`/app/campaigns`)

## Công việc hằng ngày
1. Nhận lead được phân công, gọi trong SLA, ghi hoạt động; chuyển lead không đạt phải chọn lý do.
2. Kiểm tra Sales Gate dự án đã mở; xem bảng hàng; giữ chỗ cho khách (hết hạn tự nhả).
3. Lập báo giá theo bảng giá / chính sách / khuyến mãi; chiết khấu vượt ngưỡng đi duyệt.
4. Nhận cọc: Sale Admin đề nghị, kế toán xác nhận phiếu thu (hai người) – giao dịch sang DEPOSITED.
5. Sale Admin lập hồ sơ hợp đồng; theo dõi đợt thu đến hạn của khách mình phụ trách.
6. Marketing: tạo chiến dịch, ghi chi phí, theo dõi lead / chi phí trên lead.

## Phê duyệt và kiểm soát
- Chiết khấu, hủy, đổi căn: workflow `QUOTATION_DISCOUNT`, `TRANSACTION_CANCEL`, `UNIT_SWAP`.
- Nhân viên không tự xác nhận tiền; không sửa bảng giá đã duyệt.

## Dữ liệu nhận / bàn giao
- Nhận: Sales Gate (Pháp lý), bảng giá / chính sách (đã duyệt), lead (Marketing).
- Giao: giao dịch đã cọc → Hợp đồng, Thu tiền; khách hàng → CSKH.
