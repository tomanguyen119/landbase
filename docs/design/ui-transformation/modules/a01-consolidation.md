# Wave 3 – Agent 01: hợp nhất thành phần vào design system

Mục tiêu: wave 2 phải chép thành phần vào từng module vì module không được import lẫn nhau (`web/src/architecture.test.ts`).
Wave 3 đưa các bản sao giống nhau về `web/src/design-system` (chung, chỉ dùng token, không import module / nghiệp vụ), thay chỗ dùng và xoá bản sao.
Không đổi API, route, quyền, backend hay dữ liệu; không thêm màu cứng.

## Thành phần đã đưa lên design system

| Thành phần (design-system) | Bản sao đã xoá | Ghi chú |
|---|---|---|
| `LedgerTable.tsx` (`LedgerTable`, `LedgerColumn`, `LedgerGroup`, `LedgerSummary`, `LedgerTableProps`) | `modules/{accounting,asset,budget,finance,procurement}/components/LedgerTable.tsx` (5 bản giống hệt từng byte), `modules/accounting/components/LedgerTable.test.tsx` | Test chuyển sang `design-system/LedgerTable.test.tsx`; bỏ test "các bản sao phải giống nhau" vì không còn bản sao. |
| `ButtonLink.tsx` (`ButtonLink`, `ButtonLinkVariant`) | `modules/{project,property}/components/ButtonLink.tsx` | Giống hệt (chỉ khác chú thích). |
| `ContactCard.tsx` (`ContactCard`, `PersonCell`, `ContactLine`) | `modules/{crm,agency}/components/ContactCard.tsx` | Không chứa nghiệp vụ nên vào design-system (không phải domain-ui). `PartnerCell({ name, code })` của agency = `PersonCell({ name, sub: code })`. |
| `ActionBar.tsx` | `modules/customer-service/components/ActionBar.tsx`, `ActionBar` trong `modules/handover/components/FieldKit.tsx` | Thêm prop `testId` để giữ `data-testid` cũ (`cs-action-bar`, `hdo-action-bar`) mà test đang dùng. |
| `PhotoPicker.tsx`, `ToggleGroup.tsx` | phần còn lại của `modules/handover/components/FieldKit.tsx` (xoá cả tệp) | Chỉ có một bản (handover) nhưng wave 2 đã đề xuất đưa lên; khoá i18n mới `ds.photo.*` (cùng chữ với `hdo.mobile.*`). |
| `ChartCard.tsx` (`ChartCard`, `ChartCardHeader`, `chartCardCls`) | `modules/reporting/components/ChartCard.tsx` | Một bản, wave 2 đề xuất; khoá i18n mới `ds.chart.showTable` / `ds.chart.showChart` (cùng chữ với `dashboards.*`). |
| `DetailSection.tsx` (`DetailSection`, `DetailRows`, `SourceNote`) | `modules/land/components/DetailSection.tsx` | `NoData` có chữ nghiệp vụ (`land.detail.noData`) nên ở lại module: `modules/land/components/NoData.tsx`. Id tiêu đề nay dùng `useId()` (không trùng khi có hai ngăn kéo). |
| `Timeline.tsx` (`Timeline`, `TimelineItem`, `TimelineTone`) | đánh dấu / đường kẻ tự vẽ trong `legal/components/DocumentTimeline.tsx`, `sales/components/TransactionTimeline.tsx`, `TrailStep` trong `contract/pages/ContractDetailPage.tsx`, `PhaseTimeline` trong `project/pages/ProjectDetailPage.tsx` | Hai biến thể: `dot` (lịch sử dày) và `icon` (mốc pháp lý). Bọc mỏng còn lại trong legal / sales vì chúng ánh xạ dữ liệu nghiệp vụ (`timelineEvents`, trạng thái giao dịch); contract và project dùng trực tiếp. |

Bổ sung khác:

- `Confirm.tsx`: `PromptOptions.minLength` (tuỳ chọn). Nút xác nhận bị khoá khi văn bản (đã trim) ngắn hơn; gợi ý `ds.prompt.minLength` và lỗi `ds.prompt.tooShort` gắn bằng `aria-describedby`. Không có provider (fallback `window.prompt`): câu trả lời quá ngắn được coi là huỷ (`null`). Test trong `Confirm.test.tsx`.
- Ô KPI tự viết `Kpi` trong `modules/land/components/LandBankOverview.tsx` nay dùng `DashboardWidget` (giữ nhãn, giá trị, dòng phụ).
- `inputCls`: `domain-ui/CustomFieldsSection.tsx` dùng `FormField` (nhãn, dấu bắt buộc, gợi ý, lỗi, id) + `controlCls` + `Checkbox`; dấu bắt buộc chỉ hiển thị, không thêm `required` gốc nên kiểm tra vẫn qua `validateDraft` và thông báo máy chủ như cũ. `admin/AdminUnitsPage` (lọc loại thay đổi) → `Select hideLabel`; `admin/CustomFieldsPage` (mã / nhãn tuỳ chọn) → `Input hideLabel`.
- Gallery (`design-system/Gallery.tsx`): mục "Sổ, dòng thời gian, thẻ liên hệ" có LedgerTable, Timeline (hai biến thể), DetailSection, ContactCard, ChartCard, ToggleGroup, PhotoPicker (số liệu mẫu ghi rõ "mẫu").
- `docs/design/ui-transformation/10-DESIGN-SYSTEM.md` §4: thêm các dòng thành phần mới.
- Test: `design-system/promoted.test.tsx` (ButtonLink, ActionBar, ContactCard / PersonCell, DetailSection, ChartCard, Timeline, ToggleGroup, PhotoPicker), `LedgerTable.test.tsx`, `Confirm.test.tsx`, `Gallery.test.tsx` (thêm kiểm tra các mục mới).

## Còn để trùng / chưa làm (và lý do)

- **ButtonLink và ActionBar không có trong Gallery.** Gallery không nằm trong Router (ButtonLink cần Router; bọc MemoryRouter sẽ lỗi khi gallery được gắn vào ứng dụng); ActionBar là thanh dính đáy chỉ dùng trên điện thoại. Cả hai có test riêng.
- **`inputCls` còn lại** (~70 chỗ): `modules/admin/pages/*` (AutomationRulesPage 33, FormulasPage, FormulaBuilder, FormulaSimulatorPanel, RulesPage, CataloguesPage) và `modules/agency/pages/PolicyEditor.tsx`. Đó là bí danh của `controlCls` của design system (đã theo token), dùng trong trình soạn quy tắc / công thức dạng dòng, `select multiple`, ô nằm trong `<label>` có sẵn — đổi sang `Input` / `Select` sẽ lồng nhãn hoặc đổi bố cục, không "đơn giản" theo yêu cầu. Nên làm cùng chủ sở hữu admin / agency.
- **Thành phần GIS** (`modules/gis/**`, ví dụ phần thông tin thửa của bản đồ) không được chạm (agent khác giữ); `DetailSection` mới có cùng bố cục, GIS có thể chuyển sang sau.
- **`FileDropzone`** đã nằm sẵn ở `platform/documents/FileDropzone.tsx` và được dùng chung — không trùng.
- **Chỉ có một bản, chưa đưa lên:** `MetricTile` (`modules/marketing/pages/shared.tsx`, ô số dày hơn `DashboardWidget`), nhóm danh sách kiểu Settings (`modules/admin/components/Settings.tsx`), `PortalShell` (`shells/customer`). Chưa có bản thứ hai nên chưa cần hợp nhất.
- **Khoá i18n cũ** (`hdo.mobile.takePhoto`…, `dashboards.showTable`…) được giữ nguyên (chỉ thêm khoá, không xoá) — `dashboards.*` vẫn được `reporting/dashboards/widgets.tsx` dùng.
- **Khác biệt hiển thị nhỏ** do hợp nhất: dòng thời gian của hợp đồng nay hiện "người · thời điểm" ở dòng chú thích dưới nhãn (trước đây cùng dòng); giai đoạn dự án và lịch sử giao dịch dùng cùng đánh dấu chấm với đường nối giữa các bước.
