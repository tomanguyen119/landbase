/**
 * LandCore icon geometry (24 × 24 grid, 2 px safe margin, drawn for a 1.75 stroke with round caps / joins).
 *
 * Pure data, no React: the components (./index.tsx), the gallery, the tests and the SVG sprite generator
 * (scripts/build-icon-sprite.ts) all read from here. Each icon has
 *   b – base strokes (always currentColor)
 *   a – accent strokes (currentColor in tone="mono", brand gold in tone="brand")
 *   f – accent shapes drawn filled + stroked (same colour rule as `a`)
 *
 * Brand DNA (from the LandCore mark): the isometric land tile – a rhombus with a 2 : 1 slope – appears as the
 * ground plane, stacked layers and "tile bullets"; the filled core rhombus is the platform's core.
 * Original drawings – no third-party icon geometry.
 */
export type LcIconData = { readonly b: readonly string[]; readonly a?: readonly string[]; readonly f?: readonly string[] };

const n = (v: number) => +v.toFixed(3);
/** Circle as a path. */
const c = (cx: number, cy: number, r: number) => `M${n(cx - r)} ${cy}a${r} ${r} 0 1 0 ${n(2 * r)} 0a${r} ${r} 0 1 0 ${n(-2 * r)} 0Z`;
/** Rounded rectangle as a path. */
const r = (x: number, y: number, w: number, h: number, rx: number) =>
  `M${n(x + rx)} ${y}h${n(w - 2 * rx)}a${rx} ${rx} 0 0 1 ${rx} ${rx}v${n(h - 2 * rx)}a${rx} ${rx} 0 0 1 ${-rx} ${rx}h${n(-(w - 2 * rx))}a${rx} ${rx} 0 0 1 ${-rx} ${-rx}v${n(-(h - 2 * rx))}a${rx} ${rx} 0 0 1 ${rx} ${-rx}Z`;
/** Isometric tile (rhombus, 2 : 1) centred on (cx, cy), half-width w. */
const t = (cx: number, cy: number, w: number) => `M${cx} ${n(cy - w / 2)}L${n(cx + w)} ${cy}L${cx} ${n(cy + w / 2)}L${n(cx - w)} ${cy}Z`;
/** A dot (round cap on a zero-length line). */
const d = (x: number, y: number) => `M${x} ${y}h.01`;

/* Shared parts ---------------------------------------------------------------------------------------- */
/** Document with a folded corner (left 5, right 19). */
const DOC = 'M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8Z';
const DOC_FOLD = 'M14 3v3.5A1.5 1.5 0 0 0 15.5 8H19';
/** Document opened on the lower right for a badge (ends before x 12 / y 12). */
const DOC_OPEN = 'M11 21H7a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h7l5 5v3';
const PERSON_HEAD = c(12, 8, 3.5);
const PERSON_BODY = 'M5 20.5a7 7 0 0 1 14 0';
const SHIELD = 'M12 2.8 19.5 5.6v5.7c0 4.7-3.1 8.4-7.5 9.9-4.4-1.5-7.5-5.2-7.5-9.9V5.6Z';
const STAR = (cx: number, cy: number, s: number) =>
  `M${cx} ${n(cy - s)}Q${n(cx + s * 0.2)} ${n(cy - s * 0.2)} ${n(cx + s)} ${cy}Q${n(cx + s * 0.2)} ${n(cy + s * 0.2)} ${cx} ${n(cy + s)}Q${n(cx - s * 0.2)} ${n(cy + s * 0.2)} ${n(cx - s)} ${cy}Q${n(cx - s * 0.2)} ${n(cy - s * 0.2)} ${cx} ${n(cy - s)}Z`;

/* 1 · Overview, map, approvals ------------------------------------------------------------------------ */
/** The brand mark as a line icon: the land plane split into four parcels by two roads (one parcel lit), on its base layer. */
export const overview: LcIconData = {
  b: [t(12, 9.25, 9.5), 'M7.25 6.875l9.5 4.75', 'M16.75 6.875l-9.5 4.75', 'M2.5 14.75l9.5 4.75 9.5-4.75'],
  f: [t(12, 11.625, 2)]
};
export const home: LcIconData = {
  b: ['M3.5 10.5 12 3.5l8.5 7', 'M5.75 8.75V19a1.5 1.5 0 0 0 1.5 1.5h9.5a1.5 1.5 0 0 0 1.5-1.5V8.75'],
  a: ['M10.25 20.5v-3.75a1.75 1.75 0 0 1 3.5 0v3.75']
};
/** GIS map: a pin standing on a land tile. */
export const map: LcIconData = {
  b: ['M8.2 13.4 3 16l9 4.5 9-4.5-5.2-2.6'],
  a: ['M12 16.5s-5-4.4-5-8.3a5 5 0 0 1 10 0c0 3.9-5 8.3-5 8.3Z'],
  f: [c(12, 8.2, 1.4)],
};
/** Folded map (administrative units / regions). */
export const region: LcIconData = {
  b: ['M3.5 6.5 9 4l6 2.5L20.5 4v13.5L15 20l-6-2.5-5.5 2.5Z', 'M9 4v13.5'],
  a: ['M15 6.5V20'],
};
export const approval: LcIconData = {
  b: [DOC_OPEN, 'M8.5 8.5h5M8.5 12h3'],
  a: [c(16.5, 16.5, 4.5), 'M14.6 16.6l1.3 1.3 2.6-2.7'],
};
export const delegate: LcIconData = {
  b: [c(9, 8, 3.5), 'M2.5 20.5a6.5 6.5 0 0 1 11.6-4'],
  a: ['M15 17h6.5', 'M18.5 14l3 3-3 3'],
};
/** Business process map: a route from the start tile, turning twice, to the lit goal tile. */
export const processMap: LcIconData = {
  b: [t(5, 19, 2.5), 'M7.5 19h7a3.25 3.25 0 0 0 0-6.5h-5a3.25 3.25 0 0 1 0-6.5h5'],
  f: [t(19, 6, 2.5)],
};

/* 2 · Land ------------------------------------------------------------------------------------------- */
/** Land parcel: a tile slab divided into plots, with a survey marker. */
export const parcel: LcIconData = {
  b: [t(12, 9.5, 9.5), 'M2.5 9.5V14l9.5 4.75L21.5 14V9.5', 'M12 14.25v4.5'],
  a: ['M7.25 7.125l9.5 4.75']
};
/** Land bank: a parcel plane (four plots) on stacked reserve layers. */
export const landBank: LcIconData = {
  b: [t(12, 7.5, 9), 'M7.5 5.25l9 4.5', 'M16.5 5.25l-9 4.5', 'M3 12l9 4.5 9-4.5'],
  a: ['M3 16.5l9 4.5 9-4.5']
};
export const investment: LcIconData = {
  b: ['M7.5 14.5 3 16.75l9 4.5 9-4.5-4.5-2.25'],
  a: ['M5 11.5l4.5-4 3 2.5L19 3.5', 'M15 3.5h4v4'],
};

/* 3 · Legal ------------------------------------------------------------------------------------------ */
export const legalDoc: LcIconData = {
  b: [DOC_OPEN, 'M8.5 8.5h5M8.5 12h2.5'],
  a: [c(16.5, 15, 3.25), 'M14.75 17.8 14 21.5l2.5-1.2 2.5 1.2-.75-3.7'],
};
export const salesGate: LcIconData = {
  b: ['M3.5 20.5h17', 'M5.5 20.5V9.6L12 5.5l6.5 4.1v10.9'],
  a: ['M9.5 20.5V15a2.5 2.5 0 0 1 5 0v5.5']
};
/** Legal risk: the shield with a warning mark. */
export const legalRisk: LcIconData = {
  b: [SHIELD],
  a: ['M12 7.75v5', d(12, 16)],
};
/** Catalogue tree: a tile root with two branches. */
export const tree: LcIconData = {
  b: ['M6 7.25v9.25a2 2 0 0 0 2 2h2.5', 'M6 12h4.5', 'M13 5.5h8M14.5 12h6.5M14.5 18.5h6.5'],
  f: [t(6, 5, 2.6)],
};

/* 4 · Projects & products ---------------------------------------------------------------------------- */
/** Project: an isometric tower standing on its parcel. */
export const project: LcIconData = {
  b: [t(12, 5, 5), 'M7 5v10l5 2.5 5-2.5V5', 'M12 7.5v10'],
  a: ['M7 13.25 3 15.5 12 20l9-4.5-4-2.25']
};
/** Inventory grid ("bảng hàng"): units in a grid, one taken. */
export const inventory: LcIconData = {
  b: [r(3.5, 3.5, 17, 17, 2.5), 'M9.17 3.5v17M14.83 3.5v17M3.5 9.17h17M3.5 14.83h17'],
  f: [c(17.67, 6.33, 0.6)]
};
/** Product list: rows with tile bullets. */
export const units: LcIconData = {
  b: ['M10 6h10.5M10 12h10.5M10 18h7'],
  f: [t(5.25, 6, 2), t(5.25, 12, 2), t(5.25, 18, 2)],
};
/** Product types: four tiles of different kinds. */
export const unitTypes: LcIconData = {
  b: [r(3.5, 3.5, 7, 7, 1.75), c(17, 7, 3.5), r(13.5, 13.5, 7, 7, 1.75)],
  a: ['M7 13.5 10.5 17 7 20.5 3.5 17Z'],
};
export const priceTag: LcIconData = {
  b: ['M3.5 11.8V5a1.5 1.5 0 0 1 1.5-1.5h6.8a1.5 1.5 0 0 1 1.06.44l7.7 7.7a1.5 1.5 0 0 1 0 2.12l-6.8 6.8a1.5 1.5 0 0 1-2.12 0l-7.7-7.7a1.5 1.5 0 0 1-.44-1.06Z'],
  a: [c(8.25, 8.25, 1.5), 'M11 15.5l4-4'],
};
export const policy: LcIconData = {
  b: [DOC, DOC_FOLD],
  a: ['M9 17l6-6', d(9.25, 11.25), d(14.75, 16.75)],
};
export const promotion: LcIconData = {
  b: [r(3.5, 8, 17, 4.5, 1.5), 'M5 12.5v6.5a1.5 1.5 0 0 0 1.5 1.5h11a1.5 1.5 0 0 0 1.5-1.5v-6.5', 'M12 8v12.5'],
  a: ['M12 8c-1.2-3.4-5.5-4.3-5.5-1.8C6.5 7.5 9 8 12 8Zm0 0c1.2-3.4 5.5-4.3 5.5-1.8 0 1.3-2.5 1.8-5.5 1.8Z'],
};
export const paymentPlan: LcIconData = {
  b: [r(3.5, 5, 17, 15.5, 2.5), 'M3.5 10h17', 'M8 3v4M16 3v4', d(8, 13.75), d(12, 13.75), d(16, 13.75), d(8, 17)],
  a: [d(12, 17)]
};

/* 5 · Customers & deals ------------------------------------------------------------------------------ */
export const user: LcIconData = { b: [PERSON_HEAD, PERSON_BODY] };
export const lead: LcIconData = {
  b: [c(10, 8, 3.5), 'M3 20.5a7 7 0 0 1 11.2-5.6'],
  a: ['M18.5 14v6.5M15.25 17.25h6.5'],
};
export const customers: LcIconData = {
  b: [c(9, 8, 3.5), 'M2.5 20.5a6.5 6.5 0 0 1 13 0'],
  a: ['M15 4.8a3.5 3.5 0 0 1 0 6.4', 'M17.5 14.4a6.5 6.5 0 0 1 4 6.1'],
};
export const duplicate: LcIconData = {
  b: [r(8.5, 8.5, 12, 12, 2.5)],
  a: ['M15.5 5.5V5A1.5 1.5 0 0 0 14 3.5H5A1.5 1.5 0 0 0 3.5 5v9A1.5 1.5 0 0 0 5 15.5h.5'],
};
/** Hold / booking: an hourglass. */
export const hold: LcIconData = {
  b: ['M6 3.5h12M6 20.5h12', 'M7.5 3.5v2.2c0 2.3 1.9 4 4.5 6.3 2.6-2.3 4.5-4 4.5-6.3V3.5', 'M7.5 20.5v-2.2c0-2.3 1.9-4 4.5-6.3 2.6 2.3 4.5 4 4.5 6.3v2.2'],
  f: ['M9.5 18.6c0-1 1-2 2.5-3.1 1.5 1.1 2.5 2.1 2.5 3.1Z'],
};
/** Transaction: two-way exchange around the core. */
export const transaction: LcIconData = {
  b: ['M4 8.5h13.5', 'M14.5 5l3.5 3.5-3.5 3.5'],
  a: ['M20 15.5H6.5', 'M9.5 12 6 15.5 9.5 19'],
};
/** Sales funnel: the tile opening narrowing to a spout, the core dropping in. */
export const funnel: LcIconData = {
  b: [t(12, 6, 8), 'M4 6l6.5 8v6.5l3-1.5V14L20 6'],
  f: [t(12, 6, 2.5)],
};
/** Agency / distribution partner: a storefront. */
export const agency: LcIconData = {
  b: ['M5 11v8a1.5 1.5 0 0 0 1.5 1.5h11A1.5 1.5 0 0 0 19 19v-8', 'M3.5 9.5 5 4.5a1.5 1.5 0 0 1 1.44-1h11.12a1.5 1.5 0 0 1 1.44 1l1.5 5', 'M3.5 9.5a2.83 2.83 0 0 0 5.67 0 2.83 2.83 0 0 0 5.66 0 2.83 2.83 0 0 0 5.67 0'],
  a: ['M10 20.5v-4a2 2 0 0 1 4 0v4'],
};
export const campaign: LcIconData = {
  b: ['M3.5 10.25v3.5A1.25 1.25 0 0 0 4.75 15H7l7 4.5v-15L7 9H4.75A1.25 1.25 0 0 0 3.5 10.25Z', 'M7 15v4.25a1.25 1.25 0 0 0 1.25 1.25h.5A1.25 1.25 0 0 0 10 19.25v-2.3'],
  a: ['M17.5 9.5a3.5 3.5 0 0 1 0 5', 'M19.75 7a7 7 0 0 1 0 10']
};
export const commission: LcIconData = {
  b: [c(10, 10, 6.5), 'M16.3 8.4a6.5 6.5 0 1 1-7.9 7.9'],
  a: ['M7.75 12.25l4.5-4.5', d(8, 8), d(12, 12)],
};

/* 6 · Contracts & receivables ------------------------------------------------------------------------ */
export const contract: LcIconData = {
  b: [DOC, DOC_FOLD, 'M8.5 9.5h3M8.5 13h7'],
  a: ['M8.5 17.5c.9-1.4 1.9-1.4 2.5 0 .6 1.3 1.6 1.3 2.5 0 .5-.8 1.2-.8 2 0'],
};
export const contractTemplate: LcIconData = {
  b: [DOC, DOC_FOLD, 'M8.5 17h7'],
  a: [r(8.5, 10, 7, 4, 1)],
};
/** Receipt ("phiếu thu") with a torn edge. */
export const receipt: LcIconData = {
  b: ['M5.5 3.5h13v17l-2.17-1.3-2.16 1.3L12 19.2l-2.17 1.3-2.16-1.3-2.17 1.3Z', 'M9 8h6M9 11.5h6'],
  a: ['M9 15h3.5'],
};
/** Receivables: money flowing into the tray. */
export const receivable: LcIconData = {
  b: ['M3.5 13.5v4.5a2.5 2.5 0 0 0 2.5 2.5h12a2.5 2.5 0 0 0 2.5-2.5v-4.5', 'M3.5 13.5H8l1.25 2h5.5l1.25-2h4.5'],
  a: ['M12 3.5v8', 'M8.75 8.5 12 11.75l3.25-3.25'],
};
/** Payment requests / payables out: money leaving the tray. */
export const payout: LcIconData = {
  b: ['M3.5 13.5v4.5a2.5 2.5 0 0 0 2.5 2.5h12a2.5 2.5 0 0 0 2.5-2.5v-4.5', 'M3.5 13.5H8l1.25 2h5.5l1.25-2h4.5'],
  a: ['M12 11.75v-8', 'M8.75 6.75 12 3.5l3.25 3.25'],
};
export const reminder: LcIconData = {
  b: ['M4 6a2.5 2.5 0 0 1 2.5-2.5h11A2.5 2.5 0 0 1 20 6v8a2.5 2.5 0 0 1-2.5 2.5H10l-4.5 4v-4A1.5 1.5 0 0 1 4 15Z'],
  a: ['M12 7v3.25', d(12, 13.25)]
};
export const penalty: LcIconData = {
  b: ['M12.73 3.55 19.45 10.27 16.27 13.45 9.55 6.73Z', 'M12.9 10.1 4.5 18.5'],
  a: ['M3.5 20.5h9'],
};
export const signAuthority: LcIconData = {
  b: ['M12 3 17.5 9.5 15 16.5H9L6.5 9.5Z', 'M12 3v5.25'],
  f: [c(12, 10.75, 1.25)],
  a: ['M8.5 20.5h7']
};
export const invoice: LcIconData = {
  b: [DOC, DOC_FOLD, 'M8.5 9.5h3M8.5 13h7'],
  a: ['M8.5 17h7'],
};
export const payable: LcIconData = {
  b: ['M12 21H7a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h7l5 5v4', 'M8.5 9.5h3M8.5 13h4'],
  a: ['M15 17.5h6', 'M18.5 15l2.5 2.5-2.5 2.5'],
};

/* 7 · Handover & customer service -------------------------------------------------------------------- */
export const key: LcIconData = {
  b: [c(8, 16, 4.5), 'M11.2 12.8 20 4', 'M16.5 7.5 19 10M14 10l1.75 1.75'],
  f: [c(8, 16, 1)],
};
/** Handover: the home and its key. */
export const handover: LcIconData = {
  b: ['M3 10.5 11 4l8 6.5', 'M5 9v10a1.5 1.5 0 0 0 1.5 1.5H11'],
  a: [c(17, 14.5, 2.5), 'M17 17v3.5M17 19h1.75'],
};
export const checklist: LcIconData = {
  b: ['M9 4.5H7A2 2 0 0 0 5 6.5v12.5a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V6.5a2 2 0 0 0-2-2h-2', r(9, 3, 6, 3, 1), 'M14 11.5h1.5M14 16.5h1.5'],
  a: ['M8.5 11.5l1.25 1.25L12 10.5', 'M8.5 16.5l1.25 1.25L12 15.5'],
};
export const support: LcIconData = {
  b: ['M4.5 13.5V12a7.5 7.5 0 0 1 15 0v1.5', r(3.5, 13, 3.5, 6, 1.5), r(17, 13, 3.5, 6, 1.5)],
  a: ['M18.75 19v.25a2.25 2.25 0 0 1-2.25 2.25H13.5'],
};
export const chat: LcIconData = {
  b: ['M4 6a2.5 2.5 0 0 1 2.5-2.5h11A2.5 2.5 0 0 1 20 6v8a2.5 2.5 0 0 1-2.5 2.5H10l-4.5 4v-4A1.5 1.5 0 0 1 4 15Z'],
  a: [d(8.5, 10), d(12, 10), d(15.5, 10)]
};

/* 8 · Documents & reports ---------------------------------------------------------------------------- */
export const folder: LcIconData = {
  b: ['M3.5 7A2 2 0 0 1 5.5 5h4.2l2 2.5h6.8a2 2 0 0 1 2 2V18.5a2 2 0 0 1-2 2h-13a2 2 0 0 1-2-2Z'],
  f: [t(12, 14, 2.75)],
};
export const report: LcIconData = {
  b: ['M3.5 3.5v15a2 2 0 0 0 2 2h15', 'M8.5 16.5v-4M12.5 16.5v-9'],
  a: ['M16.5 16.5v-6'],
};
export const dashboard: LcIconData = {
  b: [r(3.5, 3.5, 7, 9, 2), r(13.5, 11.5, 7, 9, 2), r(3.5, 15.5, 7, 5, 2)],
  a: [r(13.5, 3.5, 7, 5, 2)],
};
export const target: LcIconData = {
  b: ['M20.4 10.8A8.5 8.5 0 1 1 13.2 3.6', 'M15.9 11.1a4 4 0 1 1-3-3'],
  a: ['M12 12l5.5-5.5', 'M17.5 3.5v3h3'],
};
export const file: LcIconData = {
  b: [DOC, DOC_FOLD],
  a: ['M8.5 12.5h7M8.5 16h4.5'],
};

/* 9 · AI --------------------------------------------------------------------------------------------- */
/** AI: the core sparkle with a satellite spark. */
export const ai: LcIconData = {
  b: [STAR(10.5, 13, 8)],
  a: [STAR(18.5, 5.5, 3)],
};
/** AI assistant: a conversation with a spark. */
export const assistant: LcIconData = {
  b: ['M20 11.5V14a2.5 2.5 0 0 1-2.5 2.5H10l-4.5 4v-4A1.5 1.5 0 0 1 4 15V6a2.5 2.5 0 0 1 2.5-2.5H12'],
  a: [STAR(17.5, 5.5, 3.5)],
};
/** AI administration: a chip with the core sparkle. */
export const aiChip: LcIconData = {
  b: [r(5, 5, 14, 14, 3), 'M9.5 2.5V5M14.5 2.5V5M9.5 19v2.5M14.5 19v2.5M2.5 9.5H5M2.5 14.5H5M19 9.5h2.5M19 14.5h2.5'],
  a: [STAR(12, 12, 3.5)],
};

/* 10 · Construction & procurement -------------------------------------------------------------------- */
export const construction: LcIconData = {
  b: ['M8 20.5V3.5', 'M3.5 6.5h17', 'M8 3.5 14 6.5', 'M5 20.5h6', 'M17 6.5v4'],
  a: [r(15, 10.5, 4, 3.5, 0.75)],
};
/** Milestone: a flag planted in the parcel. */
export const milestone: LcIconData = {
  b: ['M8.5 14.75 3 17.5 12 22l9-4.5-5.5-2.75', 'M12 17.5V3'],
  a: ['M12 3.5h6.5l-1.75 2.75L18.5 9H12'],
};
/** Contractor contract: the contract sheet with the site hard hat. */
export const contractorContract: LcIconData = {
  b: [DOC_OPEN, 'M8.5 8.5h5M8.5 12h3'],
  a: ['M12.5 20.5h9', 'M13.75 20.5V19a3.25 3.25 0 0 1 6.5 0v1.5', 'M17 15.75v2'],
};
export const purchase: LcIconData = {
  b: ['M2.5 3.5h2.3l2.3 11.5h10.6l2.3-8.5H6.2', c(9, 19, 1.5), c(16.5, 19, 1.5)],
  a: ['M13 8.25v4.5M10.75 10.5h4.5'],
};
export const supplier: LcIconData = {
  b: ['M14 16.5V7a1.5 1.5 0 0 0-1.5-1.5H4A1.5 1.5 0 0 0 2.5 7v8A1.5 1.5 0 0 0 4 16.5h.75', 'M14 9h3.6a1.5 1.5 0 0 1 1.2.6l2.4 3.2a1.5 1.5 0 0 1 .3.9v1.3a1.5 1.5 0 0 1-1.5 1.5h-.5', 'M8.75 16.5h5.5'],
  a: [c(6.75, 17, 2), c(16.75, 17, 2)],
};

/* 11 · Finance & accounting -------------------------------------------------------------------------- */
export const ledger: LcIconData = {
  b: ['M12 6.5C10 5 7 4.5 3.5 5v13.5c3.5-.5 6.5 0 8.5 1.5 2-1.5 5-2 8.5-1.5V5C17 4.5 14 5 12 6.5Z', 'M12 6.5V20'],
  a: ['M6 9.5h3M15 9.5h3M15 13h3'],
};
export const balance: LcIconData = {
  b: ['M12 5v15.5', 'M8 20.5h8', 'M4.75 7.5c2.5.5 4.25-.5 7.25-2.5 3 2 4.75 3 7.25 2.5'],
  a: ['M4.75 7.5 2.5 13.5M4.75 7.5 7 13.5M2.5 13.5a2.25 2.25 0 0 0 4.5 0', 'M19.25 7.5 17 13.5M19.25 7.5l2.25 6M17 13.5a2.25 2.25 0 0 0 4.5 0'],
  f: [c(12, 4, 0.9)]
};
export const flow: LcIconData = {
  b: [r(3, 3.5, 7, 5, 1.5), r(14, 15.5, 7, 5, 1.5), 'M6.5 8.5V12h2', 'M15.5 12h2v3.5'],
  a: [t(12, 12, 3.5)]
};
export const automation: LcIconData = {
  b: ['M13.5 2.5 5 13.5h6.5l-1 8 8.5-11h-6.5Z'],
  a: ['M20.5 3.5l-1.5 1.5M21.5 7.5h-2'],
};
export const calculator: LcIconData = {
  b: [r(5, 2.5, 14, 19, 2.5), d(9, 12.5), d(12, 12.5), d(15, 12.5), d(9, 16), d(12, 16), d(9, 19), d(12, 19)],
  a: [r(8, 5.5, 8, 3.5, 1), 'M15 16v3'],
};
export const formula: LcIconData = {
  b: ['M14 4c-2.2 0-3.2 1.1-3.6 3.2L8.6 16.8C8.2 18.9 7.2 20 5 20', 'M7.5 10h6'],
  a: ['M15 13l5 6M20 13l-5 6'],
};
export const cash: LcIconData = {
  b: [r(2.5, 6.5, 19, 11, 2), d(6, 12), d(18, 12)],
  a: [c(12, 12, 2.5)],
};
export const refund: LcIconData = {
  b: ['M5 9.5h9.5a5 5 0 0 1 0 10H11'],
  a: ['M9 5.5 5 9.5l4 4'],
};
export const planActual: LcIconData = {
  b: ['M5.5 20.5v-4M10.5 20.5v-6.5M15.5 20.5v-5M20.5 20.5v-8'],
  a: ['M3.5 10.5 8 6.5l4.5 2.5 8-5.5']
};
export const wallet: LcIconData = {
  b: [r(3.5, 6.5, 17, 14, 2.5), 'M6.5 6.5 15.6 3.7a1.5 1.5 0 0 1 1.9 1.05l.5 1.75'],
  a: ['M20.5 11h-3.75a2.5 2.5 0 0 0 0 5h3.75'],
  f: [c(16.75, 13.5, 0.5)]
};
export const budget: LcIconData = {
  b: ['M11 5.5a7.5 7.5 0 1 0 7.5 7.5H11Z'],
  a: ['M14 2.5a7.5 7.5 0 0 1 7.5 7.5H14Z'],
};
/** Asset: an isometric block carrying the core. */
export const asset: LcIconData = {
  b: ['M12 2.5 20.5 7v10L12 21.5 3.5 17V7Z', 'M3.5 7 12 11.5 20.5 7', 'M12 11.5v10'],
  f: [t(12, 7, 2.5)],
};
export const pkg: LcIconData = {
  b: ['M12 2.5 20.5 7v10L12 21.5 3.5 17V7Z', 'M3.5 7 12 11.5 20.5 7', 'M12 11.5v10'],
  a: ['M7.75 4.75 16.25 9.25v3.25'],
};
export const depreciation: LcIconData = {
  b: ['M3 6.5l6 6 4-4 7.5 7.5'],
  a: ['M20.5 10.5v5.5H15'],
};

/* 12 · Administration -------------------------------------------------------------------------------- */
/** Settings gear (8 teeth, generated) around the core. */
export const settings: LcIconData = {
  b: ['M10.4 5.08L10.71 2.84A9.25 9.25 0 0 1 13.29 2.84L13.6 5.08A7.1 7.1 0 0 1 15.76 5.98L17.57 4.61A9.25 9.25 0 0 1 19.39 6.43L18.02 8.24A7.1 7.1 0 0 1 18.92 10.4L21.16 10.71A9.25 9.25 0 0 1 21.16 13.29L18.92 13.6A7.1 7.1 0 0 1 18.02 15.76L19.39 17.57A9.25 9.25 0 0 1 17.57 19.39L15.76 18.02A7.1 7.1 0 0 1 13.6 18.92L13.29 21.16A9.25 9.25 0 0 1 10.71 21.16L10.4 18.92A7.1 7.1 0 0 1 8.24 18.02L6.43 19.39A9.25 9.25 0 0 1 4.61 17.57L5.98 15.76A7.1 7.1 0 0 1 5.08 13.6L2.84 13.29A9.25 9.25 0 0 1 2.84 10.71L5.08 10.4A7.1 7.1 0 0 1 5.98 8.24L4.61 6.43A9.25 9.25 0 0 1 6.43 4.61L8.24 5.98A7.1 7.1 0 0 1 10.4 5.08Z'],
  a: [c(12, 12, 3)],
};
export const sliders: LcIconData = {
  b: ['M3.5 7h7M15.5 7h5', 'M3.5 17h3M11.5 17h9'],
  a: [c(13, 7, 2.5), c(9, 17, 2.5)],
};
export const company: LcIconData = {
  b: ['M5 20.5v-15a2 2 0 0 1 2-2h6a2 2 0 0 1 2 2v15', 'M15 9h2.5a2 2 0 0 1 2 2v9.5', 'M3 20.5h18'],
  a: ['M8.5 8h3M8.5 11.5h3M8.5 15h3'],
};
/** Users: the identity card. */
export const users: LcIconData = {
  b: [r(2.5, 4.5, 19, 15, 2.5), c(8.5, 10.5, 2), 'M5.5 15.75a3 3 0 0 1 6 0'],
  a: ['M14.5 10h4M14.5 13.5h3'],
};
export const role: LcIconData = {
  b: [SHIELD],
  a: [c(12, 9.5, 2), 'M8.5 16a3.5 3.5 0 0 1 7 0'],
};
export const security: LcIconData = {
  b: [SHIELD],
  a: ['M8.75 12l2.25 2.25L15.5 9.75'],
};
export const audit: LcIconData = {
  b: ['M11 21H7a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h7l5 5v2', 'M8.5 8.5h3M8.5 12h2'],
  a: [c(15.5, 15.5, 3.25), 'M17.9 17.9 20.5 20.5'],
};
export const orgChart: LcIconData = {
  b: [r(3, 16, 6, 4.5, 1.25), r(15, 16, 6, 4.5, 1.25), 'M12 8v4', 'M6 16v-2.5a1.5 1.5 0 0 1 1.5-1.5h9a1.5 1.5 0 0 1 1.5 1.5V16'],
  a: [r(9, 3.5, 6, 4.5, 1.25)],
};
export const customField: LcIconData = {
  b: [r(3.5, 4, 17, 6, 2), 'M10.5 14H5.5a2 2 0 0 0-2 2v2a2 2 0 0 0 2 2h5'],
  a: ['M17.5 13.5v7M14 17h7'],
};
export const workflow: LcIconData = {
  b: [c(6, 5.5, 2.25), c(6, 18.5, 2.25), 'M6 7.75v8.5'],
  a: [c(18, 6, 2.25), 'M18 8.25V9a4 4 0 0 1-4 4h-4a4 4 0 0 0-3.3 1.75']
};
/** Business model / modules: switchable tiles of the platform on its base layer, one switched on. */
export const modules: LcIconData = {
  b: [t(12, 4.5, 3.5), t(6, 7.5, 3.5), t(12, 10.5, 3.5), 'M2.5 15l9.5 4.75 9.5-4.75'],
  f: [t(18, 7.5, 3.5)],
};
export const api: LcIconData = {
  b: ['M8 7.5 3.5 12 8 16.5', 'M16 7.5 20.5 12 16 16.5'],
  a: ['M13.5 5.5 10.5 18.5'],
};

/* 13 · Domain additions: products, sales steps, legal, operations ---------------------------------- */
/** A dashed circle (arcs, so the dashes stay round-capped and evenly spaced at any size). */
const dashCircle = (cx: number, cy: number, rad: number, dashes: number) =>
  Array.from({ length: dashes }, (_, i) => {
    const a0 = (i / dashes) * 2 * Math.PI - Math.PI / 2;
    const a1 = a0 + (0.55 / dashes) * 2 * Math.PI;
    return `M${n(cx + rad * Math.cos(a0))} ${n(cy + rad * Math.sin(a0))}A${rad} ${rad} 0 0 1 ${n(cx + rad * Math.cos(a1))} ${n(cy + rad * Math.sin(a1))}`;
  }).join('');
/** Villa: a detached house with its garden tree. */
export const villa: LcIconData = {
  b: ['M2.5 20.5h19', 'M3.5 11.5 9.5 6.5l6 5', 'M5.25 10v10.5M13.75 10v10.5'],
  a: [c(18.75, 11.75, 2.5), 'M18.75 14.25v6.25', 'M8 20.5v-3a1.5 1.5 0 0 1 3 0v3'],
};
/** Townhouses (nhà phố liền kề): three attached houses sharing walls. */
export const townhouse: LcIconData = {
  b: ['M2.5 20.5h19', 'M3 20.5V9.5l3-3.5 3 3.5 3-3.5 3 3.5 3-3.5 3 3.5v11', 'M9 9.5v11M15 9.5v11'],
  a: ['M6 20.5v-2.75M12 20.5v-2.75M18 20.5v-2.75'],
};
/** Shophouse: living floors over a shop with its awning. */
export const shophouse: LcIconData = {
  b: ['M3 21h18', 'M5 21V4.5A1.5 1.5 0 0 1 6.5 3h11A1.5 1.5 0 0 1 19 4.5V21', d(9, 7), d(15, 7), 'M10 21v-3.5h4V21'],
  a: ['M4 11h16l-1.5 3.5h-13Z'],
};
/** Floor plan: rooms, walls and a door swing. */
export const floorPlan: LcIconData = {
  b: [r(3, 3, 18, 18, 2), 'M11 3v5.5', 'M3 12h4.5M11 12h10', 'M11 15.5V21'],
  a: ['M7.5 12a3.5 3.5 0 0 1 3.5 3.5'],
};
/** Locked unit: a padlock whose keyhole is the core tile. */
export const unitLock: LcIconData = {
  b: [r(4.5, 10.5, 15, 10.5, 2.5), 'M8 10.5V7.5a4 4 0 0 1 8 0v3'],
  f: [t(12, 15.75, 2.5)],
};
/** Booking (đặt chỗ): a bookmark ribbon, confirmed. */
export const booking: LcIconData = {
  b: ['M7 3.5h10A1.5 1.5 0 0 1 18.5 5v15.5L12 16.75 5.5 20.5V5A1.5 1.5 0 0 1 7 3.5Z'],
  a: ['M9.25 9.75l1.75 1.75 3.75-3.75'],
};
/** Deposit (đặt cọc): a coin set down on the parcel. */
export const deposit: LcIconData = {
  b: [t(12, 16.5, 9), 'M12 11.25v2'],
  a: [c(12, 6.75, 3.75), 'M12 5.25v3'],
  f: [t(12, 16.5, 2.2)],
};
/** Contract signed: the contract sheet with the signature and a check. */
export const contractSigned: LcIconData = {
  b: [DOC_OPEN, DOC_FOLD, 'M8.5 9.5h3M8.5 13h2'],
  a: [c(16.5, 16.5, 4), 'M14.75 16.5l1.25 1.25 2.25-2.5'],
};
/** Contract being liquidated / terminated: the sheet struck out. */
export const contractEnd: LcIconData = {
  b: [DOC, DOC_FOLD, 'M8.5 9.5h3'],
  a: ['M9.5 13.5l5 5M14.5 13.5l-5 5'],
};
/** Land-use right certificate (sổ đỏ / sổ hồng): a bound certificate with a generic seal and ribbon – no state emblem. */
export const certificate: LcIconData = {
  b: [r(5, 2.75, 14, 18.5, 2), 'M8.5 6.5h7'],
  a: [c(12, 12, 2.75), 'M10.4 14.1 9.75 18.5l2.25-1.1 2.25 1.1-.65-4.4'],
};
/** Lease: the home with the renewal cycle. */
export const lease: LcIconData = {
  b: ['M3.5 11 10 5.5l6.5 5.5', 'M5.5 9.5v9.5a1.5 1.5 0 0 0 1.5 1.5h4'],
  a: ['M21 16.5a4 4 0 1 1-1.2-2.85', 'M21 11.5v2.5h-2.5'],
};
/** Maintenance: the wrench. */
export const maintenance: LcIconData = {
  b: ['M20.5 7.5 17 11l-3.5-.5-.5-3.5 3.5-3.5a5 5 0 0 0-6 6.5L4 16.5a2.1 2.1 0 0 0 3 3l6.5-6.5a5 5 0 0 0 7-5.5Z'],
  a: [d(5.5, 18)],
};
/** Rule engine: a condition tile branching to two outcomes, one taken. */
export const ruleEngine: LcIconData = {
  b: ['M9.75 8.1 5.5 14M14.25 8.1 18.5 14', r(2.5, 14, 6, 6, 1.5), r(15.5, 14, 6, 6, 1.5)],
  a: [t(12, 7, 4.5), 'M17 17l1.25 1.25L20 16.25'],
};

/* Unit status (SALES lens) ----------------------------------------------------------------------------- */
/** Not yet released for sale: the tile only sketched, its core still empty. */
export const statusUnreleased: LcIconData = {
  b: ['M4 6.5V6a2 2 0 0 1 2-2h.5M10.5 4h3M17.5 4h.5a2 2 0 0 1 2 2v.5M20 10.5v3M20 17.5v.5a2 2 0 0 1-2 2h-.5M13.5 20h-3M6.5 20H6a2 2 0 0 1-2-2v-.5M4 13.5v-3'],
  a: [t(12, 12, 3.5)],
};
/** Ready for sale: the tile with the release arrow. */
export const statusReady: LcIconData = { b: [t(12, 16, 9)], a: ['M12 13V3.5', 'M8.75 6.75 12 3.5l3.25 3.25'] };
export const statusAvailable: LcIconData = { b: [c(12, 12, 9)], a: ['M8.25 12.25l2.5 2.5 5-5'] };
export const statusPaused: LcIconData = { b: [c(12, 12, 9)], a: ['M10 9v6M14 9v6'] };
export const statusCancelled: LcIconData = { b: [c(12, 12, 9)], a: ['M5.65 5.65l12.7 12.7'] };
/** A status the catalogue does not know: an open, dashed ring. */
export const statusUnknown: LcIconData = { b: [dashCircle(12, 12, 9, 10)], f: [c(12, 12, 1)] };

/* Shell chrome --------------------------------------------------------------------------------------- */
export const bell: LcIconData = {
  b: ['M6 16.5V11a6 6 0 0 1 12 0v5.5l1.5 1.5h-15Z'],
  a: ['M10 21h4'],
};
export const help: LcIconData = {
  b: [c(12, 12, 9)],
  a: ['M9.5 9.5a2.5 2.5 0 1 1 3.6 2.25c-.65.32-1.1.95-1.1 1.7v.3', d(12, 17)],
};
export const logout: LcIconData = {
  b: ['M10 20.5H6.5a2 2 0 0 1-2-2v-13a2 2 0 0 1 2-2H10'],
  a: ['M15 8l4 4-4 4', 'M19 12H9.5'],
};
export const menu: LcIconData = {
  b: ['M4 6.5h16M4 12h16'],
  a: ['M4 17.5h10'],
};
export const sun: LcIconData = {
  b: [c(12, 12, 4), 'M12 2.5v2M12 19.5v2M2.5 12h2M19.5 12h2M5.3 5.3l1.4 1.4M17.3 17.3l1.4 1.4M5.3 18.7l1.4-1.4M17.3 6.7l1.4-1.4'],
};
export const moon: LcIconData = {
  b: ['M20 14.5A8.5 8.5 0 1 1 9.5 4a7 7 0 0 0 10.5 10.5Z'],
  a: [STAR(17, 5.5, 2)],
};
export const railCollapse: LcIconData = {
  b: [r(3, 4, 18, 16, 2.5), 'M9 4v16'],
  a: ['M15.5 9.5 13 12l2.5 2.5'],
};
export const railExpand: LcIconData = {
  b: [r(3, 4, 18, 16, 2.5), 'M9 4v16'],
  a: ['M13 9.5 15.5 12 13 14.5'],
};
