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

- Thanh trên cao 56 px, dính đầu trang; nút biểu tượng 36 px có hover/focus; huy hiệu thông báo nhỏ (14 px), đỏ dịu, viền navy, tối đa "9+" (số chính xác nằm trong nhãn nút và bảng thông báo);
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

## 7. Vòng 2

- **Mẫu trang chi tiết** (hợp đồng, giao dịch, sản phẩm, khách hàng, lead, kế hoạch bàn giao): `PageHeader` có `back`, trạng thái và
  dòng phụ; `KeyFigures` (2–5 số liệu thật trong một thẻ chia ô, xuống 2 cột trên điện thoại); lịch sử là `Timeline` dùng chung
  (chấm theo sắc thái, tên người thay cho `#id`, ghi chú trong hộp nhạt). Hộp duyệt và `ApprovalTrail` cũng dùng `Timeline`.
- **Thao tác trên trang đọc**: form thêm (giấy tờ, kênh liên hệ, đồng ý, hoạt động) mở bằng nút "+ Thêm" ở đầu thẻ (`AddInDialog`);
  thao tác phụ và phá hủy vào `OverflowMenu` ("…"); "Ngừng dùng", "Rút đồng ý", "Đánh dấu mất", "Hủy kế hoạch" là nút nhạt chữ đỏ.
  Nút AI của bản ghi được đưa vào vùng thao tác của `PageHeader` (portal) thay cho một hàng riêng.
- **Danh sách trên điện thoại**: `MobileCardList` (dưới `md`) cho giao dịch, hợp đồng, công nợ, sản phẩm; hộp duyệt hiện danh sách
  *hoặc* chi tiết, màn rộng tự mở việc đầu tiên.
- **Bảng hàng**: nhóm theo khối/tháp khi chọn "Tất cả phân khu"; bên phải là "Cơ cấu trạng thái" (số đếm thật của lưới) hoặc chi
  tiết căn đang chọn kèm giá đang áp dụng; trên điện thoại ô nhỏ hơn, chi tiết căn là bottom sheet, hàng cuộn có mờ cạnh.
- **KPI không có so sánh**: nếu ô là một phần chặt của KPI khác trên cùng dashboard (cùng dataset, cùng phép đo cộng được, cùng bộ lọc
  dashboard, điều kiện là tập con thực sự) thì hiện thanh tỉ lệ "51,6 % của Tổng sản phẩm (366)"; nếu không, hiện phạm vi bộ lọc thời
  gian. Không có con số nào được ước lượng.
- **Thanh trên điện thoại**: Hướng dẫn, giao diện, bảo mật, đăng xuất gom vào menu tài khoản. Trang chủ chào bằng tên người dùng.
- **Dashboard**: một nút chính (Sửa bố cục) + menu "…" (đặt làm trang chủ, tạo bản sao, xóa); bộ lọc 2 hàng trên điện thoại.

## 8. Còn yếu (cho vòng sau)

- Nhãn hành động lịch sử duyệt (`REMIND`, `ESCALATE`), mã loại sản phẩm (`CH`, `NP`) và mã luật kiểm tra hợp đồng vẫn là mã thô –
  thuộc phần việc nhãn / i18n (nhánh S3).
- Thẻ "Cơ hội bán hàng" trống vẫn chiếm nhiều chỗ; `EmptyState` cần cỡ gọn cho vùng lớn.
- Ô bảng hàng ở chế độ tối còn đậm; nên giảm tông nền.
- Các bảng ngoài 5 danh sách chính chưa có thẻ trên điện thoại (dùng `MobileCardList` khi chạm tới).

## 9. Vòng 4 (sau review 7,7/10)

- **Cổng khách hàng / đại lý**: dải số liệu từ dữ liệu thật (còn phải trả, đã trả, đợt tới hạn kế tiếp – đỏ khi quá hạn,
  số căn; hợp đồng hiệu lực, căn được phân, đang mở bán, đã giữ chỗ / cọc / ký; hoa hồng theo trạng thái). Pill trạng thái dùng
  chung `domain-ui/StatusPills.tsx` (giai đoạn bán theo bảng màu `defaults.SALES`, đợt thanh toán, tone). Bảng cuộn trong thẻ.
- **Dashboard trên điện thoại**: bộ lọc gọn thành chip "Bộ lọc · <tóm tắt>" (mở / đóng, `aria-expanded`) + nút làm mới.
  Lưới KPI 2 cột trên điện thoại đã thử và bỏ: tiêu đề thẻ KPI bị cắt (thẻ KPI thuộc nhánh S3).
- **Bảng hàng**: nút Sơ đồ / Tổng hợp lên hàng chọn dự án; 7 tab "Tô màu theo" một hàng ở mọi độ rộng; chú giải vuốt ngang
  trên điện thoại, tổng số căn ghim bên phải.
- **Kế hoạch bàn giao**: dải số căn / đã bàn giao / % hoàn thành (thanh tiến độ) / kỳ bàn giao; danh sách căn bên trái,
  lịch sử + phê duyệt bên phải.
- **Hộp duyệt**: một bảng thông tin chung cho mọi loại hồ sơ (nhãn trên, giá trị dưới, không xuống dòng), bỏ câu "chưa có
  màn hình chi tiết"; "Mở hồ sơ gốc" thêm hợp đồng mua bán, kế hoạch bàn giao, HĐ đại lý, ngân sách, đề nghị mua, phương án đầu tư.
- **Lead**: dải nguồn / phụ trách / liên hệ đầu (thời gian phản hồi đo thật hoặc hạn SLA) / hoạt động.
- **Nhỏ**: `initials()` bỏ ngoặc và dấu câu; một bảng giá thì bỏ cột chọn; trạng thái sản phẩm thành hàng một cột, badge không
  xuống dòng; hướng tách khỏi phòng ngủ; "Lỗi đang mở" chỉ hiện khi > 0; thẻ "Các bên" hẹp, lịch sử trạng thái rộng.

## 10. Vòng 5

- **Khách hàng 360** (`modules/crm/customer360.ts`, `pages/Customer360.tsx`): dải giao dịch / hợp đồng / tổng giá trị HĐ /
  đã thanh toán / còn phải thu; hợp đồng có thanh "đã thu" theo lịch thanh toán hiện hành; giao dịch; dòng thời gian chăm sóc
  (sắp tới / đã làm); tài liệu (file tạo từ mẫu + bản ký của hợp đồng). Đọc qua endpoint của module sở hữu, mỗi thẻ theo quyền xem.
- **Cổng**: tab điện thoại chia đều, nhãn ngắn, không cuộn / không cắt; tiền KPI dạng gọn ("11,7 tỷ ₫"); giỏ hàng đại lý dạng
  ô nhóm theo hợp đồng.
- **Chi tiết giao dịch / lead**: cột rộng cho chứng từ (báo giá, đặt cọc, tài liệu) hoặc dòng thời gian; cột hẹp cho các bên /
  thông tin – không còn khoảng trống bên cạnh thẻ một dòng.
- **Điện thoại**: KPI hai ô một hàng (`pairSmallTiles`), tiêu đề xuống 2 dòng; Bảng hàng: select toàn chiều rộng, Sơ đồ / Tổng hợp
  dạng segmented, chú giải một hàng vuốt sát mép; kế hoạch bàn giao có thanh tiến độ trong danh sách.

## 11. Vòng 7 – điện thoại 390×844 (kiểm tra trực tiếp)

Đo trên trình duyệt thật (390×844, chạm, DPR 2): không trang nào cuộn ngang; nút ≥ 44px trên màn hình cảm ứng; ô nhập 16px (iOS không tự phóng).

- Toàn hệ thống: thẻ Card cho nút hành động xuống dòng dưới tiêu đề khi không đủ chỗ (không còn tiêu đề 3 dòng bên cạnh nút).
- Hợp đồng: mã SHA-256 dài làm trang rộng 510px (trình duyệt thu nhỏ cả trang) – nay ngắt dòng.
- Giao dịch: báo giá, lịch thanh toán và phiếu thu thành thẻ trên điện thoại (bảng 6–8 cột giữ nguyên từ md); lịch đã thay thế không còn hàng tiêu đề trống.
- Hộp duyệt và ticket: "Quá hạn · N ngày" dạng chấm dịu (dùng chung `domain-ui/OverdueMark`), không còn huy hiệu đỏ ở mọi dòng.
- Giữ chỗ: thời gian còn lại bằng chữ ("10 ngày 1 giờ" thay cho "241:07"); "Gia hạn" là nút, "Hủy giữ chỗ" là nút nhẹ.
- Biểu đồ cột: nhãn "MÃ – tên" không vừa cột thì cả trục dùng mã (như biểu đồ thanh ngang); tên đầy đủ vẫn ở tooltip và bảng.
- Ô KPI ghép đôi: mũi tên % không còn nằm dưới sparkline (sparkline xuống dòng khi chật).
- Bảng điều hành (trang chủ): tiền dạng gọn trên điện thoại ("104 tỷ ₫"), số đầy đủ từ sm và khi rê chuột; kỳ báo cáo hiển thị dd/mm/yyyy.
- Khách hàng: danh sách đồng ý xử lý dữ liệu thành thẻ trên điện thoại.
- Bảng hàng: ô căn không có diện tích không còn dấu "—".

### Vòng 8 (nhỏ)

- Công nợ theo đợt: một tín hiệu quá hạn mỗi dòng – chấm dịu "Quá hạn · N ngày" (`OverdueMark`, nhận số ngày server đếm) thay cho huy hiệu đỏ + dòng "quá hạn N ngày"; giống nhau trên bàn và điện thoại.
- Bảng hàng: ô căn không có diện tích hiện loại căn ("Đất nền"); không có cả loại thì một vạch trung tính – mọi ô cùng hai dòng.
- Dải cuộn ngang (lăng kính tô màu, chú giải): `design-system/EdgeScroll` – mờ 3rem ở mép còn nội dung, kèm nút mũi tên tròn; mờ chuyển sang mép trái khi đã cuộn, biến mất ở cuối.
- Nút biểu tượng trên thẻ biểu đồ (Xem dạng bảng, Xuất CSV), chip lăng kính và nút Sơ đồ/Tổng hợp: vùng chạm 44px trên màn hình cảm ứng, kích thước nhìn thấy không đổi (::after vô hình).
