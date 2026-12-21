# A07 – Rà soát Mua sắm, Thi công, Tài sản, Bàn giao (Procurement & Construction Management)

> Agent 07 · phạm vi: `src/Modules/{Procurement,Construction,Asset,Handover}`, `web/src/modules/{procurement,construction,asset,handover}` ·
> migration V171 · ADR-118 (`docs/design/adr-pending/ADR-118.md`) · ngày 2026-12-21.
> Quy ước: "đã kiểm chứng" = đọc mã / chạy test; mọi trích dẫn pháp luật ở đây là **cần đối chiếu văn bản gốc**.

## 1. Nghiệp vụ hiện tại (as implemented)

| Mảng | Đã có (bảng / mã) | Ghi chú |
|---|---|---|
| Nhà cung cấp / nhà thầu | `pur.Supplier`, `SupplierService`, đổi tài khoản NH 4 mắt `pur.SupplierBankChange` (ADR-096) | Một danh mục cho cả NCC vật tư và nhà thầu; chặn (BLOCKED) có lý do |
| Đề nghị mua | `pur.PurchaseRequest(+Line)`, workflow `PURCHASE_REQUEST`, người duyệt ≠ người lập | Dòng có `CostCode` tự do (ADR-040) |
| Đơn mua | `pur.PurchaseOrder(+Line)`, phát hành bởi người thứ hai (step-up), trong dự toán đề nghị (trigger 51164) | VAT nhập tay (BQ-139) |
| Nhận hàng / nghiệm thu dịch vụ | `pur.GoodsReceipt(+Line)`, lũy kế ≤ số đặt (CHECK) | Chỉ theo đơn mua |
| Hoá đơn NCC / nhà thầu = công nợ phải trả | `pur.SupplierInvoice` (PORTAL / INTERNAL), đối chiếu 3 chiều `InvoiceMatcher`, `Payables` cho M17 | Hoá đơn **không có đơn** chỉ cần `ContractRef` (chuỗi tự do) + dự án (ADR-097) |
| Cam kết chi cho ngân sách | `IProcurementCommitments` → `BudgetService.CompareAsync` | **Trước A07 chỉ tính đơn mua** |
| Thi công | `ops.Milestone` (PLANNED → REPORTED kèm biên bản → CONFIRMED người khác), đặt hạn đợt thu MILESTONE, sự kiện `Milestone.Confirmed` | Phục vụ **thu tiền khách hàng**, không phải quản lý nhà thầu |
| Tài sản | `ast.Asset`, điều chuyển, thanh lý qua workflow `ASSET_DISPOSAL`, khấu hao đường thẳng `ast.DepreciationRun` (ADR-042) | Liên kết đơn mua đã nhận (`IsReceivedOrderAsync`) |
| Bàn giao | `hdo.*`: kế hoạch có duyệt, kiểm tra đủ điều kiện 4 mắt (AUTO: thanh toán, kỹ thuật `ConstructionStatus`), hẹn – thông báo – kiểm tra hiện trạng – lỗi (defect) – biên bản ký – hoàn tất (step-up, người khác) | Bảo hành **chưa kích hoạt** (BQ-55, BQ-119) |

## 2. Nghiệp vụ chuẩn (thực tế chủ đầu tư Việt Nam)

Vòng đời chi phí đầu tư xây dựng của chủ đầu tư: **dự toán / tổng mức đầu tư → kế hoạch lựa chọn nhà thầu → hồ sơ mời thầu / chào giá →
đánh giá, phê duyệt kết quả → ký hợp đồng (trọn gói / đơn giá cố định / đơn giá điều chỉnh / theo thời gian / kết hợp) kèm BOQ → bảo lãnh
thực hiện HĐ, bảo lãnh tạm ứng → tạm ứng → thi công, nhật ký công trường → nghiệm thu khối lượng hoàn thành theo đợt (biên bản có chủ đầu tư,
tư vấn giám sát, nhà thầu) → hồ sơ đề nghị thanh toán (giá trị nghiệm thu − thu hồi tạm ứng − giữ lại bảo hành/chất lượng) → hoá đơn → chi tiền →
phát sinh / điều chỉnh khối lượng (phụ lục, VO) phải được phê duyệt trước khi thanh toán phần phát sinh → nghiệm thu hoàn thành công trình →
quyết toán / thanh lý hợp đồng → bảo hành → hoàn trả tiền giữ lại khi hết bảo hành.** Khung pháp lý tham chiếu: Luật Xây dựng, Nghị định về
hợp đồng xây dựng (tạm ứng, thanh toán, quyết toán; thu hồi tạm ứng hết khi thanh toán đạt tỷ lệ nhất định của giá trị HĐ) – *cần đối chiếu
văn bản gốc*; với doanh nghiệp tư nhân (không dùng vốn nhà nước) các tỷ lệ là **thỏa thuận trong hợp đồng**, nên hệ thống nhập theo hợp đồng.

Các mô hình khác: công ty môi giới / sàn / phân phối gần như chỉ dùng mua sắm hành chính (đề nghị → đơn → nhận); công ty quản lý vận hành
dùng hợp đồng dịch vụ (bảo trì, vệ sinh) – loại `CONSULTING/OTHER`, `TIME_BASED`; chủ đầu tư / khu công nghiệp dùng đầy đủ chuỗi trên.
Vì vậy hợp đồng nhà thầu là **tùy chọn**, không ép mọi doanh nghiệp.

## 3. Logic sai (đã xác nhận, có bằng chứng)

| # | Lỗi | Bằng chứng | Mức | Xử lý |
|---|---|---|---|---|
| L1 | **Cam kết chi của ngân sách bỏ sót toàn bộ hợp đồng nhà thầu.** `ProcurementCommitments.ForProjectAsync/ByCostCodeAsync` chỉ đọc `pur.PurchaseOrder`; hoá đơn nhà thầu theo `ContractRef` không có giá trị hợp đồng nào | `PurchaseService.cs` (trước A07), `BudgetService.CompareAsync` | **H** | **Đã sửa**: cộng hợp đồng ACTIVE/SETTLEMENT_PENDING (giá trị hiện hành) và SETTLED (giá trị quyết toán), theo mã chi phí dòng BOQ. Test `Audit_contractor_contract_…` (bước "contract hits the budget commitment") |
| L2 | **Có thể trả nhà thầu vượt khối lượng đã nghiệm thu.** Hoá đơn INTERNAL không có đơn chỉ kiểm tra `ContractRef` + dự án; không có trần nào | `Payables.cs RecordAsync`, trigger `TR_SupplierInvoice_Write` (V161) | **H** | **Đã sửa**: hợp đồng đăng ký → hoá đơn phải theo chứng nhận thanh toán đã duyệt; tổng hoá đơn ≤ số được thanh toán (ứng dụng + trigger 51780) |
| L3 | **Phát sinh (VO) không có nơi ghi nhận / phê duyệt** – thay đổi giá trị hợp đồng không làm đổi cam kết, không ai duyệt | Không có bảng | **H** | **Đã bổ sung** `pur.VariationOrder` 4 mắt; chỉ khi duyệt mới đổi BOQ và cam kết |
| L4 | **Không có nghiệm thu khối lượng cho hợp đồng** – "nghiệm thu dịch vụ" chỉ có qua phiếu nhận hàng của đơn mua; mốc `ops.Milestone` là mốc thu tiền khách, không có khối lượng/giá trị | `GoodsReceipt`, `MilestoneService` | M | **Đã bổ sung** `pur.WorkAcceptance` (biên bản bắt buộc, người thứ hai duyệt, lũy kế ≤ khối lượng HĐ – CHECK) |
| L5 | `ProjectCommitment.OrderCount` được hiển thị như "số đơn" trong ngân sách – nay đếm cả hợp đồng | `BudgetsPage.tsx` | L | Ghi nhận: nhãn của A06 nên đổi thành "số chứng từ cam kết" (yêu cầu cho A06) |
| L6 | Hoàn tất bàn giao không kích hoạt bảo hành (`WarrantyStatus` luôn `NOT_STARTED`) – phiếu CSKH loại `WARRANTY` không gắn thời hạn bảo hành | `HandoverService.cs` dòng ~441 ("Warranty is not started here (BQ-55)") | M | **Không sửa** – quyết định mở BQ-55/BQ-119 (ngày bắt đầu, thời hạn theo hạng mục) |
| L7 | Trạng thái thi công của căn (`ConstructionStatus`) chỉ đổi tay; xác nhận mốc thi công không cập nhật căn → điều kiện AUTO "Căn đã nghiệm thu kỹ thuật" của bàn giao phụ thuộc thao tác tay | `Requirements.cs` dòng 95, `MilestoneService.ConfirmAsync` | M | Ghi nhận; cần quy tắc ánh xạ mốc → căn (A03 sở hữu trạng thái căn) |

## 4. Chức năng thiếu

| Chức năng | Tình trạng sau A07 |
|---|---|
| Hợp đồng nhà thầu + BOQ | **Đã làm** (`pur.ContractorContract`, `ContractorContractLine`) |
| Phát sinh / Variation Order | **Đã làm** |
| Nghiệm thu khối lượng hoàn thành | **Đã làm** |
| Tạm ứng, thu hồi tạm ứng, giữ lại, hoàn trả giữ lại | **Đã làm** (`pur.PaymentCertificate` ADVANCE / INTERIM / RETENTION_RELEASE) |
| Quyết toán hợp đồng | **Đã làm** (SETTLEMENT_PENDING → SETTLED, 4 mắt, biên bản) |
| Kế hoạch lựa chọn nhà thầu, mời thầu, chấm thầu, so sánh báo giá | Chưa – cần quyết định mức độ (BQ) |
| Dự toán chi tiết (theo hạng mục, định mức) | Chưa – ngân sách theo mã chi phí (M18) đóng vai trò dự toán quản trị |
| Bảo lãnh (thực hiện HĐ, tạm ứng, bảo hành) có hạn | Chưa |
| Điều chỉnh đơn giá / trượt giá, phạt chậm tiến độ nhà thầu | Chưa |
| Tiến độ thi công chi tiết (WBS, Gantt), nhật ký công trường, chất lượng – an toàn | Chưa (WBS thuộc A02) |
| Đánh giá nhà cung cấp / nhà thầu | Chưa |
| Kích hoạt bảo hành sau bàn giao, quản lý yêu cầu bảo hành theo hạn | Chưa (BQ-55) |

## 5. Dữ liệu thiếu
- Trước A07: giá trị hợp đồng, BOQ, khối lượng nghiệm thu, tạm ứng, giữ lại, phát sinh, giá trị quyết toán – **đã thêm** (7 bảng + `SupplierInvoice.PaymentCertificateId`).
- Còn thiếu: bảo lãnh (số, ngân hàng, giá trị, hạn), thời hạn bảo hành theo hạng mục / căn, điều khoản phạt nhà thầu, định mức – đơn giá chuẩn, loại nhà thầu
  (thi công / tư vấn / cung ứng) ở cấp nhà cung cấp, liên kết hợp đồng ↔ hạng mục / phân khu (hiện ở cấp dự án + mã chi phí).

## 6. Trùng lặp
- Không tạo bảng trùng: hợp đồng mua bán `ctr.Contract` (M11) là **hợp đồng với khách hàng**, khác hợp đồng nhà thầu; `ops.Milestone` là mốc thu tiền
  khách; `pur.GoodsReceipt` là nhận hàng của đơn mua. Hợp đồng nhà thầu dùng lại `pur.Supplier`, `pur.SupplierInvoice`, `pur.DocNo`, `doc.Document`,
  `IProcurementCommitments`, `fin.PaymentRequest` (không đổi).
- Chồng lấn có chủ đích: "nghiệm thu dịch vụ" qua phiếu nhận hàng của đơn mua vẫn giữ cho hợp đồng nhỏ / dịch vụ đơn giản; hợp đồng có BOQ dùng nghiệm thu khối lượng.

## 7. Vấn đề liên thông

| Gửi | Nhận | Dữ liệu | Tình trạng |
|---|---|---|---|
| M15 hợp đồng nhà thầu | M18 Ngân sách | Cam kết chi theo dự án / mã chi phí | **Đã nối** (qua `IProcurementCommitments`, không sửa Budget) |
| M15 chứng nhận thanh toán | M15 Công nợ phải trả → M17 đề nghị thanh toán | Hoá đơn ≤ chứng nhận; hạn = ngày HĐ + số ngày thanh toán | **Đã nối**; M17 không đổi |
| M15 hoá đơn | M17 Sổ cái (bút toán nháp) | `SupplierInvoicePostingSource` | Có sẵn; tạm ứng / giữ lại chưa có tài khoản riêng (BQ) |
| M15 nghiệm thu, quyết toán | doc.Document | Biên bản nghiệm thu, bản HĐ ký, biên bản quyết toán (cùng pháp nhân) | **Đã nối** (bắt buộc) |
| M14 mốc thi công | M12 đợt thu MILESTONE | Đặt hạn đợt thu | Có sẵn |
| M14 mốc / nghiệm thu | M06 trạng thái thi công căn | `ConstructionStatus` | **Đứt** – chỉ đổi tay (L7) |
| M21 bàn giao hoàn tất | M13 CSKH (bảo hành) | Ngày bàn giao, bảo hành | **Đứt** – sự kiện `Handover.Completed` không có bộ nhận ngoài hoa hồng; bảo hành chưa kích hoạt (L6) |
| M15 hợp đồng | M05 Pháp lý | Hồ sơ nghiệm thu hoàn thành công trình (điều kiện bàn giao / cấp sổ) | Chưa nối – A04 quyết định |
| M15 đơn mua đã nhận | M16 Tài sản | Nguyên giá | Có sẵn; tài sản từ hợp đồng nhà thầu chưa hỗ trợ |

## 8. Rủi ro

| Rủi ro | Mức | Giảm thiểu |
|---|---|---|
| Hoá đơn hợp đồng **chưa đăng ký** (ghi theo `ContractRef` tự do) vẫn không có trần | H | Khuyến nghị cấu hình tenant "bắt buộc đăng ký hợp đồng nhà thầu" (BQ-A07-1); hiện giữ tương thích ngược |
| Người dùng chọn `ContractRef` khác số HĐ để né chứng nhận | M | Hoá đơn vẫn qua người xem xét thứ hai; đề xuất bắt buộc như trên |
| Tạm ứng / giữ lại nhập sai tỷ lệ | M | Người thứ hai cho hiệu lực đối chiếu bản ký; tỷ lệ khóa sau hiệu lực (trigger 51770) |
| Phát sinh làm giảm giá trị dưới phần đã nghiệm thu | M | Chặn ứng dụng + CHECK `AcceptedQuantity <= Quantity` |
| Cam kết chi tăng làm ngân sách báo vượt hàng loạt khi doanh nghiệp bắt đầu nhập hợp đồng | L | Hành vi đúng; thông báo trong tài liệu hướng dẫn |
| Bảo hành không được theo dõi | M | BQ-55 |

## 9. Đề xuất + đã triển khai

**Đã triển khai (ADR-118):**
- Mô hình (`database/model/landbase.model.mjs`, V002–V004 sinh lại): `pur.ContractorContract`, `pur.ContractorContractLine`, `pur.VariationOrder`,
  `pur.VariationOrderLine`, `pur.WorkAcceptance`, `pur.WorkAcceptanceLine`, `pur.PaymentCertificate`, cột `pur.SupplierInvoice.PaymentCertificateId`;
  CHECK bốn mắt, công thức `NetAmount`, lũy kế nghiệm thu ≤ khối lượng; RLS tenant + pháp nhân.
- Migration `database/migrations/V171__pur_contractor_contracts.sql`: trigger trạng thái / nguồn / giới hạn 51770–51780, DENY DELETE, khóa cột bất biến;
  rollback `database/rollback/V171__pur_contractor_contracts.rollback.sql` (từ chối chạy khi đã có dữ liệu).
- Dịch vụ `src/Modules/Procurement/LandBase.Modules.Procurement/ContractorContracts.cs` (`ContractorContractService`), quyền mới trong
  `ProcurementContracts.cs` / `ProcurementModule.cs`, cam kết chi trong `PurchaseService.cs` (`ProcurementCommitments`), hoá đơn theo chứng nhận trong `Payables.cs`.
- API `src/Hosts/LandBase.Api/ContractorContractEndpoints.cs` (đăng ký thêm 1 dòng trong `Program.cs`): `GET/POST/PUT /api/v1/pur/contracts`,
  `/contracts/{id}/activate|cancel|settlement/request|settlement/approve|settlement/return|variations|acceptances|certificates`,
  `/variations/{id}/approve|reject|cancel`, `/acceptances/{id}/approve|cancel`, `/certificates/{id}/approve|cancel`; `POST /pur/supplier-invoices` nhận thêm
  `paymentCertificateId` (tương thích ngược). POST thao tác tiền / khối lượng bắt buộc Idempotency-Key.
- Web: `web/src/modules/procurement/contractsApi.ts`, `pages/ContractsPage.tsx`, `pages/ContractDetailPage.tsx` (hiển thị "bước tiếp theo" theo
  trạng thái, tình hình hợp đồng, BOQ, phát sinh, nghiệm thu, chứng nhận), route `/app/pur/contracts(/:id)`, liên kết từ Đề nghị & đơn mua;
  i18n `pur.ctr.*` + mã lỗi; hướng dẫn `docs/user-guide/17-mua-sam-nha-cung-cap.md` (mục mới).
- Test: `tests/LandBase.IntegrationTests/AuditProcurementTests.cs`, `web/src/modules/procurement/contractsApi.test.ts`.

**Đề xuất tiếp (chưa làm):** cấu hình tenant bắt buộc đăng ký hợp đồng nhà thầu; workflow nhiều cấp theo giá trị cho hợp đồng / phát sinh
(`IWorkflowEngine` như PURCHASE_REQUEST); bảo lãnh có hạn + nhắc; mời thầu / so sánh báo giá; ánh xạ mốc thi công → trạng thái căn; kích hoạt
bảo hành từ `Handover.Completed` sau khi chốt BQ-55; tài khoản kế toán cho tạm ứng / giữ lại (posting source riêng).

## 10. Test cases

| Test ID | Tiền điều kiện | Dữ liệu | Các bước | Kết quả mong đợi | Kết quả thực tế | Pass/Fail | Lỗi | Hướng xử lý |
|---|---|---|---|---|---|---|---|---|
| A07-01 | Dự án, nhà thầu ACTIVE | HĐ 2 dòng BOQ = 400 tr, tạm ứng 40 tr, thu hồi 20%, giữ lại 5% | Lập nháp; tạm ứng 500 tr; người không quyền lập | Nháp 400 tr; `VALIDATION_ERROR`; `FORBIDDEN` | Đúng như mong đợi (`Audit_contractor_contract_…`, Passed) | Pass | – | – |
| A07-02 | HĐ nháp | Bản ký, ngày ký | Người lập cho hiệu lực; thiếu bản ký; người khác cho hiệu lực | `SOD_VIOLATION`; `VALIDATION_ERROR`; ACTIVE | Đúng như mong đợi – các bước nằm trong `SalesTests.Audit_contractor_contract_variation_acceptance_certificate_invoice_settlement` (chạy 2026-12-21, Passed) | Pass | – | – |
| A07-03 | HĐ nháp → hiệu lực | – | So sánh ngân sách trước / sau | Nháp không đổi cam kết; hiệu lực +400 tr | Đúng như mong đợi – các bước nằm trong `SalesTests.Audit_contractor_contract_variation_acceptance_certificate_invoice_settlement` (chạy 2026-12-21, Passed) | Pass | – | – |
| A07-04 | HĐ hiệu lực | PUT sửa HĐ | Sửa sau hiệu lực | `PUR_CONTRACT_LOCKED` | Đúng như mong đợi – các bước nằm trong `SalesTests.Audit_contractor_contract_variation_acceptance_certificate_invoice_settlement` (chạy 2026-12-21, Passed) | Pass | – | – |
| A07-05 | HĐ đã đăng ký | Hoá đơn theo `contractRef` = số HĐ | Ghi hoá đơn không chứng nhận | `PUR_CERTIFICATE_REQUIRED` | Đúng như mong đợi – các bước nằm trong `SalesTests.Audit_contractor_contract_variation_acceptance_certificate_invoice_settlement` (chạy 2026-12-21, Passed) | Pass | – | – |
| A07-06 | HĐ hiệu lực | Tạm ứng 50 tr / 40 tr | Lập; người lập duyệt; người khác duyệt | `PUR_OVER_ADVANCE`; `FORBIDDEN`; duyệt, tạm ứng còn 40 tr | Đúng như mong đợi – các bước nằm trong `SalesTests.Audit_contractor_contract_variation_acceptance_certificate_invoice_settlement` (chạy 2026-12-21, Passed) | Pass | – | – |
| A07-07 | HĐ hiệu lực | Nghiệm thu 120 m3 (> 100); không biên bản; 50 m3 + 5 tấn | Lập nghiệm thu | `PUR_OVER_ACCEPTANCE`; `VALIDATION_ERROR`; nháp 200 tr | Đúng như mong đợi – các bước nằm trong `SalesTests.Audit_contractor_contract_variation_acceptance_certificate_invoice_settlement` (chạy 2026-12-21, Passed) | Pass | – | – |
| A07-08 | Nghiệm thu nháp | Chứng nhận đợt | Lập chứng nhận trước khi duyệt nghiệm thu | `PUR_ACCEPTANCE_NOT_APPROVED` (nghiệm thu trước thanh toán) | Đúng như mong đợi – các bước nằm trong `SalesTests.Audit_contractor_contract_variation_acceptance_certificate_invoice_settlement` (chạy 2026-12-21, Passed) | Pass | – | – |
| A07-09 | Nghiệm thu nháp | – | Người lập (không quyền) duyệt; TVGS duyệt | `FORBIDDEN`; APPROVED, KL đã nghiệm thu 50 | Đúng như mong đợi – các bước nằm trong `SalesTests.Audit_contractor_contract_variation_acceptance_certificate_invoice_settlement` (chạy 2026-12-21, Passed) | Pass | – | – |
| A07-10 | Nghiệm thu đã duyệt 200 tr | – | Lập chứng nhận đợt; lập lần hai | 200 − 40 − 10 = 150 tr; `PUR_ACCEPTANCE_CERTIFIED` | Đúng như mong đợi – các bước nằm trong `SalesTests.Audit_contractor_contract_variation_acceptance_certificate_invoice_settlement` (chạy 2026-12-21, Passed) | Pass | – | – |
| A07-11 | Chứng nhận nháp / đã duyệt | Hoá đơn 150 tr / 160 tr / thêm 10 đ | Ghi hoá đơn | `PUR_CERTIFICATE_NOT_APPROVED`; `PUR_OVER_CERTIFIED`; ghi 150 tr, hạn +15 ngày; `PUR_OVER_CERTIFIED` | Đúng như mong đợi – các bước nằm trong `SalesTests.Audit_contractor_contract_variation_acceptance_certificate_invoice_settlement` (chạy 2026-12-21, Passed) | Pass | – | – |
| A07-12 | Hoá đơn đã chấp nhận | – | Hủy chứng nhận đã có hoá đơn | `PUR_CERTIFICATE_INVOICED` | Đúng như mong đợi – các bước nằm trong `SalesTests.Audit_contractor_contract_variation_acceptance_certificate_invoice_settlement` (chạy 2026-12-21, Passed) | Pass | – | – |
| A07-13 | HĐ hiệu lực, đã nghiệm thu 5 tấn | Giảm 6 tấn | Lập phát sinh | `PUR_VARIATION_BELOW_ACCEPTED` | Đúng như mong đợi – các bước nằm trong `SalesTests.Audit_contractor_contract_variation_acceptance_certificate_invoice_settlement` (chạy 2026-12-21, Passed) | Pass | – | – |
| A07-14 | HĐ hiệu lực | +20 m3, −4 tấn, + chống thấm 30 tr | Lập; người lập duyệt; người khác duyệt | Nháp −10 tr, cam kết không đổi; `FORBIDDEN`; giá trị 390 tr, cam kết −10 tr, mã chi phí mới 30 tr | Đúng như mong đợi – các bước nằm trong `SalesTests.Audit_contractor_contract_variation_acceptance_certificate_invoice_settlement` (chạy 2026-12-21, Passed) | Pass | – | – |
| A07-15 | HĐ hiệu lực, tạm ứng đã thu hồi | Biên bản quyết toán | Trình không biên bản; trình; nghiệm thu thêm; hoàn giữ lại trước quyết toán; duyệt | `VALIDATION_ERROR`; chờ duyệt 200 tr; `PUR_CONTRACT_NOT_ACTIVE`; `PUR_CONTRACT_NOT_SETTLED`; SETTLED, cam kết = 200 tr | Đúng như mong đợi – các bước nằm trong `SalesTests.Audit_contractor_contract_variation_acceptance_certificate_invoice_settlement` (chạy 2026-12-21, Passed) | Pass | – | – |
| A07-16 | HĐ đã quyết toán, giữ lại 10 tr | 10 tr + 1 đ / 10 tr | Hoàn trả giữ lại | `PUR_OVER_RETENTION_RELEASE`; duyệt; tổng chứng nhận = giá trị nghiệm thu = 200 tr | Đúng như mong đợi – các bước nằm trong `SalesTests.Audit_contractor_contract_variation_acceptance_certificate_invoice_settlement` (chạy 2026-12-21, Passed) | Pass | – | – |
| A07-17 | Dữ liệu sau kịch bản | SQL trực tiếp | ApprovedBy = CreatedBy; AcceptedQuantity > Quantity; mở lại HĐ đã quyết toán; đếm audit | 547; 547/51773; 51770; ≥ 10 dòng audit | Đúng như mong đợi – các bước nằm trong `SalesTests.Audit_contractor_contract_variation_acceptance_certificate_invoice_settlement` (chạy 2026-12-21, Passed) | Pass | – | – |
| A07-W1 | – | – | `contractsApi.test.ts`: nút duyệt chỉ cho người khác người lập; xem trước chứng nhận đợt | Đúng như máy chủ | Đúng (`contractsApi.test.ts`, 2 test, vitest) | Pass | – | – |

| A07-R1 | Hồi quy | – | `Purchases_go_from_approved_request…` (ngân sách so cam kết đơn mua), `Vendor_confirms_or_declines…`, `Assets_are_registered…`, `Payables_are_paid_after_three_way_match…`, `Customer_refund_is_approved…`, các test lọc `Milestone` / `Handover` | Không đổi hành vi cũ | 7/7 Passed | Pass | – | – |
| A07-R2 | Kiến trúc + unit | – | `LandBase.ArchitectureTests`, `LandBase.UnitTests` | Đạt | 10/10, 671/671 Passed | Pass | – | – |

Ghi chú chạy: build `LandBase.sln` 0 lỗi; `node generate.mjs --check` đạt; web `tsc -b` đạt; toàn bộ vitest web 145 file / 1287 test Passed; `vite build` thành công.

## 11. Giả định / Câu hỏi nghiệp vụ (cho BUSINESS_QUESTIONS.md)

| Mã tạm | Câu hỏi | Mặc định hiện tại | Người quyết |
|---|---|---|---|
| BQ-A07-1 | Có bắt buộc mọi hoá đơn nhà thầu (không có đơn mua) phải theo hợp đồng nhà thầu đã đăng ký + chứng nhận thanh toán không? | Không bắt buộc (tương thích ADR-097); bắt buộc khi `ContractRef` trùng số HĐ đã đăng ký | KTT, GĐ dự án |
| BQ-A07-2 | Giá trị hợp đồng / chứng nhận tính **trước** hay **sau** VAT? | Trước VAT (như đơn mua, ngân sách); VAT nhập trên hoá đơn | KTT |
| BQ-A07-3 | Tạm ứng có cần hoá đơn không, hay chi theo đề nghị tạm ứng + bảo lãnh tạm ứng? | Chứng nhận TẠM ỨNG → ghi "hoá đơn" nội bộ để đi qua công nợ phải trả | KTT |
| BQ-A07-4 | Quy tắc thu hồi tạm ứng: theo % mỗi đợt, hay thu hồi hết khi lũy kế thanh toán đạt X% giá trị HĐ? | % mỗi đợt do người lập nhập; được nhập số thu hồi nhỏ hơn; quyết toán đòi thu hồi hết | KTT, Pháp chế |
| BQ-A07-5 | Ai duyệt hợp đồng / phát sinh: một người thứ hai hay workflow nhiều cấp theo giá trị? | Một người thứ hai có `pur.contract.approve` (step-up) | Ban TGĐ |
| BQ-A07-6 | Phát sinh có được thanh toán trước khi ký phụ lục không? | Không: chỉ khối lượng trong BOQ (sau phát sinh đã duyệt) mới nghiệm thu được | GĐ dự án, Pháp chế |
| BQ-A07-7 | Thời hạn hoàn trả tiền giữ lại (hết bảo hành công trình) có cần hệ thống nhắc / chặn trước hạn không? | Không chặn theo ngày; chỉ sau quyết toán | KTT, Ban QLDA |
| BQ-A07-8 | Mốc thi công nào chuyển trạng thái thi công của căn nào (FOUNDATION / STRUCTURE / … / TECHNICALLY_ACCEPTED)? | Không tự chuyển – đổi tay ở Sản phẩm | Ban QLDA, Kinh doanh |
| BQ-A07-9 | Mốc thi công đã xác nhận có được thu hồi (sai sót) không, và đợt thu đã đến hạn xử lý thế nào? | Không (ADR-034: mốc đã xác nhận là cuối cùng) | KTT, Thu tiền |
| BQ-A07-10 | Lỗi tồn tại sau bàn giao có tự thành yêu cầu bảo hành (phiếu CSKH `WARRANTY`) không? | Không liên kết | Ban QLDA, CSKH |
| (BQ-55, BQ-119) | Ngày bắt đầu và thời hạn bảo hành theo hạng mục / loại sản phẩm | Bảo hành chưa kích hoạt khi hoàn tất bàn giao | Pháp chế, Ban QLDA |

## 12. Yêu cầu cho integrator / agent khác

- **Integrator:** chép `docs/design/adr-pending/ADR-118.md` vào `00-ADR.md` + dòng README; thêm BQ-A07-1…10 vào `BUSINESS_QUESTIONS.md` (đánh số thật);
  chạy cả bộ integration (mình chỉ chạy test của mình + test bị ảnh hưởng). Migration V171 + rollback ở `database/rollback/`.
- **A06 (Ngân sách / Tài chính):** nhãn "Cam kết (n)" ở `BudgetsPage.tsx` nay đếm cả hợp đồng nhà thầu → nên đổi thành "chứng từ cam kết"; xem xét
  posting source riêng cho tạm ứng / giữ lại nhà thầu; **doanh thu khi bàn giao**: sự kiện `Handover.Completed` (outbox, có `PropertyId`, `TransactionId`,
  `ContractId`, ngày) đã có sẵn – A06 dùng nó nếu chính sách ghi nhận doanh thu theo bàn giao được chốt (không tự hạch toán).
- **A03 (Sản phẩm):** `ConstructionStatus` của căn không được thi công cập nhật. Đề xuất: bảng ánh xạ cấu hình "mã mốc → trạng thái thi công" (theo dự án /
  phân khu) và bộ nhận sự kiện `Milestone.Confirmed` (đã có trên outbox, kèm `ProjectId`, `SubdivisionId`, `MilestoneCode`) gọi `IPropertyStatusService`
  theo quy tắc chuyển trạng thái của A03 (BQ-A07-8). A07 không tự gọi vì quy tắc chuyển trạng thái và phạm vi căn là của A03.
- **A04 (Pháp lý):** biên bản nghiệm thu hoàn thành công trình / quyết toán là tài liệu (`doc.Document`) gắn ở hợp đồng nhà thầu – nếu là điều kiện bàn giao
  / cấp giấy chứng nhận thì thêm yêu cầu pháp lý tham chiếu.
- **A05 / CSKH (chưa có chủ trong đợt này):** liên kết lỗi bàn giao còn mở với phiếu `WARRANTY` (BQ-A07-10); kích hoạt bảo hành sau BQ-55.
- **A01 / A10:** mục menu "Hợp đồng nhà thầu" (`/app/pur/contracts`, quyền `pur.contract.view`) trong nhóm Thi công & Mua sắm – A07 không sửa `navigation.ts`;
  hướng dẫn `17-mua-sam-nha-cung-cap.md` đã nêu nhãn "Hợp đồng nhà thầu".
- **A08:** quy trình "Hợp đồng nhà thầu → nghiệm thu → chứng nhận → hoá đơn → thanh toán → quyết toán → hoàn giữ lại" cho danh mục quy trình / sơ đồ.
- **A09:** kiểm thử đồng thời hai người duyệt hai nghiệm thu cùng dòng BOQ (CHECK ở DB chặn vượt; ứng dụng báo `PUR_OVER_ACCEPTANCE`).

## Phụ lục – các mục từ rà soát liên thông của A08 (qua integrator)

| Mục | Kết luận A07 |
|---|---|
| (H) Hoàn tất bàn giao không ghi doanh thu, không bắt đầu bảo hành | Sự kiện `Handover.Completed` đã phát (dữ liệu đủ cho A06). Doanh thu thuộc A06; ngày bắt đầu bảo hành là câu hỏi mở BQ-55/BQ-119 – **không tự đặt quy tắc** |
| (M) Xác nhận mốc thi công không cập nhật trạng thái thi công căn | Xác nhận đúng (L7). `IPropertyStatusService` có, nhưng ánh xạ mốc → trạng thái và tập căn chịu ảnh hưởng chưa được định nghĩa → yêu cầu A03 + BQ-A07-8 |
| (L/M) Lỗi bàn giao không gắn phiếu bảo hành | Xác nhận; BQ-A07-10 |
| (L/M) Mốc đã xác nhận không thu hồi được | Đúng theo thiết kế ADR-034 (mốc làm đến hạn đợt thu khách); thu hồi cần quy trình đảo đợt thu → BQ-A07-9 |
