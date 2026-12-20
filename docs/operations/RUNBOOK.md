# Runbook vận hành LandCore (ADR-101)

Đối tượng: quản trị hệ thống / IT của chủ đầu tư. Tài liệu đi kèm: `CONFIGURATION.md` (mọi thiết lập, cái nào là bí mật),
`SECURITY_BASELINE.md` (bảo mật, danh mục kiểm thử xâm nhập). Mọi lệnh chạy trên máy chủ, tại thư mục mã nguồn (ví dụ `/opt/landcore`).
Máy chủ Windows Server 2016 + IIS + SQL Server 2014 (không Docker): xem `deploy/windows-iis/HUONG-DAN-CAI-DAT-WS2016-SQL2014.md` (ADR-107).

```
alias dc='docker compose -f deploy/docker-compose.prod.yml'
```

## 1. Kiến trúc triển khai

```
Internet ──443/80──► web (Nginx: HTTPS, tệp tĩnh SPA, reverse proxy /api, giới hạn tần suất)
                         │ mạng frontend (chỉ Nginx ↔ API)
                         ▼
                        api (.NET, cổng 8080; metrics 9464) ──┐
                                                               │ mạng backend
   worker (Hangfire: outbox, e-mail, job nghiệp vụ; metrics 9464) ──┤
                                                               ├── sqlserver (hoặc SQL Server riêng của công ty)
                                                               ├── clamav (quét tệp tải lên)
                                                               ├── objectstore (S3 – tuỳ chọn) / volume documents
                                                               └── prometheus, loki, alloy, grafana (tuỳ chọn, Grafana chỉ ở 127.0.0.1)
```

- Một máy chủ, một API instance (luồng thông báo SSE và bộ đếm giới hạn tần suất ở trong bộ nhớ). Chạy nhiều API cần thêm backplane – chưa có.
- Chỉ **migrator** được đổi schema; API không bao giờ tự migrate khi khởi động.
- Các profile: `sqlserver`, `clamav`, `objectstore`, `observability`, `letsencrypt`, `tools`.

Yêu cầu tối thiểu đề xuất (chạy cả SQL Server trên cùng máy): 4 vCPU, 16 GB RAM, SSD 200 GB, Ubuntu 22.04/24.04 LTS, Docker Engine ≥ 24 với
Compose v2. Mở cổng 80, 443 ra Internet; cổng SSH chỉ cho IP quản trị. Đồng hồ máy chủ đồng bộ NTP (log, token, backup theo giờ).

## 2. Cài đặt lần đầu

### 2.1 Chuẩn bị
```bash
git clone <repo> /opt/landcore && cd /opt/landcore
git checkout <tag phát hành>            # ví dụ v1.0.0 – không chạy production từ nhánh đang phát triển
cp deploy/.env.example deploy/.env && chmod 600 deploy/.env
cp deploy/api.keys.env.example deploy/api.keys.env && chmod 600 deploy/api.keys.env
deploy/scripts/gen-secrets.sh           # in ra giá trị mới cho mọi bí mật – dán vào hai tệp trên, không lưu bản in ở đâu khác
```
Điền `deploy/.env` theo `CONFIGURATION.md`: `SERVER_NAME`, chuỗi kết nối, `MSSQL_SA_PASSWORD` (nếu dùng profile `sqlserver`), `MSSQL_PID`,
`AUTH_SIGNING_KEY`, `DOCUMENTS_URL_SIGNING_KEY`, `PII_HASH_KEY`, SMTP… Lưu **bản sao bí mật** vào kho bí mật / két của công ty (mục 6.6).

### 2.2 Chứng chỉ
Tạm thời (để Nginx khởi động được): `deploy/scripts/selfsigned-cert.sh erp.congty.vn` → `deploy/certs/`. Sau đó thay bằng chứng chỉ thật
(mục 4).

### 2.3 Build image
```bash
IMAGE_TAG=v1.0.0 dc build                # hoặc kéo image đã build sẵn từ registry nội bộ
```
Trong `deploy/.env` đặt `IMAGE_TAG=v1.0.0`. Không dùng `latest` ở production (khó rollback).

### 2.4 CSDL
Với profile `sqlserver`:
```bash
dc --profile sqlserver up -d sqlserver
dc --profile sqlserver exec sqlserver /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -Q "SELECT @@VERSION"
```
Tạo ba login ứng dụng (một lần, mật khẩu từ bước 2.1):
```bash
docker compose -f deploy/docker-compose.prod.yml --profile sqlserver cp database/security/create-logins.sql sqlserver:/tmp/
dc --profile sqlserver exec sqlserver /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "<sa>" -i /tmp/create-logins.sql \
  -v RuntimeLogin=landbase_api RuntimePassword="<...>" SystemLogin=landbase_worker SystemPassword="<...>" \
     MigratorLogin=landbase_migrator MigratorPassword="<...>" DatabaseName=LandBase
```
Đặt chế độ khôi phục FULL (bắt buộc để backup log và khôi phục tới thời điểm):
`... -Q "ALTER DATABASE [LandBase] SET RECOVERY FULL"`.

Login sao lưu (mục 6): `deploy/backup/create-backup-login.sql` theo cùng cách, với `BackupLogin=landbase_backup`.

Với SQL Server riêng của công ty: DBA chạy hai script trên, điền chuỗi kết nối trỏ tới máy đó, bỏ profile `sqlserver`.

### 2.5 Migrate và tạo tenant đầu tiên
```bash
dc --profile tools run --rm migrator --check            # liệt kê migration sẽ chạy (exit 2 = có migration chờ)
dc --profile tools run --rm \
  -e Bootstrap__TenantCode=CONGTY -e Bootstrap__TenantName="Công ty CP ..." \
  -e Bootstrap__AdminUserName=admin -e Bootstrap__AdminEmail=it@congty.vn -e Bootstrap__AdminFullName="Quản trị hệ thống" \
  -e Bootstrap__AdminPassword="<mật khẩu tạm ≥ 12 ký tự>" migrator --bootstrap
dc --profile tools run --rm -e Bootstrap__TenantCode=CONGTY -e Bootstrap__AdminUserName=admin2 -e Bootstrap__AdminEmail=... \
  -e Bootstrap__AdminFullName="..." -e Bootstrap__AdminPassword="<...>" migrator --add-admin
```
- Cần **hai** quản trị viên: gán vai trò trọng yếu phải do người thứ hai duyệt (05 §9 #15).
- Mật khẩu tạm truyền bằng `-e` (không lưu vào tệp, xoá khỏi lịch sử shell: `history -d`), trao tận tay; hệ thống bắt đổi ở lần đăng nhập đầu.
- Quản trị viên đầu tiên chỉ có quyền quản trị nền tảng; vai trò nghiệp vụ được tạo và duyệt trong ứng dụng.

### 2.6 Khởi động
```bash
dc --profile sqlserver --profile clamav up -d             # thêm --profile objectstore / observability / letsencrypt nếu dùng
dc ps                                                      # api, worker, web phải "healthy" sau ~1 phút
dc exec web curl -s http://api:8080/health/ready           # {"status":"ready","checks":{"database":"ok","storage":"ok","malwareScanner":"ok"}}
curl -I https://erp.congty.vn/                             # 200, có strict-transport-security, content-security-policy
```
Lần đầu ClamAV tải cơ sở dữ liệu chữ ký (vài phút; cần ra Internet tới `database.clamav.net`). Trong lúc đó readiness báo `degraded`.

Với kho S3 (`DOCUMENTS_STORAGE=S3`): bucket phải tạo trước. SeaweedFS (profile `objectstore`):
`echo "s3.bucket.create -name landcore-documents" | dc --profile objectstore exec -T objectstore weed shell -master=localhost:9333`
(tệp `deploy/objectstore/s3.json` từ `s3.json.example`, quyền đọc cho container: `chmod 644`).

### 2.7 Lịch sao lưu
Cài crontab theo mục 6.2 **trước khi** đưa người dùng vào hệ thống, chạy ngay một bản full và một lần diễn tập khôi phục (mục 6.4).

## 3. Nâng cấp phiên bản (có migration)

1. Đọc ghi chú phát hành: migration mới, thiết lập mới (`CONFIGURATION.md`), thay đổi không tương thích.
2. Thông báo thời gian bảo trì. Nâng cấp ngoài giờ làm việc.
3. **Backup full ngay trước khi nâng cấp** và đẩy lên kho ngoài: `deploy/backup/run-backup.sh full`. Ghi lại tên tệp.
4. Lấy mã / image mới: `git fetch && git checkout vX.Y.Z`, `IMAGE_TAG=vX.Y.Z dc build` (hoặc pull), sửa `IMAGE_TAG` trong `deploy/.env`.
5. Xem migration sẽ chạy: `dc --profile tools run --rm migrator --check`.
6. Dừng phần ghi: `dc stop worker api` (web vẫn chạy và trả 503 dạng JSON cho `/api`).
7. Migrate: `dc --profile tools run --rm migrator`. Lỗi ⇒ bước lỗi đã rollback trong transaction; **dừng lại**, không khởi động bản mới,
   xem mục 3.1.
8. Khởi động: `dc up -d api worker web`, kiểm tra `dc ps`, `/health/ready`, đăng nhập, mở vài màn hình chính, xem log lỗi (mục 7).
9. Ghi nhật ký nâng cấp: phiên bản cũ → mới, thời gian, người thực hiện, tên tệp backup ở bước 3.

### 3.1 Rollback
- **Chưa chạy migration** (lỗi ở bước 4–6): đặt lại `IMAGE_TAG` cũ, `dc up -d`.
- **Migration đã chạy, bản mới lỗi**: migration chỉ đi tiến (không có script "down"). Hai lựa chọn:
  - Nếu ghi chú phát hành ghi migration *tương thích ngược* (chỉ thêm bảng / cột cho phép NULL): quay về image cũ là đủ.
  - Ngược lại: dừng `api worker`, khôi phục CSDL từ bản full ở bước 3 (mục 6.5, `--force-overwrite`, cần phê duyệt), quay về image cũ,
    khởi động. Dữ liệu nhập sau thời điểm backup sẽ mất – vì vậy dừng ghi (bước 6) trước khi migrate.
- Không bao giờ sửa tay bảng `dbo.SchemaVersion` hay chạy tay script migration.

### 3.2 Vá bảo mật định kỳ
Mỗi tháng (và khi có cảnh báo CVE nghiêm trọng): build lại image với `--pull` để nhận bản vá của image gốc (.NET, Alpine, SQL Server),
chạy job `image-scan` (Trivy) trên CI, triển khai như mục 3 (không có migration thì bỏ bước 5–7). Cập nhật Docker / hệ điều hành máy chủ.

## 4. Chứng chỉ HTTPS

**Chứng chỉ của doanh nghiệp / CA nội bộ:** chép `fullchain.pem` (chứng chỉ + chuỗi trung gian) và `privkey.pem` vào `deploy/certs/`
(`chmod 644 fullchain.pem`, `chmod 640 privkey.pem`, nhóm 101 hoặc đọc được bởi uid 101), giữ `TLS_CERT` / `TLS_KEY` mặc định. Nginx tự
nạp lại sau tối đa 6 giờ; muốn ngay: `dc exec web nginx -s reload`. Đặt lịch nhắc **30 ngày trước khi hết hạn**.

**Let's Encrypt:**
1. DNS `erp.congty.vn` trỏ về máy chủ, cổng 80 mở.
2. Khởi động web với chứng chỉ tạm (mục 2.2).
3. Cấp lần đầu:
   ```bash
   dc --profile letsencrypt run --rm --entrypoint certbot certbot certonly --webroot -w /var/www/certbot \
     -d erp.congty.vn --email it@congty.vn --agree-tos --no-eff-email
   ```
4. Trong `deploy/.env`: `TLS_CERT=/etc/letsencrypt/live/erp.congty.vn/fullchain.pem`, `TLS_KEY=/etc/letsencrypt/live/erp.congty.vn/privkey.pem`,
   rồi `dc --profile letsencrypt up -d web certbot`.
5. Gia hạn tự động: container `certbot` chạy `certbot renew` 12 giờ / lần; Nginx nạp lại 6 giờ / lần. Kiểm tra:
   `dc --profile letsencrypt run --rm --entrypoint certbot certbot renew --dry-run`.

Kiểm tra hạn: `echo | openssl s_client -connect erp.congty.vn:443 -servername erp.congty.vn 2>/dev/null | openssl x509 -noout -enddate`.
HSTS: chỉ thêm `includeSubDomains; preload` vào `NGINX_HSTS_VALUE` khi chắc mọi tên miền con đều có HTTPS (rất khó gỡ).

## 5. Kiểm tra sức khoẻ hằng ngày

| Việc | Lệnh |
|---|---|
| Trạng thái container | `dc ps` (api / worker / web "healthy") |
| Sẵn sàng từng thành phần | `dc exec web curl -s http://api:8080/health/ready` |
| Lỗi trong 1 giờ | `dc logs --since 1h api worker \| grep -E '"LogLevel":"(Error\|Critical)"'` |
| Backup gần nhất | `ls -lt` thư mục backup / log cron `/var/log/landcore-backup.log` |
| Dung lượng | `df -h`, `docker system df` |

`/health/ready`: `ready` = tốt; `degraded` = máy quét ClamAV không trả lời (tải tệp lên bị từ chối, phần còn lại chạy); `unavailable` (503) =
CSDL hoặc kho tệp hỏng; `misconfigured` = login runtime thừa quyền (sysadmin / db_owner) – sửa ngay.

## 6. Sao lưu, khôi phục và DR

### 6.1 Thành phần cần sao lưu
| Thành phần | Cách | Ghi chú |
|---|---|---|
| CSDL `LandBase` | `sql-backup.sh full/diff/log` → `offsite.sh push-sql` | Chế độ FULL. |
| Tệp tài liệu (Local) | `offsite.sh push-files` (đồng bộ tăng dần, không xoá) | Khi `DOCUMENTS_STORAGE=S3`: bật versioning / replication ở nhà cung cấp. |
| Bí mật (`deploy/.env`, `deploy/api.keys.env`, chứng chỉ, certificate mã hoá backup) | Kho bí mật / két, **tách khỏi** backup dữ liệu | Mất khoá PII = mất dữ liệu cá nhân. |
| Mã nguồn / image | Git tag + registry | |

### 6.2 Lịch đề xuất (cron của root trên máy chủ)
```
*/15 * * * *     /opt/landcore/deploy/backup/run-backup.sh log          >> /var/log/landcore-backup.log 2>&1
15 1 * * *       /opt/landcore/deploy/backup/run-backup.sh full         >> /var/log/landcore-backup.log 2>&1
15 7,13,19 * * * /opt/landcore/deploy/backup/run-backup.sh diff         >> /var/log/landcore-backup.log 2>&1
40 * * * *       /opt/landcore/deploy/backup/run-backup.sh files        >> /var/log/landcore-backup.log 2>&1
30 3 * * *       /opt/landcore/deploy/backup/run-backup.sh prune        >> /var/log/landcore-backup.log 2>&1
30 4 * * 0       /opt/landcore/deploy/backup/run-backup.sh restore-test >> /var/log/landcore-backup.log 2>&1
```
`restore-test` cần login sysadmin: thêm `RESTORE_SQL_USER` / `RESTORE_SQL_PASSWORD` vào môi trường của dòng cron đó (hoặc chạy tay hằng tuần).
Theo dõi: log cron phải có "Xong ..." đều đặn; cấu hình cảnh báo khi không có tệp backup mới trong 30 phút (mục 7.3).

**RPO / RTO đề xuất (chờ chủ đầu tư chốt):** RPO ≤ 15 phút (log mỗi 15 phút, đẩy ra kho ngoài ngay); RTO ≤ 4 giờ khi phải dựng máy chủ
mới từ kho ngoài, ≤ 1 giờ khi chỉ khôi phục CSDL trên máy cũ. Lưu giữ: 7 ngày trên máy chủ, 35 ngày trên kho ngoài (bật object lock /
versioning để khoá backup không xoá được lịch sử). Lưu trữ dài hạn (ví dụ bản cuối tháng giữ nhiều năm theo quy định lưu trữ chứng từ kế
toán) – cần kế toán trưởng xác nhận.

### 6.3 Chạy tay
```bash
deploy/backup/run-backup.sh full                     # backup + VERIFYONLY + sha256 + đẩy lên kho
dc --profile tools run --rm backup-sql /opt/landcore/backup/sql-backup.sh log
dc --profile tools run --rm backup-offsite /opt/landcore/backup/offsite.sh push-sql
```
Mã hoá backup (Standard / Enterprise): tạo master key + certificate trên SQL Server, **sao lưu certificate và khoá riêng ra két** (không có nó
thì không khôi phục được), đặt `BACKUP_ENCRYPT_CERT=<tên>`. Express không hỗ trợ: dùng mã hoá phía kho (SSE) và giới hạn quyền bucket.

### 6.4 Diễn tập khôi phục (bắt buộc ít nhất mỗi tháng, đề xuất mỗi tuần)
```bash
dc --profile tools run --rm -e RESTORE_SQL_USER=sa -e RESTORE_SQL_PASSWORD="<sa>" backup-sql /opt/landcore/backup/restore-test.sh
```
Script khôi phục chuỗi mới nhất vào CSDL tạm `LandBase_restoretest_<thời điểm>` (khoá `RESTRICTED_USER`), chạy `DBCC CHECKDB`, so phiên bản
schema, số bảng, số dòng 15 bảng lớn nhất với CSDL đang chạy, ghi biên bản `restore-test-<thời điểm>.log` trong thư mục backup (kèm số giây –
bằng chứng RTO) rồi xoá CSDL tạm. Kết quả "ĐẠT" / "KHÔNG ĐẠT"; exit ≠ 0 khi không đạt. Lưu biên bản cho kiểm toán. Mỗi quý: diễn tập DR đầy
đủ (mục 6.6) trên máy chủ khác, bấm giờ.

### 6.5 Khôi phục CSDL
Khôi phục ra CSDL khác để tra cứu / lấy lại dữ liệu bị xoá nhầm (không ảnh hưởng hệ thống đang chạy):
```bash
dc --profile tools run --rm -e RESTORE_SQL_USER=sa -e RESTORE_SQL_PASSWORD="<sa>" backup-sql \
   /opt/landcore/backup/sql-restore.sh --target LandBase_tra_cuu --stopat 2026-12-19T08:30:00Z --dry-run   # xem kế hoạch
# bỏ --dry-run để khôi phục; xong việc: DROP DATABASE [LandBase_tra_cuu]
```
`--stopat` là giờ **UTC** (giờ Việt Nam − 7). Ghi đè CSDL production (sự cố nghiêm trọng, có phê duyệt bằng văn bản của người có thẩm quyền):
dừng `api worker`, backup log cuối cùng nếu CSDL còn đọc được (`sql-backup.sh log` – giữ được giao dịch tới phút cuối), rồi
`sql-restore.sh --target LandBase --force-overwrite [--stopat ...]`, kiểm tra, khởi động lại, ghi biên bản sự cố.
Không thay dữ liệu bằng tay trong CSDL thay cho khôi phục; mọi sửa dữ liệu nghiệp vụ đi qua ứng dụng (có audit).

### 6.6 Dựng lại trên máy chủ mới (DR)
1. Cài Docker, lấy mã nguồn đúng tag, khôi phục `deploy/.env`, `deploy/api.keys.env`, chứng chỉ từ két.
2. `dc --profile sqlserver up -d sqlserver`; tạo login (mục 2.4) – cùng tên, mật khẩu từ két.
3. Kéo backup về volume: `dc --profile tools run --rm backup-offsite /opt/landcore/backup/offsite.sh pull-sql` (kiểm sha256 tự động khi khôi phục).
4. `sql-restore.sh --target LandBase` (như 6.5). Login đã có cùng tên nhưng SID khác máy cũ: chạy migrator một lần
   (`dc --profile tools run --rm migrator`) để gắn lại user vào vai trò; nếu báo lỗi user mồ côi, DBA dùng `ALTER USER [x] WITH LOGIN = [x]`.
5. Tệp tài liệu (Local): `docker compose ... run --rm -v landcore_documents:/restore backup-offsite /opt/landcore/backup/offsite.sh pull-files /restore`.
6. Khởi động (mục 2.6), trỏ DNS, kiểm tra, ghi lại thời gian từng bước (RTO thực tế).

## 7. Log, metrics và cảnh báo

### 7.1 Log
- API / Worker ghi JSON một dòng / sự kiện ra stdout (`Timestamp` UTC, `LogLevel`, `Category`, `Message`, `State`, `Scopes`). Mỗi request có
  `CorrelationId` = `traceId` người dùng thấy trong thông báo lỗi = `request_id` trong log Nginx = `CorrelationId` trong nhật ký audit.
- Nginx: access log JSON (`time, request_id, client, method, path, status, request_time, upstream_time`), không ghi query string; token link
  chia sẻ bị che.
- Docker xoay vòng log 10 × 20 MB / container. Lưu lâu hơn: profile `observability` (Loki giữ 30 ngày).
- Tra một lỗi người dùng báo (có mã truy vết `abc123…`):
  `dc logs --since 24h api web | grep abc123` hoặc trong Grafana → Explore → Loki: `{service=~"api|web"} |= "abc123"`.
- Log không được chứa mật khẩu, token, khoá, nội dung tin nhắn hay dữ liệu cá nhân đầy đủ. Thấy vi phạm: báo nhóm phát triển như sự cố bảo mật
  (mục 8), xoá log liên quan sau khi đã lưu bằng chứng.

### 7.2 Metrics (profile `observability`)
Grafana: `ssh -L 3000:127.0.0.1:3000 <máy chủ>` rồi mở `http://localhost:3000` (tài khoản `GRAFANA_ADMIN_*`). Datasource Prometheus và Loki đã
cấu hình sẵn. Chỉ số chính:

| Chỉ số | Ý nghĩa |
|---|---|
| `up{job="landcore-api"}`, `up{job="landcore-worker"}` | Prometheus lấy được metrics |
| `landbase_dependency_up{dependency}` | Kết quả readiness gần nhất (database / storage / malwareScanner) |
| `http_requests_received_total{code,method,endpoint}` | Số request (lỗi do exception có `endpoint=""`, tra theo log) |
| `http_request_duration_seconds` | Thời gian xử lý (histogram) |
| `landbase_job_runs_total{job,outcome}`, `landbase_job_duration_seconds` | Job nền thành công / thất bại, thời gian |
| `landbase_hangfire_jobs{state}`, `landbase_hangfire_servers` | Hàng đợi Hangfire, số Worker đang sống |
| `process_working_set_bytes`, `process_cpu_seconds_total`, `dotnet_total_memory_bytes` | Tài nguyên tiến trình |

### 7.3 Cảnh báo
Luật gợi ý trong `deploy/observability/alerts.yml`: API / Worker không phản hồi, thành phần phụ thuộc hỏng, > 2 % lỗi 5xx, p95 > 2 s, nhiều
429, job thất bại, hàng đợi tồn, API > 2 GB RAM. Để **gửi** cảnh báo, thêm Alertmanager hoặc cấu hình contact point trong Grafana (e-mail,
Telegram, Zalo qua webhook…) – kênh và người trực do doanh nghiệp chọn. Nên thêm ngoài máy chủ:
- dịch vụ đo uptime bên ngoài gọi `https://<tên miền>/health/live` mỗi phút;
- cảnh báo hết hạn chứng chỉ (< 21 ngày);
- cảnh báo không có bản backup log mới trong 30 phút, diễn tập khôi phục "KHÔNG ĐẠT", đĩa > 80 %.

## 8. Xử lý sự cố – danh sách kiểm tra

1. **Ghi nhận**: thời điểm, triệu chứng, người báo, mã truy vết (traceId) nếu có. Mở biên bản sự cố.
2. **Phân loại**: hệ thống ngừng / chậm / sai dữ liệu / **nghi lộ dữ liệu hoặc bị xâm nhập** (chuyển ngay bước 7).
3. **Kiểm tra nhanh**: `dc ps`; `/health/ready`; `df -h`; `free -m`; `dc logs --since 30m api worker web | grep -E 'Error|Critical|emerg'`;
   Grafana (5xx, độ trễ, `landbase_dependency_up`).
4. **Theo thành phần**:
   - `database: failed` – SQL Server dừng / đầy đĩa / sai mật khẩu login: `dc logs sqlserver`, dung lượng log giao dịch (backup log có chạy?).
   - `storage: failed` – volume / bucket / khoá S3; thử bằng `aws s3 ls` với cùng khoá.
   - `malwareScanner: failed` – `dc restart clamav`; tải lên bị chặn tới khi ClamAV chạy lại (đúng thiết kế).
   - Worker không healthy – `dc logs worker`; job tồn đọng; outbox FAILED cần người xử lý.
   - Nginx 502/503 – API dừng hoặc đang khởi động; `dc logs api`.
   - Nhiều 429 – dò mật khẩu (xem `client` trong log Nginx, chặn IP ở tường lửa) hoặc văn phòng chung IP (tăng `RATE_LIMIT_AUTH_PER_MINUTE`).
5. **Khắc phục** bằng thay đổi nhỏ nhất (khởi động lại container, giải phóng đĩa, rollback phiên bản – mục 3.1). Không sửa dữ liệu trực tiếp
   trong CSDL; không tắt kiểm tra bảo mật (idempotency, quét tệp, giới hạn tần suất) để "chạy tạm".
6. **Khôi phục dữ liệu** chỉ theo mục 6.5, có phê duyệt.
7. **Sự cố bảo mật**: cô lập (chặn Internet vào máy chủ nếu cần), **giữ bằng chứng** (log, `docker inspect`, ảnh đĩa) trước khi sửa, xoay
   các khoá có thể bị lộ (mục 9), thu hồi phiên đăng nhập (khoá tài khoản liên quan – mọi phiên dừng ngay), thu hồi khoá API đối tác; báo
   lãnh đạo và bộ phận pháp chế. Sự cố lộ dữ liệu cá nhân phải thông báo cơ quan chức năng theo Nghị định 13/2023/NĐ-CP và luật bảo vệ dữ liệu
   cá nhân hiện hành (thời hạn, nội dung do pháp chế xác định).
8. **Đóng sự cố**: nguyên nhân gốc, việc phòng ngừa, cập nhật runbook.

## 9. Xoay khoá và bí mật

Nguyên tắc: sinh giá trị mới bằng `deploy/scripts/gen-secrets.sh` hoặc `openssl rand -base64 32`; sửa tệp `.env`; `dc up -d <service>` (compose
tạo lại container khi biến đổi); kiểm tra; cập nhật két. Xoay định kỳ (đề xuất 12 tháng) và **ngay** khi nghi lộ hoặc khi người giữ khoá nghỉ việc.

### 9.1 Khoá ký JWT (`AUTH_SIGNING_KEY`)
Đổi giá trị, `dc up -d api`. Mọi access token cũ (hạn 15 phút) mất hiệu lực ngay; web tự lấy token mới bằng refresh token (lưu trong CSDL,
không phụ thuộc khoá này) nên người dùng hầu như không phải đăng nhập lại. Khoá API đối tác không bị ảnh hưởng.

### 9.2 Khoá mã hoá dữ liệu cá nhân (`Pii__Keys__*`, `Pii__ActiveKeyId`)
1. Thêm khoá mới vào `deploy/api.keys.env`: `Pii__Keys__k2=<base64 32 byte>`; **giữ** `Pii__Keys__k1`.
2. `Pii__ActiveKeyId=k2`, `dc up -d api`. Giá trị mới / sửa được mã hoá bằng k2; giá trị cũ vẫn giải mã bằng k1.
3. **Không xoá k1**: hiện chưa có công cụ mã hoá lại toàn bộ dữ liệu cũ (việc cần làm sau, ADR-101 "Không làm"). Khi có công cụ: chạy mã hoá
   lại, kiểm tra không còn giá trị dùng k1, rồi mới xoá k1.
4. Lưu cả vòng khoá vào két. Backup CSDL cũ cần đúng vòng khoá tại thời điểm đó – không bao giờ vứt khoá cũ.

`PII_HASH_KEY` **không xoay** được (mọi giá trị băm để tra trùng phải tính lại). Chỉ thay khi bị lộ, cùng với kế hoạch băm lại do nhóm phát
triển cung cấp.

### 9.3 Khoá ký link tải (`DOCUMENTS_URL_SIGNING_KEY`)
Đổi và `dc up -d api`. Chỉ các link tải đang mở (hạn ≤ 5 phút) mất hiệu lực. Link chia sẻ ra ngoài (ADR-070) lưu dạng băm trong CSDL, không phụ
thuộc khoá này – thu hồi từng link trong ứng dụng nếu cần.

### 9.4 Khoá API của đối tác (ADR-069)
Trong ứng dụng: tạo khoá mới cho đối tác, đối tác chuyển sang khoá mới, thu hồi khoá cũ. Khoá lưu dạng băm, không ai xem lại được; nghi lộ thì
thu hồi ngay.

### 9.5 Mật khẩu CSDL
`ALTER LOGIN [landbase_api] WITH PASSWORD = N'<mới>'` (tương tự `landbase_worker`, `landbase_migrator`, `landbase_backup`, `sa`), sửa chuỗi
kết nối trong `deploy/.env`, `dc up -d api worker`. Đổi lần lượt từng login để giảm gián đoạn.

### 9.6 Khoá bên thứ ba (SMTP, SMS, Zalo, AI, S3)
Tạo khoá mới ở nhà cung cấp → cập nhật `.env` / `api.keys.env` → `dc up -d api` (SMTP: cả `worker`) → kiểm tra (gửi thử e-mail / tin nhắn
trong màn hình quản trị) → thu hồi khoá cũ ở nhà cung cấp. Zalo: sau lần làm mới đầu, token nằm mã hoá trong CSDL; đổi `ZALO_REFRESH_TOKEN` chỉ
khi ủy quyền lại OA.

### 9.7 Chứng chỉ TLS và certificate mã hoá backup
TLS: mục 4. Certificate mã hoá backup: tạo certificate mới cho các bản backup sau, **giữ** certificate cũ (và khoá riêng) tới khi mọi bản
backup dùng nó hết hạn lưu giữ.
