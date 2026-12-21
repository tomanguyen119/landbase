import { describe, expect, it } from 'vitest';
import { ancestry, canOpenRoute, departmentsOf, filterProcesses, guideOf, moduleDataFlow, orderedSteps, parentIndex, roots } from '../../../domain-ui/processes/model';
import { CONTRACT, ENTERPRISE, FIXTURE, SALES, SALES_DEPT, fixtureCatalog } from './fixture';

describe('process model helpers', () => {
  it('builds the 4-level drill-down: roots, parents, ancestry', () => {
    expect(roots(FIXTURE).map((p) => p.id)).toEqual(['ent-developer']);
    const parents = parentIndex(FIXTURE);
    expect(parents.get('txn-sales')).toBe('dept-sales');
    expect(ancestry('txn-contract', fixtureCatalog.processById, parents).map((p) => p.id)).toEqual(['ent-developer', 'dept-sales']);
  });

  it('searches without accents and filters by level, department, module and business model', () => {
    expect(filterProcesses(FIXTURE, { q: 'dat coc' }).map((p) => p.id)).toEqual(['txn-sales']);
    expect(filterProcesses(FIXTURE, { level: 'department' })).toEqual([SALES_DEPT]);
    expect(filterProcesses(FIXTURE, { department: 'Kế toán' })).toEqual([SALES]);
    expect(filterProcesses(FIXTURE, { module: 'contract' }).map((p) => p.id)).toEqual(['txn-sales', 'txn-contract']);
    // No enterpriseTypes = applies to all; BROKERAGE excludes the developer-only processes.
    expect(filterProcesses(FIXTURE, { enterprise: 'BROKERAGE' }).map((p) => p.id)).toEqual(['dept-sales', 'txn-contract']);
    expect(filterProcesses(FIXTURE, { q: 'hop dong' }, (m) => (m === 'contract' ? 'Hợp đồng' : m)).map((p) => p.id)).toContain('txn-contract');
    expect(departmentsOf(FIXTURE)).toEqual(['Kế toán', 'Kinh doanh', 'Pháp chế', 'Quản lý kinh doanh']);
  });

  it('aggregates the inter-module data flow from nextModules', () => {
    const { modules, flows } = moduleDataFlow(FIXTURE);
    expect(modules).toEqual(expect.arrayContaining(['sales', 'property', 'collection', 'accounting', 'contract', 'finance']));
    const salesToFinance = flows.find((f) => f.from === 'sales' && f.to === 'finance')!;
    expect(salesToFinance.steps).toEqual([{ processId: 'txn-sales', processTitle: SALES.title, stepId: 'cancel', stepLabel: 'Hủy giao dịch' }]);
    expect(flows.find((f) => f.from === 'contract' && f.to === 'collection')!.steps.map((s) => s.processId)).toEqual(['txn-contract']);
    expect(flows.every((f) => f.from !== f.to)).toBe(true);
  });

  it('derives the process guide: ordered steps, next modules, transition conditions, de-duplicated errors', () => {
    expect(orderedSteps(SALES)[0]!.id).toBe('start');
    const g = guideOf(SALES);
    expect(g.steps.map((s) => s.id)).not.toContain('start');
    expect(g.nextModules).toEqual(expect.arrayContaining(['property', 'accounting', 'contract', 'finance']));
    expect(g.nextModules).not.toContain('sales');
    expect(g.transitions.map((s) => s.id)).toEqual(['hold']);
    expect(g.errors).toEqual([{ problem: 'Sản phẩm đã được giữ', fix: 'Chọn sản phẩm khác', step: 'Giữ chỗ' }]);
    expect(guideOf(ENTERPRISE).steps).toEqual([]);
    expect(guideOf(CONTRACT).nextModules).toEqual(['collection']);
  });

  it('offers "Mở màn hình" only for routes the menu lets the user open', () => {
    expect(canOpenRoute('/app/holds', ['sal.transaction.view'])).toBe(true);
    expect(canOpenRoute('/app/holds', ['crm.customer.view'])).toBe(false);
    expect(canOpenRoute('/app/transactions/42', ['sal.transaction.view'])).toBe(true);
    expect(canOpenRoute('/app/transactions/:id', ['sal.transaction.view'])).toBe(false);
    expect(canOpenRoute('/app/handover-items/3', ['hdo.plan.view'])).toBe(true);
    expect(canOpenRoute('/app/handover-items/3', [])).toBe(false);
    expect(canOpenRoute('/app/approvals', [])).toBe(true);
    expect(canOpenRoute('/app/processes', [])).toBe(true);
    expect(canOpenRoute('/app/does-not-exist', ['*'])).toBe(false);
    expect(canOpenRoute('https://example.com', [])).toBe(false);
    expect(canOpenRoute(undefined, [])).toBe(false);
  });
});
