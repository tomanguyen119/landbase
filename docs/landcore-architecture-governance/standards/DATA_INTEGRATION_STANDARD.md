# CHUẨN LIÊN THÔNG DỮ LIỆU

> Phiên bản 1.0 · 21/12/2026 · Agent 11 · **Approved**. Bổ sung cho `docs/landcore-audit/06_API_INTEGRATION_MAP.md`, `08_DATA_FLOW_DIAGRAMS.md`.

## 1. Nguyên tắc

1. **Một dữ liệu gốc – một chủ sở hữu**: chỉ phân hệ chủ sở hữu ghi; phân hệ khác đọc qua hợp đồng (`*.Contracts`) hoặc nhận sự kiện outbox.
   Bảng chủ sở hữu: `decisions/DATA_OWNERSHIP_DECISIONS.md` §1.
2. **Không ghi chéo bảng**: phân hệ A không UPDATE bảng của B (architecture test cấm tham chiếu chéo). Thay đổi do A gây ra trên đối tượng của B đi qua
   interface của B, B kiểm guard của mình.
3. **Đồng bộ trong một giao dịch CSDL khi là bất biến tồn kho / tiền** (ví dụ cọc PAID → giao dịch DEPOSITED → căn DEPOSITED: một transaction).
   Thông báo, báo cáo, AI: bất đồng bộ qua outbox, idempotent.
4. **Tham chiếu chứng từ nguồn**: mọi dòng sinh ra từ chứng từ khác lưu `SourceType` + `SourceId` (truy vết hai chiều).
5. **Ảnh chụp tại thời điểm phát sinh**: giá, chính sách, thông tin khách in trên HĐ được chụp; sửa hồ sơ khách sau không đổi HĐ đã ký.
6. **Số liệu báo cáo tách lớp**: hợp đồng (giá trị ký), tiền thu (thực thu), doanh thu (kế toán), ngân sách / cam kết / thực chi – không cộng lẫn
   (API tình hình tài chính dự án, ADR-117).
7. **Sự kiện là sự thật đã xảy ra** (quá khứ): `TransactionStatusChanged`, `DepositPaid`, `ContractSigned`… không mang lệnh.

## 2. Xử lý ngoại lệ liên thông

| Tình huống | Quy tắc |
|---|---|
| Phân hệ nhận đang tắt (LD-031) | Sự kiện vẫn được xử lý cho tính toàn vẹn (ví dụ trạng thái căn); chỉ UI / tạo mới bị ẩn / chặn |
| Hai người cùng thao tác | CSDL chặn, người thua nhận 409 / 422 có mã (ADR-120) |
| Chứng từ nguồn bị đảo | Phân hệ nhận đảo theo (bút toán đảo, phân bổ đảo), không xóa |
| Cấu hình thiếu | Fail-closed với tiền / pháp lý, báo `*_NOT_CONFIGURED` |
| Dữ liệu tham chiếu tenant khác | RLS chặn; FK + tra cứu dưới RLS trước khi ghi |
