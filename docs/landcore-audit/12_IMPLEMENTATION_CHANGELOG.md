# 12 – Nhật ký thay đổi (đợt rà soát 10 chuyên gia)

> Phạm vi: từ commit `dc450b0` (kết thúc đợt giao diện ADR-108 … 111) đến commit tích hợp cuối của đợt này, trên nhánh `main`.
> Tổng: khoảng 250 tệp, +23 000 / −190 dòng (gồm tài liệu). **Không xóa bảng, cột, route hay chức năng đang dùng.** Mọi thay đổi CSDL có
> migration + script rollback. **Chưa triển khai production.**

## 1. Thứ tự commit

| Commit | Nội dung |
|---|---|
| `0b4ef4d` | Hợp đồng dữ liệu Trung tâm quy trình (`web/src/platform/processes/types.ts`) – người tích hợp viết trước để A08 / A10 làm song song |
| `64128cd`, `ee3bd01` | A08: catalogue quy trình 4 cấp + bản đồ liên thông, tài liệu 03 / 07 / 08, `workflows/` (ADR-119) |
| `f7dadd9`, `9eb498c` | A01: cấu hình doanh nghiệp theo mô hình kinh doanh (ADR-112, V165); người tích hợp lọc menu và trang Quản trị theo phân hệ tắt |
| `6d7563c`, `8685680` | A03: trạng thái Tạm ngưng giao dịch, nhóm Văn phòng / Nhà xưởng, bảng hàng tự làm mới (ADR-114, V167) |
| `ab52371`, `076edad` | A06: API tình hình tài chính dự án, chặn quy tắc định khoản ghi tiền khách thành doanh thu (ADR-117) |
| `4e091a6`, `1db883a` | A07: HĐ nhà thầu, BOQ, phát sinh, nghiệm thu, chứng nhận thanh toán, quyết toán (ADR-118, V171) |
| `ccde133`, `d159ba2` | A09: chuyển lỗi chặn CSDL khi tranh chấp thành 409 / 422, bộ kiểm thử nền tảng, tài liệu 01 / 05 / 10 / 13 (ADR-120) |
| `081366e`, `6ad4327` | A10: Trung tâm quy trình, `FlowDiagram`, nút "Sơ đồ nghiệp vụ" (ADR-121) |
| `414e16c`, `d28029e` | A02: giai đoạn vòng đời dự án, máy trạng thái dự án, chặn xóa, liên kết phương án đầu tư (ADR-113, V166) |
| `96955b3`, `8940737` | A05: cơ hội theo khách, căn quan tâm, chủ sở hữu khách có audit, phễu bán hàng (ADR-116, V169) |
| `0f59bd1` | Tích hợp: menu Phễu bán hàng / HĐ nhà thầu, overlay trạng thái quy trình trên 3 trang chi tiết, sửa `ConflictException`, SUSPENDED trong Report Studio |
| `8abcf76`, `c1c6716` | A04: mục bắt buộc pháp lý, mức được bán hiệu lực, job hết hạn, bảng rủi ro pháp lý (ADR-115, V168); menu Bảng rủi ro pháp lý |
| (commit tài liệu cuối) | ADR-112 … 121 vào `docs/design/00-ADR.md` + README; BQ-256 … 282; tài liệu 04 / 11 / 12 / 13 / 14 |

## 2. Thay đổi CSDL

Bảng / cột mới khai báo trong `database/model/landbase.model.mjs` và nằm trong baseline sinh tự động `V002`–`V004` (thêm mới, cột mới cho phép
NULL hoặc có mặc định – không đổi dữ liệu cũ). Các migration viết tay V1xx chỉ thêm **chốt chặn**: trigger, quyền DENY / REVOKE cho tài khoản chạy,
mở rộng CHECK. Rollback gỡ đúng các chốt chặn đó và **giữ bảng cùng dữ liệu** (dữ liệu là bằng chứng nghiệp vụ; xóa bảng phải xuất dữ liệu và có
phê duyệt – quy tắc 5 của `database/README.md`).

| Migration | Bảng mới (baseline) | Chốt chặn trong migration | Rollback |
|---|---|---|---|
| V165 | `core.BusinessProfile`, `core.BusinessModuleSetting`, `core.BusinessConfigChange` | Trigger tăng phiên bản; lịch sử chỉ thêm; khóa cột định danh | Gỡ trigger + quyền, xóa dòng `SchemaVersion` 165; giữ bảng |
| V166 | `prj.ProjectStage`, `prj.ProjectStageCheck` | Nới trigger phương án đầu tư (gắn dự án một lần) | Khôi phục trigger V125 nguyên văn; giữ bảng (sửa khi tích hợp – xem dưới) |
| V167 | – (mở rộng CHECK: SALES `SUSPENDED`, nhóm `OFFICE` / `WAREHOUSE`) | CHECK mới | Từ chối (THROW) nếu còn căn SUSPENDED / loại OFFICE, WAREHOUSE |
| V168 | `lgl.LegalExpiryAlert` | Chỉ thêm (DENY UPDATE / DELETE) | Gỡ DENY; giữ bảng và lịch sử nhắc |
| V169 | `crm.OpportunityInterest`, cột cho cơ hội / hoạt động | Không cho xóa / sửa cột định danh | Gỡ quyền; giữ bảng |
| V171 | `pur.ContractorContract`, BOQ, `VariationOrder`, nghiệm thu, chứng nhận; `pur.SupplierInvoice.PaymentCertificateId` | Trigger trạng thái, trần hóa đơn theo chứng nhận | Gỡ trigger và quyền; giữ bảng, cột và dữ liệu (sửa khi tích hợp – xem dưới) |
| V170, V172 | Dự phòng cho A06 / A09 – không dùng | – | – |

**Kiểm thử rollback (người tích hợp, CSDL tạm trên SQL Server của môi trường kiểm thử):** migrate đủ 67 migration → chạy rollback V171, V169,
V168, V167, V166, V165 → chạy lại migrator → `--check`. Lần đầu **Fail**: rollback V166 và V171 xóa bảng thuộc baseline nên không áp lại được
V166 / V171 (`Cannot find the object 'ProjectStage'`, `'ContractorContract'`). Đã sửa: hai rollback chỉ gỡ trigger / quyền, giữ bảng và dữ liệu,
xóa dòng `SchemaVersion`; V167–V169 thêm dòng `SchemaVersion` cho đồng nhất. Lần chạy lại: 6 rollback OK, áp lại 6 migration OK, `--check` exit 0.

Script rollback nhắm SQL Server 2016+ (RLS gốc). Trên **SQL Server 2014** (chế độ tương thích ADR-106), CSDL quay lại bằng **khôi phục bản sao lưu
trước deploy** như hướng dẫn `deploy/windows-iis/HUONG-DAN-CAI-DAT-WS2016-SQL2014.md` (mục CSDL), không chạy script rollback tay.

Các tệp sinh `V001`–`V004` và `docs/generated/database-tables.md` sinh lại từ `database/model/landbase.model.mjs`
(`node generate.mjs --check`: up to date).

## 3. API mới (chỉ thêm, không đổi hợp đồng cũ)

| Endpoint | Quyền | Agent |
|---|---|---|
| `GET/PUT /api/v1/core/business-model…` (hồ sơ, phân hệ, lịch sử) | `core.bizconfig.view` / `core.bizconfig.manage` (Critical, xác thực lại) | A01 |
| Giai đoạn vòng đời dự án; `POST /api/v1/ivm/cases/{id}/link-project`; `GET /ivm/cases?projectId=` | `prj.lifecycle.manage`, quyền IVM có sẵn | A02 |
| Tạm ngưng / tiếp tục căn | `prop.property.suspend` | A03 |
| `GET /api/v1/lgl/subdivisions/{id}/sales-eligibility`, `GET /api/v1/lgl/risk-dashboard` | quyền pháp lý có sẵn, `lgl.risk.view` | A04 |
| `POST /crm/opportunities`, `POST /crm/opportunities/{id}/stage`, căn quan tâm, `POST /crm/customers/{id}/owner`, `GET /sal/reports/funnel` | quyền CRM có sẵn, `crm.customer.reassign`, `sal.report.view` | A05 |
| `GET /api/v1/fin/projects/{id}/position` | quyền tài chính có sẵn | A06 |
| `/api/v1/pur/contracts…` (HĐ, BOQ, phát sinh, nghiệm thu, chứng nhận, quyết toán) | `pur.contract.view` / `.manage` / `.approve` | A07 |

Thay đổi hành vi có chủ ý (ghi rõ để kiểm thử chấp nhận):
- Lỗi chặn CSDL khi tranh chấp: trước là 500, nay 409 `CONCURRENCY_CONFLICT` / 422 mã nghiệp vụ / 409 `CONFLICT` (A09).
- Quy tắc cổng mở bán không ghi `kind` ⇒ mọi mục là bắt buộc pháp lý; quy tắc chỉ khai báo HOLD không mở được DEPOSIT / CONTRACT (A04, fail-closed;
  cổng đã mở không đổi).
- Trạng thái dự án theo máy trạng thái (A02) thay cho đổi tự do.
- Mã lỗi của `ConflictException` ở tài sản / khấu hao / mốc thi công nay là mã (`AST_CODE_EXISTS`, `AST_RUN_EXISTS`, `OPS_MILESTONE_EXISTS`) thay
  vì câu tiếng Việt.

## 4. Giao diện

- `/app/admin/business-model` (A01); menu và trang Quản trị ẩn phân hệ đã tắt.
- `/app/processes`, `/app/processes/:id` – Trung tâm quy trình 4 cấp; nút **Sơ đồ nghiệp vụ** trên mọi màn hình có quy trình (A10, A08).
- Overlay "Quy trình" (thu gọn mặc định, nút Xem sơ đồ) với trạng thái thật trên chi tiết giao dịch, HĐ mua bán, căn bàn giao.
- `/app/sales-funnel` (A05), `/app/pur/contracts`, `/app/pur/contracts/:id` (A07), `/app/legal-risk` (A04); giai đoạn vòng đời trên trang dự án (A02);
  Tạm ngưng trên bảng hàng (A03); nhãn bắt buộc / nội bộ và mức được bán hiệu lực trên màn cổng mở bán (A04).
- Hướng dẫn sử dụng: `docs/user-guide/31-quy-trinh-nghiep-vu.md` mới; cập nhật 06 (pháp lý), 10 (bán hàng) và các chương liên quan.

## 5. Tài liệu

`docs/landcore-audit/01 … 14`, `workflows/` (14 sơ đồ Mermaid), `roles/` (9 vai trò), `audit/` (7 báo cáo chi tiết), `tools/`; ADR-112 … 121 trong
`docs/design/00-ADR.md`; BQ-256 … 282 trong `docs/architecture/BUSINESS_QUESTIONS.md`.
