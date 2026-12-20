import { X } from 'lucide-react';
import { useEffect, useMemo, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, cx, dialogOverlayCls } from '../../../design-system';
import { filterValue, type Agg, type Dataset, type FilterOp, type Measure, type SavedReport, type StudioQuery } from '../studio';
import { WIDGET_TYPES, type DashFilter, type Visual, type WidgetInput, type WidgetType } from './api';
import { PreviewWidget } from './widgets';
import type { LabelFn } from './transform';
import { useCan } from '../../../platform/permissions/useCan';
import { useTargetMetrics } from '../targets/api';

const input = 'rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm';
type FilterRow = { column: string; op: FilterOp; raw: string; raw2: string };
export const DEFAULT_SIZE: Record<WidgetType, { w: number; h: number }> = { KPI: { w: 3, h: 2 }, BAR: { w: 6, h: 4 }, LINE: { w: 6, h: 4 },
  PIE: { w: 4, h: 4 }, TABLE: { w: 6, h: 4 } };

const rowsOf = (q: StudioQuery | null): FilterRow[] => (q?.filters ?? []).map((f) => {
  const v = f.value;
  if (f.op === 'between' && Array.isArray(v)) return { column: f.column, op: f.op, raw: String(v[0] ?? ''), raw2: String(v[1] ?? '') };
  if (f.op === 'in' && Array.isArray(v)) return { column: f.column, op: f.op, raw: v.join(','), raw2: '' };
  return { column: f.column, op: f.op, raw: String(v ?? ''), raw2: '' };
});

/**
 * Add / edit one widget: source (a dataset of the studio or a saved report) → fields → chart type and options → live preview from the server.
 * The server validates everything again on save (whitelisted columns, visual config, grid).
 */
export function WidgetEditor({ initial, datasets, reports, filter, label, onSave, onClose }: {
  initial: WidgetInput | null; datasets: Dataset[]; reports: SavedReport[]; filter: DashFilter; label: LabelFn;
  onSave: (w: WidgetInput) => void; onClose: () => void }) {
  const { t } = useTranslation();
  const ref = useRef<HTMLDivElement>(null);
  const [title, setTitle] = useState(initial?.title ?? '');
  const [type, setType] = useState<WidgetType>(initial?.type ?? 'BAR');
  const [source, setSource] = useState<'DATASET' | 'REPORT'>(initial?.savedReportId ? 'REPORT' : 'DATASET');
  const [reportId, setReportId] = useState<number | null>(initial?.savedReportId ?? reports[0]?.id ?? null);
  const [dataset, setDataset] = useState(initial?.query?.dataset ?? datasets[0]?.code ?? '');
  const [dims, setDims] = useState<string[]>(initial?.query?.dimensions ?? []);
  const [measures, setMeasures] = useState<Measure[]>(initial?.query?.measures ?? []);
  const [rows, setRows] = useState<FilterRow[]>(rowsOf(initial?.query ?? null));
  const [visual, setVisual] = useState<Partial<Visual>>(initial?.visual ?? {});
  const ds = datasets.find((d) => d.code === dataset);

  useEffect(() => {
    ref.current?.querySelector<HTMLElement>('input, select, button')?.focus();
    const onKey = (e: KeyboardEvent) => e.key === 'Escape' && onClose();
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [onClose]);

  const built: WidgetInput | null = useMemo(() => {
    const size = initial ? { w: initial.w, h: initial.h } : DEFAULT_SIZE[type];
    const pos = { x: initial?.x ?? 0, y: initial?.y ?? 0, ...size };
    const name = title.trim() || t(`dashboards.type.${type}`);
    let dimensions: string[];
    let query: StudioQuery | null = null;
    if (source === 'REPORT') {
      if (reportId === null) return null;
      dimensions = reports.find((r) => r.id === reportId)?.definition.dimensions ?? [];
    } else {
      if (!ds) return null;
      const filters = rows.flatMap((r) => {
        const col = ds.columns.find((c) => c.key === r.column);
        const value = col ? filterValue(col.type, r.op, r.raw, r.raw2) : null;
        return value === null ? [] : [{ column: r.column, op: r.op, value }];
      });
      dimensions = dims;
      query = { dataset, dimensions: dims, measures, filters, sort: [], limit: 1000 };
    }
    const chart = type === 'BAR' || type === 'LINE';
    const v: Partial<Visual> = {
      x: chart || type === 'PIE' ? dimensions[0] ?? null : null,
      series: chart ? dimensions[1] ?? null : null,
      orientation: type === 'BAR' ? visual.orientation ?? 'VERTICAL' : undefined,
      stacked: chart ? visual.stacked ?? false : undefined,
      area: type === 'LINE' ? visual.area ?? false : undefined,
      donut: type === 'PIE' ? visual.donut ?? false : undefined,
      goodWhen: type === 'KPI' ? visual.goodWhen ?? 'UP' : undefined,
      // ADR-084: previous period of the same length – a single-number KPI only (the server rejects it with a dimension)
      comparePrevious: type === 'KPI' && dimensions.length === 0 ? visual.comparePrevious ?? false : undefined,
      // ADR-102: vs the approved target of a dictionary metric of the same dataset – single-number KPI only
      targetMetric: type === 'KPI' && dimensions.length === 0 ? visual.targetMetric || undefined : undefined,
      dateColumn: visual.dateColumn ?? null,
    };
    return { title: name, type, savedReportId: source === 'REPORT' ? reportId : null, query, visual: v, ...pos };
  }, [initial, type, title, source, reportId, reports, ds, rows, dims, dataset, measures, visual, t]);

  // live preview, debounced
  const [preview, setPreview] = useState<WidgetInput | null>(built);
  useEffect(() => { const h = setTimeout(() => setPreview(built), 400); return () => clearTimeout(h); }, [built]);
  const ready = source === 'REPORT' ? reportId !== null : dims.length + measures.length > 0;

  const toggleDim = (k: string) => setDims((d) => (d.includes(k) ? d.filter((x) => x !== k) : [...d, k]));
  const toggleMeasure = (column: string, agg: Agg) => setMeasures((ms) => (ms.some((m) => m.column === column && m.agg === agg)
    ? ms.filter((m) => !(m.column === column && m.agg === agg)) : [...ms, { column, agg }]));
  const dateCols = ds?.columns.filter((c) => c.type === 'DATE' && !c.customEntity) ?? [];
  const canTargets = useCan('rpt.target.view');
  const targetMetrics = (useTargetMetrics(canTargets).data ?? []).filter((m) => m.dataset === (source === 'DATASET' ? dataset : null));

  return (
    <div className={cx(dialogOverlayCls, 'items-start')}>
      <div ref={ref} role="dialog" aria-modal="true" aria-label={initial ? t('dashboards.editWidget') : t('dashboards.addWidget')}
        className="w-full max-w-5xl rounded-lg border border-line bg-surface shadow-xl">
        <header className="flex items-center justify-between border-b border-line px-4 py-2.5">
          <h2 className="text-sm font-semibold">{initial ? t('dashboards.editWidget') : t('dashboards.addWidget')}</h2>
          <button aria-label={t('app.close')} onClick={onClose} className="rounded p-1 text-ink-muted hover:bg-surface-2"><X className="h-4 w-4" aria-hidden /></button>
        </header>
        <div className="grid gap-4 p-4 lg:grid-cols-[minmax(0,1fr)_minmax(0,1.2fr)]">
          <div className="flex flex-col gap-3 text-sm">
            <label className="flex flex-col gap-1"><span className="font-medium">{t('dashboards.widgetTitle')}</span>
              <input className={input} value={title} maxLength={200} onChange={(e) => setTitle(e.target.value)} placeholder={t(`dashboards.type.${type}`)} /></label>

            <fieldset className="flex flex-col gap-1">
              <legend className="mb-1 font-medium">{t('dashboards.source')}</legend>
              <div className="flex gap-3">
                <label className="flex items-center gap-1"><input type="radio" checked={source === 'DATASET'} onChange={() => setSource('DATASET')} />{t('dashboards.fromDataset')}</label>
                <label className="flex items-center gap-1"><input type="radio" checked={source === 'REPORT'} disabled={reports.length === 0}
                  onChange={() => setSource('REPORT')} />{t('dashboards.fromReport')}</label>
              </div>
            </fieldset>

            {source === 'REPORT' ? (
              <label className="flex flex-col gap-1"><span className="font-medium">{t('dashboards.savedReport')}</span>
                <select className={input} value={reportId ?? ''} onChange={(e) => setReportId(Number(e.target.value))}>
                  {reports.map((r) => <option key={r.id} value={r.id}>{r.name} · {r.datasetName}{r.visibility === 'PRIVATE' ? ` (${t('dashboards.private')})` : ''}</option>)}
                </select>
                <span className="text-xs text-ink-muted">{t('dashboards.reportHint')}</span>
              </label>
            ) : (
              <>
                <label className="flex flex-col gap-1"><span className="font-medium">{t('dashboards.dataset')}</span>
                  <select className={input} value={dataset} onChange={(e) => { setDataset(e.target.value); setDims([]); setMeasures([]); setRows([]); setVisual((v) => ({ ...v, dateColumn: null })); }}>
                    {datasets.map((d) => <option key={d.code} value={d.code}>{d.name}</option>)}
                  </select>
                </label>
                {ds && (
                  <>
                    <div>
                      <div className="font-medium">{t('dashboards.dimensions')}</div>
                      <p className="text-xs text-ink-muted">{t('dashboards.dimensionsHint')}</p>
                      <div className="mt-1 flex flex-wrap gap-x-3 gap-y-1">
                        {ds.columns.filter((c) => c.dimension).map((c) => (
                          <label key={c.key} className="flex items-center gap-1">
                            <input type="checkbox" checked={dims.includes(c.key)} onChange={() => toggleDim(c.key)} />
                            {c.label}{dims.includes(c.key) && <span className="text-[11px] text-ink-subtle">({dims.indexOf(c.key) + 1})</span>}
                          </label>
                        ))}
                      </div>
                    </div>
                    <div>
                      <div className="font-medium">{t('dashboards.measures')}</div>
                      {ds.columns.filter((c) => c.aggregations.length > 0).map((c) => (
                        <div key={c.key} className="flex flex-wrap items-center gap-2">
                          <span className="min-w-36">{c.label}</span>
                          {c.aggregations.map((a) => (
                            <label key={a} className="flex items-center gap-1 text-xs">
                              <input type="checkbox" checked={measures.some((m) => m.column === c.key && m.agg === a)} onChange={() => toggleMeasure(c.key, a)} />
                              {t(`dashboards.agg.${a}`)}
                            </label>
                          ))}
                        </div>
                      ))}
                    </div>
                    <div>
                      <div className="flex items-center justify-between">
                        <span className="font-medium">{t('dashboards.widgetFilters')}</span>
                        <Button variant="ghost" onClick={() => {
                          const c = ds.columns[0]!;
                          setRows((r) => [...r, { column: c.key, op: c.filterOps[0]!, raw: '', raw2: '' }]);
                        }}>{t('dashboards.addFilter')}</Button>
                      </div>
                      {rows.map((r, i) => {
                        const col = ds.columns.find((c) => c.key === r.column);
                        const set = (p: Partial<FilterRow>) => setRows((rs) => rs.map((x, j) => (j === i ? { ...x, ...p } : x)));
                        return (
                          <div key={i} className="mt-1 flex flex-wrap items-center gap-1">
                            <select aria-label={t('dashboards.filterColumn')} className={input} value={r.column} onChange={(e) => {
                              const c = ds.columns.find((x) => x.key === e.target.value)!;
                              set({ column: c.key, op: c.filterOps[0]!, raw: '', raw2: '' });
                            }}>{ds.columns.map((c) => <option key={c.key} value={c.key}>{c.label}</option>)}</select>
                            <select aria-label={t('dashboards.filterOp')} className={input} value={r.op} onChange={(e) => set({ op: e.target.value as FilterOp })}>
                              {col?.filterOps.map((o) => <option key={o} value={o}>{t(`dashboards.op.${o}`)}</option>)}
                            </select>
                            {col?.values && r.op === 'eq' ? (
                              <select aria-label={t('dashboards.filterValue')} className={input} value={r.raw} onChange={(e) => set({ raw: e.target.value })}>
                                <option value="" />
                                {col.values.map((v) => <option key={v} value={v}>{label({ key: col.key, label: col.label, type: col.type, kind: 'DIMENSION' }, v)}</option>)}
                              </select>
                            ) : (
                              <input aria-label={t('dashboards.filterValue')} className={`${input} w-32`} value={r.raw} onChange={(e) => set({ raw: e.target.value })}
                                placeholder={r.op === 'in' ? 'A,B' : col?.type === 'DATE' ? 'yyyy-MM-dd' : col?.type === 'MONTH' ? 'yyyy-MM' : ''} />
                            )}
                            {r.op === 'between' && <input aria-label={t('dashboards.filterValue2')} className={`${input} w-32`} value={r.raw2} onChange={(e) => set({ raw2: e.target.value })} />}
                            <button type="button" aria-label={t('dashboards.removeFilter')} className="rounded p-1 text-ink-muted hover:bg-surface-2"
                              onClick={() => setRows((rs) => rs.filter((_, j) => j !== i))}><X className="h-3.5 w-3.5" aria-hidden /></button>
                          </div>
                        );
                      })}
                    </div>
                  </>
                )}
              </>
            )}

            <fieldset>
              <legend className="mb-1 font-medium">{t('dashboards.chartType')}</legend>
              <div className="flex flex-wrap gap-1" role="radiogroup">
                {WIDGET_TYPES.map((w) => (
                  <button key={w} type="button" role="radio" aria-checked={type === w} onClick={() => setType(w)}
                    className={`rounded-md border px-2.5 py-1 text-xs ${type === w ? 'border-primary bg-primary-soft font-medium text-primary-dark' : 'border-line-strong hover:bg-surface-2'}`}>
                    {t(`dashboards.type.${w}`)}
                  </button>
                ))}
              </div>
              <p className="mt-1 text-xs text-ink-muted">{t(`dashboards.need.${type}`)}</p>
              <div className="mt-1 flex flex-wrap gap-3 text-xs">
                {type === 'BAR' && (
                  <label className="flex items-center gap-1"><input type="checkbox" checked={visual.orientation === 'HORIZONTAL'}
                    onChange={(e) => setVisual((v) => ({ ...v, orientation: e.target.checked ? 'HORIZONTAL' : 'VERTICAL' }))} />{t('dashboards.horizontal')}</label>
                )}
                {(type === 'BAR' || type === 'LINE') && (
                  <label className="flex items-center gap-1"><input type="checkbox" checked={!!visual.stacked}
                    onChange={(e) => setVisual((v) => ({ ...v, stacked: e.target.checked }))} />{t('dashboards.stacked')}</label>
                )}
                {type === 'LINE' && (
                  <label className="flex items-center gap-1"><input type="checkbox" checked={!!visual.area}
                    onChange={(e) => setVisual((v) => ({ ...v, area: e.target.checked }))} />{t('dashboards.area')}</label>
                )}
                {type === 'PIE' && (
                  <label className="flex items-center gap-1"><input type="checkbox" checked={!!visual.donut}
                    onChange={(e) => setVisual((v) => ({ ...v, donut: e.target.checked }))} />{t('dashboards.donut')}</label>
                )}
                {type === 'KPI' && (
                  <label className="flex items-center gap-1">{t('dashboards.goodWhen')}
                    <select className={input} value={visual.goodWhen ?? 'UP'} onChange={(e) => setVisual((v) => ({ ...v, goodWhen: e.target.value as 'UP' | 'DOWN' }))}>
                      <option value="UP">{t('dashboards.goodUp')}</option><option value="DOWN">{t('dashboards.goodDown')}</option>
                    </select></label>
                )}
                {type === 'KPI' && (
                  <label className="flex items-center gap-1" title={t('dashboards.comparePreviousHint')}><input type="checkbox" checked={!!visual.comparePrevious}
                    onChange={(e) => setVisual((v) => ({ ...v, comparePrevious: e.target.checked }))} />{t('dashboards.comparePrevious')}</label>
                )}
                {type === 'KPI' && dims.length === 0 && targetMetrics.length > 0 && (
                  <label className="flex items-center gap-1" title={t('targets.widgetHint')}>{t('targets.widgetMetric')}
                    <select className={input} value={visual.targetMetric ?? ''} onChange={(e) => setVisual((v) => ({ ...v, targetMetric: e.target.value || null }))}>
                      <option value="">{t('targets.none')}</option>
                      {targetMetrics.map((m) => <option key={m.code} value={m.code}>{m.name}</option>)}
                    </select></label>
                )}
                {source === 'DATASET' && dateCols.length > 1 && (
                  <label className="flex items-center gap-1">{t('dashboards.dateColumn')}
                    <select className={input} value={visual.dateColumn ?? ''} onChange={(e) => setVisual((v) => ({ ...v, dateColumn: e.target.value || null }))}>
                      <option value="">{t('dashboards.dateColumnAuto')}</option>
                      {dateCols.map((c) => <option key={c.key} value={c.key}>{c.label}</option>)}
                    </select></label>
                )}
              </div>
            </fieldset>
          </div>
          <div className="flex min-h-72 flex-col gap-2">
            <div className="text-xs font-medium text-ink-muted">{t('dashboards.preview')}</div>
            <div className="h-80">
              {ready && preview ? <PreviewWidget input={preview} filter={filter} label={label} datasets={datasets} />
                : <p className="rounded-lg border border-dashed border-line p-6 text-center text-sm text-ink-muted">{t('dashboards.previewHint')}</p>}
            </div>
          </div>
        </div>
        <footer className="flex justify-end gap-2 border-t border-line px-4 py-2.5">
          <Button onClick={onClose}>{t('dashboards.cancel')}</Button>
          <Button variant="primary" disabled={!ready || !built} onClick={() => built && onSave(built)}>{t('dashboards.applyWidget')}</Button>
        </footer>
      </div>
    </div>
  );
}
