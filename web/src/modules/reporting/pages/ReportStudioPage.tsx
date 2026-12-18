import { useEffect, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, Dialog, EmptyState, ErrorState, Field, Loading, PageHeader } from '../../../design-system';
import { errorMessage } from '../../../platform/http/errorMessage';
import { useCan } from '../../../platform/permissions/useCan';
import { useProjectOptions } from '../api';
import {
  barData, downloadReportCsv, filterValue, MAX_LIMIT, measureKey, pruneSort, useCreateReport, useDatasets, useDeleteReport, useRunQuery,
  useSavedReports, useUpdateReport, type Agg, type Dataset, type FilterOp, type SavedReport, type StudioQuery, type StudioResult,
} from '../studio';

const input = 'rounded border border-line bg-surface px-2 py-1.5 text-sm';
type FilterRow = { column: string; op: FilterOp; raw: string; raw2: string };
const emptyQuery = (dataset: string): StudioQuery => ({ dataset, dimensions: [], measures: [], filters: [], sort: [], limit: 1000 });

/** Rebuilds the editable filter rows from a saved definition. */
const toRows = (q: StudioQuery): FilterRow[] => q.filters.map((f) => {
  const v = f.value;
  if (f.op === 'between' && Array.isArray(v)) return { column: f.column, op: f.op, raw: String(v[0] ?? ''), raw2: String(v[1] ?? '') };
  if (f.op === 'in' && Array.isArray(v)) return { column: f.column, op: f.op, raw: v.join(','), raw2: '' };
  return { column: f.column, op: f.op, raw: String(v ?? ''), raw2: '' };
});

/** "Báo cáo tự thiết kế" (M19 slice 1, ADR-073): pick a dataset, dimensions, measures and filters; preview, save, export CSV. */
export function ReportStudioPage() {
  const { t } = useTranslation();
  const manage = useCan('rpt.report.manage');
  const canExport = useCan('rpt.report.export');
  const datasets = useDatasets();
  const saved = useSavedReports();
  const projects = useProjectOptions();
  const run = useRunQuery();
  const del = useDeleteReport();
  const [query, setQuery] = useState<StudioQuery | null>(null);
  const [rows, setRows] = useState<FilterRow[]>([]);
  const [opened, setOpened] = useState<SavedReport | null>(null);
  const [saving, setSaving] = useState(false);
  const [exportError, setExportError] = useState<unknown>(null);

  const list = datasets.data ?? [];
  useEffect(() => {
    if (!query && list.length > 0) setQuery(emptyQuery(list[0]!.code));
  }, [list, query]);
  const ds: Dataset | undefined = list.find((d) => d.code === query?.dataset);
  const projectName = useMemo(() => new Map((projects.data?.items ?? []).map((p) => [p.id, `${p.projectCode} – ${p.projectName}`])), [projects.data]);

  if (datasets.isPending) return <Loading />;
  if (datasets.isError) return <ErrorState error={datasets.error} onRetry={() => void datasets.refetch()} />;

  const full = (): StudioQuery | null => {
    if (!query || !ds) return null;
    const filters = rows.flatMap((r) => {
      const col = ds.columns.find((c) => c.key === r.column);
      const value = col ? filterValue(col.type, r.op, r.raw, r.raw2) : null;
      return value === null ? [] : [{ column: r.column, op: r.op, value }];
    });
    return { ...query, filters };
  };
  const set = (q: StudioQuery) => setQuery(pruneSort(q));
  const toggleDim = (key: string) => query && set({ ...query, dimensions: query.dimensions.includes(key)
    ? query.dimensions.filter((k) => k !== key) : [...query.dimensions, key] });
  const toggleMeasure = (column: string, agg: Agg) => query && set({ ...query, measures: query.measures.some((m) => m.column === column && m.agg === agg)
    ? query.measures.filter((m) => !(m.column === column && m.agg === agg)) : [...query.measures, { column, agg }] });
  const open = (r: SavedReport) => {
    const q = { dataset: r.dataset, ...r.definition };
    setQuery(q);
    setRows(toRows(q));
    setOpened(r);
    run.mutate(q);
  };
  const cell = (col: StudioResult['columns'][number], v: unknown) => {
    if (v === null || v === undefined) return '—';
    if (col.key === 'ProjectId' && typeof v === 'number') return projectName.get(v) ?? `#${v}`;
    if (typeof v === 'boolean') return v ? t('reportStudio.yes') : t('reportStudio.no');
    if (typeof v === 'number') return new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 2 }).format(v);
    return String(v);
  };
  const result = run.data;
  const bars = result ? barData(result, (v) => cell(result.columns[0]!, v)) : null;

  return (
    <>
      <PageHeader title={t('reportStudio.title')} />
      <p className="mb-3 text-sm text-ink-muted">{t('reportStudio.hint')}</p>
      {list.length === 0 ? <EmptyState>{t('reportStudio.noDataset')}</EmptyState> : query && ds && (
        <div className="grid gap-4 lg:grid-cols-[1fr_2fr]">
          <div className="flex flex-col gap-4">
            <Card title={t('reportStudio.design')}>
              <label className="mb-1 block text-sm font-medium" htmlFor="rs-dataset">{t('reportStudio.dataset')}</label>
              <select id="rs-dataset" className={`${input} w-full`} value={query.dataset} onChange={(e) => {
                setQuery(emptyQuery(e.target.value)); setRows([]); setOpened(null); run.reset();
              }}>
                {list.map((d) => <option key={d.code} value={d.code}>{d.name}</option>)}
              </select>
              <p className="mt-1 text-xs text-ink-muted">{ds.description}</p>

              <h3 className="mt-3 text-sm font-medium">{t('reportStudio.dimensions')}</h3>
              <div className="flex flex-wrap gap-x-3 gap-y-1">
                {ds.columns.filter((c) => c.dimension).map((c) => (
                  <label key={c.key} className="flex items-center gap-1 text-sm">
                    <input type="checkbox" checked={query.dimensions.includes(c.key)} onChange={() => toggleDim(c.key)} />{c.label}
                  </label>
                ))}
              </div>

              <h3 className="mt-3 text-sm font-medium">{t('reportStudio.measures')}</h3>
              <div className="flex flex-col gap-1">
                {ds.columns.filter((c) => c.aggregations.length > 0).map((c) => (
                  <div key={c.key} className="flex flex-wrap items-center gap-2 text-sm">
                    <span className="min-w-36">{c.label}</span>
                    {c.aggregations.map((a) => (
                      <label key={a} className="flex items-center gap-1">
                        <input type="checkbox" checked={query.measures.some((m) => m.column === c.key && m.agg === a)} onChange={() => toggleMeasure(c.key, a)} />
                        {t(`reportStudio.agg.${a}`)}
                      </label>
                    ))}
                  </div>
                ))}
              </div>

              <h3 className="mt-3 text-sm font-medium">{t('reportStudio.filters')}</h3>
              {rows.map((r, i) => {
                const col = ds.columns.find((c) => c.key === r.column) ?? ds.columns[0]!;
                const upd = (p: Partial<FilterRow>) => setRows(rows.map((x, j) => (j === i ? { ...x, ...p } : x)));
                const kind = col.type === 'DATE' ? 'date' : col.type === 'MONTH' ? 'month' : ['ID', 'MONEY', 'NUMBER'].includes(col.type) ? 'number' : 'text';
                return (
                  <div key={i} className="mb-1 flex flex-wrap items-center gap-1">
                    <select aria-label={t('reportStudio.filterColumn')} className={input} value={r.column} onChange={(e) => {
                      const c = ds.columns.find((x) => x.key === e.target.value)!;
                      upd({ column: c.key, op: c.filterOps[0]!, raw: '', raw2: '' });
                    }}>
                      {ds.columns.filter((c) => c.key !== 'Id').map((c) => <option key={c.key} value={c.key}>{c.label}</option>)}
                    </select>
                    <select aria-label={t('reportStudio.filterOp')} className={input} value={r.op} onChange={(e) => upd({ op: e.target.value as FilterOp })}>
                      {col.filterOps.map((o) => <option key={o} value={o}>{t(`reportStudio.op.${o}`)}</option>)}
                    </select>
                    {col.type === 'BOOL' ? (
                      <select aria-label={t('reportStudio.filterValue')} className={input} value={r.raw} onChange={(e) => upd({ raw: e.target.value })}>
                        <option value="" /><option value="true">{t('reportStudio.yes')}</option><option value="false">{t('reportStudio.no')}</option>
                      </select>
                    ) : col.values && r.op === 'eq' ? (
                      <select aria-label={t('reportStudio.filterValue')} className={input} value={r.raw} onChange={(e) => upd({ raw: e.target.value })}>
                        <option value="" />{col.values.map((v) => <option key={v} value={v}>{v}</option>)}
                      </select>
                    ) : col.key === 'ProjectId' && r.op === 'eq' ? (
                      <select aria-label={t('reportStudio.filterValue')} className={input} value={r.raw} onChange={(e) => upd({ raw: e.target.value })}>
                        <option value="" />{(projects.data?.items ?? []).map((p) => <option key={p.id} value={p.id}>{p.projectCode} – {p.projectName}</option>)}
                      </select>
                    ) : (
                      <input aria-label={t('reportStudio.filterValue')} className={input} type={r.op === 'in' || r.op === 'contains' ? 'text' : kind}
                        placeholder={r.op === 'in' ? t('reportStudio.inHint') : undefined} value={r.raw} onChange={(e) => upd({ raw: e.target.value })} />
                    )}
                    {r.op === 'between' && <input aria-label={t('reportStudio.filterValueTo')} className={input} type={kind} value={r.raw2}
                      onChange={(e) => upd({ raw2: e.target.value })} />}
                    <Button onClick={() => setRows(rows.filter((_, j) => j !== i))}>{t('reportStudio.remove')}</Button>
                  </div>
                );
              })}
              <Button onClick={() => {
                const c = ds.columns.find((x) => x.dimension)!;
                setRows([...rows, { column: c.key, op: c.filterOps[0]!, raw: '', raw2: '' }]);
              }}>{t('reportStudio.addFilter')}</Button>

              <div className="mt-3 flex flex-wrap items-end gap-2">
                <label className="text-sm">{t('reportStudio.sort')}
                  <select className={`${input} ml-1`} value={query.sort[0]?.key ?? ''} onChange={(e) => set({ ...query,
                    sort: e.target.value ? [{ key: e.target.value, dir: query.sort[0]?.dir ?? 'desc' }] : [] })}>
                    <option value="">{t('reportStudio.sortDefault')}</option>
                    {[...query.dimensions.map((k) => ({ k, l: ds.columns.find((c) => c.key === k)?.label ?? k })),
                      ...query.measures.map((m) => ({ k: measureKey(m), l: `${t(`reportStudio.agg.${m.agg}`)} – ${ds.columns.find((c) => c.key === m.column)?.label ?? m.column}` }))]
                      .map((o) => <option key={o.k} value={o.k}>{o.l}</option>)}
                  </select>
                </label>
                {query.sort[0] && (
                  <select aria-label={t('reportStudio.sortDir')} className={input} value={query.sort[0].dir}
                    onChange={(e) => set({ ...query, sort: [{ key: query.sort[0]!.key, dir: e.target.value as 'asc' | 'desc' }] })}>
                    <option value="desc">{t('reportStudio.desc')}</option><option value="asc">{t('reportStudio.asc')}</option>
                  </select>
                )}
                <label className="text-sm">{t('reportStudio.limit')}
                  <input className={`${input} ml-1 w-24`} type="number" min={1} max={MAX_LIMIT} value={query.limit}
                    onChange={(e) => setQuery({ ...query, limit: Math.min(MAX_LIMIT, Math.max(1, Number(e.target.value) || 1)) })} />
                </label>
              </div>
              <div className="mt-3 flex flex-wrap gap-2">
                <Button variant="primary" loading={run.isPending} disabled={query.dimensions.length === 0 && query.measures.length === 0}
                  onClick={() => { const q = full(); if (q) run.mutate(q); }}>{t('reportStudio.preview')}</Button>
                {manage && <Button disabled={query.dimensions.length === 0 && query.measures.length === 0} onClick={() => setSaving(true)}>
                  {opened?.isOwner ? t('reportStudio.update') : t('reportStudio.save')}</Button>}
              </div>
            </Card>

            <Card title={t('reportStudio.saved')}>
              {saved.isPending ? <Loading /> : saved.isError ? <ErrorState error={saved.error} /> : saved.data.length === 0 ? (
                <EmptyState>{t('reportStudio.noSaved')}</EmptyState>
              ) : (
                <ul className="flex flex-col gap-2 text-sm">
                  {saved.data.map((r) => (
                    <li key={r.id} className="flex flex-wrap items-center gap-2 border-t border-line pt-2">
                      <button type="button" className="text-left font-medium text-primary hover:underline" onClick={() => open(r)}>{r.name}</button>
                      <span className="text-xs text-ink-muted">{r.datasetName} · {t(`reportStudio.visibility.${r.visibility}`)}
                        {!r.isOwner && r.ownerName && ` · ${r.ownerName}`}</span>
                      <span className="ml-auto flex gap-1">
                        {canExport && <Button onClick={() => { setExportError(null); downloadReportCsv(r.id, r.name).catch(setExportError); }}>
                          {t('reportStudio.exportCsv')}</Button>}
                        {r.isOwner && manage && <Button onClick={() => {
                          if (window.confirm(t('reportStudio.confirmDelete', { name: r.name })))
                            del.mutate({ id: r.id, rowVersion: r.rowVersion }, { onSuccess: () => { if (opened?.id === r.id) setOpened(null); } });
                        }}>{t('reportStudio.delete')}</Button>}
                      </span>
                    </li>
                  ))}
                </ul>
              )}
              {exportError !== null && <p className="mt-2 text-sm text-danger">{errorMessage(exportError)}</p>}
              {del.isError && <p className="mt-2 text-sm text-danger">{errorMessage(del.error)}</p>}
            </Card>
          </div>

          <Card title={opened ? opened.name : t('reportStudio.result')}>
            {run.isPending ? <Loading /> : run.isError ? <ErrorState error={run.error} /> : !result ? (
              <EmptyState>{t('reportStudio.noResult')}</EmptyState>
            ) : (
              <>
                {bars && bars.length > 0 && (
                  <div className="mb-4 flex flex-col gap-1" role="img" aria-label={t('reportStudio.chart')}>
                    {bars.slice(0, 30).map((b, i) => (
                      <div key={i} className="grid grid-cols-[minmax(6rem,12rem)_1fr_auto] items-center gap-2 text-xs" title={`${b.label}: ${b.value}`}>
                        <span className="truncate text-ink-muted">{b.label}</span>
                        <div className="h-3"><div className={`h-3 rounded-r ${b.value < 0 ? 'bg-danger' : 'bg-primary'}`}
                          style={{ width: `${Math.max(b.share * 100, b.value === 0 ? 0 : 0.5)}%` }} /></div>
                        <span className="tabular-nums">{new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 2 }).format(b.value)}</span>
                      </div>
                    ))}
                    {bars.length > 30 && <p className="text-xs text-ink-muted">{t('reportStudio.chartFirst', { n: 30 })}</p>}
                  </div>
                )}
                {result.rows.length === 0 ? <EmptyState>{t('reportStudio.empty')}</EmptyState> : (
                  <div className="overflow-x-auto">
                    <table className="w-full text-sm">
                      <thead><tr className="text-left text-ink-muted">
                        {result.columns.map((c) => <th key={c.key} className={c.kind === 'MEASURE' ? 'text-right' : ''}>{c.label}</th>)}
                      </tr></thead>
                      <tbody>
                        {result.rows.map((r, i) => (
                          <tr key={i} className="border-t border-line">
                            {result.columns.map((c, j) => <td key={c.key} className={c.kind === 'MEASURE' ? 'text-right tabular-nums' : ''}>{cell(c, r[j])}</td>)}
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                )}
                <p className="mt-2 text-xs text-ink-muted">
                  {t('reportStudio.rowCount', { n: result.rowCount })}{result.truncated && ` · ${t('reportStudio.truncated', { n: result.limit })}`}
                </p>
              </>
            )}
          </Card>
        </div>
      )}
      {saving && query && (
        <SaveDialog current={opened?.isOwner ? opened : null} query={full()!} onClose={() => setSaving(false)} onSaved={(r) => { setOpened(r); setSaving(false); }} />
      )}
    </>
  );
}

function SaveDialog({ current, query, onClose, onSaved }: { current: SavedReport | null; query: StudioQuery; onClose: () => void;
  onSaved: (r: SavedReport) => void }) {
  const { t } = useTranslation();
  const create = useCreateReport();
  const update = useUpdateReport();
  const [name, setName] = useState(current?.name ?? '');
  const [description, setDescription] = useState(current?.description ?? '');
  const [visibility, setVisibility] = useState<'PRIVATE' | 'SHARED'>(current?.visibility ?? 'PRIVATE');
  const m = current ? update : create;
  return (
    <Dialog open title={current ? t('reportStudio.update') : t('reportStudio.save')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        const body = { name, description: description || undefined, visibility, query };
        if (current) update.mutate({ ...body, id: current.id, rowVersion: current.rowVersion }, { onSuccess: onSaved });
        else create.mutate(body, { onSuccess: onSaved });
      }}>
        <Field label={t('reportStudio.name')} required maxLength={200} value={name} onChange={(e) => setName(e.target.value)} />
        <Field label={t('reportStudio.description')} maxLength={1000} value={description} onChange={(e) => setDescription(e.target.value)} />
        <label className="text-sm">{t('reportStudio.visibilityLabel')}
          <select className={`${input} ml-2`} value={visibility} onChange={(e) => setVisibility(e.target.value as 'PRIVATE' | 'SHARED')}>
            <option value="PRIVATE">{t('reportStudio.visibility.PRIVATE')}</option>
            <option value="SHARED">{t('reportStudio.visibility.SHARED')}</option>
          </select>
        </label>
        <p className="text-xs text-ink-muted">{t('reportStudio.sharedHint')}</p>
        {m.isError && <p className="text-sm text-danger">{errorMessage(m.error)}</p>}
        <div className="flex justify-end gap-2">
          <Button onClick={onClose}>{t('reportStudio.cancel')}</Button>
          <Button variant="primary" type="submit" loading={m.isPending}>{t('reportStudio.save')}</Button>
        </div>
      </form>
    </Dialog>
  );
}
