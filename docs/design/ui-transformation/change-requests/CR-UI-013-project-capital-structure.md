# CR-UI-013 – Cơ cấu vốn và giá trị giải ngân theo dự án

| Mục | Nội dung |
|---|---|
| Trạng thái | ĐỀ XUẤT – chưa thực hiện, cần phê duyệt |
| Người đề xuất | Agent 13 (Dự án bất động sản), UI wave 2 |
| Liên quan | `prj.Project`, `ivm.InvestmentCase` (ADR-035, BQ-151), `bud` – so sánh ngân sách (ADR-036), thẻ **Đầu tư & ngân sách** của `/app/projects/{id}` |

## 1. Nhu cầu

Trang chi tiết dự án cần một phần "đầu tư" cho chủ đầu tư: tổng mức đầu tư, cơ cấu nguồn vốn (vốn chủ sở hữu, vốn vay, vốn huy động từ khách hàng)
và giá trị đã giải ngân / đã chi theo thời gian.

## 2. Hiện trạng đã kiểm tra

- `prj.Project` không có trường tài chính (diện tích, số căn, ngày; không có tổng mức đầu tư, nguồn vốn).
- `ivm.InvestmentCase` có `ProjectId?`, `TotalInvestment`, `ExpectedRevenue`, `ExpectedProfit`, `IrrPct`, `PaybackMonths`. Người lập nhập các số này từ báo cáo khả thi (BQ-151).
  API `GET /api/v1/ivm/cases?status` (quyền `ivm.case.view`) **không có bộ lọc `projectId`**.
  Giao diện tải danh sách rồi lọc theo dự án. Thẻ **Đầu tư & ngân sách** đã dùng API này.
- `GET /api/v1/bud/projects/{id}/comparison` (quyền `bud.budget.view`) trả ngân sách đã duyệt so với đơn mua đã phát hành. Đây là phần chi phí mua sắm, không phải toàn bộ giải ngân.
- Không có bảng nào lưu nguồn vốn, khoản vay, giải ngân theo dự án.

⇒ Giao diện hiện tại hiển thị:
- phương án đầu tư đã duyệt gần nhất. Các phương án là phương án thay thế nên không cộng dồn;
- so sánh ngân sách;
- một trạng thái trống ghi rõ "Chưa có dữ liệu cơ cấu vốn và giải ngân". Không có số liệu ước tính hay giả.

## 3. Đề xuất thay đổi API / CSDL

1. `GET /api/v1/ivm/cases?projectId=` – thêm tham số lọc. Thay đổi nhỏ, tương thích ngược. Bỏ được bước tải toàn bộ danh sách ở client.
2. Bảng mới `prj.ProjectFunding` (kind `biz`, RLS tenant/pháp nhân):
   - Cột: `ProjectId`, `SourceType enum(EQUITY,LOAN,CUSTOMER_ADVANCE,BOND,OTHER)`, `PlannedAmount money`, `Lender str255?`, `ContractRef str100?`, `Note`.
   - Lấy kỳ vọng của BQ cần mở: nguồn vốn nào được tính.
3. Giá trị giải ngân thực tế: **không** nhập tay. Lấy từ kế toán. Bút toán chi phí đầu tư xây dựng dở dang theo đối tượng dự án (TT99), qua một API đọc:
   - `GET /api/v1/gl/projects/{id}/capex-summary` – lũy kế theo tháng.
   - Cần Agent / module kế toán xác nhận đối tượng tập hợp chi phí.
4. Quyền: đọc nguồn vốn cần quyền mới `prj.funding.view`. Không dùng lại `prj.project.view`, vì đây là số liệu tài chính nhạy cảm.

## 4. Tác động

- Backend:
  - Project: bảng mới, endpoint CRUD có phê duyệt bốn mắt.
  - Land / ivm: thêm tham số lọc.
  - Accounting: API tổng hợp.
- Migration mới, model `landbase.model.mjs`, quyền mới trong danh mục vai trò.
- Web: thẻ **Đầu tư & ngân sách** thay trạng thái trống bằng biểu đồ nguồn vốn và đường giải ngân lũy kế.

## 5. Rủi ro

- Số liệu nguồn vốn nhạy cảm (vay ngân hàng): cần phân quyền và che số liệu như các trường tiền khác.
- Trùng lặp nguồn sự thật giữa phương án đầu tư (kế hoạch) và kế toán (thực tế) nếu cho nhập tay giải ngân. Vì vậy chỉ đọc từ kế toán.
- SQL Server 2014: không dùng JSON; tổng hợp theo tháng phải dùng chỉ mục phù hợp trên sổ cái.

## 6. Kế hoạch kiểm thử

- Unit: lọc `projectId` của `ivm/cases`; ràng buộc `PlannedAmount >= 0`; tổng nguồn vốn so với `TotalInvestment` của phương án đã duyệt (cảnh báo, không chặn).
- Tích hợp: quyền `prj.funding.view`; RLS theo pháp nhân; bốn mắt khi duyệt cơ cấu vốn.
- Web: thẻ **Đầu tư & ngân sách** hiển thị đúng khi có / không có quyền, khi chưa có dữ liệu (trạng thái trống hiện tại), so sánh với số của kế toán.

## 7. Câu hỏi nghiệp vụ mở

- Các nguồn vốn nào phải theo dõi? Có tính tiền khách hàng ứng trước theo hợp đồng mua bán là nguồn vốn không?
- "Giải ngân" lấy theo chi phí dở dang kế toán, hay theo dòng tiền chi thực tế?
