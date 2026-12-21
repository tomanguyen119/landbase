# Bán hàng: giữ chỗ, báo giá, đặt cọc, hủy, đổi căn

**Giao dịch** là trục của bán hàng: một khách hàng, một căn, đi qua các bước **Giữ chỗ** → **Báo giá** (phát hành, khách chấp nhận)
→ **Đặt cọc** (phiếu đặt cọc, nộp tiền qua phiếu thu) → soạn và ký **Hợp đồng**. Trước khi ký hợp đồng, giao dịch có thể **Hủy** hoặc **Đổi căn** qua đề nghị được duyệt.

Trang chi tiết giao dịch còn gắn các thẻ của phân hệ khác: lịch thanh toán, hợp đồng, đổi phương thức thanh toán, bàn giao và tài liệu thỏa thuận đặt cọc.

## Ai sử dụng

| Việc | Quyền |
|---|---|
| Xem giao dịch, giữ chỗ | `sal.transaction.view` |
| Giữ chỗ căn cho khách | `sal.transaction.hold` |
| Hủy giữ chỗ của người khác, thao tác thay người bán | `sal.hold.release` |
| Gia hạn giữ chỗ (trong giới hạn quy tắc) | `sal.hold.extend` |
| Khai báo đồng sở hữu / bên giao dịch | `sal.transaction.party.manage` |
| Xem / lập / trình / hủy báo giá | `sal.quotation.view`, `sal.quotation.create` |
| Ghi nhận khách chấp nhận báo giá | `sal.quotation.accept` |
| Duyệt chiết khấu báo giá vượt ngưỡng | `sal.quotation.approve` (trọng yếu) |
| Xem / lập phiếu đặt cọc | `sal.deposit.view`, `sal.deposit.create` (trọng yếu, xác thực lại) |
| Lập / duyệt đề nghị hủy giao dịch | `sal.cancellation.create`, `sal.cancellation.approve` |
| Lập / duyệt đề nghị đổi căn | `sal.swap.create`, `sal.swap.approve` |

## Màn hình chính

| Màn hình | Đường dẫn |
|---|---|
| **Giữ chỗ** (danh sách, đếm ngược thời gian giữ) | Khách hàng & Giao dịch → **Giữ chỗ** (`/app/holds`) |
| **Giao dịch** (danh sách, lọc trạng thái, tìm số giao dịch / mã căn) | Khách hàng & Giao dịch → **Giao dịch** (`/app/transactions`) |
| **Phễu bán hàng** (lead → khách hàng → cơ hội → xem nhà → giữ chỗ → đặt cọc → hợp đồng, tỷ lệ chuyển đổi, theo người bán) – ADR-116 | Giao dịch → **Phễu bán hàng** (`/app/sales-funnel`, quyền `sal.report.view`) |
| Chi tiết giao dịch: **Các bên giao dịch**, **Báo giá**, **Đặt cọc**, **Đề nghị hủy / đổi căn**, **Lịch sử trạng thái** và các thẻ liên quan | `/app/transactions/{id}` |

## Các thao tác chính

### Giữ chỗ
1. Mở **Giữ chỗ**, bấm **Giữ chỗ mới**.
2. **Tìm căn đang mở bán (mã căn)**, chọn căn; **Tìm khách hàng (tên, mã)**, chọn khách; chọn **Kênh bán** (**Bán trực tiếp** hoặc qua đại lý).
3. Bấm **Giữ chỗ**. Thời gian giữ, số giữ chỗ tối đa, gia hạn theo quy tắc `SAL_HOLD_POLICY`; khách hàng phải có đồng ý xử lý dữ liệu theo quy tắc.
4. Theo dõi **Hết hạn lúc**, **Còn lại (giờ:phút)**. Bấm **Gia hạn** nếu quy tắc cho phép; **Hủy giữ chỗ** khi khách không mua.

### Cờ "Quá hạn ký hợp đồng" trên đặt cọc (ADR-116)

Ở bảng đặt cọc của giao dịch, cọc đã thu đủ nhưng giao dịch chưa có dự thảo hợp đồng và đã qua ngày "Ký HĐ trước" hiện nhãn **Quá hạn ký hợp đồng**.
Nhãn chỉ để nhắc theo dõi: hệ thống không tự hủy giao dịch, không phạt hay tịch thu cọc (quy tắc do công ty quyết định).

### Giữ chỗ gắn cơ hội (ADR-116)
1. Khi giữ chỗ có gắn cơ hội, cơ hội phải là của **chính khách hàng đó**, **cùng dự án** và **chưa đóng** – nếu không hệ thống từ chối (`SAL_OPPORTUNITY_MISMATCH`, `SAL_OPPORTUNITY_CLOSED`).
2. Giữ chỗ chuyển cơ hội sang **Giữ chỗ**, đặt cọc chuyển sang **Đặt cọc**; đổi căn được duyệt thì cơ hội đi theo giao dịch mới. Hệ thống không tự lùi hay đóng cơ hội.

### Xem phễu bán hàng
1. Mở **Phễu bán hàng**, chọn dự án và **Từ ngày** / **Đến ngày**.
2. Số liệu là số sự kiện phát sinh trong kỳ (không theo nhóm khách); tỷ lệ không có mẫu số hiện “—”. **Giá trị đặt cọc (theo báo giá)** là tổng giá báo giá đã chấp nhận, không phải tiền đã thu.

### Lập và phát hành báo giá
1. Mở chi tiết giao dịch, bấm **Lập báo giá**.
2. Chọn **Phương thức thanh toán** (chỉ phương thức đã duyệt), nhập **Dự kiến ký hợp đồng**, bấm **Tính giá**: xem giá niêm yết, chiết khấu, giá sau chiết khấu,
   thuế GTGT, kinh phí bảo trì, tổng giá trị, lịch thanh toán và khuyến mãi áp dụng.
3. Bấm **Lưu nháp**. Nếu chiết khấu cần duyệt ("Chiết khấu cần … duyệt trước khi phát hành"), trình duyệt; người duyệt xử lý trong **Hộp duyệt** (QUOTATION_DISCOUNT).
4. Bấm **Phát hành**. Báo giá có **Hiệu lực đến** theo quy tắc `SAL_QUOTATION_POLICY`; quá hạn hiện **đã hết hạn**.
5. Khi khách đồng ý: **Khách chấp nhận**, chọn **Kênh chấp nhận** (Trực tiếp, Cổng khách hàng, Email, Zalo). Báo giá không dùng: **Hủy báo giá** kèm lý do.

### Khai báo bên mua / đồng sở hữu
1. Trong **Các bên giao dịch**, bấm **Sửa bên mua / đồng sở hữu**.
2. Tìm khách hàng để thêm, chọn **Vai trò** (Người mua, Đồng sở hữu, Người đại diện, Người được ủy quyền, Người bảo lãnh), **Tỷ lệ sở hữu (%)**, bấm **Lưu**.
3. Cần 1–10 bên, đúng một người mua chính là khách của giao dịch, tổng tỷ lệ sở hữu 100%.

### Lập phiếu đặt cọc
1. Khi đã có báo giá được chấp nhận và cổng bán hàng ở mức **Đặt cọc**, bấm **Lập phiếu đặt cọc**.
2. Kiểm tra **Số tiền cọc (VND)**, **Hạn nộp cọc**, **Hạn ký hợp đồng** (theo `SAL_DEPOSIT_POLICY`), bấm **Lập phiếu**, xác thực lại.
3. Tiền cọc chỉ ghi nhận qua **Phiếu thu** (xem [Thu tiền](13-thu-tien.md)), không nhập tay ở đây. Phiếu quá hạn hiện **Quá hạn nộp**.
4. Tạo tài liệu thỏa thuận đặt cọc (.docx) ở thẻ **Tài liệu đã tạo** nếu có mẫu đã duyệt (xem [Hợp đồng](12-hop-dong.md)).

### Đề nghị hủy giao dịch
1. Trong chi tiết giao dịch, bấm **Đề nghị hủy giao dịch**: chọn **Loại hủy** (Khách hàng yêu cầu, Khách vi phạm thanh toán, Chủ đầu tư quyết định, Khác), nhập lý do (≥ 5 ký tự), **Lưu nháp**.
2. Bấm **Trình duyệt**; người duyệt xử lý trong **Hộp duyệt** (TRANSACTION_CANCEL). Không dùng nữa: **Bỏ đề nghị**.
3. Khi giao dịch đã thu tiền, hủy kèm hoàn tiền / phạt cọc chưa được hỗ trợ.

### Đề nghị đổi căn
1. Bấm **Đề nghị đổi căn**, tìm và chọn **Căn đích** (cùng dự án), nhập lý do, bấm **Giữ căn đích và lập nháp**. Căn đích được giữ ngay cho cùng khách.
2. Lập báo giá cho căn đích, khách chấp nhận, rồi bấm **Trình duyệt** đề nghị đổi căn (UNIT_SWAP).
3. Khi duyệt, giao dịch cũ chuyển **Đã đổi sang căn khác**.

## Phê duyệt và kiểm soát bốn mắt

| Hồ sơ | Quy trình | Ai không được duyệt |
|---|---|---|
| Chiết khấu báo giá vượt ngưỡng | QUOTATION_DISCOUNT (cấp duyệt theo `SAL_DISCOUNT_APPROVAL`: Trưởng phòng kinh doanh … Hội đồng quản trị) | Người lập báo giá |
| Hủy giao dịch | TRANSACTION_CANCEL | Người lập và người bán của giao dịch |
| Đổi căn | UNIT_SWAP | Người lập và người bán của giao dịch |

Lập phiếu đặt cọc là quyền trọng yếu, cần xác thực lại và chỉ người dùng thật thực hiện.

## Lỗi thường gặp

| Mã lỗi | Thông báo trên màn hình | Cách xử lý |
|---|---|---|
| `SAL_OPPORTUNITY_MISMATCH` | Cơ hội không thuộc khách hàng / dự án của giao dịch. | Chọn đúng cơ hội của khách, hoặc giữ chỗ không gắn cơ hội. |
| `SAL_OPPORTUNITY_CLOSED` | Cơ hội đã đóng… | Mở lại cơ hội (quyền mở lại) hoặc tạo cơ hội mới. |
| `SAL_NO_ACCEPTED_QUOTATION` | Giao dịch chưa có báo giá được chấp nhận. | Phát hành báo giá và ghi nhận khách chấp nhận trước khi đặt cọc. |
| `SAL_QUOTATION_STALE_PRICE` | Giá / chính sách / bảng giá đã thay đổi: tính lại không còn trên cùng cơ sở giá. | Lập báo giá mới. |
| `SAL_PROMOTION_QUOTA_EXHAUSTED` | Chương trình khuyến mãi đã hết suất hoặc ngân sách… | **Tính giá** lại để xem ưu đãi còn áp dụng. |
| `COL_CAP_EXCEEDED` | Lịch thanh toán vượt trần thu tiền theo quy định (COL_PAYMENT_CAPS). | Chọn phương thức thanh toán khác. |
| `RULE_NOT_CONFIGURED` | Chưa cấu hình quy tắc nghiệp vụ cần thiết. | Duyệt `SAL_HOLD_POLICY`, `SAL_QUOTATION_POLICY`, `SAL_DISCOUNT_APPROVAL`, `SAL_DEPOSIT_POLICY`. |
| `RULE_VALUE_INVALID` | Giá trị quy tắc nghiệp vụ không hợp lệ… | Sửa quy tắc. |
| `CRM_CONSENT_REQUIRED` | Thiếu đồng ý xử lý dữ liệu cá nhân cho mục đích bắt buộc. | Ghi nhận đồng ý cho khách trước khi giữ chỗ. |
| `PROP_STATUS_STALE` | Trạng thái căn vừa thay đổi. Hãy tải lại. | Căn vừa được người khác giữ: chọn căn khác. |
| `WF_SELF_APPROVAL` | Không được tự duyệt hồ sơ của mình. | Người khác duyệt. |
| `INVALID_TRANSITION` | Trạng thái hồ sơ không cho phép thao tác này. | Tải lại để xem trạng thái giao dịch. |
| `IDEMPOTENCY_IN_PROGRESS` | Yêu cầu trước đang được xử lý… | Không bấm lại; chờ rồi tải lại. |

## Thiết lập cần làm trước

1. Quy tắc `SAL_HOLD_POLICY`, `SAL_QUOTATION_POLICY`, `SAL_DISCOUNT_APPROVAL`, `SAL_DEPOSIT_POLICY` (theo pháp nhân / dự án).
2. Cổng bán hàng phân khu ở mức Giữ chỗ / Đặt cọc; bảng giá đã duyệt; phương thức thanh toán đã duyệt; chính sách bán hàng.
3. `CRM_CONSENT_PURPOSES` có mục đích cho tạo giao dịch nếu doanh nghiệp bắt buộc.
4. Quy trình phê duyệt cho QUOTATION_DISCOUNT, TRANSACTION_CANCEL, UNIT_SWAP.

## Câu hỏi nghiệp vụ còn mở

- BQ-36, BQ-94 – hàng đợi giữ chỗ; giữ nhiều căn cho một khách.
- BQ-39, BQ-97, BQ-98, BQ-99 – đổi căn khi đã thu tiền, khác dự án; thời gian giữ căn đích.
- BQ-66, BQ-92 – ngưỡng và cấp duyệt chiết khấu.
- BQ-70, BQ-93 – hiệu lực báo giá; đổi lịch thanh toán sau khi chấp nhận.
- BQ-90, BQ-91 – đồng ý cho tạo giao dịch; cơ sở và tỷ lệ cọc.
- BQ-96, BQ-100 – hủy giao dịch đã thu tiền; ai đề nghị hủy thay khách.
