# Kênh đại lý và hoa hồng

- **Catalogue trong ứng dụng:** `module.agency` (`web/src/platform/processes/catalog`, ADR-119)
- **Vai trò:** Quản lý kênh, đại lý (cổng), Kế toán
- **Màn hình:** /app/agency, /app/agency-commission, /agency

```mermaid
flowchart TD
  S((Bắt đầu)) --> A[Đối tác + kích hoạt<br/>agy.partner.manage/activate]
  A --> B{HĐ đại lý AGENCY_CONTRACT}
  B --> C[Phân giỏ căn<br/>agy.allocation.manage]
  C --> D[Đại lý bán trên cổng /agency → giao dịch]
  P{Chính sách hoa hồng<br/>AGENCY_COMMISSION_POLICY} --> E
  D --> E[CommissionJob tính hoa hồng]
  E --> F{Bảng kê<br/>AGENCY_COMMISSION_STATEMENT}
  F --> G[Bút toán nháp]
  F --> H[Đánh dấu đã trả – THỦ CÔNG<br/>agy.commission.statement.markpaid]
  H --> Z((Kết thúc))
```

## Bước bắt buộc / tùy chọn / song song / ngoại lệ

| Bước | Tính chất |
|---|---|
| Đối tác, HĐ, phân giỏ | Bắt buộc |
| Chính sách, bảng kê, duyệt | Bắt buộc |
| Chi trả | Bắt buộc – hiện ghi tay |

## Chỗ đứt / giả định

- Chi hoa hồng không qua đề nghị thanh toán (M).
