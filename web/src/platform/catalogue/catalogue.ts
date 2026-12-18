import { useQuery } from '@tanstack/react-query';
import { http } from '../http/client';

/**
 * Tenant catalogues (ADR-082): business lists a tenant edits without changing system behaviour (lead source, activity type, outcome, segment,
 * ticket sub-category …). The code is immutable and is what records store; the label, order, colour and active flag are the tenant's.
 * Dropdowns for new entry show active items only; existing records keep showing their (possibly deactivated) item's label.
 */
export type CatalogueItem = {
  id: number; typeCode: string; code: string; label: string; sortOrder: number; isActive: boolean; parentCode: string | null; colorHex: string | null;
  isSystem: boolean; isUsed: boolean; rowVersion: string;
};

export const CATALOGUES = {
  leadSource: 'CRM_LEAD_SOURCE',
  activityType: 'CRM_ACTIVITY_TYPE',
  activityOutcome: 'CRM_ACTIVITY_OUTCOME',
  customerSegment: 'CRM_CUSTOMER_SEGMENT',
  /** ADR-088: why a lead / opportunity was lost (2 levels). */
  lostReason: 'CRM_LOST_REASON',
  /** ADR-096 (BQ-180): why a lead is unqualified (mandatory when closing as UNQUALIFIED). */
  unqualifiedReason: 'CRM_LEAD_UNQUALIFIED_REASON',
  /** ADR-088: customer tags (colour chips). */
  customerTag: 'CRM_CUSTOMER_TAG',
  ticketCategory: 'CS_TICKET_CATEGORY',
} as const;

export const catalogueKey = (typeCode: string) => ['catalogue', typeCode] as const;

/** All items of a type, inactive included (labels for history); pick active ones with {@link activeItems}. Cached for a minute. */
export function useCatalogue(typeCode: string, enabled = true) {
  return useQuery({
    queryKey: catalogueKey(typeCode),
    queryFn: ({ signal }) => http.get<CatalogueItem[]>(`/core/catalogues/${typeCode}/items`, { includeInactive: true }, signal),
    staleTime: 60_000,
    enabled,
  });
}

/** Active items for a new entry, optionally only the children of one parent (2-level lists) or only top-level items (parentCode null). */
export function activeItems(items: readonly CatalogueItem[] | undefined, parentCode?: string | null): CatalogueItem[] {
  return (items ?? []).filter((i) => i.isActive && (parentCode === undefined || i.parentCode === parentCode));
}

/** Label of a stored code; the code itself when the item is unknown (e.g. an old value never registered). */
export function catalogueLabel(items: readonly CatalogueItem[] | undefined, code: string | null | undefined): string {
  if (!code) return '';
  return items?.find((i) => i.code === code)?.label ?? code;
}
