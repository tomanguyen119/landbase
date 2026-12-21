import {
  LcAgency, LcAi, LcApproval, LcAsset, LcBudget, LcCampaign, LcCash, LcCertificate, LcConstruction, LcContract, LcCustomers, LcFolder, LcHandover,
  LcInventory, LcInvestment, LcLedger, LcMap, LcOrgChart, LcParcel, LcPaymentPlan, LcPriceTag, LcProject, LcPurchase, LcReport, LcSettings,
  LcSupport, LcTransaction, LcUser, type LcIcon,
} from '../../design-system/icons';
import type { NavGroup } from '../../shells/internal/navigation';
import type { EnterpriseType, ModuleKey } from '../processes/types';

/**
 * Enterprise business configuration (ADR-112) – menu side. A tenant can turn business modules off; their menu entries are then hidden for
 * everybody in that tenant. This is UX only: the server keeps checking permissions and keeps serving the data (history needed for audit and
 * accounting is never blocked). Pure functions – the shell passes the disabled keys from GET /core/business-model/modules.
 */

/** Every ModuleKey, at runtime (the compiler checks the list is complete and has no unknown key). Same keys as BusinessModelCatalogue.Modules. */
export const MODULE_KEYS = [
  'land', 'investment', 'legal', 'project', 'property', 'pricing', 'marketing', 'crm', 'sales', 'agency', 'contract', 'collection', 'finance',
  'accounting', 'budget', 'procurement', 'construction', 'handover', 'customer-service', 'asset', 'hr', 'documents', 'workflow', 'reporting', 'ai',
  'admin', 'gis', 'portals',
] as const satisfies readonly ModuleKey[];
type Missing = Exclude<ModuleKey, (typeof MODULE_KEYS)[number]>;
const complete: Missing extends never ? true : Missing = true;
void complete;

/** LandCore icon of every business module (13-ICON-SYSTEM.md §4) – the module list of the business-model page and anything else that names a module. */
export const MODULE_ICONS: Readonly<Record<ModuleKey, LcIcon>> = {
  land: LcParcel, investment: LcInvestment, legal: LcCertificate, project: LcProject, property: LcInventory, pricing: LcPriceTag,
  marketing: LcCampaign, crm: LcCustomers, sales: LcTransaction, agency: LcAgency, contract: LcContract, collection: LcPaymentPlan,
  finance: LcCash, accounting: LcLedger, budget: LcBudget, procurement: LcPurchase, construction: LcConstruction, handover: LcHandover,
  'customer-service': LcSupport, asset: LcAsset, hr: LcOrgChart, documents: LcFolder, workflow: LcApproval, reporting: LcReport, ai: LcAi,
  admin: LcSettings, gis: LcMap, portals: LcUser,
};

/** Core modules – never hidden, whatever the stored setting says (the server refuses to turn them off as well). */
export const CORE_MODULES: ReadonlySet<ModuleKey> = new Set<ModuleKey>(['admin', 'workflow', 'documents']);

/**
 * Menu route → business module. Longest prefix wins (so /app/admin/ai is "ai" while /app/admin/users is "admin"). A route that is not listed
 * belongs to no module and is always shown (home, approvals, signing authorities, the process centre …).
 */
export const ROUTE_MODULES: ReadonlyArray<readonly [string, ModuleKey]> = [
  ['/app/map', 'gis'],
  ['/app/approvals', 'workflow'],
  ['/app/delegations', 'workflow'],
  ['/app/land', 'land'],
  ['/app/ivm', 'investment'],
  ['/app/legal-documents', 'legal'],
  ['/app/legal-document-types', 'legal'],
  ['/app/legal-risk', 'legal'],
  ['/app/sales-gate', 'legal'],
  ['/app/projects', 'project'],
  ['/app/inventory', 'property'],
  ['/app/properties', 'property'],
  ['/app/property-types', 'property'],
  ['/app/price-lists', 'pricing'],
  ['/app/sales-policies', 'pricing'],
  ['/app/promotions', 'pricing'],
  ['/app/payment-plans', 'pricing'],
  ['/app/leads', 'crm'],
  ['/app/customers', 'crm'],
  ['/app/crm-duplicates', 'crm'],
  ['/app/holds', 'sales'],
  ['/app/transactions', 'sales'],
  ['/app/sales-funnel', 'sales'],
  ['/app/campaigns', 'marketing'],
  ['/app/agency', 'agency'],
  ['/app/agency-commission', 'agency'],
  ['/app/contracts', 'contract'],
  ['/app/contract-templates', 'contract'],
  ['/app/receipts', 'collection'],
  ['/app/receivables', 'collection'],
  ['/app/reminders', 'collection'],
  ['/app/late-penalties', 'collection'],
  ['/app/handover-plans', 'handover'],
  ['/app/checklist-templates', 'handover'],
  ['/app/tickets', 'customer-service'],
  ['/app/documents', 'documents'],
  ['/app/report-studio', 'reporting'],
  ['/app/dashboards', 'reporting'],
  ['/app/targets', 'reporting'],
  ['/app/ops', 'construction'],
  ['/app/pur', 'procurement'],
  ['/app/gl', 'accounting'],
  ['/app/fin', 'finance'],
  ['/app/cash-flow', 'finance'],
  ['/app/bud', 'budget'],
  ['/app/ast', 'asset'],
  ['/app/hr', 'hr'],
  ['/app/admin/ai', 'ai'],
  ['/app/admin', 'admin'],
];

const matches = (route: string, prefix: string) => route === prefix || route.startsWith(`${prefix}/`);

/** The business module a route belongs to, or null when it belongs to none (always visible). */
export function moduleForRoute(route: string): ModuleKey | null {
  let best: readonly [string, ModuleKey] | null = null;
  for (const entry of ROUTE_MODULES) if (matches(route, entry[0]) && (!best || entry[0].length > best[0].length)) best = entry;
  return best?.[1] ?? null;
}

/** Hides the entries of disabled modules (core modules are never hidden) and drops groups left empty. */
export function filterNavigationByModules(groups: NavGroup[], disabled: Iterable<string>): NavGroup[] {
  const off = new Set([...disabled].filter((k) => !CORE_MODULES.has(k as ModuleKey)));
  if (off.size === 0) return groups;
  return groups
    .map((g) => ({ ...g, items: g.items.filter((i) => {
      const m = moduleForRoute(i.to);
      return m === null || !off.has(m);
    }) }))
    .filter((g) => g.items.length > 0);
}

/** Business models of the enterprise configuration: the process catalogue's EnterpriseType plus KĐT / KCN developers. */
export type BizEnterpriseType = EnterpriseType | 'URBAN_INDUSTRIAL_PARK';

/** Process diagrams are tagged with EnterpriseType; a KĐT / KCN developer follows the developer's processes. */
export function processEnterpriseTypes(types: readonly BizEnterpriseType[]): EnterpriseType[] {
  return [...new Set(types.map((t) => (t === 'URBAN_INDUSTRIAL_PARK' ? 'DEVELOPER' : t)))];
}
