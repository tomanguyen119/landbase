import { ChevronLeft, ChevronRight } from 'lucide-react';
import { useEffect, useMemo, useRef, useState, type KeyboardEvent, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { ButtonLink, EmptyState, IconButton, SegmentedControl } from '../../../design-system';
import { LcFloorPlan } from '../../../design-system/icons';
import { palette } from '../../../design-system/tokens';
import { cx, focusRing } from '../../../design-system/utils';
import { OTHER_WING, cellStyle, formatPriceShort, type FloorLayout } from '../../../domain-ui/InventoryGrid';
import { resolveStatusMeta, useStatusCatalog } from '../../../domain-ui/propertyStatus';
import { StatusBadge } from '../../../domain-ui/StatusBadge';
import { formatArea, formatNumber } from '../../../platform/format';
import { useTheme } from '../../../platform/theme';
import { countBy, floorWings, orderedStatuses, roomsLabel, type InvUnit } from './model';
import { TowerGraphic } from './TowerGraphic';
import { ViewerControls, useFullscreen, useZoom } from './ViewerControls';

/**
 * "Sơ đồ tầng" (ui 2026-12): one floor at a time. Left: the building drawing and the floor list (each floor with its unit count and how many
 * match the filter); centre: the floor's header (previous / next, counts by status), its units as cards per wing, then a schematic floor plan –
 * wing A above, the corridor with the core (lifts / stairs) in the middle, wing B below – drawn from the wing layout, not to scale.
 */
export function FloorView({ units, floors, floorNo, onFloor, layout, dimension, selectedId, onSelect, isMatch, buildingName, catalogOrder, typeName,
  configureHref }: {
  units: InvUnit[]; floors: string[]; floorNo: string; onFloor: (f: string) => void; layout?: FloorLayout; dimension: string;
  selectedId: number | null; onSelect: (id: number) => void; isMatch?: (u: InvUnit) => boolean; buildingName?: string; catalogOrder: string[];
  typeName?: (code: string) => string; configureHref?: string;
}) {
  const { t } = useTranslation();
  const { data: catalog } = useStatusCatalog();
  const mode = useTheme((s) => s.mode);
  const idx = floors.indexOf(floorNo);
  const onFloorUnits = useMemo(() => units.filter((u) => u.floorNo === floorNo), [units, floorNo]);
  const counts = useMemo(() => countBy(onFloorUnits, (u) => u.status), [onFloorUnits]);
  const wings = useMemo(() => floorWings(units, floorNo, layout), [units, floorNo, layout]);
  const perFloor = useMemo(() => countBy(units, (u) => u.floorNo), [units]);
  const matchPerFloor = useMemo(() => (isMatch ? countBy(units.filter(isMatch), (u) => u.floorNo) : null), [units, isMatch]);
  const listRef = useRef<HTMLUListElement>(null);
  useEffect(() => {
    listRef.current?.querySelector<HTMLElement>('[aria-current="true"]')?.scrollIntoView?.({ block: 'nearest' });
  }, [floorNo]);
  const step = (d: number) => { const f = floors[idx + d]; if (f) onFloor(f); };
  const wingTitle = (w: (typeof wings)[number]) => (w.code === OTHER_WING ? (layout ? t('property.wingOther') : t('property.floorPlan.units')) : w.name);
  const onCardsKey = (e: KeyboardEvent<HTMLDivElement>) => {
    if (e.key === 'PageUp') { e.preventDefault(); step(-1); }
    if (e.key === 'PageDown') { e.preventDefault(); step(1); }
  };

  return (
    <div className="flex min-w-0 flex-1 gap-4">
      {/* building + floors */}
      <nav aria-label={t('property.floorPlan.floors')} className="hidden w-44 shrink-0 flex-col gap-3 rounded-xl border border-line bg-surface p-3 shadow-card md:flex">
        <div className="flex flex-col items-center gap-1 rounded-lg bg-gradient-to-b from-primary-soft/60 to-transparent px-2 pt-2">
          <TowerGraphic floors={floors} current={floorNo} onPick={onFloor} />
          <div className="w-full pb-1 text-center">
            {buildingName && <div className="truncate text-sm font-semibold text-ink">{buildingName}</div>}
            <div className="num text-caption text-ink-muted">{t('property.buildingMeta', { floors: floors.length, units: units.length })}</div>
          </div>
        </div>
        <ul ref={listRef} className="scrollbar-thin -mx-1 flex max-h-[26rem] flex-col gap-1 overflow-auto px-1">
          {floors.map((f) => {
            const on = f === floorNo;
            const m = matchPerFloor?.[f];
            return (
              <li key={f}>
                <button type="button" aria-current={on || undefined} onClick={() => onFloor(f)}
                  className={cx('flex w-full items-center justify-between rounded-md px-2.5 py-1.5 text-sm transition-colors duration-fast', focusRing,
                    on ? 'bg-primary font-semibold text-on-primary shadow-sm' : 'text-ink hover:bg-surface-2')}>
                  <span>{t('property.floor')} {f}</span>
                  <span className={cx('num text-caption', on ? 'text-on-primary/80' : 'text-ink-subtle')}>
                    {matchPerFloor ? `${formatNumber(m ?? 0)}/` : ''}{formatNumber(perFloor[f] ?? 0)}
                  </span>
                </button>
              </li>
            );
          })}
        </ul>
      </nav>

      <section aria-label={`${t('property.floor')} ${floorNo}`} className="flex min-w-0 flex-1 flex-col gap-3 rounded-xl border border-line bg-surface p-4 shadow-card">
        <header className="flex flex-wrap items-center gap-x-4 gap-y-2">
          <div className="flex items-center gap-1">
            <IconButton label={t('property.floorPlan.upper')} icon={<ChevronLeft />} size="sm" variant="secondary" disabled={idx <= 0} onClick={() => step(-1)} />
            <h2 className="num min-w-[6.5rem] text-center font-display text-xl font-semibold tracking-tight text-ink">{t('property.floor')} {floorNo}</h2>
            <IconButton label={t('property.floorPlan.lower')} icon={<ChevronRight />} size="sm" variant="secondary" disabled={idx < 0 || idx >= floors.length - 1} onClick={() => step(1)} />
          </div>
          <span className="num text-sm text-ink-muted">{t('property.floorPlan.total', { count: onFloorUnits.length })}</span>
          <ul className="flex flex-wrap items-center gap-x-3 gap-y-1">
            {orderedStatuses(catalogOrder, counts).map((s) => (
              <li key={s} className="flex items-center gap-1.5 text-caption text-ink-muted">
                <span aria-hidden className="h-2.5 w-2.5 rounded-sm" style={{ backgroundColor: palette[resolveStatusMeta(catalog, dimension, s).token][mode].border }} />
                {resolveStatusMeta(catalog, dimension, s).label}: <span className="num font-semibold text-ink">{formatNumber(counts[s] ?? 0)}</span>
              </li>
            ))}
          </ul>
        </header>

        <div onKeyDown={onCardsKey} className="flex flex-col gap-3">
          {wings.map((w) => (
            <div key={w.code} className="flex flex-col gap-2">
              <h3 className="flex flex-wrap items-baseline gap-x-2 rounded-md bg-surface-2 px-3 py-1.5 text-sm">
                <span className="font-semibold text-ink">{wingTitle(w)}</span>
                {w.code !== OTHER_WING && <span className="num text-ink-muted">({w.fromUnit} – {w.toUnit})</span>}
                {w.note && <span className="text-caption text-ink-subtle">· {w.note}</span>}
              </h3>
              <ul className="grid grid-cols-[repeat(auto-fill,minmax(5.6rem,1fr))] gap-2">
                {w.units.map((u) => {
                  const meta = resolveStatusMeta(catalog, dimension, u.status);
                  const dim = isMatch ? !isMatch(u) : false;
                  const sel = u.propertyId === selectedId;
                  return (
                    <li key={u.propertyId}>
                      <button type="button" aria-pressed={sel} onClick={() => onSelect(u.propertyId)} data-dim={dim || undefined}
                        aria-label={`${u.propertyCode} – ${meta.label}${u.netAreaM2 != null ? `, ${formatArea(u.netAreaM2)}` : ''}${roomsLabel(u) ? `, ${roomsLabel(u)}` : ''}${u.priceExVat != null ? `, ${t('property.cellPrice', { price: formatPriceShort(u.priceExVat) })}` : ''}`}
                        style={cellStyle(meta, mode)}
                        className={cx('flex w-full flex-col items-center gap-0.5 rounded-lg border border-l-[3px] px-2 py-2 text-center transition-[transform,box-shadow,opacity] duration-fast hover:-translate-y-px hover:shadow-card', focusRing,
                          sel && 'ring-2 ring-primary ring-offset-2 ring-offset-surface', dim && 'opacity-35 saturate-50')}>
                        <span className="num whitespace-nowrap text-[13px] font-bold">{u.propertyCode}</span>
                        <span className="num text-[11px] opacity-80">{u.netAreaM2 != null ? formatArea(u.netAreaM2) : '—'}</span>
                        {roomsLabel(u) && <span className="num text-[11px] opacity-80">{roomsLabel(u)}</span>}
                        {u.priceExVat != null && <span className="num text-sm font-semibold">{formatPriceShort(u.priceExVat)}</span>}
                        <StatusBadge dimension={dimension} code={u.status} compact className="mt-0.5" />
                      </button>
                    </li>
                  );
                })}
              </ul>
            </div>
          ))}
        </div>

        <FloorPlanTabs floorNo={floorNo} units={onFloorUnits} typeName={typeName} catalogOrder={catalogOrder} dimension={dimension}
          configureHref={configureHref}>
          <FloorPlan wings={wings.filter((w) => w.code !== OTHER_WING)} corridor={layout?.corridorLabel} dimension={dimension} selectedId={selectedId}
            onSelect={onSelect} isMatch={isMatch} floorNo={floorNo} />
        </FloorPlanTabs>
      </section>
    </div>
  );
}

type PlanTab = 'plan' | 'positions' | 'info';

/**
 * Under the unit cards (Master Prompt §4.3): "Mặt bằng tầng" is the architectural drawing – none is stored yet (no API to upload a drawing or
 * pin units on it), so it shows an empty state and never a made-up drawing; "Sơ đồ vị trí căn" is the schematic from the wing layout (zoom,
 * fullscreen); "Thông tin tầng" counts the floor's units by status and type.
 */
function FloorPlanTabs({ floorNo, units, typeName, catalogOrder, dimension, configureHref, children }: {
  floorNo: string; units: InvUnit[]; typeName?: (code: string) => string; catalogOrder: string[]; dimension: string; configureHref?: string;
  children: ReactNode;
}) {
  const { t } = useTranslation();
  const [tab, setTab] = useState<PlanTab>('positions');
  const box = useRef<HTMLDivElement>(null);
  const { zoom, zoomIn, zoomOut, fit } = useZoom();
  const { fullscreen, toggle } = useFullscreen(box);
  const statusCounts = countBy(units, (u) => u.status);
  const byStatus = orderedStatuses(catalogOrder, statusCounts);
  const byType = Object.entries(countBy(units, (u) => (typeName ? typeName(u.propertyTypeCode ?? '') : u.propertyTypeCode ?? '') + (roomsLabel(u) ? ` · ${roomsLabel(u)}` : '')))
    .sort((a, b) => b[1] - a[1]);
  const net = units.reduce((s, u) => s + (u.netAreaM2 ?? 0), 0);
  return (
    <div ref={box} className="mt-1 flex flex-col gap-2 rounded-lg border border-line bg-surface p-3">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <SegmentedControl size="sm" label={t('property.floorPlan.tabs')} value={tab} onChange={(v) => setTab(v as PlanTab)} options={[
          { value: 'plan', label: t('property.floorPlan.tabPlan') },
          { value: 'positions', label: t('property.floorPlan.tabPositions') },
          { value: 'info', label: t('property.floorPlan.tabInfo') },
        ]} />
        {tab === 'positions' && <ViewerControls zoom={zoom} zoomIn={zoomIn} zoomOut={zoomOut} fit={fit} fullscreen={fullscreen} onFullscreen={toggle} />}
      </div>
      {tab === 'plan' && (
        <EmptyState size="sm" icon={<LcFloorPlan />} title={t('property.floorPlan.noDrawing', { floor: floorNo })}
          description={t('property.floorPlan.noDrawingHint')}
          action={configureHref ? <ButtonLink to={configureHref}>{t('property.board.configureWings')}</ButtonLink> : undefined} />
      )}
      {tab === 'positions' && (
        <div className="overflow-auto">
          <div style={{ width: `${zoom}%`, minWidth: zoom > 100 ? `${zoom}%` : undefined }}>{children}</div>
        </div>
      )}
      {tab === 'info' && (
        <div className="grid gap-3 text-sm sm:grid-cols-3">
          <dl className="flex flex-col gap-1 rounded-md bg-surface-2/60 p-3">
            <dt className="text-caption text-ink-muted">{t('property.floorPlan.total_other', { count: units.length })}</dt>
            <dd className="num font-semibold text-ink">{t('property.floorPlan.netTotal', { area: formatArea(net) })}</dd>
          </dl>
          <ul className="flex flex-col gap-1 rounded-md bg-surface-2/60 p-3">
            {byStatus.map((code) => (
              <li key={code} className="flex items-center justify-between gap-2"><StatusBadge dimension={dimension} code={code} compact /><span className="num">{statusCounts[code]}</span></li>
            ))}
          </ul>
          <ul className="flex flex-col gap-1 rounded-md bg-surface-2/60 p-3">
            {byType.map(([k, n]) => <li key={k} className="flex justify-between gap-2"><span className="truncate">{k}</span><span className="num">{n}</span></li>)}
          </ul>
        </div>
      )}
    </div>
  );
}

/**
 * Schematic floor plan: wing rows as rooms (equal widths), the corridor between the first two wings with the core in the middle. Only drawn for a
 * building with a wing layout; labelled as an illustration (no geometry is stored for units).
 */
function FloorPlan({ wings, corridor, dimension, selectedId, onSelect, isMatch, floorNo }: {
  wings: { code: string; name: string; units: InvUnit[] }[]; corridor?: string; dimension: string; selectedId: number | null;
  onSelect: (id: number) => void; isMatch?: (u: InvUnit) => boolean; floorNo: string;
}) {
  const { t } = useTranslation();
  const { data: catalog } = useStatusCatalog();
  const mode = useTheme((s) => s.mode);
  if (wings.length === 0 || wings.every((w) => w.units.length === 0)) return null;
  const cols = Math.max(...wings.map((w) => w.units.length), 1);
  const W = 1000, room = 70, gap = 34, pad = 8;
  const cw = (W - pad * 2) / cols;
  const H = pad * 2 + wings.length * room + (wings.length - 1) * gap;
  return (
    <figure className="rounded-lg bg-surface-2/40 p-2">
      <figcaption className="mb-2 flex flex-wrap items-baseline justify-between gap-2 text-sm">
        <span className="font-semibold text-ink">{t('property.floorPlan.positionsTitle', { floor: floorNo })}</span>
        <span className="text-caption text-ink-subtle">{t('property.floorPlan.schematic')}</span>
      </figcaption>
      <svg viewBox={`0 0 ${W} ${H}`} className="h-auto w-full" role="group" aria-label={t('property.floorPlan.title', { floor: floorNo })}>
        <rect x={1} y={1} width={W - 2} height={H - 2} rx={6} className="fill-surface stroke-ink-muted/60" strokeWidth={2} />
        {wings.slice(0, -1).map((_, i) => {
          const y = pad + (i + 1) * room + i * gap;
          const coreW = Math.min(160, W * 0.16);
          return (
            <g key={`c${i}`} aria-hidden>
              <rect x={pad} y={y} width={W - pad * 2} height={gap} className="fill-surface-2" />
              <text x={pad + 10} y={y + gap / 2 + 4} className="fill-ink-subtle text-[11px] uppercase tracking-[0.2em]">{corridor}</text>
              <rect x={W / 2 - coreW / 2} y={y + 3} width={coreW} height={gap - 6} rx={3} className="fill-surface stroke-ink-muted/70" strokeWidth={1.5} />
              {[0, 1, 2].map((k) => <rect key={k} x={W / 2 - coreW / 2 + 6 + k * ((coreW - 12) / 3)} y={y + 7} width={(coreW - 12) / 3 - 4} height={gap - 14} rx={1.5} className="fill-line/70" />)}
              <text x={W / 2} y={y + gap / 2 + 4} textAnchor="middle" className="fill-ink-muted text-[10px] font-semibold">{t('property.floorPlan.core')}</text>
            </g>
          );
        })}
        {wings.map((w, wi) => {
          const y = pad + wi * (room + gap);
          return w.units.map((u, k) => {
            const meta = resolveStatusMeta(catalog, dimension, u.status);
            const s = palette[meta.token][mode];
            const sel = u.propertyId === selectedId;
            const dim = isMatch ? !isMatch(u) : false;
            const x = pad + k * cw;
            const pick = () => onSelect(u.propertyId);
            return (
              <g key={u.propertyId} role="button" tabIndex={0} aria-label={`${u.propertyCode} – ${meta.label}`} aria-pressed={sel}
                onClick={pick} onKeyDown={(e) => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); pick(); } }}
                className="cursor-pointer outline-none [&:focus-visible>rect]:stroke-focus [&:focus-visible>rect]:[stroke-width:3]" opacity={dim ? 0.35 : 1}>
                <rect x={x + 1} y={y + 1} width={cw - 2} height={room - 2} rx={2} fill={s.bg} stroke={sel ? 'rgb(var(--primary))' : s.border} strokeWidth={sel ? 3 : 1.2} />
                <text x={x + cw / 2} y={y + room / 2 + 4} textAnchor="middle" fill={s.fg} className="num text-[12px] font-semibold">{u.unitNo ?? u.propertyCode}</text>
              </g>
            );
          });
        })}
      </svg>
    </figure>
  );
}
