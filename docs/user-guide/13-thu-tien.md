# Thu tiền: phiếu thu, phân bổ, công nợ, nhắc hạn, phạt chậm thanh toán

- **Phiếu thu**: ghi nhận tiền khách nộp (chờ xác nhận); người khác đối chiếu sao kê / quỹ rồi **Xác nhận** → tiền vào đợt cọc hoặc phân bổ vào các đợt của
  lịch hợp đồng theo quy tắc `COL_ALLOCATION_ORDER`; phần còn lại chờ **phân bổ tay**; phân bổ sai thì người khác **Đảo**.
- **Công nợ theo đợt**: các đợt còn phải thu, đợt quá hạn, soạn tin nhắc nợ bằng AI (chỉ bản nháp).
- **Nhắc hạn thanh toán** qua SMS / Zalo OA.
- **Phạt chậm thanh toán**: chính sách phạt có phiên bản và duyệt, tính thử, thông báo phạt (lập → duyệt → phát hành), miễn phạt có duyệt.

Phiếu thu **chưa hạch toán sổ cái** tự động; hệ thống không chuyển tiền.

## Ai sử dụng

| Việc | Quyền |
|---|---|
| Xem phiếu thu / lịch thanh toán, công nợ | `pay.receipt.view`, `col.schedule.view` |
| Ghi nhận tiền thu, hủy phiếu chưa xác nhận | `pay.receipt.create` |
| Xác nhận phiếu thu của người khác | `pay.receipt.confirm` (trọng yếu, xác thực lại) |
| Phân bổ tay tiền chưa phân bổ (không phải người bán) | `col.receipt.allocate` |
| Đảo một dòng phân bổ (không phải người đã phân bổ) | `col.allocation.reverse` (trọng yếu) |
| Gửi tin nhắc hạn SMS / Zalo | `col.reminder.send` |
| Xem chính sách phạt, tính thử, thông báo phạt | `col.penalty.view` |
| Lập / gửi duyệt chính sách phạt | `col.penalty.policy.manage` |
| Duyệt / ngưng chính sách phạt | `col.penalty.policy.approve` (trọng yếu) |
| Lập thông báo phạt, phát hành, hủy nháp, đề nghị miễn | `col.penalty.notice.manage` |
| Duyệt thông báo phạt | `col.penalty.notice.approve` (trọng yếu) |
| Duyệt / từ chối miễn phạt | `col.penalty.waive.approve` (trọng yếu) |

## Màn hình chính

| Màn hình | Đường dẫn |
|---|---|
| **Phiếu thu** | Hợp đồng & Thu tiền → **Phiếu thu** (`/app/receipts`) |
| **Công nợ theo đợt** | Hợp đồng & Thu tiền → **Công nợ theo đợt** (`/app/receivables`) |
| **Nhắc hạn thanh toán** | Hợp đồng & Thu tiền → **Nhắc hạn thanh toán** (`/app/reminders`) |
| **Phạt chậm thanh toán** – thẻ **Quá hạn & tính thử**, **Thông báo phạt**, **Chính sách phạt** | Hợp đồng & Thu tiền → **Phạt chậm thanh toán** (`/app/late-penalties`) |
| Thẻ **Lịch thanh toán & tiền thu** trong chi tiết giao dịch | `/app/transactions/{id}` |

## Các thao tác chính

### Ghi nhận tiền thu
1. Mở chi tiết giao dịch, thẻ **Lịch thanh toán & tiền thu**, bấm **Ghi nhận tiền thu**.
2. Chọn **Hình thức** (Chuyển khoản, Tiền mặt, Quẹt thẻ (POS), Tài khoản ảo, Giải ngân vay, Cấn trừ, Khác), nhập **Số tiền (VND)**, **Mã giao dịch ngân hàng** (bắt buộc khi chuyển khoản),
   **Ngày nhận tiền** (không sau hôm nay), **Nội dung**; bấm **Lưu – chờ xác nhận**.

### Xác nhận phiếu thu
1. Người khác (không phải người lập, không phải nhân viên bán của giao dịch) mở **Phiếu thu**, chọn phiếu **Chờ xác nhận**.
2. Đối chiếu sao kê ngân hàng / quỹ, bấm **Xác nhận**, xác thực lại. Phiếu đã xác nhận không sửa được.
3. Phiếu sai trước khi xác nhận: **Hủy phiếu** kèm lý do (≥ 5 ký tự).

### Phân bổ tay và đảo phân bổ
1. Lọc **Chỉ phiếu còn tiền chưa phân bổ**, bấm **Phân bổ** trên phiếu: chọn đợt còn mở, số tiền, **Ghi chú (căn cứ phân bổ)**, bấm **Phân bổ**.
2. Phân bổ sai: người khác người đã phân bổ bấm **Đảo** trên dòng phân bổ, nhập lý do (dòng âm, có lý do).

### Theo dõi công nợ và soạn tin nhắc nợ
1. Mở **Công nợ theo đợt**; tích **Chỉ đợt quá hạn** để xem các đợt quá hạn (số ngày quá hạn).
2. Bấm **Soạn tin nhắc nợ**: AI soạn bản nháp; kiểm tra, **Sao chép** rồi dán vào màn hình nhắc hạn hoặc tin SMS. AI không gửi tin.

### Gửi nhắc hạn qua SMS / Zalo
1. Mở **Nhắc hạn thanh toán**, nhập **Đến hạn trong (ngày)**, chọn **Kênh**.
2. SMS: nhập **Nội dung SMS** với biến {customer} {transaction} {installment} {amount} {dueDate}, đúng mẫu brandname đã đăng ký. Zalo: nhập **Mã mẫu ZNS đã duyệt**.
3. Kiểm tra danh sách **Đợt sắp / đã đến hạn**, bấm **Gửi nhắc cho … đợt chưa nhắc**. Xem kết quả gửi / lỗi / bỏ qua.

### Lập chính sách phạt chậm thanh toán
1. Mở **Phạt chậm thanh toán**, thẻ **Chính sách phạt**, bấm **Lập phiên bản chính sách**.
2. Nhập **Tên chính sách**, **Dự án** (hoặc **Mọi dự án của pháp nhân**), mức phạt (% mỗi ngày / % mỗi năm thực tế/365 / số tiền cố định mỗi ngày / không tính lãi),
   **Số ngày ân hạn**, **Phạt vi phạm hợp đồng (% trên số quá hạn)**, **Trần**, **Áp dụng cho khoản**, **Mã hợp đồng mẫu**, **Điều khoản**, **Căn cứ pháp lý**, **Hiệu lực từ / đến**.
   Hệ thống không cho lưu khi lãi vượt trần luật định (quy đổi theo năm).
3. **Lưu nháp**, **Gửi duyệt** (LATE_PENALTY_POLICY). Dừng: **Ngừng áp dụng**.

### Tính thử và lập thông báo phạt
1. Thẻ **Quá hạn & tính thử**: chọn đợt, bấm **Tính thử**, chọn **Tính đến ngày** và chính sách. Xem từng đoạn ngày × số dư = tiền phạt, **Cộng**.
2. Bấm **Lập thông báo phạt** (nháp, chờ người khác duyệt). Không lập được khi đang mô phỏng chính sách chưa duyệt.
3. Thẻ **Thông báo phạt**: người khác bấm **Duyệt**; người lập bấm **Phát hành**; nháp có thể **Hủy**.
4. Miễn phạt: **Đề nghị miễn phạt** (số tiền, lý do) → người khác **Duyệt miễn phạt** / **Từ chối miễn phạt**.

## Phê duyệt và kiểm soát bốn mắt

| Việc | Kiểm soát |
|---|---|
| Xác nhận phiếu thu | Khác người lập và khác người bán của giao dịch; xác thực lại |
| Phân bổ tay | Không phải người bán của giao dịch |
| Đảo phân bổ | Khác người đã phân bổ; bắt buộc lý do |
| Chính sách phạt | Quy trình LATE_PENALTY_POLICY; người duyệt khác người lập |
| Thông báo phạt, miễn phạt | Người duyệt khác người lập / người đề nghị |

## Lỗi thường gặp

| Mã lỗi | Thông báo trên màn hình | Cách xử lý |
|---|---|---|
| `SOD_VIOLATION` | Vi phạm nguyên tắc 4 mắt… | Người khác xác nhận / đảo. |
| `SELF_APPROVAL_FORBIDDEN` | Người lập không được tự duyệt (nguyên tắc bốn mắt). | Người khác duyệt. |
| `COL_PENALTY_SELF_APPROVAL` | Người duyệt phải khác người lập / người đề nghị. | Người khác duyệt. |
| `COL_SCHEDULE_NOT_CONTRACT` | Giao dịch chưa có lịch thanh toán theo hợp đồng đang hiệu lực. | Chờ xác nhận bản ký hợp đồng. |
| `COL_INSTALLMENT_NOT_OPEN` | Đợt thanh toán đã thanh toán đủ, miễn hoặc hủy; không cần nhắc. | – |
| `COL_INSTALLMENT_NO_DUE_DATE` | Đợt thanh toán chưa có ngày đến hạn; chưa soạn được tin nhắc. | Chờ sự kiện đến hạn (mốc tiến độ, bàn giao). |
| `NO_PHONE` | Khách hàng chưa có số điện thoại. | Thêm số điện thoại ở CRM. |
| `COL_PENALTY_POLICY_OVERLAP` | Đã có phiên bản chính sách được duyệt trùng thời gian hiệu lực. | Ngừng phiên bản cũ hoặc đổi hiệu lực. |
| `COL_PENALTY_POLICY_NOT_USABLE` | Chính sách phạt của phương thức thanh toán không thuộc pháp nhân/dự án của hợp đồng. | Sửa phương thức thanh toán. |
| `COL_LATE_INTEREST_ABOVE_LEGAL_CAP` | Lãi chậm trả vượt trần luật định (quy đổi theo năm)… | Giảm lãi suất. |
| `COL_PENALTY_COMPONENT_NOT_ALLOWED` | Doanh nghiệp chưa cho tính lãi chậm trả trên tiền cọc / kinh phí bảo trì… | Bỏ khoản đó hoặc sửa `COL_LATE_PENALTY_SETTINGS`. |
| `RULE_NOT_CONFIGURED` | Chưa cấu hình quy tắc nghiệp vụ cần thiết. | Duyệt `COL_ALLOCATION_ORDER`, `COL_LATE_PENALTY_SETTINGS`. |
| `IDEMPOTENCY_KEY_REUSED` | Yêu cầu đã gửi trước đó với nội dung khác… | Kiểm tra phiếu đã tạo trước khi lập lại. |
| `INVALID_TRANSITION` | Trạng thái hồ sơ không cho phép thao tác này. | Tải lại. |

## Thiết lập cần làm trước

1. Quy tắc `COL_ALLOCATION_ORDER` (thứ tự phân bổ), `SAL_DEPOSIT_OFFSET`, `COL_LATE_PENALTY_SETTINGS` (cơ sở tính, làm tròn, khoản được tính lãi).
2. Trần lãi chậm trả theo luật (bảng giới hạn pháp lý, do đơn vị vận hành nạp theo ngày hiệu lực).
3. Chính sách phạt chậm thanh toán đã duyệt; quy trình LATE_PENALTY_POLICY.
4. Kết nối SMS brandname / Zalo OA (xem [Quản trị hệ thống](25-quan-tri-he-thong.md)) và đồng ý của khách theo `CRM_CONSENT_PURPOSES`.

## Câu hỏi nghiệp vụ còn mở

- BQ-18, BQ-64, BQ-175, BQ-205, BQ-206 – lãi phạt chậm thanh toán, ân hạn, trần pháp lý, miễn giảm theo hạn mức.
- BQ-63, BQ-113 – thứ tự phân bổ tiền thu.
- BQ-101, BQ-102, BQ-103, BQ-105 – phiếu thu là chứng từ kế toán; đảo phiếu đã xác nhận; nộp thừa; ghi lùi ngày.
- BQ-114 – ai phân bổ tay, ai đảo phân bổ.
- BQ-68, BQ-161 – kịch bản nhắc nợ, gửi tự động.
- BQ-207 – tài khoản hạch toán lãi chậm trả và phạt.
