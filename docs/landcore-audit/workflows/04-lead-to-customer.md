# Marketing → lead → khách hàng → cơ hội

- **Catalogue trong ứng dụng:** `module.marketing, module.crm` (`web/src/platform/processes/catalog`, ADR-119)
- **Vai trò:** Marketing, Kinh doanh
- **Màn hình:** /app/campaigns, /app/leads, /app/customers, /app/crm-duplicates

```mermaid
flowchart TD
  S((Bắt đầu)) --> A[Chiến dịch + chi phí<br/>mkt.campaign.manage, mkt.cost.manage]
  A --> B[Lead từ chiến dịch / nhập tay<br/>crm.lead.create]
  B --> C[Phân công<br/>crm.lead.assign]
  C --> D[Chăm sóc, hoạt động<br/>crm.activity.manage]
  D --> E{Trùng?}
  E -->|Có| F[Xử lý trùng / gộp<br/>crm.duplicate.resolve, crm.customer.merge]
  E -->|Không| G[Chuyển đổi thành khách hàng<br/>crm.lead.convert]
  F --> G
  G --> H[Cơ hội: NEW → … → NEGOTIATION<br/>crm.opportunity.manage]
  H --> I[Sang giao dịch – module.sales]
  I --> Z((Kết thúc))
  D -->|Không quan tâm| L[Lead đóng]
  L --> Z
```

## Bước bắt buộc / tùy chọn / song song / ngoại lệ

| Bước | Tính chất |
|---|---|
| Chiến dịch | Tùy chọn |
| Lead, phân công, chăm sóc | Bắt buộc |
| Đồng ý xử lý dữ liệu | Bắt buộc theo cấu hình (`crm.consent.manage`) |
| Gộp trùng | Ngoại lệ |

## Chỗ đứt / giả định

- Giai đoạn HOLD/DEPOSIT/WON của cơ hội nhập tay, không theo giao dịch (M).
- Chi phí chiến dịch không sang ngân sách / sổ cái (BQ-130).
