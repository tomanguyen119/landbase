# A03 – Sản phẩm & quỹ căn (Real Estate Product & Inventory)

Phạm vi: `src/Modules/Property`, `web/src/modules/property`, migration V167, ADR-114 (`docs/design/adr-pending/ADR-114.md`).
Ngày kiểm toán: 21/12/2026. Mã nguồn được đọc trước khi sửa; mọi "Kết quả thực tế" bên dưới lấy từ test đã chạy thật.

## 1. Nghiệp vụ hiện tại (as implemented)

**Danh mục sản phẩm.** `prop.PropertyType` (loại của tenant: mã, tên, nhóm `Category`, là nhà ở, cơ sở diện tích tính giá mặc định) và
`prop.Property` (căn/lô: dự án, giai đoạn, phân khu/tòa, mã, tầng, số căn, hướng, view, phòng ngủ/tắm, 5 loại diện tích, cơ sở tính giá, thời hạn sử dụng
đất, người nước ngoài được mua, `AttributesJson`, trường tùy chỉnh ADR-079). Nhập hàng loạt CSV/XLSX (ADR-103, `PropertyImport.cs`).
Nhóm sản phẩm trước kiểm toán: APARTMENT, SHOPHOUSE, TOWNHOUSE, VILLA, LAND_PLOT, OFFICETEL, CONDOTEL, COMMERCIAL_UNIT, PARKING, OTHER
(`PropertyService.Categories`, CHECK `CK_prop_PropertyType_Category`).

**Mô hình trạng thái (7 chiều, `PropertyStatusRules.cs`).** Mỗi chiều một cột trên `prop.Property`, chỉ ghi qua `PropertyStatusService.ChangeAsync`
→ `prop.usp_ApplyPropertyStatus` (V105, sửa V109). Runtime login bị `DENY UPDATE` các cột trạng thái + `StatusVersion`, `ActiveTransactionId`,
`LockReason`, `LockedBy`; trigger `TR_Property_InitialStatus` buộc căn mới ở trạng thái đầu của mọi chiều; CHECK chéo C01/C02/C05/C06 trong CSDL.

| Chiều (cột) | Mã | Ai ghi |
|---|---|---|
| SALES (`SalesStatus`) | NOT_RELEASED, READY_FOR_SALE, AVAILABLE, LOCKED, *SUSPENDED (mới)*, HOLD, BOOKED, DEPOSITED, CONTRACT_SIGNED, LIQUIDATING, CANCELLED | M06 (`prop`) lệnh mở bán/khóa/tạm ngưng; M09 (`sal`) giao dịch |
| PAYMENT (`PaymentStatus`) | NONE, ON_TRACK, AWAITING_PAYMENT, PARTIALLY_PAID, OVERDUE, FULLY_PAID, REFUND_PROCESSING, REFUNDED | M12 (`col`), DERIVED |
| CONSTRUCTION | NOT_STARTED … TECHNICALLY_ACCEPTED, HANDOVER_READY, NOT_HANDOVER_READY | M04/M14 sự kiện, M06 lệnh tay có lý do, M21 |
| HANDOVER | NOT_PLANNED … HANDED_OVER_WITH_DEFECTS, HANDED_OVER, REFUSED, POSTPONED, APPOINTMENT_CANCELLED | M21 (`hdo`) |
| LEGAL | DOSSIER_INCOMPLETE … CERTIFICATE_ISSUED, CERTIFICATE_DELIVERED | M05 (`lgl`) |
| OCCUPANCY | NOT_IN_USE, HANDED_OVER, IN_USE, LEASED | `hdo`, `cs` |
| WARRANTY | NOT_STARTED, UNDER_WARRANTY, WARRANTY_ENDED | `hdo` |

Quy trình ghi (10 §4.2): đọc căn `WITH (UPDLOCK, ROWLOCK)` → so `ExpectedStatusVersion` → module sở hữu chiều → mã không bị tắt theo nhóm sản phẩm →
chuyển tiếp tồn tại cho đúng loại kích hoạt (COMMAND/EVENT/DERIVED/JOB) → quyền của chuyển tiếp COMMAND → lý do → guard (cổng mở bán, giá hiệu lực,
chính sách mở bán lại, điều kiện giao GCN – đóng an toàn khi chưa cấu hình) → ràng buộc chéo (BLOCK/WARN) → thủ tục (so lại version + from) →
`prop.PropertyStatusHistory` (append-only, `DENY UPDATE/DELETE`) → outbox `Property.StatusChanged`, tất cả trong một transaction.

**Chống bán trùng (đã xác minh bằng mã + test).**
1. `sal.Transaction` có chỉ mục duy nhất có lọc `UX_sal_Transaction_2 (PropertyId) WHERE IsActive = 1 AND IsDeleted = 0` (V003): hai giữ chỗ cùng căn
   → người chậm chờ khóa rồi nhận lỗi 2601 → `SAL_PROPERTY_NOT_AVAILABLE` (409) (`TransactionService.MapHoldConflicts`).
2. Trong cùng transaction, `PropertyStatusService` đọc căn dưới `UPDLOCK, ROWLOCK`, kiểm tra AVAILABLE→HOLD, cổng ≥ HOLD; thủ tục chỉ cập nhật khi
   `StatusVersion` và `SalesStatus` khớp (lỗi 51033 → `PROP_STATUS_STALE`), HOLD/BOOKED bắt buộc có `@TransactionId` (51034) và ghi `ActiveTransactionId`.
3. Lệnh tay của người dùng dùng thêm `rowVersion` (409 `CONCURRENCY_CONFLICT`, thiếu → 428).
4. Không dùng cột `rowversion` để khóa giữa module (chỉ cho sửa thuộc tính); khóa nghiệp vụ là chỉ mục duy nhất + UPDLOCK + StatusVersion.

**Giữ chỗ có hạn.** `sal.Hold.ExpiresAt = HeldAt + SAL_HOLD_POLICY.durationHours`; gia hạn theo `extensionHours/maxExtensions`; job
`HoldExpiryJob` chạy mỗi phút (`SalesModule.AddSalesJobs`, cron `* * * * *`): đọc lại hold dưới UPDLOCK, idempotent, HOLD → AVAILABLE kiểu JOB,
`ChangedByType = JOB`. Giữ chỗ không thu tiền (BQ-12). Hạn mức giữ chỗ theo nhân viên/đại lý bằng `sp_getapplock`.

**Lịch sử.** `prop.PropertyStatusHistory`: chiều, từ→đến, loại thay đổi, loại kích hoạt, module nguồn, chứng từ nguồn, giao dịch, mã lý do + lý do,
thời điểm hiệu lực, người/job, cảnh báo ràng buộc, correlation id, version. API `GET /prop/properties/{id}/status-history`; nhật ký `core.AuditLog`
cho lệnh tay (`LOCK/UNLOCK/STATUS_CHANGE/RELEASE`, nay thêm `SUSPEND/RESUME`).

**Quyền xem giá & giỏ hàng.** `PropertyDto`, bảng hàng (`/inventory/grid`), danh sách không chứa giá. Giá bán: `GET /prop/properties/{id}/price`,
bảng giá, dòng giá cần `prop.pricelist.view` + phạm vi dự án; bảng giá chưa công bố cần `prop.pricelist.unreleased.view` (số tiền bị che).
Đại lý: cổng đại lý (`AgencyPortal.UnitsAsync`) chỉ thấy căn được phân bổ cho hợp đồng phân phối còn hiệu lực, không giá/hoa hồng; giữ chỗ kênh
AGENCY kiểm tra phân bổ (`IAgencyDirectory.CheckSaleAsync`).

**Đồng bộ bảng hàng.** Trước kiểm toán: React Query `staleTime 30s`, toàn ứng dụng `refetchOnWindowFocus: false`, không polling, không SSE cho quỹ căn
(SSE `NotificationStreamEndpoint` chỉ cho thông báo). Thao tác của chính người dùng invalidate `['prop']`; thay đổi của người khác chỉ thấy khi tải lại.

## 2. Nghiệp vụ chuẩn (thực tế thị trường VN)

- **Loại sản phẩm**: căn hộ, nhà phố/liền kề, biệt thự, shophouse, đất nền (lô), officetel/condotel, văn phòng (sàn/căn văn phòng), mặt bằng thương mại
  (khối đế, kiot), chỗ đỗ xe, nhà xưởng/kho (khu công nghiệp), BĐS cho thuê (cùng sản phẩm nhưng chế độ khai thác thuê). Mỗi loại có thuộc tính riêng
  (đất nền: mặt tiền, chiều sâu, lô/ô; shophouse: số tầng, mặt tiền kinh doanh; văn phòng: hạng, diện tích sàn cho thuê).
- **Vòng đời bán**: chuẩn bị (chưa mở bán) → mở bán (giỏ hàng) → giữ chỗ có hạn (có/không tiền tùy doanh nghiệp) → đặt chỗ/booking → đặt cọc (thỏa
  thuận đặt cọc; tiền cọc tối đa theo luật KDBĐS 2023 với nhà ở hình thành trong tương lai – *cần đối chiếu văn bản gốc*) → hợp đồng mua bán/chuyển
  nhượng → thanh toán theo tiến độ → bàn giao → cấp GCN; nhánh hủy/thanh lý, chuyển nhượng hợp đồng, đổi căn.
- **Khóa quỹ căn** (chủ đầu tư giữ lại: khách VIP, căn mẫu, chờ điều chỉnh giá) khác **tạm ngưng giao dịch** (vướng pháp lý/kỹ thuật: tranh chấp, thế
  chấp chưa giải chấp, điều chỉnh quy hoạch/thiết kế, quyết định cơ quan nhà nước); tạm ngưng có thể xảy ra cả với căn đã cọc/ký HĐ.
- Một căn tại một thời điểm chỉ có **một** giao dịch hiệu lực; giỏ hàng của đại lý chỉ gồm căn được phân bổ; giá chưa công bố chỉ nhóm định giá thấy.

## 3. Logic sai (đã xác nhận, có bằng chứng)

| # | Vấn đề | Bằng chứng | Mức | Xử lý |
|---|---|---|---|---|
| L1 | Không có trạng thái "tạm ngưng" – cách duy nhất rút căn khỏi giỏ là LOCKED, mà mở khóa đưa thẳng về AVAILABLE (không kiểm tra lại giá/cổng). Căn vướng pháp lý bị coi như căn giữ lại để bán. | `PropertyStatusRules` (trước sửa): chỉ AVAILABLE↔LOCKED; không có mã nào cho NOT_RELEASED/READY_FOR_SALE bị rút | M | **Đã sửa**: SUSPENDED (ADR-114) |
| L2 | `LOCKED → AVAILABLE` (mở khóa) không có guard cổng mở bán/giá hiệu lực như `READY_FOR_SALE → AVAILABLE`: căn mở khóa có thể hiện "Đang mở bán" dù cổng đã đóng hoặc bảng giá đã ngừng. Không gây bán trùng/bán sai (giữ chỗ vẫn kiểm tra giá + cổng: `TransactionService.PrepareHoldAsync`, guard SALES_GATE_HOLD) nhưng giỏ hàng hiển thị sai. Tương tự căn AVAILABLE khi cổng đóng/bảng giá ngừng. | `PropertyStatusRules.Transitions` dòng LOCKED→AVAILABLE không có Guards; test hiện có `ProjectPropertyTests.Property_status_framework_lock_unlock_history_outbox_and_guards` mở khóa căn không giá, không cổng và kỳ vọng thành công | M | **Chưa sửa** – đổi hành vi sẽ làm hỏng test dùng chung (không thuộc file của A03) và quy trình đang dùng; đề xuất ở §9, câu hỏi A03-Q2 |
| L3 | Bảng hàng không tự cập nhật thay đổi của người khác (không polling, không làm mới khi quay lại thẻ). | `web/src/modules/property/api.ts` `useInventoryGrid` (staleTime, không refetchInterval) + `main.tsx refetchOnWindowFocus: false` | M | **Đã sửa**: làm mới 30 s + khi quay lại thẻ |
| L4 | Danh sách "chưa bán" lặp ở nhiều nơi (PropertyService, PriceListService, PropertyStatusRules, web PriceVersionPage, Studio, model). | grep `"LOCKED"` | L | **Đã gom** trong M06 về `PropertyStatusRules.Unsold`; web/model cập nhật; Studio ngoài phạm vi (§12) |

Không phát hiện lỗi bán trùng: cạnh tranh giữ chỗ được CSDL tuần tự hóa (test `SalesTests.Holds_quotations_and_deposits_follow_the_rules_and_the_database_serialises_the_property` chạy lại: PASS).

## 4. Chức năng thiếu

| # | Thiếu | Ghi chú |
|---|---|---|
| F1 | Trạng thái tạm ngưng | **Đã làm** (căn chưa bán). Tạm ngưng/đóng băng căn **đang có giao dịch** chưa có (A03-Q1). |
| F2 | Nhóm sản phẩm Văn phòng, Nhà xưởng/kho | **Đã làm** (`OFFICE`, `WAREHOUSE`). |
| F3 | Booking có thu tiền tách khỏi đặt cọc ("Booking Pending/Confirmed") | Theo BQ-12 giữ chỗ không thu tiền; cấu hình theo mô hình doanh nghiệp (A01) – A03-Q4. |
| F4 | Chuyển nhượng hợp đồng mua bán ("Transferred") | Không có ở `ctr`/`sal` (chỉ `LAND_USE_TRANSFER` là loại HĐ). Thuộc A06 – A03-Q5. |
| F5 | Quỹ căn cho thuê (chế độ khai thác SALE/LEASE, giá thuê, hợp đồng thuê, lịch trống) | Chỉ có OCCUPANCY = LEASED do CSKH đặt tay. Module mới, cần A01 xác nhận mô hình – A03-Q6. |
| F6 | Đẩy thời gian thực (SSE/WebSocket) cho bảng hàng | Dùng polling 30 s; đủ cho nghiệp vụ vì máy chủ luôn kiểm tra lại. |
| F7 | Mở bán lại căn đã hủy | Có chuyển tiếp nhưng guard `PROP_RERELEASE_POLICY` đóng an toàn vĩnh viễn (chưa có định nghĩa quy tắc) → căn CANCELLED kẹt (BQ-57/BQ-78). |
| F8 | Hàng đợi giữ chỗ (QUEUED) | Mã có trong `sal.Transaction` nhưng chưa làm (BQ-36) – A05. |

## 5. Dữ liệu thiếu

- Thuộc tính theo loại: mặt tiền, chiều sâu, số tầng xây dựng, mật độ, ký hiệu lô/ô theo quy hoạch (đất nền, shophouse), hạng văn phòng – hiện chỉ có
  `AttributesJson` tự do + trường tùy chỉnh (ADR-079), chưa có lược đồ thuộc tính theo nhóm (A03-Q7).
- Chế độ khai thác (bán / cho thuê / cả hai) trên sản phẩm; giá thuê; tình trạng thuê theo kỳ.
- Thời điểm hết hạn khóa (LOCKED/SUSPENDED không có hạn; không nhắc rà soát) – A03-Q3.
- Lý do tạm ngưng dạng mã (danh mục) – hiện là văn bản tự do (`LockReason`), `ReasonCode` có trong lịch sử nhưng API khóa/tạm ngưng chưa nhận.

## 6. Trùng lặp

- Không tạo bảng/module mới. SUSPENDED dùng lại cột `LockReason/LockedBy`, thủ tục, lịch sử, outbox, API trạng thái sẵn có.
- Danh sách trạng thái "chưa bán" lặp (L4) – đã gom trong M06; còn `StudioCatalogue.SalesStatus` (Reporting) và `crossChecks` của model (cần là chuỗi SQL).
- Hai đường khóa (`/lock` và `/status-changes` SALES→LOCKED) cùng đi một service – chấp nhận được (cùng quyền + kiểm tra).

## 7. Vấn đề liên thông

| Nguồn → Đích | Dữ liệu | Trạng thái |
|---|---|---|
| M06 bảng giá kích hoạt → M06 trạng thái | NOT_RELEASED → READY_FOR_SALE (EVENT, `PriceActivationJob` 5 phút) | OK; căn SUSPENDED không bị job đụng tới (chỉ NOT_RELEASED) |
| M06 mở bán → M09 | AVAILABLE là điều kiện giữ chỗ | OK; LOCKED/SUSPENDED → `SAL_PROPERTY_NOT_AVAILABLE` (test) |
| M09 giữ chỗ/cọc/hủy/đổi căn → M06 | HOLD/BOOKED/DEPOSITED/CONTRACT_SIGNED/CANCELLED/AVAILABLE qua `IPropertyStatusService` | OK, trong cùng transaction |
| M09 job hết hạn → M06 | HOLD → AVAILABLE (JOB) | OK (test SalesTests chạy lại PASS) |
| M05 cổng mở bán → M06/M09 | `prj.Subdivision.SalesGateLevel` dùng làm guard | Cổng đóng **không** đẩy căn AVAILABLE về READY_FOR_SALE (L2) |
| M06 → mọi module | outbox `Property.StatusChanged` | OK; SUSPEND/RESUME cũng phát sự kiện (test) |
| M06 → Reporting Studio | danh sách mã SALES | Chưa có SUSPENDED (§12) |
| M10 đại lý → M06 | giỏ hàng đại lý theo phân bổ | OK; căn SUSPENDED hiển thị `available = false` |

## 8. Rủi ro

| ID | Rủi ro | Mức | Biện pháp |
|---|---|---|---|
| R1 | Giỏ hàng hiển thị "Đang mở bán" cho căn không bán được (mở khóa không guard; cổng đóng/bảng giá ngừng không cập nhật căn) | M | Đề xuất guard cho mở khóa + sự kiện đóng cổng/ngừng bảng giá (A03-Q2) |
| R2 | Căn đã cọc/HĐ có tranh chấp không đóng băng được | M | A03-Q1, phối hợp A04/A05/A06 |
| R3 | Căn CANCELLED không mở bán lại được (guard đóng vĩnh viễn) | M | Cần quyết định BQ-57/78 rồi định nghĩa `PROP_RERELEASE_POLICY` |
| R4 | Bảng hàng trễ tối đa ~30 s | L | Máy chủ kiểm tra lại mọi lệnh; có thể chuyển SSE sau |
| R5 | Rollback V167 khi đã có căn SUSPENDED | L | Script rollback từ chối, không xóa dữ liệu |
| R6 | Xem trước chuyển trạng thái (`/status-changes/preview`) chỉ cần quyền xem → lộ lý do guard (mức cổng) | L | Chấp nhận (thông tin nội bộ) |

## 9. Đề xuất & đã thực hiện

**Đã thực hiện**
- Trạng thái **SUSPENDED** + quyền `prop.property.suspend` + API `POST /prop/properties/{id}/suspend|resume`:
  `src/Modules/Property/LandBase.Modules.Property/PropertyStatusRules.cs` (mã, 6 chuyển tiếp, `Unsold`, C01/C07),
  `PropertyStatusService.cs` (lưu lý do cho SUSPENDED), `PropertyService.cs` (`SuspendAsync`; resume chọn READY_FOR_SALE khi có giá hiệu lực,
  ngược lại NOT_RELEASED), `PropertyModule.cs` + `Contracts/PropertyContracts.cs` (quyền), `PriceListService.cs` (dùng `Unsold`),
  `src/Hosts/LandBase.Api/ModuleEndpoints.cs` (2 route, chỉ thêm).
- Nhóm sản phẩm `OFFICE`, `WAREHOUSE` (`PropertyService.Categories`, model, web, nhãn tiếng Việt).
- CSDL: `database/model/landbase.model.mjs` (mã SALES, CHECK chéo C01, CHECK lý do, enum nhóm) → sinh lại V002 + `docs/generated/database-tables.md`;
  `database/migrations/V167__prop_inventory_suspend.sql` (khối nới CHECK có điều kiện, thêm mã vào danh mục, tạo lại thủ tục);
  `database/rollback/V167__prop_inventory_suspend.rollback.sql`. Đã thử trên CSDL thật: migrate → rollback → áp V167 lại → áp lần 2 (idempotent): đúng.
- Web: `web/src/modules/property/api.ts` (`useSuspendMutation`, `SUSPENDABLE`, `INVENTORY_REFRESH_MS` làm mới bảng hàng/tổng hợp 30 s + khi quay lại thẻ,
  nhóm mới), `pages/PropertyDetailPage.tsx` (nút **Tạm ngưng giao dịch / Tiếp tục giao dịch** theo quyền, có giải thích), `pages/PriceVersionPage.tsx`
  (căn tạm ngưng vẫn định giá được), `web/src/platform/i18n/vi.json` (khóa `property.suspend*`, `property.resume*`, nhãn nhóm mới),
  test `pages/PropertySuspend.test.tsx`.
- Tài liệu: `docs/user-guide/07-san-pham-bang-gia.md` (mục Tạm ngưng / tiếp tục giao dịch, quyền, lỗi), ADR-114.
- Test: `tests/LandBase.IntegrationTests/AuditInventoryTests.cs` (2 test), `tests/LandBase.UnitTests/AuditInventoryRulesTests.cs` (19 trường hợp).

**Đề xuất (chưa làm)**
- Guard `SALES_GATE_HOLD` + `HAS_ACTIVE_PRICE` cho `LOCKED → AVAILABLE`; khi cổng đóng hoặc bảng giá ngừng, chuyển căn AVAILABLE về READY_FOR_SALE
  (sự kiện) – cần xác nhận A03-Q2 và sửa test `ProjectPropertyTests` (integrator).
- Cờ đóng băng giao dịch (căn đang có giao dịch) ở M09 – A05.
- Lược đồ thuộc tính theo nhóm sản phẩm (dựa trên trường tùy chỉnh ADR-079 theo `PropertyType`).
- Hạn khóa/tạm ngưng + nhắc rà soát (automation ADR-081).

## 10. Test cases

| Test ID | Tiền điều kiện | Dữ liệu | Các bước | Kết quả mong đợi | Kết quả thực tế | Pass/Fail | Lỗi | Hướng xử lý |
|---|---|---|---|---|---|---|---|---|
| A03-T01 | Căn NOT_RELEASED; pm có lock/status.change (đã xác thực lại) | Căn A-0101 | Khóa; đổi tay SALES → AVAILABLE/HOLD/BOOKED/DEPOSITED/CONTRACT_SIGNED/CANCELLED/SUSPENDED | Tất cả bị từ chối (`PROP_STATUS_TRANSITION_NOT_ALLOWED`/`FORBIDDEN`) | Như mong đợi – `AuditInventoryTests.Audit_inventory_illegal_transitions_suspend_resume_history_and_database_guards` | Pass | – | – |
| A03-T02 | Như trên | pm không có `prop.property.suspend` | POST /suspend | 403 FORBIDDEN | Như mong đợi (cùng test) | Pass | – | – |
| A03-T03 | Người có quyền tạm ngưng | lý do rỗng / thiếu rowVersion / rowVersion cũ | POST /suspend, /resume | 400 VALIDATION_ERROR / 428 / 409 CONCURRENCY_CONFLICT | Như mong đợi (cùng test) | Pass | – | – |
| A03-T04 | Căn NOT_RELEASED | lý do "Tranh chấp ranh giới…" | Tạm ngưng | SUSPENDED, `lockReason` hiển thị; bảng hàng đếm SUSPENDED = 1; lọc `salesStatus=SUSPENDED`; nhãn danh mục "Tạm ngưng giao dịch" | Như mong đợi (cùng test) | Pass | – | – |
| A03-T05 | Căn SUSPENDED | – | Khóa; đổi tay → AVAILABLE; mở bán | Từ chối; mở bán `PROP_RELEASE_FAILED` | Như mong đợi (cùng test) | Pass | – | – |
| A03-T06 | Căn SUSPENDED | Runtime login; admin DB | UPDATE SalesStatus; đặt LockReason = NULL | 230 (DENY); 547 (CHECK) | Như mong đợi (cùng test) | Pass | – | – |
| A03-T07 | Căn SUSPENDED, chưa có giá | lý do | Tiếp tục | NOT_RELEASED (không về AVAILABLE), xóa lý do | Như mong đợi (cùng test) | Pass | – | – |
| A03-T08 | Sau T04, T07 | – | Xem lịch sử SALES, AuditLog, Outbox | 2 dòng lịch sử (mới nhất trước) có lý do, người (`changedBy` = id người tạm ngưng), USER, COMMAND, prop, thời điểm, version tăng; 2 audit SUSPEND/RESUME; 2 sự kiện `Property.StatusChanged` | Như mong đợi (cùng test) | Pass | – | – |
| A03-T09 | 3 căn đã có giá, cổng HOLD, mở bán; quy tắc SAL_HOLD_POLICY | Căn 1 LOCKED, căn 2 SUSPENDED | Nhân viên bán giữ chỗ từng căn | 409 `SAL_PROPERTY_NOT_AVAILABLE`, căn giữ nguyên trạng thái, 0 hold | Như mong đợi – `AuditInventoryTests.Audit_inventory_locked_or_suspended_units_cannot_be_held_and_price_needs_permission` | Pass | – | – |
| A03-T10 | Căn 2 SUSPENDED có giá | lý do | Tiếp tục → giữ chỗ → mở bán → giữ chỗ | READY_FOR_SALE; giữ chỗ bị từ chối; sau mở bán giữ chỗ thành công (HOLD) | Như mong đợi (cùng test) | Pass | – | – |
| A03-T11 | Căn 2 đang HOLD | – | Tạm ngưng; khóa | `PROP_STATUS_TRANSITION_NOT_ALLOWED`, căn vẫn HOLD, hold ACTIVE | Như mong đợi (cùng test) | Pass | – | – |
| A03-T12 | Nhân viên bán không có `prop.pricelist.view` | – | GET giá căn, bảng giá, dòng giá; xem chi tiết/bảng hàng/danh sách | 403 cho giá; JSON chi tiết/bảng hàng/danh sách không có trường giá; pm có quyền thấy giá 4,8 tỷ | Như mong đợi (cùng test) | Pass | – | – |
| A03-T13 | – | Loại OFFICE, WAREHOUSE | Tạo loại sản phẩm | Tạo được, `isResidential = false` | Như mong đợi (test A03-T01..08) | Pass | – | – |
| A03-T14 | Quy tắc thuần | Mọi trạng thái SALES | Chuyển sang SUSPENDED/LOCKED, ra khỏi SUSPENDED, module `sal` không được mở/khóa/tạm ngưng, `prop` không được giả giao dịch, CANCELLED chỉ ra qua chính sách mở bán lại, ràng buộc C01 | Đúng bảng chuyển tiếp | 19/19 – `LandBase.UnitTests.AuditInventoryRulesTests` | Pass | – | – |
| A03-T15 | Hai người giữ chỗ cùng một căn đồng thời | – | 2 POST /sal/holds song song | Đúng 1 thắng, 1 nhận 409 | Như mong đợi – `SalesTests.Holds_quotations_and_deposits_follow_the_rules_and_the_database_serialises_the_property` (chạy lại) | Pass | – | Kiểm thử cạnh tranh mở rộng: A09 |
| A03-T16 | Giữ chỗ hết hạn | Hold ExpiresAt quá hạn | Chạy `HoldExpiryJob` | Hold EXPIRED, căn AVAILABLE | Như mong đợi (cùng test SalesTests, chạy lại) | Pass | – | – |
| A03-T17 | Màn hình chi tiết | Quyền có/không `prop.property.suspend`, căn AVAILABLE/SUSPENDED/HOLD | Render, bấm nút, nhập lý do | Nút chỉ hiện khi có quyền và trạng thái phù hợp; POST đúng `/suspend` với lý do + rowVersion | 3/3 – `web/src/modules/property/pages/PropertySuspend.test.tsx` | Pass | – | – |
| A03-T18 | CSDL thật | Bản sao migrate đầy đủ | Rollback V167 → áp lại V167 → áp lần 2 | CHECK/danh mục/thủ tục về cũ rồi về mới; lần 2 không đổi gì | Như mong đợi (chạy tay bằng sqlcmd trên CSDL tạm `a03_v167`, đã xóa) | Pass | – | – |
| A03-T19 | Mở khóa căn khi cổng đóng / không giá (L2) | – | – | (Đề xuất) bị từ chối | Chưa chạy – hành vi chưa đổi, chờ A03-Q2 | – | L2 | §9 đề xuất |

Hồi quy đã chạy (đều Pass): `ProjectPropertyTests` (5 test), `SalesGatePriceListTests`, `SalesPolicyPaymentPlanTests`,
`SalesTests.Agency_partners_contracts_and_allocations_gate_agency_holds`, `SalesTests.Cancellation_and_unit_swap_go_through_approval_and_close_the_old_deal`,
`AdminGapsTests.Property_import_previews_every_row_then_commits_all_or_nothing_within_the_permission_and_the_tenant`, `MigrationTests` (10),
`SqlServer2014UpgradeTests`, toàn bộ `LandBase.UnitTests` (684) và `LandBase.ArchitectureTests` (10). Web: `npx tsc -b` 0 lỗi, `npx vitest run` 145 tệp / 1 285 test Pass (một lần chạy trước đó `Gallery.test.tsx` quá thời gian do máy tải cao, chạy lại riêng: Pass), `npx vite build` thành công. `node generate.mjs --check`: up to date.

## 11. Giả định / Câu hỏi nghiệp vụ (cho BUSINESS_QUESTIONS.md)

| Mã | Câu hỏi | Giả định đang dùng |
|---|---|---|
| A03-Q1 | Căn đang có giao dịch (đã cọc/ký HĐ) bị tranh chấp/kê biên: có cần "đóng băng" chặn thanh toán, bàn giao, chuyển nhượng không? Ai ra lệnh, ai gỡ? | Chưa làm; chỉ tạm ngưng căn chưa bán |
| A03-Q2 | Mở khóa căn (LOCKED → AVAILABLE) có phải kiểm tra lại cổng mở bán và giá hiệu lực? Khi cổng đóng/bảng giá ngừng, căn đang mở bán có tự về "Sẵn sàng mở bán"? | Giữ hành vi cũ (mở khóa không kiểm tra; giữ chỗ vẫn kiểm tra) |
| A03-Q3 | Khóa/tạm ngưng có thời hạn và nhắc rà soát không? Có cần danh mục lý do (mã) không? | Không hạn, lý do tự do |
| A03-Q4 | Doanh nghiệp có thu tiền giữ chỗ/booking (phiếu đặt chỗ) trước đặt cọc không – theo mô hình doanh nghiệp (A01)? | BQ-12: không thu tiền |
| A03-Q5 | Chuyển nhượng hợp đồng mua bán cho bên thứ ba: quy trình, phí, ai duyệt, xác nhận của chủ đầu tư? (*cần đối chiếu Luật KDBĐS 2023 văn bản gốc*) | Chưa có |
| A03-Q6 | Quỹ căn cho thuê: doanh nghiệp nào dùng, đơn vị cho thuê (căn/sàn/m²), kỳ hạn, giá thuê, đặt cọc thuê? | Chưa có (chỉ OCCUPANCY = LEASED) |
| A03-Q7 | Thuộc tính bắt buộc theo nhóm sản phẩm (đất nền: mặt tiền, chiều sâu, ký hiệu lô; văn phòng: hạng…)? | Dùng trường tùy chỉnh ADR-079 |
| A03-Q8 | Tạm ngưng có cần duyệt hai người (bốn mắt) hay một người có quyền là đủ? | Một người có quyền nhạy cảm, có lý do + lịch sử |

## 12. Yêu cầu cho integrator / agent khác

- **Integrator**: gộp ADR-114 vào `docs/design/00-ADR.md` + dòng README (trong ADR-114); thêm A03-Q1..Q8 vào `BUSINESS_QUESTIONS.md`;
  thêm `SUSPENDED` vào `src/Modules/Reporting/LandBase.Modules.Reporting/StudioCatalogue.cs` (`SalesStatus`) và màu mặc định trong
  `web/src/domain-ui/propertyStatus.ts` (gợi ý: `SUSPENDED: { token: 'red', short: 'TN', icon: PauseCircle, pattern: 'dashed' }`) – hiện hiển thị nhãn danh
  mục với màu trung tính; gán quyền `prop.property.suspend` cho vai trò mẫu (pháp chế dự án / giám đốc kinh doanh) nếu có bộ vai trò mẫu.
- **A05 (Sales)**: `PrepareHoldAsync` đã chặn căn không AVAILABLE – không cần sửa; xem A03-Q1 (đóng băng giao dịch), A03-Q4 (booking có tiền).
- **A09**: test cạnh tranh giữ chỗ chéo module; có thể thêm ca "tạm ngưng song song với giữ chỗ" (một trong hai thắng, căn không vừa HOLD vừa SUSPENDED –
  được đảm bảo bởi UPDLOCK + StatusVersion).
- **A08/A10**: sơ đồ vòng đời quỹ căn cần thêm nhánh AVAILABLE/LOCKED/READY/NOT_RELEASED → SUSPENDED → READY_FOR_SALE|NOT_RELEASED → (Mở bán) AVAILABLE.
- **A01**: chế độ khai thác bán/cho thuê và booking có tiền là cấu hình theo mô hình doanh nghiệp (A03-Q4, Q6).

### Bảng ánh xạ vòng đời yêu cầu → mô hình hiện có

| Trạng thái yêu cầu | Chiều / giá trị LandCore | Ghi chú |
|---|---|---|
| Draft | SALES = NOT_RELEASED | Căn mới luôn ở đây (trigger) |
| Available | SALES = AVAILABLE (READY_FOR_SALE = đã có giá, chờ lệnh mở bán) | Mở bán cần cổng ≥ HOLD + giá hiệu lực |
| Reserved | SALES = HOLD + `sal.Hold` (ExpiresAt) | Hết hạn bởi job mỗi phút |
| Booking Pending | SALES = BOOKED + `sal.Deposit.Status = PENDING_PAYMENT` | Booking = thỏa thuận cọc đã lập, chờ tiền |
| Booking Confirmed | **Khoảng trống**: không có bước booking có tiền tách khỏi cọc (BQ-12) | A03-Q4 |
| Deposit Pending | SALES = BOOKED (cùng Booking Pending) | |
| Deposited | SALES = DEPOSITED (`sal.Deposit` PAID) | |
| Contract Pending | `sal.Transaction.Status = CONTRACT_DRAFTING` (SALES vẫn DEPOSITED) | Trạng thái giao dịch, không phải căn |
| Contracted | SALES = CONTRACT_SIGNED | |
| Payment In Progress | PAYMENT = ON_TRACK / AWAITING_PAYMENT / PARTIALLY_PAID / OVERDUE (FULLY_PAID khi xong) | Do M12 suy ra |
| Transferred | Quyền sở hữu: LEGAL = CERTIFICATE_ISSUED / CERTIFICATE_DELIVERED; chuyển nhượng HĐ cho bên thứ ba: **khoảng trống** | A03-Q5 |
| Handed Over | HANDOVER = HANDED_OVER / HANDED_OVER_WITH_DEFECTS (+ OCCUPANCY = HANDED_OVER) | |
| Cancelled | SALES = CANCELLED (sau hủy), LIQUIDATING (đang thanh lý HĐ) | Mở bán lại chờ BQ-57/78 |
| Locked | SALES = LOCKED (lý do bắt buộc) | |
| Suspended | **SALES = SUSPENDED (mới, ADR-114)** cho căn chưa bán; căn có giao dịch: khoảng trống | A03-Q1 |
