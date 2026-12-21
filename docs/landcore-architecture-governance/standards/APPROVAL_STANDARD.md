# CHUẨN PHÊ DUYỆT (nghiệp vụ và quyết định kiến trúc)

> Phiên bản 1.0 · 21/12/2026 · Agent 11 · **Approved**.

## 1. Phê duyệt chứng từ nghiệp vụ

| Loại | Tối thiểu (Lớp 1) | Cấu hình được (Lớp 2) |
|---|---|---|
| Chứng từ có tiền (phiếu thu, chi, hoàn, đề nghị thanh toán, chứng nhận thanh toán nhà thầu) | 4 mắt: người lập ≠ người xác nhận / duyệt; người thật; Critical ⇒ xác thực lại | Số cấp, ngưỡng tiền, người duyệt theo vai trò / phòng ban |
| Hợp đồng (bán, nhà thầu, phân phối), phụ lục, chấm dứt | 4 mắt + pháp chế kiểm (nếu cấu hình) | Cấp duyệt theo giá trị |
| Giá, chính sách, chiết khấu | Bảng giá, chính sách: 4 mắt; chiết khấu theo bậc `SAL_DISCOUNT_APPROVAL`, chiết khấu nhập tay luôn duyệt | Bậc % và vai trò |
| Cổng mở bán | Pháp chế lập + người thứ hai duyệt; điều kiện LEGAL_MANDATORY không miễn được | Danh mục điều kiện |
| Quy tắc nghiệp vụ, workflow, cấu hình mô hình | Người duyệt ≠ người tạo; Critical + xác thực lại + lý do + lịch sử | Có cần thêm cấp không |
| Quyền / vai trò Critical | Quản trị thứ hai duyệt (ROLE_ASSIGNMENT) | – |

Không bao giờ: AI phê duyệt; tài khoản hệ thống phê duyệt chứng từ cần người thật; một người tự duyệt chứng từ mình lập.

## 2. Ma trận thẩm quyền quyết định nghiệp vụ (đợt rà soát)

| Loại quyết định | Agent 11 được duyệt | Cần chủ doanh nghiệp / người có thẩm quyền |
|---|---|---|
| Mô hình dữ liệu, chủ sở hữu dữ liệu, luồng liên thông, máy trạng thái, cơ chế cấu hình | **Có** (Approved) | – |
| Mặc định của cấu hình không ảnh hưởng tiền / pháp lý | **Có** | – |
| Số liệu, tỷ lệ pháp luật (trần cọc, thanh toán, lãi, bảo hành) | Không – đề xuất (Proposed) | Pháp chế đối chiếu văn bản gốc |
| Hạch toán, thời điểm ghi nhận doanh thu / thu nhập, hóa đơn | Không – đề xuất | Kế toán trưởng |
| Tỷ lệ phạt, hoàn, mất cọc mặc định | Không – đề xuất | Ban TGĐ + Pháp chế |
| Thay đổi bảo mật, quyền, CSDL production | Không – đề xuất | Chủ hệ thống / CNTT |

## 3. Vòng đời quyết định

`Proposed → Under Review → Approved → Implemented → Verified` (hoặc `Rejected`, `Superseded`). **Implemented** chỉ khi có mã; **Verified** chỉ khi
có test chạy thật đạt (ghi tên test). Agent không được triển khai trái quyết định đã Approved; muốn đổi phải mở câu hỏi mới (LC) và Agent 11 thẩm
định lại.

## 4. Đổi quyết định đã triển khai

Phải ghi đánh giá tác động: dữ liệu cũ (có migration / chuyển đổi không), giao dịch đang chạy (áp dụng từ ngày nào, giao dịch cũ giữ ảnh chụp), workflow
đang chạy (instance cũ giữ định nghĩa cũ), báo cáo (số liệu so sánh kỳ trước), API (chỉ thêm; đổi hợp đồng cần Change Request), CSDL (migration +
rollback đã chạy thử), phân quyền (quyền mới, vai trò mẫu).
