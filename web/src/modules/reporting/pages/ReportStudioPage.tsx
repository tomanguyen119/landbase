import { useEffect, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { BarChart3 } from 'lucide-react';
import { Button, Card, Checkbox, controlCls, cx, DataTable, Dialog, EmptyState, ErrorState, focusRing, Input, Loading, PageHeader, Select, Textarea, useConfirm, useToast } from '../../../design-system';
import { errorMessage } from '../../../platform/http/errorMessage';
import { useCan } from '../../../platform/permissions/useCan';
import { useProjectOptions } from '../api';
import {
  BUCKETS, buildExpression, calcKey, dimKey, downloadReport, expressionLabel, filterValue, MAX_LIMIT, measureKey, parseDim, pruneSort,
  resultLabel, useCreateReport, useDatasets, useDeleteReport, useRunQuery, useSavedReports, useUpdateReport, type Agg, type Bucket, type CalcFormat,
  type Dataset, type DatasetColumn, type FilterOp, type ResultColumn, type SavedReport, type StudioQuery, type StudioResult,
} from '../studio';
import { useLabels } from '../dashboards/widgets';
import { useCatalogue } from '../../../platform/catalogue/catalogue';
import { ScheduleDialog } from './ReportScheduleDialog';
import { StudioChart } from './StudioChart';
import { AgingSettingCard } from './AgingSettingCard';
import { AchievementCard } from '../targets/AchievementCard';

/** Inline (auto-width) design-system control for the compact query-builder rows. */
const input = cx(controlCls, 'inline-block w-auto px-2');
type FilterRow = { column: string; op: FilterOp; raw: string; raw2: string };
const emptyQuery = (dataset: string): StudioQuery => ({ dataset, dimensions: [], measures: [], filters: [], sort: [], limit: 1000 });

/** Rebuilds the editable filter rows from a saved definition. */
const toRows = (q: StudioQuery): FilterRow[] => q.filters.map((f) => {
  const v = f.value;
  if (f.op === 'between' && Array.isArray(v)) return { column: f.column, op: f.op, raw: String(v[0] ?? ''), raw2: String(v[1] ?? '') };
  if (f.op === 'in' && Array.isArray(v)) return { column: f.column, op: f.op, raw: v.join(','), raw2: '' };
  return { column: f.column, op: f.op, raw: String(v ?? ''), raw2: '' };
});

/**
 * "Báo cáo tự thiết kế" (M19 slice 1, ADR-073; slice 2, ADR-078): pick a dataset, dimensions (dates by day / week / month / quarter / year),
 * measures, calculated measures, filters, top-N or a pivot; preview, save, export CSV / Excel and schedule e-mail delivery.
 */
export function ReportStudioPage() {
  const { t, i18n } = useTranslation();
  const manage = useCan('rpt.report.manage');
  const canExport = useCan('rpt.report.export');
  const canTargets = useCan('rpt.target.view');
  const datasets = useDatasets();
  const saved = useSavedReports();
  const projects = useProjectOptions();
  const run = useRunQuery();
  const del = useDeleteReport();
  const { confirm } = useConfirm();
  const toast = useToast().show;
  const [query, setQuery] = useState<StudioQuery | null>(null);
  const [rows, setRows] = useState<FilterRow[]>([]);
  const [opened, setOpened] = useState<SavedReport | null>(null);
  const [saving, setSaving] = useState(false);
  const [exportError, setExportError] = useState<unknown>(null);
  const [withCodes, setWithCodes] = useState(false);
  const [scheduling, setScheduling] = useState<SavedReport | null>(null);

  const list = datasets.data ?? [];
  useEffect(() => {
    if (!query && list.length > 0) setQuery(emptyQuery(list[0]!.code));
  }, [list, query]);
  const ds: Dataset | undefined = list.find((d) => d.code === query?.dataset);
  const chartLabel = useLabels();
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
  const selectedDim = (column: string) => query?.dimensions.find((k) => parseDim(k).column === column);
  const toggleDim = (column: string, bucket: Bucket | null) => {
    if (!query) return;
    const cur = selectedDim(column);
    set({ ...query, dimensions: cur ? query.dimensions.filter((k) => k !== cur) : [...query.dimensions, dimKey(column, bucket)] });
  };
  /** Changes a date dimension's bucket in place; sort / pivot / top keys follow the renamed key. */
  const rebucket = (column: string, bucket: Bucket | null) => {
    if (!query) return;
    const cur = selectedDim(column);
    const next = dimKey(column, bucket);
    if (!cur) return;
    const ren = (k: string) => (k === cur ? next : k);
    set({ ...query, dimensions: query.dimensions.map(ren), sort: query.sort.map((s) => ({ ...s, key: ren(s.key) })),
      pivot: query.pivot ? { column: ren(query.pivot.column) } : null, top: query.top ? { ...query.top, key: ren(query.top.key) } : null });
  };
  const toggleMeasure = (column: string, agg: Agg) => query && set({ ...query, measures: query.measures.some((m) => m.column === column && m.agg === agg)
    ? query.measures.filter((m) => !(m.column === column && m.agg === agg)) : [...query.measures, { column, agg }] });
  const open = (r: SavedReport) => {
    const q = { dataset: r.dataset, ...r.definition };
    setQuery(q);
    setRows(toRows(q));
    setOpened(r);
    run.mutate(q);
  };
  const cell = (col: Pick<ResultColumn, 'key' | 'type'>, v: unknown) => {
    if (v === null || v === undefined) return '—';
    const server = resultLabel(run.data, col.key, v);   // tenant catalogue / option labels / user names (ADR-084)
    if (server !== undefined) return server;
    if (col.key === 'ProjectId' && typeof v === 'number') return projectName.get(v) ?? `#${v}`;
    if (typeof v === 'boolean') return v ? t('reportStudio.yes') : t('reportStudio.no');
    if (typeof v === 'number') return `${new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 2 }).format(v)}${col.type === 'PERCENT' ? ' %' : ''}`;
    // Same status/channel labels as the chart above the table (AVAILABLE → Đang mở bán), never the raw code when a label exists.
    const valueKey = `dashboards.value.${String(v)}`;
    return i18n.exists(valueKey) ? t(valueKey) : String(v);
  };
  const colLabel = (key: string) => ds?.columns.find((c) => c.key === key)?.label ?? key;
  const measureLabel = (k: string) => {
    const m = query?.measures.find((x) => measureKey(x) === k);
    return m ? `${t(`reportStudio.agg.${m.agg}`)} – ${colLabel(m.column)}` : k;
  };
  /** Label of any output key on screen: a dimension (with its bucket), a measure or a calculated measure. */
  const keyLabel = (k: string) => {
    const calc = /^calc_(\d+)$/.exec(k);
    if (calc) return query?.calculated?.[Number(calc[1]) - 1]?.label ?? k;
    if (query?.dimensions.includes(k)) {
      const d = parseDim(k);
      return d.bucket ? `${colLabel(d.column)} (${t(`reportStudio.bucket.${d.bucket}`)})` : colLabel(d.column);
    }
    return measureLabel(k);
  };
  const outputKeys = [...(query?.dimensions ?? []), ...(query?.measures ?? []).map(measureKey), ...(query?.calculated ?? []).map((_, i) => calcKey(i))];
  const valueKeys = outputKeys.filter((k) => !query?.dimensions.includes(k));
  const result = run.data;

  return (
    <>
      <PageHeader title={t('reportStudio.title')} description={t('reportStudio.hint')} />
      {list.length === 0 ? <Card><EmptyState>{t('reportStudio.noDataset')}</EmptyState></Card> : query && ds && (
        <div className="grid gap-4 lg:grid-cols-[1fr_2fr]">
          <div className="flex flex-col gap-4">
            <Card title={t('reportStudio.design')}>
              <Select id="rs-dataset" label={t('reportStudio.dataset')} hint={ds.description} value={query.dataset} onChange={(e) => {
                setQuery(emptyQuery(e.target.value)); setRows([]); setOpened(null); run.reset();
              }} options={list.map((d) => ({ value: d.code, label: d.name }))} />

              <h3 className="mb-1.5 mt-4 text-caption font-semibold uppercase tracking-wide text-ink-muted">{t('reportStudio.dimensions')}</h3>
              <div className="flex flex-wrap gap-x-3 gap-y-1">
                {ds.columns.filter((c) => c.dimension).map((c) => {
                  const cur = selectedDim(c.key);
                  return (
                    <span key={c.key} className="flex items-center gap-1 text-sm">
                      <Checkbox label={c.label} checked={cur !== undefined} onChange={() => toggleDim(c.key, c.type === 'DATE' ? 'month' : null)} />
                      {c.type === 'DATE' && cur !== undefined && (
                        <select aria-label={t('reportStudio.bucketLabel', { name: c.label })} className={cx(controlCls, 'h-7 w-auto px-1.5 py-0 text-caption')}
                          value={parseDim(cur).bucket ?? ''} onChange={(e) => rebucket(c.key, (e.target.value || null) as Bucket | null)}>
                          <option value="">{t('reportStudio.bucket.none')}</option>
                          {BUCKETS.map((b) => <option key={b} value={b}>{t(`reportStudio.bucket.${b}`)}</option>)}
                        </select>
                      )}
                    </span>
                  );
                })}
              </div>

              <h3 className="mb-1.5 mt-4 text-caption font-semibold uppercase tracking-wide text-ink-muted">{t('reportStudio.measures')}</h3>
              <div className="flex flex-col gap-1">
                {ds.columns.filter((c) => c.aggregations.length > 0).map((c) => (
                  <div key={c.key} className="flex flex-wrap items-center gap-2 text-sm">
                    <span className="min-w-36 text-ink">{c.label}</span>
                    {c.aggregations.map((a) => (
                      <Checkbox key={a} label={t(`reportStudio.agg.${a}`)} aria-label={`${t(`reportStudio.agg.${a}`)} – ${c.label}`}
                        checked={query.measures.some((m) => m.column === c.key && m.agg === a)} onChange={() => toggleMeasure(c.key, a)} />
                    ))}
                  </div>
                ))}
              </div>

              <CalculatedEditor query={query} measureLabel={measureLabel} onChange={(calculated) => set({ ...query, calculated })} />

              <h3 className="mb-1.5 mt-4 text-caption font-semibold uppercase tracking-wide text-ink-muted">{t('reportStudio.filters')}</h3>
              {rows.map((r, i) => {
                const col = ds.columns.find((c) => c.key === r.column) ?? ds.columns[0]!;
                const upd = (p: Partial<FilterRow>) => setRows(rows.map((x, j) => (j === i ? { ...x, ...p } : x)));
                const kind = col.type === 'DATE' ? 'date' : col.type === 'MONTH' ? 'month' : ['ID', 'MONEY', 'NUMBER'].includes(col.type) ? 'number' : 'text';
                return (
                  <div key={i} className="mb-1.5 flex flex-wrap items-center gap-1.5">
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
                    ) : (col.values || col.catalogue) && r.op === 'eq' ? (
                      <CodeSelect column={col} value={r.raw} onChange={(raw) => upd({ raw })} />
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
                    <Button size="sm" variant="ghost" onClick={() => setRows(rows.filter((_, j) => j !== i))}>{t('reportStudio.remove')}</Button>
                  </div>
                );
              })}
              <Button size="sm" onClick={() => {
                const c = ds.columns.find((x) => x.dimension)!;
                setRows([...rows, { column: c.key, op: c.filterOps[0]!, raw: '', raw2: '' }]);
              }}>{t('reportStudio.addFilter')}</Button>

              <div className="mt-3 flex flex-wrap items-end gap-2">
                <label className="text-sm text-ink">{t('reportStudio.sort')}
                  <select className={`${input} ml-1`} value={query.sort[0]?.key ?? ''} onChange={(e) => set({ ...query,
                    sort: e.target.value ? [{ key: e.target.value, dir: query.sort[0]?.dir ?? 'desc' }] : [] })}>
                    <option value="">{t('reportStudio.sortDefault')}</option>
                    {outputKeys.map((k) => <option key={k} value={k}>{keyLabel(k)}</option>)}
                  </select>
                </label>
                {query.sort[0] && (
                  <select aria-label={t('reportStudio.sortDir')} className={input} value={query.sort[0].dir}
                    onChange={(e) => set({ ...query, sort: [{ key: query.sort[0]!.key, dir: e.target.value as 'asc' | 'desc' }] })}>
                    <option value="desc">{t('reportStudio.desc')}</option><option value="asc">{t('reportStudio.asc')}</option>
                  </select>
                )}
                <label className="text-sm text-ink">{t('reportStudio.limit')}
                  <input className={cx(input, 'num ml-1 w-24')} type="number" min={1} max={MAX_LIMIT} value={query.limit}
                    onChange={(e) => setQuery({ ...query, limit: Math.min(MAX_LIMIT, Math.max(1, Number(e.target.value) || 1)) })} />
                </label>
              </div>
              <div className="mt-3 flex flex-wrap items-end gap-2">
                <Checkbox label={t('reportStudio.top')} className="self-center" checked={!!query.top}
                  disabled={query.dimensions.length === 0 || valueKeys.length === 0 || !!query.pivot}
                  onChange={(e) => set({ ...query, top: e.target.checked ? { key: valueKeys[0]!, n: 10, dir: 'desc' } : null })} />
                {query.top && (
                  <>
                    <input aria-label={t('reportStudio.topN')} className={cx(input, 'num w-20')} type="number" min={1} max={1000} value={query.top.n}
                      onChange={(e) => set({ ...query, top: { ...query.top!, n: Math.min(1000, Math.max(1, Number(e.target.value) || 1)) } })} />
                    <select aria-label={t('reportStudio.topKey')} className={input} value={query.top.key}
                      onChange={(e) => set({ ...query, top: { ...query.top!, key: e.target.value } })}>
                      {valueKeys.map((k) => <option key={k} value={k}>{keyLabel(k)}</option>)}
                    </select>
                    <select aria-label={t('reportStudio.sortDir')} className={input} value={query.top.dir}
                      onChange={(e) => set({ ...query, top: { ...query.top!, dir: e.target.value as 'asc' | 'desc' } })}>
                      <option value="desc">{t('reportStudio.topHighest')}</option><option value="asc">{t('reportStudio.topLowest')}</option>
                    </select>
                  </>
                )}
                <label className="text-sm text-ink">{t('reportStudio.pivot')}
                  <select className={`${input} ml-1`} value={query.pivot?.column ?? ''} disabled={query.dimensions.length === 0}
                    onChange={(e) => set({ ...query, pivot: e.target.value ? { column: e.target.value } : null, top: e.target.value ? null : query.top })}>
                    <option value="">{t('reportStudio.pivotNone')}</option>
                    {query.dimensions.map((k) => <option key={k} value={k}>{keyLabel(k)}</option>)}
                  </select>
                </label>
              </div>
              <div className="mt-4 flex flex-wrap gap-2 border-t border-line pt-3">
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
                  {canExport && (
                    <li><Checkbox label={t('reportStudio.exportWithCodes')} checked={withCodes} onChange={(e) => setWithCodes(e.target.checked)} /></li>
                  )}
                  {saved.data.map((r) => (
                    <li key={r.id} className="flex flex-wrap items-center gap-2 border-t border-line pt-2">
                      <button type="button" className={cx('rounded-sm text-left font-medium text-primary-dark hover:underline', focusRing)} onClick={() => open(r)}>{r.name}</button>
                      <span className="text-caption text-ink-muted">{r.datasetName} · {t(`reportStudio.visibility.${r.visibility}`)}
                        {!r.isOwner && r.ownerName && ` · ${r.ownerName}`}</span>
                      <span className="ml-auto flex flex-wrap gap-1">
                        {canExport && <Button size="sm" onClick={() => { setExportError(null); downloadReport(r.id, r.name, 'csv', false, withCodes).catch(setExportError); }}>
                          {t('reportStudio.exportCsv')}</Button>}
                        {canExport && <Button size="sm" onClick={() => { setExportError(null); downloadReport(r.id, r.name, 'xlsx', false, withCodes).catch(setExportError); }}>
                          {t('reportStudio.exportXlsx')}</Button>}
                        {r.isOwner && manage && canExport && <Button size="sm" onClick={() => setScheduling(r)}>{t('reportStudio.schedule.open')}</Button>}
                        {r.isOwner && manage && <Button size="sm" variant="ghost" onClick={async () => {
                          if (await confirm({ title: t('reportStudio.confirmDelete', { name: r.name }), tone: 'danger', confirmLabel: t('reportStudio.delete') }))
                            del.mutate({ id: r.id, rowVersion: r.rowVersion }, { onSuccess: () => {
                              if (opened?.id === r.id) setOpened(null);
                              toast({ tone: 'success', title: t('reportStudio.deleted', { name: r.name }) });
                            } });
                        }}>{t('reportStudio.delete')}</Button>}
                      </span>
                    </li>
                  ))}
                </ul>
              )}
              {exportError !== null && <p role="alert" className="mt-2 text-sm text-danger-fg">{errorMessage(exportError)}</p>}
              {del.isError && <p role="alert" className="mt-2 text-sm text-danger-fg">{errorMessage(del.error)}</p>}
            </Card>
          </div>

          <Card title={opened ? opened.name : t('reportStudio.result')}>
            {run.isPending ? <Loading /> : run.isError ? <ErrorState error={run.error} /> : !result ? (
              <EmptyState icon={<BarChart3 />}>{t('reportStudio.noResult')}</EmptyState>
            ) : (
              <>
                {result.pivot ? <PivotTable pivot={result.pivot} cell={cell} /> : result.rows.length === 0 ? <EmptyState>{t('reportStudio.empty')}</EmptyState> : (
                <StudioChart result={result} label={chartLabel} title={opened ? opened.name : t('reportStudio.result')} table={(
                  <div className="overflow-hidden rounded-md border border-line">
                    <DataTable caption={opened ? opened.name : t('reportStudio.result')} density="compact" maxHeight="32rem" rows={result.rows}
                      rowKey={(_, i) => i} columns={result.columns.map((c, j) => ({ key: c.key, header: c.label, numeric: c.kind === 'MEASURE',
                        cell: (r: unknown[]) => cell(c, r[j]) }))} />
                  </div>
                )} />)}
                <p className="num mt-2 text-caption text-ink-muted">
                  {t('reportStudio.rowCount', { n: result.rowCount })}{result.truncated && ` · ${t('reportStudio.truncated', { n: result.limit })}`}
                </p>
              </>
            )}
          </Card>
        </div>
      )}
      {scheduling && <ScheduleDialog report={scheduling} onClose={() => setScheduling(null)} />}
      {saving && query && (
        <SaveDialog current={opened?.isOwner ? opened : null} query={full()!} onClose={() => setSaving(false)} onSaved={(r) => { setOpened(r); setSaving(false); }} />
      )}
      <AgingSettingCard />
      {canTargets && <div className="mt-4"><AchievementCard /></div>}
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
  const toast = useToast().show;
  return (
    <Dialog open title={current ? t('reportStudio.update') : t('reportStudio.save')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        const body = { name, description: description || undefined, visibility, query };
        const done = (r: SavedReport) => { toast({ tone: 'success', title: t('reportStudio.savedToast', { name: r.name }) }); onSaved(r); };
        if (current) update.mutate({ ...body, id: current.id, rowVersion: current.rowVersion }, { onSuccess: done });
        else create.mutate(body, { onSuccess: done });
      }}>
        <Input label={t('reportStudio.name')} required maxLength={200} value={name} onChange={(e) => setName(e.target.value)} />
        <Textarea label={t('reportStudio.description')} rows={2} maxLength={1000} value={description} onChange={(e) => setDescription(e.target.value)} />
        <Select label={t('reportStudio.visibilityLabel')} hint={t('reportStudio.sharedHint')} value={visibility}
          onChange={(e) => setVisibility(e.target.value as 'PRIVATE' | 'SHARED')}
          options={[{ value: 'PRIVATE', label: t('reportStudio.visibility.PRIVATE') }, { value: 'SHARED', label: t('reportStudio.visibility.SHARED') }]} />
        {m.isError && <p role="alert" className="text-sm text-danger-fg">{errorMessage(m.error)}</p>}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('reportStudio.cancel')}</Button>
          <Button variant="primary" type="submit" loading={m.isPending}>{t('reportStudio.save')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

const OPS = ['+', '-', '*', '/'] as const;
type Op = (typeof OPS)[number];
const opLabel: Record<Op, string> = { '+': '+', '-': '−', '*': '×', '/': '÷' };

/** Calculated measures (ADR-078): "measure op measure|number", with a label and a format; the expression is parsed and checked on the server. */
function CalculatedEditor({ query, measureLabel, onChange }: { query: StudioQuery; measureLabel: (k: string) => string;
  onChange: (c: StudioQuery['calculated']) => void }) {
  const { t } = useTranslation();
  const keys = query.measures.map(measureKey);
  const list = query.calculated ?? [];
  const [label, setLabel] = useState('');
  const [left, setLeft] = useState('');
  const [op, setOp] = useState<Op>('/');
  const [right, setRight] = useState('');
  const [format, setFormat] = useState<CalcFormat>('PERCENT');
  const l = keys.includes(left) ? left : keys[0] ?? '';
  const expression = buildExpression(l, op, right);
  return (
    <>
      <h3 className="mb-1.5 mt-4 text-caption font-semibold uppercase tracking-wide text-ink-muted">{t('reportStudio.calc.title')}</h3>
      {keys.length === 0 ? <p className="text-caption text-ink-muted">{t('reportStudio.calc.needMeasure')}</p> : (
        <>
          {list.map((c, i) => (
            <div key={i} className="mb-1 flex flex-wrap items-center gap-2 text-sm">
              <span className="font-medium">{c.label}</span>
              <span className="text-caption text-ink-muted">= {expressionLabel(c.expression, measureLabel)}{c.format === 'PERCENT' ? ' × 100 %' : ''}</span>
              <Button size="sm" variant="ghost" onClick={() => onChange(list.filter((_, j) => j !== i))}>{t('reportStudio.remove')}</Button>
            </div>
          ))}
          {list.length < 5 && (
            <div className="flex flex-wrap items-center gap-1">
              <input aria-label={t('reportStudio.calc.label')} placeholder={t('reportStudio.calc.label')} className={cx(input, 'w-36')} maxLength={100}
                value={label} onChange={(e) => setLabel(e.target.value)} />
              <span>=</span>
              <select aria-label={t('reportStudio.calc.left')} className={input} value={l} onChange={(e) => setLeft(e.target.value)}>
                {keys.map((k) => <option key={k} value={k}>{measureLabel(k)}</option>)}
              </select>
              <select aria-label={t('reportStudio.calc.op')} className={input} value={op} onChange={(e) => setOp(e.target.value as Op)}>
                {OPS.map((o) => <option key={o} value={o}>{opLabel[o]}</option>)}
              </select>
              <input aria-label={t('reportStudio.calc.right')} list="rs-calc-right" placeholder={t('reportStudio.calc.rightHint')}
                className={cx(input, 'w-40')} value={right} onChange={(e) => setRight(e.target.value)} />
              <datalist id="rs-calc-right">{keys.map((k) => <option key={k} value={k}>{measureLabel(k)}</option>)}</datalist>
              <select aria-label={t('reportStudio.calc.format')} className={input} value={format} onChange={(e) => setFormat(e.target.value as CalcFormat)}>
                {(['NUMBER', 'MONEY', 'PERCENT'] as const).map((f) => <option key={f} value={f}>{t(`reportStudio.calc.formats.${f}`)}</option>)}
              </select>
              <Button size="sm" disabled={!expression || !label.trim()} onClick={() => {
                onChange([...list, { label: label.trim(), expression: expression!, format }]);
                setLabel(''); setRight('');
              }}>{t('reportStudio.calc.add')}</Button>
            </div>
          )}
          <p className="mt-1 text-caption text-ink-muted">{t('reportStudio.calc.hint')}</p>
        </>
      )}
    </>
  );
}

/** Pivot view with row totals, column totals and the grand total (all computed by the database). */
function PivotTable({ pivot, cell }: { pivot: NonNullable<StudioResult['pivot']>; cell: (c: Pick<ResultColumn, 'key' | 'type'>, v: unknown) => string }) {
  const { t } = useTranslation();
  const many = pivot.measures.length > 1;
  const head = (v: unknown) => cell(pivot.columnDimension, v);
  const totalLabel = t('reportStudio.pivotTotal');
  return (
    <div className="overflow-x-auto rounded-md border border-line">
      <table className="w-full text-sm">
        <caption className="sr-only">{t('reportStudio.pivot')}</caption>
        <thead className="bg-surface-2/60">
          <tr className="text-left text-caption text-ink-muted [&>th]:px-3 [&>th]:py-2 [&>th]:font-medium">
            {pivot.rowDimensions.length === 0 ? <th>{pivot.columnDimension.label}</th> : pivot.rowDimensions.map((d) => <th key={d.key}>{d.label}</th>)}
            {pivot.columnValues.map((v, i) => pivot.measures.map((m) => (
              <th key={`${i}-${m.key}`} className="text-right">{head(v)}{many && ` – ${m.label}`}</th>
            )))}
            {pivot.measures.map((m) => <th key={m.key} className="text-right">{totalLabel}{many && ` – ${m.label}`}</th>)}
          </tr>
        </thead>
        <tbody>
          {pivot.rows.map((r, i) => (
            <tr key={i} className="border-t border-line hover:bg-surface-2/50 [&>td]:px-3 [&>td]:py-1.5">
              {pivot.rowDimensions.length === 0 ? <td>{t('reportStudio.pivotAll')}</td>
                : r.keys.map((k, j) => <td key={j}>{cell(pivot.rowDimensions[j]!, k)}</td>)}
              {r.cells.map((cells, ci) => cells.map((v, mi) => (
                <td key={`${ci}-${mi}`} className="num text-right">{cell(pivot.measures[mi]!, v)}</td>
              )))}
              {r.total.map((v, mi) => <td key={`t${mi}`} className="num text-right font-medium">{cell(pivot.measures[mi]!, v)}</td>)}
            </tr>
          ))}
          <tr className="border-t-2 border-line-strong bg-surface-2/40 font-semibold [&>td]:px-3 [&>td]:py-2">
            <td colSpan={Math.max(1, pivot.rowDimensions.length)}>{t('reportStudio.pivotGrandTotal')}</td>
            {pivot.columnTotals.map((cells, ci) => cells.map((v, mi) => (
              <td key={`${ci}-${mi}`} className="num text-right">{cell(pivot.measures[mi]!, v)}</td>
            )))}
            {pivot.grandTotal.map((v, mi) => <td key={`g${mi}`} className="num text-right">{cell(pivot.measures[mi]!, v)}</td>)}
          </tr>
        </tbody>
      </table>
    </div>
  );
}

/** Value picker of a code column: SELECT option / tenant catalogue labels (the code is what the filter sends – ADR-084). */
function CodeSelect({ column, value, onChange }: { column: DatasetColumn; value: string; onChange: (v: string) => void }) {
  const { t } = useTranslation();
  const cat = useCatalogue(column.catalogue ?? '', !!column.catalogue);
  const options: { code: string; label: string }[] = column.catalogue
    ? (cat.data ?? []).map((i) => ({ code: i.code, label: i.isActive ? i.label : `${i.label} (${t('reportStudio.inactive')})` }))
    : (column.values ?? []).map((v) => ({ code: v, label: column.valueLabels?.[v] ?? (v === '' ? t('reportStudio.emptyValue') : v) }));
  return (
    <select aria-label={t('reportStudio.filterValue')} className={input} value={value} onChange={(e) => onChange(e.target.value)}>
      <option value="" />{options.map((o) => <option key={o.code} value={o.code}>{o.label}</option>)}
    </select>
  );
}
