import { lazy } from 'react';
import { createBrowserRouter, Navigate } from 'react-router';
import { registerSlot } from '../platform/extensions/slots';
import { ChangePasswordPage } from '../pages/ChangePasswordPage';
import { LoginPage } from '../pages/LoginPage';
import { ForgotPasswordPage, ResetPasswordPage } from '../pages/PasswordResetPages';
import { RequireAuth } from './RequireAuth';
import { RouteError } from './RouteError';

/** 08 §8.2: route modules are lazy chunks; the internal shell is its own chunk. Only the sign-in path (login, change / forgot / reset password)
 * is in the entry chunk; the home dashboard and the 404 page are lazy too (wave 3 performance, see 20-PERFORMANCE-REPORT.md). The customer (/portal, ADR-043) agency (/agency, ADR-044) and vendor (/vendor, ADR-046) portals have their own shells. */
// Cross-module panels are plugged in here, never imported by the modules themselves (08 §8.1).
registerSlot('sales.transaction.detail',
  lazy(async () => ({ default: (await import('../modules/collection/pages/PaymentScheduleCard')).PaymentScheduleCard })));
registerSlot('sales.transaction.detail', lazy(async () => ({ default: (await import('../modules/contract/pages/ContractCard')).ContractCard })));
// ADR-090: change of payment method (before signing: new quotation; after signing: amendment)
registerSlot('sales.transaction.detail',
  lazy(async () => ({ default: (await import('../modules/contract/pages/PaymentMethodChange')).PaymentMethodChangeCard })));
registerSlot('sales.transaction.detail', lazy(async () => ({ default: (await import('../modules/handover/pages/HandoverCard')).HandoverCard })));
// Inventory board: hold the picked unit (M09), prefilled; the server still checks availability.
registerSlot('property.unit.actions', lazy(async () => ({ default: (await import('../modules/sales/pages/UnitHoldAction')).UnitHoldAction })));

const notFound = async () => ({ Component: (await import('../pages/NotFoundPage')).NotFoundPage });

export const router = createBrowserRouter([
  { path: '/', element: <Navigate to="/app" replace /> },
  { path: '/auth/login', element: <LoginPage /> },
  { path: '/auth/change-password', element: <ChangePasswordPage /> },
  { path: '/auth/forgot-password', element: <ForgotPasswordPage /> },
  { path: '/auth/reset-password', element: <ResetPasswordPage /> },
  // ADR-128: phone-side confirmation of a QR sign-in (the computer's QR opens it); signs in first when needed.
  { path: '/qr-login', lazy: async () => ({ Component: (await import('../pages/QrApprovePage')).QrApprovePage }) },
  {
    path: '/portal',
    element: <RequireAuth userType="CUSTOMER" />,
    errorElement: <RouteError />,
    children: [
      {
        lazy: async () => ({ Component: (await import('../shells/customer/CustomerShell')).CustomerShell }),
        children: [
          { index: true, lazy: async () => ({ Component: (await import('../modules/customer-portal/pages/PortalHomePage')).PortalHomePage }) },
          { path: 'help/:slug?', lazy: async () => ({ Component: (await import('../pages/HelpPage')).HelpPage }) },
          { path: 'security', lazy: async () => ({ Component: (await import('../pages/SecurityPage')).SecurityPage }) },
          { path: 'tickets', lazy: async () => ({ Component: (await import('../modules/customer-portal/pages/PortalTicketsPage')).PortalTicketsPage }) },
          { path: 'tickets/:id', lazy: async () => ({ Component: (await import('../modules/customer-portal/pages/PortalTicketPage')).PortalTicketPage }) },
        ],
      },
    ],
  },
  {
    path: '/agency',
    element: <RequireAuth userType="AGENCY" />,
    errorElement: <RouteError />,
    children: [
      {
        lazy: async () => ({ Component: (await import('../shells/agency/AgencyShell')).AgencyShell }),
        children: [
          { index: true, lazy: async () => ({ Component: (await import('../modules/agency-portal/pages/AgencyHomePage')).AgencyHomePage }) },
          { path: 'help/:slug?', lazy: async () => ({ Component: (await import('../pages/HelpPage')).HelpPage }) },
          { path: 'security', lazy: async () => ({ Component: (await import('../pages/SecurityPage')).SecurityPage }) },
          { path: 'deals', lazy: async () => ({ Component: (await import('../modules/agency-portal/pages/AgencyDealsPage')).AgencyDealsPage }) },
          { path: 'commission', lazy: async () => ({ Component: (await import('../modules/agency-portal/pages/AgencyCommissionPage')).AgencyCommissionPage }) },
        ],
      },
    ],
  },
  {
    path: '/vendor',
    element: <RequireAuth userType="VENDOR" />,
    errorElement: <RouteError />,
    children: [
      {
        lazy: async () => ({ Component: (await import('../shells/vendor/VendorShell')).VendorShell }),
        children: [
          { index: true, lazy: async () => ({ Component: (await import('../modules/vendor-portal/pages/VendorOrdersPage')).VendorOrdersPage }) },
          { path: 'help/:slug?', lazy: async () => ({ Component: (await import('../pages/HelpPage')).HelpPage }) },
          { path: 'security', lazy: async () => ({ Component: (await import('../pages/SecurityPage')).SecurityPage }) },
          { path: 'orders/:id', lazy: async () => ({ Component: (await import('../modules/vendor-portal/pages/VendorOrderPage')).VendorOrderPage }) },
          { path: 'invoices', lazy: async () => ({ Component: (await import('../modules/vendor-portal/pages/VendorInvoicesPage')).VendorInvoicesPage }) },
          { path: 'invoices/new', lazy: async () => ({ Component: (await import('../modules/vendor-portal/pages/VendorInvoiceSubmitPage')).VendorInvoiceSubmitPage }) },
        ],
      },
    ],
  },
  {
    path: '/app',
    element: <RequireAuth />,
    errorElement: <RouteError />,
    children: [
      {
        lazy: async () => ({ Component: (await import('../shells/internal/InternalShell')).InternalShell }),
        children: [
          { index: true, lazy: async () => ({ Component: (await import('../pages/HomePage')).HomePage }) },
          { path: 'help/:slug?', lazy: async () => ({ Component: (await import('../pages/HelpPage')).HelpPage }) },
          { path: 'security', lazy: async () => ({ Component: (await import('../pages/SecurityPage')).SecurityPage }) },
          // ADR-128: in-app camera scanner for the computer's sign-in QR
          { path: 'qr-scan', lazy: async () => ({ Component: (await import('../pages/QrScanPage')).QrScanPage }) },
          // ADR-110: GIS workspace (MapLibre is a further lazy chunk inside it).
          // ADR-121: Business Process Center (process catalogue + diagrams; documentation, visible to every internal user).
          { path: 'processes', lazy: async () => ({ Component: (await import('../modules/processes/pages/ProcessCenterPage')).ProcessCenterPage }) },
          { path: 'processes/:id', lazy: async () => ({ Component: (await import('../modules/processes/pages/ProcessCenterPage')).ProcessCenterPage }) },
          { path: 'map', lazy: async () => ({ Component: (await import('../modules/gis/pages/MapWorkspacePage')).MapWorkspacePage }) },
          { path: 'projects', lazy: async () => ({ Component: (await import('../modules/project/pages/ProjectListPage')).ProjectListPage }) },
          { path: 'projects/:id', lazy: async () => ({ Component: (await import('../modules/project/pages/ProjectDetailPage')).ProjectDetailPage }) },
          { path: 'inventory', lazy: async () => ({ Component: (await import('../modules/property/pages/InventoryPage')).InventoryPage }) },
          { path: 'inventory/:projectId', lazy: async () => ({ Component: (await import('../modules/property/pages/InventoryPage')).InventoryPage }) },
          { path: 'properties', lazy: async () => ({ Component: (await import('../modules/property/pages/PropertyListPage')).PropertyListPage }) },
          { path: 'properties/:id', lazy: async () => ({ Component: (await import('../modules/property/pages/PropertyDetailPage')).PropertyDetailPage }) },
          { path: 'price-lists', lazy: async () => ({ Component: (await import('../modules/property/pages/PriceListsPage')).PriceListsPage }) },
          { path: 'price-list-versions/:vid', lazy: async () => ({ Component: (await import('../modules/property/pages/PriceVersionPage')).PriceVersionPage }) },
          { path: 'sales-gate', lazy: async () => ({ Component: (await import('../modules/legal/pages/SalesGatePage')).SalesGatePage }) },
          { path: 'approvals', lazy: async () => ({ Component: (await import('../modules/workflow/pages/ApprovalInboxPage')).ApprovalInboxPage }) },
          { path: 'cash-flow', lazy: async () => ({ Component: (await import('../modules/reporting/pages/CashFlowPage')).CashFlowPage }) },
          { path: 'report-studio', lazy: async () => ({ Component: (await import('../modules/reporting/pages/ReportStudioPage')).ReportStudioPage }) },
          { path: 'dashboards', lazy: async () => ({ Component: (await import('../modules/reporting/pages/DashboardsPage')).DashboardsPage }) },
          { path: 'dashboards/:id', lazy: async () => ({ Component: (await import('../modules/reporting/pages/DashboardPage')).DashboardPage }) },
          { path: 'targets', lazy: async () => ({ Component: (await import('../modules/reporting/targets/TargetsPage')).TargetsPage }) },
          { path: 'documents', lazy: async () => ({ Component: (await import('../modules/documents/pages/DocumentsPage')).DocumentsPage }) },
          { path: 'delegations', lazy: async () => ({ Component: (await import('../modules/workflow/pages/DelegationsPage')).DelegationsPage }) },
          { path: 'sales-policies', lazy: async () => ({ Component: (await import('../modules/property/pages/SalesPoliciesPage')).SalesPoliciesPage }) },
          { path: 'promotions', lazy: async () => ({ Component: (await import('../modules/sales/pages/PromotionsPage')).PromotionsPage }) },
          { path: 'payment-plans', lazy: async () => ({ Component: (await import('../modules/property/pages/PaymentPlansPage')).PaymentPlansPage }) },
          { path: 'customers', lazy: async () => ({ Component: (await import('../modules/crm/pages/CustomersPage')).CustomersPage }) },
          { path: 'customers/:id', lazy: async () => ({ Component: (await import('../modules/crm/pages/CustomerDetailPage')).CustomerDetailPage }) },
          { path: 'leads', lazy: async () => ({ Component: (await import('../modules/crm/pages/LeadsPage')).LeadsPage }) },
          { path: 'leads/:id', lazy: async () => ({ Component: (await import('../modules/crm/pages/LeadDetailPage')).LeadDetailPage }) },
          { path: 'crm-duplicates', lazy: async () => ({ Component: (await import('../modules/crm/pages/DuplicatesPage')).DuplicatesPage }) },
          { path: 'holds', lazy: async () => ({ Component: (await import('../modules/sales/pages/HoldsPage')).HoldsPage }) },
          { path: 'transactions', lazy: async () => ({ Component: (await import('../modules/sales/pages/TransactionsPage')).TransactionsPage }) },
          { path: 'transactions/:id', lazy: async () => ({ Component: (await import('../modules/sales/pages/TransactionDetailPage')).TransactionDetailPage }) },
          { path: 'sales-funnel', lazy: async () => ({ Component: (await import('../modules/sales/pages/SalesFunnelPage')).SalesFunnelPage }) },
          { path: 'receipts', lazy: async () => ({ Component: (await import('../modules/collection/pages/ReceiptsPage')).ReceiptsPage }) },
          { path: 'receivables', lazy: async () => ({ Component: (await import('../modules/collection/pages/ReceivablesPage')).ReceivablesPage }) },
          { path: 'reminders', lazy: async () => ({ Component: (await import('../modules/collection/pages/RemindersPage')).RemindersPage }) },
          { path: 'late-penalties', lazy: async () => ({ Component: (await import('../modules/collection/pages/LatePenaltiesPage')).LatePenaltiesPage }) },
          { path: 'contracts', lazy: async () => ({ Component: (await import('../modules/contract/pages/ContractsPage')).ContractsPage }) },
          { path: 'contracts/:id', lazy: async () => ({ Component: (await import('../modules/contract/pages/ContractDetailPage')).ContractDetailPage }) },
          { path: 'contract-templates', lazy: async () => ({ Component: (await import('../modules/contract/pages/ContractTemplatesPage')).ContractTemplatesPage }) },
          { path: 'signing-authorities', lazy: async () => ({ Component: (await import('../modules/contract/pages/SigningAuthoritiesPage')).SigningAuthoritiesPage }) },
          { path: 'agency', lazy: async () => ({ Component: (await import('../modules/agency/pages/AgencyPage')).AgencyPage }) },
          { path: 'agency-commission', lazy: async () => ({ Component: (await import('../modules/agency/pages/CommissionPage')).CommissionPage }) },
          { path: 'tickets', lazy: async () => ({ Component: (await import('../modules/customer-service/pages/TicketsPage')).TicketsPage }) },
          { path: 'tickets/:id', lazy: async () => ({ Component: (await import('../modules/customer-service/pages/TicketDetailPage')).TicketDetailPage }) },
          { path: 'campaigns', lazy: async () => ({ Component: (await import('../modules/marketing/pages/CampaignsPage')).CampaignsPage }) },
          { path: 'campaigns/:id', lazy: async () => ({ Component: (await import('../modules/marketing/pages/CampaignDetailPage')).CampaignDetailPage }) },
          { path: 'gl/accounts', lazy: async () => ({ Component: (await import('../modules/accounting/pages/AccountsPage')).AccountsPage }) },
          { path: 'gl/entries', lazy: async () => ({ Component: (await import('../modules/accounting/pages/JournalsPage')).JournalsPage }) },
          { path: 'gl/entries/:id', lazy: async () => ({ Component: (await import('../modules/accounting/pages/JournalDetailPage')).JournalDetailPage }) },
          { path: 'gl/trial-balance', lazy: async () => ({ Component: (await import('../modules/accounting/pages/TrialBalancePage')).TrialBalancePage }) },
          { path: 'gl/auto-posting', lazy: async () => ({ Component: (await import('../modules/accounting/pages/AutoPostingPage')).AutoPostingPage }) },
          { path: 'fin/payables', lazy: async () => ({ Component: (await import('../modules/finance/pages/PayablesPage')).PayablesPage }) },
          { path: 'fin/payment-requests', lazy: async () => ({ Component: (await import('../modules/finance/pages/PaymentRequestsPage')).PaymentRequestsPage }) },
          { path: 'fin/cash', lazy: async () => ({ Component: (await import('../modules/finance/pages/CashAccountsPage')).CashAccountsPage }) },
          { path: 'fin/refunds', lazy: async () => ({ Component: (await import('../modules/finance/pages/RefundsPage')).RefundsPage }) },
          { path: 'fin/plan-actual', lazy: async () => ({ Component: (await import('../modules/finance/pages/PlanActualPage')).PlanActualPage }) },
          { path: 'pur/suppliers', lazy: async () => ({ Component: (await import('../modules/procurement/pages/SuppliersPage')).SuppliersPage }) },
          { path: 'pur/requests', lazy: async () => ({ Component: (await import('../modules/procurement/pages/RequestsPage')).RequestsPage }) },
          { path: 'pur/requests/:id', lazy: async () => ({ Component: (await import('../modules/procurement/pages/RequestDetailPage')).RequestDetailPage }) },
          { path: 'pur/orders/:id', lazy: async () => ({ Component: (await import('../modules/procurement/pages/OrderDetailPage')).OrderDetailPage }) },
          // ADR-118 contractor contracts (BOQ, variations, acceptance, payment certificates, settlement)
          { path: 'pur/contracts', lazy: async () => ({ Component: (await import('../modules/procurement/pages/ContractsPage')).ContractsPage }) },
          { path: 'pur/contracts/:id', lazy: async () => ({ Component: (await import('../modules/procurement/pages/ContractDetailPage')).ContractDetailPage }) },
          { path: 'bud/budgets', lazy: async () => ({ Component: (await import('../modules/budget/pages/BudgetsPage')).BudgetsPage }) },
          { path: 'bud/budgets/:id', lazy: async () => ({ Component: (await import('../modules/budget/pages/BudgetDetailPage')).BudgetDetailPage }) },
          { path: 'ast/assets', lazy: async () => ({ Component: (await import('../modules/asset/pages/AssetsPage')).AssetsPage }) },
          { path: 'ast/assets/:id', lazy: async () => ({ Component: (await import('../modules/asset/pages/AssetDetailPage')).AssetDetailPage }) },
          { path: 'ast/depreciation', lazy: async () => ({ Component: (await import('../modules/asset/pages/DepreciationPage')).DepreciationPage }) },
          { path: 'ops/milestones', lazy: async () => ({ Component: (await import('../modules/construction/pages/MilestonesPage')).MilestonesPage }) },
          { path: 'land/parcels', lazy: async () => ({ Component: (await import('../modules/land/pages/ParcelsPage')).ParcelsPage }) },
          { path: 'ivm/cases', lazy: async () => ({ Component: (await import('../modules/land/pages/CasesPage')).CasesPage }) },
          { path: 'ivm/cases/:id/analytics', lazy: async () => ({ Component: (await import('../modules/land/pages/InvestmentAnalyticsPage')).InvestmentAnalyticsPage }) },
          { path: 'agency-contracts/:id', lazy: async () => ({ Component: (await import('../modules/agency/pages/AgencyContractPage')).AgencyContractPage }) },
          { path: 'checklist-templates', lazy: async () => ({ Component: (await import('../modules/handover/pages/ChecklistTemplatesPage')).ChecklistTemplatesPage }) },
          { path: 'handover-plans', lazy: async () => ({ Component: (await import('../modules/handover/pages/HandoverPlansPage')).HandoverPlansPage }) },
          { path: 'handover-plans/:id', lazy: async () => ({ Component: (await import('../modules/handover/pages/HandoverPlanDetailPage')).HandoverPlanDetailPage }) },
          { path: 'handover-items/:id', lazy: async () => ({ Component: (await import('../modules/handover/pages/HandoverItemPage')).HandoverItemPage }) },
          { path: 'legal-documents', lazy: async () => ({ Component: (await import('../modules/legal/pages/LegalDocumentsPage')).LegalDocumentsPage }) },
          { path: 'legal-document-types', lazy: async () => ({ Component: (await import('../modules/legal/pages/LegalDocumentTypesPage')).LegalDocumentTypesPage }) },
          { path: 'legal-risk', lazy: async () => ({ Component: (await import('../modules/legal/pages/LegalRiskDashboardPage')).LegalRiskDashboardPage }) },
          { path: 'property-types', lazy: async () => ({ Component: (await import('../modules/property/pages/PropertyTypesPage')).PropertyTypesPage }) },
          { path: 'admin', lazy: async () => ({ Component: (await import('../modules/admin/pages/AdminHomePage')).AdminHomePage }) },
          { path: 'admin/security', lazy: async () => ({ Component: (await import('../modules/admin/pages/SecurityCenterPage')).SecurityCenterPage }) },
          { path: 'notifications', lazy: async () => ({ Component: (await import('../pages/NotificationsPage')).NotificationsPage }) },
          { path: 'admin/legal-entities', lazy: async () => ({ Component: (await import('../modules/admin/pages/LegalEntitiesPage')).LegalEntitiesPage }) },
          { path: 'admin/audit-log', lazy: async () => ({ Component: (await import('../modules/admin/pages/AuditLogPage')).AuditLogPage }) },
          { path: 'admin/users', lazy: async () => ({ Component: (await import('../modules/admin/pages/UsersPage')).UsersPage }) },
          { path: 'admin/roles', lazy: async () => ({ Component: (await import('../modules/admin/pages/RolesPage')).RolesPage }) },
          { path: 'admin/rules', lazy: async () => ({ Component: (await import('../modules/admin/pages/RulesPage')).RulesPage }) },
          { path: 'admin/business-model', lazy: async () => ({ Component: (await import('../modules/admin/pages/BusinessModelPage')).BusinessModelPage }) },
          { path: 'admin/custom-fields', lazy: async () => ({ Component: (await import('../modules/admin/pages/CustomFieldsPage')).CustomFieldsPage }) },
          { path: 'admin/catalogues', lazy: async () => ({ Component: (await import('../modules/admin/pages/CataloguesPage')).CataloguesPage }) },
          { path: 'admin/formulas', lazy: async () => ({ Component: (await import('../modules/admin/pages/FormulasPage')).FormulasPage }) },
          { path: 'admin/admin-units', lazy: async () => ({ Component: (await import('../modules/admin/pages/AdminUnitsPage')).AdminUnitsPage }) },
          { path: 'hr/org', lazy: async () => ({ Component: (await import('../modules/hr/pages/OrgChartPage')).OrgChartPage }) },
          { path: 'admin/workflows', lazy: async () => ({ Component: (await import('../modules/admin/pages/WorkflowsPage')).WorkflowsPage }) },
          { path: 'admin/ai', lazy: async () => ({ Component: (await import('../modules/admin/pages/AiAdminPage')).AiAdminPage }) },
          { path: 'admin/ai/eval', lazy: async () => ({ Component: (await import('../modules/admin/pages/AiEvalPage')).AiEvalPage }) },
          { path: 'admin/api-keys', lazy: async () => ({ Component: (await import('../modules/admin/pages/ApiKeysPage')).ApiKeysPage }) },
          { path: 'admin/messaging', lazy: async () => ({ Component: (await import('../modules/admin/pages/MessagingPage')).MessagingPage }) },
          { path: 'admin/automations', lazy: async () => ({ Component: (await import('../modules/admin/pages/AutomationsPage')).AutomationsPage }) },
          { path: 'admin/automation-rules', lazy: async () => ({ Component: (await import('../modules/admin/pages/AutomationRulesPage')).AutomationRulesPage }) },
          { path: '*', lazy: notFound },
        ],
      },
    ],
  },
  { path: '*', lazy: notFound, errorElement: <RouteError /> },
]);
