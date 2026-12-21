import {
  LcAgency, LcAi, LcAiChip, LcApi, LcApproval, LcAsset, LcAudit, LcAutomation, LcBalance, LcBudget, LcCalculator, LcCampaign, LcCash, LcChat,
  LcChecklist, LcCommission, LcCompany, LcConstruction, LcContract, LcContractTemplate, LcContractorContract, LcCustomField, LcCustomers,
  LcDashboard, LcDelegate, LcDepreciation, LcDuplicate, LcFlow, LcFolder, LcFormula, LcFunnel, LcHandover, LcHold, LcInventory, LcInvestment,
  LcLandBank, LcLead, LcLedger, LcLegalDoc, LcLegalRisk, LcMap, LcMilestone, LcModules, LcOrgChart, LcOverview, LcParcel, LcPayable, LcPaymentPlan,
  LcPayout, LcPenalty, LcPlanActual, LcPolicy, LcPriceTag, LcProcess, LcProject, LcPromotion, LcPurchase, LcReceipt, LcReceivable, LcRefund,
  LcRegion, LcReminder, LcReport, LcRole, LcRuleEngine, LcSalesGate, LcSettings, LcSignAuthority, LcSupplier, LcSupport, LcTarget, LcTransaction,
  LcTree, LcUnitTypes, LcUnits, LcUsers, LcWallet, LcWorkflow,
  type LcIcon,
} from '../../design-system/icons';

export type NavItem = { to: string; label: string; icon: LcIcon; perms: string[]; keywords?: string };
/** icon: shown for the group in the collapsed icon rail (ADR-109); optional so a group can be added without one. */
export type NavGroup = { label: string; icon?: LcIcon; items: NavItem[] };

/**
 * Internal menu (08 §4.2, regrouped by ADR-109 to the LandCore sidebar order: overview / map, land, legal, projects & products, customers &
 * deals, contracts & receivables, handover & CS, documents & reports, AI, construction & procurement, finance & accounting, administration).
 * Collapsible in the shell, searchable by keywords. Only modules that are implemented appear – no placeholder screens.
 * perms is UX only (any one grants visibility); the server checks every request. Empty groups are hidden.
 */
export const navigation: NavGroup[] = [
  {
    label: 'nav.overview',
    icon: LcOverview,
    items: [
      { to: '/app', label: 'nav.home', icon: LcOverview, perms: [] },
      { to: '/app/map', label: 'gis.title', icon: LcMap, perms: ['land.parcel.view', 'prj.project.view', 'prop.property.view'], keywords: 'ban do gis thua dat toa do do dien tich khoang cach quy hoach lop du lieu' },
      { to: '/app/approvals', label: 'nav.approvals', icon: LcApproval, perms: [], keywords: 'duyet phe duyet hop thu' },
      { to: '/app/delegations', label: 'nav.delegations', icon: LcDelegate, perms: [], keywords: 'uy quyen duyet vang mat' },
      { to: '/app/processes', label: 'processes.title', icon: LcProcess, perms: [], keywords: 'quy trinh nghiep vu so do luong du lieu buoc phong ban phan he huong dan' },
    ],
  },
  {
    label: 'nav.landGroup',
    icon: LcLandBank,
    items: [
      { to: '/app/land/parcels', label: 'nav.parcels', icon: LcParcel, perms: ['land.parcel.view'], keywords: 'dat dai thua dat gcn so do phap ly' },
      { to: '/app/ivm/cases', label: 'nav.investmentCases', icon: LcInvestment, perms: ['ivm.case.view'], keywords: 'dau tu phuong an kha thi irr' },
    ],
  },
  {
    label: 'nav.legalGroup',
    icon: LcLegalDoc,
    items: [
      { to: '/app/legal-documents', label: 'nav.legalDocuments', icon: LcLegalDoc, perms: ['lgl.document.view'], keywords: 'phap ly giay to' },
      { to: '/app/legal-document-types', label: 'bizGaps.docTypes.title', icon: LcTree, perms: ['lgl.doctype.manage'], keywords: 'danh muc loai giay to ho so phap ly' },
      { to: '/app/legal-risk', label: 'nav.legalRisk', icon: LcLegalRisk, perms: ['lgl.risk.view'], keywords: 'rui ro phap ly het han giay to canh bao' },
      { to: '/app/sales-gate', label: 'nav.salesGate', icon: LcSalesGate, perms: ['lgl.salesgate.view'], keywords: 'cong ban hang mo ban' },
    ],
  },
  {
    label: 'nav.projectProductGroup',
    icon: LcProject,
    items: [
      { to: '/app/projects', label: 'nav.projects', icon: LcProject, perms: ['prj.project.view'], keywords: 'du an' },
      { to: '/app/inventory', label: 'nav.inventory', icon: LcInventory, perms: ['prop.property.view'], keywords: 'bang hang' },
      { to: '/app/properties', label: 'nav.properties', icon: LcUnits, perms: ['prop.property.view'], keywords: 'san pham can' },
      { to: '/app/property-types', label: 'bizGaps.propertyTypes.title', icon: LcUnitTypes, perms: ['prop.propertytype.manage'], keywords: 'loai san pham danh muc can ho nha pho biet thu' },
      { to: '/app/price-lists', label: 'nav.priceLists', icon: LcPriceTag, perms: ['prop.pricelist.view'], keywords: 'bang gia' },
      { to: '/app/sales-policies', label: 'nav.salesPolicies', icon: LcPolicy, perms: ['prop.salespolicy.view'], keywords: 'chinh sach chiet khau uu dai' },
      { to: '/app/promotions', label: 'nav.promotions', icon: LcPromotion, perms: ['prop.salespolicy.view'], keywords: 'khuyen mai mo phong suat ngan sach qua tang ho tro lai' },
      { to: '/app/payment-plans', label: 'nav.paymentPlans', icon: LcPaymentPlan, perms: ['prop.paymentplan.view'], keywords: 'lich thanh toan tien do' },
    ],
  },
  {
    label: 'nav.customerDealGroup',
    icon: LcCustomers,
    items: [
      { to: '/app/leads', label: 'nav.leads', icon: LcLead, perms: ['crm.lead.view'], keywords: 'khach tiem nang lead' },
      { to: '/app/customers', label: 'nav.customers', icon: LcCustomers, perms: ['crm.customer.view'], keywords: 'khach hang crm' },
      { to: '/app/crm-duplicates', label: 'nav.crmDuplicates', icon: LcDuplicate, perms: ['crm.duplicate.resolve'], keywords: 'trung khach hang lead' },
      { to: '/app/holds', label: 'nav.holds', icon: LcHold, perms: ['sal.transaction.view'], keywords: 'giu cho booking' },
      { to: '/app/transactions', label: 'nav.transactions', icon: LcTransaction, perms: ['sal.transaction.view'], keywords: 'giao dich bao gia dat coc' },
      { to: '/app/sales-funnel', label: 'nav.salesFunnel', icon: LcFunnel, perms: ['sal.report.view'], keywords: 'pheu ban hang ty le chuyen doi lead hop dong doanh so nhan vien' },
      { to: '/app/campaigns', label: 'nav.campaigns', icon: LcCampaign, perms: ['mkt.campaign.view'], keywords: 'marketing chien dich quang cao chi phi lead cpl' },
      { to: '/app/agency', label: 'nav.agency', icon: LcAgency, perms: ['agy.partner.view', 'agy.contract.view'], keywords: 'dai ly phan phoi f1 hop dong phan gio' },
      { to: '/app/agency-commission', label: 'nav.commission', icon: LcCommission, perms: ['agy.commission.view'], keywords: 'hoa hong dai ly bang ke chinh sach thuong' },
    ],
  },
  {
    label: 'nav.contractDebtGroup',
    icon: LcContract,
    items: [
      { to: '/app/contracts', label: 'nav.contracts', icon: LcContract, perms: ['ctr.contract.view'], keywords: 'hop dong mua ban hdmb ky' },
      { to: '/app/receipts', label: 'nav.receipts', icon: LcReceipt, perms: ['pay.receipt.view'], keywords: 'phieu thu tien coc xac nhan' },
      { to: '/app/receivables', label: 'nav.receivables', icon: LcReceivable, perms: ['col.schedule.view'], keywords: 'cong no dot thanh toan qua han' },
      { to: '/app/reminders', label: 'nav.reminders', icon: LcReminder, perms: ['col.reminder.send'], keywords: 'nhac han thanh toan sms zalo tin nhan' },
      { to: '/app/late-penalties', label: 'nav.latePenalties', icon: LcPenalty, perms: ['col.penalty.view'], keywords: 'phat cham thanh toan lai cham tra thong bao phat mien phat' },
      { to: '/app/contract-templates', label: 'nav.contractTemplates', icon: LcContractTemplate, perms: ['ctr.template.view'], keywords: 'mau hop dong' },
      { to: '/app/signing-authorities', label: 'nav.signingAuthorities', icon: LcSignAuthority, perms: ['core.signingauthority.view'],
        keywords: 'tham quyen ky uy quyen' },
    ],
  },
  {
    label: 'nav.handoverGroup',
    icon: LcHandover,
    items: [
      { to: '/app/handover-plans', label: 'nav.handoverPlans', icon: LcHandover, perms: ['hdo.plan.view'], keywords: 'ban giao nha can ho bien ban' },
      { to: '/app/checklist-templates', label: 'nav.checklistTemplates', icon: LcChecklist, perms: ['hdo.config.manage'], keywords: 'mau checklist kiem tra ban giao' },
      { to: '/app/tickets', label: 'nav.tickets', icon: LcSupport, perms: ['cs.ticket.view'], keywords: 'cham soc khach hang cskh yeu cau khieu nai ticket' },
    ],
  },
  {
    label: 'nav.docsReportsGroup',
    icon: LcReport,
    items: [
      { to: '/app/documents', label: 'nav.documents', icon: LcFolder, perms: ['doc.document.view'], keywords: 'tai lieu ho so file' },
      { to: '/app/report-studio', label: 'nav.reportStudio', icon: LcReport, perms: ['rpt.report.view'], keywords: 'bao cao tu thiet ke bi phan tich xuat csv' },
      { to: '/app/dashboards', label: 'nav.dynamicDashboards', icon: LcDashboard, perms: ['rpt.report.view'], keywords: 'dashboard dong bang dieu hanh bieu do kpi trang chu' },
      { to: '/app/targets', label: 'nav.targets', icon: LcTarget, perms: ['rpt.target.view'], keywords: 'ke hoach chi tieu muc tieu so voi thuc te dat' },
    ],
  },
  {
    label: 'nav.aiGroup',
    icon: LcAi,
    items: [
      { to: '/app/admin/ai', label: 'nav.adminAi', icon: LcAiChip, perms: ['ai.usage.view', 'ai.datapolicy.manage', 'ai.prompt.manage'], keywords: 'tri tue nhan tao ai mo hinh ngan sach tac tu prompt chi phi' },
    ],
  },
  {
    label: 'nav.procurementGroup',
    icon: LcConstruction,
    items: [
      { to: '/app/ops/milestones', label: 'nav.milestones', icon: LcMilestone, perms: ['ops.milestone.view'], keywords: 'thi cong tien do moc nghiem thu xong mong' },
      { to: '/app/pur/requests', label: 'nav.purchaseRequests', icon: LcPurchase, perms: ['pur.request.view'], keywords: 'mua sam de nghi mua don mua hang po nhan hang' },
      { to: '/app/pur/contracts', label: 'nav.contractorContracts', icon: LcContractorContract, perms: ['pur.contract.view'], keywords: 'hop dong nha thau thi cong boq khoi luong phat sinh nghiem thu thanh toan quyet toan tam ung bao hanh' },
      { to: '/app/pur/suppliers', label: 'nav.suppliers', icon: LcSupplier, perms: ['pur.supplier.view'], keywords: 'nha cung cap ncc' },
    ],
  },
  {
    label: 'nav.accountingGroup',
    icon: LcLedger,
    items: [
      { to: '/app/gl/entries', label: 'nav.journals', icon: LcLedger, perms: ['gl.journal.view'], keywords: 'ke toan but toan so cai ghi so' },
      { to: '/app/gl/trial-balance', label: 'nav.trialBalance', icon: LcBalance, perms: ['gl.journal.view'], keywords: 'can doi thu phat sinh so du' },
      { to: '/app/gl/auto-posting', label: 'nav.autoPosting', icon: LcAutomation, perms: ['gl.journal.view'], keywords: 'hach toan tu dong dinh khoan quy tac' },
      { to: '/app/gl/accounts', label: 'nav.accounts', icon: LcCalculator, perms: ['gl.account.view'], keywords: 'he thong tai khoan ky ke toan khoa so' },
      { to: '/app/fin/payables', label: 'nav.finPayables', icon: LcPayable, perms: ['fin.payable.view', 'pur.invoice.record', 'pur.invoice.review'], keywords: 'cong no phai tra hoa don nha cung cap nha thau doi chieu 3 chieu tuoi no' },
      { to: '/app/fin/payment-requests', label: 'nav.finPaymentRequests', icon: LcPayout, perms: ['fin.payment.view'], keywords: 'de nghi thanh toan phieu chi uy nhiem chi unc chi tien' },
      { to: '/app/fin/cash', label: 'nav.finCash', icon: LcCash, perms: ['fin.cash.view'], keywords: 'quy tien mat tai khoan ngan hang so quy sao ke doi chieu' },
      { to: '/app/fin/refunds', label: 'nav.finRefunds', icon: LcRefund, perms: ['fin.payment.view'], keywords: 'hoan tien khach hang tra lai tien huy giao dich' },
      { to: '/app/fin/plan-actual', label: 'nav.finPlanActual', icon: LcPlanActual, perms: ['rpt.dashboard.view'], keywords: 'dong tien thuc te ke hoach so sanh thu chi' },
      { to: '/app/cash-flow', label: 'nav.cashFlow', icon: LcWallet, perms: ['rpt.dashboard.view'], keywords: 'dong tien du kien thu chi' },
      { to: '/app/bud/budgets', label: 'nav.budgets', icon: LcBudget, perms: ['bud.budget.view'], keywords: 'ngan sach du an chi phi cam ket' },
      { to: '/app/ast/assets', label: 'nav.assets', icon: LcAsset, perms: ['ast.asset.view'], keywords: 'tai san thiet bi dieu chuyen thanh ly' },
      { to: '/app/ast/depreciation', label: 'nav.depreciation', icon: LcDepreciation, perms: ['ast.asset.view'], keywords: 'khau hao tai san hao mon' },
    ],
  },
  {
    label: 'nav.adminGroup',
    icon: LcSettings,
    items: [
      { to: '/app/admin', label: 'admin.home.title', icon: LcSettings, perms: ['core.user.view', 'core.role.view', 'core.legalentity.view', 'core.audit.view', 'core.rule.view', 'core.customfield.manage', 'core.catalogue.manage', 'core.formula.view', 'core.adminunit.import', 'hr.org.view', 'wf.definition.view', 'core.messaging.manage', 'automation.rule.view', 'core.apiclient.manage', 'core.bizconfig.view'], keywords: 'quan tri he thong trang chu cai dat bao mat' },
      { to: '/app/admin/users', label: 'nav.adminUsers', icon: LcUsers, perms: ['core.user.view'], keywords: 'nguoi dung tai khoan khoa quan tri' },
      { to: '/app/admin/roles', label: 'nav.adminRoles', icon: LcRole, perms: ['core.role.view'], keywords: 'vai tro quyen phan quyen' },
      { to: '/app/admin/legal-entities', label: 'nav.adminLes', icon: LcCompany, perms: ['core.legalentity.view'], keywords: 'phap nhan cong ty' },
      { to: '/app/admin/audit-log', label: 'nav.adminAuditLog', icon: LcAudit, perms: ['core.audit.view'], keywords: 'nhat ky hoat dong kiem toan audit lich su thay doi ai sua truoc sau' },
      { to: '/app/admin/business-model', label: 'nav.adminBusinessModel', icon: LcModules, perms: ['core.bizconfig.view'], keywords: 'mo hinh kinh doanh loai hinh doanh nghiep chu dau tu phan phoi san moi gioi cho thue tap doan phan he bat tat cau hinh' },
      { to: '/app/admin/rules', label: 'nav.adminRules', icon: LcRuleEngine, perms: ['core.rule.view'], keywords: 'quy tac nghiep vu tham so cau hinh' },
      { to: '/app/admin/custom-fields', label: 'nav.adminCustomFields', icon: LcCustomField, perms: ['core.customfield.manage'], keywords: 'truong du lieu tuy chinh thuoc tinh mo rong cau hinh' },
      { to: '/app/admin/catalogues', label: 'nav.adminCatalogues', icon: LcTree, perms: ['core.catalogue.manage'], keywords: 'danh muc nguon lead loai hoat dong phan loai yeu cau tuy bien' },
      { to: '/app/admin/formulas', label: 'nav.adminFormulas', icon: LcFormula, perms: ['core.formula.view'], keywords: 'cong thuc tinh gia thue vat tien su dung dat thue dat chiet khau phan bo gia von phuong thuc thanh toan mo phong' },
      { to: '/app/admin/admin-units', label: 'nav.adminUnits', icon: LcRegion, perms: ['core.adminunit.import'], keywords: 'don vi hanh chinh tinh thanh pho xa phuong dac khu dia gioi danh muc 34 tinh' },
      { to: '/app/hr/org', label: 'hr.title', icon: LcOrgChart, perms: ['hr.org.view'], keywords: 'so do to chuc phong ban nhan vien chuc danh truong phong quan ly nhan su' },
      { to: '/app/admin/workflows', label: 'nav.adminWorkflows', icon: LcWorkflow, perms: ['wf.definition.view'], keywords: 'quy trinh phe duyet workflow' },
      { to: '/app/admin/automations', label: 'nav.adminAutomations', icon: LcAutomation, perms: ['core.messaging.manage'], keywords: 'tu dong hoa sinh nhat chuc mung nhac han ban giao sms zalo lich' },
      { to: '/app/admin/automation-rules', label: 'nav.adminAutomationRules', icon: LcFlow, perms: ['automation.rule.view'], keywords: 'tu dong hoa quy tac su kien dieu kien hanh dong khi thi nhac viec thong bao' },
      { to: '/app/admin/messaging', label: 'nav.adminMessaging', icon: LcChat, perms: ['core.messaging.manage'], keywords: 'sms zalo oa tin nhan ket noi' },
      { to: '/app/admin/api-keys', label: 'nav.adminApiKeys', icon: LcApi, perms: ['core.apiclient.manage'], keywords: 'khoa api doi tac tich hop he thong ket noi' },
    ],
  },
];

export function visibleNavigation(permissions: readonly string[]): NavGroup[] {
  return navigation
    .map((g) => ({ ...g, items: g.items.filter((i) => i.perms.length === 0 || i.perms.some((p) => permissions.includes(p))) }))
    .filter((g) => g.items.length > 0);
}

/** Menu search: matches the translated label or the unaccented keywords; accents and case are ignored. */
export const fold = (text: string) => text.normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/đ/g, 'd').replace(/Đ/g, 'D').toLowerCase();
export function searchNavigation(groups: NavGroup[], query: string, translate: (key: string) => string): NavGroup[] {
  const q = fold(query.trim());
  if (!q) return groups;
  return groups
    .map((g) => ({ ...g, items: g.items.filter((i) => fold(`${translate(i.label)} ${i.keywords ?? ''}`).includes(q)) }))
    .filter((g) => g.items.length > 0);
}
