# Tham chiếu cấu hình LandCore (ADR-101)

Mọi thiết lập đọc từ `appsettings.json` (giá trị không bí mật, mặc định) rồi bị **biến môi trường** ghi đè. Tên biến môi trường = đường dẫn
cấu hình với `__` thay cho `:` (ví dụ `Documents:S3:Bucket` → `Documents__S3__Bucket`). Trong bộ compose production, các biến này được điền từ
`deploy/.env` và `deploy/api.keys.env` (cột "Biến trong .env").

Quy ước cột **Bí mật**:
- **BÍ MẬT** – chỉ để trong `deploy/.env` / `deploy/api.keys.env` (chmod 600) hoặc kho bí mật; không commit, không gửi qua chat / e-mail, không
  ghi vào ticket. Sinh giá trị mới bằng `deploy/scripts/gen-secrets.sh`.
- `–` – không bí mật, có thể để trong tài liệu cấu hình.

Ứng dụng **dừng khi khởi động** nếu thiếu hoặc sai một bí mật bắt buộc (khoá quá ngắn, không phải base64…) – không bao giờ chạy với khoá rỗng.

## 1. CSDL (`Database`)

| Khoá | Host | Bí mật | Mặc định | Biến trong .env | Ý nghĩa |
|---|---|---|---|---|---|
| `Database:ConnectionString` | API | **BÍ MẬT** | – | `DB_API_CONNECTION_STRING` | Login runtime (vai trò `landbase_runtime`). Không bao giờ là `sa` / `db_owner` – `/health/ready` báo `misconfigured`. |
| `Database:ConnectionString` | Worker | **BÍ MẬT** | – | `DB_WORKER_CONNECTION_STRING` | Login Worker (`landbase_runtime` + `landbase_system`, dùng được schema `hangfire`). |
| `Database:MigrationConnectionString` | Migrator | **BÍ MẬT** | – | `DB_MIGRATION_CONNECTION_STRING` | Chủ schema (`db_owner` của CSDL này). Chỉ dùng khi chạy migrator. |
| `Database:RuntimeUser` | Migrator | – | – | `DB_RUNTIME_USER` | Tên login runtime để migrator gắn vào `landbase_runtime`. |
| `Database:SystemUser` | Migrator | – | – | `DB_SYSTEM_USER` | Tên login Worker để gắn vào `landbase_system`. |
| `Database:CommandTimeoutSeconds` | API, Worker | – | 30 | `DB_COMMAND_TIMEOUT_SECONDS` | Thời gian chờ mỗi câu lệnh SQL. |
| `Database:SqlCompatibility` | API, Worker, Migrator | – | `auto` | `Database__SqlCompatibility` | `auto` \| `legacy` \| `modern`. `auto`: SQL Server 2014 (hoặc mức tương thích < 130) → chế độ tương thích SQL 2014, ngược lại RLS gốc. Xem `SQL2014.md` (ADR-106). |

Chuỗi kết nối nên có `Encrypt=True`. `TrustServerCertificate=True` chỉ chấp nhận được khi SQL Server ở cùng mạng nội bộ Docker; với SQL Server
ở máy khác hãy cài chứng chỉ hợp lệ và bỏ tuỳ chọn này.

## 2. Đăng nhập (`Auth`)

| Khoá | Bí mật | Mặc định | Biến | Ý nghĩa |
|---|---|---|---|---|
| `Auth:SigningKey` | **BÍ MẬT** | – | `AUTH_SIGNING_KEY` | Khoá ký JWT (base64, ≥ 32 byte). Xoay khoá: RUNBOOK §9.1. |
| `Auth:Issuer` / `Auth:Audience` | – | `landbase` / `landbase-api` | – | Tên phát hành / đối tượng của JWT. |
| `Auth:AccessTokenMinutes` | – | 15 | – | Hạn access token. |
| `Auth:RefreshTokenDays` | – | 7 | – | Hạn refresh token (cookie HttpOnly, Secure, SameSite=Strict, xoay vòng). |
| `Auth:MaxFailedLogins` / `Auth:LockoutMinutes` | – | 5 / 15 | – | Khoá tài khoản sau N lần sai. |
| `Auth:StepUpMinutes` | – | 5 | – | Hiệu lực xác thực lại cho thao tác nhạy cảm. |
| `Auth:MinPasswordLength` | – | 12 | `AUTH_MIN_PASSWORD_LENGTH` (migrator) | Độ dài mật khẩu tối thiểu. |
| `Auth:PasswordResetMinutes` | – | 30 | – | Hạn link đặt lại mật khẩu. |
| `Auth:PublicWebUrl` | – | (trống = tắt tự đặt lại mật khẩu) | `https://${SERVER_NAME}` | Địa chỉ web dùng trong link đặt lại mật khẩu. |

## 3. Tài liệu và kho tệp (`Documents`)

| Khoá | Bí mật | Mặc định | Biến | Ý nghĩa |
|---|---|---|---|---|
| `Documents:UrlSigningKey` | **BÍ MẬT** | – | `DOCUMENTS_URL_SIGNING_KEY` | HMAC ký link tải (base64, ≥ 32 byte). |
| `Documents:MaxFileBytes` | – | 52428800 | `DOCUMENTS_MAX_FILE_BYTES` | Tệp lớn nhất (1 B – 200 MB). Đổi thì đổi cả `NGINX_CLIENT_MAX_BODY_SIZE` (= giá trị + 1 MB, làm tròn lên). |
| `Documents:DownloadUrlMinutes` | – | 5 | – | Hạn link tải (1–15). |
| `Documents:ShareMaxDays` | – | 7 | – | Hạn tối đa của link chia sẻ ra ngoài (1–90). |
| `Documents:Storage` | – | `Local` | `DOCUMENTS_STORAGE` | `Local` (volume `documents`) hoặc `S3`. |
| `Documents:LocalRoot` | – | – | cố định `/data/documents` | Thư mục lưu khi `Local`; phải tồn tại (readiness kiểm). |
| `Documents:S3:Endpoint` | – | (trống = AWS) | `S3_ENDPOINT` | URL kho S3 tương thích (Viettel, VNPT, CMC, MinIO, SeaweedFS…). |
| `Documents:S3:Region` | – | – | `S3_REGION` | Bắt buộc khi không có Endpoint. |
| `Documents:S3:Bucket` | – | – | `S3_BUCKET` | Tên bucket (phải tạo trước; readiness báo `storage: failed` nếu chưa có). |
| `Documents:S3:Prefix` | – | – | `S3_PREFIX` | Thư mục con, dạng `a/b/`. |
| `Documents:S3:AccessKey` / `SecretKey` | **BÍ MẬT** | – | `S3_ACCESS_KEY` / `S3_SECRET_KEY` | Cùng có hoặc cùng trống (trống = vai trò máy chủ AWS). |
| `Documents:S3:ForcePathStyle` | – | true | – | Cần cho MinIO / SeaweedFS / đa số nhà cung cấp trong nước. |
| `Documents:S3:ConditionalPut` | – | true | – | Chống ghi đè khoá đã có; chỉ tắt khi nhà cung cấp không hỗ trợ. |
| `Documents:S3:TimeoutSeconds` | – | 60 | – | 5–600. |
| `Documents:ClamAvHost` / `ClamAvPort` | – | (trống) / 3310 | `CLAMAV_HOST` / `CLAMAV_PORT` | Máy quét ClamAV (ADR-057). Trống: tệp lưu với trạng thái NOT_SCANNED. |
| `Documents:ScanTimeoutSeconds` | – | 30 | – | Thời gian quét tối đa mỗi tệp. |

## 4. Dữ liệu cá nhân (`Pii`)

| Khoá | Bí mật | Biến | Ý nghĩa |
|---|---|---|---|
| `Pii:Keys:<id>` | **BÍ MẬT** | dòng `Pii__Keys__<id>=` trong `api.keys.env` | Vòng khoá AES-256-GCM (đúng 32 byte, base64). id: 1–16 chữ / số / `-` / `_`. |
| `Pii:ActiveKeyId` | – | `api.keys.env` | Khoá dùng để mã hoá giá trị mới; các khoá khác chỉ để giải mã. |
| `Pii:HashKey` | **BÍ MẬT** | `PII_HASH_KEY` | HMAC cho tra trùng SĐT / CCCD. **Không xoay được** nếu không băm lại toàn bộ (05 §5.3). |

Mất khoá PII = mất vĩnh viễn dữ liệu cá nhân đã mã hoá. Sao lưu `api.keys.env` và `PII_HASH_KEY` **tách khỏi** bản backup CSDL (RUNBOOK §6.6).

## 5. Giới hạn tần suất, idempotency, tự động hoá

| Khoá | Mặc định | Biến | Ý nghĩa |
|---|---|---|---|
| `RateLimit:AuthPerMinute` | 10 | `RATE_LIMIT_AUTH_PER_MINUTE` | Số lần đăng nhập / làm mới / quên mật khẩu / MFA mỗi phút **mỗi IP**. Văn phòng chung IP: tăng giá trị này. |
| `RateLimit:PublicSharePerMinute` | 30 | `RATE_LIMIT_PUBLIC_SHARE_PER_MINUTE` | Tải qua link chia sẻ mỗi phút mỗi IP. |
| `ApiKeys:PermitPerMinute` | 600 | `API_KEYS_PERMIT_PER_MINUTE` | Yêu cầu mỗi phút mỗi khoá API đối tác (ADR-069). |
| `Idempotency:Enforce` | true | cố định `true` | Bắt buộc header `Idempotency-Key` cho POST nghiệp vụ. Không tắt ở production. |
| `Automation:Enabled` | true | `AUTOMATION_ENABLED` | Bộ chạy quy tắc tự động hoá / tin nhắn tự động trong API. |
| `ReportSchedules:Enabled` | true | `REPORT_SCHEDULES_ENABLED` | Gửi báo cáo định kỳ qua e-mail (ADR-078). |
| `Realtime:Enabled` | true | `REALTIME_ENABLED` | Luồng SSE chuông thông báo (ADR-071). Tắt: web hỏi lại mỗi phút. |
| `Realtime:PollSeconds` / `HeartbeatSeconds` / `SessionCheckSeconds` / `MaxStreamsPerUser` | 3 / 25 / 30 / 5 | – | Tham số luồng SSE. Heartbeat phải nhỏ hơn timeout của proxy. |
| `Deployment:Mode` | `SINGLE_CUSTOMER` | `DEPLOYMENT_MODE` | `MULTI_TENANT_SAAS` khi một bản cài phục vụ nhiều khách (ADR-094). |
| `Deployment:OperatorTenantCode` | – | `DEPLOYMENT_OPERATOR_TENANT_CODE` | Tenant vận hành được nhập danh mục hành chính (chế độ SaaS). |

## 6. E-mail, SMS, Zalo, AI

| Khoá | Bí mật | Biến | Ý nghĩa |
|---|---|---|---|
| `Email:Host` / `Port` / `EnableSsl` / `From` / `UserName` | – | `SMTP_HOST` / `SMTP_PORT` / `SMTP_ENABLE_SSL` / `SMTP_FROM` / `SMTP_USERNAME` | SMTP. Thiếu Host hoặc From: không gửi, chỉ ghi cảnh báo. |
| `Email:Password` | **BÍ MẬT** | `SMTP_PASSWORD` | Mật khẩu SMTP. |
| `Email:SendNotifications` | – | `EMAIL_SEND_NOTIFICATIONS` | Gửi thêm e-mail cho thông báo trong ứng dụng (Worker). |
| `Messaging:Sms:Provider` / `BrandName` / `SmsType` / `BaseUrl` | – | `SMS_*` | `ESMS`, `SPEEDSMS` hoặc `HTTP`; trống = tắt. |
| `Messaging:Sms:ApiKey` / `SecretKey` | **BÍ MẬT** | `SMS_API_KEY` / `SMS_SECRET_KEY` | Khoá nhà cung cấp SMS. |
| `Messaging:Zalo:AppId` | – | `ZALO_APP_ID` | Ứng dụng Zalo OA (ZNS). |
| `Messaging:Zalo:SecretKey` / `RefreshToken` / `AccessToken` | **BÍ MẬT** | `ZALO_SECRET_KEY` / `ZALO_REFRESH_TOKEN` | Sau lần làm mới đầu tiên, token mới lưu mã hoá trong `core.IntegrationToken` (bằng khoá PII). |
| `Messaging:TimeoutSeconds` | – | – | 15 giây mặc định. |
| `AiSecrets:<tên>` | **BÍ MẬT** | dòng `AiSecrets__<tên>=` trong `api.keys.env` | Khoá API nhà cung cấp AI; CSDL chỉ lưu **tên** (màn hình Quản trị AI). |

## 7. Worker

| Khoá | Mặc định | Biến | Ý nghĩa |
|---|---|---|---|
| `Jobs:WorkerCount` | 4 | `JOBS_WORKER_COUNT` | Số luồng Hangfire (1–32). |
| `Outbox:BatchSize` / `MaxAttempts` / `LeaseSeconds` | 100 / 10 / 300 | `OUTBOX_MAX_ATTEMPTS` | Phát sự kiện outbox; quá số lần thử ⇒ FAILED, cần người xử lý. |

## 8. Vận hành (mới, ADR-101)

| Khoá | Host | Mặc định | Trong compose | Ý nghĩa |
|---|---|---|---|---|
| `ForwardedHeaders:KnownNetworks` | API | (trống = tắt) | `FRONTEND_SUBNET` | CIDR của reverse proxy; chỉ khi kết nối đến từ đây API mới tin `X-Forwarded-For` / `-Proto`. **Bắt buộc** khi chạy sau Nginx, nếu không mọi người dùng chung một IP với giới hạn tần suất. |
| `ForwardedHeaders:KnownProxies` | API | (trống) | – | Như trên, theo từng địa chỉ IP. |
| `Observability:TrustRequestIdHeader` | API | false | true | Dùng `X-Request-Id` của proxy làm mã truy vết. Chỉ bật khi proxy luôn ghi đè header này (Nginx của bộ cài làm vậy). |
| `Metrics:Port` | API, Worker | 0 (tắt) | 9464 | Cổng Prometheus riêng, không qua cổng API, không publish ra ngoài. |
| `Logging:Console:FormatterName` | API, Worker | simple | `json` | Log JSON một dòng / sự kiện. |
| `Logging:Console:FormatterOptions:IncludeScopes` | API, Worker | false | true | Kèm `CorrelationId`, `RequestPath`, `TraceId`… |
| `Logging:LogLevel:Default` | API, Worker | Information | `LOG_LEVEL` | Mức log. `Microsoft.AspNetCore` và `System.Net.Http.HttpClient` để `Warning` (không log URL / query string). |
| `ASPNETCORE_HTTP_PORTS` | API | 8080 | 8080 | Cổng HTTP trong container (TLS kết thúc ở Nginx). |

## 9. Migrator – bootstrap tenant (chỉ khi chạy `--bootstrap` / `--add-admin`)

| Khoá | Bí mật | Ý nghĩa |
|---|---|---|
| `Bootstrap:TenantCode` / `TenantName` | – | Mã / tên tenant đầu tiên. |
| `Bootstrap:AdminUserName` / `AdminEmail` / `AdminFullName` | – | Quản trị viên. |
| `Bootstrap:AdminPassword` | **BÍ MẬT** (tạm) | Mật khẩu ban đầu; bắt buộc đổi ở lần đăng nhập đầu. Truyền bằng `-e` khi chạy, không lưu vào `.env`. |

## 10. Cấp compose / Nginx / sao lưu (chỉ trong `deploy/.env`)

| Biến | Bí mật | Mặc định | Ý nghĩa |
|---|---|---|---|
| `SERVER_NAME` | – | – | Tên miền (bắt buộc). |
| `HTTP_PORT` / `HTTPS_PORT` | – | 80 / 443 | Cổng publish trên máy chủ. |
| `TLS_CERT_DIR`, `TLS_CERT`, `TLS_KEY` | khoá riêng TLS là **BÍ MẬT** | `./certs`, `/etc/nginx/certs/fullchain.pem`, `.../privkey.pem` | Chứng chỉ (RUNBOOK §4). |
| `NGINX_HSTS_VALUE` | – | `max-age=31536000` | Chỉ thêm `includeSubDomains; preload` khi mọi tên miền con đều có HTTPS. |
| `NGINX_CLIENT_MAX_BODY_SIZE` | – | 52m | Theo `Documents:MaxFileBytes`. |
| `NGINX_PROXY_READ_TIMEOUT` | – | 180s | Thời gian chờ API (báo cáo lớn, AI). |
| `NGINX_AUTH_RATE` | – | 30r/m | Giới hạn ở Nginx cho đường dẫn đăng nhập (mỗi IP). |
| `FRONTEND_SUBNET` | – | 10.250.1.0/24 | Subnet mạng Nginx ↔ API; đổi nếu trùng mạng nội bộ của công ty. |
| `IMAGE_PREFIX` / `IMAGE_TAG` | – | `landcore` / `latest` | Tên image; production nên dùng tag phiên bản (RUNBOOK §3). |
| `TZ` | – | Asia/Ho_Chi_Minh | Múi giờ container (log vẫn ghi UTC). |
| `MSSQL_SA_PASSWORD` | **BÍ MẬT** | – | Mật khẩu `sa` (profile `sqlserver`). |
| `MSSQL_PID` | – | Express | Edition: Express / Standard / Enterprise (bản quyền). |
| `MSSQL_MEMORY_LIMIT_MB` | – | 4096 | RAM tối đa cho SQL Server. |
| `DB_NAME` | – | LandBase | Tên CSDL cho script sao lưu. |
| `BACKUP_SQL_SERVER` / `BACKUP_SQL_USER` | – | `sqlserver` / `landbase_backup` | Login sao lưu (`deploy/backup/create-backup-login.sql`). |
| `BACKUP_SQL_PASSWORD` | **BÍ MẬT** | – | |
| `RESTORE_SQL_USER` / `RESTORE_SQL_PASSWORD` | mật khẩu **BÍ MẬT** | – | Login sysadmin cho khôi phục / diễn tập (truyền bằng `-e` khi chạy). |
| `BACKUP_LOCAL_RETENTION_DAYS` | – | 7 | Giữ bản backup trên máy chủ. |
| `BACKUP_ENCRYPT_CERT` | – | – | Tên certificate SQL Server để mã hoá backup (không có ở Express). |
| `BACKUP_S3_ENDPOINT` / `BACKUP_S3_REGION` / `BACKUP_S3_BUCKET` / `BACKUP_S3_PREFIX` | – | – | Kho backup ngoài máy chủ. |
| `BACKUP_S3_ACCESS_KEY` / `BACKUP_S3_SECRET_KEY` | **BÍ MẬT** | – | Khoá chỉ có quyền trên bucket backup. |
| `BACKUP_REMOTE_RETENTION_DAYS` | – | 35 | Giữ bản backup trên kho ngoài. |
| `API_KEYS_ENV_FILE` | – | `./api.keys.env` | Đường dẫn tệp vòng khoá. |
| `OBJECTSTORE_S3_CONFIG` | tệp chứa **BÍ MẬT** | `./objectstore/s3.json` | Danh tính của SeaweedFS (profile `objectstore`). |
| `PROMETHEUS_RETENTION` | – | 30d | Lưu metrics. |
| `LOG_COMPOSE_PROJECT` | – | landcore | Alloy chỉ gom log container của project này. |
| `GRAFANA_ADMIN_USER` / `GRAFANA_ADMIN_PASSWORD` | mật khẩu **BÍ MẬT** | admin / – | Đăng nhập Grafana (chỉ mở ở 127.0.0.1). |
