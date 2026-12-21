# QUYẾT ĐỊNH VỀ WORKFLOW VÀ VÒNG ĐỜI NGHIỆP VỤ

> Agent 11 · 21/12/2026 · Mỗi quyết định theo mẫu chuẩn (PHẦN VII). Trạng thái xem `BUSINESS_DECISION_LOG.md`.
> Viết tắt: CĐT chủ đầu tư; KTT kế toán trưởng; PC pháp chế; [L] pháp luật, [N] kiểm soát nội bộ, [K] lựa chọn kinh doanh.

---

## LD-001 – Chống giữ chỗ trùng (Question LC-1105, mẫu LC-001 của đề bài)

**KẾT LUẬN:** Phương án **C** – giữ chỗ tạm thời có thời hạn, khóa căn **ngay khi tạo giữ chỗ** (không đợi duyệt). Nếu doanh nghiệp cấu hình "giữ
chỗ cần duyệt" thì căn vẫn bị khóa trong lúc chờ duyệt (trạng thái HOLD chờ duyệt) – không bao giờ để hai người cùng giữ một căn (loại phương án B).

**CƠ SỞ NGHIỆP VỤ:** Giữ chỗ là cam kết với khách "căn này đang dành cho anh/chị". Cho hai người cùng giữ rồi mới chọn một là hứa trùng – rủi ro uy
tín và tranh chấp. Phương án A không có hạn làm "giam" hàng.

**LOGIC ĐỀ XUẤT:** Tạo giữ chỗ = một transaction CSDL: kiểm căn AVAILABLE + cổng ≥ HOLD + giới hạn số giữ chỗ / người bán / đại lý → ghi
`sal.Transaction` (HOLD, `IsActive = 1`) + `sal.Hold` (hết hạn = now + `durationHours`) + căn HOLD. Chỉ mục duy nhất `PropertyId WHERE IsActive = 1`
bảo đảm người thứ hai thất bại (409, không 500). Job `HoldExpirer` hết hạn → giao dịch EXPIRED, căn về AVAILABLE.

**WORKFLOW:** Chọn căn → Giữ chỗ (khóa) → [duyệt nếu cấu hình] → Gia hạn (≤ `maxExtensions`) → Đặt cọc (chuyển tiếp) | Hết hạn | Nhả.

**DATA MODEL:** Có sẵn: `sal.Transaction`, `sal.Hold` (ACTIVE, CONVERTED, EXPIRED, RELEASED), lịch sử trạng thái. Thêm (khi làm hàng chờ):
`sal.HoldQueue` (thứ tự, khách, người bán, hết hạn chờ).

**BUSINESS RULE:** CR-01, CR-02, CR-03. Quyền ưu tiên = **ai ghi trước vào CSDL** (theo thời điểm commit); không có ưu tiên theo chức danh.

**CONFIGURATION (`SAL_HOLD_POLICY`, phạm vi pháp nhân / dự án):** `durationHours` (1–720), `maxActivePerSale`, `maxActivePerAgency`,
`extensionHours`, `maxExtensions`, `queueEnabled` (chưa hỗ trợ), `allowMoney` (xem LD-002), **mới:** `requireApproval` (workflow chứng từ HOLD).

**PERMISSION:** `sal.transaction.hold` (người bán, đại lý qua cổng), gia hạn / nhả theo quyền hiện có; duyệt giữ chỗ (khi bật) = quyền mới `sal.hold.approve` (mới).

**EXCEPTION:** Giữ chỗ hết hạn đúng lúc đang đặt cọc → cọc thất bại có mã, người bán giữ lại nếu căn còn trống. Đại lý mất quyền phân phối → giữ chỗ
của đại lý không gia hạn được, hết hạn tự nhiên. Căn bị tạm ngưng khi đang giữ → không cho tạm ngưng (CR-02) trừ lệnh phong tỏa pháp lý (LD-014).

**CROSS-MODULE IMPACT:** Sản phẩm (trạng thái căn), Pháp lý (mức cổng), Đại lý (giỏ hàng), CRM (giai đoạn cơ hội HOLD).

**IMPLEMENTATION GUIDANCE:** Đã có. Việc thêm: `requireApproval` → đăng ký loại chứng từ workflow `SAL_HOLD`, giữ chỗ ở trạng thái HOLD +
`Hold.ApprovalStatus`, hết hạn tính từ lúc tạo (không gia hạn ngầm khi chờ duyệt).

**ACCEPTANCE CRITERIA:** Hai người giữ cùng căn đồng thời → đúng một thành công, người kia 409 (đã có: T-A09-04). Hết hạn → căn AVAILABLE trong một
chu kỳ job. Có `requireApproval`: căn không giữ được bởi người thứ hai trong khi chờ duyệt.

**CONFIDENCE:** High. **OPEN QUESTIONS:** Hàng chờ (queue) có cần không và quy tắc thông báo người kế tiếp (BQ-271 mở rộng).

---

## LD-003 – Cọc quá hạn (LC-0503, BQ-275)

**KẾT LUẬN:** Tách hai trường hợp. (1) **Cọc chưa thu tiền quá hạn nộp** (`BOOKED`, quá `daysToPay` + ân hạn): hệ thống **tự hủy** đề nghị cọc, giao
dịch EXPIRED, căn về AVAILABLE – an toàn vì chưa có tiền. (2) **Cọc đã thu nhưng quá hạn ký HĐ** (`DEPOSITED`, quá `daysToSignContract`): **không
bao giờ tự hủy**; tạo việc + cảnh báo leo thang; xử lý bằng hủy có tiền (LD-004) hoặc gia hạn có duyệt.

**CƠ SỞ:** Tự động chỉ được khi không có tiền và không có quyền lợi pháp lý phát sinh; khi đã nhận cọc, việc mất cọc / hoàn cọc là quyết định có hậu
quả pháp lý [L] và phải có người chịu trách nhiệm.

**WORKFLOW:** BOOKED → (quá hạn + ân hạn) → EXPIRED tự động (job, ghi lịch sử "SYSTEM: quá hạn nộp cọc"). DEPOSITED → (quá hạn ký) → cờ
`isSignOverdue` + việc cho người bán & trưởng phòng → [Gia hạn ký (duyệt)] | [Hủy có tiền LD-004].

**DATA MODEL:** `sal.Deposit.DueDate`, `SignContractBy` (có). Thêm: `sal.DepositExtension` (ngày cũ, ngày mới, lý do, người duyệt).

**CONFIGURATION (`SAL_DEPOSIT_POLICY`):** thêm `paymentGraceHours` (mặc định 0), `autoExpireUnpaid` (mặc định **true**), `signExtensionMaxDays`.

**PERMISSION:** gia hạn ký = `sal.deposit.extend` (mới) (Sensitive, người duyệt ≠ người lập).

**EXCEPTION:** Có phiếu thu đang chờ xác nhận cho cọc đó → không tự hủy (chờ thủ quỹ). Thu một phần → coi như đã có tiền (nhánh 2).

**CROSS-MODULE:** Thu tiền (kiểm phiếu chờ), Sản phẩm, CRM (cơ hội lùi về OPPORTUNITY), Thông báo.

**IMPLEMENTATION:** Mở rộng `HoldExpirer` thành job hết hạn chung; kiểm `col` không có phiếu chờ / tiền đã thu qua `IDepositCollection`.

**ACCEPTANCE:** BOOKED quá hạn không tiền → EXPIRED, căn AVAILABLE; BOOKED có phiếu chờ → giữ nguyên; DEPOSITED quá hạn ký → không đổi trạng thái, có việc.

**CONFIDENCE:** High. **OPEN:** Số giờ ân hạn mặc định của từng doanh nghiệp.

---

## LD-004 – Hủy giao dịch đã thu tiền, chấm dứt và thanh lý HĐ (LC-0501, LC-0605; BQ-96, BQ-260)

**KẾT LUẬN:** Một quy trình **"Quyết toán chấm dứt"** dùng chung cho mọi trường hợp có tiền: hủy trước HĐ (đã cọc), chấm dứt HĐ, thanh lý HĐ. Số tiền
**tính từ dữ liệu**: tiền đã thu (Thu tiền) – khoản phạt / mất cọc **theo điều khoản đã chụp trong thỏa thuận cọc / HĐ** – khoản đã hoàn = số phải
hoàn. Duyệt 4 mắt có xác thực lại; hoàn tiền qua `fin.Refund`; căn trả về kho theo `PROP_RERELEASE_POLICY`.

**CƠ SỞ:** Điều khoản phạt / mất cọc là thỏa thuận dân sự trong văn bản đã ký [L+K], không phải tham số chọn lúc hủy. Hệ thống không được tự quyết số
tiền; chỉ tính đề xuất từ điều khoản và để người có thẩm quyền duyệt.

**LOGIC:**
1. Lập đề nghị: chọn **loại chấm dứt** (danh mục cấu hình: KHÁCH_VI_PHẠM, CĐT_VI_PHẠM, THỎA_THUẬN, BẤT_KHẢ_KHÁNG, CHUYỂN_NHƯỢNG_THAY_THẾ…), lý do,
   ngày hiệu lực.
2. Hệ thống lập **bảng quyết toán**: đã thu theo từng đợt (gốc, VAT, phí bảo trì, lãi phạt đã thu), phạt / mất cọc theo điều khoản đã chụp (công
   thức `TERMINATION_SETTLEMENT` nếu tenant cấu hình, có ảnh chụp kết quả), khoản giữ lại khác, số phải hoàn / phải thu thêm.
3. Điều chỉnh tay → bắt buộc lý do + hiển thị chênh lệch so với đề xuất.
4. Duyệt (workflow `SAL_TERMINATION` theo giá trị; PC kiểm nếu cấu hình).
5. Khi duyệt: giao dịch → CANCELLED (trước HĐ) / TERMINATED (sau HĐ); HĐ → TERMINATED (hoặc LIQUIDATED khi thanh lý hoàn tất nghĩa vụ); lịch thu đợt
   chưa đến hạn → hủy (đợt đã có tiền giữ nguyên lịch sử); cọc → REFUND_PENDING / FORFEITED; tạo `fin.Refund` (Kế toán chi).
6. Hoàn xong → cọc REFUNDED; HĐ ghi ngày hoàn tất quyết toán.
7. Căn: cấu hình `releaseTiming` = NGAY_KHI_DUYỆT | SAU_KHI_HOÀN_TIỀN (mặc định **sau khi hoàn tiền** – an toàn khi có khiếu nại).

**WORKFLOW:** Đề nghị → Bảng quyết toán → [PC] → Duyệt → Hoàn tiền / thu thêm → Đóng; song song: hóa đơn điều chỉnh (KTT).

**DATA MODEL (mới):** `sal.TerminationRequest` (loại, lý do, ngày, giao dịch, HĐ, trạng thái, workflow), `sal.TerminationSettlementLine` (loại dòng,
nguồn, số đề xuất, số duyệt, căn cứ điều khoản), liên kết `fin.Refund.SourceType = 'SAL_TERMINATION'`.

**BUSINESS RULE:** CR-11, CR-15, CR-20; không hủy lịch sử thu; tổng hoàn ≤ tổng đã thu – khoản giữ lại.

**CONFIGURATION:** danh mục loại chấm dứt; công thức quyết toán theo loại (Lớp 2, có mô phỏng); `releaseTiming`; người duyệt theo ngưỡng.

**PERMISSION:** `sal.termination.create` (mới) (Sensitive), `sal.termination.approve` (mới) (Critical, step-up, human-only).

**EXCEPTION:** Khách đã chuyển nhượng HĐ (LD-013) → quyết toán với bên nhận. HĐ đang thế chấp ngân hàng / có bảo lãnh → chặn đến khi có xác nhận giải
chấp (cờ PC). Đã bàn giao → chấm dứt cần thu hồi căn (bàn giao ngược) – ngoài phạm vi lát đầu, chặn có mã.

**CROSS-MODULE:** Bán hàng (chủ), Hợp đồng (trạng thái HĐ), Thu tiền (lịch, đã thu), Tài chính (hoàn), Kế toán (bút toán đảo / điều chỉnh), Sản phẩm,
Đại lý (thu hồi hoa hồng nếu chính sách có – LD-008), CRM.

**IMPLEMENTATION:** Lát 1: hủy trước HĐ có tiền (mở rộng `CancellationService`, đang từ chối khi có tiền). Lát 2: chấm dứt / thanh lý HĐ (Hợp đồng gọi
`ISalesContracting.MarkTerminatedAsync`).

**ACCEPTANCE:** Hủy có 100 tr đã thu, điều khoản mất cọc 50 % → đề xuất hoàn 50 tr; duyệt → Refund 50 tr, cọc REFUND_PENDING → REFUNDED sau chi; căn
AVAILABLE sau hoàn; lịch sử thu không đổi; người lập không tự duyệt.

**CONFIDENCE:** High (quy trình); **Low** (tỷ lệ phạt mặc định – không đặt mặc định). **OPEN:** BQ-260 (danh mục loại, người duyệt), hóa đơn điều chỉnh (KTT).

---

## LD-007 – Phân bổ lead, cơ hội WON, phễu (LC-0505, 0508, 0509)

**KẾT LUẬN:** (a) Phân bổ lead: **thủ công mặc định**; quy tắc tự động là cấu hình `CRM_LEAD_ASSIGNMENT` (NONE | ROUND_ROBIN | THEO_DỰ_ÁN | THEO_TẢI)
– làm sau. (b) Cơ hội tự **WON khi HĐ ký** (mặc định bật, tắt được bằng `CRM_OPPORTUNITY_AUTO_WON`); đổi căn: cơ hội giữ giai đoạn DEPOSIT. (c) Phễu
theo **sự kiện trong kỳ** (đã có); cohort là báo cáo bổ sung.

**CƠ SỞ:** Cơ hội thắng khi có cam kết pháp lý (HĐ ký) – trước đó cọc vẫn có thể hủy. Đổi căn không đổi nhu cầu của khách.

**DATA / RULE:** `IOpportunityDeals` nhận sự kiện `ContractSigned` → WON (nếu cấu hình) với `ClosedReason = CONTRACT_SIGNED`. Không lùi cơ hội WON khi
HĐ chấm dứt; tạo cơ hội mới nếu khách mua tiếp.

**PERMISSION:** như CRM hiện có. **EXCEPTION:** Nhiều giao dịch cho một cơ hội: WON khi HĐ đầu tiên ký.

**ACCEPTANCE:** Ký HĐ → cơ hội WON; tắt cấu hình → giữ nguyên; đổi căn → vẫn DEPOSIT. **CONFIDENCE:** High.

---

## LD-013 – Chuyển nhượng hợp đồng mua bán (LC-0305, 0407, 0603; BQ-258)

**KẾT LUẬN:** Quy trình **chuyển nhượng HĐ** riêng (không phải hủy + bán lại): HĐ giữ nguyên số và lịch sử, đổi **bên mua** từ ngày hiệu lực qua văn
bản chuyển nhượng được CĐT xác nhận; tiền đã thu, công nợ đợt, lãi phạt chưa thu đi theo HĐ sang bên nhận. Trạng thái: **Proposed** chờ PC xác nhận điều
kiện pháp luật.

**CƠ SỞ [L] (nguồn thứ cấp, PC đối chiếu):** Điều 49–50 Luật KDBĐS 2023 + Điều 13 Nghị định 96/2024: được chuyển nhượng HĐ mua bán nhà ở hình thành
trong tương lai khi hồ sơ cấp GCN **chưa nộp**, HĐ không tranh chấp, nhà không bị kê biên; văn bản chuyển nhượng có xác nhận của CĐT; công chứng tùy bên
(không bắt buộc khi một bên là doanh nghiệp KDBĐS – cần xác minh).

**LOGIC / WORKFLOW:** Đề nghị chuyển nhượng (bên chuyển, bên nhận – khách mới qua CRM, kiểm định danh) → kiểm điều kiện tự động (chưa nộp hồ sơ GCN,
không cờ phong tỏa LD-014, không nợ quá hạn nếu cấu hình) → thu phí chuyển nhượng (nếu chính sách có; khoản thu riêng) → PC kiểm văn bản → CĐT xác nhận
(duyệt 4 mắt) → hiệu lực: `ctr.ContractParty` ghi bên mới từ ngày, bên cũ kết thúc; lịch thu chuyển người nộp; hóa đơn các đợt sau xuất cho bên nhận.

**DATA MODEL (mới):** `ctr.ContractTransfer` (bên chuyển, bên nhận, ngày, phí, văn bản, công chứng có/không, trạng thái), lịch sử bên của HĐ theo khoảng
hiệu lực (không ghi đè).

**CONFIGURATION:** phí chuyển nhượng (số tiền / %), yêu cầu thanh toán đủ đến hạn trước khi chuyển, danh mục giấy tờ.

**PERMISSION:** `ctr.transfer.create` (mới), `ctr.transfer.approve` (mới) (Critical, step-up).

**EXCEPTION:** Đã nộp hồ sơ cấp GCN → chặn (`CTR_TRANSFER_CERT_FILED`). Bên nhận là người nước ngoài → kiểm điều kiện sở hữu (PC).

**CROSS-MODULE:** Hợp đồng (chủ), CRM, Thu tiền, Kế toán (công nợ theo khách), Pháp lý (hồ sơ), Bàn giao (người nhận bàn giao).

**ACCEPTANCE:** Chuyển HĐ đã thu 30 % → bên nhận thấy đã thu 30 %, đợt sau thu từ bên nhận; báo cáo công nợ theo khách tách đúng ngày.

**CONFIDENCE:** Medium (pháp lý chưa xác minh văn bản gốc). **OPEN:** BQ-258; xin PC văn bản gốc + mẫu.

---

## LD-014 – Phong tỏa pháp lý căn đã bán (tranh chấp, kê biên) (LC-0301, BQ-270)

**KẾT LUẬN:** Thêm **lệnh phong tỏa** (legal hold) trên căn / giao dịch, do PC lập, người thứ hai duyệt; gỡ cũng 4 mắt. Khi phong tỏa: **chặn** chuyển
nhượng HĐ, đổi căn, bàn giao, ký phụ lục, hoàn tiền; **không chặn** nhận tiền khách nộp (từ chối nhận tiền gây tranh chấp thêm) nhưng phiếu thu được
gắn cờ cảnh báo.

**CƠ SỞ:** Lệnh của cơ quan có thẩm quyền hoặc tranh chấp đang giải quyết [L] → doanh nghiệp phải ngưng các thao tác chuyển quyền / giao tài sản.

**DATA:** `prop.LegalHold` (đối tượng, căn cứ, văn bản, từ ngày, đến ngày / gỡ, người lập, người duyệt). **CONFIGURATION:** danh sách thao tác bị chặn
(mặc định như trên; không bỏ được chặn chuyển nhượng và bàn giao). **PERMISSION:** `lgl.hold.manage` (mới) (Critical).

**CROSS-MODULE:** Sản phẩm, Bán, Hợp đồng, Bàn giao, Tài chính (hoàn), Thu tiền (cờ). **ACCEPTANCE:** Căn bị phong tỏa → bàn giao trả 422
`LEGAL_HOLD_ACTIVE`; thu tiền vẫn được, phiếu có cờ. **CONFIDENCE:** High. **OPEN:** Ai được lập (PC hay cả GĐ dự án).

---

## LD-015 – Khóa, tạm ngưng, mở khóa căn (LC-0302, 0303, 0308; A03-L2)

**KẾT LUẬN:** (a) **Mở khóa / tiếp tục** phải đi qua cùng guard như mở bán: cổng ≥ HOLD và có giá hiệu lực; nếu không đủ → căn về READY_FOR_SALE (không
về AVAILABLE). Đây là quy tắc lõi CR-04 – **Approved, phải triển khai** (A03 chủ). (b) Cổng đóng / bảng giá ngừng **không tự đổi** trạng thái căn đang
AVAILABLE (tránh thay đổi hàng loạt ngầm) nhưng **chặn giữ chỗ** (đã có) và hiển thị cảnh báo trên bảng hàng. (c) Khóa / tạm ngưng: có `reviewDate`
tùy chọn + nhắc; lý do theo **danh mục mã** (cấu hình) + ghi chú. (d) Tạm ngưng: một người có quyền nhạy cảm là đủ (mặc định); 4 mắt là cấu hình.

**CƠ SỞ:** Nhất quán "mọi đường vào trạng thái mở bán đều qua cùng một cổng".

**IMPLEMENTATION:** `PropertyStatusRules.CheckGuard` dùng chung cho READY_FOR_SALE→AVAILABLE, LOCKED→AVAILABLE, SUSPENDED→AVAILABLE; test A03-T19 chuyển
từ "Chưa chạy" thành test thật.

**ACCEPTANCE:** Mở khóa căn khi cổng CLOSED → 422; khi không có giá → 422. **CONFIDENCE:** High.

---

## LD-025 – Duyệt HĐ nhà thầu và phát sinh (LC-0705, 0706; BQ-278)

**KẾT LUẬN:** Thay "một người thứ hai" bằng **workflow engine theo ngưỡng giá trị** (loại chứng từ `PUR_CONTRACT`, `PUR_VARIATION`) – mặc định một cấp
(tương thích hiện tại). Phát sinh **không** được nghiệm thu / thanh toán trước khi duyệt (lõi, đã có). Phát sinh khẩn cấp: cho phép **lập + thi công**
có ghi nhận, nhưng giá trị chỉ vào cam kết / thanh toán sau duyệt.

**PERMISSION:** `pur.contract.approve` + bước workflow. **ACCEPTANCE:** Phát sinh 2 tỷ với ngưỡng cấp 2 = 1 tỷ → cần hai người duyệt. **CONFIDENCE:** High.

---

## LD-026 – Mốc thi công (LC-0708, 0709)

**KẾT LUẬN:** (a) Bảng ánh xạ cấu hình **loại mốc → trạng thái thi công của căn** + phạm vi (block / tầng / danh sách căn); xác nhận mốc (2 người, đã có)
cập nhật `ConstructionStatus` của các căn trong phạm vi qua interface của Sản phẩm, có lịch sử nguồn = mốc. (b) Mốc đã xác nhận **không thu hồi**; sai
sót sửa bằng **mốc điều chỉnh** (4 mắt, lý do) – đợt thu đã đến hạn **không** tự lùi; nếu cần lùi hạn dùng phụ lục / miễn giảm có duyệt.

**CROSS-MODULE:** Thi công, Sản phẩm, Thu tiền (đợt MILESTONE), Bàn giao (điều kiện AUTO "đã nghiệm thu kỹ thuật"). **CONFIDENCE:** High.

---

## LD-027 – Bảo hành (LC-0710, 0711; BQ-55, BQ-119, BQ-279)

**KẾT LUẬN:** Bảo hành **bắt đầu tại ngày hoàn tất bàn giao** của căn (HANDED_OVER) theo từng **hạng mục bảo hành** (kết cấu, thiết bị…), thời hạn
cấu hình theo loại sản phẩm; hệ thống ghi `WarrantyStatus = ACTIVE` + ngày hết hạn từng hạng mục. Lỗi tồn tại chưa khắc phục khi bàn giao **tự tạo phiếu
CSKH loại WARRANTY** (cấu hình bật / tắt, mặc định bật). Thời hạn tối thiểu theo luật: **Proposed** – PC đối chiếu Luật Nhà ở 2023 (không đặt mặc định).

**DATA:** `hdo.WarrantyItem` (căn, hạng mục, từ ngày, đến ngày, căn cứ). **CONFIGURATION:** `HDO_WARRANTY_TERMS` (hạng mục, tháng, loại sản phẩm) – fail-closed:
chưa cấu hình thì vẫn bàn giao được nhưng cảnh báo "chưa thiết lập bảo hành".

**ACCEPTANCE:** Bàn giao xong → hạng mục bảo hành có ngày; ticket WARRANTY ngoài hạn → cảnh báo hết hạn. **CONFIDENCE:** High (cơ chế), Low (số tháng).

---

## LD-040 – Trạng thái dự án và vòng đời (LC-0201, 0202, 0205; BQ-267, BQ-76)

**KẾT LUẬN:** Trạng thái dự án và giai đoạn vòng đời **độc lập** (không tự đổi nhau). Máy trạng thái của A02 (PRE_DEVELOPMENT → SELLING cho phép; cấm
HANDING_OVER → CANCELLED; COMPLETED chỉ sau HANDING_OVER) là **mặc định**, lưu ở quy tắc `PRJ_STATUS_TRANSITIONS` có phiên bản – doanh nghiệp cho thuê /
môi giới thu hẹp hoặc khai báo bộ chuyển riêng. Chuyển sang **COMPLETED** có **guard cấu hình**: danh sách điều kiện (bàn giao 100 %, không công nợ quá
hạn, quyết toán xong, không khiếu nại mở) – mặc định **cảnh báo**, doanh nghiệp bật **chặn**.

**CƠ SỞ:** Trạng thái là "dự án đang ở đâu với khách hàng / thị trường"; giai đoạn là "công việc phát triển". Một dự án có thể đang bán khi còn thi công.

**ACCEPTANCE:** Không cấu hình → chuyển COMPLETED có cảnh báo liệt kê điều kiện chưa đạt; cấu hình chặn → 422. **CONFIDENCE:** High.

---

## LD-041 – Giai đoạn: mẫu theo loại dự án, mở lại, 4 mắt (LC-0203, 0204, 0207)

**KẾT LUẬN:** Mẫu giai đoạn theo **loại dự án** (căn hộ, đất nền, KCN, nghỉ dưỡng, cho thuê) là dữ liệu mẫu tenant sửa được (Lớp 2). Giai đoạn đã
COMPLETED / CANCELLED **không mở lại**; sai sót → giai đoạn bổ sung có liên kết. Mỗi giai đoạn mẫu có cờ `requiresSecondApproval` – mẫu chuẩn bật cho
giai đoạn pháp lý (chủ trương đầu tư, quy hoạch 1/500, giấy phép xây dựng, đủ điều kiện kinh doanh). **CONFIDENCE:** High.
