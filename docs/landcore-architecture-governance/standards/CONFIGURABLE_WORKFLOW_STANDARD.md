# CHUẨN CẤU HÌNH NGHIỆP VỤ VÀ WORKFLOW (Lớp 2 + Lớp 3)

> Phiên bản 1.0 · 21/12/2026 · Agent 11 · Trạng thái: **Approved**. Chi tiết kiến trúc Business Rule Engine: LD-060 (`decisions/CONFIGURATION_DECISIONS.md`).

## 1. Ba lớp

| Lớp | Nội dung | Cơ chế trong LandCore | Ai đổi |
|---|---|---|---|
| 1 Core | `LANDCORE_CORE_RULES.md` | Mã + trigger + quyền CSDL | Chỉ qua quyết định Agent 11 + chủ hệ thống, phát hành phiên bản phần mềm |
| 2 Configurable | Tham số, chính sách, workflow, công thức, danh mục điều kiện | **Quy tắc nghiệp vụ** `core.BusinessRule*` (có schema JSON, phạm vi, ngày hiệu lực, phiên bản, duyệt); **Workflow** `wf.WorkflowDefinition` (bước, ngưỡng tiền, phiên bản); **Công thức** `core.Formula*` (biểu thức IF / AND / OR, mô phỏng, phiên bản, ảnh chụp kết quả); **Cấu hình mô hình kinh doanh** `core.BusinessProfile` | Quản trị nghiệp vụ của tenant, có duyệt |
| 3 Extension | Trường tùy chỉnh, biểu mẫu in, báo cáo, dashboard, API đối tác, tự động hóa | `core.CustomField*` (ADR-079), mẫu chứng từ, Report Studio, dashboard động, API key đối tác, automation (ADR-081) | Quản trị tenant |

## 2. Yêu cầu bắt buộc với mọi cấu hình Lớp 2

1. **Phiên bản**: không sửa phiên bản đã duyệt; thay đổi = phiên bản mới.
2. **Ngày hiệu lực** (`EffectiveFrom` / `EffectiveTo`), không chồng lấn trong cùng phạm vi (resolver từ chối đoán).
3. **Phạm vi**: tenant → pháp nhân → loại giao dịch → loại sản phẩm → dự án (cụ thể hơn thắng, trọng số 1 / 2 / 4 / 8).
4. **Người tạo, người duyệt khác người tạo, lịch sử** (workflow BUSINESS_RULE).
5. **Kiểm tra trước khi kích hoạt**: schema JSON; công thức phải parse + mô phỏng được; workflow phải có ít nhất một bước, người duyệt hợp lệ, không vòng.
6. **Không hồi tố**: giao dịch đã phát sinh giữ giá trị đã chụp (LD-061). Áp dụng lại cho giao dịch cũ chỉ bằng thao tác nghiệp vụ có chứng từ (phụ lục HĐ, tính lại báo giá nháp).
7. **Chưa cấu hình ⇒ không làm** (fail-closed) với nghiệp vụ có tiền hoặc pháp lý (ví dụ chưa có chính sách cọc thì không lập cọc). Với nghiệp vụ
   không rủi ro được có mặc định hợp lý, ghi trong catalogue.
8. **Không vượt Lớp 1**: giá trị cấu hình bị chặn bởi trần pháp luật / quy tắc lõi (LD-009).

## 3. Chuẩn workflow phê duyệt

- Một loại chứng từ có thể có nhiều định nghĩa: theo pháp nhân, biến thể, khoảng tiền, ưu tiên. Chọn định nghĩa khi **trình**; instance gắn với
  định nghĩa đó đến khi kết thúc (đổi workflow không ảnh hưởng hồ sơ đang chạy).
- Bước tuần tự; trong bước: một người / tất cả; người duyệt theo vai trò, người cụ thể, trưởng phòng, quản lý trực tiếp; ngưỡng tiền theo bước; SLA;
  ủy quyền có thời hạn.
- Workflow chỉ **gác cổng** chuyển trạng thái của chứng từ; không được tự tạo chứng từ khác (tránh vòng lặp). Tự động hóa (ADR-081) chỉ gửi thông báo /
  tạo việc, không chuyển trạng thái tài chính.
- Bỏ một bước duyệt đã có trên chứng từ có tiền / pháp lý cần phê duyệt của quản trị cấp cao (cấu hình Critical).

## 4. Chuẩn trạng thái

Mỗi đối tượng nghiệp vụ quan trọng có: danh mục trạng thái (cố định trong mã – thêm trạng thái là thay đổi phần mềm), danh sách chuyển hợp lệ (có thể
là quy tắc có phiên bản, ví dụ `PRJ_STATUS_TRANSITIONS`), điều kiện chuyển (guard), quyền, lịch sử. Doanh nghiệp được **thu hẹp** danh sách chuyển,
không được thêm chuyển vượt guard lõi.
