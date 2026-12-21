# CHUẨN NGHIỆP VỤ KINH DOANH BẤT ĐỘNG SẢN (tham chiếu cho mọi Agent)

> Phiên bản 1.0 · 21/12/2026 · Agent 11. Đây là chuẩn **nghiệp vụ**; mỗi bước ghi rõ: **[L]** quy định pháp luật, **[N]** kiểm soát nội bộ,
> **[K]** lựa chọn kinh doanh của doanh nghiệp. Chỉ [L] có thể thành quy tắc lõi; [N] và [K] là cấu hình.
>
> **Căn cứ pháp lý và giới hạn xác minh.** Luật Kinh doanh bất động sản số 29/2023/QH15 (hiệu lực 01/8/2024 theo Luật 43/2024/QH15), Luật Nhà ở
> 27/2023/QH15, Luật Đất đai 31/2024/QH15, Nghị định 96/2024/NĐ-CP. Agent 11 chỉ đối chiếu được qua nguồn thứ cấp (báo, trang tư vấn) – chưa đọc
> Công báo. **Có tin (một nguồn) Quốc hội đã thông qua Luật Kinh doanh bất động sản 2026 ngày 21/11/2026, dự kiến hiệu lực 01/7/2027** – chưa xác
> minh văn bản. Vì vậy mọi trần, tỷ lệ pháp luật trong LandCore phải là **dữ liệu có ngày hiệu lực và căn cứ** (LD-009), không viết cứng.

## 1. Chuỗi giá trị theo mô hình doanh nghiệp

| Giai đoạn | Chủ đầu tư / NPT dự án | Sàn phân phối | Môi giới | Quản lý / cho thuê | Tập đoàn |
|---|---|---|---|---|---|
| Quỹ đất, đầu tư, quy hoạch | Có | – | – | Tùy | Theo công ty con |
| Pháp lý dự án, điều kiện kinh doanh | Có [L] | Kiểm tra hồ sơ CĐT | Kiểm tra khi niêm yết | Hồ sơ tài sản | Theo công ty con |
| Sản phẩm, giá | Chủ sở hữu giá | Nhận giỏ hàng + giá từ CĐT | Niêm yết thay chủ nhà | Giá thuê | Hợp nhất |
| Bán: lead → giữ chỗ → cọc → HĐ | Có | Có (giao dịch thay CĐT, HĐ do CĐT ký) | Có (môi giới, HĐ do bên bán ký) | Cho thuê | – |
| Thu tiền, công nợ khách | Có | Thu hộ nếu được ủy quyền | Không (chỉ phí môi giới) | Tiền thuê, phí dịch vụ | – |
| Hoa hồng | Chi | Thu từ CĐT + chi đại lý cấp dưới | Thu | – | – |
| Bàn giao, bảo hành, cấp GCN | Có | – | – | Bàn giao mặt bằng | – |
| Vận hành | Tùy | – | – | Có | – |

## 2. Vòng đời giao dịch bán (chủ đầu tư) – chuẩn

1. **Lead → Khách → Cơ hội** [K]: mỗi cơ hội = một nhu cầu mua của một khách trong một dự án.
2. **Giữ chỗ (hold)** [N/K]: khóa tạm một căn cho một khách, có thời hạn, **không thu tiền** (mặc định). Là khóa tồn kho của hệ thống (CR-01).
3. **Booking / đăng ký nguyện vọng** [K]: tên thương mại; nếu có thu tiền thì về bản chất pháp lý là **đặt cọc** hoặc khoản giữ chỗ có hoàn trả →
   chỉ được khi đủ điều kiện pháp luật (LD-002). LandCore không có loại chứng từ "booking" riêng: booking = giữ chỗ (không tiền) hoặc đặt cọc (có tiền).
4. **Đặt cọc** [L+K]: chỉ khi sản phẩm đủ điều kiện kinh doanh; nhà ở hình thành trong tương lai tối đa 5 % giá bán, thỏa thuận cọc ghi rõ giá bán
   (K.5 Điều 23 Luật KDBĐS 2023 – nguồn thứ cấp). Trạng thái hệ thống: BOOKED (đã lập, chờ tiền) → DEPOSITED (đã thu đủ).
5. **Hợp đồng mua bán** [L]: lần thanh toán đầu ≤ 30 % giá trị HĐ gồm cọc; trước bàn giao ≤ 70 % (≤ 50 % nếu bên bán là doanh nghiệp có vốn đầu tư
   nước ngoài); khoản cuối gắn với cấp Giấy chứng nhận (Điều 25 – nguồn thứ cấp; cần xác minh chi tiết cơ chế 5 %).
6. **Thu tiền theo tiến độ** [L+K]: đợt gắn mốc thi công / ngày; lãi chậm trả theo HĐ, trần theo luật (core.LegalLimit).
7. **Bàn giao** [L+N]: đủ điều kiện nghiệm thu, thanh toán theo HĐ; biên bản; bắt đầu bảo hành.
8. **Cấp Giấy chứng nhận** [L]: CĐT nộp hồ sơ; khoản thanh toán cuối.
9. **Thanh lý / hoàn tất** [N]: hết nghĩa vụ hai bên.
10. **Ngoại lệ**: đổi căn, chuyển nhượng HĐ (Điều 49–50, chưa nộp hồ sơ cấp GCN, không tranh chấp, không kê biên – nguồn thứ cấp), hủy trước HĐ,
    chấm dứt HĐ, hoàn tiền, mất cọc, phạt.

## 3. Ghi nhận kế toán (nguyên tắc – KTT xác nhận chi tiết)

- Tiền cọc, tiền thu theo tiến độ trước bàn giao: **khoản nhận trước của khách** (nợ phải trả), không phải doanh thu (CR-12).
- Doanh thu bán bất động sản: khi chuyển giao rủi ro / lợi ích – thực tế là **bàn giao** (theo chuẩn mực kế toán hiện hành; KTT xác nhận).
- Phạt khách, lãi chậm trả: thu nhập khác khi có quyền thu chắc chắn – thời điểm ghi nhận do KTT chọn (LD-022).
- Hoa hồng đại lý: chi phí bán hàng; nếu trả trước khi ghi nhận doanh thu thì theo chính sách KTT.

## 4. Thuật ngữ chuẩn (dùng thống nhất trong mã, UI, tài liệu)

| Thuật ngữ | Nghĩa trong LandCore | Mã |
|---|---|---|
| Giữ chỗ | Khóa tạm căn có thời hạn, không tiền | `sal.Hold`, giao dịch `HOLD` |
| Booking | Tên thương mại – không phải chứng từ; xem LD-002 | – |
| Đặt cọc | Chứng từ cọc; `BOOKED` = đã lập chờ tiền, `DEPOSITED` = đã thu | `sal.Deposit` |
| Hợp đồng | HĐ mua bán; trạng thái riêng của Hợp đồng | `ctr.Contract` |
| Doanh thu | Chỉ trong Kế toán (bút toán) | `gl.*` |
