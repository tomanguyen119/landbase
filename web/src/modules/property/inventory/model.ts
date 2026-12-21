import { OTHER_WING, compareUnit, wingOf, type FloorLayout, type GridCellView } from '../../../domain-ui/InventoryGrid';

/**
 * Inventory board model (ui 2026-12, "Bảng hàng" redesign): the grid response flattened into one row per unit with its floor and wing, plus the
 * figures the four views share (Sơ đồ tầng, Danh sách, Toàn cảnh, Biểu đồ). Pure functions on data already loaded – no new API, no business
 * grouping of statuses: every figure is per status code of the chosen lens, in the tenant's catalogue order.
 */
export type InvUnit = GridCellView & { floorNo: string; wing: string };

export type InvFloor = { floorNo: string; cells: GridCellView[] };

export function flattenUnits(floors: InvFloor[], layouts: Record<string, FloorLayout>): InvUnit[] {
  const out: InvUnit[] = [];
  for (const f of floors)
    for (const c of f.cells) {
      const l = c.subdivisionId !== undefined ? layouts[String(c.subdivisionId)] : undefined;
      out.push({ ...c, floorNo: f.floorNo, wing: l ? (wingOf(c.unitNo, l)?.code ?? OTHER_WING) : OTHER_WING });
    }
  return out;
}

/** Floor numbers high → low (numeric when both are numbers), as the board draws them. */
export function floorOrder(units: { floorNo: string }[]): string[] {
  return [...new Set(units.map((u) => u.floorNo))].sort((a, b) => -compareUnit(a, b));
}

export function countBy<T>(items: T[], key: (x: T) => string): Record<string, number> {
  const m: Record<string, number> = {};
  for (const x of items) { const k = key(x); m[k] = (m[k] ?? 0) + 1; }
  return m;
}

/** Room configuration of a unit: "2PN · 2WC", "2PN", or "" when unknown. */
export function roomsLabel(u: { bedrooms?: number | null; bathrooms?: number | null }): string {
  const parts = [u.bedrooms !== null && u.bedrooms !== undefined ? `${u.bedrooms}PN` : '', u.bathrooms !== null && u.bathrooms !== undefined ? `${u.bathrooms}WC` : '']
    .filter(Boolean);
  return parts.join(' · ');
}

/** Statuses to show, catalogue order first, then codes the catalogue does not know (still counted, never hidden). */
export function orderedStatuses(catalogOrder: string[], counts: Record<string, number>): string[] {
  const known = catalogOrder.filter((c) => (counts[c] ?? 0) > 0);
  const extra = Object.keys(counts).filter((c) => (counts[c] ?? 0) > 0 && !catalogOrder.includes(c)).sort();
  return [...known, ...extra];
}

/** Status counts per group (wing, floor, room configuration …): rows in `order`, each with its total and counts by status. */
export function statusMatrix<T extends { status: string }>(items: T[], group: (x: T) => string, order?: string[]) {
  const rows = new Map<string, { key: string; total: number; counts: Record<string, number> }>();
  for (const k of order ?? []) rows.set(k, { key: k, total: 0, counts: {} });
  for (const x of items) {
    const k = group(x);
    const r = rows.get(k) ?? rows.set(k, { key: k, total: 0, counts: {} }).get(k)!;
    r.total++;
    r.counts[x.status] = (r.counts[x.status] ?? 0) + 1;
  }
  return [...rows.values()];
}

/** Units of one floor split by wing in the layout's order ("other" last, only when it has units). */
export function floorWings(units: InvUnit[], floorNo: string, layout: FloorLayout | undefined) {
  const on = units.filter((u) => u.floorNo === floorNo).sort((a, b) => compareUnit(a.unitNo ?? '', b.unitNo ?? ''));
  if (!layout) return [{ code: OTHER_WING, name: '', fromUnit: '', toUnit: '', note: null as string | null | undefined, units: on }];
  const wings = layout.wings.map((w) => ({ ...w, units: on.filter((u) => u.wing === w.code) }));
  const other = on.filter((u) => u.wing === OTHER_WING);
  return other.length ? [...wings, { code: OTHER_WING, name: '', fromUnit: '', toUnit: '', note: null, units: other }] : wings;
}

/** CSV (UTF-8 with BOM so Excel opens Vietnamese correctly; ";" is not used – RFC 4180 commas and quotes). */
export function toCsv(header: string[], rows: (string | number | null | undefined)[][]): string {
  const esc = (v: string | number | null | undefined) => {
    const s = v === null || v === undefined ? '' : String(v);
    return /[",\n\r]/.test(s) ? `"${s.replace(/"/g, '""')}"` : s;
  };
  return '\uFEFF' + [header, ...rows].map((r) => r.map(esc).join(',')).join('\r\n');
}

export function downloadText(name: string, text: string, type = 'text/csv;charset=utf-8') {
  const url = URL.createObjectURL(new Blob([text], { type }));
  const a = document.createElement('a');
  a.href = url;
  a.download = name;
  document.body.appendChild(a);
  a.click();
  a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 0);
}
