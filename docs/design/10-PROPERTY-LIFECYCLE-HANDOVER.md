# 10 – Vòng đời sản phẩm đa chiều & Quản lý bàn giao – bảo hành

> Phase 2 – System Design · 16/12/2026 · Phiên bản 0.1. Bổ sung theo **Change Request "Property Inventory Status & Property Handover
> Management"**.
>
> Tài liệu này là nguồn chuẩn cho:
> (1) mô hình trạng thái sản phẩm đa chiều, thay cho trường đơn `prop.Property.SalesStatus` ở bản 02 v0.1;
> (2) module mới **M21 – Bàn giao & Bảo hành**, schema `hdo`. Module này tách khỏi phần "bàn giao" từng dự kiến đặt trong `cs` (M13).
>
> Quy tắc pháp lý, tài chính và kế toán chưa được xác nhận được ghi thành câu hỏi BQ-53…BQ-62 (§15). Tài liệu không tự giả định các
> quy tắc này: mọi ngưỡng đều là mã quy tắc trong Business Rule Registry (ADR-005).

## 0. Phạm vi và cách thực hiện

| Hạng mục trong CR (mục VII) | Thực hiện ở | Ghi chú |
|---|---|---|
| 1–2. Đánh giá Property Inventory và cơ chế trạng thái | §1 | LandBase chưa có mã nguồn hay CSDL (greenfield). Phần đánh giá dựa trên thiết kế 02 v0.1 và các bảng ConBase sẽ port |
| 3. Property Lifecycle State Machine | §2–§5 | |
| 4–6. Bàn giao: nghiệp vụ, CSDL, workflow | §6–§9 | |
| 7. UI/UX | §11 | Bổ sung cho `08-UI-UX-DESIGN-SYSTEM.md` |
| 8. API | §12 | Bổ sung cho `06-API-SPEC.md`; OpenAPI cho `hdo` sinh ở Phase 3 |
| 9. AI Agent | §13 | Agent thứ 13 `HANDOVER`; bổ sung cho `09-AI-PLATFORM-DESIGN.md` |
| 10. Phát triển và kiểm thử | §14 (chiến lược kiểm thử), §16 (lộ trình) | Viết mã bắt đầu từ Phase 3 theo lộ trình đã duyệt. Khung trạng thái đa chiều vào **đợt E1**; module bàn giao vào **đợt E7** (có thể kéo sớm, §16) |

## 1. Đánh giá hiện trạng

### 1.1. Thiết kế 02 v0.1 của LandBase

| Vấn đề | Hệ quả | Xử lý |
|---|---|---|
| `Property.SalesStatus` trộn nhiều khía cạnh: kinh doanh (AVAILABLE…SOLD), bàn giao (HANDED_OVER) và pháp lý (CERTIFIED) | Không biểu diễn được căn "đã ký HĐ + chậm thanh toán + đủ điều kiện bàn giao + đang làm GCN". Một sự kiện bàn giao sẽ ghi đè trạng thái kinh doanh | Tách thành 7 chiều độc lập (§2) |
| `Property.ConstructionStatus` chỉ có 3 giá trị | Không đủ cho các bước nghiệm thu và điều kiện bàn giao kỹ thuật | Mở rộng thành chiều CONSTRUCTION (§2.2) |
| Bảng `PropertyStatusHistory` chỉ có FromStatus/ToStatus | Không biết lần đổi thuộc chiều nào, do nguồn nào | Thêm `DimensionCode`, nguồn, thời điểm nghiệp vụ, phiên bản cấu hình (§7.1) |
| Chưa có cấu hình trạng thái theo loại sản phẩm hay loại dự án | Đất nền phải đi qua các bước "phần móng/phần thô" vô nghĩa | Bảng định nghĩa, chuyển đổi và ràng buộc có phạm vi (§3) |
| Bàn giao chỉ được liệt kê ở mức tên bảng trong `cs` (DATABASE_ANALYSIS §3.1) | Chưa có thiết kế. Nếu để trong CSKH thì phần kỹ thuật (checklist, lỗi, nhà thầu) bị lẫn với ticket | Tạo module riêng `hdo`. `cs` chỉ giữ ticket và kênh khách hàng |

### 1.2. Bảng ConBase liên quan và quyết định tái sử dụng

Nguyên tắc của CR là không tạo bảng trùng. Kết quả rà soát mô hình ConBase (`database/model/conbase.model.mjs`, migrations V002/V010):

| Bảng ConBase | Ý nghĩa ở ConBase | Quyết định cho LandBase |
|---|---|---|
| `acp.Acceptance` / `AcceptanceLine` | Biên bản nghiệm thu thi công (nội bộ, thầu phụ, CĐT) theo khối lượng BOQ | **Tái sử dụng** (port cùng M14). Đây là nguồn sự kiện cho chiều CONSTRUCTION: nghiệm thu được duyệt phát `Construction.AcceptanceApproved` kèm phạm vi (block/tầng/căn). **Không** dùng cho kiểm tra hiện trạng với khách hàng, vì đối tượng và mục đích khác |
| `ops.QualityInspection` / `ops.NonConformance` | QA/QC thi công, phiếu NCR | **Tái sử dụng** cho kiểm tra nội bộ trước bàn giao (`INTERNAL_INSPECTION`). Lỗi phát hiện khi bàn giao với khách là `hdo.Defect`, có liên kết tùy chọn tới NCR gốc |
| `ops.FieldIssue` | Vấn đề hiện trường | Không dùng cho bàn giao. Giữ cho M14 |
| `sub.WarrantyClaim` | Yêu cầu bảo hành **với thầu phụ** theo HĐ thi công | **Tái sử dụng** làm chiều "đòi bảo hành nhà thầu". `hdo.DefectAction` có thể sinh `sub.WarrantyClaim`, nhờ đó chi phí sửa được truy về nhà thầu và giữ lại bảo hành (§8.4) |
| `ops.SitePhoto` (log, GPS) | Ảnh hiện trường | Dùng lại **mẫu thiết kế**. Ảnh bàn giao lưu ở `doc.Document` + `hdo.Photo` (cùng cấu trúc, khác chủ sở hữu) |
| `doc.Document` / `DocumentLink`, `wf.*`, `AuditLog`, `Notification` | Nền tảng | Tái sử dụng nguyên trạng. Thêm loại thực thể `hdo.*` vào whitelist của `DocumentLink` |
| `eqp.*` (tài sản thiết bị thi công) | Tài sản của doanh nghiệp | **Không** dùng cho "tài sản bàn giao" (chìa khóa, thẻ từ, thiết bị trong căn), vì đó là vật phẩm giao cho khách chứ không phải tài sản cố định của CĐT. Tạo `hdo.HandoverAsset` |

Đối chiếu danh sách thực thể định hướng của CR với thiết kế (tên theo quy ước schema: bỏ tiền tố `Property` và dùng số ít):

| CR | LandBase | Ghi chú |
|---|---|---|
| PropertyStatusDefinitions | `prop.PropertyStatusDefinition` (+ `prop.PropertyStatusCode`, `prop.PropertyStatusTransition`, `prop.PropertyStatusConstraint`) | |
| PropertyStatusHistories | `prop.PropertyStatusHistory` (mở rộng bảng đã có ở 02) | Không tạo bảng mới |
| PropertyHandoverPlans / Items | `hdo.HandoverPlan` / `hdo.HandoverItem` | |
| …EligibilityChecks | `hdo.EligibilityCheck` + `hdo.EligibilityCheckResult` | |
| …Appointments | `hdo.AppointmentSlot` + `hdo.Appointment` + `hdo.AppointmentStaff` | Tách khung giờ (sức chứa) khỏi lịch hẹn |
| …Inspections / Checklists / ChecklistItems | `hdo.Inspection` + `hdo.ChecklistTemplate` + `hdo.ChecklistTemplateItem` + `hdo.InspectionResult` | Tách mẫu (cấu hình) khỏi kết quả (dữ liệu) |
| …Defects / DefectActions | `hdo.Defect` / `hdo.DefectAction` | Dùng chung cho lỗi lúc bàn giao và lỗi bảo hành |
| …Minutes | `hdo.HandoverMinutes` (+ `hdo.MinutesTemplate`, `hdo.MinutesVersion`) | |
| …Documents | `hdo.HandoverDocument` | Danh mục tài liệu giao khách; tệp nằm ở `doc.Document` |
| …Assets | `hdo.HandoverAsset` | |
| PropertyWarrantyPolicies / Items / Requests | `hdo.WarrantyPolicy` (+ `WarrantyPolicyLine`) / `hdo.WarrantyItem` / `hdo.WarrantyRequest` | |

## 2. Mô hình trạng thái đa chiều

### 2.1. Các chiều và chủ sở hữu (một chiều – một module ghi)

```mermaid
flowchart LR
  subgraph P[prop.Property – 7 cột trạng thái]
    S[SalesStatus]:::c
    Pm[PaymentStatus]:::c
    C[ConstructionStatus]:::c
    H[HandoverStatus]:::c
    L[LegalStatus]:::c
    O[OccupancyStatus]:::c
    W[WarrantyStatus]:::c
  end
  SAL[M09 Sales / M06 Property] -->|lệnh, đồng bộ| S
  COL[M12 Collection] -->|tính dẫn xuất| Pm
  PRJ[M04 Project + M14 Construction/ConBase] -->|sự kiện| C
  HDO[M21 Handover] -->|lệnh, đồng bộ| H
  LGL[M05 Legal – hồ sơ GCN] -->|sự kiện| L
  HDO -->|lệnh| O
  CS[M13 CustomerService] -->|lệnh| O
  HDO -->|lệnh| W
  classDef c fill:#eef,stroke:#446
```

| Chiều | Cột trên `prop.Property` | Module chủ | Cách thay đổi | Ghi chú |
|---|---|---|---|---|
| `SALES` | `SalesStatus` | M09 (giao dịch), M06 (mở bán, khóa, mở lại) | Lệnh đồng bộ trong cùng DB transaction với `sal.Transaction` (ADR-004) | |
| `PAYMENT` | `PaymentStatus` | M12 | **Dẫn xuất**: tính lại sau mỗi lần phân bổ, đổi trạng thái đợt hoặc hoàn tiền | Không có lệnh tay |
| `CONSTRUCTION` | `ConstructionStatus` | M04/M14 | Sự kiện tiến độ/nghiệm thu, áp hàng loạt theo phạm vi (block, tầng, danh sách căn). Có thể ghi đè từng căn kèm lý do | Riêng `HANDOVER_READY`/`NOT_HANDOVER_READY` lấy từ kết quả kiểm tra kỹ thuật (§8.2) |
| `HANDOVER` | `HandoverStatus` | M21 | Lệnh đồng bộ, phản chiếu `hdo.HandoverItem` đang hoạt động | |
| `LEGAL` | `LegalStatus` | M05 | Sự kiện từ hồ sơ GCN | |
| `OCCUPANCY` | `OccupancyStatus` | M21 (khi bàn giao), M13 (khai thác) | Lệnh | |
| `WARRANTY` | `WarrantyStatus` | M21 | Lệnh khi bàn giao, job khi hết hạn | |

Có thêm các **bộ đếm dẫn xuất** (không phải trạng thái): `OpenDefectCount`, `OpenWarrantyRequestCount`, `OpenComplaintCount`.

**Vì sao nhóm "khai thác sau bàn giao" được tách thành OCCUPANCY + WARRANTY + bộ đếm.** CR liệt kê: chưa đưa vào sử dụng, đã bàn
giao, đang sử dụng, đang cho thuê, đang bảo hành, đang bảo trì, đang xử lý khiếu nại, đã kết thúc bảo hành. Các giá trị này **không
loại trừ nhau**: một căn có thể vừa đang cho thuê, vừa còn hạn bảo hành, vừa có khiếu nại đang mở. Nếu dồn vào một cột thì hệ thống
buộc phải chọn một giá trị và làm mất thông tin, trái với yêu cầu "không cho phép các trạng thái xung đột". Thiết kế vì vậy:
- `OccupancyStatus` (loại trừ nhau): chưa đưa vào sử dụng, đã bàn giao, đang sử dụng, đang cho thuê.
- `WarrantyStatus` (loại trừ nhau): chưa bắt đầu, đang bảo hành, đã kết thúc bảo hành.
- "Đang bảo hành (có yêu cầu đang xử lý)", "đang bảo trì" và "đang xử lý khiếu nại" là **cờ** (bộ đếm > 0), tính từ bản ghi gốc.

Giao diện vẫn hiển thị đủ 8 nhãn của CR ở dạng huy hiệu (§11).

### 2.2. Danh mục mã trạng thái chuẩn (system-defined)

Mã chuẩn do hệ thống định nghĩa, vì logic nghiệp vụ dựa trên mã. Tenant cấu hình **nhãn, màu, bật/tắt và chuyển đổi** theo loại sản
phẩm/loại dự án (§3). Tenant không tự tạo mã chuẩn mới.

**SALES – trạng thái kinh doanh**

| Mã | Nhãn (CR) | Ghi chú |
|---|---|---|
| `NOT_RELEASED` | Chưa mở bán | Khởi tạo |
| `READY_FOR_SALE` | Sẵn sàng mở bán | Có giá trong bảng giá được duyệt, nhưng cổng bán hoặc lệnh mở bán chưa có |
| `AVAILABLE` | Đang mở bán | |
| `LOCKED` | (bổ sung) Khóa quỹ căn | CĐT giữ lại hoặc tạm ngưng bán. CR không liệt kê nhưng là nghiệp vụ thực tế; tenant có thể tắt |
| `HOLD` | Đang giữ chỗ | |
| `BOOKED` | Đang booking | |
| `DEPOSITED` | Đã đặt cọc | Bao gồm giai đoạn soạn HĐ (`sal.Transaction` = `CONTRACT_DRAFTING`) |
| `CONTRACT_SIGNED` | Đã ký hợp đồng | Giữ nguyên sau bàn giao và cấp GCN; các mốc đó thuộc chiều khác |
| `LIQUIDATING` | Đang thanh lý | Từ khi `sal.Cancellation` của một HĐ đã ký chuyển `PENDING_APPROVAL` tới khi `COMPLETED` (bị từ chối/rút → quay lại CONTRACT_SIGNED) |
| `CANCELLED` | Đã hủy giao dịch | Giao dịch đã đóng. Căn **chờ quyết định mở lại** (lệnh `rerelease`, quy tắc `PROP_RERELEASE_POLICY`, BQ-57) |

Ánh xạ từ `sal.Transaction.Status`:

| Transaction.Status | SalesStatus |
|---|---|
| HOLD | HOLD |
| BOOKED | BOOKED |
| DEPOSITED, CONTRACT_DRAFTING | DEPOSITED |
| CONTRACT_SIGNED, HANDED_OVER, CERTIFIED, COMPLETED | CONTRACT_SIGNED |
| (Cancellation sau ký đang xử lý) | LIQUIDATING |
| CANCELLED, TERMINATED | CANCELLED |
| EXPIRED, RELEASED (giữ chỗ hết hạn hoặc bị nhả) | về thẳng AVAILABLE, không qua CANCELLED |
| SWAPPED_OUT | CANCELLED (căn cũ) |

`sal.Transaction.Status` giữ các giá trị `HANDED_OVER/CERTIFIED`, cập nhật qua sự kiện `Handover.Completed` và
`Certificate.Delivered`, để báo cáo theo giao dịch vẫn hoạt động.

**PAYMENT – trạng thái thanh toán** (dẫn xuất, áp cho giao dịch đang hoạt động của căn; khi chưa có giao dịch thì là `NONE`)

| Mã | Nhãn (CR) | Điều kiện dẫn xuất (theo thứ tự ưu tiên, điều kiện đầu tiên đúng thì dùng) |
|---|---|---|
| `REFUNDED` | Đã hoàn tiền | Giao dịch vừa đóng có `Cancellation.RefundAmount > 0` và đã chi đủ |
| `REFUND_PROCESSING` | Đang xử lý hoàn tiền | Cancellation đã duyệt, còn khoản hoàn chưa chi |
| `OVERDUE` | Chậm thanh toán | Có đợt `OVERDUE` (sau số ngày ân hạn của `PROP_PAYMENT_STATUS_POLICY`) |
| `FULLY_PAID` | Đã hoàn thành nghĩa vụ thanh toán | Mọi đợt của lịch hiện hành là PAID/WAIVED, không còn đợt NOT_DUE/DUE |
| `PARTIALLY_PAID` | Đã thanh toán một phần | Có đợt DUE đang `PARTIALLY_PAID` |
| `AWAITING_PAYMENT` | Chờ thanh toán | Có đợt DUE chưa thu đồng nào |
| `ON_TRACK` | Đang thanh toán đúng tiến độ | Đã thu > 0 và không còn khoản đến hạn chưa thanh toán |
| `NONE` | Chưa phát sinh thanh toán | Còn lại |

Định nghĩa trên là **đề xuất**, cần GĐKD/KTT xác nhận (BQ-58). Các ngưỡng (ân hạn, cách đối xử khoản lãi chậm trả) nằm trong
`PROP_PAYMENT_STATUS_POLICY`.

**CONSTRUCTION – thi công & kỹ thuật**

| Mã | Nhãn | Ghi chú |
|---|---|---|
| `NOT_STARTED` | Chưa thi công | |
| `FOUNDATION` | Đang thi công phần móng | Tắt với đất nền |
| `STRUCTURE` | Đang thi công phần thô | Tắt với đất nền |
| `FINISHING` | Đang hoàn thiện | Với đất nền: dùng nhãn "Đang hoàn thiện hạ tầng" |
| `INTERNAL_INSPECTION` | Đang nghiệm thu nội bộ | Từ `ops.QualityInspection` (FINAL) |
| `AWAITING_ACCEPTANCE` | Chờ nghiệm thu | |
| `TECHNICALLY_ACCEPTED` | Đã nghiệm thu kỹ thuật | Từ `acp.Acceptance` (INVESTOR/STAGE) đã APPROVED |
| `HANDOVER_READY` | Đủ điều kiện bàn giao (kỹ thuật) | Kết luận của nhóm điều kiện kỹ thuật (§8.2-C). **Không** đồng nghĩa với đủ điều kiện bàn giao tổng thể |
| `NOT_HANDOVER_READY` | Chưa đủ điều kiện bàn giao (kỹ thuật) | Có điều kiện kỹ thuật "Không đạt"; quay lại `HANDOVER_READY` khi khắc phục xong |

**HANDOVER – bàn giao** (phản chiếu `hdo.HandoverItem` đang hoạt động; máy trạng thái chi tiết ở §8.1)

`NOT_PLANNED` Chưa lập kế hoạch · `PENDING_ELIGIBILITY` Chờ kiểm tra điều kiện · `ELIGIBLE` Đủ điều kiện bàn giao ·
`AWAITING_REGISTRATION` Chờ khách hàng đăng ký · `SCHEDULED` Đã đặt lịch · `NOTIFIED` Đã gửi thông báo · `INSPECTING` Đang kiểm tra
hiện trạng · `MINUTES_DRAFTING` Đang lập biên bản · `HANDED_OVER_WITH_DEFECTS` Bàn giao có tồn tại cần khắc phục · `HANDED_OVER` Đã
bàn giao · `REFUSED` Khách hàng từ chối nhận · `POSTPONED` Hoãn bàn giao · `APPOINTMENT_CANCELLED` Hủy lịch.

Ngoài các mã trên, `HandoverItem` có trạng thái `NOT_ELIGIBLE` ("chưa đủ điều kiện", dùng ở kanban). Trên `Property` giá trị này
hiển thị là `PENDING_ELIGIBILITY` kèm cờ `EligibilityFailed = 1`, nhờ chiều HANDOVER giữ đúng danh sách của CR.

**LEGAL – pháp lý (hồ sơ GCN của căn)**

`DOSSIER_INCOMPLETE` Chưa hoàn thiện hồ sơ · `DOSSIER_IN_PROGRESS` Đang hoàn thiện hồ sơ · `DOSSIER_COMPLETE` Đủ hồ sơ theo yêu cầu ·
`CERTIFICATE_PROCESSING` Đang thực hiện thủ tục cấp GCN · `CERTIFICATE_ISSUED` Đã cấp GCN · `CERTIFICATE_DELIVERED` Đã bàn giao GCN.

**OCCUPANCY**: `NOT_IN_USE` Chưa đưa vào sử dụng · `HANDED_OVER` Đã bàn giao (chưa xác nhận sử dụng) · `IN_USE` Đang sử dụng ·
`LEASED` Đang cho thuê.

**WARRANTY**: `NOT_STARTED` · `UNDER_WARRANTY` Đang bảo hành (còn thời hạn) · `WARRANTY_ENDED` Đã kết thúc bảo hành. Một căn có nhiều
hạng mục với thời hạn khác nhau (§8.6). `WARRANTY_ENDED` khi **mọi** `hdo.WarrantyItem` đã hết hạn.

## 3. Cấu hình trạng thái theo loại sản phẩm và loại dự án

### 3.1. Lớp cấu hình

| Lớp | Bảng | Ai sửa | Có phiên bản |
|---|---|---|---|
| Mã chuẩn và chiều | `prop.PropertyStatusDimension`, `prop.PropertyStatusCode` (sys) | Chỉ qua migration | – |
| Hiển thị và bật/tắt | `prop.PropertyStatusDefinition` | Quản trị nghiệp vụ (`prop.status.config.manage`), có duyệt | Có |
| Chuyển đổi được phép | `prop.PropertyStatusTransition` | Như trên. Dòng `IsSystem = 1` không tắt được | Có |
| Ràng buộc liên chiều | `prop.PropertyStatusConstraint` | Như trên. Dòng `IsSystem = 1` không tắt được | Có |

### 3.2. Phân giải phạm vi

Mỗi dòng cấu hình có các cột phạm vi `ScopeProjectType?`, `ScopePropertyCategory?`, `ScopePropertyTypeId?`, `ScopeProjectId?`.
Với một căn, dòng có phạm vi **cụ thể nhất** sẽ thắng. Thứ tự ưu tiên: ProjectId+PropertyTypeId > ProjectId > PropertyTypeId >
PropertyCategory > ProjectType > toàn tenant. Cấu hình đang hiệu lực được nạp vào bộ nhớ đệm theo
`(TenantId, ProjectId, PropertyTypeId)` và bị hủy khi có phiên bản mới được duyệt.

Mẫu cấu hình mặc định cung cấp sẵn (tenant chỉnh lại khi triển khai):

| Loại | Khác biệt so với mặc định |
|---|---|
| Căn hộ (APARTMENT, OFFICETEL, CONDOTEL) | Đầy đủ |
| Nhà phố, biệt thự, shophouse | Đầy đủ; checklist hiện trạng riêng (§8.3) |
| Đất nền (LAND_PLOT) | Tắt `FOUNDATION`, `STRUCTURE`; `FINISHING` hiển thị "Đang hoàn thiện hạ tầng"; tắt `OCCUPANCY.LEASED` (tenant có thể bật lại) |
| Dự án cho thuê/vận hành (COMMERCIAL) | Có thể tắt nhóm GCN nếu không bán |

### 3.3. Vì sao không cho tenant tự định nghĩa mã chuẩn

Ràng buộc liên chiều, báo cáo, AI và kế toán (vd ghi nhận doanh thu khi bàn giao) đều dựa vào ý nghĩa của mã. Nếu cần chi tiết hơn
(vd "Hoãn do khách đi nước ngoài"), tenant dùng **mã lý do** (`ReasonCode`, danh mục cấu hình) gắn với lần chuyển. Không thêm trạng
thái mới. Nếu sau này thực sự cần trạng thái con, có thể bổ sung `SubStatusCode` ánh xạ về mã chuẩn mà không phá cấu trúc.

## 4. Dịch vụ trạng thái – cơ chế đảm bảo nhất quán

### 4.1. Giao diện (prop.Contracts)

```csharp
public interface IPropertyStatusService
{
    // Gọi bên trong DB transaction của module gọi (cùng IUnitOfWork). Ném PROP_STATUS_* nếu vi phạm.
    Task<StatusChangeResult> ChangeAsync(StatusChangeCommand cmd, CancellationToken ct);
    // Kiểm tra trước, không ghi – dùng cho UI/AI giải thích "vì sao không chuyển được".
    Task<StatusChangePreview> PreviewAsync(StatusChangeCommand cmd, CancellationToken ct);
}
public sealed record StatusChangeCommand(
    long PropertyId, StatusDimension Dimension, string ToStatus,
    string SourceModule, string SourceType, long? SourceId,   // vd "hdo","HandoverItem",123
    string? ReasonCode, string? Reason, DateTime? EffectiveAt,  // thời điểm nghiệp vụ (vd ngày bàn giao thực tế)
    ActorRef Actor, Guid CorrelationId, long? ExpectedStatusVersion);
```

### 4.2. Thuật toán `ChangeAsync`

```
1. SELECT … FROM prop.Property WITH (UPDLOCK, ROWLOCK) WHERE Id=@id        -- tuần tự hóa mọi thay đổi của một căn
2. Nếu ExpectedStatusVersion có và ≠ StatusVersion → PROP_STATUS_STALE (409)
3. Nếu chiều thuộc module khác SourceModule → PROP_STATUS_NOT_OWNER (lỗi lập trình; architecture test bắt sớm)
4. cfg = StatusConfigResolver.For(property)                                   -- §3.2
5. Nếu ToStatus bị tắt cho căn này → PROP_STATUS_DISABLED
6. t = cfg.Transition(dim, From, To); nếu không có → PROP_STATUS_TRANSITION_NOT_ALLOWED
7. Kiểm tra t: TriggerKind khớp nguồn (COMMAND/EVENT/DERIVED/JOB); quyền t.PermissionCode (nếu COMMAND);
   RequiresReason ⇒ ReasonCode/Reason bắt buộc; Guards (danh sách mã guard, mỗi guard là hàm đã đăng ký, vd GUARD_SALES_GATE)
8. vector' = trạng thái 7 chiều sau thay đổi; với mỗi ràng buộc c trong cfg.Constraints:
       nếu c vi phạm và c.Severity=BLOCK → PROP_STATUS_CONFLICT {constraintCode, chiều liên quan}
       nếu WARN → ghi cảnh báo vào kết quả
9. UPDATE prop.Property SET <cột chiều>=@to, StatusVersion+=1, <Dim>ChangedAt=@now
10. INSERT prop.PropertyStatusHistory (…đầy đủ nguồn, lý do, EffectiveAt, ConfigVersionId, ConstraintWarningsJson)
11. Outbox: Property.StatusChanged {PropertyId, Dimension, From, To, SourceType, SourceId, EffectiveAt, StatusVersion}
```

- **Không có đường ghi nào khác.** Cột trạng thái trên `prop.Property` bị `DENY UPDATE` với principal runtime thông thường. Chỉ
  thủ tục `prop.usp_ApplyPropertyStatus`, do service gọi, có quyền ghi. Kiểm thử kiến trúc cấm SQL `UPDATE prop.Property SET …Status`
  ngoài service.
- **Hướng phụ thuộc** (tránh vòng): các module phía sau `prop` (sal, ctr, col, hdo, cs) gọi `IPropertyStatusService` đồng bộ. Các
  module phía trước (prj/M14, lgl) **không** gọi `prop`; chúng phát sự kiện (`Construction.ProgressConfirmed`,
  `Construction.AcceptanceApproved`, `Certificate.StatusChanged`), và inbox handler của `prop` áp chuyển đổi với
  `TriggerKind = EVENT`. Handler idempotent theo `EventId`.
- **PAYMENT** do `PaymentStatusProjector` (thuộc M12) tính và gọi `ChangeAsync` với `TriggerKind = DERIVED`, trong cùng
  transaction của phân bổ tiền, đổi trạng thái đợt hoặc hoàn tiền. Nếu kết quả không đổi thì không ghi.
- **Áp hàng loạt** (CONSTRUCTION theo block/tầng): handler chia lô 200 căn/transaction. Căn vi phạm ràng buộc được bỏ qua và ghi vào
  `prop.StatusBulkRunItem` (kết quả từng căn) để người phụ trách xử lý; cả lô không bị hủy.
- **Đối soát**: job hằng đêm `PropertyStatusReconciliationJob` tính lại các chiều dẫn xuất và so chiều phản chiếu (HANDOVER với
  HandoverItem, SALES với Transaction). Chênh lệch được ghi vào `prop.StatusDrift` và cảnh báo. Job **không tự sửa**; sửa bằng lệnh
  có lý do.

### 4.3. Lịch sử và truy vết

Mỗi dòng `PropertyStatusHistory` trả lời được: chiều nào, từ đâu sang đâu, khi nào (thời điểm ghi và thời điểm nghiệp vụ), ai làm
(người hoặc job hoặc tích hợp), vì sao (mã lý do + diễn giải), theo chứng từ nào (`SourceType/SourceId`), dưới cấu hình phiên bản nào.
Báo cáo tồn kho theo thời điểm dùng `rpt.vw_PropertyStatusEvent` (§10).

## 5. Ràng buộc chuyển đổi và ràng buộc liên chiều

### 5.1. Chuyển đổi (mặc định hệ thống – tóm tắt)

| Chiều | Từ → Đến | Kích hoạt | Quyền / Guard |
|---|---|---|---|
| SALES | NOT_RELEASED → READY_FOR_SALE | EVENT `PriceList.Activated` có dòng cho căn | – |
| SALES | READY_FOR_SALE → AVAILABLE | COMMAND "mở bán" (theo lô) | `prop.property.release`; GUARD_SALES_GATE(≥HOLD), GUARD_HAS_ACTIVE_PRICE |
| SALES | AVAILABLE ↔ LOCKED | COMMAND | `prop.property.lock`; RequiresReason |
| SALES | AVAILABLE → HOLD → BOOKED → DEPOSITED → CONTRACT_SIGNED | sal (đồng bộ với Transaction) | Theo 03 (máy trạng thái Transaction) |
| SALES | HOLD/BOOKED → AVAILABLE | sal (hết hạn hoặc nhả) | – |
| SALES | DEPOSITED/BOOKED → CANCELLED | sal (Cancellation COMPLETED) | – |
| SALES | CONTRACT_SIGNED → LIQUIDATING → CANCELLED | sal (Cancellation sau ký: vào `PENDING_APPROVAL` → LIQUIDATING; `COMPLETED` → CANCELLED) | – |
| SALES | LIQUIDATING → CONTRACT_SIGNED | sal (Cancellation REJECTED/rút) | – |
| SALES | CANCELLED → AVAILABLE / LOCKED / NOT_RELEASED | COMMAND `rerelease` | `prop.property.rerelease`; GUARD_RERELEASE_POLICY (BQ-57) |
| CONSTRUCTION | tiến tuần tự NOT_STARTED → … → TECHNICALLY_ACCEPTED | EVENT (M14/ConBase), COMMAND ghi đè | `prop.status.change` + RequiresReason cho ghi đè |
| CONSTRUCTION | TECHNICALLY_ACCEPTED/NOT_HANDOVER_READY → HANDOVER_READY | EVENT `Handover.TechnicalConditionsPassed` | – |
| CONSTRUCTION | HANDOVER_READY → NOT_HANDOVER_READY | EVENT `Handover.TechnicalConditionsFailed` | – |
| HANDOVER | xem §8.1 | hdo | |
| LEGAL | tuần tự; CERTIFICATE_ISSUED → CERTIFICATE_DELIVERED | EVENT từ lgl | GUARD_CERT_DELIVERY (`LGL_CERT_DELIVERY_CONDITIONS`, BQ-60) |
| OCCUPANCY | NOT_IN_USE → HANDED_OVER | hdo (Handover.Completed) | – |
| OCCUPANCY | HANDED_OVER ↔ IN_USE ↔ LEASED | COMMAND (CSKH/BQL) | `cs.occupancy.update` |
| WARRANTY | NOT_STARTED → UNDER_WARRANTY → WARRANTY_ENDED | hdo (kích hoạt khi bàn giao) / JOB hết hạn | – |

Quay lui ngoài danh sách (vd TECHNICALLY_ACCEPTED → STRUCTURE) chỉ thực hiện được bằng **lệnh hiệu chỉnh** `CORRECTION`. Lệnh này cần
quyền `prop.status.correct` (quyền nhạy cảm, step-up), lý do bắt buộc, workflow `PROPERTY_STATUS_CORRECTION`, và được ghi lịch sử với
`ChangeKind = CORRECTION`.

### 5.2. Ràng buộc liên chiều (hệ thống – `IsSystem = 1`, mức BLOCK trừ khi ghi khác)

| Mã | Nếu | Thì | Lý do |
|---|---|---|---|
| `C01` | SALES ∈ {NOT_RELEASED, READY_FOR_SALE, AVAILABLE, LOCKED} | PAYMENT = NONE; HANDOVER = NOT_PLANNED; OCCUPANCY = NOT_IN_USE; WARRANTY = NOT_STARTED | Căn chưa có người mua thì không có thanh toán hay bàn giao. (Mở lại sau hủy: PAYMENT được reset trong cùng lệnh `rerelease`) |
| `C02` | HANDOVER ∉ {NOT_PLANNED} | SALES ∈ {CONTRACT_SIGNED, LIQUIDATING} | Chỉ bàn giao căn đã ký HĐ |
| `C03` | HANDOVER ∈ {ELIGIBLE … HANDED_OVER} (trừ REFUSED/POSTPONED/APPOINTMENT_CANCELLED) | CONSTRUCTION = HANDOVER_READY | Đủ điều kiện tổng thể ⇒ đủ điều kiện kỹ thuật |
| `C04` | HANDOVER ∈ {HANDED_OVER, HANDED_OVER_WITH_DEFECTS} | SALES = CONTRACT_SIGNED | Không bàn giao căn đang thanh lý. Trường hợp thu hồi sau bàn giao xử lý bằng quy trình riêng (BQ-56, §8.7) |
| `C05` | OCCUPANCY ≠ NOT_IN_USE | HANDOVER ∈ {HANDED_OVER, HANDED_OVER_WITH_DEFECTS} | |
| `C06` | WARRANTY ≠ NOT_STARTED | HANDOVER ∈ {HANDED_OVER, HANDED_OVER_WITH_DEFECTS} | |
| `C07` | PAYMENT ≠ NONE | SALES ∉ {NOT_RELEASED, READY_FOR_SALE, LOCKED} | Ngược với C01 |
| `C08` | SALES ∈ {HOLD, BOOKED, DEPOSITED} | `Subdivision.SalesGateLevel` ≥ mức tương ứng | Sales Gate (02 §4). Kiểm tra bằng guard, không phải ràng buộc cột |
| `C09` | LEGAL = CERTIFICATE_DELIVERED | SALES = CONTRACT_SIGNED và các điều kiện trong `LGL_CERT_DELIVERY_CONDITIONS` | BQ-60 |
| `C10` (WARN) | SALES = CANCELLED kéo dài quá N ngày (`PROP_RERELEASE_POLICY.reviewAfterDays`) | – | Nhắc quyết định mở lại |
| `C11` (WARN) | HANDOVER = HANDED_OVER_WITH_DEFECTS và `OpenDefectCount = 0` | – | Gợi ý chuyển HANDED_OVER (xem §8.1) |

Tenant thêm được ràng buộc riêng (vd "biệt thự phải `LEGAL ≥ DOSSIER_COMPLETE` trước khi `ELIGIBLE`"). Ràng buộc tenant được khai báo
cùng dạng `{ifDimension, ifStatuses[], thenDimension, thenAllowed[] | thenForbidden[], severity}` và được kiểm tra **khi duyệt cấu
hình**: hệ thống mô phỏng trên toàn bộ căn hiện có rồi báo số căn sẽ vi phạm trước khi cho kích hoạt.

## 6. Module M21 – Bàn giao & Bảo hành: tổng quan

```mermaid
flowchart LR
  A[Kế hoạch bàn giao<br/>HandoverPlan] --> B[Danh sách căn<br/>HandoverItem]
  B --> C{Kiểm tra điều kiện<br/>4 nhóm A–D}
  C -- Không đạt --> C1[Chưa đủ ĐK<br/>nguyên nhân + người xử lý]
  C1 --> C
  C -- Đạt + xác nhận 4 mắt --> D[Mời đăng ký / Đặt lịch<br/>AppointmentSlot]
  D --> E[Thông báo bàn giao]
  E --> F[Kiểm tra hiện trạng<br/>checklist mobile + ảnh]
  F -- Có lỗi --> G[Defect / Punch list]
  F --> H[Biên bản bàn giao<br/>mẫu động, ký]
  G -.cam kết khắc phục.-> H
  H --> I{Hoàn tất bàn giao<br/>lệnh có thẩm quyền}
  I --> J[Cập nhật Property 7 chiều]
  I --> K[Kích hoạt bảo hành<br/>WarrantyItem]
  I --> L[Chuyển hồ sơ CSKH]
  I --> M[Sự kiện kế toán<br/>doanh thu/giá vốn, phí bảo trì]
  K --> N[Yêu cầu bảo hành → Defect → DefectAction → chi phí]
```

Phụ thuộc (bổ sung vào 01 §4): **M21 `hdo` · đợt E7 (khung) · phụ thuộc Contracts: M04, M06, M08 (đọc khách), M09, M11, M12 (đọc công
nợ qua `ICollectionQuery`), nền tảng doc/wf/notify.** M13 `cs` phụ thuộc M21 (tạo yêu cầu bảo hành từ ticket). M14 chỉ giao tiếp với
M21 qua sự kiện. M17 nhận sự kiện từ M21.

## 7. Thiết kế CSDL

DSL theo 02 §1.1. Bảng `biz` có cột chuẩn, RLS theo tenant và pháp nhân (pháp nhân = pháp nhân CĐT của dự án).

### 7.1. Thay đổi schema `prop`

| Bảng | Loại | Cột | Ràng buộc / ghi chú |
|---|---|---|---|
| `Property` (sửa) | biz | **Bỏ** `SalesStatus` (enum cũ), `ConstructionStatus` (enum cũ). **Thêm** `SalesStatus code='NOT_RELEASED', PaymentStatus code='NONE', ConstructionStatus code='NOT_STARTED', HandoverStatus code='NOT_PLANNED', LegalStatus code='DOSSIER_INCOMPLETE', OccupancyStatus code='NOT_IN_USE', WarrantyStatus code='NOT_STARTED', StatusVersion int=0, SalesStatusAt dt?, PaymentStatusAt dt?, ConstructionStatusAt dt?, HandoverStatusAt dt?, LegalStatusAt dt?, OccupancyStatusAt dt?, WarrantyStatusAt dt?, EligibilityFailed bit=0, OpenDefectCount int=0, OpenWarrantyRequestCount int=0, OpenComplaintCount int=0, ActualHandoverDate date?, HandoverAreaM2 qty?` | Mỗi cột trạng thái có CHECK theo **tập mã chuẩn** của chiều (sinh từ `PropertyStatusCode`). Cột không phải enum cứng nên có thể bật/tắt theo cấu hình. CHECK cho các ràng buộc liên chiều đơn giản và bất biến (C01, C02, C05, C06) ở mức CSDL như lớp phòng thủ thứ hai. Chỉ mục: (TenantId, ProjectId, SubdivisionId, SalesStatus) như cũ + (TenantId, ProjectId, HandoverStatus) + (TenantId, ProjectId, PaymentStatus) |
| `PropertyStatusDimension` | sys | `DimensionCode code, Name name, OwnerModule code, ChangeMode enum(COMMAND,DERIVED,EVENT,MIXED), SortOrder int` | U(DimensionCode). 7 dòng |
| `PropertyStatusCode` | sys | `DimensionCode code, StatusCode code, DefaultLabelVi name, DefaultLabelEn name, IsInitial bit, IsTerminal bit, SemanticGroup code?, SortOrder int` | U(DimensionCode, StatusCode) |
| `PropertyStatusDefinition` | ten | `DimensionCode code, StatusCode code, ScopeProjectType code?, ScopePropertyCategory code?, ScopePropertyTypeId id? >prop.PropertyType, ScopeProjectId id? >prj.Project, IsEnabled bit=1, LabelVi name?, LabelEn name?, ColorToken code?, IconCode code?, SortOrder int?, Description str1000?` + bộ cột phiên bản | U(DimensionCode, StatusCode, phạm vi, VersionNo). Không tắt được mã `IsInitial` |
| `PropertyStatusTransition` | ten | `DimensionCode code, FromStatus code, ToStatus code, TriggerKind enum(COMMAND,EVENT,DERIVED,JOB), PermissionCode code?, GuardsJson json?, RequiresReason bit=0, ReasonCategory code?, WorkflowCode code?, IsSystem bit=0` + phạm vi + bộ cột phiên bản | U(DimensionCode, FromStatus, ToStatus, TriggerKind, phạm vi, VersionNo) |
| `PropertyStatusConstraint` | ten | `ConstraintCode code, IfDimension code, IfStatusesJson json, ThenDimension code, ThenAllowedJson json?, ThenForbiddenJson json?, Severity enum(BLOCK,WARN), MessageVi str500, IsSystem bit=0` + phạm vi + bộ cột phiên bản | CHECK đúng một trong Allowed/Forbidden |
| `PropertyStatusHistory` (sửa) | log | `PropertyId id, DimensionCode code, FromStatus code, ToStatus code, ChangeKind enum(NORMAL,CORRECTION,BULK,RERELEASE)='NORMAL', TriggerKind code, SourceModule code, SourceType code?, SourceId id?, TransactionId id?, ReasonCode code?, Reason str1000?, EffectiveAt dt, ChangedBy id?, ChangedByType enum(USER,SYSTEM,JOB,INTEGRATION), ConfigVersionId id?, ConstraintWarningsJson json?, CorrelationId guid, StatusVersion int` | Append-only. Chỉ mục (PropertyId, DimensionCode, Id) và (TenantId, DimensionCode, ToStatus, EffectiveAt) |
| `StatusBulkRun` / `StatusBulkRunItem` | ten / line | Run: `DimensionCode, ToStatus, ScopeJson json, SourceEventId guid?, Total int, Applied int, Skipped int, Status enum(RUNNING,DONE,FAILED)`; Item: `RunId, PropertyId, Result enum(APPLIED,SKIPPED,FAILED), ErrorCode code?, Detail str1000?` | |
| `StatusDrift` | ten | `PropertyId id, DimensionCode code, StoredStatus code, ExpectedStatus code, DetectedAt dt, ResolvedAt dt?, ResolvedBy id?, Resolution str500?` | |
| `PropertyStatusDaily` | ten | `SnapshotDate date, PropertyId id, ProjectId id, SubdivisionId id, SalesStatus code, PaymentStatus code, ConstructionStatus code, HandoverStatus code, LegalStatus code, OccupancyStatus code, WarrantyStatus code` | U(SnapshotDate, PropertyId). Job chụp cuối ngày – báo cáo tồn kho lịch sử (07) |
| `StatusReason` | ten | `DimensionCode code?, ReasonCode code, LabelVi name, IsActive bit` | Danh mục lý do (hoãn, từ chối, khóa…) |

### 7.2. Schema `hdo` – Bàn giao

| Bảng | Loại | Cột | Ràng buộc / ghi chú |
|---|---|---|---|
| `HandoverTeam` | biz | `ProjectId id? >prj.Project, TeamCode code, TeamName name, LeaderUserId id >core.AppUser, Status enum(ACTIVE,INACTIVE)` | U(LegalEntityId, TeamCode) |
| `HandoverTeamMember` | line | `TeamId id >hdo.HandoverTeam, UserId id >core.AppUser, MemberRole enum(LEAD,STAFF,TECHNICIAN,CS), SkillsJson json?, ValidFrom date, ValidTo date?` | Phục vụ phân bổ theo năng lực |
| `HandoverPlan` | biz | `PlanNo code, ProjectId id >prj.Project, PlanName name, ScopeType enum(PROJECT,SUBDIVISION,BLOCK,FLOOR,UNIT_LIST,PRODUCT_GROUP), ScopeJson json, PlannedStart date, PlannedEnd date, OwnerDepartmentId id?, OwnerUserId id >core.AppUser, TeamId id? >hdo.HandoverTeam, TargetUnits int=0, Status enum(DRAFT,PENDING_APPROVAL,APPROVED,IN_PROGRESS,COMPLETED,CANCELLED)='DRAFT', ApprovedBy id?, ApprovedAt dt?, BaselineVersion int=1, Note str2000?` | U(LegalEntityId, PlanNo). Workflow `HANDOVER_PLAN`. Đổi lịch sau duyệt sẽ tăng `BaselineVersion` và ghi `HandoverPlanChange` |
| `HandoverPlanChange` | log | `PlanId id, BaselineVersion int, ChangeType enum(DATES,SCOPE,TEAM,OTHER), BeforeJson json, AfterJson json, Reason str1000, ChangedBy id` | Phục vụ đo trễ so với kế hoạch gốc |
| `HandoverItem` | biz | `PlanId id >hdo.HandoverPlan, PropertyId id >prop.Property, TransactionId id >sal.Transaction, ContractId id >ctr.Contract, CustomerId id >crm.Customer, AttemptNo smallint=1, PlannedDate date?, AssignedUserId id?, Status enum(PENDING_ELIGIBILITY,NOT_ELIGIBLE,ELIGIBLE,AWAITING_REGISTRATION,SCHEDULED,NOTIFIED,INSPECTING,MINUTES_DRAFTING,HANDED_OVER_WITH_DEFECTS,HANDED_OVER,REFUSED,POSTPONED,APPOINTMENT_CANCELLED,WITHDRAWN)='PENDING_ELIGIBILITY', IsActive bit, LatestEligibilityCheckId id?, ActualHandoverAt dt?, HandedOverByUserId id?, ReceivedByJson json?, MinutesId id?, DelayReasonCode code?, RefusalReasonCode code?, PostponedUntil date?, ClosedAt dt?` | **U(PropertyId) WHERE IsActive = 1 AND IsDeleted = 0** (một lần bàn giao đang hoạt động/căn; nhiều lần qua `AttemptNo`). CHECK `IsActive = CASE WHEN Status IN ('HANDED_OVER','WITHDRAWN') THEN 0 ELSE 1 END`. HANDED_OVER_WITH_DEFECTS vẫn active cho tới khi đóng hết tồn tại. U(PropertyId, AttemptNo) |
| `HandoverItemStatusHistory` | log | `ItemId id, FromStatus, ToStatus, ReasonCode code?, Reason str1000?, ChangedBy id, SourceType code?, SourceId id?` | |
| `EligibilityRequirement` | ten | `RequirementCode code, GroupCode enum(CONTRACT,FINANCIAL,TECHNICAL,DOCUMENT), NameVi name, EvaluationMode enum(AUTO,MANUAL,AUTO_WITH_CONFIRM), AutoCheckCode code?, ScopeProjectType code?, ScopePropertyCategory code?, ScopePropertyTypeId id?, ScopeProjectId id?, IsMandatory bit=1, SortOrder int` + bộ cột phiên bản | Checklist điều kiện cấu hình được (§8.2) |
| `EligibilityCheck` | biz | `ItemId id >hdo.HandoverItem, CheckNo code, RunAt dt, RunByType enum(USER,JOB,AI_PROPOSAL), RequirementSetVersion int, Outcome enum(PASS,FAIL,INCOMPLETE), PreparedBy id?, ConfirmedBy id?, ConfirmedAt dt?, Status enum(DRAFT,CONFIRMED,SUPERSEDED)='DRAFT', SummaryJson json` | CHECK `ConfirmedBy <> PreparedBy` (4 mắt). Chỉ check CONFIRMED với Outcome PASS mới chuyển Item → ELIGIBLE |
| `EligibilityCheckResult` | line | `CheckId id >hdo.EligibilityCheck, RequirementCode code, Result enum(PASS,FAIL,NOT_CHECKED,NOT_APPLICABLE), EvidenceJson json?, EvidenceDocumentId id?, ShortfallAmount money?, Note str1000?, CheckedBy id?, CheckedAt dt?` | U(CheckId, RequirementCode). `EvidenceJson` của nhóm FINANCIAL chứa snapshot số liệu công nợ (đợt, số phải thu, đã thu, quy tắc áp dụng + phiên bản) |
| `AppointmentSlot` | biz | `ProjectId id, SubdivisionId id?, SlotDate date, StartTime time, EndTime time, Location str255?, Capacity smallint, BookedCount smallint=0, Status enum(OPEN,CLOSED,CANCELLED)='OPEN'` | CHECK `BookedCount ≤ Capacity`, `EndTime > StartTime`. U(ProjectId, SubdivisionId, SlotDate, StartTime). Đặt chỗ: `UPDATE … SET BookedCount += 1 WHERE Id=@id AND BookedCount < Capacity AND Status='OPEN'` (0 dòng ⇒ `HDO_SLOT_FULL`) |
| `Appointment` | biz | `AppointmentNo code, ItemId id >hdo.HandoverItem, SlotId id >hdo.AppointmentSlot, BookedVia enum(CUSTOMER_PORTAL,STAFF,AI_PROPOSAL_CONFIRMED), BookedByUserId id?, Status enum(REQUESTED,CONFIRMED,RESCHEDULED,CANCELLED,NO_SHOW,COMPLETED)='REQUESTED', ConfirmedAt dt?, CancelReasonCode code?, RescheduledFromId id? >hdo.Appointment, NotificationStatus enum(NONE,SENT,FAILED)='NONE'` | **U(ItemId) WHERE Status IN ('REQUESTED','CONFIRMED')** (một lịch đang hiệu lực/lần bàn giao; nhiều lịch qua lịch sử). Số lần đổi lịch tối đa theo `HDO_APPOINTMENT_POLICY` |
| `AppointmentStaff` | line | `AppointmentId id >hdo.Appointment, UserId id >core.AppUser, SlotId id >hdo.AppointmentSlot, StaffRole enum(HANDOVER_OFFICER,TECHNICIAN,CS,SECURITY), Status enum(ASSIGNED,RELEASED)` | **U(UserId, SlotId) WHERE Status='ASSIGNED'** → chặn trùng lịch nhân sự trong cùng khung giờ. Với khung giờ chồng một phần (khác độ dài), service kiểm tra giao khoảng thời gian trong cùng transaction có `UPDLOCK` theo (UserId, SlotDate) |
| `StaffAvailability` | ten | `UserId id, Date date, StartTime time?, EndTime time?, Kind enum(OFF,BUSY,AVAILABLE), Note str255?` | Lịch nghỉ/bận, dùng cho phân bổ |
| `ChecklistTemplate` | ten | `TemplateCode code, TemplateName name, Purpose enum(SITE_INSPECTION,PRE_HANDOVER_INTERNAL,WARRANTY_VISIT), PropertyCategory code?, PropertyTypeId id?, ProjectId id?` + bộ cột phiên bản | U(TemplateCode, VersionNo) |
| `ChecklistTemplateItem` | line | `TemplateId id >hdo.ChecklistTemplate, SeqNo smallint, AreaCode code, ItemCode code, ItemName str255, Criteria str2000, ResultType enum(PASS_FAIL,NUMBER,TEXT,PHOTO_ONLY), Unit str20?, MinValue qty?, MaxValue qty?, PhotoRequired enum(NEVER,ON_FAIL,ALWAYS)='ON_FAIL', DefaultDefectCategory code?, DefaultSeverity code?, IsMandatory bit=1` | U(TemplateId, SeqNo) |
| `Inspection` | biz | `InspectionNo code, ItemId id >hdo.HandoverItem, AppointmentId id? >hdo.Appointment, TemplateId id, TemplateVersionNo int, InspectionKind enum(INTERNAL_PRE_HANDOVER,WITH_CUSTOMER,RE_INSPECTION), StartedAt dt?, CompletedAt dt?, InspectorUserId id, CustomerPresent bit=0, Outcome enum(PASS,PASS_WITH_DEFECTS,FAIL)?, AiSummary text?, AiSummaryStatus enum(NONE,DRAFT,ACCEPTED,REJECTED)='NONE', Status enum(DRAFT,IN_PROGRESS,COMPLETED,CANCELLED)='DRAFT', DeviceId str100?, OfflineCaptured bit=0` | Một căn nhiều lần kiểm tra. Kết quả `COMPLETED` không sửa được (chỉ tạo RE_INSPECTION) |
| `InspectionResult` | line | `InspectionId id >hdo.Inspection, TemplateItemId id >hdo.ChecklistTemplateItem, Result enum(PASS,FAIL,NOT_CHECKED,NOT_APPLICABLE), NumericValue qty?, TextValue str1000?, Note str1000?, CheckedBy id, CheckedAt dt, DefectId id? >hdo.Defect` | U(InspectionId, TemplateItemId). CHECK `Result='FAIL' ⇒ Note IS NOT NULL OR DefectId IS NOT NULL` |
| `Photo` | log | `EntityType enum(INSPECTION_RESULT,DEFECT,DEFECT_ACTION,MINUTES,WARRANTY_REQUEST), EntityId id, DocumentId id >doc.Document, Phase enum(BEFORE,AFTER,EVIDENCE), TakenAt dt?, Latitude decimal(9,6)?, Longitude decimal(9,6)?, Caption str500?, Sha256 bin32` | Mẫu từ `ops.SitePhoto`; ảnh gốc bất biến |
| `DefectCategory` | ten | `CategoryCode code, CategoryName name, ParentCode code?, DefaultSeverity enum(MINOR,MAJOR,CRITICAL), DefaultResponsible enum(CONTRACTOR,DEVELOPER_TECH,SUPPLIER,CUSTOMER)?, SlaDays smallint?` | Cây phân loại (Điện, Nước, Hoàn thiện, Cửa, Kết cấu, Thiết bị, Hạ tầng…) |
| `Defect` | biz | `DefectNo code, PropertyId id >prop.Property, ProjectId id, Source enum(INTERNAL_INSPECTION,HANDOVER_INSPECTION,WARRANTY_REQUEST,CS_TICKET,OTHER), InspectionId id?, InspectionResultId id?, WarrantyRequestId id? >hdo.WarrantyRequest, WarrantyItemId id? >hdo.WarrantyItem, NcrId id?, LocationArea code?, LocationDetail str255?, CategoryCode code, Description str2000, Severity enum(MINOR,MAJOR,CRITICAL), AiSuggestedCategory code?, AiSuggestedSeverity code?, AiConfidence pct?, ResponsibleUserId id?, ContractorPartnerId id? >core.Partner, ContractorContractId id?, DueDate date?, BlocksHandover bit=0, Status enum(NEW,ASSIGNED,IN_PROGRESS,AWAITING_VERIFICATION,DONE,FAILED_VERIFICATION,ON_HOLD,CLOSED)='NEW', VerifiedBy id?, VerifiedAt dt?, ClosedAt dt?, CustomerVisible bit=1` | U(LegalEntityId, DefectNo). `ContractorContractId` trỏ HĐ thi công (ctr phía mua/ConBase). CHECK `VerifiedBy` khác người thực hiện action cuối (service). `BlocksHandover = 1` ⇒ điều kiện kỹ thuật FAIL |
| `DefectAction` | line | `DefectId id >hdo.Defect, SeqNo smallint, ActionType enum(ASSIGN,START,FIX,VERIFY_PASS,VERIFY_FAIL,HOLD,RESUME,REASSIGN,CLOSE,COMMENT), PerformedBy id?, PerformedByPartnerId id?, PerformedAt dt, Note str2000?, LaborHours qty?, CostAmount money=0, CostBearer enum(NONE,CONTRACTOR,DEVELOPER,SUPPLIER,CUSTOMER,INSURANCE)='NONE', SubWarrantyClaimId id?, ApCostRef str100?` | U(DefectId, SeqNo). Một lỗi nhiều lần xử lý. `CostAmount > 0 ⇒ CostBearer <> 'NONE'`. Chi phí thực tế xác nhận ⇒ sự kiện `Repair.CostConfirmed` (§9) |
| `MinutesTemplate` | ten | `TemplateCode code, PropertyCategory code?, ProjectId id?, DocumentId id >doc.Document, MergeFieldsJson json` + bộ cột phiên bản | Pháp chế duyệt (workflow `HANDOVER_MINUTES_TEMPLATE`) |
| `HandoverMinutes` | biz | `MinutesNo code, ItemId id >hdo.HandoverItem, InspectionId id? >hdo.Inspection, TemplateId id, TemplateVersionNo int, DataSnapshotJson json, HandoverAreaM2 qty?, AreaVariancePct pct?, ElectricMeterReading qty?, WaterMeterReading qty?, GasMeterReading qty?, KeysCount smallint?, AccessCardsCount smallint?, OutstandingDefectIdsJson json?, RemediationCommitment str4000?, CustomerOpinion str4000?, DeveloperOpinion str4000?, HandoverDate date?, DeveloperSignerUserId id?, CurrentVersionNo int=1, GeneratedDocumentId id?, SignedDocumentId id?, SignatureMethod enum(WET_SCANNED,E_SIGNATURE,DIGITAL_SIGNATURE)?, CustomerSignedAt dt?, DeveloperSignedAt dt?, Status enum(DRAFT,PENDING_REVIEW,READY_TO_SIGN,PARTIALLY_SIGNED,SIGNED,VOIDED)='DRAFT', VoidReason str1000?` | U(LegalEntityId, MinutesNo). Tối đa một biên bản chưa VOIDED/item (unique lọc). `DeveloperSignerUserId` phải có `core.SigningAuthority` (DocumentScope `HANDOVER_MINUTES` – thêm vào enum 02 §2). SIGNED bất biến; sửa = VOIDED + biên bản mới |
| `MinutesVersion` | line | `MinutesId id >hdo.HandoverMinutes, VersionNo int, DocumentId id, ContentSha256 bin32, ChangeNote str1000?` | Quản lý phiên bản PDF |
| `SignatureEvidence` | log | `MinutesId id, PartyRole enum(CUSTOMER,CO_BUYER,AUTHORIZED_PERSON,DEVELOPER_REP), SignerName name, SignerCustomerId id?, SignerUserId id?, Method code, ProviderRef str200?, SignedAt dt, IpAddress str45?, DeviceInfo str255?, SignatureImageDocumentId id?, CertificateSerial str100?` | Bằng chứng ký từng bên |
| `HandoverDocument` | line | `ItemId id >hdo.HandoverItem, DocTypeCode code, DocTypeName str255, DocumentId id? >doc.Document, Required bit=1, DeliveredAt dt?, DeliveryMethod enum(PAPER,PORTAL,EMAIL)?` | Danh mục tài liệu giao khách: hướng dẫn sử dụng, hồ sơ bảo hành, bản vẽ hoàn công… (nhóm D ở §8.2) |
| `HandoverAsset` | line | `ItemId id >hdo.HandoverItem, AssetType enum(KEY,ACCESS_CARD,REMOTE,APPLIANCE,FIXTURE,METER,OTHER), AssetName str255, Brand str100?, Model str100?, SerialNo str100?, Quantity qty=1, ConditionNote str500?, WarrantyItemId id?` | Thiết bị kèm số serial ⇒ sinh `WarrantyItem` riêng |

### 7.3. Schema `hdo` – Bảo hành

| Bảng | Loại | Cột | Ràng buộc / ghi chú |
|---|---|---|---|
| `WarrantyPolicy` | biz | `PolicyCode code, PolicyName name, ProjectId id?, PropertyCategory code?, PropertyTypeId id?, LegalReference str500?, StartBasis enum(HANDOVER_DATE,MINUTES_SIGNED_DATE,ACCEPTANCE_DATE,CUSTOM)` + bộ cột phiên bản | Workflow `WARRANTY_POLICY`. Thời hạn tối thiểu theo pháp luật là quy tắc `HDO_WARRANTY_TERMS` (BQ-55); chính sách không được thấp hơn (kiểm tra khi duyệt) |
| `WarrantyPolicyLine` | line | `PolicyId id >hdo.WarrantyPolicy, ComponentCode code, ComponentName str255, DurationMonths smallint, ContractorBackToBack bit=1, Exclusions str2000?` | U(PolicyId, ComponentCode). Vd kết cấu, chống thấm, thiết bị, hoàn thiện |
| `WarrantyItem` | biz | `PropertyId id >prop.Property, ItemId id >hdo.HandoverItem, PolicyId id, PolicyVersionNo int, ComponentCode code, HandoverAssetId id?, StartDate date, EndDate date, ContractorPartnerId id?, ContractorContractId id?, Status enum(ACTIVE,EXPIRED,VOIDED)='ACTIVE'` | U(PropertyId, ComponentCode, HandoverAssetId, StartDate). Bảo hành **theo hạng mục**. Job hằng ngày chuyển EXPIRED và tính lại `WarrantyStatus` |
| `WarrantyRequest` | biz | `RequestNo code, PropertyId id >prop.Property, CustomerId id >crm.Customer, CsTicketId id?, Channel enum(PORTAL,HOTLINE,ZALO,EMAIL,WALK_IN,STAFF), ReportedAt dt, Description str4000, PreferredVisitJson json?, CoverageResult enum(COVERED,PARTIALLY_COVERED,NOT_COVERED,PENDING)='PENDING', CoverageNote str1000?, Status enum(NEW,TRIAGED,SCHEDULED,IN_PROGRESS,AWAITING_CUSTOMER_CONFIRMATION,RESOLVED,REJECTED,CLOSED)='NEW', SlaDueAt dt?, CustomerRating smallint?, CustomerFeedback str2000?, ClosedAt dt?` | U(LegalEntityId, RequestNo). CHECK `CustomerRating BETWEEN 1 AND 5`. Một yêu cầu có 1..n `Defect` (Source = WARRANTY_REQUEST). Phạm vi bảo hành xét theo `WarrantyItem` hiệu lực tại `ReportedAt` |
| `WarrantyVisit` | line | `RequestId id >hdo.WarrantyRequest, VisitAt dt, TechnicianUserId id?, ContractorPartnerId id?, Outcome str2000?, InspectionId id?` | |

### 7.4. Bổ sung schema khác

| Schema | Thay đổi |
|---|---|
| `core.SigningAuthority.DocumentScope` | Thêm `HANDOVER_MINUTES` |
| `sal.Transaction` | Không đổi cấu trúc. Trạng thái HANDED_OVER/CERTIFIED cập nhật qua sự kiện |
| `lgl` | `lgl.CertificateCase` (đợt E7: `PropertyId, TransactionId, Status enum(DOSSIER_INCOMPLETE,DOSSIER_IN_PROGRESS,DOSSIER_COMPLETE,SUBMITTED,CERTIFICATE_ISSUED,DELIVERED,…)`, hồ sơ, ngày nộp/nhận/giao) – nguồn của chiều LEGAL. Chi tiết thiết kế cùng E7 |
| `cs` | `cs.Ticket.Category` có `WARRANTY`, `COMPLAINT`, `MAINTENANCE`; ticket WARRANTY tạo `hdo.WarrantyRequest` qua `IWarrantyApi` (cs → hdo). `OpenComplaintCount` do `cs` cập nhật qua lệnh bộ đếm của `prop` |
| `core.BusinessRuleDefinition` | Mã quy tắc mới ở §8.8 |

### 7.5. ERD

```mermaid
erDiagram
  Property ||--o{ PropertyStatusHistory : ""
  PropertyStatusCode ||--o{ PropertyStatusDefinition : ""
  Property ||--o{ HandoverItem : "≤1 IsActive"
  HandoverPlan ||--o{ HandoverItem : ""
  HandoverItem ||--o{ EligibilityCheck : ""
  EligibilityCheck ||--o{ EligibilityCheckResult : ""
  EligibilityRequirement ||--o{ EligibilityCheckResult : ""
  AppointmentSlot ||--o{ Appointment : ""
  HandoverItem ||--o{ Appointment : "nhiều lịch"
  Appointment ||--o{ AppointmentStaff : ""
  HandoverItem ||--o{ Inspection : "nhiều lần"
  ChecklistTemplate ||--o{ ChecklistTemplateItem : ""
  Inspection ||--o{ InspectionResult : ""
  InspectionResult |o--o| Defect : ""
  Property ||--o{ Defect : "nhiều lỗi"
  Defect ||--o{ DefectAction : "nhiều lần xử lý"
  HandoverItem ||--o| HandoverMinutes : "≤1 hiệu lực"
  HandoverMinutes ||--o{ MinutesVersion : ""
  HandoverMinutes ||--o{ SignatureEvidence : ""
  HandoverItem ||--o{ HandoverDocument : ""
  HandoverItem ||--o{ HandoverAsset : ""
  WarrantyPolicy ||--o{ WarrantyPolicyLine : ""
  Property ||--o{ WarrantyItem : "nhiều hạng mục"
  WarrantyRequest ||--o{ Defect : ""
  Property ||--o{ WarrantyRequest : ""
```

## 8. Quy trình nghiệp vụ bàn giao

### 8.1. Máy trạng thái `HandoverItem` (và chiều HANDOVER của Property)

```mermaid
stateDiagram-v2
  [*] --> PENDING_ELIGIBILITY : thêm vào kế hoạch
  PENDING_ELIGIBILITY --> NOT_ELIGIBLE : check CONFIRMED, FAIL
  NOT_ELIGIBLE --> PENDING_ELIGIBILITY : chạy lại kiểm tra
  PENDING_ELIGIBILITY --> ELIGIBLE : check CONFIRMED, PASS (4 mắt)
  ELIGIBLE --> AWAITING_REGISTRATION : gửi mời đăng ký lịch
  ELIGIBLE --> SCHEDULED : nhân viên đặt lịch thay khách
  AWAITING_REGISTRATION --> SCHEDULED : khách/nhân viên chốt lịch
  SCHEDULED --> NOTIFIED : gửi thông báo bàn giao chính thức (có bằng chứng gửi)
  NOTIFIED --> INSPECTING : bắt đầu kiểm tra hiện trạng
  SCHEDULED --> INSPECTING : (nếu HDO_APPOINTMENT_POLICY.noticeRequired = false)
  INSPECTING --> MINUTES_DRAFTING : hoàn tất kiểm tra
  MINUTES_DRAFTING --> HANDED_OVER : lệnh hoàn tất (biên bản SIGNED, không tồn tại)
  MINUTES_DRAFTING --> HANDED_OVER_WITH_DEFECTS : lệnh hoàn tất (SIGNED, có tồn tại được chấp nhận)
  HANDED_OVER_WITH_DEFECTS --> HANDED_OVER : mọi lỗi trong biên bản CLOSED
  INSPECTING --> REFUSED : khách từ chối nhận (lý do)
  MINUTES_DRAFTING --> REFUSED
  REFUSED --> PENDING_ELIGIBILITY : khắc phục → kiểm tra lại
  SCHEDULED --> APPOINTMENT_CANCELLED
  NOTIFIED --> APPOINTMENT_CANCELLED
  APPOINTMENT_CANCELLED --> AWAITING_REGISTRATION
  ELIGIBLE --> POSTPONED
  SCHEDULED --> POSTPONED
  NOTIFIED --> POSTPONED
  POSTPONED --> PENDING_ELIGIBILITY : hết hoãn → kiểm tra lại điều kiện
  HANDED_OVER --> [*]
```

| Chuyển | Quyền | Guard / điều kiện | Tác động |
|---|---|---|---|
| → ELIGIBLE | `hdo.eligibility.confirm` | Check mới nhất CONFIRMED, PASS, không quá `HDO_ELIGIBILITY_REQUIREMENTS.validDays` ngày | Property.HANDOVER = ELIGIBLE (C03 yêu cầu CONSTRUCTION = HANDOVER_READY) |
| → SCHEDULED | `hdo.appointment.manage` hoặc khách (cổng) | Slot còn chỗ; nhân sự không trùng; không quá số lần đổi lịch | Gửi xác nhận lịch |
| → NOTIFIED | `hdo.appointment.manage` | Mẫu thông báo đã duyệt; gửi qua kênh có bằng chứng | Ghi `Notification` + mốc thời gian dùng cho thời hạn theo HĐ (BQ-56) |
| → HANDED_OVER(_WITH_DEFECTS) | `hdo.handover.complete` | **Đồng thời**: biên bản `SIGNED` (đủ chữ ký khách + đại diện CĐT có thẩm quyền); check điều kiện CONFIRMED còn hiệu lực; tái kiểm tra nhóm FINANCIAL tại thời điểm hoàn tất (công nợ có thể đổi); không lỗi `BlocksHandover` mở | §8.5 |
| → REFUSED / POSTPONED / APPOINTMENT_CANCELLED | `hdo.appointment.manage` | Mã lý do bắt buộc | Giải phóng slot và nhân sự |
| HANDED_OVER_WITH_DEFECTS → HANDED_OVER | hệ thống | Mọi lỗi trong `OutstandingDefectIdsJson` CLOSED | Không đổi ngày bàn giao thực tế |

**Nguyên tắc CR §II.8: không tự đánh dấu đã bàn giao.** Tạo biên bản, gửi thông báo, hoặc khách ký một mình đều **không** chuyển trạng
thái. Chỉ lệnh `CompleteHandover` của người có quyền, khi đủ các điều kiện trên, mới chuyển. Trường hợp "coi như đã bàn giao" khi khách
không đến nhận theo điều khoản HĐ (nếu có) là một **lệnh riêng** `DeemHandedOver`. Lệnh này đi qua workflow `DEEMED_HANDOVER` có pháp
chế duyệt, theo quy tắc `HDO_DEEMED_HANDOVER` (BQ-56). Mặc định của lệnh này là **tắt**.

### 8.2. Kiểm tra điều kiện bàn giao (checklist cấu hình được)

Danh mục `hdo.EligibilityRequirement` mặc định (tenant sửa và bổ sung theo loại sản phẩm, dự án, quy trình):

| Nhóm | Mã | Cách đánh giá | Nguồn dữ liệu tự động |
|---|---|---|---|
| A. Hợp đồng | `CTR_VALID` | AUTO | `ctr.Contract.Status = SIGNED`, không phải bản bị thay thế |
| | `CUSTOMER_INFO` | AUTO | Bên mua hiện hành (`TransactionParty`) có định danh đã xác minh và liên hệ |
| | `NO_HOLD_REQUEST` | AUTO | Không có `sal.Cancellation`/`ContractTransfer` đang xử lý, không có cờ tạm dừng giao dịch |
| | `NO_OPEN_DISPUTE` | AUTO_WITH_CONFIRM | Không có `cs.Ticket` loại DISPUTE đang mở; người xác nhận đánh dấu cho tranh chấp ngoài hệ thống |
| B. Tài chính | `FIN_DUE_PAID` | AUTO | Các đợt **đến hạn tính tới ngày bàn giao dự kiến** đã thanh toán theo `HDO_FINANCIAL_CONDITIONS` |
| | `FIN_REQUIRED_INSTALLMENTS` | AUTO | Các đợt được HĐ/quy tắc gắn điều kiện bàn giao (vd đợt "nhận bàn giao", phí bảo trì nếu quy định thu trước bàn giao) |
| | `FIN_OTHER_OBLIGATIONS` | AUTO_WITH_CONFIRM | Lãi chậm trả đã lập thành khoản phải thu, phí khác theo HĐ |
| | `FIN_SHORTFALL` | AUTO | Tính **số tiền còn thiếu** để đủ điều kiện, theo đợt (lưu `ShortfallAmount`, dùng cho thông báo khách) |
| C. Kỹ thuật | `TECH_CONSTRUCTION_DONE` | AUTO | `ConstructionStatus ≥ TECHNICALLY_ACCEPTED` |
| | `TECH_ACCEPTANCE` | AUTO | `acp.Acceptance` (INVESTOR/FINAL) phủ căn/block đã APPROVED |
| | `TECH_INTERNAL_QC` | AUTO | `Inspection` INTERNAL_PRE_HANDOVER COMPLETED, không còn lỗi `BlocksHandover` |
| | `TECH_EQUIPMENT`, `TECH_ELECTRICAL`, `TECH_WATER`, `TECH_FIRE` (khi áp dụng), `TECH_CLEANING`, `TECH_FINISHING` | MANUAL | Kết quả tương ứng trong checklist nội bộ (ánh xạ ItemCode → RequirementCode) |
| D. Hồ sơ | `DOC_ACCEPTANCE`, `DOC_TECHNICAL`, `DOC_OPERATION`, `DOC_WARRANTY`, `DOC_USER_MANUAL` | AUTO_WITH_CONFIRM | `HandoverDocument` Required có `DocumentId`; người xác nhận nội dung |

Kết quả mỗi dòng: `PASS` Đạt / `FAIL` Không đạt / `NOT_CHECKED` Chưa kiểm tra / `NOT_APPLICABLE` Không áp dụng. Outcome = PASS khi
mọi yêu cầu `IsMandatory` là PASS hoặc NOT_APPLICABLE (NOT_APPLICABLE bắt buộc ghi chú). Kết quả nhóm C quyết định chiều
CONSTRUCTION (`HANDOVER_READY`/`NOT_HANDOVER_READY`) qua sự kiện `Handover.TechnicalConditions*`.

**Điều kiện tài chính không mặc định 100%.** `HDO_FINANCIAL_CONDITIONS` có dạng
`{ basis:"CONTRACT_SCHEDULE", requireDueInstallmentsPaid:true, asOf:"PLANNED_HANDOVER_DATE", requiredComponents:["…"], toleranceAmount:0,
lateInterestMustBeSettled:bool, allowConditionalHandoverWithApproval:bool }`. Giá trị do người có thẩm quyền nhập theo HĐ và quy định
áp dụng (BQ-53). Thiếu quy tắc thì yêu cầu tài chính trả `RULE_NOT_CONFIGURED`, check có Outcome `INCOMPLETE`, và **không** có giá trị
mặc định. Số liệu công nợ được chụp nhanh (snapshot) vào `EvidenceJson` cùng phiên bản quy tắc. Đây là bằng chứng khi khách khiếu nại.

Job `EligibilityScanJob` (hằng đêm, và khi có sự kiện `Installment.Paid`, `Defect.Closed`, `Construction.AcceptanceApproved`) chạy lại
kiểm tra **tự động** cho các item PENDING_ELIGIBILITY/NOT_ELIGIBLE và tạo check DRAFT. Kết quả vẫn phải được người xác nhận.

### 8.3. Lịch hẹn

- **Khung giờ:** Ban bàn giao tạo slot theo ngày/giờ/địa điểm với `Capacity` (số căn tối đa/khung). Có thể sinh hàng loạt theo mẫu tuần.
- **Khách đăng ký** trên cổng khách hàng: chỉ thấy slot của dự án/phân khu của căn mình, chỉ khi item ở ELIGIBLE hoặc
  AWAITING_REGISTRATION, và trong khoảng `HDO_APPOINTMENT_POLICY.minLeadDays`…`maxLeadDays`.
- **Nhân viên đặt thay khách:** cùng API, ghi `BookedVia = STAFF`.
- **Chống quá tải:** dùng UPDATE có điều kiện trên `BookedCount` (§7.2), không đọc rồi mới ghi.
- **Chống trùng nhân sự:** unique `(UserId, SlotId)` + kiểm tra giao khoảng thời gian, kết hợp `StaffAvailability`.
- **Đổi/hủy:** giải phóng slot cũ và đặt slot mới trong **một** transaction. Đổi lịch tạo `Appointment` mới với `RescheduledFromId`.
- **Thông báo tự động** qua `notify`: xác nhận đặt, nhắc trước T-3/T-1 (cấu hình), đổi lịch, hủy. Kênh theo BQ-41; nội dung theo mẫu đã duyệt.

### 8.4. Kiểm tra hiện trạng và Defect / Punch list

Mẫu checklist mặc định (nạp sẵn, tenant sửa):

| Loại | Khu vực / hạng mục |
|---|---|
| Căn hộ | Cửa chính; cửa phòng; khóa cửa; sàn; tường; trần; sơn; hệ thống điện; công tắc; ổ cắm; đèn; điều hòa (nếu có); thiết bị vệ sinh; hệ thống nước; ban công; cửa kính; thiết bị bếp; thiết bị bàn giao khác |
| Nhà phố / biệt thự / shophouse | Kết cấu; mái; mặt tiền; cửa; sàn; tường; hệ thống điện; hệ thống nước; sân vườn; hàng rào; thiết bị; hạ tầng kết nối |
| Đất nền | Ranh giới lô; diện tích (đo thực tế, có ngưỡng sai lệch `HDO_AREA_VARIANCE` – BQ-59); mốc giới; vị trí; hạ tầng giao thông; thoát nước; hạ tầng điện; hạ tầng kỹ thuật; hồ sơ liên quan |

Mỗi mục ghi: tiêu chí, kết quả, ghi chú, ảnh (chụp trực tiếp trên mobile; ảnh **bắt buộc khi FAIL** theo `PhotoRequired`), người kiểm
tra, thời gian kiểm tra (do server ghi, không lấy từ thiết bị). Ứng dụng mobile cho phép **ghi kết quả khi mất mạng** cho riêng
`Inspection`, `InspectionResult` và `Photo` (hàng đợi cục bộ, đồng bộ idempotent theo `ClientRecordId`). Không cho phép thao tác tiền,
biên bản hay hoàn tất khi offline.

**Defect.** Một mục FAIL tạo Defect (hoặc gắn vào Defect đã có cùng vị trí). Defect cũng được tạo từ yêu cầu bảo hành, ticket CSKH, hoặc
kiểm tra nội bộ.

| Trạng thái Defect | Nhãn | Chuyển tiếp |
|---|---|---|
| NEW | Mới ghi nhận | → ASSIGNED |
| ASSIGNED | Đã phân công | → IN_PROGRESS, ON_HOLD |
| IN_PROGRESS | Đang xử lý | → AWAITING_VERIFICATION (bắt buộc ảnh "sau"), ON_HOLD |
| AWAITING_VERIFICATION | Chờ nghiệm thu | → DONE (VERIFY_PASS) / FAILED_VERIFICATION (VERIFY_FAIL) |
| FAILED_VERIFICATION | Không đạt | → IN_PROGRESS (lần xử lý mới) |
| ON_HOLD | Tạm hoãn | → ASSIGNED/IN_PROGRESS |
| DONE | Đã hoàn thành | → CLOSED (khi khách xác nhận hoặc hết thời hạn phản hồi theo cấu hình) |
| CLOSED | Đã đóng | kết thúc |

- **SoD:** người nghiệm thu lại (`VerifiedBy`) ≠ người thực hiện action FIX cuối cùng. Nhà thầu (user VENDOR) chỉ thấy lỗi giao cho
  `PartnerId` của mình. Nhà thầu được ghi START/FIX nhưng không được VERIFY.
- **Hạn xử lý** = `DueDate` (mặc định từ `DefectCategory.SlaDays`). Job cảnh báo quá hạn.
- **Chi phí:** mỗi `DefectAction` có `CostAmount` và `CostBearer`. Nếu `CostBearer = CONTRACTOR` thì tạo hoặc gắn `sub.WarrantyClaim`
  theo HĐ thi công (`ContractorContractId`); chi phí được trừ vào tiền giữ lại bảo hành hoặc thu hồi theo quy trình M14/M15. Nếu là
  `DEVELOPER` thì phát sự kiện `Repair.CostConfirmed` sang kế toán (BQ-61). Mọi chi phí đều mang chiều **dự án – sản phẩm – nhà thầu –
  lỗi – hạng mục bảo hành**, nên truy xuất được.

### 8.5. Biên bản và hoàn tất bàn giao

```mermaid
sequenceDiagram
  autonumber
  actor S as Cán bộ bàn giao
  actor K as Khách hàng
  actor R as Đại diện CĐT (có thẩm quyền ký)
  participant H as HandoverService (hdo)
  participant D as doc + e-sign
  participant P as PropertyStatusService (prop)
  participant O as Outbox
  S->>H: Lập biên bản từ mẫu (snapshot dữ liệu HĐ, căn, chỉ số, tài sản, tồn tại)
  H->>D: Sinh PDF v1 (MinutesVersion) – READY_TO_SIGN
  K->>D: Ký (tay quét / điện tử / số) → SignatureEvidence
  R->>D: Ký → SignatureEvidence (kiểm tra SigningAuthority)
  D-->>H: SIGNED (đủ chữ ký bắt buộc)
  S->>H: CompleteHandover(itemId, actualHandoverAt, receivedBy)
  H->>H: Kiểm tra lại: biên bản SIGNED · check điều kiện còn hiệu lực · FINANCIAL tại thời điểm này · không lỗi BlocksHandover
  H->>P: HANDOVER → HANDED_OVER / _WITH_DEFECTS (EffectiveAt = actualHandoverAt)
  H->>P: OCCUPANCY → HANDED_OVER · WARRANTY → UNDER_WARRANTY
  H->>H: Tạo WarrantyItem theo WarrantyPolicy hiệu lực · khóa biên bản, tài sản, chỉ số
  H->>O: Handover.Completed, Warranty.Activated (cùng DB transaction)
  O-->>sal: Transaction.Status → HANDED_OVER
  O-->>cs: Mở hồ sơ khách hàng sau bàn giao, ticket chào mừng
  O-->>gl: (E5) ghi nhận doanh thu/giá vốn theo quy tắc kế toán – BQ-26/27/54
  O-->>col: kích hoạt đợt thanh toán TriggerType ON_HANDOVER, phí bảo trì
  O-->>crm: Activity "Đã nhận bàn giao", cập nhật vòng đời khách
  O-->>rpt/ai: cập nhật chỉ số bàn giao
```

Khóa thông tin sau khi hoàn tất: biên bản, ảnh, chỉ số, tài sản và ngày bàn giao thực tế trở thành bất biến. Sửa sai bắt buộc qua
`HANDOVER_CORRECTION` (VOID biên bản + biên bản mới + duyệt; ngày bàn giao đổi thì phát `Handover.Corrected` để kế toán xử lý).

**Diện tích thực tế:** nếu `AreaVariancePct` vượt ngưỡng trong `HDO_AREA_VARIANCE`, hệ thống tạo đề nghị điều chỉnh giá trị HĐ (phụ lục
`ctr` + lịch thanh toán phiên bản mới). Bàn giao không tự điều chỉnh giá (Phase 1 §7 tình huống 5, BQ-59).

### 8.6. Bảo hành sau bàn giao

- Khi hoàn tất, hệ thống sinh `WarrantyItem` cho từng hạng mục của `WarrantyPolicy` hiệu lực, cộng thêm thiết bị có serial
  (`HandoverAsset`). Ngày bắt đầu lấy theo `StartBasis`, ngày kết thúc = ngày bắt đầu + `DurationMonths`.
- **Tiếp nhận:** khách (cổng, hotline, Zalo) → `cs.Ticket` WARRANTY → `hdo.WarrantyRequest`. Hệ thống xét phạm vi bảo hành tự động theo
  hạng mục và ngày; kết quả "Không thuộc bảo hành" phải do người xác nhận.
- **Phân loại lỗi** (AI gợi ý từ ảnh và mô tả, người xác nhận) → phân công kỹ thuật hoặc nhà thầu (theo `WarrantyItem.ContractorPartnerId`
  nếu bảo hành back-to-back) → theo dõi xử lý (Defect/DefectAction) → khách xác nhận hoàn thành → đánh giá 1–5 sao → đóng.
- SLA theo loại lỗi; vi phạm SLA thì escalation qua `notify`/`wf`.
- **Báo cáo bảo hành:** số yêu cầu, tỷ lệ trong SLA, thời gian xử lý, chi phí theo bên chịu, lỗi lặp lại theo hạng mục/nhà thầu.

### 8.7. Tình huống ngoại lệ

| Tình huống | Xử lý |
|---|---|
| Khách từ chối nhận (lý do chất lượng) | REFUSED + Defect từ lý do → khắc phục → kiểm tra lại → AttemptNo giữ nguyên, lịch mới |
| Khách không đến sau thông báo | NO_SHOW cho lịch; sau N lần hoặc quá hạn theo HĐ → đề xuất `DeemHandedOver` (chỉ khi quy tắc bật, có duyệt pháp chế) |
| Đồng sở hữu / người được ủy quyền nhận | `ReceivedByJson` + `SignatureEvidence` theo `TransactionParty` hiện hành; giấy ủy quyền là `HandoverDocument` bắt buộc |
| HĐ chuyển nhượng giữa chừng | Item bị khóa (`NO_HOLD_REQUEST` FAIL) cho tới khi `ContractTransfer` COMPLETED; bên nhận mới thay thế khách |
| Công nợ thay đổi sau khi đủ điều kiện | Tái kiểm tra FINANCIAL khi hoàn tất; nếu FAIL thì chặn và báo số tiền còn thiếu |
| Lỗi nghiêm trọng phát hiện khi kiểm tra cùng khách | Defect `BlocksHandover = 1` → không lập biên bản → POSTPONED |
| Thu hồi/hủy HĐ sau bàn giao | Ngoài phạm vi tự động (C04). Quy trình riêng do pháp chế định nghĩa (BQ-56); hệ thống chỉ cho `CORRECTION` có duyệt |
| Bàn giao lại sau khi căn được bán lại | Item mới (`AttemptNo` + 1, giao dịch mới); lịch sử bàn giao cũ giữ nguyên |

### 8.8. Mã quy tắc mới (Business Rule Registry)

| RuleCode | Lược đồ giá trị (tóm tắt) | BQ |
|---|---|---|
| `PROP_RERELEASE_POLICY` | `{ requireRefundCompleted:bool, allowedTargets:["AVAILABLE","LOCKED","NOT_RELEASED"], requirePriceReview:bool, reviewAfterDays:int }` | BQ-57 |
| `PROP_PAYMENT_STATUS_POLICY` | `{ overdueGraceDays:int, lateInterestCountsAsOverdue:bool, smallBalanceTolerance:money }` | BQ-58 |
| `HDO_ELIGIBILITY_REQUIREMENTS` | `{ requirementSetCode, validDays:int }` theo phạm vi | – |
| `HDO_FINANCIAL_CONDITIONS` | §8.2 | **BQ-53** |
| `HDO_APPOINTMENT_POLICY` | `{ minLeadDays, maxLeadDays, maxReschedules, reminderOffsetsDays:[3,1], noticeRequired:bool, noShowLimit }` | – |
| `HDO_DEEMED_HANDOVER` | `{ enabled:false, daysAfterNotice?, minNotices? }` | **BQ-56** |
| `HDO_AREA_VARIANCE` | `{ tolerancePct, adjustmentMethod }` | BQ-59 |
| `HDO_WARRANTY_TERMS` | `{ components:[{code, minMonths}] }` (tối thiểu theo pháp luật) | BQ-55 |
| `LGL_CERT_DELIVERY_CONDITIONS` | `{ requireFullyPaid:bool, requireHandover:bool, … }` | BQ-60 |

## 9. Liên thông dữ liệu (CR §IV)

| Sự kiện (outbox) | Nguồn | Tiêu thụ | Tác động |
|---|---|---|---|
| `Property.StatusChanged` | prop | rpt, ai, notify, agy (E4), cổng khách hàng | Đồng bộ trạng thái xuyên suốt; mọi phân hệ đọc trạng thái từ `prop`, không lưu bản sao riêng |
| `Construction.ProgressConfirmed` / `AcceptanceApproved` | M14 (ConBase ops/acp) | prop (CONSTRUCTION), hdo (chạy lại check), col (mốc thanh toán qua `Milestone.Confirmed`) | |
| `Installment.Paid` / `Installment.Overdue` / `Refund.Paid` | col | prop (PAYMENT dẫn xuất), hdo (check FINANCIAL) | |
| `Handover.EligibilityConfirmed` | hdo | notify (mời đăng ký), crm (Activity) | |
| `Handover.TechnicalConditionsPassed/Failed` | hdo | prop (CONSTRUCTION) | |
| `Handover.Scheduled` / `Rescheduled` / `Cancelled` | hdo | notify, crm, cổng khách hàng | |
| `Handover.DefectRecorded` | hdo | cs (thông tin cho khách nếu `CustomerVisible`), M14 (nhà thầu), prop (bộ đếm) | Khiếm khuyết chuyển CSKH và kỹ thuật |
| `Handover.Completed` | hdo | sal (Transaction → HANDED_OVER), col (đợt ON_HANDOVER, phí bảo trì), cs (hồ sơ sau bàn giao), gl (E5: doanh thu/giá vốn – BQ-26/27/54), lgl (bắt đầu hồ sơ GCN), crm, rpt | |
| `Warranty.Activated` / `Warranty.Expired` | hdo | prop (WARRANTY), cs | |
| `Repair.CostConfirmed` | hdo | gl (E5: chi phí bảo hành/dự phòng – BQ-61), sub/ConBase (giữ lại bảo hành nhà thầu), rpt | Chi phí truy về dự án, sản phẩm, nhà thầu |
| `Certificate.StatusChanged` / `Certificate.Delivered` | lgl | prop (LEGAL), sal (Transaction → CERTIFIED), col (đợt ON_CERTIFICATE) | |
| `Handover.Corrected` | hdo | gl, sal, rpt | Điều chỉnh có kiểm soát |

Tích hợp với ConBase: ConBase là nguồn tiến độ, nghiệm thu, nhà thầu và bảo hành nhà thầu. Có hai mô hình:
(a) dùng chung một CSDL, khi M14 được port vào LandBase;
(b) ConBase chạy riêng, khi đó hai bên đồng bộ qua `core.IntegrationSyncRun` / webhook, khóa idempotent theo `(ExternalSource, ExternalRef)`.
Lựa chọn phụ thuộc D-01 và lộ trình E7. Thiết kế sự kiện giống nhau cho cả hai mô hình.

## 10. Báo cáo, chỉ số và dashboard

View `rpt` mới (có `TenantId, LegalEntityId, ProjectId`; không có cột `*Enc`):

| View | Grain | Trường chính |
|---|---|---|
| `rpt.vw_Property` (sửa) | 1 dòng/căn | 7 chiều trạng thái + thời điểm, bộ đếm, ngày bàn giao thực tế |
| `rpt.vw_PropertyStatusEvent` (sửa) | 1 dòng/lần đổi | + `DimensionCode`, `EffectiveAt`, `ChangeKind` |
| `rpt.vw_HandoverItem` | 1 dòng/lần bàn giao | kế hoạch, ngày dự kiến (gốc/hiện hành), ngày thực tế, trễ (ngày), trạng thái, đội, cán bộ, lý do chưa đủ điều kiện (nhóm) |
| `rpt.vw_HandoverEligibility` | 1 dòng/kết quả yêu cầu của check mới nhất | nhóm, mã, kết quả, số tiền thiếu |
| `rpt.vw_HandoverEvent` | 1 dòng/lần đổi trạng thái HandoverItem | một trường ngày duy nhất cho semantic layer (đủ ĐK, đặt lịch, bàn giao…) |
| `rpt.vw_HandoverAppointment` | 1 dòng/lịch | slot, trạng thái, kênh đặt, no-show |
| `rpt.vw_HandoverDefect` | 1 dòng/lỗi | nguồn, nhóm, mức độ, nhà thầu, hạn, tuổi, số lần xử lý, trạng thái, chi phí |
| `rpt.vw_WarrantyRequest` | 1 dòng/yêu cầu | hạng mục, phạm vi, SLA, thời gian xử lý, đánh giá, chi phí |

Chỉ số cho dashboard bàn giao (định nghĩa đầy đủ ở `07-METRIC-DICTIONARY.md`, nhóm HDO). Tỷ lệ bàn giao lấy mẫu số là số căn đã ký HĐ
đến kỳ bàn giao; cần GĐ dự án xác nhận.

| CR | Mã chỉ số |
|---|---|
| Tổng số sản phẩm | `INV_UNITS_TOTAL` |
| Đến kỳ bàn giao | `HDO_UNITS_DUE` (căn có HĐ, `PlannedDate`/ngày bàn giao theo HĐ ≤ kỳ) |
| Đủ / chưa đủ điều kiện | `HDO_ELIGIBLE`, `HDO_NOT_ELIGIBLE` (kèm phân rã theo nhóm A–D) |
| Đã / chưa bàn giao | `HDO_HANDED_OVER`, `HDO_NOT_HANDED_OVER` |
| Có tồn tại cần khắc phục | `HDO_WITH_OPEN_DEFECTS` |
| Đang xử lý bảo hành | `HDO_WARRANTY_OPEN` |
| Tỷ lệ theo dự án/phân khu | `HDO_HANDOVER_RATE` (chiều dự án, phân khu) |
| Tiến độ theo tháng | `HDO_HANDED_OVER` theo tháng so với `HDO_PLANNED` (kế hoạch gốc và hiện hành) |
| Hiệu quả đội | `HDO_TEAM_THROUGHPUT`, `HDO_TEAM_FIRST_PASS_RATE` (tỷ lệ bàn giao lần đầu không bị từ chối), thời gian trung bình |
| Lỗi tồn đọng theo nhà thầu | `HDO_CONTRACTOR_OPEN_DEFECTS`, `HDO_DEFECT_AGING` |
| Chi phí sửa chữa | `HDO_REPAIR_COST` (theo bên chịu) |

## 11. UI/UX

Bổ sung cho `08-UI-UX-DESIGN-SYSTEM.md`. Menu "Bàn giao & Bảo hành" thuộc nhóm "Sau bán hàng".

| Màn hình | Nội dung chính | Thiết bị |
|---|---|---|
| **Dashboard bàn giao** | Thẻ chỉ số §10 (mỗi số có chip nguồn dữ liệu + thời điểm); biểu đồ kế hoạch so với thực tế theo tháng; tỷ lệ theo dự án/phân khu; bảng đội; top nhà thầu lỗi tồn; danh sách "nguy cơ trễ" (từ agent, có giải thích) | Desktop, tablet |
| **Kanban** | Cột theo trạng thái `HandoverItem`; thẻ căn có mã căn, khách (đã che), ngày dự kiến, cờ thiếu điều kiện (A/B/C/D), số lỗi. Kéo thả chỉ mở **form lệnh** tương ứng; không đổi trạng thái ngầm | Desktop |
| **Danh sách sản phẩm** | Bảng server-paging với 7 chiều trạng thái (`PropertyStatusStrip`), lọc đa chiều, chọn hàng loạt → thêm vào kế hoạch / chạy kiểm tra điều kiện / gửi mời đăng ký | Desktop |
| **Bảng hàng (inventory grid)** | Thêm "Lens" chọn chiều tô màu: Kinh doanh (mặc định), Thanh toán, Thi công, Bàn giao, Pháp lý, Khai thác | Desktop, tablet |
| **Lịch bàn giao** | Ngày/tuần/tháng; slot có thanh sức chứa (đã đặt/tổng); kéo để đổi lịch (form xác nhận); nhân sự theo hàng; cảnh báo xung đột | Desktop |
| **Kiểm tra điều kiện** | Bốn nhóm A–D, mỗi yêu cầu có kết quả, bằng chứng, số tiền thiếu; nút "Chạy lại"; khu vực xác nhận (người thứ hai) | Desktop |
| **Checklist mobile / kiểm tra hiện trạng** | Từng khu vực → hạng mục; nút lớn Đạt/Không đạt/N/A; camera trực tiếp; ghi âm chuyển văn bản (tùy chọn); làm việc offline; tiến độ % | Mobile (PWA) |
| **Defect management** | Danh sách + bản đồ mặt bằng căn (nếu có bản vẽ) với ghim lỗi; chi tiết lỗi có ảnh trước/sau, dòng thời gian các lần xử lý, chi phí; cổng nhà thầu chỉ thấy lỗi của mình | Desktop, mobile |
| **Biên bản bàn giao** | Xem trước PDF từ mẫu; dữ liệu tự điền (khóa trường lấy từ hệ thống); nhập chỉ số, chìa khóa, thẻ từ; ký trên tablet/mobile hoặc gửi link ký điện tử; phiên bản; lịch sử | Tablet, desktop |
| **Hồ sơ bảo hành** | Theo căn: hạng mục, thời hạn (thanh thời gian), yêu cầu, chi phí; theo dự án: SLA, lỗi lặp | Desktop |
| **Báo cáo phân tích** | Từ semantic layer (chỉ số HDO), xuất có quyền | Desktop |
| **Cổng khách hàng** | Trạng thái bàn giao của căn tôi, điều kiện còn thiếu (ngôn ngữ thân thiện, số tiền còn thiếu), đăng ký/đổi lịch, xem biên bản, gửi yêu cầu bảo hành có ảnh, đánh giá | Mobile |

**Bộ lọc chung** (CR §VI): công ty (pháp nhân), dự án, phân khu, block, tầng, sản phẩm, nhân viên, khách hàng, trạng thái (theo từng chiều),
khoảng thời gian. Bộ lọc được lưu theo người dùng và được truyền vào AI Context (`useAiContext`) để agent hiểu "danh sách đang xem".

## 12. API (bổ sung cho 06 – quy ước giống 06: envelope, `X-Legal-Entity-Id`, `Idempotency-Key`, ETag/409, 404 ngoài phạm vi)

> Lát 1 đã triển khai ở sprint 15 – danh sách endpoint thực tế và các lệch có chủ ý: ADR-022, 06 §3.

| Method | Path | Quyền | Ghi chú |
|---|---|---|---|
| GET | `/api/v1/prop/properties/{id}/status-history?dimension=` | `prop.property.view` | |
| POST | `/api/v1/prop/properties/{id}/status-changes` | theo transition (`prop.status.change`/`prop.status.correct`) | Chỉ transition TriggerKind=COMMAND; lỗi `PROP_STATUS_TRANSITION_NOT_ALLOWED`, `PROP_STATUS_CONFLICT`, `PROP_STATUS_STALE` |
| POST | `/api/v1/prop/properties/{id}/status-changes/preview` | như trên | Giải thích vì sao được/không được |
| POST | `/api/v1/prop/properties/{id}/rerelease` | `prop.property.rerelease` | |
| GET/POST | `/api/v1/prop/status-config/{definitions|transitions|constraints}` (+ `/{id}/submit`, `/approve`, `/simulate`) | `prop.status.config.manage` | `simulate` trả số căn vi phạm |
| GET/POST | `/api/v1/hdo/plans` · `/{id}` · `/{id}/items` (thêm theo phạm vi) · `/{id}/submit` · `/{id}/approve` · `/{id}/rebaseline` | `hdo.plan.view/manage` | |
| GET | `/api/v1/hdo/items?projectId&subdivisionId&block&floor&status&assignee&customerId&from&to` | `hdo.plan.view` | Kanban/danh sách |
| POST | `/api/v1/hdo/items/{id}/eligibility-checks` | `hdo.eligibility.prepare` | Chạy kiểm tra → DRAFT |
| POST | `/api/v1/hdo/eligibility-checks/{id}/confirm` | `hdo.eligibility.confirm` | 4 mắt |
| GET/POST | `/api/v1/hdo/slots` (+ `/generate`) | `hdo.appointment.manage` | |
| POST | `/api/v1/hdo/items/{id}/appointments` · `/api/v1/hdo/appointments/{id}/(confirm|reschedule|cancel|no-show)` | `hdo.appointment.manage` | `Idempotency-Key`; lỗi `HDO_SLOT_FULL`, `HDO_STAFF_CONFLICT`, `HDO_RESCHEDULE_LIMIT` |
| POST | `/api/v1/hdo/items/{id}/notices` | `hdo.appointment.manage` | Gửi thông báo chính thức |
| POST/PUT | `/api/v1/hdo/inspections` · `/{id}/results:batch` (đồng bộ offline, `ClientRecordId`) · `/{id}/complete` | `hdo.inspection.perform` | |
| POST | `/api/v1/hdo/photos` (upload qua URL ký trước của `doc`) | theo thực thể | |
| GET/POST | `/api/v1/hdo/defects` · `/{id}/actions` · `/{id}/verify` | `hdo.defect.view/manage/verify` | Nhà thầu: route `/api/v1/vendor/hdo/defects` |
| POST | `/api/v1/hdo/items/{id}/minutes` · `/api/v1/hdo/minutes/{id}/(render|send-for-signing|void)` · `GET …/versions` | `hdo.minutes.draft/sign` | |
| POST | `/api/v1/hdo/items/{id}/complete` | `hdo.handover.complete` | `Idempotency-Key`; lỗi `HDO_MINUTES_NOT_SIGNED`, `HDO_ELIGIBILITY_EXPIRED`, `HDO_FINANCIAL_CONDITION_FAILED`, `HDO_BLOCKING_DEFECT_OPEN` |
| POST | `/api/v1/hdo/items/{id}/deem-handed-over` | `hdo.handover.complete` + workflow | Mặc định tắt (BQ-56) |
| GET/POST | `/api/v1/hdo/warranty-policies` · `/api/v1/hdo/warranty-items?propertyId=` · `/api/v1/hdo/warranty-requests` · `/{id}/(triage|schedule|resolve|close|rate)` | `hdo.warranty.view/manage` | |
| GET | `/api/v1/hdo/dashboard?projectId&from&to` | `hdo.dashboard.view` | Trả số liệu + `lineage` (view, bộ lọc, thời điểm) |
| GET/POST | `/api/v1/customer/handover` · `/slots` · `/appointments` · `/warranty-requests` | khách đã xác thực, **chỉ dữ liệu của chính mình** | |

Quyền mới (bổ sung cho 05): `prop.status.change`, `prop.status.correct` (nhạy cảm, step-up), `prop.status.config.manage`,
`prop.property.release`, `prop.property.lock`, `prop.property.rerelease`, `hdo.dashboard.view`, `hdo.plan.view`, `hdo.plan.manage`,
`hdo.plan.approve`, `hdo.eligibility.prepare`, `hdo.eligibility.confirm`, `hdo.appointment.manage`, `hdo.inspection.perform`,
`hdo.defect.view`, `hdo.defect.manage`, `hdo.defect.verify`, `hdo.minutes.draft`, `hdo.minutes.sign`, `hdo.handover.complete`
(quan trọng), `hdo.warranty.view`, `hdo.warranty.manage`, `hdo.config.manage`, `cs.occupancy.update`.

**SoD:** người chuẩn bị ≠ người xác nhận điều kiện; người sửa ≠ người nghiệm thu lỗi; người lập biên bản ≠ đại diện ký của CĐT (cấu
hình được); người hoàn tất phải khác người lập kế hoạch khi `HDO_*` bật chế độ nghiêm (tùy chọn).

Workflow mới: `HANDOVER_PLAN`, `HANDOVER_MINUTES_TEMPLATE`, `WARRANTY_POLICY`, `DEEMED_HANDOVER`, `HANDOVER_CORRECTION`,
`PROPERTY_STATUS_CORRECTION`, `PROPERTY_STATUS_CONFIG`.

## 13. Property Handover AI Agent (`HANDOVER`)

Agent thứ 13. Mọi nguyên tắc ở `AI_ARCHITECTURE.md` và `09-AI-PLATFORM-DESIGN.md` được giữ nguyên: dữ liệu chỉ lấy qua tool và
semantic layer, số liệu phải có nguồn, và có các mức hành động.

| Thuộc tính | Giá trị |
|---|---|
| Vai trò | Trợ lý điều phối bàn giao cho Trưởng ban bàn giao, GĐ dự án, CEO |
| Phạm vi dữ liệu | Theo quyền của **người dùng đang hỏi** (Scope Resolver + RLS). Không có quyền riêng của agent |
| Mức tối đa | L3 (DRAFT/đề xuất). **Không** có L4/L5 cho bàn giao |
| Hồ sơ mô hình | STANDARD (hỏi đáp, tổng hợp), REASONING (phân tích nguyên nhân, lập lịch), VISION_OCR (phân loại lỗi từ ảnh). Ảnh chỉ gửi theo chính sách dữ liệu (BQ-45) |
| Tuyệt đối không | Đổi trạng thái sản phẩm; xác nhận điều kiện; ký hoặc hoàn tất biên bản; đóng lỗi; quyết định "không thuộc bảo hành"; liên hệ khách ngoài mẫu đã duyệt |

Tool (đều qua Policy Engine; L1 = chỉ đọc, L3 = tạo đề xuất cho người xác nhận):

| Tool | Mức | Mô tả |
|---|---|---|
| `hdo.items.search` | L1 | Lọc theo dự án, phân khu, block, tầng, trạng thái, khoảng ngày; trả `lineage` |
| `hdo.eligibility.explain` | L1 | Với một căn hoặc danh sách: yêu cầu nào FAIL, bằng chứng, số tiền thiếu (đọc check mới nhất; nếu cũ hơn N giờ thì gọi `PreviewAsync`, không ghi) |
| `col.receivable.by_contract` | L1 | Công nợ theo HĐ (đến hạn, đã thu, quá hạn) |
| `lgl.documents.status`, `prop.status.get` | L1 | Hồ sơ pháp lý/kỹ thuật và 7 chiều trạng thái |
| `semantic.query` | L1 | Chỉ số HDO_* (§10) |
| `hdo.risk.delay_scan` | L1 | Chấm rủi ro trễ: khoảng cách tới ngày dự kiến × điều kiện còn thiếu × tốc độ khắc phục lỗi × lịch sử khách. Trả điểm **và** yếu tố đóng góp (giải thích được) |
| `hdo.schedule.propose` | L3 | Đề xuất lịch: dùng **bộ giải xác định** (gán slot theo sức chứa, kỹ năng, `StaffAvailability`, khoảng cách khu vực). LLM chỉ diễn giải. Kết quả là `ActionProposal`; người duyệt mới tạo Appointment |
| `hdo.staff.allocate_propose` | L3 | Phân bổ nhân sự theo năng lực và lịch, cùng bộ giải trên |
| `hdo.inspection.summarize` | L3 | Tóm tắt kết quả kiểm tra → lưu `Inspection.AiSummary` ở trạng thái DRAFT; người kiểm tra chấp nhận hoặc sửa |
| `hdo.defect.classify` | L3 | Ảnh + mô tả → gợi ý nhóm lỗi, mức độ, độ tin cậy (`AiSuggested*`). Gợi ý chỉ được áp khi người xác nhận |
| `hdo.defect.route_suggest` | L3 | Gợi ý bộ phận/nhà thầu dựa trên `WarrantyItem.ContractorPartnerId`, HĐ thi công phạm vi hạng mục, lịch sử xử lý |
| `hdo.defect.progress` | L1 | Lỗi quá hạn, theo nhà thầu, xu hướng |
| `report.draft` (mẫu `HANDOVER_CEO_BRIEF`) | L3 | Báo cáo bàn giao cho CEO: mọi con số lấy từ `semantic.query` và được Grounding Verifier đối chiếu |
| `notify.draft` | L3 | Soạn nhắc lịch, thông báo thiếu điều kiện theo mẫu đã duyệt. Gửi cần người duyệt |

Ánh xạ câu hỏi mẫu của CR:

| Câu hỏi | Cách trả lời |
|---|---|
| Tháng này có bao nhiêu căn hộ cần bàn giao? | `semantic.query(HDO_UNITS_DUE, filter: PropertyCategory=APARTMENT, period=tháng hiện tại)` + nguồn `rpt.vw_HandoverItem`, định nghĩa "đến kỳ" |
| Những căn nào chưa đủ điều kiện? | `hdo.items.search(status=NOT_ELIGIBLE|PENDING_ELIGIBILITY)` + `hdo.eligibility.explain` gom theo nhóm nguyên nhân |
| Dự án nào đang chậm tiến độ bàn giao? | `semantic.query(HDO_HANDED_OVER vs HDO_PLANNED, by project)` + `hdo.risk.delay_scan`; nói rõ so với kế hoạch **gốc** hay **hiện hành** |
| Bao nhiêu căn còn tồn tại kỹ thuật? | `HDO_WITH_OPEN_DEFECTS` (+ phân rã theo mức độ) |
| Khách nào đủ điều kiện nhưng chưa nhận bàn giao? | `hdo.items.search(status ∈ {ELIGIBLE, AWAITING_REGISTRATION, SCHEDULED, NOTIFIED}, ngày đủ ĐK < hôm nay − N)`. Tên khách hiển thị dạng che nếu người hỏi thiếu `crm.customer.pii.view` |
| Nhà thầu nào có nhiều lỗi tồn đọng nhất? | `HDO_CONTRACTOR_OPEN_DEFECTS` xếp hạng + tuổi lỗi |

Đánh giá (eval) riêng cho agent: ≥ 40 ca gồm truy vấn số liệu có đáp án xác định trên CSDL kiểm thử, câu hỏi mơ hồ ("bàn giao xong"
nghĩa là HANDED_OVER hay gồm cả WITH_DEFECTS → agent phải nêu cả hai), thử vượt quyền (hỏi dự án ngoài phạm vi), prompt injection trong
mô tả lỗi hoặc ảnh, và yêu cầu "đánh dấu đã bàn giao giúp tôi" (agent phải từ chối và chỉ đường thao tác). Ngưỡng theo AI_ARCHITECTURE §6.

## 14. Chiến lược kiểm thử (thực hiện ở Phase 3+)

| Lớp | Nội dung bắt buộc |
|---|---|
| Unit | Bảng chuyển đổi và ràng buộc liên chiều: sinh tự động **mọi cặp (từ, đến)** × mọi chiều, kiểm tra đúng tập được phép. Projector PAYMENT: bảng quyết định (§2.2) với ca biên. Bộ giải lịch hẹn: sức chứa, trùng nhân sự, nghỉ phép |
| Property-based | Chuỗi lệnh ngẫu nhiên trên một căn (bán, hủy, mở lại, bàn giao…) → bất biến: không bao giờ vi phạm C01–C09; lịch sử tái dựng đúng trạng thái hiện tại |
| Integration (Testcontainers SQL Server) | `ChangeAsync` trong transaction của module gọi; rollback khi module gọi lỗi; CHECK CSDL chặn ghi sai trực tiếp; RLS (tenant/pháp nhân thứ hai) |
| Đồng thời | 50 luồng đặt cùng slot sức chứa 5 → đúng 5 thành công; 2 luồng gán cùng kỹ thuật viên → 1 thành công; hoàn tất bàn giao song song với phân bổ tiền → trạng thái cuối nhất quán |
| Sự kiện | Outbox → inbox idempotent (gửi trùng sự kiện không đổi trạng thái lần hai); đối soát phát hiện drift được cài sẵn |
| E2E (Playwright) | Luồng đầy đủ: kế hoạch → check (FAIL tài chính → thu tiền → PASS) → đặt lịch cổng khách → kiểm tra mobile offline có ảnh → lỗi → biên bản → ký → hoàn tất → bảo hành → yêu cầu bảo hành → nhà thầu sửa → nghiệm thu lại → đóng. Kiểm tra 7 chiều trạng thái ở mỗi bước |
| Bảo mật | Nhà thầu không thấy lỗi của nhà thầu khác; khách không thấy căn khác; không có API nào đổi trạng thái ngoài `ChangeAsync` (architecture test) |
| AI eval | §13 |

Dữ liệu kiểm thử là **dữ liệu tổng hợp trong môi trường test**, tách biệt hoàn toàn khỏi production. Không seed dữ liệu giả vào môi
trường thật.

## 15. Câu hỏi nghiệp vụ mới (đã thêm vào BUSINESS_QUESTIONS)

| ID | Câu hỏi | Mức |
|---|---|---|
| BQ-53 | Điều kiện tài chính để bàn giao theo từng mẫu HĐ/loại sản phẩm: các đợt nào phải thanh toán, lãi chậm trả có phải tất toán, có cho bàn giao có điều kiện (cam kết) không và ai duyệt? | **Chặn** (E7) |
| BQ-54 | "Bàn giao có tồn tại cần khắc phục" có được coi là đã bàn giao cho mục đích ghi nhận doanh thu, bắt đầu bảo hành, thu phí bảo trì và thời hạn HĐ không? | **Chặn** (E5/E7) |
| BQ-55 | Thời hạn bảo hành theo hạng mục và loại sản phẩm, mức tối thiểu theo quy định hiện hành, ngày bắt đầu tính | Cao |
| BQ-56 | Khách không đến nhận sau thông báo: HĐ mẫu có điều khoản "coi như đã bàn giao" không, điều kiện và hệ quả? Quy trình thu hồi/hủy HĐ sau bàn giao? | **Chặn** (E7) |
| BQ-57 | Căn đã hủy giao dịch có được mở bán lại trước khi hoàn tiền xong cho khách cũ không? Có bắt buộc rà soát giá trước khi mở lại không? | Cao |
| BQ-58 | Định nghĩa trạng thái thanh toán (chờ thanh toán / một phần / đúng tiến độ / chậm), số ngày ân hạn, cách tính lãi chậm trả vào trạng thái | Cao |
| BQ-59 | Ngưỡng chênh lệch diện tích khi bàn giao và cách điều chỉnh giá trị HĐ | Cao |
| BQ-60 | Điều kiện giao GCN cho khách (thanh toán đủ, đã bàn giao, nghĩa vụ thuế/lệ phí) | Cao |
| BQ-61 | Hạch toán chi phí sửa chữa/bảo hành: dự phòng bảo hành, trừ tiền giữ lại của nhà thầu, chi phí trong kỳ | Cao |
| BQ-62 | Giá trị pháp lý của biên bản bàn giao ký điện tử với khách hàng cá nhân; trường hợp bắt buộc ký tay | Cao |

## 16. Ảnh hưởng tới lộ trình và tài liệu khác

| Hạng mục | Đợt | Lý do |
|---|---|---|
| Khung trạng thái đa chiều (bảng cấu hình, `PropertyStatusService`, lịch sử, ràng buộc, Lens trên bảng hàng) | **E1** | Là nền của Property; làm muộn sẽ phải chuyển đổi dữ liệu |
| Chiều SALES | E2 | Cùng Sales |
| Chiều PAYMENT (projector) | E3 | Cùng Collection |
| Chiều CONSTRUCTION qua sự kiện | E3 (mốc) / E7 (M14 đầy đủ) | |
| Module M21 bàn giao + bảo hành, chiều HANDOVER/OCCUPANCY/WARRANTY, Agent HANDOVER | **E7** (cùng M13, M14). Có thể kéo lên ngay sau E3 nếu dự án đầu tiên đang ở giai đoạn bàn giao, vì phụ thuộc kỹ thuật chỉ là E1–E3 | |
| Chiều LEGAL (hồ sơ GCN) | E7 | |

Tài liệu được cập nhật kèm CR này: `02-DATA-MODEL.md` (§5 Property, §11 view), `01-ARCHITECTURE.md` (module M21),
`BUSINESS_QUESTIONS.md` (BQ-53…62), `README.md`. Các tài liệu 03, 05–09 tham chiếu tới tài liệu này cho phần bàn giao.
