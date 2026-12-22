# Gói cài đặt Windows Server 2016 + IIS + SQL Server 2014 (ADR-107)

Con đường triển khai thứ hai, đặt cạnh Docker / Nginx của ADR-101 (không thay thế). Dành cho chủ đầu tư đã có sẵn máy chủ Windows và bản
quyền SQL Server 2014 Standard. Hướng dẫn cài từng bước cho người vận hành: **[HUONG-DAN-CAI-DAT-WS2016-SQL2014.md](HUONG-DAN-CAI-DAT-WS2016-SQL2014.md)**.

> Chạy được trên SQL Server 2014 cần **chế độ tương thích SQL 2014 của ADR-106** (làm song song). Gói này chỉ gọi migrator; nó không đổi SQL.

## Kiến trúc trên máy chủ

```
Internet ─443/80─► IIS site "LandCore" ── application pool "LandCore" (No Managed Code, AlwaysRunning, idle 0, identity IIS AppPool\LandCore)
                     │  web.config: URL Rewrite + ASP.NET Core Module V2 (in-process)
                     ├─ /api/*, /health/*      → LandBase.Api.dll chạy TRONG w3wp.exe (không có Kestrel / proxy ngược)
                     ├─ /assets/*, /help/*.md, favicon… → tệp tĩnh trong wwwroot\ (IIS static file handler)
                     └─ mọi đường dẫn khác     → wwwroot\index.html (định tuyến phía trình duyệt)
                   127.0.0.1:8080 (chỉ trong máy) → cùng site: /health/ready cho deploy.ps1 / daily-check.ps1

Dịch vụ Windows "LandCoreWorker" (NT SERVICE\LandCoreWorker) → LandBase.Worker.exe (Hangfire, outbox, job định kỳ)
SQL Server 2014 Standard (cùng máy hoặc máy riêng) ← login landbase_api (API), landbase_worker (Worker), landbase_migrator (chỉ lúc deploy)
SQL Server Agent: job full / diff / log  ·  Task Scheduler: chép ra ngoài máy, sao lưu kho tệp, diễn tập khôi phục
```

**Một site, một application.** API ở gốc site, giao diện là thư mục `wwwroot\` bên trong thư mục API.
- Không tách API thành application con `/api`: các route của API đã có tiền tố `/api/v1/...` và `/health/*` nằm ở gốc, application con sẽ
  phải bỏ tiền tố (hoặc đổi mã định tuyến).
- Không để API tự phục vụ tệp SPA (`UseStaticFiles` + fallback): phải sửa mã host, và IIS phục vụ tệp tĩnh tốt hơn (cache, nén, không vào .NET).
- `<location path="wwwroot">` gỡ handler ASP.NET Core ⇒ tệp tĩnh không bao giờ đi vào ứng dụng; quy tắc rewrite chỉ trỏ vào `wwwroot\`
  nên `*.dll`, `appsettings.json`, `web.config` của bản phát hành không bao giờ được trả ra.

**Tương đương Nginx (ADR-101)**: HTTP → HTTPS; HSTS, `nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy` cho mọi phản hồi; CSP không
inline script + `Permissions-Policy` + COOP chỉ cho SPA; `/assets` cache 1 năm `immutable`, `index.html` và trợ giúp luôn kiểm tra lại; giới hạn
tải lên 52 MiB (`maxAllowedContentLength` = 54525952); `/health/ready`, `/metrics`, `/hangfire`, `/swagger` trả 404 nếu không gọi từ chính máy
chủ, `/health/live` công khai; SSE (`/api/v1/me/notifications/stream`) không bị buffer vì tắt nén động và API tự flush; header `Server` bị
xoá bằng outbound rule (IIS 10.0 bản 1607 chưa có `removeServerHeader`), trừ luồng `text/event-stream`. Giới hạn tần suất do API tự làm
(`RateLimit:*`) – không có lớp giới hạn theo IP của Nginx; nếu cần, bật **Dynamic IP Restrictions** của IIS (xem hướng dẫn, mục Bảo mật).
IP thật: API nhận thẳng kết nối của trình duyệt (in-process), không cần `ForwardedHeaders`.

## Các tệp

| Tệp | Việc |
|---|---|
| `cai-dat.ps1` | **Cài / nâng cấp bằng một lệnh** (`-SqlInstance "."`): gọi lần lượt các script dưới đây, mật khẩu SQL và mật khẩu quản trị ngẫu nhiên, Let's Encrypt qua win-acme. Nằm trong gói `landcore-iis-<phiên bản>.zip` |
| `build-release.ps1` | Máy build / CI (pwsh 7 trên Linux hoặc Windows): web `npm ci` → `tsc -b` → `vitest` → `vite build` (kèm `docs/user-guide` → `help/*.md`), `dotnet publish` API / Worker / Migrator `win-x64` framework-dependent, ghép `wwwroot\` + `web.config`, quét bí mật, `SHA256SUMS`, `release.json`, nén `artifacts/landcore-<phiên bản>.zip` + `.zip.sha256` |
| `LandCore.Iis.psm1` | Hàm dùng chung (đọc / kiểm tra cấu hình, tệp bí mật, ACL, IIS, SQL, chuỗi backup). Hàm thuần có kiểm thử Pester |
| `landcore.settings.example.psd1` | Mẫu cấu hình máy chủ – **chỉ giá trị giữ chỗ, không bí mật**. Chép thành `landcore.settings.psd1` (đã git-ignore) |
| `web.config` | Cấu hình IIS của site (chép vào `app\api\` lúc build) |
| `maintenance\` | Trang bảo trì tĩnh, site trỏ vào trong lúc deploy (`/api`, `/health` → 503) |
| `install-iis.ps1` | Một lần / khi đổi cấu hình: tính năng IIS, kiểm tra Hosting Bundle + URL Rewrite, thư mục + ACL, pool, site, binding HTTPS (thumbprint, SNI), dịch vụ Worker, nguồn Event Log, biến môi trường không bí mật |
| `set-secrets.ps1` | Bí mật vào `api.json` / `worker.json` (ACL chỉ identity của pool / dịch vụ); chuỗi kết nối migration mã hoá DPAPI |
| `deploy.ps1` | Kiểm tra gói → bảo trì → backup COPY_ONLY → migrator (login migration) → chuyển bản → kiểm tra sức khoẻ → tự quay lại **tệp** nếu lỗi; `-Rollback` |
| `bootstrap-tenant.ps1` | Công ty + quản trị viên đầu tiên qua migrator (`--bootstrap`), thêm quản trị (`--add-admin`) |
| `nap-du-lieu-demo.ps1` | **Chỉ máy DEMO**: nạp dữ liệu chạy thử dự án New Star qua API thật (không ghi thẳng CSDL) – 2 quản trị viên duyệt demo, vai trò `FULL_ACCESS` gán qua quy trình duyệt, pháp nhân, dự án 5 block / 1.742 sản phẩm, bảng giá, cổng bán, khách / lead, giao dịch tới HĐMB đã ký và in HĐMB. Dữ liệu GIẢ LẬP gắn nhãn `[GIẢ LẬP]`; chạy lại an toàn. Có trong gói một lệnh cạnh `cai-dat.ps1`. Hướng dẫn: HUONG-DAN, mục "Nạp dữ liệu demo" |
| `demo\mau-hdmb-can-ho-chung-cu.docx` | Mẫu trộn "Hợp đồng mua bán căn hộ chung cư" (cấu trúc Luật KDBĐS 2023 / NĐ 96/2024, **mẫu tham khảo – cần pháp chế CĐT rà soát**), trường `{{…}}` theo `GET /api/v1/ctr/document-fields` |
| `daily-check.ps1` | Kiểm tra hằng ngày: pool, dịch vụ, `/health/ready`, chứng chỉ, ổ đĩa, backup, job lỗi, diễn tập, Event Log, log JSON |
| `backup\install-backup-jobs.ps1` | Job SQL Agent full / diff / log (CHECKSUM, nén, VERIFYONLY) + tác vụ chép ra ngoài / kho tệp / diễn tập |
| `backup\backup-files.ps1` | 30 phút / lần: `.sha256`, robocopy ra thư mục ngoài máy, sao lưu kho tệp, xoá bản cũ, cảnh báo backup trễ |
| `backup\restore-database.ps1` | Khôi phục chuỗi full → diff → log tới thời điểm (`-StopAtUtc`), `-DryRun`, ghi đè chỉ với xác nhận |
| `backup\restore-drill.ps1` | Diễn tập: khôi phục ra CSDL tạm, CHECKDB, so phiên bản schema / số bảng / số dòng, biên bản, xoá CSDL tạm |
| `tests\` | `run-tests.ps1`: phân tích cú pháp (kể cả BOM cho PowerShell 5.1), PSScriptAnalyzer, Pester |

Mã .NET thêm cho đường Windows (dùng chung, không đổi hành vi khi không cấu hình): `src/Hosts/Shared/OnPremHosting.cs` – `Hosting:SecretsFile`
(tệp JSON bí mật) và `Logging:File:Path` (log JSON ra tệp, xoay vòng theo ngày / dung lượng, giữ N tệp); Worker chạy được như Windows Service
(`Microsoft.Extensions.Hosting.WindowsServices`, ghi Event Log khi khởi động / dừng / lỗi).

## Nơi đặt bí mật

| Ở đâu | Gì | Ai đọc được |
|---|---|---|
| `C:\ProgramData\LandCore\config\api.json` | chuỗi kết nối `landbase_api`, khoá JWT, khoá ký link tài liệu, khoá PII, SMTP / SMS / Zalo / AI | Administrators, SYSTEM, `IIS AppPool\LandCore` |
| `C:\ProgramData\LandCore\config\worker.json` | chuỗi kết nối `landbase_worker`, mật khẩu SMTP | Administrators, SYSTEM, `NT SERVICE\LandCoreWorker` |
| `C:\ProgramData\LandCore\config\migration.secret` | chuỗi kết nối `landbase_migrator` (DPAPI, chỉ tài khoản Windows đã lưu, trên máy này) | người đã lưu |
| applicationHost.config (pool) / registry dịch vụ | **chỉ thiết lập không bí mật** (`Read-LcSettings` từ chối tên giống bí mật) | Users đọc được – vì thế không chứa bí mật |

Không dùng biến môi trường cấp máy (Machine): mọi tiến trình và mọi người dùng đăng nhập đọc được. Không có bí mật nào trong zip, trong git
hay trong `landcore.settings.psd1`.

## Kiểm chứng

| Đã chạy (Linux, pwsh 7.4) | Chưa kiểm chứng được ở đây (cần máy Windows Server 2016 thật) |
|---|---|
| `tests/run-tests.ps1`: cú pháp 14 tệp, PSScriptAnalyzer 0 cảnh báo, Pester 58/58 | IIS, ANCM in-process, URL Rewrite (rewrite vào `wwwroot`, outbound rule với SSE) |
| `build-release.ps1 -AllowDirty` tạo zip 651 tệp, 31 trang trợ giúp, `release.json` | `install-iis.ps1`, `deploy.ps1`, `set-secrets.ps1` (ACL, DPAPI, sc.exe, `NT SERVICE\…`) |
| `web.config` hợp lệ XML (xmllint + Pester), CSP trùng Nginx | Job SQL Agent trên SQL 2014, Task Scheduler, robocopy, khôi phục / diễn tập |
| `dotnet build`, unit test (kể cả 8 test `OnPremHosting`), architecture test | Worker chạy như Windows Service, Event Log, Windows PowerShell 5.1 (CI job `kit-checks` chạy trên windows-2022) |

CI: `.github/workflows/windows-iis-package.yml` – `kit-checks` (Windows PowerShell 5.1 + pwsh 7 trên windows-2022) rồi `package` (ubuntu,
build zip + unit / architecture test, tải lên artifact). Tag `v1.2.3` ⇒ `landcore-1.2.3-<commit>.zip`.
