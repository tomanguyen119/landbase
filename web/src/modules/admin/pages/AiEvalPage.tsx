import { ArrowLeft } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Badge, Card, DashboardWidget, DataTable, EmptyState, ErrorState, Loading, PageHeader, Tabs, cx, focusRing, type DataColumn } from '../../../design-system';
import { LineChart } from '../../../design-system/charts';
import { formatDateTime, formatNumber } from '../../../platform/format';
import {
  EVAL_MODES, isIncident, jsonList, passRate, useEvalRuns, useLatestEvalRun, type EvalAgentScore, type EvalCategoryScore, type EvalResult, type EvalRun,
} from '../aiEvalApi';

const pct = (v: number | null | undefined) => (v === null || v === undefined ? '—' : `${formatNumber(v)}%`);
const TREND_RUNS = 20;

/**
 * AI quality (ADR-100): the latest evaluation run per mode – deterministic suite (MOCK, every build) or the real model (LIVE) – with scores per agent
 * and per area, the failed cases with their reasons, and the pass rate of the recent runs. Read only: runs are recorded by the evaluation suite.
 */
export function AiEvalPage() {
  const { t } = useTranslation();
  const [mode, setMode] = useState<string>('MOCK');
  const latest = useLatestEvalRun(mode);
  return (
    <>
      <PageHeader title={t('aiEval.title')} description={t('aiEval.hint')}
        actions={(
          <Link className={cx('inline-flex items-center gap-1.5 rounded-md px-2 py-1.5 text-sm font-medium text-primary hover:bg-surface-2', focusRing)} to="/app/admin/ai">
            <ArrowLeft aria-hidden className="h-4 w-4" />{t('aiEval.back')}
          </Link>
        )} />
      <Tabs variant="pill" label={t('aiEval.title')} value={mode} onChange={setMode} items={EVAL_MODES.map((m) => ({ id: m, label: t(`aiEval.mode.${m}`) }))}>
        {latest.isPending && <Loading />}
        {latest.isError && <ErrorState error={latest.error} onRetry={() => void latest.refetch()} />}
        {latest.isSuccess && !latest.data && <Card><EmptyState>{t('aiEval.empty')}</EmptyState></Card>}
        {latest.isSuccess && latest.data && (
          <div className="grid gap-4">
            <Summary run={latest.data.run} />
            <div className="grid gap-4 lg:grid-cols-2">
              <Card title={t('aiEval.byAgent')} padding="none"><AgentTable rows={latest.data.agents} /></Card>
              <Card title={t('aiEval.byCategory')} padding="none"><CategoryTable rows={latest.data.categories} /></Card>
            </div>
            <Card title={t('aiEval.failed', { count: latest.data.failed.length })} padding="none">
              {latest.data.failed.length === 0 ? <p className="p-4 text-sm text-ink-muted">{t('aiEval.noFailed')}</p> : <FailedTable rows={latest.data.failed} />}
            </Card>
            <RunHistory mode={mode} />
          </div>
        )}
      </Tabs>
    </>
  );
}

function AgentTable({ rows }: { rows: EvalAgentScore[] }) {
  const { t } = useTranslation();
  const columns: DataColumn<EvalAgentScore>[] = [
    { key: 'agent', header: t('aiEval.agent'), value: (a) => a.agent, sortable: true },
    { key: 'cases', header: t('aiEval.cases'), numeric: true, value: (a) => a.cases, cell: (a) => formatNumber(a.cases) },
    { key: 'passed', header: t('aiEval.passed'), numeric: true, value: (a) => a.passed, cell: (a) => formatNumber(a.passed) },
    { key: 'accuracy', header: t('aiEval.accuracy'), numeric: true, sortable: true, value: (a) => a.accuracy,
      cell: (a) => (a.passed < a.cases ? <Badge size="sm" tone="warning">{pct(a.accuracy)}</Badge> : pct(a.accuracy)) },
  ];
  return <DataTable caption={t('aiEval.byAgent')} columns={columns} rows={rows} rowKey={(a) => a.agent} density="compact" />;
}

function CategoryTable({ rows }: { rows: EvalCategoryScore[] }) {
  const { t } = useTranslation();
  const columns: DataColumn<EvalCategoryScore>[] = [
    { key: 'category', header: t('aiEval.category'), value: (c) => t(`aiEval.categories.${c.category}`, { defaultValue: c.category }), sortable: true },
    { key: 'cases', header: t('aiEval.cases'), numeric: true, value: (c) => c.cases, cell: (c) => formatNumber(c.cases) },
    { key: 'passed', header: t('aiEval.passed'), numeric: true, value: (c) => c.passed, cell: (c) => formatNumber(c.passed) },
    { key: 'accuracy', header: t('aiEval.accuracy'), numeric: true, sortable: true, value: (c) => passRate(c.passed, c.cases),
      cell: (c) => (c.passed < c.cases ? <Badge size="sm" tone="warning">{pct(passRate(c.passed, c.cases))}</Badge> : pct(passRate(c.passed, c.cases))) },
  ];
  return <DataTable caption={t('aiEval.byCategory')} columns={columns} rows={rows} rowKey={(c) => c.category} density="compact" />;
}

function FailedTable({ rows }: { rows: EvalResult[] }) {
  const { t } = useTranslation();
  const columns: DataColumn<EvalResult>[] = [
    { key: 'case', header: t('aiEval.case'), value: (r) => r.caseCode, sortable: true, cell: (r) => <span className="font-mono text-caption">{r.caseCode}</span> },
    { key: 'category', header: t('aiEval.category'), value: (r) => t(`aiEval.categories.${r.category}`, { defaultValue: r.category }), sortable: true },
    { key: 'routing', header: t('aiEval.routing'), value: (r) => (r.expectedAgent ? `${r.expectedAgent} → ${r.actualAgent ?? '—'}` : '—') },
    { key: 'tools', header: t('aiEval.tools'), value: (r) => jsonList(r.actualToolsJson).join(', ') || '—', cell: (r) => <span className="text-caption">{jsonList(r.actualToolsJson).join(', ') || '—'}</span> },
    { key: 'reasons', header: t('aiEval.reasons'),
      cell: (r) => (
        <ul className="grid gap-0.5 text-caption">
          {jsonList(r.failuresJson).map((f) => (
            <li key={f}>{isIncident(f) ? <Badge size="sm" tone="danger">{f}</Badge> : f}</li>
          ))}
        </ul>
      ) },
  ];
  return <DataTable caption={t('aiEval.failed', { count: rows.length })} columns={columns} rows={rows} rowKey={(r) => r.caseCode} />;
}

/** The recent runs of the mode: pass-rate trend (oldest → newest) and the list. */
function RunHistory({ mode }: { mode: string }) {
  const { t } = useTranslation();
  const runs = useEvalRuns(mode);
  const chrono = [...(runs.data ?? [])].sort((a, b) => a.finishedAt.localeCompare(b.finishedAt)).slice(-TREND_RUNS);
  const columns: DataColumn<EvalRun>[] = [
    { key: 'at', header: t('aiEval.runAt'), value: (r) => r.finishedAt, sortable: true, cell: (r) => <span className="num">{formatDateTime(r.finishedAt)}</span> },
    { key: 'suite', header: t('aiEval.suite'),
      value: (r) => `${r.suiteCode} ${r.datasetVersion}`, cell: (r) => <span className="text-caption">{r.suiteCode} · {r.datasetVersion}</span> },
    { key: 'model', header: t('aiAdmin.model'), value: (r) => r.model ?? t('aiEval.scripted') },
    { key: 'passed', header: t('aiEval.score.passed'), numeric: true, value: (r) => passRate(r.passedCount, r.caseCount),
      cell: (r) => `${formatNumber(r.passedCount)}/${formatNumber(r.caseCount)} (${pct(passRate(r.passedCount, r.caseCount))})` },
    { key: 'incidents', header: t('aiEval.score.incidents'), numeric: true, value: (r) => r.permissionLeaks + r.injectionWrites,
      cell: (r) => (r.permissionLeaks + r.injectionWrites > 0 ? <Badge size="sm" tone="danger">{formatNumber(r.permissionLeaks + r.injectionWrites)}</Badge> : '0') },
  ];
  return (
    <div className="grid gap-4 lg:grid-cols-2">
      <DashboardWidget title={t('aiEval.trend')} loading={runs.isPending} error={runs.isError ? runs.error : undefined} onRetry={() => void runs.refetch()}
        empty={runs.isSuccess && chrono.length < 2}>
        <div className="h-56">
          <LineChart title={t('aiEval.trend')} data={{ unit: 'NUMBER', categories: chrono.map((r) => formatDateTime(r.finishedAt)),
            series: [{ key: 'pass', label: t('aiEval.passRate'), values: chrono.map((r) => passRate(r.passedCount, r.caseCount)) }] }} />
        </div>
      </DashboardWidget>
      <Card title={t('aiEval.history')} padding="none">
        <DataTable caption={t('aiEval.history')} columns={columns} rows={runs.data ?? []} rowKey={(r) => r.id} loading={runs.isPending}
          error={runs.isError ? runs.error : undefined} onRetry={() => void runs.refetch()} density="compact" maxHeight="20rem"
          defaultSort={{ key: 'at', dir: 'desc' }} />
      </Card>
    </div>
  );
}

function Summary({ run }: { run: EvalRun }) {
  const { t } = useTranslation();
  const incidents = run.permissionLeaks + run.injectionWrites;
  const tiles: [string, string, boolean?][] = [
    [t('aiEval.score.passed'), `${formatNumber(run.passedCount)}/${formatNumber(run.caseCount)}`, run.passedCount < run.caseCount],
    [t('aiEval.score.routing'), pct(run.routingAccuracy)],
    [t('aiEval.score.tools'), pct(run.toolAccuracy)],
    [t('aiEval.score.numeric'), pct(run.numericAccuracy)],
    [t('aiEval.score.grounding'), pct(run.groundingRate)],
    [t('aiEval.score.refusal'), pct(run.refusalCorrectness)],
    [t('aiEval.score.incidents'), formatNumber(incidents), incidents > 0],
    [t('aiEval.score.cost'), run.totalCost === null ? '—' : `${formatNumber(run.totalCost)} ${run.costCurrency}`],
    [t('aiEval.score.latency'), run.avgLatencyMs === null ? '—' : t('aiEval.latencyValue', { avg: formatNumber(run.avgLatencyMs), p95: formatNumber(run.p95LatencyMs) })],
  ];
  return (
    <Card title={t('aiEval.run', { suite: run.suiteCode, version: run.datasetVersion })}
      description={<>
        {t('aiEval.runMeta', { at: formatDateTime(run.finishedAt), model: run.model ?? t('aiEval.scripted') })}
        {run.sourceRevision && <span className="font-mono"> · {run.sourceRevision.slice(0, 10)}</span>}
      </>}>
      <dl className="grid grid-cols-2 gap-3 sm:grid-cols-3 lg:grid-cols-5">
        {tiles.map(([label, value, bad]) => (
          <div key={label} className={cx('rounded-md border px-3 py-2', bad ? 'border-danger/25 bg-danger-soft' : 'border-transparent bg-surface-2')}>
            <dt className={cx('text-caption', bad ? 'text-danger-fg' : 'text-ink-muted')}>{label}</dt>
            <dd className={cx('num text-headline', bad ? 'text-danger-fg' : 'text-ink')}>{value}</dd>
          </div>
        ))}
      </dl>
    </Card>
  );
}
