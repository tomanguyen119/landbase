import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Card, EmptyState, ErrorState, Loading, PageHeader } from '../../../design-system';
import { formatDateTime, formatNumber } from '../../../platform/format';
import { EVAL_MODES, isIncident, jsonList, passRate, useLatestEvalRun, type EvalRun } from '../aiEvalApi';
import { th } from './shared';

const pct = (v: number | null | undefined) => (v === null || v === undefined ? '—' : `${formatNumber(v)}%`);

/**
 * AI quality (ADR-100): the latest evaluation run per mode – deterministic suite (MOCK, every build) or the real model (LIVE) – with scores per agent
 * and per area, and the failed cases with their reasons. Read only: runs are recorded by the evaluation suite.
 */
export function AiEvalPage() {
  const { t } = useTranslation();
  const [mode, setMode] = useState<string>('MOCK');
  const latest = useLatestEvalRun(mode);
  return (
    <>
      <PageHeader title={t('aiEval.title')} actions={<Link className="text-sm text-primary hover:underline" to="/app/admin/ai">{t('aiEval.back')}</Link>} />
      <p className="mb-3 text-sm text-ink-muted">{t('aiEval.hint')}</p>
      <div className="mb-3 flex flex-wrap gap-1" role="tablist">
        {EVAL_MODES.map((m) => (
          <button key={m} role="tab" aria-selected={mode === m} onClick={() => setMode(m)}
            className={mode === m ? 'rounded bg-primary px-3 py-1 text-sm text-white' : 'rounded px-3 py-1 text-sm hover:bg-surface-2'}>{t(`aiEval.mode.${m}`)}</button>
        ))}
      </div>
      {latest.isPending && <Loading />}
      {latest.isError && <ErrorState error={latest.error} onRetry={() => void latest.refetch()} />}
      {latest.isSuccess && !latest.data && <EmptyState>{t('aiEval.empty')}</EmptyState>}
      {latest.isSuccess && latest.data && (
        <div className="grid gap-3">
          <Summary run={latest.data.run} />
          <div className="grid gap-3 lg:grid-cols-2">
            <Card title={t('aiEval.byAgent')}>
              <table className="w-full text-sm">
                <thead><tr><th className={th}>{t('aiEval.agent')}</th><th className={th}>{t('aiEval.cases')}</th><th className={th}>{t('aiEval.passed')}</th>
                  <th className={th}>{t('aiEval.accuracy')}</th></tr></thead>
                <tbody>
                  {latest.data.agents.map((a) => (
                    <tr key={a.agent} className="border-t border-line">
                      <td>{a.agent}</td><td>{formatNumber(a.cases)}</td><td>{formatNumber(a.passed)}</td>
                      <td className={a.passed < a.cases ? 'text-warning' : undefined}>{pct(a.accuracy)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </Card>
            <Card title={t('aiEval.byCategory')}>
              <table className="w-full text-sm">
                <thead><tr><th className={th}>{t('aiEval.category')}</th><th className={th}>{t('aiEval.cases')}</th><th className={th}>{t('aiEval.passed')}</th>
                  <th className={th}>{t('aiEval.accuracy')}</th></tr></thead>
                <tbody>
                  {latest.data.categories.map((c) => (
                    <tr key={c.category} className="border-t border-line">
                      <td>{t(`aiEval.categories.${c.category}`, { defaultValue: c.category })}</td><td>{formatNumber(c.cases)}</td>
                      <td>{formatNumber(c.passed)}</td><td>{pct(passRate(c.passed, c.cases))}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </Card>
          </div>
          <Card title={t('aiEval.failed', { count: latest.data.failed.length })}>
            {latest.data.failed.length === 0 ? <p className="text-sm text-ink-muted">{t('aiEval.noFailed')}</p> : (
              <table className="w-full text-sm">
                <thead><tr><th className={th}>{t('aiEval.case')}</th><th className={th}>{t('aiEval.category')}</th><th className={th}>{t('aiEval.routing')}</th>
                  <th className={th}>{t('aiEval.tools')}</th><th className={th}>{t('aiEval.reasons')}</th></tr></thead>
                <tbody>
                  {latest.data.failed.map((r) => (
                    <tr key={r.caseCode} className="border-t border-line align-top">
                      <td className="font-mono">{r.caseCode}</td>
                      <td>{t(`aiEval.categories.${r.category}`, { defaultValue: r.category })}</td>
                      <td>{r.expectedAgent ? `${r.expectedAgent} → ${r.actualAgent ?? '—'}` : '—'}</td>
                      <td className="text-xs">{jsonList(r.actualToolsJson).join(', ') || '—'}</td>
                      <td>
                        <ul className="grid gap-0.5 text-xs">
                          {jsonList(r.failuresJson).map((f) => <li key={f} className={isIncident(f) ? 'font-medium text-danger' : undefined}>{f}</li>)}
                        </ul>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
          </Card>
        </div>
      )}
    </>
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
    <Card title={t('aiEval.run', { suite: run.suiteCode, version: run.datasetVersion })}>
      <p className="mb-2 text-xs text-ink-muted">
        {t('aiEval.runMeta', { at: formatDateTime(run.finishedAt), model: run.model ?? t('aiEval.scripted') })}
        {run.sourceRevision && <span className="font-mono"> · {run.sourceRevision.slice(0, 10)}</span>}
      </p>
      <dl className="grid grid-cols-2 gap-3 sm:grid-cols-3 lg:grid-cols-5">
        {tiles.map(([label, value, bad]) => (
          <div key={label} className="rounded-md bg-surface-2 px-3 py-2">
            <dt className="text-xs text-ink-muted">{label}</dt>
            <dd className={bad ? 'text-lg font-semibold text-danger' : 'text-lg font-semibold'}>{value}</dd>
          </div>
        ))}
      </dl>
    </Card>
  );
}
