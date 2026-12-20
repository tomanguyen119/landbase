# CR-UI-003 – Sổ chủ sở hữu / người sử dụng đất / đồng sở hữu gắn với thửa đất

| Mục | Nội dung |
|---|---|
| Trạng thái | ĐỀ XUẤT – chưa thực hiện, cần phê duyệt (có dữ liệu cá nhân – cần DPO/pháp chế) |
| Liên quan | `land.Parcel`, `crm.Customer` (PII mã hóa), `sal.TransactionParty`, `core.LegalEntity`, Nghị định 13/2023 (bảo vệ dữ liệu cá nhân) |

## 1. Hiện trạng đã kiểm tra (không trùng lặp)

| Có sẵn | Phạm vi | Vì sao chưa đủ cho mục "Chủ sở hữu" |
|---|---|---|
| `land.Parcel.LegalEntityId` | Pháp nhân của tenant nắm thửa (đã có / đang nghiên cứu) | Không ghi người sử dụng đất **bên ngoài** (chủ đất đang đàm phán, hộ gia đình bị thu hồi/đền bù, bên chuyển nhượng), không đồng sở hữu, không tỷ lệ, không lịch sử |
| `crm.Customer` + `CustomerIdentity` (PII mã hóa, băm HMAC, xem đầy đủ cần step-up + audit) | Khách hàng mua sản phẩm | Là khách hàng, không gắn với thửa |
| `sal.TransactionParty` (BUYER/CO_BUYER, `OwnershipPct`, tổng = 100, `ValidFrom/ValidTo`) | Bên mua trong giao dịch sản phẩm | Đúng cho **chủ sở hữu tương lai của căn/lô bán ra**; không cho thửa đất nguồn |
| `core.LegalEntityOwnership` | Sở hữu giữa các pháp nhân (hợp nhất) | Không liên quan thửa |

⇒ Trang "Chủ sở hữu" giai đoạn 1 (frontend) có thể hiển thị **thật**: (a) pháp nhân nắm thửa (từ `land.Parcel`), (b) bên mua/đồng mua hiện hành của sản phẩm
(từ giao dịch, theo quyền `sal.transaction.view`, dạng che PII như CRM). Phần "người sử dụng đất bên ngoài gắn thửa" cần CR này.

## 2. Đề xuất

Bảng `land.ParcelHolder` (kind `line`, thuộc `land.Parcel`, RLS tenant):

| Cột | Ý nghĩa |
|---|---|
| `ParcelId id >land.Parcel` | |
| `HolderKind enum(LEGAL_ENTITY,CUSTOMER)`, `LegalEntityId id?`, `CustomerId id?` (tham chiếu logic qua contract CRM – không lưu PII lần hai) | Ai |
| `HolderRole enum(LAND_USER,CO_USER,OWNER_OF_ASSETS,REPRESENTATIVE,PREVIOUS_USER)` | Vai trò (danh mục cần pháp chế duyệt) |
| `SharePct pct?` | Tỷ lệ (nếu có); tổng LAND_USER + CO_USER hiện hành ≤ 100 (service) |
| `ValidFrom date`, `ValidTo date?`, `BasisDocumentId id? >doc.Document` | Hiệu lực + căn cứ (GCN, hợp đồng chuyển nhượng…) |
| `Status enum(DRAFT,VERIFIED)`, `VerifiedBy ≠ CreatedBy` | Xác minh hai người |

API: `GET /land/parcels/{id}/holders` (`land.parcel.view` + che PII; xem đầy đủ cần `crm.customer.pii.view` + step-up như CRM), `POST`/`PUT`/`verify`
(`land.holder.manage`, `land.holder.verify`), audit. Không xóa – kết thúc bằng `ValidTo`.

## 3. Tác động

Module Land (+ đọc CRM qua contract, kiến trúc test: chỉ truy vấn schema của mình). 1 bảng, 2–3 quyền mới. Web: tab "Người sử dụng đất" ở chi tiết thửa + trang
"Chủ sở hữu" tổng hợp. SQL 2014: bảng thường. Bảo mật: PII nằm ở CRM (mã hóa sẵn) – bảng mới chỉ giữ id. AI: chỉ thấy dạng che, theo chính sách dữ liệu AI.

## 4. Rủi ro

Dữ liệu cá nhân của người không phải khách hàng (hộ bị thu hồi đất) ⇒ cần căn cứ xử lý và đồng ý / ngoại lệ theo NĐ 13/2023; ghi sai người sử dụng đất ⇒
tranh chấp: căn cứ giấy tờ + xác minh hai người + lịch sử không ghi đè.

## 5. Kiểm thử

Tổng tỷ lệ > 100 ⇒ 422; xác minh bởi người tạo ⇒ từ chối; người không có quyền PII thấy dạng che; khác pháp nhân ⇒ không thấy; kết thúc hiệu lực giữ lịch sử;
audit đủ trước/sau.

## 6. Câu hỏi nghiệp vụ mở

1. "Chủ sở hữu" trong menu nghĩa là gì: người sử dụng đất của thửa nguồn (trước khi chủ đầu tư nhận chuyển nhượng), hay chủ sở hữu sản phẩm sau bán (đã có ở giao dịch/hợp đồng), hay cả hai?
2. Danh mục vai trò người sử dụng đất / chủ sở hữu tài sản gắn liền đất nào cần theo dõi (theo Luật Đất đai 2024)? Có ghi hộ gia đình với nhiều thành viên không?
3. Căn cứ pháp lý xử lý dữ liệu cá nhân của người không phải khách hàng (bên chuyển nhượng, hộ bị thu hồi)?
