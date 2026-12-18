# 11 – Đề xuất thuế & hạch toán hoa hồng đại lý (BQ-24, BQ-33)

> Trạng thái: **ĐỀ XUẤT – chờ Kế toán trưởng (KTT) và tư vấn thuế xác nhận**. Ngày lập: 18/12/2026.
> Tài liệu này không phải ý kiến tư vấn pháp lý. Theo master prompt, các tỷ lệ, ngưỡng và định khoản dưới đây là **tham số
> do doanh nghiệp khai báo và duyệt**; hệ thống không mã hóa cứng giá trị nào.

## 1. Căn cứ pháp lý và chuẩn mực (cần KTT đối chiếu văn bản gốc)

| # | Văn bản | Nội dung liên quan đến hoa hồng |
|---|---|---|
| 1 | Luật Kinh doanh BĐS 2023 (29/2023/QH15, hiệu lực 01/8/2024) | Kinh doanh dịch vụ môi giới BĐS phải thành lập doanh nghiệp; cá nhân hành nghề môi giới phải có chứng chỉ và hành nghề trong doanh nghiệp môi giới; hợp đồng dịch vụ môi giới lập bằng văn bản. ⇒ Bên nhận hoa hồng môi giới thông thường là **pháp nhân**, xuất **hóa đơn GTGT**. |
| 2 | Luật Thuế GTGT 2024 (48/2024/QH15) + NĐ 181/2025/NĐ-CP | Dịch vụ môi giới chịu thuế GTGT (thuế suất phổ thông 10%). Khấu trừ thuế GTGT đầu vào cần hóa đơn hợp lệ và chứng từ thanh toán không dùng tiền mặt (ngưỡng 5 triệu đồng). |
| 3 | NĐ 174/2025/NĐ-CP (giảm thuế GTGT 10% → 8% đến 31/12/2026) | Nhóm loại trừ có "kinh doanh bất động sản". **Cần KTT xác nhận** dịch vụ môi giới BĐS có thuộc nhóm loại trừ (Phụ lục I) không. Thuế suất do **bên cung cấp dịch vụ** ghi trên hóa đơn. |
| 4 | Luật Thuế TNDN 2025 + NĐ 320/2025/NĐ-CP | Chi phí được trừ phải thực tế phát sinh, liên quan đến kinh doanh, có hóa đơn hoặc chứng từ hợp lệ; khoản chi từ 5 triệu đồng phải có chứng từ thanh toán không dùng tiền mặt. Với thu nhập từ chuyển nhượng BĐS, chi phí được trừ **tương ứng với doanh thu** ghi nhận (KTT xác nhận điều khoản cụ thể). |
| 5 | Luật Thuế TNCN (sửa đổi 2025, hiệu lực 01/7/2026) + NĐ 253/2026/NĐ-CP | Cá nhân không ký HĐLĐ hoặc ký HĐLĐ dưới 3 tháng: tổ chức chi trả **khấu trừ 10%** khi chi từ ngưỡng mỗi lần. Ngưỡng cũ là 2 triệu; theo NĐ 253/2026 là **5 triệu** (KTT xác nhận thời điểm áp dụng). Cá nhân đủ điều kiện có thể nộp **cam kết** để không bị khấu trừ. Nhân viên có HĐLĐ: hoa hồng là **thu nhập tiền lương**, tính thuế lũy tiến tại HROnline. |
| 6 | Thông tư 99/2025/TT-BTC (thay TT 200/2014 từ 01/01/2026); VAS 01, VAS 14 | Nguyên tắc **phù hợp** (chi phí tương ứng doanh thu) và **nhất quán**. Doanh thu bán BĐS ghi nhận khi chuyển giao rủi ro và lợi ích, thường là khi bàn giao. TK 641 Chi phí bán hàng; TK 242 Chi phí trả trước. |

## 2. Đề xuất thuế theo loại người nhận hoa hồng

| Loại người nhận | Chứng từ bắt buộc trước khi chi | Thuế | Hệ thống làm gì |
|---|---|---|---|
| **DOANH_NGHIEP** – công ty môi giới hoặc đại lý phân phối (mặc định, đúng Luật KDBĐS 2023) | Hợp đồng môi giới hoặc phân phối, biên bản đối chiếu (bảng kê đã duyệt), **hóa đơn GTGT** điện tử của đại lý | Đại lý kê khai GTGT đầu ra; chủ đầu tư khấu trừ đầu vào. Không khấu trừ TNCN. | Bảng kê tính **tiền trước thuế**. Thuế GTGT "dự kiến" theo tham số chỉ để đối chiếu. Kế toán nhập số, ký hiệu, ngày, mã tra cứu, tiền trước thuế và thuế GTGT **đúng theo hóa đơn**; lệch với dự kiến thì cảnh báo. Chưa có hóa đơn thì không chuyển sang "Chờ thanh toán". Khoản từ ngưỡng không dùng tiền mặt trở lên mà đánh dấu trả bằng tiền mặt thì cảnh báo mất quyền khấu trừ hoặc không được trừ chi phí. |
| **CA_NHAN** – cá nhân không có HĐLĐ (ví dụ thưởng giới thiệu khách) | Hợp đồng dịch vụ hoặc phiếu xác nhận, mã số thuế hoặc CCCD (lưu ở CRM có mã hóa) | Khấu trừ TNCN theo tham số: tỷ lệ 10%, ngưỡng mỗi lần. Có cam kết hợp lệ thì không khấu trừ. | Tính tiền khấu trừ và số thực trả. Lập sổ khấu trừ TNCN theo kỳ để kê khai (05/KK-TNCN) và quyết toán; xuất chứng từ khấu trừ. **Cảnh báo pháp lý**: không dùng loại này cho hoạt động môi giới chuyên nghiệp ngoài doanh nghiệp môi giới. |
| **NHAN_VIEN** – nhân viên kinh doanh có HĐLĐ | – | Thu nhập tiền lương (xử lý tại HROnline, BQ-164) | Chỉ tính và duyệt số hoa hồng, rồi **xuất sang HROnline** theo kỳ lương. Không khấu trừ và không chi tại LandCore. |

## 3. Đề xuất ghi nhận chi phí (trả lời BQ-24)

**Khuyến nghị mặc định: "Phân bổ theo doanh thu".**

- Hoa hồng của căn bán theo tiến độ thường phải chi trước **1–3 năm** so với lúc ghi nhận doanh thu (bàn giao).
- Ghi thẳng vào chi phí 641 khi chi thì lợi nhuận các năm bán hàng bị lỗ ảo, các năm bàn giao lại lãi ảo. Cách này trái nguyên tắc phù hợp (VAS 01), và chi phí cũng có thể không được trừ khi tính thuế TNDN tương ứng doanh thu.
- Phương án khuyến nghị:
  - Ghi **TK 242** khi nhận hóa đơn hoặc bảng kê duyệt.
  - Phân bổ sang **TK 641** đúng **căn đó**, khi doanh thu căn đó được ghi nhận.
- Phương án thay thế **"Ghi nhận ngay"** (Nợ 641) dành cho doanh nghiệp chủ yếu bán căn đã hoàn thiện, hoặc có số tiền không trọng yếu.
- KTT chọn một phương án cho mỗi pháp nhân, có ngày hiệu lực. Đổi phương án giữa năm tài chính phải duyệt (nguyên tắc nhất quán).

### Định khoản gợi ý

Số hiệu tài khoản do kế toán khai báo trong `gl.PostingRule` (ADR-041). Các số dưới đây chỉ là mẫu điền sẵn theo TT 99.

| Sự kiện | Phân bổ theo doanh thu | Ghi nhận ngay |
|---|---|---|
| ① Bảng kê duyệt + hóa đơn đại lý | Nợ 242 (chi tiết theo căn) / Nợ 1331 / Có 331 | Nợ 641 / Nợ 1331 / Có 331 |
| ①' Cá nhân (không có HĐLĐ) | Nợ 242 / Có 3335 (TNCN khấu trừ) / Có 331 (số thực trả) | Nợ 641 / Có 3335 / Có 331 |
| ② Đánh dấu đã thanh toán (người làm) | Nợ 331 / Có 112 | Nợ 331 / Có 112 |
| ③ Doanh thu căn được ghi nhận (bàn giao) | Nợ 641 / Có 242 (toàn bộ hoa hồng đã treo của căn) | – |
| ④ Khách hủy, có thu hồi (REVERSE_*) – đại lý xuất hóa đơn điều chỉnh giảm | Nợ 331 hoặc 1388 / Có 242 / Có 1331 | Nợ 331 hoặc 1388 / Có 641 (cùng năm) hoặc theo chính sách KTT (năm trước) / Có 1331 |
| ⑤ Khách hủy, không thu hồi (NONE) | Nợ 641 / Có 242 (kết chuyển vì không còn doanh thu tương ứng) | – |
| ⑥ Đổi căn | Chuyển phần 242 từ căn cũ sang căn mới (Nợ 242-căn mới / Có 242-căn cũ) nếu chính sách hoa hồng giữ nguyên | – |

Mọi bút toán đi qua **bộ ghi sổ theo quy tắc đã được KTT duyệt** (quyết định "ghi sổ tự động có điều chỉnh"). AI không tham gia.

## 4. Thiết kế hệ thống (ADR-080, làm sau khi ghép ADR-076)

1. **Tham số thuế trong Business Rule Registry** (có phiên bản, ngày hiệu lực, KTT duyệt): `COMMISSION.VAT_EXPECTED_RATE`, `COMMISSION.PIT_WITHHOLD_RATE`, `COMMISSION.PIT_WITHHOLD_THRESHOLD`, `PAYMENT.NON_CASH_THRESHOLD`. **Không có giá trị mặc định đang hiệu lực**: KTT nhập và duyệt rồi mới dùng được.
2. **Hồ sơ thuế người nhận** trên đối tác đại lý: loại người nhận, mã số thuế, cam kết TNCN (file, năm hiệu lực).
3. **Bảng kê**:
   - Thêm khối hóa đơn và khối khấu trừ.
   - Đối chiếu hóa đơn với bảng kê.
   - Chặn chuyển "Chờ thanh toán" khi thiếu hóa đơn hoặc cam kết.
   - Cờ thanh toán không dùng tiền mặt.
4. **Phương án ghi nhận chi phí** theo pháp nhân: DEFER_TO_REVENUE hoặc EXPENSE_IMMEDIATELY.
5. **Nguồn ghi sổ** `IPostingSource` mới:
   - COMMISSION_STATEMENT (①, ①').
   - COMMISSION_PAYMENT (②).
   - COMMISSION_RECOGNITION (③ và ⑤, kích hoạt từ sự kiện ghi nhận doanh thu hoặc bàn giao căn).
   - COMMISSION_REVERSAL (④).
6. **Báo cáo**: sổ khấu trừ TNCN theo kỳ, hoa hồng treo 242 theo dự án và căn, hoa hồng đã phân bổ theo kỳ (thêm thành dataset của Report Studio).
7. **Xuất HROnline** cho người nhận loại NHAN_VIEN (định dạng chờ tài liệu API của HROnline).

## 5. Câu hỏi KTT / tư vấn thuế cần chốt trước go-live

1. Chọn phương án ghi nhận chi phí: DEFER_TO_REVENUE (khuyến nghị) hay EXPENSE_IMMEDIATELY; thời điểm "ghi nhận doanh thu" là bàn giao hay sự kiện khác.
2. Dịch vụ môi giới BĐS năm 2026 áp dụng thuế GTGT 10% hay 8% (NĐ 174/2025, Phụ lục I)?
3. Ngưỡng khấu trừ TNCN 2 triệu hay 5 triệu theo từng giai đoạn (NĐ 253/2026)?
4. Có cho phép trả hoa hồng hoặc thưởng giới thiệu trực tiếp cho cá nhân ngoài doanh nghiệp môi giới không (Luật KDBĐS 2023)?
5. Thu hồi hoa hồng của năm tài chính đã khóa sổ: ghi giảm chi phí hay thu nhập khác?
6. Hoa hồng nhân viên có HĐLĐ: kỳ chuyển sang HROnline và định dạng dữ liệu.
