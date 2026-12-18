# BUSINESS_ANALYSIS – Phân tích nghiệp vụ Chủ đầu tư bất động sản

> Phase 1 – Deep Analysis · Phiên bản 0.1 · 16/12/2026
> Trạng thái: **Bản phân tích ban đầu, chờ nghiệp vụ xác nhận.** Mọi quy tắc pháp lý, kế toán, thuế nêu ở đây là
> *hiểu biết hiện tại của đội phân tích*, **không phải quy tắc đã chốt**. Những điểm cần người có thẩm quyền xác nhận
> được đánh mã `BQ-xx` và tổng hợp ở [BUSINESS_QUESTIONS.md](BUSINESS_QUESTIONS.md). Không được lập trình cứng các
> quy tắc này trước khi được xác nhận; thiết kế phải để chúng là **cấu hình có hiệu lực theo thời gian**.

---

## 1. Bối cảnh và phạm vi

LandBase phục vụ **doanh nghiệp chủ đầu tư (CĐT)** – bên tạo lập quỹ đất, xin chủ trương, đầu tư, phát triển dự án,
bán/cho thuê sản phẩm và vận hành sau bàn giao. Khác với CRM bán hàng BĐS (chỉ quản lý lead → giao dịch) và khác
ERP nhà thầu (ConBase – lấy hợp đồng thi công làm trung tâm), LandBase lấy **Dự án đầu tư và Sản phẩm** làm trung tâm
và phải nối được **chi phí đầu tư ↔ giá vốn từng sản phẩm ↔ doanh thu ↔ dòng tiền ↔ lợi nhuận** theo pháp nhân.

### 1.1. Các bên liên quan

| Nhóm | Vai trò trong hệ thống | Kênh sử dụng chính |
|---|---|---|
| HĐQT / Chủ tịch / CEO | Ra quyết định đầu tư, duyệt giá, chính sách, theo dõi toàn tập đoàn | Desktop + mobile, AI Executive |
| CFO / Kế toán trưởng / Kế toán | Ngân sách, dòng tiền, vốn, kế toán, thuế, hợp nhất | Desktop |
| Khối Đầu tư / Phát triển quỹ đất | Tìm kiếm, thẩm định, đàm phán quỹ đất, mô hình tài chính | Desktop |
| Pháp chế / Pháp lý dự án | Hồ sơ pháp lý, điều kiện mở bán, hợp đồng mẫu | Desktop |
| Ban QLDA / Kỹ thuật | Tiến độ, ngân sách, nhà thầu, nghiệm thu, bàn giao | Desktop + mobile hiện trường |
| Marketing | Chiến dịch, kênh, ngân sách marketing, lead | Desktop |
| Kinh doanh (Sale nội bộ) | Khách hàng, giữ chỗ, đặt cọc, giao dịch | **Mobile ưu tiên** |
| Đại lý / sàn phân phối (F1, F2) | Giỏ hàng được phân phối, booking, hoa hồng | **Cổng đại lý** (tách biệt) |
| Dịch vụ khách hàng / CSKH | Yêu cầu, khiếu nại, tiến độ thanh toán, bàn giao | Desktop + mobile |
| Khách hàng (người mua) | Tra cứu hợp đồng, lịch thanh toán, bàn giao, giấy chứng nhận | **Cổng khách hàng** (tách biệt) |
| Ngân hàng (bảo lãnh, cho vay, đối tác) | Bảo lãnh nghĩa vụ bàn giao, giải ngân, tài khoản phong tỏa | Tích hợp |
| Nhà thầu, NCC, tư vấn | Hợp đồng, nghiệm thu, thanh toán | Cổng NCC (có sẵn ở ConBase) |

### 1.2. Mô hình doanh nghiệp điển hình (giả định – BQ-01)

```
Tập đoàn (Holding)
 ├── Công ty dự án A (pháp nhân SPV, chủ đầu tư Dự án A)
 ├── Công ty dự án B
 ├── Công ty phân phối / Sàn BĐS (bán cho các dự án của tập đoàn và bên ngoài)
 ├── Công ty quản lý vận hành (BQL tòa nhà)
 └── Công ty xây dựng (có thể dùng ConBase)
```

Hệ quả thiết kế: **đa pháp nhân là bắt buộc**, mỗi dự án thuộc một pháp nhân CĐT chính (có thể có hợp tác BCC / liên
doanh – BQ-02); giao dịch nội bộ (vay nội bộ, góp vốn, phí quản lý, hoa hồng phân phối nội bộ) phải gắn cờ để loại trừ
khi hợp nhất.

---

## 2. Chuỗi giá trị đầu–cuối (Value Stream)

```mermaid
flowchart LR
  L[Quỹ đất<br/>tìm kiếm, thẩm định] --> I[Đầu tư<br/>mô hình tài chính, phê duyệt]
  I --> LG[Pháp lý<br/>chủ trương, QH 1/500, GPXD, đủ ĐK KD]
  LG --> P[Phát triển dự án<br/>thiết kế, thi công, ngân sách]
  P --> PR[Sản phẩm<br/>giỏ hàng, bảng giá, chính sách]
  PR --> MK[Marketing<br/>chiến dịch, kênh]
  MK --> CRM[Khách hàng<br/>lead, cơ hội]
  CRM --> S[Kinh doanh<br/>giữ chỗ, đặt cọc]
  S --> C[Hợp đồng<br/>HĐMB/HĐCN, phụ lục]
  C --> COL[Thu tiền<br/>lịch thanh toán, công nợ]
  COL --> ACC[Kế toán<br/>hóa đơn, ghi nhận DT, giá vốn]
  ACC --> FIN[Tài chính<br/>dòng tiền, vốn, hợp nhất]
  FIN --> BI[Báo cáo quản trị<br/>CEO/CFO]
  P --> H[Bàn giao<br/>GCN, quỹ bảo trì]
  C --> H
  H --> CS[CSKH / vận hành]
```

Mỗi mũi tên là một **điểm liên thông dữ liệu** phải được kiểm thử ở Phase 6 (xem DEVELOPMENT_ROADMAP §Phase 6).

---

## 3. Phân tích nghiệp vụ theo phân hệ

Ký hiệu cột "Tái sử dụng ConBase": ✅ dùng gần như nguyên; 🟡 dùng lại khung, đổi góc nhìn/mở rộng; ❌ xây mới.
(Chi tiết đánh giá kỹ thuật ở [SYSTEM_ANALYSIS.md](SYSTEM_ANALYSIS.md).)

### 3.1. Executive Dashboard (M01)
- **Mục tiêu:** một màn hình CEO/CFO tổng hợp toàn tập đoàn theo pháp nhân/dự án: doanh số ký, tiền thực thu, công nợ
  quá hạn, tồn kho sản phẩm, tiến độ pháp lý, tiến độ thi công, ngân sách – thực chi, dòng tiền 13 tuần/12 tháng,
  lợi nhuận dự kiến theo dự án, cảnh báo rủi ro.
- **Nguyên tắc số liệu:** mọi chỉ tiêu lấy từ **Business Metric Dictionary** (§5), ghi rõ loại số (Thực tế / Đã xác nhận /
  Kế hoạch / Dự báo), thời điểm chốt và nguồn. ConBase đã có nguyên tắc này (S9 – CEO 360) → 🟡.

### 3.2. Enterprise Management (M02)
- Tập đoàn, pháp nhân, chi nhánh, phòng ban (cây), nhân sự (tích hợp HRM – BQ-03), người đại diện pháp luật, ủy quyền
  ký, con dấu, tài khoản ngân hàng của pháp nhân, năm tài chính, kỳ kế toán, đồng tiền hạch toán.
- Tái sử dụng: cơ cấu tổ chức, kỳ kế toán, ủy quyền phê duyệt, tích hợp HrOnline → ✅.
- Thiếu: **danh mục ủy quyền ký hợp đồng** (ai được ký HĐMB của pháp nhân nào, hạn mức, thời hạn) ❌.

### 3.3. Land & Investment Management (M03) – ❌ xây mới
| Nghiệp vụ | Dữ liệu chính | Ghi chú |
|---|---|---|
| Nguồn quỹ đất (pipeline) | Cơ hội quỹ đất: vị trí, diện tích, mục đích SD, hiện trạng, nguồn giới thiệu, giá chào, trạng thái pipeline | Giống phễu CRM nhưng cho đất |
| Thửa đất | Số tờ/số thửa, diện tích, loại đất, thời hạn SD, chủ sử dụng, GCN, tọa độ/ranh (GeoJSON), quy hoạch | Một dự án gồm nhiều thửa |
| Thẩm định đầu tư | Giả định (giá đất, chi phí GPMB, chi phí XD/m², tiến độ bán, giá bán, cơ cấu SP, lãi vay), kịch bản | Mô hình tài chính có phiên bản |
| Chỉ tiêu hiệu quả | Tổng mức đầu tư, doanh thu, lợi nhuận, **IRR, NPV, ROI, thời gian hoàn vốn, điểm hòa vốn, đỉnh vốn (peak funding)** | Tính bằng engine tất định, **không bằng LLM** |
| Nhận chuyển nhượng / hợp tác | Hợp đồng đặt cọc, chuyển nhượng QSDĐ, chuyển nhượng dự án, BCC, góp vốn | Dùng engine hợp đồng chung |
| Giải phóng mặt bằng | Hộ dân, phương án bồi thường, chi trả, tiến độ bàn giao mặt bằng | Chi phí vào chi phí đầu tư |
| Nghĩa vụ tài chính đất | Tiền sử dụng đất / thuê đất, ghi thu ghi chi, khấu trừ GPMB | Theo quyết định cơ quan nhà nước |
| Hội đồng đầu tư | Tờ trình đầu tư → phê duyệt (workflow) → chuyển thành Dự án | Dùng engine phê duyệt chung ✅ |

### 3.4. Project Management (M04) – 🟡
- Dự án đầu tư → giai đoạn (phase) → phân khu (subdivision/block/tòa) → sản phẩm. Thông tin quy hoạch (diện tích đất,
  mật độ, tầng cao, hệ số SD đất, số căn), mốc dự án (chủ trương, giao đất, 1/500, GPXD, khởi công, đủ ĐK bán, cất nóc,
  bàn giao, cấp GCN).
- Ngân sách tổng mức đầu tư theo **khoản mục chi phí đầu tư** (§4.1), phiên bản ngân sách, cam kết – thực chi – dự báo.
- ConBase có `prj.Project`, WBS, CBS, ngân sách có phiên bản, sổ chi phí 3 giai đoạn, EAC → dùng lại khung, **thay góc
  nhìn từ "giá trị hợp đồng thi công" sang "tổng mức đầu tư"**, thêm cấp Phase/Subdivision.

### 3.5. Legal Management (M05) – 🟡 (khung tài liệu/AI có sẵn, nghiệp vụ mới)
- **Bộ thủ tục pháp lý mẫu** theo loại dự án (nhà ở thương mại, đất nền, nghỉ dưỡng, KCN…): danh sách bước, cơ quan,
  hồ sơ cần, thời hạn dự kiến, phụ thuộc → áp cho dự án thành **checklist có trạng thái**.
- Văn bản pháp lý: quyết định chủ trương, giao/thuê đất, QH 1/500, thẩm định TKCS, GPXD, nghiệm thu PCCC, ĐTM,
  văn bản đủ điều kiện kinh doanh nhà ở hình thành trong tương lai, bảo lãnh ngân hàng, GCN…
- Hiệu lực, ngày hết hạn, điều kiện đi kèm, nghĩa vụ phát sinh → nhắc hạn.
- **Cổng điều kiện mở bán (Sales Gate):** sản phẩm chỉ được mở giữ chỗ/đặt cọc/ký HĐ khi các điều kiện pháp lý của
  phân khu được **người có thẩm quyền xác nhận** (AI chỉ đối chiếu và cảnh báo – yêu cầu bắt buộc của master prompt).
  Danh mục điều kiện là cấu hình theo loại sản phẩm/loại giao dịch – BQ-10, BQ-11.
- ConBase S2 đã có đọc văn bản theo trang + trích dẫn nguyên văn do máy kiểm tra + người xác nhận → tái sử dụng cho
  Legal AI.

### 3.6. Property Inventory Management (M06) – ❌ xây mới (lõi của LandBase)
- **Sản phẩm (Property/Unit):** mã căn/lô, phân khu, tầng, loại (căn hộ, shophouse, liền kề, biệt thự, đất nền,
  officetel, condotel…), diện tích (thông thủy/tim tường/đất/xây dựng/sàn – BQ-14), hướng, view, số phòng, tình trạng
  pháp lý, tình trạng xây dựng.
- **Vòng đời trạng thái** (máy trạng thái, kiểm soát ở CSDL):
  `CHUA_MO_BAN → MO_BAN → GIU_CHO (hold, có hạn) → DAT_COC → DA_KY_HD → DA_BAN_GIAO → DA_CAP_GCN`
  và nhánh `KHOA (lock nội bộ)`, `THANH_LY_HD → MO_BAN lại`. **Một sản phẩm tại một thời điểm chỉ có tối đa một giao
  dịch đang hiệu lực** – ràng buộc unique có lọc ở CSDL + khóa hàng khi đặt chỗ (chống trùng booking khi nhiều sàn cùng
  bấm).
- **Bảng giá** có phiên bản và hiệu lực: giá trước VAT, VAT, **giá trị QSDĐ được trừ khi tính VAT** (BQ-20),
  **phí bảo trì 2%** (BQ-21), hệ số tầng/hướng/view/góc; phê duyệt bảng giá qua workflow.
- **Chính sách bán hàng:** chiết khấu (thanh toán sớm, số lượng, khách hàng thân thiết, nội bộ), quà tặng, hỗ trợ lãi
  suất, cam kết thuê lại, **phương thức thanh toán** (chuẩn / nhanh / vay ngân hàng) → mỗi chính sách là cấu hình có
  hiệu lực, điều kiện áp dụng, cách tính, có thể cộng dồn hay loại trừ (BQ-15).
- **Giỏ hàng phân phối:** phân bổ sản phẩm cho đại lý theo đợt, thời hạn, thu hồi.

### 3.7. Marketing Management (M07) – ❌
Chiến dịch, kênh (Facebook, Zalo, Google, website, sự kiện, đại lý), ngân sách – chi phí thực tế, UTM/nguồn lead,
**CPL, CPA, tỷ lệ chuyển đổi theo kênh**, chi phí marketing phân bổ về dự án (vào chi phí bán hàng – BQ-24).

### 3.8. Customer CRM (M08) – 🟡 (ConBase CRM là B2B, cần thêm khách hàng cá nhân)
- Khách hàng **cá nhân và tổ chức**: họ tên, CCCD/hộ chiếu (dữ liệu nhạy cảm – mã hóa, che), quốc tịch (ảnh hưởng
  quyền sở hữu – người nước ngoài), địa chỉ thường trú/liên hệ, người đồng sở hữu, người đại diện, người được ủy quyền.
- Lead → Opportunity → Customer; **chống trùng** theo SĐT chuẩn hóa / CCCD / email (quy tắc ưu tiên – BQ-30, đây là
  nguồn tranh chấp hoa hồng giữa sàn); chấm điểm lead; lịch chăm sóc; lịch sử tương tác.
- **Đồng ý xử lý dữ liệu cá nhân** (Luật Bảo vệ dữ liệu cá nhân 91/2025/QH15 và Nghị định 356/2025/NĐ-CP, hiệu lực 01/01/2026, thay Nghị định 13/2023/NĐ-CP; xử phạt theo Nghị định 330/2026/NĐ-CP – BQ-31, ADR-096): lưu bằng
  chứng đồng ý, mục đích, rút đồng ý.

### 3.9. Sales Management (M09) – ❌
- **Giữ chỗ (Booking/Hold):** có hạn (vd 24–72h), có thể có tiền giữ chỗ (thiện chí) – lưu ý hạn chế pháp lý về thu
  tiền khi chưa đủ điều kiện (BQ-12).
- **Đặt cọc / Thỏa thuận đặt cọc / Phiếu đăng ký mua:** tiền cọc, hạn ký HĐ, xử lý mất cọc/hoàn cọc.
- **Báo giá / Phiếu tính giá:** tính từ bảng giá + chính sách + phương thức thanh toán → giá cuối và lịch thanh toán
  dự kiến; **mọi phép tính bằng engine tất định**, AI chỉ gợi ý chính sách.
- Chuyển nhượng HĐ (sang tên), đổi căn, hủy giao dịch, thanh lý.
- KPI Sale, phễu, dự báo doanh số, tốc độ hấp thụ (absorption rate).

### 3.10. Agency & Distribution Management (M10) – ❌
Hợp đồng phân phối, chính sách hoa hồng (theo bậc, theo đợt, theo tiến độ thu tiền), phân giỏ hàng, booking từ cổng
đại lý, **đối soát hoa hồng** (đủ điều kiện khi khách thanh toán đến % nào – BQ-33), thưởng nóng, thuế/hóa đơn hoa hồng,
đánh giá hiệu quả đại lý. Đại lý là `Partner` (✅ tái dùng `core.Partner`), cổng đại lý dựng theo mẫu cổng NCC/CĐT của
ConBase (🟡).

### 3.11. Contract Management (M11) – 🟡
- Loại HĐ phía **bán**: HĐ mua bán nhà ở (HĐMB), HĐ chuyển nhượng QSDĐ (đất nền), HĐ thuê/thuê mua, HĐ góp vốn/hợp tác
  (nếu còn áp dụng – BQ-13), phụ lục, văn bản chuyển nhượng HĐ, thanh lý.
- Loại HĐ phía **mua**: tư vấn, thiết kế, thi công, cung cấp, GPMB, phân phối, marketing → **dùng lại ConBase** (HĐ
  NCC/thầu phụ, phụ lục, phát sinh, bảo lãnh, nghiệm thu, thanh toán) – ở góc nhìn CĐT, "HĐ thầu phụ" của ConBase chính
  là "HĐ nhà thầu chính" của LandBase.
- Mẫu HĐ có phiên bản, trộn dữ liệu (khách hàng, sản phẩm, giá, lịch thanh toán), kiểm tra sai lệch giữa HĐ – giao
  dịch – bảng giá – chính sách trước khi trình ký; ký số (tích hợp nhà cung cấp chữ ký số – BQ-40).

### 3.12. Collection & Receivables (M12) – 🟡
- **Lịch thanh toán (Payment Schedule)** sinh từ HĐ: các đợt theo **mốc thời gian hoặc mốc tiến độ** (vd "khi cất
  nóc"), số tiền/%, hạn, phí bảo trì, tiền GCN đợt cuối; đợt theo mốc tiến độ chỉ đến hạn khi mốc được Ban QLDA xác nhận.
- Giới hạn tỷ lệ thu theo pháp luật (vd trần thu trước bàn giao, trần trước khi cấp GCN) phải là **quy tắc cấu hình
  có hiệu lực theo thời gian, kiểm tra cứng khi lập lịch** – BQ-16, BQ-17.
- Thu tiền: phiếu thu, chuyển khoản (đối soát sao kê, SePay/VA theo khách – ✅ ConBase đã có), phân bổ vào đợt, **lãi
  chậm trả** (công thức theo HĐ – BQ-18), miễn giảm lãi (phê duyệt).
- Thu hộ vay ngân hàng (giải ngân từ ngân hàng của khách), hỗ trợ lãi suất.
- Tuổi nợ, nhắc nợ nhiều kênh (SMS/Zalo/Email – BQ-41), kịch bản thu hồi, thanh lý HĐ do vi phạm thanh toán.

### 3.13. Customer Service (M13) – ❌ (khung cổng ✅)
Ticket (yêu cầu, khiếu nại, bảo hành), SLA, phân công, **bàn giao căn** (lịch, biên bản, danh sách lỗi – snag list,
khắc phục), hồ sơ cấp GCN (nộp – theo dõi – trả khách), bàn giao quỹ bảo trì cho Ban quản trị, cổng khách hàng.

### 3.14. Construction Management (M14) – ✅/🟡 (ConBase)
Tiến độ, nhật ký, nghiệm thu, QA/QC, an toàn, BIM… đã có ở ConBase. Góc nhìn CĐT: **giám sát nhà thầu** hơn là tự thi
công. Mốc thi công đã xác nhận là **sự kiện kích hoạt đợt thanh toán** của khách hàng (liên thông M14 → M12).

### 3.15. Procurement (M15) – ✅ (ConBase)
Đề nghị mua → RFQ niêm phong → chọn thầu → PO/HĐ, cổng NCC, đánh giá NCC. Với CĐT chủ yếu là **mua dịch vụ & gói thầu**
lớn → ưu tiên luồng chọn thầu/HĐ hơn kho vật tư.

### 3.16. Asset Management (M16) – ✅ (ConBase V047–V051)
TSCĐ văn phòng, **BĐS đầu tư cho thuê** (TK 217 – khấu hao riêng, BQ-25), tài sản giữ lại khai thác (shophouse, TTTM).

### 3.17. Financial Accounting (M17) – 🟡 (ConBase GL TT99 là nền tốt, nghiệp vụ BĐS cần bổ sung)
Xem §4 – phần đặc thù quan trọng nhất.

### 3.18. Budget & Cash Flow (M18) – 🟡
Ngân sách đầu tư (theo khoản mục), ngân sách vận hành (theo phòng ban), kế hoạch kinh doanh (doanh số, thu tiền),
dòng tiền dự án (thu bán hàng – chi đầu tư – vay/trả nợ – lãi vay), **dự báo đỉnh vốn và thiếu hụt vốn**, theo dõi
khoản vay dự án (hạn mức, giải ngân, lãi, tài sản bảo đảm, cam kết – covenant). ConBase S3 có engine dự báo dòng tiền
"thiếu dữ liệu thì nói rõ" → dùng lại, thêm nguồn thu từ lịch thanh toán khách hàng và nguồn vay.

### 3.19. BI & Analytics (M19) – ✅ (ConBase Report Studio + Semantic Layer)
Thêm nguồn dữ liệu `rpt.vw_*` cho các phân hệ BĐS + bổ sung chỉ tiêu vào Metric Dictionary.

### 3.20. System Administration (M20) – ✅ (ConBase)
Người dùng, vai trò, phạm vi dữ liệu, MFA, quy trình phê duyệt, cấu hình, nhật ký, tích hợp, AI.

---

## 4. Nghiệp vụ tài chính đặc thù chủ đầu tư

### 4.1. Cây khoản mục chi phí đầu tư (Cost Category) – đề xuất, chờ CFO xác nhận (BQ-22)

| Mã | Khoản mục | Ví dụ | Phân bổ về sản phẩm (đề xuất) |
|---|---|---|---|
| C01 | Chi phí đất | tiền nhận chuyển nhượng, tiền SDĐ/thuê đất, lệ phí trước bạ | theo diện tích đất / hệ số |
| C02 | Bồi thường, GPMB, tái định cư | | theo diện tích đất |
| C03 | Chi phí pháp lý & tư vấn | quy hoạch, thiết kế, thẩm tra, ĐTM, thẩm định giá | theo diện tích sàn bán |
| C04 | Chi phí xây dựng | nhà thầu chính, MEP, hoàn thiện | **theo phân khu/tòa trực tiếp**, chung → theo sàn |
| C05 | Chi phí hạ tầng kỹ thuật | đường, điện, nước, cảnh quan | theo diện tích đất / sàn |
| C06 | Chi phí thiết bị | | trực tiếp / theo sàn |
| C07 | Chi phí quản lý dự án | ban QLDA, giám sát | theo sàn |
| C08 | Chi phí tài chính được vốn hóa | lãi vay trong thời gian xây dựng (VAS 16) | theo sàn – BQ-23 |
| C09 | Dự phòng | | theo sàn |
| C10 | Chi phí bán hàng (không vào giá vốn) | hoa hồng, marketing, sự kiện | kỳ phát sinh / theo HĐ – BQ-24 |

Mỗi khoản chi thực tế phải gắn **(pháp nhân, dự án, phase, phân khu?, khoản mục, nhà cung cấp, hợp đồng, chứng từ)**.

### 4.2. Giá vốn theo sản phẩm (Product Costing)

```
Giá vốn dự toán sản phẩm = Σ_khoản mục ( Chi phí dự toán khoản mục × Hệ số phân bổ của sản phẩm theo tiêu thức khoản mục )
Giá vốn ghi nhận khi bàn giao = phần chi phí thực tế đã tập hợp + phần trích trước (nếu chưa đủ chứng từ)
```
- Cần **engine phân bổ có phiên bản** (tiêu thức, hệ số, kỳ chốt) – ConBase V063 đã có phân bổ chi phí theo WBS/CBS
  có phiên bản → mở rộng đích phân bổ đến `Property`.
- **Trích trước giá vốn** khi bàn giao mà chi phí chưa đủ hồ sơ (TK 335) và quyết toán lại khi hoàn tất – chính sách
  kế toán của doanh nghiệp, cần kế toán trưởng xác nhận (BQ-26).

### 4.3. Doanh thu – 3 lớp số liệu không được trộn lẫn

| Lớp | Định nghĩa | Sự kiện tạo | Ghi chú |
|---|---|---|---|
| **Doanh số ký (Sales/Contracted value)** | Giá trị HĐ đã ký (trước/sau VAT – phải ghi rõ) | HĐ chuyển `DA_KY` | Chỉ tiêu kinh doanh, **không phải doanh thu kế toán** |
| **Tiền thực thu (Collections)** | Tiền đã vào tài khoản, đã phân bổ vào đợt | Phiếu thu ghi sổ | Ghi nhận như **khách hàng trả trước** (TK 131 dư Có / 3387 – BQ-27) |
| **Doanh thu kế toán (Recognized revenue)** | Theo VAS 14: khi chuyển giao phần lớn rủi ro & lợi ích – thông thường là **khi bàn giao** | Biên bản bàn giao được xác nhận | Đồng thời ghi nhận giá vốn tương ứng |

Business Metric Dictionary bắt buộc tách 3 chỉ tiêu này – AI không được dùng lẫn (yêu cầu §3.4 của master prompt).

### 4.4. Thuế (cần chuyên gia thuế xác nhận từng điểm – BQ-20, BQ-28, BQ-29)
- **GTGT:** thời điểm lập hóa đơn với hoạt động kinh doanh BĐS theo tiến độ thu tiền; giá tính thuế được trừ giá đất
  theo quy định; hóa đơn điện tử tích hợp nhà cung cấp HĐĐT (BQ-40).
- **TNDN:** tạm nộp trên tiền thu theo tiến độ của hoạt động chuyển nhượng BĐS chưa bàn giao, quyết toán khi bàn giao;
  thu nhập từ chuyển nhượng BĐS tính riêng.
- **Lệ phí trước bạ, thuế TNCN** của khách hàng khi làm GCN: theo dõi để hỗ trợ khách (thu hộ – chi hộ, không phải
  doanh thu).
- Các tỷ lệ, công thức là **bảng tham số thuế có hiệu lực theo thời gian**, không hard-code.

### 4.5. Đa pháp nhân, giao dịch nội bộ, hợp nhất
- Mỗi bút toán thuộc một pháp nhân; bút toán giao dịch nội bộ mang `CounterpartyEntityId` → **đối chiếu công nợ nội bộ
  hai chiều** (phải thu A ↔ phải trả B) với bảng chênh lệch.
- Hợp nhất: loại trừ doanh thu/giá vốn nội bộ, công nợ nội bộ, lãi vay nội bộ, khoản đầu tư vào công ty con ↔ vốn chủ
  sở hữu; lợi ích cổ đông không kiểm soát (VAS 25 – BQ-34). Nên triển khai sau khi sổ cái từng pháp nhân ổn định
  (Phase 4 giai đoạn sau).
- Đa tiền tệ: ConBase đã có tỷ giá, quy đổi, đánh giá lại cuối kỳ (V057) ✅.

### 4.6. Truy xuất nguồn gốc (Data Lineage)
Mọi số trên báo cáo phải đi ngược được: **Chỉ tiêu → truy vấn ngữ nghĩa → dòng sổ (GL/Project ledger) → chứng từ →
nghiệp vụ (HĐ/đợt thanh toán/biên bản) → sản phẩm → phân khu → dự án → pháp nhân.** ConBase đã có `rpt.QueryLog` và
"dòng dõi số liệu" trong Semantic Layer + bấm từ sổ cái mở chứng từ gốc → mở rộng.

---

## 5. Business Metric Dictionary – danh sách chỉ tiêu khởi điểm

Mỗi chỉ tiêu phải có: mã, tên, định nghĩa, công thức, đơn vị, độ chi tiết (grain), chiều phân tích được phép, nguồn,
loại số (Actual/Confirmed/Plan/Forecast), quyền xem, người sở hữu định nghĩa, phiên bản, hiệu lực.

| Mã | Chỉ tiêu | Công thức sơ bộ (chờ xác nhận) | Chủ sở hữu định nghĩa |
|---|---|---|---|
| SAL_CONTRACT_VALUE | Doanh số ký | Σ giá trị HĐ (trước VAT, sau chiết khấu, không gồm phí bảo trì) có ngày ký trong kỳ, trừ HĐ thanh lý? | GĐ Kinh doanh + CFO |
| SAL_UNITS_SOLD | Số SP đã bán | Đếm SP có HĐ hiệu lực ký trong kỳ | GĐ Kinh doanh |
| INV_UNITS_AVAILABLE | Tồn kho SP | Đếm SP trạng thái `MO_BAN` (+ `CHUA_MO_BAN`?) tại thời điểm | GĐ Kinh doanh |
| SAL_ABSORPTION | Tốc độ hấp thụ | SP bán trong kỳ / SP mở bán đầu kỳ | GĐ Kinh doanh |
| COL_CASH_IN | Tiền thực thu | Σ phiếu thu đã ghi sổ phân bổ vào HĐ trong kỳ (không gồm phí bảo trì, thu hộ) | Kế toán trưởng |
| COL_DUE | Phải thu đến hạn | Σ đợt đến hạn ≤ ngày − đã thu | Kế toán trưởng |
| COL_OVERDUE | Nợ quá hạn | Σ đợt quá hạn − đã thu, theo nhóm tuổi nợ | Kế toán trưởng |
| COL_RATE | Tỷ lệ thu đúng hạn | Thu đúng hạn / đến hạn trong kỳ | CFO |
| FIN_REV_RECOGNIZED | Doanh thu ghi nhận | Σ Có 511x theo GL | Kế toán trưởng |
| FIN_COGS | Giá vốn | Σ Nợ 632 theo GL | Kế toán trưởng |
| FIN_GROSS_MARGIN | Biên lợi nhuận gộp | (DT − GV)/DT | CFO |
| PRJ_TMDT | Tổng mức đầu tư | Ngân sách phiên bản đã duyệt | CFO + GĐ Dự án |
| PRJ_COST_ACTUAL | Chi phí đầu tư thực tế | Σ sổ chi phí INCURRED | GĐ Dự án |
| PRJ_COST_VARIANCE | Chênh lệch ngân sách | Thực tế + cam kết còn lại − ngân sách | GĐ Dự án |
| PRJ_EXPECTED_PROFIT | Lợi nhuận dự kiến dự án | Doanh thu dự kiến (đã bán + tồn × giá hiện hành) − TMĐT dự báo | CFO |
| INV_IRR / INV_NPV | IRR / NPV dự án | Engine tài chính trên dòng tiền kế hoạch/dự báo | CFO |
| CF_PEAK_FUNDING | Đỉnh vốn | Min lũy kế dòng tiền ròng | CFO |
| AGY_COMMISSION_PAYABLE | Hoa hồng phải trả | Σ hoa hồng đủ điều kiện − đã chi | GĐ Kinh doanh + Kế toán |

---

## 6. Ma trận sự kiện nghiệp vụ chính (đầu vào cho workflow & AI)

| Sự kiện | Nguồn | Hệ quả tự động (đề xuất) |
|---|---|---|
| `Lead.Created` | Web/FB/Zalo/nhập tay/đại lý | Chống trùng, chấm điểm, phân công Sale, tạo lịch chăm sóc |
| `Property.HoldExpired` | Scanner | Trả SP về `MO_BAN`, báo Sale/đại lý |
| `Booking.Created` | Sale/đại lý | Khóa SP, kiểm tra Sales Gate, tính giá |
| `Deposit.Received` | Phiếu thu | Chuyển `DAT_COC`, nhắc hạn ký HĐ |
| `Contract.Signed` | HĐ | Sinh lịch thanh toán, hoa hồng dự kiến, cập nhật doanh số |
| `Milestone.Confirmed` | Ban QLDA | Kích hoạt các đợt thanh toán theo mốc, thông báo khách hàng |
| `Installment.DueSoon/Overdue` | Scanner | Nhắc nợ, phân loại rủi ro, tính lãi chậm trả |
| `Payment.Received` | Sao kê / phiếu thu | Phân bổ, hóa đơn GTGT (nếu đến thời điểm), cập nhật hoa hồng đủ điều kiện |
| `Handover.Completed` | CSKH | Ghi nhận doanh thu + giá vốn, phí bảo trì, hồ sơ GCN |
| `LegalDocument.Expiring` | Scanner | Nhắc pháp chế |
| `Budget.Exceeded` | Sổ chi phí | Cảnh báo GĐ dự án, CFO |
| `CashGap.Detected` | Dự báo dòng tiền | Cảnh báo CFO/CEO |

---

## 7. Ngoại lệ và tình huống biên phải xử lý (không bỏ qua)

1. Hai đại lý cùng giữ chỗ một căn trong cùng giây → chỉ một thắng (khóa CSDL), bên còn lại nhận lỗi rõ ràng.
2. Khách đổi căn sau khi đã đặt cọc/ký HĐ → chuyển tiền đã thu sang giao dịch mới, đảo hoa hồng, lịch sử đầy đủ.
3. Chuyển nhượng HĐ cho người thứ ba → giữ nguyên lịch sử thanh toán, đổi bên mua, phí chuyển nhượng, xác nhận CĐT.
4. Thanh lý HĐ do vi phạm → xử lý tiền phạt, hoàn tiền, trả SP về kho, đảo doanh số/hoa hồng, không xóa dữ liệu.
5. Điều chỉnh diện tích thực tế khi bàn giao (chênh lệch thông thủy) → điều chỉnh giá trị HĐ theo công thức trong HĐ.
6. Bảng giá thay đổi sau khi đã báo giá → báo giá có hạn, giữ giá theo phiên bản đã báo.
7. Mốc tiến độ bị xác nhận lùi/sửa → các đợt đã "đến hạn" do mốc đó cần xử lý thế nào (BQ-19).
8. Khách thanh toán thiếu/thừa/không ghi nội dung → treo vào tài khoản chưa xác định, phân bổ sau (ConBase có ✅).
9. Khách là người nước ngoài → giới hạn quyền sở hữu, hạn mức theo tòa/khu (BQ-35).
10. Đồng sở hữu, ủy quyền, người chết/thừa kế → cấu trúc nhiều bên mua.
11. Ngân hàng giải ngân trực tiếp cho CĐT theo HĐ ba bên → đối soát với đợt thanh toán.
12. Kỳ kế toán đã khóa nhưng phát sinh điều chỉnh → bút toán điều chỉnh kỳ hiện tại, không sửa kỳ cũ.
13. Pháp nhân hợp nhất có tỷ lệ sở hữu thay đổi giữa kỳ.

---

## 8. Kết luận phân tích nghiệp vụ

- Khoảng **55–60% năng lực nền** (nền tảng, phê duyệt, tài liệu, mua sắm, thi công, tài chính chi, GL TT99, BI, AI OS)
  có thể dùng lại từ ConBase; **40–45% còn lại là nghiệp vụ lõi BĐS chưa có**: quỹ đất & thẩm định đầu tư, pháp lý dự án,
  sản phẩm & bảng giá & chính sách, CRM khách cá nhân, giữ chỗ/đặt cọc, HĐ bán, lịch thanh toán khách hàng, đại lý &
  hoa hồng, bàn giao & GCN, ghi nhận doanh thu/giá vốn theo sản phẩm, hợp nhất.
- Rủi ro nghiệp vụ lớn nhất **không nằm ở công nghệ** mà ở việc chốt các quy tắc pháp lý–kế toán–thuế. Danh sách câu hỏi
  ở [BUSINESS_QUESTIONS.md](BUSINESS_QUESTIONS.md) cần được trả lời trước khi bắt đầu Phase 4 cho các phân hệ M09–M12, M17.
