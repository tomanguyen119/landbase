# Cài LandCore chính thức – Windows Server 2016 + IIS 10 + SQL Server 2014 Standard

Hướng dẫn từng bước cho **một máy chủ Windows Server 2016** chạy IIS 10. SQL Server 2014 Standard nằm trên cùng máy hoặc trên máy riêng
trong mạng nội bộ. Kiến trúc và danh sách tệp: [README.md](README.md). Quyết định thiết kế: ADR-107.

**Trong gói `landcore-<phiên bản>.zip`:**

| Thư mục | Nội dung |
|---|---|
| `app\api\` | API (.NET 8, chạy trong IIS) + giao diện web trong `wwwroot\` (kèm trợ giúp `help\*.md`) + `web.config` |
| `app\worker\` | `LandBase.Worker.exe` – dịch vụ Windows chạy job nền |
| `app\migrator\` | `LandBase.Migrator.exe` – nâng cấp CSDL, tạo công ty / quản trị viên đầu tiên |
| `deploy\` | bộ script (`install-iis.ps1`, `set-secrets.ps1`, `deploy.ps1`, `bootstrap-tenant.ps1`, `daily-check.ps1`, `backup\`), tệp cấu hình mẫu, hướng dẫn này |
| `database\security\` | `create-logins.sql` – tạo CSDL và 3 login |
| `release.json`, `SHA256SUMS` | phiên bản, commit, mã SHA-256 của từng tệp trong `app\` |

> **Trước khi bắt đầu – đọc kỹ (tình trạng hỗ trợ tại 12/2026)**
> - **SQL Server 2014 đã hết hỗ trợ mở rộng từ 09/07/2024**: không còn bản vá bảo mật nếu không mua ESU (Extended Security Updates).
> - **Windows Server 2016 hết hỗ trợ mở rộng ngày 12/01/2027.**
> - **.NET 8 (LTS) hết hỗ trợ ngày 10/11/2026**: Hosting Bundle 8.0 không còn bản vá mới. Toàn bộ mã LandCore đang ở `net8.0`.
> - Hệ thống chạy được trên nền này, nhưng **phải lập kế hoạch nâng cấp ngay**: Windows Server 2022/2025 + SQL Server 2019/2022 + .NET 10
>   LTS (việc của đội phát triển, ADR riêng). Trong lúc chờ: không mở cổng 1433 ra Internet, cài đủ bản vá cuối cùng (Bước 1), chỉ mở
>   80/443, sao lưu ra ngoài máy, diễn tập khôi phục hằng tháng.
> - Chạy trên SQL Server 2014 cần **chế độ tương thích SQL 2014 (ADR-106)** của ứng dụng. Gói build trước khi có ADR-106 **không** chạy
>   được trên SQL 2014 – kiểm tra ghi chú phát hành.
> - **Không gửi mật khẩu, khóa, chuỗi kết nối, token qua chat / e-mail / phiếu hỗ trợ.** Mọi bí mật nhập trực tiếp trên máy chủ, ở chế độ ẩn.

## Cài nhanh bằng một lệnh (`cai-dat.ps1`)

Gói `landcore-iis-<phiên bản>.zip` chứa `cai-dat.ps1`, `landcore-<phiên bản>.zip` (+ `.sha256`) và `DOC-TRUOC.txt`. Trên máy chủ
(DNS của tên miền đã trỏ về máy, cổng 80/443 mở, SQL Server đã cài và tài khoản Windows đang dùng là sysadmin):

```powershell
cd C:\landcore-setup                     # thư mục đã giải nén landcore-iis-<phiên bản>.zip
powershell -ExecutionPolicy Bypass -File .\cai-dat.ps1 -SqlInstance "."                       # tên miền mặc định demo.landcore.vn
powershell -ExecutionPolicy Bypass -File .\cai-dat.ps1 -SqlInstance "." -HostName erp.congty.vn -Email it@congty.vn
```

Script chạy đúng các bước 3–9 dưới đây bằng chính các script của bộ cài, không cần gõ bí mật:
- Tự tải và cài .NET 8 Hosting Bundle và URL Rewrite từ Microsoft nếu thiếu (kiểm tra chữ ký số).
- Bật Mixed Mode của SQL Server nếu đang tắt (có khởi động lại dịch vụ SQL).
- Tạo CSDL và 3 login với mật khẩu ngẫu nhiên; mật khẩu chỉ nằm trong `api.json` / `worker.json` (có ACL) và `migration.secret` (DPAPI).
- Sinh khóa; bản sao ở `Desktop\landcore-keys-*.txt` (cất vào két rồi xóa).
- Deploy, tạo công ty và quản trị viên đầu tiên với mật khẩu tạm ngẫu nhiên, ghi ở `Desktop\landcore-dang-nhap.txt`.
- Xin chứng chỉ Let's Encrypt bằng win-acme (tự gia hạn) nếu chưa có chứng chỉ cho tên miền.

Nâng cấp: giải nén gói mới, chạy lại đúng lệnh. Cấu hình, bí mật và dữ liệu được giữ; CSDL được sao lưu COPY_ONLY trước khi migrate.
Máy chính thức có quy trình bảo mật riêng (kho bí mật, chứng chỉ của công ty, SQL ở máy riêng): làm theo các bước chi tiết bên dưới.

Mọi lệnh PowerShell chạy trong **Windows PowerShell 5.1** (có sẵn trên Windows Server 2016), cửa sổ mở bằng **Run as Administrator**.
Thay `erp.congty.vn` bằng tên miền thật.

---

## Bước 0 – Chuẩn bị máy chủ

1. **Windows Update** tới khi hết bản cập nhật, khởi động lại.
2. Cấu hình tối thiểu khuyến nghị (IIS + SQL cùng máy, ~200 người dùng): 8 vCPU, 32 GB RAM; ổ `C:` cho hệ điều hành và ứng dụng,
   ổ `D:` riêng cho CSDL, sao lưu, kho tệp và log. Múi giờ máy chủ: **(UTC+07:00) Bangkok, Hanoi, Jakarta**.
3. Kiểm tra PowerShell và bật TLS 1.2 cho phiên tải tệp:
   ```powershell
   $PSVersionTable.PSVersion          # 5.1.x
   [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
   ```

## Bước 1 – Tải và cài các thành phần (đúng tên tệp)

Tải trên máy có Internet, kiểm tra chữ ký số (chuột phải › Properties › Digital Signatures: *Microsoft Corporation*), chép lên máy chủ.

| Thành phần | Tệp tải về | Nguồn |
|---|---|---|
| SQL Server 2014 Standard (bản quyền của công ty) | bộ cài từ Microsoft Volume Licensing (VLSC) | VLSC / đại lý |
| SQL Server 2014 **Service Pack 3** | `SQLServer2014SP3-KB4022619-x64-ENU.exe` | Microsoft Update Catalog / Download Center |
| Bản vá bảo mật cuối cùng cho SP3 | nhánh GDR: **KB5029185** (12.0.6179.1) – hoặc nhánh CU: SP3 CU4 **KB4500181** rồi **KB5029184** (12.0.6449.1) | Microsoft Update Catalog, tra "SQL Server 2014 SP3 security update" |
| SQL Server Management Studio | `SSMS-Setup-ENU.exe` (bản 19.x hoặc 20.x – quản lý được SQL 2014) | learn.microsoft.com › SSMS |
| **.NET 8 Hosting Bundle** | `dotnet-hosting-8.0.<bản mới nhất>-win.exe` (mục *ASP.NET Core Runtime 8.0 › Windows › Hosting Bundle*) | dotnet.microsoft.com/download/dotnet/8.0 |
| **IIS URL Rewrite 2.1** | `rewrite_amd64_en-US.msi` | iis.net/downloads/microsoft/url-rewrite |
| (tuỳ chọn) chứng chỉ Let's Encrypt | `win-acme.v2.x.x.x64.trimmed.zip` | win-acme.com |

Thứ tự cài: SQL Server 2014 → SP3 → bản vá bảo mật → (khởi động lại) → **Bước 3 cài IIS** → Hosting Bundle → URL Rewrite.
**Hosting Bundle phải cài SAU IIS**; nếu lỡ cài trước, chạy lại bộ cài và chọn *Repair*.

Kiểm tra phiên bản SQL (phải là `12.0.6xxx` trở lên – SP3):
```sql
SELECT SERVERPROPERTY('ProductVersion') AS Version, SERVERPROPERTY('ProductLevel') AS Level, SERVERPROPERTY('Edition') AS Edition;
```

## Bước 2 – DNS và tường lửa

1. Bản ghi **A**: `erp.congty.vn` → IP công khai (hoặc IP nội bộ nếu chỉ dùng trong công ty). Kiểm tra: `Resolve-DnsName erp.congty.vn`.
2. Chỉ mở **80** (chuyển sang HTTPS, gia hạn Let's Encrypt) và **443**. **Không** mở 1433, 8080, 3389 ra Internet:
   ```powershell
   New-NetFirewallRule -DisplayName 'LandCore HTTP 80'   -Direction Inbound -Protocol TCP -LocalPort 80  -Action Allow
   New-NetFirewallRule -DisplayName 'LandCore HTTPS 443' -Direction Inbound -Protocol TCP -LocalPort 443 -Action Allow
   ```
3. SQL Server ở **máy riêng**: trên máy SQL chỉ cho máy chủ IIS vào 1433:
   ```powershell
   New-NetFirewallRule -DisplayName 'SQL 1433 tu IIS' -Direction Inbound -Protocol TCP -LocalPort 1433 -RemoteAddress <IP máy IIS> -Action Allow
   ```
   SQL cùng máy: không cần quy tắc nào (kết nối `localhost`).
4. Cổng 8080 chỉ gắn vào `127.0.0.1` (kiểm tra sức khỏe trong máy) – không cần mở.

## Bước 3 – Giải nén gói, kiểm tra toàn vẹn, cài IIS

```powershell
cd C:\landcore-kit                         # chứa landcore-<phiên bản>.zip và .zip.sha256 (cạnh nhau)
(Get-FileHash .\landcore-*.zip -Algorithm SHA256).Hash
Get-Content .\landcore-*.zip.sha256        # hai mã phải giống hệt
Get-ChildItem C:\landcore-kit | Unblock-File
Expand-Archive .\landcore-*.zip -DestinationPath C:\landcore-kit\pkg
Get-ChildItem C:\landcore-kit\pkg -Recurse | Unblock-File
cd C:\landcore-kit\pkg\deploy
Copy-Item .\landcore.settings.example.psd1 .\landcore.settings.psd1
notepad .\landcore.settings.psd1           # sửa HostName, đường dẫn D:\..., CertThumbprint (Bước 4), Email__Host … – KHÔNG ghi bí mật
$cfg = '.\landcore.settings.psd1'
```

Tệp cấu hình **không được chứa bí mật**: script từ chối chạy nếu thấy tên dạng mật khẩu / khóa / chuỗi kết nối.

Cài tính năng IIS (Web Server, Static Content, Request Filtering, Static Compression, Application Initialization, Management Console;
**không** WebDAV, **không** nén động – nén động sẽ buffer luồng thông báo SSE):
```powershell
Set-ExecutionPolicy -Scope Process Bypass
.\install-iis.ps1 -SettingsFile $cfg       # lần đầu: cài tính năng rồi dừng nếu thiếu Hosting Bundle / URL Rewrite
```
Cài Hosting Bundle và URL Rewrite (Bước 1), **khởi động lại máy** (hoặc `net stop was /y; net start w3svc`), rồi sang Bước 4.

## Bước 4 – Chứng chỉ HTTPS

Một trong hai cách:
- **Chứng chỉ của công ty / mua (PFX)** – nhập vào kho máy:
  ```powershell
  $pfx = Import-PfxCertificate -FilePath C:\certs\erp.pfx -CertStoreLocation Cert:\LocalMachine\My -Password (Read-Host -AsSecureString 'Mật khẩu PFX')
  $pfx.Thumbprint                          # chép vào Site.CertThumbprint trong landcore.settings.psd1
  Remove-Item C:\certs\erp.pfx             # sau khi đã cất bản gốc vào kho bí mật
  ```
- **Let's Encrypt bằng win-acme** (máy chủ phải nhận được kết nối cổng 80 từ Internet): chạy `wacs.exe` sau Bước 6 (khi site đã có), chọn
  site *LandCore*, xác thực HTTP-01 (thư mục `.well-known\acme-challenge` đã được `web.config` cho qua), lưu vào kho *My*. win-acme tự gia
  hạn và tự cập nhật binding. Lần đầu (chưa có chứng chỉ) để `CertThumbprint = ''`: binding HTTPS chưa gắn chứng chỉ (site chưa dùng
  được, nhưng win-acme vẫn xác thực qua cổng 80); sau khi win-acme cấp chứng chỉ thì điền thumbprint và chạy lại `install-iis.ps1`.

`daily-check.ps1` cảnh báo khi chứng chỉ còn dưới 21 ngày.

## Bước 5 – SQL Server 2014

### 5.1 Cấu hình máy chủ SQL
- **Giới hạn bộ nhớ** khi IIS chạy chung máy (để lại ~6 GB cho Windows + IIS + Worker), ví dụ máy 32 GB:
  ```sql
  EXEC sp_configure 'show advanced options', 1; RECONFIGURE;
  EXEC sp_configure 'max server memory (MB)', 24576; RECONFIGURE;
  EXEC sp_configure 'backup compression default', 1; RECONFIGURE;
  ```
- **SQL Server Agent**: SQL Server Configuration Manager › SQL Server Agent › Start Mode = *Automatic*, Start.
- Đăng nhập bằng SQL login cần **Mixed Mode** (SSMS › Server Properties › Security › *SQL Server and Windows Authentication mode*), khởi
  động lại dịch vụ SQL.
- Tài khoản `sa`: **Disable** (Security › Logins › sa › Status). Ứng dụng không bao giờ dùng `sa`.

### 5.2 CSDL và ba login (least privilege)

| Login | Dùng bởi | Quyền |
|---|---|---|
| `landbase_migrator` | `deploy.ps1` / `bootstrap-tenant.ps1` (chỉ lúc nâng cấp) | `db_owner` của CSDL LandBase |
| `landbase_api` | API (IIS) | role `landbase_runtime` – không DDL |
| `landbase_worker` | Worker | role `landbase_system` – không DDL |

Mở `database\security\create-logins.sql` trong **SSMS**, bật **Query › SQLCMD Mode**, thêm các dòng sau lên đầu cửa sổ (gõ trực tiếp, ba mật
khẩu mạnh khác nhau, ≥ 16 ký tự, sinh bằng trình quản lý mật khẩu của công ty), chạy (F5), rồi **đóng cửa sổ không lưu**:
```
:setvar DatabaseName "LandBase"
:setvar RuntimeLogin "landbase_api"
:setvar RuntimePassword "<mật khẩu 1>"
:setvar SystemLogin "landbase_worker"
:setvar SystemPassword "<mật khẩu 2>"
:setvar MigratorLogin "landbase_migrator"
:setvar MigratorPassword "<mật khẩu 3>"
```
Migrator gắn `landbase_api` / `landbase_worker` vào CSDL và cấp role ở lần deploy đầu.

## Bước 6 – Tạo site, application pool, dịch vụ Worker

```powershell
.\install-iis.ps1 -SettingsFile $cfg                       # thêm -DisableLegacyTls để tắt TLS 1.0/1.1 + bật strong crypto (khởi động lại máy)
```
Script tạo: thư mục `C:\LandCore` (`releases\`, `maintenance\`), `D:\LandCoreData\documents` và `logs`, ACL;
pool **LandCore** (No Managed Code, AlwaysRunning, idle timeout 0, không tái chế định kỳ, identity `IIS AppPool\LandCore`); site **LandCore**
với binding `https *:443` (SNI, chứng chỉ theo thumbprint), `http *:80` (chuyển sang HTTPS) và `http 127.0.0.1:8080`; dịch vụ
**LandCoreWorker** (`NT SERVICE\LandCoreWorker`, tự khởi động lại khi lỗi); nguồn Event Log `LandCore API`, `LandCoreWorker`,
`LandCoreDeploy`, `LandCoreBackup`; các thiết lập không bí mật vào biến môi trường của pool / dịch vụ.
Chạy lại được bất cứ lúc nào (sau khi sửa `landcore.settings.psd1`).

**Bảo mật thêm (khuyến nghị)**: giới hạn tần suất chính nằm trong API (`RateLimit:*`); muốn chặn thêm theo IP như Nginx, cài
`Install-WindowsFeature Web-IP-Security` rồi bật *Dynamic IP Restrictions* cho site (ví dụ 200 yêu cầu / 2 giây, chế độ *Log only* một tuần
trước khi chặn – cả văn phòng thường chung một IP).

## Bước 7 – Đặt các bí mật (không hiện trên màn hình)

```powershell
# 1. Sinh khóa ký JWT, khóa ký link tài liệu, khóa băm PII và khóa mã hóa PII đầu tiên (k1). Cất bản sao vào kho bí mật rồi XÓA tệp.
.\set-secrets.ps1 -Generate -ExportTo $env:USERPROFILE\Desktop\landcore-keys.txt -SettingsFile $cfg
#    MẤT khóa PII = mất dữ liệu cá nhân đã mã hóa (CCCD, số điện thoại…). Bản sao trong kho bí mật là bắt buộc.

# 2. Chuỗi kết nối của API (login landbase_api) – hỏi 2 lần ở chế độ ẩn:
#    Server=localhost;Database=LandBase;User Id=landbase_api;Password=<mật khẩu 1>;Encrypt=True;TrustServerCertificate=True
.\set-secrets.ps1 -Name Database__ConnectionString -Target Api -SettingsFile $cfg

# 3. Chuỗi kết nối của Worker (login KHÁC: landbase_worker):
.\set-secrets.ps1 -Name Database__ConnectionString -Target Worker -SettingsFile $cfg

# 4. Chuỗi kết nối migration (landbase_migrator) – mã hóa DPAPI cho tài khoản Windows đang đăng nhập, KHÔNG đưa cho API/Worker:
.\set-secrets.ps1 -SaveMigrationConnection -SettingsFile $cfg

# 5. Tuỳ chọn: mật khẩu SMTP (cả API và Worker), SMS, Zalo, khóa nhà cung cấp AI:
# .\set-secrets.ps1 -Name Email__Password -Target Both -SettingsFile $cfg
# .\set-secrets.ps1 -Name Messaging__Sms__ApiKey -Target Api -SettingsFile $cfg

# 6. Kiểm tra: chỉ in TÊN, báo mục còn thiếu
.\set-secrets.ps1 -List -SettingsFile $cfg
```
Bí mật nằm ở `C:\ProgramData\LandCore\config\api.json` (chỉ Administrators, SYSTEM, `IIS AppPool\LandCore` đọc được) và `worker.json`
(chỉ `NT SERVICE\LandCoreWorker`). Không chép hai tệp này đi đâu; không mở bằng Notepad trên máy dùng chung.
`migration.secret` chỉ giải mã được bởi **đúng tài khoản Windows đã lưu, trên máy này** – người khác deploy phải tự chạy lại lệnh 4.
SQL Server ở máy riêng: thay `localhost` bằng tên máy SQL và dùng chứng chỉ SQL hợp lệ thay cho `TrustServerCertificate=True`.

## Bước 8 – Deploy lần đầu

```powershell
.\deploy.ps1 -Package C:\landcore-kit\landcore-<phiên bản>.zip -SettingsFile $cfg -SkipBackup    # CSDL còn trống: bỏ qua sao lưu
```
Script hỏi gõ lại tên site để xác nhận, rồi: kiểm tra gói → trang bảo trì → migrator (tạo toàn bộ bảng, gắn login) → chuyển site và dịch
vụ sang `C:\LandCore\releases\<phiên bản>` → chờ `/health/ready` và heartbeat của Worker. Biên bản: `D:\LandCoreData\logs\deploy\`.

## Bước 9 – Công ty và quản trị viên đầu tiên

```powershell
.\bootstrap-tenant.ps1 -TenantCode CONGTY -TenantName 'Công ty CP Địa ốc ABC' -AdminUserName admin -AdminEmail it@congty.vn `
                       -AdminFullName 'Quản trị hệ thống' -SettingsFile $cfg
```
Mật khẩu quản trị viên được hỏi 2 lần ở chế độ ẩn (≥ 12 ký tự) và chỉ truyền cho tiến trình migrator. Đăng nhập
`https://erp.congty.vn`, **bật MFA** cho tài khoản quản trị, rồi làm theo trợ giúp *00 – Thiết lập ban đầu* (nút **?** trên giao diện).
Thêm quản trị viên thứ hai (phòng khi mất MFA): cùng lệnh với `-AddAdmin`.

Một tên miền = một công ty: đặt `Auth__DefaultTenantCode = 'CONGTY'` trong `ApiEnvironment` của `$cfg` rồi chạy lại
`.\install-iis.ps1 -SettingsFile $cfg` – màn hình đăng nhập không hỏi mã doanh nghiệp nữa (ADR-128; `cai-dat.ps1` tự làm bước này).

## Bước 10 – Kiểm tra

```powershell
Invoke-WebRequest https://erp.congty.vn/health/live -UseBasicParsing          # 200 {"status":"live"}
Invoke-WebRequest http://127.0.0.1:8080/health/ready -UseBasicParsing         # 200 ready (hoặc degraded nếu chưa có ClamAV)
.\daily-check.ps1 -SettingsFile $cfg
```
Từ máy khác ngoài mạng: `https://erp.congty.vn/health/ready` phải trả **404** (chỉ xem được trong máy chủ); `http://erp.congty.vn` chuyển
sang `https://`; tải lên một tệp ~40 MB thành công; chuông thông báo nhận sự kiện tức thì (SSE). Kiểm tra header bằng
`curl.exe -sI https://erp.congty.vn/` – có `Strict-Transport-Security`, `Content-Security-Policy`, `X-Frame-Options`; không có `Server`.

ClamAV: chưa có bản quét virus chạy trên Windows trong gói này. `Documents__ClamAvHost` trống ⇒ tệp được lưu với trạng thái chưa quét; nếu
công ty có máy chủ ClamAV (Linux) trong mạng nội bộ, điền host / cổng 3310 vào `ApiEnvironment` và chạy lại `install-iis.ps1`.

## Bước 11 – Sao lưu định kỳ và diễn tập khôi phục

`install-backup-jobs.ps1` chép module, script backup, `daily-check.ps1` và `landcore.settings.psd1` vào `C:\LandCore\ops` (chỉ
Administrators / SYSTEM đọc được) để tác vụ theo lịch không phụ thuộc thư mục giải nén. **Từ đây coi `C:\LandCore\ops\landcore.settings.psd1`
là bản cấu hình chính**: sửa ở đó, rồi chạy lại `install-iis.ps1` / `install-backup-jobs.ps1` với `-SettingsFile` trỏ vào nó.

Điền mục `Backup` trong `landcore.settings.psd1`: `BackupDir` (ổ D:), `OffsiteDir` (thư mục UNC trên NAS / máy khác, ví dụ
`\\nas01\landcore-backup`), `DocumentsBackupDir`, số ngày giữ. Tài khoản chạy tác vụ chép (`TaskUser`) phải ghi được vào thư mục NAS:
dùng tài khoản miền riêng (không phải quản trị miền) và cấp quyền ghi trên NAS cho riêng tài khoản đó.

```powershell
cd C:\landcore-kit\pkg\deploy\backup
.\install-backup-jobs.ps1 -SettingsFile ..\landcore.settings.psd1 -SetRecoveryFull
#   thêm -DrillUser 'CONGTY\svc-landcore-drill' để diễn tập khôi phục tự động hằng tuần (tài khoản là sysadmin của SQL)
```
| Lịch | Việc | Ở đâu |
|---|---|---|
| 01:15 hằng ngày | full backup (CHECKSUM, nén, VERIFYONLY) | SQL Agent job `LandCore - full` |
| 07:15 – 19:15, 6 giờ / lần | differential | `LandCore - diff` |
| 15 phút / lần | log backup (RPO ≈ 15 phút) | `LandCore - log` |
| 30 phút / lần | `.sha256`, chép ra `OffsiteDir`, sao lưu kho tệp `D:\LandCoreData\documents`, xoá bản cũ, cảnh báo backup trễ | Task Scheduler `\LandCore\LandCore - backup copy` |

Lỗi backup ghi vào Event Viewer › Application (job SQL Agent: nguồn `SQLSERVERAGENT`; chép / trễ: nguồn `LandCoreBackup`, ID 3001 / 3002).
Script SQL tương thích SQL Server 2014 (không `STRING_AGG`, `CREATE OR ALTER`, `DROP … IF EXISTS`).

**Diễn tập khôi phục – hằng tháng, bắt buộc** (khôi phục ra CSDL tạm `LandBase_restoretest_…`, CHECKDB, so số bảng / số dòng, rồi xoá):
```powershell
C:\LandCore\ops\backup\restore-drill.ps1 -SettingsFile C:\LandCore\ops\landcore.settings.psd1
```
Biên bản `D:\LandCoreData\logs\backup\restore-drill-*.log` (kết quả **ĐẠT** / **KHÔNG ĐẠT**) lưu làm bằng chứng kiểm soát.

**Khôi phục thật** (sự cố, có phê duyệt bằng văn bản): luôn khôi phục ra **tên mới** trước để kiểm tra:
```powershell
cd C:\LandCore\ops\backup
.\restore-database.ps1 -Target LandBase_kiemtra -StopAtUtc 2026-12-19T08:30:00Z -DryRun -SettingsFile ..\landcore.settings.psd1   # xem chuỗi tệp
.\restore-database.ps1 -Target LandBase_kiemtra -StopAtUtc 2026-12-19T08:30:00Z -SettingsFile ..\landcore.settings.psd1
```
Thời điểm ghi theo **UTC** (giờ Việt Nam − 7). Máy chủ mới / mất ổ D: chép các tệp từ `OffsiteDir` về `BackupDir` trước. Ghi đè CSDL
đang chạy chỉ với `-ForceOverwrite -TailLog` (gõ lại tên CSDL để xác nhận), sau khi đã dừng pool và dịch vụ Worker.
Kho tệp: chép ngược `DocumentsBackupDir` về `D:\LandCoreData\documents` bằng `robocopy /E`.

## Bản đồ nền cho màn hình Bản đồ (tuỳ chọn, ADR-110)

Không cấu hình gì thì màn hình **Bản đồ** (`/app/map`) dùng nền trung tính; tra cứu thửa, tọa độ, đo đạc vẫn chạy. Muốn có bản đồ nền:

1. Chỉ dùng dịch vụ bản đồ doanh nghiệp **có giấy phép**; ghi đúng dòng ghi nguồn (attribution) nhà cung cấp yêu cầu.
2. Lấy mẫu `api\wwwroot\map-config.example.json` của bản đang chạy, sửa thành `map-config.json` (id, name, kind, type raster/vector, `tiles` có
   `{z}/{x}/{y}` hoặc `style`, `attribution`, `maxZoom`; URL phải là `https://`). Đặt tệp vào `api\wwwroot\` của bản đang chạy.
3. Thêm **đúng** tên máy chủ ô bản đồ (và máy chủ style / sprite / glyph nếu là bản đồ vector) vào `img-src` và `connect-src` của
   `Content-Security-Policy` trong `api\web.config` của bản đang chạy, ví dụ `img-src 'self' data: blob: https://tiles.nhacungcap.vn;
   connect-src 'self' https://tiles.nhacungcap.vn`. Không thêm `https:` hay `*`. Bản Docker/Nginx: sửa `headers-web.conf.template` giống hệt.
4. Mỗi lần **nâng cấp**, bản mới là thư mục mới: chép lại `map-config.json` và sửa lại CSP như bước 2–3 (cho đến khi deploy.ps1 tự giữ cấu hình này).
5. Kiểm tra: mở **Bản đồ**, chọn bản đồ nền; F12 → Console không có lỗi CSP.

## Nạp dữ liệu demo dự án New Star (tuỳ chọn, CHỈ máy demo)

`nap-du-lieu-demo.ps1` dựng sẵn một dự án chạy thử đầy đủ quy trình bán hàng **qua API thật** (không ghi thẳng CSDL, không bỏ qua quy trình duyệt):

- Dữ kiện dự án lấy từ website `canhonewstar.com` (truy cập 21/12/2026, **chưa xác minh**): tên, chủ đầu tư, vị trí, 5 block × (1 hầm + 29 tầng),
  cơ cấu 125 căn 1PN / 1.246 căn 2PN / 299 căn 3PN / 12 penthouse / 60 shophouse, diện tích đất 20.878 m², giá "từ 50 tr/m² dự kiến".
- Mọi thứ website không có đều **GIẢ LẬP** và gắn nhãn: mã căn (`A-12.05` = block A, tầng 12, căn 05), diện tích / hướng / view từng căn, giá từng căn,
  MST và người đại diện CĐT, giấy tờ pháp lý (`GIA-LAP-xx/2026`), chính sách bán hàng, tiến độ thanh toán, khách hàng (`[GIẢ LẬP] …`, e-mail
  `@example.test`, điện thoại `0900000xxx`, CCCD `0799900xxxxx`). Không dùng logo / thương hiệu của CĐT. Câu hỏi còn mở: BQ-284…BQ-292 trong
  `docs/architecture/BUSINESS_QUESTIONS.md`.

Chạy trên máy chủ (PowerShell "Run as Administrator"), sau khi `cai-dat.ps1` đã xong và site chạy:
```powershell
cd C:\landcore-setup            # thư mục đã giải nén gói landcore-iis-<phiên bản>.zip (hoặc C:\LandCore\kit\<phiên bản>\deploy)
powershell -ExecutionPolicy Bypass -File .\nap-du-lieu-demo.ps1
#   hỏi mật khẩu hiện tại của admin (lần đầu: mật khẩu tạm trong Desktop\landcore-dang-nhap.txt; nếu còn phải đổi thì hỏi mật khẩu mới)
#   tuỳ chọn: -BaseUrl https://demo.landcore.vn  -TenantCode LANDCORE  -AdminUserName admin  -OutputDir D:\demo-hdmb  -SkipDeals
```
Mặc định gọi `http://127.0.0.1:<LocalHealthPort>` (binding nội bộ của site, đọc từ `C:\ProgramData\LandCore\config\landcore.settings.psd1`).
Tài khoản có MFA: script hỏi mã 6 số. Thời gian lần đầu khoảng 2–5 phút; chạy lại chỉ làm phần còn thiếu (khoảng 10–30 giây).

Script làm theo thứ tự:
1. Thêm hai quản trị viên **demo** `qtv2.demo`, `qtv3.demo` bằng `bootstrap-tenant.ps1 -AddAdmin` (migrator `--add-admin`), đổi mật khẩu tạm ngay.
   Mật khẩu: ghi MỘT lần vào `Desktop\landcore-demo-quan-tri.txt` (chỉ Administrators đọc được – cất két rồi XÓA) và lưu mã hóa DPAPI trong
   `C:\ProgramData\LandCore\config\demo-newstar.state.json` để lần chạy sau dùng lại.
2. Pháp nhân `THUANVIET`; quản trị viên này cấp pháp nhân cho quản trị viên kia (`PUT /api/v1/core/users/{id}/legal-entities`, không ai tự cấp).
3. Vai trò **`FULL_ACCESS` "Toàn quyền (demo)"** = mọi quyền trong danh mục; gán cho `admin` qua quy trình *Gán vai trò*: `qtv2.demo` lập, `qtv3.demo`
   duyệt. Hai tài khoản demo cũng có vai trò này (admin lập, người còn lại duyệt) để làm người duyệt cho mọi chứng từ.
   **Lưu ý:** `admin` có toàn quyền nhưng **vẫn không tự duyệt được** chứng từ do chính mình lập (bảng giá, HĐMB, phiếu thu, hủy giao dịch…) –
   nguyên tắc 4 mắt không bị tắt; người duyệt luôn là `qtv2.demo` / `qtv3.demo`.
4. Quy trình duyệt (người duyệt = người giữ `FULL_ACCESS` khác người lập), quy tắc nghiệp vụ (VAT 10 %, bảo trì 2 %, trần thanh toán, cọc ≤ 5 %,
   danh mục cổng mở bán…) – **thiết lập DEMO, KTT / pháp chế phải duyệt lại** trước khi dùng thật.
5. Dự án `NEWSTAR`, block A–E, 5 loại sản phẩm, 1.742 sản phẩm (nhập CSV qua màn hình nhập: xem trước → ghi, tất cả hoặc không).
6. Giấy tờ pháp lý giả lập (người khác xác minh), mở cổng bán: block A, B tới **ký HĐMB**, block C tới **giữ chỗ**, D, E đóng.
7. Bảng giá `BG-NS-01` (giả lập 50–58 tr/m² thông thủy chưa VAT, shophouse 75 tr/m²) → duyệt → mở bán block A, B, C.
8. Chính sách bán hàng (CK mở bán 1 %, quà tặng), phương thức thanh toán 7 đợt + bảo trì; ủy quyền ký HĐMB cho `qtv2.demo`.
9. Mẫu trộn **"Hợp đồng mua bán căn hộ chung cư"** (`demo\mau-hdmb-can-ho-chung-cu.docx`, *mẫu tham khảo – cần pháp chế CĐT rà soát*) → duyệt.
10. 48 lead, 30 khách hàng (chuyển đổi từ lead), 24 giao dịch: giữ chỗ, trả chỗ, báo giá, đặt cọc + phiếu thu (người khác xác nhận), hủy (người
    khác duyệt), HĐMB dự thảo → kiểm tra → rà soát pháp lý → duyệt → ghi nhận ký → xác nhận, thu đợt 1.
11. In 3 HĐMB đã ký ra `Desktop\landcore-demo-hdmb\HDMB_<số HĐ>_da-ky_demo.docx` (bản trộn dữ liệu, có dòng "mẫu tham khảo").

Sau khi chạy: đăng nhập `admin` → Bán hàng / Hợp đồng để xem; in lại HĐMB: trang chi tiết hợp đồng → thẻ tài liệu → **Tạo tài liệu** (dùng mẫu `NS-HDMB-CH` đã duyệt).
Giữ chỗ hết hạn sau 72 giờ (quy tắc demo); chạy lại script sẽ tạo lại giữ chỗ cho các căn mẫu. **Không chạy trên máy chủ thật của khách hàng.**

## Nâng cấp phiên bản

1. Đọc ghi chú phát hành (migration mới, thiết lập mới, thời gian dừng dự kiến). Báo người dùng; chọn giờ ít người dùng.
2. Chép `landcore-<phiên bản mới>.zip` + `.zip.sha256` vào `C:\landcore-kit`, giải nén ra **thư mục mới**, `Unblock-File`.
3. Dùng **cùng** `landcore.settings.psd1` (đường dẫn đầy đủ) – không sửa tệp mẫu mới, chỉ so xem có mục mới không.
4. Chạy (không dùng `-SkipBackup`):
   ```powershell
   cd C:\landcore-kit\pkg-<phiên bản mới>\deploy
   .\deploy.ps1 -Package C:\landcore-kit\landcore-<phiên bản mới>.zip -SettingsFile C:\LandCore\ops\landcore.settings.psd1
   ```
   Thứ tự: dừng Worker → trang bảo trì → **sao lưu COPY_ONLY** `LandBase_predeploy_<thời điểm>_<phiên bản>.bak` (không làm đứt chuỗi
   full / diff / log) → migrator → chuyển bản → kiểm tra sức khỏe.
5. Kiểm tra sức khỏe thất bại ⇒ script **tự quay lại TỆP của bản trước** (site + dịch vụ) và kiểm tra lại. Lỗi trước khi chuyển bản (sao lưu,
   migration) ⇒ site không chuyển, bản cũ chạy lại.
6. `.\daily-check.ps1`; thử đăng nhập, mở vài màn hình chính.
7. Script giữ 5 bản gần nhất trong `C:\LandCore\releases\` (`KeepReleases`).

## Quay lại bản trước

**Tệp (tự động hoặc bằng lệnh)** – an toàn khi bản mới không có migration, hoặc migration tương thích ngược (mặc định của dự án):
```powershell
.\deploy.ps1 -Rollback -SettingsFile C:\LandCore\ops\landcore.settings.psd1
```

**CSDL – KHÔNG bao giờ tự động, phải làm tay và có phê duyệt.** Migration chỉ đi tiến; khôi phục CSDL về bản sao lưu trước deploy **mất
mọi dữ liệu phát sinh sau thời điểm sao lưu**. Chỉ làm khi bản cũ không chạy được với lược đồ mới và không thể sửa tiến:
1. Dừng pool và Worker: `Stop-WebAppPool LandCore; Stop-Service LandCoreWorker`.
2. Sao lưu tình trạng hiện tại (để còn đường quay lại): SSMS › LandBase › Tasks › Back Up… (Copy-only, Verify, Checksum).
3. Khôi phục tệp predeploy (tên trong biên bản deploy) – SSMS, tài khoản sysadmin:
   ```sql
   ALTER DATABASE [LandBase] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
   RESTORE DATABASE [LandBase] FROM DISK = N'D:\SqlBackup\LandBase\LandBase_predeploy_20261219T080000Z_1.4.0-1a2b3c4d.bak'
       WITH REPLACE, CHECKSUM, STATS = 10;
   ALTER DATABASE [LandBase] SET MULTI_USER;
   ```
   (Hoặc khôi phục tới thời điểm ngay trước deploy bằng `restore-database.ps1 -StopAtUtc …` từ chuỗi backup định kỳ.)
4. `.\deploy.ps1 -Rollback …` để chạy bản cũ, rồi kiểm tra. Chạy ngay một full backup mới (SQL Agent › `LandCore - full` › Start Job).

## Kiểm tra hằng ngày (5 phút)

```powershell
C:\LandCore\ops\daily-check.ps1 -SettingsFile C:\LandCore\ops\landcore.settings.psd1
```
Kiểm tra: pool và dịch vụ đang chạy, `/health/ready`, chứng chỉ còn > 21 ngày, ổ đĩa còn > 20 %, full < 26 giờ / diff < 13 giờ / log
< 1 giờ, job backup không lỗi trong 24 giờ, diễn tập khôi phục ĐẠT trong 35 ngày, lỗi trong Event Viewer, dòng `Error` / `Critical` trong log
JSON hôm nay. Mã thoát 1 khi có mục cần xử lý – có thể đặt thành tác vụ Task Scheduler gửi cảnh báo.

Hằng tháng: Windows Update + bản vá SQL (nếu có ESU), diễn tập khôi phục, xem dung lượng `D:`, rà danh sách người dùng có quyền quản trị.

## Log ở đâu

| Nguồn | Vị trí |
|---|---|
| API – log JSON (một dòng / sự kiện, có `CorrelationId`) | `D:\LandCoreData\logs\api\api-<yyyyMMdd>-<nnn>.log` (xoay vòng theo ngày và 50 MB, giữ 60 tệp) |
| Worker – log JSON | `D:\LandCoreData\logs\worker\worker-<yyyyMMdd>-<nnn>.log` |
| Khởi động / dừng / lỗi | Event Viewer › Windows Logs › Application, nguồn `LandCore API`, `LandCoreWorker`, `IIS AspNetCore Module V2` |
| Deploy, backup | `D:\LandCoreData\logs\deploy\`, `D:\LandCoreData\logs\backup\`, nguồn Event Log `LandCoreDeploy`, `LandCoreBackup` |
| API không khởi động được (500.30 / 502.5) | bật tạm `stdoutLogEnabled="true"` trong `C:\LandCore\releases\<bản>\api\web.config` → `D:\LandCoreData\logs\api\stdout_*.log`, xem xong tắt lại |

Người dùng báo lỗi kèm **mã truy vết** (`traceId`) ⇒ tìm chuỗi đó trong log JSON của API.

## Xử lý sự cố

| Hiện tượng | Nguyên nhân thường gặp | Cách xử lý |
|---|---|---|
| HTTP 500.19 | thiếu URL Rewrite hoặc Hosting Bundle cài trước IIS | cài `rewrite_amd64_en-US.msi`; *Repair* Hosting Bundle; `iisreset` |
| HTTP 500.30 / 502.5 | API không khởi động: thiếu bí mật, sai chuỗi kết nối, ACL | Event Viewer (nguồn `IIS AspNetCore Module V2`, `LandCore API`); `set-secrets.ps1 -List`; bật stdout log tạm |
| `/health/ready` 503, `database` lỗi | SQL dừng, sai mật khẩu login, login bị khóa (CHECK_POLICY) | SSMS › Security › Logins; `ALTER LOGIN landbase_api WITH PASSWORD = …, CHECK_POLICY = ON` rồi đặt lại bí mật |
| `/health/ready` `degraded` | không có ClamAV | bình thường nếu chưa cấu hình ClamAV |
| Chuông thông báo không cập nhật | nén động đang bật (buffer SSE) | `Get-WindowsFeature Web-Dyn-Compression` phải *Available*, không *Installed* |
| Tải tệp lớn báo 413 | tệp > 50 MB | đúng thiết kế (`Documents__MaxFileBytes`) |
| Worker không chạy | thiếu `worker.json`, sai login | Event Viewer nguồn `LandCoreWorker`; `D:\LandCoreData\logs\worker\`; `sc.exe qc LandCoreWorker` |
| `deploy.ps1` không đọc được chuỗi migration | người khác đã lưu (DPAPI theo tài khoản) | chạy lại `set-secrets.ps1 -SaveMigrationConnection` bằng tài khoản của mình |
| Job backup lỗi "Access is denied" | tài khoản dịch vụ SQL không ghi được `BackupDir` | chạy lại `install-backup-jobs.ps1` (cấp quyền cho `NT SERVICE\MSSQLSERVER`) |
