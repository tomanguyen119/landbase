import { Building2, FileCheck2, Grid3x3, LayoutDashboard, List, ReceiptText, ShieldCheck, type LucideIcon } from 'lucide-react';

export type NavItem = { to: string; label: string; icon: LucideIcon; perms: string[]; keywords?: string };
export type NavGroup = { label: string; items: NavItem[] };

/**
 * Internal menu (08 §4.2), grouped by value chain. Only modules that are implemented appear – no placeholder screens.
 * perms is UX only (any one grants visibility); the server checks every request. Empty groups are hidden.
 */
export const navigation: NavGroup[] = [
  { label: 'nav.overview', items: [{ to: '/app', label: 'nav.home', icon: LayoutDashboard, perms: [] }] },
  {
    label: 'nav.projectGroup',
    items: [
      { to: '/app/projects', label: 'nav.projects', icon: Building2, perms: ['prj.project.view'], keywords: 'du an' },
      { to: '/app/legal-documents', label: 'nav.legalDocuments', icon: FileCheck2, perms: ['lgl.document.view'], keywords: 'phap ly giay to' },
      { to: '/app/sales-gate', label: 'nav.salesGate', icon: ShieldCheck, perms: ['lgl.salesgate.view'], keywords: 'cong ban hang mo ban' },
    ],
  },
  {
    label: 'nav.productGroup',
    items: [
      { to: '/app/inventory', label: 'nav.inventory', icon: Grid3x3, perms: ['prop.property.view'], keywords: 'bang hang' },
      { to: '/app/properties', label: 'nav.properties', icon: List, perms: ['prop.property.view'], keywords: 'san pham can' },
      { to: '/app/price-lists', label: 'nav.priceLists', icon: ReceiptText, perms: ['prop.pricelist.view'], keywords: 'bang gia' },
    ],
  },
];

export function visibleNavigation(permissions: readonly string[]): NavGroup[] {
  return navigation
    .map((g) => ({ ...g, items: g.items.filter((i) => i.perms.length === 0 || i.perms.some((p) => permissions.includes(p))) }))
    .filter((g) => g.items.length > 0);
}
