# Kế toán / Tài chính (CFO, KTT, kế toán, thủ quỹ)

> Hướng dẫn theo vai trò (Agent 01, ADR-112). Menu nào hiện còn tùy quyền được gán và phân hệ doanh nghiệp bật ở **Quản trị → Mô hình kinh doanh**.
> Chi tiết thao tác: `docs/user-guide/`. Quyền mẫu: `docs/design/05-AUTHORIZATION.md` §8.

Vai trò mẫu: `CFO, CHIEF_ACCOUNTANT, ACCOUNTANT, CASHIER`.

## Dùng màn hình nào
- Phiếu thu (`/app/receipts`), Công nợ phải thu (`/app/receivables`), Nhắc hạn, Phạt chậm trả
- Bút toán, Cân đối thử, Hạch toán tự động, Hệ thống tài khoản (`/app/gl/*`)
- Công nợ phải trả, Đề nghị thanh toán, Quỹ & ngân hàng, Hoàn tiền (`/app/fin/*`)
- Ngân sách (`/app/bud/budgets`), Tài sản, Khấu hao, Dòng tiền

## Công việc hằng ngày
1. Xác nhận phiếu thu (người thứ hai) theo sao kê; phân bổ vào đợt thanh toán.
2. Đối chiếu sao kê ngân hàng; xử lý đề nghị thanh toán đã duyệt → phiếu chi / UNC.
3. Lập bút toán, người thứ hai ghi sổ; khoá kỳ cuối tháng.
4. Theo dõi tuổi nợ, phạt chậm trả theo chính sách đã duyệt; hoàn tiền khi hủy theo quyết định.

## Phê duyệt và kiểm soát
- Phiếu thu 2 người; bút toán lập – ghi sổ 2 người; `PAYMENT_REQUEST`, `CUSTOMER_REFUND`, `BUDGET`, `LATE_PENALTY_POLICY`, `ASSET_DISPOSAL`.
- AI không bao giờ ghi sổ, chuyển tiền hay duyệt.

## Dữ liệu nhận / bàn giao
- Nhận: cọc / đợt thu (Bán hàng, Hợp đồng), mốc tiến độ (Thi công), hóa đơn NCC (Mua sắm), bảng kê hoa hồng (Đại lý).
- Giao: xác nhận đã thanh toán đủ → Bàn giao (đủ điều kiện); báo cáo tài chính → Ban điều hành.
