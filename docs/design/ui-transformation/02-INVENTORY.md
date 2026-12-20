# 02 – Kiểm kê: route, module, API, đối chiếu menu chủ sản phẩm

Nguồn: `web/src/app/router.tsx`, `web/src/shells/internal/navigation.ts`, `web/src/modules/*`, `web/src/modules/*/api*.ts`, commit `b4d6a2a`.
Quy tắc của đợt redesign: **không xóa / đổi URL nào trong bảng §1**; route mới chỉ được thêm.

## 1. Route (116 mục)

"Menu" = mục có trên sidebar nội bộ; "Quyền hiển thị menu" là quyền UX (có một trong các quyền là thấy; máy chủ vẫn kiểm từng request).
Route không có trên menu được mở từ trang khác (chi tiết, liên kết) hoặc là shell cổng ngoài (`/portal` khách hàng – ADR-043, `/agency` đại lý –
ADR-044, `/vendor` nhà cung cấp – ADR-046, mỗi shell có `RequireAuth userType`).

| # | Route | Component | Module | Menu (nhóm › mục) | Quyền hiển thị menu |
|---|---|---|---|---|---|
| 1 | `/` | Navigate → `/app` | - | — |  |
| 2 | `/auth/login` | LoginPage | pages | — |  |
| 3 | `/auth/change-password` | ChangePasswordPage | pages | — |  |
| 4 | `/auth/forgot-password` | ForgotPasswordPage | pages | — |  |
| 5 | `/auth/reset-password` | ResetPasswordPage | pages | — |  |
| 6 | `/portal` | PortalHomePage | customer-portal | — |  |
| 7 | `/portal/help/:slug?` | HelpPage | pages | — |  |
| 8 | `/portal/security` | SecurityPage | pages | — |  |
| 9 | `/portal/tickets` | PortalTicketsPage | customer-portal | — |  |
| 10 | `/portal/tickets/:id` | PortalTicketPage | customer-portal | — |  |
| 11 | `/agency` | AgencyHomePage | agency-portal | — |  |
| 12 | `/agency/help/:slug?` | HelpPage | pages | — |  |
| 13 | `/agency/security` | SecurityPage | pages | — |  |
| 14 | `/agency/deals` | AgencyDealsPage | agency-portal | — |  |
| 15 | `/agency/commission` | AgencyCommissionPage | agency-portal | — |  |
| 16 | `/vendor` | VendorOrdersPage | vendor-portal | — |  |
| 17 | `/vendor/help/:slug?` | HelpPage | pages | — |  |
| 18 | `/vendor/security` | SecurityPage | pages | — |  |
| 19 | `/vendor/orders/:id` | VendorOrderPage | vendor-portal | — |  |
| 20 | `/vendor/invoices` | VendorInvoicesPage | vendor-portal | — |  |
| 21 | `/vendor/invoices/new` | VendorInvoiceSubmitPage | vendor-portal | — |  |
| 22 | `/app` | HomePage | pages | Tổng quan › Trang chủ | (mọi người) |
| 23 | `/app/help/:slug?` | HelpPage | pages | — |  |
| 24 | `/app/security` | SecurityPage | pages | — |  |
| 25 | `/app/projects` | ProjectListPage | project | Dự án & Pháp lý › Dự án | prj.project.view |
| 26 | `/app/projects/:id` | ProjectDetailPage | project | — |  |
| 27 | `/app/inventory` | InventoryPage | property | Sản phẩm & Bảng giá › Bảng hàng | prop.property.view |
| 28 | `/app/inventory/:projectId` | InventoryPage | property | — |  |
| 29 | `/app/properties` | PropertyListPage | property | Sản phẩm & Bảng giá › Danh sách sản phẩm | prop.property.view |
| 30 | `/app/properties/:id` | PropertyDetailPage | property | — |  |
| 31 | `/app/price-lists` | PriceListsPage | property | Sản phẩm & Bảng giá › Bảng giá | prop.pricelist.view |
| 32 | `/app/price-list-versions/:vid` | PriceVersionPage | property | — |  |
| 33 | `/app/sales-gate` | SalesGatePage | legal | Dự án & Pháp lý › Cổng bán hàng | lgl.salesgate.view |
| 34 | `/app/approvals` | ApprovalInboxPage | workflow | Tổng quan › Hộp duyệt | (mọi người) |
| 35 | `/app/cash-flow` | CashFlowPage | reporting | Tài chính – Kế toán › Dòng tiền dự kiến | rpt.dashboard.view |
| 36 | `/app/report-studio` | ReportStudioPage | reporting | Tổng quan › Báo cáo tự thiết kế | rpt.report.view |
| 37 | `/app/dashboards` | DashboardsPage | reporting | Tổng quan › Dashboard động | rpt.report.view |
| 38 | `/app/dashboards/:id` | DashboardPage | reporting | — |  |
| 39 | `/app/targets` | TargetsPage | reporting | Tổng quan › Kế hoạch chỉ tiêu | rpt.target.view |
| 40 | `/app/documents` | DocumentsPage | documents | Tổng quan › Tài liệu | doc.document.view |
| 41 | `/app/delegations` | DelegationsPage | workflow | Tổng quan › Ủy quyền duyệt | (mọi người) |
| 42 | `/app/sales-policies` | SalesPoliciesPage | property | Sản phẩm & Bảng giá › Chính sách bán hàng | prop.salespolicy.view |
| 43 | `/app/promotions` | PromotionsPage | sales | Sản phẩm & Bảng giá › Khuyến mãi & mô phỏng | prop.salespolicy.view |
| 44 | `/app/payment-plans` | PaymentPlansPage | property | Sản phẩm & Bảng giá › Phương thức thanh toán | prop.paymentplan.view |
| 45 | `/app/customers` | CustomersPage | crm | Khách hàng & Bán hàng › Khách hàng | crm.customer.view |
| 46 | `/app/customers/:id` | CustomerDetailPage | crm | — |  |
| 47 | `/app/leads` | LeadsPage | crm | Khách hàng & Bán hàng › Khách tiềm năng (lead) | crm.lead.view |
| 48 | `/app/leads/:id` | LeadDetailPage | crm | — |  |
| 49 | `/app/crm-duplicates` | DuplicatesPage | crm | Khách hàng & Bán hàng › Nghi trùng | crm.duplicate.resolve |
| 50 | `/app/holds` | HoldsPage | sales | Khách hàng & Bán hàng › Giữ chỗ | sal.transaction.view |
| 51 | `/app/transactions` | TransactionsPage | sales | Khách hàng & Bán hàng › Giao dịch | sal.transaction.view |
| 52 | `/app/transactions/:id` | TransactionDetailPage | sales | — |  |
| 53 | `/app/receipts` | ReceiptsPage | collection | Hợp đồng & Thu tiền › Phiếu thu | pay.receipt.view |
| 54 | `/app/receivables` | ReceivablesPage | collection | Hợp đồng & Thu tiền › Công nợ theo đợt | col.schedule.view |
| 55 | `/app/reminders` | RemindersPage | collection | Hợp đồng & Thu tiền › Nhắc hạn thanh toán | col.reminder.send |
| 56 | `/app/late-penalties` | LatePenaltiesPage | collection | Hợp đồng & Thu tiền › Phạt chậm thanh toán | col.penalty.view |
| 57 | `/app/contracts` | ContractsPage | contract | Hợp đồng & Thu tiền › Hợp đồng mua bán | ctr.contract.view |
| 58 | `/app/contracts/:id` | ContractDetailPage | contract | — |  |
| 59 | `/app/contract-templates` | ContractTemplatesPage | contract | Hợp đồng & Thu tiền › Mẫu hợp đồng | ctr.template.view |
| 60 | `/app/signing-authorities` | SigningAuthoritiesPage | contract | Hợp đồng & Thu tiền › Thẩm quyền ký | core.signingauthority.view |
| 61 | `/app/agency` | AgencyPage | agency | Khách hàng & Bán hàng › Đại lý & HĐ phân phối | agy.partner.view,agy.contract.view |
| 62 | `/app/agency-commission` | CommissionPage | agency | Khách hàng & Bán hàng › Hoa hồng đại lý | agy.commission.view |
| 63 | `/app/tickets` | TicketsPage | customer-service | Bàn giao & CSKH › Yêu cầu & khiếu nại (CSKH) | cs.ticket.view |
| 64 | `/app/tickets/:id` | TicketDetailPage | customer-service | — |  |
| 65 | `/app/campaigns` | CampaignsPage | marketing | Khách hàng & Bán hàng › Chiến dịch marketing | mkt.campaign.view |
| 66 | `/app/campaigns/:id` | CampaignDetailPage | marketing | — |  |
| 67 | `/app/gl/accounts` | AccountsPage | accounting | Tài chính – Kế toán › Tài khoản & kỳ kế toán | gl.account.view |
| 68 | `/app/gl/entries` | JournalsPage | accounting | Tài chính – Kế toán › Bút toán | gl.journal.view |
| 69 | `/app/gl/entries/:id` | JournalDetailPage | accounting | — |  |
| 70 | `/app/gl/trial-balance` | TrialBalancePage | accounting | Tài chính – Kế toán › Cân đối thử | gl.journal.view |
| 71 | `/app/gl/auto-posting` | AutoPostingPage | accounting | Tài chính – Kế toán › Hạch toán tự động | gl.journal.view |
| 72 | `/app/fin/payables` | PayablesPage | finance | Tài chính – Kế toán › Công nợ phải trả | fin.payable.view,pur.invoice.record,pur.invoice.review |
| 73 | `/app/fin/payment-requests` | PaymentRequestsPage | finance | Tài chính – Kế toán › Đề nghị thanh toán | fin.payment.view |
| 74 | `/app/fin/cash` | CashAccountsPage | finance | Tài chính – Kế toán › Quỹ & ngân hàng | fin.cash.view |
| 75 | `/app/fin/refunds` | RefundsPage | finance | Tài chính – Kế toán › Hoàn tiền khách hàng | fin.payment.view |
| 76 | `/app/fin/plan-actual` | PlanActualPage | finance | Tài chính – Kế toán › Dòng tiền kế hoạch – thực tế | rpt.dashboard.view |
| 77 | `/app/pur/suppliers` | SuppliersPage | procurement | Thi công & Mua sắm › Nhà cung cấp | pur.supplier.view |
| 78 | `/app/pur/requests` | RequestsPage | procurement | Thi công & Mua sắm › Đề nghị & đơn mua | pur.request.view |
| 79 | `/app/pur/requests/:id` | RequestDetailPage | procurement | — |  |
| 80 | `/app/pur/orders/:id` | OrderDetailPage | procurement | — |  |
| 81 | `/app/bud/budgets` | BudgetsPage | budget | Tài chính – Kế toán › Ngân sách dự án | bud.budget.view |
| 82 | `/app/bud/budgets/:id` | BudgetDetailPage | budget | — |  |
| 83 | `/app/ast/assets` | AssetsPage | asset | Tài chính – Kế toán › Sổ tài sản | ast.asset.view |
| 84 | `/app/ast/assets/:id` | AssetDetailPage | asset | — |  |
| 85 | `/app/ast/depreciation` | DepreciationPage | asset | Tài chính – Kế toán › Khấu hao | ast.asset.view |
| 86 | `/app/ops/milestones` | MilestonesPage | construction | Thi công & Mua sắm › Mốc tiến độ thi công | ops.milestone.view |
| 87 | `/app/land/parcels` | ParcelsPage | land | Dự án & Pháp lý › Sổ thửa đất | land.parcel.view |
| 88 | `/app/ivm/cases` | CasesPage | land | Dự án & Pháp lý › Phương án đầu tư | ivm.case.view |
| 89 | `/app/ivm/cases/:id/analytics` | InvestmentAnalyticsPage | land | — |  |
| 90 | `/app/agency-contracts/:id` | AgencyContractPage | agency | — |  |
| 91 | `/app/checklist-templates` | ChecklistTemplatesPage | handover | Bàn giao & CSKH › Mẫu checklist kiểm tra | hdo.config.manage |
| 92 | `/app/handover-plans` | HandoverPlansPage | handover | Bàn giao & CSKH › Kế hoạch bàn giao | hdo.plan.view |
| 93 | `/app/handover-plans/:id` | HandoverPlanDetailPage | handover | — |  |
| 94 | `/app/handover-items/:id` | HandoverItemPage | handover | — |  |
| 95 | `/app/legal-documents` | LegalDocumentsPage | legal | Dự án & Pháp lý › Giấy tờ pháp lý | lgl.document.view |
| 96 | `/app/legal-document-types` | LegalDocumentTypesPage | legal | Dự án & Pháp lý › Loại giấy tờ pháp lý | lgl.doctype.manage |
| 97 | `/app/property-types` | PropertyTypesPage | property | Sản phẩm & Bảng giá › Loại sản phẩm | prop.propertytype.manage |
| 98 | `/app/admin/legal-entities` | LegalEntitiesPage | admin | Quản trị hệ thống › Pháp nhân | core.legalentity.view |
| 99 | `/app/admin/audit-log` | AuditLogPage | admin | Quản trị hệ thống › Nhật ký hoạt động | core.audit.view |
| 100 | `/app/admin/users` | UsersPage | admin | Quản trị hệ thống › Người dùng | core.user.view |
| 101 | `/app/admin/roles` | RolesPage | admin | Quản trị hệ thống › Vai trò & quyền | core.role.view |
| 102 | `/app/admin/rules` | RulesPage | admin | Quản trị hệ thống › Quy tắc nghiệp vụ | core.rule.view |
| 103 | `/app/admin/custom-fields` | CustomFieldsPage | admin | Quản trị hệ thống › Trường dữ liệu tuỳ chỉnh | core.customfield.manage |
| 104 | `/app/admin/catalogues` | CataloguesPage | admin | Quản trị hệ thống › Danh mục | core.catalogue.manage |
| 105 | `/app/admin/formulas` | FormulasPage | admin | Quản trị hệ thống › Công thức tính | core.formula.view |
| 106 | `/app/admin/admin-units` | AdminUnitsPage | admin | Quản trị hệ thống › Đơn vị hành chính | core.adminunit.import |
| 107 | `/app/hr/org` | OrgChartPage | hr | Quản trị hệ thống › Sơ đồ tổ chức | hr.org.view |
| 108 | `/app/admin/workflows` | WorkflowsPage | admin | Quản trị hệ thống › Quy trình phê duyệt | wf.definition.view |
| 109 | `/app/admin/ai` | AiAdminPage | admin | Quản trị hệ thống › Trí tuệ nhân tạo (AI) | ai.usage.view,ai.datapolicy.manage,ai.prompt.manage |
| 110 | `/app/admin/ai/eval` | AiEvalPage | admin | — |  |
| 111 | `/app/admin/api-keys` | ApiKeysPage | admin | Quản trị hệ thống › Khoá API đối tác | core.apiclient.manage |
| 112 | `/app/admin/messaging` | MessagingPage | admin | Quản trị hệ thống › SMS / Zalo OA | core.messaging.manage |
| 113 | `/app/admin/automations` | AutomationsPage | admin | Quản trị hệ thống › Tự động hoá tin nhắn | core.messaging.manage |
| 114 | `/app/admin/automation-rules` | AutomationRulesPage | admin | Quản trị hệ thống › Quy tắc tự động hoá | automation.rule.view |
| 115 | `/app/*` | NotFoundPage | pages | — |  |
| 116 | `*` (ngoài shell) | NotFoundPage | pages | — |  |

Ghi chú route:
- Không có trang chi tiết thửa đất (`/app/land/parcels/:id`) dù API `GET /land/parcels/{id}` đã có – sửa/xác minh làm trực tiếp trên danh sách. Redesign có thể **thêm** route chi tiết (frontend, dùng API sẵn có).
- `/app/admin/ai/eval`, `/app/price-list-versions/:vid`, `/app/gl/entries/:id`, `/app/pur/orders/:id`, `/app/agency-contracts/:id`, `/app/handover-items/:id`, `/app/ivm/cases/:id/analytics` chỉ vào được qua liên kết – shell mới cần breadcrumb để người dùng biết vị trí.
- Slot mở rộng (`registerSlot('sales.transaction.detail', …)`): lịch thanh toán, hợp đồng, đổi phương thức thanh toán, bàn giao gắn vào chi tiết giao dịch – phải giữ.

## 2. Module web

| Module | Trang (`pages/*.tsx`) | Tệp TSX | Dòng TS/TSX | Tệp test | Route chính |
|---|---|---|---|---|---|
| accounting | 6 | 6 | 555 | 1 | `/app/gl/*` |
| admin | 21 | 21 | 4 820 | 12 | `/app/admin/*` |
| agency | 6 | 6 | 1 684 | 2 | `/app/agency`, `/app/agency-commission`, `/app/agency-contracts/:id` |
| agency-portal | 3 | 3 | 210 | 1 | `/agency/*` |
| asset | 4 | 4 | 380 | 1 | `/app/ast/*` |
| assistant | 0 (panel) | 1 | 237 | 1 | panel trên topbar |
| budget | 3 | 3 | 252 | 1 | `/app/bud/*` |
| collection | 6 | 6 | 1 218 | 3 | `/app/receipts`, `/receivables`, `/reminders`, `/late-penalties` |
| construction | 1 | 1 | 141 | 1 | `/app/ops/milestones` |
| contract | 8 | 8 | 1 593 | 3 | `/app/contracts*`, `/contract-templates`, `/signing-authorities` |
| crm | 8 | 8 | 1 524 | 4 | `/app/customers*`, `/leads*`, `/crm-duplicates` |
| customer-portal | 3 | 3 | 308 | 1 | `/portal/*` |
| customer-service | 3 | 3 | 341 | 1 | `/app/tickets*` |
| documents | 2 | 2 | 290 | 1 | `/app/documents` |
| finance | 6 | 6 | 939 | 2 | `/app/fin/*` |
| handover | 8 | 8 | 1 595 | 3 | `/app/handover-*`, `/checklist-templates` |
| hr | 1 | 1 | 353 | 1 | `/app/hr/org` |
| land | 6 | 6 | 786 | 3 | `/app/land/parcels`, `/app/ivm/*` |
| legal | 3 | 3 | 920 | 0 | `/app/legal-documents`, `/legal-document-types`, `/sales-gate` |
| marketing | 3 | 3 | 287 | 1 | `/app/campaigns*` |
| procurement | 6 | 6 | 614 | 1 | `/app/pur/*` |
| project | 4 | 4 | 743 | 1 | `/app/projects*` |
| property | 10 | 10 | 3 195 | 4 | `/app/inventory*`, `/properties*`, `/price-lists`, `/sales-policies`, `/payment-plans`, `/property-types` |
| reporting | 7 | 17 | 2 708 | 6 | `/app/report-studio`, `/dashboards*`, `/targets`, `/cash-flow` |
| sales | 7 | 7 | 1 324 | 3 | `/app/holds`, `/transactions*`, `/promotions` |
| vendor-portal | 5 | 5 | 345 | 1 | `/vendor/*` |
| workflow | 2 | 2 | 380 | 0 | `/app/approvals`, `/delegations` |

Ngoài module: `pages/` (đăng nhập, mật khẩu, trợ giúp, bảo mật, 404 – 388 dòng), `domain-ui/` (1 491), `design-system/` (1 150), `shells/` (385), `platform/` (1 412).

## 3. Nhóm API mà web gọi (`/api/v1/…`)

| Tiền tố | Miền (module backend) | Module web dùng |
|---|---|---|
| `/auth/*`, `/security/step-up`, `/core/me`, `/me/notifications` | Platform.Identity / Notifications | platform, shells, pages |
| `/core/users`, `/roles`, `/permissions`, `/legal-entities`, `/rules`, `/custom-fields`, `/catalogues`, `/formulas`, `/admin-units`, `/audit-log`, `/api-clients`, `/messaging`, `/automations`, `/signing-authorities`, `/portal-users`, `/user-directory` | Platform (core) | admin, contract, hr, workflow, property, domain-ui |
| `/automation/*` | Platform automation | admin |
| `/wf/definitions`, `/tasks`, `/instances`, `/delegations`, `/document-types`, `/documents` | Platform.Workflow | workflow, admin |
| `/doc/documents`, `/doc/share-links` | Platform.Documents | documents, procurement, domain-ui |
| `/ai/chat`, `/ai/conversations`, `/ai/drafts`, `/ai/admin` | Platform.AI | assistant, admin, domain-ui |
| `/prj/projects` (+ phases, subdivisions) | Project | project và hầu hết module (bộ chọn dự án) |
| `/prop/properties`, `/inventory`, `/price-lists`, `/price-list-versions`, `/sales-policies`, `/payment-plan-templates`, `/property-types`, `/status-catalog` | Property | property, sales, contract |
| `/land/parcels`, `/ivm/cases`, `/ivm/analytics` | Land | land |
| `/lgl/legal-documents`, `/document-types`, `/subdivisions`, `/sales-gate-checks`, `/sales-gate-decisions` | Legal | legal |
| `/crm/customers`, `/leads`, `/opportunities`, `/activities`, `/consents`, `/duplicates` | Crm | crm, sales, customer-service |
| `/sal/holds`, `/transactions`, `/quotations`, `/deposits`, `/cancellations`, `/swaps`, `/promotions` | Sales | sales |
| `/ctr/contracts`, `/templates`, `/documents`, `/document-fields`, `/payment-method-changes`, `/settings` | Contract | contract |
| `/pay/receipts`, `/pay/allocations`, `/col/schedules`, `/installments`, `/reminders`, `/penalties` | Collection | collection, property |
| `/agy/partners`, `/contracts`, `/allocations`, `/commission` | Agency | agency, sales |
| `/hdo/*` (plans, items, inspections, defects, minutes, checklist-templates, …) | Handover | handover |
| `/cs/tickets` | CustomerService | customer-service |
| `/mkt/campaigns`, `/mkt/costs` | Marketing | marketing, crm |
| `/ops/milestones` | Construction | construction |
| `/pur/*` (requests, orders, suppliers, supplier-invoices, supplier-bank-changes) | Procurement | procurement, finance |
| `/bud/budgets`, `/cost-codes`, `/projects` | Budget | budget |
| `/fin/*` (payables, payment-requests, payments, cash-accounts, statements, statement-lines, refunds, settings) | Finance | finance |
| `/gl/*` (accounts, periods, entries, auto-entries, posting-rules, trial-balance) | Accounting | accounting |
| `/ast/assets`, `/depreciation-runs` | Asset | asset |
| `/hr/departments`, `/employees`, `/positions` | Hr | hr |
| `/rpt/dashboard`, `/dashboards`, `/studio`, `/targets`, `/cash-flow`, `/settings` | Reporting | reporting, pages/HomePage |
| `/customer/me`, `/agency/me`, `/agency/units`, `/vendor/me`, `/*/help` | Cổng ngoài | customer-portal, agency-portal, vendor-portal |

**Không có** nhóm API nào trả hình học, ô bản đồ (tile), tìm kiếm toàn văn tài liệu, đăng ký quy hoạch hay sổ chủ sở hữu/người sử dụng đất.

## 4. Đối chiếu menu chủ sản phẩm yêu cầu

| Mục yêu cầu | Hiện có (route) | Mức đáp ứng | Cần gì |
|---|---|---|---|
| Dashboard | `/app` (HomePage + dashboard chọn làm trang chủ), `/app/dashboards`, `/app/targets` | Có | Redesign trang chủ (KPI, việc cần duyệt, cảnh báo pháp lý sắp hết hạn – dữ liệu đã có) |
| Tổng quan bản đồ | — | **CHƯA CÓ (cần backend)** | CR-UI-001. Trước khi có: trang mới hiển thị tổng hợp **theo đơn vị hành chính** (dự án `ProvinceCode/WardCode`, thửa `ProvinceCode/CommuneCode`) + empty state "chưa có dữ liệu hình học" – không vẽ bản đồ |
| Quản lý quỹ đất | `/app/land/parcels`, `/app/ivm/cases`, `/app/ivm/cases/:id/analytics` | Một phần | Màn tổng hợp quỹ đất (tổng diện tích theo tình trạng pháp lý / tỉnh / dự án) tính từ API thửa hiện có – frontend được; nếu số thửa lớn cần API tổng hợp (ghi trong CR-UI-001 §phạm vi phụ) |
| Quản lý thửa đất | `/app/land/parcels` | Có (danh sách + sửa + xác minh hai người) | Thêm route chi tiết `/app/land/parcels/:id` (API sẵn có) |
| Quy hoạch | Gián tiếp: `/app/legal-documents` với loại giấy tờ nhóm `PLANNING` (`lgl.LegalDocumentType.Category`) | Một phần (chỉ văn bản) | **CHƯA CÓ** sổ chỉ tiêu quy hoạch – CR-UI-002. Tạm: lối tắt lọc văn bản pháp lý nhóm Quy hoạch |
| Hồ sơ pháp lý | `/app/legal-documents`, `/app/legal-document-types`, `/app/sales-gate`; GCN của thửa (`CertificateDocumentId`) | Có | Redesign |
| Dự án bất động sản | `/app/projects`, `/app/projects/:id`, `/app/inventory`, `/app/properties`, bảng giá, chính sách… | Có | Redesign |
| Chủ sở hữu | Gián tiếp: pháp nhân sở hữu thửa (`LegalEntityId`), khách hàng (`/app/customers`), bên giao dịch `sal.TransactionParty` (BUYER/CO_BUYER, `OwnershipPct`) | **CHƯA CÓ** sổ chủ sở hữu / người sử dụng đất | CR-UI-003 |
| Giao dịch | `/app/holds`, `/app/transactions`, `/app/transactions/:id` | Có | Redesign |
| Hợp đồng | `/app/contracts*`, `/app/contract-templates`, `/app/signing-authorities`, `/app/agency-contracts/:id` | Có | Redesign |
| Tài liệu | `/app/documents` (tìm theo tiêu đề) | Có, tìm kiếm hạn chế | OCR/toàn văn: CR-UI-004 |
| Báo cáo | `/app/report-studio`, `/app/dashboards`, `/app/cash-flow`, `/app/fin/plan-actual`, `/app/gl/trial-balance` | Có | Gom nhóm |
| AI Intelligence | Panel trợ lý (topbar), nút "Hỏi AI" theo ngữ cảnh, `/app/admin/ai`, `/app/admin/ai/eval`, phân tích phương án đầu tư | Có (không có trang riêng) | Có thể **thêm** trang hub AI (lịch sử hội thoại qua `/ai/conversations` sẵn có) – frontend |
| Administration | 16 mục nhóm Quản trị hệ thống | Có | Kiểu "Settings" |

## 5. Kiến trúc thông tin đề xuất (giữ 100% route)

Thứ tự theo menu chủ sản phẩm; module mở rộng (tài chính, kế toán, mua sắm, nhân sự, bàn giao, CSKH, marketing, đại lý…) được giữ và đặt vào nhóm
phù hợp. Mục **(mới)** chỉ là route mới thêm, không thay route cũ. Mỗi mục vẫn giữ `perms` hiện tại.

| # | Nhóm mới | Mục (route) |
|---|---|---|
| 1 | Tổng quan | Dashboard `/app` · Hộp duyệt `/app/approvals` · Ủy quyền duyệt `/app/delegations` |
| 2 | Bản đồ & Quỹ đất | Tổng quan bản đồ **(mới, GIS – empty state đến khi có CR-UI-001)** · Quỹ đất **(mới, tổng hợp)** · Sổ thửa đất `/app/land/parcels` · Phương án đầu tư `/app/ivm/cases` · Quy hoạch **(mới – văn bản nhóm PLANNING; sổ chỉ tiêu chờ CR-UI-002)** |
| 3 | Pháp lý & Tài liệu | Hồ sơ pháp lý `/app/legal-documents` · Cổng bán hàng `/app/sales-gate` · Tài liệu `/app/documents` · Loại giấy tờ `/app/legal-document-types` |
| 4 | Dự án & Sản phẩm | Dự án `/app/projects` · Bảng hàng `/app/inventory` · Danh sách sản phẩm `/app/properties` · Bảng giá `/app/price-lists` · Chính sách bán hàng `/app/sales-policies` · Khuyến mãi `/app/promotions` · Phương thức thanh toán `/app/payment-plans` · Loại sản phẩm `/app/property-types` |
| 5 | Khách hàng & Chủ sở hữu | Khách hàng `/app/customers` · Khách tiềm năng `/app/leads` · Nghi trùng `/app/crm-duplicates` · Chủ sở hữu **(mới – chờ CR-UI-003)** · Chiến dịch marketing `/app/campaigns` |
| 6 | Giao dịch & Hợp đồng | Giữ chỗ `/app/holds` · Giao dịch `/app/transactions` · Hợp đồng `/app/contracts` · Phiếu thu `/app/receipts` · Công nợ theo đợt `/app/receivables` · Nhắc hạn `/app/reminders` · Phạt chậm TT `/app/late-penalties` · Mẫu hợp đồng `/app/contract-templates` · Thẩm quyền ký `/app/signing-authorities` |
| 7 | Đại lý & Phân phối | Đại lý & HĐ phân phối `/app/agency` · Hoa hồng đại lý `/app/agency-commission` |
| 8 | Vận hành dự án | Mốc thi công `/app/ops/milestones` · Đề nghị & đơn mua `/app/pur/requests` · Nhà cung cấp `/app/pur/suppliers` · Kế hoạch bàn giao `/app/handover-plans` · Mẫu checklist `/app/checklist-templates` · Yêu cầu & khiếu nại (CSKH) `/app/tickets` |
| 9 | Tài chính – Kế toán | 13 mục hiện có giữ nguyên (`/app/gl/*`, `/app/fin/*`, `/app/cash-flow`, `/app/bud/budgets`, `/app/ast/*`) |
| 10 | Báo cáo | Báo cáo tự thiết kế `/app/report-studio` · Dashboard động `/app/dashboards` · Kế hoạch chỉ tiêu `/app/targets` |
| 11 | AI Intelligence | Trợ lý AI **(mới – trang hub, dùng API hội thoại sẵn có)** · Trí tuệ nhân tạo (quản trị) `/app/admin/ai` (vẫn theo quyền `ai.*`) |
| 12 | Quản trị hệ thống | 15 mục còn lại của nhóm Quản trị (người dùng, vai trò, pháp nhân, nhật ký, quy tắc, trường tùy chỉnh, danh mục, công thức, đơn vị hành chính, sơ đồ tổ chức, quy trình, tự động hoá ×2, SMS/Zalo, khoá API) |

Lưu ý cho Agent 05 (shell): nhóm đổi tên/đổi chỗ phải cập nhật `navigation.test.ts`, khóa `localStorage` `landcore-menu-open` (nhóm cũ đã lưu không
còn → mặc định mở nhóm của trang hiện tại), và `userGuides.test.ts` (mỗi nhãn menu phải có trong hướng dẫn). Mục "(mới)" chưa có dữ liệu phải hiện
empty state trung thực, không dữ liệu mẫu.
