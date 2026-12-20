# CR-UI-004 – Tìm kiếm toàn văn tài liệu và OCR

| Mục | Nội dung |
|---|---|
| Trạng thái | ĐỀ XUẤT – chưa thực hiện, cần phê duyệt |
| Liên quan | Platform.Documents (`doc.Document`, `doc.DocumentVersion`), ADR-070 (link chia sẻ), chính sách dữ liệu AI |

## 1. Hiện trạng đã kiểm tra

- `doc.Document`: tiêu đề, nhóm (`LEGAL, CONTRACT, IDENTITY, PROPERTY, HANDOVER, TEMPLATE, FINANCE, EVIDENCE, OTHER`), mức bảo mật (`INTERNAL, PII, LEGAL_CONFIDENTIAL`), mô tả.
- `doc.DocumentVersion`: tên tệp, loại, kích thước, `StorageKey` (tệp lưu ngoài CSDL), SHA-256, `ScanStatus (NOT_SCANNED, CLEAN)` – trạng thái quét mã độc, **không** phải OCR.
- Tìm kiếm: `DocumentService.ListAsync` chỉ `Title LIKE @Search` + lọc nhóm, phân trang `OFFSET/FETCH`, lọc mức bảo mật người dùng được đọc.
- Không có trích xuất văn bản, không OCR, không full-text index (`grep -i "ocr|fulltext|CONTAINS("`: 0 kết quả liên quan).

⇒ UI giai đoạn 1: tìm theo tiêu đề + nhóm + (thêm) lọc phía client theo mô tả; ô tìm kiếm ghi rõ "tìm theo tiêu đề". Không giả lập tìm nội dung.

## 2. Đề xuất

1. Bảng `doc.DocumentText` (kind `log`, RLS tenant): `DocumentId`, `VersionNo`, `ExtractMethod enum(TEXT_LAYER,OCR)`, `Language str10`, `Content text`,
   `PageCount int`, `Confidence pct?`, `ExtractedAt`, `EngineVersion str50`. Một dòng / phiên bản, không sửa.
2. Job Worker (Hangfire) sau khi tải lên và `ScanStatus = CLEAN`: PDF có lớp chữ ⇒ trích trực tiếp; ảnh/PDF quét ⇒ OCR (Tesseract `vie` tự host – **không** gửi tệp ra dịch vụ ngoài nếu chưa có quyết định; tài liệu `PII`/`LEGAL_CONFIDENTIAL` mặc định không gửi ra ngoài).
3. Tìm kiếm: `GET /doc/documents?q=…&scope=title|content` – SQL Server Full-Text Search trên `doc.DocumentText.Content` (có từ 2005, có trên Standard/Express with Advanced Services; **cần kiểm chứng** cài đặt FTS trên máy chủ khách hàng và với bảng ở schema `_data` + view chế độ 2014); phương án dự phòng: chỉ mục ngoài (ví dụ Lucene.NET trong Worker) – quyết định sau đo.
   Kết quả trả đoạn trích (snippet) đã lọc theo quyền đọc mức bảo mật, giống `ListAsync`.
4. Quyền: dùng `doc.document.view` + lọc mức bảo mật hiện có; nội dung tài liệu `PII` chỉ tìm được khi người dùng có quyền đọc mức đó.

## 3. Tác động

Platform.Documents (bảng mới, job mới), Worker (OCR – CPU/RAM; cần giới hạn đồng thời), triển khai (gói Tesseract + dữ liệu ngôn ngữ `vie` trong image
Linux / bộ cài Windows IIS), dung lượng CSDL tăng (văn bản trích xuất). SQL 2014: FTS khả dụng nhưng cần kiểm tra cài đặt; không dùng JSON.
Web: ô tìm kiếm tài liệu có chế độ "Nội dung", hiển thị đoạn trích + độ tin cậy OCR + nhãn "văn bản do máy nhận dạng – đối chiếu bản gốc".

## 4. Rủi ro

Lộ nội dung nhạy cảm qua snippet ⇒ lọc mức bảo mật trước khi tìm, audit truy vấn tìm nội dung tài liệu PII. OCR tiếng Việt sai dấu ⇒ hiển thị độ tin cậy,
không dùng văn bản OCR làm căn cứ pháp lý hay đầu vào tự động cho AI mà không gắn nhãn. Tải CPU ⇒ hàng đợi, giới hạn kích thước/trang.

## 5. Kiểm thử

Tài liệu PDF có lớp chữ / ảnh quét / tệp hỏng; người không có quyền mức `PII` không thấy kết quả từ tài liệu `PII`; tenant/pháp nhân khác không thấy;
phiên bản mới tạo bản trích mới, giữ bản cũ; job lỗi không chặn tải lên; chạy trên SQL 2014 (FTS) và 2016+.

## 6. Câu hỏi nghiệp vụ mở

1. Được phép dùng dịch vụ OCR đám mây (độ chính xác tiếng Việt cao hơn) cho tài liệu `INTERNAL` không, hay bắt buộc tự host cho mọi tài liệu?
2. Có cần OCR tài liệu cũ (đã tải lên trước khi có tính năng) – chạy hồi tố theo lô ngoài giờ?
3. Thời gian lưu văn bản trích xuất có theo vòng đời tài liệu gốc (lưu trữ / hủy) không?
