import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Badge, Button, Card, controlCls, DataTable, ErrorState, FormField, LedgerTable, Loading, MonthInput, PageHeader, useConfirm, type Tone } from '../../../design-system';
import { monthLabel } from '../../../design-system/DateInput';
import { formatVnd } from '../../../platform/format';
import { useAuthStore } from '../../../platform/auth/authStore';
import { useCan } from '../../../platform/permissions/useCan';
import { runActions, useDepreciationRun, useDepreciationRuns, usePrepareRun, useRunAction, type DepreciationRun } from '../api';

const runTone: Record<string, Tone> = { DRAFT: 'neutral', CONFIRMED: 'success', CANCELLED: 'neutral' };

/** Monthly depreciation runs (ADR-042): prepared as drafts, confirmed by a second person, then journalised through posting rules. */
export function DepreciationPage() {
  const { t } = useTranslation();
  const { prompt } = useConfirm();
  const me = useAuthStore((s) => s.me?.userId);
  const runs = useDepreciationRuns();
  const canPrepare = useCan('ast.depreciation.prepare');
  const canConfirm = useCan('ast.depreciation.confirm');
  const prepare = usePrepareRun();
  const act = useRunAction();
  const [period, setPeriod] = useState(new Date().toISOString().slice(0, 7));
  const [selected, setSelected] = useState<number | null>(null);
  const run = useDepreciationRun(selected);
  const status = (s: string) => <Badge size="sm" tone={runTone[s] ?? 'neutral'}>{t(`ast.runStatus.${s}`, { defaultValue: s })}</Badge>;
  return (
    <>
      <PageHeader title={t('ast.depTitle')} description={t('ast.depHint')} toolbar={canPrepare && (
        <form className="flex flex-wrap items-end gap-2 rounded-lg border border-line bg-surface px-3 py-2 shadow-card" aria-labelledby="ast-prepare-run"
          onSubmit={(e) => { e.preventDefault(); prepare.mutate({ periodCode: period }, { onSuccess: (r) => setSelected(r.id) }); }}>
          <h2 id="ast-prepare-run" className="w-full text-sm font-semibold text-ink">{t('ast.prepareRun')}</h2>
          <FormField className="w-48" label={t('ast.periodCode')}>
            {(a) => <MonthInput {...a} className={`${controlCls} w-full`} value={period} onChange={(e) => setPeriod(e.target.value)} />}
          </FormField>
          <Button type="submit" variant="primary" loading={prepare.isPending}>{t('ast.calculate')}</Button>
        </form>
      )} />
      {[prepare, act].map((m, n) => m.isError && <div key={n} className="mb-3"><ErrorState error={m.error} /></div>)}
      <div className="grid gap-4 lg:grid-cols-2 xl:gap-6">
        <Card title={t('ast.runs')} padding="none">
          <DataTable<DepreciationRun> caption={t('ast.runs')} rows={runs.data ?? []} rowKey={(r) => r.id} loading={runs.isPending} error={runs.error}
            empty={t('ast.noRuns')} selectedKey={selected} onRowClick={(r) => setSelected(r.id)} rowLabel={(r) => `${r.runNo} · ${r.periodCode}`}
            columns={[
              { key: 'period', header: t('ast.periodCode'), cell: (r) => <span className="whitespace-nowrap" title={r.periodCode}>{monthLabel(r.periodCode) || r.periodCode}</span> },
              { key: 'no', header: t('ast.runNo'), cell: (r) => <span className="num font-mono">{r.runNo}</span> },
              { key: 'count', header: t('ast.assetCount'), numeric: true, cell: (r) => r.assetCount },
              { key: 'amount', header: t('ast.amount'), numeric: true, cell: (r) => formatVnd(r.totalAmount) },
              { key: 'status', header: t('ast.status'), cell: (r) => status(r.status) },
            ]} />
        </Card>
        {selected != null && (
          <Card title={run.data ? `${run.data.runNo} · ${run.data.periodCode}` : t('ast.run')} padding={run.data ? 'none' : 'md'}
            actions={run.data && status(run.data.status)}>
            {run.isPending ? <Loading /> : run.isError ? <ErrorState error={run.error} /> : (
              <>
                {(runActions(run.data, me, canPrepare, canConfirm).length > 0 || run.data.status === 'CONFIRMED') && (
                  <div className="flex flex-wrap items-center gap-2 border-b border-line px-4 py-3">
                    {runActions(run.data, me, canPrepare, canConfirm).map((a) => (
                      <Button key={a} size="sm" variant={a === 'confirm' ? 'primary' : a === 'cancel' ? 'danger' : undefined} loading={prepare.isPending || act.isPending}
                        onClick={async () => {
                          if (a === 'recalculate') { prepare.mutate({ periodCode: run.data.periodCode }); return; }
                          const reason = a === 'cancel'
                            ? await prompt({ title: t('ast.runAct.cancel'), label: t('ast.runCancelAsk'), confirmLabel: t('ast.runAct.cancel'), cancelLabel: t('app.back'),
                              tone: 'danger' }) ?? ''
                            : undefined;
                          if (a === 'cancel' && !reason?.trim()) return;
                          act.mutate({ id: run.data.id, action: a, rowVersion: run.data.rowVersion, reason });
                        }}>{t(`ast.runAct.${a}`)}</Button>
                    ))}
                    {run.data.status === 'CONFIRMED' && <Link className="text-sm font-medium text-link underline-offset-2 hover:underline" to="/app/gl/auto-posting">{t('ast.toJournal')}</Link>}
                  </div>
                )}
                <LedgerTable caption={`${run.data.runNo} · ${run.data.periodCode}`} rows={run.data.lines} rowKey={(l) => l.id}
                  columns={[
                    { key: 'asset', header: t('ast.asset'), cell: (l) => (
                      <><Link className="num font-mono text-link underline-offset-2 hover:underline" to={`/app/ast/assets/${l.assetId}`}>{l.assetCode}</Link> {l.assetName}</>) },
                    { key: 'month', header: t('ast.monthIndex'), numeric: true, cell: (l) => l.monthIndex },
                    { key: 'amount', header: t('ast.amount'), numeric: true, cell: (l) => formatVnd(l.amount) },
                    { key: 'acc', header: t('ast.accumulatedAfter'), numeric: true, cell: (l) => formatVnd(l.accumulatedAfter) },
                  ]}
                  totals={[{ key: 'total', cells: { asset: t('ast.total'), amount: formatVnd(run.data.totalAmount) } }]} />
              </>
            )}
          </Card>
        )}
      </div>
    </>
  );
}
