# database/

| Thư mục | Nội dung |
|---|---|
| `model/landbase.model.mjs` | Mô hình dữ liệu chuẩn (nguồn sự thật duy nhất, 02-DATA-MODEL) |
| `model/generate.mjs` | Sinh `migrations/V001..V004` + `docs/generated/database-tables.md`. `--check` báo lỗi nếu file sinh ra bị cũ (CI chạy) |
| `migrations/` | V001–V004: **sinh tự động, không sửa tay**. V100+: viết tay (quyền, trigger, dữ liệu tham chiếu, thủ tục) |
| `security/create-logins.sql` | DBA chạy một lần/môi trường bằng biến sqlcmd (không lưu mật khẩu trong repo) |
| `rollback/` | Script đảo ngược cho migration viết tay có rủi ro |
| `seed/` | Dữ liệu tham chiếu **thật** được phê duyệt (không có dữ liệu giả thay nghiệp vụ) |

## Quy tắc
1. Chỉ `LandBase.Migrator` đổi schema, bằng tài khoản migrator. API/Worker dùng tài khoản thuộc `landbase_runtime` (không DDL);
   Worker thêm `landbase_system` (bỏ qua RLS khi đặt `IsSystem`). API không bao giờ tự migrate.
2. Mỗi migration chạy trong một transaction; checksum được lưu ở `dbo.SchemaVersion` – sửa một migration đã áp dụng sẽ bị từ chối.
3. **Baseline V001–V004** được sinh lại cho đến bản phát hành đầu tiên lên môi trường có dữ liệu thật. Sau mốc đó, generator chuyển
   sang chế độ tăng dần (mỗi thay đổi mô hình sinh một migration mới) – không bao giờ sửa V001–V004 trên CSDL đã có dữ liệu.
4. Mọi bảng có `TenantId` phải nằm trong security policy RLS hoặc trong `sec.RlsExemption` kèm lý do (kiểm tra bằng integration test).
5. Thay đổi rủi ro cao trên production (xóa cột, đổi kiểu, chuyển dữ liệu) cần phê duyệt trước và có script rollback.
