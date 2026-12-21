# Ngân sách dự án và tiến độ thi công

- **Catalogue trong ứng dụng:** `module.budget, module.construction` (`web/src/platform/processes/catalog`, ADR-119)
- **Vai trò:** Ban QLDA, Kế toán quản trị
- **Màn hình:** /app/bud/budgets, /app/ops/milestones, /app/fin/plan-actual

```mermaid
flowchart TD
  S((Dự án)) --> A[Ngân sách theo mã chi phí<br/>bud.budget.manage]
  A --> B{Duyệt BUDGET}
  B -->|APPROVED| C[Cam kết từ PO đọc vào ngân sách]
  B -->|Phiên bản mới| A
  S --> M[Mốc tiến độ PLANNED<br/>ops.milestone.manage]
  M --> R[Báo cáo REPORTED<br/>ops.milestone.report]
  R --> K{Xác nhận CONFIRMED<br/>ops.milestone.confirm}
  K --> L[Đặt ngày đến hạn đợt thu theo tiến độ]
  K -.->|ĐỨT| P[CONSTRUCTION của căn / trạng thái dự án]
  C --> Z((Theo dõi kế hoạch – thực hiện))
  L --> Z
```

## Bước bắt buộc / tùy chọn / song song / ngoại lệ

| Bước | Tính chất |
|---|---|
| Ngân sách + duyệt | Bắt buộc với chủ đầu tư |
| Mốc + xác nhận | Bắt buộc khi có đợt thu theo tiến độ |
| Điều chỉnh ngân sách | Ngoại lệ – phiên bản mới SUPERSEDED bản cũ |

## Chỗ đứt / giả định

- Báo cáo ngân sách không gồm chi thực tế, marketing, hoa hồng (M).
- Không thu hồi mốc đã xác nhận (L).
