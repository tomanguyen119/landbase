import type { BizEnterpriseType } from '../../../platform/businessModel/navModules';

/**
 * LD-055 – the home KPI set follows the tenant's primary enterprise type (core.BusinessProfile.PrimaryEnterpriseType), intersected with the
 * viewer's permissions. Only figures that already exist are used:
 *  - KPI codes served by GET /rpt/dashboard (DashboardService, codes of the KPI dictionary 07). The server already leaves out a figure whose
 *    source permission the viewer lacks (hiddenCount), so the intersection with permissions happens there.
 *  - Server counts of existing endpoints (legal risk dashboard, asset register, CS tickets), each behind the permission of its own page.
 * No formula is added here and nothing is estimated: a figure the platform does not serve yet is shown as an honest "no data" tile.
 */
export type HomeProfile = 'DEVELOPER' | 'DISTRIBUTION' | 'ASSET' | 'DEFAULT';

export function homeProfile(primary: BizEnterpriseType | null | undefined): HomeProfile {
  switch (primary) {
    case 'DEVELOPER':
    case 'PROJECT_DEVELOPMENT':
      return 'DEVELOPER';
    case 'DISTRIBUTOR':
    case 'EXCHANGE':
    case 'BROKERAGE':
      return 'DISTRIBUTION';
    case 'ASSET_MANAGEMENT':
    case 'LEASING':
      return 'ASSET';
    default:
      return 'DEFAULT';
  }
}

/** Extra tiles that do not come from /rpt/dashboard. Each names the permission of the page it reads. */
export type HomeExtra =
  /** GET /land/parcels – parcel count, total area and the land-bank value empty state (the pre-LD-055 home). */
  | 'LAND'
  /** GET /lgl/risk-dashboard – high-severity legal risks and sales gates open above what the dossier supports (ADR-115). */
  | 'LEGAL_GATE'
  /** AGY_COMMISSION_PAYABLE (07 §2, phase E4) is not served by any endpoint yet: an honest "no data" tile linking to the commission page. */
  | 'COMMISSION'
  /** GET /ast/assets?status=ACTIVE – the server's total of assets in use. */
  | 'ASSETS'
  /** GET /cs/tickets?category=MAINTENANCE – the server's totals of new and overdue maintenance requests. */
  | 'MAINTENANCE';

export const EXTRA_PERMISSION: Readonly<Record<HomeExtra, string>> = {
  LAND: 'land.parcel.view',
  LEGAL_GATE: 'lgl.risk.view',
  COMMISSION: 'agy.commission.view',
  ASSETS: 'ast.asset.view',
  MAINTENANCE: 'cs.ticket.view',
};

export type HomeKpiSet = { kpis: readonly string[]; extras: readonly HomeExtra[] };

/** The pre-LD-055 headline metrics – still the set of every other enterprise type and of a viewer who may not read the business profile. */
export const DEFAULT_KPIS = ['SAL_CONTRACT_VALUE', 'COL_CASH_IN', 'COL_OVERDUE', 'INV_UNITS_AVAILABLE'] as const;

export const HOME_KPI_SETS: Readonly<Record<HomeProfile, HomeKpiSet>> = {
  // Inventory, legal gate status, collections against the payment schedule (COL_DUE = outstanding of instalments already due on the
  // current schedule; COL_OVERDUE_RATIO = overdue / due). COL_RATE (on-time collection vs schedule, 07 §2) is not served by /rpt/dashboard.
  DEVELOPER: {
    kpis: ['INV_UNITS_AVAILABLE', 'INV_UNITS_IN_PROCESS', 'INV_UNITS_SOLD', 'COL_CASH_IN', 'COL_DUE', 'COL_OVERDUE', 'COL_OVERDUE_RATIO'],
    extras: ['LEGAL_GATE'],
  },
  // Funnel (new and uncontacted leads → holds → deposits → signed), holds, commission.
  DISTRIBUTION: {
    kpis: ['CRM_LEADS_NEW', 'CRM_LEADS_UNCONTACTED', 'SAL_HOLDS_CREATED', 'SAL_DEPOSITS', 'SAL_HOLD_TO_DEPOSIT_RATE', 'SAL_UNITS_SOLD'],
    extras: ['COMMISSION'],
  },
  // Assets and maintenance requests. No lease KPIs: leasing (G1) is not built.
  ASSET: { kpis: [], extras: ['ASSETS', 'MAINTENANCE'] },
  DEFAULT: { kpis: DEFAULT_KPIS, extras: ['LAND'] },
};

/** The set for a profile, keeping only the extras the viewer may open (dashboard KPIs are filtered by the server). */
export function homeKpiSet(profile: HomeProfile, can: (permission: string) => boolean): HomeKpiSet {
  const set = HOME_KPI_SETS[profile];
  return { kpis: set.kpis, extras: set.extras.filter((e) => can(EXTRA_PERMISSION[e])) };
}
