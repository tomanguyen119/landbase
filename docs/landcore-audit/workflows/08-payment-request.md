# Đề nghị thanh toán và hoàn tiền

- **Catalogue trong ứng dụng:** `transaction.payment-request, module.finance` (`web/src/platform/processes/catalog`, ADR-119)
- **Vai trò:** Kế toán công nợ, người duyệt chi, thủ quỹ
- **Màn hình:** /app/fin/payment-requests, /app/fin/refunds, /app/fin/cash, /app/fin/payables

```mermaid
flowchart TD
  S((Hóa đơn NCC / nhu cầu chi / yêu cầu hoàn tiền)) --> A[Lập đề nghị<br/>fin.payment.request / fin.refund.request]
  A --> B{Kiểm tra ngân sách<br/>IBudgetLookup – WARN / BLOCK}
  B -->|BLOCK| A
  B --> C{Duyệt PAYMENT_REQUEST / CUSTOMER_REFUND}
  C -->|Trả lại| A
  C --> D[Phiếu chi / ủy nhiệm chi<br/>fin.payment.execute]
  D --> E[Bút toán nháp → ghi sổ]
  D -.->|Sai| R[Đảo phiếu chi] --> D
  E --> Z((Kết thúc))
```

## Bước bắt buộc / tùy chọn / song song / ngoại lệ

| Bước | Tính chất |
|---|---|
| Lập, kiểm tra ngân sách, duyệt, chi | Bắt buộc |
| Đảo phiếu chi | Ngoại lệ |

## Chỗ đứt / giả định

- Hoàn tiền không gắn hủy giao dịch / thanh lý HĐ (H).
- Hoa hồng đại lý không chi qua đây (M).
