# Công nợ phải trả, thanh toán, quỹ & ngân hàng, hoàn tiền

Phân hệ quản lý tiền đi ra của doanh nghiệp (ADR-097):

- **Công nợ phải trả**: hóa đơn nhà cung cấp / nhà thầu, đối chiếu 3 chiều (đơn mua – nhận hàng – hóa đơn), tuổi nợ, sổ chi tiết theo nhà cung cấp.
- **Đề nghị thanh toán**: gom các hóa đơn đã chấp nhận, kiểm tra ngân sách theo mã chi phí, duyệt qua quy trình, rồi lập phiếu chi (PC) hoặc ủy nhiệm chi (UNC).
- **Quỹ & ngân hàng**: tài khoản tiền mặt / ngân hàng, số dư, nhập sao kê và đối chiếu.
- **Hoàn tiền khách hàng**: số tiền hoàn do nhân viên nhập, có duyệt, chi qua đề nghị thanh toán.
- **Dòng tiền kế hoạch – thực tế**: so sánh thu chi dự kiến với thu chi đã thực hiện.

Hệ thống **không tự chuyển tiền** và **không tự ghi sổ**: chỉ lập bút toán nháp khi doanh nghiệp đã cấu hình quy tắc hạch toán; kế toán duyệt và ghi sổ ở phân hệ Kế toán.

## Ai sử dụng

| Việc | Quyền |
|---|---|
| Xem công nợ phải trả, tuổi nợ, sổ chi tiết nhà cung cấp | `fin.payable.view` |
| Ghi nhận hóa đơn nhà cung cấp do nhân viên nhập | `pur.invoice.record` |
| Xem đề nghị thanh toán, phiếu chi, hoàn tiền | `fin.payment.view` |
| Lập đề nghị thanh toán | `fin.payment.request` |
| Duyệt đề nghị thanh toán (không phải người lập) | `fin.payment.approve` (trọng yếu, xác thực lại) |
| Lập phiếu chi / ủy nhiệm chi | `fin.payment.execute` (trọng yếu, xác thực lại) |
| Xem quỹ & ngân hàng | `fin.cash.view` |
| Tạo, sửa tài khoản tiền | `fin.cash.manage` |
| Nhập và đối chiếu sao kê | `fin.statement.manage` |
| Lập / duyệt hoàn tiền khách hàng | `fin.refund.request` / `fin.refund.approve` (trọng yếu) |
| Thiết lập dung sai đối chiếu, chế độ kiểm tra ngân sách | `fin.settings.manage` (trọng yếu) |

## Màn hình chính

| Màn hình | Đường dẫn |
|---|---|
| **Công nợ phải trả** – hóa đơn, tuổi nợ, sổ chi tiết, ghi nhận hóa đơn | Tài chính & Kế toán → **Công nợ phải trả** (`/app/fin/payables`) |
| **Đề nghị thanh toán** – lập, trình duyệt, lập phiếu chi / UNC, đảo phiếu chi | Tài chính & Kế toán → **Đề nghị thanh toán** (`/app/fin/payment-requests`) |
| **Quỹ & ngân hàng** – tài khoản, số dư, sao kê và đối chiếu | Tài chính & Kế toán → **Quỹ & ngân hàng** (`/app/fin/cash`) |
| **Hoàn tiền khách hàng** | Tài chính & Kế toán → **Hoàn tiền khách hàng** (`/app/fin/refunds`) |
| **Dòng tiền kế hoạch – thực tế** – lọc theo pháp nhân, dự án, mã chi phí | Tài chính & Kế toán → **Dòng tiền kế hoạch – thực tế** (`/app/fin/plan-actual`) |

## Các thao tác chính

### Ghi nhận hóa đơn nhà cung cấp
1. Hóa đơn gửi qua cổng nhà cung cấp đã có sẵn. Hóa đơn giấy / email: mở **Công nợ phải trả**, bấm ghi nhận hóa đơn, chọn **Nhà cung cấp**, rồi tìm **Đơn mua** đã phát hành (theo số đơn / tên nhà cung cấp) hoặc nhập **hợp đồng nhà thầu** và chọn **Dự án**, **Mã chi phí** (gợi ý từ ngân sách của dự án, vẫn nhập được mã mới), số tiền trước thuế, tiền thuế.
2. Người **chấp nhận** hóa đơn phải khác người **ghi nhận**.
3. Cột đối chiếu cho biết: khớp, trong dung sai, **lệch** hoặc không có đơn mua. Hóa đơn **lệch** vẫn được chấp nhận để theo dõi nhưng **không được đưa vào đề nghị thanh toán**.
4. Hạn thanh toán = ngày nhận hàng cuối + số ngày thanh toán của đơn mua.

### Lập và duyệt đề nghị thanh toán
1. Mở **Đề nghị thanh toán**, tìm và chọn nhà cung cấp, **Dự án** và **Mã chi phí** (nếu có), phân bổ số tiền vào các hóa đơn đã chấp nhận (không vượt phần còn phải trả).
2. Hệ thống kiểm tra ngân sách theo mã chi phí: chế độ **cảnh báo** (mặc định) hoặc **chặn** do doanh nghiệp chọn.
3. Trình duyệt (quy trình PAYMENT_REQUEST). Người lập không tự duyệt.

### Lập phiếu chi / ủy nhiệm chi
1. Với đề nghị đã duyệt, người **khác người lập đề nghị** chọn tài khoản tiền cùng pháp nhân và lập **PC** (tiền mặt) hoặc **UNC** (chuyển khoản).
2. Chuyển khoản chỉ tới **tài khoản ngân hàng đã duyệt** của nhà cung cấp (quy trình đổi tài khoản ngân hàng hai người, ADR-096); hệ thống kiểm tra lại lúc chi.
3. Phiếu chi sai: **Đảo** với lý do. Không xóa.

### Nhập sao kê và đối chiếu
1. Mở **Quỹ & ngân hàng**, chọn tài khoản, nhập tệp sao kê CSV/XLSX. Dòng trùng (cùng dấu vân tay) được bỏ qua.
2. Hệ thống **gợi ý** chứng từ khớp; người dùng xác nhận, chọn chứng từ khác, bỏ qua dòng, hoặc hủy khớp (có lý do).
3. Chưa kết nối API ngân hàng: sao kê luôn do người dùng tải lên.

### Hoàn tiền khách hàng
1. Mở **Hoàn tiền khách hàng**, tìm **Giao dịch** theo số (khách hàng được điền theo giao dịch) hoặc tìm **Khách hàng** theo tên, chọn **Hợp đồng** của giao dịch nếu có; **nhập số tiền hoàn** (hệ thống không tự tính), lý do và tài khoản nhận.
2. Tổng hoàn của một giao dịch không vượt số tiền đã thu được xác nhận.
3. Duyệt qua quy trình CUSTOMER_REFUND, sau đó chi qua một đề nghị thanh toán (duyệt lần hai). Hoàn tiền thành **Đã chi** khi chi đủ.

### Xem dòng tiền kế hoạch – thực tế
1. Mở **Dòng tiền kế hoạch – thực tế**, lọc theo pháp nhân / dự án / mã chi phí.
2. Mỗi nguồn (thu theo lịch, chi theo đơn mua, phiếu thu, phiếu chi) chỉ hiện khi người dùng có quyền xem nguồn đó.

### Xem tình hình tài chính dự án (các con số không cộng lẫn)
1. Ở **Dòng tiền kế hoạch – thực tế**, chọn một dự án. Bảng **Tình hình tài chính dự án – các con số không cộng lẫn** hiện phía trên, mỗi dòng ghi rõ nguồn số liệu:
   giá trị hợp đồng đã ký, còn phải thu (và phần quá hạn), tiền đã thu (phiếu thu đã xác nhận) và tiền thu chưa phân bổ, doanh thu đã ghi sổ, ngân sách, đã cam kết, đã nhận hàng, đã chi cho nhà cung cấp, ngân sách còn lại.
2. Tiền cọc, tiền khách trả theo tiến độ và giá trị hợp đồng **không phải doanh thu**: doanh thu chỉ lấy từ bút toán đã ghi sổ trên tài khoản loại Doanh thu.
3. Phần nào bạn không có quyền xem hiện "Không có quyền xem" (không hiện số 0). Lợi nhuận, giá vốn và cơ cấu vốn chưa tính – chờ kế toán trưởng (BQ-26, BQ-27, BQ-23).

## Phê duyệt và kiểm soát bốn mắt

| Việc | Kiểm soát |
|---|---|
| Hóa đơn nhà cung cấp | Người chấp nhận khác người ghi nhận (kiểm tra cả trong cơ sở dữ liệu) |
| Đề nghị thanh toán | Quy trình PAYMENT_REQUEST; người duyệt khác người lập |
| Phiếu chi / UNC | Người lập phiếu khác người lập đề nghị; chỉ chi theo đề nghị đã duyệt |
| Hoàn tiền | Quy trình CUSTOMER_REFUND, rồi đề nghị thanh toán duyệt lần hai |
| Đối chiếu sao kê | Hệ thống chỉ gợi ý; người dùng xác nhận |
| Bút toán | Chỉ lập nháp khi có quy tắc hạch toán; ghi sổ ở phân hệ Kế toán |

## Lỗi thường gặp

| Mã lỗi | Thông báo trên màn hình | Cách xử lý |
|---|---|---|
| `AP_INVOICE_MISMATCH` | Hóa đơn lệch đơn mua / nhận hàng quá dung sai – chưa được thanh toán. | Kiểm tra lại nhận hàng hoặc yêu cầu nhà cung cấp điều chỉnh hóa đơn. |
| `PUR_INVOICE_DUPLICATE` | Số hóa đơn này đã được gửi. | Kiểm tra hóa đơn đã có. |
| `FIN_OVER_ALLOCATION` | Số tiền vượt phần còn lại chưa đề nghị / chưa trả. | Giảm số tiền phân bổ. |
| `FIN_BUDGET_EXCEEDED` | Vượt ngân sách mã chi phí – doanh nghiệp cấu hình chặn trình. | Điều chỉnh ngân sách hoặc số tiền. |
| `FIN_PAYEE_NO_BANK` | Nhà cung cấp chưa có tài khoản ngân hàng đã duyệt. | Hoàn tất quy trình đổi tài khoản ngân hàng. |
| `FIN_PAYEE_BANK_MISMATCH` | Chỉ chuyển khoản tới tài khoản đã duyệt. | Dùng tài khoản đã duyệt. |
| `FIN_REQUEST_NOT_APPROVED` | Chỉ chi theo đề nghị đã duyệt, chưa chi. | Chờ duyệt. |
| `FIN_REFUND_EXCEEDS_RECEIVED` | Số hoàn vượt số tiền đã thu được xác nhận của giao dịch. | Kiểm tra số đã thu. |
| `FIN_MATCH_AMOUNT` | Số tiền chứng từ khác dòng sao kê. | Chọn chứng từ đúng. |
| `FIN_MATCH_TAKEN` | Chứng từ đã khớp với dòng sao kê khác. | Hủy khớp cũ nếu sai. |
| `WF_SELF_APPROVAL` | Không được tự duyệt hồ sơ của mình. | Người khác duyệt. |

## Thiết lập cần làm trước

1. Tạo tài khoản tiền mặt / ngân hàng cho từng pháp nhân (**Quỹ & ngân hàng**).
2. Thiết lập `FIN_PAYABLES`: dung sai đối chiếu (mặc định khớp chính xác) và chế độ kiểm tra ngân sách (cảnh báo / chặn).
3. Cấu hình quy trình duyệt PAYMENT_REQUEST và CUSTOMER_REFUND.
4. Nếu muốn có bút toán nháp: cấu hình quy tắc hạch toán cho SUPPLIER_INVOICE, SUPPLIER_PAYMENT, CUSTOMER_REFUND ở phân hệ Kế toán.
5. Duyệt tài khoản ngân hàng của nhà cung cấp trước khi chuyển khoản.

## Câu hỏi nghiệp vụ còn mở

Các câu hỏi cho kế toán trưởng ghi trong ADR-097: hạn thanh toán tính từ ngày nhận hàng hay ngày hóa đơn; tách thuế GTGT đầu vào; tạm ứng nhà cung cấp; thanh toán cho nhà cung cấp bị khóa; dung sai mặc định; người chi có phải khác người duyệt.
