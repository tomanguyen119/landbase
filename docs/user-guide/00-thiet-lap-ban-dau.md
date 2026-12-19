# Thiết lập ban đầu cho doanh nghiệp mới

Trình tự quản trị viên doanh nghiệp (tenant admin) cần làm trước khi nhân viên bắt đầu nhập liệu. Hệ thống **không cài sẵn** giá trị pháp lý, thuế, tài chính:
mọi quy tắc nghiệp vụ do doanh nghiệp nhập kèm căn cứ và **chỉ có hiệu lực khi người thứ hai duyệt**. Thiếu quy tắc bắt buộc thì nghiệp vụ liên quan bị chặn
với lỗi `RULE_NOT_CONFIGURED` ("Chưa cấu hình quy tắc nghiệp vụ cần thiết.") – xem bảng **Quy tắc bắt buộc chưa cấu hình** trong Quản trị hệ thống → **Quy tắc nghiệp vụ**.

Nguyên tắc chung:

- Làm theo đúng thứ tự dưới đây: bước sau dùng dữ liệu của bước trước.
- Mọi việc "duyệt" cần **hai người khác nhau** – chuẩn bị ít nhất hai quản trị viên / người duyệt cho mỗi pháp nhân.
- Quy tắc lập bằng **Phiên bản mới (nháp)** → **Gửi duyệt** → người thứ hai **Duyệt** (xem [Quản trị hệ thống](25-quan-tri-he-thong.md)).
- Khi chưa chắc giá trị, để trống và hỏi kế toán trưởng / pháp chế; không tự đặt số.

## Bước 1. Pháp nhân và tổ chức

1. Quản trị hệ thống → **Pháp nhân**: tạo từng pháp nhân (chủ đầu tư, công ty dự án, công ty phân phối…), mã số thuế. Xem [Tổ chức & nhân sự](03-to-chuc-nhan-su.md).
2. **Sơ đồ tổ chức**: chức danh → phòng ban (trưởng phòng) → hồ sơ nhân viên (quản lý trực tiếp) – cần cho các bước duyệt theo trưởng phòng / quản lý trực tiếp.
3. **Thẩm quyền ký** của từng pháp nhân (người ký hợp đồng mua bán, biên bản bàn giao; giấy ủy quyền; người thứ hai duyệt).

## Bước 2. Vai trò, người dùng, xác thực hai bước

1. **Vai trò & quyền**: tạo vai trò theo vị trí (kinh doanh, trưởng phòng kinh doanh, kế toán công nợ, kế toán trưởng, pháp chế, CSKH, bàn giao, mua sắm…).
   Tích **Bắt buộc 2FA** cho vai trò có quyền trọng yếu (quản trị, kế toán, người duyệt). Tách người lập và người duyệt vào vai trò khác nhau.
2. **Người dùng**: **Thêm người dùng nội bộ**, gán pháp nhân, **Gán vai trò** kèm phạm vi. Vai trò trọng yếu đi qua quy trình `ROLE_ASSIGNMENT` (quản trị viên thứ hai duyệt).
3. Yêu cầu từng người dùng bật xác thực hai bước ở **Bảo mật tài khoản** (xem [Chức năng chung](01-chuc-nang-chung.md)).

## Bước 3. Quy trình phê duyệt

Quản trị hệ thống → **Quy trình phê duyệt**: định nghĩa chuỗi duyệt (người duyệt theo vai trò / người cụ thể / trưởng phòng / quản lý trực tiếp, một hay tất cả, SLA giờ) cho các loại chứng từ dùng tới:

| Nhóm | Loại chứng từ |
|---|---|
| Quản trị | `BUSINESS_RULE`, `ROLE_ASSIGNMENT`, `AI_DATA_POLICY` |
| Pháp lý, đầu tư | `SALES_GATE`, `INVESTMENT_CASE` |
| Sản phẩm, giá | `PRICE_LIST`, `SALES_POLICY`, `PAYMENT_PLAN_TEMPLATE` |
| Bán hàng | `QUOTATION_DISCOUNT`, `TRANSACTION_CANCEL`, `UNIT_SWAP` |
| Hợp đồng | `SALE_CONTRACT`, `CONTRACT_TEMPLATE`, `DOC_TEMPLATE`, `PAYMENT_METHOD_CHANGE` |
| Thu tiền | `LATE_PENALTY_POLICY` |
| Đại lý | `AGENCY_CONTRACT`, `AGENCY_COMMISSION_POLICY`, `AGENCY_COMMISSION_STATEMENT` |
| Mua sắm, ngân sách, tài sản, bàn giao | `PURCHASE_REQUEST`, `BUDGET`, `ASSET_DISPOSAL`, `HANDOVER_PLAN` |

Công thức tính **không** qua quy trình duyệt (xác nhận và lưu lịch sử phiên bản – xem [Công thức tính](22-cong-thuc.md)).

## Bước 4. Quy tắc nghiệp vụ

Quản trị hệ thống → **Quy tắc nghiệp vụ**. Lập và duyệt theo thứ tự (giá trị do kế toán trưởng / pháp chế cung cấp, kèm căn cứ):

| Thứ tự | Mã quy tắc | Nội dung | Dùng cho |
|---|---|---|---|
| 4.1 | `TAX_VAT` | Thuế GTGT bán sản phẩm | Bảng giá, báo giá, lịch thanh toán |
| 4.2 | `PRICE_ROUNDING` | Làm tròn tiền | Giá, VAT, lịch thanh toán |
| 4.3 | `MAINTENANCE_FUND` | Kinh phí bảo trì | Giá, lịch thanh toán |
| 4.4 | `COL_PAYMENT_CAPS` | Trần thu tiền theo tiến độ | Mẫu lịch thanh toán, hợp đồng |
| 4.5 | `SAL_GATE_REQUIREMENTS` | Danh mục hồ sơ điều kiện mở bán theo cấp cổng | Cổng bán hàng |
| 4.6 | `SAL_HOLD_POLICY` | Chính sách giữ chỗ | Giữ chỗ |
| 4.7 | `SAL_QUOTATION_POLICY` | Hiệu lực báo giá | Báo giá |
| 4.8 | `SAL_DISCOUNT_APPROVAL` | Thẩm quyền duyệt chiết khấu báo giá | Báo giá |
| 4.9 | `SAL_DEPOSIT_POLICY` | Chính sách đặt cọc | Đặt cọc |
| 4.10 | `SAL_DEPOSIT_OFFSET` | Cách trừ tiền cọc vào lịch thanh toán hợp đồng | Hợp đồng |
| 4.11 | `PROP_PROMOTION_STACKING` | Cộng dồn khuyến mãi | Khuyến mãi |
| 4.12 | `PROP_PAYMENT_METHOD_SETTINGS` | Thiết lập phương thức thanh toán | Phương thức thanh toán |
| 4.13 | `PROP_PRICE_FORMULA_SETTINGS` | Thiết lập giá theo công thức của phương thức thanh toán (không bắt buộc) | Giá theo phương thức |
| 4.14 | `CTR_PAYMENT_METHOD_CHANGE_SETTINGS` | Thiết lập đổi phương thức thanh toán | Phụ lục đổi phương thức |
| 4.15 | `CRM_CONSENT_PURPOSES` | Mục đích xử lý dữ liệu cá nhân và đồng ý bắt buộc (gồm `TRANSACTION_CREATE`, `AUTOMATION_SERVICE`, `AUTOMATION_MARKETING` nếu dùng) | CRM, giao dịch, tin nhắn |
| 4.16 | `CRM_LEAD_ASSIGNMENT` | SLA liên hệ lần đầu của lead | Lead |
| 4.17 | `COL_ALLOCATION_ORDER` | Thứ tự phân bổ tiền thu | Phiếu thu |
| 4.18 | `COL_LATE_PENALTY_SETTINGS` | Cơ sở tính, làm tròn, khoản được tính lãi chậm trả | Phạt chậm thanh toán |
| 4.19 | `HDO_FINANCIAL_CONDITIONS` | Điều kiện tài chính để bàn giao | Bàn giao |
| 4.20 | `CS_TICKET_SLA` | SLA phản hồi và xử lý ticket | CSKH |
| 4.21 | `AGY_COMMISSION_SETTINGS` | Thiết lập hoa hồng đại lý | Hoa hồng |
| 4.22 | `AGY_COMMISSION_ACCOUNTING_SETTINGS` | Hạch toán hoa hồng | Hoa hồng, kế toán |
| 4.23 | `COMMISSION_VAT_EXPECTED_RATE`, `COMMISSION_PIT_WITHHOLD_RATE`, `COMMISSION_PIT_WITHHOLD_THRESHOLD`, `PAYMENT_NON_CASH_THRESHOLD`, `COMMISSION_COST_RECOGNITION` | Thuế và ghi nhận chi phí hoa hồng (kế toán trưởng nhập) | Chi hoa hồng |

Các giới hạn pháp lý quốc gia `LATE_INTEREST_AGREED_MAX_PCT_YEAR`, `LATE_INTEREST_UNAGREED_PCT_YEAR`, `COMMERCIAL_PENALTY_MAX_PCT` do **đơn vị vận hành hệ thống** nạp theo ngày hiệu lực
(dùng chung mọi doanh nghiệp); doanh nghiệp không sửa, chỉ kiểm tra đã có trước khi lập chính sách phạt.

## Bước 5. Danh mục và trường tuỳ chỉnh

1. Quản trị hệ thống → **Danh mục**: rà soát nguồn lead / kênh marketing, phân khúc khách hàng, lý do mất lead, thẻ khách / lead, nhóm yêu cầu CSKH, câu chữ gợi ý điều kiện đến hạn.
2. **Trường dữ liệu tuỳ chỉnh** cho dự án, sản phẩm, khách hàng, lead, hợp đồng (nếu cần). Xem [Danh mục](24-danh-muc-truong-tuy-chinh.md).
3. **Đơn vị hành chính**: kiểm tra danh mục 2 cấp (tỉnh – xã) đã có; nếu trống, liên hệ đơn vị vận hành để nhập.

## Bước 6. Công thức tính

Quản trị hệ thống → **Công thức tính**: khai báo **Từ điển biến**, tạo các công thức cần dùng (giá theo phương thức thanh toán, tiền sử dụng đất, chiết khấu…) từ **Mẫu tham khảo**,
tính thử, rồi **Xác nhận**. Xem [Công thức tính](22-cong-thuc.md).

## Bước 7. Dự án, pháp lý, sản phẩm

1. **Dự án** và phân khu; thành viên dự án (phân quyền theo dự án). Xem [Dự án](05-du-an.md).
2. **Giấy tờ pháp lý** và **Cổng bán hàng** (điều kiện mở bán theo `SAL_GATE_REQUIREMENTS`). Xem [Pháp lý](06-phap-ly.md).
3. Sản phẩm (**Danh sách sản phẩm**), giá đất trên từng sản phẩm.

## Bước 8. Bảng giá, phương thức thanh toán, chính sách bán hàng

Theo thứ tự (xem [Sản phẩm & bảng giá](07-san-pham-bang-gia.md)):

1. **Phương thức thanh toán** (mẫu lịch thanh toán: các đợt, mốc tiến độ, đợt khi bàn giao; chính sách phạt chậm thanh toán đi kèm) – duyệt `PAYMENT_PLAN_TEMPLATE`.
2. **Bảng giá** – duyệt `PRICE_LIST`.
3. **Chính sách bán hàng** và **Khuyến mãi & mô phỏng** – duyệt `SALES_POLICY`.

## Bước 9. Hợp đồng và thu tiền

1. **Mẫu hợp đồng** và mẫu tài liệu – duyệt `CONTRACT_TEMPLATE` / `DOC_TEMPLATE`. Xem [Hợp đồng](12-hop-dong.md).
2. Chính sách phạt chậm thanh toán (**Phạt chậm thanh toán** → **Chính sách phạt**) – duyệt `LATE_PENALTY_POLICY`. Xem [Thu tiền](13-thu-tien.md).

## Bước 10. Đại lý (nếu bán qua đại lý)

Đối tác đại lý, hợp đồng phân phối (`AGENCY_CONTRACT`), giỏ hàng, chính sách hoa hồng (`AGENCY_COMMISSION_POLICY`), tài khoản cổng đại lý. Xem [Đại lý & hoa hồng](11-dai-ly-hoa-hong.md).

## Bước 11. Kế toán, mua sắm, tài sản

1. **Tài khoản & kỳ kế toán**: hệ thống tài khoản, mở kỳ.
2. **Hạch toán tự động**: quy tắc định khoản cho phiếu thu, phiếu nhận hàng, khấu hao, hoa hồng. Xem [Kế toán](19-ke-toan.md).
3. **Nhà cung cấp**, tài khoản ngân hàng đã duyệt, tài khoản cổng nhà cung cấp. Xem [Mua sắm](17-mua-sam-nha-cung-cap.md).
4. **Ngân sách dự án** (`BUDGET`). Xem [Ngân sách & dòng tiền](20-ngan-sach-dong-tien.md).

## Bước 12. Kênh thông báo, tự động hoá, AI

1. **SMS / Zalo OA**: đơn vị vận hành điền tham số nhà cung cấp vào kho bí mật của máy chủ; quản trị viên gửi tin thử.
2. **Tự động hoá tin nhắn** và **Quy tắc tự động hoá** (giờ yên lặng, giới hạn gửi). Xem [Tự động hoá](23-tu-dong-hoa.md).
3. **Trí tuệ nhân tạo (AI)**: nhà cung cấp, mô hình, hồ sơ, ngân sách tháng, chính sách dữ liệu (`AI_DATA_POLICY`), bật AI. Xem [Trợ lý AI](26-tro-ly-ai.md).
4. **Khoá API đối tác** nếu có hệ thống bên ngoài tích hợp.

## Bước 13. Kiểm tra cuối

1. Bảng **Quy tắc bắt buộc chưa cấu hình** báo "Mọi quy tắc bắt buộc đã có phiên bản hiệu lực." cho từng pháp nhân / dự án.
2. Mỗi loại chứng từ dùng tới đều có quy trình phê duyệt đang dùng và người duyệt khác người lập.
3. Chạy thử một vòng: lead → giữ chỗ → báo giá → đặt cọc → hợp đồng → phiếu thu → xác nhận → bút toán tự động.
