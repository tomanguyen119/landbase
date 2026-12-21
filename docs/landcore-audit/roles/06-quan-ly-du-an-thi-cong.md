# Quản lý dự án / Thi công / Đầu tư

> Hướng dẫn theo vai trò (Agent 01, ADR-112). Menu nào hiện còn tùy quyền được gán và phân hệ doanh nghiệp bật ở **Quản trị → Mô hình kinh doanh**.
> Chi tiết thao tác: `docs/user-guide/`. Quyền mẫu: `docs/design/05-AUTHORIZATION.md` §8.

Vai trò mẫu: `PROJECT_DIRECTOR, SITE_ENGINEER, INVESTMENT_DIRECTOR, INVESTMENT_ANALYST`.

## Dùng màn hình nào
- Dự án (`/app/projects`), Mốc thi công (`/app/ops/milestones`), Hồ sơ đầu tư (`/app/ivm/cases`), Đất đai (`/app/land/parcels`)
- Ngân sách dự án, Đề nghị mua

## Công việc hằng ngày
1. Đầu tư: lập phương án, số liệu đầu vào, trình duyệt `INVESTMENT_CASE`.
2. QLDA: khai báo dự án, giai đoạn, phân khu; cập nhật thành viên dự án.
3. Công trường báo cáo mốc kèm biên bản; người thứ hai xác nhận – đợt thu theo tiến độ đến hạn.
4. Đề nghị mua vật tư / dịch vụ theo ngân sách dự án.

## Phê duyệt và kiểm soát
- Mốc tiến độ: người báo cáo ≠ người xác nhận.
- `INVESTMENT_CASE`, `BUDGET`, `PURCHASE_REQUEST`.

## Dữ liệu nhận / bàn giao
- Nhận: phê duyệt đầu tư, ngân sách.
- Giao: mốc đã xác nhận → Thu tiền (đợt đến hạn), Bàn giao (sẵn sàng); nhu cầu mua → Mua sắm.
