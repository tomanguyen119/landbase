# Đại lý và hoa hồng

- **Đại lý & HĐ phân phối**: đăng ký đối tác đại lý (người khác kích hoạt), hợp đồng phân phối theo dự án có duyệt, **phân giỏ hàng** (căn / phân khu, độc quyền hay không),
  điều khoản hoa hồng chép từ hợp đồng đã ký, hồ sơ thuế người nhận, tài khoản **Cổng đại lý**.
- **Hoa hồng đại lý**: chính sách hoa hồng có phiên bản và duyệt, dòng hoa hồng tính theo giai đoạn, bảng kê theo kỳ (duyệt, ghi nhận hóa đơn, khấu trừ TNCN, ghi đã chi),
  sự kiện hạch toán cho trang **Hạch toán tự động**.

Hệ thống **không chuyển tiền** và **không tự ghi sổ**: kế toán chi tiền bên ngoài rồi ghi nhận số chứng từ; bút toán chỉ là nháp theo quy tắc định khoản.

## Ai sử dụng

| Việc | Quyền |
|---|---|
| Xem đối tác / đăng ký đối tác | `agy.partner.view` / `agy.partner.manage` |
| Kích hoạt / tạm ngưng / chấm dứt đối tác (không phải người đăng ký) | `agy.partner.activate` (trọng yếu) |
| Xem / lập, trình, hủy HĐ phân phối; ghi điều khoản hoa hồng | `agy.contract.view` / `agy.contract.manage` |
| Duyệt, tạm ngưng, tiếp tục, chấm dứt HĐ phân phối | `agy.contract.approve` (trọng yếu) |
| Phân giỏ / thu hồi phân giỏ | `agy.allocation.manage` |
| Xem chính sách, dòng, bảng kê hoa hồng | `agy.commission.view` |
| Lập chính sách, thử chính sách, trình duyệt | `agy.commission.policy.manage` |
| Duyệt / ngừng chính sách (không phải người lập) | `agy.commission.policy.approve` (trọng yếu) |
| Tính lại hoa hồng, lập / điều chỉnh / trình / hủy bảng kê | `agy.commission.statement.manage` |
| Duyệt bảng kê (không phải người lập / trình) | `agy.commission.statement.approve` (trọng yếu) |
| Ghi đã chi (kế toán thanh toán, không phải người lập / trình / duyệt) | `agy.commission.statement.markpaid` |

## Màn hình chính

| Màn hình | Đường dẫn |
|---|---|
| **Đại lý & HĐ phân phối** – **Đối tác đại lý**, **Hợp đồng phân phối** | Khách hàng & Giao dịch → **Đại lý & HĐ phân phối** (`/app/agency`) |
| Chi tiết **HĐ phân phối**: thông tin, điều khoản hoa hồng, **Phân giỏ hàng** | `/app/agency-contracts/{id}` |
| **Hoa hồng đại lý** – chính sách, dòng hoa hồng, bảng kê, thuế & hạch toán | Khách hàng & Giao dịch → **Hoa hồng đại lý** (`/app/agency-commission`) |

## Các thao tác chính

### Đăng ký và kích hoạt đối tác
1. Mở **Đại lý & HĐ phân phối**, bấm **Đăng ký đối tác**: nhập mã, tên, **Mã số thuế**, **Người đại diện**, **Điện thoại**, **Email**, **Địa chỉ**; bấm **Lưu**. Đối tác ở trạng thái nháp.
2. Bấm vào một đối tác trong danh sách (hoặc chọn dòng rồi nhấn Enter) để mở bảng bên phải: thẻ liên hệ (**Người đại diện**, **Điện thoại**, **Email**, **Địa chỉ**)
   và các thao tác. Người khác người đăng ký bấm **Kích hoạt** (xác thực lại). Mã số thuế không sửa được sau khi kích hoạt. Khi cần: **Tạm ngưng**, **Chấm dứt**
   (nhập lý do trong hộp thoại).
3. Trong bảng đối tác, bấm **Hồ sơ thuế**: chọn loại người nhận (doanh nghiệp / cá nhân / nhân viên), **MST**, **Mã nhân viên (HROnline)**, tệp **Giấy tờ tùy thân / đăng ký thuế**,
   **Cam kết TNCN (mẫu 08/CK-TNCN)**; với cá nhân tích **Tôi đã đọc cảnh báo pháp lý trên**. Bấm **Lưu nháp**.
4. Đối tác đang hoạt động: **Mở tài khoản cổng** cho đại lý (xem [Cổng đại lý](28-cong-dai-ly.md)).

### Lập hợp đồng phân phối và phân giỏ
1. Bấm **Lập HĐ phân phối**: chọn đối tác, **Dự án**, **Từ ngày**, **Đến ngày**, số giữ chỗ tối đa đồng thời, đính kèm **Bản HĐ đã ký**.
2. Trong chi tiết HĐ, ghi **Điều khoản hoa hồng (theo HĐ đã ký)**: **Cơ sở tính**, **Tỷ lệ (%)** hoặc **Số tiền cố định mỗi căn**, **Điều kiện chi trả**, **Điều khoản HĐ**.
   Không sửa được sau khi trình duyệt.
3. Trình duyệt; người duyệt xử lý trong **Hộp duyệt** (AGENCY_CONTRACT).
4. **Phân giỏ hàng**: chọn **Loại** (căn / phân khu), tìm và chọn **Căn** (theo mã căn, trong dự án của hợp đồng) hoặc **Phân khu**, tích **Độc quyền**, bấm **Phân giỏ**. Thu hồi: **Thu hồi** kèm lý do.

### Lập và duyệt chính sách hoa hồng
1. Mở **Hoa hồng đại lý**, bấm **Tạo chính sách**: **Mã**, **Tên chính sách**, **Hiệu lực từ / đến**, **Độ ưu tiên**, **Khi giao dịch bị hủy**.
2. **Phạm vi áp dụng**: **Dự án**, **Đại lý**, **Loại sản phẩm**, **Mã số HĐ phân phối** (để trống = tất cả).
3. **Cách tính**: **Cơ sở tính**, tỷ lệ / số tiền cố định, **Ghi đè theo dự án / loại sản phẩm**, bậc sản lượng (**Đo theo**, **Cách áp bậc**, **Thêm bậc**),
   thưởng (**Ngưỡng**, **Thưởng cố định (VND)**), **Trần mỗi giao dịch**, **Trần mỗi kỳ**, **Kỳ tính**, **Làm tròn**.
4. **Giai đoạn ghi nhận**: **Khi**, **Khách đã trả (%)**, **Tỷ lệ hoa hồng (%)**; tổng các giai đoạn bằng 100%.
5. **Thử chính sách** trên giao dịch mẫu hoặc giao dịch thật (chỉ xem). Bấm **Lưu nháp**, **Gửi duyệt** (AGENCY_COMMISSION_POLICY).
6. Đổi chính sách đang áp dụng: **Tạo phiên bản mới**; dừng: **Ngừng áp dụng**.

### Tính hoa hồng và lập bảng kê
1. Phần **Dòng hoa hồng**: lọc **Đại lý**, **Loại**, **Từ ngày / Đến ngày**; bấm **Tính lại** khi có giao dịch mới.
2. Phần **Bảng kê hoa hồng**: bấm **Lập bảng kê**, chọn đại lý và kỳ. Bảng kê gồm các dòng đủ điều kiện đến hết kỳ.
3. Mở bảng kê: xem **Tổng theo căn**, **Thêm điều chỉnh** (**Điều chỉnh (VND, âm để giảm)**, **Lý do điều chỉnh**); gửi duyệt (AGENCY_COMMISSION_STATEMENT).
   Đại lý phản hồi / khiếu nại trên cổng đại lý; bảng kê đang bị khiếu nại không duyệt được. Hủy: **Hủy bảng kê**.

### Ghi nhận hóa đơn, thuế TNCN và đã chi
1. Bảng kê đã duyệt, người nhận là doanh nghiệp: **Ghi nhận hóa đơn** (**Số hóa đơn**, **Ký hiệu**, **Ngày hóa đơn**, **Mã tra cứu**, **Tiền trước thuế**, **Thuế GTGT** đúng hóa đơn).
2. Người nhận cá nhân: thuế TNCN khấu trừ tính khi trình theo tham số đã duyệt, chốt theo ngày chi thực tế.
3. Người nhận là nhân viên: **Xuất HROnline (CSV)** để chi cùng kỳ lương.
4. Kế toán thanh toán (người khác) nhập **Ngày chi**, **Hình thức chi**, **Số chứng từ chi**, bấm **Ghi nhận đã chi**. Cảnh báo khi chi tiền mặt từ ngưỡng thanh toán không dùng tiền mặt.
5. Phần **Thuế & hạch toán hoa hồng**: **Cập nhật sự kiện hạch toán**, xem **Sổ khấu trừ thuế TNCN**, **Hoa hồng treo chờ phân bổ theo căn**, **Xuất CSV**.

## Phê duyệt và kiểm soát bốn mắt

| Hồ sơ | Quy trình / kiểm soát |
|---|---|
| Đối tác đại lý | Người kích hoạt khác người đăng ký |
| HĐ phân phối | AGENCY_CONTRACT; người duyệt khác người lập |
| Chính sách hoa hồng | AGENCY_COMMISSION_POLICY; người lập không tự duyệt |
| Bảng kê hoa hồng | AGENCY_COMMISSION_STATEMENT; người duyệt khác người lập và người gửi |
| Ghi đã chi | Người ghi khác người lập / trình / duyệt bảng kê |

## Lỗi thường gặp

| Mã lỗi | Thông báo trên màn hình | Cách xử lý |
|---|---|---|
| `AGY_COMMISSION_POLICY_EXISTS` | Mã chính sách hoa hồng đã tồn tại. | Dùng mã khác. |
| `AGY_COMMISSION_POLICY_IMMUTABLE` | Chính sách đã gửi duyệt hoặc đang áp dụng không sửa được… | **Tạo phiên bản mới**. |
| `AGY_COMMISSION_POLICY_CONFLICT` | Chính sách này đã có phiên bản nháp hoặc chờ duyệt. | Hoàn tất phiên bản đang dở. |
| `AGY_COMMISSION_POLICY_AMBIGUOUS` | Có chính sách khác cùng độ ưu tiên áp dụng trùng phạm vi và thời gian… | Đổi độ ưu tiên hoặc phạm vi. |
| `AGY_COMMISSION_NO_POLICY` | Không có chính sách hoa hồng áp dụng cho giao dịch. | Lập / duyệt chính sách phù hợp. |
| `AGY_COMMISSION_NOTHING_TO_STATE` | Không có dòng hoa hồng đủ điều kiện để lập bảng kê. | **Tính lại** hoặc chọn kỳ khác. |
| `AGY_COMMISSION_STATEMENT_EXISTS` | Đã có bảng kê của đại lý cho kỳ này. | Mở bảng kê có sẵn. |
| `AGY_COMMISSION_STATEMENT_NOT_DRAFT` | Bảng kê không còn ở trạng thái nháp. | Chỉ điều chỉnh khi nháp. |
| `AGY_COMMISSION_STATEMENT_DISPUTED` | Đại lý đang khiếu nại bảng kê, chưa duyệt được. | Giải quyết khiếu nại trước. |
| `AGY_COMMISSION_STATEMENT_CLOSED` | Bảng kê đã chi, không phản hồi được nữa. | – |
| `AGY_PAYEE_PROFILE_REQUIRED` | Khai báo hồ sơ thuế người nhận… trên đối tác trước. | Mở **Hồ sơ thuế** của đối tác. |
| `AGY_COMMISSION_INVOICE_REQUIRED` | Nhập hóa đơn GTGT của đại lý trước khi ghi đã chi. | **Ghi nhận hóa đơn**. |
| `AGY_COMMISSION_INVOICE_NOT_APPLICABLE` | Chỉ người nhận là doanh nghiệp xuất hóa đơn GTGT. | Bỏ qua bước hóa đơn. |
| `AGY_COMMISSION_PIT_NOT_COMPUTED` | Chưa tính thuế TNCN khấu trừ – trả lại bảng kê và trình lại. | Trả lại và trình lại. |
| `AGY_COMMISSION_EMPLOYEE_EXPORT_ONLY` | Hoa hồng nhân viên chi qua HROnline… | **Xuất HROnline (CSV)**. |
| `AGY_COMMISSION_EXPORT_NOT_APPLICABLE` | Chỉ xuất HROnline cho bảng kê của nhân viên. | – |
| `AGY_COMMISSION_COST_RULE_UNSUPPORTED` | Phương án ghi nhận chi phí hoa hồng chưa được hỗ trợ. | Sửa quy tắc `COMMISSION_COST_RECOGNITION`. |
| `SOD_VIOLATION` | Vi phạm nguyên tắc 4 mắt… | Người khác thực hiện. |
| `WF_SELF_APPROVAL` | Không được tự duyệt hồ sơ của mình. | Người khác duyệt. |

## Thiết lập cần làm trước

1. Quy tắc `AGY_COMMISSION_SETTINGS`, `AGY_COMMISSION_ACCOUNTING_SETTINGS`, `COMMISSION_VAT_EXPECTED_RATE`, `COMMISSION_PIT_WITHHOLD_RATE`,
   `COMMISSION_PIT_WITHHOLD_THRESHOLD`, `PAYMENT_NON_CASH_THRESHOLD`, `COMMISSION_COST_RECOGNITION` (kế toán trưởng duyệt). Khi chưa duyệt, màn hình báo **Chưa cấu hình thuế**.
2. Quy trình phê duyệt AGENCY_CONTRACT, AGENCY_COMMISSION_POLICY, AGENCY_COMMISSION_STATEMENT.
3. Quy tắc định khoản cho sự kiện hoa hồng ở **Hạch toán tự động** (xem [Kế toán](19-ke-toan.md)).

## Câu hỏi nghiệp vụ còn mở

- BQ-33, BQ-173 – công thức, bậc, điều kiện đủ hoa hồng.
- BQ-24, BQ-177, BQ-208 – ghi nhận chi phí và hạch toán hoa hồng, đổi căn, khấu trừ TNCN.
- BQ-123, BQ-124, BQ-125 – phân giỏ độc quyền, thu hồi phân giỏ, hợp đồng phân phối hết hạn.
- BQ-156 – đại lý tự giữ chỗ / đăng ký khách.
