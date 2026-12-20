import { useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import type { TFunction } from 'i18next';
import { Link, useParams } from 'react-router';
import { AlertTriangle } from 'lucide-react';
import {
  Badge, Button, Card, cx, DataTable, DatePicker, EmptyState, ErrorState, focusRing, Input, Loading, PageHeader, Select, Tabs, useConfirm, useToast,
  type DataColumn,
} from '../../../design-system';
import { BarChart, formatCompact, formatFull, LineChart, type CategoryData } from '../../../design-system/charts';
import { formatDateTime, formatNumber } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import {
  fromGrid, parseSteps, pct, periodCount, SCENARIOS, toGrid, useCaseAnalytics, useCashFlow, useCompute, useImportCashFlow, useSaveCashFlow,
  type CashFlow, type CashFlowLine, type GridRow, type PeriodUnit, type Scenario, type ScenarioMetrics, type Snapshot,
} from '../analytics';

/** Editable grid cell: the design-system control look, compact. */
const cellInput = 'w-32 rounded-sm border border-line-strong bg-surface px-2 py-1 text-right text-sm text-ink num focus:border-focus focus:outline-none focus:ring-2 focus:ring-focus/30';
const num = (s: string) => Number(s.replace(/[^\d]/g, '')) || 0;
const optNum = (s: string) => (s.trim() === '' ? null : Number(s.replace(',', '.')));

/** ADR-102: cash-flow grid, computed results (NPV, IRR, MIRR, payback, break-even, peak funding), sensitivity and charts of one investment case. */
export function InvestmentAnalyticsPage() {
  const { t } = useTranslation();
  const id = Number(useParams().id);
  const cf = useCashFlow(id);
  const an = useCaseAnalytics(id);
  return (
    <>
      <PageHeader title={an.data ? `${an.data.caseNo} – ${an.data.title}` : t('ivmAnalytics.title')} eyebrow={t('ivmAnalytics.title')}
        description={t('ivmAnalytics.description')}
        actions={<Link className={cx('rounded-md px-2 py-1.5 text-sm font-medium text-primary hover:bg-primary-soft', focusRing)} to="/app/ivm/cases">{t('land.casesTitle')}</Link>} />
      {cf.isPending ? <Loading /> : cf.isError ? <ErrorState error={cf.error} /> : <Schedule key={cf.data.revision} id={id} cf={cf.data} />}
      <div className="mt-4">
        {an.isPending ? <Loading /> : an.isError ? <ErrorState error={an.error} /> : (an.data.approved ?? an.data.latest)
          ? <Results snapshot={(an.data.approved ?? an.data.latest)!} />
          : <Card><EmptyState>{t('ivmAnalytics.noSnapshot')}</EmptyState></Card>}
      </div>
    </>
  );
}

function Schedule({ id, cf }: { id: number; cf: CashFlow }) {
  const { t } = useTranslation();
  const canManage = useCan('ivm.case.manage');
  const editable = canManage && cf.status === 'DRAFT';
  const save = useSaveCashFlow();
  const compute = useCompute();
  const imp = useImportCashFlow();
  const fileRef = useRef<HTMLInputElement>(null);
  const [lines, setLines] = useState<CashFlowLine[]>(cf.lines);
  const [scenario, setScenario] = useState<Scenario>('BASE');
  const [periods, setPeriods] = useState(Math.max(periodCount(cf.lines), 1));
  const [s, setS] = useState({ periodUnit: cf.periodUnit ?? '', startDate: cf.startDate ?? '', discount: cf.discountRatePct?.toString() ?? '',
    finance: cf.financeRatePct?.toString() ?? '', reinvest: cf.reinvestRatePct?.toString() ?? '', units: cf.unitsTotal?.toString() ?? '' });
  const [priceSteps, setPriceSteps] = useState('');
  const [speedSteps, setSpeedSteps] = useState('');
  const [importErrors, setImportErrors] = useState<{ line: number; message: string }[]>([]);
  const [dirty, setDirty] = useState(false);
  const { prompt } = useConfirm();
  const toast = useToast();
  useEffect(() => setPeriods((p) => Math.max(p, periodCount(lines), 1)), [lines]);
  const grid = toGrid(lines, scenario, periods);
  const setGrid = (rows: GridRow[]) => { setLines(fromGrid(rows, scenario, lines)); setDirty(true); };
  const setCell = (ri: number, pi: number, v: number) => setGrid(grid.map((r, i) => (i === ri ? { ...r, amounts: r.amounts.map((a, j) => (j === pi ? v : a)) } : r)));
  const addRow = async (direction: 'INFLOW' | 'OUTFLOW') => {
    const code = (await prompt({ title: t(direction === 'INFLOW' ? 'ivmAnalytics.addInflow' : 'ivmAnalytics.addOutflow'), label: t('ivmAnalytics.codeAsk'),
      required: true, confirmLabel: t('ivmAnalytics.addRowConfirm') }))?.trim().toUpperCase();
    if (!code) return;
    setGrid([...grid, { direction, categoryCode: code, description: null, amounts: Array(periods).fill(0) }]);
  };
  return (
    <Card title={t('ivmAnalytics.schedule')}>
      {[save, compute, imp].map((m, i) => m.isError && <div key={i} className="mb-2"><ErrorState error={m.error} /></div>)}
      <div className="grid gap-3 sm:grid-cols-3 lg:grid-cols-6">
        <Select label={t('ivmAnalytics.periodUnit')} value={s.periodUnit} disabled={!editable} placeholder="—"
          options={(['MONTH', 'QUARTER', 'YEAR'] as PeriodUnit[]).map((u) => ({ value: u, label: t(`ivmAnalytics.unit.${u}`) }))}
          onChange={(e) => { setS({ ...s, periodUnit: e.target.value }); setDirty(true); }} />
        <DatePicker label={t('ivmAnalytics.startDate')} value={s.startDate} disabled={!editable} onChange={(v) => { setS({ ...s, startDate: v }); setDirty(true); }} />
        {(['discount', 'finance', 'reinvest', 'units'] as const).map((k) => (
          <Input key={k} label={t(`ivmAnalytics.${k}`)} value={s[k]} disabled={!editable} inputMode="decimal" numeric
            onChange={(e) => { setS({ ...s, [k]: e.target.value }); setDirty(true); }} />
        ))}
      </div>
      <Tabs className="mt-4" variant="pill" label={t('ivmAnalytics.scenarioTabs')} value={scenario} onChange={setScenario}
        items={SCENARIOS.map((sc) => ({ id: sc, label: t(`ivmAnalytics.scenario.${sc}`) }))} />
      <div className="mt-3 overflow-x-auto rounded-md border border-line scrollbar-thin">
        <table className="text-sm" aria-label={t('ivmAnalytics.gridCaption', { scenario: t(`ivmAnalytics.scenario.${scenario}`) })}>
          <thead><tr className="text-left text-caption text-ink-muted"><th scope="col" className="sticky left-0 border-b border-line bg-surface px-3 py-2 font-medium">{t('ivmAnalytics.category')}</th>
            {Array.from({ length: periods }, (_, p) => <th key={p} scope="col" className="border-b border-line px-2 py-2 text-right font-medium">{t('ivmAnalytics.period', { n: p })}</th>)}</tr></thead>
          <tbody>
            {grid.length === 0 && <tr><td colSpan={periods + 1} className="px-3 py-3 text-ink-muted">{t('ivmAnalytics.emptyGrid')}</td></tr>}
            {grid.map((r, ri) => (
              <tr key={`${r.direction}|${r.categoryCode}`} className="border-t border-line">
                <th scope="row" className="sticky left-0 whitespace-nowrap bg-surface px-3 py-1.5 text-left font-normal">
                  <Badge size="sm" tone={r.direction === 'INFLOW' ? 'success' : 'warning'} className="mr-1.5">{t(`ivmAnalytics.dir.${r.direction}`)}</Badge>
                  <span className="font-mono">{r.categoryCode}</span>
                  {cf.unbudgetedCodes.includes(r.categoryCode) && (
                    <span className="ml-1 inline-flex align-middle text-warning-fg" title={t('ivmAnalytics.unbudgeted')}>
                      <AlertTriangle className="h-3.5 w-3.5" aria-hidden /><span className="sr-only">{t('ivmAnalytics.unbudgeted')}</span>
                    </span>
                  )}
                </th>
                {r.amounts.map((a, pi) => (
                  <td key={pi} className="px-1 py-1 text-right">{editable
                    ? <input className={cellInput} inputMode="numeric" value={a ? String(a) : ''} aria-label={`${r.categoryCode} ${t('ivmAnalytics.period', { n: pi })}`}
                        onChange={(e) => setCell(ri, pi, num(e.target.value))} />
                    : <span className="num px-1">{a ? formatFull(a, 'VND') : ''}</span>}</td>
                ))}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {editable && cf.costCodes.length > 0 && (
        <p className="mt-2 text-caption text-ink-muted">{t('ivmAnalytics.budgetCodes')}: {cf.costCodes.map((c) => `${c.code} (${c.description})`).join(', ')}</p>
      )}
      {importErrors.length > 0 && <ul role="alert" className="mt-2 rounded-md bg-danger-soft p-2 text-caption text-danger-fg">{importErrors.slice(0, 20).map((e, i) => <li key={i}>{e.line > 0 && `${e.line}: `}{e.message}</li>)}</ul>}
      {editable && (
        <div className="mt-3 flex flex-wrap items-end gap-2">
          <Button onClick={() => void addRow('INFLOW')}>{t('ivmAnalytics.addInflow')}</Button>
          <Button onClick={() => void addRow('OUTFLOW')}>{t('ivmAnalytics.addOutflow')}</Button>
          <Button onClick={() => setPeriods((p) => Math.min(p + 1, 601))}>{t('ivmAnalytics.addPeriod')}</Button>
          <input ref={fileRef} type="file" accept=".xlsx,.csv" className="hidden" onChange={(e) => {
            const file = e.target.files?.[0];
            if (!file) return;
            imp.mutate({ id, file }, { onSuccess: (r) => { setLines(r.lines); setImportErrors(r.errors); setDirty(true); } });
            e.target.value = '';
          }} />
          <Button loading={imp.isPending} onClick={() => fileRef.current?.click()}>{t('ivmAnalytics.import')}</Button>
          <Button variant="primary" loading={save.isPending} onClick={() => save.mutate({ id, body: { periodUnit: s.periodUnit || null, startDate: s.startDate || null,
            discountRatePct: optNum(s.discount), financeRatePct: optNum(s.finance), reinvestRatePct: optNum(s.reinvest), unitsTotal: optNum(s.units),
            lines, rowVersion: cf.rowVersion } }, { onSuccess: () => { setDirty(false); toast.show({ tone: 'success', title: t('ivmAnalytics.saved') }); } })}>{t('ivmAnalytics.save')}</Button>
        </div>
      )}
      {editable && (
        <div className="mt-3 flex flex-wrap items-end gap-2 border-t border-line pt-3">
          <Input label={t('ivmAnalytics.priceSteps')} value={priceSteps} placeholder="-10; 10" onChange={(e) => setPriceSteps(e.target.value)} className="w-full sm:w-56" />
          <Input label={t('ivmAnalytics.speedSteps')} value={speedSteps} placeholder="-20; 20" onChange={(e) => setSpeedSteps(e.target.value)} className="w-full sm:w-56" />
          <Button variant="primary" disabled={dirty} loading={compute.isPending}
            onClick={() => compute.mutate({ id, priceSteps: parseSteps(priceSteps), speedSteps: parseSteps(speedSteps) },
              { onSuccess: () => toast.show({ tone: 'success', title: t('ivmAnalytics.computed') }) })}>{t('ivmAnalytics.compute')}</Button>
          {dirty && <span role="status" className="text-caption text-warning-fg">{t('ivmAnalytics.saveFirst')}</span>}
        </div>
      )}
      <p className="mt-3 text-caption text-ink-muted">{t('ivmAnalytics.hint', { revision: cf.revision })}</p>
    </Card>
  );
}

function irrText(m: ScenarioMetrics, t: TFunction) {
  if (m.irrStatus === 'OK') return pct(m.irrAnnualPct);
  if (m.irrStatus === 'MULTIPLE') return t('ivmAnalytics.irr.MULTIPLE', { roots: m.irrRootsAnnualPct.map((r) => pct(r)).join('; ') });
  return t(`ivmAnalytics.irr.${m.irrStatus}`);
}

function Results({ snapshot }: { snapshot: Snapshot }) {
  const { t } = useTranslation();
  const r = snapshot.result;
  const base = r.scenarios.find((s) => s.scenario === 'BASE') ?? r.scenarios[0];
  if (!base) return null;
  const cards: [string, string][] = [
    ['npv', formatCompact(base.npv, 'VND', true)], ['irr', irrText(base, t)], ['mirr', pct(base.mirrAnnualPct)],
    ['payback', base.paybackYears === null ? t('ivmAnalytics.never') : t('ivmAnalytics.years', { n: formatNumber(base.paybackYears) })],
    ['discountedPayback', base.discountedPaybackYears === null ? t('ivmAnalytics.never') : t('ivmAnalytics.years', { n: formatNumber(base.discountedPaybackYears) })],
    ['profit', formatCompact(base.profit, 'VND', true)], ['roi', pct(base.roiPct)], ['margin', pct(base.marginPct)],
    ['breakEven', `${pct(base.breakEvenSellThroughPct)}${base.breakEvenUnits !== null ? ` · ${t('ivmAnalytics.units', { n: base.breakEvenUnits })}` : ''}`],
    ['peakFunding', formatCompact(base.peakFunding, 'VND', true)],
  ];
  const cats = base.periods.map((p) => t('ivmAnalytics.period', { n: p.periodNo }));
  const cumulative: CategoryData = { categories: cats, unit: 'VND', series: [
    { key: 'cum', label: t('ivmAnalytics.cumulative'), values: base.periods.map((p) => p.cumulative) },
    { key: 'dcum', label: t('ivmAnalytics.discountedCumulative'), values: base.periods.map((p) => p.discountedCumulative) }] };
  const net: CategoryData = { categories: cats, unit: 'VND', series: [
    { key: 'in', label: t('ivmAnalytics.dir.INFLOW'), values: base.periods.map((p) => p.inflow) },
    { key: 'out', label: t('ivmAnalytics.dir.OUTFLOW'), values: base.periods.map((p) => -p.outflow) }] };
  const speeds = r.speedSteps;
  return (
    <Card title={t('ivmAnalytics.results')}>
      <p className="mb-3 flex flex-wrap items-center gap-2 text-caption text-ink-muted">
        {t('ivmAnalytics.snapshotMeta', { revision: snapshot.revision, at: formatDateTime(snapshot.computedAt), rate: pct(r.discountRatePct),
          unit: t(`ivmAnalytics.unit.${r.periodUnit}`) })}
        {snapshot.isFrozen && <Badge size="sm" tone="success">{t('ivmAnalytics.frozen')}</Badge>}
        {!snapshot.isCurrent && <Badge size="sm" tone="warning">{t('ivmAnalytics.stale')}</Badge>}
      </p>
      <div className="grid grid-cols-2 gap-3 md:grid-cols-5" data-testid="ivm-cards">
        {cards.map(([k, v]) => (
          <div key={k} className="min-w-0 rounded-lg border border-line bg-surface p-3 shadow-card" title={t(`ivmAnalytics.def.${k}`)}>
            <div className="truncate text-caption font-medium text-ink-muted">{t(`ivmAnalytics.metric.${k}`)}</div>
            <div className="num mt-1 break-words text-headline text-ink">{v}</div>
          </div>
        ))}
      </div>
      <div className="mt-4 grid gap-4 lg:grid-cols-2">
        <div className="h-64"><LineChart data={cumulative} title={t('ivmAnalytics.cumulative')} /></div>
        <div className="h-64"><BarChart data={net} stacked title={t('ivmAnalytics.netChart')} /></div>
      </div>
      {r.scenarios.length > 1 && (
        <>
          <h3 className="mt-6 text-headline text-ink">{t('ivmAnalytics.scenarioCompare')}</h3>
          <div className="mt-1 rounded-md border border-line"><DataTable caption={t('ivmAnalytics.scenarioCompare')} columns={scenarioColumns(t)} rows={r.scenarios}
            rowKey={(m) => m.scenario} density="compact" /></div>
        </>
      )}
      {r.sensitivity.length > 1 && (
        <>
          <h3 className="mt-6 text-headline text-ink">{t('ivmAnalytics.sensitivity')}</h3>
          <div className="mt-1 overflow-x-auto rounded-md border border-line scrollbar-thin">
            <table className="w-full text-sm" data-testid="ivm-sensitivity">
              <thead><tr className="text-caption text-ink-muted"><th scope="col" className="border-b border-line px-3 py-2 text-left font-medium">{t('ivmAnalytics.priceVsSpeed')}</th>
                {speeds.map((sp) => <th key={sp} scope="col" className="border-b border-line px-3 py-2 text-right font-medium">{t('ivmAnalytics.speedHead', { n: sp })}</th>)}</tr></thead>
              <tbody>{r.priceSteps.map((pr) => (
                <tr key={pr} className="border-t border-line"><th scope="row" className="px-3 py-1.5 text-left font-normal">{t('ivmAnalytics.priceHead', { n: pr })}</th>
                  {speeds.map((sp) => {
                    const c = r.sensitivity.find((x) => x.pricePct === pr && x.speedPct === sp);
                    return <td key={sp} className={cx('num px-3 py-1.5 text-right', pr === 0 && sp === 0 && 'bg-primary-soft font-semibold')}>
                      {c ? <>{formatCompact(c.npv, 'VND', true)}<div className="text-footnote text-ink-muted">IRR {c.irrStatus === 'OK' ? pct(c.irrAnnualPct) : t(`ivmAnalytics.irr.${c.irrStatus}`, { roots: '' })}</div></> : '—'}
                    </td>;
                  })}
                </tr>
              ))}</tbody>
            </table>
          </div>
        </>
      )}
      <p className="mt-4 text-caption text-ink-muted">{t('ivmAnalytics.footnote')}</p>
    </Card>
  );
}

function scenarioColumns(t: TFunction): DataColumn<ScenarioMetrics>[] {
  const years = (v: number | null) => (v === null ? t('ivmAnalytics.never') : t('ivmAnalytics.years', { n: formatNumber(v) }));
  return [
    { key: 'scenario', header: t('ivmAnalytics.scenarioCol'), cell: (m) => t(`ivmAnalytics.scenario.${m.scenario}`) },
    { key: 'npv', header: 'NPV', numeric: true, cell: (m) => formatFull(m.npv, 'VND') },
    { key: 'irr', header: 'IRR', numeric: true, cell: (m) => irrText(m, t) },
    { key: 'profit', header: t('ivmAnalytics.metric.profit'), numeric: true, cell: (m) => formatFull(m.profit, 'VND') },
    { key: 'payback', header: t('ivmAnalytics.metric.payback'), numeric: true, cell: (m) => years(m.paybackYears) },
    { key: 'peak', header: t('ivmAnalytics.metric.peakFunding'), numeric: true, cell: (m) => formatFull(m.peakFunding, 'VND') },
  ];
}
