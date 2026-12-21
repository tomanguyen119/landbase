# Kế toán: bút toán nháp → ghi sổ → khóa kỳ

- **Catalogue trong ứng dụng:** `module.accounting` (`web/src/platform/processes/catalog`, ADR-119)
- **Vai trò:** Kế toán tổng hợp, Kế toán trưởng
- **Màn hình:** /app/gl/entries, /app/gl/auto-posting, /app/gl/trial-balance, /app/gl/accounts

```mermaid
flowchart TD
  S((Chứng từ nguồn: phiếu thu, phiếu chi, hóa đơn NCC, hoa hồng, khấu hao)) --> A[Quy tắc hạch toán<br/>gl.postingrule.manage]
  A --> B[Tạo bút toán NHÁP<br/>gl.journal.create]
  B --> C{Ghi sổ – người khác người lập<br/>gl.journal.post}
  C --> D[Cân đối thử]
  D --> E[Khóa kỳ<br/>gl.period.lock]
  E --> Z((Kết thúc))
```

## Bước bắt buộc / tùy chọn / song song / ngoại lệ

| Bước | Tính chất |
|---|---|
| Nháp, ghi sổ | Bắt buộc, hai người – AI không ghi sổ |
| Khóa kỳ | Bắt buộc cuối kỳ |

## Chỗ đứt / giả định

- Không có nguồn hạch toán cho bàn giao (doanh thu) và chi phí marketing (H/M) – thời điểm ghi nhận doanh thu là câu hỏi nghiệp vụ, không tự đặt.
