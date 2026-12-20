import type { Parcel } from './api';

/**
 * Land bank overview ("Quản lý quỹ đất") computed in the browser from the parcel register the user may read (GET /land/parcels). Only stored fields
 * are grouped – recorded area, land-use purpose code, legal status, project, province. Value, exploitation status and land user are not stored
 * (CR-UI-003 / CR-UI-003b) and are never estimated here.
 */
export type Group = { key: string; count: number; areaM2: number; sharePct: number };
export type LandBankSummary = {
  count: number;
  areaM2: number;
  byStatus: Group[];
  byPurpose: Group[];
  byProject: Group[];
  byProvince: Group[];
  /** Parcels named in at least one investment case (null when the cases are not readable). */
  inCases: { count: number; areaM2: number } | null;
};

/** Sum of recorded areas with cent rounding, so 0,1 + 0,2 shows 0,3. */
const add = (a: number, b: number) => Math.round((a + b) * 100) / 100;

export function groupBy<P extends { areaM2: number }>(parcels: P[], keyOf: (p: P) => string, total: number): Group[] {
  const m = new Map<string, Group>();
  for (const p of parcels) {
    const key = keyOf(p);
    const g = m.get(key) ?? { key, count: 0, areaM2: 0, sharePct: 0 };
    g.count += 1;
    g.areaM2 = add(g.areaM2, p.areaM2);
    m.set(key, g);
  }
  return [...m.values()]
    .map((g) => ({ ...g, sharePct: total > 0 ? Math.round((g.areaM2 / total) * 1000) / 10 : 0 }))
    .sort((a, b) => b.areaM2 - a.areaM2 || a.key.localeCompare(b.key, 'vi'));
}

/** Key used for a missing value (the screen labels it "Chưa ghi"). */
export const NONE = '';

export function summarize(parcels: Parcel[], caseParcelIds: Set<number> | null): LandBankSummary {
  const areaM2 = parcels.reduce((s, p) => add(s, p.areaM2), 0);
  const g = (k: (p: Parcel) => string) => groupBy(parcels, k, areaM2);
  const linked = caseParcelIds ? parcels.filter((p) => caseParcelIds.has(p.id)) : null;
  return {
    count: parcels.length,
    areaM2,
    byStatus: g((p) => p.legalStatus),
    byPurpose: g((p) => p.landUsePurpose?.trim() || NONE),
    byProject: g((p) => (p.projectId === null ? NONE : String(p.projectId))),
    byProvince: g((p) => p.province?.trim() || NONE),
    inCases: linked ? { count: linked.length, areaM2: linked.reduce((s, p) => add(s, p.areaM2), 0) } : null,
  };
}

/** m² → hectares for the headline figure (1 ha = 10 000 m²; a unit conversion, not a geometric computation). */
export const toHectares = (m2: number) => Math.round(m2 / 100) / 100;
