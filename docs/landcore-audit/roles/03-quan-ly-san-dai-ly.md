# Quản lý sàn / đại lý phân phối

> Hướng dẫn theo vai trò (Agent 01, ADR-112). Menu nào hiện còn tùy quyền được gán và phân hệ doanh nghiệp bật ở **Quản trị → Mô hình kinh doanh**.
> Chi tiết thao tác: `docs/user-guide/`. Quyền mẫu: `docs/design/05-AUTHORIZATION.md` §8.

Vai trò mẫu: `SALES_DIRECTOR, SALES_ADMIN (+ AGENCY_ADMIN / AGENCY_SALES trên cổng đại lý)`.

## Dùng màn hình nào
- Đại lý (`/app/agency`): đối tác, hợp đồng phân phối, phân giỏ hàng
- Hoa hồng (`/app/agency-commission`): chính sách, dòng hoa hồng, bảng kê
- Cổng đại lý (`/agency`) cho người của đại lý

## Công việc hằng ngày
1. Kích hoạt đối tác đại lý (hai người); lập hợp đồng phân phối theo dự án, trình duyệt.
2. Phân giỏ hàng (sản phẩm) cho đại lý; đại lý chỉ thấy và giữ chỗ trong giỏ của mình.
3. Theo dõi doanh số qua đại lý (báo cáo AGENCY_SALES); đối soát, lập bảng kê hoa hồng kỳ, trình duyệt; chuyển kế toán chi.

## Phê duyệt và kiểm soát
- `AGENCY_CONTRACT`, `AGENCY_COMMISSION_POLICY`, `AGENCY_COMMISSION_STATEMENT` – người duyệt khác người lập.

## Dữ liệu nhận / bàn giao
- Nhận: quỹ căn, giao dịch của đại lý (Bán hàng).
- Giao: bảng kê hoa hồng đã duyệt → Tài chính (đề nghị thanh toán).
- Lưu ý mô hình **công ty phân phối F1**: phí phân phối phải thu từ chủ đầu tư chưa có trong hệ thống (khoảng trống G2).
