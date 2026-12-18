import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { Button, Card, ErrorState, Loading, PageHeader } from '../../../design-system';
import { formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { budgetActions, useBudget, useBudgetAction } from '../api';
import { BudStatus } from './shared';
import { ApprovalTrail } from '../../../domain-ui/ApprovalTrail';

/** One budget version: lines by cost code, approval state; submit to workflow BUDGET or cancel while open. */
export function BudgetDetailPage() {
  const { t } = useTranslation();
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
        <span className="flex gap-2">
          {budgetActions(b.status, canManage).map((a) => (
            <Button key={a} variant={a === 'submit' ? 'primary' : undefined} loading={act.isPending} onClick={() => {
              const reason = a === 'cancel' ? window.prompt(t('bud.reasonAsk')) ?? '' : undefined;
              if (a === 'cancel' && !reason?.trim()) return;
              act.mutate({ id: b.id, action: a, rowVersion: b.rowVersion, reason });
            }}>{t(`bud.act.${a}`)}</Button>
          ))}
        </span>
      }>
        <span className="flex items-center gap-2 text-sm"><BudStatus status={b.status} t={t} />{t('bud.total')} {formatVnd(b.totalAmount)} ·
          <Link className="text-primary underline" to={`/app/bud/budgets?projectId=${b.projectId}`}>{t('bud.backToProject')}</Link></span>
      </PageHeader>
      {act.isError && <div className="mb-3"><ErrorState error={act.error} /></div>}
      {b.statusReason && <p className="mb-3 text-sm text-ink-muted">{t('bud.reason')}: {b.statusReason}</p>}
      {b.status === 'PENDING_APPROVAL' && <p className="mb-3 text-sm text-ink-muted">{t('bud.pendingHint')}</p>}
      {b.note && <p className="mb-3 text-sm">{b.note}</p>}
      <Card title={t('bud.lines')}>
        <table className="w-full text-sm">
          <thead><tr className="text-left text-ink-muted"><th>{t('bud.costCode')}</th><th>{t('bud.description')}</th><th className="text-right">{t('bud.amount')}</th></tr></thead>
          <tbody>{b.lines.map((l) => (
            <tr key={l.id} className="border-t border-line"><td className="font-mono">{l.costCode}</td><td>{l.description}</td>
              <td className="text-right tabular-nums">{formatVnd(l.amount)}</td></tr>
          ))}</tbody>
        </table>
      </Card>
      <div className="mt-4"><ApprovalTrail documentType="BUDGET" documentId={id} /></div>
    </>
  );
}
