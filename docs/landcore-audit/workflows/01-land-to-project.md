# Quỹ đất → phương án đầu tư → dự án

- **Catalogue trong ứng dụng:** `module.land, module.investment, module.project` (`web/src/platform/processes/catalog`, ADR-119)
- **Vai trò:** P. Phát triển quỹ đất, Hội đồng đầu tư, Ban QLDA
- **Màn hình:** /app/land/parcels, /app/ivm/cases, /app/projects

```mermaid
flowchart TD
  S((Bắt đầu)) --> A[Ghi nhận thửa đất<br/>land.parcel.manage]
  A --> B{Xác minh pháp lý thửa<br/>land.parcel.verify – người khác người nhập}
  B -->|VERIFIED| C[Lập phương án đầu tư<br/>ivm.case.manage, gắn thửa ivm.CaseParcel]
  B -->|DISPUTED| X[Theo dõi tranh chấp – dừng]
  C --> D{Duyệt INVESTMENT_CASE<br/>ivm.case.approve}
  D -->|Trả lại| C
  D -->|APPROVED| E[Tạo dự án – THỦ CÔNG<br/>prj.project.create]
  E --> F[Gán thửa vào dự án – THỦ CÔNG<br/>land.Parcel.ProjectId]
  F --> G[Cấu trúc: giai đoạn, phân khu, thành viên<br/>prj.structure.manage, prj.member.manage]
  G --> H[Lập ngân sách ban đầu – THỦ CÔNG]
  H --> Z((Kết thúc))
  X --> Z
```

## Bước bắt buộc / tùy chọn / song song / ngoại lệ

| Bước | Tính chất |
|---|---|
| Ghi nhận thửa | Bắt buộc |
| Xác minh pháp lý thửa | Bắt buộc (người khác người nhập) |
| Phương án đầu tư | Bắt buộc với chủ đầu tư; tùy chọn với môi giới |
| Duyệt phương án | Bắt buộc |
| Tạo dự án / gán thửa / ngân sách | Bắt buộc – hiện làm tay, không tự sinh |
| Tranh chấp | Ngoại lệ |

## Chỗ đứt / giả định

- Phương án APPROVED không tạo dự án / ngân sách (M).
- Số liệu IRR/tổng mức đầu tư do người lập nhập (BQ-151).
- Không có bước "nhận chuyển nhượng / giao đất / thuê đất" – chỉ là trường pháp lý (giả định: ngoài phạm vi phần mềm).
