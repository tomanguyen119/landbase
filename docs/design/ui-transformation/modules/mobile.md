# Mobile & Field Experience (wave 2, agent `mobile`)

Scope: handover (hdo), customer service (cs), customer / agency / vendor portals and their shells, plus the "Vị trí của tôi" GPS control in the map workspace.
Frontend only: no API calls, payloads, query keys, permission checks, routes or validation rules were changed.

## Screens migrated

| File | Before → after |
|---|---|
| `shells/customer/PortalShell.tsx` (new) | – → shared portal shell: glass `TopbarFrame` + `LogoMark`, top nav on ≥640 px, `MobileTabBar` on phones, theme menu, help, logout |
| `shells/customer/CustomerShell.tsx` | hand-rolled header → `PortalShell` (same 3 destinations) |
| `shells/agency/AgencyShell.tsx` | hand-rolled header → `PortalShell` (same 4 destinations) |
| `shells/vendor/VendorShell.tsx` | hand-rolled header → `PortalShell` (same 3 destinations) |
| `handover/pages/HandoverPlansPage.tsx` | raw table + inputs → PageHeader, FilterBar/Select, DataTable (row click/keyboard), Pagination, DS dialog fields, toast |
| `handover/pages/HandoverPlanDetailPage.tsx` | raw table → DataTable (desktop) / tappable unit cards (phone), sticky ActionBar on phones |
| `handover/pages/HandoverItemPage.tsx` | `window.confirm`/`window.prompt` → `useConfirm`; actions in PageHeader (desktop) / ActionBar (phone); one-column dialogs; toasts |
| `handover/pages/InspectionCard.tsx` | table form → cards grouped by area, big result toggles, progress counter, camera capture, `useConfirm` for cancel/complete |
| `handover/pages/DefectsCard.tsx` | raw table → DataTable + Badge; photo fields → PhotoPicker (camera + files) |
| `handover/pages/ChecklistTemplatesPage.tsx` | raw lists → FilterBar, DataTable, Badge, DS inputs; editor grid kept as table |
| `handover/pages/shared.tsx` | custom status pill → DS `Badge` tones |
| `customer-service/pages/TicketsPage.tsx` | raw filters/table → FilterBar (chips, result count), DataTable, DS dialog |
| `customer-service/pages/TicketDetailPage.tsx` | `window.prompt`/`confirm` → `useConfirm`; ActionBar on phones; DS fields; toasts |
| `customer-service/pages/shared.tsx` | status/overdue pills → `Badge` |
| `customer-portal/pages/PortalHomePage.tsx` | raw tables → DataTable (numbers `num`, right-aligned); handover cards with Badge |
| `customer-portal/pages/PortalTicketsPage.tsx` | raw list/form → tappable list, DS fields, toast with ticket no. |
| `customer-portal/pages/PortalTicketPage.tsx` | plain log → chat-style bubbles, Textarea, toast |
| `agency-portal/pages/AgencyHomePage.tsx`, `AgencyDealsPage.tsx` | raw tables/checkbox → DataTable, Badge, Switch |
| `agency-portal/pages/AgencyCommissionPage.tsx` | inline statement block → Drawer (size lg) with Confirm/Dispute in footer |
| `vendor-portal/pages/*` | raw tables/inputs → DataTable, Badge, Select/Input numeric/DatePicker/Textarea, toasts |
| `gis/components/LocateControl.tsx`, `gis/geo/locate.ts` (new), `MapWorkspacePage.tsx`, `maplibreEngine.ts` | – → "Vị trí của tôi" button (geolocation only on tap), accuracy circle + point layers, location panel, Vietnamese error messages |

## Local components proposed for promotion to the design system

- `shells/customer/PortalShell.tsx` – external-user shell (top nav + phone tab bar).
- `handover/components/FieldKit.tsx`:
  - `ActionBar` – sticky bottom toolbar sitting above the `MobileTabBar`;
  - `PhotoPicker` – "Chụp ảnh" (`capture="environment"`) + "Chọn tệp" with a removable file list;
  - `ToggleGroup` – radio group rendered as 44 px toggles with tones.
- `customer-service/components/ActionBar.tsx` – a copy of `ActionBar` (modules must not import each other); delete it once promoted.
- `vendor-portal/pages/VendorInvoicesPage.tsx` `primaryLinkCls` – a link styled as a primary button (DS `Button` has no `as` link variant).

## Not migrated and why

- `deploy/**` Permissions-Policy: still `geolocation=()` (nginx `headers-web.conf.template:12`, IIS `web.config:153`), not owned. Until it becomes `geolocation=(self)`, the GPS control shows the "policy" message.
- Checklist template editor grid stays a wide table (min-width 60 rem, horizontal scroll): it is an office task with many columns per row.
- `HandoverCard` and the domain-ui `LineTable` / `CmStatus` were not touched (minor or not owned).
- File inputs in Prepare / Notify / Minutes dialogs have no camera capture: they take documents (scans, PDF), not field photos.

## Open business questions

1. Approve the deploy change `Permissions-Policy: geolocation=(self)` so field staff can use "Vị trí của tôi".
2. Phone cameras may produce HEIC on iOS (Safari usually converts to JPEG on upload). Defect photos accept `.png,.jpg,.jpeg` only. Should the server accept HEIC?
3. Should the field location be saved to a defect or inspection? This is not done now: the location never leaves the device. It would need an API change request.
