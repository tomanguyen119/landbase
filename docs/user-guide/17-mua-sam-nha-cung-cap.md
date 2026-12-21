# Mua sắm, nhà cung cấp và cổng nhà cung cấp

Luồng mua sắm theo dự án: **Đề nghị mua** (có dự toán, duyệt) → **Đơn mua hàng** từ đề nghị đã duyệt → người thứ hai **Phát hành đơn** (cam kết chi) → **Ghi nhận nhận hàng**.
Nhà cung cấp dùng **cổng nhà cung cấp** để xác nhận / từ chối đơn và gửi hóa đơn; bộ phận mua hàng chỉ xem xét chứng từ.
Hệ thống **không ghi sổ, không tạo công nợ phải trả và không thanh toán** nhà cung cấp; thuế GTGT nhập theo báo giá, không tự tính thuế suất.

## Ai sử dụng

| Việc | Quyền |
|---|---|
| Xem / thêm, sửa, chặn nhà cung cấp | `pur.supplier.view`, `pur.supplier.manage` |
| Đề nghị đổi tài khoản ngân hàng nhà cung cấp | `pur.supplier.bank.request` |
| Duyệt đổi tài khoản ngân hàng (không phải người đề nghị, không phải người tạo tài khoản cổng của nhà cung cấp) | `pur.supplier.bank.approve` (trọng yếu, xác thực lại) |
| Xem đề nghị, đơn mua, phiếu nhận hàng | `pur.request.view` |
| Lập, trình, hủy đề nghị mua | `pur.request.create` |
| Duyệt đề nghị mua (không phải người lập) | `pur.request.approve` (trọng yếu) |
| Lập đơn mua từ đề nghị đã duyệt; hủy / đóng đơn | `pur.order.create` |
| Phát hành đơn cho nhà cung cấp (người thứ hai) | `pur.order.issue` (trọng yếu, xác thực lại) |
| Ghi nhận nhận hàng / nghiệm thu dịch vụ | `pur.receipt.manage` |
| Xem xét hóa đơn nhà cung cấp gửi qua cổng | `pur.invoice.review` |
| Mở tài khoản cổng cho nhà cung cấp | `core.user.manage` (trọng yếu) |
| Nhà cung cấp trên cổng | tài khoản loại nhà cung cấp, chỉ thấy đơn đã phát hành cho chính mình |
| Xem hợp đồng nhà thầu, BOQ, phát sinh, nghiệm thu, chứng nhận thanh toán (ADR-118) | `pur.contract.view` |
| Lập hợp đồng nhà thầu (nháp), phát sinh, trình quyết toán; hủy bản nháp | `pur.contract.manage` |
| Cho hiệu lực hợp đồng, duyệt / từ chối phát sinh, duyệt / trả lại quyết toán (không phải người lập / người trình) | `pur.contract.approve` (trọng yếu, xác thực lại) |
| Lập nghiệm thu khối lượng | `pur.acceptance.manage` |
| Duyệt nghiệm thu khối lượng (không phải người lập) | `pur.acceptance.approve` (trọng yếu) |
| Lập chứng nhận thanh toán nhà thầu | `pur.certificate.manage` |
| Duyệt chứng nhận thanh toán (không phải người lập) | `pur.certificate.approve` (trọng yếu, xác thực lại) |

## Màn hình chính

| Màn hình | Đường dẫn |
|---|---|
| **Đề nghị & đơn mua** – danh sách đề nghị mua | Thi công & Mua sắm → **Đề nghị & đơn mua** (`/app/pur/requests`) |
| Chi tiết đề nghị: dòng dự toán, **Đơn mua hàng** | `/app/pur/requests/{id}` |
| Chi tiết đơn mua: dòng hàng, **Phiếu nhận hàng**, **Nhà cung cấp phản hồi & hóa đơn** | `/app/pur/orders/{id}` |
| **Nhà cung cấp** – danh sách, **Tài khoản NH**, **Mở tài khoản cổng** | Thi công & Mua sắm → **Nhà cung cấp** (`/app/pur/suppliers`) |
| Cổng nhà cung cấp: **Đơn mua hàng**, **Hóa đơn**, **Gửi hóa đơn** | `/vendor`, `/vendor/orders/{id}`, `/vendor/invoices`, `/vendor/invoices/new` |
| **Hợp đồng nhà thầu** – danh sách, **Lập hợp đồng nhà thầu (nháp)** (liên kết ở đầu trang Đề nghị & đơn mua) | `/app/pur/contracts` |
| Chi tiết hợp đồng nhà thầu: **Tình hình hợp đồng**, **Bảng khối lượng (BOQ)**, **Phát sinh (Variation Order)**, **Nghiệm thu khối lượng**, **Chứng nhận thanh toán** | `/app/pur/contracts/{id}` |

## Các thao tác chính

### Thêm nhà cung cấp và mở tài khoản cổng
1. Mở **Nhà cung cấp**, bấm **Thêm nhà cung cấp**: **Mã**, **Tên**, **MST**, **Liên hệ**; bấm **Thêm**.
2. Trên dòng nhà cung cấp đang hoạt động, bấm **Mở tài khoản cổng**: tên đăng nhập, Email, **Họ tên hiển thị**, **Mật khẩu ban đầu**; bấm **Tạo tài khoản**.
   Gửi tên đăng nhập và mật khẩu qua kênh an toàn; người dùng phải đổi mật khẩu ở lần đăng nhập đầu.

### Đổi tài khoản ngân hàng nhà cung cấp
1. Bấm **Tài khoản NH** trên dòng nhà cung cấp, nhập ngân hàng, số tài khoản, chủ tài khoản, bấm **Gửi đề nghị thay đổi**.
2. Người khác (không phải người đề nghị, không phải người đã tạo tài khoản cổng của nhà cung cấp đó) bấm **Duyệt** hoặc **Từ chối**. Chỉ có hiệu lực sau khi duyệt.

### Lập và trình đề nghị mua
1. Mở **Đề nghị & đơn mua**, bấm **Lập đề nghị mua**: **Dự án**, **Nội dung**, **Cần trước ngày**; **Thêm dòng** (hàng hóa / dịch vụ, **Mã chi phí**, ĐVT, số lượng, **Đơn giá (trước thuế)**); **Lưu nháp**.
2. Mở đề nghị, bấm **Trình duyệt** (quy trình PURCHASE_REQUEST); người lập không tự duyệt.

### Lập và phát hành đơn mua hàng
1. Trên đề nghị đã duyệt, bấm **Lập đơn mua hàng**: **Nhà cung cấp**, **Ngày đơn**, **Điều khoản giao hàng / thanh toán**, **Thanh toán sau (ngày)** (dùng cho dòng tiền dự kiến),
   số lượng / đơn giá từng dòng, **Thuế GTGT (theo báo giá)**; **Lưu đơn nháp**. Tổng các đơn không vượt dự toán đề nghị.
2. Người thứ hai mở đơn, bấm **Phát hành đơn** (xác thực lại). Nhà cung cấp thấy đơn trên cổng.
3. Đơn không còn cần: **Hủy** (nháp) hoặc **Đóng**, kèm lý do.

### Ghi nhận nhận hàng
1. Mở đơn đã phát hành, nhập **Nhận lần này** từng dòng, **Ngày nhận**; bấm **Ghi nhận nhận hàng**. Nhận nhiều lần đến khi đủ.

### Xem xét hóa đơn nhà cung cấp
1. Mở đơn, mục **Nhà cung cấp phản hồi & hóa đơn**: xem ngày giao cam kết và hóa đơn đã gửi.
2. Hóa đơn **Chờ xem xét**: bấm **Chứng từ hợp lệ** hoặc **Từ chối** (lý do – nhà cung cấp sẽ thấy). Chấp nhận không ghi sổ, không tạo công nợ, không thanh toán.

### Trên cổng nhà cung cấp: phản hồi đơn và gửi hóa đơn
1. Đăng nhập cổng, mở **Đơn mua hàng**, chọn đơn **Chờ phản hồi**.
2. **Xác nhận đơn** với **Ngày giao cam kết**, hoặc **Từ chối đơn** với lý do. Mỗi đơn phản hồi một lần, không sửa được.
3. Vào **Hóa đơn** → **Gửi hóa đơn**: chọn **Đơn mua hàng**, **Số hóa đơn**, **Ngày hóa đơn**, **Tiền trước thuế**, **Thuế GTGT**, **Tổng tiền**, **Tệp hóa đơn** (PDF hoặc XML), **Ghi chú**; bấm **Gửi**.

### Hợp đồng nhà thầu: BOQ, phát sinh, nghiệm thu, chứng nhận thanh toán, quyết toán (ADR-118)
1. **Lập hợp đồng nhà thầu (nháp)**: chọn dự án, nhà thầu, loại hợp đồng, hình thức giá; nhập các dòng **Bảng khối lượng (BOQ)** (khối lượng, đơn giá trước thuế, mã chi phí). Tạm ứng, tỷ lệ thu hồi tạm ứng mỗi đợt và tỷ lệ giữ lại mỗi đợt nhập **đúng theo hợp đồng đã ký** – hệ thống không tự đặt.
2. Người thứ hai bấm **Cho hiệu lực** kèm **Bản hợp đồng đã ký** và ngày ký. Từ lúc này giá trị hợp đồng là **cam kết chi** trong so sánh ngân sách của dự án (theo mã chi phí của từng dòng BOQ).
3. Khối lượng thay đổi: **Lập phát sinh** (tăng / giảm khối lượng dòng có sẵn hoặc thêm hạng mục mới). Chỉ khi người thứ hai **Duyệt** thì BOQ, giá trị hợp đồng và cam kết chi mới đổi. Không giảm khối lượng dưới phần đã nghiệm thu.
4. **Lập nghiệm thu khối lượng** theo đợt kèm **Biên bản nghiệm thu** (tài liệu). Người thứ hai (ví dụ tư vấn giám sát / ban QLDA) **Duyệt**; lũy kế nghiệm thu không vượt khối lượng hợp đồng.
5. **Lập chứng nhận thanh toán**: *Tạm ứng* (trong mức tạm ứng của hợp đồng), *Thanh toán đợt* theo một biên bản nghiệm thu đã duyệt (giá trị − thu hồi tạm ứng − giữ lại), *Hoàn trả tiền giữ lại* (sau quyết toán). Người thứ hai **Duyệt**.
6. Ghi hóa đơn nhà thầu ở **Công nợ phải trả** theo chứng nhận đã duyệt: tổng hóa đơn (trước thuế) không vượt số được thanh toán của chứng nhận; hạn thanh toán mặc định = ngày hóa đơn + số ngày thanh toán của hợp đồng. Hợp đồng đã đăng ký thì không ghi hóa đơn chỉ bằng số tham chiếu.
7. **Trình quyết toán** kèm **Biên bản quyết toán** khi không còn bản nháp và tạm ứng đã thu hồi hết; người thứ hai **Duyệt quyết toán** (hoặc **Trả lại quyết toán**). Giá trị quyết toán = tổng giá trị nghiệm thu đã duyệt và thay cho giá trị hợp đồng trong cam kết chi.

## Phê duyệt và kiểm soát bốn mắt

| Việc | Kiểm soát |
|---|---|
| Đề nghị mua | Quy trình PURCHASE_REQUEST; người duyệt khác người lập |
| Phát hành đơn | Người phát hành khác người lập đơn; xác thực lại; đơn trong dự toán, nhà cung cấp đang hoạt động |
| Đổi tài khoản ngân hàng nhà cung cấp | Người duyệt khác người đề nghị và khác người tạo tài khoản cổng |
| Hợp đồng nhà thầu: cho hiệu lực, phát sinh, quyết toán | Người duyệt khác người lập / người trình; xác thực lại; trạng thái và giới hạn kiểm tra cả ở cơ sở dữ liệu |
| Nghiệm thu khối lượng, chứng nhận thanh toán | Người duyệt khác người lập; chứng nhận đợt chỉ theo nghiệm thu đã duyệt; hóa đơn không vượt chứng nhận |

## Lỗi thường gặp

| Mã lỗi | Thông báo trên màn hình | Cách xử lý |
|---|---|---|
| `PUR_BANK_CHANGE_PENDING` | Nhà cung cấp đang có một đề nghị đổi tài khoản chờ duyệt. | Chờ duyệt / từ chối đề nghị cũ. |
| `SOD_PORTAL_ACCOUNT_CREATOR` | Người đã tạo tài khoản cổng của nhà cung cấp không được duyệt thay đổi tài khoản ngân hàng… | Người khác duyệt. |
| `PUR_INVOICE_DUPLICATE` | Số hóa đơn này đã được gửi… | Kiểm tra số hóa đơn. |
| `PUR_INVOICE_ORDER` | Chỉ gửi hóa đơn cho đơn đã phát hành, chưa hủy. | Chọn đơn đúng. |
| `PUR_INVOICE_REVIEWED` | Hóa đơn đã được xem xét. | Tải lại. |
| `PUR_VENDOR_ALREADY_RESPONDED` | Đơn này đã được phản hồi; phản hồi không sửa được. | Liên hệ bộ phận mua hàng. |
| `PUR_VENDOR_RESPONSE_CLOSED` | Chỉ phản hồi đơn đã phát hành, chưa nhận hàng. | – |
| `WF_SELF_APPROVAL` | Không được tự duyệt hồ sơ của mình. | Người khác duyệt. |
| `SOD_VIOLATION` | Vi phạm nguyên tắc 4 mắt… | Người khác phát hành. |
| `INVALID_TRANSITION` | Trạng thái hồ sơ không cho phép thao tác này. | Tải lại. |
| `PUR_CONTRACT_LOCKED` | Chỉ sửa hợp đồng nháp; sau khi hiệu lực, thay đổi khối lượng qua phát sinh. | Lập phát sinh. |
| `PUR_OVER_ACCEPTANCE` | Lũy kế nghiệm thu vượt khối lượng hợp đồng – lập phát sinh trước. | Lập và duyệt phát sinh. |
| `PUR_ACCEPTANCE_NOT_APPROVED` | Chỉ thanh toán theo biên bản nghiệm thu đã duyệt. | Người thứ hai duyệt nghiệm thu trước. |
| `PUR_OVER_ADVANCE` | Lũy kế tạm ứng vượt mức tạm ứng của hợp đồng. | Kiểm tra mức tạm ứng. |
| `PUR_OVER_CERTIFIED` | Hóa đơn vượt số được thanh toán của chứng nhận thanh toán. | Ghi đúng số tiền; phần còn lại theo đợt sau. |
| `PUR_CERTIFICATE_REQUIRED` | Hợp đồng nhà thầu đã đăng ký: ghi hóa đơn theo chứng nhận thanh toán đã duyệt. | Chọn chứng nhận thanh toán. |
| `PUR_ADVANCE_NOT_RECOVERED` | Tạm ứng chưa thu hồi hết… | Thu hồi trong chứng nhận thanh toán đợt. |
| `PUR_VARIATION_BELOW_ACCEPTED` | Khối lượng sau phát sinh nhỏ hơn khối lượng đã nghiệm thu. | Sửa phát sinh. |

Một số lỗi khác (chưa có bản dịch riêng, hiện thông báo máy chủ): PUR_ORDER_ISSUE "Nhà cung cấp phải đang hoạt động, đề nghị đã duyệt và tổng đơn trong dự toán.",
PUR_SELF_ISSUE "Người lập đơn không tự phát hành", PUR_REQUEST_NOT_APPROVED "Chỉ lập đơn mua từ đề nghị đã duyệt.", PUR_SUPPLIER_BLOCKED "Nhà cung cấp đang bị chặn.".

## Thiết lập cần làm trước

1. Quy trình PURCHASE_REQUEST (người duyệt, SLA).
2. Danh mục nhà cung cấp, tài khoản ngân hàng đã duyệt; tài khoản cổng cho nhà cung cấp.
3. Ngân sách dự án theo mã chi phí (xem [Ngân sách & dòng tiền](20-ngan-sach-dong-tien.md)) nếu cần đối chiếu cam kết.

## Câu hỏi nghiệp vụ còn mở

- BQ-138 – dung sai vượt dự toán.
- BQ-139 – thuế GTGT đầu vào.
- BQ-140 – thanh toán nhà cung cấp.
- BQ-141, BQ-153 – cam kết theo mã chi phí.
- BQ-157, BQ-162 – phạm vi cổng nhà cung cấp.
