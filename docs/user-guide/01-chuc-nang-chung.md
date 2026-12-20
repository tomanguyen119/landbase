# Chức năng dùng chung: đăng nhập, hộp duyệt, ủy quyền, tài liệu, thông báo

Các chức năng trong hướng dẫn này dùng ở mọi phân hệ: đăng nhập và bảo mật tài khoản, chọn pháp nhân làm việc, **Hộp duyệt**,
**Ủy quyền duyệt**, **Tài liệu** (thư viện tài liệu), chuông **Thông báo**, ô tìm chức năng trên menu, **Tìm nhanh** (Ctrl/⌘ + K) và nút **Hướng dẫn**,
cùng bố cục chung của ứng dụng nội bộ (menu bên trái, thanh đầu trang, đường dẫn trang, thanh điều hướng dưới cùng trên điện thoại).

## Ai sử dụng

| Chức năng | Ai dùng | Quyền cần có |
|---|---|---|
| Đăng nhập, đổi mật khẩu, **Bảo mật tài khoản** (xác thực hai bước) | Mọi người dùng (nội bộ, khách hàng, đại lý, nhà cung cấp) | Không cần quyền riêng |
| **Hộp duyệt** | Người được giao bước duyệt trong quy trình phê duyệt | Quyền duyệt của loại chứng từ (ví dụ `ctr.contract.approve`) |
| Xem tiến trình duyệt của chứng từ không tham gia | Kiểm soát, quản lý | `wf.instance.view` |
| **Chuyển người duyệt** khi luồng duyệt bị kẹt | Quản trị doanh nghiệp | `wf.instance.admin` (trọng yếu, xác thực lại) |
| **Ủy quyền duyệt** của chính mình | Mọi người có quyền duyệt | Không cần quyền riêng |
| Quản lý ủy quyền của người khác ("Xem của mọi người") | Quản trị | `wf.delegation.manage` |
| **Thư viện tài liệu** | Mọi phòng ban | `doc.document.view`; tải lên `doc.document.upload`; tài liệu mật `doc.document.confidential.view` |
| **Chia sẻ ra ngoài** (link tải có hạn) | Người được giao gửi tài liệu cho bên ngoài | `doc.document.share` (xác thực lại, chỉ người dùng thật) |

Quyền trên menu chỉ để ẩn / hiện mục; máy chủ kiểm tra quyền ở mọi thao tác.

## Màn hình chính

| Màn hình | Đường dẫn trên menu | Ghi chú |
|---|---|---|
| Đăng nhập | `/auth/login` | Nhập **Mã doanh nghiệp**, **Tên đăng nhập**, **Mật khẩu**; thêm **Mã xác thực** nếu đã bật hai bước. Trên máy tính, bên trái là phần giới thiệu LandCore – Land & Real Estate Intelligence Platform |
| Quên mật khẩu / Đặt mật khẩu mới | Liên kết **Quên mật khẩu?** ở màn hình đăng nhập | Liên kết gửi qua email, dùng một lần, hết hạn sau 30 phút |
| Bảo mật tài khoản | Biểu tượng tài khoản (góc phải thanh đầu trang) → **Bảo mật tài khoản** (`/app/security`) | Bật / tắt xác thực hai bước, mã khôi phục, nhận thông báo qua email |
| Chọn pháp nhân | Ô **Không gian làm việc** đầu menu bên trái (khi menu thu gọn: trên thanh đầu trang; trên điện thoại: trong **Menu**) | **Mặc định**, một pháp nhân, hoặc **Toàn tập đoàn** (cần `core.legalentity.group_view`) |
| Hộp duyệt | Tổng quan → **Hộp duyệt** (`/app/approvals`) | Hai thẻ **Cần tôi duyệt** và **Đã xử lý**; bấm một hồ sơ để mở ngăn chi tiết bên phải |
| Ủy quyền duyệt | Tổng quan → **Ủy quyền duyệt** (`/app/delegations`) | |
| Thư viện tài liệu | Tài liệu & Báo cáo → **Tài liệu** (`/app/documents`) | |
| Thông báo | Chuông trên thanh đầu trang (điện thoại: thẻ **Thông báo** ở thanh dưới cùng) | **Đánh dấu đã đọc hết** |
| Trang **Thông báo** (toàn bộ lịch sử) | `/app/notifications` | Lọc **Tất cả** / **Chưa đọc**, nhóm theo ngày (**Hôm nay**, **Hôm qua**…), **Xem thêm** tới 200 thông báo gần nhất |
| Tìm chức năng | Ô **Tìm chức năng…** đầu menu | Gõ không dấu cũng được |
| Tìm nhanh | Ô **Tìm chức năng, thao tác…** trên thanh đầu trang, hoặc phím **Ctrl + K** (máy Mac: **⌘ + K**) | Mở chức năng bạn có quyền và các **Thao tác nhanh** |
| Thu gọn / mở rộng menu | Nút **Thu gọn menu** cuối menu bên trái | Máy tính bảng mặc định thu gọn; lựa chọn được nhớ trên trình duyệt |
| Tài khoản của tôi | Biểu tượng tài khoản ở góc phải thanh đầu trang | **Bảo mật tài khoản**, **Đổi mật khẩu**, **Đăng xuất** |
| Hướng dẫn | Nút **Hướng dẫn** trên thanh đầu trang | Mở hướng dẫn của màn hình đang xem ở thẻ mới |

## Các thao tác chính

### Di chuyển trong ứng dụng: menu, tìm nhanh, đường dẫn trang
1. **Menu bên trái** chia theo nhóm: Tổng quan, Đất đai & Quỹ đất, Pháp lý, Dự án & Sản phẩm, Khách hàng & Giao dịch, Hợp đồng & Công nợ,
   Bàn giao & CSKH, Tài liệu & Báo cáo, AI Intelligence, Thi công & Mua sắm, Tài chính & Kế toán, Quản trị hệ thống. Bấm tên nhóm để mở / đóng;
   nhóm của màn hình đang xem luôn mở. Bạn chỉ thấy mục mình có quyền.
2. Bấm **Thu gọn menu** để chỉ còn cột biểu tượng; rê chuột (hoặc dùng phím Tab) lên biểu tượng để xem tên nhóm, bấm để mở danh sách mục của nhóm.
   **Mở rộng menu** để trở lại. Lựa chọn được nhớ trên trình duyệt này.
3. Bấm ô **Tìm chức năng, thao tác…** trên thanh đầu trang hoặc nhấn **Ctrl + K** (Mac: **⌘ + K**), gõ tên (không dấu cũng được), dùng **↑ / ↓**
   rồi **Enter** để mở; **Esc** để đóng. Phần **Thao tác nhanh** gồm: mở **Trợ lý AI** (nếu có quyền), mở hướng dẫn của màn hình này,
   **Bảo mật tài khoản**, **Đổi mật khẩu**, đổi giao diện sáng / tối, thu gọn menu, **Đăng xuất**.
4. Dòng **đường dẫn trang** phía trên nội dung (ví dụ *Khách hàng & Giao dịch › Khách hàng › Chi tiết*) cho biết bạn đang ở đâu; bấm tên mục để quay về danh sách.
5. Trên điện thoại, thanh dưới cùng có **Tổng quan**, **Bản đồ** (khi hệ thống đã có bản đồ và bạn có quyền), **Phê duyệt**, **Thông báo** và **Menu** (mở toàn bộ chức năng).

### Chọn dự án, khách hàng, giao dịch, hợp đồng, người dùng… trong biểu mẫu
1. Các ô chọn đối tượng là ô tìm kiếm: gõ mã, số hoặc tên (một phần cũng được), danh sách gợi ý hiện **mã – tên** sau khi ngừng gõ.
2. Chọn bằng chuột, hoặc dùng phím **↑ / ↓** rồi **Enter**; **Esc** đóng danh sách; nút **×** bỏ chọn.
3. Danh sách chỉ gồm đối tượng bạn được xem (theo quyền, dự án, pháp nhân). Nếu bạn không có quyền tra cứu danh sách đó, ô chuyển thành ô nhập mã số (ID) như trước.
4. Ô **Mã chi phí** gợi ý mã đã khai trong ngân sách và vẫn cho dùng mã mới (**Dùng mã "…"**).

### Đăng nhập lần đầu và đổi mật khẩu
1. Mở trang đăng nhập, nhập **Mã doanh nghiệp**, **Tên đăng nhập** và mật khẩu ban đầu do quản trị viên cấp, bấm **Đăng nhập**.
2. Nếu hệ thống báo "Bạn cần đổi mật khẩu trước khi tiếp tục", nhập **Mật khẩu hiện tại**, **Mật khẩu mới**, **Nhập lại mật khẩu mới**, bấm **Lưu**.
   Câu này chỉ hiện khi hệ thống bắt buộc đổi (mật khẩu ban đầu hoặc vừa được quản trị viên đặt lại); khi đó trang không có nút quay lại.
   Muốn tự đổi mật khẩu lúc khác: biểu tượng tài khoản → **Đổi mật khẩu** (hoặc **Bảo mật tài khoản** → **Đổi mật khẩu**); trang có liên kết **Quay lại**.
3. Nếu vai trò của bạn bắt buộc xác thực hai bước, hệ thống đưa bạn tới **Bảo mật tài khoản**: bật xác thực hai bước trước khi dùng tiếp.

### Bật xác thực hai bước
1. Bấm biểu tượng tài khoản ở góc phải thanh đầu trang → **Bảo mật tài khoản**.
2. Nhập mật khẩu, bấm **Bật xác thực hai bước**.
3. Thêm tài khoản vào ứng dụng xác thực (Google Authenticator, Microsoft Authenticator…) bằng **Mã bí mật** hoặc **Mở trong ứng dụng xác thực**.
4. Nhập mã 6 số đang hiện, bấm **Xác nhận và bật**.
5. Lưu danh sách **Mã khôi phục – chỉ hiện một lần** ở nơi an toàn rồi bấm **Tôi đã lưu các mã**.
6. Khi còn ít mã, bấm **Tạo mã khôi phục mới**. Mất điện thoại: đăng nhập bằng một mã khôi phục (dạng XXXXX-XXXXX), hoặc nhờ quản trị viên **Đặt lại 2FA**.

### Quên mật khẩu
1. Ở màn hình đăng nhập, bấm **Quên mật khẩu?**, nhập **Mã doanh nghiệp** và **Tên đăng nhập**, bấm **Gửi liên kết**.
2. Mở email, bấm liên kết, nhập mật khẩu mới (tối thiểu 12 ký tự) hai lần, bấm **Đặt mật khẩu**. Mọi phiên đăng nhập cũ bị đăng xuất.

### Duyệt một hồ sơ trong Hộp duyệt
1. Mở **Hộp duyệt**, thẻ **Cần tôi duyệt**. Hồ sơ quá hạn có nhãn **Quá hạn**.
   Cột **Loại hồ sơ** hiện tên tiếng Việt của mọi loại chứng từ có quy trình duyệt (bảng giá, hợp đồng mua bán, hoàn tiền, đề nghị thanh toán, ngân sách…).
2. Chọn một hồ sơ: xem **Loại hồ sơ**, **Số hồ sơ**, **Bước**, **Giá trị**, **Trình lúc**, **Hạn xử lý** và **Lịch sử duyệt**. Bấm **Mở hồ sơ gốc** để xem chi tiết.
   Dùng phím ↑ / ↓ (Home / End) để di chuyển giữa các hồ sơ, Enter để mở; hồ sơ mở trong ngăn bên phải (điện thoại: toàn màn hình), Esc để đóng.
3. Bấm **Duyệt**, **Từ chối** hoặc **Trả lại để sửa** ở chân ngăn (phím tắt **A**, **R**, **T** khi không gõ trong ô nhập), nhập **Ý kiến** (bắt buộc khi từ chối hoặc trả lại) rồi xác nhận.
4. Thao tác duyệt quan trọng yêu cầu **Xác thực lại** (nhập lại mật khẩu).

### Xem lại toàn bộ thông báo
1. Mở trang **Thông báo** tại địa chỉ `/app/notifications` (chuông trên thanh đầu trang chỉ hiện 30 thông báo mới nhất).
2. Chọn **Tất cả** hoặc **Chưa đọc**. Thông báo được nhóm theo ngày; bấm một thông báo để đánh dấu đã đọc. Thông báo về phê duyệt có liên kết **Mở hộp phê duyệt**.
3. Bấm **Xem thêm** để tải thêm; hệ thống giữ tối đa 200 thông báo gần nhất cho mỗi lần xem. **Đánh dấu đã đọc hết** áp dụng cho mọi thông báo.

### Ủy quyền duyệt khi vắng mặt
1. Mở **Ủy quyền duyệt**, bấm **Ủy quyền mới**.
2. Chọn **Người nhận ủy quyền** (gõ ít nhất 2 ký tự tên), **Loại chứng từ** (hoặc **Mọi loại chứng từ**), **Từ ngày**, **Đến ngày**, **Lý do**; bấm **Ủy quyền**.
3. Trong thời gian ủy quyền, việc duyệt **mới** chuyển cho đồng nghiệp — chỉ khi họ cũng có quyền duyệt loại chứng từ đó. Việc đã giao cho bạn vẫn ở lại.
4. Muốn dừng sớm: bấm **Hủy ủy quyền** trên dòng tương ứng.

### Chuyển người duyệt khi luồng duyệt bị kẹt (quản trị)
1. Mở chứng từ, phần **Lịch sử phê duyệt**, bấm **Chuyển người duyệt**.
2. Tìm người duyệt mới (≥ 2 ký tự), nhập **Lý do chuyển (bắt buộc)**, bấm **Chuyển**. Quản trị viên không tự nhận việc duyệt.

### Tải lên và chia sẻ tài liệu
1. Mở **Tài liệu**, bấm **Tải tài liệu lên**, kéo thả tệp vào ô hoặc bấm **Chọn tệp** (trên điện thoại có thêm **Chụp ảnh** – mở camera nếu trình duyệt
   hỗ trợ và bạn cho phép), nhập tiêu đề, loại, mức mật, bấm **Tải lên**. Tệp được quét virus; khi chưa kết nối máy quét, tệp hiện "Chưa quét".
   Ô tìm kiếm chỉ **Tìm theo tiêu đề** (chưa tìm trong nội dung tệp).
2. Bấm vào một dòng (hoặc Enter) để mở **Chi tiết tài liệu**: thẻ **Xem trước** hiện ảnh ngay trong trang (bấm **Xem trước** – được ghi nhật ký như một lượt tải;
   PDF và loại tệp khác: dùng **Tải xuống**), thẻ **Phiên bản** liệt kê các phiên bản với dung lượng, ngày, trạng thái quét; thẻ **Thông tin** có mức mật, loại tệp, SHA-256.
   Thêm phiên bản: trong thẻ **Phiên bản**, chọn tệp, nhập **Ghi chú thay đổi**, bấm **Tải phiên bản mới**.
3. Chia sẻ: bấm **Chia sẻ ra ngoài**, chọn **Phiên bản**, **Hết hạn**, **Số lượt tải tối đa**, **Ghi chú (người nhận, mục đích)**, bấm **Tạo link**. Sao chép ngay — link chỉ hiện một lần.
4. Thu hồi: trong **Các link đã tạo**, bấm **Thu hồi**, rồi bấm **Thu hồi** lần nữa trong hộp xác nhận.

## Phê duyệt và kiểm soát bốn mắt

- Người lập / người trình không bao giờ tự duyệt hồ sơ của mình; hệ thống chặn ở máy chủ.
- Quy trình phê duyệt (bước, vai trò người duyệt, cách duyệt ANY / ALL, SLA) do quản trị định nghĩa ở **Quy trình phê duyệt** (xem [Quản trị hệ thống](25-quan-tri-he-thong.md)).
- Người duyệt có thể là **Theo vai trò**, **Người cụ thể**, **Quản trị tenant**, **Trưởng phòng của người trình**, **Quản lý trực tiếp của người trình**; người đó vẫn phải có quyền duyệt.
- Ủy quyền không chuyển được việc cho người không có quyền duyệt; bước không cho phép ủy quyền thì việc vẫn ở người được giao.
- Tài liệu mật (LEGAL_CONFIDENTIAL) không bao giờ chia sẻ ra ngoài; tài liệu chưa quét sạch cũng không chia sẻ được.

## Lỗi thường gặp

| Mã lỗi | Thông báo trên màn hình | Cách xử lý |
|---|---|---|
| `SELF_APPROVAL_FORBIDDEN` | Người lập không được tự duyệt (nguyên tắc bốn mắt). | Nhờ người khác có quyền duyệt. |
| `WF_NO_APPROVER` | Không có người duyệt hợp lệ cho bước này (cần quyền duyệt trên pháp nhân và khác người trình). | Quản trị gán vai trò có quyền duyệt cho người khác trong pháp nhân, hoặc sửa quy trình phê duyệt. |
| `WF_NO_PENDING_TASK` | Bạn không có bước duyệt nào đang chờ cho chứng từ này. | Tải lại trang; có thể người khác đã duyệt bước này. |
| `WF_REASSIGN_TO_SELF` | Quản trị viên không tự nhận nhiệm vụ duyệt. | Chọn người duyệt khác. |
| `INVALID_TRANSITION` | Trạng thái hồ sơ không cho phép thao tác này. | Tải lại để xem trạng thái hiện tại. |
| `CONCURRENCY_CONFLICT` | Dữ liệu vừa được người khác cập nhật. Hãy tải lại và thử lại. | Tải lại trang rồi làm lại. |
| `IDEMPOTENCY_KEY_REUSED` | Yêu cầu đã gửi trước đó với nội dung khác… | Tải lại, kiểm tra chứng từ đã được tạo chưa trước khi lập lại. |
| `IDEMPOTENCY_IN_PROGRESS` | Yêu cầu trước đang được xử lý… | Chờ vài giây rồi tải lại. |
| `FORBIDDEN` | Bạn không có quyền thực hiện thao tác này. | Đề nghị quản trị gán vai trò phù hợp. |
| `LEGAL_ENTITY_FORBIDDEN` | Pháp nhân không thuộc ngữ cảnh làm việc. | Chọn đúng pháp nhân ở ô **Pháp nhân**, hoặc nhờ quản trị gán pháp nhân cho bạn. |
| `MFA_ENROLLMENT_REQUIRED` | Vai trò của bạn bắt buộc xác thực hai bước… | Bật xác thực hai bước ở **Bảo mật tài khoản**. |
| `MFA_REQUIRED_BY_ROLE` | Vai trò của bạn bắt buộc xác thực hai bước; không thể tắt. | Giữ xác thực hai bước; đổi thiết bị bằng mã khôi phục. |
| `AUTH_RESET_TOKEN_INVALID` | Liên kết đặt lại mật khẩu không hợp lệ hoặc đã hết hạn. | Gửi lại yêu cầu **Quên mật khẩu?**. |
| `DOC_MALWARE_DETECTED` | Tệp chứa mã độc và đã bị từ chối. | Không tải tệp này; liên hệ CNTT. |
| `DOC_SCAN_UNAVAILABLE` | Không kiểm tra được virus cho tệp lúc này… | Thử lại sau. |
| `DOC_SHARE_CONFIDENTIAL` | Tài liệu mật (LEGAL_CONFIDENTIAL) không được chia sẻ ra ngoài. | Gửi qua kênh nội bộ có kiểm soát. |
| `DOC_SHARE_NOT_SCANNED` | Phiên bản này chưa được quét virus sạch nên không chia sẻ ra ngoài được. | Chờ quét xong hoặc tải phiên bản mới. |
| `DOC_SHARE_ALREADY_REVOKED` | Link đã bị thu hồi trước đó. | Tạo link mới nếu cần. |
| `DOC_PII_FORBIDDEN` | Cần quyền xem thông tin cá nhân khách hàng để lưu tài liệu chứa thông tin cá nhân. | Nhờ người có quyền `crm.customer.pii.view`. |
| `REALTIME_STREAM_LIMIT` | Bạn đang mở quá nhiều kết nối thông báo… | Đóng bớt thẻ trình duyệt. |

## Thiết lập cần làm trước

- Quản trị tạo người dùng, gán pháp nhân và vai trò (xem [Thiết lập ban đầu](00-thiet-lap-ban-dau.md)).
- Định nghĩa **Quy trình phê duyệt** cho từng loại chứng từ cần duyệt; thiếu định nghĩa thì chứng từ không trình được.
- Cấu hình email gửi thông báo và máy quét virus (ClamAV) ở máy chủ — việc của bộ phận vận hành, không có màn hình.
- Vai trò bắt buộc xác thực hai bước: bật **Bắt buộc 2FA** khi định nghĩa vai trò.

## Câu hỏi nghiệp vụ còn mở

- BQ-73 – phê duyệt quá hạn báo cho ai, sau bao lâu (hiện chỉ có nhãn **Quá hạn** trong hộp duyệt).
- BQ-158 – xác thực hai bước bắt buộc cho nhóm người dùng nào (hiện cấu hình theo vai trò).
- BQ-163 – link chia sẻ có tự thu hồi khi người tạo bị khoá / mất quyền không.
- BQ-166 – duyệt theo trưởng phòng / quản lý trực tiếp khi chính trưởng phòng trình.
- BQ-74 – thời hạn lưu trữ và hủy tài liệu theo loại.
