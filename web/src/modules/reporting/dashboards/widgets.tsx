import { useQuery } from '@tanstack/react-query';
import { BarChart3, ChartColumn, ChartLine, ChartPie, Download, Table2, TableProperties, TrendingUp, Wallet, type LucideIcon } from 'lucide-react';
import { useCallback, useMemo, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import type { TFunction } from 'i18next';
import { BarChart, ChartFrame, formatCategory, KpiCard, LineChart, PieChart, TableWidget } from '../../../design-system/charts';
import { TargetBadge } from '../targets/TargetBadge';
import { errorMessage } from '../../../platform/http/errorMessage';
import { http } from '../../../platform/http/client';
import { agingBucketLabel, shortCompanyName } from '../../../platform/format';
import { useProjectOptions } from '../api';
import type { Dataset, ResultColumn } from '../studio';
import { downloadWidgetCsv, useWidgetData, useWidgetPreview, type DashFilter, type DashFilterKind, type Visual, type WidgetData,
  type Widget, type WidgetInput, type WidgetType } from './api';
import { toCategoryData, toKpiWithComparison, toSlices, toTable, withResultLabels, type LabelFn } from './transform';

type MyLegalEntity = { id: number; legalEntityCode: string; legalName: string; shortName: string | null };
export function useMyLegalEntities() {
  return useQuery({ queryKey: ['core', 'me', 'legal-entities'], queryFn: () => http.get<MyLegalEntity[]>('/core/me/legal-entities'), staleTime: 3600_000 });
}

/**
 * Names of budget cost codes ("MKT" → "Marketing & bán hàng"), read from the approved project budgets – the only place the business names them.
 * Without budget access the codes stay as they are.
 */
function useCostCodeNames() {
  return useQuery({
    queryKey: ['bud', 'cost-code-names'], staleTime: 3600_000, retry: false,
    queryFn: async ({ signal }) => {
      const list = await http.get<{ id: number; status: string }[]>('/bud/budgets', undefined, signal);
      const details = await Promise.all(list.filter((b) => b.status === 'APPROVED')
        .map((b) => http.get<{ lines: { costCode: string; description: string }[] }>(`/bud/budgets/${b.id}`, undefined, signal)));
      const names = new Map<string, string>();
      for (const d of details) for (const l of d.lines) if (!names.has(l.costCode)) names.set(l.costCode, l.description);
      return names;
    },
  });
}

/** Display labels: project and legal-entity names, budget cost-code names, Vietnamese labels of known status / channel codes, dd/MM/yyyy and T3/2026 for dates. */
export function useLabels(): LabelFn {
  const { t, i18n } = useTranslation();
  const projects = useProjectOptions();
  const les = useMyLegalEntities();
  const costs = useCostCodeNames();
  const pmap = useMemo(() => new Map((projects.data?.items ?? []).map((p) => [p.id, `${p.projectCode} – ${p.projectName}`])), [projects.data]);
  const lmap = useMemo(() => new Map((les.data ?? []).map((l) => [l.id, l.shortName ?? l.legalName])), [les.data]);
  return useCallback((c: ResultColumn, v: unknown) => {
    if (v === null || v === undefined) return '—';
    if (c.key === 'ProjectId') return pmap.get(Number(v)) ?? `#${String(v)}`;
    if (c.key === 'LegalEntityId') return lmap.get(Number(v)) ?? `#${String(v)}`;
    if (c.key === 'CostCode') return costs.data?.get(String(v)) ?? String(v);
    // legends and axes are narrow: "Công ty TNHH Thang máy …" reads as "Thang máy …"
    if (/(Supplier|Vendor|Contractor|Agency|Partner)Name$/.test(c.key)) return shortCompanyName(String(v));
    if (typeof v === 'boolean') return v ? t('dashboards.yes') : t('dashboards.no');
    if (c.type === 'DATE' || c.type === 'MONTH') return formatCategory(String(v));
    if (c.type === 'ID') return `#${String(v)}`;
    const key = `dashboards.value.${String(v)}`;
    return i18n.exists(key) ? t(key) : agingBucketLabel(String(v)) ?? String(v);
  }, [pmap, lmap, costs.data, t, i18n]);
}

/**
 * A KPI only notes the date range when it is the exception: the dashboard has a date filter but this widget's dataset ignores it ("Không theo bộ
 * lọc thời gian"). The range itself is shown once, in the dashboard filter bar, not repeated on every card.
 */
export function kpiScope(data: WidgetData, filter: DashFilter | undefined, t: TFunction): string | undefined {
  if (!filter || !(filter.from || filter.to)) return undefined;
  return data.appliedFilters.includes('DATE') ? undefined : t('dashboards.scopeNotFiltered');
}

const sameJson = (a: unknown, b: unknown) => JSON.stringify(a) === JSON.stringify(b);
/**
 * The KPI on the same dashboard that this KPI is a part of, if any: same dataset, the same additive measure (count / sum), no grouping, the same
 * dashboard filters, and its conditions a strict subset of this one's (e.g. "Đang mở bán" = INVENTORY count where SalesStatus = AVAILABLE is part
 * of "Tổng sản phẩm" = INVENTORY count). The share is then a real ratio of two numbers the dashboard already shows; nothing is estimated.
 */
export function shareBase(w: Widget, all: readonly Widget[]): Widget | null {
  const d = w.definition;
  if (w.type !== 'KPI' || !w.dataset || !d || d.dimensions.length > 0 || d.measures.length !== 1 || d.filters.length === 0) return null;
  if (!['count', 'count_distinct', 'sum'].includes(d.measures[0]!.agg)) return null;
  const candidates = all.filter((b) => b.id !== w.id && b.type === 'KPI' && b.accessible && b.dataset === w.dataset && b.definition
    && b.definition.dimensions.length === 0 && sameJson(b.definition.measures, d.measures) && sameJson([...b.filters].sort(), [...w.filters].sort())
    && b.definition.filters.length < d.filters.length && b.definition.filters.every((f) => d.filters.some((g) => sameJson(f, g))));
  return candidates.sort((a, b) => b.definition!.filters.length - a.definition!.filters.length)[0] ?? null;
}

/** The chart for a widget's data (no frame). */
export function WidgetBody({ type, title, data, label: baseLabel, datasets, filter, share, note }: { type: WidgetType; title: string; data: WidgetData; label: LabelFn;
  datasets?: Dataset[]; filter?: DashFilter; share?: { of: number | null; label: string }; note?: string }) {
  const { t } = useTranslation();
  const { result, visual } = data;
  const label = useMemo(() => withResultLabels(baseLabel, result), [baseLabel, result]);
  const order = useMemo(() => {
    const ds = datasets?.find((d) => d.code === result.dataset);
    return visual.series ? ds?.columns.find((c) => c.key === visual.series)?.values ?? null : null;
  }, [datasets, result.dataset, visual.series]);
  switch (type) {
    case 'KPI': {
      const k = toKpiWithComparison(result, visual, data.comparison);
      return (
        <div className="flex h-full flex-col">
          <div className="min-h-0 flex-1"><KpiCard {...k} goodWhen={visual.goodWhen} previous={k.previous} scope={kpiScope(data, filter, t)} share={share} note={note} /></div>
          <TargetBadge target={data.target} unit={k.unit} />
        </div>
      );
    }
    case 'BAR': return <BarChart data={toCategoryData(result, visual, label, order)} orientation={visual.orientation} stacked={visual.stacked} title={title} />;
    case 'LINE': return <LineChart data={toCategoryData(result, visual, label, order)} area={visual.area} stacked={visual.stacked} title={title} />;
    case 'PIE': { const s = toSlices(result, visual, label); return <PieChart items={s.items} unit={s.unit} donut={visual.donut} title={title} />; }
    default: { const tb = toTable(result, label); return <TableWidget columns={tb.columns} rows={tb.rows} caption={title} />; }
  }
}

type CardProps = {
  title: string; type: WidgetType; query: { data?: WidgetData; isPending: boolean; isFetching: boolean; error: unknown; refetch: () => unknown };
  label: LabelFn; datasets?: Dataset[]; subtitle?: string; onExport?: () => Promise<void>; controls?: ReactNode; inaccessible?: boolean;
  filter?: DashFilter; share?: { of: number | null; label: string };
};

const TYPE_ICON: Record<WidgetType, LucideIcon> = { KPI: TrendingUp, BAR: ChartColumn, LINE: ChartLine, PIE: ChartPie, TABLE: TableProperties };
// touch screens: the 28px icon keeps its look, an invisible ::after grows the hit area to 44px (the row spaces them so areas barely touch)
const iconBtn = "relative rounded-md p-1.5 [@media(pointer:coarse)]:after:absolute [@media(pointer:coarse)]:after:-inset-2 [@media(pointer:coarse)]:after:content-[''] text-ink-subtle transition-colors duration-150 hover:bg-surface-2 hover:text-ink focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary";

/** Card around a widget: title, ignored-filter note, table-view toggle (every chart has one), CSV export, loading / error / empty states. */
export function WidgetCard({ title, type, query, label, datasets, subtitle, onExport, controls, inaccessible, filter, share }: CardProps) {
  const { t } = useTranslation();
  const [table, setTable] = useState(false);
  const [exportError, setExportError] = useState<unknown>(null);
  const data = query.data;
  const ignored = (data?.ignoredFilters ?? []) as DashFilterKind[];
  const empty = !!data && data.result.rowCount === 0;
  // KPI tiles get an icon chip: a wallet for money, otherwise the widget kind; the chip carries no data, the title names the measure
  // a KPI names its source in the card footer, where there is room for it, instead of a truncated line under the title
  const headSubtitle = type === 'KPI' ? undefined : subtitle;
  const Chip = type === 'KPI' && data && data.result.columns.some((c) => c.type === 'MONEY') ? Wallet : TYPE_ICON[type] ?? ChartColumn;
  return (
    <section className="lb-card flex h-full min-h-0 flex-col rounded-xl border border-line bg-surface" aria-label={title}>
      <header className="flex items-start justify-between gap-2 px-4 pt-3">
        <div className="flex min-w-0 items-start gap-2.5">
          {type === 'KPI' && (
            <span aria-hidden className="mt-0.5 flex h-7 w-7 shrink-0 items-center justify-center rounded-lg bg-primary-soft text-primary-dark ring-1 ring-inset ring-line">
              <Chip className="h-3.5 w-3.5" />
            </span>
          )}
          <div className="min-w-0">
          <h3 className="line-clamp-2 text-sm font-semibold leading-snug text-ink" title={title}>{title}</h3>
          {(headSubtitle || ignored.length > 0 || data?.result.truncated || (data?.comparison && data.comparison.status !== 'OK')) && (
            <p className="truncate text-xs text-ink-subtle">
              {[headSubtitle, ignored.length > 0 && t('dashboards.ignored', { list: ignored.map((f) => t(`dashboards.filter.${f}`)).join(', ') }),
                data?.result.truncated && t('dashboards.truncated', { n: data.result.limit }),
                data?.comparison && data.comparison.status !== 'OK' && t(`dashboards.compare.${data.comparison.status}`)].filter(Boolean).join(' · ')}
            </p>
          )}
          </div>
        </div>
        <div className="flex shrink-0 items-center gap-0.5 [@media(pointer:coarse)]:gap-3">
          {type !== 'TABLE' && type !== 'KPI' && data && !empty && (
            <button type="button" className={iconBtn} aria-pressed={table}
              aria-label={table ? t('dashboards.showChart') : t('dashboards.showTable')} title={table ? t('dashboards.showChart') : t('dashboards.showTable')}
              onClick={() => setTable((v) => !v)}>
              {table ? <BarChart3 className="h-4 w-4" aria-hidden /> : <Table2 className="h-4 w-4" aria-hidden />}
            </button>
          )}
          {onExport && data && (
            <button type="button" className={iconBtn} aria-label={t('dashboards.exportCsv')} title={t('dashboards.exportCsv')}
              onClick={() => { setExportError(null); onExport().catch(setExportError); }}>
              <Download className="h-4 w-4" aria-hidden />
            </button>
          )}
          {controls}
        </div>
      </header>
      {exportError !== null && <p role="alert" className="px-3 text-xs text-danger-fg">{errorMessage(exportError)}</p>}
      <div className="min-h-0 flex-1 px-4 pb-3 pt-2">
        {inaccessible ? (
          <ChartFrame error={new Error('noAccess')} errorText={() => t('dashboards.noAccess')}>{null}</ChartFrame>
        ) : (
          <ChartFrame loading={query.isPending && !data} error={!data ? query.error : null} empty={empty} refetching={query.isFetching && !!data}
            onRetry={() => void query.refetch()} errorText={errorMessage}>
            {data && (table ? (() => { const tb = toTable(data.result, withResultLabels(label, data.result)); return <TableWidget columns={tb.columns} rows={tb.rows} caption={title} />; })()
              : <WidgetBody type={type} title={title} data={data} label={label} datasets={datasets} filter={filter} share={share} note={type === 'KPI' ? subtitle : undefined} />)}
          </ChartFrame>
        )}
      </div>
    </section>
  );
}

/** A stored widget in view mode: data from the server for this viewer, auto-refreshed. */
export function SavedWidget({ dashboardId, widget, filter, refreshMs, label, datasets, canExport, subtitle, base }: {
  dashboardId: number; widget: { id: number; title: string; type: WidgetType; accessible: boolean }; filter: DashFilter; refreshMs: number | false;
  label: LabelFn; datasets?: Dataset[]; canExport: boolean; subtitle?: string;
  /** see {@link shareBase}: its data is the same query the base tile runs, so this costs no extra request */
  base?: { id: number; title: string } | null }) {
  const q = useWidgetData(dashboardId, widget.id, filter, refreshMs, widget.accessible);
  const bq = useWidgetData(dashboardId, base?.id ?? 0, filter, refreshMs, !!base && widget.accessible);
  const share = base && bq.data ? { of: toKpiWithComparison(bq.data.result, bq.data.visual, bq.data.comparison).value, label: base.title } : undefined;
  return (
    <WidgetCard title={widget.title} type={widget.type} query={q} label={label} datasets={datasets} subtitle={subtitle} inaccessible={!widget.accessible} filter={filter} share={share}
      onExport={canExport ? () => downloadWidgetCsv(dashboardId, widget.id, filter, widget.title) : undefined} />
  );
}

/** A widget being edited: live preview through the server (same validation and scope as a save). */
export function PreviewWidget({ input, filter, label, datasets, controls }: { input: WidgetInput; filter: DashFilter; label: LabelFn;
  datasets?: Dataset[]; controls?: ReactNode }) {
  const q = useWidgetPreview(input, filter);
  return <WidgetCard title={input.title} type={input.type} query={q} label={label} datasets={datasets} controls={controls} filter={filter} />;
}

export type { Visual };
