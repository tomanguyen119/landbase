# Thu tiền khách hàng

- **Catalogue trong ứng dụng:** `transaction.receipt, module.collection` (`web/src/platform/processes/catalog`, ADR-119)
- **Vai trò:** Kế toán thu, Kế toán tổng hợp
- **Màn hình:** /app/receipts, /app/receivables, /app/reminders, /app/late-penalties

```mermaid
flowchart TD
  S((Lịch thanh toán từ cọc / HĐ)) --> A[Job đến hạn: NOT_DUE→DUE<br/>mốc thi công / bàn giao cũng đặt ngày]
  A --> B[Nhắc hạn<br/>col.reminder.send]
  B --> C[Lập phiếu thu<br/>pay.receipt.create]
  C --> D{Xác nhận tiền về<br/>pay.receipt.confirm}
  D --> E[Phân bổ vào đợt<br/>col.receipt.allocate]
  D --> F[Đối chiếu sao kê]
  D --> G[Bút toán nháp → ghi sổ do người]
  E --> H{Đủ?}
  H -->|PAID| Z((Kết thúc))
  A -->|Quá hạn| O[OVERDUE → thông báo phạt<br/>col.penalty.notice.manage/approve]
  O -->|Miễn| W[col.penalty.waive.approve]
  O -.->|ĐỨT: phạt không là khoản phải thu| E
```

## Bước bắt buộc / tùy chọn / song song / ngoại lệ

| Bước | Tính chất |
|---|---|
| Lập + xác nhận phiếu thu | Bắt buộc, hai người |
| Phân bổ | Bắt buộc |
| Đối chiếu sao kê, bút toán | Song song |
| Phạt / miễn phạt | Ngoại lệ, có duyệt |
| Đảo phân bổ | Ngoại lệ (`col.allocation.reverse`) |

## Chỗ đứt / giả định

- Không có API ngân hàng / tài khoản ảo.
- Chiều PAYMENT của căn không cập nhật (H).
