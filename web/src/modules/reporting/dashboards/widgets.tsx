import { useQuery } from '@tanstack/react-query';
import { BarChart3, ChartColumn, ChartLine, ChartPie, Download, Table2, TableProperties, TrendingUp, Wallet, type LucideIcon } from 'lucide-react';
import { useCallback, useMemo, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import type { TFunction } from 'i18next';
import { BarChart, ChartFrame, formatCategory, KpiCard, LineChart, PieChart, TableWidget } from '../../../design-system/charts';
import { TargetBadge } from '../targets/TargetBadge';
import { errorMessage } from '../../../platform/http/errorMessage';
import { http } from '../../../platform/http/client';
import { useProjectOptions } from '../api';
import type { Dataset, ResultColumn } from '../studio';
import { downloadWidgetCsv, useWidgetData, useWidgetPreview, type DashFilter, type DashFilterKind, type Visual, type WidgetData,
  type WidgetInput, type WidgetType } from './api';
import { toCategoryData, toKpiWithComparison, toSlices, toTable, withResultLabels, type LabelFn } from './transform';

type MyLegalEntity = { id: number; legalEntityCode: string; legalName: string; shortName: string | null };
export function useMyLegalEntities() {
  return useQuery({ queryKey: ['core', 'me', 'legal-entities'], queryFn: () => http.get<MyLegalEntity[]>('/core/me/legal-entities'), staleTime: 3600_000 });
}

/** Display labels: project and legal-entity names, Vietnamese labels of known status / channel codes, dd/MM/yyyy and T3/2026 for dates. */
export function useLabels(): LabelFn {
  const { t, i18n } = useTranslation();
  const projects = useProjectOptions();
  const les = useMyLegalEntities();
  const pmap = useMemo(() => new Map((projects.data?.items ?? []).map((p) => [p.id, `${p.projectCode} – ${p.projectName}`])), [projects.data]);
  const lmap = useMemo(() => new Map((les.data ?? []).map((l) => [l.id, l.shortName ?? l.legalName])), [les.data]);
  return useCallback((c: ResultColumn, v: unknown) => {
    if (v === null || v === undefined) return '—';
    if (c.key === 'ProjectId') return pmap.get(Number(v)) ?? `#${String(v)}`;
    if (c.key === 'LegalEntityId') return lmap.get(Number(v)) ?? `#${String(v)}`;
    if (typeof v === 'boolean') return v ? t('dashboards.yes') : t('dashboards.no');
    if (c.type === 'DATE' || c.type === 'MONTH') return formatCategory(String(v));
    if (c.type === 'ID') return `#${String(v)}`;
    const key = `dashboards.value.${String(v)}`;
    return i18n.exists(key) ? t(key) : String(v);
  }, [pmap, lmap, t, i18n]);
}

const dmy = (d: string) => formatCategory(d.slice(0, 10));
/**
 * The dashboard date filter as it applies to a KPI: the range when the server applied it to this widget, otherwise "Bộ lọc thời gian: Toàn bộ"
 * (the note describes the dashboard filter only – a widget's own query conditions are not visible here).
 */
export function kpiScope(data: WidgetData, filter: DashFilter | undefined, t: TFunction): string | undefined {
  if (!filter) return undefined;   // outside a dashboard (studio preview) the query's own conditions define the range
  const applied = data.appliedFilters.includes('DATE') && (filter?.from || filter?.to);
  if (!applied) return t('dashboards.scopeAllTime');
  if (filter!.from && filter!.to) return `${dmy(filter!.from)} – ${dmy(filter!.to)}`;
  return filter!.from ? t('dashboards.scopeFrom', { d: dmy(filter!.from) }) : t('dashboards.scopeTo', { d: dmy(filter!.to!) });
}

/** The chart for a widget's data (no frame). */
export function WidgetBody({ type, title, data, label: baseLabel, datasets, filter }: { type: WidgetType; title: string; data: WidgetData; label: LabelFn;
  datasets?: Dataset[]; filter?: DashFilter }) {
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
          <div className="min-h-0 flex-1"><KpiCard {...k} goodWhen={visual.goodWhen} previous={k.previous} scope={kpiScope(data, filter, t)} /></div>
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
  filter?: DashFilter;
};

const TYPE_ICON: Record<WidgetType, LucideIcon> = { KPI: TrendingUp, BAR: ChartColumn, LINE: ChartLine, PIE: ChartPie, TABLE: TableProperties };
const iconBtn = 'rounded-md p-1.5 text-ink-subtle transition-colors duration-150 hover:bg-surface-2 hover:text-ink focus-visible:outline focus-visible:outline-2 focus-visible:outline-primary';

/** Card around a widget: title, ignored-filter note, table-view toggle (every chart has one), CSV export, loading / error / empty states. */
export function WidgetCard({ title, type, query, label, datasets, subtitle, onExport, controls, inaccessible, filter }: CardProps) {
  const { t } = useTranslation();
  const [table, setTable] = useState(false);
  const [exportError, setExportError] = useState<unknown>(null);
  const data = query.data;
  const ignored = (data?.ignoredFilters ?? []) as DashFilterKind[];
  const empty = !!data && data.result.rowCount === 0;
  // KPI tiles get an icon chip: a wallet for money, otherwise the widget kind; the chip carries no data, the title names the measure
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
          <h3 className="truncate text-sm font-semibold text-ink" title={title}>{title}</h3>
          {(subtitle || ignored.length > 0 || data?.result.truncated || (data?.comparison && data.comparison.status !== 'OK')) && (
            <p className="truncate text-xs text-ink-subtle">
              {[subtitle, ignored.length > 0 && t('dashboards.ignored', { list: ignored.map((f) => t(`dashboards.filter.${f}`)).join(', ') }),
                data?.result.truncated && t('dashboards.truncated', { n: data.result.limit }),
                data?.comparison && data.comparison.status !== 'OK' && t(`dashboards.compare.${data.comparison.status}`)].filter(Boolean).join(' · ')}
            </p>
          )}
          </div>
        </div>
        <div className="flex shrink-0 items-center gap-0.5">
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
              : <WidgetBody type={type} title={title} data={data} label={label} datasets={datasets} filter={filter} />)}
          </ChartFrame>
        )}
      </div>
    </section>
  );
}

/** A stored widget in view mode: data from the server for this viewer, auto-refreshed. */
export function SavedWidget({ dashboardId, widget, filter, refreshMs, label, datasets, canExport, subtitle }: {
  dashboardId: number; widget: { id: number; title: string; type: WidgetType; accessible: boolean }; filter: DashFilter; refreshMs: number | false;
  label: LabelFn; datasets?: Dataset[]; canExport: boolean; subtitle?: string }) {
  const q = useWidgetData(dashboardId, widget.id, filter, refreshMs, widget.accessible);
  return (
    <WidgetCard title={widget.title} type={widget.type} query={q} label={label} datasets={datasets} subtitle={subtitle} inaccessible={!widget.accessible} filter={filter}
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
