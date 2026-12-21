# Sản phẩm, bảng giá và chính sách bán hàng

- **Catalogue trong ứng dụng:** `module.property, module.pricing` (`web/src/platform/processes/catalog`, ADR-119)
- **Vai trò:** Quản lý sản phẩm, GĐ kinh doanh
- **Màn hình:** /app/properties, /app/inventory, /app/price-lists, /app/sales-policies, /app/payment-plans, /app/promotions

```mermaid
flowchart TD
  S((Bắt đầu)) --> A[Loại sản phẩm + nhập/import căn<br/>prop.property.manage / import]
  A --> B[Lập bảng giá phiên bản<br/>prop.pricelist.manage]
  B --> C{Duyệt PRICE_LIST}
  C -->|APPROVED| D[Job PriceListActivation<br/>NOT_RELEASED→READY_FOR_SALE]
  A --> P[Chính sách, mẫu lịch thanh toán, khuyến mãi, phạt<br/>SALES_POLICY / PAYMENT_PLAN_TEMPLATE / LATE_PENALTY_POLICY]
  P --> PA{Duyệt}
  D --> E[Mở bán READY_FOR_SALE→AVAILABLE<br/>prop.property.release<br/>guard cổng ≥ HOLD + có giá]
  PA --> E
  E --> Z((Sẵn sàng bán))
  E -.-> L[Khóa / mở khóa có lý do]
```

## Bước bắt buộc / tùy chọn / song song / ngoại lệ

| Bước | Tính chất |
|---|---|
| Nhập sản phẩm | Bắt buộc |
| Bảng giá + duyệt | Bắt buộc |
| Chính sách / mẫu lịch / khuyến mãi | Song song, có duyệt; khuyến mãi tùy chọn |
| Khóa căn | Ngoại lệ |

## Chỗ đứt / giả định

- Bảng giá kích hoạt không đổi giá giao dịch đã khóa (đúng nghiệp vụ).
- Mở bán lại căn đã hủy theo chính sách (`prop.property.rerelease`).
