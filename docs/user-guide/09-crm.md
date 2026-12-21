# CRM: lead và khách hàng

- **Khách tiềm năng (lead)**: ghi nhận, phân công, SLA liên hệ lần đầu, hoạt động chăm sóc, đánh dấu mất, chuyển thành khách hàng + cơ hội.
- **Khách hàng**: hồ sơ cá nhân / tổ chức, giấy tờ định danh và kênh liên hệ (được **mã hóa và che**), đồng ý xử lý dữ liệu cá nhân, thẻ, cơ hội bán hàng.
- **Nghi trùng**: các cặp lead / khách hàng nghi trùng để xử lý (không trùng, đánh dấu trùng, gộp thận trọng).

## Ai sử dụng

| Việc | Quyền |
|---|---|
| Xem khách hàng (bản che) | `crm.customer.view` |
| Tạo / sửa khách hàng, thêm giấy tờ / liên hệ | `crm.customer.create`, `crm.customer.update` |
| Xem đầy đủ SĐT / email / Zalo | `crm.customer.contact.view` (ghi nhật ký) |
| Xem đầy đủ số giấy tờ, ngày sinh, địa chỉ | `crm.customer.pii.view` (xác thực lại, ghi nhật ký, chỉ người dùng thật) |
| Xem / ghi nhận / rút đồng ý | `crm.consent.view`, `crm.consent.manage` |
| Xem / tạo / sửa lead | `crm.lead.view`, `crm.lead.create`, `crm.lead.update` |
| Phân công lead | `crm.lead.assign` |
| Chuyển lead thành khách hàng | `crm.lead.convert` |
| Mở lại lead đã mất | `crm.lead.reopen` |
| Xử lý cặp nghi trùng / gộp khách hàng | `crm.duplicate.resolve`, `crm.customer.merge` |
| Cơ hội (xem / quản lý / mở lại) | `crm.opportunity.view`, `.manage`, `.reopen` |
| Hoạt động chăm sóc | `crm.activity.view`, `crm.activity.manage` |

## Màn hình chính

| Màn hình | Đường dẫn |
|---|---|
| **Khách tiềm năng (lead)** – danh sách, chi tiết | Khách hàng & Giao dịch → **Khách tiềm năng (lead)** (`/app/leads`, `/app/leads/{id}`) |
| **Khách hàng** – danh sách, chi tiết | Khách hàng & Giao dịch → **Khách hàng** (`/app/customers`, `/app/customers/{id}`) |
| **Nghi trùng** | Khách hàng & Giao dịch → **Nghi trùng** (`/app/crm-duplicates`) |

## Các thao tác chính

### Thêm lead
1. Mở **Khách tiềm năng (lead)**, bấm **Thêm lead**: nhập họ tên, điện thoại, email, nguồn; chọn **Dự án quan tâm**, **Chiến dịch (gắn khi tạo, không đổi sau)**.
2. Nếu hệ thống báo "Lead đang mở có thể trùng", kiểm tra danh sách; nếu vẫn tạo, tích **Vẫn tạo (ghi nhận cặp nghi trùng để xử lý)**.
3. Bấm **Lưu**. Lead có **Hạn liên hệ đầu** theo SLA `CRM_LEAD_ASSIGNMENT`.

### Chăm sóc lead
1. Mở chi tiết lead, bấm **Nhận phụ trách**, hoặc **Chuyển cho người khác** để giao lead cho nhân viên khác (cần `crm.lead.assign`):
   gõ ít nhất 2 chữ tên / tên đăng nhập, chọn người trong danh sách (chỉ người dùng nội bộ đang hoạt động), bấm **Chuyển lead**.
   Hệ thống ghi nhật ký người chuyển, người nhận và thời điểm. Chỉ chuyển được lead đang mở.
2. **Ghi hoạt động**: chọn **Loại**, nhập **Nội dung**, **Kết quả**, tích **Đã hoàn thành**. Hoạt động hoàn thành đầu tiên chuyển lead sang "Đang liên hệ".
3. Đánh dấu không đạt / mất: **Đánh dấu mất**, chọn lý do (danh mục), **Lý do chi tiết**, **Ghi chú thêm**, **Xác nhận mất / thua**.
4. Mở lại lead đã mất: **Mở lại lead đã mất**, nhập **Lý do mở lại** (cần `crm.lead.reopen`).
5. Gắn **Thẻ** và nhập **Thông tin bổ sung** (trường tuỳ chỉnh) nếu có.

### Chuyển lead thành khách hàng
1. Trong chi tiết lead, bấm **Chuyển thành khách hàng**.
2. Chọn **Tạo khách hàng mới** (SĐT / email lấy từ lead) hoặc **Khách hàng có sẵn** (gõ tên vào ô **Khách hàng** rồi chọn trong danh sách); nhập **Giá trị dự kiến (VND)**.
3. Hệ thống tạo khách hàng và **Cơ hội bán hàng**.

### Thêm khách hàng
1. Mở **Khách hàng**, bấm **Thêm khách hàng**: **Họ tên**, **Điện thoại**, **Email**, **Mục đích đồng ý** (mã, cách nhau dấu phẩy, khớp quy tắc `CRM_CONSENT_PURPOSES`).
2. Nếu có "Khách hàng có thể trùng", kiểm tra trước khi lưu.
3. Chi tiết khách hàng mở đầu bằng thẻ liên hệ (ảnh chữ viết tắt, mã, trạng thái, điện thoại / email chính dạng che, **Thẻ khách hàng**), bên dưới là các thẻ
   **Hồ sơ**, **Quan hệ** và **Đồng ý dữ liệu cá nhân**. Trong thẻ **Hồ sơ**: **Thêm giấy tờ** (**Loại giấy tờ**, **Số giấy tờ**, ngày cấp, **Nơi cấp**),
   **Thêm liên hệ** (**Kênh**, **Giá trị**), **Ngừng dùng** liên hệ cũ.
4. **Mở tài khoản cổng** cho khách (xem [Cổng khách hàng](27-cong-khach-hang.md)).

### Xem dữ liệu cá nhân đầy đủ
1. Bấm biểu tượng xem cạnh giá trị bị che, nhập **Lý do xem (ghi nhật ký)**, bấm **Xem**.
2. Giá trị tự ẩn sau 60 giây; mỗi lần xem tính vào hạn mức 20 lần/giờ.

### Xem quan hệ của khách hàng
1. Trong chi tiết khách hàng, mở thẻ **Quan hệ**: **Giao dịch**, **Hợp đồng**, **Yêu cầu CSKH** đúng như các danh sách giao dịch, hợp đồng, chăm sóc khách hàng
   trả về cho khách này (tối đa 20 bản ghi mỗi nhóm), bấm số để mở bản ghi; bên dưới là **Cơ hội bán hàng**.
2. Nhóm bạn không có quyền xem hiển thị "Bạn không có quyền xem mục này." – hệ thống không hỏi dữ liệu đó. Hợp đồng được tìm theo từng giao dịch nên cần cả quyền xem giao dịch.
3. Màn hình không có sổ chủ sở hữu / người sử dụng đất: chức năng này chờ nâng cấp máy chủ (CR-UI-003).

### Ghi nhận / rút đồng ý xử lý dữ liệu cá nhân
1. Trong chi tiết khách hàng, thẻ **Đồng ý dữ liệu cá nhân** (phần **Đồng ý xử lý dữ liệu cá nhân**): chọn mục đích, **Hình thức ghi nhận**, bấm **Ghi nhận đồng ý**.
2. Khách rút: bấm **Rút đồng ý**, chọn **Kênh khách rút đồng ý**. Rút đồng ý không hoàn tác.

### Quản lý cơ hội
1. Phần **Cơ hội bán hàng** (thẻ **Quan hệ**): theo dõi **Giai đoạn**, **Giá trị dự kiến**, **Dự kiến chốt**.
2. **Đóng – thành công** chỉ được khi cơ hội đã có giao dịch đặt cọc; **Đóng – thất bại** cần lý do; **Mở lại** cần quyền mở lại.
3. (ADR-116) **Tạo cơ hội**: một khách có thể có nhiều cơ hội (mua thêm căn, dự án khác) – chọn **Dự án**, nhập **Giá trị dự kiến (VND)**. Giao dịch cũ của khách giữ nguyên.
4. **Chuyển giai đoạn**: Mới → Xác định nhu cầu → Đi xem dự án → Đàm phán (tiến hoặc lùi). Giai đoạn Giữ chỗ / Đặt cọc do giao dịch bán hàng tự cập nhật; khi giao dịch còn hiệu lực thì không chuyển tay được.
5. **Sản phẩm quan tâm**: danh sách căn khách đang cân nhắc trong cơ hội (không phải giữ chỗ – căn vẫn mở bán cho người khác).
6. Ghi hoạt động (gọi, gặp, **Đi xem dự án**) gắn với cơ hội: hoạt động lấy khách hàng của cơ hội, không gắn nhầm khách khác.

### Đổi người phụ trách khách hàng
1. Thẻ **Quan hệ** → **Người phụ trách khách hàng** → **Đổi người phụ trách** (quyền `crm.customer.reassign`).
2. Chọn **Nhân viên phụ trách**, có thể ghi **Đại lý (thay mặt)** và **Bảo vệ đến ngày**; nhập **Lý do** (bắt buộc). Thay đổi được ghi nhật ký trước / sau.
3. Khi khách đang được bảo vệ, người bán khác không giữ chỗ / tạo cơ hội cho khách được (`CRM_CUSTOMER_PROTECTED`). Giao dịch đã có giữ nguyên người bán và kênh bán.

### Xử lý nghi trùng
1. Mở **Nghi trùng**, lọc **Loại** (Lead / Khách hàng). Xem **Bản ghi 1**, **Bản ghi 2**, **Trùng theo**, **Điểm**.
2. Chọn **Không trùng**, **Đánh dấu lead mới hơn là trùng**, hoặc **Giữ #…** rồi trong hộp thoại **Gộp hồ sơ khách hàng** nhập **Lý do gộp** và bấm **Gộp**.
3. Chỉ gộp được khi hồ sơ bị gộp chưa có giao dịch, báo giá, giấy tờ hay tài khoản cổng.

## Phê duyệt và kiểm soát bốn mắt

- CRM không có quy trình duyệt. Kiểm soát bằng quyền: xem dữ liệu cá nhân đầy đủ cần lý do, xác thực lại và hạn mức; mọi lần xem ghi nhật ký.
- Gộp khách hàng chỉ người dùng thật, bản thận trọng (không chuyển dữ liệu).
- Hành động thiếu đồng ý bắt buộc (theo `CRM_CONSENT_PURPOSES`) bị chặn.

## Lỗi thường gặp

| Mã lỗi | Thông báo trên màn hình | Cách xử lý |
|---|---|---|
| `CRM_DUPLICATE_SUSPECTED` | Nghi trùng với khách hàng/lead đã có. | Kiểm tra danh sách nghi trùng; xử lý ở **Nghi trùng**. |
| `CRM_CUSTOMER_PROTECTED` | Khách hàng đang được bảo vệ cho người phụ trách khác. | Liên hệ người phụ trách hoặc trưởng nhóm để đổi người phụ trách. |
| `CRM_OPPORTUNITY_HAS_ACTIVE_DEAL` | Cơ hội đang có giao dịch giữ chỗ / đặt cọc hiệu lực… | Xử lý giao dịch trước (trả chỗ / hủy), rồi chuyển giai đoạn. |
| `CRM_INTEREST_EXISTS` | Sản phẩm đã có trong danh sách quan tâm của cơ hội. | Không cần thêm lại. |
| `CRM_CONSENT_REQUIRED` | Thiếu đồng ý xử lý dữ liệu cá nhân cho mục đích bắt buộc. | Ghi nhận đồng ý trước. |
| `CRM_PII_REVEAL_LIMIT` | Đã vượt hạn mức xem dữ liệu cá nhân trong giờ này. | Chờ sang giờ sau. |
| `CRM_CONTACT_EXISTS` | Khách hàng đã có kênh liên hệ này. | Không thêm lại. |
| `CRM_MERGE_NOT_ALLOWED` | Hồ sơ bị gộp đã có chứng từ, giấy tờ hoặc tài khoản cổng… | Giữ hồ sơ đó hoặc đánh dấu **Không trùng**. |
| `CRM_WON_REQUIRES_DEPOSIT` | Chỉ chốt thắng khi cơ hội đã có giao dịch đặt cọc. | Lập đặt cọc trước. |
| `CUSTOMER_NOT_AVAILABLE` | Khách hàng không còn hoạt động ở pháp nhân này. | Kiểm tra pháp nhân / trạng thái khách. |
| `NO_PHONE` | Khách hàng chưa có số điện thoại. | Thêm kênh liên hệ điện thoại. |
| `INVALID_TRANSITION` | Trạng thái hồ sơ không cho phép thao tác này. | Tải lại. |

Khi pháp nhân chưa có quy tắc đồng ý được duyệt, màn hình khách hàng báo "Pháp nhân của khách hàng chưa có quy tắc CRM_CONSENT_PURPOSES được phê duyệt".

## Thiết lập cần làm trước

1. Quy tắc `CRM_CONSENT_PURPOSES` (mục đích xử lý dữ liệu và đồng ý bắt buộc) và `CRM_LEAD_ASSIGNMENT` (SLA liên hệ đầu).
2. **Danh mục**: nguồn lead, loại hoạt động, kết quả hoạt động, lý do mất lead / thua cơ hội, thẻ khách hàng.
3. Trường tuỳ chỉnh cho khách hàng / lead nếu cần.

## Câu hỏi nghiệp vụ còn mở

- BQ-30 – chống trùng và "khách thuộc về ai" giữa sale nội bộ và đại lý.
- BQ-37 – dùng chung khách hàng giữa các pháp nhân.
- BQ-86 – danh sách mục đích xử lý dữ liệu và đồng ý bắt buộc.
- BQ-87 – trùng số giấy tờ với khách pháp nhân khác.
- BQ-88 – hạn mức xem dữ liệu cá nhân.
- BQ-89 – SLA liên hệ lead lần đầu: phút theo giờ lịch hay giờ làm việc.
- BQ-160 – gộp hồ sơ đã có giao dịch.
- BQ-180 – lý do lead không đạt; mở lại lead có bắt buộc lý do.
