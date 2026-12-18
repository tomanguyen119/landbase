# SECURITY_ANALYSIS – Phân tích bảo mật

> Phase 1 – Deep Analysis · Phiên bản 0.1 · 16/12/2026
> Phạm vi: (1) cơ chế bảo mật kế thừa được từ ConBase (đã kiểm chứng trên mã), (2) lỗ hổng/khoảng trống phải xử lý,
> (3) mô hình phân quyền mục tiêu cho LandBase, (4) bảo mật AI, (5) tuân thủ.

## 1. Tài sản cần bảo vệ và mối đe dọa chính

| Tài sản | Vì sao nhạy cảm | Mối đe dọa điển hình |
|---|---|---|
| Dữ liệu cá nhân khách hàng (CCCD, địa chỉ, tài chính) | Nghĩa vụ pháp lý về bảo vệ dữ liệu cá nhân | Rò rỉ qua API/AI/xuất Excel; sàn đối thủ lấy danh sách khách |
| Giỏ hàng, bảng giá, chính sách chưa công bố | Bí mật kinh doanh | Đại lý xem giỏ hàng/chính sách không được phân bổ |
| Hồ sơ pháp lý, quỹ đất đang đàm phán | Ảnh hưởng giá đất, đàm phán | Lộ cơ hội quỹ đất |
| Dữ liệu tài chính, kế toán, vay | Bí mật, ảnh hưởng thị trường (nếu niêm yết) | Sửa số, gian lận thu–chi |
| Thao tác tiền (thu, hoàn, hoa hồng) | Gian lận trực tiếp | Một người vừa lập vừa duyệt; AI bị lợi dụng |
| Khóa API AI, khóa tích hợp ngân hàng/HĐĐT/ký số | Chiếm quyền dịch vụ | Lộ trong log/mã nguồn |

## 2. Cơ chế kế thừa từ ConBase (đã kiểm chứng)

| Lớp | Cơ chế | Vị trí mã |
|---|---|---|
| Mật khẩu | PBKDF2-SHA256 210.000 vòng, so sánh hằng thời gian, băm giả cho user không tồn tại (chống dò tài khoản) | `Infrastructure/Security/Security.cs`, `AuthService.cs:27` |
| Token | JWT HS256 15 phút (claim uid/tid/tad/sst/sid), xoay khóa ký; refresh token lưu băm SHA-256, xoay vòng theo họ, **dùng lại → thu hồi cả họ + sự kiện bảo mật** | `Security.cs:41-100`, `AuthService.cs:70-140` |
| Phiên | Security stamp + `sec.UserSession` kiểm tra mỗi request (cache 15 s); thu hồi phiên | `Api/Program.cs:59-110` |
| MFA | TOTP (RFC 6238), email OTP, mã khôi phục, **passkey/WebAuthn**, QR login, thiết bị tin cậy, **step-up** cho thao tác nhạy cảm, bắt buộc MFA theo nhóm quyền | `Application/Identity/*`, V026 |
| Chống brute-force | Khóa 5 lần/15 phút, rate-limit theo IP & người dùng, IP allow-list theo tenant, bộ phát hiện bất thường + cảnh báo | `MfaService.cs`, `Program.cs:123-147` |
| Phân quyền | Kiểm tra trong service (502 lời gọi), ngoài phạm vi → 404, không tự duyệt, cổng ngoài chỉ gọi API cổng (403) | `AuthorizationService.cs` |
| CSDL | Tài khoản runtime quyền tối thiểu (không DDL), DENY UPDATE/DELETE trên bảng audit/log bảo mật, principal báo cáo chỉ SELECT `rpt.vw_*` | V027, `ReportEngine.cs:163` |
| Bí mật | AES-256-GCM cho khóa API/tích hợp, key ring xoay vòng, chỉ trả gợi ý `••••1234` | `SecretProtector.cs` |
| Outbound | Kiểm soát URL đi ra (`OutboundPolicy/OutboundGuard`) chống SSRF | Infrastructure |
| Web | Access token chỉ trong bộ nhớ, refresh qua cookie HttpOnly, làm mới single-flight qua Web Locks | `web/src/services/http.ts` |
| Tệp | Chống zip-bomb, kiểm tra loại tệp | `ZipGuard` |
| Tài liệu vận hành | Hướng dẫn triển khai an toàn, sao lưu–phục hồi, ứng phó sự cố | ConBase docs 12–16 |

Đây là nền **vượt mức trung bình** của ERP nội địa; giữ nguyên và không viết lại.

## 3. Khoảng trống & lỗ hổng phải xử lý trong LandBase

| ID | Mức | Vấn đề | Đề xuất |
|---|---|---|---|
| SEC-01 | **Cao** | Không có Row-Level Security: cách ly tenant/pháp nhân chỉ dựa vào mỗi câu SQL viết tay có `TenantId = @TenantId` | RLS SQL Server theo `SESSION_CONTEXT` (tenant + danh sách pháp nhân); test tự động quét mọi repository bằng tenant thứ hai |
| SEC-02 | **Cao** | Khóa dev `dev-only/change-me` chỉ bị cảnh báo ở production | Fail-fast khi `ASPNETCORE_ENVIRONMENT=Production` |
| SEC-03 | **Cao** | `AutoMigrate=true` mặc định | Mặc định tắt; migrate là bước triển khai có sao lưu + phê duyệt |
| SEC-04 | Cao | Phạm vi dữ liệu chỉ neo `prj.Project` | Scope Resolver đa chiều (§4) |
| SEC-05 | Trung bình | Không có che dữ liệu nhạy cảm ở API nghiệp vụ (chỉ ở báo cáo/AI) | Chính sách trường nhạy cảm dùng chung: DTO serializer che theo quyền (`*.pii.view`) |
| SEC-06 | Trung bình | Chat AI không qua guardrail của Agent OS | Một pipeline guardrail cho mọi lối vào AI |
| SEC-07 | Trung bình | Cache quyền in-process, nhiều instance sẽ trễ thu hồi quyền | Redis + pub/sub invalidation; TTL ngắn |
| SEC-08 | Trung bình | Chưa có SSO (OIDC/SAML) | Thêm khi doanh nghiệp yêu cầu (Azure AD/Google Workspace) – BQ-42 |
| SEC-09 | Trung bình | Mật khẩu dev trong repo (test, e2e) | Testcontainers + mật khẩu sinh ngẫu nhiên; secret scanning trong CI |
| SEC-10 | Trung bình | Không có CI ⇒ không có SAST/SCA/secret scan | GitHub Actions: build, test, CodeQL, `dotnet list package --vulnerable`, `npm audit`, gitleaks |
| SEC-11 | Thấp | Lưu tệp cục bộ, không mã hóa at-rest ở tầng ứng dụng | Kho S3-compatible có SSE; URL tải có chữ ký, hạn ngắn |
| SEC-12 | Thấp | HS256 (khóa đối xứng) | Đủ cho một API; chuyển RS256/ES256 khi có nhiều dịch vụ xác minh token |

## 4. Mô hình phân quyền mục tiêu

```
Quyền hiệu lực(user, permission) = ⋃ RoleAssignment còn hiệu lực
       (Role chứa permission) × (ScopeSet: tập điều kiện trên các chiều)
Chiều phạm vi: Tenant · LegalEntity · Branch · Department · Project · Phase/Subdivision · SalesChannel/Agency · Customer(own) · Owner(own)
```

| Lớp | Cơ chế |
|---|---|
| RBAC | Quyền `module.feature.action` đăng ký trong mã, đồng bộ CSDL (kế thừa) |
| Data-level | Scope Resolver trả **predicate tham số hóa theo từng loại thực thể** (không chỉ Project) – module khai báo thực thể của mình neo vào chiều nào |
| Row-level (CSDL) | RLS tenant + pháp nhân (lớp phòng thủ thứ hai) |
| Field-level | Phân loại trường: `PII`, `FINANCIAL_CONFIDENTIAL`, `PRICING_UNRELEASED`, `LEGAL_CONFIDENTIAL` → che/ẩn theo quyền trên API, xuất tệp, báo cáo, AI |
| Phân tách nhiệm vụ (SoD) | Người lập ≠ người duyệt (kế thừa); thêm ma trận SoD: lập bảng giá ≠ duyệt; lập phiếu thu ≠ xác nhận sao kê; tính hoa hồng ≠ duyệt chi |
| Cổng ngoài | `UserType` = INTERNAL / AGENCY / CUSTOMER / VENDOR / SYSTEM; mỗi loại chỉ gọi được nhóm API của mình; đổi id sang đối tượng không được cấp → 404 |
| Hành động nhạy cảm | Step-up MFA: duyệt HĐ, duyệt giá, hoàn tiền, xuất danh sách khách hàng, xem CCCD đầy đủ, đổi quyền |

Vai trò mẫu đề xuất (tenant tự sửa): Chủ tịch/CEO, CFO, Kế toán trưởng, Kế toán, Thủ quỹ, GĐ Đầu tư, Chuyên viên đầu tư, Pháp chế,
GĐ Dự án, Kỹ sư giám sát, GĐ Kinh doanh, Trưởng nhóm Sale, Sale, Sale Admin, Marketing, CSKH, Đại lý (cổng), Khách hàng (cổng), Kiểm soát nội bộ (chỉ đọc + nhật ký), Quản trị hệ thống (không có quyền nghiệp vụ mặc định).

## 5. Bảo mật AI

| Yêu cầu master prompt §9 | Thiết kế |
|---|---|
| AI chỉ truy cập theo quyền người dùng | Công cụ chạy với `ICurrentUser` của người hỏi; Agent nền có danh tính SYSTEM riêng, quyền tối thiểu |
| Không chia sẻ chéo pháp nhân | Scope Resolver + RLS + ACL RAG; ngữ cảnh client được kiểm tra lại |
| Không đưa bí mật vào log | Log AI lưu đầu vào/ra công cụ đã che PII; không log khóa; cấu hình mức lưu nội dung hội thoại theo tenant |
| Không tiết lộ API key | Khóa mã hóa, không có công cụ nào đọc cấu hình nhà cung cấp |
| Chống prompt injection / tài liệu không tin cậy | Rào dữ liệu, dò mẫu VI/EN, run nghi ngờ → mọi công cụ ghi cần duyệt; tài liệu từ bên ngoài (khách, đại lý, email) gắn nhãn `UNTRUSTED` |
| Kiểm soát tool calling | Policy Engine 10+ luật theo thứ tự (kế thừa) + danh mục cấm cứng mở rộng |
| Giới hạn quyền thực thi, phê duyệt, lịch sử | 5 cấp hành động; Approval Center 4 mắt; `ai.AgentRun/Step/ToolExecution` + AuditLog truy được người yêu cầu → Agent → công cụ → kết quả |
| Customer Service Agent | Xác thực khách hàng (đăng nhập cổng + OTP); công cụ chỉ nhận `CustomerId` từ phiên, **không nhận từ tham số mô hình** |
| Kill switch | Toàn hệ thống / tenant / Agent (kế thừa) |

## 6. Hạ tầng, sao lưu, khôi phục

- HTTPS bắt buộc, HSTS, CSP chặt, cookie `Secure; HttpOnly; SameSite`.
- Mã hóa at-rest: SQL Server TDE; tệp: SSE; sao lưu mã hóa.
- Sao lưu: full hằng ngày + differential + log 15 phút (RPO ≤ 15', RTO ≤ 4h – BQ-51), **diễn tập khôi phục hằng quý** (ConBase có script `restore-test.sql` để kế thừa).
- Nhật ký tập trung (Serilog → Seq/ELK/Loki), giám sát (OpenTelemetry → Prometheus/Grafana), cảnh báo bảo mật.
- Môi trường tách biệt Dev / Test / UAT / Production; dữ liệu production không dùng cho dev (ẩn danh hóa nếu cần).

## 7. Tuân thủ (cần pháp chế xác nhận – BQ-31, BQ-45)

| Văn bản (hiểu biết hiện tại) | Ảnh hưởng thiết kế |
|---|---|
| Quy định về bảo vệ dữ liệu cá nhân (Luật Bảo vệ dữ liệu cá nhân 91/2025/QH15; Nghị định 356/2025/NĐ-CP; xử phạt: Nghị định 330/2026/NĐ-CP – thay Nghị định 13/2023/NĐ-CP từ 01/01/2026, ADR-096) | Đồng ý, mục đích xử lý, quyền của chủ thể dữ liệu, đánh giá tác động, chuyển dữ liệu ra nước ngoài (ảnh hưởng việc gửi dữ liệu cho nhà cung cấp AI nước ngoài) |
| Luật An ninh mạng và văn bản hướng dẫn | Lưu trữ dữ liệu trong nước (ảnh hưởng lựa chọn cloud) |
| Quy định về chứng từ, hóa đơn điện tử, lưu trữ chứng từ kế toán | Thời hạn lưu trữ, không xóa chứng từ – xung đột với yêu cầu xóa dữ liệu cá nhân → cần chính sách |
| Giao dịch điện tử, chữ ký số | Ký HĐ điện tử với khách hàng |

## 8. Kế hoạch kiểm thử bảo mật
- Unit/integration: mỗi endpoint có test vượt quyền (404/403), test tenant/pháp nhân thứ hai.
- Architecture tests: repository không được truy vấn bảng `biz` thiếu predicate tenant (phân tích tĩnh SQL).
- SAST/SCA/secret scan trong CI; DAST (OWASP ZAP) trên môi trường test trước mỗi release.
- Pentest độc lập trước go-live; test AI injection/red-team theo bộ ở AI_ARCHITECTURE §6.
