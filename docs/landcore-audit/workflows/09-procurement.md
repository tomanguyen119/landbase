# Mua sắm: đề nghị mua → đơn mua → nhận hàng → hóa đơn

- **Catalogue trong ứng dụng:** `transaction.purchase-order, module.procurement` (`web/src/platform/processes/catalog`, ADR-119)
- **Vai trò:** P. Mua sắm, Ban QLDA, NCC (cổng)
- **Màn hình:** /app/pur/requests, /app/pur/suppliers, /vendor

```mermaid
flowchart TD
  S((Nhu cầu)) --> A[Đề nghị mua theo mã chi phí<br/>pur.request.create]
  A --> B{Duyệt PURCHASE_REQUEST}
  B --> C[Đơn mua DRAFT<br/>pur.order.create]
  C --> D[Phát hành ISSUED<br/>pur.order.issue]
  D --> V[NCC xác nhận trên cổng /vendor]
  D --> E[Nhận hàng / nghiệm thu<br/>pur.receipt.manage]
  V --> E
  E -->|Từng phần| E
  E --> F[Hóa đơn NCC + đối chiếu 3 chiều<br/>pur.invoice.record/review]
  F --> G[[Đề nghị thanh toán – 08]]
  G --> Z((Đóng đơn))
  A -.->|THIẾU: không kiểm tra ngân sách| BUD[Ngân sách]
```

## Bước bắt buộc / tùy chọn / song song / ngoại lệ

| Bước | Tính chất |
|---|---|
| PR, duyệt, PO, phát hành | Bắt buộc |
| NCC xác nhận cổng | Tùy chọn |
| Nhận từng phần | Tùy chọn |
| Đổi tài khoản ngân hàng NCC | Ngoại lệ, có duyệt (`pur.supplier.bank.request/approve`) |

## Chỗ đứt / giả định

- Ngân sách chỉ được kiểm tra ở đề nghị thanh toán (M).
