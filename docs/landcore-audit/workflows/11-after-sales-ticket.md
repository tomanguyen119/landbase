# Chăm sóc sau bán – ticket

- **Catalogue trong ứng dụng:** `transaction.ticket, module.customer-service` (`web/src/platform/processes/catalog`, ADR-119)
- **Vai trò:** CSKH, khách hàng (cổng)
- **Màn hình:** /app/tickets, /portal/tickets

```mermaid
flowchart TD
  S((Khách / nhân viên)) --> A[Tạo ticket NEW<br/>cs.ticket.create]
  A --> B[Phân công<br/>cs.ticket.manage]
  B --> C[Xử lý IN_PROGRESS]
  C <--> W[Chờ khách WAITING_CUSTOMER]
  C --> D[RESOLVED]
  D -->|Khách xác nhận| Z((CLOSED))
  D -->|Không đồng ý| C
  A & B -->|Hủy| X[CANCELLED]
```

## Bước bắt buộc / tùy chọn / song song / ngoại lệ

| Bước | Tính chất |
|---|---|
| Tiếp nhận, phân công, xử lý, đóng | Bắt buộc |
| Chờ khách | Tùy chọn |
| Hủy | Ngoại lệ |

## Chỗ đứt / giả định

- Ticket loại bảo hành/bàn giao không nối `hdo.Defect` (L/M).
