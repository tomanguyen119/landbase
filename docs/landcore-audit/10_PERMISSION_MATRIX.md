# 10 – MA TRẬN PHÂN QUYỀN (Agent 09)

> Sinh tự động bởi `docs/landcore-audit/tools/gen_permission_matrix.py` từ danh mục quyền khai báo trong code (`IModuleRegistry.Permissions`, đồng bộ vào `core.Permission` khi API khởi động). Không sửa tay – chạy lại script.

## 1. Nguyên tắc phân quyền đang chạy (đã kiểm chứng trong code)

- **Vai trò do tenant tự định nghĩa** (`core.Role` + `core.RolePermission`); hệ thống không cài sẵn vai trò nghiệp vụ. Cột "vai trò" của ma trận vì vậy là **quyền** (permission) – vai trò thực tế = tập quyền mà doanh nghiệp gom lại (xem mục 4 gợi ý theo mô hình).
- Quyết định: `Perm(u,p) ⇔ Active(u) ∧ Gate(UserType,p) ∧ có RoleAssignment ACTIVE còn hiệu lực chứa p` (`src/Platform/LandBase.Platform.Authorization/PermissionChecker.cs`). Quyền không có trong danh mục ⇒ từ chối (fail-closed).
- Phạm vi dữ liệu (L5) theo `RoleAssignment.ScopeJson` (pháp nhân / dự án), RLS (L6) theo tenant + pháp nhân ở CSDL.
- **C** = Critical: gán vai trò chứa quyền này phải được quản trị thứ hai duyệt (workflow ROLE_ASSIGNMENT). **↑** = cần xác thực lại (step-up) trong cửa sổ ngắn. **H** = chỉ người thật (tài khoản SYSTEM/khóa API và AI không dùng được). **4E** = quyền duyệt của một loại chứng từ workflow – người duyệt phải giữ quyền này cho pháp nhân của chứng từ và không được là người trình (four-eyes, `WorkflowDocumentType.ApprovePermission`). **S** = Sensitive (ghi audit, thường che dữ liệu).
- Quy tắc tự kiểm (ModuleRegistry): mọi quyền có hành động `approve/confirm/verify` bắt buộc HumanOnly; quyền duyệt của loại chứng từ workflow bắt buộc Critical + HumanOnly – vi phạm thì API không khởi động.

## 2. Tổng hợp

- Tổng số quyền: **252** (Critical 72, Sensitive 98, Normal 82); cần step-up: **67**; chỉ người thật: **75**; loại chứng từ có luồng duyệt 4 mắt: **29**.

| Mã | Phân hệ | Số quyền | Critical | Step-up | Human-only | Luồng duyệt (4E) |
|---|---|---:|---:|---:|---:|---:|
| PL | Nền tảng (core/wf/doc/ai/sec) | 49 | 20 | 21 | 18 | 3 |
| M01 | Báo cáo – bảng điều hành | 1 | 0 | 0 | 0 | 0 |
| M02 | Tổ chức – nhân sự | 2 | 0 | 0 | 0 | 0 |
| M03 | Đất đai & đầu tư | 6 | 2 | 1 | 2 | 1 |
| M04 | Dự án | 8 | 1 | 0 | 1 | 1 |
| M05 | Pháp lý | 13 | 3 | 3 | 4 | 2 |
| M06 | Sản phẩm & bảng giá | 20 | 5 | 6 | 3 | 3 |
| M07 | Marketing | 3 | 0 | 0 | 0 | 0 |
| M08 | CRM | 21 | 1 | 1 | 2 | 0 |
| M09 | Bán hàng | 19 | 5 | 5 | 5 | 4 |
| M10 | Đại lý & hoa hồng | 13 | 4 | 4 | 4 | 3 |
| M11 | Hợp đồng | 12 | 4 | 4 | 4 | 4 |
| M12 | Thu tiền | 13 | 5 | 5 | 6 | 1 |
| M13 | Chăm sóc khách hàng | 3 | 0 | 0 | 0 | 0 |
| M14 | Thi công | 4 | 1 | 1 | 1 | 0 |
| M15 | Mua sắm – NCC | 19 | 6 | 4 | 6 | 1 |
| M16 | Tài sản | 5 | 2 | 1 | 2 | 1 |
| M17 | Kế toán – tài chính | 19 | 7 | 7 | 7 | 2 |
| M18 | Ngân sách | 3 | 1 | 0 | 1 | 1 |
| M19 | Báo cáo Studio – mục tiêu | 6 | 1 | 0 | 4 | 1 |
| M21 | Bàn giao & vận hành | 13 | 4 | 4 | 5 | 1 |

## 3. Ma trận Quyền × Phân hệ × Hành động

Mỗi ô liệt kê hành động có trong code, kèm cờ rủi ro. Cột "Xem" gồm view/export/report; "Lập / thao tác" gồm create/manage/submit/…; "Duyệt / xác nhận / ghi sổ" gồm approve/confirm/verify/post/reverse.

### PL – Nền tảng (core/wf/doc/ai/sec)

| Đối tượng | Xem | Lập / thao tác | Duyệt / xác nhận / ghi sổ |
|---|---|---|---|
| `ai.admin` | – | manage (C,↑) | – |
| `ai.assistant` | – | use | – |
| `ai.datapolicy` | – | manage (S) | approve (C,↑,H,4E) |
| `ai.prompt` | – | manage (C,↑,H) | – |
| `ai.usage` | view (S) | – | – |
| `automation.rule` | view | activate (C,↑,H); manage (S,H) | – |
| `core.adminunit` | – | import (C,↑,H) | – |
| `core.apiclient` | – | manage (C,↑,H) | – |
| `core.audit` | view (S) | – | – |
| `core.bizconfig` | view | manage (C,↑,H) | – |
| `core.catalogue` | – | manage (S) | – |
| `core.customfield` | – | manage (S) | – |
| `core.customfield.sensitive` | view (S) | – | – |
| `core.formula` | view | manage (C,↑,H); simulate | approve (C,↑,H) |
| `core.legalentity` | group_view (S); view | manage (C,↑) | – |
| `core.messaging` | – | manage (S,H) | – |
| `core.role` | view | manage (C,↑) | – |
| `core.roleassignment` | – | manage (C,↑) | approve (C,↑,H,4E) |
| `core.rule` | view | manage (S) | approve (C,↑,H,4E) |
| `core.signingauthority` | view | manage (C,↑,H) | – |
| `core.user` | view | manage (C,↑) | – |
| `doc.document.confidential` | view (S) | – | – |
| `doc.document` | view | generate (S,H); share (S,↑,H); upload | – |
| `doc.paymentnotice` | – | generate (S,H) | – |
| `doc.template` | – | – | approve (C,↑,H,4E) |
| `sec.policy` | – | manage (C,↑) | – |
| `wf.definition` | view | manage (C,↑) | – |
| `wf.delegation` | – | manage (S) | – |
| `wf.instance` | view | admin (C,↑,H) | – |

### M01 – Báo cáo – bảng điều hành

| Đối tượng | Xem | Lập / thao tác | Duyệt / xác nhận / ghi sổ |
|---|---|---|---|
| `rpt.dashboard` | view | – | – |

### M02 – Tổ chức – nhân sự

| Đối tượng | Xem | Lập / thao tác | Duyệt / xác nhận / ghi sổ |
|---|---|---|---|
| `hr.org` | view | manage (S) | – |

### M03 – Đất đai & đầu tư

| Đối tượng | Xem | Lập / thao tác | Duyệt / xác nhận / ghi sổ |
|---|---|---|---|
| `ivm.case` | view (S) | manage (S) | approve (C,H,4E) |
| `land.parcel` | view | manage (S) | verify (C,↑,H) |

### M04 – Dự án

| Đối tượng | Xem | Lập / thao tác | Duyệt / xác nhận / ghi sổ |
|---|---|---|---|
| `prj.lifecycle` | – | manage | approve (C,H,4E) |
| `prj.member` | – | manage (S) | – |
| `prj.project` | view | create (S); update | – |
| `prj.project.status` | – | change (S) | – |
| `prj.structure` | – | manage | – |

### M05 – Pháp lý

| Đối tượng | Xem | Lập / thao tác | Duyệt / xác nhận / ghi sổ |
|---|---|---|---|
| `lgl.doctype` | – | manage | – |
| `lgl.document.confidential` | view (S) | – | – |
| `lgl.document` | view | manage | verify (S,H) |
| `lgl.hold` | – | manage (S) | approve (C,↑,H,4E) |
| `lgl.risk` | view | – | – |
| `lgl.salesgate` | view | prepare (S); submit (S) | approve (C,↑,H,4E); confirm (C,↑,H) |

### M06 – Sản phẩm & bảng giá

| Đối tượng | Xem | Lập / thao tác | Duyệt / xác nhận / ghi sổ |
|---|---|---|---|
| `prop.paymentplan` | view | manage (S) | approve (C,↑,H,4E) |
| `prop.pricelist` | view | manage (S) | approve (C,↑,H,4E) |
| `prop.pricelist.unreleased` | view (S) | – | – |
| `prop.property` | view | import (S); lock (S); manage; release (S); rerelease (C,↑); suspend (S) | – |
| `prop.propertytype` | – | manage | – |
| `prop.salespolicy` | view | manage (S) | approve (C,↑,H,4E) |
| `prop.status` | – | change (S,↑) | – |
| `prop.status.config` | – | manage (C,↑) | – |

### M07 – Marketing

| Đối tượng | Xem | Lập / thao tác | Duyệt / xác nhận / ghi sổ |
|---|---|---|---|
| `mkt.campaign` | view | manage (S) | – |
| `mkt.cost` | – | manage (S) | – |

### M08 – CRM

| Đối tượng | Xem | Lập / thao tác | Duyệt / xác nhận / ghi sổ |
|---|---|---|---|
| `crm.activity` | view | manage | – |
| `crm.consent` | view | manage (S) | – |
| `crm.customer.contact` | view (S) | – | – |
| `crm.customer` | view | create; merge (S,H); reassign (S); update | – |
| `crm.customer.pii` | view (C,↑,H) | – | – |
| `crm.duplicate` | – | resolve (S) | – |
| `crm.lead` | view | assign; convert; create; reopen; update | – |
| `crm.opportunity` | view | manage; reopen | – |

### M09 – Bán hàng

| Đối tượng | Xem | Lập / thao tác | Duyệt / xác nhận / ghi sổ |
|---|---|---|---|
| `sal.cancellation` | view | create (S) | approve (C,↑,H,4E) |
| `sal.deposit` | view | create (C,↑,H) | – |
| `sal.hold` | – | extend (S); release (S) | approve (C,↑,H,4E) |
| `sal.quotation` | view | accept (S); create | approve (C,↑,H,4E) |
| `sal.report` | view | – | – |
| `sal.swap` | view | create (S) | approve (C,↑,H,4E) |
| `sal.transaction` | view | hold (S) | – |
| `sal.transaction.party` | – | manage | – |

### M10 – Đại lý & hoa hồng

| Đối tượng | Xem | Lập / thao tác | Duyệt / xác nhận / ghi sổ |
|---|---|---|---|
| `agy.allocation` | – | manage (S) | – |
| `agy.commission.policy` | – | manage (S) | approve (C,↑,H,4E) |
| `agy.commission.statement` | – | manage (S); markpaid (S) | approve (C,↑,H,4E) |
| `agy.commission` | view | – | – |
| `agy.contract` | view | manage (S) | approve (C,↑,H,4E) |
| `agy.partner` | view | activate (C,↑,H); manage (S) | – |

### M11 – Hợp đồng

| Đối tượng | Xem | Lập / thao tác | Duyệt / xác nhận / ghi sổ |
|---|---|---|---|
| `ctr.contract` | view | check; create (S); legalreview (S) | approve (C,↑,H,4E) |
| `ctr.contract.sign` | – | record (S) | verify (C,↑,H) |
| `ctr.paymentmethod.change` | – | request (S) | approve (C,↑,H,4E) |
| `ctr.template` | view | manage (S) | approve (C,↑,H,4E) |

### M12 – Thu tiền

| Đối tượng | Xem | Lập / thao tác | Duyệt / xác nhận / ghi sổ |
|---|---|---|---|
| `col.allocation` | – | – | reverse (C,↑,H) |
| `col.penalty.notice` | – | manage (S) | approve (C,↑,H) |
| `col.penalty.policy` | – | manage (S) | approve (C,↑,H,4E) |
| `col.penalty` | view | – | – |
| `col.penalty.waive` | – | – | approve (C,↑,H) |
| `col.receipt` | – | allocate (S) | – |
| `col.reminder` | – | send (S,H) | – |
| `col.schedule` | view | – | – |
| `pay.receipt` | view | create (S) | confirm (C,↑,H) |

### M13 – Chăm sóc khách hàng

| Đối tượng | Xem | Lập / thao tác | Duyệt / xác nhận / ghi sổ |
|---|---|---|---|
| `cs.ticket` | view | create; manage (S) | – |

### M14 – Thi công

| Đối tượng | Xem | Lập / thao tác | Duyệt / xác nhận / ghi sổ |
|---|---|---|---|
| `ops.milestone` | report (S); view | manage (S) | confirm (C,↑,H) |

### M15 – Mua sắm – NCC

| Đối tượng | Xem | Lập / thao tác | Duyệt / xác nhận / ghi sổ |
|---|---|---|---|
| `pur.acceptance` | – | manage (S) | approve (C,H) |
| `pur.certificate` | – | manage (S) | approve (C,↑,H) |
| `pur.contract` | view | manage (S) | approve (C,↑,H) |
| `pur.invoice` | – | record (S); review (S) | – |
| `pur.order` | – | create (S); issue (C,↑,H) | – |
| `pur.receipt` | – | manage (S) | – |
| `pur.request` | view | create (S) | approve (C,H,4E) |
| `pur.supplier.bank` | – | request (S) | approve (C,↑,H) |
| `pur.supplier` | view | manage (S) | – |

### M16 – Tài sản

| Đối tượng | Xem | Lập / thao tác | Duyệt / xác nhận / ghi sổ |
|---|---|---|---|
| `ast.asset` | view | manage (S) | – |
| `ast.depreciation` | – | prepare (S) | confirm (C,↑,H) |
| `ast.disposal` | – | – | approve (C,H,4E) |

### M17 – Kế toán – tài chính

| Đối tượng | Xem | Lập / thao tác | Duyệt / xác nhận / ghi sổ |
|---|---|---|---|
| `fin.cash` | view | manage (S) | – |
| `fin.payable` | view | – | – |
| `fin.payment` | view | execute (C,↑,H); request (S) | approve (C,↑,H,4E) |
| `fin.refund` | – | request (S) | approve (C,↑,H,4E) |
| `fin.settings` | – | manage (C,↑,H) | – |
| `fin.statement` | – | manage (S) | – |
| `gl.account` | view | manage (S) | – |
| `gl.journal` | view | create (S) | post (C,↑,H) |
| `gl.period` | – | lock (C,↑,H); manage (S) | – |
| `gl.postingrule` | – | manage (C,↑,H) | – |

### M18 – Ngân sách

| Đối tượng | Xem | Lập / thao tác | Duyệt / xác nhận / ghi sổ |
|---|---|---|---|
| `bud.budget` | view | manage (S) | approve (C,H,4E) |

### M19 – Báo cáo Studio – mục tiêu

| Đối tượng | Xem | Lập / thao tác | Duyệt / xác nhận / ghi sổ |
|---|---|---|---|
| `rpt.report` | export (S,H); view | manage (H) | – |
| `rpt.target` | view (S) | manage (S,H) | approve (C,H,4E) |

### M21 – Bàn giao & vận hành

| Đối tượng | Xem | Lập / thao tác | Duyệt / xác nhận / ghi sổ |
|---|---|---|---|
| `hdo.appointment` | – | manage (S) | – |
| `hdo.config` | – | manage (S) | – |
| `hdo.defect` | view | manage (S) | verify (S,H) |
| `hdo.eligibility` | – | prepare (S) | confirm (C,↑,H) |
| `hdo.handover` | – | complete (C,↑,H) | – |
| `hdo.inspection` | – | perform (S) | – |
| `hdo.minutes` | – | sign (C,↑,H) | – |
| `hdo.plan` | view | manage (S) | approve (C,↑,H,4E) |

## 4. Quyền trọng yếu (Critical) – bắt buộc kiểm soát

| Quyền | Phân hệ | Mô tả | Step-up | Human-only | Luồng duyệt 4 mắt |
|---|---|---|:-:|:-:|---|
| `ivm.case.approve` | M03 | Duyệt phương án đầu tư (không phải người lập) | – | có | INVESTMENT_CASE |
| `land.parcel.verify` | M03 | Xác minh pháp lý thửa đất với giấy tờ gốc / đánh dấu tranh chấp (không phải người nhập) | có | có | – |
| `prj.lifecycle.approve` | M04 | Duyệt đóng giai đoạn vòng đời cần người thứ hai (không phải người đề nghị, LD-041) | – | có | PROJECT_STAGE_CLOSE |
| `lgl.hold.approve` | M05 | Duyệt lập / gỡ lệnh phong tỏa pháp lý (người thứ hai, không phải AI) | có | có | LGL_HOLD |
| `lgl.salesgate.approve` | M05 | Duyệt quyết định cổng bán hàng – mở bán dự án (không phải AI) | có | có | SALES_GATE |
| `lgl.salesgate.confirm` | M05 | Xác nhận mục hồ sơ mở bán (người thứ hai, không phải AI) | có | có | – |
| `prop.paymentplan.approve` | M06 | Duyệt/ngừng áp dụng phương thức thanh toán (không phải AI) | có | có | PAYMENT_PLAN_TEMPLATE |
| `prop.pricelist.approve` | M06 | Duyệt bảng giá (không phải AI) | có | có | PRICE_LIST |
| `prop.property.rerelease` | M06 | Mở bán lại căn đã hủy giao dịch/thanh lý | có | – | – |
| `prop.salespolicy.approve` | M06 | Duyệt/ngừng áp dụng chính sách bán hàng (không phải AI) | có | có | SALES_POLICY |
| `prop.status.config.manage` | M06 | Cấu hình máy trạng thái đa chiều | có | – | – |
| `crm.customer.pii.view` | M08 | Xem số giấy tờ, ngày sinh, địa chỉ đầy đủ (reveal, step-up, ghi audit) | có | có | – |
| `sal.cancellation.approve` | M09 | Duyệt hủy giao dịch | có | có | TRANSACTION_CANCEL |
| `sal.deposit.create` | M09 | Lập phiếu đặt cọc (giữ chỗ → đặt chỗ) | có | có | – |
| `sal.hold.approve` | M09 | Duyệt giữ chỗ khi chính sách giữ chỗ yêu cầu duyệt (LD-001) | có | có | SAL_HOLD |
| `sal.quotation.approve` | M09 | Duyệt chiết khấu báo giá vượt ngưỡng | có | có | QUOTATION_DISCOUNT |
| `sal.swap.approve` | M09 | Duyệt đổi căn | có | có | UNIT_SWAP |
| `agy.commission.policy.approve` | M10 | Duyệt / ngừng áp dụng chính sách hoa hồng đại lý (không phải người lập) | có | có | AGENCY_COMMISSION_POLICY |
| `agy.commission.statement.approve` | M10 | Duyệt bảng kê hoa hồng đại lý (không phải người lập / trình) | có | có | AGENCY_COMMISSION_STATEMENT |
| `agy.contract.approve` | M10 | Duyệt (workflow), tạm ngưng, tiếp tục, chấm dứt hợp đồng phân phối | có | có | AGENCY_CONTRACT |
| `agy.partner.activate` | M10 | Kích hoạt / tạm ngưng / chấm dứt đối tác đại lý (không phải người đăng ký) | có | có | – |
| `ctr.contract.approve` | M11 | Duyệt hợp đồng mua bán | có | có | SALE_CONTRACT |
| `ctr.contract.sign.verify` | M11 | Xác nhận bản ký khớp phiên bản đã duyệt – hợp đồng có hiệu lực, lập lịch thanh toán theo HĐ | có | có | – |
| `ctr.paymentmethod.change.approve` | M11 | Duyệt đổi phương thức thanh toán (thay báo giá / phụ lục hợp đồng) | có | có | PAYMENT_METHOD_CHANGE |
| `ctr.template.approve` | M11 | Duyệt mẫu hợp đồng (pháp chế) | có | có | CONTRACT_TEMPLATE |
| `col.allocation.reverse` | M12 | Đảo một dòng phân bổ (dòng âm, có lý do) – không phải người đã phân bổ | có | có | – |
| `col.penalty.notice.approve` | M12 | Duyệt thông báo phạt do người khác lập | có | có | – |
| `col.penalty.policy.approve` | M12 | Duyệt (workflow LATE_PENALTY_POLICY) / ngưng chính sách phạt chậm thanh toán – không phải người lập | có | có | LATE_PENALTY_POLICY |
| `col.penalty.waive.approve` | M12 | Duyệt / từ chối miễn phạt do người khác đề nghị | có | có | – |
| `pay.receipt.confirm` | M12 | Xác nhận phiếu thu của người khác (đối chiếu sao kê / quỹ) – phân bổ vào đợt | có | có | – |
| `ops.milestone.confirm` | M14 | Xác nhận mốc tiến độ (người thứ hai; làm đến hạn các đợt thu theo tiến độ) | có | có | – |
| `pur.acceptance.approve` | M15 | Duyệt nghiệm thu khối lượng (không phải người lập) | – | có | – |
| `pur.certificate.approve` | M15 | Duyệt chứng nhận thanh toán nhà thầu (không phải người lập) | có | có | – |
| `pur.contract.approve` | M15 | Cho hiệu lực hợp đồng nhà thầu, duyệt phát sinh, duyệt quyết toán (không phải người lập) | có | có | – |
| `pur.order.issue` | M15 | Phát hành đơn mua hàng cho nhà cung cấp (người thứ hai, cam kết chi) | có | có | – |
| `pur.request.approve` | M15 | Duyệt đề nghị mua (không phải người lập) | – | có | PURCHASE_REQUEST |
| `pur.supplier.bank.approve` | M15 | Duyệt đổi tài khoản ngân hàng nhà cung cấp (không phải người đề nghị, không phải người tạo tài khoản cổng của nhà cung cấp đó) | có | có | – |
| `ast.depreciation.confirm` | M16 | Xác nhận kỳ khấu hao do người khác lập | có | có | – |
| `ast.disposal.approve` | M16 | Duyệt thanh lý tài sản (không phải người đề nghị) | – | có | ASSET_DISPOSAL |
| `fin.payment.approve` | M17 | Duyệt đề nghị thanh toán (không phải người lập) | có | có | PAYMENT_REQUEST |
| `fin.payment.execute` | M17 | Lập phiếu chi / ủy nhiệm chi từ đề nghị đã duyệt, đảo phiếu chi | có | có | – |
| `fin.refund.approve` | M17 | Duyệt hoàn tiền khách hàng (không phải người lập) | có | có | CUSTOMER_REFUND |
| `fin.settings.manage` | M17 | Cấu hình dung sai đối chiếu 3 chiều và kiểm soát ngân sách khi chi | có | có | – |
| `gl.journal.post` | M17 | Ghi sổ / trả lại bút toán do người khác lập | có | có | – |
| `gl.period.lock` | M17 | Khóa kỳ kế toán (không mở lại được trong lát này) | có | có | – |
| `gl.postingrule.manage` | M17 | Khai báo / ngưng quy tắc định khoản tự động | có | có | – |
| `bud.budget.approve` | M18 | Duyệt phiên bản ngân sách (không phải người lập) | – | có | BUDGET |
| `rpt.target.approve` | M19 | Duyệt kế hoạch chỉ tiêu (không phải người lập) | – | có | TARGET_PLAN |
| `hdo.eligibility.confirm` | M21 | Xác nhận kiểm tra đủ điều kiện bàn giao (không phải người lập) | có | có | – |
| `hdo.handover.complete` | M21 | Hoàn tất bàn giao (không phải người ghi nhận biên bản) | có | có | – |
| `hdo.minutes.sign` | M21 | Ghi nhận / hủy biên bản bàn giao đã ký | có | có | – |
| `hdo.plan.approve` | M21 | Duyệt kế hoạch bàn giao | có | có | HANDOVER_PLAN |
| `ai.admin.manage` | PL | Bật/tắt AI, cấu hình nhà cung cấp, mô hình, hồ sơ, ngân sách | có | – | – |
| `ai.datapolicy.approve` | PL | Duyệt chính sách dữ liệu AI (workflow AI_DATA_POLICY) | có | có | AI_DATA_POLICY |
| `ai.prompt.manage` | PL | Sửa định nghĩa / prompt tác tử AI (bản nháp) và xác nhận phiên bản áp dụng (lưu lịch sử phiên bản) | có | có | – |
| `automation.rule.activate` | PL | Kích hoạt (người thứ hai, khác người soạn / trình), từ chối, chạy lại quy tắc tự động hoá | có | có | – |
| `core.adminunit.import` | PL | Nhập danh mục đơn vị hành chính chính thức (dữ liệu quốc gia dùng chung mọi doanh nghiệp): xem trước, ghi nhận, bỏ | có | có | – |
| `core.apiclient.manage` | PL | Tạo / thu hồi khoá API cho hệ thống đối tác (tài khoản dịch vụ) | có | có | – |
| `core.bizconfig.manage` | PL | Đổi loại hình doanh nghiệp, bật / tắt phân hệ (chỉ ẩn / hiện menu), áp dụng khuyến nghị – bắt buộc lý do, lưu lịch sử | có | có | – |
| `core.formula.approve` | PL | (Không còn dùng – ADR-094: cho hết hiệu lực cần core.formula.manage + lý do) Cho hết hiệu lực phiên bản công thức đã xác nhận | có | có | – |
| `core.formula.manage` | PL | Khai báo biến, lập / sửa phiên bản công thức nháp, xác nhận áp dụng (không qua duyệt), khôi phục thành bản nháp mới (ảnh hưởng giá, thuế, tiền đất) | có | có | – |
| `core.legalentity.manage` | PL | Tạo/sửa pháp nhân | có | – | – |
| `core.role.manage` | PL | Định nghĩa vai trò | có | – | – |
| `core.roleassignment.approve` | PL | Duyệt gán vai trò có quyền trọng yếu (workflow ROLE_ASSIGNMENT, người duyệt thứ hai) | có | có | ROLE_ASSIGNMENT |
| `core.roleassignment.manage` | PL | Gán vai trò kèm phạm vi | có | – | – |
| `core.rule.approve` | PL | Duyệt/ngưng phiên bản quy tắc | có | có | BUSINESS_RULE |
| `core.signingauthority.manage` | PL | Lập / duyệt (người thứ hai) / thu hồi thẩm quyền ký (giấy ủy quyền) | có | có | – |
| `core.user.manage` | PL | Tạo/khóa người dùng, gán pháp nhân | có | – | – |
| `doc.template.approve` | PL | Duyệt mẫu tài liệu trộn trường (pháp chế; không phải người tải mẫu lên) | có | có | DOC_TEMPLATE |
| `sec.policy.manage` | PL | Chính sách bảo mật | có | – | – |
| `wf.definition.manage` | PL | Định nghĩa chuỗi duyệt (phiên bản mới / ngừng) | có | – | – |
| `wf.instance.admin` | PL | Chuyển nhiệm vụ duyệt đang chờ sang người duyệt khác khi bị kẹt (bắt buộc lý do, không tự nhận) | có | có | – |

## 5. Loại chứng từ có luồng duyệt (four-eyes)

| Loại chứng từ | Tên | Phân hệ | Quyền duyệt | Biến thể |
|---|---|---|---|---|
| `AGENCY_COMMISSION_POLICY` | Duyệt chính sách hoa hồng đại lý | M10 | `agy.commission.policy.approve` | – |
| `AGENCY_COMMISSION_STATEMENT` | Duyệt bảng kê hoa hồng đại lý | M10 | `agy.commission.statement.approve` | – |
| `AGENCY_CONTRACT` | Duyệt hợp đồng phân phối đại lý | M10 | `agy.contract.approve` | STANDARD |
| `AI_DATA_POLICY` | Chính sách dữ liệu gửi tới AI | PL | `ai.datapolicy.approve` | PUBLIC, INTERNAL, CONFIDENTIAL, SECRET |
| `ASSET_DISPOSAL` | Duyệt thanh lý tài sản | M16 | `ast.disposal.approve` | STANDARD |
| `BUDGET` | Duyệt ngân sách dự án | M18 | `bud.budget.approve` | STANDARD |
| `BUSINESS_RULE` | Phiên bản quy tắc nghiệp vụ | PL | `core.rule.approve` | LEGAL, TAX, ACCOUNTING, SALES, COLLECTION, CRM, HANDOVER, PROPERTY, SYSTEM |
| `CONTRACT_TEMPLATE` | Duyệt mẫu hợp đồng | M11 | `ctr.template.approve` | STANDARD |
| `CUSTOMER_REFUND` | Duyệt hoàn tiền khách hàng | M17 | `fin.refund.approve` | STANDARD |
| `DOC_TEMPLATE` | Duyệt mẫu tài liệu (trộn trường) | M11 | `doc.template.approve` | STANDARD |
| `HANDOVER_PLAN` | Duyệt kế hoạch bàn giao | M21 | `hdo.plan.approve` | STANDARD |
| `INVESTMENT_CASE` | Duyệt phương án đầu tư | M03 | `ivm.case.approve` | STANDARD |
| `LATE_PENALTY_POLICY` | Duyệt chính sách phạt chậm thanh toán | M12 | `col.penalty.policy.approve` | STANDARD |
| `LGL_HOLD` | Lệnh phong tỏa pháp lý (lập / gỡ) | M05 | `lgl.hold.approve` | PLACE, LIFT |
| `PAYMENT_METHOD_CHANGE` | Duyệt đổi phương thức thanh toán | M11 | `ctr.paymentmethod.change.approve` | STANDARD, AMENDMENT, SALES_MANAGER, SALES_DIRECTOR, DEPUTY_GENERAL_DIRECTOR, GENERAL_DIRECTOR, BOARD |
| `PAYMENT_PLAN_TEMPLATE` | Phương thức thanh toán | M06 | `prop.paymentplan.approve` | – |
| `PAYMENT_REQUEST` | Duyệt đề nghị thanh toán | M17 | `fin.payment.approve` | STANDARD |
| `PRICE_LIST` | Phiên bản bảng giá | M06 | `prop.pricelist.approve` | – |
| `PROJECT_STAGE_CLOSE` | Duyệt đóng giai đoạn vòng đời dự án | M04 | `prj.lifecycle.approve` | STANDARD |
| `PURCHASE_REQUEST` | Duyệt đề nghị mua | M15 | `pur.request.approve` | STANDARD |
| `QUOTATION_DISCOUNT` | Duyệt chiết khấu báo giá | M09 | `sal.quotation.approve` | SALES_MANAGER, SALES_DIRECTOR, DEPUTY_GENERAL_DIRECTOR, GENERAL_DIRECTOR, BOARD |
| `ROLE_ASSIGNMENT` | Gán vai trò có quyền trọng yếu | PL | `core.roleassignment.approve` | – |
| `SAL_HOLD` | Duyệt giữ chỗ | M09 | `sal.hold.approve` | – |
| `SALE_CONTRACT` | Duyệt hợp đồng mua bán | M11 | `ctr.contract.approve` | STANDARD |
| `SALES_GATE` | Quyết định cổng bán hàng (mở/thu hẹp/đóng bán) | M05 | `lgl.salesgate.approve` | OPEN, CLOSE |
| `SALES_POLICY` | Chính sách bán hàng | M06 | `prop.salespolicy.approve` | – |
| `TARGET_PLAN` | Duyệt kế hoạch chỉ tiêu | M19 | `rpt.target.approve` | STANDARD |
| `TRANSACTION_CANCEL` | Duyệt hủy giao dịch | M09 | `sal.cancellation.approve` | STANDARD, WITH_MONEY |
| `UNIT_SWAP` | Duyệt đổi căn | M09 | `sal.swap.approve` | STANDARD, LOWER_PRICE |

## 6. Phát hiện & khuyến nghị (A09)

- Quyền Critical **không** đòi step-up: 7 – `ast.disposal.approve`, `bud.budget.approve`, `ivm.case.approve`, `prj.lifecycle.approve`, `pur.acceptance.approve`, `pur.request.approve`, `rpt.target.approve`. Đề nghị chủ phân hệ xác nhận đây là chủ ý (ví dụ thao tác hàng loạt của hệ thống) hay cần bổ sung step-up.
- Quyền duyệt/xác nhận không ở mức Critical: 2 – `hdo.defect.verify`, `lgl.document.verify`.
- Không có vai trò mẫu theo mô hình doanh nghiệp (chủ đầu tư / sàn / môi giới / vận hành). Đề xuất A01 cung cấp "gói vai trò gợi ý" theo cấu hình mô hình kinh doanh (ADR-112) – chỉ là mẫu, tenant vẫn tự duyệt khi gán (không tự cấp quyền).
- Kiểm thử thực tế quyền/tenant/pháp nhân: `tests/LandBase.IntegrationTests/AuditPlatformTests.cs` (T-A09-02, T-A09-03) – kết quả ở 05_DATABASE_AUDIT.md §8.
