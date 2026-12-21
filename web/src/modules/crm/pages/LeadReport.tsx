import { AlertTriangle, BarChart3 } from 'lucide-react';
import { useMemo, useState, type KeyboardEvent, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import type { TFunction } from 'i18next';
import { EmptyState, ErrorState } from '../../../design-system/Feedback';
import { SegmentedControl } from '../../../design-system/SegmentedControl';
import { Tabs } from '../../../design-system/Tabs';
import { niceTicks } from '../../../design-system/charts/format';
import { seriesVar, statusVar } from '../../../design-system/charts/palette';
import type { PaletteToken } from '../../../design-system/tokens';
import { cx, focusRing } from '../../../design-system/utils';
import { useUserNames } from '../../../domain-ui/UserPicker';
import { CATALOGUES, catalogueLabel, useCatalogue } from '../../../platform/catalogue/catalogue';
import { formatDateTime, formatNumber } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import {
  LEAD_STATUSES, useCampaignOptions, useLeadSummary, useLeads, type LeadListItem, type LeadSummary, type LeadSummaryParams,
} from '../api';
import { CrmStatus } from './shared';

/**
 * "Báo cáo" view of the lead workspace: every figure comes from GET /crm/leads/summary (one query, shared by all cards) or the lead list; nothing
 * is computed from a sample or invented. The cohort is the leads CREATED in the period, each counted once with its CURRENT status (see the
 * LeadSummary doc in ../api); the time chart counts leads by creation date and the rate is the share of that bucket's cohort now converted.
 * Marketing cost (CPL / CPA) is not part of this API: the campaign card points to the marketing module instead of guessing a number.
 */

export type LeadDrill = { status?: string; sourceChannel?: string; campaignId?: number; assignedUserId?: number };
export type LeadBucket = NonNullable<LeadSummaryParams['bucket']>;
export const LEAD_BUCKETS: LeadBucket[] = ['DAY', 'WEEK', 'MONTH', 'QUARTER', 'YEAR'];

/** n / d as a percentage rounded to one decimal; null when there is no denominator (never a fake 0 %). */
export function pct(n: number, d: number): number | null {
  if (!Number.isFinite(n) || !Number.isFinite(d) || d <= 0) return null;
  return Math.round((n / d) * 1000) / 10;
}

export type FunnelStep = { key: 'total' | 'contacted' | 'qualified' | 'converted'; count: number; pct: number | null; status?: string };

/** The four funnel stages with their share of the total; the status a stage drills into (none for the total). */
export function funnelSteps(summary: Pick<LeadSummary, 'funnel'>): FunnelStep[] {
  const f = summary.funnel;
  return [
    { key: 'total', count: f.total, pct: pct(f.total, f.total) },
    { key: 'contacted', count: f.contacted, pct: pct(f.contacted, f.total), status: 'CONTACTING' },
    { key: 'qualified', count: f.qualified, pct: pct(f.qualified, f.total), status: 'QUALIFIED' },
    { key: 'converted', count: f.converted, pct: pct(f.converted, f.total), status: 'CONVERTED' },
  ];
}

export const fmtPct = (v: number | null) => (v === null ? '—' : `${v.toLocaleString('vi-VN', { maximumFractionDigits: 1 })}%`);

/** Chart colour of a lead status (the status pill tones: blue family for open work, green won, rose lost, slate closed). */
const STATUS_TOKEN: Record<string, PaletteToken> = {
  NEW: 'sky', CONTACTING: 'blue', QUALIFIED: 'teal', CONVERTED: 'green', LOST: 'rose', UNQUALIFIED: 'slate', DUPLICATE: 'amber',
};

/** Axis label of a bucket start ("2026-12-07…"): dd/MM for days and weeks, T12/2026, Q4/2026, 2026. */
export function bucketLabel(start: string, bucket: string): string {
  const m = /^(\d{4})-(\d{2})-(\d{2})/.exec(start);
  if (!m) return start;
  const [, y, mo, d] = m;
  switch (bucket) {
    case 'YEAR': return y!;
    case 'QUARTER': return `Q${Math.floor((Number(mo) - 1) / 3) + 1}/${y}`;
    case 'MONTH': return `T${Number(mo)}/${y}`;
    default: return `${d}/${mo}`;
  }
}

export function LeadReport({ params, onDrill, onOpen, bucket, onBucket }: {
  params: LeadSummaryParams;
  onDrill: (f: LeadDrill) => void;
  onOpen: (id: number) => void;
  /** Time bucket of the trend chart; the page keeps it (params.bucket). Without `onBucket` the component keeps its own choice. */
  bucket?: LeadBucket;
  onBucket?: (b: LeadBucket) => void;
}) {
  const { t } = useTranslation();
  const [own, setOwn] = useState<LeadBucket>(params.bucket ?? 'MONTH');
  const effBucket: LeadBucket = onBucket ? (bucket ?? params.bucket ?? 'MONTH') : own;
  const setBucket = (b: LeadBucket) => (onBucket ? onBucket(b) : setOwn(b));
  const q = useLeadSummary({ ...params, bucket: effBucket });
  const s = q.data;
  const state: CardState = q.isPending ? 'loading' : q.isError ? 'error' : 'ready';
  const retry = () => void q.refetch();

  return (
    <section aria-label={t('crm.leadReport.region')} className="lb-chart grid grid-flow-row-dense grid-cols-1 gap-4 md:grid-cols-2 xl:grid-cols-3">
      <Card title={t('crm.leadReport.trend.title')} subtitle={t('crm.leadReport.trend.caption')} className="md:col-span-2"
        state={state} error={q.error} onRetry={retry} empty={!!s && s.series.length === 0}
        actions={
          <SegmentedControl<LeadBucket> size="sm" label={t('crm.leadReport.trend.bucket')} value={effBucket} onChange={setBucket}
            options={LEAD_BUCKETS.map((b) => ({ value: b, label: t(`crm.leadReport.buckets.${b}`) }))} />
        }>
        {s && <TrendChart series={s.series} bucket={s.bucket || effBucket} />}
      </Card>

      <Card title={t('crm.leadReport.byStatus.title')} subtitle={t('crm.leadReport.byStatus.caption')}
        state={state} error={q.error} onRetry={retry} empty={!!s && s.total === 0}>
        {s && <StatusDonut summary={s} onDrill={onDrill} />}
      </Card>

      <Card title={t('crm.leadReport.bySource.title')} subtitle={t('crm.leadReport.bySource.caption')}
        state={state} error={q.error} onRetry={retry} empty={!!s && s.bySource.every((x) => x.total === 0)}>
        {s && <SourceDonut summary={s} onDrill={onDrill} />}
      </Card>

      <Card title={t('crm.leadReport.campaign.title')} className="md:col-span-2" state={state} error={q.error} onRetry={retry}
        empty={!!s && s.byCampaign.length === 0} footer={<p className="text-caption text-ink-subtle">{t('crm.leadReport.campaign.costNote')}</p>}>
        {s && <CampaignTable rows={s.byCampaign} onDrill={onDrill} />}
      </Card>

      <Card title={t('crm.leadReport.funnel.title')} subtitle={t('crm.leadReport.funnel.caption')}
        state={state} error={q.error} onRetry={retry} empty={!!s && s.funnel.total === 0}>
        {s && <Funnel summary={s} onDrill={onDrill} />}
      </Card>

      <Card title={t('crm.leadReport.staff.title')} className="md:col-span-2" state={state} error={q.error} onRetry={retry}
        empty={!!s && s.byAssignee.length === 0}>
        {s && <StaffTable rows={s.byAssignee} onDrill={onDrill} />}
      </Card>

      <Highlights params={params} onOpen={onOpen} />
    </section>
  );
}

// ─── card ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

type CardState = 'loading' | 'error' | 'ready';

function Card({ title, subtitle, actions, footer, className, state = 'ready', error, onRetry, empty, children }: {
  title: string; subtitle?: ReactNode; actions?: ReactNode; footer?: ReactNode; className?: string;
  state?: CardState; error?: unknown; onRetry?: () => void; empty?: boolean; children?: ReactNode;
}) {
  const { t } = useTranslation();
  return (
    <article aria-label={title} className={cx('flex min-w-0 break-inside-avoid flex-col gap-3 rounded-xl border border-line bg-surface p-4 shadow-card', className)}>
      <header className="flex flex-wrap items-start justify-between gap-2">
        <div className="min-w-0">
          <h3 className="text-sm font-semibold text-ink">{title}</h3>
          {subtitle && <p className="mt-0.5 text-caption text-ink-subtle">{subtitle}</p>}
        </div>
        {actions && <div className="flex shrink-0 items-center gap-2">{actions}</div>}
      </header>
      {state === 'loading' ? <CardSkeleton label={t('crm.leadReport.loading')} />
        : state === 'error' ? <ErrorState error={error} onRetry={onRetry} />
          : empty ? <EmptyState size="sm" icon={BarChart3} title={t('crm.leadReport.empty')} description={t('crm.leadReport.emptyHint')} />
            : children}
      {state === 'ready' && footer}
    </article>
  );
}

function CardSkeleton({ label }: { label: string }) {
  return (
    <div role="status" aria-live="polite" className="flex flex-col gap-2 py-2" data-testid="report-skeleton">
      <span className="sr-only">{label}</span>
      {[90, 70, 80, 55].map((w, i) => <div key={i} aria-hidden className="lb-skeleton h-4 rounded" style={{ width: `${w}%` }} />)}
    </div>
  );
}

const rowKeys = (fn: () => void) => (e: KeyboardEvent) => {
  if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); fn(); }
};

// ─── A: trend (bars = created, line = conversion rate of the bucket's cohort) ────────────────────────────────────────────────────────

const W = 640, H = 230, PL = 40, PR = 44, PT = 12, PB = 30;
const RATE_STEPS = [1, 2, 2.5, 5, 10, 20, 25];

function TrendChart({ series, bucket }: { series: LeadSummary['series']; bucket: string }) {
  const { t } = useTranslation();
  const [hover, setHover] = useState<number | null>(null);
  const pts = series.map((p) => ({ ...p, label: bucketLabel(p.bucketStart, bucket), rate: pct(p.converted, p.created) }));
  const ticks = niceTicks(0, Math.max(1, ...pts.map((p) => p.created)), 4);
  const top = ticks[ticks.length - 1]!;
  const k = ticks.length - 1;
  const maxRate = Math.max(0, ...pts.map((p) => p.rate ?? 0));
  const rateTop = Math.min(100, (RATE_STEPS.find((st) => st * k >= maxRate) ?? 100 / k) * k) || 100;
  const pw = W - PL - PR, ph = H - PT - PB;
  const band = pw / Math.max(1, pts.length);
  const bw = Math.min(28, band * 0.6);
  const y = (v: number) => PT + ph - (v / top) * ph;
  const yr = (v: number) => PT + ph - (Math.min(v, rateTop) / rateTop) * ph;
  const cx_ = (i: number) => PL + band * i + band / 2;
  const every = Math.max(1, Math.ceil(pts.length / 8));
  // the line breaks where a bucket has no lead (no rate), instead of drawing a fake 0 %
  const segs: string[] = [];
  let cur = '';
  pts.forEach((p, i) => {
    if (p.rate === null) { if (cur) segs.push(cur); cur = ''; return; }
    cur += `${cur ? 'L' : 'M'}${cx_(i).toFixed(1)},${yr(p.rate).toFixed(1)}`;
  });
  if (cur) segs.push(cur);
  const describe = (p: (typeof pts)[number]) =>
    t('crm.leadReport.trend.point', { label: p.label, created: formatNumber(p.created), converted: formatNumber(p.converted), rate: fmtPct(p.rate) });
  const hot = hover !== null ? pts[hover] : undefined;

  return (
    <div className="flex flex-col gap-2">
      <ul className="flex flex-wrap items-center gap-x-4 gap-y-1 text-caption text-ink-muted">
        <li className="inline-flex items-center gap-1.5" title={t('crm.leadReport.trend.createdTip')}>
          <span aria-hidden className="h-2.5 w-2.5 rounded-[3px]" style={{ background: 'var(--chart-1)' }} />{t('crm.leadReport.trend.created')}
        </li>
        <li className="inline-flex items-center gap-1.5" title={t('crm.leadReport.trend.rateTip')}>
          <span aria-hidden className="h-0.5 w-4 rounded" style={{ background: 'var(--chart-2)' }} />{t('crm.leadReport.trend.rate')}
        </li>
        <li className="ml-auto min-h-[1.25rem] text-ink" aria-live="polite">{hot ? describe(hot) : ''}</li>
      </ul>
      <svg viewBox={`0 0 ${W} ${H}`} className="h-auto w-full" role="img" onPointerLeave={() => setHover(null)}
        aria-label={t('crm.leadReport.trend.aria', { points: pts.map(describe).join('; ') })}>
        {ticks.map((v, i) => (
          <g key={v}>
            <line x1={PL} x2={W - PR} y1={y(v)} y2={y(v)} stroke="var(--chart-grid)" strokeDasharray={v === 0 ? undefined : '3 3'} />
            <text x={PL - 6} y={y(v) + 3.5} textAnchor="end" className="fill-ink-subtle text-[10px]">{formatNumber(v)}</text>
            <text x={W - PR + 6} y={y(v) + 3.5} textAnchor="start" className="fill-ink-subtle text-[10px]">
              {fmtPct(Math.round((rateTop / k) * i * 10) / 10)}
            </text>
          </g>
        ))}
        {pts.map((p, i) => (
          <g key={p.bucketStart} onPointerEnter={() => setHover(i)}>
            <rect x={PL + band * i} y={PT} width={band} height={ph} fill={hover === i ? 'var(--chart-grid)' : 'transparent'} opacity={0.5} />
            <rect data-mark="bar" x={cx_(i) - bw / 2} y={y(p.created)} width={bw} height={Math.max(0, PT + ph - y(p.created))} rx={3}
              style={{ fill: 'var(--chart-1)' }}>
              <title>{describe(p)}</title>
            </rect>
            {i % every === 0 && (
              <text x={cx_(i)} y={H - 10} textAnchor="middle" className="fill-ink-subtle text-[10px]">{p.label}</text>
            )}
          </g>
        ))}
        {segs.map((d, i) => <path key={i} data-mark="line" d={d} fill="none" strokeWidth={2} style={{ stroke: 'var(--chart-2)' }} />)}
        {pts.map((p, i) => p.rate !== null && (
          <circle key={p.bucketStart} cx={cx_(i)} cy={yr(p.rate)} r={hover === i ? 4 : 2.75} style={{ fill: 'var(--chart-surface)', stroke: 'var(--chart-2)' }}
            strokeWidth={2} pointerEvents="none" />
        ))}
      </svg>
    </div>
  );
}

// ─── B / C: donuts ────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

type Part = { key: string; label: string; count: number; color: string; pick?: () => void; tip?: string };
const R = 52, STROKE = 16, CIRC = 2 * Math.PI * R;

function Donut({ title, parts, total }: { title: string; parts: Part[]; total: number }) {
  const { t } = useTranslation();
  const [active, setActive] = useState<string | null>(null);
  const shown = parts.filter((p) => p.count > 0);
  const gap = shown.length > 1 ? 1.5 : 0;
  let offset = 0;
  const arcs = shown.map((p) => {
    const len = total > 0 ? (p.count / total) * CIRC : 0;
    const a = { ...p, dash: Math.max(0.01, len - gap), offset };
    offset += len;
    return a;
  });
  const hot = active ? shown.find((p) => p.key === active) : undefined;
  const share = (n: number) => fmtPct(pct(n, total));
  const aria = t('crm.leadReport.donutAria', {
    title, total: formatNumber(total), parts: shown.map((p) => `${p.label} ${formatNumber(p.count)} (${share(p.count)})`).join('; '),
  });
  return (
    <div className="flex flex-col items-center gap-4 sm:flex-row">
      <div className="relative h-36 w-36 shrink-0">
        <svg viewBox="0 0 128 128" className="h-full w-full -rotate-90" role="img" aria-label={aria}>
          <circle cx={64} cy={64} r={R} fill="none" strokeWidth={STROKE} className="stroke-surface-2" />
          {arcs.map((a) => (
            <circle key={a.key} data-mark="slice" cx={64} cy={64} r={R} fill="none" strokeWidth={STROKE}
              strokeDasharray={`${a.dash} ${CIRC - a.dash}`} strokeDashoffset={-a.offset}
              className={cx('transition-opacity duration-150', a.pick && 'cursor-pointer')}
              style={{ stroke: a.color, opacity: active && active !== a.key ? 0.35 : 1 }}
              onPointerEnter={() => setActive(a.key)} onPointerLeave={() => setActive(null)} onClick={a.pick} />
          ))}
        </svg>
        <div aria-hidden className="pointer-events-none absolute inset-0 flex flex-col items-center justify-center text-center">
          <span className="num font-display text-2xl font-semibold leading-none tracking-tight text-ink">{formatNumber(hot ? hot.count : total)}</span>
          <span className="mt-1 max-w-[5.5rem] truncate text-caption text-ink-subtle">{hot ? share(hot.count) : t('crm.leadReport.unit')}</span>
        </div>
      </div>
      <ul className="flex w-full min-w-0 flex-1 flex-col gap-0.5 text-sm" onPointerLeave={() => setActive(null)}>
        {parts.map((p) => {
          const zero = p.count === 0;
          const body = (
            <>
              <span aria-hidden className="h-2.5 w-2.5 shrink-0 rounded-[3px]" style={{ backgroundColor: p.color, opacity: zero ? 0.4 : 1 }} />
              <span className={cx('min-w-0 flex-1 truncate text-left', zero ? 'text-ink-subtle' : 'text-ink-muted')}>{p.label}</span>
              <span className={cx('num font-semibold', zero ? 'text-ink-subtle' : 'text-ink')}>{formatNumber(p.count)}</span>
              <span className="num w-14 text-right text-caption text-ink-subtle">({share(p.count)})</span>
            </>
          );
          const row = cx('flex w-full items-center gap-2 rounded-md px-1.5 py-1 transition-colors duration-150', active === p.key && 'bg-surface-2');
          return (
            <li key={p.key} onPointerEnter={() => setActive(zero ? null : p.key)} title={p.tip}>
              {p.pick && !zero ? (
                <button type="button" className={cx(row, 'hover:bg-surface-2', focusRing)} onClick={p.pick}
                  onFocus={() => setActive(p.key)} onBlur={() => setActive(null)}
                  aria-label={t('crm.leadReport.pick', { label: p.label, count: formatNumber(p.count), pct: share(p.count) })}>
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

function StatusDonut({ summary, onDrill }: { summary: LeadSummary; onDrill: (f: LeadDrill) => void }) {
  const { t } = useTranslation();
  // duplicates are outside `total` (API contract): the ring shows the other statuses, so its parts add up to the total in the hole
  const codes = [...LEAD_STATUSES, ...Object.keys(summary.byStatus).filter((c) => !(LEAD_STATUSES as readonly string[]).includes(c))]
    .filter((c) => c !== 'DUPLICATE');
  const parts: Part[] = codes.map((c) => ({
    key: c, label: t(`crm.status.${c}`, { defaultValue: c }), count: summary.byStatus[c] ?? 0,
    color: statusVar(STATUS_TOKEN[c] ?? 'zinc'), pick: () => onDrill({ status: c }),
  }));
  const total = parts.reduce((n, p) => n + p.count, 0);
  const dup = summary.byStatus.DUPLICATE ?? 0;
  return (
    <div className="flex flex-col gap-2" title={t('crm.leadReport.byStatus.tip')}>
      <Donut title={t('crm.leadReport.byStatus.title')} parts={parts} total={total} />
      {dup > 0 && <p className="text-caption text-ink-subtle">{t('crm.leadReport.byStatus.duplicates', { count: formatNumber(dup) })}</p>}
    </div>
  );
}

function SourceDonut({ summary, onDrill }: { summary: LeadSummary; onDrill: (f: LeadDrill) => void }) {
  const { t } = useTranslation();
  const sources = useCatalogue(CATALOGUES.leadSource);
  const sorted = [...summary.bySource].filter((x) => x.total > 0).sort((a, b) => b.total - a.total);
  const kept = sorted.length > 8 ? sorted.slice(0, 7) : sorted;
  const rest = sorted.slice(kept.length);
  const parts: Part[] = kept.map((x, i) => ({
    key: x.code, label: catalogueLabel(sources.data, x.code) || t('crm.leadReport.bySource.unknown'), count: x.total, color: seriesVar(i),
    pick: () => onDrill({ sourceChannel: x.code }),
    tip: t('crm.leadReport.bySource.tip', { converted: formatNumber(x.converted), rate: fmtPct(pct(x.converted, x.total)) }),
  }));
  if (rest.length > 0)
    parts.push({ key: '__rest', label: t('crm.leadReport.bySource.other'), count: rest.reduce((n, x) => n + x.total, 0), color: 'var(--chart-muted)' });
  const total = parts.reduce((n, p) => n + p.count, 0);
  return <Donut title={t('crm.leadReport.bySource.title')} parts={parts} total={total} />;
}

// ─── D / E: tables ────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

const th = 'whitespace-nowrap px-2 py-2 text-left text-caption font-medium text-ink-muted';
const thNum = cx(th, 'text-right');
const td = 'px-2 py-2 align-middle';
const tdNum = cx(td, 'num text-right text-ink');
const trCls = cx('cursor-pointer border-t border-line transition-colors hover:bg-surface-2', focusRing);

function RateCell({ value }: { value: number | null }) {
  return (
    <td className={td}>
      <div className="flex items-center justify-end gap-2">
        <div aria-hidden className="hidden h-1.5 w-16 overflow-hidden rounded-full bg-surface-2 sm:block">
          <div className="h-full rounded-full" style={{ width: `${Math.min(100, value ?? 0)}%`, background: 'var(--chart-brand)' }} />
        </div>
        <span className="num w-12 text-right font-medium text-ink">{fmtPct(value)}</span>
      </div>
    </td>
  );
}

function CampaignTable({ rows, onDrill }: { rows: LeadSummary['byCampaign']; onDrill: (f: LeadDrill) => void }) {
  const { t } = useTranslation();
  const canSee = useCan('mkt.campaign.view');
  const campaigns = useCampaignOptions(canSee);
  const name = (id: number | null) => {
    if (id === null) return t('crm.leadReport.campaign.none');
    const c = canSee ? campaigns.data?.find((x) => x.id === id) : undefined;
    return c ? c.campaignName : `#${id}`;
  };
  const sorted = [...rows].sort((a, b) => b.total - a.total);
  return (
    <div className="overflow-x-auto">
      <table className="w-full min-w-[32rem] text-sm" aria-label={t('crm.leadReport.campaign.title')}>
        <thead>
          <tr>
            <th className={th}>{t('crm.leadReport.campaign.name')}</th>
            <th className={thNum} title={t('crm.leadReport.campaign.leadsTip')}>{t('crm.leadReport.campaign.leads')}</th>
            <th className={thNum} title={t('crm.leadReport.campaign.qualifiedTip')}>{t('crm.leadReport.campaign.qualified')}</th>
            <th className={thNum} title={t('crm.leadReport.campaign.convertedTip')}>{t('crm.leadReport.campaign.converted')}</th>
            <th className={thNum} title={t('crm.leadReport.campaign.rateTip')}>{t('crm.leadReport.campaign.rate')}</th>
          </tr>
        </thead>
        <tbody>
          {sorted.map((r) => {
            const drill = () => { if (r.campaignId !== null) onDrill({ campaignId: r.campaignId }); };
            // leads without a campaign cannot be filtered by campaign: that row is informative only
            const clickable = r.campaignId !== null;
            return (
              <tr key={r.campaignId ?? 'none'} className={clickable ? trCls : 'border-t border-line'} tabIndex={clickable ? 0 : undefined}
                aria-label={name(r.campaignId)} onClick={clickable ? drill : undefined} onKeyDown={clickable ? rowKeys(drill) : undefined}>
                <td className={cx(td, 'max-w-[16rem] truncate font-medium', clickable ? 'text-ink' : 'text-ink-muted')}>{name(r.campaignId)}</td>
                <td className={tdNum}>{formatNumber(r.total)}</td>
                <td className={tdNum}>{formatNumber(r.qualified)}</td>
                <td className={tdNum}>{formatNumber(r.converted)}</td>
                <RateCell value={pct(r.converted, r.total)} />
              </tr>
            );
          })}
        </tbody>
      </table>
    </div>
  );
}

function StaffTable({ rows, onDrill }: { rows: LeadSummary['byAssignee']; onDrill: (f: LeadDrill) => void }) {
  const { t } = useTranslation();
  const names = useUserNames(rows.map((r) => r.userId));
  const name = (id: number | null) => (id === null ? t('crm.leadReport.staff.none') : names.data?.[id] ?? `#${id}`);
  const sorted = [...rows].sort((a, b) => b.total - a.total);
  return (
    <div className="overflow-x-auto">
      <table className="w-full min-w-[40rem] text-sm" aria-label={t('crm.leadReport.staff.title')}>
        <thead>
          <tr>
            <th className={th}>{t('crm.leadReport.staff.name')}</th>
            <th className={thNum} title={t('crm.leadReport.staff.assignedTip')}>{t('crm.leadReport.staff.assigned')}</th>
            <th className={thNum} title={t('crm.leadReport.staff.contactedTip')}>{t('crm.leadReport.staff.contacted')}</th>
            <th className={thNum} title={t('crm.leadReport.staff.qualifiedTip')}>{t('crm.leadReport.staff.qualified')}</th>
            <th className={thNum} title={t('crm.leadReport.staff.convertedTip')}>{t('crm.leadReport.staff.converted')}</th>
            <th className={thNum} title={t('crm.leadReport.staff.rateTip')}>{t('crm.leadReport.staff.rate')}</th>
            <th className={thNum} title={t('crm.leadReport.staff.overdueTip')}>{t('crm.leadReport.staff.overdue')}</th>
          </tr>
        </thead>
        <tbody>
          {sorted.map((r) => {
            const clickable = r.userId !== null;
            const drill = () => { if (r.userId !== null) onDrill({ assignedUserId: r.userId }); };
            return (
              <tr key={r.userId ?? 'none'} className={clickable ? trCls : 'border-t border-line'} tabIndex={clickable ? 0 : undefined}
                aria-label={name(r.userId)} onClick={clickable ? drill : undefined} onKeyDown={clickable ? rowKeys(drill) : undefined}>
                <td className={cx(td, 'max-w-[14rem] truncate font-medium', clickable ? 'text-ink' : 'text-ink-muted')}>{name(r.userId)}</td>
                <td className={tdNum}>{formatNumber(r.total)}</td>
                <td className={tdNum}>{formatNumber(r.contacted)}</td>
                <td className={tdNum}>{formatNumber(r.qualified)}</td>
                <td className={tdNum}>{formatNumber(r.converted)}</td>
                <RateCell value={pct(r.converted, r.total)} />
                <td className={cx(tdNum, r.overdue > 0 && 'font-semibold text-danger')}>
                  {r.overdue > 0 && <AlertTriangle aria-hidden className="mr-1 inline h-3.5 w-3.5 align-[-2px]" />}
                  {formatNumber(r.overdue)}
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
    </div>
  );
}

// ─── F: funnel ────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

function Funnel({ summary, onDrill }: { summary: LeadSummary; onDrill: (f: LeadDrill) => void }) {
  const { t } = useTranslation();
  const steps = funnelSteps(summary);
  return (
    <ol className="flex flex-col gap-2" aria-label={t('crm.leadReport.funnel.title')}>
      {steps.map((st, i) => {
        const label = t(`crm.leadReport.funnel.${st.key}`);
        const width = Math.max(18, st.pct ?? 0);
        const bar = (
          <>
            <span className="flex w-full justify-center">
              <span data-mark="funnel" className="flex h-9 items-center justify-center rounded-md px-2 text-sm font-semibold text-white transition-[width] duration-300"
                style={{ width: `${width}%`, background: i === steps.length - 1 ? 'var(--status-green)' : 'var(--chart-1)' }}>
                <span className="num">{formatNumber(st.count)}</span>
              </span>
            </span>
            <span className="flex w-full items-center justify-between text-caption">
              <span className="text-ink-muted">{label}</span>
              <span className="num text-ink-subtle">{t('crm.leadReport.funnel.ofTotal', { pct: fmtPct(st.pct) })}</span>
            </span>
          </>
        );
        const tip = t(`crm.leadReport.funnel.${st.key}Tip`);
        return (
          <li key={st.key} title={tip}>
            {st.status ? (
              <button type="button" onClick={() => onDrill({ status: st.status })}
                aria-label={t('crm.leadReport.pick', { label, count: formatNumber(st.count), pct: fmtPct(st.pct) })}
                className={cx('flex w-full flex-col gap-1 rounded-md p-1 hover:bg-surface-2', focusRing)}>{bar}</button>
            ) : <div className="flex flex-col gap-1 p-1">{bar}</div>}
          </li>
        );
      })}
    </ol>
  );
}

// ─── G: highlighted leads ─────────────────────────────────────────────────────────────────────────────────────────────────────────────

type HighlightTab = 'score' | 'overdue' | 'recent';
const HIGHLIGHT_TABS: HighlightTab[] = ['score', 'overdue', 'recent'];

/** List params of a highlight tab: the page's filters (dates → createdFrom / createdTo) plus the tab's sort or flag; five rows. */
export function highlightParams(params: LeadSummaryParams, tab: HighlightTab): Record<string, string | number | undefined> {
  const base = {
    projectId: params.projectId, sourceChannel: params.sourceChannel, assignedUserId: params.assignedUserId, campaignId: params.campaignId,
    createdFrom: params.from, createdTo: params.to, page: 1, pageSize: 5,
  };
  if (tab === 'score') return { ...base, sort: '-score' };
  if (tab === 'overdue') return { ...base, overdue: 'true' };
  return { ...base, sort: '-updated' };
}

function Highlights({ params, onOpen }: { params: LeadSummaryParams; onOpen: (id: number) => void }) {
  const { t } = useTranslation();
  const [tab, setTab] = useState<HighlightTab>('score');
  const lp = useMemo(() => highlightParams(params, tab), [params, tab]);
  const q = useLeads(lp);
  const items: LeadListItem[] = useMemo(
    () => (q.data?.items ?? []).filter((l) => tab !== 'score' || (l.score !== null && l.score !== undefined)), [q.data, tab]);
  const names = useUserNames(items.map((l) => l.assignedUserId));
  const sources = useCatalogue(CATALOGUES.leadSource);
  return (
    <Card title={t('crm.leadReport.highlight.title')} className="md:col-span-2 xl:col-span-3">
      <Tabs<HighlightTab> label={t('crm.leadReport.highlight.title')} value={tab} onChange={setTab}
        items={HIGHLIGHT_TABS.map((k) => ({ id: k, label: t(`crm.leadReport.highlight.${k}`) }))}>
        {q.isPending ? <CardSkeleton label={t('crm.leadReport.loading')} />
          : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} />
            : items.length === 0 ? <EmptyState size="sm" title={t(`crm.leadReport.highlight.empty_${tab}`)} />
              : <HighlightTable items={items} t={t} onOpen={onOpen}
                user={(id) => (id ? names.data?.[id] ?? `#${id}` : t('crm.leadReport.staff.none'))}
                source={(c) => catalogueLabel(sources.data, c)} />}
      </Tabs>
    </Card>
  );
}

function HighlightTable({ items, t, onOpen, user, source }: {
  items: LeadListItem[]; t: TFunction; onOpen: (id: number) => void; user: (id: number | null) => string; source: (code: string) => string;
}) {
  return (
    <div className="overflow-x-auto">
      <table className="w-full min-w-[44rem] text-sm" aria-label={t('crm.leadReport.highlight.title')}>
        <thead>
          <tr>
            <th className={th}>{t('crm.leadReport.highlight.code')}</th>
            <th className={th}>{t('crm.leadReport.highlight.name')}</th>
            <th className={th}>{t('crm.leadReport.highlight.source')}</th>
            <th className={th}>{t('crm.leadReport.highlight.staff')}</th>
            <th className={th}>{t('crm.leadReport.highlight.status')}</th>
            <th className={thNum} title={t('crm.leadReport.highlight.scoreTip')}>{t('crm.leadReport.highlight.points')}</th>
            <th className={th}>{t('crm.leadReport.highlight.updated')}</th>
          </tr>
        </thead>
        <tbody>
          {items.map((l) => {
            const open = () => onOpen(l.id);
            return (
              <tr key={l.id} className={trCls} tabIndex={0} aria-label={`${l.leadCode} · ${l.fullName}`} onClick={open} onKeyDown={rowKeys(open)}>
                <td className={cx(td, 'whitespace-nowrap font-medium text-link')}>{l.leadCode}</td>
                <td className={cx(td, 'max-w-[14rem] truncate text-ink')}>{l.fullName}</td>
                <td className={cx(td, 'whitespace-nowrap text-ink-muted')}>{source(l.sourceChannel)}</td>
                <td className={cx(td, 'whitespace-nowrap text-ink-muted')}>{user(l.assignedUserId)}</td>
                <td className={td}><CrmStatus status={l.status} t={t} /></td>
                <td className={tdNum}>{l.score === null || l.score === undefined ? '—' : formatNumber(l.score)}</td>
                <td className={cx(td, 'num whitespace-nowrap text-ink-muted')}>{formatDateTime(l.updatedAt ?? l.createdAt)}</td>
              </tr>
            );
          })}
        </tbody>
      </table>
    </div>
  );
}
