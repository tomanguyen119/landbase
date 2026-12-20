# CR-UI-017 – Tổng hợp quỹ đất cho trang chủ điều hành (giá trị quỹ đất, tổng hợp phía máy chủ, kỳ trước)

| Mục | Nội dung |
|---|---|
| Trạng thái | ĐỀ XUẤT – **chưa được thực hiện**, cần phê duyệt của chủ sản phẩm + kiến trúc sư trưởng + kế toán trưởng (định nghĩa giá trị) |
| Người lập | Agent 06 + 17 (UI/UX transformation, wave 2 – trang chủ điều hành, báo cáo) |
| Liên quan | ADR-025 (bảng điều hành), ADR-035 (sổ thửa đất), ADR-052 (dòng tiền), ADR-077 (biểu đồ), CR-UI-001 (dữ liệu không gian) |

## 1. Nhu cầu

Chủ sản phẩm yêu cầu trang chủ hiện: tổng diện tích quỹ đất, số thửa, **giá trị quỹ đất**, phân bổ theo diện tích, tình trạng pháp lý, và mức thay đổi
so với kỳ trước của các chỉ số chính. Hiện trạng (đã kiểm tra mã nguồn):

- `GET /land/parcels` trả **toàn bộ** thửa đất người xem được phép xem (không phân trang) với `areaM2`, `legalStatus`, `province` – trang chủ cộng dồn
  phía trình duyệt (số thửa, tổng diện tích, diện tích theo tình trạng pháp lý / tỉnh). Đúng số liệu, nhưng tải toàn bộ danh sách khi sổ thửa lớn.
- `land.Parcel` **không có** cột giá trị / định giá / giá vốn; `ivm.InvestmentCase.totalInvestment` là tổng mức đầu tư của phương án, **không phải**
  giá trị quỹ đất. Vì vậy thẻ "Giá trị quỹ đất" hiện trạng thái trống trung thực ("Chưa có dữ liệu … CR-UI-017"), không ước tính.
- `GET /rpt/dashboard` trả giá trị KPI của một kỳ, **không** có giá trị kỳ trước ⇒ thẻ KPI không có mũi tên tăng/giảm.

## 2. Đề xuất

1. **Giá trị quỹ đất** (cần quyết định nghiệp vụ trước – xem §5): bảng mới `land.ParcelValuation` (kind `biz`, RLS tenant + pháp nhân; kiểm tra
   `landbase.model.mjs` trước, không trùng bảng): `ParcelId`, `ValuationType enum(ACQUISITION_COST, BOOK_VALUE, APPRAISED_MARKET)`, `Amount money`,
   `ValuationDate date`, `SourceDocumentId id?`, `Status enum(DRAFT,VERIFIED)`, `VerifiedBy/At` (bốn mắt như thửa đất). Không sửa bảng `land.Parcel`.
2. **Endpoint tổng hợp chỉ đọc** `GET /land/parcels/summary?projectId=` (quyền `land.parcel.view`, phạm vi như danh sách):
   `{ asOf, parcelCount, totalAreaM2, byLegalStatus[{status,count,areaM2}], byProvince[{province,count,areaM2}], valuation: { type, amount, verifiedShare } | null }`.
   Trang chủ chuyển sang endpoint này (không đổi giao diện).
3. **So sánh kỳ trước** cho `/rpt/dashboard`: tham số tùy chọn `compare=PREVIOUS_PERIOD` trả thêm `previousValue` cho chỉ số `PERIOD`
   (cùng độ dài kỳ liền trước); `AS_OF` so với cuối kỳ trước. Thẻ KPI khi đó dùng `Delta` (mũi tên + chữ) sẵn có.

## 3. Tác động

- DB: một bảng mới (phương án 1); không đổi bảng cũ, không đổi hình học / hệ tọa độ.
- API: thêm endpoint / tham số tùy chọn; hợp đồng cũ giữ nguyên.
- Web: `modules/reporting/home/api.ts` đổi nguồn; `ExecutiveOverview` bật thẻ giá trị và Delta khi có dữ liệu.

## 4. Rủi ro

- Giá trị quỹ đất là số nhạy cảm (kế toán / định giá): cần quyền xem riêng (đề xuất `land.valuation.view`) và ghi rõ loại giá trị trên thẻ.
- Cộng định giá của các ngày khác nhau có thể gây hiểu nhầm – hiển thị ngày định giá cũ nhất và tỷ lệ đã xác minh.

## 5. Câu hỏi nghiệp vụ (chưa trả lời – không tự quyết)

- "Giá trị quỹ đất" là giá vốn (chi phí thu hồi / tiền sử dụng đất), giá trị sổ sách, hay giá thẩm định thị trường?
- Đất đang tranh chấp (`DISPUTED`) / chưa xác minh có tính vào tổng quỹ đất không?
- "Dự án đang triển khai" gồm các trạng thái nào (PRE_DEVELOPMENT, UNDER_CONSTRUCTION, SELLING, HANDING_OVER?) – hiện trang chủ chỉ đếm theo từng trạng thái.

## 6. Kế hoạch kiểm thử

- Tích hợp: summary = tổng của danh sách với cùng phạm vi; người không có `land.parcel.view` nhận 403; RLS pháp nhân.
- Định giá: người tạo không tự xác minh; thẻ không hiện giá trị nháp.
- Web: thẻ trống khi `valuation = null`; Delta chỉ hiện khi có `previousValue`.
