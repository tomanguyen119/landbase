import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Button, Card, EmptyState, ErrorState, Loading, PageHeader } from '../../../design-system';
import { formatVnd } from '../../../platform/format';
import { useAuthStore } from '../../../platform/auth/authStore';
import { useCan } from '../../../platform/permissions/useCan';
import { runActions, useDepreciationRun, useDepreciationRuns, usePrepareRun, useRunAction } from '../api';
import { inputCls } from './shared';

/** Monthly depreciation runs (ADR-042): prepared as drafts, confirmed by a second person, then journalised through posting rules. */
export function DepreciationPage() {
  const { t } = useTranslation();
  const me = useAuthStore((s) => s.me?.userId);
  const runs = useDepreciationRuns();
  const canPrepare = useCan('ast.depreciation.prepare');
  const canConfirm = useCan('ast.depreciation.confirm');
  const prepare = usePrepareRun();
  const act = useRunAction();
  const [period, setPeriod] = useState(new Date().toISOString().slice(0, 7));
  const [selected, setSelected] = useState<number | null>(null);
  const run = useDepreciationRun(selected);
  return (
    <>
      <PageHeader title={t('ast.depTitle')}><p className="text-sm text-ink-muted">{t('ast.depHint')}</p></PageHeader>
      {[prepare, act].map((m, n) => m.isError && <div key={n} className="mb-3"><ErrorState error={m.error} /></div>)}
      {canPrepare && (
        <Card title={t('ast.prepareRun')}>
          <form className="flex flex-wrap items-end gap-2 text-sm" onSubmit={(e) => { e.preventDefault(); prepare.mutate({ periodCode: period }, { onSuccess: (r) => setSelected(r.id) }); }}>
            <label>{t('ast.periodCode')}<input type="month" className={`${inputCls} ml-2`} value={period} onChange={(e) => setPeriod(e.target.value)} /></label>
            <Button type="submit" loading={prepare.isPending}>{t('ast.calculate')}</Button>
          </form>
        </Card>
      )}
      <div className="mt-4 grid gap-4 lg:grid-cols-2">
        <Card title={t('ast.runs')}>
          {runs.isPending ? <Loading /> : runs.isError ? <ErrorState error={runs.error} /> : runs.data.length === 0 ? <EmptyState>{t('ast.noRuns')}</EmptyState> : (
            <table className="w-full text-sm">
              <thead><tr className="text-left text-ink-muted"><th>{t('ast.periodCode')}</th><th>{t('ast.runNo')}</th><th className="text-right">{t('ast.assetCount')}</th>
                <th className="text-right">{t('ast.amount')}</th><th>{t('ast.status')}</th></tr></thead>
              <tbody>{runs.data.map((r) => (
                <tr key={r.id} className={`cursor-pointer border-t border-line ${selected === r.id ? 'bg-primary-soft' : ''}`} onClick={() => setSelected(r.id)}>
                  <td>{r.periodCode}</td><td className="font-mono">{r.runNo}</td><td className="text-right">{r.assetCount}</td>
                  <td className="text-right tabular-nums">{formatVnd(r.totalAmount)}</td><td>{t(`ast.runStatus.${r.status}`, { defaultValue: r.status })}</td>
                </tr>
              ))}</tbody>
            </table>
          )}
        </Card>
        {selected != null && (
          <Card title={run.data ? `${run.data.runNo} · ${run.data.periodCode}` : t('ast.run')}>
            {run.isPending ? <Loading /> : run.isError ? <ErrorState error={run.error} /> : (
              <>
                <div className="mb-2 flex flex-wrap gap-2">
                  {runActions(run.data, me, canPrepare, canConfirm).map((a) => (
                    <Button key={a} variant={a === 'confirm' ? 'primary' : undefined} loading={prepare.isPending || act.isPending} onClick={() => {
                      if (a === 'recalculate') { prepare.mutate({ periodCode: run.data.periodCode }); return; }
                      const reason = a === 'cancel' ? window.prompt(t('ast.reasonAsk')) ?? '' : undefined;
                      if (a === 'cancel' && !reason?.trim()) return;
                      act.mutate({ id: run.data.id, action: a, rowVersion: run.data.rowVersion, reason });
                    }}>{t(`ast.runAct.${a}`)}</Button>
                  ))}
                </div>
                {run.data.status === 'CONFIRMED' && <p className="mb-2 text-sm"><Link className="text-primary underline" to="/app/gl/auto-posting">{t('ast.toJournal')}</Link></p>}
                <table className="w-full text-sm">
                  <thead><tr className="text-left text-ink-muted"><th>{t('ast.asset')}</th><th className="text-right">{t('ast.monthIndex')}</th>
                    <th className="text-right">{t('ast.amount')}</th><th className="text-right">{t('ast.accumulatedAfter')}</th></tr></thead>
                  <tbody>{run.data.lines.map((l) => (
                    <tr key={l.id} className="border-t border-line">
                      <td><Link className="text-primary" to={`/app/ast/assets/${l.assetId}`}>{l.assetCode}</Link> {l.assetName}</td>
                      <td className="text-right">{l.monthIndex}</td><td className="text-right tabular-nums">{formatVnd(l.amount)}</td>
                      <td className="text-right tabular-nums">{formatVnd(l.accumulatedAfter)}</td>
                    </tr>
                  ))}</tbody>
                </table>
              </>
            )}
          </Card>
        )}
      </div>
    </>
  );
}
