# BUSINESS_QUESTIONS – Câu hỏi nghiệp vụ & quyết định cần phê duyệt

> Phase 1 – Deep Analysis · Phiên bản 0.2 · 16/12/2026 (bổ sung BQ-36..39, BQ-53..71 trong Phase 2; BQ-115..119 trong sprint 15)
> Theo §13 của master prompt: **không tự giả định các quy tắc quan trọng về pháp lý, kế toán, tài chính**. Mỗi câu dưới đây
> phải có người có thẩm quyền trả lời và ký xác nhận trước khi lập trình phần liên quan. Phần "Giả định tạm" chỉ dùng cho thiết kế,
> mọi giá trị đều được tham số hóa để đổi được mà không sửa mã.
>
> Mức độ: **Chặn** = phải trả lời trước Phase 2 của module liên quan · **Cao** = trước Phase 4 của module · **TB** = trước go-live.

## A. Quyết định kiến trúc (Decision log)

| ID | Quyết định | Đề xuất của đội | Người duyệt | Mức |
|---|---|---|---|---|
| D-01 | Phương án xây dựng LandBase: P1 greenfield / P2 thêm vào ConBase / **P3 fork có kiểm soát nền tảng ConBase + modular hóa** / P4 trích Base Platform dùng chung | **P3 ngay**, chuẩn bị P4 sau khi ổn định (SYSTEM_ANALYSIS §4) | Chủ sản phẩm / CTO | **Chặn** |
| D-02 | Mô hình triển khai: SaaS đa tenant dùng chung CSDL hay mỗi doanh nghiệp một bản cài đặt riêng | Hỗ trợ cả hai (thiết kế đa tenant + RLS); bản riêng cho doanh nghiệp lớn | Chủ sản phẩm | **Chặn** |
| D-03 | Hạ tầng: on-prem Windows/IIS (như ConBase), Linux + Docker, hay cloud (nhà cung cấp nào, đặt tại VN?) | Docker/Linux làm chuẩn, giữ khả năng IIS | CTO | Cao |
| D-04 | Kho vector: SQL Server 2025 (VECTOR) hay CSDL vector riêng | SQL Server 2025 nếu hạ tầng cho phép, qua abstraction `IVectorStore` | CTO | Cao |
| D-05 | Cổng đại lý & cổng khách hàng: chung một SPA (tách layout như ConBase) hay ứng dụng riêng (và app mobile native?) | Chung SPA, PWA cho mobile ở giai đoạn đầu | Chủ sản phẩm | TB |
| D-06 | Bộ lập lịch job: tự viết có khóa phân tán hay Hangfire/Quartz | Hangfire (SQL Server storage) | Tech lead | TB |

> **Trạng thái 16/12/2026:** D-01 đã duyệt P3. D-02..D-06 được ghi nhận **duyệt theo đề xuất của đội** khi người dùng chấp thuận Phase 2
> ("duyệt tiếp tục") – xem `docs/design/00-ADR.md`. Chủ sản phẩm có thể điều chỉnh; khi đó ghi ADR thay thế.

## B. Tổ chức & phạm vi

| ID | Câu hỏi | Giả định tạm | Người trả lời | Mức |
|---|---|---|---|---|
| BQ-01 | Cấu trúc tập đoàn thực tế: số pháp nhân, công ty dự án (SPV), công ty phân phối, BQL vận hành? Có công ty niêm yết? | Holding + nhiều SPV + 1 công ty phân phối | CEO/CFO | **Chặn** |
| BQ-02 | Dự án có hình thức hợp tác (BCC, liên doanh, góp vốn) không? Chia doanh thu/lợi nhuận/chi phí thế nào trên hệ thống? | Có thể có; dự án có 1 CĐT chính + danh sách bên hợp tác với tỷ lệ | CFO, Pháp chế | Cao |
| BQ-03 | Doanh nghiệp dùng HRM nào (HrOnline hay khác)? Đồng bộ nhân sự/phòng ban từ đâu? | HrOnline (tích hợp có sẵn) | HCNS | TB |

## C. Pháp lý dự án & điều kiện bán hàng

| ID | Câu hỏi | Giả định tạm | Người trả lời | Mức |
|---|---|---|---|---|
| BQ-10 | Danh mục điều kiện để mở giữ chỗ / nhận đặt cọc / ký HĐ cho từng loại sản phẩm (nhà ở hình thành trong tương lai, đất nền, BĐS du lịch…) theo quy định hiện hành | Cấu hình `SalesGateRule` theo loại SP × loại giao dịch; người có thẩm quyền xác nhận từng điều kiện | Pháp chế | **Chặn** |
| BQ-11 | Ai có thẩm quyền xác nhận "đủ điều kiện mở bán" cho phân khu? Cần mấy cấp? | Pháp chế lập, TGĐ duyệt | Pháp chế, CEO | **Chặn** |
| BQ-12 | Có thu tiền giữ chỗ/thiện chí trước khi đủ điều kiện kinh doanh không? Nếu có thì hình thức pháp lý nào được phép? | **Không thu tiền** khi chưa đủ điều kiện; chỉ đăng ký nguyện vọng | Pháp chế | **Chặn** |
| BQ-13 | Các loại HĐ bán đang dùng (HĐMB nhà ở, chuyển nhượng QSDĐ, thuê, thuê mua, HĐ đặt cọc, văn bản chuyển nhượng HĐ)? Mẫu HĐ hiện hành? | Cung cấp bộ mẫu | Pháp chế | Cao |
| BQ-14 | Diện tích dùng để tính giá (thông thủy, tim tường, đất, sàn xây dựng) theo từng loại SP; công thức điều chỉnh khi chênh lệch diện tích lúc bàn giao (ngưỡng ±%) | Theo điều khoản HĐ mẫu, cấu hình theo dự án | Pháp chế, GĐKD | Cao |
| BQ-35 | Quy định và hạn mức sở hữu của người nước ngoài áp dụng trên dự án; cách kiểm soát hạn mức theo tòa/khu | Cấu hình hạn mức theo phân khu, chặn khi vượt | Pháp chế | Cao |
| BQ-79 | Khi văn bản là căn cứ của một mục cổng bị thu hồi/thay thế/hết hạn: mục đó tự về "chưa đạt" (hiện tại – cổng hiện cảnh báo, không tự đóng, BQ-38) hay cần thêm quy trình xử lý bắt buộc (thời hạn trình đóng cổng)? Job quét hết hạn hằng ngày có cần không? | Chỉ cảnh báo trên màn cổng và danh sách "sắp hết hạn 60 ngày"; chưa có job quét; trạng thái EXPIRED tính theo ngày khi đọc | Pháp chế | Cao |

## D. Giá, chính sách, thu tiền

| ID | Câu hỏi | Giả định tạm | Người trả lời | Mức |
|---|---|---|---|---|
| BQ-15 | Chính sách bán hàng: các loại chiết khấu, có cộng dồn không, thứ tự áp dụng (trước/sau VAT, trên giá có/không gồm QSDĐ), giới hạn chiết khấu theo cấp duyệt | Engine quy tắc có thứ tự, giới hạn theo cấp | GĐKD, CFO | **Chặn** |
| BQ-16 | Trần tỷ lệ thu tiền theo pháp luật hiện hành cho từng loại giao dịch (đợt đầu, trước bàn giao, trước cấp GCN; khác biệt nếu bên bán có vốn nước ngoài) và thời điểm hiệu lực | Bảng `CapRule` có hiệu lực theo thời gian; giá trị do pháp chế nhập | Pháp chế, KTT | **Chặn** |
| BQ-17 | Tiền đặt cọc có tính vào trần thu đợt đầu không? Phí bảo trì có nằm ngoài trần không? | Do pháp chế xác nhận | Pháp chế | **Chặn** |
| BQ-18 | Lãi chậm thanh toán: lãi suất (cố định hay theo lãi suất ngân hàng tham chiếu), cách tính ngày, ân hạn, trần lãi; ai được miễn giảm | Theo HĐ; tham số theo dự án; miễn giảm qua workflow | Pháp chế, CFO | Cao |
| BQ-19 | Khi mốc tiến độ đã xác nhận bị sửa/lùi: các đợt thanh toán đã đến hạn xử lý thế nào? | Không tự hủy đến hạn; tạo cảnh báo cho người xử lý | GĐ Dự án, KTT | Cao |
| BQ-21 | Phí bảo trì 2%: thu đợt nào, tài khoản riêng, hạch toán (thu hộ), quy trình chuyển giao cho Ban quản trị | Thu theo HĐ, theo dõi như khoản thu hộ | KTT, Pháp chế | Cao |
| BQ-30 | Quy tắc chống trùng khách hàng & ghi nhận "khách thuộc về ai" giữa Sale nội bộ và các đại lý (theo SĐT/CCCD, thời gian hiệu lực bảo vệ khách) | Ưu tiên người đăng ký trước có tương tác trong N ngày; tranh chấp do GĐKD quyết | GĐKD | **Chặn** |
| BQ-36 | Có hàng đợi giữ chỗ (nhiều khách xếp hàng một căn) hay chỉ một người giữ tại một thời điểm? Thời hạn giữ chỗ, số lượng tối đa mỗi Sale/đại lý? | Một người giữ; hàng đợi là tùy chọn cấu hình (`SAL_HOLD_POLICY`) | GĐKD | Cao |
| BQ-37 | Khách hàng có dùng chung giữa các pháp nhân trong tập đoàn (CRM tập đoàn) không? Căn cứ đồng ý xử lý dữ liệu cho việc dùng chung? | Khách cấp tập đoàn, chỉ thấy qua liên kết pháp nhân + phạm vi | Pháp chế, GĐKD | **Chặn** |
| BQ-38 | Khi văn bản căn cứ của cổng mở bán hết hiệu lực: tự đóng cổng hay chỉ cảnh báo chờ người quyết định? | Cảnh báo + tạo đề nghị đóng cổng chờ duyệt | Pháp chế | Cao |
| BQ-39 | Thỏa thuận đặt cọc có được chuyển sang căn khác trước khi ký HĐ không? Tiền cọc xử lý thế nào? | Cho phép qua quy trình đổi căn có duyệt | GĐKD, Pháp chế | Cao |
| BQ-33 | Hoa hồng đại lý: công thức, bậc, điều kiện đủ (khách thanh toán bao nhiêu %), thời điểm chi, thu hồi khi khách hủy, xuất hóa đơn | Chính sách cấu hình theo HĐ phân phối | GĐKD, KTT | Cao |
| BQ-63 | Thứ tự phân bổ tiền thu: FIFO theo hạn? lãi phạt trước hay sau gốc? phí bảo trì có tài khoản/phiếu thu riêng? có cho trả trước đợt chưa đến hạn? | FIFO theo `DueDate, SeqNo`; lãi sau gốc; bảo trì chỉ khi chỉ định | KTT, Pháp chế | Cao |
| BQ-64 | Ân hạn thanh toán: trả trong ân hạn có miễn lãi hoàn toàn hay chỉ dời ngày tính lãi? Lãi tính trên dư nợ gồm VAT hay không? | Miễn lãi nếu trả trong ân hạn; lãi trên dư nợ gồm VAT | Pháp chế, KTT | Cao |
| BQ-65 | Cọc được khấu trừ vào đợt nào khi ký HĐ? Phải nộp đủ 100% cọc mới coi là "đã cọc"? | Khấu trừ đợt gốc đầu tiên; đủ 100% | GĐKD, KTT | Cao |
| BQ-66 | Ngưỡng duyệt chiết khấu so trên tổng chiết khấu hay chỉ phần ngoài chính sách đã duyệt? | Tổng chiết khấu | GĐKD, CFO | **Chặn** (cùng BQ-15) |
| BQ-67 | Chiết khấu mua nhiều căn: định nghĩa "nhóm mua"; hủy một căn thì các căn còn lại có bị tính lại chiết khấu không? | Nhóm = cùng bên mua chính, giữ chỗ trong 7 ngày; không tính lại sau ký HĐ | GĐKD | Cao |
| BQ-68 | Kịch bản nhắc nợ: mốc ngày, kênh, nội dung theo giai đoạn; giai đoạn nào cho phép gửi tự động? | Bảng §2.6.6; chỉ PRE_DUE tự động | CSKH, KTT | Cao |
| BQ-69 | Điều kiện chuyển nhượng HĐ (không nợ quá hạn? tỷ lệ đã thanh toán?), phí, thủ tục xác nhận CĐT; thừa kế xử lý thế nào? | Không có đợt quá hạn; phí theo dự án; thừa kế phí 0 | Pháp chế, GĐKD | Cao |
| BQ-70 | Thời hạn hiệu lực báo giá; báo giá có giữ giá khi bảng giá/chính sách thay đổi trong thời hạn? | 72 giờ, giữ giá | GĐKD | Cao |
| BQ-80 | Làm tròn tiền: quy tắc `PRICE_ROUNDING` mức `TOTAL` hiện được áp **cho từng dòng** (VAT, phí bảo trì, tổng của từng căn làm tròn riêng). Có cần làm tròn ở mức tổng hợp đồng/tổng bảng giá thay vì từng căn? | Làm tròn từng dòng, tổng bảng giá = cộng các dòng đã làm tròn | KTT | TB |
| BQ-81 | Cơ sở tính phí bảo trì 2%: giá bán chưa VAT (hiện tại) hay giá chưa VAT đã trừ giá trị QSDĐ? Có loại trừ diện tích sử dụng chung? Áp cho căn thấp tầng/đất nền không (hiện theo quy tắc `MAINTENANCE_FUND` từng loại SP; thiếu ⇒ chặn)? | Theo giá chưa VAT của căn, tỷ lệ từ quy tắc theo loại SP | KTT, Pháp chế | Cao |
| BQ-82 | Bỏ một căn khỏi phiên bản bảng giá mới (khi sao chép từ bản đang áp dụng) thì căn đó còn giá không? Hiện tại: khi bản mới ACTIVE, căn không có trong bản mới mất giá ACTIVE (không mở bán thêm được) nhưng trạng thái đã mở bán không đổi | Như hiện tại; cảnh báo khi trình nếu bản mới thiếu căn đang AVAILABLE – chưa làm | GĐ Kinh doanh | TB |
| BQ-83 | Mẫu lịch thanh toán: các đợt thành phần `CERTIFICATE_FEE` (lệ phí cấp giấy chứng nhận) và `OTHER` tính trên cơ sở nào, có tính vào trần thu tiền không, có VAT không? Hiện tại: bị từ chối khi lưu mẫu | Chưa hỗ trợ tới khi có quy định | KTT, Pháp chế | TB |
| BQ-84 | Chính sách bán hàng: (a) cùng mã có nhiều phiên bản đã duyệt cùng hiệu lực – hiện dùng phiên bản số lớn nhất; (b) giá trị trình duyệt (`Amount`) của workflow `SALES_POLICY` hiện là `MaxValuePct` (% giá bảng) để định tuyến theo mức – có cần ước tính bằng tiền không? | (a) số lớn nhất; (b) % trần | GĐKD, CFO | TB |
| BQ-85 | Kiểm tra trần thu tiền khi trình mẫu lịch dùng giá mẫu 1 tỷ, VAT 0, không phí, không cọc: các đợt số tiền cố định (`FIXED_AMOUNT`) phụ thuộc giá thật nên có thể đạt trên mẫu nhưng vượt trên căn rẻ. Có cần kiểm tra trên giá thấp nhất của dự án hay chỉ kiểm tra lại khi ký HĐ (E2)? | Kiểm tra lại trên giá thật ở E2 | Pháp chế, KTT | Cao |
| BQ-86 | CRM – mục đích xử lý dữ liệu cá nhân và đồng ý bắt buộc: danh sách mục đích, phiên bản chính sách, mục đích nào bắt buộc khi tạo khách (`CUSTOMER_CREATE`) và khi chuyển lead thành khách (`LEAD_CONVERT`); lead (thu từ form/quảng cáo) có cần ghi nhận đồng ý ngay khi nhận không? Hiện tại: do tenant cấu hình và duyệt quy tắc `CRM_CONSENT_PURPOSES` – chưa duyệt thì không tạo được khách; lead nhận không cần đồng ý (tiếp nối BQ-31) | Pháp chế/DPO cấu hình theo Nghị định 13/2023; lead ghi nhận đồng ý tại form | Pháp chế, DPO | **Chặn** (tạo khách) |
| BQ-87 | CRM – trùng số giấy tờ với khách của pháp nhân khác trong tập đoàn: hiện từ chối (409, không nêu khách nào) và phải nhờ quản trị. Có cho phép liên kết khách sẵn có sang pháp nhân mới (khi khách đồng ý dùng chung) không, ai duyệt? (tiếp nối BQ-37) | Liên kết khi có đồng ý mục đích "dùng chung tập đoàn" + quyền SALES_ADMIN | Pháp chế, GĐKD | Cao |
| BQ-88 | CRM – hạn mức xem PII đầy đủ: 20 lần/giờ/người theo 06 §1.9 cho mọi loại; có cần hạn mức khác cho CSKH/pháp chế, cảnh báo bất thường, hoặc phê duyệt khi xem hàng loạt? | 20/giờ chung; cảnh báo ở E5 | DPO, CISO | TB |
| BQ-89 | CRM – SLA liên hệ lead lần đầu (`CRM_LEAD_ASSIGNMENT`): đơn vị phút theo giờ lịch hay giờ làm việc, có khác theo nguồn/dự án, quá hạn thì chuyển người khác hay chỉ cảnh báo? Hiện tại: phút lịch, chỉ hiển thị quá hạn | Giờ làm việc; cảnh báo trưởng nhóm | GĐKD, Marketing | TB |
| BQ-90 | Bán hàng – mục đích đồng ý `TRANSACTION_CREATE`: tạo giao dịch (giữ chỗ) có cần đồng ý xử lý dữ liệu riêng không, mục đích nào (CONTRACT?)? Hiện: kiểm theo `CRM_CONSENT_PURPOSES.requiredFor` – không khai báo thì không bắt buộc | Bắt buộc mục đích CONTRACT | Pháp chế, DPO | Cao |
| BQ-91 | Đặt cọc – cơ sở và tỷ lệ tối đa (giá chưa VAT / gồm VAT / tổng giá trị), số ngày nộp cọc, số ngày phải ký HĐ, có bắt buộc giấy tờ đã xác minh, quy tắc mất cọc; khác nhau theo loại HĐ/sản phẩm? Hiện: nhập trong `SAL_DEPOSIT_POLICY`, không mặc định | Do pháp chế/GĐKD duyệt theo luật hiện hành | Pháp chế, GĐKD | **Chặn** (cùng BQ-17, BQ-65) |
| BQ-92 | Thẩm quyền duyệt chiết khấu: các cấp (Trưởng phòng KD, GĐKD, Phó TGĐ, TGĐ, HĐQT) và ngưỡng % mỗi cấp; ngưỡng tính trên giá niêm yết chưa VAT (hiện tại) hay giá gồm VAT? Có cần nhiều cấp liên tiếp không? | Một cấp theo bậc, trên giá niêm yết chưa VAT | GĐKD, CFO | **Chặn** (cùng BQ-15, BQ-66) |
| BQ-93 | Báo giá: khách đã chấp nhận một báo giá rồi muốn đổi lịch thanh toán/chính sách trước khi đặt cọc – có cho chấp nhận báo giá mới (thay thế) không, ai duyệt? Hiện: một báo giá ACCEPTED mỗi giao dịch, không thay được | Cho phép khi chưa đặt cọc, cần quản lý duyệt | GĐKD | Cao |
| BQ-94 | Giữ chỗ: người bán có được giữ nhiều căn cho cùng một khách không; hết giờ giữ chỗ trong ngày nghỉ/ngoài giờ có cộng thêm không; gia hạn ai duyệt? Hiện: theo `SAL_HOLD_POLICY` (thời lượng giờ lịch, tối đa mỗi người bán, gia hạn bởi người có `sal.hold.extend`) | Như hiện tại | GĐKD | TB |
| BQ-95 | Chống gửi trùng yêu cầu (idempotency key) cho giữ chỗ/đặt cọc khi mạng chập chờn: bắt buộc từ client nào (web, app đại lý)? Hiện: chưa có hạ tầng; CSDL chặn giao dịch thứ hai trên cùng căn và cọc thứ hai trên cùng giao dịch | Thêm ở lát đại lý (E4) | CTO | TB |
| BQ-96 | Hủy giao dịch đã thu tiền: phạt/mất cọc theo loại hủy (khách yêu cầu, vi phạm thanh toán, CĐT quyết định), số hoàn, thời hạn hoàn; ai duyệt (GĐKD + KTT khi có hoàn tiền?); hủy do CĐT có phải bồi thường không? Hiện: hủy chỉ khi chưa thu tiền, không nhận số phạt/hoàn từ người dùng | Quy tắc phạt cọc có duyệt + M12 lập chứng từ hoàn | Pháp chế, KTT, GĐKD | **Chặn** (hủy có tiền) |
| BQ-97 | Đổi căn khi đã thu tiền: chuyển toàn bộ số đã thu sang giao dịch mới hay hoàn rồi thu lại; phí đổi căn; căn rẻ hơn thì xử lý chênh lệch ra sao? Hiện: chỉ đổi khi chưa thu tiền | Chuyển bằng chứng từ nội bộ M12, không hoàn tiền mặt | KTT, GĐKD | **Chặn** (đổi căn có tiền) |
| BQ-98 | Đổi căn sang dự án / pháp nhân khác có được không (khác bên bán, khác cổng mở bán)? Hiện: chỉ cùng dự án | Chỉ cùng dự án | GĐKD, Pháp chế | TB |
| BQ-99 | Sau khi duyệt đổi căn, giữ chỗ căn đích tính lại từ lúc duyệt theo `SAL_HOLD_POLICY` (hiện tại) hay giữ thời hạn cũ / thời hạn riêng? Trong lúc chờ duyệt, giữ chỗ nguồn và đích không hết hạn – có cần giới hạn thời gian chờ duyệt không? | Tính lại từ lúc duyệt; SLA duyệt theo workflow | GĐKD | TB |
| BQ-100 | Hủy giao dịch: ai được đề nghị hủy thay khách (người bán, trưởng phòng)? Có cần văn bản đề nghị của khách (tài liệu đính kèm) là bắt buộc với loại CUSTOMER_REQUEST không? Căn sau hủy về LOCKED để rà soát hay mở bán ngay (cùng BQ-57)? | Người có `sal.cancellation.create`; chưa bắt buộc đính kèm; căn về CANCELLED chờ lệnh mở bán lại | GĐKD, Pháp chế | Cao |
| BQ-101 | Phiếu thu có phải là chứng từ kế toán chính thức (mẫu, số chứng từ theo quyển/kỳ, người ký) không, hay chỉ là chứng từ nghiệp vụ trước khi hạch toán? Tiền nhận vào tài khoản ngân hàng nào (danh mục tài khoản nhận tiền theo pháp nhân/dự án, tài khoản phong tỏa theo luật KDBĐS)? Hiện: phiếu nghiệp vụ, không chọn tài khoản, không hạch toán | Chứng từ nghiệp vụ; hạch toán ở E5 theo tài khoản KTT khai báo | KTT, CFO, Pháp chế | **Chặn** (hạch toán) |
| BQ-102 | Đảo phiếu thu đã xác nhận (nhập nhầm, tiền bị ngân hàng hoàn): ai đề nghị, ai duyệt, có cần biên bản; cọc đã PAID và giao dịch đã DEPOSITED thì quay lại ra sao? Hiện: phiếu đã xác nhận là cuối, không đảo | Đảo bằng dòng âm có duyệt KTT; giao dịch không tự lùi trạng thái | KTT, GĐKD | Cao |
| BQ-103 | Khách nộp thừa / nộp khi chưa có đợt mở: giữ làm tiền chờ phân bổ, chuyển sang đợt hợp đồng sau, hay hoàn? Có cho nhận tiền trước khi lập phiếu cọc (giữ chỗ có thu tiền – cùng BQ-12)? Hiện: phần dư nằm trên phiếu (`Unallocated`), không phân bổ | Giữ chờ phân bổ; chuyển sang lịch HĐ khi có | KTT | Cao |
| BQ-104 | Cọc đã nộp đủ nhưng cổng bán hàng đã đóng / hạ mức (căn bị khóa pháp lý): giao dịch giữ ở BOOKED (hiện tại) hay vẫn ghi DEPOSITED và chặn ở bước hợp đồng? Có phải thông báo/hoàn tiền cho khách không? | Ghi tiền, giao dịch ở BOOKED, ghi lý do vào nhật ký | Pháp chế, GĐKD | Cao |
| BQ-105 | Giới hạn ghi nhận lùi ngày (ngày nhận tiền cách hôm nay tối đa bao nhiêu ngày, khóa theo kỳ kế toán)? Người nộp tiền không phải khách hàng của giao dịch (người thân, công ty) có được không, cần giấy tờ gì? Hiện: không giới hạn lùi ngày (chỉ chặn ngày tương lai); người nộp phải là khách hàng đã có trong CRM của pháp nhân | Lùi tối đa theo kỳ chưa khóa (E5); người nộp khác cần ủy quyền | KTT, Pháp chế | TB |
| BQ-106 | Ngưỡng giá trị hợp đồng phải thêm cấp CEO duyệt (ngoài GĐKD); ngưỡng theo giá gồm VAT hay chưa VAT, theo pháp nhân hay dự án? Hiện: một cấp theo định nghĩa workflow `SALE_CONTRACT` do quản trị khai báo | Theo định nghĩa workflow, ngưỡng do CEO duyệt | CEO, GĐKD | Cao |
| BQ-107 | Ký số hợp đồng với khách cá nhân (cùng BQ-40): nhà cung cấp, giá trị pháp lý, khi nào bắt buộc ký tay? Hiện: chỉ ký tay + scan, hai người ghi nhận/xác nhận | Ký tay + scan | Pháp chế, CTO | Cao |
| BQ-108 | Mẫu hợp đồng: danh mục trường trộn (bên mua, căn, giá, lịch), định dạng DOCX, ai được sửa điều khoản ngoài mẫu và có cần phụ lục ghi nhận? Hiện: không trộn tự động, tệp HĐ do người soạn lập từ mẫu đã duyệt và tải lên | Trộn tự động khi chốt danh mục trường | Pháp chế | Cao |
| BQ-109 | Tiêu chuẩn đối chiếu bản HĐ đã ký (scan): đủ trang, chữ ký/đóng dấu, ngày ký, ai được xác nhận; có lưu bản gốc giấy ở đâu? | Người thứ hai (không phải người ghi nhận) đối chiếu bản scan với phiên bản đã duyệt | Pháp chế | Cao |
| BQ-110 | Kinh phí bảo trì (2%) thu theo đợt nào trong lịch HĐ (khi bàn giao?), có nằm trong mẫu lịch thanh toán không? Hiện: mẫu lịch không có dòng phí bảo trì ⇒ lịch HĐ chưa gồm phí bảo trì; giá trị HĐ gồm VAT không gồm phí | Thu khi bàn giao, dòng riêng trong mẫu lịch | Pháp chế, KTT | Cao |
| BQ-111 | Khách nước ngoài / Việt kiều mua căn: kiểm tra điều kiện sở hữu (cùng BQ-35) – hiện kiểm tra `FOREIGN_ELIGIBILITY` luôn FAIL nên không ký được HĐ với khách nước ngoài | Chặn cho đến khi có quy tắc hạn mức | Pháp chế | **Chặn** (khách nước ngoài) |
| BQ-112 | Trừ cọc vào lịch HĐ (cùng BQ-65): xác nhận cách `PRINCIPAL_IN_SEQUENCE` (trừ dần vào các đợt gốc theo thứ tự) – hay trừ vào đợt cuối / đợt đầu, có trừ vào VAT không? Quy tắc `SAL_DEPOSIT_OFFSET` không có mặc định, phải được duyệt trước khi soạn HĐ | `PRINCIPAL_IN_SEQUENCE` | KTT, Pháp chế | **Chặn** (soạn HĐ) |
| BQ-113 | Xác nhận giá trị quy tắc `COL_ALLOCATION_ORDER` (cùng BQ-63): thứ tự hạn sớm trước rồi số đợt; thành phần nào được tự phân bổ (gốc, phí cấp sổ, khác); có cho trả trước đợt chưa đến hạn không? Hiện: quy tắc không có mặc định – chưa duyệt thì tiền thu theo HĐ chờ phân bổ tay | `DUE_DATE_THEN_SEQ`, chỉ PRINCIPAL, không trả trước | KTT | Cao |
| BQ-114 | Ai được phân bổ tay và ai được đảo phân bổ (kế toán công nợ / KTT)? Đảo phân bổ có cần duyệt của KTT không, có giới hạn theo kỳ kế toán đã khóa (E5)? Hiện: người có `col.allocation.reverse` (step-up), khác người đã phân bổ, không phải người bán; không giới hạn kỳ | KTT đảo, chặn khi kỳ đã khóa (E5) | KTT | Cao |
| BQ-115 | Danh mục điều kiện bàn giao có khác nhau theo dự án / loại sản phẩm không (thêm/bớt điều kiện, điều kiện nào bắt buộc ký xác nhận tay)? Hiện: 8 điều kiện cố định trong mã (HĐ hiệu lực, giao dịch còn hiệu lực, thông tin khách, đã thanh toán đợt đến hạn, các thành phần bắt buộc, căn hoàn thành thi công, QC nội bộ, hồ sơ bàn giao) – 3 điều kiện tay | Danh mục cố định lát 1; cấu hình theo dự án ở lát sau | GĐ Bàn giao, Pháp chế | TB |
| BQ-116 | Thông báo bàn giao: kênh nào có giá trị pháp lý, phải báo trước bao nhiêu ngày, khách được đổi lịch mấy lần? Hiện: bắt buộc có tệp thông báo (văn bản đã gửi) trước khi kiểm tra hiện trạng; không kiểm tra thời hạn báo trước; hoãn/hủy hẹn không giới hạn số lần (có lý do) | Báo trước theo HĐ; chưa chặn theo số ngày | Pháp chế, CSKH | Cao |
| BQ-117 | Đợt "thanh toán khi bàn giao" (ON_HANDOVER) đến hạn khi nào: đúng ngày bàn giao, hay sau N ngày, hay theo thông báo? Hiện: khi hoàn tất bàn giao, các đợt ON_HANDOVER còn mở chưa có hạn được gán hạn = ngày bàn giao (không tính lại đợt đã có hạn) | Ngày bàn giao | KTT, Pháp chế | Cao |
| BQ-118 | Biên bản bàn giao ký điện tử (cùng BQ-62): khi nào chấp nhận, nhà cung cấp nào (BQ-40)? Hiện: chỉ `WET_SCANNED` – ký tay, tải bản scan; đại diện CĐT phải có thẩm quyền ký `HANDOVER_MINUTES` | Ký tay + scan | Pháp chế | Cao |
| BQ-119 | Sau bàn giao: có cập nhật `ActualHandoverDate` / `HandoverAreaM2` của căn từ biên bản (ảnh hưởng chênh lệch diện tích – BQ-59) không; "bàn giao có tồn tại" (HANDED_OVER_WITH_DEFECTS, BQ-54) làm thế nào; bảo hành bắt đầu từ ngày nào (BQ-55)? Hiện: lát 1 chưa ghi hai cột này, chưa có lỗi tồn tại, chưa kích hoạt bảo hành – chỉ ghi số liệu trong biên bản và ảnh chụp dữ liệu | Chờ lát 2 bàn giao | KTT, Pháp chế, Ban QLDA | Cao |
| BQ-120 | Đóng lỗi tồn tại cần khách xác nhận thế nào (ký biên bản nghiệm thu, OTP, cổng khách) và nếu khách không phản hồi sau N ngày có tự coi là chấp nhận không? Hiện: người có quyền nghiệm thu đóng với ghi chú/ảnh xác nhận; không có tự chấp nhận. | Lát 2 bàn giao | Ban QLDA, Pháp chế | Trung bình |
| BQ-121 | Ai được hủy lỗi đã ghi nhận và khi nào (lỗi đã nằm trong biên bản bàn giao có tồn tại)? Hiện: người có quyền nghiệm thu, khác người ghi nhận, chỉ trước khi bắt đầu sửa; lỗi đã ghi vào biên bản không hủy được. | Lát 2 bàn giao | Ban QLDA | Thấp |
| BQ-122 | Checklist kiểm tra bàn giao có cần duyệt trước khi kích hoạt (workflow) không, ai duyệt? Hiện: người có quyền `hdo.config.manage` kích hoạt bản nháp; phiên bản cũ tự ngưng. | Lát 2 bàn giao | Ban QLDA, QA | Thấp |
| BQ-123 | Căn đã phân giỏ độc quyền cho đại lý: Sale nội bộ có được bán trực tiếp không, và khi đó đại lý có hưởng hoa hồng không? Hiện: độc quyền chỉ chặn đại lý khác; bán trực tiếp vẫn được. | Lát 1 đại lý | GĐKD | Cao |
| BQ-124 | Thu hồi phân giỏ khi đại lý đang có giữ chỗ / đặt cọc trên căn đó: giao dịch giữ nguyên hay phải chuyển kênh? Hiện: thu hồi không ảnh hưởng giao dịch đã tạo, chỉ chặn giữ chỗ mới. | Lát 1 đại lý | GĐKD, Pháp chế | Trung bình |
| BQ-125 | Hợp đồng phân phối hết hạn tự động (job) hay cần thao tác; gia hạn bằng phụ lục (phiên bản) hay HĐ mới? Hiện: hết hạn được kiểm theo ngày khi giữ chỗ; gia hạn = HĐ mới sau khi chấm dứt. | Lát 1 đại lý | GĐKD | Thấp |
| BQ-126 | "Doanh số" trên bảng điều hành: giá trị HĐ ký trước VAT sau chiết khấu (hiện dùng), hay gồm VAT / theo ngày đặt cọc / ghi nhận doanh thu kế toán? | Giá trị HĐ mua bán chính ký trong kỳ, sau chiết khấu, chưa VAT, không gồm phí bảo trì; không phải doanh thu kế toán | KTT, Ban điều hành | Cao |
| BQ-127 | "Tiền thực thu" lấy theo ngày tiền về (ReceivedDate) hay ngày hạch toán/xác nhận phiếu thu; có tính phí bảo trì thu hộ không? | Ngày tiền về; tách 2 chỉ số: không gồm và gồm phí bảo trì | KTT | Cao |
| BQ-128 | Ngưỡng cảnh báo (đỏ/vàng) cho tỷ lệ quá hạn, tồn kho, giữ chỗ → cọc do ai đặt; có cần so sánh cùng kỳ / kế hoạch kinh doanh không? | Chưa hiển thị ngưỡng; chỉ số thực tế, không có kế hoạch | Ban điều hành | Trung bình |
| BQ-129 | Ngân sách chiến dịch marketing có cần duyệt (ai, ngưỡng nào) trước khi chạy; vượt ngân sách thì chặn hay cảnh báo? | Ngân sách chỉ theo dõi; không chặn, không duyệt trong hệ thống | Giám đốc KD/MKT, CFO | Trung bình |
| BQ-130 | Chi phí marketing ghi ở M07 có là nguồn hạch toán (chi phí bán hàng, phân bổ theo dự án, chi phí hoa hồng/môi giới) hay kế toán ghi riêng từ hóa đơn? | Số quản trị, không tạo bút toán; kế toán hạch toán từ hóa đơn ở M17 | KTT | Cao |
| BQ-131 | Lead đã gắn chiến dịch có được đổi chiến dịch (sửa nguồn sai) không, ai được đổi; quy tắc attribution khi khách đến từ nhiều kênh (first/last touch)? | Không đổi sau khi tạo; first-touch theo lead | Giám đốc MKT | Trung bình |
| BQ-132 | Thời hạn SLA phản hồi / xử lý ticket CSKH theo mức ưu tiên (và theo loại: khiếu nại, bảo hành) là bao nhiêu; tính giờ hành chính hay giờ lịch? | Cấu hình quy tắc CS_TICKET_SLA theo ưu tiên, giờ lịch; chưa cấu hình thì không có hạn | Trưởng CSKH | Cao |
| BQ-133 | Ticket đã giải quyết mà khách không phản hồi sau bao lâu thì được đóng; ai được đóng khi chưa có xác nhận của khách? | Không tự đóng; chỉ đóng khi có xác nhận (ghi kênh xác nhận) | Trưởng CSKH, Pháp chế | Trung bình |
| BQ-134 | Khiếu nại có yếu tố pháp lý (tranh chấp HĐ, khiếu nại tới cơ quan nhà nước): quy trình chuyển pháp chế, thời hạn trả lời theo Luật Khiếu nại / Luật BVQLNTD? | Ghi nhận như ticket COMPLAINT, chuyển pháp chế thủ công | Pháp chế | Cao |
| BQ-135 | Chế độ kế toán áp dụng cho từng pháp nhân (TT200 / TT133 / chế độ riêng) và hệ thống tài khoản chi tiết cấp 2–3 cho BĐS (doanh thu chưa thực hiện, người mua trả tiền trước, chi phí dở dang theo dự án)? | Không có bộ tài khoản mặc định; kế toán khai báo / nhập | Kế toán trưởng | Cao |
| BQ-136 | Quy tắc hạch toán tự động từ nghiệp vụ (phiếu thu cọc / theo HĐ, hoàn tiền, hoa hồng đại lý, bàn giao ghi nhận doanh thu, VAT đầu ra theo tiến độ): tài khoản Nợ/Có, thời điểm ghi nhận doanh thu theo VAS 14 / chuẩn mực? | Chưa hạch toán tự động; chỉ bút toán thủ công hai người | Kế toán trưởng + kiểm toán | Cao |
| BQ-137 | Năm tài chính (khác năm dương lịch?), quy trình mở lại kỳ đã khóa (ai duyệt, ghi nhận lý do), điều chỉnh sau khóa sổ / sau kiểm toán? | Kỳ theo tháng dương lịch; khóa là cuối cùng | Kế toán trưởng / Giám đốc tài chính | Trung bình |
| BQ-138 | Đơn mua vượt dự toán đề nghị: cho phép dung sai (%, số tiền) với ai duyệt, hay luôn phải lập đề nghị bổ sung? Hạn mức duyệt đề nghị theo giá trị (bước workflow theo ngưỡng)? | Không cho vượt; ngưỡng duyệt cấu hình bằng bước workflow theo số tiền | Giám đốc mua hàng / Tài chính | Trung bình |
| BQ-139 | Thuế GTGT đầu vào: thuế suất theo loại hàng/dịch vụ, hóa đơn điện tử đầu vào, khấu trừ – nhập thủ công theo báo giá hay tự tính? | Nhập số thuế theo báo giá, không tự tính | Kế toán thuế | Cao |
| BQ-140 | Thanh toán nhà cung cấp: tạm ứng, thanh toán theo tiến độ / nghiệm thu, giữ lại bảo hành, kiểm soát thay đổi tài khoản ngân hàng NCC (chống gian lận), đối chiếu 3 bên (đơn – nhận hàng – hóa đơn)? | Chưa có; chỉ đơn và nhận hàng | Tài chính / Kiểm soát nội bộ | Cao |
| BQ-141 | Đối chiếu ngân sách – cam kết theo **mã chi phí**: đề nghị / đơn mua có gắn mã chi phí của ngân sách không, và có **chặn** đơn vượt ngân sách theo mã (hay chỉ cảnh báo)? | Chỉ so sánh tổng theo dự án, chỉ cảnh báo | Giám đốc dự án / Tài chính | Cao |
| BQ-142 | Danh mục mã chi phí (cấu trúc, cấp, mapping tài khoản kế toán 154/241/627…) do doanh nghiệp chuẩn hóa hay nhập tự do theo từng ngân sách? Cam kết tính trước thuế hay gồm thuế GTGT không được khấu trừ? | Nhập tự do theo mẫu mã; cam kết trước thuế | Kế toán trưởng | Trung bình |
| BQ-143 | Dòng tiền dự án (M18 `cf`): kỳ dự báo, nguồn (lịch thu M12, lịch thanh toán NCC, vay), kịch bản, ai duyệt? | Chưa làm | Giám đốc tài chính | Trung bình |
| BQ-144 | Khấu hao tài sản: phương pháp (đường thẳng / số dư giảm dần / sản lượng), thời gian sử dụng theo khung quy định hiện hành, bắt đầu từ ngày nào, hạch toán vào tài khoản nào, BĐS đầu tư? | Chưa tính khấu hao | Kế toán trưởng | Cao |
| BQ-145 | Tiêu chuẩn ghi nhận TSCĐ (ngưỡng nguyên giá), công cụ dụng cụ phân bổ; điều chỉnh nguyên giá (nâng cấp, đánh giá lại) cần chứng từ / duyệt gì? | Nguyên giá ghi khi đăng ký, không sửa; không phân biệt TSCĐ / CCDC | Kế toán trưởng | Cao |
| BQ-146 | Thanh lý: hội đồng thanh lý, biên bản, hạch toán thu nhập / chi phí thanh lý, hóa đơn bán tài sản; kiểm kê định kỳ tài sản? | Chỉ duyệt qua workflow, ghi lý do và giá trị thu hồi dự kiến | Tài chính / Hành chính | Trung bình |
| BQ-147 | Căn cứ pháp lý xác nhận mốc tiến độ thu tiền theo tiến độ (biên bản nghiệm thu có chữ ký nhà thầu / tư vấn giám sát / chủ đầu tư; xác nhận của cơ quan quản lý cho mốc móng?) – loại tài liệu bắt buộc? | Bắt buộc một tài liệu biên bản của pháp nhân; người thứ hai xác nhận | Pháp chế / Ban QLDA | Cao |
| BQ-148 | Đợt thu theo tiến độ đến hạn khi nào: ngày xác nhận, hay sau thông báo cho khách N ngày (theo HĐMB)? Thông báo khách hàng bằng kênh nào? | Đến hạn từ ngày xác nhận (không lùi về ngày đạt), chưa gửi thông báo | Pháp chế / Thu tiền | Cao |
| BQ-149 | Mốc theo phân khu: áp cho căn thuộc phân khu con (tầng / block) của tòa? Mốc toàn dự án và mốc theo tòa trùng mã xử lý thế nào? | Mốc toàn dự án hoặc khớp đúng phân khu của lịch thanh toán | Ban QLDA | Trung bình |
| BQ-150 | Danh mục mục đích sử dụng đất, hình thức giao / thuê, thời hạn; hồ sơ nào đủ để coi thửa đất "đã xác minh" (GCN, quyết định giao / cho thuê, hợp đồng chuyển nhượng, trích lục)? Theo dõi nghĩa vụ tài chính đất (tiền sử dụng đất, tiền thuê) ở đâu? | Mã mục đích do doanh nghiệp nhập; xác minh = người thứ hai đối chiếu với tài liệu GCN đính kèm; chưa theo dõi nghĩa vụ tài chính | Pháp chế | Cao |
| BQ-151 | Phương án đầu tư: hệ thống có tự tính tổng mức đầu tư / dòng tiền / IRR / NPV theo mẫu chuẩn không, suất chiết khấu nào? | Không – số liệu nhập từ báo cáo khả thi | Ban đầu tư / Tài chính | Trung bình |
| BQ-152 | Có chặn trình / duyệt phương án khi thửa đất còn chưa xác minh hoặc đang tranh chấp không? Hạn mức duyệt theo tổng mức đầu tư (HĐQT / ĐHĐCĐ theo điều lệ)? | Không chặn, hiển thị tình trạng; ngưỡng duyệt cấu hình bằng bước workflow | Pháp chế / HĐQT | Cao |
| BQ-153 | Ngân sách theo mã chi phí: khi đơn mua dùng mã không có trong ngân sách đã duyệt hoặc vượt số còn lại của mã – chặn phát hành, yêu cầu duyệt bổ sung, hay chỉ cảnh báo? | Chỉ cảnh báo (ADR-040) | Ban dự án, KTT | Trung bình |
| BQ-154 | Khấu hao: tháng bắt đầu tính đủ tháng hay theo số ngày sử dụng; có dùng phương pháp số dư giảm dần / sản lượng cho nhóm nào; khung thời gian theo TT45 có kiểm tra không? | Đường thẳng, đủ tháng từ tháng bắt đầu; số tháng do kế toán nhập (ADR-042) | KTT | Trung bình |
| BQ-155 | Cổng khách hàng: khách được tự đăng ký hay chỉ CĐT mở tài khoản; cho khách xem / tải hợp đồng, hóa đơn, thông báo nộp tiền, sửa thông tin liên hệ, thanh toán trực tuyến, xác nhận đóng yêu cầu trên cổng không? Đồng sở hữu / người được ủy quyền có cùng quyền xem? | CĐT mở tài khoản; mọi bên hiện hành của giao dịch đều xem được; lát 1 chỉ xem + gửi/nhắn yêu cầu (ADR-043) | CSKH + Pháp chế | Trung bình |
| BQ-156 | Cổng đại lý: đại lý có được tự giữ chỗ / đăng ký khách (bảo vệ khách theo thời hạn) / xem bảng giá / xem hoa hồng dự kiến trên cổng không; nhiều nhân viên của một đại lý có tài khoản riêng và phân quyền trong đại lý? | Lát 1 chỉ xem hợp đồng đã duyệt, giỏ hàng, giao dịch kênh đại lý; giữ chỗ do nhân viên CĐT (ADR-044) | Kinh doanh + Pháp chế | Trung bình |
| BQ-157 | Cổng nhà cung cấp: nhà cung cấp có được xác nhận đơn / ngày giao, tải hóa đơn điện tử, xem công nợ & lịch thanh toán, nhiều nhân viên một nhà cung cấp? Một nhà cung cấp làm việc với nhiều pháp nhân thì một hay nhiều tài khoản? | Lát 1 chỉ xem đơn đã phát hành + nhận hàng; mỗi tài khoản một nhà cung cấp/pháp nhân (ADR-046) | Mua sắm + Kế toán | Trung bình |
| BQ-158 | Xác thực hai bước có **bắt buộc** cho quản trị viên / kế toán / người duyệt / mọi người dùng không; có cần mã khôi phục dự phòng, ghi nhớ thiết bị; quên mật khẩu tự phục vụ qua e-mail hay SMS (nhà cung cấp nào)? | 2FA TOTP tự nguyện, quản trị viên đặt lại; chưa có quên mật khẩu tự phục vụ (ADR-047) | Bảo mật + CNTT | Cao |

## E. Kế toán & thuế (cần Kế toán trưởng ký xác nhận)

| ID | Câu hỏi | Giả định tạm | Người trả lời | Mức |
|---|---|---|---|---|
| BQ-20 | Cách xác định giá đất được trừ khi tính thuế GTGT cho từng loại SP; nguồn số liệu (quyết định giá đất, tiền SDĐ đã nộp) và phân bổ cho từng SP | Bảng giá đất được trừ theo SP, do KTT duyệt | KTT, tư vấn thuế | **Chặn** |
| BQ-22 | Cây khoản mục chi phí đầu tư chuẩn của doanh nghiệp (BUSINESS_ANALYSIS §4.1) và tiêu thức phân bổ từng khoản về sản phẩm | Theo đề xuất §4.1, KTT điều chỉnh | CFO, KTT | **Chặn** |
| BQ-23 | Chính sách vốn hóa chi phí lãi vay vào giá trị dự án (thời gian vốn hóa, khoản vay nào) | Vốn hóa trong thời gian xây dựng theo chuẩn mực | KTT | Cao |
| BQ-24 | Chi phí bán hàng (hoa hồng, marketing): ghi nhận chi phí kỳ phát sinh hay phân bổ theo doanh thu ghi nhận? | Theo chính sách KTT | KTT | Cao |
| BQ-25 | Có BĐS đầu tư cho thuê/giữ lại khai thác không? Phương pháp khấu hao? | Có; đường thẳng | KTT | TB |
| BQ-26 | Chính sách trích trước giá vốn khi bàn giao mà chi phí chưa tập hợp đủ; cách xác định giá vốn dự toán; quyết toán lại | Theo dự toán được duyệt, quyết toán khi hoàn công | KTT | **Chặn** |
| BQ-27 | Hạch toán tiền khách trả theo tiến độ trước bàn giao (TK sử dụng), thời điểm ghi nhận doanh thu (bàn giao? cấp GCN?) theo chế độ kế toán doanh nghiệp đang áp dụng (TT99/2025?) | Ghi nhận doanh thu khi bàn giao; tiền thu trước là khách hàng trả trước | KTT | **Chặn** |
| BQ-28 | Thời điểm lập hóa đơn GTGT với tiền thu theo tiến độ; tích hợp nhà cung cấp HĐĐT nào | Lập khi thu tiền theo tiến độ | KTT | **Chặn** |
| BQ-29 | Tạm nộp thuế TNDN trên tiền thu BĐS: tỷ lệ, kỳ, cách bù trừ khi quyết toán theo quy định hiện hành | Tham số theo hiệu lực, KTT nhập | KTT, tư vấn thuế | Cao |
| BQ-34 | Phạm vi hợp nhất: danh sách công ty con/liên kết, tỷ lệ sở hữu, phương pháp (hợp nhất toàn bộ/vốn chủ sở hữu), danh mục giao dịch nội bộ cần loại trừ, kỳ hợp nhất | Hợp nhất quý & năm | CFO, KTT | Cao |

## F. Dữ liệu, tích hợp, vận hành

| ID | Câu hỏi | Giả định tạm | Người trả lời | Mức |
|---|---|---|---|---|
| BQ-31 | Chính sách dữ liệu cá nhân: mẫu đồng ý, mục đích, thời hạn lưu, quy trình xóa/ẩn danh, đánh giá tác động, cán bộ phụ trách | Theo quy định hiện hành, pháp chế cung cấp mẫu | Pháp chế, DPO | **Chặn** |
| BQ-40 | Nhà cung cấp: HĐĐT, chữ ký số (ký HĐ với khách), ký số nội bộ | Chưa chọn | CFO, CTO | Cao |
| BQ-41 | Kênh liên lạc khách hàng: SMS brandname, Zalo OA/ZNS, email; nhà cung cấp | Zalo ZNS + email + SMS | Marketing, CSKH | Cao |
| BQ-42 | Cần SSO với hệ thống danh tính doanh nghiệp (Microsoft Entra ID, Google Workspace)? | Chưa cần ở giai đoạn đầu | CTO | TB |
| BQ-45 | Có được gửi dữ liệu nghiệp vụ/dữ liệu cá nhân tới nhà cung cấp AI nước ngoài không? Loại dữ liệu nào bắt buộc xử lý bằng mô hình nội bộ? Nhà cung cấp AI nào được phép? | Che PII trước khi gửi; tài liệu mật chỉ xử lý bằng mô hình nội bộ | Pháp chế, CTO | **Chặn** (cho AI) |
| BQ-50 | Quy mô dự kiến: số pháp nhân, dự án, sản phẩm, người dùng đồng thời, đỉnh tải khi mở bán | 50 / 100 / 200.000 / 1.000 / 500 booking/phút | CEO, CTO | Cao |
| BQ-51 | Mục tiêu RPO/RTO, yêu cầu lưu trữ dữ liệu trong nước | RPO 15', RTO 4h, dữ liệu tại VN | CTO | TB |
| BQ-52 | Hệ thống hiện tại cần chuyển đổi dữ liệu (CRM, phần mềm kế toán, Excel giỏ hàng/công nợ)? Số dư đầu kỳ chốt ngày nào? | Có; chuyển đổi theo dự án thí điểm | CFO, CNTT | Cao |
| BQ-73 | Phê duyệt quá hạn: báo cho ai (cấp trên trực tiếp, trưởng bộ phận, quản trị)? Sau bao lâu? Có được tự động chuyển người duyệt / tự duyệt khi quá hạn không? SLA chuẩn từng loại chứng từ? | Job chỉ nhắc người duyệt khi quá hạn và báo người trình + quản trị tenant khi quá thêm một chu kỳ SLA; **không bao giờ tự chuyển hoặc tự duyệt**; SLA do tenant khai báo trên từng bước | TGĐ, các trưởng bộ phận | TB |
| BQ-74 | Thời hạn lưu trữ và hủy tài liệu theo loại (HĐ mua bán, hồ sơ pháp lý dự án, bản sao CCCD, chứng từ kế toán); ai được hủy; tài liệu mật có cần watermark/mã hóa riêng; có bắt buộc quét virus trước khi cho tải? | Chưa hủy tài liệu nào (phiên bản chỉ ghi thêm); chưa watermark; chưa quét (ghi rõ `NOT_SCANNED`) | Pháp chế, KTT, CNTT | Cao |
| BQ-72 | Ai duyệt việc gán vai trò có quyền trọng yếu (duyệt quy tắc, duyệt bảng giá, quản trị người dùng…): quản trị tenant thứ hai, hay lãnh đạo (TGĐ/CFO) theo loại vai trò? Số quản trị tenant tối thiểu? Chuỗi duyệt cho từng nhóm quy tắc (pháp chế/thuế/kế toán/kinh doanh) do ai ký xác nhận? | Quản trị tenant thứ hai duyệt mọi gán vai trò mức C; tối thiểu 2 quản trị; chuỗi duyệt quy tắc theo gợi ý 03 §4 – **hệ thống không tạo sẵn chuỗi duyệt nào**, tenant phải khai báo (thiếu ⇒ `WF_NOT_CONFIGURED`) | TGĐ, KTT, Pháp chế, CNTT | Cao |
| BQ-75 | Thời hạn lưu hội thoại AI và nhật ký sử dụng AI; ai được xem nội dung hội thoại của người khác (kiểm toán, sự cố)? Hiện: chỉ chủ hội thoại xem qua API, nhật ký chỉ ghi thêm, chưa có job xóa theo `ConversationRetentionDays` | Theo chính sách dữ liệu AI đã duyệt; kiểm toán xem qua quy trình riêng | CTO, Pháp chế | Sprint 5 |
| BQ-76 | Vòng đời dự án: các bước chuyển trạng thái nào hợp lệ (PLANNING → PRE_DEVELOPMENT → UNDER_CONSTRUCTION → SELLING → HANDING_OVER → COMPLETED; SUSPENDED/CANCELLED)? Có được mở lại dự án đã COMPLETED/CANCELLED? Đổi trạng thái có cần phê duyệt? | Cho chuyển giữa mọi trạng thái không cuối, bắt buộc lý do, ghi audit; COMPLETED/CANCELLED là trạng thái cuối; chưa cần phê duyệt | TGĐ, Ban QLDA | Sprint 6 |
| BQ-77 | Căn ở mức cổng bán hàng nào thì được ghi nhận Đăng ký mua (BOOKED) và Đặt cọc (DEPOSITED)? Giữ chỗ (HOLD) cần mức HOLD hay BOOKING? | Chặt hơn: BOOKED và DEPOSITED cần cổng `DEPOSIT`; HOLD cần cổng `HOLD` – chờ Pháp chế xác nhận theo Luật KDBĐS 2023 | Pháp chế, GĐ Kinh doanh | Cao |
| BQ-78 | Mở bán lại căn đã hủy (`rerelease`): đích nào được phép (06 ghi READY_FOR_SALE/AVAILABLE + quyền `prop.property.release`; 10 ghi AVAILABLE/LOCKED/NOT_RELEASED + quyền `prop.property.rerelease`)? | Theo tài liệu 10 (nguồn chuẩn); lệnh bị chặn tới khi có quy tắc `PROP_RERELEASE_POLICY` (BQ-57) | GĐ Kinh doanh, Pháp chế | TB |

## G. Vòng đời sản phẩm, bàn giao & bảo hành (Change Request – doc 10)

| ID | Câu hỏi | Giả định tạm | Người trả lời | Mức |
|---|---|---|---|---|
| BQ-53 | Điều kiện tài chính để bàn giao theo từng mẫu HĐ/loại sản phẩm: các đợt nào phải thanh toán; lãi chậm trả có phải tất toán; có cho bàn giao có điều kiện (cam kết) không, ai duyệt? | Không mặc định 100%; theo HĐ, cấu hình `HDO_FINANCIAL_CONDITIONS`; thiếu cấu hình ⇒ chặn | Pháp chế, KTT, GĐKD | **Chặn** (E7) |
| BQ-54 | "Bàn giao có tồn tại cần khắc phục" có được coi là đã bàn giao cho ghi nhận doanh thu, bắt đầu bảo hành, thu phí bảo trì, thời hạn HĐ? | Có (ngày bàn giao thực tế = ngày ký biên bản), chờ KTT xác nhận | KTT, Pháp chế | **Chặn** (E5/E7) |
| BQ-55 | Thời hạn bảo hành theo hạng mục và loại sản phẩm, mức tối thiểu theo quy định hiện hành, ngày bắt đầu tính | Theo HĐ mẫu; mức tối thiểu do pháp chế nhập | Pháp chế, Ban QLDA | Cao |
| BQ-56 | Khách không đến nhận sau thông báo: HĐ có điều khoản "coi như đã bàn giao" không, điều kiện và hệ quả? Quy trình thu hồi/hủy HĐ sau bàn giao? | Tắt; chỉ làm qua lệnh riêng có pháp chế duyệt | Pháp chế | **Chặn** (E7) |
| BQ-57 | Căn đã hủy giao dịch có được mở bán lại trước khi hoàn tiền xong cho khách cũ? Mở lại về AVAILABLE, LOCKED (rà soát giá) hay NOT_RELEASED? Ai ra lệnh? | Về LOCKED, rà soát giá; người ra lệnh ≠ người duyệt hủy | GĐKD, KTT | Cao |
| BQ-58 | Định nghĩa trạng thái thanh toán (chờ / một phần / đúng tiến độ / chậm), số ngày ân hạn, lãi chậm trả có làm trạng thái "chậm" không | Bảng quyết định ở doc 10 §2.2 | GĐKD, KTT | Cao |
| BQ-59 | Ngưỡng chênh lệch diện tích khi bàn giao và cách điều chỉnh giá trị HĐ | Theo HĐ; vượt ngưỡng ⇒ đề xuất phụ lục, không tự điều chỉnh | Pháp chế, KTT | Cao |
| BQ-60 | Điều kiện giao GCN cho khách (thanh toán đủ, đã bàn giao, nghĩa vụ thuế/lệ phí) | Thanh toán đủ + đã bàn giao | Pháp chế | Cao |
| BQ-61 | Hạch toán chi phí sửa chữa/bảo hành: dự phòng bảo hành, trừ tiền giữ lại nhà thầu, chi phí trong kỳ | Theo bên chịu chi phí trên DefectAction | KTT | Cao |
| BQ-62 | Giá trị pháp lý của biên bản bàn giao ký điện tử với khách cá nhân; khi nào bắt buộc ký tay | Hỗ trợ cả hai; mặc định ký tay + scan | Pháp chế | Cao |
| BQ-71 | Bên đã chuyển nhượng HĐ còn được xem lịch sử thanh toán/giao dịch trên cổng khách hàng không, trong bao lâu? | Không; chỉ bên hiện hành | Pháp chế, DPO | Cao |


## Quyết định đã nhận (18/12/2026)
- **BQ-141** – ngân sách theo dõi theo mã chi phí (ADR-040).
- **Hạch toán** – tự động lập bút toán từ nghiệp vụ, **cho phép điều chỉnh** trước khi ghi sổ (ADR-041).
- **BQ-144** – có tính khấu hao tài sản (ADR-042).
- **Đền bù giải phóng mặt bằng** – chưa cần, ngoài phạm vi.
- **Cổng khách hàng và cổng đại lý** – có, là hai cổng riêng.
