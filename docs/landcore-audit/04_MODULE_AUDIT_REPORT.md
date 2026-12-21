# 04 – Báo cáo rà soát theo phân hệ (tổng hợp 10 chuyên gia)

> Tổng hợp của người tích hợp từ các báo cáo chi tiết ở `audit/`, `05`, `09`, `13` và ADR-112 … ADR-121. Mỗi dòng "Đã sửa" có kiểm thử chạy thật
> (xem `11_TEST_CASES.md`); dòng "Không làm" ghi lý do – phần lớn là quy tắc pháp lý / kế toán chưa được chủ nghiệp vụ chốt và đã ghi vào
> `docs/architecture/BUSINESS_QUESTIONS.md` (BQ-256 … BQ-282). Mức: **H** cao, **M** trung bình, **L** thấp.

## 1. Bảng tổng hợp

| Agent | Phạm vi | Lỗi xác nhận | Đã sửa | Bổ sung chức năng | Còn mở (chính) | Chi tiết |
|---|---|---|---|---|---|---|
| A01 Chiến lược / mô hình KD | Cấu hình doanh nghiệp: loại hình → mô hình → phân hệ → quy trình → vai trò → dashboard | Không có cấu hình theo loại hình; menu giống nhau cho mọi doanh nghiệp | Có | 10 loại hình, catalogue có phiên bản, bật/tắt phân hệ (ẩn menu), lịch sử cấu hình, `/app/admin/business-model` (V165, ADR-112) | Khoảng trống mô hình cho thuê / phân phối / thứ cấp G1–G8 (BQ-266); tắt phân hệ chưa chặn ghi ở server (BQ-264) | `02`, `09` |
| A02 Vòng đời dự án | Dự án, giai đoạn, quỹ đất → phương án đầu tư → dự án | 6 (L1–L6, M/L) | 6 | 17 giai đoạn mẫu + danh mục kiểm tra cổng (V166), máy trạng thái dự án, chặn xóa dự án còn liên kết, gắn phương án đầu tư đã duyệt vào dự án | Điều kiện Hoàn thành dự án (BQ-267) | `audit/A02-project-lifecycle.md`, ADR-113 |
| A03 Sản phẩm / quỹ căn | Trạng thái căn, nhóm sản phẩm, bảng hàng | 4 (1 H) | 4 | SALES = SUSPENDED + quyền `prop.property.suspend` (V167), nhóm Văn phòng / Nhà xưởng, bảng hàng tự làm mới 30 s | Đóng băng căn tranh chấp đã bán (BQ-270); mở khóa chưa kiểm lại cổng (BQ-271) | `audit/A03-inventory.md`, ADR-114 |
| A04 Pháp lý & tuân thủ | Cổng mở bán, giấy tờ, hạn hiệu lực | 5 (3 H) | 4 + 1 một phần | Mục bắt buộc pháp lý vs nội bộ, cấp cổng không khai báo không mở, mức được bán hiệu lực, job hết hạn + nhắc, bảng rủi ro pháp lý `/app/legal-risk` (V168) | Sản phẩm / Bán hàng / Hợp đồng chưa chặn theo mức hiệu lực (BQ-274); chuyển nhượng HĐ, công chứng (BQ-258) | `audit/A04-legal.md`, ADR-115 |
| A05 Bán hàng & CRM | Lead → cơ hội → giữ chỗ → cọc, chủ sở hữu khách, phễu | 5 | 5 | Cơ hội nhiều / khách + căn quan tâm (V169), đổi chủ sở hữu có audit, phễu bán hàng `/app/sales-funnel` | Hủy giao dịch đã thu tiền, TERMINATED / CERTIFIED / COMPLETED không được ghi (BQ-260), cọc quá hạn (BQ-275) | `audit/A05-sales-crm.md`, ADR-116 |
| A06 Tài chính & dòng tiền | Thu tiền, công nợ, ngân sách, sổ cái | 9 (2 H) | 1 H + 1 phần | Chặn quy tắc định khoản ghi tiền khách thành doanh thu; API tình hình tài chính dự án tách lớp số liệu | Thanh lý / chấm dứt HĐ (F06, BQ-260); lãi phạt thành phải thu (BQ-261); 3 định nghĩa ngân sách còn lại (BQ-256) | `audit/A06-finance.md`, ADR-117 |
| A07 Mua sắm & thi công | Nhà thầu, BOQ, phát sinh, nghiệm thu, thanh toán | 7 (3 H) | 4 H/M | HĐ nhà thầu, BOQ, phát sinh 4 mắt, nghiệm thu khối lượng, chứng nhận thanh toán, quyết toán (V171), `/app/pur/contracts`; hóa đơn nhà thầu không vượt chứng nhận; cam kết ngân sách gồm HĐ thầu | Bảo hành không kích hoạt khi bàn giao (L6, BQ-279); mốc thi công không cập nhật căn (L7) | `audit/A07-procurement-construction.md`, ADR-118 |
| A08 Quy trình & dữ liệu | Catalogue 4 cấp, bản đồ liên thông | – (khảo sát) | – | 37 quy trình (1 doanh nghiệp, 8 phòng ban, 19 phân hệ, 8 giao dịch), mỗi bước 10 thuộc tính, trạng thái thật theo bảng / cột | Phòng ban = làn bơi, chưa ánh xạ HR (BQ-280) | `07`, `08`, `workflows/`, ADR-119 |
| A09 Kiến trúc & CSDL | Tranh chấp đồng thời, idempotency, cô lập tenant / pháp nhân | Lỗi chặn CSDL khi tranh chấp trả 500; dòng audit thiếu pháp nhân | Có | `SqlErrorTranslator`: deadlock → 409, `CODE:` → 422, trùng khóa → 409; bộ kiểm thử chéo phân hệ | RCSI chưa bật (BQ-282); 5 quyền Critical chưa có step-up; dự án nhiều pháp nhân (BQ-281) | `01`, `05`, `10`, `13`, ADR-120 |
| A10 UX | Trung tâm quy trình, nút "Sơ đồ nghiệp vụ" | 4 (U1–U4) | U1, U2 | `/app/processes`, sơ đồ SVG (thu phóng / kéo / bấm nút / chi tiết bước), nút Sơ đồ nghiệp vụ trên mọi màn hình có quy trình, overlay trạng thái thật trên trang chi tiết giao dịch / HĐ / căn bàn giao | Trang chủ theo vai trò (U3), 20 bảng tự viết (U4) | `audit/A10-ux.md`, ADR-121 |

## 2. Lỗi mức cao đã sửa

| Mã | Phân hệ | Lỗi | Sửa | Kiểm thử |
|---|---|---|---|---|
| A04-L1 | Pháp lý | Điều kiện pháp luật bắt buộc có thể đánh dấu "Không áp dụng" ⇒ cổng mở thiếu giấy tờ | `kind` LEGAL_MANDATORY (mặc định) / INTERNAL; `LGL_GATE_MANDATORY_NOT_APPLICABLE` | `AuditLegalTests` |
| A04-L2 | Pháp lý | Cấp cổng không khai báo được coi là đáp ứng (chỉ HOLD ⇒ mở được CONTRACT) | `LEVEL_NOT_CONFIGURED`, không bao giờ sẵn sàng | `AuditLegalTests` |
| A04-L3 | Pháp lý | Giấy tờ căn cứ mất hiệu lực sau khi cổng mở, vẫn bán | Một phần: mức được bán hiệu lực, cảnh báo, rủi ro cao; các phân hệ khác chưa chặn (BQ-274) | `AuditLegalTests` |
| A03-L1 | Quỹ căn | Căn vướng pháp lý chỉ khóa được, mở khóa về thẳng Đang mở bán | SUSPENDED có lý do, tiếp tục về Sẵn sàng / Chưa mở bán | `AuditInventoryTests` |
| A06-F01 | Kế toán | Quy tắc định khoản phiếu thu ghi Có tài khoản doanh thu ⇒ tiền cọc / tiến độ thành doanh thu | Quy tắc `GL_RULE_CUSTOMER_MONEY_AS_REVENUE` | `AuditFinanceTests` |
| A07-L1 | Ngân sách | Cam kết chi bỏ sót toàn bộ HĐ nhà thầu | Cam kết gồm HĐ thầu đã duyệt + phát sinh đã duyệt | `AuditProcurementTests` |
| A07-L2 | Phải trả | Trả nhà thầu vượt khối lượng nghiệm thu | Hóa đơn theo HĐ đã đăng ký không vượt chứng nhận thanh toán | `AuditProcurementTests` |
| A07-L3 | Mua sắm | Phát sinh không có nơi ghi nhận / duyệt | `pur.VariationOrder` 4 mắt | `AuditProcurementTests` |
| A09 | Nền tảng | Người thua tranh chấp nhận HTTP 500 | 409 `CONCURRENCY_CONFLICT` / 422 mã nghiệp vụ | `AuditPlatformTests` |

## 3. Lỗi mức cao CHƯA sửa (cần quyết định nghiệp vụ)

| Mã | Lỗi | Vì sao chưa sửa | Câu hỏi |
|---|---|---|---|
| A06-F06 / A05 | HĐ đã ký không thể thanh lý / chấm dứt; giao dịch đã thu tiền không hủy được; TERMINATED / CERTIFIED / COMPLETED không được ghi | Số hoàn / phạt / mất cọc, hóa đơn điều chỉnh là quy tắc pháp lý – kế toán | BQ-96, BQ-260 |
| A06-F07 | Lãi chậm trả / phạt chỉ là thông báo, không thành phải thu | Thời điểm ghi nhận, tài khoản, thứ tự phân bổ do KTT quyết | BQ-261, BQ-207, BQ-63 |
| A07-L6 | Bảo hành không bắt đầu khi bàn giao | Ngày bắt đầu, thời hạn theo hạng mục chưa chốt | BQ-55, BQ-119, BQ-279 |
| A04-L3 (phần còn lại) | Bán hàng / HĐ đọc mức cổng đã duyệt, không đọc mức hiệu lực | Chặn hay cảnh báo là quyết định pháp chế | BQ-38, BQ-79, BQ-274 |
| A09 | 5 quyền Critical chưa yêu cầu xác thực lại; RCSI tắt | Thay đổi quyền / CSDL production cần phê duyệt | BQ-282, `13` R-06 |
| A01 | Mô hình cho thuê, phí phân phối, nguồn hàng thứ cấp chưa có | Ưu tiên sản phẩm | BQ-266 |

## 4. Sửa nhỏ do người tích hợp thực hiện

- `ConflictException` bị đảo tham số (mã lỗi là câu tiếng Việt) ở `AssetService`, `DepreciationService`, `MilestoneService` (A02 báo).
- SUSPENDED thêm vào danh mục Report Studio và bảng màu trạng thái (A03 báo).
- Menu: Phễu bán hàng, Hợp đồng nhà thầu, Bảng rủi ro pháp lý; ánh xạ phân hệ (ẩn khi tắt), quy trình, hướng dẫn.
- Menu nội bộ và trang Quản trị lọc theo phân hệ tenant đã tắt (ADR-112), có kiểm thử.
- Overlay trạng thái quy trình chuyển sang `domain-ui` (giữ đúng quy tắc kiến trúc: module không import module) và gắn vào 3 trang chi tiết.
