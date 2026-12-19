# Nền tảng bảo mật & danh mục kiểm thử xâm nhập (ADR-101)

Tài liệu cho nhóm vận hành và đơn vị kiểm thử xâm nhập (pentest). Phạm vi: bản triển khai `deploy/docker-compose.prod.yml`.

## 1. Quét phụ thuộc và image trên CI (`.github/workflows/ci.yml`)

| Job | Nội dung | Khi nào chặn |
|---|---|---|
| `dependency-scan` | `dotnet list LandBase.sln package --vulnerable --include-transitive --format json` và `npm audit --audit-level=high --json` (thư mục `web/`), lọc qua `deploy/ci/vuln_gate.py` | Chỉ **critical**. High được in ra log và tóm tắt job để xử lý trong 30 ngày. |
| `image-scan` (tuỳ chọn) | Build 4 image, Trivy quét HIGH/CRITICAL (báo cáo), rồi quét lại CRITICAL có bản vá (`--ignore-unfixed`) | Critical có bản vá. Chạy khi bấm *Run workflow* hoặc khi biến repo `TRIVY_SCAN=true`. |

Xử lý phát hiện:
1. Critical / high trong gói trực tiếp: nâng phiên bản gói, chạy lại test.
2. Trong gói bắc cầu: ghim phiên bản an toàn trong csproj dự án gần nhất (đã làm: `Newtonsoft.Json 13.0.3` trong `LandBase.Platform.Jobs` vá
   GHSA-5crp-9r3c-p9vr do Hangfire kéo theo 11.0.1), kèm chú thích lý do.
3. Trong image gốc: build lại với `--pull` (RUNBOOK §3.2). `Dockerfile.web` chạy `apk upgrade` khi build.
4. Không vá được ngay: ghi nhận rủi ro (gói, CVE, lý do không ảnh hưởng / biện pháp giảm thiểu, hạn xem lại) trong issue có nhãn `security`.

Hiện trạng tại thời điểm ADR-101: không có critical. Còn high trong **dự án test** (`System.Net.Http 4.3.0`, `System.Text.RegularExpressions 4.3.0`
kéo theo bởi thư viện test, không đi vào image). npm: 0. Trivy: image api / worker mỗi image 1 high ở gói Ubuntu chưa có bản vá, không critical.

## 2. Cấu hình bảo mật triển khai (tóm tắt)

- Container chạy non-root (uid 1654 cho .NET, 101 cho Nginx), root filesystem chỉ đọc, `cap_drop: ALL`, `no-new-privileges`; image .NET
  chiseled (không shell, không trình quản lý gói).
- Chỉ Nginx mở cổng ra ngoài. API nằm ở mạng `frontend` (chỉ Nginx) + `backend`; SQL, ClamAV, kho S3, Prometheus chỉ ở `backend`; Grafana chỉ
  `127.0.0.1`. `/health/ready`, `/metrics`, `/hangfire`, `/swagger` trả 404 từ ngoài.
- TLS 1.2/1.3 (bộ mã Mozilla intermediate), HSTS, CSP không `unsafe-inline` / `unsafe-eval`, `X-Frame-Options: DENY`, `nosniff`,
  `Referrer-Policy`, `Permissions-Policy`, COOP.
- Giới hạn tần suất hai lớp: Nginx (đăng nhập 30/phút/IP, link chia sẻ 60/phút, API 50/giây) và ứng dụng (ASP.NET rate limiter).
- Bí mật chỉ qua biến môi trường từ `deploy/.env` / `deploy/api.keys.env` (quyền 600, đã gitignore); không có giá trị mặc định cho khoá trong mã;
  thiếu khoá bắt buộc thì compose / ứng dụng dừng với thông báo rõ.
- Login CSDL tách quyền: runtime (không DDL, RLS theo tenant), worker (bỏ qua RLS chỉ khi `IsSystem`), migrator (db_owner, chỉ chạy lúc nâng
  cấp), backup (không đọc dữ liệu nghiệp vụ). Readiness trả `misconfigured` nếu login runtime thừa quyền.

## 3. Danh mục OWASP ASVS 4.0.3 mức L2 → mã nguồn

Cột "Kiểm tra" là gợi ý cho pentest. Trạng thái: **Có** = đã cài đặt và có test; **Một phần** = có nhưng còn khoảng trống; **Vận hành** = phụ thuộc
cấu hình triển khai / quy trình.

| ASVS | Yêu cầu | Cài đặt trong mã | Trạng thái | Kiểm tra |
|---|---|---|---|---|
| V1.4, V4.1 | Kiểm soát truy cập ở phía máy chủ, mặc định từ chối | `src/Platform/LandBase.Platform.Authorization/PermissionChecker.cs`, quyền khai báo trong từng `*Module.cs`; dịch vụ nghiệp vụ kiểm quyền qua `IPermissionChecker` trước khi đọc / ghi | Có | Gọi API với token thiếu quyền → 403; IDOR đổi id bản ghi |
| V4.1.3, V4.2.1 | Cách ly tenant / phạm vi dữ liệu | Row-Level Security SQL (`database/migrations`, `SESSION_CONTEXT` đặt ở `src/Platform/LandBase.Platform.Data/DbSession.cs`), phạm vi pháp nhân / dự án `ScopeDocument.cs` | Có | Token tenant A đọc id của tenant B → 404 |
| V4.3, V1.4.5 | Phân tách nhiệm vụ (SoD), duyệt hai người cho vai trò trọng yếu | `RoleAssignmentWorkflow.cs`, quyền `HumanOnly`, người lập ≠ người duyệt trong các workflow | Có | Tự duyệt yêu cầu của chính mình → bị từ chối |
| V2.1 | Mật khẩu: độ dài tối thiểu, không giới hạn ký tự, kiểm tra mật khẩu yếu | `src/Platform/LandBase.Platform.Identity/Passwords.cs` (`MinPasswordLength`, mặc định 12) | Có | Đặt mật khẩu ngắn / phổ biến |
| V2.2.1 | Chống dò mật khẩu | Khoá tài khoản `MaxFailedLogins`=5 / `LockoutMinutes`=15 (`AuthOptions.cs`), rate limit `auth` theo IP (`Program.cs`) + Nginx `lc_auth` | Có | 50 lần sai liên tiếp → 429 / khoá |
| V2.4 | Lưu mật khẩu bằng hàm băm có salt, chậm | ASP.NET `PasswordHasher` (PBKDF2-HMAC-SHA512) – `Passwords.cs` | Có | — |
| V2.7, V2.8 | Xác thực hai yếu tố, xác thực lại cho thao tác nhạy cảm | TOTP `Totp.cs`; quyền `RequiresStepUp` (ví dụ duyệt khấu hao, CRM, đại lý) | Có | Thao tác step-up với token không có xác thực lại gần đây → từ chối |
| V3.2–V3.5 | Quản lý phiên, token | Access JWT 15 phút ký HMAC, kiểm tra lifetime / issuer / audience (`Tokens.cs`); refresh token xoay vòng lưu băm trong CSDL, cookie `HttpOnly; Secure; SameSite=Strict` (`Endpoints.cs`); `SecurityStamp` thu hồi khi đổi mật khẩu / khoá tài khoản | Có | Dùng lại refresh token cũ; token sau khi khoá tài khoản |
| V3.4 | Thuộc tính cookie | Như trên; HSTS ở Nginx | Có | Kiểm tra header Set-Cookie |
| V4.2.2 | Chống CSRF | API chỉ nhận Bearer token trong header; cookie refresh `SameSite=Strict` và chỉ ở đường dẫn refresh | Có | Gửi form từ origin khác |
| V5.1–V5.3 | Kiểm tra đầu vào, chống injection | Dapper truy vấn tham số hoá (`RepositoryBase.cs`); kiểm tra ArchitectureTests; công thức chạy trong bộ đánh giá giới hạn (`LandBase.Platform.Formulas`) | Có | SQLi trên bộ lọc / sắp xếp; công thức độc hại |
| V5.3.3 | Chống XSS | React tự escape; CSP `script-src 'self'`; bản build không có inline script / `eval` (đã kiểm) | Có | Chèn HTML vào tên khách hàng, ghi chú |
| V6.2, V6.4 | Mật mã dữ liệu nghỉ, quản lý khoá | Dữ liệu cá nhân AES-256-GCM có id khoá (`src/Platform/LandBase.Platform.Data/PiiProtector.cs`), băm tra cứu HMAC; khoá từ biến môi trường, xoay vòng theo RUNBOOK §9.2 | Một phần | Thiếu công cụ mã hoá lại dữ liệu cũ khi xoay khoá |
| V7.1 | Không ghi dữ liệu nhạy cảm vào log | Log có cấu trúc, chỉ id; lỗi readiness chỉ ghi tên kiểu lỗi; Nginx không ghi query string, che token chia sẻ | Một phần | Xem mục 4 (SqlException) |
| V7.1.3, V7.2 | Ghi nhận sự kiện bảo mật, audit | `AuditWriter.cs` (đăng nhập, đổi quyền, thao tác nghiệp vụ, có CorrelationId) | Có | Đối chiếu traceId ↔ audit |
| V7.4 | Thông báo lỗi chung chung | `ErrorHandling.cs`: envelope `{code,message,traceId}`, không stack trace | Có | Gây lỗi 500, kiểm tra nội dung |
| V8.1, V8.3 | Bảo vệ dữ liệu, không lưu cache nhạy cảm | `Cache-Control: no-store` cho phản hồi chứa token (`Endpoints.cs`); tài liệu tải qua link ký thời hạn 5 phút (`DownloadTokens.cs`, `DocumentOptions.DownloadUrlMinutes`) | Có | Link tải hết hạn / sửa chữ ký |
| V9.1 | TLS cho mọi kết nối ngoài | Nginx TLS 1.2/1.3, HTTP→HTTPS 301, HSTS | Vận hành | `testssl.sh <tên miền>` |
| V9.2 | TLS nội bộ | Mạng Docker riêng; SQL trên máy khác cần `Encrypt=True` | Vận hành | Chuỗi kết nối production |
| V10.3 | Toàn vẹn bản phát hành | Image build từ tag git, khoá phiên bản gói (lock file npm, phiên bản NuGet cố định) | Một phần | Chưa ký image (cosign) |
| V11.1 | Logic nghiệp vụ: chống lặp, tuần tự | Idempotency-Key bắt buộc cho POST (`IdempotencyMiddleware.cs`, `Idempotency__Enforce=true`), khoá lạc quan rowversion (bắt buộc gửi kèm khi sửa) | Có | Gửi lặp cùng khoá / khác nội dung |
| V11.1.4 | Chống tự động hoá lạm dụng | Rate limit ứng dụng + Nginx; khoá API đối tác được giới hạn theo tiền tố khoá (`ApiKeys.cs`) | Có | Vượt giới hạn → 429 |
| V12.1, V12.2 | Tải tệp: giới hạn kích thước, kiểu tệp | `client_max_body_size` Nginx = giới hạn ứng dụng; `FileTypePolicy.cs` kiểm tra đuôi + chữ ký nội dung (magic bytes) | Có | Tệp đổi đuôi; tệp 60 MB → 413 |
| V12.4 | Quét mã độc, lưu ngoài web root | ClamAV `MalwareScanner.cs`, `DocumentService.cs` (fail-closed: máy quét lỗi thì từ chối tải lên; không cấu hình máy quét thì ghi `NOT_SCANNED`, không bao giờ báo sạch); lưu volume / S3 tên ngẫu nhiên, không phục vụ trực tiếp | Có | Tệp EICAR → bị chặn |
| V12.6 | SSRF | Ứng dụng không tải URL do người dùng nhập; webhook / tích hợp chỉ tới host cấu hình | Có | — |
| V13.1–V13.2 | Bảo vệ API | Xác thực JWT hoặc khoá API (băm, thu hồi được – ADR-069); link chia sẻ ẩn danh qua `/api/v1/public` có rate limit riêng (ADR-070) | Có | Liệt kê token chia sẻ |
| V14.2 | Phụ thuộc có lỗ hổng | Job `dependency-scan`, `image-scan` (mục 1) | Có | — |
| V14.3 | Không lộ thông tin máy chủ | `server_tokens off`, ẩn `X-Powered-By`/`Server` từ upstream; Swagger / Hangfire không công khai | Có | Header phản hồi |
| V14.4 | Header bảo mật | `deploy/nginx/templates/snippets/headers-*.conf.template` | Có | securityheaders.com / curl -I |
| V14.5 | Kiểm tra Host / proxy tin cậy | `ForwardedHeaders` chỉ tin mạng `frontend` (`ForwardLimit=1`); `X-Request-Id` chỉ nhận dạng an toàn | Có | Giả `X-Forwarded-For` từ ngoài → không đổi IP ghi nhận |

## 4. Rủi ro đã biết / việc tiếp theo

1. **Thông điệp SqlException chưa xử lý** có thể chứa giá trị khoá (ví dụ vi phạm unique key in ra giá trị trùng) và được ghi vào log ở mức
   Error. Không trả về người dùng (envelope chung), nhưng log có thể chứa dữ liệu cá nhân. Đề xuất: lọc thông điệp lỗi SQL 2601/2627 trước khi
   ghi log; giới hạn quyền đọc log.
2. Chưa có công cụ **mã hoá lại dữ liệu cá nhân** khi xoay khoá PII; `PII_HASH_KEY` không xoay được.
3. Một API instance: bộ đếm rate limit và SSE ở trong bộ nhớ; mở rộng ngang cần backplane.
4. Chưa ký image (cosign) / SBOM; chưa có WAF. Đề xuất cân nhắc khi chọn nơi lưu trữ (Cloudflare / WAF của nhà cung cấp).
5. Thử nghiệm xâm nhập độc lập trước khi đưa vào sử dụng chính thức, và sau mỗi thay đổi lớn về xác thực / phân quyền.

## 5. Gợi ý quy trình pentest

- Môi trường: bản sao production (cùng image, cấu hình), dữ liệu giả; không pentest trên production khi chưa có văn bản đồng ý.
- Tài khoản cung cấp: 2 tenant, mỗi tenant có quản trị viên, người dùng thường ở 2 pháp nhân khác nhau, một khoá API đối tác, một link chia sẻ.
- Công cụ gợi ý: OWASP ZAP / Burp (xác thực Bearer), `testssl.sh`, Trivy, `nuclei`.
- Kết quả: lỗi theo mức CVSS; critical / high sửa trước khi đưa vào sử dụng; ghi lại trong issue nhãn `security`.
