# CÂU HỎI NGHIỆP VỤ – Agent 01 – Kiến trúc doanh nghiệp & cấu hình mô hình kinh doanh

> Lập ngày 21/12/2026 bởi Agent 11 từ báo cáo của Agent tương ứng (docs/landcore-audit) và BUSINESS_QUESTIONS.md.
> Mẫu: QUESTION ID / Agent / Module / Vấn đề / Phương án / Cần làm rõ / Trả lời. Trạng thái quyết định: `../decisions/BUSINESS_DECISION_LOG.md`.

## LC-0101

- **QUESTION ID:** LC-0101
- **Agent:** Agent 01
- **Module:** Platform / Business model
- **Vấn đề:** Danh mục loại hình doanh nghiệp: cố định hay tenant tự thêm? Một tenant chọn một hay nhiều loại hình?
- **Phương án:** A. Một loại hình / tenant; B. Nhiều loại hình, danh mục cố định; C. Tenant tự tạo loại hình
- **Cần làm rõ:** Loại hình có được thay đổi quy tắc lõi không?
- **Trả lời:** phương án B → **LD-030**

## LC-0102

- **QUESTION ID:** LC-0102
- **Agent:** Agent 01
- **Module:** Platform / Business model
- **Vấn đề:** Tắt một phân hệ khi đã có dữ liệu thì dữ liệu xử lý thế nào?
- **Phương án:** A. Chặn tắt khi có dữ liệu; B. Tắt = ẩn menu + chặn tạo mới, giữ đọc; C. Xóa dữ liệu
- **Cần làm rõ:** Chứng từ đang dở có được chạy hết không? Thời hạn lưu trữ?
- **Trả lời:** phương án B → **LD-031**

## LC-0103

- **QUESTION ID:** LC-0103
- **Agent:** Agent 01
- **Module:** Platform / Business model
- **Vấn đề:** Thay đổi cấu hình mô hình / quy tắc có cần duyệt không?
- **Phương án:** A. Không; B. Mọi thay đổi đều duyệt; C. Duyệt theo mức ảnh hưởng (tiền / pháp lý / quyền)
- **Cần làm rõ:** Công thức tính có cần duyệt không (người dùng đã chỉ đạo: không)?
- **Trả lời:** phương án C → **LD-032**

## LC-0104

- **QUESTION ID:** LC-0104
- **Agent:** Agent 01
- **Module:** Platform / Business model
- **Vấn đề:** Mỗi pháp nhân con có menu riêng không?
- **Phương án:** A. Có; B. Không – khác biệt bằng quy tắc / workflow theo pháp nhân
- **Cần làm rõ:** Tập đoàn có cần ẩn hẳn phân hệ cho một pháp nhân?
- **Trả lời:** phương án B (OI-09) → **LD-033**

## LC-0105

- **QUESTION ID:** LC-0105
- **Agent:** Agent 01
- **Module:** Platform / Business model
- **Vấn đề:** Các mô hình cho thuê, phí phân phối, môi giới thứ cấp chưa có phân hệ – xử lý thế nào?
- **Phương án:** A. Giả lập bằng phân hệ bán; B. Ghi khoảng trống + lộ trình
- **Cần làm rõ:** Thứ tự ưu tiên?
- **Trả lời:** phương án B (OI-10) → **LD-034**

## LC-0106

- **QUESTION ID:** LC-0106
- **Agent:** Agent 01
- **Module:** Platform / Business model
- **Vấn đề:** Nhà phân phối bán cho nhiều CĐT: dữ liệu tổ chức ra sao?
- **Phương án:** A. Mỗi CĐT một tenant; B. Một tenant, CĐT là đối tác (Principal)
- **Cần làm rõ:** Giao thức xác nhận khóa căn với CĐT?
- **Trả lời:** phương án B → **LD-035**
