# Bàn giao căn

- **Catalogue trong ứng dụng:** `transaction.handover-item, module.handover` (`web/src/platform/processes/catalog`, ADR-119)
- **Vai trò:** Ban bàn giao, kỹ thuật, CSKH
- **Màn hình:** /app/handover-plans, /app/checklist-templates

```mermaid
flowchart TD
  S((HĐ SIGNED, căn HANDOVER_READY)) --> A[Kế hoạch bàn giao<br/>HANDOVER_PLAN duyệt]
  A --> B{Điều kiện: HĐ, thanh toán, pháp lý<br/>hdo.eligibility.prepare/confirm}
  B -->|Không đạt| N[NOT_ELIGIBLE → kiểm tra lại]
  B --> C[Hẹn lịch, thông báo<br/>hdo.appointment.manage]
  C --> D[Kiểm tra hiện trạng theo checklist<br/>hdo.inspection.perform]
  D --> E[Biên bản<br/>hdo.minutes.sign]
  E --> F[Hoàn tất<br/>hdo.handover.complete]
  F -->|Còn tồn tại| G[Khắc phục + xác minh<br/>hdo.defect.manage/verify]
  F --> Z((HANDED_OVER))
  G --> Z
  C & D -->|Hoãn / từ chối / hủy hẹn| X[POSTPONED / REFUSED / APPOINTMENT_CANCELLED] --> C
```

## Bước bắt buộc / tùy chọn / song song / ngoại lệ

| Bước | Tính chất |
|---|---|
| Kế hoạch, điều kiện, hẹn, kiểm tra, biên bản, hoàn tất | Bắt buộc |
| Đăng ký lịch qua cổng | Tùy chọn |
| Khắc phục tồn tại | Ngoại lệ / song song |

## Chỗ đứt / giả định

- Không ghi nhận doanh thu, không bắt đầu bảo hành (H).
- Tồn tại không nối ticket CSKH (L/M).
