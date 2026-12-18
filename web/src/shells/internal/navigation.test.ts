import { describe, expect, it } from 'vitest';
import { visibleNavigation } from './navigation';

const paths = (perms: string[]) => visibleNavigation(perms).flatMap((g) => g.items.map((i) => i.to));

describe('visibleNavigation', () => {
  it('hides items and empty groups the user has no permission for', () => {
    const groups = visibleNavigation([]);
    expect(groups.map((g) => g.label)).toEqual(['nav.overview']);
    expect(paths([])).toEqual(['/app', '/app/approvals', '/app/delegations']);
  });
  it('shows the product group with prop.property.view', () => {
    expect(paths(['prop.property.view'])).toEqual(['/app', '/app/approvals', '/app/delegations', '/app/inventory', '/app/properties']);
  });
  it('shows legal and price list entries only with their permissions', () => {
    expect(paths(['prj.project.view', 'lgl.salesgate.view', 'prop.pricelist.view'])).toEqual([
      '/app', '/app/approvals', '/app/delegations', '/app/projects', '/app/sales-gate', '/app/price-lists',
    ]);
  });
  it('shows sales policies and payment plans with their view permissions', () => {
    expect(paths(['prop.salespolicy.view', 'prop.paymentplan.view'])).toEqual(['/app', '/app/approvals', '/app/delegations', '/app/sales-policies', '/app/payment-plans']);
  });
  it('shows the customer group with CRM view permissions', () => {
    expect(paths(['crm.lead.view'])).toEqual(['/app', '/app/approvals', '/app/delegations', '/app/leads']);
    expect(paths(['crm.lead.view', 'crm.customer.view'])).toEqual(['/app', '/app/approvals', '/app/delegations', '/app/leads', '/app/customers']);
    expect(visibleNavigation(['crm.customer.view']).map((g) => g.label)).toEqual(['nav.overview', 'nav.customerGroup']);
  });
});
