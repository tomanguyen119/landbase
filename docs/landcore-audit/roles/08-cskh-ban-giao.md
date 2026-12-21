# CSKH / Bàn giao / Bảo hành

> Hướng dẫn theo vai trò (Agent 01, ADR-112). Menu nào hiện còn tùy quyền được gán và phân hệ doanh nghiệp bật ở **Quản trị → Mô hình kinh doanh**.
> Chi tiết thao tác: `docs/user-guide/`. Quyền mẫu: `docs/design/05-AUTHORIZATION.md` §8.

Vai trò mẫu: `CUSTOMER_CARE, HANDOVER_MANAGER, HANDOVER_STAFF, TECHNICIAN`.

## Dùng màn hình nào
- Kế hoạch bàn giao (`/app/handover-plans`), Mẫu checklist (`/app/checklist-templates`), Yêu cầu CSKH (`/app/tickets`), Khách hàng
- Cổng khách hàng (`/portal`)

## Công việc hằng ngày
1. Lập kế hoạch bàn giao, trình duyệt; kiểm tra đủ điều kiện (người thứ hai xác nhận).
2. Hẹn – thông báo – kiểm tra hiện trạng theo checklist; ghi lỗi, giao nhà thầu, xác minh sửa.
3. Lập biên bản, ký; lệnh hoàn tất riêng; theo dõi bảo hành.
4. Tiếp nhận yêu cầu / khiếu nại, xử lý trong SLA; khách xác nhận mới đóng.

## Phê duyệt và kiểm soát
- `HANDOVER_PLAN`; đủ điều kiện 4 mắt; ký biên bản cần thẩm quyền ký; xác minh lỗi không do người ghi nhận.

## Dữ liệu nhận / bàn giao
- Nhận: HĐ đã ký (Hợp đồng), đã thanh toán đủ (Thu tiền), mốc sẵn sàng (Thi công).
- Giao: căn đã bàn giao → trạng thái sử dụng, bảo hành; hồ sơ GCN → Pháp lý.
