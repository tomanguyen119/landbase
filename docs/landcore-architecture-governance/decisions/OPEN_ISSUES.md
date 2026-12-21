# VẤN ĐỀ CÒN MỞ (OPEN ISSUES)

> Agent 11 · 21/12/2026. Những điểm **không được tự giả định** (pháp lý, kế toán, tài chính, bảo mật, production). Mỗi vấn đề có người cần trả lời và
> hệ quả nếu chưa trả lời (hệ thống giữ mặc định an toàn). Liên kết `docs/architecture/BUSINESS_QUESTIONS.md` (BQ) khi đã có câu hỏi tương ứng.

| ID | Vấn đề | Cần ai | LD liên quan | Mặc định an toàn trong lúc chờ | Hạn đề xuất |
|---|---|---|---|---|---|
| OI-01 | Xác nhận văn bản gốc: Luật KDBĐS 29/2023/QH15 K.5 Đ.23 (cọc ≤ 5 %, chỉ khi đủ điều kiện) và Đ.25 (30 / 70 (50 với bên bán có vốn ĐTNN) / 95 %); phạm vi áp dụng (nhà ở / công trình hình thành trong tương lai; hàng có sổ?) | PC | LD-002, LD-009 | Chính sách doanh nghiệp tự đặt; hệ thống không tự áp con số | Trước khi viết migration `LegalLimit` |
| OI-02 | Thông tin về **Luật KDBĐS mới năm 2026** (một nguồn báo chí nói đã thông qua, dự kiến hiệu lực 01/7/2027) – **chưa xác minh** số hiệu, ngày thông qua, ngày hiệu lực, điều khoản chuyển tiếp | PC | LD-009, LD-061 | Giữ ngưỡng 2023; cơ chế `EffectiveFrom` sẵn sàng cho dòng mới | Khi có văn bản chính thức |
| OI-03 | Danh mục hồ sơ bắt buộc của cổng mở bán theo loại dự án × loại sản phẩm (Đ.24 Luật KDBĐS 2023, NĐ 96/2024) | PC | LD-010 | Mọi điều kiện mẫu = LEGAL_MANDATORY | – |
| OI-04 | Chuyển nhượng HĐ mua nhà hình thành trong tương lai: điều kiện (chưa nộp hồ sơ cấp sổ, không tranh chấp, không kê biên), công chứng, phí, xác nhận của CĐT | PC | LD-013 | Chưa có chức năng; không cho "hủy + bán lại" thay thế | – |
| OI-05 | Kế toán: thời điểm ghi nhận doanh thu (bàn giao?), hạch toán chiết khấu thanh toán sớm, lãi chậm trả (theo dõi hay ghi nhận), thuế GTGT / TNDN trên tiền thu trước, thuế khấu trừ hoa hồng cá nhân | KTT | LD-008, LD-021, LD-022, LD-023 | Không tự sinh bút toán doanh thu; lãi TRACK_ONLY | – |
| OI-06 | Văn bản HĐ xây dựng đang hiệu lực (NĐ 37/2015 và sửa đổi) cho tạm ứng, thu hồi, giữ lại bảo hành | PC, KTT | LD-024 | Tỷ lệ bắt buộc nhập theo HĐ, không mặc định | – |
| OI-07 | Thời hạn lưu trữ từng loại chứng từ (Luật Kế toán 2015, NĐ 174/2016) | KTT | LD-031 | Không xóa gì | – |
| OI-08 | Bật RCSI trên CSDL production (SQL 2014 / 2019+) | IT | LD-053 | Không đổi production | Cửa sổ bảo trì |
| OI-09 | Tập đoàn có cần ẩn hẳn phân hệ theo từng pháp nhân con không | Ban TGĐ | LD-033 | Menu theo tenant + quyền | – |
| OI-10 | Thứ tự ưu tiên lộ trình G1 cho thuê / G2 phí phân phối / G3 thứ cấp | Ban TGĐ | LD-034, LD-035 | Ghi khoảng trống, không giả lập | – |
| OI-11 | Thời hạn bảo hành theo hạng mục (Luật Nhà ở 2023, Luật Xây dựng) | PC | LD-027 | Không có mặc định; bắt buộc nhập | – |
| OI-12 | Số ngày bảo vệ khách, số giờ ân hạn nộp cọc, có cần hàng chờ giữ chỗ (queue) | Kinh doanh (từng doanh nghiệp) | LD-001, LD-003, LD-006 | Bảo vệ tắt; ân hạn 0; không queue | – |
| OI-13 | Step-up cho 6 quyền Critical + nâng 2 quyền verify | IT / ATTT | LD-054 | Giữ nguyên logic quyền (không tự sửa) | – |
| OI-14 | Đổi `LGL_EXPIRY_ALERT_DAYS.onLapse = WARN` thành chỉ áp hồ sơ INTERNAL – thay đổi hành vi với tenant đang cấu hình WARN | PC + Ban TGĐ | LD-011 | Hiện trạng giữ nguyên đến khi duyệt | – |
| OI-15 | Gia hạn giữ chỗ dùng chính sách **tại lúc gia hạn** (`TransactionService.cs:287`) hay tại lúc tạo giữ chỗ? TEST 07: v3 cho +6h thay vì +12h của v1 | Kinh doanh + Agent 11 | LD-001, LD-061 | Giữ hành vi hiện tại; đề xuất của Agent 11: theo chính sách lúc tạo (nhất quán LD-061) – chờ xác nhận | – |
| OI-16 | Trường tùy biến bị ngừng dùng: giá trị cũ có cần hiển thị chỉ-đọc? (`CustomFieldValueService.cs:150` lọc `IsActive = 1`; nhãn chưa có phiên bản) | Kinh doanh | LD-061, LD-042 | Dữ liệu vẫn lưu, bật lại là thấy (TEST 08) | – |
| OI-17 | Công ty môi giới không tắt được phân hệ Pháp lý & cổng mở bán vì Bán hàng phụ thuộc (`BIZCONFIG_MODULE_REQUIRED_BY`, TEST 02) | Ban TGĐ + Agent 11 | LD-030, LD-011, LD-034 (G3) | Giữ phụ thuộc (an toàn pháp lý); xử lý triệt để khi làm G3 giao dịch thứ cấp | – |
| OI-18 | LD-031 (đã làm, còn câu hỏi thiết kế): (a) ranh giới "tạo mới": đã chặn giữ chỗ, báo giá, đặt cọc, khách hàng, lead, cơ hội, chiến dịch, đối tác / HĐ đại lý / chính sách hoa hồng, HĐ mua bán, kế hoạch bàn giao, phiếu CSKH, thửa đất, hồ sơ đầu tư, văn bản pháp lý, dự án, căn, bảng giá / chính sách bán hàng / mẫu lịch thanh toán, mốc thi công, NCC / đề nghị mua / đơn mua / HĐ nhà thầu, bút toán thủ công, đề nghị thanh toán, ngân sách, tài sản; **không** chặn đề nghị hủy, đổi căn, phiếu thu, hoàn tiền, phiếu lỗi bàn giao, hóa đơn NCC, phiên bản mới của chứng từ có sẵn, nhân sự (HR là danh mục tổ chức, không phải chứng từ) – đặt cọc trên giữ chỗ có sẵn coi là chứng từ mới (bị chặn). (b) Cổng khách hàng / đại lý / NCC (`/api/v1/portal`) chưa gắn. (c) Bộ lọc chạy trước kiểm tra quyền của dịch vụ: người không có quyền cũng nhận 409 `MODULE_DISABLED` thay vì 403. (d) Bước "liệt kê dữ liệu đang mở trước khi tắt" của LD-031 chưa làm | Kinh doanh + Agent 11 | LD-031 | Danh sách như (a); cổng không chặn; giữ thứ tự 409 trước 403 (trạng thái phân hệ vốn công khai cho mọi người dùng nội bộ) | – |
| OI-19 | Phong tỏa pháp lý (LD-014): ai được **tạo** lệnh – chỉ PC hay cả Giám đốc dự án? Quyền `lgl.hold.manage` đang là Sensitive (LD-014 ghi Critical) | PC + IT | LD-014 | Quyền riêng `lgl.hold.manage` (Sensitive), người duyệt cần `lgl.hold.approve` (Critical, HumanOnly, step-up) và khác người tạo / gửi | – |
| OI-20 | Phong tỏa pháp lý: hủy giao dịch **không có tiền** và đổi bên mua (SetParties) có bị chặn không? Danh sách LD-014 không nêu | PC | LD-014 | Không chặn (chỉ chặn đúng danh sách LD-014 + ký HĐ mới + mở bán lại); hủy có tiền đi qua hoàn tiền nên bị chặn | – |
| OI-21 | Phong tỏa pháp lý: **chi** một đề nghị hoàn tiền đã được duyệt trước khi phong tỏa có (`fin` PaymentService) bị chặn không? | PC + KTT | LD-014 | Không chặn khâu chi; chặn tạo / sửa / gửi / duyệt hoàn tiền | – |
| OI-22 | Phong tỏa pháp lý: "phiếu thu gắn cờ" (cảnh báo khi thu tiền căn đang phong tỏa) và danh sách thao tác bị chặn **cấu hình được** theo doanh nghiệp | PC + Agent 11 | LD-014 | Thu tiền vẫn chạy bình thường, chưa gắn cờ; danh sách chặn cố định trong code | – |
| OI-23 | Phong tỏa pháp lý: chuyển nhượng HĐ chưa có chức năng (LD-013); khi làm phải gọi `ILegalHoldQuery.EnsureNotHeldAsync` | Agent 11 | LD-013, LD-014 | Không có đường chuyển nhượng nên không có gì để chặn | – |
| OI-24 | Rule engine: khi bộ quy tắc `SAL.DEPOSIT.CREATE` ra REQUIRE_APPROVAL (công ty C: cọc ngoài giờ hành chính; hoặc fail-closed) thì **ai duyệt phiếu đặt cọc, căn có bị khóa trong lúc chờ không, hạn nộp tiền tính từ lúc nào**? Hệ thống chưa có quy trình duyệt cọc (đụng tiền – không tự đặt ra) | Kinh doanh + KTT + Agent 11 | LD-060, LD-002, LD-003 | Từ chối lập phiếu với `SAL_DEPOSIT_APPROVAL_REQUIRED`, không ghi gì (an toàn, không bao giờ ALLOW); doanh nghiệp sửa bộ quy tắc hoặc lập cọc trong giờ | Trước khi bật công ty C |
| OI-25 | Rule engine: `REQUIRE_APPROVAL(workflowCode)` ở `SAL.HOLD.CREATE` – mã `SAL_HOLD_VIP` có cần là **biến thể** của workflow `SAL_HOLD` (cần sửa đăng ký `HoldWorkflow.cs`) hay giữ cách định tuyến theo số tiền (giá niêm yết chưa VAT → `MinAmount` của định nghĩa)? | Agent 11 + chủ `HoldWorkflow.cs` | LD-060, LD-001 | Mọi REQUIRE_APPROVAL → workflow `SAL_HOLD`; định nghĩa chọn theo số tiền; mã workflow của quy tắc ghi vào nhật ký kiểm toán `RULE_ENGINE` | – |
| OI-26 | Rule engine: ý nghĩa trường `PRICE` (đang dùng **giá niêm yết chưa VAT**, cùng nghĩa ở 3 điểm) và cơ sở của `AMOUNT_PCT_OF_PRICE` (đang = cọc / giá niêm yết chưa VAT – **khác** cơ sở `SAL_DEPOSIT_POLICY.basis` có thể là NET / TOTAL); `POLICY_CODE` khi có nhiều chính sách (đang nối bằng dấu phẩy); chưa có trường khách hàng (loại khách, VIP…) | Kinh doanh + Agent 11 | LD-060 | Giữ như mô tả; trần cọc theo luật / chính sách vẫn do lõi kiểm | – |

## Giả định đã ghi nhận (không biến thành quy tắc bắt buộc)

| ID | Giả định | Dùng ở | Cần xác nhận |
|---|---|---|---|
| AS-01 | "Booking" trong thị trường = thu tiền thiện chí trước đủ điều kiện → LandCore không hỗ trợ thu tiền ở bước này | LD-002 | PC xác nhận cách hiểu |
| AS-02 | Mỗi giao dịch có đúng một pháp nhân bên bán | LD-051 | KTT |
| AS-03 | Nhà phân phối không được sửa giá niêm yết của CĐT | LD-035 | Kinh doanh |
| AS-04 | Hoa hồng ghi nhận khi ký HĐ (mặc định chính sách mẫu) – mỗi doanh nghiệp tự đặt | LD-008 | Kinh doanh |
