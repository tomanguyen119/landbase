# Mua sắm / Nhà cung cấp

> Hướng dẫn theo vai trò (Agent 01, ADR-112). Menu nào hiện còn tùy quyền được gán và phân hệ doanh nghiệp bật ở **Quản trị → Mô hình kinh doanh**.
> Chi tiết thao tác: `docs/user-guide/`. Quyền mẫu: `docs/design/05-AUTHORIZATION.md` §8.

Vai trò mẫu: `(vai trò do doanh nghiệp tạo với quyền `pur.*`)`.

## Dùng màn hình nào
- Đề nghị mua & đơn mua (`/app/pur/requests`), Nhà cung cấp (`/app/pur/suppliers`), Công nợ phải trả (hóa đơn NCC)
- Cổng nhà cung cấp (`/vendor`)

## Công việc hằng ngày
1. Kích hoạt nhà cung cấp; đổi tài khoản ngân hàng NCC bằng đề nghị – duyệt.
2. Nhận đề nghị mua đã duyệt; lập đơn mua – người thứ hai phát hành; theo dõi NCC xác nhận trên cổng.
3. Nhận hàng theo dòng; ghi nhận hóa đơn, đối chiếu 3 chiều (đơn – nhận – hóa đơn).

## Phê duyệt và kiểm soát
- `PURCHASE_REQUEST`; phát hành đơn mua 2 người; đổi ngân hàng NCC 2 người.

## Dữ liệu nhận / bàn giao
- Nhận: đề nghị mua (Dự án), ngân sách (Tài chính).
- Giao: cam kết → Ngân sách; hóa đơn đã đối chiếu → Công nợ phải trả / Đề nghị thanh toán.
