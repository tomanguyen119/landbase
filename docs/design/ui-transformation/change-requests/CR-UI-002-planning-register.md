# CR-UI-002 – Sổ thông tin quy hoạch (quy hoạch / phân khu chức năng) có nguồn, ngày, trạng thái xác minh

| Mục | Nội dung |
|---|---|
| Trạng thái | ĐỀ XUẤT – chưa thực hiện, cần phê duyệt |
| Liên quan | `lgl.LegalDocument`, `lgl.LegalDocumentType.Category = PLANNING`, CR-UI-001 |

## 1. Nhu cầu

Menu chủ sản phẩm có mục **Quy hoạch**. Hiện hệ thống chỉ lưu **văn bản** quy hoạch (quyết định phê duyệt QH 1/2000, 1/500… như một loại giấy tờ
pháp lý nhóm `PLANNING`, có số hiệu, cơ quan ban hành, ngày, hiệu lực, trạng thái DRAFT/VERIFIED/EXPIRED/SUPERSEDED/REVOKED, xác minh bởi người
thứ hai). **Không có** chỉ tiêu quy hoạch có cấu trúc (chức năng sử dụng đất, mật độ xây dựng, tầng cao, hệ số sử dụng đất, chỉ giới, diện tích
lô). UI không được tự diễn giải hoặc bịa các giá trị này (UI_BRIEF).

## 2. Đề xuất

Bảng `lgl.PlanningIndicator` (kind `biz`, RLS tenant + pháp nhân):

| Cột | Ý nghĩa |
|---|---|
| `ProjectId`, `SubdivisionId?`, `ParcelId?` (tham chiếu logic sang `land.Parcel` qua contract) | Phạm vi áp dụng |
| `LegalDocumentId id >lgl.LegalDocument` | **Bắt buộc**: văn bản nguồn (quyết định phê duyệt) |
| `PlanLevel enum(GENERAL,ZONING_1_2000,DETAILED_1_500,TOTAL_LAYOUT,OTHER)` | Cấp quy hoạch |
| `ZoneCode str50?`, `LandUseFunction code` (danh mục tenant) | Ký hiệu ô/lô và chức năng |
| `IndicatorCode code` (danh mục cấu hình: `BUILDING_DENSITY_PCT`, `MAX_FLOORS`, `FAR`, `LOT_AREA_M2`…), `ValueNum decimal?`, `ValueText str500?`, `Unit str20?` | Chỉ tiêu – danh mục do tenant cấu hình, hệ thống không áp quy tắc pháp lý |
| `SourcePage str50?`, `SourceDate date` | Trang/điều khoản trong văn bản, ngày |
| `Status enum(DRAFT,VERIFIED,SUPERSEDED)`, `VerifiedBy ≠ CreatedBy`, `VerifiedAt` | Xác minh hai người |

API: `GET /lgl/planning-indicators?projectId&subdivisionId&parcelId`, `POST` (quyền `lgl.planning.manage`), `POST …/{id}/verify` (`lgl.planning.verify`),
audit. Vùng hình học quy hoạch (ô phố) đi qua CR-UI-001 (`EntityType = PLANNING_ZONE` – mở rộng sau).

## 3. Tác động

Module Legal (schema `lgl`) – 1 bảng mới, 3 quyền mới, 1 danh mục; không sửa bảng cũ. Web: trang Quy hoạch thêm tab "Chỉ tiêu". SQL 2014: bảng thường,
không JSON, không ảnh hưởng. AI: đọc (L1) có trích dẫn văn bản nguồn; không được kết luận "được phép xây".

## 4. Rủi ro

Nhập sai chỉ tiêu ⇒ quyết định đầu tư sai: bắt buộc văn bản nguồn + xác minh hai người + UI luôn hiện nguồn/ngày/trạng thái; chỉ tiêu DRAFT hiển thị nhãn
"chưa xác minh". Văn bản bị thay thế ⇒ chỉ tiêu theo văn bản cũ tự đánh dấu cần rà soát (không tự xóa).

## 5. Kiểm thử

Tạo thiếu `LegalDocumentId` ⇒ 400; xác minh bởi người tạo ⇒ 409/422; khác pháp nhân ⇒ không thấy; văn bản SUPERSEDED ⇒ cờ rà soát; quyền đọc/ghi tách biệt.

## 6. Câu hỏi nghiệp vụ mở

1. Danh mục chỉ tiêu cần theo dõi (mật độ, tầng cao, HSSDĐ, khoảng lùi, dân số…) và đơn vị? Lấy theo QCVN 01:2021/BXD hay để tenant tự cấu hình?
2. Có cần theo dõi quy hoạch đang lấy ý kiến / điều chỉnh (chưa phê duyệt) không? Nếu có, trạng thái riêng và cảnh báo hiển thị thế nào?
