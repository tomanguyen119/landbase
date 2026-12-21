# QUYẾT ĐỊNH LIÊN PHÂN HỆ (CROSS-MODULE)

> Agent 11 · 21/12/2026 · Mẫu quyết định chuẩn. Trạng thái / người duyệt: `BUSINESS_DECISION_LOG.md`.
> Căn cứ pháp luật chỉ dùng **nguồn thứ cấp** đã tra ngày 21/12/2026 (liệt kê cuối file). Mọi con số pháp lý ở đây là **Proposed** cho đến
> khi Pháp chế (PC) đối chiếu văn bản gốc trên Công báo / CSDL quốc gia về văn bản pháp luật.

---

## LD-002 – Tách bạch giữ chỗ / booking / đặt cọc / hợp đồng / doanh thu (LC-0305, LC-0404, LC-0508, LC-1101)

**KẾT LUẬN:** Năm khái niệm, năm đối tượng, không đồng nhất:

| Khái niệm | Đối tượng | Có tiền? | Ràng buộc pháp lý | Điều kiện |
|---|---|---|---|---|
| Giữ chỗ (hold) | `sal.Hold` | **Không** (mặc định) | Không | Cổng ≥ HOLD |
| Booking / "thiện chí" | Trạng thái `BOOKED` = đã có **đề nghị cọc** chờ nộp | Không | Không | Cổng ≥ DEPOSIT |
| Đặt cọc | `sal.Deposit` | Có | Thỏa thuận cọc [L] | Sản phẩm **đủ điều kiện đưa vào kinh doanh**; ≤ trần cọc pháp luật (LD-009) |
| Hợp đồng | `ctr.Contract` | Có (theo tiến độ) | HĐ mua bán [L] | Cổng ≥ CONTRACT, đã duyệt |
| Doanh thu | Bút toán kế toán | – | Chuẩn mực kế toán | Bàn giao (LD-023, KTT) |

Thuật ngữ: **"booking" trong thị trường** thường là nhận tiền thiện chí trước khi đủ điều kiện – **LandCore không cho nhận tiền trước khi sản phẩm đủ
điều kiện mở bán** (CR-03, CR-13); trạng thái `BOOKED` trong hệ thống chỉ là "đã lập đề nghị cọc, chưa thu" (xử lý mâu thuẫn LC-1101).

**CƠ SỞ NGHIỆP VỤ:** Luật KDBĐS 29/2023/QH15 (hiệu lực 01/8/2024), khoản 5 Điều 23: CĐT chỉ được thu tiền đặt cọc khi nhà ở / công trình đã đủ điều
kiện đưa vào kinh doanh, mức cọc không quá 5 % giá bán, thỏa thuận cọc phải ghi rõ giá bán (nguồn thứ cấp 1, 2). Prompt: "Không đồng nhất booking,
đặt cọc, hợp đồng và doanh thu kế toán".

**LOGIC ĐỀ XUẤT:** `allowMoney` của `SAL_HOLD_POLICY` mặc định **false**; bật được chỉ khi cổng pháp lý của sản phẩm ≥ DEPOSIT và số tiền ≤ trần cọc.
Tiền giữ chỗ khi được bật = **một khoản đặt cọc**, áp mọi quy tắc của đặt cọc.

**WORKFLOW:** HOLD → BOOKED (đề nghị cọc) → DEPOSITED (đã thu) → CONTRACT_DRAFTING → CONTRACT_SIGNED → HANDED_OVER → CERTIFIED → COMPLETED.
Doanh nghiệp "không dùng giữ chỗ" (công ty C) → đi thẳng **BOOKED** bằng cách tạo đề nghị cọc trực tiếp (giữ chỗ nội bộ 0 giờ tự sinh) – xem LD-060 §gap G-C.

**DATA MODEL:** Có đủ. Thêm (gap G-C): tạo đề nghị cọc khi giao dịch ở trạng thái mới, hệ thống tự ghi HOLD 0 phút trong cùng transaction CSDL để
giữ nguyên chuỗi trạng thái và lịch sử.

**BUSINESS RULE:** CR-03 (không bán khi cổng chưa mở), CR-12 (tiền thu trước bàn giao không là doanh thu), CR-13 (trần pháp luật khi thu).

**CONFIGURATION:** `SAL_HOLD_POLICY.allowMoney`, `SAL_DEPOSIT_POLICY.*`, `SAL_SALES_FLOW.skipHold` (mới, LD-060).

**PERMISSION:** Không đổi.

**EXCEPTION:** Dự án chưa đủ điều kiện nhưng doanh nghiệp muốn "đăng ký quan tâm" → chỉ CRM (lead / danh sách quan tâm), **không có tiền**.

**CROSS-MODULE IMPACT:** Bán hàng, Pháp lý, Thu tiền, HĐ, Kế toán, CRM.

**IMPLEMENTATION GUIDANCE:** `DepositService.cs:39` hiện bắt buộc `Status = HOLD`; thêm nhánh `skipHold` (sau khi duyệt) – không bỏ kiểm tra cổng.

**ACCEPTANCE CRITERIA:** (1) Bật `allowMoney` khi cổng < DEPOSIT → từ chối cấu hình. (2) Cọc vượt trần → `SAL_DEPOSIT_EXCEEDS_POLICY` (đã có).
(3) Không có bút toán doanh thu nào sinh từ cọc / ký HĐ.

**CONFIDENCE:** High (tách khái niệm); Medium (con số 5 % – chờ PC). **OPEN QUESTIONS:** OI-01.

---

## LD-009 – Ngưỡng pháp luật quốc gia là lớp Core có hiệu lực theo thời gian (LC-0602, LC-1102)

**KẾT LUẬN:** Mọi con số do luật đặt trần / sàn (trần cọc, tỷ lệ thanh toán lần đầu, trước bàn giao, trước khi cấp sổ, trần lãi chậm trả, trần phạt
thương mại) nằm trong **`core.LegalLimit`** (bảng quốc gia, không theo tenant, runtime **không ghi được**, đổi bằng migration có hiệu lực từ ngày).
Chính sách của doanh nghiệp (Configurable) **chỉ được chặt hơn**, không được lỏng hơn trần pháp luật đang hiệu lực tại ngày giao dịch.

**CƠ SỞ NGHIỆP VỤ:** Ưu tiên quyết định số 1 = tuân thủ pháp luật. Luật thay đổi (có tin Luật KDBĐS mới thông qua cuối 2026, dự kiến hiệu lực
01/7/2027 – **chưa xác minh**) → con số phải đổi được mà không sửa code và không áp hồi tố cho giao dịch đã ký (LD-061).

**LOGIC ĐỀ XUẤT:** Hiện có (V159): `LATE_INTEREST_AGREED_MAX_PCT_YEAR` 20, `LATE_INTEREST_UNAGREED_PCT_YEAR` 10, `COMMERCIAL_PENALTY_MAX_PCT`. Đề xuất
thêm (Proposed – PC duyệt trước khi viết migration):

| LimitCode | Giá trị | Căn cứ (nguồn thứ cấp) | Áp dụng |
|---|---|---|---|
| `RE_DEPOSIT_MAX_PCT_PRICE` | 5 | Luật KDBĐS 2023 K.5 Đ.23 | Nhà ở / công trình hình thành trong tương lai, từ 01/8/2024 |
| `RE_FIRST_PAYMENT_MAX_PCT` | 30 (gồm cọc) | Luật KDBĐS 2023 Đ.25 | Như trên |
| `RE_BEFORE_HANDOVER_MAX_PCT` | 70 (50 nếu bên bán có vốn ĐTNN) | Luật KDBĐS 2023 Đ.25 | Như trên |
| `RE_BEFORE_CERTIFICATE_MAX_PCT` | 95 | Luật KDBĐS 2023 Đ.25 | Cơ chế "5 % cuối gắn với cấp sổ" – PC xác nhận chi tiết |

Bộ kiểm (`ILegalLimits`) được gọi khi: lưu chính sách cọc, lưu mẫu lịch thanh toán, lập lịch theo HĐ, thu tiền vượt mốc.

**WORKFLOW:** Luật mới → PC lập phiếu → IT viết migration (dòng mới, `EffectiveFrom`, đóng dòng cũ) → kiểm thử → triển khai (có duyệt).

**DATA MODEL:** Có `core.LegalLimit`. Thêm cột phạm vi áp dụng nếu PC xác nhận khác nhau theo loại sản phẩm (`AppliesToJson`).

**BUSINESS RULE:** CR-13 (thu tiền không vượt trần pháp luật có hiệu lực tại ngày thu), CR-05 (ảnh chụp).

**CONFIGURATION:** Không cấu hình bởi tenant (Core). Tenant chỉ chỉnh chính sách nằm dưới trần.

**PERMISSION:** Không ai ở runtime sửa được (`DENY INSERT/UPDATE/DELETE` cho runtime login – V159).

**EXCEPTION:** Sản phẩm không thuộc phạm vi điều luật (ví dụ hàng đã có sổ, bán thứ cấp) → PC xác định `AppliesTo`; không tự suy luận.

**CROSS-MODULE IMPACT:** Bán hàng (cọc), Chính sách (mẫu lịch), HĐ, Thu tiền (lãi), Pháp lý.

**IMPLEMENTATION GUIDANCE:** Chỉ viết migration sau khi PC duyệt từng dòng (con số + ngày hiệu lực + phạm vi). Không hard-code 5/30/70/95 trong code.

**ACCEPTANCE CRITERIA:** Lưu `SAL_DEPOSIT_POLICY.maxPctOfPrice = 10` khi trần 5 → từ chối với mã `LEGAL_LIMIT_EXCEEDED`; giao dịch ký trước ngày đổi
luật giữ ngưỡng cũ.

**CONFIDENCE:** High (cơ chế); Medium (con số – chờ PC). **OPEN QUESTIONS:** OI-01, OI-02.

---

## LD-010 – Loại điều kiện của cổng mở bán (LC-0401, LC-0402)

**KẾT LUẬN:** Mỗi điều kiện cổng có **loại**: `LEGAL_MANDATORY` (luật bắt buộc – mặc định cho mọi điều kiện mẫu) và `INTERNAL` (quy định nội bộ).
Bộ điều kiện cấu hình theo **loại dự án × loại sản phẩm** (đất nền ≠ căn hộ hình thành trong tương lai ≠ hàng đã có sổ); người cấu hình **không được
hạ** một điều kiện `LEGAL_MANDATORY` xuống `INTERNAL` nếu không có PC duyệt.

**CƠ SỞ NGHIỆP VỤ:** "Không tự động xác nhận một sản phẩm đủ điều kiện mở bán nếu chưa có đủ hồ sơ và phê duyệt cần thiết." Hồ sơ cụ thể theo Điều 24
Luật KDBĐS 2023 (điều kiện đưa nhà ở hình thành trong tương lai vào kinh doanh) – danh mục chi tiết do PC duyệt.

**LOGIC / DATA / WORKFLOW:** `lgl` điều kiện cổng + `ConditionKind`; hồ sơ được xác minh 4 mắt (`lgl.document.verify`, đề nghị nâng Critical – LD-054).

**BUSINESS RULE:** CR-03, CR-20 (xác minh 4 mắt).

**CONFIGURATION:** Mẫu điều kiện theo loại dự án / sản phẩm; phạm vi dự án.

**PERMISSION:** Đổi loại điều kiện `LEGAL_MANDATORY` → `INTERNAL` = quyền Critical + PC.

**EXCEPTION:** Văn bản bị thu hồi → cổng hạ ngay (ADR-115, đã có).

**CROSS-MODULE IMPACT:** Pháp lý, Sản phẩm, Bán hàng, HĐ.

**IMPLEMENTATION GUIDANCE:** Thêm cột `ConditionKind` (mặc định `LEGAL_MANDATORY` → an toàn với dữ liệu cũ) qua migration + rollback.

**ACCEPTANCE CRITERIA:** Thiếu điều kiện `LEGAL_MANDATORY` → không mở được cổng DEPOSIT; thiếu `INTERNAL` → mở được với cảnh báo khi cấu hình WARN.

**CONFIDENCE:** High. **OPEN QUESTIONS:** Danh mục hồ sơ theo từng loại sản phẩm (PC) – OI-03.

---

## LD-011 – Mức cổng hiệu lực là RESTRICT lõi cho điều kiện pháp lý (LC-0403, LC-1109)

**KẾT LUẬN:** Xử lý mâu thuẫn A03 (Sản phẩm muốn WARN để không chặn bán) và A04 (Pháp lý muốn chặn): **thiếu điều kiện `LEGAL_MANDATORY` → luôn chặn
(RESTRICT), không cấu hình được**; thiếu điều kiện `INTERNAL` → hành động theo cấu hình (ALLOW / WARN / REQUIRE_APPROVAL / BLOCK). Mọi điểm vào
(Sản phẩm mở bán, Bán hàng giữ chỗ / cọc, HĐ lập / ký) **phải gọi `ISalesGateEligibility`** – không module nào tự kiểm.

**CƠ SỞ:** Thứ tự ưu tiên: pháp luật > linh hoạt > UX.

**LOGIC:** `ISalesGateEligibility` (đã có, `LegalCompliance.cs`) trả `EffectiveLevel` (CLOSED < HOLD < DEPOSIT < CONTRACT, theo phân khu) +
`Problems`; đã cấm miễn trừ mục bắt buộc theo luật. **Điểm phải sửa:** `LGL_EXPIRY_ALERT_DAYS.onLapse = WARN` hiện cho phép giữ mức cổng khi hồ sơ
hết hạn (`LapsePolicy`, BQ-38/79) – theo quyết định này WARN chỉ được áp cho hồ sơ `INTERNAL`; hồ sơ `LEGAL_MANDATORY` hết hạn luôn hạ cổng.
Bổ sung phân loại thiếu theo `ConditionKind`.

**WORKFLOW / DATA:** Không thêm bảng.

**BUSINESS RULE:** CR-03.

**CONFIGURATION:** `LGL_GATE_INTERNAL_ACTION` (phạm vi dự án); `LGL_EXPIRY_ALERT_DAYS.onLapse` chỉ tác động hồ sơ `INTERNAL`.

**PERMISSION:** Không quyền nào vượt được RESTRICT pháp lý (kể cả quản trị, kể cả AI).

**EXCEPTION:** Không.

**CROSS-MODULE IMPACT:** Pháp lý (chủ), Sản phẩm, Bán hàng, HĐ.

**IMPLEMENTATION GUIDANCE:** Rà mọi điểm vào; thêm test kiến trúc / tích hợp "mọi endpoint tạo HOLD / DEPOSIT / CONTRACT đi qua gate".

**ACCEPTANCE CRITERIA:** Cổng thiếu hồ sơ pháp lý → giữ chỗ, cọc, lập HĐ đều bị từ chối với cùng mã lỗi.

**CONFIDENCE:** High. **OPEN QUESTIONS:** Không.

---

## LD-012 – Cảnh báo hết hạn giấy tờ (LC-0405)

**KẾT LUẬN:** Pháp lý cảnh báo trước hạn theo bậc (mặc định 90 / 30 / 7 ngày, cấu hình được); **khi hết hạn thật** mới hạ cổng (tự động, có lịch sử).
Cảnh báo không chặn; hết hạn thì áp LD-011.

**CƠ SỞ:** Cảnh báo sớm để gia hạn, tránh dừng bán đột ngột.

**WORKFLOW:** Job hằng ngày → việc + thông báo cho người phụ trách hồ sơ, trưởng Pháp lý, người bán đang giữ chỗ (bậc 7 ngày).

**DATA MODEL:** Có "Bảng rủi ro pháp lý" (`/app/legal-risk`, A04).

**CONFIGURATION:** `LGL_EXPIRY_ALERT_DAYS` = [90, 30, 7].

**PERMISSION:** `lgl.risk.view`.

**EXCEPTION:** Văn bản không có ngày hết hạn → không cảnh báo, nhưng có ngày rà soát định kỳ.

**CROSS-MODULE IMPACT:** Pháp lý, Bán hàng, Thông báo.

**IMPLEMENTATION GUIDANCE:** Đã có phần lớn; bổ sung bậc cấu hình.

**ACCEPTANCE CRITERIA:** Văn bản hết hạn hôm nay → cổng hạ trong một chu kỳ job; giao dịch đã ký không bị ảnh hưởng.

**CONFIDENCE:** High. **OPEN QUESTIONS:** Không.

---

## LD-022 – Lãi chậm trả: theo dõi hay ghi nhận công nợ (LC-0606)

**KẾT LUẬN:** Hai chế độ cấu hình: `TRACK_ONLY` (mặc định – tính và hiển thị, không tạo công nợ) và `RECEIVABLE_ON_ISSUE` (tạo công nợ khi **phát hành
thông báo phạt / lãi** có duyệt). Lãi luôn ≤ trần `LATE_INTEREST_AGREED_MAX_PCT_YEAR` (20 %/năm, BLDS 2015 Điều 357, 468 – đã seed V159) và theo
mức trong HĐ đã chụp.

**CƠ SỞ:** Ghi nhận thu nhập từ lãi phạt khi chưa chắc thu được là vấn đề kế toán → KTT chọn chế độ (Proposed phần kế toán).

**WORKFLOW:** Tính hằng ngày → Thông báo nháp → Duyệt → Phát hành → (chế độ 2) công nợ → Thu / Miễn giảm (duyệt).

**DATA MODEL:** Có `col.PenaltyPolicy`, `PenaltyNotices`.

**CONFIGURATION:** `COL_LATE_INTEREST_MODE`.

**PERMISSION:** Miễn giảm lãi = Sensitive + duyệt.

**EXCEPTION:** Chậm do CĐT (chậm bàn giao) → không tính lãi khách; xử lý theo HĐ.

**CROSS-MODULE IMPACT:** Thu tiền, Kế toán, Cổng KH.

**IMPLEMENTATION GUIDANCE:** Đã có tính lãi và trần; chế độ ghi nhận chờ KTT.

**ACCEPTANCE CRITERIA:** Chính sách 25 %/năm → từ chối; chế độ TRACK_ONLY → không sinh công nợ.

**CONFIDENCE:** High (trần); Medium (kế toán). **OPEN QUESTIONS:** OI-05.

---

## LD-024 – Thuế GTGT, tạm ứng, thu hồi tạm ứng, giữ lại bảo hành trong HĐ nhà thầu (LC-0701..0704)

**KẾT LUẬN:** Giá trị HĐ nhà thầu lưu **trước thuế + thuế GTGT tách riêng**; đợt thanh toán = khối lượng nghiệm thu − thu hồi tạm ứng (theo tỷ lệ HĐ)
− giữ lại bảo hành (theo tỷ lệ HĐ); thanh toán chỉ khi có **hóa đơn hợp lệ** (trừ tạm ứng có bảo lãnh). Số tỷ lệ lấy từ HĐ, không mặc định.

**CƠ SỞ:** Thông lệ HĐ xây dựng (NĐ 37/2015/NĐ-CP và sửa đổi – PC/KTT xác nhận phiên bản đang hiệu lực); kiểm soát chi [N].

**WORKFLOW:** HĐ (duyệt LD-025) → Tạm ứng → Nghiệm thu đợt → Đề nghị thanh toán (tính trừ) → Duyệt → Chi → Quyết toán → Hoàn giữ lại sau bảo hành.

**DATA MODEL:** Có `cst` HĐ nhà thầu (A07); thêm các tỷ lệ trên HĐ nếu thiếu.

**CONFIGURATION:** Không mặc định tỷ lệ; bắt buộc nhập theo HĐ.

**PERMISSION:** Nghiệm thu 2 người (đã có), duyệt chi theo Tài chính.

**EXCEPTION:** Thanh toán khi chưa có hóa đơn → chỉ tạm ứng, đánh dấu chờ hóa đơn.

**CROSS-MODULE IMPACT:** Xây dựng, Ngân sách (LD-020), Tài chính, Kế toán.

**IMPLEMENTATION GUIDANCE:** Công thức thanh toán đợt dùng Formula engine (có phiên bản, mô phỏng).

**ACCEPTANCE CRITERIA:** HĐ 1 tỷ, tạm ứng 10 %, thu hồi 10 %/đợt, giữ lại 5 %; nghiệm thu 200 tr → đề nghị 200 − 20 − 10 = 170 tr (trước thuế).

**CONFIDENCE:** Medium. **OPEN QUESTIONS:** OI-06 (văn bản HĐ xây dựng đang hiệu lực).

---

## LD-053 – Mức cô lập giao dịch đọc (RCSI) (LC-0903)

**KẾT LUẬN:** Bật READ_COMMITTED_SNAPSHOT trên CSDL mới (SQL 2019/2022) để báo cáo không khóa ghi; **không** dựa vào snapshot cho kiểm tra trùng – kiểm
trùng luôn dựa vào **chỉ mục duy nhất** (LD-001). Bật trên CSDL đang chạy = thay đổi production → **cần IT duyệt và cửa sổ bảo trì** (Proposed).

**CƠ SỞ:** Ràng buộc: "Không tự ý thay đổi database production".

**IMPLEMENTATION GUIDANCE:** Ghi vào hướng dẫn triển khai; SQL 2014 hỗ trợ RCSI nhưng cần kiểm tải tempdb.

**ACCEPTANCE CRITERIA:** Test đồng thời giữ chỗ vẫn pass khi bật RCSI.

**CONFIDENCE:** Medium. **OPEN QUESTIONS:** OI-08.

---

## LD-054 – Step-up cho 6 quyền Critical còn thiếu (LC-0904)

**KẾT LUẬN (Proposed – IT / An toàn thông tin duyệt):** Thêm step-up cho `ast.disposal.approve`, `bud.budget.approve`, `ivm.case.approve`,
`pur.acceptance.approve`, `pur.request.approve`, `rpt.target.approve`; nâng `hdo.defect.verify`, `lgl.document.verify` lên Critical (hai quyền
duyệt/xác nhận chưa ở mức Critical – 10_PERMISSION_MATRIX).

**CƠ SỞ:** Nhất quán: mọi quyền duyệt Critical cần xác thực lại. Đây là thay đổi logic quyền → theo ràng buộc UI "không tự ý thay đổi Permission Logic"
nên **chỉ đề xuất**, không tự làm.

**ACCEPTANCE CRITERIA:** Sau khi duyệt: 10_PERMISSION_MATRIX báo "Critical không step-up: 0".

**CONFIDENCE:** High. **OPEN QUESTIONS:** Có thao tác hàng loạt của hệ thống nào dùng các quyền này không (chủ phân hệ trả lời).

---

## Giải quyết mâu thuẫn giữa các Agent

| # | Mâu thuẫn | Agent | Kết luận | LD |
|---|---|---|---|---|
| X-1 | "Booking" là trạng thái hay chứng từ có tiền | A05 vs thị trường | Không có tiền trước đủ điều kiện; BOOKED = đề nghị cọc chưa thu | LD-002 |
| X-2 | Mức cổng WARN hay RESTRICT | A03 vs A04 | LEGAL_MANDATORY = RESTRICT lõi; INTERNAL cấu hình | LD-011 |
| X-3 | Định nghĩa "đã dùng ngân sách" | A06 vs A07 | Budget − max(Committed, Actual) | LD-020 |
| X-4 | Ai đổi trạng thái căn | A03 vs A05 | Property sở hữu; Sales yêu cầu qua Contracts | LD-005 |
| X-5 | Chuyển nhượng HĐ: HĐ hay Bán hàng sở hữu | A04 vs A06 | Contract sở hữu; Proposed chờ PC | LD-013 |
| X-6 | Thanh lý / hoàn tiền ở Bán hàng hay Tài chính | A05 vs A06 | Bán hàng lập quyết toán, Tài chính chi | LD-004 |
| X-7 | Hoa hồng tự chi hay qua Tài chính | A05 vs A06 | Qua `fin.PaymentRequest` | LD-008 |

## Nguồn pháp luật đã tra (thứ cấp, 21/12/2026)

1. luatvietnam.vn – "Từ 2025 không đặt cọc mua nhà hình thành trong tương lai quá 5 % giá bán".
2. tapchicongthuong.vn – "Chủ đầu tư chỉ được thu tiền đặt cọc không quá 5 % giá bán".
3. lsvn.vn – "Tiến độ thanh toán đối với hợp đồng mua nhà ở hình thành trong tương lai từ 01/01/2025".
4. hatinh.gov.vn – "04 luật có hiệu lực thi hành từ ngày 01/8/2024" (Luật 43/2024/QH15 đưa hiệu lực sớm).
5. luatminhkhue.vn – chuyển nhượng HĐ mua nhà hình thành trong tương lai.
6. thanhnien.vn, moneyf.vn – tin về dự thảo / luật KDBĐS mới năm 2026 (**chưa xác minh** văn bản, ngày thông qua và ngày hiệu lực).
