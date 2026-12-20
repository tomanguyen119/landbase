# UI polish – tháng 12/2026 (web/)

Mục tiêu: giao diện sản phẩm thật (không phải ảnh dựng) đạt chuẩn "premium" ngang Linear / Stripe / Vercel / Attio để ảnh chụp
marketing của LandCore bán được hàng. Chỉ sửa frontend `web/`; không đổi API, dữ liệu, quyền hay tính năng. Mọi thay đổi theo
08 – Design system (token là nguồn duy nhất, WCAG AA, sáng + tối, biểu đồ luôn có dạng bảng) và ADR-077 (thư viện biểu đồ).

## 1. Biểu đồ (`design-system/charts`)

| Trước | Sau | Lý do |
|---|---|---|
| Mọi biểu đồ một chuỗi màu xanh mặc định `#257de0` | Màu dữ liệu thương hiệu `--chart-brand` (sáng `#0F6F99`, tối = token `teal`) | Một chuỗi không phải phân loại; màu thương hiệu làm ảnh "ra chất LandCore" |
| Bảng 8 màu phân loại kiểu Tailwind (cầu vồng) | Bước lại theo thương hiệu: xanh đại dương, gold, xanh ngọc, san hô, tím, xanh lá, hồng, đồng | Kiểm lại bằng công cụ dataviz (xem ghi chú ADR-077): sáng CVD ≥ 9,7 / mắt thường ≥ 20,8, chỉ 1 màu < 3:1 (trước là 4); tối đạt mọi kiểm tra |
| Đường gấp khúc, nền 10 % phẳng | Đường cong monotone (không vượt quá dữ liệu – đỉnh/đáy trên đường là điểm thật), nền gradient dọc | Đọc xu hướng nhanh hơn, bớt "răng cưa" |
| Lưới liền, nhãn trục đậm | Lưới gạch mảnh, nhãn trục `ink-subtle`, số `tabular-nums` | Bớt chart-junk, số thẳng cột |
| Cột 24 px, hover chỉ tô nền | Cột ≤ 28 px bo 4 px phía dữ liệu, hover làm mờ các nhóm khác | Tập trung vào nhóm đang xem |
| Vành khuyên: số tổng nhỏ, chú giải dồn cục | Tổng + chú thích "Tổng cộng" trong lỗ (hover đổi thành giá trị/tỷ lệ phần), chú giải dạng danh sách theo thứ tự phần: màu · tên · giá trị · % | Đọc trong 3 giây |
| Thẻ KPI: mũi tên đỏ "↘ −78 %" trơ trọi, sparkline xám | Ô biểu tượng (ví cho tiền, xu hướng cho số đếm), viên trạng thái có màu theo hướng × "tăng là tốt" (luôn có mũi tên + dấu), sparkline màu thương hiệu có nền mờ; thẻ không có so sánh hiện giá trị đầy đủ để không trống | Thẻ nào cũng "đủ" |
| Đang tải: spinner | Skeleton cột nhấp nháy (vẫn giữ `role=status` + chữ cho trình đọc màn hình) | |

Không đổi: số chuỗi tối đa 8 (gộp "Khác"), không trục kép, nút xem dạng bảng, phím ← → trên biểu đồ đường, chữ không mang màu chuỗi.

## 2. Vỏ ứng dụng (`shells/internal`, `design-system/index.tsx`, `app/index.css`)

- Thanh trên cao 56 px, dính đầu trang; nút biểu tượng 36 px có hover/focus; huy hiệu thông báo nhỏ, viền navy ("99+" giữ nguyên);
  nhãn chữ Hướng dẫn / Trợ lý AI / Đăng xuất chỉ hiện từ `lg`.
- Thanh bên dính, cuộn riêng; tiêu đề nhóm viết thường (bớt "la hét"), mục đang chọn: nền navy nhạt + vạch gold bên trái;
  trên điện thoại là ngăn kéo phủ có nền mờ, chứa cả bộ chọn pháp nhân.
- `PageHeader`: H1 font display, dòng phụ, nút thao tác canh theo tiêu đề; tùy chọn liên kết quay lại và avatar.
- `Card` / `Dialog`: bo 12 px, viền mảnh + bóng rất nhẹ (tối: chỉ dùng bậc nền). `Button`: cao 36 px, chuyển màu 150 ms, trạng thái nhấn.
- `EmptyState`: ô biểu tượng + tiêu đề + chữ hướng dẫn + nút chính (ví dụ "Thêm lead"); `Loading`: skeleton danh sách.
- Lớp nền: ô nhập / chọn gốc có viền, bo góc, mũi tên chọn, vòng focus teal; mã (`font-mono`) hiển thị bằng Inter số đều + số 0 gạch;
  dòng bảng có hover; `.lb-pill` cho mọi nhãn trạng thái; `.lb-table-wrap` cho thẻ bảng danh sách (biến thể `.lb-table-sticky` có
  tiêu đề dính khi cuộn trên màn rộng).
- `prefers-reduced-motion` vẫn tắt mọi chuyển động.

## 3. Bảng hàng (`domain-ui/InventoryGrid.tsx`)

Ô có lớp phủ 15 % màu trạng thái trên nền nhạt + vạch trạng thái 3 px → nhìn cả tòa là thấy tình trạng; ô 88 × 60 px để tầng 12 căn
vừa màn 1600; mã căn + mã trạng thái cùng dòng, diện tích dòng dưới; nhãn tầng canh phải. Chú giải là chip đầy đủ tên + số lượng,
tổng số căn bên phải; chuyển Sơ đồ / Tổng hợp dạng segmented; lăng kính tô màu dạng pill. Độ tương phản chữ trên lớp phủ được kiểm cho
cả 13 token, sáng và tối (`tokens.test.ts`).

## 4. Bảng, danh sách, trạng thái

- Nhãn trạng thái của mọi module dùng `.lb-pill` (bo tròn, chấm màu, viền mảnh) và chữ token `*-fg` trên nền `*-soft`
  (trước đây `text-success` / `text-warning` / `text-info` trên nền nhạt **không đạt 4,5:1**).
- Chuỗi class ô nhập / chọn dùng chung của các trang chuyển sang kiểu 36 px bo 8 px.
- Lead / Khách hàng: avatar chữ cái đầu, tiêu đề bảng dính, trạng thái rỗng có nút tạo; dưới 640 px là danh sách thẻ chạm được
  (avatar, tên, mã · điện thoại, trạng thái) thay cho bảng bị bóp.
- Chi tiết khách hàng / lead: liên kết quay lại + avatar trong đầu trang; lưới nhãn/giá trị (`<dl>`) – nhãn nhạt, giá trị đậm vừa, số đều.

## 5. Trang chủ & dashboard động

Thanh lọc dashboard thành lưới 2 cột trên điện thoại, nhãn nhỏ; nút làm mới cùng cỡ ô nhập; trang chủ có ngày hôm nay dưới lời chào và
liên kết "Mở dashboard" có mũi tên.

## 6. Có chủ ý không làm

- Không đổi vị trí / kích thước widget đã lưu của dashboard (dữ liệu của người dùng, ADR-077) – khoảng trống cuối trang chỉ phụ thuộc
  bố cục họ lưu.
- Không thêm thư viện (biểu đồ, icon, font) – chỉ dùng Inter / Sora / lucide đã có.
- Không ẩn tính năng trên điện thoại: mọi nút của thanh trên vẫn còn (chỉ ẩn nhãn chữ), bộ chọn pháp nhân chuyển vào ngăn kéo menu.
- Không đổi bảng màu trạng thái sản phẩm (08 §2.2) – chỉ đổi cách tô ô.
- Bảng rộng nhiều cột vẫn cuộn ngang trong thẻ (không dính tiêu đề) để không cắt cột.

## 7. Còn yếu (cho vòng sau)

- Các trang chi tiết khác (hợp đồng, giao dịch, sản phẩm) vẫn là lưới thẻ cũ; nên áp cùng mẫu đầu trang + `<dl>` hai cột + dòng thời
  gian cho "Dấu vết xử lý".
- Form thêm mới trong trang chi tiết (giấy tờ, kênh liên hệ) còn xếp hàng ngang chật; nên gom vào hộp thoại.
- ~130 bảng khác vẫn dùng `<thead>` trần – đã đẹp hơn nhờ lớp nền, nhưng chưa có danh sách thẻ trên điện thoại.
- Thanh trên điện thoại vẫn 5 biểu tượng; nên gom Hướng dẫn / giao diện / bảo mật vào menu tài khoản.
