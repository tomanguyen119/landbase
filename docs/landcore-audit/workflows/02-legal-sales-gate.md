# Pháp lý dự án → cổng mở bán

- **Catalogue trong ứng dụng:** `module.legal, transaction.legal-document` (`web/src/platform/processes/catalog`, ADR-119)
- **Vai trò:** P. Pháp chế, GĐ dự án
- **Màn hình:** /app/legal-documents, /app/sales-gate

```mermaid
flowchart TD
  S((Bắt đầu)) --> A[Nhập văn bản pháp lý<br/>lgl.document.manage]
  A --> B{Đối chiếu bản gốc<br/>lgl.document.verify}
  B -->|VERIFIED| C[Chuẩn bị hồ sơ cổng phân khu<br/>lgl.salesgate.prepare]
  C --> D[Xác nhận đủ điều kiện<br/>lgl.salesgate.confirm]
  D --> E[Trình SALES_GATE<br/>lgl.salesgate.submit]
  E --> F{Duyệt<br/>lgl.salesgate.approve}
  F -->|Trả lại| C
  F -->|APPROVED| G[Ghi prj.Subdivision.SalesGateLevel<br/>ISubdivisionSalesGateWriter]
  G --> Z((Kết thúc))
  B -.->|Thay thế / thu hồi| R[SUPERSEDED / REVOKED]
  R -.->|ĐỨT: không tự hạ cổng| G
```

## Bước bắt buộc / tùy chọn / song song / ngoại lệ

| Bước | Tính chất |
|---|---|
| Nhập + xác minh văn bản | Bắt buộc, hai người |
| Hồ sơ cổng mở bán | Bắt buộc trước giữ chỗ / cọc / HĐ |
| Duyệt SALES_GATE | Bắt buộc |
| Thu hồi / thay thế | Ngoại lệ |

## Chỗ đứt / giả định

- EXPIRED chỉ tính khi đọc; không job cảnh báo; không hạ cổng (M).
- Chiều LEGAL của căn không cập nhật (H).
- Danh mục văn bản bắt buộc theo loại dự án là cấu hình (`lgl.doctype.manage`) – không tự đặt quy định pháp luật.
