# Ban điều hành (CEO, Phó TGĐ, Kiểm soát nội bộ)

> Hướng dẫn theo vai trò (Agent 01, ADR-112). Menu nào hiện còn tùy quyền được gán và phân hệ doanh nghiệp bật ở **Quản trị → Mô hình kinh doanh**.
> Chi tiết thao tác: `docs/user-guide/`. Quyền mẫu: `docs/design/05-AUTHORIZATION.md` §8.

Vai trò mẫu: `CEO, INTERNAL_CONTROL`.

## Dùng màn hình nào
- Trang chủ, dashboard động (`/app/dashboards`), Report Studio (`/app/report-studio`), Kế hoạch – chỉ tiêu (`/app/targets`)
- Hộp duyệt (`/app/approvals`), Ủy quyền duyệt (`/app/delegations`)
- Bảng hàng (`/app/inventory`), Dòng tiền (`/app/cash-flow`), Thực tế so với kế hoạch (`/app/fin/plan-actual`)
- Bản đồ (`/app/map`), Trợ lý AI (chỉ đọc, gợi ý)

## Công việc hằng ngày
1. Sáng: xem dashboard kinh doanh / thu tiền / kho căn; chỉ tiêu tháng so với thực tế.
2. Xử lý hộp duyệt: chiết khấu vượt ngưỡng, hủy giao dịch, hợp đồng, bảng giá, ngân sách, đề nghị thanh toán theo chuỗi duyệt doanh nghiệp đã định.
3. Xem dòng tiền dự kiến và quá hạn; giao việc cho GĐKD / KTT.
4. Kiểm soát nội bộ: đọc nhật ký hoạt động, lịch sử thay đổi cấu hình (Mô hình kinh doanh → Lịch sử thay đổi), không sửa dữ liệu.

## Phê duyệt và kiểm soát
- Mọi duyệt theo workflow (`SALE_CONTRACT`, `QUOTATION_DISCOUNT`, `TRANSACTION_CANCEL`, `BUDGET`, `PAYMENT_REQUEST`, `INVESTMENT_CASE`…) – người duyệt luôn khác người lập.
- Không tự duyệt chứng từ mình lập; ủy quyền khi vắng mặt qua **Ủy quyền duyệt**.

## Dữ liệu nhận / bàn giao
- Nhận: báo cáo từ mọi phòng ban (Report Studio, dashboard).
- Giao: quyết định duyệt (đi tiếp vào phân hệ nguồn), chỉ tiêu (`rpt.TargetPlan`).
