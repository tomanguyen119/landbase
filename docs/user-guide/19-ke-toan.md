# Kế toán: tài khoản, kỳ, bút toán, hạch toán tự động, cân đối thử

Sổ cái theo từng pháp nhân. Hệ thống tài khoản do kế toán pháp nhân **tự khai báo** theo chế độ kế toán đang áp dụng (hệ thống không tạo sẵn).
Bút toán (thủ công hoặc tự động từ chứng từ) đi theo: **Nháp → Trình ghi sổ → người thứ hai Ghi sổ**. Bút toán đã ghi sổ không sửa – sai thì **lập bút toán đảo**.
Hạch toán tự động chỉ lập **bút toán nháp** theo quy tắc định khoản kế toán khai báo; chưa có quy tắc thì chứng từ không được lập bút toán.

## Ai sử dụng

| Việc | Quyền |
|---|---|
| Xem hệ thống tài khoản | `gl.account.view` |
| Khai báo / sửa tài khoản | `gl.account.manage` (nhạy cảm) |
| Mở kỳ kế toán | `gl.period.manage` |
| Khóa kỳ kế toán (chưa mở lại được) | `gl.period.lock` (trọng yếu, xác thực lại) |
| Xem bút toán, sổ, bảng cân đối thử | `gl.journal.view` |
| Lập, sửa, trình, hủy bút toán nháp; lập bút toán đảo | `gl.journal.create` |
| Ghi sổ / trả lại bút toán do người khác lập | `gl.journal.post` (trọng yếu, xác thực lại) |
| Khai báo / ngưng quy tắc định khoản tự động | `gl.postingrule.manage` (trọng yếu, xác thực lại) |

## Màn hình chính

| Màn hình | Đường dẫn |
|---|---|
| **Bút toán** – danh sách, lọc trạng thái, **Lập bút toán thủ công** | Tài chính & Kế toán → **Bút toán** (`/app/gl/entries`) |
| Chi tiết bút toán: dòng Nợ / Có, **Trình ghi sổ**, **Ghi sổ**, **Trả lại**, **Hủy**, **Lập bút toán đảo** | `/app/gl/entries/{id}` |
| **Cân đối thử** (Bảng cân đối thử – chỉ bút toán đã ghi sổ) | Tài chính & Kế toán → **Cân đối thử** (`/app/gl/trial-balance`) |
| **Hạch toán tự động** – **Quy tắc định khoản**, **Lập bút toán nháp cho kỳ** | Tài chính & Kế toán → **Hạch toán tự động** (`/app/gl/auto-posting`) |
| **Tài khoản & kỳ kế toán** | Tài chính & Kế toán → **Tài khoản & kỳ kế toán** (`/app/gl/accounts`) |

## Các thao tác chính

### Khai báo hệ thống tài khoản
1. Mở **Tài khoản & kỳ kế toán**, phần **Tài khoản**, bấm **Thêm tài khoản**.
2. Nhập **Số hiệu**, **Tên tài khoản**, **Loại** (Tài sản, Nợ phải trả, Vốn chủ sở hữu, Doanh thu / thu nhập, Chi phí, Ngoài bảng), **Số dư thông thường**, **Tài khoản cấp trên**,
   tích **Tài khoản chi tiết (nhận bút toán)** và **Bắt buộc ghi dự án** nếu cần; bấm **Thêm**.
3. Tài khoản đã có bút toán thì không đổi loại, số dư thông thường hoặc tính chất chi tiết.

### Mở và khóa kỳ kế toán
1. Phần **Kỳ kế toán**: chọn **Kỳ**, bấm **Mở kỳ**. Bút toán chỉ ghi vào kỳ đang mở chứa ngày bút toán.
2. Cuối kỳ: ghi sổ hoặc trả lại hết bút toán chờ, bấm **Khóa kỳ** (xác thực lại). Kỳ đã khóa chưa mở lại được.

### Lập bút toán thủ công
1. Mở **Bút toán**, bấm **Lập bút toán thủ công**: ngày, diễn giải, **Thêm dòng** (tài khoản chi tiết, Nợ hoặc Có, **Ghi chú dòng**, dự án nếu tài khoản bắt buộc).
2. Khi hiện **Cân đối** (tổng Nợ = tổng Có), bấm **Lưu nháp**, rồi **Trình ghi sổ**.

### Ghi sổ, trả lại, đảo bút toán
1. Người thứ hai (không phải người lập / trình) mở bút toán **Chờ ghi sổ**, kiểm tra, bấm **Ghi sổ** (xác thực lại) hoặc **Trả lại** kèm lý do.
2. Bút toán đã ghi sổ sai: bấm **Lập bút toán đảo**, nhập ngày của bút toán đảo; bút toán đảo cũng phải trình và ghi sổ.

### Khai báo quy tắc định khoản tự động
1. Mở **Hạch toán tự động**, bấm **Thêm quy tắc**: **Chứng từ nguồn** (Phiếu thu, Phiếu nhận hàng, Khấu hao, Hoa hồng – bảng kê duyệt / đã chi / phân bổ chi phí / thu hồi),
   **Biến thể** (ví dụ CASH, BANK_TRANSFER; để trống = mọi kênh), **TK Nợ**, **TK Có**, **Diễn giải**; bấm **Lưu quy tắc** (xác thực lại).
2. Quy tắc không sửa: bấm **Ngưng** rồi khai báo lại. Bút toán nháp đã lập giữ tài khoản cũ.
3. Nếu quy tắc **Phiếu thu** ghi Có (hoặc **Hoàn tiền khách hàng** ghi Nợ) một tài khoản loại Doanh thu, màn hình cảnh báo: tiền cọc và tiền thu theo tiến độ sẽ thành doanh thu.
   Chỉ lưu được khi đánh dấu **Kế toán trưởng xác nhận cách hạch toán này** – xác nhận được ghi vào nhật ký.

### Lập bút toán tự động cho kỳ
1. Ở **Lập bút toán nháp cho kỳ**, chọn kỳ, bấm **Lập bút toán tự động**.
2. Kết quả: số bút toán nháp đã lập, số chứng từ đã có bút toán, và danh sách chứng từ **chưa có quy tắc – chưa lập**. Bổ sung quy tắc rồi lập lại.
3. Bấm **Xem và điều chỉnh bút toán nháp**, điều chỉnh nếu cần, trình và ghi sổ như bút toán thủ công.

### Xem bảng cân đối thử
1. Mở **Cân đối thử**, chọn **Từ ngày**, **Đến ngày**. Bảng hiện **Đầu kỳ**, **Phát sinh**, **Cuối kỳ** theo tài khoản.
2. Nếu hiện "Không cân đối – báo kế toán trưởng kiểm tra" thì dừng ghi sổ và rà soát.

## Phê duyệt và kiểm soát bốn mắt

| Việc | Kiểm soát |
|---|---|
| Ghi sổ bút toán | Người ghi sổ khác người lập / trình; xác thực lại; cơ sở dữ liệu kiểm tra lại (kỳ mở, cân đối, tài khoản chi tiết) |
| Khóa kỳ | Xác thực lại; không còn bút toán chờ ghi sổ |
| Quy tắc định khoản | Quyền trọng yếu, xác thực lại; không sửa, chỉ ngưng và khai báo lại |

## Lỗi thường gặp

| Mã lỗi | Thông báo trên màn hình | Cách xử lý |
|---|---|---|
| `INVALID_TRANSITION` | Trạng thái hồ sơ không cho phép thao tác này. | Tải lại. |
| `LEGAL_ENTITY_FORBIDDEN` | Pháp nhân không thuộc ngữ cảnh làm việc. | Chọn đúng pháp nhân. |
| `GL_RULE_CUSTOMER_MONEY_AS_REVENUE` | Quy tắc định khoản sẽ ghi tiền khách hàng thành doanh thu – cần Kế toán trưởng xác nhận. | Chọn tài khoản người mua trả tiền trước / phải thu, hoặc để kế toán trưởng xác nhận. |

Các lỗi kế toán (GL_…) chưa có bản dịch riêng, màn hình hiện thông báo máy chủ:

| Mã (máy chủ) | Thông báo | Cách xử lý |
|---|---|---|
| GL_SELF_POST | Người lập / trình bút toán không được tự ghi sổ (cần người thứ hai). | Người khác ghi sổ. |
| GL_ENTRY_UNBALANCED | Tổng Nợ (…) phải bằng tổng Có (…) và lớn hơn 0. | Sửa dòng cho cân đối. |
| GL_PERIOD_CLOSED | Không có kỳ kế toán đang mở chứa ngày … / Kỳ kế toán đã khóa. | Mở kỳ hoặc đổi ngày bút toán. |
| GL_PERIOD_PENDING | Còn … bút toán chờ ghi sổ trong kỳ – ghi sổ hoặc trả lại trước khi khóa. | Xử lý hết bút toán chờ. |
| GL_RULE_EXISTS | Đã có quy tắc đang dùng cho loại chứng từ / biến thể này – ngưng quy tắc cũ trước. | Ngưng quy tắc cũ. |
| GL_ACCOUNT_USED | Tài khoản đã có bút toán – không đổi loại, số dư thông thường hoặc tính chất chi tiết. | Mở tài khoản mới. |
| GL_REVERSE_NOT_POSTED | Chỉ đảo bút toán đã ghi sổ. | Hủy bút toán nháp thay vì đảo. |

## Thiết lập cần làm trước

1. Hệ thống tài khoản của từng pháp nhân và kỳ kế toán đang mở.
2. Quy tắc định khoản cho từng loại chứng từ nguồn / biến thể (phiếu thu theo kênh, nhận hàng, khấu hao, hoa hồng).
3. Quy tắc `AGY_COMMISSION_ACCOUNTING_SETTINGS` và `COMMISSION_COST_RECOGNITION` nếu hạch toán hoa hồng.
4. Phân quyền tách người lập và người ghi sổ.

## Câu hỏi nghiệp vụ còn mở

- BQ-135 – chế độ kế toán áp dụng cho từng pháp nhân.
- BQ-136 – quy tắc hạch toán tự động từ nghiệp vụ.
- BQ-137 – năm tài chính, mở lại kỳ đã khóa.
- BQ-26, BQ-27 – trích trước giá vốn; hạch toán tiền khách trả trước bàn giao.
- BQ-207 – tài khoản hạch toán lãi chậm trả và phạt.
