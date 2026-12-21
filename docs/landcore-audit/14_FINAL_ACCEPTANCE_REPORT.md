# 14 – Báo cáo nghiệm thu cuối (đợt rà soát 10 chuyên gia)

> Ngày: 21/12/2026. Nhánh: `main` (đã gộp A01–A10 + tích hợp). **Chưa triển khai production** – mọi thay đổi chờ phê duyệt deploy.
> Kết luận ngắn: 12 điều kiện nghiệm thu được đánh giá thẳng thắn dưới đây – **9 Đạt, 3 Đạt một phần**. Không điều kiện nào được ghi Đạt
> mà chưa chạy kiểm thử.

## 1. Đối chiếu 12 điều kiện nghiệm thu

| # | Điều kiện | Đánh giá | Bằng chứng | Phần còn thiếu |
|---|---|---|---|---|
| 1 | Đã rà soát toàn bộ module hiện hữu | **Đạt** | `04` bảng 1 (10 lĩnh vực chuyên môn, mọi phân hệ nghiệp vụ + nền tảng), `01`, `05` (208 bảng, 1 125 khóa ngoại, 194 bảng có RLS; quét SQL) | – |
| 2 | Đã kiểm tra toàn bộ nghiệp vụ lõi | **Đạt một phần** | Đất → dự án → pháp lý → sản phẩm → bán → cọc → HĐ → thu → bàn giao → CSKH, mua sắm, ngân sách, kế toán đều có báo cáo + test (`audit/`, `11`) | Nghiệp vụ lõi **chưa có trong hệ thống** (không phải chưa kiểm tra): hủy giao dịch đã thu tiền, thanh lý / chấm dứt HĐ, lãi phạt thành phải thu, doanh thu khi bàn giao, bảo hành – chờ BQ-96, 260, 261, 279 |
| 3 | Đã xác định các loại hình doanh nghiệp | **Đạt** | `02`: 10 loại hình (chủ đầu tư, phân phối, sàn, cho thuê, KCN / đô thị, tập đoàn …), catalogue `BMC-2026.12.1` trong code (ADR-112) | Danh sách "cần có / nên có" chờ khách xác nhận (BQ-263) |
| 4 | Đã có kiến trúc tùy biến | **Đạt** | `09`: Core / Configurable / Custom Extension; cấu hình loại hình → mô hình → phân hệ → quy trình → vai trò → dashboard; có phiên bản và lịch sử (`core.BusinessConfigChange`); UI `/app/admin/business-model` | Tắt phân hệ chỉ ẩn menu, chưa chặn ghi ở server (BQ-264) |
| 5 | Đã rà soát liên thông dữ liệu | **Đạt** | `06` (ma trận API liên phân hệ), `08` (luồng dữ liệu), catalogue A08 (`nextModules`, `creates`, `updates` từng bước); lỗi liên thông đã sửa: cam kết ngân sách gồm HĐ thầu (A07-L1), gắn phương án đầu tư → dự án (A02-L3), hoạt động → cơ hội (A05-L1) | Mốc thi công → trạng thái thi công căn, bàn giao → bảo hành chưa nối (A07-L6, L7) |
| 6 | Đã xử lý các lỗi logic được xác nhận | **Đạt một phần** | Đã sửa mọi lỗi xác nhận **không** phụ thuộc quyết định pháp lý / kế toán (`04` §2, §4); lỗi phụ thuộc quyết định không tự đặt quy tắc mà ghi BQ (`04` §3) | 5 lỗi mức cao chờ quyết định nghiệp vụ (`04` §3) |
| 7 | Đã có sơ đồ quy trình cho từng module lớn | **Đạt** | 37 quy trình 4 cấp trong code; 14 sơ đồ Mermaid trong `workflows/`; `07` | – |
| 8 | Đã tích hợp sơ đồ nghiệp vụ vào UI | **Đạt** | `/app/processes` (thu phóng, kéo, bấm nút, chi tiết bước, làm nổi bật bước hiện tại / đã xong / chờ / lỗi), nút **Sơ đồ nghiệp vụ** trên mọi màn hình có quy trình, overlay trạng thái thật trên chi tiết giao dịch / HĐ / căn bàn giao (INT-10, INT-11) | Overlay chưa gắn vào trang chi tiết phiếu thu / đề nghị thanh toán (chưa có trang chi tiết riêng) |
| 9 | Đã có tài liệu hướng dẫn theo từng vai trò | **Đạt** | `roles/01 … 09` (điều hành, kinh doanh, sàn / đại lý, pháp lý, kế toán, dự án – thi công, mua sắm, CSKH – bàn giao, quản trị); `docs/user-guide/31-quy-trinh-nghiep-vu.md`; hướng dẫn phân hệ cập nhật | – |
| 10 | Đã có test case và kết quả thực thi | **Đạt** | `11`: ~150 test case theo đúng 9 cột, kết quả chạy thật, ghi cả Fail → Pass và các mục Chưa chạy | 2 mục chưa chạy có lý do (`11` A05-GAP-01, INT-13) |
| 11 | Đã kiểm tra bảo mật và phân quyền | **Đạt một phần** | `10` (248 quyền sinh từ code), test cô lập tenant / pháp nhân / idempotency / tranh chấp (A09), mọi API mới có quyền riêng, quyền Critical có step-up | 6 quyền Critical chưa đòi step-up (BQ-283), RCSI tắt (BQ-282), 115/413 lời gọi audit không gắn pháp nhân (R-10) – cần phê duyệt trước khi đổi |
| 12 | Đã chạy build và regression test thành công | **Đạt** | Mục 2 dưới đây | – |

## 2. Kết quả chạy cuối (trên `main` sau tích hợp)

| Hạng mục | Kết quả |
|---|---|
| `dotnet build` | 0 lỗi |
| Architecture tests | 10 / 10 Pass |
| Unit tests | 689 / 689 Pass |
| Integration – SQL Server 2016+ | 171 Pass, 0 Fail, 22 Skip (21 chỉ dành cho chế độ SQL 2014, 1 gọi AI thật) |
| Integration – chế độ SQL Server 2014 | 190 Pass, 0 Fail, 3 Skip (2 chỉ dành cho RLS gốc, 1 gọi AI thật) |
| Migration + rollback V165–V171 trên CSDL tạm | Pass (sau khi sửa rollback V166 / V171) |
| Model `generate.mjs --check` | Up to date |
| Web `tsc -b` / `vitest` / `vite build` | 0 lỗi / 159 tệp, 1 661 test Pass / build OK |

## 3. Nguyên tắc đã tuân thủ

- Không xóa bảng, cột, route, chức năng đang dùng; API chỉ thêm; mọi thay đổi CSDL có migration + rollback (đã chạy thử).
- Không hard-code nghiệp vụ cho một loại hình: danh mục cổng, giai đoạn, quy trình là cấu hình / dữ liệu có phiên bản.
- Không tự xác nhận sản phẩm đủ điều kiện mở bán: cổng mở bán chỉ mở khi đủ hồ sơ bắt buộc + duyệt; cấp không khai báo không mở (A04).
- Booking, đặt cọc, hợp đồng và doanh thu kế toán vẫn tách biệt; thêm chốt chặn không ghi tiền khách thành doanh thu (A06).
- Không có agent nào sửa cùng tệp khi chưa điều phối: mỗi agent làm trong worktree riêng, người tích hợp gộp và giải xung đột.
- AI không được thêm quyền ghi, phê duyệt, chuyển tiền, ghi sổ.

## 4. Việc cần chủ nghiệp vụ quyết định trước đợt sau

Ưu tiên cao (chặn nghiệp vụ thật): BQ-260 (thanh lý / chấm dứt HĐ, hủy giao dịch đã thu tiền), BQ-261 (lãi phạt), BQ-274 (chặn theo mức được bán
hiệu lực), BQ-258 (chuyển nhượng HĐ), BQ-266 (mô hình cho thuê / phân phối), BQ-283 (step-up cho 6 quyền Critical), BQ-282 (RCSI), BQ-256
(định nghĩa ngân sách còn lại), BQ-273 (kind mặc định), BQ-267 (điều kiện Hoàn thành dự án). Danh sách đầy đủ: BQ-256 … BQ-283.

## 5. Triển khai

Chưa triển khai. Trước khi deploy: sao lưu, chạy migrator (V165–V171), kiểm tra `--check`, kiểm thử chấp nhận theo `11` trên môi trường UAT, phê duyệt
bằng văn bản. Trên SQL Server 2014 rollback CSDL bằng khôi phục bản sao lưu trước deploy.
