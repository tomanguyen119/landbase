# LandBase – ERP AI-first cho chủ đầu tư bất động sản

Tài liệu: `docs/architecture/` (Phase 1 – phân tích), `docs/design/` (Phase 2 – thiết kế, bắt đầu từ `docs/design/README.md`).

## Trạng thái
| Phase | Nội dung | Trạng thái |
|---|---|---|
| 1 | Deep analysis | Xong |
| 2 | System design (+ CR Property Lifecycle & Handover, doc 10) | Xong, đã duyệt |
| 3 | Foundation – sprint 1: khung solution, truy cập dữ liệu + RLS, migrator, Business Rule Registry, outbox, health | Xong |
| 3 | Foundation – sprint 2: đăng nhập/phiên/step-up, phân quyền (RBAC + cổng UserType + pháp nhân ngữ cảnh + SoD), audit, API quản trị tổ chức & Business Rule Registry | Xong |
| 3 | Foundation – sprint 3: workflow phê duyệt dùng chung (ADR-011) – duyệt quy tắc và gán vai trò trọng yếu chạy qua workflow; ủy quyền; thông báo trong ứng dụng | Xong |

## Cấu trúc mã
```
src/BuildingBlocks/LandBase.SharedKernel      lỗi chuẩn, phân trang, đồng hồ (ngày nghiệp vụ giờ VN), làm tròn tiền
src/Platform/LandBase.Platform.Abstractions   DataContext (tenant/pháp nhân/người dùng), IDbSession, IBusinessRules, IOutbox, IPermissionChecker
src/Platform/LandBase.Platform.Data           DbSession (SESSION_CONTEXT read-only cho RLS), Dapper, MigrationRunner
src/Platform/LandBase.Platform.Rules          tra cứu quy tắc theo phạm vi/hiệu lực, quy trình lập–duyệt (maker–checker), đồng bộ định nghĩa
src/Platform/LandBase.Platform.Integration    OutboxWriter (sự kiện ghi cùng transaction nghiệp vụ)
src/Platform/LandBase.Platform.Identity       đăng nhập, JWT 15', refresh token xoay vòng + phát hiện dùng lại, khóa tài khoản, step-up, đổi mật khẩu, người dùng, bootstrap tenant
src/Platform/LandBase.Platform.Authorization  danh mục quyền, kiểm tra quyền (cổng UserType, step-up, HumanOnly), ScopeJson v1, pháp nhân ngữ cảnh, vai trò & phân công,
                                              tra ngược "ai có quyền X trên pháp nhân Y" (tìm người duyệt), workflow ROLE_ASSIGNMENT
src/Platform/LandBase.Platform.Workflow       engine phê duyệt: định nghĩa có phiên bản, bước ANY/ALL, ngưỡng, SLA, ủy quyền, trả lại, rút lại, lịch sử
src/Platform/LandBase.Platform.Notifications  thông báo trong ứng dụng (ghi cùng transaction)
src/Hosts/LandBase.Api                        API /api/v1/auth, /security, /core, /core/rules, /wf, /me/notifications; xử lý lỗi chuẩn; giới hạn tần suất đăng nhập; không tự migrate
src/Hosts/LandBase.Migrator                   công cụ duy nhất được đổi schema; --bootstrap tạo tenant + quản trị đầu tiên; --add-admin thêm quản trị
database/                                     mô hình dữ liệu, generator, migrations (xem database/README.md)
tests/                                        Unit, Architecture, Integration (SQL Server thật)
```

## Chạy local
Yêu cầu: .NET SDK 8 (`global.json`), Node 22 (generator), Docker.

```bash
# 1. CSDL dev (mật khẩu đặt trong deploy/docker/.env – file này bị git-ignore)
docker compose -f deploy/docker/docker-compose.dev.yml --env-file deploy/docker/.env up -d

# 2. Tạo login ứng dụng (mật khẩu tự sinh / lấy từ kho bí mật)
sqlcmd -S localhost,14333 -U sa -C -i database/security/create-logins.sql \
  -v RuntimeLogin=landbase_api RuntimePassword=... SystemLogin=landbase_worker SystemPassword=... \
     MigratorLogin=landbase_migrator MigratorPassword=... DatabaseName=LandBase_dev

# 3. Migrate (chỉ bằng Migrator, tài khoản migrator)
export Database__MigrationConnectionString="Server=localhost,14333;Database=LandBase_dev;User Id=landbase_migrator;Password=...;TrustServerCertificate=True"
export Database__RuntimeUser=landbase_api Database__SystemUser=landbase_worker
dotnet run --project src/Hosts/LandBase.Migrator            # --check: liệt kê migration chưa áp dụng, exit 2 nếu có

# 3b. Tenant đầu tiên + quản trị (một lần; mật khẩu lấy từ kho bí mật, phải đổi khi đăng nhập lần đầu)
Bootstrap__TenantCode=DEMO Bootstrap__TenantName="..." Bootstrap__AdminUserName=admin Bootstrap__AdminEmail=... \
Bootstrap__AdminFullName="..." Bootstrap__AdminPassword=... dotnet run --project src/Hosts/LandBase.Migrator -- --bootstrap
# 3c. Quản trị thứ hai (bắt buộc để duyệt gán vai trò trọng yếu – một người không tự duyệt việc nâng quyền, ADR-011)
Bootstrap__TenantCode=DEMO Bootstrap__AdminUserName=admin2 Bootstrap__AdminEmail=... Bootstrap__AdminFullName="..." \
Bootstrap__AdminPassword=... dotnet run --project src/Hosts/LandBase.Migrator -- --add-admin
# 3d. Sau khi đăng nhập: khai báo chuỗi duyệt (POST /api/v1/wf/definitions) cho ROLE_ASSIGNMENT và từng nhóm BUSINESS_RULE.
#     Hệ thống không tạo sẵn chuỗi duyệt nào; thiếu chuỗi duyệt ⇒ trình duyệt bị chặn với WF_NOT_CONFIGURED.

# 4. API với tài khoản runtime (không DDL) và khóa ký token (base64 ≥ 32 byte, từ kho bí mật)
export Database__ConnectionString="Server=localhost,14333;Database=LandBase_dev;User Id=landbase_api;Password=...;TrustServerCertificate=True"
export Auth__SigningKey="$(openssl rand -base64 32)"
dotnet run --project src/Hosts/LandBase.Api                 # /health/live, /health/ready, POST /api/v1/auth/login …
```

## Kiểm thử
```bash
node database/model/generate.mjs --check      # SQL sinh ra khớp mô hình
dotnet test tests/LandBase.UnitTests
dotnet test tests/LandBase.ArchitectureTests
LANDBASE_TEST_SQL_ADMIN="Server=localhost,14333;User Id=sa;Password=...;TrustServerCertificate=True" \
  dotnet test tests/LandBase.IntegrationTests   # tạo CSDL + login ngẫu nhiên, chạy toàn bộ migration, xóa khi xong
```
Integration test bị **bỏ qua** (không giả lập) khi không có `LANDBASE_TEST_SQL_ADMIN`; CI luôn chạy với SQL Server thật.

## Nguyên tắc không đổi
Không hard-code bí mật · AI không ghi trực tiếp CSDL · không tự giả định quy tắc pháp lý/kế toán/tài chính (quy tắc chưa cấu hình ⇒
`RULE_NOT_CONFIGURED`, không có giá trị mặc định) · không dữ liệu giả thay nghiệp vụ · thay đổi production rủi ro cao phải được duyệt trước.

## Hạn chế đã biết (sẽ làm ở các sprint sau)
- Chưa có MFA/passkey, quên mật khẩu, cổng khách hàng/đại lý (route đã bị chặn theo `UserType`).
- Quyền và pháp nhân được đọc từ CSDL **mỗi request** (thu hồi có hiệu lực ngay) – chưa có cache Redis (05 §3.6).
- Scope Resolver (lọc dữ liệu theo dự án/phân khu/kênh/chủ sở hữu, 05 §3.3–3.5) làm cùng module nghiệp vụ đầu tiên (E1) vì cần neo thực thể;
  hiện ScopeJson đã được kiểm tra hợp lệ khi gán và lưu.
- Người duyệt workflow: chỉ phân công phạm vi `all` hoặc bao trọn pháp nhân được tính (thận trọng) cho đến khi có Scope Resolver; chưa có
  loại người duyệt theo phòng ban/quản lý dự án; chưa có nhắc hạn/leo thang SLA tự động (cần job nền – Hangfire) và `wf.instance.admin`
  (chuyển người duyệt cho phiên bị kẹt).
- Thông báo mới ở mức trong ứng dụng (đọc qua API); chưa đẩy thời gian thực (SignalR), e-mail, SMS/Zalo.
- Idempotency-Key, ETag/RowVersion, OpenTelemetry, giới hạn tần suất phân tán – chưa làm.
