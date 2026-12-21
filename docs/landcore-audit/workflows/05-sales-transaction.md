# Giao dịch bán một căn

- **Catalogue trong ứng dụng:** `transaction.sales-transaction, module.sales` (`web/src/platform/processes/catalog`, ADR-119)
- **Vai trò:** Kinh doanh, Sale Admin, Kế toán thu
- **Màn hình:** /app/holds, /app/transactions

```mermaid
flowchart TD
  S((Bắt đầu)) --> A[Giữ chỗ HOLD<br/>sal.transaction.hold]
  A -->|Hết hạn / trả| X1[EXPIRED / RELEASED]
  A --> B[Báo giá → khách chấp nhận<br/>sal.quotation.create/accept<br/>chiết khấu vượt ngưỡng: QUOTATION_DISCOUNT]
  B --> C[Phiếu cọc BOOKED<br/>sal.deposit.create]
  C --> D[Thu đủ cọc → DEPOSITED<br/>Collection]
  C -->|Hủy TRANSACTION_CANCEL<br/>chỉ khi chưa thu tiền| X2[CANCELLED]
  A & C -->|UNIT_SWAP| X3[SWAPPED_OUT + giao dịch mới]
  D --> E[[Hợp đồng – 06-sales-contract]]
  E --> F[[Thu tiền theo tiến độ – 07-collection]]
  F --> G[[Bàn giao – 10-handover]]
  G --> H[CERTIFIED – CHƯA CÓ]
  H --> I[COMPLETED – CHƯA CÓ]
  F -.->|Vi phạm| X4[TERMINATED – CHƯA CÓ]
  I --> Z((Kết thúc))
```

## Bước bắt buộc / tùy chọn / song song / ngoại lệ

| Bước | Tính chất |
|---|---|
| Giữ chỗ | Tùy chọn (có thể cọc ngay sau báo giá) |
| Báo giá | Bắt buộc |
| Cọc | Bắt buộc |
| Hủy / đổi căn | Ngoại lệ, có duyệt |
| GCN / hoàn tất | Bắt buộc theo thực tế – chưa có trong hệ thống |

## Chỗ đứt / giả định

- Hủy bị chặn khi đã thu tiền; hoàn cọc không gắn hủy (H).
- Không job hạn nộp cọc / hạn ký HĐ (M).
- CERTIFIED / COMPLETED / TERMINATED không ai ghi (H).
