import { useQuery } from '@tanstack/react-query';
import {
  LcBooking, LcCertificate, LcConstruction, LcContractEnd, LcContractSigned, LcDeposit, LcHandover, LcHold, LcHome, LcPaymentPlan, LcPriceTag,
  LcSecurity, LcStatusAvailable, LcStatusCancelled, LcStatusPaused, LcStatusReady, LcStatusUnknown, LcStatusUnreleased, LcUnitLock,
  type LcIcon,
} from '../design-system/icons';
import type { PaletteToken } from '../design-system/tokens';
import { http } from '../platform/http/client';

export const DIMENSIONS = ['SALES', 'PAYMENT', 'CONSTRUCTION', 'HANDOVER', 'LEGAL', 'OCCUPANCY', 'WARRANTY'] as const;
export type Dimension = (typeof DIMENSIONS)[number];

export type StatusCode = { code: string; labelVi: string; labelEn: string; isInitial: boolean; isTerminal: boolean; semanticGroup: string | null; sortOrder: number };
export type StatusDimension = { code: Dimension; name: string; ownerModule: string; changeMode: string; statuses: StatusCode[]; disabledByCategory: Record<string, string[]> };
export type StatusTransition = { dimension: string; from: string; to: string; triggerKind: string; sources: string[]; permission: string | null; guards: string[] | null; requiresReason: boolean };
export type StatusCatalog = { dimensions: StatusDimension[]; transitions: StatusTransition[]; constraints: unknown[] };

/** Status labels come from the server catalogue (GET /prop/status-catalog), cached a day (08 §2.2) – never hard-coded here. */
export const useStatusCatalog = () =>
  useQuery({ queryKey: ['prop', 'status-catalog'], queryFn: () => http.get<StatusCatalog>('/prop/status-catalog'), staleTime: 24 * 3600_000 });

/** Dimension icons (LandCore set, 13-ICON-SYSTEM.md §5): LEGAL is the land-use certificate, WARRANTY the checked shield. */
export const dimensionIcon: Record<Dimension, LcIcon> = {
  SALES: LcPriceTag, PAYMENT: LcPaymentPlan, CONSTRUCTION: LcConstruction, HANDOVER: LcHandover, LEGAL: LcCertificate, OCCUPANCY: LcHome,
  WARRANTY: LcSecurity,
};

type Default = { token: PaletteToken; short?: string; icon?: LcIcon; pattern?: 'striped' | 'dashed' | 'struck' };

/** Default display tokens (08 §2.2): palette token, short code and icon. Tenant configuration (later slice) overrides them. */
export const defaults: Record<Dimension, Record<string, Default>> = {
  SALES: {
    NOT_RELEASED: { token: 'slate', short: 'CM', icon: LcStatusUnreleased, pattern: 'striped' },
    READY_FOR_SALE: { token: 'sky', short: 'SS', icon: LcStatusReady },
    AVAILABLE: { token: 'green', short: 'MB', icon: LcStatusAvailable },
    LOCKED: { token: 'zinc', short: 'KH', icon: LcUnitLock },
    SUSPENDED: { token: 'zinc', short: 'TN', icon: LcStatusPaused, pattern: 'dashed' },
    HOLD: { token: 'amber', short: 'GC', icon: LcHold },
    BOOKED: { token: 'orange', short: 'DK', icon: LcBooking },
    DEPOSITED: { token: 'purple', short: 'DC', icon: LcDeposit },
    CONTRACT_SIGNED: { token: 'indigo', short: 'HĐ', icon: LcContractSigned },   // a won sale: deep indigo, never the red of overdue / error
    LIQUIDATING: { token: 'red', short: 'TL', icon: LcContractEnd, pattern: 'dashed' },
    CANCELLED: { token: 'stone', short: 'HY', icon: LcStatusCancelled, pattern: 'struck' },
  },
  PAYMENT: {
    NONE: { token: 'slate' }, AWAITING_PAYMENT: { token: 'sky' }, PARTIALLY_PAID: { token: 'amber' }, ON_TRACK: { token: 'blue' },
    OVERDUE: { token: 'red' }, FULLY_PAID: { token: 'green' }, REFUND_PROCESSING: { token: 'purple' }, REFUNDED: { token: 'stone' },
  },
  CONSTRUCTION: {
    NOT_STARTED: { token: 'slate' }, FOUNDATION: { token: 'sky' }, STRUCTURE: { token: 'sky' }, FINISHING: { token: 'sky' },
    INTERNAL_INSPECTION: { token: 'blue' }, AWAITING_ACCEPTANCE: { token: 'amber' }, TECHNICALLY_ACCEPTED: { token: 'teal' },
    HANDOVER_READY: { token: 'green' }, NOT_HANDOVER_READY: { token: 'red' },
  },
  HANDOVER: {
    NOT_PLANNED: { token: 'slate' }, PENDING_ELIGIBILITY: { token: 'amber' }, ELIGIBLE: { token: 'sky' }, AWAITING_REGISTRATION: { token: 'blue' },
    SCHEDULED: { token: 'blue' }, NOTIFIED: { token: 'blue' }, INSPECTING: { token: 'indigo' }, MINUTES_DRAFTING: { token: 'indigo' },
    HANDED_OVER_WITH_DEFECTS: { token: 'orange' }, HANDED_OVER: { token: 'green' }, REFUSED: { token: 'red' }, POSTPONED: { token: 'amber' },
    APPOINTMENT_CANCELLED: { token: 'stone' },
  },
  LEGAL: {
    DOSSIER_INCOMPLETE: { token: 'red' }, DOSSIER_IN_PROGRESS: { token: 'sky' }, DOSSIER_COMPLETE: { token: 'blue' },
    CERTIFICATE_PROCESSING: { token: 'amber' }, CERTIFICATE_ISSUED: { token: 'teal' }, CERTIFICATE_DELIVERED: { token: 'green' },
  },
  OCCUPANCY: { NOT_IN_USE: { token: 'slate' }, HANDED_OVER: { token: 'sky' }, IN_USE: { token: 'green' }, LEASED: { token: 'teal' } },
  WARRANTY: { NOT_STARTED: { token: 'slate' }, UNDER_WARRANTY: { token: 'green' }, WARRANTY_ENDED: { token: 'stone' } },
};

export type StatusMeta = { label: string; short: string; icon: LcIcon; token: PaletteToken; pattern?: Default['pattern']; known: boolean };

/** Pure resolver (tested): catalogue label + default token; an unknown code shows the code itself in the neutral tone (08 §2.2). */
export function resolveStatusMeta(catalog: StatusCatalog | undefined, dimension: string, code: string): StatusMeta {
  const dim = catalog?.dimensions.find((d) => d.code === dimension);
  const def = (defaults as Record<string, Record<string, Default>>)[dimension]?.[code];
  const label = dim?.statuses.find((s) => s.code === code)?.labelVi;
  const icon = def?.icon ?? dimensionIcon[dimension as Dimension] ?? LcStatusUnknown;
  return { label: label ?? code, short: def?.short ?? label ?? code, icon, token: def?.token ?? 'slate', pattern: def?.pattern, known: !!label };
}

export function usePropertyStatusMeta(dimension: string, code: string): StatusMeta {
  const { data } = useStatusCatalog();
  return resolveStatusMeta(data, dimension, code);
}

export type LegendEntry = { code: string; label: string; count: number };

/**
 * Legend of a lens (bảng hàng): every status of the dimension in catalogue order with its count (0 when none), then any code the grid
 * returned that the catalogue does not know (shown as itself, never hidden).
 */
export function legendEntries(catalog: StatusCatalog | undefined, dimension: string, counts: Record<string, number>): LegendEntry[] {
  const statuses = [...(catalog?.dimensions.find((d) => d.code === dimension)?.statuses ?? [])].sort((a, b) => a.sortOrder - b.sortOrder);
  const known = new Set(statuses.map((s) => s.code));
  return [
    ...statuses.map((s) => ({ code: s.code, label: s.labelVi, count: counts[s.code] ?? 0 })),
    ...Object.keys(counts).filter((c) => !known.has(c)).sort().map((c) => ({ code: c, label: c, count: counts[c] ?? 0 })),
  ];
}

/** Installment status tones (08 §2.2: NOT_DUE neutral, DUE info, PARTIALLY_PAID warning, PAID success, OVERDUE danger, WAIVED / CANCELLED neutral). */
const installment: Record<string, PaletteToken> = { NOT_DUE: 'slate', DUE: 'sky', PARTIALLY_PAID: 'amber', PAID: 'green', OVERDUE: 'red', WAIVED: 'stone', CANCELLED: 'stone' };

/**
 * Palette token of a status value in a report / dashboard column – one status → colour map for charts and the inventory grid. The property
 * dimension named by the column key (SalesStatus, PaymentStatus, HandoverStatus…), handover items' Status, and installment statuses
 * (INSTALLMENTS / RECEIVABLE_AGING). null when the column is not a known status column or the code is unknown: the chart keeps its slot.
 */
const SALES_EVENT_STATE: Record<string, string> = {
  HOLD_CREATED: 'HOLD', BOOKING_CREATED: 'BOOKED', BOOKED: 'BOOKED', DEPOSITED: 'DEPOSITED', CONTRACT_SIGNED: 'CONTRACT_SIGNED',
  CANCELLED: 'CANCELLED', EXPIRED: 'CANCELLED', CONTRACT_TERMINATED: 'LIQUIDATING',
};
const byDimCode = (d: string, code: string): PaletteToken | null => (defaults as Record<string, Record<string, Default>>)[d]?.[code]?.token ?? null;

export function statusTokenFor(dataset: string, columnKey: string, code: string): PaletteToken | null {
  const byDim = (d: string) => (defaults as Record<string, Record<string, Default>>)[d]?.[code]?.token ?? null;
  const dim = /^(Sales|Payment|Construction|Handover|Legal|Occupancy|Warranty)Status$/.exec(columnKey)?.[1]?.toUpperCase();
  if (dim) return byDim(dim);
  // sales events read in the colour of the unit state they lead to (a hold is amber, a deposit violet, a signing indigo)
  if (dataset === 'SALES_EVENTS' && columnKey === 'EventType') return byDimCode('SALES', SALES_EVENT_STATE[code] ?? code);
  if (dataset === 'CONTRACTS' && columnKey === 'Status') return code === 'SIGNED' ? byDimCode('SALES', 'CONTRACT_SIGNED') : null;
  if (columnKey !== 'Status') return null;
  if (dataset === 'INSTALLMENTS' || dataset === 'RECEIVABLE_AGING') return installment[code] ?? null;
  if (dataset === 'HANDOVER_ITEMS') return byDim('HANDOVER');
  if (dataset === 'AGENCY_SALES') return byDim('SALES');
  return null;
}
