# CR-UI-011 – Xem trước PDF trong trang và thông tin tệp trong danh sách tài liệu

| Mục | Nội dung |
|---|---|
| Trạng thái | ĐỀ XUẤT – chưa thực hiện, cần phê duyệt (bảo mật + kiến trúc) |
| Người lập | Agent 11 + 15 (UI/UX transformation, wave 2) |
| Liên quan | Platform.Documents (`/doc/documents`, `/doc/files/{token}`), ADR-051, ADR-070, ADR-101 (header bảo mật), CR-UI-004 |

## 1. Hiện trạng đã kiểm tra

- `GET /doc/files/{token}` trả `Results.File(content, contentType, fileName)` ⇒ `Content-Disposition: attachment` (trình duyệt luôn tải xuống),
  kèm `Content-Security-Policy: default-src 'none'; sandbox`; nginx API thêm `X-Frame-Options: DENY`.
- CSP của web: `frame-src 'none'; object-src 'none'; img-src 'self' data: blob:`.
- ⇒ **Ảnh** hiển thị được trong `<img>` từ link ký (cùng origin, `img-src 'self'`) – UI wave 2 đã làm, chỉ khi người dùng bấm "Xem trước".
  **PDF** không nhúng được (`iframe` / `object` / `embed` đều bị chặn) – UI ghi rõ "Chưa xem PDF ngay trong trang được", không giả lập.
- `GET /doc/documents` (danh sách) không trả loại tệp / dung lượng của phiên bản hiện hành ⇒ danh sách hiện biểu tượng theo **nhóm tài liệu**; loại tệp,
  dung lượng, SHA-256 xem trong ngăn chi tiết (API chi tiết đã trả `versions`).

## 2. Đề xuất

1. Tham số `?disposition=inline` cho `/doc/files/{token}`, chỉ chấp nhận khi `ContentType = application/pdf` (và ảnh raster), còn lại luôn `attachment`.
   Giữ `nosniff`, `no-store`, CSP `sandbox` trên phản hồi.
2. Header cho riêng đường dẫn `/api/v1/doc/files/`: `X-Frame-Options: SAMEORIGIN` (thay `DENY`) và `Content-Security-Policy: …; frame-ancestors 'self'`.
3. CSP web: `frame-src 'self'` (chỉ cùng origin). Áp dụng cho nginx (`headers-web.conf.template`) và IIS (`web.config`).
4. (Tùy chọn) `DocumentDto` trong danh sách thêm `CurrentContentType`, `CurrentFileSize`, `CurrentFileName` (JOIN `doc.DocumentVersion` theo `CurrentVersionNo`)
   – thêm trường, không đổi trường cũ.

## 3. Tác động

Platform.Documents (endpoint tải tệp), cấu hình triển khai nginx + IIS, web (iframe xem PDF trong ngăn chi tiết). Không đổi CSDL.
Mỗi lần xem trước vẫn là một lượt tải được ghi nhật ký (`DOWNLOAD`), như hiện nay.

## 4. Rủi ro

- Nới `frame-src` / `X-Frame-Options` mở khả năng clickjacking trong cùng origin – giới hạn đúng đường dẫn `/doc/files/` và giữ `sandbox`.
- PDF có thể chứa JavaScript: trình xem PDF của trình duyệt chạy trong sandbox; không dùng trình xem PDF tự viết.
- Tài liệu `LEGAL_CONFIDENTIAL` / `PII` hiển thị trên màn hình (chụp màn hình) – như tải xuống hiện nay; quyền đọc không đổi.

## 5. Kế hoạch kiểm thử

- Kiểm thử tích hợp: `disposition=inline` với PDF ⇒ `Content-Disposition: inline`; với `.docx` ⇒ vẫn `attachment`; token hết hạn ⇒ 4xx như cũ.
- Kiểm tra header trên nginx và IIS (`curl -sI`), CSP web có `frame-src 'self'`, các trang khác vẫn `X-Frame-Options: DENY`.
- Web: ngăn chi tiết hiển thị PDF trong `iframe sandbox`; ảnh như hiện nay; loại khác chỉ "Tải xuống".
