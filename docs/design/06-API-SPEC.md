# 06 – Đặc tả API (Nền tảng + E1–E3)

> Phase 2 – System Design · 16/12/2026 · Căn cứ: `00-ADR.md`, `01-ARCHITECTURE.md` (§5 đường đi request, §6 quy ước), `02-DATA-MODEL.md`
> (thực thể/cột/trạng thái – **nguồn chuẩn**), quy ước API ConBase (`Conbase.Shared`: `ApiResponse`, `AppException`, `ListQuery`;
> `docs/06-api.md`). Đặc tả máy đọc được: `openapi/landbase-e1-e3.yaml` (OpenAPI 3.1, phủ các endpoint trọng yếu của E1–E3).
> Quyền dùng quy ước chung `{schema}.{resource}.{action}` (viết thường), thống nhất với `05-AUTHORIZATION.md`.

## 0. Phạm vi & tương thích với ConBase

| Chủ đề | ConBase | LandBase (tài liệu này) | Lý do |
|---|---|---|---|
| Đường dẫn gốc | `/api/{resource}` | `/api/v1/{module}/{resource}` | Ranh giới module (ADR-003), phiên bản hóa cho cổng ngoài |
| Ngữ cảnh pháp nhân | `X-Company-Id` | `X-Legal-Entity-Id` (+ giá trị `ALL`) | `core.Company` → `core.LegalEntity` (02 §2) |
| Envelope | `{success,data,error{code,message,details},traceId}` | **Giữ nguyên** | Port `ApiResponse`/`ExceptionMiddleware` không đổi |
| Danh sách | `search,status,sort,desc,page,pageSize≤200` → `{items,page,pageSize,total}` | **Giữ nguyên** + bộ lọc khai báo theo endpoint | Port `ListQuery`/`PagedResult` |
| Khóa lạc quan | `rowVersion` trong thân | `rowVersion` trong thân **hoặc** `If-Match`; GET trả `ETag` | Bổ sung chuẩn HTTP, không phá client cũ |
| Ngoài phạm vi dữ liệu | 404 `NOT_FOUND` | **Giữ nguyên** | Không lộ sự tồn tại |
| Mã lỗi | Phần lớn không tiền tố (`TASK_CLOSED`) | Lỗi chung không tiền tố; lỗi nghiệp vụ `MODULE_REASON` | 01 §6 |
| Idempotency | Chỉ trong AI OS / sự kiện | Header `Idempotency-Key` cho POST tạo chứng từ/tiền | 01 §6; mở bán tải cao (R4) |
| Webhook ngân hàng | `/api/integrations/sepay/webhook`, `Authorization: Apikey`, allow-list IP | Giữ hợp đồng SePay + thêm HMAC cho nhà cung cấp hỗ trợ | §1.14 |

Không đổi hành vi của mã port nếu tài liệu này không nói rõ. Các endpoint đợt E4+ (đại lý đầy đủ, marketing, kế toán) chỉ được đặt chỗ nhóm route.

---

## 1. Quy ước chung

### 1.1. Nhóm route và loại người dùng

| Nhóm route | Ai gọi (`UserType`) | Xác thực | Ghi chú |
|---|---|---|---|
| `/api/v1/auth/*`, `/api/v1/security/*` | mọi loại | công khai (đăng nhập) / JWT | Port ConBase Identity |
| `/api/v1/{core,wf,doc,prj,lgl,prop,crm,sal,ctr,col,ai}/*` | `INTERNAL` (và `SYSTEM` nội bộ) | JWT | API nội bộ |
| `/api/v1/agency/*` | `AGENCY` | JWT | Cổng đại lý – E4 (E3 chỉ `me`) |
| `/api/v1/customer/*` | `CUSTOMER` | JWT (+ OTP khi đăng nhập lần đầu) | Cổng khách hàng – E3 chỉ đọc |
| `/api/v1/public/*` | ẩn danh | API key theo nguồn + captcha | Nhận lead |
| `/api/v1/integrations/*` | hệ thống bên ngoài | HMAC / khóa webhook + allow-list | Webhook ngân hàng, ký số |

`UserTypeGate` (01 §5 bước 4) trả **403 `USER_TYPE_FORBIDDEN`** khi gọi sai nhóm. Trong cổng `agency`/`customer`, mọi định danh khách hàng/đối
tác lấy từ phiên (`AppUser.CustomerId/PartnerId`), **không bao giờ nhận từ tham số**; id của đối tượng không thuộc mình → 404.

### 1.2. Định dạng dữ liệu

| Kiểu | JSON | Ví dụ / quy tắc |
|---|---|---|
| Khóa `id` (bigint) | number (int64) | `10234`. Giá trị < 2^53 (an toàn JS) – đảm bảo bởi seed identity |
| Tiền `money` decimal(19,4) | number, tối đa 4 chữ số thập phân | `2350000000`. Client dùng thư viện decimal; máy chủ từ chối > 4 chữ số thập phân (`VALIDATION_ERROR`) |
| `pct` (0–100), `qty` | number | `30`, `68.25` |
| `date` (ngày nghiệp vụ giờ VN) | `"yyyy-MM-dd"` | `"2027-03-31"` |
| `dt` (UTC) | ISO 8601 có `Z` | `"2026-12-16T03:15:20.123Z"`; hạn chót hiển thị theo `Asia/Ho_Chi_Minh` |
| enum | chuỗi VIẾT_HOA đúng như 02 | Client **phải** chịu được giá trị enum mới (không coi là breaking) |
| `json` cột | object/array | `attributes`, `factors`, `detail` |
| `rowVersion` | chuỗi base64 của `rowversion` | `"AAAAAAAAB9E="` |
| Tên trường | camelCase của tên cột 02 | `PriceExVat` → `priceExVat`; cột `*Enc/*Hash` **không bao giờ** xuất hiện ở API |

### 1.3. Envelope

```json
{ "success": true,  "data": { "...": "..." }, "error": null, "traceId": "00-4bf92f35...-01" }
{ "success": false, "data": null,
  "error": { "code": "SAL_PROPERTY_NOT_AVAILABLE", "message": "Căn A-12-05 đang được giữ chỗ.",
             "details": { "propertyId": ["Trạng thái hiện tại: HOLD"] } },
  "traceId": "00-4bf92f35...-01" }
```
- `details`: `{ trường: [thông điệp…] }` (giữ kiểu ConBase `IReadOnlyDictionary<string,string[]>`); với import/kiểm tra nhiều dòng, chi
  tiết nằm trong `data` của tài nguyên báo cáo (§1.12), không nhồi vào `details`.
- `traceId` = W3C trace id (OpenTelemetry), cũng trả ở header `traceparent`. 5xx chỉ trả `INTERNAL_ERROR` + `traceId`, không lộ ngoại lệ.
- 201 cho tạo mới (kèm `Location`), 202 cho thao tác bất đồng bộ, 200 cho còn lại; 204 **không dùng** (luôn có envelope).

### 1.4. Phân trang, sắp xếp, lọc

`GET …?page=1&pageSize=20&sort=<khóa>&desc=true&search=<chuỗi>&status=A,B&<bộ lọc khai báo>`
- `pageSize` mặc định 20, tối đa 200 (lưới giỏ hàng dùng endpoint riêng §3.7, không phân trang theo dòng). `page` ≥ 1.
- `sort` chỉ nhận khóa trong **whitelist của endpoint** (OpenAPI liệt kê dạng enum); khóa lạ → dùng mặc định (hành vi ConBase, không lỗi).
- Bộ lọc: tên tham số = camelCase cột; đa giá trị bằng dấu phẩy (`salesStatus=AVAILABLE,LOCKED`); khoảng dùng hậu tố `From/To`
  (`dueDateFrom`, `netAreaM2From`); boolean `true/false`. Tham số không khai báo bị bỏ qua.
- Kết quả: `{ items, page, pageSize, total }`. `total` là số bản ghi **trong phạm vi** của người gọi.
- Xuất tệp: `GET …/export?<cùng bộ lọc>` → 202 operation (§1.12), có quyền riêng `*.export` và step-up với dữ liệu khách hàng.

### 1.5. Header

| Header | Chiều | Bắt buộc | Ý nghĩa |
|---|---|---|---|
| `Authorization: Bearer <jwt>` | req | trừ `public`/`integrations` | Access token 15 phút (port ConBase); refresh qua cookie HttpOnly |
| `X-Legal-Entity-Id` | req | khuyến nghị; bắt buộc với lệnh ghi khi người dùng thuộc > 1 pháp nhân | Id pháp nhân làm việc; `ALL` chỉ cho GET và chỉ khi có quyền `core.legalentity.group_view`. Thiếu → pháp nhân mặc định (`UserLegalEntity.IsDefault`). Không là thành viên → 403 `LEGAL_ENTITY_FORBIDDEN`; `ALL` ở lệnh ghi → 400 `LEGAL_ENTITY_REQUIRED` |
| `Idempotency-Key` | req | theo cột "Idem." của §3 | §1.6 |
| `If-Match` | req | thay thế `rowVersion` trong thân | §1.7 |
| `Accept-Language` | req | không | `vi` (mặc định), `en` – chỉ ảnh hưởng `error.message` |
| `X-Request-Id` | req/res | không | Id của client, được ghi log cạnh `traceId` |
| `ETag` | res | GET tài nguyên đơn | `"<rowVersion base64>"` |
| `Idempotent-Replayed: true` | res | khi phát lại | §1.6 |
| `Retry-After` | res | 429/503 | giây |
| `Deprecation`, `Sunset`, `Link` | res | endpoint sắp bỏ | §1.11 |
| `X-Api-Key`, `X-Captcha-Token` | req | `public/*` | §3.9.2 |
| `X-LB-Signature`, `X-LB-Timestamp` | req | `integrations/*` HMAC | §1.14 |

Thứ tự kiểm tra pháp nhân với lệnh trên tài nguyên có sẵn: pháp nhân lấy **từ tài nguyên** (vd `Project.LegalEntityId`); nếu header chỉ
một pháp nhân khác → tài nguyên coi như ngoài ngữ cảnh → 404. Lệnh tạo mới suy pháp nhân từ dự án/giao dịch cha theo cùng quy tắc.

### 1.6. Idempotency (POST tạo chứng từ / tiền)

**Phạm vi áp dụng.** Bắt buộc (`B`) cho mọi POST tạo chứng từ có số (`INumbering`) hoặc làm thay đổi tiền/trạng thái sản phẩm: giữ chỗ, báo
giá, đặt cọc, hủy, đổi căn, chuyển nhượng, HĐ từ giao dịch, yêu cầu ký, phiếu thu, phân bổ, đảo phân bổ, VA, lãi chậm trả, miễn giảm, import
commit, nhận lead công khai. Tùy chọn (`O`) cho lệnh chuyển trạng thái có `rowVersion` (đã tự chống lặp). Thiếu khi bắt buộc → **428
`IDEMPOTENCY_KEY_REQUIRED`**.

**Định dạng.** 16–64 ký tự `[A-Za-z0-9_-]`, khuyến nghị UUID v4 sinh **một lần cho mỗi ý định người dùng** (bấm "Giữ chỗ") và dùng lại khi
retry do mạng/timeout.

**Lưu trữ.** Bảng mới `core.IdempotencyRecord` (loại `log`, *bổ sung vào 02*): `TenantId, UserId, IdemKey str64, Method str10,
RouteTemplate str200, RequestHash bin32, Status enum(IN_PROGRESS,COMPLETED), ResponseStatus smallint?, ResponseBodyJson json?,
ResourceType code?, ResourceId id?, CreatedAt, CompletedAt dt?, ExpiresAt dt`. Unique `(TenantId, UserId, IdemKey)`.
`RequestHash` = SHA-256 của `Method + RouteTemplate + giá trị route + X-Legal-Entity-Id + thân JSON chuẩn hóa` (multipart: băm SHA-256 nội
dung tệp + các trường form). Thân phản hồi lưu **không** chứa giá trị PII đã giải mã (endpoint reveal không dùng idempotency).

**Thuật toán (trong `IdempotencyFilter` + `IUnitOfWork`).**
1. Mở UoW; `INSERT … (IN_PROGRESS)`. Nhờ unique index, request trùng khóa **đồng thời** sẽ chờ khóa của request đầu (lock timeout 5 s).
2. Va chạm khóa → đọc bản ghi: `COMPLETED` & cùng `RequestHash` → **phát lại** đúng mã HTTP + thân đã lưu, header `Idempotent-Replayed: true`,
   `traceId` mới; khác `RequestHash` → 422 `IDEMPOTENCY_KEY_REUSED`; còn `IN_PROGRESS` sau timeout → 409 `IDEMPOTENCY_IN_PROGRESS` (client
   retry sau `Retry-After: 2`).
3. Thành công: cập nhật `COMPLETED` + phản hồi **trong cùng transaction** với nghiệp vụ và outbox → hoặc cả hai cùng có, hoặc không có gì.
4. Lỗi nghiệp vụ tất định (400/404/409/422): rollback nghiệp vụ, rồi ghi bản ghi `COMPLETED` với phản hồi lỗi trong transaction ngắn riêng
   ⇒ retry nhận lại cùng lỗi (vd giữ chỗ thua cuộc luôn trả `SAL_PROPERTY_NOT_AVAILABLE`). Lỗi 401/403/429/5xx: không lưu ⇒ được thử lại.
5. Thời hạn lưu: 24 h; chứng từ tiền (`col.*`, `sal.deposits`, `sal.cancellations`) 7 ngày. Job `IdempotencyCleanup` xóa bản hết hạn
   (principal job có quyền DELETE riêng trên bảng này).

Khác biệt với chống trùng ở tầng dữ liệu: Idempotency bảo vệ **request lặp của cùng người dùng**; còn tranh chấp giữa người dùng khác nhau do
ràng buộc unique + khóa hàng (§4.1). Lead nhập từ nguồn ngoài còn có unique `(ExternalSource, ExternalRef)` (02 §6).

### 1.7. Đồng thời: ETag / RowVersion

- GET tài nguyên đơn trả `ETag: "<rowVersion>"` và trường `rowVersion` trong thân.
- PUT và mọi lệnh chuyển trạng thái trên bảng có `RowVersion` **bắt buộc** gửi `rowVersion` (thân) hoặc `If-Match`; thiếu → 428
  `ROW_VERSION_REQUIRED`; cả hai cùng có mà khác nhau → 400 `VALIDATION_ERROR`.
- Lệch phiên bản → **409 `CONCURRENCY_CONFLICT`** (không dùng 412 – giữ tương thích ConBase/01 §6). Client tải lại rồi hỏi người dùng.
- Lệnh tác động lên tài nguyên "cha" kiểm tra `rowVersion` của cha (vd phân bổ phiếu thu dùng `rowVersion` của phiếu thu; cập nhật dòng
  bảng giá dùng `rowVersion` của `PriceListVersion`).
- Tài nguyên bất biến (phiên bản `APPROVED/ACTIVE`, bảng `log`) không có PUT; cố sửa → 422 `IMMUTABLE_RECORD`.

### 1.8. Quyền, phạm vi dữ liệu, 403 và 404

| Tình huống | Kết quả |
|---|---|
| Không có mã quyền chức năng (vd không có `sal.transaction.hold`) | 403 `FORBIDDEN` |
| Có quyền nhưng tài nguyên ngoài phạm vi (dự án/pháp nhân/đại lý/chủ sở hữu khác) hoặc thuộc tenant khác | **404 `NOT_FOUND`** – cùng thông điệp như không tồn tại |
| Danh sách | Lọc im lặng theo phạm vi; `total` chỉ đếm phần thấy được |
| Tham chiếu ngoài phạm vi trong thân lệnh (vd `customerId` không thấy được) | 404 kèm `details.{field}` |
| Thao tác nhạy cảm chưa step-up (§1.9) | 403 `STEP_UP_REQUIRED` |
| Người lập tự duyệt / vi phạm ma trận SoD | 422 `SELF_APPROVAL_FORBIDDEN` / `SOD_VIOLATION` |

Cột "Quyền" ở §3 là mã chức năng tối thiểu; phạm vi và chính sách trường đặc tả ở `05-AUTHORIZATION.md`. Lệnh duyệt (`…/approve`,
`…/reject`) là lối tắt của `POST /api/v1/wf/tasks/{taskId}/act` cho nhiệm vụ đang chờ **chính người gọi** trên chứng từ đó; không có nhiệm vụ
→ 422 `WF_NO_PENDING_TASK`.

### 1.9. Dữ liệu nhạy cảm & step-up

- Mặc định API trả `*Masked` (02 §1.2). Trường phân loại `PII`, `PRICING_UNRELEASED`, `FINANCIAL_CONFIDENTIAL` bị serializer che (`null` +
  `maskedFields: [...]` trong thân) khi người gọi thiếu quyền tương ứng.
- Xem giá trị đầy đủ chỉ qua endpoint **reveal** riêng (§3.9.1): cần `crm.customer.pii.view` + step-up còn hiệu lực
  (`POST /api/v1/security/step-up`, mặc định 5 phút – port ConBase) + lý do; ghi `AuditLog` hành động `PII_REVEAL` gồm trường, lý do,
  `traceId`; phản hồi `Cache-Control: no-store`. Giới hạn 20 lần/giờ/người dùng (429 `CRM_PII_REVEAL_LIMIT`).
- Step-up cũng bắt buộc cho: duyệt bảng giá/chính sách, duyệt HĐ, xác nhận cổng mở bán, hoàn tiền/miễn giảm, đảo phân bổ, xuất danh sách
  khách hàng, quản lý API key nguồn lead.

### 1.10. Giới hạn tần suất (Redis, cửa sổ trượt)

| Nhóm | Giới hạn mặc định (cấu hình theo tenant) | Khóa |
|---|---|---|
| `auth` (login, MFA, quên mật khẩu) | 10/phút | IP + tên đăng nhập |
| API nội bộ | 600/phút | người dùng |
| `sal/holds` POST | 30/phút | người dùng (mở bán: chống bot) |
| `public/crm/leads` | 60/phút/khóa nguồn; 5/giờ cho cùng SĐT băm; 20/phút/IP | API key, `PhoneHash`, IP |
| PII reveal | 20/giờ | người dùng |
| Import/xuất | 3 thao tác chạy đồng thời | tenant |
| `integrations/*` | 600/phút | kết nối ngân hàng |
| AI chat | theo hạn mức token của tenant (09) | người dùng |

Vượt → 429 `RATE_LIMITED` + `Retry-After`.

### 1.11. Phiên bản hóa & ngừng hỗ trợ

- Phiên bản **chính** trên URI (`/api/v1`). Trong một phiên bản chỉ thay đổi **bổ sung**: thêm endpoint, thêm trường phản hồi, thêm tham số
  tùy chọn, thêm giá trị enum, thêm mã lỗi. Client phải bỏ qua trường lạ và chịu được enum mới.
- Breaking (đổi/bỏ trường, đổi kiểu, đổi ngữ nghĩa, thêm tham số bắt buộc) → `/api/v2/...` cho **riêng nhóm route bị ảnh hưởng**; v1 chạy
  song song tối thiểu **6 tháng** với nhóm `agency/customer/public/integrations` (SPA nội bộ phát hành cùng API nên 1 đợt release là đủ).
- Endpoint sắp bỏ trả `Deprecation: @<unix-epoch>` (RFC 9745), `Sunset: <HTTP-date>` (RFC 8594), `Link: <…/docs/deprecations#id>;
  rel="deprecation"`. Sau `Sunset` → 410 `API_VERSION_SUNSET`.
- `openapi/landbase-e1-e3.yaml` có `info.version` semver; CI so sánh với bản trước (oasdiff) và **chặn** thay đổi breaking trong cùng v1.
- Sự kiện tích hợp có `EventVersion` riêng (01 §6), không gắn với phiên bản URI.

### 1.12. Thao tác bất đồng bộ (import, xuất, chạy lãi)

`POST` trả **202** `{ operationId, status, statusUrl }` + `Location: /api/v1/core/operations/{operationId}`.
`GET /api/v1/core/operations/{id}` → `{ id, kind, status: QUEUED|RUNNING|SUCCEEDED|PARTIALLY_SUCCEEDED|FAILED|CANCELLED, progress{done,total},
resultSummary, resultResourceType, resultResourceId, reportDocumentId?, error? }`. Chỉ người tạo hoặc `core.operation.view` xem được (khác → 404).
Báo cáo kiểm tra import: `GET …/imports/{importId}/report?severity=ERROR&page=` → dòng `{ rowNo, key, field, severity: ERROR|WARNING,
code, message }`; tải Excel đánh dấu lỗi: `…/report/download`. Bảng lưu `core.ImportJob`/`core.Operation` (*bổ sung vào 02*; ConBase có
`ImportBatch` tương tự ở một số phân hệ).

Quy ước import hai bước: (1) `mode=VALIDATE` – tải tệp, kiểm tra toàn bộ, không ghi nghiệp vụ, trả `importId`; (2) `mode=COMMIT` +
`importId` (không tải lại tệp) – chỉ chạy khi lần kiểm tra không có `ERROR`, ghi **tất cả hoặc không gì** trong một transaction (tối đa
5.000 dòng/tệp; lớn hơn → chia tệp). Tệp mẫu: `GET …/imports/template`.

### 1.13. SSE cho AI chat

- `POST /api/v1/ai/conversations/{id}/messages` với `Accept: text/event-stream` → luồng SSE (`Content-Type: text/event-stream`,
  `Cache-Control: no-store`, `X-Accel-Buffering: no`). Không `Accept` SSE → 202 `{runId}` và đọc kết quả qua `GET /api/v1/ai/runs/{runId}`.
- Client dùng `fetch` + `ReadableStream` (không dùng `EventSource` vì cần header `Authorization`, `X-Legal-Entity-Id`).
- Sự kiện (`event:` / `data:` JSON / `id:` tăng dần theo run):

| `event` | `data` |
|---|---|
| `run.started` | `{runId, agentCode, model}` |
| `message.delta` | `{text}` – phần văn bản tăng dần |
| `tool.call` | `{toolCode, argsSummary}` (đã che PII) |
| `tool.result` | `{toolCode, status, rowCount, citations[]}` – **không** chứa dữ liệu thô |
| `approval.required` | `{proposalId, actionCode, summary}` – hành động L3+ chờ duyệt ở Approval Center |
| `grounding.removed` | `{sentences}` – câu có số không được công cụ chứng minh bị loại (P1 AI_ARCHITECTURE) |
| `run.completed` | `{runId, usage{inputTokens,outputTokens,costVnd}, finishReason}` |
| `error` | `{code, message}` – vd `AI_PROVIDER_UNAVAILABLE`, `AI_QUOTA_EXCEEDED`, `AI_POLICY_BLOCKED` |

- Nhịp tim: dòng chú thích `: ping` mỗi 15 s. Mất kết nối → `GET /api/v1/ai/runs/{runId}/events` với `Last-Event-ID` để phát lại phần
  còn thiếu (lưu 1 giờ). Run vẫn chạy tới hết khi client ngắt; hủy: `POST /api/v1/ai/runs/{runId}/cancel`.
- Mọi lỗi trước khi bắt đầu luồng trả envelope JSON bình thường (401/403/429…). Chi tiết: `09-AI-PLATFORM-DESIGN.md`.

### 1.14. Webhook vào (ngân hàng, ký số)

| Biện pháp | Quy định |
|---|---|
| Đường dẫn | `POST /api/v1/integrations/banks/{providerCode}/webhooks/{connectionKey}` – `connectionKey` là định danh ngẫu nhiên công khai của `pay.BankConnection` (không phải id) |
| Xác thực | Theo khả năng nhà cung cấp: (a) **HMAC-SHA256** `X-LB-Signature: v1=<hex(HMAC(secret, timestamp + "." + rawBody))>` + `X-LB-Timestamp` (lệch ≤ 300 s, chống phát lại); (b) SePay: `Authorization: Apikey <khóa>` (hợp đồng ConBase V052). So sánh hằng thời gian; khóa lưu mã hóa AES-GCM, chỉ trả một lần khi tạo, xoay vòng có thời gian chồng 24 h |
| Allow-list IP | Theo kết nối (`WebhookAllowedIps`), kiểm tra sau reverse proxy với `ForwardedHeaders` tin cậy; sai → 403 |
| Giới hạn | Thân ≤ 64 KB, JSON/form, độ sâu ≤ 8; rate-limit theo kết nối; **không log thân và khóa** |
| Lưu & chống trùng | Ghi nguyên văn (đã che số tài khoản đối ứng) vào `pay.BankWebhookEvent` U(`BankConnectionId, ExternalId`) **trước khi** xử lý; trùng → 200 `duplicate` |
| Phản hồi | Nhanh (< 2 s), không chờ phân bổ: `200 {"success":true,"message":"stored"|"duplicate"}`; lỗi theo bảng ConBase (400/401/403/409/422/429) với `{"success":false}`. Webhook **không** dùng envelope chuẩn vì hợp đồng của nhà cung cấp |
| Xử lý | Worker (outbox `BankWebhook.Received`) → dòng sao kê → ghép VA/nội dung → phiếu thu → gợi ý phân bổ (§4.3) |
| Đối soát | Job lấy bù (pull) theo lịch vẫn chạy; webhook chỉ là đường nhanh |

Webhook ký số (`/api/v1/integrations/esign/{providerCode}/callbacks`) theo cùng nguyên tắc; trạng thái `SignatureRequest` chỉ đổi sau khi
gọi ngược API nhà cung cấp để xác minh (không tin thân callback). Chi tiết nhà cung cấp: BQ-40.

---

## 2. Danh mục mã lỗi

### 2.1. Lỗi chung (không tiền tố – tương thích ConBase)

| Mã | HTTP | Ý nghĩa |
|---|---|---|
| `VALIDATION_ERROR` | 400 | Dữ liệu vào sai; `details` theo trường |
| `LEGAL_ENTITY_REQUIRED` | 400 | Lệnh ghi với `X-Legal-Entity-Id: ALL` hoặc không xác định được pháp nhân |
| `UNAUTHORIZED` | 401 | Thiếu/sai/hết hạn token, phiên bị thu hồi |
| `FORBIDDEN` | 403 | Thiếu quyền chức năng |
| `USER_TYPE_FORBIDDEN` | 403 | Gọi nhóm route không dành cho `UserType` của mình |
| `LEGAL_ENTITY_FORBIDDEN` | 403 | Không là thành viên pháp nhân trong header |
| `STEP_UP_REQUIRED` | 403 | Cần xác thực lại (port ConBase) |
| `MFA_ENROLLMENT_REQUIRED` | 403 | Chính sách bắt buộc MFA cho nhóm quyền (port) |
| `NOT_FOUND` | 404 | Không tồn tại **hoặc ngoài phạm vi** |
| `CONFLICT` | 409 | Xung đột chung (trùng mã…) |
| `CONCURRENCY_CONFLICT` | 409 | `rowVersion` lệch |
| `IDEMPOTENCY_IN_PROGRESS` | 409 | Request cùng khóa đang xử lý |
| `API_VERSION_SUNSET` | 410 | Endpoint đã ngừng |
| `PAYLOAD_TOO_LARGE` | 413 | Tệp/thân quá lớn |
| `UNSUPPORTED_MEDIA_TYPE` | 415 | Loại tệp không cho phép (kiểm tra magic bytes, ZipGuard) |
| `INVALID_TRANSITION` | 422 | Chuyển trạng thái không hợp lệ từ trạng thái hiện tại |
| `IMMUTABLE_RECORD` | 422 | Sửa bản ghi đã duyệt/bất biến |
| `IDEMPOTENCY_KEY_REUSED` | 422 | Cùng khóa, khác nội dung |
| `RULE_NOT_CONFIGURED` | 422 | Không có quy tắc hiệu lực cho mã/phạm vi/ngày (ADR-005); `details.ruleCode` |
| `NO_APPROVER` | 422 | Workflow không tìm được người duyệt (port) |
| `SELF_APPROVAL_FORBIDDEN` · `SOD_VIOLATION` | 422 | Người lập tự duyệt · vi phạm ma trận SoD |
| `PERIOD_CLOSED` | 422 | Ngày chứng từ thuộc kỳ đã khóa (port) |
| `ROW_VERSION_REQUIRED` · `IDEMPOTENCY_KEY_REQUIRED` | 428 | Thiếu điều kiện tiên quyết |
| `RATE_LIMITED` | 429 | Vượt giới hạn |
| `INTERNAL_ERROR` | 500 | Lỗi không lường trước (chỉ `traceId`) |
| `UPSTREAM_UNAVAILABLE` | 503 | Dịch vụ ngoài lỗi, không có gì bị thay đổi (port `UpstreamException`) |

### 2.2. Lỗi theo module

| Tiền tố | Mã | HTTP | Ý nghĩa |
|---|---|---|---|
| AUTH | `AUTH_INVALID_CREDENTIALS`, `AUTH_ACCOUNT_LOCKED`, `AUTH_MFA_REQUIRED`, `AUTH_MFA_FAILED`, `AUTH_REFRESH_REUSED` | 401/423/401/401 | Port ConBase (đổi tên có tiền tố; giữ bảng ánh xạ mã cũ trong SharedKernel) |
| CORE | `CORE_LEGAL_ENTITY_CODE_DUPLICATE`, `CORE_TAX_CODE_DUPLICATE` | 409 | Trùng mã/MST pháp nhân |
| CORE | `CORE_OWNERSHIP_OVERLAP` | 422 | Chồng hiệu lực tỷ lệ sở hữu |
| CORE | `CORE_SIGNING_AUTHORITY_INVALID` | 422 | Không có ủy quyền ký hiệu lực cho phạm vi/số tiền |
| RULE | `RULE_SCHEMA_INVALID` | 400 | `valueJson` không khớp `ValueSchemaJson` |
| RULE | `RULE_SCOPE_NOT_ALLOWED` | 422 | Phạm vi không nằm trong `AllowedScopes` |
| RULE | `RULE_VERSION_OVERLAP` | 422 | Chồng hiệu lực với phiên bản đã duyệt cùng phạm vi |
| WF | `WF_TASK_CLOSED`, `WF_NO_PENDING_TASK`, `WF_DELEGATION_OVERLAP` | 409/422/409 | Port (`TASK_CLOSED`, `DELEGATION_OVERLAP`) |
| WF | `WF_NOT_CONFIGURED`, `WF_DEFINITION_AMBIGUOUS`, `WF_NO_APPROVER`, `WF_NO_APPLICABLE_STEP`, `WF_DELEGATE_NOT_ALLOWED`, `WF_ALREADY_PENDING` | 422 (…`PENDING` 409) | Mới (sprint 3, ADR-011): không có chuỗi duyệt/người duyệt mặc định |
| AI | `AI_DISABLED`, `AI_PROFILE_NOT_CONFIGURED`, `AI_DATA_POLICY_NOT_CONFIGURED`, `AI_DATA_CLASS_NOT_ALLOWED`, `AI_NO_ALLOWED_MODEL`, `AI_BUDGET_NOT_CONFIGURED`, `AI_BUDGET_EXCEEDED`, `AI_BUDGET_CURRENCY_MISMATCH`, `AI_BUDGET_CURRENCY_LOCKED`, `AI_PII_BLOCKED`, `AI_CONVERSATION_CLOSED` | 422 | Mới (sprint 5): cấu hình AI đóng khi thiếu (ADR-012) |
| AI | `AI_PROVIDER_UNAVAILABLE`, `AI_PROVIDER_ERROR` | 503 | Nhà cung cấp lỗi sau khi đã thử chuỗi dự phòng / lỗi không dự phòng; không có gì bị thay đổi |
| DOC | `DOC_FILE_TYPE_NOT_ALLOWED`, `DOC_VIRUS_DETECTED` | 415/422 | Tệp bị từ chối (`DOC_VIRUS_DETECTED` dành cho khi nối máy quét) |
| DOC | `DOC_LINK_INVALID`, `DOC_ARCHIVED`, `DOC_CONTENT_MISSING` | 403/422/503 | Mới (sprint 4): link tải sai/hết hạn; tài liệu đã lưu trữ; tệp không đọc được trong kho |
| PRJ | `PRJ_HAS_PROPERTIES`, `PRJ_SUBDIVISION_CYCLE`, `PRJ_MILESTONE_SAME_CONFIRMER` | 422 | Xóa dự án có SP; cây vòng; người báo = người xác nhận mốc |
| LGL | `LGL_DOCUMENT_NOT_VERIFIED` | 422 | Văn bản căn cứ chưa `VERIFIED` |
| LGL | `LGL_GATE_REQUIREMENTS_UNMET` | 422 | Còn yêu cầu chưa `SATISFIED/NOT_APPLICABLE` ở mức ≤ L; `details` liệt kê |
| LGL | `LGL_GATE_SAME_CONFIRMER` | 422 | Người xác nhận = người chuẩn bị |
| LGL | `LGL_GATE_DECISION_PENDING` | 409 | Đã có quyết định cổng đang chờ duyệt |
| PROP | `PROP_CODE_DUPLICATE` | 409 | Trùng `PropertyCode` trong dự án |
| PROP | `PROP_STATUS_LOCKED`, `PROP_HAS_ACTIVE_TRANSACTION`, `PROPERTY_LOCKED` (LD-042) | 422 | Khóa/sửa SP đang có giao dịch hiệu lực |
| PROP | `PROP_STATUS_TRANSITION_NOT_ALLOWED` | 422 | Chiều/chuyển trạng thái không được cấu hình là `COMMAND` (chỉ hệ thống suy ra) hoặc không có trong `status-config/transitions` |
| PROP | `PROP_STATUS_CONFLICT` | 409 | Chuyển trạng thái vi phạm ràng buộc liên chiều (vd `handover=HANDED_OVER` khi `payment≠FULLY_PAID` theo cấu hình); `details.constraintCode` |
| HDO | `HDO_*` | – | Bàn giao & bảo hành (M21) – danh mục ở `10-PROPERTY-LIFECYCLE-HANDOVER.md` |
| PROP | `PROP_IMPORT_HAS_ERRORS`, `PROP_IMPORT_EXPIRED` | 422 | Commit khi còn lỗi / bản kiểm tra hết hạn (24 h) |
| PROP | `PROP_PRICE_NOT_ACTIVE` | 422 | SP không có dòng giá trong phiên bản `ACTIVE` |
| PROP | `PROP_PRICELIST_ACTIVE_EXISTS`, `PROP_PRICELIST_EMPTY`, `PROP_PRICE_LINE_INVALID` | 422 | Vi phạm quy tắc phiên bản/dòng giá |
| PROP | `PROP_POLICY_CONFLICT` | 422 | Chính sách cùng `StackGroup` không cộng dồn |
| PROP | `PROP_PAYMENT_PLAN_CAP_EXCEEDED` | 422 | Mẫu lịch vượt `COL_PAYMENT_CAPS` |
| CRM | `CRM_DUPLICATE_SUSPECTED` | 409 | Tạo khách/lead trùng khóa (SĐT/giấy tờ); `details.candidates` chỉ chứa id thấy được |
| CRM | `CRM_CUSTOMER_PROTECTED` | 409 | Khách đang được bảo vệ cho sale/đại lý khác (`CRM_CUSTOMER_PROTECTION`, BQ-30) |
| CRM | `CRM_MERGE_NOT_ALLOWED` | 422 | Gộp khách đã có giao dịch ở pháp nhân không thấy được / đã `ANONYMIZED` |
| CRM | `CRM_CONSENT_REQUIRED` | 422 | Thiếu đồng ý cho mục đích xử lý (BQ-31) |
| CRM | `CRM_PII_REVEAL_LIMIT` | 429 | Vượt hạn mức xem PII |
| CRM | `CRM_IMPORT_HAS_ERRORS` | 422 | Commit import lead khi còn lỗi |
| CRM | `CRM_CAPTCHA_FAILED`, `CRM_SOURCE_KEY_INVALID` | 400/401 | Intake công khai |
| SAL | `SAL_PROPERTY_NOT_AVAILABLE` | 409 | SP không ở `statuses.sales = AVAILABLE` (đã có giao dịch hiệu lực / khóa / chưa mở bán) – kể cả khi thua tranh chấp |
| SAL | `SAL_SALES_GATE_CLOSED` | 422 | Phân khu chưa mở tới mức cần (HOLD/DEPOSIT/CONTRACT) |
| SAL | `SAL_HOLD_LIMIT_EXCEEDED` | 422 | Vượt `maxActivePerSale/Agency` |
| SAL | `SAL_HOLD_EXPIRED`, `SAL_HOLD_NOT_ACTIVE` | 422 | Giữ chỗ hết hạn/không còn hiệu lực |
| SAL | `SAL_FOREIGN_NOT_ELIGIBLE` | 422 | Khách nước ngoài không đủ điều kiện (`SAL_FOREIGN_OWNERSHIP`) |
| SAL | `SAL_QUOTATION_EXPIRED`, `SAL_QUOTATION_STALE_PRICE` | 422 | Quá `ValidUntil` / phiên bản giá hoặc chính sách đã thay |
| SAL | `SAL_DISCOUNT_APPROVAL_REQUIRED` | 422 | Phát hành báo giá vượt ngưỡng mà chưa duyệt |
| SAL | `SAL_QUOTATION_NO_TRANSACTION` | 422 | Chấp nhận báo giá không gắn giao dịch hiệu lực của khách |
| SAL | `SAL_DEPOSIT_EXCEEDS_POLICY`, `SAL_PARTY_SHARE_INVALID` | 422 | Vượt `SAL_DEPOSIT_POLICY`; tổng sở hữu ≠ 100 |
| SAL | `SAL_REFUND_EXCEEDS_COLLECTED` | 422 | Hoàn + phạt > đã thu |
| CTR | `CTR_CONTRACT_EXISTS` | 409 | Đã có HĐ chưa hủy cùng loại cho giao dịch |
| CTR | `CTR_NO_ACCEPTED_QUOTATION` | 422 | Giao dịch chưa có báo giá `ACCEPTED` |
| CTR | `CTR_TEMPLATE_NOT_APPROVED`, `CTR_TEMPLATE_MERGE_FAILED` | 422 | Mẫu chưa duyệt/hết hiệu lực; thiếu trường trộn |
| CTR | `CTR_CHECKS_FAILED`, `CTR_CHECKS_OUTDATED` | 422 | Còn kết quả `FAIL` / kiểm tra chưa chạy trên phiên bản hiện hành |
| CTR | `CTR_SIGNER_NOT_AUTHORIZED` | 422 | Người ký không có `SigningAuthority` hiệu lực |
| CTR | `CTR_ESIGN_PROVIDER_ERROR` | 503 | Lỗi nhà cung cấp ký số |
| COL | `COL_CAP_EXCEEDED` | 422 | Lịch vượt trần thu (`COL_PAYMENT_CAPS`) |
| COL | `COL_ALLOCATION_EXCEEDS_RECEIPT` | 422 | Σ phân bổ > số tiền chưa phân bổ của phiếu thu |
| COL | `COL_ALLOCATION_EXCEEDS_OUTSTANDING` | 409 | Phân bổ > còn phải thu của đợt (điều kiện `UPDATE … WHERE` thất bại do người khác phân bổ trước) |
| COL | `COL_INSTALLMENT_NOT_PAYABLE` | 422 | Đợt `CANCELLED/WAIVED` hoặc khác giao dịch của phiếu thu |
| COL | `COL_RECEIPT_NOT_CONFIRMED` | 422 | Phiếu thu chưa xác nhận (dòng sao kê chưa đối chiếu) |
| COL | `COL_VA_ALREADY_ACTIVE` | 409 | Giao dịch đã có VA hoạt động trên kết nối |
| COL | `COL_INTEREST_RUN_OVERLAP` | 409 | Đã có lần chạy lãi cho kỳ/đợt |
| COL | `COL_WAIVER_EXCEEDS_OUTSTANDING` | 422 | Miễn giảm > còn lại |
| PAY/INT | `INT_SIGNATURE_INVALID`, `INT_TIMESTAMP_SKEW`, `INT_IP_NOT_ALLOWED` | 401/401/403 | Webhook (thân phản hồi theo hợp đồng nhà cung cấp) |
| AI | `AI_PROVIDER_UNAVAILABLE`, `AI_QUOTA_EXCEEDED`, `AI_POLICY_BLOCKED` | 503/429/422 | Xem 09 |

| AGY | `AGY_COMMISSION_POLICY_AMBIGUOUS`, `AGY_COMMISSION_STATEMENT_DISPUTED`, `AGY_PAYEE_PROFILE_REQUIRED`, `AGY_COMMISSION_INVOICE_REQUIRED`, `AGY_COMMISSION_EMPLOYEE_EXPORT_ONLY` | 422 | ADR-076/080: hai chính sách cùng ưu tiên trùng phạm vi; bảng kê đang bị đại lý khiếu nại; thiếu hồ sơ thuế người nhận; ghi đã chi khi chưa có hóa đơn (doanh nghiệp) / người nhận là nhân viên (chỉ xuất HROnline) |
| RPT | `RPT_DASHBOARD_EXISTS`, `RPT_DASHBOARD_NOT_OWNER`, `RPT_TEMPLATE_NO_DATASET`, `RPT_CALC_OVERFLOW` | 409/403/422/422 | ADR-077/078: trùng tên dashboard của mình; sửa dashboard của người khác; mẫu không còn bộ dữ liệu nào người dùng được xem; phép tính tràn số |
| CF | `CF_PII_NOT_ALLOWED`, `CF_TYPE_LOCKED`, `CF_OPTION_IN_USE` | 422 | ADR-079: mã / nhãn trường giống dữ liệu cá nhân; đổi kiểu trường đã có giá trị; bỏ lựa chọn đang dùng |
| AUTOMATION | `AUTOMATION_ACTION_NOT_ALLOWED`, `AUTOMATION_SCOPE_FIXED`, `AUTOMATION_VERSION_SUBMITTED`, `SOD_VIOLATION` | 422 (`SOD_VIOLATION` 409) | ADR-081: hành động cấm (duyệt, đổi giá, ghi sổ, chuyển tiền, xoá…); đổi pháp nhân / dự án của quy tắc; sửa phiên bản đã trình; người soạn / trình tự kích hoạt |
| CATALOGUE | `CATALOGUE_CODE_EXISTS`, `CATALOGUE_ITEM_IN_USE`, `CATALOGUE_SYSTEM_LOCKED`, `CATALOGUE_CUSTOM_NOT_ALLOWED`, `CATALOGUE_CHILDREN_NOT_ALLOWED` | 409/422 | ADR-082: trùng mã; xoá mục đã dùng (chỉ ngưng dùng được); sửa mục hệ thống; loại danh mục không cho thêm mục / mục con |
| COL | `COL_PENALTY_POLICY_OVERLAP`, `COL_PENALTY_SELF_APPROVAL` | 409/422 | ADR-082: chồng hiệu lực chính sách phạt cùng phạm vi; tự duyệt chính sách / thông báo / miễn phạt |
| SAL | `SAL_PROMOTION_QUOTA_EXHAUSTED` | 409 | ADR-083: hết suất / ngân sách khuyến mãi khi chấp nhận báo giá (khóa theo chính sách) |
| DOCGEN | `DOCGEN_TEMPLATE_NOT_DOCX`, `DOCGEN_TEMPLATE_TOO_LARGE`, `DOCGEN_MACRO_NOT_ALLOWED` | 415/413/415 | ADR-085: mẫu không phải `.docx`, quá 5 MB, có macro |
| DOCGEN | `DOCGEN_TEMPLATE_INVALID`, `DOCGEN_UNKNOWN_FIELDS`, `DOCGEN_SENSITIVE_FIELD`, `DOCGEN_NO_TEMPLATE`, `DOCGEN_PII_FORBIDDEN` | 422 (`…PII_FORBIDDEN` 403) | ADR-085: mẫu hỏng; trường trộn không có trong danh mục; trường nhạy cảm không được trộn; không có mẫu đã duyệt hiệu lực; mẫu có trường PII mà người tạo thiếu `crm.customer.pii.view` |
Thông điệp tiếng Việt lấy từ tài nguyên i18n theo mã; `details` không bao giờ chứa PII đầy đủ hoặc dữ liệu ngoài phạm vi.

---

## 3. Danh mục endpoint

Ký hiệu cột **Idem.**: `B` bắt buộc `Idempotency-Key`; `O` tùy chọn; `–` không áp dụng (GET/PUT idempotent tự nhiên). Cột **Lỗi chính**
không lặp lỗi chung (400/401/403/404/409 `CONCURRENCY_CONFLICT`/428/429). Đường dẫn viết tương đối với **gốc module** ghi ở tiêu đề.
Dấu ★ = có trong `openapi/landbase-e1-e3.yaml`.

### 3.1. Xác thực & danh tính – `/api/v1/auth`, `/api/v1/security` (port ConBase, F3)

| Method | Path | Quyền | Idem. | Mô tả | Lỗi chính |
|---|---|---|---|---|---|
| POST | `/auth/login` | công khai | – | `{tenantCode,userName,password}` → access token + cookie refresh; có thể trả thách thức MFA | `AUTH_INVALID_CREDENTIALS`, `AUTH_ACCOUNT_LOCKED` |
| POST | `/auth/mfa/verify`, `/auth/passkey/options`, `/auth/passkey/login`, `/auth/qr/*` | công khai | – | Hoàn tất MFA/passkey/QR (port nguyên) | `AUTH_MFA_FAILED` |
| POST | `/auth/refresh`, `/auth/logout` | công khai (cookie) | – | Xoay vòng/thu hồi refresh token | `AUTH_REFRESH_REUSED` |
| GET | `/auth/me` | đăng nhập | – | Hồ sơ, `userType`, pháp nhân được truy cập, danh sách quyền, cờ shell | – |
| POST | `/auth/password/forgot`, `/auth/password/reset`, `/auth/change-password` | công khai/đăng nhập | – | Port | – |
| POST | `/auth/customer/otp/start`, `/auth/customer/otp/verify` | công khai | – | Đăng nhập cổng khách hàng bằng SĐT/email đã xác minh + OTP (mới) | `RATE_LIMITED` |
| POST | `/security/step-up` | đăng nhập | – | Xác thực lại → `{until}` | `STEP_UP_FAILED` |
| GET/DELETE/POST | `/security/me/*` (sessions, devices, totp, passkeys, recovery-codes) | đăng nhập | – | Port | – |
| GET/PUT | `/security/policy`, POST `/security/users/{id}/reset-mfa` | `sec.policy.manage` | – | Port | – |

### 3.2. Tổ chức & pháp nhân – `/api/v1/core`

| Method | Path | Quyền | Idem. | Mô tả | Lỗi chính |
|---|---|---|---|---|---|
| GET | `/legal-entities`, `/legal-entities/{id}` | `core.legalentity.view` | – | Danh sách/chi tiết pháp nhân (lọc `entityType,status`) | – |
| POST/PUT | `/legal-entities`, `/legal-entities/{id}` | `core.legalentity.manage` | O/– | Tạo/sửa pháp nhân (step-up) | `CORE_LEGAL_ENTITY_CODE_DUPLICATE`, `CORE_TAX_CODE_DUPLICATE` |
| GET/POST/PUT | `/legal-entities/{id}/ownerships[/{oid}]` | `core.legalentity.manage` | O | Tỷ lệ sở hữu theo hiệu lực | `CORE_OWNERSHIP_OVERLAP` |
| GET/POST/PUT | `/signing-authorities[/{id}]` | `core.signingauthority.manage` (xem: `.view`) | O | Ủy quyền ký theo pháp nhân/dự án/hạn mức | `CORE_SIGNING_AUTHORITY_INVALID` |
| GET | `/me/legal-entities` | đăng nhập | – | Pháp nhân của tôi (chọn ngữ cảnh): `{id, legalEntityCode, legalName, shortName, isDefault}` – chỉ pháp nhân người dùng là thành viên (sprint 6) | – |
| GET/POST/PUT | `/users[/{id}]` | `core.user.view` / `core.user.manage` | – | Người dùng, `userType` (pháp nhân gán lúc tạo) | `VALIDATION_ERROR` (CHECK UserType ⇒ PartnerId/CustomerId) |
| GET / PUT | `/users/{id}/legal-entities` | `core.user.view` / `core.user.manage` | PUT: bắt buộc | Pháp nhân người dùng được làm việc (`X-Legal-Entity-Id`). PUT `{legalEntityIds[], defaultLegalEntityId}` **thay cả tập** (chạy lại cùng tập = không đổi); chỉ người dùng INTERNAL, pháp nhân ACTIVE, mặc định phải nằm trong tập; **không tự cấp cho mình**; audit `SET_LEGAL_ENTITIES` trước/sau. Dùng cho quản trị viên do migrator `--add-admin` tạo (không có pháp nhân) – BQ-292 | `SOD_VIOLATION`, `VALIDATION_ERROR`, `NOT_FOUND` |
| GET/POST/PUT/DELETE | `/roles[/{id}]`, `/users/{id}/role-assignments[/{aid}]` | `core.role.view` / `core.role.manage` | – | Vai trò + `scope` đa chiều (05) – step-up | `SOD_VIOLATION` |
| GET | `/audit-logs` | `core.audit.view` | – | Lọc `entityType, entityId, userId, action, from, to` | – |
| GET | `/operations/{id}` | người tạo / `core.operation.view` | – | Trạng thái thao tác bất đồng bộ (§1.12) | – |
| GET | `/lookups/{typeCode}`, `/provinces`, `/currencies` | đăng nhập | – | Danh mục | – |

### 3.3. Business Rule Registry – `/api/v1/core/rules` (ADR-005)

| Method | Path | Quyền | Idem. | Mô tả | Lỗi chính |
|---|---|---|---|---|---|
| GET | `/definitions` | `core.rule.view` | – | Mã quy tắc đã đăng ký (lọc `category, ownerModule`) kèm `valueSchemaJson`, `allowedScopes` | – |
| GET | `/definitions/{ruleCode}` | `core.rule.view` | – | Chi tiết + các phiên bản theo phạm vi | – |
| GET | `/versions` | `core.rule.view` | – | Lọc `ruleCode, status, scopeLegalEntityId, scopeProjectId, effectiveOn` | – |
| GET | `/versions/{id}` | `core.rule.view` | – | Chi tiết phiên bản, lịch sử workflow | – |
| POST | `/versions` | `core.rule.manage` | O | Tạo `DRAFT` `{ruleCode, scope…, valueJson, legalReference, effectiveFrom, effectiveTo?, changeNote}` | `RULE_SCHEMA_INVALID`, `RULE_SCOPE_NOT_ALLOWED` |
| PUT | `/versions/{id}` | `core.rule.manage` | – | Sửa khi `DRAFT` | `IMMUTABLE_RECORD` |
| POST | `/versions/{id}/submit` | `core.rule.manage` | O | Trình workflow `BUSINESS_RULE` | `RULE_VERSION_OVERLAP`, `NO_APPROVER` |
| POST | `/versions/{id}/approve`, `/reject` | `core.rule.approve` (step-up) | O | Duyệt/từ chối; người lập ≠ người duyệt | `SELF_APPROVAL_FORBIDDEN`, `WF_NO_PENDING_TASK` |
| POST | `/versions/{id}/retire` | `core.rule.approve` | O | Ngừng (đặt `EffectiveTo`); không xóa | `INVALID_TRANSITION` |
| POST | `/evaluate-preview` | `core.rule.view` | – | `{ruleCode, context{legalEntityId, projectId, propertyTypeId, transactionKind, businessDate}, input?}` → phiên bản thắng, lý do chọn (độ cụ thể), giá trị, kết quả đánh giá thử. **Không** ghi `BusinessRuleEvaluation` | `RULE_NOT_CONFIGURED` |
| GET | `/coverage` | `core.rule.view` | – | `?legalEntityId&projectId&onDate` → mã quy tắc `BlockingWhenMissing` chưa có phiên bản hiệu lực (checklist go-live) | – |
| GET | `/evaluations` | `core.rule.view` | – | Bằng chứng áp dụng theo `entityType, entityId` | – |

### 3.4. Workflow & tài liệu – `/api/v1/wf`, `/api/v1/doc` (port ConBase B)

| Method | Path | Quyền | Idem. | Mô tả | Lỗi chính |
|---|---|---|---|---|---|
| GET | `/wf/tasks?box=inbox\|done&documentType=` | đăng nhập | – | Nhiệm vụ của tôi (kèm tóm tắt chứng từ theo `DocumentType` registry) | – |
| POST | `/wf/tasks/{taskId}/act` | người được giao | O | `{action: APPROVE\|REJECT\|RETURN\|DELEGATE, comment, delegateToUserId?, rowVersion}`; step-up nếu loại chứng từ yêu cầu | `WF_TASK_CLOSED`, `SELF_APPROVAL_FORBIDDEN`, `STEP_UP_REQUIRED` |
| GET | `/wf/instances/{id}`, `/wf/documents/{documentType}/{documentId}` | người tham gia / `wf.instance.view` | – | Tiến trình phê duyệt | – |
| POST | `/wf/instances/{id}/cancel` | người trình | O | Rút lại | `INVALID_TRANSITION` |
| GET/POST | `/wf/definitions[/{id}]`, `/wf/document-types` | `wf.definition.manage` / đăng nhập | – | Định nghĩa có phiên bản; loại chứng từ đăng ký động | – |
| GET/POST | `/wf/delegations`, POST `/wf/delegations/{id}/cancel` | đăng nhập / `wf.delegation.manage` | O | Ủy quyền duyệt | `WF_DELEGATION_OVERLAP` |
| GET | `/doc/documents`, `/doc/documents/{id}` | `doc.document.view` | – | Lọc `entityType, entityId, category, projectId` (+ ACL) | – |
| POST | `/doc/documents` (multipart) | `doc.document.upload` | B | Tải lên (≤ 50 MB, kiểm tra loại, quét virus) | `DOC_FILE_TYPE_NOT_ALLOWED`, `PAYLOAD_TOO_LARGE` |
| POST | `/doc/documents/{id}/versions` | `doc.document.upload` | B | Phiên bản mới | – |
| GET | `/doc/documents/{id}/download-url?version=` | `doc.document.view` | – | URL có chữ ký, hạn 5 phút (SEC-11); ghi audit tải | – |
| GET | `/doc/files/{token}` | link ký (không cần bearer) | – | Trả tệp `attachment`, `nosniff`, `no-store`; token HMAC gắn người dùng + pháp nhân + phiên bản; ghi audit `DOWNLOAD` | `DOC_LINK_INVALID` |

### 3.5. Dự án – `/api/v1/prj` (M04, E1)

| Method | Path | Quyền | Idem. | Mô tả | Lỗi chính |
|---|---|---|---|---|---|
| GET | `/projects`, `/projects/{id}` | `prj.project.view` | – | Lọc `status, projectType, provinceCode`; chi tiết kèm phase/phân khu/`salesGateLevel` | – |
| POST/PUT | `/projects`, `/projects/{id}` | `prj.project.create` / `prj.project.update` | O/– | Tạo/sửa (pháp nhân = header) | `CONFLICT` (trùng mã) |
| DELETE | `/projects/{id}` | `prj.project.update` | – | Xóa mềm khi chưa có SP/giao dịch | `PRJ_HAS_PROPERTIES` |
| GET/POST/PUT | `/projects/{id}/phases[/{phaseId}]` | `prj.project.update` | O | Giai đoạn | – |
| GET | `/projects/{id}/subdivisions?tree=true` | `prj.project.view` | – | Cây phân khu (block/tầng…) | – |
| POST/PUT | `/projects/{id}/subdivisions[/{sid}]` | `prj.subdivision.manage` | O | Không sửa `salesGateLevel` ở đây | `PRJ_SUBDIVISION_CYCLE` |
| GET/POST/PUT | `/projects/{id}/milestones[/{mid}]` | `prj.milestone.view` / `prj.milestone.manage` | O | Mốc kế hoạch/dự báo | – |
| POST | `/milestones/{mid}/report` | `prj.milestone.report` | O | `{actualDate, evidenceDocumentId, rowVersion}` → `REPORTED` | `INVALID_TRANSITION` |
| POST | `/milestones/{mid}/confirm` | `prj.milestone.confirm` (step-up) | O | → `CONFIRMED`, phát `Milestone.Confirmed` (kích hoạt đợt thanh toán) | `PRJ_MILESTONE_SAME_CONFIRMER` |
| POST | `/milestones/{mid}/revoke` | `prj.milestone.confirm` | O | `{reason}` → `REVOKED`; chỉ cảnh báo thu (`COL_MILESTONE_REVOCATION`) | – |
| GET/POST/DELETE | `/projects/{id}/members[/{memberId}]` | `prj.member.manage` | – | Thành viên (phạm vi `ASSIGNED_PROJECTS`) | – |

**Đã triển khai (sprint 6, lát 1 – ADR-013).** `GET|POST /projects`, `GET|PUT /projects/{id}` (PUT cần `rowVersion`; mã dự án không đổi),
`POST /projects/{id}/status` (bắt buộc lý do; `COMPLETED`/`CANCELLED` là trạng thái cuối – BQ-76), `DELETE /projects/{id}?rowVersion=` hoặc
`If-Match` (chặn khi còn sản phẩm: `PRJ_HAS_PROPERTIES`), `GET|POST /projects/{id}/phases`, `PUT …/phases/{phaseId}`,
`GET /projects/{id}/subdivisions?tree=true`, `POST|PUT …/subdivisions[/{sid}]` (`PRJ_SUBDIVISION_CYCLE`), `GET|POST|DELETE …/members`.
Mã lỗi mới: `PRJ_CODE_DUPLICATE`, `PRJ_HAS_PROPERTIES`, `PRJ_SUBDIVISION_CYCLE`. Mốc tiến độ: lát sau.

### 3.6. Pháp lý & cổng mở bán – `/api/v1/lgl` (M05, E1)

| Method | Path | Quyền | Idem. | Mô tả | Lỗi chính |
|---|---|---|---|---|---|
| GET/POST/PUT | `/document-types[/{id}]` | `lgl.document.view` / `lgl.document.manage` | – | Danh mục loại văn bản | – |
| GET | `/legal-documents` | `lgl.document.view` | – | Lọc `projectId, subdivisionId, typeId, status, expiringWithinDays` | – |
| POST/PUT | `/legal-documents[/{id}]` | `lgl.document.manage` | B/– | Ghi nhận văn bản (kèm `documentId` tệp) → `DRAFT` | – |
| POST | `/legal-documents/{id}/verify` | `lgl.document.verify` | O | → `VERIFIED`; người xác minh ≠ người tạo | `SELF_APPROVAL_FORBIDDEN` |
| POST | `/legal-documents/{id}/supersede` | `lgl.document.manage` | O | `{newDocumentId}` | – |
| GET | `/subdivisions/{sid}/sales-gate` | `lgl.salesgate.view` | – | Mức hiện tại + checklist theo mức (`SAL_GATE_REQUIREMENTS` × `SalesGateCheck`) + quyết định đang chờ | `RULE_NOT_CONFIGURED` |
| POST | `/sales-gate-checks/{id}/prepare` | `lgl.salesgate.prepare` | O | `{status: SATISFIED\|NOT_APPLICABLE\|REJECTED, legalDocumentId?, note, rowVersion}` | `LGL_DOCUMENT_NOT_VERIFIED` |
| POST | `/sales-gate-checks/{id}/confirm` | `lgl.salesgate.confirm` (step-up) | O | Xác nhận 4 mắt | `LGL_GATE_SAME_CONFIRMER` |
| POST | `/sales-gate-decisions` | `lgl.salesgate.decide` | B | `{subdivisionId, toLevel, reason}` → snapshot checklist + phiên bản quy tắc, trình workflow `SALES_GATE` | `LGL_GATE_REQUIREMENTS_UNMET`, `LGL_GATE_DECISION_PENDING` |
| POST | `/sales-gate-decisions/{id}/approve`, `/reject` | `lgl.salesgate.approve` (step-up) | O | Khi APPROVED: cập nhật `prj.Subdivision.SalesGateLevel` trong cùng transaction + sự kiện `SalesGate.Changed` | `SELF_APPROVAL_FORBIDDEN` |
| GET | `/sales-gate-decisions?subdivisionId=&status=` | `lgl.salesgate.view` | – | Lịch sử quyết định | – |

> Không có công cụ AI nào gọi được các lệnh `confirm/decide/approve` ở bảng này (02 §4).

**Đã triển khai (sprint 7, lát 1 – ADR-014).** `GET /document-types`, `POST|PUT /document-types[/{id}]` (`lgl.doctype.manage`;
`LGL_CODE_DUPLICATE`, `LGL_TYPE_IN_USE`) · `GET /legal-documents` (lọc `projectId, subdivisionId, typeId, status, expiringWithinDays, search`) ·
`GET|POST|PUT|DELETE /legal-documents[/{id}]` (sửa/xóa chỉ DRAFT; `LGL_DOCUMENT_IMMUTABLE`) · `POST /legal-documents/{id}/verify|revoke|supersede`
`{reason?, rowVersion, supersededById?}` (`LGL_SAME_VERIFIER`, `LGL_DOCUMENT_EXPIRED`, `LGL_DOCUMENT_FILE_MISSING`, `LGL_SUPERSEDE_INVALID`) ·
`GET /subdivisions/{sid}/sales-gate` (mức hiện tại, mức hồ sơ đáp ứng, thiếu sót từng mức, danh mục, cảnh báo, quyết định) ·
`POST /subdivisions/{sid}/sales-gate/sync` (tạo mục còn thiếu theo quy tắc) · `POST /sales-gate-checks/{id}/prepare|confirm` (`PENDING` cũng
được chọn để gỡ; `LGL_DOCUMENT_NOT_VERIFIED`, `LGL_GATE_SAME_CONFIRMER`) · `GET|POST /sales-gate-decisions` (quyền trình là
`lgl.salesgate.submit` thay cho `decide`; `LGL_GATE_REQUIREMENTS_UNMET` kèm danh sách thiếu, `LGL_GATE_DECISION_PENDING`) ·
`POST /sales-gate-decisions/{id}/cancel` (chỉ người trình). **Duyệt/từ chối** đi qua API workflow chung (`POST /wf/tasks/{taskId}/act`,
quyền `lgl.salesgate.approve` trên bước), không có route `/approve` riêng; khi duyệt mà hồ sơ đã đổi ⇒ `LGL_GATE_SNAPSHOT_STALE` (409).

### 3.7. Sản phẩm, bảng giá, chính sách – `/api/v1/prop` (M06, E1)

| Method | Path | Quyền | Idem. | Mô tả | Lỗi chính |
|---|---|---|---|---|---|
| GET/POST/PUT | `/property-types[/{id}]` | `prop.property.view` / `prop.property.manage` | – | Loại SP | – |
| GET ★ | `/properties` | `prop.property.view` | – | Danh sách lọc `projectId, phaseId, subdivisionId, propertyTypeId, direction, bedrooms, floorNo, netAreaM2From/To, priceFrom/To, search` + **mọi chiều trạng thái** `salesStatus, paymentStatus, constructionStatus, handoverStatus, legalStatus, occupancyStatus, warrantyStatus` (đa giá trị), `hasOpenDefects`; sort `propertyCode,floorNo,netAreaM2,salesStatus,listPrice`. Mỗi dòng trả `statuses{sales,payment,construction,handover,legal,occupancy,warranty}` + `openDefectCount`, `openWarrantyRequestCount` | – |
| GET ★ | `/properties/{id}` | `prop.property.view` | – | Chi tiết + giá niêm yết hiện hành (che nếu `PRICING_UNRELEASED`) + giao dịch hiệu lực (tóm tắt, theo phạm vi `sal`) | – |
| POST/PUT | `/properties`, `/properties/{id}` | `prop.property.manage` | O/– | Tạo/sửa đơn lẻ; không sửa `statuses` | `PROP_CODE_DUPLICATE`, `PROPERTY_LOCKED` (đổi loại/diện tích/tầng/hướng khi có GD đang hiệu lực – LD-042) |
| GET | `/properties/imports/template?projectId=` | `prop.property.import` | – | Tệp mẫu Excel theo loại SP của dự án | – |
| POST ★ | `/properties/imports` (multipart) | `prop.property.import` | B | `mode=VALIDATE` (tệp) → 202 `importId`; `mode=COMMIT` (`importId`) → 202, tạo/cập nhật all-or-nothing | `PROP_IMPORT_HAS_ERRORS`, `PROP_IMPORT_EXPIRED`, `UNSUPPORTED_MEDIA_TYPE` |
| GET ★ | `/properties/imports/{importId}`, `…/report`, `…/report/download` | `prop.property.import` | – | Trạng thái + báo cáo kiểm tra theo dòng (§1.12) | – |
| GET | `/inventory/grid` | `prop.property.view` | – | `?projectId&subdivisionId` → lưới tầng × căn `{floors[{floorNo, cells[{propertyId, propertyCode, unitNo, statuses{…}, openDefectCount, propertyTypeCode, netAreaM2, listPriceIncVat?, isMine}]}]}`; `?colorBy=sales\|payment\|construction\|handover\|legal\|occupancy\|warranty` + lọc theo mọi chiều; tối ưu một truy vấn, ETag theo phân khu cho polling 10 s | – |
| GET | `/inventory/summary` | `prop.property.view` | – | Đếm theo `?dimension=` (mặc định `sales`) × phân khu × loại; giá trị niêm yết | – |
| GET | `/inventory/stream?projectId=` | `prop.property.view` | – | SSE `property.status_changed {propertyId, dimension, fromStatus, toStatus}` cho ngày mở bán (cùng hạ tầng §1.13) | – |
| POST | `/properties/release` | `prop.property.release` | B | `{propertyIds[]}` chiều `sales`: `NOT_RELEASED/READY_FOR_SALE → AVAILABLE`; yêu cầu cổng ≥ HOLD và giá `ACTIVE` | `SAL_SALES_GATE_CLOSED`, `PROP_PRICE_NOT_ACTIVE` |
| POST ★ | `/properties/{id}/lock` | `prop.property.lock` | O | `{reason, rowVersion}` `sales: AVAILABLE → LOCKED` (giữ cho CĐT/đối tác) | `PROP_STATUS_LOCKED`, `INVALID_TRANSITION` |
| POST ★ | `/properties/{id}/unlock` | `prop.property.lock` | O | `sales: LOCKED → AVAILABLE` | `INVALID_TRANSITION` |
| POST | `/properties/lock-batch`, `/properties/unlock-batch` | `prop.property.lock` | B | Tối đa 500 SP; tất cả hoặc không | `PROP_HAS_ACTIVE_TRANSACTION` |
| GET | `/properties/{id}/status-history?dimension=` | `prop.property.view` | – | `PropertyStatusHistory` theo chiều (bỏ trống = mọi chiều), kèm nguồn (giao dịch/HĐ/biên bản bàn giao/lệnh tay) | – |
| POST | `/properties/{id}/status-changes` | `prop.status.change` (step-up) | B | Lệnh tay `{dimension, toStatus, reason, evidenceDocumentId?, rowVersion}` – **chỉ** cho chiều/chuyển cấu hình `COMMAND`; chiều suy ra (sales từ giao dịch, payment từ thu tiền, handover từ `hdo`…) bị từ chối | `PROP_STATUS_TRANSITION_NOT_ALLOWED`, `PROP_STATUS_CONFLICT` (`details.constraintCode`) |
| POST | `/properties/{id}/rerelease` | `prop.property.release` | B | Mở bán lại sau hủy/thanh lý: `sales: CANCELLED → READY_FOR_SALE/AVAILABLE` (yêu cầu giá `ACTIVE`, đã hoàn tất hoàn tiền) | `PROP_STATUS_CONFLICT`, `PROP_PRICE_NOT_ACTIVE` |
| GET/POST | `/status-config/definitions` | `prop.property.view` / `prop.statusconfig.manage` | O | Chiều & giá trị trạng thái (nhãn, màu, thứ tự) theo tenant | `VALIDATION_ERROR` |
| GET/POST | `/status-config/transitions` | `prop.property.view` / `prop.statusconfig.manage` | O | Chuyển hợp lệ theo chiều, nguồn `SYSTEM`/`COMMAND`, quyền yêu cầu | `VALIDATION_ERROR` |
| GET/POST | `/status-config/constraints` | `prop.property.view` / `prop.statusconfig.manage` | O | Ràng buộc liên chiều (`constraintCode`) | `VALIDATION_ERROR` |

> Trạng thái sản phẩm là **đa chiều** (`statuses{sales,payment,construction,handover,legal,occupancy,warranty}`); mô hình, máy trạng thái và API bàn giao/bảo hành (`/api/v1/hdo`, M21) đặc tả ở `10-PROPERTY-LIFECYCLE-HANDOVER.md` – không lặp ở đây.
>
> **Đã triển khai (sprint 15 – ADR-022):** `GET /hdo/requirements`; `GET/POST /hdo/plans`, `GET /hdo/plans/{id}`, `POST /hdo/plans/{id}/submit|cancel|items`; `GET /hdo/items`, `GET /hdo/items/{id}`; `POST /hdo/items/{id}/eligibility-checks`, `POST /hdo/eligibility-checks/{id}/confirm`; `POST /hdo/items/{id}/invite|schedule|notify|start-inspection|finish-inspection|refuse|postpone|cancel-appointment|recheck|minutes|complete`; `POST /hdo/minutes/{id}/void`. Lỗi mới: `HDO_NOT_ELIGIBLE` (kèm số thiếu), `HDO_CHECK_STALE`, `HDO_FINANCIAL_CONDITIONS_UNSUPPORTED`. Lệch so với 10 §12 ghi ở ADR-022.
| GET/POST/PUT | `/price-lists[/{id}]` | `prop.pricelist.view` / `prop.pricelist.manage` | O | Bảng giá theo dự án/phân khu | `CONFLICT` |
| GET ★ | `/price-lists/{id}/versions` | `prop.pricelist.view` | – | Phiên bản | – |
| POST ★ | `/price-lists/{id}/versions` | `prop.pricelist.manage` | B | Tạo `DRAFT` `{effectiveFrom, effectiveTo?, pricingNote?, copyFromVersionId?, applyFactorIds?}` | – |
| GET ★ | `/price-list-versions/{vid}` | `prop.pricelist.view` | – | Chi tiết + `lineCount`, `totalValueExVat`, phiên bản quy tắc dùng tính | – |
| GET ★ | `/price-list-versions/{vid}/lines` | `prop.pricelist.view` | – | Phân trang; lọc `subdivisionId, propertyTypeId, search` | – |
| PUT ★ | `/price-list-versions/{vid}/lines` | `prop.pricelist.manage` | – | Upsert theo lô (≤ 2.000) `{rowVersion, lines[{propertyId, unitPriceExVat?\|priceExVat, landValueDeductible, factors?}]}`; máy chủ tính VAT/KPBT/tổng | `IMMUTABLE_RECORD`, `PROP_PRICE_LINE_INVALID`, `RULE_NOT_CONFIGURED` |
| DELETE | `/price-list-versions/{vid}/lines/{lineId}` | `prop.pricelist.manage` | – | Chỉ `DRAFT` | `IMMUTABLE_RECORD` |
| POST ★ | `/price-list-versions/{vid}/lines/imports` (multipart) | `prop.pricelist.manage` | B | Import Excel hai bước như §1.12 | `PROP_IMPORT_HAS_ERRORS` |
| POST | `/price-list-versions/{vid}/recalculate` | `prop.pricelist.manage` | O | Tính lại theo quy tắc hiện hành (DRAFT) | `RULE_NOT_CONFIGURED` |
| GET | `/price-list-versions/{vid}/compare?withVersionId=` | `prop.pricelist.view` | – | Chênh lệch theo dòng (phục vụ duyệt) | – |
| POST ★ | `/price-list-versions/{vid}/submit` | `prop.pricelist.manage` | O | Trình workflow `PRICE_LIST` | `PROP_PRICELIST_EMPTY`, `NO_APPROVER` |
| POST ★ | `/price-list-versions/{vid}/approve`, `/reject` | `prop.pricelist.approve` (step-up) | O | Duyệt → `APPROVED`; tới `effectiveFrom` job chuyển `ACTIVE`, bản cũ `SUPERSEDED` | `SELF_APPROVAL_FORBIDDEN`, `SOD_VIOLATION` |
| GET/POST/PUT | `/price-factors[/{id}]` | `prop.pricelist.manage` | O | Hệ số tầng/hướng/view | – |
| GET | `/sales-policies?projectId&status&effectiveOn` | `prop.policy.view` | – | Chính sách bán hàng | – |
| POST/PUT | `/sales-policies[/{id}]` | `prop.policy.manage` | O/– | Tạo phiên bản `DRAFT` (`conditionJson`, `calculationJson` theo DSL 03 §5) | `VALIDATION_ERROR` |
| POST | `/sales-policies/{id}/submit`, `/approve`, `/reject`, `/retire` | `prop.policy.manage` / `prop.policy.approve` | O | Workflow `SALES_POLICY` | `PROP_POLICY_CONFLICT` |
| GET | `/payment-plan-templates?projectId&status` · `/{id}` | `prop.paymentplan.view` | – | Mẫu lịch + dòng | – |
| POST/PUT | `/payment-plan-templates[/{id}]` (kèm `lines[]`) | `prop.paymentplan.manage` | O/– | Tạo/sửa `DRAFT` | `VALIDATION_ERROR` (CHECK theo `TriggerType`, đúng một `REMAINDER`) |
| POST | `/payment-plan-templates/{id}/cap-check` | `prop.paymentplan.view` | – | Kiểm tra `COL_PAYMENT_CAPS` với giá mẫu → từng ngưỡng PASS/FAIL | `RULE_NOT_CONFIGURED` |
| POST | `/payment-plan-templates/{id}/submit`, `/approve`, `/reject`, `/retire` | `prop.paymentplan.manage` / `prop.paymentplan.approve` | O | Workflow | `PROP_PAYMENT_PLAN_CAP_EXCEEDED` |

**Đã triển khai (sprint 6, lát 1 – ADR-013).** `GET|POST /property-types`, `PUT /property-types/{id}` (`PROP_TYPE_CODE_DUPLICATE`,
`PROP_TYPE_IN_USE`) · `GET /properties` (lọc `projectId, subdivisionId, propertyTypeId, direction, bedrooms, floorNo, netAreaM2From/To,
search, hasOpenDefects`, mỗi chiều trạng thái `salesStatus=…,…` … `warrantyStatus=`, `sort` theo danh sách trắng) · `GET /properties/{id}`
(ETag) · `POST /properties`, `PUT /properties/{id}` (`PROP_CODE_DUPLICATE`, `PROPERTY_LOCKED`) · `POST /properties/{id}/lock|unlock`
`{reason, rowVersion}` · `GET /properties/{id}/status-history?dimension=` · `POST /properties/{id}/status-changes` `{dimension, toStatus,
reason, reasonCode?, rowVersion}` (quyền `prop.status.change`, S + step-up; chỉ chuyển trạng thái cấu hình là lệnh của M06) và
`…/status-changes/preview` (chạy thử, không ghi) · `GET /inventory/grid?projectId&subdivisionId&colorBy=` · `GET /inventory/summary` ·
`GET /status-catalog` (chiều, mã, nhãn vi/en, chuyển trạng thái, ràng buộc – nguồn nhãn cho frontend; thay cho `status-definitions` ở 08 §2.2
tới khi có cấu hình tenant). Mã lỗi mới: `ROW_VERSION_REQUIRED` (428), `CONCURRENCY_CONFLICT` (409), `PROP_STATUS_STALE` (409),
`PROP_STATUS_NOT_OWNER`, `PROP_STATUS_DISABLED`, `PROP_STATUS_TRANSITION_NOT_ALLOWED`, `PROP_STATUS_CONFLICT` (details `constraintCode`,
`dimensions`), `PROP_PRICE_NOT_ACTIVE`, `SAL_SALES_GATE_CLOSED` (422). `rerelease` theo tài liệu 10 (đích AVAILABLE/LOCKED/NOT_RELEASED, quyền
`prop.property.rerelease`) – khác bảng trên (BQ-78); hiện bị chặn `RULE_NOT_CONFIGURED` vì chưa có `PROP_RERELEASE_POLICY`. Bảng giá, chính
sách, phương thức thanh toán, nhập Excel: lát sau.

**Đã triển khai (sprint 7, bảng giá – ADR-014).** `GET /price-lists?projectId=` · `GET /price-lists/{id}` (kèm `versions`, mới nhất trước) ·
`POST|PUT /price-lists[/{id}]` (`PROP_CODE_DUPLICATE`; `status` ACTIVE/INACTIVE) · `POST /price-lists/{id}/versions` `{effectiveFrom,
pricingNote?, copyFromVersionId?}` (sao chép dòng của căn chưa bán và tính lại; `PROP_PRICELIST_INACTIVE`) · `GET|PUT /price-list-versions/{vid}`
(PUT chỉ DRAFT) · `GET /price-list-versions/{vid}/lines` (không phân trang ở lát này) · **`POST`** `/price-list-versions/{vid}/lines`
`{lines[{propertyId, unitPriceExVat?|priceExVat?, landValueDeductible?, note?}]}` (≤ 2.000; thay cho PUT) · `DELETE …/lines/{propertyId}`
(theo căn, không theo id dòng) · `POST …/recalculate` · `POST …/submit` `{rowVersion}` (`PROP_PRICELIST_EMPTY`, `PROP_PRICE_LINE_CONFLICT`,
`PROP_PRICE_AREA_MISSING`, `RULE_NOT_CONFIGURED`) · `GET /properties/{id}/price` (giá ACTIVE hoặc `null`) · `POST /properties/release`
`{propertyIds[≤500], reason}` (tất cả hoặc không; `PROP_RELEASE_FAILED` kèm lỗi từng căn). Duyệt qua API workflow chung (`PRICE_LIST`);
kích hoạt bởi handler duyệt hoặc job `prop-price-activation`. Chưa có: import Excel, `compare`, `price-factors`, phân trang/lọc dòng.
Phiên bản chưa ACTIVE/SUPERSEDED trả `masked: true` (không tổng, không ghi chú) và chặn xem dòng nếu thiếu `prop.pricelist.unreleased.view`.

**Đã triển khai (sprint 8 – ADR-015).** Tên quyền thực tế là `prop.salespolicy.view|manage|approve` (bảng trên ghi `prop.policy.*`)
và `prop.paymentplan.view|manage|approve`. **Chính sách:** `GET /sales-policies?projectId&status` (chưa có `effectiveOn`) · `GET /sales-policies/{id}`
· `POST /sales-policies` (phiên bản 1; `PROP_CODE_DUPLICATE`) · `PUT /sales-policies/{id}` (chỉ DRAFT, `rowVersion`; `PROP_POLICY_NOT_DRAFT`) ·
`POST /sales-policies/{id}/versions` (bản nháp sao chép; `PROP_POLICY_CONFLICT`) · `POST …/submit {rowVersion}` · `POST …/retire {rowVersion, reason}`
(`prop.salespolicy.approve`) · `POST /sales-policies/validate {condition, calculation}` · `POST /sales-policies/preview {projectId?, propertyId?,
listPriceExVat?, quoteDate?, facts{}, manualValues{}, draftPolicyIds[]}`. Thân yêu cầu dùng `condition`/`calculation` (đối tượng JSON, có
`"v":1`) thay cho `conditionJson`/`calculationJson`. Duyệt/từ chối qua `POST /wf/tasks/{taskId}/act` (không có `/approve`, `/reject` riêng).
**Mẫu lịch:** `GET /payment-plan-templates?projectId&status` · `GET …/{id}` (kèm `lines`) · `POST` / `PUT …/{id}` (kèm `lines[]`; bỏ `lines` khi
PUT = giữ nguyên) · `POST …/{id}/versions` · `POST …/submit` (kiểm tra `COL_PAYMENT_CAPS` trên giá mẫu: `RULE_NOT_CONFIGURED`,
`PROP_PAYMENT_PLAN_CAP_EXCEEDED` kèm details theo mốc) · `POST …/retire` · `POST …/cap-check {netPriceExVat?, vat?, maintenanceFee?, depositsPaid?,
signDate?}` → `{items[], caps{basis, basisAmount, limits[{code, amount, limit, pct, maxPct, passed}], passed}, capRuleVersionNo}`.
Sự kiện outbox: `SalesPolicy.Approved`, `PaymentPlanTemplate.Approved`.

### 3.8. (dự phòng) – Agency/Marketing: E4, không đặc tả ở đây.

### 3.9. Khách hàng & lead – `/api/v1/crm` (M08, E2)

| Method | Path | Quyền | Idem. | Mô tả | Lỗi chính |
|---|---|---|---|---|---|
| GET | `/customers` | `crm.customer.view` | – | Lọc `customerType, status, ownerUserId, segmentCode, search` (tìm theo tên chuẩn hóa; SĐT/CCCD tìm **chính xác** qua băm `phone=`/`idNumber=`) – chỉ trường che | – |
| GET ★ | `/customers/{id}` | `crm.customer.view` | – | Hồ sơ **đã che** (`idNumberMasked`, `valueMasked`), liên kết pháp nhân | – |
| GET | `/customers/{id}/360` | `crm.customer.view` | – | Lead, cơ hội, giao dịch, HĐ, công nợ tóm tắt, hoạt động (mỗi phần lọc theo quyền module tương ứng) | – |
| POST | `/customers` | `crm.customer.create` | B | Tạo khách + giấy tờ + liên hệ (giá trị thô chỉ đi vào, không trả ra); kiểm tra trùng trước | `CRM_DUPLICATE_SUSPECTED`, `CRM_CONSENT_REQUIRED` |
| PUT | `/customers/{id}` | `crm.customer.update` | – | Sửa thông tin không nhạy cảm | – |
| POST/DELETE | `/customers/{id}/identities[/{iid}]`, `/contact-points[/{cid}]` | `crm.customer.update` | O | Thêm/ngừng giấy tờ, liên hệ | `CRM_DUPLICATE_SUSPECTED` |
| POST ★ | `/customers/{id}/pii/reveal` | `crm.customer.pii.view` + step-up | – (không lưu) | `{items[{kind: IDENTITY\|CONTACT_POINT\|DATE_OF_BIRTH, id?}], reason}` → giá trị đầy đủ, `no-store`, audit `PII_REVEAL` | `STEP_UP_REQUIRED`, `CRM_PII_REVEAL_LIMIT` |
| POST | `/customers/{id}/verify-identity` | `crm.customer.verify` | O | Đánh dấu giấy tờ đã đối chiếu bản gốc | `SELF_APPROVAL_FORBIDDEN` |
| GET/POST | `/customers/{id}/consents` | `crm.consent.view` / `crm.consent.manage` | O | Ghi nhận đồng ý theo mục đích + bằng chứng | – |
| POST | `/consents/{id}/withdraw` | `crm.consent.manage` | O | Rút đồng ý (một lần) | `INVALID_TRANSITION` |
| GET | `/customers/{id}/consent-purposes` | `crm.consent.view` | – | Mục đích của `CRM_CONSENT_PURPOSES` đã duyệt (hôm nay) cho pháp nhân đầu tiên của khách mà người dùng thấy: `{configured, legalEntityId, policyVersion, purposes[{code, name, requiredFor[]}]}` – nguồn dropdown của biểu mẫu ghi nhận đồng ý; `POST /consents` vẫn tự kiểm tra mã + phiên bản | – |
| GET | `/duplicates?entityType=&status=OPEN` | `crm.customer.merge` | – | Cặp nghi trùng | – |
| POST | `/duplicates/{id}/dismiss` | `crm.customer.merge` | O | Không phải trùng | – |
| POST | `/customers/merge` | `crm.customer.merge` (step-up) | B | `{survivorId, mergedId, fieldDecisions{}}` → `MERGED`, ghi `CustomerMerge`, phát `Customer.Merged` | `CRM_MERGE_NOT_ALLOWED` |
| POST | `/customers/export` | `crm.customer.export` (step-up) | B | 202 operation; chỉ trường che trừ khi có `pii.view` | – |
| GET ★ | `/leads` | `crm.lead.view` | – | Lọc `projectId, status, sourceChannel, assignedUserId, agencyPartnerId, createdFrom/To, scoreFrom`; `phoneMasked` | – |
| GET | `/leads/{id}` | `crm.lead.view` | – | Chi tiết + hoạt động | – |
| POST/PUT | `/leads`, `/leads/{id}` | `crm.lead.create` / `crm.lead.update` | B/– | Nhập tay | `CRM_DUPLICATE_SUSPECTED` |
| POST | `/leads/{id}/assign` | `crm.lead.assign` | O | `{assignedUserId}` | – |
| POST | `/leads/{id}/status` | `crm.lead.update` | O | `{status, reason}` theo máy trạng thái | `INVALID_TRANSITION` |
| POST | `/leads/{id}/mark-duplicate` | `crm.lead.update` | O | `{duplicateOfLeadId}` → `DUPLICATE` | – |
| POST | `/leads/{id}/convert` | `crm.lead.convert` | B | → tạo/ghép `Customer` + `Opportunity`, lead `CONVERTED` | `CRM_DUPLICATE_SUSPECTED`, `CRM_CUSTOMER_PROTECTED` |
| POST | `/leads/imports` (multipart) | `crm.lead.import` | B | Import hai bước; unique `(ExternalSource, ExternalRef)` | `CRM_IMPORT_HAS_ERRORS` |
| GET/POST | `/lead-sources`, POST `/lead-sources/{id}/keys`, DELETE `/lead-sources/{id}/keys/{kid}` | `crm.leadsource.manage` (step-up) | O | Nguồn lead công khai: kênh, dự án mặc định, domain được phép, **API key** (chỉ hiện một lần, lưu băm) | – |
| GET/POST/PUT | `/opportunities[/{id}]`, POST `/opportunities/{id}/stage` | `crm.opportunity.view` / `.manage` | O | Cơ hội | `INVALID_TRANSITION` |
| GET/POST/PUT | `/activities[/{id}]`, POST `/activities/{id}/done` | `crm.activity.view` / `.manage` | O | Hoạt động (CHECK ít nhất một liên kết) | – |

**Đã triển khai (sprint 9 – ADR-016).** `GET /customers?search&phone&idNumber&customerType&status&page&pageSize` (chưa lọc `ownerUserId`,
`segmentCode`) · `GET /customers/{id}` (kèm `identities`, `contactPoints`, `legalEntityIds` thấy được, `dateOfBirthMasked`) · `POST /customers`
`{legalEntityId?, customerType, fullName, dateOfBirth?, gender?, nationalityCode?, isForeigner?, taxCode?, segmentCode?, sourceChannel?,
identities[], contactPoints[{channel, value, addressType?, isPrimary?}], consents[{purposeCode, policyVersion, granted, channel,
evidenceDocumentId?}], confirmNotDuplicate?}` · `PUT /customers/{id}` (`rowVersion`) · `POST /customers/{id}/identities` · `POST
/customers/{id}/contact-points {…, confirmNotDuplicate?}` (`CRM_CONTACT_EXISTS`) · `DELETE /customers/{id}/contact-points/{cid}` (ngừng dùng,
không xóa) · `POST /customers/{id}/pii/reveal` → `{items[{kind, id, value}], revealedAt, revealId}` (`auditId` thay bằng `revealId`; quyền theo
loại: liên hệ ⇒ `crm.customer.contact.view`, giấy tờ/ngày sinh/địa chỉ ⇒ `crm.customer.pii.view` + step-up) · `GET|POST /customers/{id}/consents`
· `POST /consents/{id}/withdraw {channel}` · `GET /duplicates?entityType&status` và `POST /duplicates/{id}/dismiss` dùng quyền
`crm.duplicate.resolve` (05 §7.4) thay cho `crm.customer.merge` · `GET /leads?projectId&status&sourceChannel&assignedUserId&search&phone&page`
· `GET /leads/{id}` (kèm `activities`) · `POST /leads {projectId?|legalEntityId?, fullName, phone?, email?, sourceChannel, interest?, utm?, note?,
externalSource?, externalRef?, allowDuplicate?}` (201; trùng `(externalSource, externalRef)` ⇒ 200 lead cũ) · `PUT /leads/{id}` · `POST
/leads/{id}/assign|status|mark-duplicate|convert` (tất cả kèm `rowVersion`; `convert {customerId? | customer{…}, createOpportunity?,
expectedValue?, expectedCloseDate?}` → `{leadId, customerId, opportunityId}`) · `GET /opportunities?customerId&projectId` · `GET
/activities?leadId|customerId` · `POST /activities {leadId?|customerId?, activityType, subject, content?, dueAt?, done?, outcomeCode?}` · `POST
/activities/{id}/done {outcomeCode?}`. Quyền lead dùng tên 06 (`crm.lead.update`, `crm.lead.convert`) thay `crm.lead.manage` của 05; thêm
`crm.opportunity.manage` khi chuyển đổi tạo cơ hội. Lỗi: `CRM_DUPLICATE_SUSPECTED` (409, `details.candidates` chỉ id thấy được),
`CRM_CONSENT_REQUIRED` (422, `details.purposes`), `CRM_PII_REVEAL_LIMIT` (429), `RULE_NOT_CONFIGURED` (`CRM_CONSENT_PURPOSES`),
`INVALID_TRANSITION`, `LEGAL_ENTITY_FORBIDDEN`. Sự kiện outbox: `Customer.Created`, `Lead.Converted` (không chứa PII). Chưa có: `/360`,
`verify-identity`, `merge`, `export`, `imports`, `lead-sources`, public intake, sửa/đổi giai đoạn cơ hội, sửa hoạt động.

#### 3.9.1. Lộ PII (reveal)
Phản hồi `{ items: [{kind, id, value}], revealedAt, auditId }`. UI tự ẩn sau 60 s; không có endpoint "danh sách PII đầy đủ". Công cụ AI không
có quyền gọi reveal (05/09).

#### 3.9.2. Nhận lead công khai – `/api/v1/public/crm/leads`

| Method | Path | Quyền | Idem. | Mô tả | Lỗi chính |
|---|---|---|---|---|---|
| POST ★ | `/public/crm/leads` | `X-Api-Key` của nguồn + captcha | B (hoặc `externalRef`) | Form website/landing/Facebook Lead Ads relay → lead `NEW` | `CRM_SOURCE_KEY_INVALID`, `CRM_CAPTCHA_FAILED`, `RATE_LIMITED` |

- API key gắn `LeadSource` (tenant, kênh, dự án mặc định, `allowedOrigins`); CORS chỉ các origin khai báo; khóa phía máy chủ (relay) không
  cần captcha nhưng phải có `externalRef`.
- Captcha (`X-Captcha-Token`: reCAPTCHA v3/Turnstile – chọn ở D-xx) xác minh phía máy chủ; trường bẫy `website` phải rỗng.
- **Luôn trả 202** `{ receiptId }` cho cả trường hợp trùng (không tiết lộ SĐT đã tồn tại); chống trùng xử lý trong nền (`DuplicateCandidate`).
- Bắt buộc khối `consent {purposeCode, policyVersion, granted, capturedAt}` (BQ-31); thiếu → 400.
- Không trả thông tin nội bộ nào; thân ≤ 16 KB; `utm` và `interest` bị cắt độ dài.

### 3.10. Bán hàng – `/api/v1/sal` (M09, E2)

| Method | Path | Quyền | Idem. | Mô tả | Lỗi chính |
|---|---|---|---|---|---|
| POST ★ | `/holds` | `sal.transaction.hold` | **B** | `{propertyId, customerId, opportunityId?, salesChannel, agencyPartnerId?, holdAmount?, note?}` → tạo `Transaction(HOLD)` + `Hold(ACTIVE)` + `statuses.sales=HOLD` trong một transaction (§4.1) | `SAL_PROPERTY_NOT_AVAILABLE`, `SAL_SALES_GATE_CLOSED`, `SAL_HOLD_LIMIT_EXCEEDED`, `SAL_FOREIGN_NOT_ELIGIBLE`, `PROP_PRICE_NOT_ACTIVE`, `RULE_NOT_CONFIGURED`, `CRM_CUSTOMER_PROTECTED` |
| GET ★ | `/holds/{id}` | `sal.transaction.view` | – | Chi tiết + thời gian còn lại | – |
| GET | `/holds?status=ACTIVE&mine=true` | `sal.transaction.view` | – | Giữ chỗ (của tôi/đội) | – |
| POST ★ | `/holds/{id}/release` | `sal.transaction.hold` (của mình) / `sal.transaction.release` (người khác) | O | `{reason, rowVersion}` → `Hold RELEASED`, `Transaction RELEASED`, SP `sales=AVAILABLE` | `SAL_HOLD_NOT_ACTIVE` |
| POST | `/holds/{id}/extend` | `sal.hold.extend` | O | Gia hạn trong trần của `SAL_HOLD_POLICY` | `SAL_HOLD_EXPIRED` |
| GET ★ | `/transactions` | `sal.transaction.view` | – | Lọc `projectId, subdivisionId, propertyId, customerId, status, salesChannel, agencyPartnerId, salesUserId, isActive, statusChangedFrom/To`; sort `transactionNo,statusChangedAt,createdAt` | – |
| GET ★ | `/transactions/{id}` | `sal.transaction.view` | – | Giao dịch + bên tham gia + hold/báo giá/cọc/HĐ/lịch (id + trạng thái) | – |
| GET | `/transactions/{id}/timeline` | `sal.transaction.view` | – | `TransactionStatusHistory` + sự kiện liên quan | – |
| PUT | `/transactions/{id}/parties` | `sal.transaction.update` | – | Bên mua/đồng sở hữu (trước khi ký HĐ) | `SAL_PARTY_SHARE_INVALID` |
| POST ★ | `/quotations/calculate` | `sal.quotation.calculate` | – (không lưu) | `{propertyId, paymentPlanTemplateId, salesPolicyIds[], customerId?, transactionId?, asOfDate?}` → giá, chiết khấu từng chính sách, VAT, KPBT, lịch dự kiến, kiểm tra trần, `requiresApproval` | `PROP_PRICE_NOT_ACTIVE`, `PROP_POLICY_CONFLICT`, `COL_CAP_EXCEEDED`, `RULE_NOT_CONFIGURED` |
| POST ★ | `/quotations` | `sal.quotation.issue` | **B** | Lưu `DRAFT` (máy chủ tính lại, **bỏ qua** mọi số tiền gửi lên) | như trên |
| GET ★ | `/quotations/{id}` · GET `/quotations?transactionId=` | `sal.quotation.view` | – | Báo giá + dòng chính sách + lịch | – |
| GET | `/quotations/{id}/pdf` | `sal.quotation.view` | – | Bản in (URL ký số tạm) | – |
| POST ★ | `/quotations/{id}/issue` | `sal.quotation.issue` | O | `DRAFT → ISSUED`, hoặc `→ PENDING_APPROVAL` nếu vượt `SAL_DISCOUNT_APPROVAL` | `SAL_QUOTATION_STALE_PRICE`, `INVALID_TRANSITION` |
| POST | `/quotations/{id}/approve`, `/reject` | `sal.quotation.approve` | O | Duyệt chiết khấu theo ngưỡng | `SELF_APPROVAL_FORBIDDEN` |
| POST ★ | `/quotations/{id}/accept` | `sal.quotation.accept` | O | `{rowVersion, acceptanceChannel, evidenceDocumentId?}` `ISSUED → ACCEPTED`; ghi `Transaction.AcceptedQuotationId`; báo giá `ISSUED` khác của giao dịch → `SUPERSEDED` | `SAL_QUOTATION_EXPIRED`, `SAL_QUOTATION_STALE_PRICE`, `SAL_QUOTATION_NO_TRANSACTION` |
| POST | `/quotations/{id}/cancel` | `sal.quotation.issue` | O | Hủy | `INVALID_TRANSITION` |
| POST | `/deposits` | `sal.deposit.create` | **B** | `{transactionId, amount, dueDate, signContractBy}` → `Deposit(PENDING_PAYMENT)` + lịch cọc (`col.PaymentSchedule` không `ContractId`, đợt `DEPOSIT`); hold → `CONVERTED`. Đề nghị cọc chưa thu tiền quá hạn nộp + `paymentGraceHours` bị job `sal-deposit-expiry` hủy (LD-003) | `SAL_DEPOSIT_EXCEEDS_POLICY`, `SAL_DEPOSIT_BELOW_MIN`, `SAL_SALES_GATE_CLOSED`, `SAL_HOLD_EXPIRED` |
| POST | `/deposits/direct` | `sal.deposit.create` + `sal.transaction.hold` + `sal.quotation.accept` | **B** | LD-060 G-C, chỉ khi `SAL_SALES_FLOW.skipHold = true`: `{quotationId, acceptanceChannel, evidenceDocumentId?, opportunityId?, amount, dueDate, signContractBy, note?}` – `quotationId` là báo giá tham khảo đã phát hành (chưa gắn giao dịch, có khách hàng) của căn đang mở bán. Một transaction CSDL: giao dịch HOLD + giữ chỗ 0 phút `CONVERTED`, báo giá → `ACCEPTED` trên giao dịch, rồi như `POST /deposits` (HOLD → BOOKED). Kiểm như giữ chỗ + đặt cọc (cổng ≥ HOLD và ≥ DEPOSIT, trần / tối thiểu cọc, khách hàng, định danh). Kênh đại lý: giữ chỗ trước | `SAL_HOLD_REQUIRED`, `SAL_DEPOSIT_BELOW_MIN`, `SAL_DEPOSIT_EXCEEDS_POLICY`, `SAL_SALES_GATE_CLOSED`, `SAL_PROPERTY_NOT_AVAILABLE`, `SAL_QUOTATION_HAS_TRANSACTION`, `SAL_QUOTATION_EXPIRED`, `SAL_QUOTATION_STALE_PRICE` |
| GET | `/deposits/{id}`, `/deposits?transactionId=&status=` | `sal.deposit.view` | – | Trạng thái `PAID` cập nhật theo phân bổ thu (sự kiện từ M12) | – |
| POST | `/deposits/{id}/agreement` | `sal.deposit.create` | B | Sinh thỏa thuận đặt cọc (gọi M11 `DEPOSIT_AGREEMENT`) | `CTR_TEMPLATE_NOT_APPROVED` |
| POST | `/cancellations` | `sal.cancellation.create` | **B** | `{transactionId, cancelType, reason, penaltyAmount, refundAmount}` → `DRAFT`, `collectedAmount` do máy chủ lấy từ M12 | `SAL_REFUND_EXCEEDS_COLLECTED` |
| POST | `/cancellations/{id}/submit`, `/approve`, `/reject` | `sal.cancellation.create` / `sal.cancellation.approve` (step-up) | O | Workflow `TRANSACTION_CANCEL`; APPROVED → giao dịch `CANCELLED/TERMINATED`, SP `sales=CANCELLED` (chờ `rerelease`), `payment=REFUND_PROCESSING`, yêu cầu hoàn tiền sang M12 | `SELF_APPROVAL_FORBIDDEN` |
| GET | `/cancellations[/{id}]` | `sal.transaction.view` | – | | – |
| POST | `/swaps` | `sal.swap.create` | **B** | `{fromTransactionId, toPropertyId, quotationInput}` → `UnitSwap DRAFT` + giao dịch mới `HOLD` giữ căn đích | `SAL_PROPERTY_NOT_AVAILABLE` |
| POST | `/swaps/{id}/submit`, `/approve`, `/reject` | `sal.swap.create` / `sal.swap.approve` | O | Workflow `UNIT_SWAP`; APPROVED → GD cũ `SWAPPED_OUT`, chuyển tiền bằng chứng từ nội bộ (M12) | – |
| POST | `/transfers` | `sal.transfer.create` | **B** | Chuyển nhượng HĐ `{transactionId, toParties[], transferFee}` | `SAL_PARTY_SHARE_INVALID`, `CRM_CONSENT_REQUIRED` |
| POST | `/transfers/{id}/submit`, `/approve`, `/reject`, `/complete` | `sal.transfer.create` / `sal.transfer.approve` | O | COMPLETED → đóng `TransactionParty` cũ, mở mới (giữ lịch sử thanh toán) | `INVALID_TRANSITION` |

**Đã triển khai (sprint 10 – ADR-017).** `POST /holds {propertyId, customerId, opportunityId?, salesChannel=DIRECT, note?}` (AGENCY và
`holdAmount > 0` ⇒ VALIDATION_ERROR ở lát này) · `GET /holds?status&mine&projectId&page&pageSize` · `GET /holds/{id}` (`remainingSeconds`) ·
`POST /holds/{id}/release|extend {rowVersion, reason}` (người khác: `sal.hold.release`) · `GET /transactions?projectId&propertyId&customerId&status&
salesUserId&isActive&mine&search` · `GET /transactions/{id}` (bên giao dịch, giữ chỗ/báo giá/cọc dạng `{id, no, status, amount, at}`) ·
`GET /transactions/{id}/timeline` · `PUT /transactions/{id}/parties {rowVersion, parties[{customerId, partyRole, ownershipPct}]}`
(`sal.transaction.party.manage`) · `POST /quotations/calculate {propertyId, paymentPlanTemplateId, customerId?, transactionId?, expectedSignDate?,
manualValues?}` → `{pricing, discountApproval, validityHours, warnings}` · `POST /quotations` (DRAFT) · `GET /quotations?transactionId&propertyId&
status` · `GET /quotations/{id}` · `POST /quotations/{id}/issue|cancel {rowVersion, reason?}` · `POST /quotations/{id}/accept {rowVersion,
acceptanceChannel: IN_PERSON|PORTAL|EMAIL|ZALO, evidenceDocumentId?}` · `POST /deposits {transactionId, amount, dueDate, signContractBy, note?}`
(`sal.deposit.create`, step-up) · `GET /deposits?transactionId&status` · `GET /deposits/{id}`. Duyệt chiết khấu: hộp duyệt workflow
(`QUOTATION_DISCOUNT`, biến thể = cấp duyệt). Mã lỗi mới: `SAL_HOLD_LIMIT_EXCEEDED`, `SAL_HOLD_EXTENSION_NOT_ALLOWED`, `SAL_NOT_TRANSACTION_OWNER`,
`SAL_TRANSACTION_NOT_ACTIVE`, `SAL_QUOTATION_EXPIRED`, `SAL_QUOTATION_ALREADY_ACCEPTED`, `SAL_QUOTATION_CUSTOMER_MISMATCH`, `SAL_NO_ACCEPTED_QUOTATION`,
`SAL_DEPOSIT_EXCEEDS_POLICY`, `SAL_DEPOSIT_EXISTS`, `SAL_CUSTOMER_PROFILE_INCOMPLETE`, `SAL_FOREIGN_NOT_ELIGIBLE`, `SAL_SALES_GATE_CLOSED`.
Chưa có: khóa idempotency, `/quotations/{id}/pdf`, chuyển nhượng, đại lý.

**Đã triển khai (sprint 11 – ADR-018).** `POST /cancellations {transactionId, cancelType: CUSTOMER_REQUEST|PAYMENT_DEFAULT|DEVELOPER_DECISION|OTHER,
reason}` → DRAFT (chỉ BOOKED/DEPOSITED; `collectedAmount` máy chủ tính, > 0 ⇒ `SAL_CANCELLATION_REQUIRES_COLLECTION`) · `POST /cancellations/{id}/submit|discard
{rowVersion, reason?}` (`sal.cancellation.create`) · `GET /cancellations?transactionId&status` · `GET /cancellations/{id}` (`sal.cancellation.view`) ·
`POST /swaps {fromTransactionId, toPropertyId, reason}` → giao dịch đích HOLD + `UnitSwap DRAFT` (nguồn HOLD/BOOKED, chưa thu tiền, cùng dự án) ·
`POST /swaps/{id}/submit|discard {rowVersion, reason?}` (trình cần báo giá căn đích đã chấp nhận) · `GET /swaps?transactionId&status` (nguồn hoặc
đích) · `GET /swaps/{id}`. Duyệt: hộp duyệt workflow `TRANSACTION_CANCEL` (STANDARD/WITH_MONEY), `UNIT_SWAP` (STANDARD/LOWER_PRICE). Mã lỗi mới:
`SAL_OPEN_CHANGE_REQUEST`, `SAL_CANCELLATION_EXISTS`, `SAL_CANCELLATION_REQUIRES_COLLECTION`, `SAL_SWAP_EXISTS`, `SAL_SWAP_REQUIRES_COLLECTION`,
`SAL_SWAP_OTHER_PROJECT`, `WF_SELF_APPROVAL`. Chưa có: hoàn/phạt/chuyển tiền (M12), thanh lý sau HĐ, chuyển nhượng.

### 3.11. Hợp đồng – `/api/v1/ctr` (M11, E3)

> **Đã triển khai (sprint 13 – ADR-020):** `GET/POST /templates`, `GET /templates/{id}`, `POST /templates/{id}/submit|discard|retire`;
> `GET/POST /contracts`, `GET /contracts/{id}` (gồm phiên bản, kết quả kiểm tra, lịch dự kiến), `POST /contracts/{id}/versions`,
> `/checks/run`, `/legal-review`, `/record-signed`, `/verify-signed`, `/cancel`; thẩm quyền ký ở `/api/v1/core/signing-authorities`
> (GET, POST, `{id}/approve`, `{id}/revoke`). Bảng dưới là thiết kế đầy đủ; lệch có chủ ý ghi ở ADR-020.

| Method | Path | Quyền | Idem. | Mô tả | Lỗi chính |
|---|---|---|---|---|---|
| GET | `/templates?contractKind&projectId&status` · `/templates/{id}` | `ctr.template.view` | – | Mẫu + `mergeFieldsJson` | – |
| POST/PUT | `/templates[/{id}]` | `ctr.template.manage` | O/– | Tạo phiên bản `DRAFT` (tệp DOCX qua `doc`) | `CTR_TEMPLATE_MERGE_FAILED` (trường lạ) |
| POST | `/templates/{id}/submit`, `/approve`, `/reject`, `/retire` | `ctr.template.manage` / `ctr.template.approve` | O | Workflow `CONTRACT_TEMPLATE` (pháp chế) | `SELF_APPROVAL_FORBIDDEN` |
| POST | `/templates/{id}/preview` | `ctr.template.view` | – | Trộn thử với `transactionId` → PDF tạm | `CTR_TEMPLATE_MERGE_FAILED` |
| POST ★ | `/contracts/from-transaction` | `ctr.contract.create` | **B** | `{transactionId, contractKind, templateId?, signerUserId?}` → `Contract DRAFT` lấy giá trị từ báo giá `ACCEPTED`, sinh `ContractVersion 1` + tệp; giao dịch → `CONTRACT_DRAFTING` | `CTR_CONTRACT_EXISTS`, `CTR_NO_ACCEPTED_QUOTATION`, `CTR_TEMPLATE_NOT_APPROVED`, `SAL_SALES_GATE_CLOSED` |
| GET ★ | `/contracts/{id}` · GET `/contracts` | `ctr.contract.view` | – | Lọc `projectId, transactionId, contractKind, status, signedDateFrom/To` | – |
| PUT | `/contracts/{id}` | `ctr.contract.update` | – | Sửa điều khoản cho phép khi `DRAFT/CHECKING` → tạo phiên bản mới, kết quả kiểm tra cũ hết hiệu lực | `IMMUTABLE_RECORD` |
| POST ★ | `/contracts/{id}/checks/run` | `ctr.contract.check` | O | Chạy 10 mã kiểm tra (02 §8) trên phiên bản hiện hành → `CHECKING`; ghi `ContractCheck` | `INVALID_TRANSITION` |
| GET ★ | `/contracts/{id}/checks?versionNo=` | `ctr.contract.view` | – | Kết quả kiểm tra | – |
| POST ★ | `/contracts/{id}/submit` | `ctr.contract.submit` | O | Trình workflow `SALE_CONTRACT` (`LEGAL_REVIEW → PENDING_APPROVAL`) | `CTR_CHECKS_FAILED`, `CTR_CHECKS_OUTDATED`, `NO_APPROVER` |
| POST | `/contracts/{id}/approve`, `/reject` | `ctr.contract.approve` (step-up) | O | Duyệt → `APPROVED`; lịch HĐ `col.PaymentSchedule DRAFT` được dựng | `SELF_APPROVAL_FORBIDDEN`, `CTR_SIGNER_NOT_AUTHORIZED` |
| POST | `/contracts/{id}/signing-requests` | `ctr.contract.sign` | **B** | Gửi ký số `{providerCode, signers[]}` → `SENT_FOR_SIGNING` | `CTR_ESIGN_PROVIDER_ERROR`, `CTR_SIGNER_NOT_AUTHORIZED` |
| GET | `/contracts/{id}/signing-requests` | `ctr.contract.view` | – | Trạng thái `SignatureRequest` | – |
| POST | `/contracts/{id}/mark-signed` | `ctr.contract.sign` (step-up) | B | Ký tươi: `{signedDate, signedDocumentId, rowVersion}` → `SIGNED`; phát `Contract.Signed` | `INVALID_TRANSITION` |
| POST | `/contracts/{id}/cancel` | `ctr.contract.update` | O | Hủy HĐ chưa ký | `INVALID_TRANSITION` |
| GET | `/contracts/{id}/versions` | `ctr.contract.view` | – | `ContractVersion` (số, SHA-256, ghi chú) | – |
| GET | `/contracts/{id}/versions/{versionNo}/download-url` | `ctr.contract.download` | – | URL ký tạm; audit tải | – |
| POST | `/contracts/{id}/appendices` | `ctr.contract.create` | B | Phụ lục (`ParentContractId`) | – |

### 3.12. Lịch thanh toán & thu tiền – `/api/v1/col` (M12, E3)

> **Đã triển khai (sprint 12–14 – ADR-019, ADR-021):** `GET /col/schedules?transactionId=`, `GET /col/installments?projectId&status&overdueOnly&dueTo`
> (công nợ theo đợt, tổng còn phải thu/quá hạn); phiếu thu ở `/api/v1/pay`: `GET/POST /receipts` (`unallocatedOnly`), `POST /receipts/{id}/confirm|cancel`,
> `POST /receipts/{id}/allocations` (phân bổ tay), `POST /allocations/{id}/reverse` (đảo, step-up). Bảng dưới là thiết kế đầy đủ.

| Method | Path | Quyền | Idem. | Mô tả | Lỗi chính |
|---|---|---|---|---|---|
| GET ★ | `/schedules?transactionId=&contractId=&isCurrent=` | `col.schedule.view` | – | Lịch (mọi phiên bản) | – |
| GET ★ | `/schedules/{id}` | `col.schedule.view` | – | Lịch + đợt (`amountDue/Paid/Waived`, `outstandingAmount`, `status`) + `capCheck` | – |
| POST | `/schedules/preview` | `col.schedule.view` | – | Dựng thử từ HĐ/báo giá (không lưu) | `COL_CAP_EXCEEDED` |
| POST | `/schedules/{id}/activate` | `col.schedule.manage` | O | `DRAFT → ACTIVE` (tự động khi `Contract.Signed`; thủ công cho ngoại lệ) – chuyển số đã thu đợt cọc | `COL_CAP_EXCEEDED` |
| POST | `/schedules/{id}/revise` | `col.schedule.manage` (step-up) | B | Phiên bản mới (`SUPERSEDED` bản cũ) – phụ lục/điều chỉnh | `COL_CAP_EXCEEDED` |
| GET | `/installments?status=&dueDateFrom/To&projectId&overdueDaysFrom` | `col.installment.view` | – | Danh sách đợt (tuổi nợ) | – |
| GET | `/receipts`, `/receipts/{id}` | `col.receipt.view` | – | Phiếu thu (`pay.ReceiptVoucher`) + phân bổ | – |
| POST | `/receipts` | `col.receipt.create` | **B** | Phiếu thu thủ công (tiền mặt/CK) `{receiptDate, amount, method, bankAccountId?, payerCustomerId, transactionId?, reference}` | `PERIOD_CLOSED` |
| POST | `/receipts/{id}/confirm` | `col.receipt.confirm` | O | Xác nhận khớp sao kê (SoD: người lập ≠ người xác nhận) | `SOD_VIOLATION` |
| POST ★ | `/receipts/{id}/allocation-suggestions` | `col.receipt.allocate` | – (không lưu) | Gợi ý theo VA/nội dung CK/số tiền, thứ tự đợt đến hạn sớm nhất; trả `confidence` | – |
| POST ★ | `/receipts/{id}/allocations` | `col.receipt.allocate` | **B** | `{rowVersion, lines[{installmentId, amount}]}` → `InstallmentAllocation`, cập nhật `AmountPaid` có điều kiện, trạng thái đợt, `Deposit.PaidAmount`; phát `Installment.Paid` | `COL_ALLOCATION_EXCEEDS_RECEIPT`, `COL_ALLOCATION_EXCEEDS_OUTSTANDING`, `COL_INSTALLMENT_NOT_PAYABLE`, `COL_RECEIPT_NOT_CONFIRMED` |
| POST | `/allocations/{id}/reverse` | `col.allocation.reverse` (step-up) | **B** | Dòng âm `ReversalOfId`, lý do bắt buộc | `INVALID_TRANSITION` |
| POST | `/receipts/{id}/refunds` | `col.refund.create` | **B** | Hoàn tiền theo hủy giao dịch đã duyệt | `SAL_REFUND_EXCEEDS_COLLECTED` |
| GET | `/virtual-accounts?transactionId=` | `col.va.view` | – | VA | – |
| POST | `/virtual-accounts` | `col.va.manage` | **B** | `{transactionId, bankConnectionId}` → cấp VA (adapter ngân hàng hoặc dải số cấu hình) | `COL_VA_ALREADY_ACTIVE`, `UPSTREAM_UNAVAILABLE` |
| POST | `/virtual-accounts/{id}/close` | `col.va.manage` | O | | – |
| GET | `/bank-events?status=UNMATCHED` | `col.receipt.view` | – | Hàng đợi tiền về chưa khớp (từ webhook/sao kê) | – |
| POST | `/bank-events/{id}/match` | `col.receipt.create` | **B** | Ghép thủ công dòng sao kê → phiếu thu | `CONFLICT` |
| POST | `/late-interest/runs` | `col.interest.run` | **B** | `{asOfDate, projectId?}` → 202 operation; tạo `LateInterestAccrual ACCRUED` | `COL_INTEREST_RUN_OVERLAP`, `RULE_NOT_CONFIGURED` |
| GET | `/late-interest/accruals?installmentId&status` | `col.interest.view` | – | Lãi đã tính (kèm phiên bản quy tắc) | – |
| POST | `/late-interest/bills` | `col.interest.bill` | **B** | `{accrualIds[]}` → đợt `LATE_INTEREST` (cần duyệt) | `INVALID_TRANSITION` |
| POST | `/waivers` | `col.waiver.create` | **B** | `{installmentId \| lateInterestAccrualId, amount, reason}` | `COL_WAIVER_EXCEEDS_OUTSTANDING` |
| POST | `/waivers/{id}/submit`, `/approve`, `/reject` | `col.waiver.create` / `col.waiver.approve` (step-up) | O | Workflow `COLLECTION_WAIVER` | `SELF_APPROVAL_FORBIDDEN` |
| GET | `/dunning-actions?stage&status&installmentId` | `col.dunning.view` | – | Kế hoạch nhắc nợ | – |
| POST | `/dunning/plan` | `col.dunning.manage` | B | Lập kế hoạch theo ngày (job cũng chạy) | – |
| POST | `/dunning-actions/{id}/approve`, `/cancel`, `/send-now` | `col.dunning.approve` / `.manage` | O | Gửi qua kênh (SMS/Zalo/email) | `CRM_CONSENT_REQUIRED`, `UPSTREAM_UNAVAILABLE` |
| GET | `/aging?asOfDate&projectId&groupBy` | `col.installment.view` | – | Tuổi nợ (từ `rpt.vw_Installment`) | – |

**Đã triển khai (sprint 12 – ADR-019).** `GET /api/v1/col/schedules?transactionId=` (`col.schedule.view`; lịch mọi phiên bản + đợt:
`amountDue/amountPaid/amountWaived/outstanding/status`) · `GET /api/v1/pay/receipts?transactionId=&status=&page=` · `GET /api/v1/pay/receipts/{id}`
(kèm `allocations`) (`pay.receipt.view`) · `POST /api/v1/pay/receipts {transactionId, receiptChannel: BANK_TRANSFER|CASH|POS, receivedDate,
amount, bankReference?, description?, payerCustomerId?}` (`pay.receipt.create`; lỗi `PAY_RECEIPT_DUPLICATE` 409, `PAY_TRANSACTION_CLOSED`,
`COL_NO_SCHEDULE`) · `POST /api/v1/pay/receipts/{id}/confirm` (`pay.receipt.confirm`, step-up; xác nhận + phân bổ vào đợt cọc + cập nhật cọc /
giao dịch; trả thêm `deposits[{depositStatus, paidAmount, transactionStatus, note}]`; lỗi `PAY_SELF_CONFIRM`, `INVALID_TRANSITION`) ·
`POST /api/v1/pay/receipts/{id}/cancel {reason}` (`pay.receipt.create`; chỉ phiếu chờ xác nhận). Lịch cọc do `POST /sal/deposits` tạo, không có
endpoint tạo lịch. Các dòng khác của bảng trên chưa triển khai.

Webhook ngân hàng: `POST /api/v1/integrations/banks/{providerCode}/webhooks/{connectionKey}` (§1.14). Quản lý kết nối/khóa webhook port
ConBase: `/api/v1/col/bank-connections[/{id}]`, `/{id}/webhook-key` (`pay.bank.manage` + `core.integration.manage`).

### 3.13. Cổng – `/api/v1/customer/*` (E3, chỉ đọc) và `/api/v1/agency/*` (E4)

Quyền cổng được cấp ngầm theo vai trò "Khách hàng (cổng)"/"Đại lý (cổng)"; phạm vi luôn là `CustomerId`/`PartnerId` của phiên. Mọi phản hồi
dùng DTO riêng của cổng (không lộ trường nội bộ: người duyệt, ghi chú nội bộ, giá vốn, điểm lead).

| Method | Path | Quyền | Idem. | Mô tả | Lỗi chính |
|---|---|---|---|---|---|
| GET | `/customer/me` | `portal.profile.view` | – | Hồ sơ che (tên, SĐT/email che), danh sách giao dịch của tôi | – |
| GET | `/customer/contracts` · `/customer/contracts/{id}` | `portal.contract.view` | – | HĐ `SIGNED+` mà khách là BUYER/CO_BUYER hiện hành | 404 |
| GET | `/customer/contracts/{id}/documents/{versionNo}/download-url` | `portal.contract.view` | – | Bản HĐ đã ký (URL tạm, audit) | – |
| GET | `/customer/contracts/{id}/schedule` | `portal.schedule.view` | – | Lịch hiện hành: đợt, hạn, phải thu, đã thu, còn lại | – |
| GET | `/customer/contracts/{id}/receipts` | `portal.receipt.view` | – | Phiếu thu đã phân bổ | – |
| GET | `/customer/contracts/{id}/payment-instructions` | `portal.schedule.view` | – | VA/số TK + nội dung CK chuẩn + QR VietQR | – |
| GET | `/customer/notifications` | `portal.profile.view` | – | Nhắc hạn, thông báo mốc | – |
| GET | `/agency/me` | `agy.profile.view` | – | Hồ sơ đại lý (E3: chỉ để đăng nhập thử cổng) | – |
| – | `/agency/inventory`, `/agency/holds`, `/agency/leads`, `/agency/commissions` | `agy.*` | – | **E4** – sẽ đặc tả cùng M10 | – |

### 3.14. AI (khung, chi tiết ở 09)
`POST /api/v1/ai/conversations` · `POST /api/v1/ai/conversations/{id}/messages` (SSE, §1.13) · `GET /api/v1/ai/runs/{id}[/events]` ·
`POST /api/v1/ai/runs/{id}/cancel` · `GET/POST /api/v1/ai/proposals[/{id}/approve|reject]` (Approval Center). Quyền `ai.chat.use`,
`ai.proposal.approve`; công cụ AI gọi lại **chính các service ở §3** dưới quyền người hỏi – không có endpoint "AI riêng" ghi dữ liệu.

**Đã triển khai (sprint 5, lát 1 – ADR-012).** `POST /ai/chat` `{conversationId?, message, context?:{type,id}, channel?}` (không streaming;
quyền `ai.assistant.use`; trả `answer`, `status` ANSWERED/BLOCKED_FORBIDDEN_ACTION/MODEL_REFUSED/INCOMPLETE, `contextStatus`, `toolsUsed`,
`model`, `fallbackUsed`) · `GET /ai/conversations` · `GET /ai/conversations/{id}/messages` (chỉ chủ hội thoại) ·
`GET|PUT /ai/admin/settings` · `GET|POST /ai/admin/providers` · `GET|POST /ai/admin/models`, `PUT /ai/admin/models/{id}/status` ·
`GET|PUT /ai/admin/profiles` · `GET|PUT /ai/admin/budgets` · `GET /ai/admin/usage?periodMonth=` · `GET|POST /ai/admin/data-policies`,
`POST /ai/admin/data-policies/{id}/submit` (duyệt qua hộp thư workflow). Quyền: `ai.admin.manage` (C, step-up), `ai.datapolicy.manage`,
`ai.datapolicy.approve` (HumanOnly), `ai.usage.view`. SSE, runs, proposals: các lát sau.


### 3.15. Bổ sung ADR-076 … ADR-088 (Phase 3)

Theo ADR-063 **mọi POST nghiệp vụ bắt buộc `Idempotency-Key`** (cột Idem. = B); GET / PUT / DELETE không cần. Quyền ghi ở đây là quyền chức
năng tối thiểu – phạm vi dữ liệu (pháp nhân, dự án, đối tác) vẫn theo 05 §3 và RLS. Danh mục quyền, mức rủi ro, step-up, HumanOnly: 05 §7.10.

#### 3.15.1. Hoa hồng đại lý – `/api/v1/agy/commission`, `/api/v1/agy/partners` (M10, ADR-076, ADR-080)

| Method | Path | Quyền | Idem. | Mô tả | Lỗi chính |
|---|---|---|---|---|---|
| GET | `/commission/policies?status=` · `/commission/policies/{id}` | `agy.commission.view` | – | Chính sách + phiên bản, phạm vi, quy tắc JSON | – |
| POST / PUT | `/commission/policies` · `/commission/policies/{id}` | `agy.commission.policy.manage` | B / – | Lập / sửa bản nháp (quy tắc JSON chặt: `PERCENT`, `FIXED`, `TIERED`, `BONUS`, giai đoạn tổng 100 %) | `VALIDATION_ERROR` |
| POST | `/commission/policies/{id}/versions` | `agy.commission.policy.manage` | B | Sao chép thành phiên bản nháp mới (bản đã trình bị khóa) | – |
| POST | `/commission/policies/{id}/submit` | `agy.commission.policy.manage` | B | Trình workflow `AGENCY_COMMISSION_POLICY` | `AGY_COMMISSION_POLICY_AMBIGUOUS`, `WF_NOT_CONFIGURED` |
| POST | `/commission/policies/{id}/retire` | `agy.commission.policy.approve` (step-up) | B | Ngừng áp dụng | `STEP_UP_REQUIRED` |
| POST | `/commission/policies/{id}/simulate` | `agy.commission.policy.manage` | B | Thử chính sách trên giao dịch mẫu (≤ 200) hoặc giao dịch thật của một đại lý – chỉ đọc, không lưu | – |
| GET | `/commission/lines?partnerId&transactionId&status&lineType&statementId&from&to&page` | `agy.commission.view` | – | Dòng hoa hồng (căn cứ JSON, mã căn) | – |
| POST | `/commission/recalculate` | `agy.commission.statement.manage` | B | Tính lại tất định, idempotent (cũng chạy bằng job `agy-commission-recalc` mỗi giờ) | – |
| GET | `/commission/statements?partnerId&status&page` · `/commission/statements/{id}` | `agy.commission.view` | – | Bảng kê theo pháp nhân + đại lý + kỳ, tổng theo căn, khối thuế | – |
| POST | `/commission/statements` | `agy.commission.statement.manage` | B | Lập bảng kê kỳ (gom dòng EARNED; một bảng kê hiệu lực mỗi kỳ) | – |
| POST | `/commission/statements/{id}/adjustments` · `/adjustments/{lineId}/remove` | `agy.commission.statement.manage` | B | Dòng điều chỉnh tay `MANUAL` (bắt buộc lý do, audit) | – |
| POST | `/commission/statements/{id}/submit` · `/cancel` | `agy.commission.statement.manage` | B | Trình workflow `AGENCY_COMMISSION_STATEMENT` (chốt loại người nhận, tính TNCN) / hủy khi DRAFT, SUBMITTED | `AGY_PAYEE_PROFILE_REQUIRED`, `RULE_NOT_CONFIGURED` |
| POST | `/commission/statements/{id}/invoice` | `agy.commission.statement.manage` | B | Nhập hóa đơn GTGT của đại lý **đúng như phát hành**; lệch tổng / thuế ⇒ cảnh báo, không tự sửa | `RULE_NOT_CONFIGURED` (`COMMISSION_VAT_EXPECTED_RATE`) |
| GET | `/commission/statements/{id}/export-hronline` | `agy.commission.statement.manage` | – | CSV cho người nhận là nhân viên (ghi `ExportedAt` + audit) | – |
| POST | `/commission/statements/{id}/mark-paid` | `agy.commission.statement.manage` | B | Ghi đã chi **ngoài hệ thống**: số chứng từ, ngày, hình thức `BANK_TRANSFER` / `CASH` (cờ tiền mặt từ ngưỡng). Không chuyển tiền | `AGY_COMMISSION_INVOICE_REQUIRED`, `AGY_COMMISSION_EMPLOYEE_EXPORT_ONLY` |
| GET | `/commission/tax-parameters?legalEntityId&onDate` | `agy.commission.view` | – | Trạng thái 5 quy tắc thuế / hạch toán đã duyệt (không có giá trị mặc định) | – |
| POST | `/commission/accounting/sync` | `agy.commission.statement.manage` | B | Cập nhật sự kiện hạch toán và phân bổ theo căn (lũy đẳng); chỉ là nguồn cho bút toán **nháp** của ADR-041 | – |
| GET | `/commission/accounting/events?legalEntityId&statementId&transactionId&sourceType&from&to` | `agy.commission.view` | – | Sự kiện hạch toán + trạng thái bút toán | – |
| GET | `/commission/reports/pit` · `/reports/deferred` · `/reports/recognised` · `/reports/{report}/export` | `agy.commission.view` | – | Sổ khấu trừ TNCN, hoa hồng treo theo căn, đã phân bổ theo kỳ; xuất CSV | – |
| GET / PUT | `/partners/{id}/tax-profile` | `agy.partner.view` / `agy.partner.manage` | – | Hồ sơ thuế người nhận (`DOANH_NGHIEP` / `CA_NHAN` / `NHAN_VIEN`, id giấy tờ – không lưu số CCCD / MST cá nhân ở cột) | `VALIDATION_ERROR` |

Cổng đại lý `/api/v1/agency/me`: `GET /commission/lines`, `GET /commission/statements[/{id}]` (chỉ bảng kê đã trình),
`POST /commission/statements/{id}/confirm|dispute` (khiếu nại cần ghi chú) – người dùng `AGENCY`, phạm vi `PartnerId` của tài khoản.

#### 3.15.2. Report Studio & dashboard động – `/api/v1/rpt` (M19, ADR-077, ADR-078, ADR-084)

| Method | Path | Quyền | Idem. | Mô tả | Lỗi chính |
|---|---|---|---|---|---|
| GET | `/dashboards` · `/dashboards/templates` · `/dashboards/{id}` | `rpt.report.view` | – | Dashboard của tôi + được chia sẻ; 4 mẫu trong mã | – |
| GET / PUT | `/dashboards/home` | `rpt.report.view` | – | Dashboard trang chủ của người dùng | – |
| POST | `/dashboards/preview` | `rpt.report.view` | B | Xem trước một widget (biên dịch như studio, cần quyền nguồn của bộ dữ liệu) | – |
| POST / PUT / DELETE | `/dashboards` · `/dashboards/{id}` (`?rowVersion=` khi xoá) | `rpt.report.manage` | B / – / – | Tạo, sửa, xoá mềm (chỉ người tạo) | `RPT_DASHBOARD_EXISTS`, `RPT_DASHBOARD_NOT_OWNER` |
| POST | `/dashboards/from-template` · `/dashboards/{id}/duplicate` | `rpt.report.manage` | B | Tạo từ mẫu (bỏ widget không có quyền) / nhân bản | `RPT_TEMPLATE_NO_DATASET` |
| GET | `/dashboards/{id}/widgets/{wid}/data?from&to&projectId&legalEntityId` | `rpt.report.view` + quyền nguồn | – | Dữ liệu luôn tính cho **người xem** | – |
| GET | `/dashboards/{id}/widgets/{wid}/export.csv` | `rpt.report.view` + `rpt.report.export` | – | CSV một widget (audit `EXPORT`) | – |
| GET | `/studio/datasets` | `rpt.report.view` | – | Danh mục bộ dữ liệu người dùng được xem (cột, nhãn danh mục, cột trường tuỳ chỉnh khi có `prj.project.view`) | – |
| GET | `/studio/reports/{id}/export.xlsx` | `rpt.report.export` | – | Xuất Excel (không công thức, chặn chèn công thức) | – |
| GET / PUT / DELETE | `/studio/reports/{id}/schedule` | `rpt.report.manage` (PUT thêm `rpt.report.export`) | – | Lịch gửi email; mỗi người nhận nhận số liệu theo quyền của chính họ (người nhận không đủ quyền bị bỏ qua, có ghi lý do) | `VALIDATION_ERROR` |
| POST | `/studio/reports/{id}/schedule/run` | `rpt.report.manage` + `rpt.report.export` | B | Gửi ngay một lần | – |

Bộ dữ liệu mới (khai báo trong `StudioCatalogue`): ADR-078 `CS_TICKETS`, `RECEIVABLE_AGING`, `PURCHASE_ORDERS`, `BUDGET_COMMITMENT`,
`HANDOVER_ITEMS`, `MARKETING_FUNNEL`, `AGENCY_SALES`; ADR-084 `COMMISSION_LINES` (`agy.commission.view`). Truy vấn vẫn qua `POST /studio/query`.

#### 3.15.3. Trường tuỳ chỉnh – `/api/v1/core/custom-fields` (ADR-079)

| Method | Path | Quyền | Idem. | Mô tả | Lỗi chính |
|---|---|---|---|---|---|
| GET | `/entity-types` | đăng nhập nội bộ (chỉ loại mà người dùng có quyền xem) | – | Loại đối tượng, kiểu trường, mẫu kiểm tra | – |
| GET | `/definitions?entityType&includeInactive` | `core.customfield.manage` hoặc quyền xem của đối tượng | – | Định nghĩa + lựa chọn | – |
| GET | `/definitions/{id}` | `core.customfield.manage` | – | | – |
| POST / PUT | `/definitions` · `/definitions/{id}` | `core.customfield.manage` | B / – | Thêm / sửa / ngừng dùng trường | `CF_PII_NOT_ALLOWED`, `CF_TYPE_LOCKED`, `CF_OPTION_IN_USE` |
| POST | `/definitions/reorder` | `core.customfield.manage` | B | Sắp xếp | – |
| GET / PUT | `/values/{entityType}/{entityId}` | quyền xem / sửa của đối tượng chủ (+ `core.customfield.sensitive.view` cho trường nhạy cảm) | – | Giá trị; audit `CUSTOM_FIELDS_UPDATE` | `VALIDATION_ERROR` |

#### 3.15.4. Quy tắc tự động hoá – `/api/v1/automation` (ADR-081)

| Method | Path | Quyền | Idem. | Mô tả | Lỗi chính |
|---|---|---|---|---|---|
| GET | `/catalog` | `automation.rule.view` | – | Sự kiện (mỗi sự kiện có trường kiểu chặt – chỉ mã / id / số / ngày, không PII), toán tử, hành động cho phép (`NOTIFY`, `CREATE_TASK`, `SEND_MESSAGE`) | – |
| GET | `/templates` | `automation.rule.manage` | – | Mẫu quy tắc gợi ý | – |
| GET | `/rules?status=` · `/rules/{id}` · `/executions?ruleId&status&take` | `automation.rule.view` | – | Quy tắc, phiên bản, nhật ký thực thi | – |
| POST / PUT | `/rules` · `/rules/{id}` | `automation.rule.manage` | B / – | Soạn / sửa (sửa quy tắc đang chạy ⇒ phiên bản nháp mới) | `AUTOMATION_ACTION_NOT_ALLOWED`, `AUTOMATION_SCOPE_FIXED`, `AUTOMATION_VERSION_SUBMITTED` |
| POST | `/rules/{id}/submit` · `/pause` · `/dry-run?days=` | `automation.rule.manage` | B | Trình; tạm dừng; chạy thử trên sự kiện gần đây (không tác dụng phụ) | – |
| POST | `/rules/{id}/activate` · `/reject` · `/resume` | `automation.rule.activate` (step-up) | B | Người thứ hai kích hoạt / từ chối (lý do bắt buộc) / chạy lại | `SOD_VIOLATION`, `STEP_UP_REQUIRED` |

Sự kiện CRM (nguồn `CrmAutomationTriggers`): `LEAD_CREATED`, `LEAD_ASSIGNED`, `LEAD_STATUS_CHANGED`, `LEAD_CONVERTED`,
`LEAD_FIRST_CONTACT_OVERDUE` (lịch) và `OPPORTUNITY_STAGE_CHANGED` (outbox `Opportunity.StageChanged` của ADR-088: đóng thắng / thua, mở lại) với
trường `opportunity_code`, `stage`, `previous_stage`, `lost_reason_code`, `project_id`, `owner_user_id` – không có tên khách, ghi chú đóng hay
dữ liệu liên hệ. Giai đoạn lấy từ sự kiện (hành động có trễ kiểm lại điều kiện với đúng thay đổi đó); người phụ trách cơ hội là `OWNER`, khách của
cơ hội là đích của `SEND_MESSAGE` (vẫn kiểm đồng ý) và việc `CREATE_TASK`.

#### 3.15.5. Danh mục động & phạt chậm thanh toán – `/api/v1/core/catalogues`, `/api/v1/col/penalties` (ADR-082)

| Method | Path | Quyền | Idem. | Mô tả | Lỗi chính |
|---|---|---|---|---|---|
| GET | `/core/catalogues/types` | `core.catalogue.manage` | – | Loại danh mục + số mục | – |
| GET | `/core/catalogues/{typeCode}/items?includeInactive` | đăng nhập nội bộ | – | Mục (nhãn tenant, cấp cha) – nguồn dropdown | – |
| POST | `/core/catalogues/{typeCode}/items` | `core.catalogue.manage` | B | Thêm mục (mã không đổi về sau) | `CATALOGUE_CODE_EXISTS`, `CATALOGUE_CUSTOM_NOT_ALLOWED`, `CATALOGUE_CHILDREN_NOT_ALLOWED` |
| PUT | `/core/catalogues/items/{id}` | `core.catalogue.manage` | – | Đổi nhãn, thứ tự | `CATALOGUE_SYSTEM_LOCKED` |
| POST | `/core/catalogues/items/{id}/deactivate` · `/activate` | `core.catalogue.manage` | B | Ngưng / dùng lại | – |
| DELETE | `/core/catalogues/items/{id}` | `core.catalogue.manage` | – | Xoá mục **chưa dùng** | `CATALOGUE_ITEM_IN_USE` |
| GET | `/col/penalties/policies?projectId&status` · `/policies/{id}` | `col.penalty.view` | – | Chính sách phạt (phiên bản, phạm vi) | – |
| POST | `/col/penalties/policies` · `/policies/{id}/submit` | `col.penalty.policy.manage` | B | Lập nháp / trình workflow `LATE_PENALTY_POLICY` | `COL_PENALTY_POLICY_OVERLAP` |
| POST | `/col/penalties/policies/{id}/retire` | `col.penalty.policy.approve` (step-up) | B | Ngưng chính sách | – |
| GET | `/col/penalties/preview?transactionId&asOf&policyId` | `col.penalty.view` | – | Tính thử (cả với chính sách nháp) – không lưu | – |
| GET | `/col/penalties/notices?projectId&transactionId&status` · `/notices/{id}` | `col.penalty.view` | – | Thông báo phạt | – |
| POST | `/col/penalties/notices/run` | `col.penalty.notice.manage` | B | Lập thông báo phạt nháp cho một kỳ | – |
| POST | `/col/penalties/notices/{id}/approve` | `col.penalty.notice.approve` (step-up) | B | Người thứ hai duyệt | `COL_PENALTY_SELF_APPROVAL` |
| POST | `/col/penalties/notices/{id}/issue` · `/cancel` · `/waive-request` | `col.penalty.notice.manage` | B | Phát hành (khách thấy trên cổng) / hủy nháp / đề nghị miễn | – |
| POST | `/col/penalties/notices/{id}/waive-approve` · `/waive-reject` | `col.penalty.waive.approve` (step-up) | B | Duyệt / từ chối miễn phạt | `COL_PENALTY_SELF_APPROVAL` |

Cổng khách hàng: `GET /api/v1/customer/me/penalty-notices` (thông báo đã phát hành của chính khách). Phạt **không** tự thu, không ghi sổ.

#### 3.15.6. Khuyến mãi – `/api/v1/sal/promotions` (ADR-083)

| Method | Path | Quyền | Idem. | Mô tả | Lỗi chính |
|---|---|---|---|---|---|
| POST | `/promotions/simulate` | `prop.salespolicy.view` | B | Mô phỏng chỉ đọc 1–20 căn cùng dự án: ưu đãi áp dụng, cộng dồn, suất / ngân sách còn lại | – |
| GET | `/promotions/usage?projectId&from&to` | `prop.salespolicy.view` | – | Báo cáo sử dụng suất / ngân sách | – |

Khuyến mãi được cấu hình trong chính sách bán hàng (`/prop/sales-policies`, quyền `prop.salespolicy.*`); khi chấp nhận báo giá hết suất ⇒
`SAL_PROMOTION_QUOTA_EXHAUSTED` (409); vượt trần cộng dồn của `PROP_PROMOTION_STACKING` ⇒ cần duyệt chiết khấu theo bậc.

#### 3.15.7. Tạo tài liệu từ mẫu Word – `/api/v1/ctr` (ADR-085)

| Method | Path | Quyền | Idem. | Mô tả | Lỗi chính |
|---|---|---|---|---|---|
| POST | `/templates/merge` (multipart `file` + thông tin mẫu) | `ctr.template.manage` | B | Tải mẫu `.docx` có trường trộn (≤ 5 MB, không macro); duyệt qua workflow `DOC_TEMPLATE` với `doc.template.approve` (step-up, HumanOnly, người tải lên không duyệt) | `DOCGEN_TEMPLATE_NOT_DOCX`, `DOCGEN_TEMPLATE_TOO_LARGE`, `DOCGEN_MACRO_NOT_ALLOWED`, `DOCGEN_TEMPLATE_INVALID`, `DOCGEN_UNKNOWN_FIELDS`, `DOCGEN_SENSITIVE_FIELD` |
| GET | `/templates?documentType&mergeOnly&…` | `ctr.template.view` | – | Lọc mẫu trộn theo loại tài liệu | – |
| GET | `/document-fields?documentType` | `ctr.template.view` | – | Danh mục trường trộn theo loại tài liệu | – |
| POST | `/templates/{id}/preview` | `ctr.template.manage` | B | Xem thử với một hồ sơ (tệp trả về, không lưu) | – |
| POST | `/documents/generate` | `doc.document.generate` | B | `{documentType, recordId, templateId?}` ⇒ tệp vào kho tài liệu; không đổi trạng thái nghiệp vụ; trường PII cần `crm.customer.pii.view` + step-up, audit `PII_USED_IN_DOCUMENT` | `DOCGEN_NO_TEMPLATE`, `DOCGEN_PII_FORBIDDEN`, `STEP_UP_REQUIRED` |
| GET | `/documents?documentType&recordId` | `doc.document.view` | – | Tài liệu đã tạo của hồ sơ | – |

#### 3.15.8. CRM: lý do mất, đóng / mở lại cơ hội, thẻ khách – `/api/v1/crm` (ADR-088)

| Method | Path | Quyền | Idem. | Mô tả | Lỗi chính |
|---|---|---|---|---|---|
| POST | `/leads/{id}/close-lost` | `crm.lead.update` | B | `{lostReasonCode, note?, rowVersion}` – lý do thuộc danh mục `CRM_LOST_REASON` đang dùng của tenant | `VALIDATION_ERROR`, `INVALID_TRANSITION` |
| POST | `/leads/{id}/reopen` | `crm.lead.reopen` | B | `{reason?, rowVersion}` ⇒ `CONTACTING`, audit `REOPEN` | `INVALID_TRANSITION` |
| POST | `/opportunities/{id}/close-won` · `/close-lost` | `crm.opportunity.manage` | B | `{note?, lostReasonCode (LOST), rowVersion}`; phát `Opportunity.StageChanged` (chỉ mã) | `INVALID_TRANSITION`, `CONCURRENCY_CONFLICT` |
| POST | `/opportunities/{id}/reopen` | `crm.opportunity.reopen` | B | `{reason, rowVersion}` ⇒ về giai đoạn trước khi đóng; phát `Opportunity.StageChanged` | `INVALID_TRANSITION` |
| POST | `/customers/{id}/tags` | `crm.customer.update` | B | `{tagCode}` thuộc danh mục `CRM_CUSTOMER_TAG`; audit `TAG_ADD` | `VALIDATION_ERROR` |
| DELETE | `/customers/{id}/tags/{tagCode}` | `crm.customer.update` | – | Gỡ thẻ (xoá mềm), audit `TAG_REMOVE` | 404 |

`GET /customers?tags=A,B&tagMatch=ANY|ALL` lọc theo thẻ; `GET /customers/{id}/consent-purposes` (`crm.consent.view`) xem §3.9.

> **OpenAPI.** `openapi/landbase-e1-e3.yaml` viết tay và chỉ phủ các endpoint trọng yếu E1–E3 (đánh dấu ★); các endpoint của §3.15 không đưa vào
> tệp đó. Bảng trên cùng 05 §7.10 là đặc tả hiện hành cho Phase 3.

---

## 4. Sơ đồ tuần tự

### 4.1. Giữ chỗ khi tranh chấp (ngày mở bán)

```mermaid
sequenceDiagram
  autonumber
  participant A as Sale A (PWA)
  participant B as Sale B (PWA)
  participant API as LandBase.Api (HoldService)
  participant DB as SQL Server
  A->>API: POST /api/v1/sal/holds {propertyId: 501} · Idempotency-Key: kA
  B->>API: POST /api/v1/sal/holds {propertyId: 501} · Idempotency-Key: kB
  par Request A
    API->>DB: BEGIN TRAN · INSERT core.IdempotencyRecord(kA, IN_PROGRESS)
    API->>DB: SELECT … FROM prop.Property WITH (UPDLOCK, ROWLOCK) WHERE Id=501
    DB-->>API: statuses.sales=AVAILABLE (A giữ khóa hàng)
  and Request B
    API->>DB: BEGIN TRAN · INSERT IdempotencyRecord(kB) · SELECT … WITH (UPDLOCK, ROWLOCK)
    Note over DB: B chờ khóa hàng 501 (lock timeout 5 s)
  end
  API->>API: A: kiểm tra cổng ≥ HOLD (prj.Subdivision), SAL_HOLD_POLICY, hạn mức, khách được bảo vệ, giá ACTIVE
  API->>DB: A: INSERT sal.Transaction(HOLD, IsActive=1) [unique lọc PropertyId WHERE IsActive=1]
  API->>DB: A: INSERT sal.Hold(ACTIVE, ExpiresAt) · UPDATE prop.Property SET sales=HOLD, ActiveTransactionId
  API->>DB: A: INSERT PropertyStatusHistory, AuditLog, OutboxMessage(Hold.Created), UPDATE IdempotencyRecord COMPLETED
  API->>DB: A: COMMIT (nhả khóa)
  API-->>A: 201 {holdNo, transactionId, expiresAt}
  DB-->>API: B: đọc được sales=HOLD
  API->>DB: B: ROLLBACK · ghi IdempotencyRecord(kB) COMPLETED với lỗi
  API-->>B: 409 SAL_PROPERTY_NOT_AVAILABLE
  Note over API,DB: Lưới an toàn: nếu bỏ sót khóa, INSERT Transaction thứ hai vi phạm unique (2601/2627) → ánh xạ cùng 409
  Note over A,API: A retry do mất mạng với cùng kA → 201 phát lại (Idempotent-Replayed: true), không tạo hold thứ hai
  API--)A: SSE /prop/inventory/stream: property.status_changed {501, sales, AVAILABLE→HOLD} (sau dispatcher outbox)
```

Hết hạn: job Hangfire mỗi phút quét `sal.Hold (Status='ACTIVE', ExpiresAt < now)` → cùng thủ tục khóa hàng → `EXPIRED`, giao dịch `EXPIRED`,
SP `sales=AVAILABLE` (nếu `queueEnabled` – BQ-36 – thì chuyển cho hold kế tiếp).

### 4.2. Báo giá → HĐ → lịch thanh toán

```mermaid
sequenceDiagram
  autonumber
  participant S as Sale
  participant SAL as Sales (sal)
  participant RULE as Rules (core)
  participant PROP as Property (Contracts)
  participant CTR as Contract (ctr)
  participant WF as Workflow
  participant COL as Collection (col)
  S->>SAL: POST /sal/quotations/calculate {propertyId, paymentPlanTemplateId, salesPolicyIds}
  SAL->>PROP: GetActivePriceLine(propertyId), GetPolicies(ids), GetTemplate(id)
  SAL->>RULE: Evaluate(PRICE_ROUNDING, TAX_VAT, MAINTENANCE_FUND, COL_PAYMENT_CAPS, SAL_DISCOUNT_APPROVAL, businessDate)
  SAL-->>S: 200 {priceExVat, discountTotal, vatAmount, maintenanceFee, totalPrice, schedule[], capCheck, requiresApproval}
  S->>SAL: POST /sal/quotations (Idempotency-Key) → DRAFT (tính lại phía máy chủ)
  S->>SAL: POST /sal/quotations/{id}/issue → ISSUED (hoặc PENDING_APPROVAL → WF)
  S->>SAL: POST /sal/quotations/{id}/accept {acceptanceChannel, evidenceDocumentId}
  SAL->>SAL: Transaction.AcceptedQuotationId = id · báo giá khác → SUPERSEDED
  S->>CTR: POST /ctr/contracts/from-transaction {transactionId, contractKind: SALE_APARTMENT} (Idempotency-Key)
  CTR->>SAL: GetTransaction + AcceptedQuotation (Contracts)
  CTR->>CTR: chọn ContractTemplate APPROVED hiệu lực · trộn dữ liệu · ContractVersion 1 (SHA-256)
  CTR-->>S: 201 Contract DRAFT · (sự kiện → Transaction CONTRACT_DRAFTING)
  S->>CTR: POST /ctr/contracts/{id}/checks/run
  CTR->>CTR: PARTY_MATCH, PROPERTY_AVAILABLE, PRICE_MATCH_QUOTATION, POLICY_VALID, SCHEDULE_MATCH, PAYMENT_CAPS, SALES_GATE_CONTRACT, SIGNING_AUTHORITY, FOREIGN_ELIGIBILITY, TEMPLATE_CURRENT
  CTR-->>S: 200 {results[], hasFailures:false}
  S->>CTR: POST /ctr/contracts/{id}/submit → WF SALE_CONTRACT
  WF-->>CTR: Approved (pháp chế → người có thẩm quyền, step-up)
  CTR->>COL: (event Contract.Approved) dựng PaymentSchedule v2 DRAFT từ ScheduleJson báo giá
  CTR->>CTR: POST …/signing-requests hoặc …/mark-signed → SIGNED
  CTR--)SAL: Contract.Signed → Transaction CONTRACT_SIGNED · Property sales=CONTRACT_SIGNED
  CTR--)COL: Contract.Signed → lịch HĐ ACTIVE, IsCurrent=1; lịch cọc SUPERSEDED; số đã thu đợt cọc chuyển sang đợt 1
  COL->>COL: Kiểm tra COL_PAYMENT_CAPS lần 2; đợt ON_SIGNING → DUE
```

### 4.3. Webhook ngân hàng → phân bổ

```mermaid
sequenceDiagram
  autonumber
  participant BK as Ngân hàng / SePay
  participant API as Api (integrations)
  participant DB as SQL Server
  participant W as Worker
  participant U as Kế toán thu
  BK->>API: POST /api/v1/integrations/banks/SEPAY/webhooks/{connectionKey} (Apikey / HMAC)
  API->>API: allow-list IP · xác thực chữ ký/khóa (hằng thời gian) · kiểm tra thân ≤ 64 KB
  API->>DB: INSERT pay.BankWebhookEvent (U: connection, externalId) + Outbox(BankWebhook.Received)
  alt trùng externalId
    API-->>BK: 200 {success:true, message:"duplicate"}
  else mới
    API-->>BK: 200 {success:true, message:"stored"}
  end
  W->>DB: dispatcher → nối BankStatementLine (WEBHOOK) · ghép VA (col.VirtualAccount.AccountNo) / nội dung CK (mã HĐ, mã đợt)
  alt khớp VA duy nhất & số tiền = tổng đợt DUE (quy tắc tự xác nhận của tenant bật)
    W->>DB: tạo ReceiptVoucher (TransactionId, PayerCustomerId, VirtualAccountId) CONFIRMED
    W->>DB: BEGIN · UPDATE col.Installment SET AmountPaid += @x WHERE Id=@i AND AmountPaid+@x+AmountWaived <= AmountDue
    W->>DB: INSERT InstallmentAllocation · UPDATE ReceiptVoucher.AllocatedAmount · Outbox(Installment.Paid) · COMMIT
  else không chắc chắn
    W->>DB: ReceiptVoucher chờ xác nhận + gợi ý phân bổ (confidence)
    W--)U: Thông báo "Tiền về cần phân bổ"
    U->>API: POST /api/v1/col/receipts/{id}/allocation-suggestions
    API-->>U: 200 {lines[], matchedBy, confidence}
    U->>API: POST /api/v1/col/receipts/{id}/allocations {rowVersion, lines} · Idempotency-Key
    API->>DB: cùng UPDATE có điều kiện; 0 dòng bị ảnh hưởng → rollback
    alt thành công
      API-->>U: 200 {allocatedAmount, unallocatedAmount, installments[]}
    else người khác đã phân bổ / vượt còn lại
      API-->>U: 409 COL_ALLOCATION_EXCEEDS_OUTSTANDING
    end
  end
  DB--)W: Installment.Paid → Deposit PAID / Transaction DEPOSITED (đợt cọc) · Property payment=PARTIALLY_PAID/ON_TRACK/FULLY_PAID · thông báo khách · (E5) bút toán
```

---

## 5. Ghi chú thiết kế & điểm cần bổ sung vào 02

| # | Vấn đề | Đề xuất |
|---|---|---|
| 1 | API cần bảng `core.IdempotencyRecord`, `core.Operation`/`core.ImportJob`, `crm.LeadSource` (+ khóa API băm) – chưa có trong 02 | Bổ sung vào 02 §2/§6 |
| 2 | `sal.Quotation` không có cột ghi nhận chấp nhận (`AcceptedAt`, `AcceptedBy`, `AcceptanceChannel`, `EvidenceDocumentId`) | Thêm cột; API `accept` đã dùng |
| 3 | `pay.ReceiptVoucher` chỉ mô tả phần mở rộng; trạng thái xác nhận phiếu (dùng cho `COL_RECEIPT_NOT_CONFIRMED`) theo ConBase cần ghi rõ | Liệt kê cột port trong 02 §9 |
| 4 | Không có cột `*Masked` cho `DateOfBirthEnc`, `EmailEnc` của Lead | Thêm `EmailMasked`; ngày sinh trả năm sinh (`birthYear`) thay vì che |
| 5 | `crm.Customer` là `ten` (không có pháp nhân) – phạm vi qua `CustomerEntityLink`; header `X-Legal-Entity-Id` lọc theo liên kết | Ghi rõ trong 05 |

Danh sách mâu thuẫn chi tiết trong 02 được báo cáo kèm bàn giao (không sửa 02 trong phạm vi tài liệu này).
