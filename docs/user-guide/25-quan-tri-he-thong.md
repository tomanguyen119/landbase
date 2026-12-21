# Quản trị hệ thống

Dành cho quản trị viên doanh nghiệp (tenant): người dùng, vai trò và quyền, xác thực hai bước, quy tắc nghiệp vụ, quy trình phê duyệt, kết nối SMS / Zalo OA, khoá API đối tác,
danh mục đơn vị hành chính, rà soát tài khoản cổng. Pháp nhân và sơ đồ tổ chức: xem [Tổ chức & nhân sự](03-to-chuc-nhan-su.md);
danh mục, trường tuỳ chỉnh: [Danh mục](24-danh-muc-truong-tuy-chinh.md); công thức: [Công thức tính](22-cong-thuc.md); AI: [Trợ lý AI](26-tro-ly-ai.md).
Thứ tự thiết lập cho doanh nghiệp mới: [Thiết lập ban đầu](00-thiet-lap-ban-dau.md).

## Ai sử dụng

| Việc | Quyền |
|---|---|
| Xem / tạo, khóa người dùng, đặt lại mật khẩu và 2FA, gán pháp nhân | `core.user.view`, `core.user.manage` (trọng yếu, xác thực lại) |
| Xem / định nghĩa vai trò | `core.role.view`, `core.role.manage` (trọng yếu) |
| Gán vai trò kèm phạm vi | `core.roleassignment.manage` (trọng yếu) |
| Duyệt gán vai trò có quyền trọng yếu (người thứ hai) | `core.roleassignment.approve` |
| Xem / lập phiên bản quy tắc nghiệp vụ | `core.rule.view`, `core.rule.manage` |
| Duyệt / ngưng phiên bản quy tắc | `core.rule.approve` (trọng yếu, xác thực lại, chỉ người thật) |
| Xem / định nghĩa quy trình phê duyệt | `wf.definition.view`, `wf.definition.manage` (trọng yếu) |
| Chuyển nhiệm vụ duyệt bị kẹt sang người khác | `wf.instance.admin` |
| Kết nối SMS / Zalo OA, nhật ký gửi, gửi tin thử | `core.messaging.manage` |
| Tạo / thu hồi khoá API đối tác | `core.apiclient.manage` (trọng yếu) |
| Nhập danh mục đơn vị hành chính (chỉ đơn vị vận hành hệ thống) | `core.adminunit.import` |
| Xem **Nhật ký hoạt động** (chỉ xem) | `core.audit.view` (nhạy cảm) |

Quản trị doanh nghiệp (tenant admin) mặc nhiên có các quyền quản trị pháp nhân, người dùng, vai trò, gán và duyệt gán vai trò, xem nhật ký, xem quy tắc, chính sách bảo mật,
quy trình phê duyệt, khoá API, trường tuỳ chỉnh, danh mục, quản trị AI.

## Màn hình chính

| Màn hình | Đường dẫn |
|---|---|
| **Quản trị hệ thống** – trang tổng hợp mọi màn hình quản trị bạn có quyền, chia nhóm như phần Cài đặt; ô **Tìm cài đặt** gõ không dấu | `/app/admin` (liên kết **Quản trị hệ thống** phía trên tiêu đề mỗi trang quản trị) |
| **Trung tâm bảo mật** – xác thực hai lớp của bạn, tài khoản nội bộ bị khoá / chưa bật hai lớp / phải đổi mật khẩu / chưa đăng nhập, vai trò bắt buộc hai lớp, khoá API, hoạt động gần đây | **Quản trị hệ thống** → **Trung tâm bảo mật** (`/app/admin/security`) |
| **Người dùng** – danh sách, **Thêm người dùng nội bộ**, gán vai trò, **Rà soát tài khoản cổng** | Quản trị hệ thống → **Người dùng** (`/app/admin/users`) |
| **Vai trò & quyền** | Quản trị hệ thống → **Vai trò & quyền** (`/app/admin/roles`) |
| **Mô hình kinh doanh** – loại hình doanh nghiệp (chủ đầu tư, phân phối, sàn, môi giới, cho thuê, tập đoàn…), khuyến nghị phân hệ, bật / tắt phân hệ trên menu, loại hình theo pháp nhân, lịch sử thay đổi | Quản trị hệ thống → **Mô hình kinh doanh** (`/app/admin/business-model`) |
| **Quy tắc nghiệp vụ** – danh sách quy tắc, **Các phiên bản**, **Quy tắc bắt buộc chưa cấu hình**, **Quy tắc đã áp dụng cho chứng từ** | Quản trị hệ thống → **Quy tắc nghiệp vụ** (`/app/admin/rules`) |
| **Quy trình phê duyệt** | Quản trị hệ thống → **Quy trình phê duyệt** (`/app/admin/workflows`) |
| **SMS / Zalo OA** (Kết nối SMS / Zalo OA) | Quản trị hệ thống → **SMS / Zalo OA** (`/app/admin/messaging`) |
| **Khoá API đối tác** | Quản trị hệ thống → **Khoá API đối tác** (`/app/admin/api-keys`) |
| **Đơn vị hành chính** | Quản trị hệ thống → **Đơn vị hành chính** (`/app/admin/admin-units`) |
| **Nhật ký hoạt động** – ai làm gì, lúc nào, trên bản ghi nào; xem chi tiết trước / sau | Quản trị hệ thống → **Nhật ký hoạt động** (`/app/admin/audit-log`) |

## Các thao tác chính

### Kiểm tra nhanh tình trạng bảo mật
1. Mở **Quản trị hệ thống** → **Trung tâm bảo mật**.
2. Mỗi con số được đếm từ dữ liệu sẵn có (danh sách người dùng, vai trò, khoá API, nhật ký) và chỉ hiện khi bạn có quyền xem dữ liệu đó. Bấm một dòng để mở màn hình xử lý (ví dụ **Người dùng** để mở khoá, **Khoá API đối tác** để thu hồi khoá đã hết hạn).
3. Phần tài khoản chỉ tính người dùng nội bộ; tài khoản cổng được rà soát ở **Rà soát tài khoản cổng**.

### Thêm người dùng nội bộ
1. Mở **Người dùng**, bấm **Thêm người dùng nội bộ**: **Tên đăng nhập**, họ tên, email, **Mật khẩu ban đầu**, pháp nhân được làm việc; bấm **Lưu** (xác thực lại).
2. Gửi mật khẩu qua kênh an toàn; người dùng phải đổi mật khẩu ở lần đăng nhập đầu.

### Gán vai trò cho người dùng
1. Trên dòng người dùng, bấm **Gán vai trò**: chọn **Vai trò**, phạm vi (**Toàn doanh nghiệp** hoặc một pháp nhân), **Hiệu lực từ**; bấm **Lưu**.
2. Vai trò có quyền trọng yếu được gửi duyệt (quy trình ROLE_ASSIGNMENT) – quản trị viên thứ hai duyệt trong **Hộp duyệt**.

### Khóa, mở khóa, đặt lại mật khẩu, đặt lại 2FA
1. **Khóa** / **Mở khóa** tài khoản trên danh sách.
2. **Đặt lại mật khẩu**: nhập mật khẩu tạm; người dùng phải đổi khi đăng nhập, mọi phiên hiện tại kết thúc.
3. **Đặt lại 2FA** khi người dùng mất thiết bị xác thực: mọi phiên đăng nhập của họ kết thúc; họ đăng ký lại 2FA ở lần đăng nhập sau.

### Định nghĩa vai trò
1. Mở **Vai trò & quyền**, bấm **Thêm vai trò**: **Mã**, **Tên**, **Mô tả**, chọn **Quyền** (quyền trọng yếu có dấu ★), tích **Bắt buộc 2FA** nếu cần; bấm **Lưu**.
2. **Sửa**: mã không đổi; bỏ quyền có hiệu lực ngay; không thêm được quyền trọng yếu khi vai trò đang được gán – hãy tạo vai trò mới. Vai trò hệ thống không sửa được.

### Thiết lập mô hình kinh doanh
1. Mở **Mô hình kinh doanh**. Lần đầu trang mở thẻ **Thiết lập theo mô hình**: bước **1. Chọn loại hình doanh nghiệp** – tích mọi loại hình đang làm (tập đoàn tích cả **Tập đoàn bất động sản đa công ty, đa dự án** và các loại hình kinh doanh chính); chọn **Loại hình chính** nếu chọn nhiều.
2. Bước **2. Xem khuyến nghị**: bảng phân hệ ghi mức **Cần có** / **Nên có** / **Tùy chọn** / **Lõi**; phần **Gợi ý thiết lập tiếp** liệt kê vai trò mẫu (đã có / chưa tạo), loại chứng từ cần quy trình duyệt, mẫu dashboard, bộ dữ liệu báo cáo – bấm **Mở Vai trò**, **Mở Quy trình duyệt**… để tự tạo. Phần **Nghiệp vụ hệ thống chưa hỗ trợ** cho biết mô hình đã chọn còn thiếu gì (ví dụ hợp đồng thuê, hợp nhất báo cáo tài chính).
3. Bước **3. Xác nhận áp dụng**: chọn có **Tắt các phân hệ không được khuyến nghị** hay không, ghi **Lý do thay đổi**, bấm **Áp dụng khuyến nghị** (xác thực lại). Hệ thống chỉ bật / tắt phân hệ; không tạo vai trò, không cấp quyền.
4. Thẻ **Phân hệ**: gạt công tắc để bật / tắt từng phân hệ, ghi lý do. Phân hệ lõi (quản trị, phê duyệt, tài liệu) luôn bật. Tắt một phân hệ chỉ ẩn menu của nó; dữ liệu, quyền và báo cáo giữ nguyên.
5. Thẻ **Theo pháp nhân**: pháp nhân làm mô hình khác doanh nghiệp (công ty phân phối, công ty vận hành của tập đoàn) bấm **Sửa** để ghi loại hình riêng. Thẻ **Lịch sử thay đổi**: mỗi lần đổi là một phiên bản, có người đổi, thời điểm, trước / sau, lý do.

### Cấu hình quy tắc nghiệp vụ
1. Mở **Quy tắc nghiệp vụ**; xem trước bảng **Quy tắc bắt buộc chưa cấu hình** (các quy tắc thiếu sẽ gây lỗi RULE_NOT_CONFIGURED).
2. Chọn quy tắc, đọc **Cấu trúc giá trị (JSON Schema)**, **Phạm vi cho phép**. Bấm **Phiên bản mới (nháp)**: phạm vi, **Giá trị** (JSON), **Căn cứ (văn bản, quyết định)**, **Hiệu lực từ**, **Ghi chú thay đổi**; **Lưu nháp**.
3. Bấm **Gửi duyệt**; người thứ hai (có `core.rule.approve`) bấm **Duyệt** hoặc **Từ chối**. Phiên bản không dùng nữa: **Ngừng áp dụng**.
4. **Xem trước phiên bản áp dụng** cho một ngày / phạm vi; **Quy tắc đã áp dụng cho chứng từ**: nhập **Loại chứng từ**, **Mã số (ID)**, bấm **Tra cứu** để biết phiên bản nào đã dùng.

### Định nghĩa quy trình phê duyệt
1. Mở **Quy trình phê duyệt**, bấm **Định nghĩa quy trình mới**: **Loại chứng từ**, **Mã**, **Tên**, **Biến thể**, **Ưu tiên**, phạm vi.
2. **Thêm bước**: **Người duyệt** (theo vai trò, người cụ thể, quản trị tenant, trưởng phòng của người trình, quản lý trực tiếp của người trình), **Cách duyệt** (một người / tất cả), **SLA (giờ)**; **Lưu**.
3. Quy trình cũ không dùng: **Ngừng dùng**. Người trình không bao giờ được duyệt bước của chính mình.

### Kết nối SMS / Zalo OA
1. Đơn vị vận hành điền tham số nhà cung cấp vào kho bí mật / biến môi trường của máy chủ (không lưu trong mã nguồn) rồi khởi động lại API.
2. Mở **SMS / Zalo OA**, xem **Trạng thái kết nối**. Gửi thử: chọn **Kênh**, **Số điện thoại**, nội dung hoặc **Mã mẫu ZNS** và **Tham số mẫu**; bấm **Gửi thử**.
3. Xem **Nhật ký gửi (100 tin gần nhất)**.

### Tạo và thu hồi khoá API đối tác
1. Mở **Khoá API đối tác**, bấm **Tạo khoá API**: **Tên hệ thống đối tác**, pháp nhân, **Ngày hết hạn (tuỳ chọn)**.
2. Khoá **chỉ hiển thị một lần**: bấm **Sao chép khoá** và lưu ngay vào kho bí mật của hệ thống đối tác. Đối tác gửi khoá trong header X-Api-Key; lệnh POST vẫn cần Idempotency-Key.
3. Khoá mới chưa có quyền: bấm **Vai trò** trên dòng khoá để gán vai trò (vai trò trọng yếu chờ quản trị thứ hai duyệt; quyền duyệt / cần xác thực lại không bao giờ có hiệu lực với khoá).
4. Đổi khoá: tạo khoá mới, cập nhật hệ thống đối tác, rồi **Thu hồi** khoá cũ (hệ thống hỏi xác nhận trước khi thu hồi).

### Danh mục đơn vị hành chính
1. Mở **Đơn vị hành chính**: danh mục quốc gia 2 cấp (tỉnh – xã) theo Quyết định 19/2025/QĐ-TTg, có phiên bản theo ngày hiệu lực; chọn tỉnh / thành phố để xem xã / phường; **Xuất CSV**.
2. Chỉ đơn vị vận hành hệ thống được **Nhập danh mục**: tải tệp đầy đủ (CSV UTF-8 hoặc XLSX, cột Mã, Tên, Cấp, Mã tỉnh), nhập **Ngày hiệu lực**, **Văn bản căn cứ**, số tỉnh / xã dự kiến,
   bấm **Kiểm tra & xem trước**, xem thay đổi và lỗi, rồi **Xác nhận áp dụng** hoặc **Huỷ phiên nhập**.

### Rà soát tài khoản cổng
1. Ở **Người dùng**, phần **Rà soát tài khoản cổng**, chọn loại (khách hàng / đại lý / nhà cung cấp), bấm **Xem danh sách**.
2. Danh sách xếp tài khoản lâu không đăng nhập lên đầu, kèm **Người tạo**, **Số ngày chưa đăng nhập**. Khoá tài khoản không còn dùng ở bảng người dùng.

### Xem nhật ký hoạt động
1. Mở **Nhật ký hoạt động**. Mặc định hiện 30 ngày gần nhất, mới nhất lên đầu, 50 dòng một trang (**Trước** / **Sau** để chuyển trang).
2. Lọc theo **Từ ngày** / **Đến ngày** (tối đa 366 ngày), **Người thực hiện**, **Loại đối tượng** (gõ phần đầu, ví dụ `crm.` cho mọi bảng CRM,
   `core.LegalEntity` cho pháp nhân), **Mã bản ghi**, **Thao tác** (ví dụ `UPDATE`, `CREATE`, `UPDATE_TAX_CODE`); bấm **Lọc**.
3. Bấm **Chi tiết** (hoặc bấm vào dòng, Enter khi dòng đang chọn) để xem bảng **Trường** – **Trước** – **Sau** (chỉ các trường đã đổi).
4. Nhật ký chỉ xem, không sửa hay xoá được. Số điện thoại, email, giấy tờ tuỳ thân, ngày sinh, số tài khoản, mật khẩu / khoá và mọi giá trị đã
   mã hoá luôn hiện dạng che. Bạn chỉ thấy nhật ký của pháp nhân đang chọn ở ô **Không gian làm việc** (hoặc mọi pháp nhân của mình khi chọn
   **Toàn tập đoàn**) và nhật ký chung của doanh nghiệp (vai trò, người dùng…); quản trị không thuộc pháp nhân nào chỉ thấy nhật ký chung.

## Phê duyệt và kiểm soát bốn mắt

| Việc | Kiểm soát |
|---|---|
| Gán vai trò có quyền trọng yếu | Quy trình ROLE_ASSIGNMENT; quản trị viên thứ hai duyệt |
| Phiên bản quy tắc nghiệp vụ | Quy trình BUSINESS_RULE; người duyệt khác người lập; xác thực lại |
| Vai trò đang được gán | Không thêm quyền trọng yếu (tránh vượt bước duyệt gán vai trò) |
| Khoá API | Không bao giờ được duyệt / phê duyệt; vai trò trọng yếu cần duyệt |
| Danh mục đơn vị hành chính | Xem trước, kiểm tra số lượng trước khi áp dụng; chỉ đơn vị vận hành |
| Mô hình kinh doanh | Quyền `core.bizconfig.manage` (trọng yếu, xác thực lại, chỉ người); bắt buộc lý do; mỗi lần đổi một phiên bản trong lịch sử chỉ ghi thêm; không cấp quyền, không tạo vai trò. Không cần người thứ hai vì chỉ ẩn / hiện menu |
| Nhật ký hoạt động | Chỉ ghi thêm (cơ sở dữ liệu chặn sửa / xoá); màn hình chỉ xem, dữ liệu cá nhân được che |

## Lỗi thường gặp

| Mã lỗi | Thông báo trên màn hình | Cách xử lý |
|---|---|---|
| `ROLE_CRITICAL_ADD_WITH_HOLDERS` | Vai trò đang được gán: không thêm quyền trọng yếu… | Tạo vai trò mới. |
| `ROLE_SYSTEM_READONLY` | Không sửa vai trò hệ thống. | Tạo vai trò riêng. |
| `MFA_REQUIRED_BY_ROLE` | Vai trò của bạn bắt buộc xác thực hai bước; không thể tắt. | – |
| `MFA_ENROLLMENT_REQUIRED` | Vai trò của bạn bắt buộc xác thực hai bước… | Người dùng bật 2FA. |
| `API_CLIENT_ALREADY_REVOKED` | Khoá API đã bị thu hồi. | Tạo khoá mới. |
| `RULE_NOT_CONFIGURED` | Chưa cấu hình quy tắc nghiệp vụ cần thiết. | Xem **Quy tắc bắt buộc chưa cấu hình**. |
| `SELF_APPROVAL_FORBIDDEN` | Người lập không được tự duyệt (nguyên tắc bốn mắt). | Người khác duyệt. |
| `WF_NO_APPROVER` | Không có người duyệt hợp lệ cho bước này… | Sửa bước quy trình / gán quyền duyệt trên pháp nhân. |
| `WF_REASSIGN_TO_SELF` | Quản trị viên không tự nhận nhiệm vụ duyệt. | Chuyển cho người khác. |
| `ADMIN_UNIT_IMPORT_OPERATOR_ONLY` | Danh mục đơn vị hành chính dùng chung – chỉ đơn vị vận hành hệ thống được nhập… | Liên hệ đơn vị vận hành. |
| `ADMIN_UNIT_IMPORT_HAS_ERRORS` | Tệp nhập còn lỗi – sửa tệp và tải lại trước khi xác nhận. | Sửa các dòng lỗi. |
| `ADMIN_UNIT_EFFECTIVE_DATE_NOT_AFTER` | Ngày hiệu lực phải sau ngày hiệu lực của phiên bản danh mục hiện hành. | Đổi ngày. |
| `ADMIN_UNIT_IMPORT_STALE` | Danh mục đã có phiên bản mới hơn sau khi xem trước… | Tải tệp lại. |
| `BIZCONFIG_VERSION_CONFLICT` | Cấu hình vừa được người khác thay đổi… | Tải lại trang rồi thao tác lại. |
| `BIZCONFIG_CORE_MODULE` | Phân hệ lõi không tắt được. | – |
| `BIZCONFIG_MODULE_REQUIRED_BY` | Phân hệ đang là điều kiện của phân hệ khác đang bật… | Tắt các phân hệ phụ thuộc trước. |
| `BIZCONFIG_MODULE_DEPENDENCY_DISABLED` | Phải bật trước các phân hệ mà phân hệ này cần. | Bật phân hệ được nêu trước. |
| `CONCURRENCY_CONFLICT` | Dữ liệu vừa được người khác cập nhật… | Tải lại và thử lại. |

## Thiết lập cần làm trước

Xem thứ tự đầy đủ trong [Thiết lập ban đầu](00-thiet-lap-ban-dau.md). Tối thiểu: pháp nhân → vai trò → người dùng và gán vai trò → quy trình phê duyệt → quy tắc nghiệp vụ bắt buộc.

## Câu hỏi nghiệp vụ còn mở

- BQ-158 – xác thực hai bước bắt buộc cho nhóm người dùng nào.
- BQ-41 – kênh liên lạc khách hàng.
- BQ-203, BQ-204 – danh mục đơn vị hành chính dùng chung và các thay đổi 2026.
- BQ-168 – giới hạn IP nguồn, thời hạn tối đa của khoá API đối tác.
