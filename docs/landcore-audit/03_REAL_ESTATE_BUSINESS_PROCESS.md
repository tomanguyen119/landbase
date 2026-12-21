# 03 – Quy trình kinh doanh bất động sản: thực tế và hệ thống (Agent 08 – Workflow & Data)

> Báo cáo của Agent 08. Căn cứ: toàn bộ `src/Modules/*`, `database/model/landbase.model.mjs`, `docs/design/03-BUSINESS-PROCESSES.md`,
> `web/src/app/router.tsx`. Tài liệu đi kèm: `06_API_INTEGRATION_MAP.md` (liên thông), `07_BUSINESS_WORKFLOW_DIAGRAMS.md` (máy trạng thái),
> `08_DATA_FLOW_DIAGRAMS.md` (luồng dữ liệu), `workflows/*.md` (14 quy trình lớn). Dữ liệu sơ đồ trong ứng dụng:
> `web/src/platform/processes/catalog/*.ts` (ADR-119). Không sửa mã backend.

## 1. Nghiệp vụ hiện tại (as implemented)

Chuỗi giá trị của chủ đầu tư được hệ thống phủ thành 20 phân hệ, nối với nhau bằng **gọi đồng bộ qua `*.Contracts` trong cùng giao dịch SQL**.
Outbox chỉ dùng cho tự động hóa (thông báo / tin nhắn / tạo việc), không đồng bộ dữ liệu.

| Giai đoạn | Phân hệ | Bảng chính | Trạng thái | Catalogue |
|---|---|---|---|---|
| Tạo quỹ đất | Đất đai | `land.Parcel` | UNVERIFIED / VERIFIED / DISPUTED | `module.land` |
| Quyết định đầu tư | Đầu tư | `ivm.InvestmentCase` | DRAFT → PENDING_APPROVAL → APPROVED | `module.investment` |
| Pháp lý dự án | Pháp lý | `lgl.LegalDocument`, cổng mở bán | DRAFT → VERIFIED → SUPERSEDED/REVOKED | `module.legal`, `transaction.legal-document` |
| Thiết lập dự án | Dự án | `prj.Project`, `prj.Subdivision` | PLANNING … COMPLETED | `module.project` |
| Ngân sách | Ngân sách | `bud.Budget` | DRAFT → APPROVED → SUPERSEDED | `module.budget` |
| Mua sắm, thi công | Mua sắm, Thi công | `pur.*`, `ops.Milestone` | PR/PO, PLANNED → CONFIRMED | `module.procurement`, `module.construction`, `transaction.purchase-order` |
| Sản phẩm, giá | Sản phẩm | `prop.Property` (7 chiều), `prop.PriceList*` | SALES: NOT_RELEASED … CONTRACT_SIGNED | `module.property`, `module.pricing` |
| Marketing, khách | Marketing, CRM | `mkt.*`, `crm.*` | Lead, cơ hội | `module.marketing`, `module.crm` |
| Bán hàng | Bán hàng, Đại lý | `sal.Transaction`, `agy.*` | QUEUED … HANDED_OVER | `module.sales`, `module.agency`, `transaction.sales-transaction` |
| Hợp đồng | Hợp đồng | `ctr.Contract` | DRAFT → SIGNED | `module.contract`, `transaction.contract` |
| Thu tiền | Thu tiền | `col.*`, `pay.ReceiptVoucher` | NOT_DUE … PAID | `module.collection`, `transaction.receipt` |
| Chi, kế toán | Tài chính, Kế toán | `fin.*`, `gl.*` | PaymentRequest, JournalEntry | `module.finance`, `module.accounting`, `transaction.payment-request` |
| Bàn giao | Bàn giao | `hdo.*` | PENDING_ELIGIBILITY … HANDED_OVER | `module.handover`, `transaction.handover-item` |
| Sau bán | CSKH | `cs.Ticket` | NEW … CLOSED | `module.customer-service`, `transaction.ticket` |
| Nền tảng duyệt | Tài liệu & workflow | `wf.*`, `doc.*` | PENDING → APPROVED | `module.documents` |

## 2. Nghiệp vụ chuẩn (thực tế của chủ đầu tư) và đối chiếu

Bảng dưới mô tả trình tự thường gặp ở doanh nghiệp chủ đầu tư; **không phải quy định pháp luật** – các mốc pháp lý cụ thể
(điều kiện mở bán, tỷ lệ thu trước bàn giao, hồ sơ cấp GCN) là câu hỏi nghiệp vụ (mục 11), hệ thống để cấu hình.

| # | Bước thực tế | Tính chất | Hệ thống | Đánh giá |
|---|---|---|---|---|
| 1 | Tìm, thẩm định, xác minh pháp lý quỹ đất | Bắt buộc | Có (`land.parcel.verify`, hai người) | Đủ |
| 2 | Lập và duyệt phương án đầu tư | Bắt buộc (chủ đầu tư) | Có (`INVESTMENT_CASE`) | Duyệt xong không tạo dự án/ngân sách |
| 3 | Thành lập dự án, cơ cấu giai đoạn/phân khu | Bắt buộc | Có | Gán thửa vào dự án làm tay |
| 4 | Hồ sơ pháp lý dự án, đủ điều kiện mở bán | Bắt buộc | Có cổng mở bán 3 mức (HOLD/DEPOSIT/CONTRACT) | Thu hồi/hết hiệu lực không hạ cổng |
| 5 | Ngân sách tổng và theo hạng mục | Bắt buộc | Có (theo mã chi phí) | Không chặn ở PR/PO; không gồm chi thực tế |
| 6 | Mua sắm, đấu thầu, thi công | Song song với 7–12 | Có PR/PO/nhận hàng/hóa đơn; mốc tiến độ | Không có đấu thầu (giả định: ngoài phạm vi) |
| 7 | Nhập sản phẩm, bảng giá, chính sách | Bắt buộc | Có, có duyệt | Đủ |
| 8 | Marketing, nguồn khách | Tùy chọn | Có | Chi phí không sang ngân sách/sổ cái |
| 9 | Giữ chỗ / thiện chí | Tùy chọn | Có (QUEUED, HOLD, job hết hạn) | Đủ |
| 10 | Đặt cọc | Bắt buộc | Có | Không job hạn nộp cọc |
| 11 | Hợp đồng mua bán | Bắt buộc | Có (10 kiểm tra, pháp chế, duyệt, ký 2 người) | Không ký điện tử; không thanh lý/chấm dứt |
| 12 | Thu tiền theo tiến độ | Bắt buộc | Có (lịch, phân bổ, nhắc, quá hạn, phạt) | Phạt không thành khoản phải thu |
| 13 | Hủy / đổi căn / chuyển nhượng | Ngoại lệ | Hủy (trước thu tiền), đổi căn | Hủy sau thu tiền bị chặn; chuyển nhượng HĐ chưa có |
| 14 | Kế toán doanh thu, chi phí | Bắt buộc | Bút toán nháp từ chứng từ, ghi sổ hai người | Không ghi nhận doanh thu khi bàn giao |
| 15 | Bàn giao | Bắt buộc | Có đầy đủ (điều kiện, hẹn, kiểm tra, biên bản, tồn tại) | Không khởi động bảo hành |
| 16 | Cấp GCN cho khách | Bắt buộc (thực tế) | **Không có** | CERTIFIED không ai ghi |
| 17 | Bảo hành, CSKH, vận hành | Bắt buộc | Ticket | Không nối tồn tại bàn giao |
| 18 | Đóng dự án / quyết toán | Bắt buộc | Đổi trạng thái tay | Không điều kiện |

Bước **song song**: pháp lý (4) với ngân sách/mua sắm (5–6); bán hàng (9–12) với thi công (6); xác nhận phiếu thu với đối chiếu sao kê và bút toán.
Bước **ngoại lệ**: hết hạn giữ chỗ, hủy, đổi căn, chậm thanh toán/phạt, từ chối/hoãn bàn giao, thu hồi văn bản, đảo phiếu chi, trả lại trong duyệt.

## 3. Logic sai (đã xác nhận, có bằng chứng)

| # | Lỗi | Bằng chứng | Mức |
|---|---|---|---|
| L1 | Giao dịch đã thu cọc (DEPOSITED) không hủy được – nghiệp vụ thực tế hủy kèm hoàn/ phạt cọc | `src/Modules/Sales/LandBase.Modules.Sales/CancellationService.cs` (`SAL_CANCELLATION_REQUIRES_COLLECTION`); chiều SALES lại cho DEPOSITED→CANCELLED (`PropertyStatusRules.cs`) | H |
| L2 | Trạng thái dự án đổi tự do, không điều kiện | `ProjectService.ChangeStatusAsync` | M |
| L3 | Xóa mềm dự án chỉ kiểm tra còn sản phẩm | `IProjectDeletionGuard` chỉ Property cài đặt | M |
| L4 | Văn bản pháp lý EXPIRED chỉ tính khi đọc → cổng mở bán vẫn mở | `lgl` (không ghi EXPIRED) | M |

## 4. Chức năng thiếu

Thanh lý / chấm dứt HĐ; cấp GCN (CERTIFIED/COMPLETED); hoàn cọc gắn hủy; job hạn nộp cọc và hạn ký HĐ; job cảnh báo hết hiệu lực văn bản;
ghi nhận doanh thu khi bàn giao; khởi động bảo hành; chuyển nhượng HĐ; ký điện tử; API ngân hàng / tài khoản ảo; quy trình cho thuê (LEASED).

## 5. Dữ liệu thiếu

Chiều PAYMENT, LEGAL, WARRANTY của căn không được ghi; liên kết `hdo.Defect` ↔ `cs.Ticket`; liên kết `fin.Refund` ↔ hủy/thanh lý;
liên kết bảng kê hoa hồng ↔ `fin.PaymentRequest`; chi phí marketing ↔ mã chi phí ngân sách; `core.LegalEntityOwnership` có nhưng không dùng.

## 6. Trùng lặp

Giai đoạn cơ hội (HOLD/DEPOSIT/WON) vs trạng thái giao dịch; "đã trả" hoa hồng vs chi thực tế; tồn tại bàn giao vs ticket bảo hành;
tiến độ thi công vs trạng thái dự án / CONSTRUCTION của căn. Không phát hiện module trùng chức năng.

## 7. Vấn đề liên thông

Xem `06_API_INTEGRATION_MAP.md` §3 (47 liên kết: 28 OK, 2 thủ công, 10 đứt, 7 thiếu) và §4.

## 8. Rủi ro

| Rủi ro | Mức | Hệ quả |
|---|---|---|
| Hủy sau thu cọc bị chặn → xử lý ngoài hệ thống | H | Sổ công nợ và trạng thái căn sai lệch thực tế |
| Không ghi nhận doanh thu khi bàn giao | H | Báo cáo tài chính thiếu; kế toán làm tay |
| Trạng thái CSDL không ai ghi (CERTIFIED, LIQUIDATED, PAYMENT, LEGAL, WARRANTY) | H | Báo cáo theo các trạng thái này luôn rỗng / sai |
| Giao dịch treo BOOKED / quá hạn ký | M | Giữ căn không bán được |
| Cổng mở bán không hạ khi văn bản hết hiệu lực | M | Bán khi pháp lý không còn hiệu lực |
| Dữ liệu hai nơi (cơ hội, hoa hồng, tồn tại) | M | Số liệu mâu thuẫn |

## 9. Đề xuất và phần đã thực hiện

**Đã thực hiện (A08):**
- Catalogue quy trình cho Trung tâm quy trình nghiệp vụ trong ứng dụng (theo `web/src/platform/processes/types.ts`, không đổi kiểu):
  `web/src/platform/processes/catalog/{build,enterprise,modulesFront,modulesBack,transactions,index}.ts` – 37 quy trình 4 cấp
  (1 doanh nghiệp, 8 phòng ban, 20 phân hệ, 8 giao dịch). Mỗi bước: mục đích, người chịu trách nhiệm, đầu vào, thao tác, dữ liệu tạo/cập nhật,
  phân hệ tiếp theo, điều kiện hoàn thành, chứng từ, quyền, lỗi thường gặp, nguồn trong mã; ánh xạ trạng thái sống (`status`) cho bước giao dịch;
  chỗ đứt / giả định ghi ở `notes`. `processesForRoute(pathname)` trả quy trình của màn hình, cụ thể nhất trước.
- Test `web/src/platform/processes/catalog/catalog.test.ts` (265 test): id duy nhất; cạnh nối bước có thật; mọi bước đi được từ bắt đầu và tới
  kết thúc; route có trong `router.tsx`/`navigation.ts`; subprocess/children tồn tại; trạng thái có trong CHECK của mô hình; mã quyền có trong
  `*.Contracts`/`Authorization.cs`; file nguồn trích dẫn tồn tại; mọi quy trình đi tới được từ quy trình doanh nghiệp; mọi màn hình nghiệp vụ trong menu có sơ đồ.
- Tài liệu 03, 06, 07, 08, `workflows/` (14 file Mermaid), ADR-119 (`docs/design/adr-pending/ADR-119.md`).

**Đề xuất cho chủ module (không tự làm – ngoài phạm vi A08):** xem mục 12.

## 10. Test cases

| Test ID | Tiền điều kiện | Dữ liệu | Các bước | Kết quả mong đợi | Kết quả thực tế | Pass/Fail | Lỗi | Hướng xử lý |
|---|---|---|---|---|---|---|---|---|
| A08-T01 | catalogue build | 37 quy trình | `catalog.test.ts` › has unique process ids and the four levels | id duy nhất, đủ 4 cấp | Đạt | Pass | – | – |
| A08-T02 | | danh sách bắt buộc | › covers the required departments, modules and transaction flows | đủ 8 phòng ban, 20 phân hệ, 8 giao dịch | Đạt | Pass | – | – |
| A08-T03 | | mọi quy trình | › has unique step ids, one start, at least one end, and edges between existing steps | | Đạt | Pass | – | – |
| A08-T04 | | mọi quy trình | › connects every step: reachable from the start and able to reach an end | không bước mồ côi | Đạt | Pass | – | – |
| A08-T05 | `router.tsx`, `navigation.ts` | mọi route | › uses only real routes | | Đạt | Pass | – | – |
| A08-T06 | | children/subprocess | › links only existing processes | | Đạt | Pass | – | – |
| A08-T07 | file nguồn trong repo | `source` | › describes every business step and cites where it comes from | thao tác + điều kiện hoàn thành cho task/approval; file tồn tại | Lần đầu Fail (mục đích bước phòng ban quá ngắn) → sửa `enterprise.ts` → Đạt | Pass | mục đích "project", "crm" | đã sửa |
| A08-T08 | `landbase.model.mjs` | `status` | › maps live status only to values the database allows | | Đạt | Pass | – | – |
| A08-T09 | `*.Contracts`, `Authorization.cs` | `permissions` | › names only declared permission codes | | Đạt | Pass | – | – |
| A08-T10 | | enterprise.developer | › reaches every process from the enterprise flow | không quy trình rời | Đạt | Pass | – | – |
| A08-T11 | | `/app/contracts/12` … | › finds the processes of a screen, most specific first | giao dịch trước, doanh nghiệp cuối | Đạt | Pass | – | – |
| A08-T12 | menu | mọi mục menu nghiệp vụ | › gives every menu screen of a business module at least one process | | Đạt | Pass | – | – |
| A08-T13 | web | toàn bộ | `npx tsc -b` | 0 lỗi | exit 0, không lỗi | Pass | – | – |
| A08-T14 | web, máy dùng chung tải cao (load ~40–55) | toàn bộ | `npx vitest run --maxWorkers=2` | 0 lỗi | 1515/1526 đạt; 11 lỗi ở 5 file không do A08 sửa (10 × `Test timed out in 5000ms`, 1 × không tìm thấy option do hết giờ) | Fail (môi trường) | quá thời gian do tải máy | chạy lại 5 file đó |
| A08-T14b | như trên | 5 file lỗi ở T14 | `npx vitest run --maxWorkers=1 --testTimeout=120000` salesScreens, FinancePickers, InventoryPage, CustomerDetailPage, csPages | 0 lỗi | 23/23 đạt | Pass | – | – |
| A08-T14c | web | toàn bộ | `npx vite build` | build thành công | `✓ built in 5.83s`, exit 0 | Pass | – | – |
| A08-T15 | backend | luồng hủy sau thu cọc, doanh thu bàn giao | Kiểm thử tích hợp | | Chưa chạy – A08 không sửa backend; thuộc A05/A06/A07 | – | – | Yêu cầu mục 12 |

## 11. Giả định / Câu hỏi nghiệp vụ (đề nghị đưa vào BUSINESS_QUESTIONS.md)

1. **Hủy sau khi đã thu cọc:** hoàn toàn bộ, mất cọc, hay theo chính sách bán hàng? Ai duyệt? Hoàn qua `fin.Refund` nối với `TRANSACTION_CANCEL`?
2. **Thời điểm ghi nhận doanh thu** (khi bàn giao, khi ký biên bản, hay khi cấp GCN)? Kế toán trưởng quyết định – hệ thống không tự đặt.
3. **Bảo hành** bắt đầu từ ngày nào (biên bản bàn giao? nghiệm thu?), thời hạn theo loại sản phẩm (BQ-55)?
4. **Cấp GCN:** có cần theo dõi trong hệ thống (CERTIFIED/COMPLETED) và các bước hồ sơ (chiều LEGAL của căn) không?
5. **Hạn nộp cọc / hạn ký HĐ:** khi quá hạn thì tự hủy, cảnh báo, hay chỉ báo cáo?
6. **Văn bản pháp lý hết hiệu lực:** có tự hạ cổng mở bán không, hay chỉ cảnh báo người phụ trách?
7. **Phạt chậm thanh toán:** có ghi thành khoản phải thu (đợt phạt) để phân bổ tiền không?
8. **Hoa hồng đại lý:** chi qua đề nghị thanh toán (có kiểm tra ngân sách) thay cho đánh dấu tay?
9. **Giai đoạn cơ hội CRM** HOLD/DEPOSIT/WON: có suy ra từ giao dịch thay vì nhập tay?
10. **Điều kiện chuyển trạng thái dự án** (ví dụ SELLING cần ít nhất một phân khu cổng ≥ HOLD): là quy tắc hay cấu hình?
11. Giả định của catalogue: mô hình mặc định là **chủ đầu tư** (`enterprise.developer`); các mô hình khác (sàn, môi giới, cho thuê…) dùng tập con
    phân hệ – ghi ở `notes` của quy trình doanh nghiệp, chờ A01 (cấu hình mô hình kinh doanh) xác nhận.

## 12. Yêu cầu cho integrator / agent khác

| Gửi | Yêu cầu | Mức |
|---|---|---|
| A05 (Sales/CRM) | Hủy giao dịch đã thu tiền theo chính sách đã chốt (câu 1) + nối hoàn tiền; job hạn cọc / hạn ký (câu 5); suy giai đoạn cơ hội từ giao dịch (câu 9); chi hoa hồng qua đề nghị thanh toán (câu 8) | H/M |
| A06 (Contract/Collection/Accounting/Budget) | Lệnh thanh lý / chấm dứt HĐ; cập nhật chiều PAYMENT của căn; đợt phạt là khoản phải thu (câu 7); nguồn hạch toán doanh thu bàn giao (câu 2); ngân sách gồm chi thực tế / marketing / hoa hồng | H/M |
| A07 (Procurement/Construction/Handover) | Kiểm tra ngân sách ở PR/PO; xác nhận mốc cập nhật CONSTRUCTION; khởi động bảo hành khi bàn giao (câu 3); nối `hdo.Defect` ↔ `cs.Ticket` | M |
| A04 (Legal) | Ghi EXPIRED bằng job + cảnh báo; hạ cổng hoặc cảnh báo khi thu hồi (câu 6); cập nhật chiều LEGAL của căn | M |
| A02 (Project/Land) | Điều kiện chuyển trạng thái dự án (câu 10); mở rộng `IProjectDeletionGuard` cho thửa, văn bản, ngân sách, PR, lead, chiến dịch, phương án; tạo dự án / ngân sách từ phương án APPROVED | M |
| A09 (Kiến trúc) | Quyết định có dùng outbox cho đồng bộ dữ liệu không (hiện không có handler nghiệp vụ); `core.LegalEntityOwnership` | M |
| A10 (UX) | Dùng `PROCESSES`, `processById`, `processesForRoute` từ `web/src/platform/processes/catalog`; hiển thị `notes` loại `gap` cho người dùng | – |
| Integrator | Khi chủ module sửa các chỗ đứt ở trên, cập nhật `notes`/bước trong catalogue (test sẽ báo nếu trạng thái/route/quyền đổi) | – |
