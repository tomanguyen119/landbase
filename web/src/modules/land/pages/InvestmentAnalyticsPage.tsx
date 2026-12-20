import { useCallback, useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import type { TFunction } from 'i18next';
import { useParams } from 'react-router';
import { Button, Card, cx, EmptyState, ErrorState, Loading, PageHeader } from '../../../design-system';
import { BarChart, ChartFrame, formatCompact, formatFull, LineChart, type CategoryData } from '../../../design-system/charts';
import { formatDate, formatDateTime } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import {
  fromGrid, parseSteps, pct, periodCount, SCENARIOS, toGrid, useCaseAnalytics, useCashFlow, useCompute, useImportCashFlow, useSaveCashFlow,
  type CashFlow, type CashFlowLine, type GridRow, type PeriodUnit, type Scenario, type ScenarioMetrics, type Snapshot,
} from '../analytics';
import { TypedInput } from '../../../design-system/DateInput';

const input = 'rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm';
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
      <PageHeader title={an.data ? an.data.title : t('ivmAnalytics.title')} back={{ to: '/app/ivm/cases', label: t('land.casesTitle') }}>
        {an.data && <span className="inline-flex items-center gap-2"><span className="font-mono text-ink-subtle">{an.data.caseNo}</span>
          <span aria-hidden className="text-ink-subtle">·</span>{t('ivmAnalytics.title')}</span>}
      </PageHeader>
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
  useEffect(() => setPeriods((p) => Math.max(p, periodCount(lines), 1)), [lines]);
  const grid = toGrid(lines, scenario, periods);
  const setGrid = (rows: GridRow[]) => { setLines(fromGrid(rows, scenario, lines)); setDirty(true); };
  const setCell = (ri: number, pi: number, v: number) => setGrid(grid.map((r, i) => (i === ri ? { ...r, amounts: r.amounts.map((a, j) => (j === pi ? v : a)) } : r)));
  const addRow = (direction: 'INFLOW' | 'OUTFLOW') => {
    const code = window.prompt(t('ivmAnalytics.codeAsk'))?.trim().toUpperCase();
    if (!code) return;
    setGrid([...grid, { direction, categoryCode: code, description: null, amounts: Array(periods).fill(0) }]);
  };
  return (
    <Card title={t('ivmAnalytics.schedule')}>
      {[save, compute, imp].map((m, i) => m.isError && <div key={i} className="mb-2"><ErrorState error={m.error} /></div>)}
      {editable ? (
      <div className="grid gap-2 sm:grid-cols-6">
          <label className="text-sm"><span className="mb-1 block text-ink-muted">{t('ivmAnalytics.periodUnit')}</span>
            <select className={input} value={s.periodUnit} disabled={!editable} onChange={(e) => { setS({ ...s, periodUnit: e.target.value }); setDirty(true); }}>
              <option value="">—</option>{(['MONTH', 'QUARTER', 'YEAR'] as PeriodUnit[]).map((u) => <option key={u} value={u}>{t(`ivmAnalytics.unit.${u}`)}</option>)}
            </select></label>
          {([['startDate', 'date', 'startDate'], ['discount', 'text', 'discount'], ['finance', 'text', 'finance'], ['reinvest', 'text', 'reinvest'],
            ['units', 'text', 'unitsTotal']] as const).map(([k, type, label]) => (
            <label key={k} className="text-sm"><span className="mb-1 block text-ink-muted">{t(`ivmAnalytics.${label}`)}</span>
              <TypedInput className={cx(input, 'w-full')} type={type} value={s[k]} disabled={!editable} inputMode={type === 'text' ? 'decimal' : undefined}
                onChange={(e) => { setS({ ...s, [k]: e.target.value }); setDirty(true); }} /></label>
          ))}
        </div>
      ) : (
        <dl className="grid grid-cols-2 gap-x-6 gap-y-3 rounded-xl bg-surface-2/60 px-4 py-3 text-sm sm:grid-cols-3 lg:grid-cols-6">
          {([
            ['periodUnit', s.periodUnit ? t(`ivmAnalytics.unit.${s.periodUnit}`) : '—'], ['startDate', formatDate(s.startDate)],
            ['discount', s.discount ? `${s.discount.replace('.', ',')}\u00a0%` : '—'], ['finance', s.finance ? `${s.finance.replace('.', ',')}\u00a0%` : '—'],
            ['reinvest', s.reinvest ? `${s.reinvest.replace('.', ',')}\u00a0%` : '—'], ['unitsTotal', s.units || '—'],
          ] as const).map(([k, v]) => (
            <div key={k} className="min-w-0"><dt className="text-xs text-ink-muted">{t(`ivmAnalytics.${k}`)}</dt>
              <dd className="mt-0.5 font-medium tabular-nums text-ink">{v}</dd></div>
          ))}
        </dl>
      )}
      <div className="mt-4 inline-flex gap-1 rounded-lg border border-line bg-surface p-1" role="tablist">
        {SCENARIOS.map((sc) => (
          <button key={sc} type="button" role="tab" aria-selected={sc === scenario}
            className={cx('rounded-md px-3 py-1 text-sm font-medium transition-colors', sc === scenario ? 'bg-primary text-white dark:text-navy' : 'text-ink-muted hover:bg-surface-2 hover:text-ink')}
            onClick={() => setScenario(sc)}>{t(`ivmAnalytics.scenario.${sc}`)}</button>
        ))}
      </div>
      <ScrollTable>
        <table className="w-full border-separate border-spacing-0 text-sm">
          <thead><tr className="text-left text-xs text-ink-muted">
            <th className={cx(stickyCol, 'z-[2] border-b border-line bg-surface-2 py-2 pl-3 pr-3 font-medium')}>{t('ivmAnalytics.category')}</th>
            {Array.from({ length: periods }, (_, p) => <th key={p} className="whitespace-nowrap border-b border-line bg-surface-2 px-3 py-2 text-right font-medium">{t('ivmAnalytics.period', { n: p })}</th>)}</tr></thead>
          <tbody>
            {grid.length === 0 && <tr><td colSpan={periods + 1} className="px-3 py-2 text-ink-subtle">{t('ivmAnalytics.emptyGrid')}</td></tr>}
            {grid.map((r, ri) => (
              <tr key={`${r.direction}|${r.categoryCode}`}>
                <td className={cx(stickyCol, 'whitespace-nowrap border-b border-line bg-surface py-2 pl-3 pr-4')}>
                  <span className={cx('mr-1.5 rounded px-1 text-xs', r.direction === 'INFLOW' ? 'bg-success-soft text-success-fg' : 'bg-warning-soft text-warning-fg')}>
                    {t(`ivmAnalytics.dir.${r.direction}`)}</span>
                  {(() => {
                    // line name first (the line's own description, else the budget code's); the code only while editing, where it is what you type
                    const name = r.description ?? cf.costCodes.find((c) => c.code === r.categoryCode)?.description;
                    return name
                      ? <><span className="font-medium text-ink">{name}</span>{editable && <span className="ml-1.5 font-mono text-xs text-ink-subtle">{r.categoryCode}</span>}</>
                      : <span className="font-mono">{r.categoryCode}</span>;
                  })()}
                  {editable && cf.unbudgetedCodes.includes(r.categoryCode) && <span className="ml-1 text-xs text-warning" title={t('ivmAnalytics.unbudgeted')}>⚠</span>}
                </td>
                {r.amounts.map((a, pi) => (
                  <td key={pi} className="whitespace-nowrap border-b border-line px-3 py-2 text-right">{editable
                    ? <input className={cx(input, 'w-32 text-right')} inputMode="numeric" value={a ? String(a) : ''} aria-label={`${r.categoryCode} ${t('ivmAnalytics.period', { n: pi })}`}
                        onChange={(e) => setCell(ri, pi, num(e.target.value))} />
                    : a ? <span className="tabular-nums" title={formatFull(a, 'VND')}>{formatCompact(a, 'VND', true)}</span> : <span className="text-ink-subtle">–</span>}</td>
                ))}
              </tr>
            ))}
            {grid.length > 0 && (() => {
              const net = Array.from({ length: periods }, (_, p) => grid.reduce((sum, r) => sum + (r.direction === 'INFLOW' ? 1 : -1) * (r.amounts[p] ?? 0), 0));
              return (
                <tr className="font-semibold">
                  <td className={cx(stickyCol, 'whitespace-nowrap bg-surface-2 py-2 pl-3 pr-4 text-ink')}>{t('ivmAnalytics.netRow')}</td>
                  {net.map((v, p) => (
                    <td key={p} className={cx('whitespace-nowrap bg-surface-2 px-3 py-2 text-right tabular-nums', v < 0 ? 'text-danger-fg' : 'text-ink')} title={formatFull(v, 'VND')}>
                      {v ? formatCompact(v, 'VND', true) : '–'}</td>
                  ))}
                </tr>
              );
            })()}
          </tbody>
        </table>
      </ScrollTable>
      {!editable && cf.unbudgetedCodes.length > 0 && (
        <p className="mt-2 text-xs text-ink-subtle">{t('ivmAnalytics.unbudgetedNote', { n: cf.unbudgetedCodes.length })}</p>
      )}
      {editable && cf.costCodes.length > 0 && (
        <p className="mt-2 text-xs text-ink-muted">{t('ivmAnalytics.budgetCodes')}: {cf.costCodes.map((c) => `${c.code} (${c.description})`).join(', ')}</p>
      )}
      {importErrors.length > 0 && <ul className="mt-2 text-xs text-danger">{importErrors.slice(0, 20).map((e, i) => <li key={i}>{e.line > 0 && `${e.line}: `}{e.message}</li>)}</ul>}
      {editable && (
        <div className="mt-3 flex flex-wrap items-end gap-2">
          <Button onClick={() => addRow('INFLOW')}>{t('ivmAnalytics.addInflow')}</Button>
          <Button onClick={() => addRow('OUTFLOW')}>{t('ivmAnalytics.addOutflow')}</Button>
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
            lines, rowVersion: cf.rowVersion } }, { onSuccess: () => setDirty(false) })}>{t('ivmAnalytics.save')}</Button>
        </div>
      )}
      {editable && (
        <div className="mt-3 flex flex-wrap items-end gap-2 border-t border-line pt-3">
          <label className="text-sm"><span className="mb-1 block text-ink-muted">{t('ivmAnalytics.priceSteps')}</span>
            <input className={input} value={priceSteps} placeholder="-10; 10" onChange={(e) => setPriceSteps(e.target.value)} /></label>
          <label className="text-sm"><span className="mb-1 block text-ink-muted">{t('ivmAnalytics.speedSteps')}</span>
            <input className={input} value={speedSteps} placeholder="-20; 20" onChange={(e) => setSpeedSteps(e.target.value)} /></label>
          <Button variant="primary" disabled={dirty} loading={compute.isPending}
            onClick={() => compute.mutate({ id, priceSteps: parseSteps(priceSteps), speedSteps: parseSteps(speedSteps) })}>{t('ivmAnalytics.compute')}</Button>
          {dirty && <span className="text-xs text-warning">{t('ivmAnalytics.saveFirst')}</span>}
        </div>
      )}
      <p className="mt-3 text-xs text-ink-subtle">{t('ivmAnalytics.hint', { revision: cf.revision })}</p>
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
    ['payback', base.paybackYears === null ? t('ivmAnalytics.never') : t('ivmAnalytics.years', { n: base.paybackYears.toLocaleString('vi-VN', { maximumFractionDigits: 1 }) })],
    ['discountedPayback', base.discountedPaybackYears === null ? t('ivmAnalytics.never') : t('ivmAnalytics.years', { n: base.discountedPaybackYears.toLocaleString('vi-VN', { maximumFractionDigits: 1 }) })],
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
  const hero = cards.slice(0, 5), more = cards.slice(5);
  return (
    <Card title={t('ivmAnalytics.results')}>
      <p className="mb-4 flex flex-wrap items-center gap-2 text-xs text-ink-subtle">
        {t('ivmAnalytics.snapshotMeta', { revision: snapshot.revision, at: formatDateTime(snapshot.computedAt), rate: pct(r.discountRatePct),
          unit: t(`ivmAnalytics.unit.${r.periodUnit}`) })}
        {snapshot.isFrozen && <span className="lb-pill bg-success-soft text-success-fg">{t('ivmAnalytics.frozen')}</span>}
        {!snapshot.isCurrent && <span className="lb-pill bg-warning-soft text-warning-fg">{t('ivmAnalytics.stale')}</span>}
      </p>
      <div className="grid grid-cols-2 gap-3 md:grid-cols-5" data-testid="ivm-cards">
        {hero.map(([k, v]) => (
          <div key={k} className="rounded-xl border border-line bg-surface p-4" title={t(`ivmAnalytics.def.${k}`)}>
            <div className="text-xs font-medium text-ink-muted">{t(`ivmAnalytics.metric.${k}`)}</div>
            <div className="mt-1.5 font-display text-2xl font-semibold tabular-nums tracking-tight text-ink">{v}</div>
          </div>
        ))}
        {more.map(([k, v]) => (
          <div key={k} className="rounded-xl bg-surface-2/70 px-4 py-3" title={t(`ivmAnalytics.def.${k}`)}>
            <div className="text-xs text-ink-muted">{t(`ivmAnalytics.metric.${k}`)}</div>
            <div className="mt-1 text-base font-semibold tabular-nums text-ink">{v}</div>
          </div>
        ))}
      </div>
      <div className="mt-5 grid gap-4 lg:grid-cols-2">
        {([['cumulative', <LineChart key="l" data={cumulative} title={t('ivmAnalytics.cumulative')} />],
          ['netChart', <BarChart key="b" data={net} stacked title={t('ivmAnalytics.netChart')} />]] as const).map(([k, chart]) => (
          <section key={k} className="flex flex-col rounded-xl border border-line p-4">
            <h3 className="mb-2 text-sm font-semibold text-ink">{t(`ivmAnalytics.${k}`)}</h3>
            <div className="h-64"><ChartFrame>{chart}</ChartFrame></div>
          </section>
        ))}
      </div>
      {r.scenarios.length > 1 && (
        <>
          <h3 className="mb-2 mt-6 text-sm font-semibold text-ink">{t('ivmAnalytics.scenarioCompare')}</h3>
          <div className="overflow-x-auto rounded-xl border border-line">
          <table className="w-full text-sm">
            <thead className="bg-surface-2 text-xs text-ink-muted"><tr className="text-left [&>th]:px-4 [&>th]:py-2 [&>th]:font-medium">
              <th>{t('ivmAnalytics.scenarioCol')}</th><th className="text-right">NPV</th><th className="text-right">IRR</th>
              <th className="text-right">{t('ivmAnalytics.metric.profit')}</th><th className="text-right">{t('ivmAnalytics.metric.payback')}</th>
              <th className="text-right">{t('ivmAnalytics.metric.peakFunding')}</th></tr></thead>
            <tbody>{r.scenarios.map((m) => (
              <tr key={m.scenario} className={cx('border-t border-line [&>td]:whitespace-nowrap [&>td]:px-4 [&>td]:py-2.5', m.scenario === 'BASE' && 'font-medium')}>
                <td>{t(`ivmAnalytics.scenario.${m.scenario}`)}</td>
                <td className="text-right tabular-nums" title={formatFull(m.npv, 'VND')}>{formatCompact(m.npv, 'VND', true)}</td><td className="text-right tabular-nums">{irrText(m, t)}</td>
                <td className="text-right tabular-nums" title={formatFull(m.profit, 'VND')}>{formatCompact(m.profit, 'VND', true)}</td>
                <td className="text-right tabular-nums">{m.paybackYears === null ? t('ivmAnalytics.never') : t('ivmAnalytics.years', { n: m.paybackYears.toLocaleString('vi-VN', { maximumFractionDigits: 1 }) })}</td>
                <td className="text-right tabular-nums" title={formatFull(m.peakFunding, 'VND')}>{formatCompact(m.peakFunding, 'VND', true)}</td></tr>
            ))}</tbody>
          </table>
          </div>
        </>
      )}
      {r.sensitivity.length > 1 && (
        <>
          <h3 className="mb-2 mt-6 text-sm font-semibold text-ink">{t('ivmAnalytics.sensitivity')}</h3>
          <div className="overflow-x-auto rounded-xl border border-line">
            <table className="w-full text-sm" data-testid="ivm-sensitivity">
              <thead className="bg-surface-2 text-xs text-ink-muted"><tr><th className="px-4 py-2 text-left font-medium">{t('ivmAnalytics.priceVsSpeed')}</th>
                {speeds.map((sp) => <th key={sp} className="px-4 py-2 text-right font-medium">{t('ivmAnalytics.speedHead', { n: sp })}</th>)}</tr></thead>
              <tbody>{r.priceSteps.map((pr) => (
                <tr key={pr} className="border-t border-line"><th className="px-4 py-2.5 text-left font-normal text-ink-muted">{t('ivmAnalytics.priceHead', { n: pr })}</th>
                  {speeds.map((sp) => {
                    const c = r.sensitivity.find((x) => x.pricePct === pr && x.speedPct === sp);
                    return <td key={sp} className={cx('whitespace-nowrap px-4 py-2.5 text-right tabular-nums', pr === 0 && sp === 0 && 'bg-primary-soft font-semibold')}>
                      {c ? <>{formatCompact(c.npv, 'VND', true)}<div className="text-[11px] text-ink-subtle">IRR {c.irrStatus === 'OK' ? pct(c.irrAnnualPct) : (c.irrStatus === 'MULTIPLE' ? t('ivmAnalytics.irr.multipleShort') : t(`ivmAnalytics.irr.${c.irrStatus}`))}</div></> : '—'}
                    </td>;
                  })}
                </tr>
              ))}</tbody>
            </table>
          </div>
        </>
      )}
      <p className="mt-4 text-xs text-ink-subtle">{t('ivmAnalytics.footnote')}</p>
    </Card>
  );
}

/** First column of the cash-flow grid stays put while the periods scroll, with a hairline on its right edge. */
const stickyCol = 'sticky left-0 z-[1] shadow-[inset_-1px_0_0_rgb(var(--line))]';

/**
 * Horizontal scroller for the wide period grid: a framed box with a visible scrollbar, and a soft fade on
 * its right edge while more periods are hidden, so "Kỳ 14" is clearly reachable instead of looking cut off.
 */
function ScrollTable({ children }: { children: React.ReactNode }) {
  const ref = useRef<HTMLDivElement>(null);
  const [more, setMore] = useState(false);
  const measure = useCallback(() => {
    const el = ref.current;
    if (el) setMore(el.scrollLeft + el.clientWidth < el.scrollWidth - 2);
  }, []);
  useEffect(() => {
    measure();
    const ro = new ResizeObserver(measure);
    if (ref.current) ro.observe(ref.current);
    return () => ro.disconnect();
  }, [measure]);
  // only the right edge fades: the sticky first column on the left must stay crisp
  const mask = more ? 'linear-gradient(to right, #000 calc(100% - 2.5rem), transparent)' : undefined;
  return (
    <div className="relative mt-3 overflow-hidden rounded-lg border border-line">
      <div ref={ref} onScroll={measure} className="lb-scroll overflow-x-auto" style={{ maskImage: mask, WebkitMaskImage: mask }}>
        {children}
      </div>
    </div>
  );
}
