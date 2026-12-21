# LANDCORE – CORE BUSINESS RULES (Lớp 1)

> Phiên bản 1.0 · 21/12/2026 · Chủ sở hữu: Agent 11 (Chief Business Architect). Trạng thái: **Approved**.
> Quy tắc lõi **không cấu hình, không tắt được**, kể cả bằng Custom Extension (Lớp 3). Mỗi quy tắc ghi nơi đang được cưỡng chế trong mã và trạng thái
> thực tế: **Enforced** (có mã + test), **Partial** (một phần), **Gap** (chưa có – có quyết định triển khai). Đổi một quy tắc lõi cần quyết định mới
> của Agent 11 + phê duyệt của chủ hệ thống (xem `APPROVAL_STANDARD.md` §4).

## 1. Toàn vẹn tồn kho và giao dịch

| Mã | Quy tắc | Cưỡng chế | Trạng thái |
|---|---|---|---|
| CR-01 | Một sản phẩm tại một thời điểm chỉ có **một** giao dịch đang hiệu lực (giữ chỗ / cọc / HĐ). Người đến sau bị từ chối, không xếp đè | Chỉ mục duy nhất có lọc + trigger trạng thái căn; ứng dụng kiểm trước; tranh chấp ⇒ 409 | Enforced (T-A09-04: hai nhân viên giữ chỗ cùng căn cùng lúc) |
| CR-02 | Không giữ chỗ / cọc / ký HĐ sản phẩm không ở trạng thái cho phép (LOCKED, SUSPENDED, NOT_RELEASED, đã bán) | `PropertyStatusRules`, trigger `prop.Property` | Enforced |
| CR-03 | Không bán ở mức cổng pháp lý chưa mở; mức hiệu lực = min(mức đã duyệt, mức hồ sơ hiện tại còn đáp ứng) với điều kiện LEGAL_MANDATORY | Pháp lý tính mức hiệu lực (ADR-115); Sản phẩm / Bán / HĐ đang đọc mức đã duyệt | **Partial** → LD-011 |
| CR-04 | Không mở bán / không cho mở lại khi thiếu giá hiệu lực đã duyệt | Guard READY_FOR_SALE → AVAILABLE và mở khóa LOCKED → AVAILABLE dùng chung (cổng ≥ HOLD qua `ISalesGateEligibility` + giá hiệu lực); SUSPENDED không vào thẳng AVAILABLE | Enforced → LD-015 |
| CR-05 | Giá, chính sách, lịch thanh toán của một giao dịch được **chụp lại** (snapshot) khi phát sinh; cấu hình đổi sau không làm đổi giao dịch cũ | Báo giá / HĐ lưu RuleVersionId, giá; công thức lưu `core.FormulaEvaluation` | Enforced → LD-061 |

## 2. Tiền và sổ sách

| Mã | Quy tắc | Cưỡng chế | Trạng thái |
|---|---|---|---|
| CR-10 | Không ghi nhận tiền khi không có căn cứ (phiếu thu phải gắn khách + giao dịch / HĐ / đợt; phân bổ không vượt số phải thu) | `ReceiptService`, trigger phân bổ | Enforced |
| CR-11 | Không xóa, không sửa chứng từ tài chính đã xác nhận / đã ghi sổ: chỉ **đảo** bằng chứng từ ngược có lý do | DENY UPDATE/DELETE cho tài khoản chạy; đảo bút toán, đảo phân bổ | Enforced |
| CR-12 | Tiền khách trả trước bàn giao **không** là doanh thu (là khoản nhận trước / phải trả khách) | Chặn quy tắc định khoản `GL_RULE_CUSTOMER_MONEY_AS_REVENUE` (ADR-117) | Enforced (chặn); bút toán doanh thu khi bàn giao: Gap → LD-023 |
| CR-13 | Thu tiền không vượt trần pháp luật có hiệu lực tại ngày thu (cọc, lần đầu, trước bàn giao) | Trần do tenant cấu hình (`SAL_DEPOSIT_POLICY.maxPctOfPrice`, `COL_PAYMENT_CAPS`) | **Partial**: tenant có thể cấu hình vượt luật → LD-009 |
| CR-14 | Không trả nhà cung cấp / nhà thầu vượt căn cứ (nhận hàng, chứng nhận thanh toán) | Trigger hóa đơn theo chứng nhận (ADR-118) | Enforced với HĐ đã đăng ký |
| CR-15 | Mọi số tiền hoàn / phạt / mất cọc được **tính từ dữ liệu** (đã thu, điều khoản HĐ đã chụp), không nhập tay tự do; điều chỉnh tay cần lý do + người thứ hai | Hủy giao dịch đọc tiền từ Thu tiền | Partial (hủy có tiền chưa có) → LD-004 |

## 3. Kiểm soát và lịch sử

| Mã | Quy tắc | Cưỡng chế | Trạng thái |
|---|---|---|---|
| CR-20 | Không vượt thẩm quyền phê duyệt: người duyệt phải có quyền, khác người lập (4 mắt), trong hạn mức | Workflow engine (4 mắt, ngưỡng tiền), SoD | Enforced |
| CR-21 | Không ghi đè lịch sử trạng thái: mọi chuyển trạng thái ghi một dòng lịch sử (ai, khi nào, từ → đến, lý do, chứng từ) | Bảng *History / StatusLog chỉ thêm | Enforced |
| CR-22 | Không chuyển trạng thái trái máy trạng thái (danh sách chuyển hợp lệ là dữ liệu có phiên bản, nhưng **bước kiểm soát** của chuyển trạng thái không tắt được) | Trigger + service | Enforced (dự án: ADR-113) |
| CR-23 | Dữ liệu tenant này không đọc / ghi được từ tenant khác; dữ liệu pháp nhân theo phạm vi người dùng | RLS (SQL 2016+) / view mô phỏng (SQL 2014), test cô lập A09 | Enforced |
| CR-24 | Thao tác Critical (duyệt tiền, duyệt HĐ, đổi quyền, đổi cấu hình) cần người thật + xác thực lại | Danh mục quyền | Partial: 6 quyền Critical chưa step-up → LD-054 |
| CR-25 | AI không ghi trực tiếp CSDL, không phê duyệt, không chuyển tiền, không ghi sổ, không đổi quyền | AI Gateway chỉ READ / SUGGEST | Enforced |
| CR-26 | Cấu hình không bao giờ xóa dữ liệu: tắt phân hệ, đổi biểu mẫu, đổi workflow chỉ ảnh hưởng thao tác **mới** | Business model chỉ ẩn menu; trường tùy chỉnh ngừng dùng vẫn giữ giá trị | Enforced (đọc + chặn tạo mới `MODULE_DISABLED`, LD-031) |

## 4. Tách bạch khái niệm (không được đồng nhất)

Giữ chỗ ≠ booking ≠ đặt cọc ≠ hợp đồng ≠ doanh thu kế toán ≠ tiền thu (LD-002). Quy định pháp luật ≠ kiểm soát nội bộ ≠ lựa chọn kinh doanh (LD-010).
