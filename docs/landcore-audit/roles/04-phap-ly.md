# Pháp lý / Pháp chế

> Hướng dẫn theo vai trò (Agent 01, ADR-112). Menu nào hiện còn tùy quyền được gán và phân hệ doanh nghiệp bật ở **Quản trị → Mô hình kinh doanh**.
> Chi tiết thao tác: `docs/user-guide/`. Quyền mẫu: `docs/design/05-AUTHORIZATION.md` §8.

Vai trò mẫu: `LEGAL`.

## Dùng màn hình nào
- Văn bản pháp lý (`/app/legal-documents`), Loại văn bản (`/app/legal-document-types`), Sales Gate (`/app/sales-gate`)
- Đất đai (`/app/land/parcels`) – xác minh pháp lý thửa đất
- Mẫu hợp đồng (`/app/contract-templates`), Hợp đồng (`/app/contracts`)

## Công việc hằng ngày
1. Cập nhật văn bản pháp lý dự án (số, ngày, hiệu lực, tệp); theo dõi văn bản sắp hết hạn.
2. Đánh giá điều kiện mở bán; trình quyết định Sales Gate.
3. Duyệt mẫu hợp đồng / mẫu tài liệu; rà soát pháp lý hợp đồng trước khi ký.
4. Thẩm quyền ký: lập / duyệt (người thứ hai) / thu hồi giấy ủy quyền.

## Phê duyệt và kiểm soát
- `SALES_GATE`, `CONTRACT_TEMPLATE`, `DOC_TEMPLATE`, `SALE_CONTRACT` (bước pháp lý).
- Không tự đặt quy tắc pháp lý mới – dùng Quy tắc nghiệp vụ có duyệt.

## Dữ liệu nhận / bàn giao
- Nhận: hồ sơ dự án (Dự án), yêu cầu rà soát HĐ (Kinh doanh).
- Giao: Sales Gate mở → Kinh doanh; HĐ đã rà soát → ký; hồ sơ GCN → CSKH / khách.
