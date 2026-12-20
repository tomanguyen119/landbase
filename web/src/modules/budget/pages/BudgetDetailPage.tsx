import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { Button, Card, ErrorState, Loading, PageHeader, useConfirm } from '../../../design-system';
import { formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { LedgerTable } from '../components/LedgerTable';
import { budgetActions, useBudget, useBudgetAction } from '../api';
import { BudStatus } from './shared';
import { ApprovalTrail } from '../../../domain-ui/ApprovalTrail';

/** One budget version: lines by cost code, approval state; submit to workflow BUDGET or cancel while open. */
export function BudgetDetailPage() {
  const { t } = useTranslation();
  const { prompt } = useConfirm();
  const id = Number(useParams().id);
  const q = useBudget(id);
  const canManage = useCan('bud.budget.manage');
  const act = useBudgetAction();
  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const b = q.data;
  return (
    <>
      <PageHeader title={`${b.budgetNo} · v${b.versionNo} · ${b.title}`} actions={
        <>
          {budgetActions(b.status, canManage).map((a) => (
            <Button key={a} variant={a === 'submit' ? 'primary' : 'danger'} loading={act.isPending} onClick={async () => {
              const reason = a === 'cancel'
                ? await prompt({ title: t('bud.act.cancel'), label: t('bud.reasonAsk'), confirmLabel: t('bud.act.cancel'), cancelLabel: t('app.back'), tone: 'danger' }) ?? ''
                : undefined;
              if (a === 'cancel' && !reason?.trim()) return;
              act.mutate({ id: b.id, action: a, rowVersion: b.rowVersion, reason });
            }}>{t(`bud.act.${a}`)}</Button>
          ))}
        </>
      }>
        <span className="flex flex-wrap items-center gap-2"><BudStatus status={b.status} t={t} />{t('bud.total')} <span className="num font-medium text-ink">{formatVnd(b.totalAmount)}</span> ·
          <Link className="text-primary underline-offset-2 hover:underline" to={`/app/bud/budgets?projectId=${b.projectId}`}>{t('bud.backToProject')}</Link></span>
      </PageHeader>
      {act.isError && <div className="mb-3"><ErrorState error={act.error} /></div>}
      {b.statusReason && <p className="mb-3 text-sm text-ink-muted">{t('bud.reason')}: {b.statusReason}</p>}
      {b.status === 'PENDING_APPROVAL' && <p className="mb-3 rounded-md bg-info-soft px-3 py-2 text-caption text-info-fg">{t('bud.pendingHint')}</p>}
      {b.note && <p className="mb-3 text-sm">{b.note}</p>}
      <Card title={t('bud.lines')} padding="none">
        <LedgerTable caption={t('bud.lines')} rows={b.lines} rowKey={(l) => l.id}
          columns={[
            { key: 'code', header: t('bud.costCode'), cell: (l) => <span className="font-mono">{l.costCode}</span> },
            { key: 'desc', header: t('bud.description'), cell: (l) => l.description },
            { key: 'amount', header: t('bud.amount'), numeric: true, cell: (l) => formatVnd(l.amount) },
          ]}
          totals={[{ key: 'total', cells: { code: t('bud.total'), amount: formatVnd(b.totalAmount) } }]} />
      </Card>
      <div className="mt-4 xl:mt-6"><ApprovalTrail documentType="BUDGET" documentId={id} /></div>
    </>
  );
}
