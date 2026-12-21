import { FileSpreadsheet, Hourglass, Printer } from 'lucide-react';
import { useMemo, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import type { TFunction } from 'i18next';
import { Button } from '../../../design-system/Button';
import { EmptyState } from '../../../design-system/Feedback';
import { SegmentedControl } from '../../../design-system/SegmentedControl';
import { niceTicks } from '../../../design-system/charts/format';
import { neutralVar } from '../../../design-system/charts/palette';
import { contrast, palette } from '../../../design-system/tokens';
import { cx, focusRing } from '../../../design-system/utils';
import { OTHER_WING, formatPriceShort } from '../../../domain-ui/InventoryGrid';
import { formatNumber } from '../../../platform/format';
import { useTheme } from '../../../platform/theme';
import { countBy, downloadText, floorOrder, roomsLabel, statusMatrix, toCsv, type InvUnit } from './model';
import { GROUP_TOKEN, STATUS_GROUPS, salesGroup, type StatusGroup } from './statusGroups';

/**
 * "Biểu đồ" view of the Bảng hàng (ui 2026-12, Master Prompt): a sales dashboard of the units the page already filtered – status groups,
 * sales ratio per wing, sales progress, product mix, groups per floor, top unit types and price before VAT per wing. Every figure is computed from
 * the loaded units grouped by their SALES status (statusGroups.ts, a presentation mapping): no new API and no fabricated data – the time series
 * card says plainly that the API is missing. Colour is never the only carrier: every mark has a label, a legend entry or an aria text.
 */
type GroupInfo = { code: StatusGroup; label: string; color: string; ink: string };
type Part = { key: string; label: string; count: number; color: string };
type Row = { key: string; total: number; counts: Record<string, number> };
type Period = 'all' | 'day' | 'week' | 'month' | 'quarter' | 'year';
const PERIODS: Period[] = ['all', 'day', 'week', 'month', 'quarter', 'year'];

const pct = (n: number, total: number) => (total > 0 ? (n / total) * 100 : 0);
const fmtPct = (v: number) => `${v.toLocaleString('vi-VN', { maximumFractionDigits: 1 })} %`;
/** Text on a status fill: white or near-black, whichever reads better on that colour. */
const inkOn = (fill: string) => (contrast(fill, '#FFFFFF') >= contrast(fill, '#0F172A') ? '#FFFFFF' : '#0F172A');

/**
 * SALES status of a unit: the full status set when the grid carries it (`statuses.sales`), otherwise the lens status when the lens is SALES.
 * Under another lens without the full set the unit falls into "Khác" (never guessed).
 */
function salesCode(u: InvUnit, dimension: string): string | null {
  const all = (u as InvUnit & { statuses?: { sales?: string | null } }).statuses;
  if (all && typeof all.sales === 'string') return all.sales;
  return dimension === 'SALES' ? u.status : null;
}

/** Product key of a unit: room configuration, else the product type code, else "" (unknown). */
const productOf = (u: InvUnit) => roomsLabel(u) || (u.propertyTypeCode ?? '');

export function ChartsView({ units, dimension, wings, pricesVisible, fileName, onPickFloor, onPickGroup }: {
  units: InvUnit[];
  dimension: string;
  wings: { code: string; name: string }[];
  pricesVisible: boolean;
  /** Name of the exported CSV ("….csv"). */
  fileName?: string;
  /** A column of the floor chart was chosen (floor number). */
  onPickFloor?: (floorNo: string) => void;
  /** A group of the status donut was chosen (the page shows the list filtered by it). */
  onPickGroup?: (g: StatusGroup) => void;
}) {
  const { t } = useTranslation();
  const mode = useTheme((s) => s.mode);
  const [period, setPeriod] = useState<Period>('all');

  const groups: GroupInfo[] = useMemo(() => STATUS_GROUPS.map((g) => {
    const color = palette[GROUP_TOKEN[g]][mode].border;
    return { code: g, label: t(`property.groups.${g}`), color, ink: inkOn(color) };
  }), [mode, t]);
  // the units with their group as `status`, so the status matrices of model.ts count groups
  const grouped = useMemo(() => units.map((u) => ({ ...u, status: salesGroup(salesCode(u, dimension)) as string })), [units, dimension]);
  const counts = useMemo(() => countBy(grouped, (u) => u.status), [grouped]);
  const total = units.length;

  const wingLabel = (code: string) => {
    if (code === OTHER_WING) return t('property.charts.otherWing');
    if (code === '') return t('property.charts.allUnits');
    const w = wings.find((x) => x.code === code);
    return w?.name || t('property.charts.wing', { code });
  };
  const wingRows: Row[] = useMemo(() => {
    if (wings.length === 0) return statusMatrix(grouped, () => '', ['']);
    // the "other" bucket only when it has units; empty layout wings are kept (0 căn) so the list matches the board
    return statusMatrix(grouped, (u) => u.wing, wings.map((w) => w.code)).filter((r) => r.key !== OTHER_WING || r.total > 0);
  }, [grouped, wings]);
  const floorRows: Row[] = useMemo(() => statusMatrix(grouped, (u) => u.floorNo, [...floorOrder(units)].reverse()), [grouped, units]);
  const productRows: Row[] = useMemo(() => statusMatrix(grouped, productOf)
    .sort((a, b) => (a.key === '' ? 1 : b.key === '' ? -1 : a.key.localeCompare(b.key, 'vi', { numeric: true }))), [grouped]);
  const productLabel = (k: string) => k || t('property.charts.roomsUnknown');

  const exportCsv = () => {
    const header = [t('property.charts.csvTable'), t('property.charts.csvItem'), t('property.charts.csvTotal'), ...groups.map((g) => g.label), t('property.charts.csvSignedRate')];
    const line = (table: string, item: string, r: { total: number; counts: Record<string, number> }) =>
      [table, item, r.total, ...groups.map((g) => r.counts[g.code] ?? 0), Number(pct(r.counts.SIGNED ?? 0, r.total).toFixed(1))];
    const rows = [
      line(t('property.charts.csvSummary'), t('property.charts.allUnits'), { total, counts }),
      ...wingRows.map((r) => line(t('property.charts.csvByWing'), wingLabel(r.key), r)),
      ...floorRows.map((r) => line(t('property.charts.csvByFloor'), r.key ? t('property.charts.floor', { floor: r.key }) : t('property.charts.noFloor'), r)),
      ...productRows.map((r) => line(t('property.charts.csvByProduct'), productLabel(r.key), r)),
    ];
    downloadText(fileName ?? 'bieu-do-bang-hang.csv', toCsv(header, rows));
  };

  if (units.length === 0)
    return (
      <div className="rounded-xl border border-dashed border-line-strong bg-surface/60 px-4 py-10 text-center text-sm text-ink-muted">
        {t('property.charts.empty')}
      </div>
    );

  return (
    <section aria-label={t('property.charts.region')} className="lb-chart flex flex-col gap-4">
      <div role="toolbar" aria-label={t('property.charts.toolbar')} className="flex flex-wrap items-center gap-2 print:hidden">
        <SegmentedControl<Period> label={t('property.charts.period')} size="sm" value={period} onChange={setPeriod}
          options={PERIODS.map((p) => {
            const label = t(`property.charts.periods.${p}`);
            return p === 'all'
              ? { value: p, label }
              : { value: p, disabled: true, ariaLabel: t('property.charts.periodDisabled', { label }),
                  label: <span title={t('property.charts.needsTimeSeries')}>{label}</span> };
          })} />
        <div className="ml-auto flex items-center gap-2">
          <Button size="sm" icon={<FileSpreadsheet className="h-3.5 w-3.5" aria-hidden />} onClick={exportCsv}>{t('property.charts.exportExcel')}</Button>
          <Button size="sm" icon={<Printer className="h-3.5 w-3.5" aria-hidden />} onClick={() => window.print()}>{t('property.charts.print')}</Button>
        </div>
      </div>

      <div className="grid grid-flow-row-dense grid-cols-1 gap-4 md:grid-cols-2 xl:grid-cols-3">
        <Card title={t('property.charts.groupMix')}>
          <Donut title={t('property.charts.groupMix')} total={total} showZero
            parts={groups.map((g) => ({ key: g.code, label: g.label, count: counts[g.code] ?? 0, color: g.color }))}
            onPick={onPickGroup ? (k) => onPickGroup(k as StatusGroup) : undefined} />
        </Card>
        <Card title={t('property.charts.salesByWing')}>
          <WingBars rows={wingRows} groups={groups} label={wingLabel} />
        </Card>
        <Card title={t('property.charts.progress')}>
          <Progress counts={counts} total={total} />
        </Card>
        <Card title={t('property.charts.timeline')} className="md:col-span-2">
          <EmptyState size="sm" icon={Hourglass} title={t('property.charts.timelineEmpty')} description={t('property.charts.timelineMissing')} />
        </Card>
        <Card title={t('property.charts.productMix')}>
          <Donut title={t('property.charts.productMix')} total={total} parts={productParts(productRows, productLabel, t('property.charts.other'))} />
        </Card>
        <Card title={t('property.charts.byFloor')} className="md:col-span-2">
          <FloorBars rows={floorRows} groups={groups} onPick={onPickFloor} />
        </Card>
        <Card title={t('property.charts.top5')}>
          <TopTypes rows={productRows} label={productLabel} />
        </Card>
        {pricesVisible && (
          <Card title={t('property.charts.priceByWing')} className="md:col-span-2 xl:col-span-3">
            <PriceByWing units={units} wings={wings} label={wingLabel} />
          </Card>
        )}
      </div>
    </section>
  );
}

function Card({ title, subtitle, className, children }: { title: string; subtitle?: ReactNode; className?: string; children: ReactNode }) {
  return (
    <article className={cx('flex min-w-0 break-inside-avoid flex-col gap-3 rounded-xl border border-line bg-surface p-4 shadow-card', className)}>
      <header>
        <h3 className="text-sm font-semibold text-ink">{title}</h3>
        {subtitle && <p className="mt-0.5 text-caption text-ink-subtle">{subtitle}</p>}
      </header>
      {children}
    </article>
  );
}

/** Swatch + label of every group – the labels behind the colours of the bars. */
function GroupKey({ groups }: { groups: GroupInfo[] }) {
  const { t } = useTranslation();
  return (
    <ul aria-label={t('property.charts.groupLegend')} className="flex flex-wrap gap-x-3 gap-y-1 border-t border-line pt-2.5 text-caption text-ink-muted">
      {groups.map((s) => (
        <li key={s.code} className="inline-flex items-center gap-1.5">
          <span aria-hidden className="h-2.5 w-2.5 shrink-0 rounded-[3px]" style={{ backgroundColor: s.color }} />
          {s.label}
        </li>
      ))}
    </ul>
  );
}

const describeParts = (t: TFunction, groups: GroupInfo[], r: Row) =>
  groups.filter((g) => (r.counts[g.code] ?? 0) > 0)
    .map((g) => t('property.charts.part', { label: g.label, count: formatNumber(r.counts[g.code]), pct: fmtPct(pct(r.counts[g.code] ?? 0, r.total)) }))
    .join('; ');

// ─── donut ────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

const R = 52, STROKE = 16, C = 2 * Math.PI * R;

/**
 * Donut with the total (or the hovered part) in the hole and a legend of count and share per part, in the order given. Parts with no unit are
 * left out of the ring; with `showZero` the legend still lists them, muted. With `onPick` slices and legend entries choose a part.
 */
function Donut({ title, parts, total, showZero, onPick }: { title: string; parts: Part[]; total: number; showZero?: boolean; onPick?: (key: string) => void }) {
  const { t } = useTranslation();
  const [active, setActive] = useState<string | null>(null);
  const shown = parts.filter((p) => p.count > 0);
  const listed = showZero ? parts : shown;
  const gap = shown.length > 1 ? 1.5 : 0;
  let offset = 0;
  const arcs = shown.map((p) => {
    const len = (p.count / total) * C;
    const a = { ...p, dash: Math.max(0.01, len - gap), offset };
    offset += len;
    return a;
  });
  const hot = active ? shown.find((p) => p.key === active) : undefined;
  const aria = t('property.charts.donutAria', {
    title, total: formatNumber(total),
    parts: shown.map((p) => t('property.charts.part', { label: p.label, count: formatNumber(p.count), pct: fmtPct(pct(p.count, total)) })).join('; '),
  });
  return (
    <div className="flex flex-col items-center gap-4 sm:flex-row sm:items-center">
      <div className="relative h-36 w-36 shrink-0">
        <svg viewBox="0 0 128 128" className="h-full w-full -rotate-90" role="img" aria-label={aria}>
          <circle cx={64} cy={64} r={R} fill="none" strokeWidth={STROKE} className="stroke-surface-2" />
          {arcs.map((a) => (
            <circle key={a.key} data-mark="slice" cx={64} cy={64} r={R} fill="none" strokeWidth={STROKE}
              strokeDasharray={`${a.dash} ${C - a.dash}`} strokeDashoffset={-a.offset}
              className={cx('transition-opacity duration-150', onPick && 'cursor-pointer')} style={{ stroke: a.color, opacity: active && active !== a.key ? 0.35 : 1 }}
              onPointerEnter={() => setActive(a.key)} onPointerLeave={() => setActive(null)} onClick={onPick ? () => onPick(a.key) : undefined} />
          ))}
        </svg>
        <div aria-hidden className="pointer-events-none absolute inset-0 flex flex-col items-center justify-center text-center">
          <span className="num font-display text-2xl font-semibold leading-none tracking-tight text-ink">{formatNumber(hot ? hot.count : total)}</span>
          <span className="mt-1 max-w-[5.5rem] truncate text-caption text-ink-subtle">
            {hot ? fmtPct(pct(hot.count, total)) : t('property.charts.unitWord')}
          </span>
        </div>
      </div>
      <ul className="flex w-full min-w-0 flex-1 flex-col gap-0.5 text-sm" onPointerLeave={() => setActive(null)}>
        {listed.map((p) => {
          const zero = p.count === 0;
          const body = (
            <>
              <span aria-hidden className="h-2.5 w-2.5 shrink-0 rounded-[3px]" style={{ backgroundColor: p.color, opacity: zero ? 0.4 : 1 }} />
              <span className={cx('min-w-0 flex-1 truncate text-left', zero ? 'text-ink-subtle' : 'text-ink-muted')} title={p.label}>{p.label}</span>
              <span className={cx('num font-semibold', zero ? 'text-ink-subtle' : 'text-ink')}>{formatNumber(p.count)}</span>
              <span className="num w-14 text-right text-caption text-ink-subtle">{fmtPct(pct(p.count, total))}</span>
            </>
          );
          const row = cx('flex w-full items-center gap-2 rounded-md px-1.5 py-1 transition-colors duration-150', active === p.key && 'bg-surface-2');
          return (
            <li key={p.key} onPointerEnter={() => setActive(zero ? null : p.key)}>
              {onPick && !zero ? (
                <button type="button" className={cx(row, 'hover:bg-surface-2', focusRing)} onClick={() => onPick(p.key)}
                  onFocus={() => setActive(p.key)} onBlur={() => setActive(null)}
                  aria-label={t('property.charts.pickGroup', { label: p.label, count: formatNumber(p.count), pct: fmtPct(pct(p.count, total)) })}>
                  {body}
                </button>
              ) : <div className={row}>{body}</div>}
            </li>
          );
        })}
      </ul>
    </div>
  );
}

/** Product parts in natural order (1PN, 2PN · 2WC …), "Chưa khai báo" last in the muted tone; past eight the smallest fold into "Khác". */
function productParts(rows: Row[], label: (k: string) => string, otherLabel: string): Part[] {
  const known = rows.filter((r) => r.key !== '');
  let kept = known;
  let rest = 0;
  if (known.length > 8) {
    const top = new Set([...known].sort((a, b) => b.total - a.total).slice(0, 7).map((r) => r.key));
    kept = known.filter((r) => top.has(r.key));
    rest = known.filter((r) => !top.has(r.key)).reduce((a, r) => a + r.total, 0);
  }
  const out: Part[] = kept.map((r, i) => ({ key: r.key, label: label(r.key), count: r.total, color: neutralVar(i) }));
  if (rest > 0) out.push({ key: '__rest', label: otherLabel, count: rest, color: neutralVar(7) });
  const none = rows.find((r) => r.key === '');
  if (none) out.push({ key: '__none', label: label(''), count: none.total, color: 'var(--chart-muted)' });
  return out;
}

// ─── sales ratio per wing ─────────────────────────────────────────────────────────────────────────────────────────────────────────────

function WingBars({ rows, groups, label }: { rows: Row[]; groups: GroupInfo[]; label: (code: string) => string }) {
  const { t } = useTranslation();
  return (
    <>
      <ul className="flex flex-1 flex-col gap-3">
        {rows.map((r) => {
          const parts = groups.filter((g) => (r.counts[g.code] ?? 0) > 0);
          const name = label(r.key);
          const aria = t('property.charts.barAria', { label: name, total: formatNumber(r.total), parts: describeParts(t, groups, r) });
          return (
            <li key={r.key} className="flex items-center gap-3">
              <div className="w-24 shrink-0 text-caption">
                <div className="flex items-center gap-1.5">
                  {r.key && r.key !== OTHER_WING && <span className="rounded bg-primary/10 px-1 text-[11px] font-semibold text-primary">{r.key}</span>}
                  <span className="min-w-0 truncate font-medium text-ink" title={name}>{name}</span>
                </div>
                <span className="num text-ink-subtle">{t('property.charts.units', { n: formatNumber(r.total) })}</span>
              </div>
              <div role="img" aria-label={aria} className="flex h-6 min-w-0 flex-1 gap-px overflow-hidden rounded-md bg-surface-2">
                {parts.map((g) => {
                  const share = pct(r.counts[g.code] ?? 0, r.total);
                  return (
                    <span key={g.code} data-mark="segment" title={`${g.label}: ${formatNumber(r.counts[g.code])} (${fmtPct(share)})`}
                      className="flex h-full min-w-0 items-center justify-center overflow-hidden text-[11px] font-semibold"
                      style={{ width: `${share}%`, backgroundColor: g.color, color: g.ink }}>
                      {share >= 9 && <span className="num truncate px-1">{Math.round(share)}%</span>}
                    </span>
                  );
                })}
              </div>
            </li>
          );
        })}
      </ul>
      <GroupKey groups={groups} />
    </>
  );
}

// ─── sales progress ───────────────────────────────────────────────────────────────────────────────────────────────────────────────────

/** Semicircle gauge of SIGNED / total and the figures behind it. Held and deposited units are never counted as sold. */
function Progress({ counts, total }: { counts: Record<string, number>; total: number }) {
  const { t } = useTranslation();
  const mode = useTheme((s) => s.mode);
  const signed = counts.SIGNED ?? 0;
  const share = pct(signed, total);
  const items: [string, number, StatusGroup | null][] = [
    [t('property.groups.SIGNED'), signed, 'SIGNED'],
    [t('property.groups.DEPOSITED'), counts.DEPOSITED ?? 0, 'DEPOSITED'],
    [t('property.groups.RESERVED'), counts.RESERVED ?? 0, 'RESERVED'],
    [t('property.charts.openLeft'), counts.OPEN ?? 0, 'OPEN'],
    [t('property.charts.total'), total, null],
  ];
  return (
    <>
      <div className="flex flex-col items-center gap-4 sm:flex-row">
        <div className="relative w-44 shrink-0">
          <svg viewBox="0 0 120 68" className="w-full" role="img"
            aria-label={t('property.charts.progressAria', { signed: formatNumber(signed), total: formatNumber(total), pct: fmtPct(share) })}>
            <path d="M 10 60 A 50 50 0 0 1 110 60" fill="none" strokeWidth={12} strokeLinecap="round" className="stroke-surface-2" pathLength={100} />
            {signed > 0 && (
              <path data-mark="gauge" d="M 10 60 A 50 50 0 0 1 110 60" fill="none" strokeWidth={12} strokeLinecap="round" pathLength={100}
                strokeDasharray={`${share} 100`} style={{ stroke: palette[GROUP_TOKEN.SIGNED][mode].border }} />
            )}
          </svg>
          <div aria-hidden className="pointer-events-none absolute inset-x-0 bottom-0 flex flex-col items-center">
            <span data-testid="gauge-value" className="num font-display text-2xl font-semibold leading-none tracking-tight text-ink">{fmtPct(share)}</span>
            <span className="mt-0.5 text-caption text-ink-subtle">{t('property.groups.SIGNED')}</span>
          </div>
        </div>
        <dl className="flex w-full min-w-0 flex-1 flex-col gap-0.5 text-sm">
          {items.map(([name, n, g]) => (
            <div key={name} className={cx('flex items-center gap-2 px-1.5 py-1', !g && 'mt-1 border-t border-line pt-2')}>
              {g && <span aria-hidden className="h-2.5 w-2.5 shrink-0 rounded-[3px]" style={{ backgroundColor: palette[GROUP_TOKEN[g]][mode].border }} />}
              <dt className={cx('min-w-0 flex-1 truncate', g ? 'text-ink-muted' : 'font-medium text-ink')}>{name}</dt>
              <dd className="num font-semibold text-ink">{formatNumber(n)}</dd>
              <dd className="num w-14 text-right text-caption text-ink-subtle">{g ? fmtPct(pct(n, total)) : ''}</dd>
            </div>
          ))}
        </dl>
      </div>
      <p className="text-footnote text-ink-subtle">{t('property.charts.progressNote')}</p>
    </>
  );
}

// ─── groups per floor ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────

function FloorBars({ rows, groups, onPick }: { rows: Row[]; groups: GroupInfo[]; onPick?: (floorNo: string) => void }) {
  const { t } = useTranslation();
  const [active, setActive] = useState<string | null>(null);
  const max = Math.max(1, ...rows.map((r) => r.total));
  const ticks = niceTicks(0, max, 4);
  const top = ticks[ticks.length - 1]!;
  const step = Math.max(1, Math.ceil(rows.length / 24));   // thin the axis labels when there are many floors
  const floorName = (f: string) => (f ? t('property.charts.floor', { floor: f }) : t('property.charts.noFloor'));
  const describe = (r: Row) => t('property.charts.barAria', { label: floorName(r.key), total: formatNumber(r.total), parts: describeParts(t, groups, r) });
  const hotIndex = rows.findIndex((r) => r.key === active);
  const hot = hotIndex >= 0 ? rows[hotIndex] : undefined;
  const cols = { gridTemplateColumns: `repeat(${rows.length}, minmax(0, 1fr))` };
  return (
    <>
      <div className="flex gap-2">
        {/* y axis: unit count */}
        <div aria-hidden className="relative h-52 w-7 shrink-0 text-right text-[10px] text-ink-subtle">
          {ticks.map((v) => (
            <span key={v} className="num absolute right-0 -translate-y-1/2" style={{ top: `${100 - (v / top) * 100}%` }}>{formatNumber(v)}</span>
          ))}
        </div>
        <div className="min-w-0 flex-1">
          <div className="relative h-52">
            {ticks.map((v) => (
              <div key={v} aria-hidden className={cx('absolute inset-x-0 border-t', v === 0 ? 'border-line-strong' : 'border-dashed border-line')}
                style={{ top: `${100 - (v / top) * 100}%` }} />
            ))}
            <ul aria-label={t('property.charts.byFloor')} className="absolute inset-0 grid items-end gap-[3px]" style={cols} onPointerLeave={() => setActive(null)}>
              {rows.map((r) => (
                <li key={r.key} className="flex h-full">
                  <button type="button" aria-label={describe(r)}
                    className={cx('flex h-full w-full flex-col justify-end rounded-sm', focusRing, onPick ? 'cursor-pointer' : 'cursor-default')}
                    onPointerEnter={() => setActive(r.key)} onFocus={() => setActive(r.key)} onBlur={() => setActive(null)}
                    onClick={() => onPick?.(r.key)}>
                    <span className={cx('mx-auto flex w-full max-w-7 flex-col-reverse gap-px overflow-hidden rounded-t-[3px] transition-opacity duration-150',
                      active && active !== r.key && 'opacity-40')} style={{ height: `${(r.total / top) * 100}%` }}>
                      {groups.filter((g) => (r.counts[g.code] ?? 0) > 0).map((g) => (
                        <span key={g.code} data-mark="segment" className="w-full shrink-0" style={{ height: `${pct(r.counts[g.code] ?? 0, r.total)}%`, backgroundColor: g.color }} />
                      ))}
                    </span>
                  </button>
                </li>
              ))}
            </ul>
            {hot && (
              <div role="tooltip" data-testid="floor-tooltip"
                className="pointer-events-none absolute top-1 z-10 w-max min-w-[10rem] -translate-x-1/2 rounded-lg border border-line bg-surface-elevated px-3 py-2 text-caption shadow-popover"
                style={{ left: `${Math.min(85, Math.max(15, ((hotIndex + 0.5) / rows.length) * 100))}%` }}>
                <p className="font-semibold text-ink">{t('property.charts.floorTooltip', { floor: hot.key || '—', n: formatNumber(hot.total) })}</p>
                <ul className="mt-1 flex flex-col gap-0.5 text-ink-muted">
                  {groups.filter((g) => (hot.counts[g.code] ?? 0) > 0).map((g) => (
                    <li key={g.code} className="flex items-center gap-1.5">
                      <span aria-hidden className="h-2 w-2 rounded-[2px]" style={{ backgroundColor: g.color }} />
                      <span className="flex-1">{g.label}</span>
                      <span className="num font-semibold text-ink">{formatNumber(hot.counts[g.code])}</span>
                      <span className="num text-ink-subtle">({fmtPct(pct(hot.counts[g.code] ?? 0, hot.total))})</span>
                    </li>
                  ))}
                </ul>
              </div>
            )}
          </div>
          <div aria-hidden className="mt-1 grid gap-[3px] text-center text-[10px] text-ink-subtle" style={cols}>
            {rows.map((r, i) => (
              <span key={r.key} className={cx('num truncate', active === r.key && 'font-semibold text-ink')}>{i % step === 0 || active === r.key ? r.key || '—' : ''}</span>
            ))}
          </div>
        </div>
      </div>
      {onPick && <p className="text-footnote text-ink-subtle">{t('property.charts.floorPick')}</p>}
      <GroupKey groups={groups} />
    </>
  );
}

// ─── top unit types ───────────────────────────────────────────────────────────────────────────────────────────────────────────────────

function TopTypes({ rows, label }: { rows: Row[]; label: (k: string) => string }) {
  const { t } = useTranslation();
  const mode = useTheme((s) => s.mode);
  const top = useMemo(() => rows.filter((r) => r.total > 0).map((r) => ({ key: r.key, total: r.total, signed: r.counts.SIGNED ?? 0 }))
    .sort((a, b) => b.signed - a.signed || pct(b.signed, b.total) - pct(a.signed, a.total) || b.total - a.total)
    .slice(0, 5), [rows]);
  return (
    <table className="w-full text-sm">
      <thead>
        <tr className="border-b border-line text-left text-caption text-ink-subtle">
          <th scope="col" className="w-6 py-1.5 font-medium">{t('property.charts.rank')}</th>
          <th scope="col" className="py-1.5 font-medium">{t('property.charts.unitType')}</th>
          <th scope="col" className="py-1.5 text-right font-medium">{t('property.charts.signedCount')}</th>
          <th scope="col" className="w-28 py-1.5 pl-3 font-medium">{t('property.charts.signedRate')}</th>
        </tr>
      </thead>
      <tbody>
        {top.map((r, i) => {
          const share = pct(r.signed, r.total);
          return (
            <tr key={r.key} className="border-b border-line last:border-0">
              <td className="num py-2 text-ink-subtle">{i + 1}</td>
              <td className="max-w-0 truncate py-2 font-medium text-ink" title={label(r.key)}>{label(r.key)}</td>
              <td className="num py-2 text-right font-semibold text-ink">{formatNumber(r.signed)}</td>
              <td className="py-2 pl-3">
                <div className="flex items-center gap-2">
                  <span aria-hidden className="h-1.5 min-w-0 flex-1 overflow-hidden rounded-full bg-surface-2">
                    <span className="block h-full rounded-full" style={{ width: `${share}%`, backgroundColor: palette[GROUP_TOKEN.SIGNED][mode].border }} />
                  </span>
                  <span className="num w-12 text-right text-caption text-ink-muted">{fmtPct(share)}</span>
                </div>
              </td>
            </tr>
          );
        })}
      </tbody>
    </table>
  );
}

// ─── price before VAT per wing ────────────────────────────────────────────────────────────────────────────────────────────────────────

function PriceByWing({ units, wings, label }: { units: InvUnit[]; wings: { code: string; name: string }[]; label: (code: string) => string }) {
  const { t } = useTranslation();
  const rows = useMemo(() => {
    const groups = wings.length > 0
      ? [...wings.map((w) => w.code), OTHER_WING].map((code) => ({ key: code, units: units.filter((u) => u.wing === code) })).filter((g) => g.units.length > 0)
      : [{ key: '', units }];
    return groups.map((g) => {
      const prices = g.units.map((u) => u.priceExVat).filter((p): p is number => typeof p === 'number' && p > 0);
      return {
        key: g.key, total: g.units.length, priced: prices.length,
        min: prices.length ? Math.min(...prices) : null, max: prices.length ? Math.max(...prices) : null,
        avg: prices.length ? prices.reduce((a, p) => a + p, 0) / prices.length : null,
      };
    });
  }, [units, wings]);
  const lo = Math.min(...rows.map((r) => r.min ?? Infinity));
  const hi = Math.max(...rows.map((r) => r.max ?? -Infinity));
  if (!Number.isFinite(lo)) return <p className="py-6 text-center text-sm text-ink-muted">{t('property.charts.noPrices')}</p>;
  const pos = (v: number) => (hi > lo ? ((v - lo) / (hi - lo)) * 100 : 50);
  return (
    <>
      <ul className="grid flex-1 grid-cols-1 gap-3 sm:grid-cols-2 xl:grid-cols-3">
        {rows.map((r) => (
          <li key={r.key} className="rounded-lg border border-line bg-surface-2/40 px-3 py-2.5">
            <div className="flex items-baseline gap-2 text-caption">
              {r.key && r.key !== OTHER_WING && <span className="rounded bg-primary/10 px-1 text-[11px] font-semibold text-primary">{r.key}</span>}
              <span className="min-w-0 flex-1 truncate font-medium text-ink">{label(r.key)}</span>
              <span className="num text-ink-subtle">{t('property.charts.priced', { priced: formatNumber(r.priced), total: formatNumber(r.total) })}</span>
            </div>
            {r.min !== null && r.max !== null && r.avg !== null ? (
              <>
                {/* range on the scale shared by every wing: min – max, the dot is the average */}
                <div aria-hidden className="relative my-2.5 h-1.5 rounded-full bg-surface-2">
                  <span className="absolute inset-y-0 rounded-full bg-primary/35" style={{ left: `${pos(r.min)}%`, width: `${Math.max(1, pos(r.max) - pos(r.min))}%` }} />
                  <span className="absolute top-1/2 h-3 w-3 -translate-x-1/2 -translate-y-1/2 rounded-full border-2 border-surface bg-primary shadow-sm"
                    style={{ left: `${pos(r.avg)}%` }} />
                </div>
                <dl className="grid grid-cols-3 gap-2 text-caption">
                  {([['min', t('property.charts.min'), r.min], ['avg', t('property.charts.avg'), r.avg], ['max', t('property.charts.max'), r.max]] as const).map(([k, name, v]) => (
                    <div key={k} className={k === 'avg' ? 'text-center' : k === 'max' ? 'text-right' : ''}>
                      <dt className="text-ink-subtle">{name}</dt>
                      <dd className="num font-semibold text-ink">{formatPriceShort(v)}</dd>
                    </div>
                  ))}
                </dl>
              </>
            ) : <p className="mt-1 text-caption text-ink-subtle">{t('property.charts.noPrices')}</p>}
          </li>
        ))}
      </ul>
      <p className="text-footnote text-ink-subtle">{t('property.charts.priceNote')}</p>
    </>
  );
}
