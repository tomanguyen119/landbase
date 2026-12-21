import { describe, expect, it } from 'vitest';
import { fold, navigation, searchNavigation, visibleNavigation } from './navigation';

/**
 * Frozen before the ADR-109 regroup: every menu entry (path, label key, permissions) that existed. Entries may move between groups but none
 * may disappear or change its path, label or permissions. New entries (e.g. /app/map) are allowed.
 */
const BEFORE_ADR_109: ReadonlyArray<readonly [string, string, string[]]> = [
  ['/app', 'nav.home', []],
  ['/app/approvals', 'nav.approvals', []],
  ['/app/delegations', 'nav.delegations', []],
  ['/app/documents', 'nav.documents', ['doc.document.view']],
  ['/app/report-studio', 'nav.reportStudio', ['rpt.report.view']],
  ['/app/dashboards', 'nav.dynamicDashboards', ['rpt.report.view']],
  ['/app/targets', 'nav.targets', ['rpt.target.view']],
  ['/app/projects', 'nav.projects', ['prj.project.view']],
  ['/app/land/parcels', 'nav.parcels', ['land.parcel.view']],
  ['/app/ivm/cases', 'nav.investmentCases', ['ivm.case.view']],
  ['/app/legal-documents', 'nav.legalDocuments', ['lgl.document.view']],
  ['/app/legal-document-types', 'bizGaps.docTypes.title', ['lgl.doctype.manage']],
  ['/app/sales-gate', 'nav.salesGate', ['lgl.salesgate.view']],
  ['/app/inventory', 'nav.inventory', ['prop.property.view']],
  ['/app/properties', 'nav.properties', ['prop.property.view']],
  ['/app/property-types', 'bizGaps.propertyTypes.title', ['prop.propertytype.manage']],
  ['/app/price-lists', 'nav.priceLists', ['prop.pricelist.view']],
  ['/app/sales-policies', 'nav.salesPolicies', ['prop.salespolicy.view']],
  ['/app/promotions', 'nav.promotions', ['prop.salespolicy.view']],
  ['/app/payment-plans', 'nav.paymentPlans', ['prop.paymentplan.view']],
  ['/app/leads', 'nav.leads', ['crm.lead.view']],
  ['/app/customers', 'nav.customers', ['crm.customer.view']],
  ['/app/crm-duplicates', 'nav.crmDuplicates', ['crm.duplicate.resolve']],
  ['/app/holds', 'nav.holds', ['sal.transaction.view']],
  ['/app/transactions', 'nav.transactions', ['sal.transaction.view']],
  ['/app/campaigns', 'nav.campaigns', ['mkt.campaign.view']],
  ['/app/agency', 'nav.agency', ['agy.partner.view', 'agy.contract.view']],
  ['/app/agency-commission', 'nav.commission', ['agy.commission.view']],
  ['/app/contracts', 'nav.contracts', ['ctr.contract.view']],
  ['/app/receipts', 'nav.receipts', ['pay.receipt.view']],
  ['/app/receivables', 'nav.receivables', ['col.schedule.view']],
  ['/app/reminders', 'nav.reminders', ['col.reminder.send']],
  ['/app/late-penalties', 'nav.latePenalties', ['col.penalty.view']],
  ['/app/contract-templates', 'nav.contractTemplates', ['ctr.template.view']],
  ['/app/signing-authorities', 'nav.signingAuthorities', ['core.signingauthority.view']],
  ['/app/handover-plans', 'nav.handoverPlans', ['hdo.plan.view']],
  ['/app/checklist-templates', 'nav.checklistTemplates', ['hdo.config.manage']],
  ['/app/tickets', 'nav.tickets', ['cs.ticket.view']],
  ['/app/ops/milestones', 'nav.milestones', ['ops.milestone.view']],
  ['/app/pur/requests', 'nav.purchaseRequests', ['pur.request.view']],
  ['/app/pur/suppliers', 'nav.suppliers', ['pur.supplier.view']],
  ['/app/gl/entries', 'nav.journals', ['gl.journal.view']],
  ['/app/gl/trial-balance', 'nav.trialBalance', ['gl.journal.view']],
  ['/app/gl/auto-posting', 'nav.autoPosting', ['gl.journal.view']],
  ['/app/gl/accounts', 'nav.accounts', ['gl.account.view']],
  ['/app/fin/payables', 'nav.finPayables', ['fin.payable.view', 'pur.invoice.record', 'pur.invoice.review']],
  ['/app/fin/payment-requests', 'nav.finPaymentRequests', ['fin.payment.view']],
  ['/app/fin/cash', 'nav.finCash', ['fin.cash.view']],
  ['/app/fin/refunds', 'nav.finRefunds', ['fin.payment.view']],
  ['/app/fin/plan-actual', 'nav.finPlanActual', ['rpt.dashboard.view']],
  ['/app/cash-flow', 'nav.cashFlow', ['rpt.dashboard.view']],
  ['/app/bud/budgets', 'nav.budgets', ['bud.budget.view']],
  ['/app/ast/assets', 'nav.assets', ['ast.asset.view']],
  ['/app/ast/depreciation', 'nav.depreciation', ['ast.asset.view']],
  ['/app/admin/users', 'nav.adminUsers', ['core.user.view']],
  ['/app/admin/roles', 'nav.adminRoles', ['core.role.view']],
  ['/app/admin/legal-entities', 'nav.adminLes', ['core.legalentity.view']],
  ['/app/admin/audit-log', 'nav.adminAuditLog', ['core.audit.view']],
  ['/app/admin/rules', 'nav.adminRules', ['core.rule.view']],
  ['/app/admin/custom-fields', 'nav.adminCustomFields', ['core.customfield.manage']],
  ['/app/admin/catalogues', 'nav.adminCatalogues', ['core.catalogue.manage']],
  ['/app/admin/formulas', 'nav.adminFormulas', ['core.formula.view']],
  ['/app/admin/admin-units', 'nav.adminUnits', ['core.adminunit.import']],
  ['/app/hr/org', 'hr.title', ['hr.org.view']],
  ['/app/admin/workflows', 'nav.adminWorkflows', ['wf.definition.view']],
  ['/app/admin/automations', 'nav.adminAutomations', ['core.messaging.manage']],
  ['/app/admin/automation-rules', 'nav.adminAutomationRules', ['automation.rule.view']],
  ['/app/admin/messaging', 'nav.adminMessaging', ['core.messaging.manage']],
  ['/app/admin/api-keys', 'nav.adminApiKeys', ['core.apiclient.manage']],
  ['/app/admin/ai', 'nav.adminAi', ['ai.usage.view', 'ai.datapolicy.manage', 'ai.prompt.manage']],
];

const paths = (perms: string[]) => visibleNavigation(perms).flatMap((g) => g.items.map((i) => i.to));

describe('navigation regroup (ADR-109)', () => {
  it('keeps every menu entry that existed, with the same path, label and permissions', () => {
    const now = new Map(navigation.flatMap((g) => g.items.map((i) => [i.to, i] as const)));
    for (const [to, label, perms] of BEFORE_ADR_109) {
      expect(now.has(to), to).toBe(true);
      expect(now.get(to)!.label, to).toBe(label);
      expect(now.get(to)!.perms, to).toEqual(perms);
    }
    expect(BEFORE_ADR_109).toHaveLength(70);
  });
  it('lists each path once', () => {
    const all = navigation.flatMap((g) => g.items.map((i) => i.to));
    expect(new Set(all).size).toBe(all.length);
  });
});

describe('visibleNavigation', () => {
  it('hides items and empty groups the user has no permission for', () => {
    const groups = visibleNavigation([]);
    expect(groups.map((g) => g.label)).toEqual(['nav.overview']);
    expect(paths([])).toEqual(['/app', '/app/approvals', '/app/delegations', '/app/processes']);
  });
  it('shows the product group with prop.property.view', () => {
    expect(paths(['prop.property.view'])).toEqual(['/app', '/app/map', '/app/approvals', '/app/delegations', '/app/processes', '/app/inventory', '/app/properties']);
  });
  it('shows legal and price list entries only with their permissions', () => {
    expect(paths(['prj.project.view', 'lgl.salesgate.view', 'prop.pricelist.view'])).toEqual([
      '/app', '/app/map', '/app/approvals', '/app/delegations', '/app/processes', '/app/sales-gate', '/app/projects', '/app/price-lists',
    ]);
  });
  it('shows sales policies and payment plans with their view permissions', () => {
    expect(paths(['prop.salespolicy.view', 'prop.paymentplan.view'])).toEqual(['/app', '/app/approvals', '/app/delegations', '/app/processes', '/app/sales-policies', '/app/promotions', '/app/payment-plans']);
  });
  it('shows the customer group with CRM view permissions', () => {
    expect(paths(['crm.lead.view'])).toEqual(['/app', '/app/approvals', '/app/delegations', '/app/processes', '/app/leads']);
    expect(paths(['crm.lead.view', 'crm.customer.view'])).toEqual(['/app', '/app/approvals', '/app/delegations', '/app/processes', '/app/leads', '/app/customers']);
    expect(visibleNavigation(['crm.customer.view']).map((g) => g.label)).toEqual(['nav.overview', 'nav.customerDealGroup']);
  });
  it('groups the menu into the twelve areas of the LandCore sidebar (ADR-109)', () => {
    expect(navigation.map((g) => g.label)).toEqual([
      'nav.overview', 'nav.landGroup', 'nav.legalGroup', 'nav.projectProductGroup', 'nav.customerDealGroup', 'nav.contractDebtGroup',
      'nav.handoverGroup', 'nav.docsReportsGroup', 'nav.aiGroup', 'nav.procurementGroup', 'nav.accountingGroup', 'nav.adminGroup',
    ]);
    for (const g of navigation) expect(g.icon, g.label).toBeDefined();
  });
  it('finds a menu entry by unaccented keyword or by its label', () => {
    const all = visibleNavigation(['col.reminder.send', 'crm.customer.view']);
    const tr = (k: string) => ({ 'nav.reminders': 'Nhắc hạn thanh toán', 'nav.customers': 'Khách hàng' })[k] ?? k;
    expect(searchNavigation(all, 'zalo', tr).flatMap((g) => g.items.map((i) => i.to))).toEqual(['/app/reminders']);
    expect(searchNavigation(all, 'Khách', tr).flatMap((g) => g.items.map((i) => i.to))).toContain('/app/customers');
    expect(fold('Đất đai')).toBe('dat dai');
  });
});
