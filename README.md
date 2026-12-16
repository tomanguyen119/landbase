# LandBase – ERP AI-first cho chủ đầu tư bất động sản

Tài liệu: `docs/architecture/` (Phase 1 – phân tích), `docs/design/` (Phase 2 – thiết kế, bắt đầu từ `docs/design/README.md`).

## Trạng thái
| Phase | Nội dung | Trạng thái |
|---|---|---|
| 1 | Deep analysis | Xong |
| 2 | System design (+ CR Property Lifecycle & Handover, doc 10) | Xong, đã duyệt |
| 3 | Foundation – sprint 1: khung solution, truy cập dữ liệu + RLS, migrator, Business Rule Registry, outbox, health | **Đang làm** |

## Cấu trúc mã
```
src/BuildingBlocks/LandBase.SharedKernel      lỗi chuẩn, phân trang, đồng hồ (ngày nghiệp vụ giờ VN), làm tròn tiền
src/Platform/LandBase.Platform.Abstractions   DataContext (tenant/pháp nhân/người dùng), IDbSession, IBusinessRules, IOutbox, IPermissionChecker
src/Platform/LandBase.Platform.Data           DbSession (SESSION_CONTEXT read-only cho RLS), Dapper, MigrationRunner
src/Platform/LandBase.Platform.Rules          tra cứu quy tắc theo phạm vi/hiệu lực, quy trình lập–duyệt (maker–checker), đồng bộ định nghĩa
src/Platform/LandBase.Platform.Integration    OutboxWriter (sự kiện ghi cùng transaction nghiệp vụ)
src/Hosts/LandBase.Api                        API (sprint 1: health; xử lý lỗi chuẩn; không tự migrate)
src/Hosts/LandBase.Migrator                   công cụ duy nhất được đổi schema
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

# 4. API với tài khoản runtime (không DDL)
export Database__ConnectionString="Server=localhost,14333;Database=LandBase_dev;User Id=landbase_api;Password=...;TrustServerCertificate=True"
dotnet run --project src/Hosts/LandBase.Api                 # GET /health/live, /health/ready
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
