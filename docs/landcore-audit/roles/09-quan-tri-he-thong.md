# Quản trị hệ thống

> Hướng dẫn theo vai trò (Agent 01, ADR-112). Menu nào hiện còn tùy quyền được gán và phân hệ doanh nghiệp bật ở **Quản trị → Mô hình kinh doanh**.
> Chi tiết thao tác: `docs/user-guide/`. Quyền mẫu: `docs/design/05-AUTHORIZATION.md` §8.

Vai trò mẫu: `SYSTEM_ADMIN (quản trị tenant)`.

## Dùng màn hình nào
- Quản trị hệ thống (`/app/admin`), **Mô hình kinh doanh** (`/app/admin/business-model`), Người dùng, Vai trò, Pháp nhân, Quy tắc, Danh mục, Trường tùy chỉnh, Công thức, Quy trình phê duyệt, Tự động hoá, Khoá API, Nhật ký hoạt động

## Công việc hằng ngày
1. Khởi tạo: pháp nhân → **Mô hình kinh doanh** (chọn loại hình, xem khuyến nghị, áp dụng) → tạo vai trò theo gợi ý → người dùng, gán vai trò → quy trình phê duyệt cho các loại chứng từ được gợi ý → quy tắc bắt buộc.
2. Hằng ngày: mở khoá / đặt lại mật khẩu, rà soát Trung tâm bảo mật, xem nhật ký.
3. Khi doanh nghiệp đổi hướng kinh doanh: sửa loại hình, bật / tắt phân hệ (ghi lý do); tập đoàn ghi loại hình riêng cho pháp nhân.

## Phê duyệt và kiểm soát
- Gán vai trò trọng yếu: quản trị viên thứ hai duyệt (`ROLE_ASSIGNMENT`).
- Mô hình kinh doanh: `core.bizconfig.manage`, xác thực lại, lý do bắt buộc, lịch sử chỉ ghi thêm; không cấp quyền, không tạo vai trò.

## Dữ liệu nhận / bàn giao
- Nhận: yêu cầu quyền từ trưởng bộ phận.
- Giao: tài khoản, vai trò, cấu hình; không tự cấp quyền nghiệp vụ cho chính mình (quản trị tenant không phải CFO).
