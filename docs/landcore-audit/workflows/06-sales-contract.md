# Hợp đồng mua bán

- **Catalogue trong ứng dụng:** `transaction.contract, module.contract` (`web/src/platform/processes/catalog`, ADR-119)
- **Vai trò:** Sale Admin, Pháp chế, người có thẩm quyền ký
- **Màn hình:** /app/contracts, /app/contract-templates, /app/signing-authorities

```mermaid
flowchart TD
  S((Giao dịch DEPOSITED, cổng = CONTRACT)) --> A[Soạn HĐ từ mẫu đã duyệt<br/>ctr.contract.create]
  A --> B[10 kiểm tra tự động<br/>ctr.contract.check]
  B --> C{Rà soát pháp chế<br/>ctr.contract.legalreview}
  C -->|Sửa| A
  C --> D{Duyệt SALE_CONTRACT<br/>ctr.contract.approve}
  D -->|Trả lại| A
  D --> E[Ghi nhận bản đã ký<br/>ctr.contract.sign.record]
  E --> F{Xác minh bản ký – người khác<br/>ctr.contract.sign.verify}
  F --> G[SIGNED → giao dịch CONTRACT_SIGNED<br/>lịch HĐ thay lịch cọc]
  G -.->|Phụ lục| PM[Đổi phương thức thanh toán<br/>PAYMENT_METHOD_CHANGE]
  G -.->|CHƯA CÓ| L[Thanh lý / chấm dứt]
  A -->|Hủy| X[CANCELLED]
  G --> Z((Kết thúc))
```

## Bước bắt buộc / tùy chọn / song song / ngoại lệ

| Bước | Tính chất |
|---|---|
| Soạn, kiểm tra, pháp chế, duyệt | Bắt buộc |
| Ghi nhận + xác minh ký | Bắt buộc, hai người |
| Đổi phương thức | Tùy chọn, có duyệt |
| Thanh lý / chấm dứt | Ngoại lệ – chưa có |

## Chỗ đứt / giả định

- Không ký điện tử: CHECKING, SENT_FOR_SIGNING không dùng.
- LIQUIDATED / TERMINATED không có lệnh (H).
