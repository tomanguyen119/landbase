# LandBase – ERP AI-first cho chủ đầu tư bất động sản

Tài liệu: `docs/architecture/` (Phase 1 – phân tích), `docs/design/` (Phase 2 – thiết kế, bắt đầu từ `docs/design/README.md`).

## Trạng thái
| Phase | Nội dung | Trạng thái |
|---|---|---|
| 1 | Deep analysis | Xong |
| 2 | System design (+ CR Property Lifecycle & Handover, doc 10) | Xong, đã duyệt |
| 3 | Foundation – sprint 1: khung solution, truy cập dữ liệu + RLS, migrator, Business Rule Registry, outbox, health | Xong |
| 3 | Foundation – sprint 2: đăng nhập/phiên/step-up, phân quyền (RBAC + cổng UserType + pháp nhân ngữ cảnh + SoD), audit, API quản trị tổ chức & Business Rule Registry | Xong |
| 3 | Foundation – sprint 3: workflow phê duyệt dùng chung (ADR-011) – duyệt quy tắc và gán vai trò trọng yếu chạy qua workflow; ủy quyền; thông báo trong ứng dụng | Xong |
| 3 | Foundation – sprint 4: job nền Hangfire trong `LandBase.Worker` (phát sự kiện outbox, nhắc hạn/báo chậm phê duyệt), module Tài liệu (tải lên có kiểm tra loại tệp, phiên bản chỉ ghi thêm, phân loại mật, link tải ký số 5 phút, audit) | Xong |
| 3 | Foundation – sprint 5: AI Gateway mức ĐỌC/GỢI Ý (ADR-012) – tắt mặc định, chặn khi chưa có chính sách dữ liệu được duyệt (BQ-45) và ngân sách tháng; công cụ chỉ đọc chạy dưới quyền người hỏi; guardrails; chuỗi mô hình dự phòng; nhật ký chỉ ghi thêm | Xong |
| 3 | E1 lát 1 – sprint 6 (ADR-013): Dự án (M04: dự án, giai đoạn, cây phân khu/tòa, thành viên, phạm vi dữ liệu theo dự án), Sản phẩm (M06: loại SP, đăng ký SP, bảng hàng), khung trạng thái căn 7 chiều (tài liệu 10: một đường ghi qua thủ tục CSDL, lịch sử chỉ ghi thêm, sự kiện outbox, ràng buộc chéo, khóa/mở khóa có lý do); khung web (`web/`) | Xong |
| 3 | E1 lát 2 – sprint 7 (ADR-014): Pháp lý & cổng bán hàng (M05: văn bản pháp lý có xác minh 4 mắt, danh mục hồ sơ từ quy tắc đã duyệt `SAL_GATE_REQUIREMENTS`, quyết định mở/đóng cổng qua workflow), bảng giá (phiên bản, tính VAT/phí bảo trì/làm tròn theo quy tắc, duyệt, kích hoạt theo ngày hiệu lực), mở bán `READY_FOR_SALE → AVAILABLE`; web: cổng bán hàng, giấy tờ pháp lý, bảng giá, form tạo/sửa dự án–phân khu–sản phẩm | Xong |
| 3 | E1 lát 3 – sprint 8 (ADR-015): chính sách bán hàng (DSL điều kiện/cách tính 03 §5, phiên bản, duyệt qua workflow, xem thử áp dụng – chưa tính chiết khấu báo giá do BQ-15), mẫu lịch thanh toán (đợt theo mốc/cơ sở, kiểm tra trần `COL_PAYMENT_CAPS` khi trình, thử lịch), hộp duyệt web dùng chung | Xong |
| 3 | E2 lát 1 – sprint 9 (ADR-016): CRM – khách hàng với PII mã hóa AES-GCM + băm tra trùng, xem PII đầy đủ có quyền/step-up/lý do/audit/hạn mức, đồng ý theo quy tắc `CRM_CONSENT_PURPOSES`, chống trùng không lộ khách pháp nhân khác, lead (nhập idempotent, SLA, máy trạng thái, chuyển đổi thành khách + cơ hội), hoạt động; web khách hàng & lead | Xong |
| 3 | E2 lát 2 – sprint 10 (ADR-017): Bán hàng M09 – giữ chỗ (CSDL tuần tự hóa tranh chấp căn, hạn mức/gia hạn/hết hạn bằng job), báo giá tính ở M06 (chính sách, VAT, lịch + trần thu, thẩm quyền chiết khấu qua workflow), chấp nhận báo giá, đặt cọc trong quy tắc đã duyệt (cổng mức DEPOSIT, không ghi tiền tay); web giữ chỗ & giao dịch | Xong |
| 3 | E2 lát 3 – sprint 11 (ADR-018): hủy giao dịch đã đặt chỗ và đổi căn trước hợp đồng – đề nghị có duyệt (workflow `TRANSACTION_CANCEL`/`UNIT_SWAP`, người lập/người bán không tự duyệt), giữ căn đích ngay khi lập đổi căn, không ghi tiền tay (đã thu tiền ⇒ chặn tới M12), job hết hạn giữ chỗ tôn trọng đề nghị đang chờ; web thẻ đề nghị trên chi tiết giao dịch | Xong |
| 3 | E3 lát 1 – sprint 12 (ADR-019): Thu tiền M12 – lịch cọc tạo cùng phiếu đặt cọc, phiếu thu chuyển khoản/tiền mặt/POS do một người ghi và **người thứ hai xác nhận** (step-up, không phải người bán), phân bổ vào đợt cọc bằng thủ tục CSDL, cọc đủ ⇒ PAID và giao dịch/căn BOOKED → DEPOSITED, job trạng thái đợt (đến hạn/quá hạn); không hạch toán; web phiếu thu & lịch thanh toán trên chi tiết giao dịch | Xong |
| 3 | E3 lát 2 – sprint 13 (ADR-020): Hợp đồng mua bán M11 – mẫu HĐ có duyệt, soạn HĐ từ giao dịch đã cọc (giá trị chép từ báo giá), 10 kiểm tra nhất quán, rà soát pháp lý, duyệt (workflow `SALE_CONTRACT`), ký tay do một người ghi nhận và **người thứ hai xác nhận**, khi đó giao dịch/căn sang đã ký và lịch thanh toán theo HĐ thay lịch cọc (cọc chuyển sang); thẩm quyền ký hai người; web hợp đồng, mẫu, thẩm quyền ký và thẻ HĐ trên giao dịch | Xong |
| 3 | E3 lát 3 – sprint 14 (ADR-021): thu tiền theo lịch hợp đồng – tự phân bổ khi xác nhận phiếu **chỉ** theo quy tắc `COL_ALLOCATION_ORDER` đã duyệt (không có mặc định, BQ-63), phân bổ tay (không phải người bán), đảo phân bổ bằng dòng âm (step-up, người khác, có lý do, không đảo cọc), công nợ theo đợt; web phân bổ/đảo trên phiếu thu và trang công nợ | Xong |
| 3 | M21 bàn giao lát 1 – sprint 15 (ADR-022): kế hoạch bàn giao có duyệt, kiểm tra đủ điều kiện 4 mắt (8 điều kiện; tài chính **chỉ** theo quy tắc `HDO_FINANCIAL_CONDITIONS` đã duyệt – không mặc định 100%, BQ-53), hẹn – thông báo – kiểm tra hiện trạng, biên bản ký tay có thẩm quyền ký, **lệnh hoàn tất riêng** (người khác người ghi biên bản, chạy lại điều kiện tại ngày bàn giao) cập nhật căn, giao dịch và hạn đợt "khi bàn giao"; trigger CSDL chặn bàn giao sai; web Bàn giao | Xong |
| 3 | M21 bàn giao lát 2 – sprint 16 (ADR-023): checklist kiểm tra có phiên bản, phiên kiểm tra nội bộ/cùng khách, lỗi tồn tại (punch list) có ảnh trước/sau, nghiệm thu 4 mắt, lỗi chặn bàn giao, bàn giao có tồn tại kèm cam kết khắc phục → tự sang "đã bàn giao" khi đóng lỗi cuối; web: mục lỗi trên trang bàn giao | Xong |
| 3 | E4 lát 1 – sprint 17 (ADR-024): M10 đại lý – đối tác kích hoạt 4 mắt, hợp đồng phân phối duyệt qua workflow (điều khoản hoa hồng chép từ HĐ đã ký, chưa tính), phân giỏ căn/phân khu (độc quyền), mở kênh AGENCY cho giữ chỗ với hạn mức theo đại lý; web: trang đại lý, chi tiết HĐ phân phối, chọn đại lý khi giữ chỗ | Xong |
| 3 | E9 lát 1 – sprint 18 (ADR-025): M01 bảng điều hành – schema `rpt` chỉ view, 21 KPI (bảng hàng, bán hàng, CRM, thu tiền, bàn giao) theo định nghĩa, ẩn KPI khi thiếu quyền nguồn, phạm vi dự án; web: thẻ KPI trên Trang chủ | Xong |
| 3 | E4 lát 2 – sprint 19 (ADR-026): M07 marketing – chiến dịch theo pháp nhân/dự án, ghi chi phí theo hóa đơn (số quản trị, chỉ hủy), lead gắn chiến dịch khi tạo (trong pháp nhân/dự án), chi phí/lead, chi phí/chuyển đổi, % ngân sách; web: danh sách + chi tiết chiến dịch, chọn chiến dịch khi tạo lead | Xong |
| 3 | E7 lát 1 – sprint 20 (ADR-027): M13 CSKH – ticket yêu cầu/khiếu nại của khách (kênh, loại, ưu tiên, căn), phân công, SLA phản hồi/xử lý theo quy tắc `CS_TICKET_SLA` cố định khi tạo, chờ khách, giải quyết, mở lại, chỉ đóng khi khách xác nhận, hủy có lý do; khiếu nại về căn cập nhật bộ đếm `OpenComplaintCount`; web: danh sách + chi tiết ticket | Xong |
| 3 | AI lát 2 – sprint 21 (ADR-028): công cụ ĐỌC của module cho trợ lý – `rpt.dashboard_kpis`, `col.installment_aging`, `cs.ticket_list`, `crm.lead_list` + ngữ cảnh màn hình ticket; chạy theo quyền và phạm vi của người hỏi, không công cụ nào ghi dữ liệu | Xong |
| 3 | Web sprint 22 (ADR-029): ngăn trợ lý AI trên thanh đầu (theo quyền `ai.assistant.use`), gửi kèm bản ghi đang xem (ticket), hiện nguồn dữ liệu và trạng thái bị chặn / từ chối | Xong |
| 3 | E5 lát 1 – sprint 23 (ADR-030): M17 sổ cái – tài khoản do doanh nghiệp khai báo (không bộ mặc định, BQ-135), kỳ tháng, khóa kỳ (người, step-up), bút toán thủ công lập – trình – **người thứ hai ghi sổ**, trả lại có lý do, không sửa sau ghi sổ, sửa sai bằng bút toán đảo, cân đối thử; chưa hạch toán tự động (BQ-136); web: tài khoản & kỳ, bút toán, cân đối thử | Xong |
| 3 | E6 lát 1 – sprint 24 (ADR-031): M15 mua sắm – nhà cung cấp (chặn có lý do), đề nghị mua theo dự án duyệt qua workflow `PURCHASE_REQUEST` (không tự duyệt), đơn mua từ đề nghị đã duyệt trong dự toán, **người thứ hai phát hành** (step-up), VAT theo báo giá (BQ-139), nhận hàng theo dòng tới đủ số đặt; web: NCC, đề nghị, đơn, nhận hàng | Xong |
| 3 | E8 lát 1 – sprint 25 (ADR-032): M18 ngân sách dự án – phiên bản theo mã chi phí do doanh nghiệp nhập (BQ-142), duyệt qua workflow `BUDGET` (không tự duyệt), bản mới thay bản cũ, so sánh với cam kết đơn mua đã phát hành và đã nhận (chỉ cảnh báo, BQ-141); web: ngân sách dự án, chi tiết phiên bản | Xong |
| 3 | E8 lát 2 – sprint 26 (ADR-033): M16 tài sản – sổ tài sản (nguyên giá không sửa sau đăng ký, chưa khấu hao – BQ-144/145), điều chuyển vị trí / người giữ / dự án có nhật ký chỉ thêm, thanh lý qua workflow `ASSET_DISPOSAL` (không tự duyệt); web: sổ tài sản, chi tiết | Xong |
| 3 | E7 lát 2 – sprint 27 (ADR-034): M14 thi công – mốc tiến độ dự án / phân khu, công trường báo cáo kèm biên bản, **người thứ hai xác nhận** (step-up); xác nhận làm đến hạn các đợt thu `MILESTONE` cùng mã của lịch HĐ (hạn = ngày xác nhận, BQ-148), sự kiện `Milestone.Confirmed`; web: mốc tiến độ | Xong |
| 3 | E6 lát 2 – sprint 28 (ADR-035): M03 đất đai & đầu tư – sổ thửa đất, **xác minh pháp lý bởi người thứ hai** với GCN đính kèm (sửa dữ liệu pháp lý ⇒ xác minh lại), tranh chấp có lý do; phương án đầu tư với số liệu từ báo cáo khả thi (không tự tính, BQ-151) duyệt qua workflow `INVESTMENT_CASE`; web: thửa đất, phương án | Xong |
| 3 | AI lát 3 – sprint 29 (ADR-036): công cụ ĐỌC `pur.order_list`, `bud.budget_comparison`, `ops.milestone_list`, `land.parcel_list` (chỉ thuật lại tình trạng pháp lý do người ghi nhận), `gl.trial_balance` – theo quyền người hỏi | Xong |
| 3 | AI lát 4 – sprint 30 (ADR-037): 11 tác tử miền (điều hành, kinh doanh, CRM, thu tiền, CSKH, pháp lý, quỹ đất, dự án, mua sắm, tài chính, bàn giao) + **bộ định tuyến rule-first** không tốn token; tác tử chỉ dùng công cụ của mình (chặn trong mã); web hiện tác tử trả lời | Xong |
| 3 | AI lát 5 – sprint 31 (ADR-038): công cụ ĐỌC `hdo.item_list`, `hdo.defect_list` cho tác tử bàn giao (trạng thái do người ghi nhận, không kết luận điều kiện) | Xong |
| 3 | AI lát 6 – sprint 32 (ADR-039): công cụ ĐỌC `prop.inventory_list` (không giá), `sal.transaction_list` cho tác tử kinh doanh / CRM / pháp lý | Xong |
| 3 | Sprint 33 (ADR-040): **ngân sách theo mã chi phí** – dòng đề nghị / đơn mua gắn mã, so sánh theo từng mã (vượt, ngoài ngân sách, chưa gắn mã); web | Xong |
| 3 | Sprint 34 (ADR-041): **hạch toán tự động có điều chỉnh** – quy tắc định khoản do kế toán khai báo, lập bút toán nháp từ phiếu thu / phiếu nhận hàng theo kỳ (không trùng, báo thiếu quy tắc), sửa nháp rồi người thứ hai ghi sổ; web | Xong |
| 3 | Sprint 35 (ADR-042): **khấu hao tài sản** – khai báo số tháng / ngày bắt đầu / giá trị thu hồi, kỳ khấu hao tháng đường thẳng lập nháp – người thứ hai xác nhận, nối hạch toán tự động theo nhóm tài sản; web | Xong |
| 3 | Sprint 36 (ADR-043): **cổng khách hàng riêng** – CĐT mở tài khoản khách; khách xem căn/giao dịch, lịch thanh toán, khoản đã xác nhận, lịch bàn giao, gửi & theo dõi yêu cầu hỗ trợ; khung web /portal | Xong |
| 3 | Sprint 37 (ADR-044): **cổng đại lý riêng** – CĐT mở tài khoản cho đối tác đang hoạt động; đại lý xem hợp đồng phân phối đã duyệt, giỏ hàng được phân kèm trạng thái bán, giao dịch qua đại lý; khung web /agency | Xong |
| 3 | Sprint 38 (ADR-045): **màn hình quản trị hệ thống (M20)** – pháp nhân, người dùng (tạo/khóa/gán vai trò theo phạm vi), vai trò & quyền, quy tắc nghiệp vụ (lập–duyệt có căn cứ), quy trình phê duyệt | Xong |
| 3 | Sprint 39 (ADR-046): **cổng nhà cung cấp** – tài khoản VENDOR gắn nhà cung cấp, xem đơn mua đã phát hành, số lượng đã nhận, phiếu nhận hàng; khung web `/vendor` | Xong |
| 3 | Sprint 40 (ADR-047): **xác thực hai bước (TOTP)** – tự bật/tắt bằng ứng dụng xác thực, mã bí mật mã hóa, chống dùng lại mã, sai mã tính vào khóa tài khoản, quản trị viên đặt lại khi mất máy; quản trị viên đặt mật khẩu tạm khi quên mật khẩu; trang Bảo mật ở mọi cổng | Xong |
| 3 | Sprint 41 (ADR-048): **chuông thông báo** trong ứng dụng và màn hình **ủy quyền duyệt** (tra cứu đồng nghiệp chỉ lộ tên) | Xong |
| 3 | Sprint 42 (ADR-049): **màn hình quản trị AI** – bật/tắt, nhà cung cấp (chỉ tên bí mật), mô hình, hồ sơ, ngân sách & chi phí, chính sách dữ liệu lập–gửi duyệt | Xong |
| 3 | Sprint 43 (ADR-050): màn hình **nghi trùng CRM** (đánh dấu lead trùng / không trùng) và **mẫu checklist kiểm tra bàn giao** (lập nháp, kích hoạt phiên bản, ngừng) | Xong |
| 3 | Sprint 44 (ADR-051): **thư viện tài liệu** – danh sách theo mức mật được phép, phiên bản, tải phiên bản mới, tải xuống qua link ký | Xong |
| 3 | Sprint 45 (ADR-052): **dòng tiền dự kiến** – thu theo đợt còn phải thu, chi theo đơn mua chưa nhận, theo quyền từng nguồn, quá hạn tách riêng | Xong |
| 3 | Sprint 46: hồ sơ khách hàng – **thêm giấy tờ tùy thân** (mã hóa, chống trùng) và **danh sách cơ hội bán hàng** của khách | Xong |
| 3 | Sprint 47: quy tắc nghiệp vụ – **danh sách quy tắc bắt buộc còn thiếu** theo pháp nhân (checklist go-live) và **xem trước phiên bản áp dụng** | Xong |
| 3 | Sprint 48 (ADR-053): **Idempotency-Key** – gửi lại phiếu thu / giữ chỗ / báo giá / đặt cọc / bút toán / nhận hàng không tạo chứng từ thứ hai | Xong |
| 3 | Sprint 49 (ADR-054): **mã khôi phục 2FA** – 10 mã dùng một lần (lưu băm), đăng nhập khi mất điện thoại, tạo bộ mới bằng mật khẩu + mã | Xong |
| 3 | Sprint 50: giao dịch – **sửa bên mua / đồng sở hữu / người bảo lãnh** trước hợp đồng (một người mua chính, tổng tỷ lệ 100%, giữ lịch sử) | Xong |
| 3 | Sprint 51: dự án – **thêm / sửa giai đoạn** (mã, tên, thứ tự, thời gian dự kiến, trạng thái) trên trang chi tiết | Xong |
| 3 | Sprint 52: căn – **cập nhật trạng thái thủ công** theo cấu hình M06 (vd tiến độ xây dựng): kiểm tra trước, lý do bắt buộc, xác thực lại | Xong |
| 3 | Sprint 53: **lịch sử phê duyệt** (luồng duyệt, người xử lý, ý kiến) trên trang chi tiết hợp đồng, ngân sách, kế hoạch bàn giao, yêu cầu mua hàng, thanh lý tài sản | Xong |
| 3 | Sprint 54: kho căn – **bảng tổng hợp** phân khu × loại × trạng thái (theo chiều trạng thái đang chọn) | Xong |
| 3 | Sprint 55: quy tắc – **tra cứu quy tắc đã áp dụng** cho một chứng từ (bằng chứng phiên bản quy tắc) | Xong |
| 3 | Sprint 56: trợ lý AI – **lịch sử trò chuyện** (chỉ của chính người dùng, mở lại, cuộc mới; nội dung đã che PII được báo rõ) | Xong |
| 3 | Sprint 57: **tự đặt lại mật khẩu qua email** (SMTP cấu hình qua biến môi trường, không lộ tài khoản tồn tại, link một lần 30 phút, thu hồi mọi phiên) | Xong |
| 3 | Sprint 58: **email cho thông báo** (job Worker 5 phút, chỉ dòng đã commit, gửi một lần, bật bằng cấu hình) | Xong |
| 3 | Sprint 59: **quét virus tệp tải lên** qua ClamAV (từ chối tệp nhiễm, máy quét lỗi thì không nhận tệp; chưa cấu hình thì ghi rõ "chưa quét") | Xong |
| 3 | Sprint 60: **bắt buộc 2FA theo vai trò** (công cụ cho quản trị viên, mặc định không bắt buộc – BQ-158; chặn API tới khi bật, không cho tự tắt) | Xong |
| 3 | Sprint 61: **số ngày thanh toán nhà cung cấp** trên đơn mua, dòng tiền chi tính theo ngày giao + số ngày (đề xuất BQ-159) | Xong |
| 3 | Sprint 62: **bắt buộc Idempotency-Key** (428) cho POST tạo chứng từ có số / giao dịch tiền (06 §1.6, ADR-060; tắt được bằng cấu hình) | Xong |
| 3 | Sprint 63: **gộp khách trùng thận trọng** – chỉ hồ sơ chưa có chứng từ / giấy tờ / tài khoản cổng, không chuyển dữ liệu, có nhật ký (ADR-061, BQ-160) | Xong |
| 3 | Sprint 64: **người dùng tự tắt / bật email thông báo** (trang Bảo mật; email đặt lại mật khẩu luôn gửi – ADR-062) | Xong |
| 3 | Sprint 65: **mọi POST nghiệp vụ bắt buộc Idempotency-Key** (428 nếu thiếu; web tự gắn khóa – ADR-063) | Xong |
| 3 | Sprint 66: **SMS brandname (eSMS / SpeedSMS / cổng HTTP) và Zalo OA ZNS** – chỉ cần điền tham số; trang quản trị gửi thử + nhật ký (ADR-064) | Xong |
| 3 | Sprint 67: **Nhắc hạn thanh toán qua SMS / Zalo** – chọn số ngày, kênh, nội dung; mỗi đợt nhắc một lần, chỉ khách đã đồng ý (ADR-065) | Xong |
| 3 | Sprint 68: **Nhận diện LandCore** (logo, màu, tên), **menu 9 khu vực** thu gọn + tìm chức năng, **tự động hoá tin nhắn** sinh nhật / nhắc hạn thanh toán / nhắc lịch bàn giao (ADR-066) | Xong |
| 3 | Sprint 69 (ADR-067): **sửa vai trò** – đổi tên, mô tả, quyền; không thêm quyền trọng yếu vào vai trò đang được gán (tránh bỏ qua duyệt hai người); ghi audit | Xong |
| 3 | Sprint 69 (ADR-068): **chuyển người duyệt khi bị kẹt** – quản trị viên chuyển nhiệm vụ đang chờ sang người có quyền duyệt, bắt buộc lý do, không tự nhận; lịch sử REASSIGN + audit | Xong |
| 3 | Sprint 70 (ADR-071): **thông báo thời gian thực** – chuông nhận sự kiện qua Server-Sent Events (`/me/notifications/stream`, token trong header), chỉ hàng đã commit của chính người dùng, nhịp tim 25 s, tối đa 5 luồng/người, kiểm tra lại phiên; tự nối lại có backoff, quay về poll 60 s khi lỗi | Xong |
| 3 | ADR-099: **AI theo màn hình – 12 tác tử có phiên bản** – Điều hành, Đầu tư (gộp quỹ đất), Pháp lý, Dự án, Sản phẩm, Khách hàng, Kinh doanh, Hợp đồng, Thu tiền, CFO (thay FINANCE), Kế toán, CSKH (+ Mua sắm, Bàn giao) với định nghĩa có cấu trúc (vai trò, phạm vi, công cụ, quyền, mức READ/SUGGEST/DRAFT, ghi nhớ, giới hạn); prompt theo tenant có phiên bản nháp → xác nhận (ai.prompt.manage, xác thực lại) → thay thế, khoá nội dung dưới CSDL, mỗi câu trả lời ghi phiên bản; ngữ cảnh `{entityType, entityId}` trên 17+ màn hình chi tiết và nút hỏi nhanh gửi đúng tác tử; công cụ đọc mới cho hợp đồng, pháp lý (không kết luận mở bán), phương án đầu tư, chiến dịch/CPL, đại lý & hoa hồng, tài sản, cơ cấu tổ chức, công thức & giải thích lần tính, bảng giá & tồn kho; chi phí theo tác tử / người dùng / pháp nhân / tính năng (`ai.UsageLog.AgentCode`); chưa điều phối nhiều tác tử (V162) | Xong |
| 3 | ADR-098: **Hướng dẫn sử dụng & trợ giúp trong ứng dụng** – 28 hướng dẫn tiếng Việt theo phân hệ + mục lục + thứ tự thiết lập doanh nghiệp mới (`docs/user-guide/`, đủ bảy mục: quyền, màn hình, thao tác, bốn mắt, lỗi, thiết lập, BQ); nút "Hướng dẫn" ở đầu trang nội bộ và ba cổng mở đúng hướng dẫn theo đường dẫn; hướng dẫn phát hành tĩnh `/help/*.md` lúc build, hiển thị bằng bộ đọc Markdown an toàn; kiểm thử tài liệu: mã lỗi phải có trong `vi.json`, mọi menu có hướng dẫn nêu đúng nhãn, BQ và mã quy tắc phải tồn tại (không migration) | Xong |
| 3 | ADR-096: **Khuyến nghị chuyên gia – báo cáo, CRM, tài liệu, cổng NCC** – dashboard chia sẻ cho người / vai trò / phòng ban chọn (`SHARED_TARGETED`, `rpt.DashboardShare`), cột ngày mặc định theo bộ dữ liệu; tuổi nợ từ ngày đến hạn với mốc theo tenant (mặc định 30/60/90/180, chờ KTT), doanh số đại lý theo sự kiện (huỷ ghi âm kỳ huỷ), cam kết = PO còn mở; xuất kèm mã; trường tuỳ chỉnh chặn thêm từ khoá DLCN, bắt buộc phân loại + mục đích, khoá sau ký, lọc "Chưa nhập"; mục đích tự động hoá khai sẵn ở trạng thái tắt, giờ yên lặng / giới hạn gửi theo tenant trong khung cứng, `SET_FIELD` theo danh sách trắng; viện dẫn Luật 91/2025 + NĐ 356/2025; đọc số bằng chữ theo tenant / mẫu, kinh doanh chỉ sinh thông báo thanh toán, HĐMB sinh ra là dự thảo, BBBG thiếu số liệu bị chặn trừ mẫu điền tay; lý do không đạt bắt buộc, mở lại lead cần lý do và được đếm, chốt thắng cần đặt cọc; đổi tài khoản ngân hàng NCC qua duyệt, người tạo tài khoản cổng không được duyệt, rà soát tài khoản cổng (V160) | Xong |
| 3 | ADR-094: **Khuyến nghị chuyên gia BĐS** (BQ-187, 197..204) – trần thu tiền theo luật kiểm trên giá mới khi đổi phương thức (`COL_PAYMENT_CAPS` thêm cọc tối đa, trần bên bán có vốn nước ngoài, căn cứ; gồm tiền đã thu; `PMC_LEGAL_CAP_EXCEEDED`); biến công thức `TRANSACTION.COLLECTED_TO_DATE`; `PROP_PRICE_FORMULA_SETTINGS` (giá trên niêm yết mặc định tắt, chiết khấu công thức không vào hạn mức riêng lẻ nhưng vào tổng tối đa) và thông báo GĐKD khi xác nhận / hết hiệu lực công thức giá; ký phụ lục lùi tối đa 30 ngày (`CTR_PAYMENT_METHOD_CHANGE_SETTINGS`), cảnh báo đợt quá hạn ngay, tự chia lại lịch khi tiền về giữa duyệt và ký; hết hiệu lực công thức cần lý do, không hồi tố, chặn khi đang dùng mà chưa có bản kế tiếp; chỉ tenant vận hành nhập danh mục hành chính ở bản SaaS; tên tỉnh / xã theo ngày tính công thức và kiểm tra số đếm mỗi đợt nạp (V158) | Xong |
| 3 | ADR-095: **Khuyến nghị chuyên gia BĐS cho phạt chậm trả, khuyến mãi, hoa hồng** – trần lãi chậm trả 20%/năm là dữ liệu hệ thống có hiệu lực theo ngày (`core.LegalLimit`, chặn chính sách vượt trần và kẹp khi tính), tách phạt vi phạm hợp đồng (`ContractPenaltyPct`, loại `NONE`), thiết lập doanh nghiệp `COL_LATE_PENALTY_SETTINGS` (gồm VAT, không tính trên cọc / KPBT, làm tròn xuống – chờ pháp chế / KTT), ân hạn theo đợt, miễn giảm một phần bốn mắt; khuyến mãi trừ tổng giá + hiển thị theo đợt + cờ ưu đãi có điều kiện, đặt cọc sớm theo ngày nộp đủ cọc (`date.deposit`, tạm tính ⇒ có điều kiện); hoa hồng tính sản lượng theo mã chính sách qua phiên bản (`AGY_COMMISSION_SETTINGS`), không tính lại kỳ đã chốt, quyền ghi đã chi riêng cho kế toán + tách nhiệm vụ; chuyển 242 sang căn mới khi đổi căn và phân bổ thưởng theo giá thuần (`AGY_COMMISSION_ACCOUNTING_SETTINGS` – chờ KTT), TNCN chốt tại ngày chi với cảnh báo chia nhỏ (V159) | Xong |
| 3 | ADR-093: **Danh mục đơn vị hành chính chuẩn mới** (34 tỉnh, 2 cấp, 19/2025/QĐ-TTg, từ 01/07/2025) – `core.AdminUnit` dữ liệu quốc gia chỉ đọc, có phiên bản theo ngày hiệu lực; dữ liệu gốc từ nguồn đã ghi commit + sha256 (3.321 xã, kiểm tra tổng số), ba thay đổi 2026 thành đợt riêng; nhập CSV/XLSX → kiểm tra → xem trước → xác nhận / bỏ, có nhật ký kiểm toán (quyền Critical, bước 2); dự án kiểm tra tỉnh / xã (xã phải thuộc tỉnh) với ô chọn, mã cũ đọc được và phải sửa khi chỉnh; thửa đất thêm mã tỉnh / xã tuỳ chọn; trường công thức `PROJECT.PROVINCE_CODE / PROVINCE_NAME / COMMUNE_CODE` (V157) | Xong |
| 3 | ADR-092: **Giá theo phương thức thanh toán bằng công thức** (nhóm `PRICE_BY_PAYMENT_METHOD`): phương thức chỉ định công thức (kiểm tra khi lưu, bắt buộc có bản đã xác nhận khi trình / duyệt), báo giá dùng công thức cho giá sau chiết khấu và lưu mã / phiên bản / snapshot (đóng băng, tính lại giống hệt), lỗi công thức không lặng lẽ quay về giá cũ; đổi phương thức dùng `FormulaPaymentMethodRepricer`; **sau ký đổi giá bằng phụ lục** (tiền đã thu giữ nguyên, phần còn lại xếp lại, giá mới thấp hơn số đã thu bị từ chối, không bút toán), phụ lục **có hiệu lực từ ngày ký** ghi nhận (BQ-192); công thức **xác nhận không qua duyệt**, làm tròn mặc định **lên** cho tiền VND, tiền đất lấy từ dòng bảng giá của sản phẩm (BQ-194) (V156) | Xong |
| 3 | ADR-091: **Bộ máy công thức tính động** dùng chung (`IFormulaEngine`): ngôn ngữ công thức an toàn (không eval, decimal, IF/AND/OR/MIN/MAX/ROUND/CEILING/FLOOR, ngày, chuỗi, gọi `FORMULA("…")`), từ điển biến (nhập / dữ liệu hệ thống theo danh sách trắng, quyền xem giá trị), công thức theo 15 nhóm nghiệp vụ có **phiên bản** + điều kiện áp dụng + ngày hiệu lực + phạm vi, duyệt bốn mắt qua workflow `FORMULA_VERSION`, bất biến bằng trigger, khôi phục = bản nháp mới, chặn vòng tham chiếu, giới hạn độ phức tạp / thời gian; **snapshot** công thức + đầu vào + từng bước cho chứng từ, tính lại đối chiếu; mô phỏng (từng bước, so sánh phiên bản, trường hợp biên); không cài sẵn công thức pháp lý – chỉ mẫu tham khảo chép thành nháp; nhóm `PRICE_BY_PAYMENT_METHOD` sẵn sàng cho ADR-090 (V155) | Xong |
| 3 | ADR-090: **Đổi phương thức thanh toán** sau khi chấp nhận báo giá / đặt cọc: tính lại qua điểm nối giá `IPaymentMethodRepricer` (mặc định = máy tính báo giá + chính sách bán hàng, lưu kết quả và mã / phiên bản công thức để ADR-091 cắm vào), so sánh trước / sau, duyệt 4 mắt qua workflow PAYMENT_METHOD_CHANGE (AI không duyệt); trước ký thay báo giá + phiên bản hợp đồng nháp mới; sau ký là phụ lục chỉ xếp lại phần chưa thu, đợt cũ SUPERSEDED, phạt cũ giữ nguyên; không ảnh hưởng kế toán; chính sách phạt đã ký có hiệu lực mãi (BQ-183/184); câu thời hạn theo doanh nghiệp (BQ-185) và quy định bắt buộc chính sách phạt (BQ-186, mặc định không) | Xong |
| 3 | ADR-089: **Phương thức thanh toán** (tên hiển thị của mẫu lịch thanh toán): mỗi đợt có **thời hạn bằng chữ** (gợi ý theo điều kiện đến hạn, sửa khi nháp, đóng băng khi duyệt) in vào HĐMB / phiếu báo khi chưa có ngày (`{{dueTerm}}`); phương thức gắn **chính sách phạt chậm thanh toán** đã duyệt (cùng pháp nhân, dự án hoặc toàn pháp nhân; kiểm tra khi trình và duyệt), chụp vào lịch hợp đồng khi ký và được dùng trước khi tính phạt; báo giá, hợp đồng, cổng khách hàng hiện phương thức + tóm tắt phạt; không có mức phạt mặc định | Xong |
| 3 | ADR-088: **Lý do mất lead / thua cơ hội** (danh mục `CRM_LOST_REASON` 2 cấp, 7 mục gieo sẵn, bắt buộc khi đóng mất, mục ngừng dùng bị từ chối) – đóng thắng / thua và mở lại cơ hội, mở lại lead đã mất bằng quyền riêng `crm.lead.reopen` / `crm.opportunity.reopen`, có audit, vẫn phát `Lead.StatusChanged`; **thẻ khách hàng** (`CRM_CUSTOMER_TAG` + bảng `crm.CustomerTag`, chip màu, gắn / gỡ có audit, lọc danh sách ANY/ALL); Report Studio `LEADS` có cột “Lý do mất” kèm nhãn tenant (V152) | Xong |
| 3 | ADR-085: **Tạo tài liệu từ mẫu Word (.docx)** có trường trộn `{{…}}` và dòng lặp `{{#installments}}…{{/installments}}` cho HĐMB, thỏa thuận đặt cọc, phiếu báo thanh toán, thông báo / biên bản bàn giao, thông báo phạt chậm trả – mẫu dùng chung bảng `ctr.ContractTemplate`, duyệt `DOC_TEMPLATE` (người tải lên không tự duyệt, mẫu đã duyệt bất biến), danh mục trường trong code, **số tiền bằng chữ**, PII chỉ khi có quyền lúc tạo, lưu qua kho tài liệu kèm phiên bản mẫu + SHA-256 dữ liệu / tệp, tạo lại = phiên bản mới, không đổi trạng thái; chỉ .docx (không PDF) | Xong |
| 3 | ADR-084: **Report Studio** vẽ bằng thư viện biểu đồ chung (bảng/cột/đường/tròn/KPI), **trường tuỳ chỉnh** không nhạy cảm thành cột lọc/nhóm (qua view `rpt`, theo phạm vi người xem), **nhãn danh mục** của tenant trong kết quả và tệp xuất, tập dữ liệu **`COMMISSION_LINES`**; bộ chọn dự án/loại sản phẩm/người dùng cho trường tuỳ chỉnh; lọc trường tuỳ chỉnh ở danh sách dự án/lead/hợp đồng; **KPI so với kỳ trước cùng độ dài** | Xong |
| ADR-080 | Thuế & hạch toán hoa hồng đại lý (cơ chế, BQ-24): 5 tham số thuế / phương án ghi nhận chi phí là quy tắc nghiệp vụ KTT duyệt (không mặc định – thiếu thì chặn `RULE_NOT_CONFIGURED`), hồ sơ thuế người nhận (doanh nghiệp / cá nhân có cảnh báo Luật KDBĐS 2023, giấy tờ PII / nhân viên), hóa đơn GTGT nhập đúng như phát hành + cảnh báo lệch, khấu trừ TNCN theo ngưỡng / cam kết, chặn chi khi thiếu hóa đơn, cờ tiền mặt, xuất HROnline; sự kiện hạch toán (bảng kê, chi, phân bổ khi bàn giao / hủy, thu hồi) là nguồn bút toán nháp theo quy tắc định khoản kế toán khai báo; sổ TNCN, hoa hồng treo, đã phân bổ (CSV) | Phase 3 – đã hiện thực |
| 3 | ADR-083: **khuyến mãi cấu hình được** – mở rộng chính sách bán hàng: điều kiện (căn/tầng/đợt mở bán/đại lý/khách cũ/số căn/thanh toán nhanh/giữ chỗ sớm), ưu đãi (% đợt thanh toán, quà tặng, hỗ trợ lãi suất, miễn phí quản lý), quy tắc cộng dồn + tổng tối đa (vượt ⇒ duyệt `QUOTATION_DISCOUNT`), suất/ngân sách giữ–xác nhận–trả lại an toàn đồng thời, mô phỏng chỉ đọc, báo cáo + tập dữ liệu `PROMOTIONS`; không ghi sổ, không chi trả | Xong |
| 3 | Sprint (ADR-082): **Danh mục động & phạt chậm thanh toán** – một cơ chế danh mục theo tenant (mã bất biến, ngừng dùng ẩn khi nhập mới nhưng giữ lịch sử, chỉ xóa mục chưa dùng, 2 cấp, màu) cho nguồn lead / kênh chiến dịch, loại & kết quả hoạt động, phân đoạn khách hàng, phân loại chi tiết ticket, trang Quản trị › Danh mục; bộ tính phạt chậm thanh toán không có mặc định (BQ-18), chính sách theo pháp nhân / dự án có phiên bản và duyệt bốn mắt, tính thử theo ngày trên nợ gốc quá hạn, thông báo phạt lập – duyệt – phát hành – miễn có người thứ hai, không đổi công nợ, không ghi sổ | Xong |
| 3 | Sprint (ADR-081): **Quy tắc tự động hoá do doanh nghiệp tự cấu hình** – "Khi [sự kiện] và [điều kiện] thì [hành động]" với 16 sự kiện (lead, giữ chỗ, cọc, hợp đồng, đợt thanh toán, phiếu thu, ticket CSKH, lịch bàn giao, trạng thái căn), điều kiện VÀ / HOẶC có kiểu, chỉ 3 hành động an toàn (gửi tin theo đồng ý + giờ yên lặng, thông báo, tạo việc cần làm), chờ có kiểm tra lại điều kiện, kích hoạt 4 mắt có step-up, chạy một lần, giới hạn / giờ, chống lặp, chạy thử với dữ liệu gần đây, nhật ký thực thi | Xong |
| 3 | ADR-076: **hoa hồng đại lý cấu hình được** (BQ-33) – chính sách có phiên bản, phạm vi và độ ưu tiên, duyệt bốn mắt, bất biến khi áp dụng; quy tắc phần trăm theo cơ sở giá / cố định mỗi căn / bậc thang (cả kỳ hoặc lũy tiến) / thưởng chỉ tiêu / ghi đè / trần; giai đoạn ghi nhận (cọc, ký HĐMB, % thanh toán, bàn giao); thu hồi khi hủy; tính lại idempotent (nút + job); thử chính sách; bảng kê theo đại lý và kỳ, đại lý xác nhận / khiếu nại trên cổng, duyệt bốn mắt, ghi nhận đã chi – số tiền trước VAT, không thuế, không ghi sổ, không chuyển tiền | Xong |
| ADR-079 | Trường dữ liệu tuỳ chỉnh: định nghĩa theo tenant + loại đối tượng (9 kiểu, mã bất biến, không regex tự do, chặn trường PII, trường nhạy cảm), giá trị cột theo kiểu ở `core`, quyền theo đối tượng qua adapter module, lọc danh sách sản phẩm / khách hàng `cf.*`, trang quản trị kéo-thả + mục "Thông tin bổ sung" trên 5 màn hình chi tiết | Phase 3 – đã hiện thực |
| 3 | Sprint (ADR-078): **M19 Báo cáo tự thiết kế (lát 2)** – thêm 7 bộ dữ liệu (ticket CSKH, tuổi nợ phải thu, đơn mua & cam kết, ngân sách – cam kết theo mã chi phí, hạng mục bàn giao, phễu marketing, bán hàng kênh đại lý), gộp ngày / tuần / tháng / quý / năm giờ VN, đếm phân biệt / min / max, chỉ số tính toán an toàn (÷0 ⇒ trống), top-N, pivot có tổng, xuất Excel có audit, lịch gửi email định kỳ theo phạm vi từng người nhận kèm nhật ký gửi | Xong |
| 3 | Sprint (ADR-077): **Dashboard động** – người dùng tự dựng lưới widget (thẻ KPI so kỳ trước + sparkline, cột nhóm / chồng, đường / vùng, tròn, bảng) trên bộ dữ liệu Report Studio hoặc báo cáo đã lưu, cấu hình hiển thị kiểm tra ở server; chia sẻ bố cục nhưng số liệu luôn theo quyền và phạm vi của người xem; bộ lọc thời gian / dự án / pháp nhân, tự làm mới, CSV từng widget, đặt làm trang chủ, tạo bản sao, 4 mẫu (Kinh doanh, Thu tiền & công nợ, Kho căn, Marketing & lead); thư viện biểu đồ SVG dùng chung (định dạng tỷ / triệu, sáng / tối, bàn phím, xem dạng bảng) | Xong |
| 72 | AI soạn nháp (DRAFT): "Soạn trả lời" ticket CSKH, "Soạn tin nhắc nợ" cho đợt thanh toán – qua AI Gateway, không công cụ, dữ liệu khách bọc UNTRUSTED, che PII, audit `AI_DRAFT_SUGGESTED`, không gửi/không lưu | ADR-072 |
| ADR-069 | Khoá API cho hệ thống đối tác: `X-Api-Key`, mỗi khoá một tài khoản dịch vụ SYSTEM theo pháp nhân, quyền qua vai trò, không bao giờ duyệt / step-up, chỉ lưu băm, hiện một lần, thu hồi, hạn dùng, giới hạn tần suất theo khoá; trang "Khoá API đối tác" |
| 3 | Sprint (ADR-073): **M19 Báo cáo tự thiết kế (lát 1)** – 6 bộ dữ liệu khai báo trong mã trên view `rpt` (bảng hàng, sự kiện giao dịch, hợp đồng, công nợ theo đợt, tiền đã thu, lead), truy vấn chỉ theo cột cho phép (chiều / tổng – trung bình – đếm / lọc, tối đa 5000 dòng) trong phạm vi quyền nguồn, báo cáo lưu riêng hoặc chia sẻ (chỉ người tạo sửa / xóa), xuất CSV có audit; web: trang Báo cáo tự thiết kế với biểu đồ cột | Xong |
| 3 | Sprint ? (ADR-074): **M02 Nhân sự – tổ chức (lát 1)** – phòng ban theo pháp nhân (cây, trưởng phòng, không vòng), chức danh, hồ sơ nhân viên gắn người dùng nội bộ (phòng ban, chức danh, quản lý trực tiếp, không vòng); người duyệt workflow **trưởng phòng / quản lý trực tiếp** của người trình (vẫn cần quyền duyệt, 4 mắt); trang "Sơ đồ tổ chức"; không lương / bảo hiểm / thuế | Xong |
| 3 | Phase 3 (ADR-070): **kho tệp S3-compatible** (AWS S3 / MinIO / Viettel / VNPT / CMC, chọn bằng cấu hình, khóa chỉ từ kho bí mật) và **link chia sẻ tài liệu ra ngoài** – một phiên bản, có hạn (mặc định tối đa 7 ngày), giới hạn lượt tải, token hiện một lần chỉ lưu SHA-256, không cho tài liệu mật / chưa quét sạch, endpoint công khai giới hạn tần suất, nhật ký truy cập, thu hồi, audit | Xong |
| 3 | ADR-075: **cổng nhà cung cấp lát 2** – nhà cung cấp xác nhận (ngày giao cam kết) / từ chối (có lý do) đơn đã phát hành một lần; gửi hóa đơn kèm tệp PDF/XML (quét virus, chặn trùng số); mua hàng xem xét chứng từ (quyền `pur.invoice.review`) – không ghi sổ, không công nợ, không thanh toán (BQ-140) | Xong |

## Cấu trúc mã
```
src/BuildingBlocks/LandBase.SharedKernel      lỗi chuẩn, phân trang, đồng hồ (ngày nghiệp vụ giờ VN), làm tròn tiền
src/Platform/LandBase.Platform.Abstractions   DataContext (tenant/pháp nhân/người dùng), IDbSession, IBusinessRules, IOutbox, IPermissionChecker
src/Platform/LandBase.Platform.Data           DbSession (SESSION_CONTEXT read-only cho RLS), Dapper, MigrationRunner
src/Platform/LandBase.Platform.Rules          tra cứu quy tắc theo phạm vi/hiệu lực, quy trình lập–duyệt (maker–checker), đồng bộ định nghĩa
src/Platform/LandBase.Platform.Integration    OutboxWriter (sự kiện ghi cùng transaction nghiệp vụ), OutboxDispatcher (giao ít nhất một lần, chống trùng theo handler)
src/Platform/LandBase.Platform.Identity       đăng nhập, JWT 15', refresh token xoay vòng + phát hiện dùng lại, khóa tài khoản, step-up, đổi mật khẩu, người dùng, bootstrap tenant
src/Platform/LandBase.Platform.Authorization  danh mục quyền, kiểm tra quyền (cổng UserType, step-up, HumanOnly), ScopeJson v1, pháp nhân ngữ cảnh, vai trò & phân công,
                                              tra ngược "ai có quyền X trên pháp nhân Y" (tìm người duyệt), workflow ROLE_ASSIGNMENT
src/Platform/LandBase.Platform.Workflow       engine phê duyệt: định nghĩa có phiên bản, bước ANY/ALL, ngưỡng, SLA, ủy quyền, trả lại, rút lại, lịch sử
src/Platform/LandBase.Platform.Notifications  thông báo trong ứng dụng (ghi cùng transaction)
src/Platform/LandBase.Platform.Documents      tài liệu: kiểm tra loại tệp theo nội dung, SHA-256, phiên bản chỉ ghi thêm, mức mật, link tải ký HMAC có hạn, kho tệp (Local)
src/Platform/LandBase.Platform.AI.Abstractions  hợp đồng trung lập nhà cung cấp (LlmCall/LlmResult, ILlmProvider), mô tả công cụ AI, mức hành động L1–L5, quy tắc đăng ký công cụ
src/Platform/LandBase.Platform.AI.Infrastructure adapter Anthropic trên SDK C# chính thức (effort/strict theo danh mục mô hình, không ép tool_choice)
src/Platform/LandBase.Platform.AI             AI Gateway (công tắc tắt, hồ sơ mô hình, chính sách dữ liệu, ngân sách, dự phòng), guardrails, công cụ chỉ đọc, trợ lý chat, quản trị AI
src/Platform/LandBase.Platform.Jobs           Hangfire trên SQL Server (schema [hangfire]), chạy job trong scope hệ thống, khóa phân tán theo job
src/Modules/Project/LandBase.Modules.Project[.Contracts]    M04 dự án: CRUD có rowVersion, giai đoạn, cây phân khu (chặn vòng), thành viên; IProjectAccess (phạm vi dự án)
src/Modules/Property/LandBase.Modules.Property[.Contracts]  M06 sản phẩm: loại SP, đăng ký SP, bảng hàng/tổng hợp; PropertyStatusRules + IPropertyStatusService (đường ghi trạng thái duy nhất)
src/Modules/Collection/LandBase.Modules.Collection[.Contracts] M12 thu tiền: lịch cọc/HĐ, phiếu thu hai người, phân bổ theo quy tắc/tay + đảo qua thủ tục CSDL, công nợ theo đợt, job trạng thái đợt (ADR-019)
src/Modules/Contract/LandBase.Modules.Contract[.Contracts]    M11 hợp đồng: mẫu, soạn từ giao dịch, 10 kiểm tra, rà soát pháp lý, duyệt, ký hai người, lịch theo HĐ
src/Modules/Agency/LandBase.Modules.Agency[.Contracts]        M10 đại lý: đối tác, HĐ phân phối (workflow), phân giỏ; IAgencyDirectory cho M09 (giữ chỗ kênh đại lý)
src/Modules/Reporting/LandBase.Modules.Reporting[.Contracts]    M01 bảng điều hành: KPI từ view `rpt.*`, ẩn theo quyền nguồn
src/Modules/Marketing/LandBase.Modules.Marketing[.Contracts]    M07 marketing: chiến dịch, chi phí ghi nhận; IMarketingDirectory cho M08 (gắn lead)
src/Modules/CustomerService/LandBase.Modules.CustomerService[.Contracts]  M13 CSKH: ticket, SLA theo quy tắc, nhật ký xử lý, bộ đếm khiếu nại của căn
src/Modules/Accounting/LandBase.Modules.Accounting[.Contracts]  M17 sổ cái: tài khoản, kỳ, bút toán hai người, bút toán đảo, cân đối thử
src/Modules/Procurement/LandBase.Modules.Procurement[.Contracts]  M15 mua sắm: nhà cung cấp, đề nghị mua (workflow), đơn mua 2 người, nhận hàng
src/Modules/Budget/LandBase.Modules.Budget[.Contracts]        M18 ngân sách: phiên bản theo mã chi phí (workflow), so với cam kết mua hàng (IProcurementCommitments)
src/Modules/Asset/LandBase.Modules.Asset[.Contracts]          M16 tài sản: sổ tài sản, điều chuyển có nhật ký, thanh lý (workflow)
src/Modules/Construction/LandBase.Modules.Construction[.Contracts]  M14 thi công: mốc tiến độ báo cáo / xác nhận 2 người → hạn đợt thu MILESTONE (M12)
src/Modules/Land/LandBase.Modules.Land[.Contracts]            M03 đất đai & đầu tư: thửa đất (xác minh 2 người), phương án đầu tư (workflow)
src/Hosts/LandBase.Api                        API /api/v1/auth, /security, /core, /core/rules, /wf, /me/notifications, /doc, /ai, /prj, /prop, /crm, /sal, /ctr, /pay, /col, /gl, /pur, /bud, /ast, /ops, /land, /ivm; xử lý lỗi chuẩn; giới hạn tần suất đăng nhập; không tự migrate
src/Hosts/LandBase.Migrator                   công cụ duy nhất được đổi schema (kể cả bảng Hangfire); --bootstrap tạo tenant + quản trị đầu tiên; --add-admin thêm quản trị
src/Hosts/LandBase.Worker                     máy chủ job (không HTTP), login Worker thuộc landbase_system; --run <job-id> chạy một job một lần
web/                                          SPA nội bộ (React 18 + TS + Vite + Tailwind + React Query + React Router): đăng nhập/step-up, shell theo quyền, dự án, bảng hàng, sản phẩm
database/                                     mô hình dữ liệu, generator, migrations (xem database/README.md)
tests/                                        Unit, Architecture, Integration (SQL Server thật)
```

## Chạy local
Yêu cầu: .NET SDK 8 (`global.json`), Node 22 (generator), Docker.

```bash
# 1. CSDL dev (mật khẩu đặt trong deploy/docker/.env – file này bị git-ignore)
docker compose -f deploy/docker/docker-compose.dev.yml --env-file deploy/docker/.env up -d

# 2. Tạo login ứng dụng (mật khẩu tự sinh / lấy từ kho bí mật)
sqlcmd -S localhost,14333 -U sa -C -i database/security/create-logins.sql \
  -v RuntimeLogin=landbase_api RuntimePassword=... SystemLogin=landbase_worker SystemPassword=... \
     MigratorLogin=landbase_migrator MigratorPassword=... DatabaseName=LandBase_dev

# 3. Migrate (chỉ bằng Migrator, tài khoản migrator)
export Database__MigrationConnectionString="Server=localhost,14333;Database=LandBase_dev;User Id=landbase_migrator;Password=...;TrustServerCertificate=True"
export Database__RuntimeUser=landbase_api Database__SystemUser=landbase_worker
dotnet run --project src/Hosts/LandBase.Migrator            # --check: liệt kê migration chưa áp dụng, exit 2 nếu có

# 3b. Tenant đầu tiên + quản trị (một lần; mật khẩu lấy từ kho bí mật, phải đổi khi đăng nhập lần đầu)
Bootstrap__TenantCode=DEMO Bootstrap__TenantName="..." Bootstrap__AdminUserName=admin Bootstrap__AdminEmail=... \
Bootstrap__AdminFullName="..." Bootstrap__AdminPassword=... dotnet run --project src/Hosts/LandBase.Migrator -- --bootstrap
# 3c. Quản trị thứ hai (bắt buộc để duyệt gán vai trò trọng yếu – một người không tự duyệt việc nâng quyền, ADR-011)
Bootstrap__TenantCode=DEMO Bootstrap__AdminUserName=admin2 Bootstrap__AdminEmail=... Bootstrap__AdminFullName="..." \
Bootstrap__AdminPassword=... dotnet run --project src/Hosts/LandBase.Migrator -- --add-admin
# 3d. Sau khi đăng nhập: khai báo chuỗi duyệt (POST /api/v1/wf/definitions) cho ROLE_ASSIGNMENT và từng nhóm BUSINESS_RULE.
#     Hệ thống không tạo sẵn chuỗi duyệt nào; thiếu chuỗi duyệt ⇒ trình duyệt bị chặn với WF_NOT_CONFIGURED.

# 4. API với tài khoản runtime (không DDL) và khóa ký token (base64 ≥ 32 byte, từ kho bí mật)
export Database__ConnectionString="Server=localhost,14333;Database=LandBase_dev;User Id=landbase_api;Password=...;TrustServerCertificate=True"
export Auth__SigningKey="$(openssl rand -base64 32)"
export Documents__UrlSigningKey="$(openssl rand -base64 32)" Documents__LocalRoot=/var/lib/landbase/files   # ngoài web root
# Khóa mã hóa dữ liệu cá nhân (AES-256, đúng 32 byte) + khóa băm tra trùng (≥ 32 byte) – CHỈ từ kho bí mật; mất khóa = mất dữ liệu PII.
export Pii__Keys__k2026="$(openssl rand -base64 32)" Pii__ActiveKeyId=k2026 Pii__HashKey="$(openssl rand -base64 32)"
export AiSecrets__anthropic_main="<khóa API từ kho bí mật>"   # tùy chọn; CSDL chỉ lưu TÊN bí mật (ai.Provider.ApiKeySecretName)
dotnet run --project src/Hosts/LandBase.Api                 # /health/live, /health/ready, POST /api/v1/auth/login …

# 4b. Web (dev): Vite proxy /api → API (mặc định http://localhost:5132, đổi bằng LANDBASE_API) để cookie refresh cùng nguồn
cd web && npm ci && npm run dev                              # http://localhost:5173 ; npm test (đơn vị + ranh giới import + tương phản token), npm run build

# 5. Worker (job nền) với login Worker (thuộc landbase_system; khởi động sẽ dừng nếu không phải)
Database__ConnectionString="Server=localhost,14333;Database=LandBase_dev;User Id=landbase_worker;Password=...;TrustServerCertificate=True" \
  dotnet run --project src/Hosts/LandBase.Worker            # outbox-dispatch mỗi phút, workflow-sla mỗi 15'; --run <job-id> để chạy một lần
```

## Kiểm thử
```bash
node database/model/generate.mjs --check      # SQL sinh ra khớp mô hình
dotnet test tests/LandBase.UnitTests
dotnet test tests/LandBase.ArchitectureTests
LANDBASE_TEST_SQL_ADMIN="Server=localhost,14333;User Id=sa;Password=...;TrustServerCertificate=True" \
  dotnet test tests/LandBase.IntegrationTests   # tạo CSDL + login ngẫu nhiên, chạy toàn bộ migration, xóa khi xong
```
Integration test bị **bỏ qua** (không giả lập) khi không có `LANDBASE_TEST_SQL_ADMIN`; CI luôn chạy với SQL Server thật.

## Nguyên tắc không đổi
Không hard-code bí mật · AI không ghi trực tiếp CSDL · không tự giả định quy tắc pháp lý/kế toán/tài chính (quy tắc chưa cấu hình ⇒
`RULE_NOT_CONFIGURED`, không có giá trị mặc định) · không dữ liệu giả thay nghiệp vụ · thay đổi production rủi ro cao phải được duyệt trước.

## Hạn chế đã biết (sẽ làm ở các sprint sau)
- 2FA (TOTP) đã có nhưng chưa bắt buộc theo vai trò (BQ-158), chưa có mã khôi phục, passkey; **chưa có quên mật khẩu tự phục vụ** (cần kênh e-mail/SMS được duyệt) –
  hiện quản trị viên đặt mật khẩu tạm. Cổng khách hàng / đại lý / nhà cung cấp lát 1 chỉ xem (+ gửi yêu cầu hỗ trợ); tự giữ chỗ, đăng ký khách, thanh toán trực tuyến, tải hợp đồng
  chờ BQ-155/156; nhà cung cấp xác nhận đơn / gửi hóa đơn chờ BQ-157.
- Quyền và pháp nhân được đọc từ CSDL **mỗi request** (thu hồi có hiệu lực ngay) – chưa có cache Redis (05 §3.6).
- Scope Resolver (lọc dữ liệu theo dự án/phân khu/kênh/chủ sở hữu, 05 §3.3–3.5) làm cùng module nghiệp vụ đầu tiên (E1) vì cần neo thực thể;
  hiện ScopeJson đã được kiểm tra hợp lệ khi gán và lưu.
- Người duyệt workflow: chỉ phân công phạm vi `all` hoặc bao trọn pháp nhân được tính (thận trọng) cho đến khi có Scope Resolver; chưa có
  loại người duyệt theo phòng ban/quản lý dự án; chưa có `wf.instance.admin` (chuyển người duyệt cho phiên bị kẹt). Job SLA chỉ **nhắc và
  báo** (người duyệt; người trình + quản trị tenant), không tự chuyển người duyệt – ai nhận báo chậm và có được chuyển hay không là BQ-73.
- Tài liệu: mới có kho `Local` (dev / một node hoặc volume dùng chung); adapter MinIO/S3 làm cùng hạ tầng triển khai. **Chưa nối máy quét
  virus**: phiên bản lưu với `ScanStatus = NOT_SCANNED` (không bao giờ báo "sạch" khi chưa quét). Chưa có watermark khi tải tài liệu mật,
  link chia sẻ ra ngoài (`doc.document.share`), ACL theo thực thể gốc (hiện lọc theo pháp nhân + mức mật), lưu trữ/hủy theo thời hạn (BQ-74), dọn tệp mồ côi khi ghi CSDL lỗi. Tệp PII bị chặn cho
  tới khi module CRM đăng ký `crm.customer.pii.view`.
- Hangfire dashboard chưa bật (Worker không có HTTP); xem job qua log và bảng `[hangfire]`.
- Thông báo mới ở mức trong ứng dụng (đọc qua API); chưa đẩy thời gian thực (SignalR), e-mail, SMS/Zalo.
- Idempotency-Key, ETag/RowVersion, OpenTelemetry, giới hạn tần suất phân tán – chưa làm.
- AI: router mô hình (R3), hỏi lại khi mơ hồ (R4), planner DAG / ủy quyền đa tác tử, semantic layer + grounding số liệu (09 §7), RAG trên tài liệu,
  công cụ SUGGEST/DRAFT (L2–L3) và đề xuất ghi qua ActionProposal (L4) – chưa làm; hiện mọi tác tử chỉ ĐỌC. Bộ đánh giá router / tác tử chưa có.
- Nghiệp vụ còn chờ trả lời Business Questions (`docs/architecture/BUSINESS_QUESTIONS.md`, BQ-01…BQ-158) trước khi mở rộng các lát tiếp theo.
  Đền bù GPMB chưa làm theo quyết định của doanh nghiệp.
