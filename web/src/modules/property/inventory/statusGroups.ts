import type { PaletteToken } from '../../../design-system/tokens';

/**
 * Display groups of the inventory board (Master Prompt §9, ADR-125): a PRESENTATION mapping from the real M06 SALES status codes to six
 * groups shared by the KPI tiles, the overview donut, the charts and the legend. It never changes a status code, never decides availability
 * and is not revenue recognition (a held or booked unit is never counted as sold).
 *
 * Assumptions recorded as Business Questions (docs/design/00-ADR.md, ADR-125): BOOKED sits with "Giữ chỗ" (deposit not yet paid);
 * "Đã ký HĐ" = CONTRACT_SIGNED only (whether a "Đã bán" group should differ is open); LIQUIDATING, NOT_RELEASED, READY_FOR_SALE and
 * CANCELLED are "Khác". A status the catalogue adds later falls into "Khác" until it is mapped here.
 */
export type StatusGroup = 'OPEN' | 'RESERVED' | 'DEPOSITED' | 'SIGNED' | 'LOCKED' | 'OTHER';

export const STATUS_GROUPS: readonly StatusGroup[] = ['OPEN', 'RESERVED', 'DEPOSITED', 'SIGNED', 'LOCKED', 'OTHER'];

const SALES_GROUP: Record<string, StatusGroup> = {
  AVAILABLE: 'OPEN',
  HOLD: 'RESERVED',
  BOOKED: 'RESERVED',
  DEPOSITED: 'DEPOSITED',
  CONTRACT_SIGNED: 'SIGNED',
  LOCKED: 'LOCKED',
  SUSPENDED: 'LOCKED',
};

/** Palette token per group (light blue / yellow / orange / green / red / grey). */
export const GROUP_TOKEN: Record<StatusGroup, PaletteToken> = {
  OPEN: 'sky', RESERVED: 'amber', DEPOSITED: 'orange', SIGNED: 'green', LOCKED: 'rose', OTHER: 'slate',
};

/** The group of a SALES status code (anything unmapped is OTHER). */
export function salesGroup(code: string | null | undefined): StatusGroup {
  return (code && SALES_GROUP[code]) || 'OTHER';
}

/** Codes of the catalogue (in its order) that fall into a group: used to filter the board by a group. */
export function codesOfGroup(group: StatusGroup, catalogOrder: string[]): string[] {
  return catalogOrder.filter((c) => salesGroup(c) === group);
}

/** Count of units per group, every group present (0 when none). */
export function groupCounts(codes: Iterable<string | null | undefined>): Record<StatusGroup, number> {
  const out = { OPEN: 0, RESERVED: 0, DEPOSITED: 0, SIGNED: 0, LOCKED: 0, OTHER: 0 } as Record<StatusGroup, number>;
  for (const c of codes) out[salesGroup(c)]++;
  return out;
}
