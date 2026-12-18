import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useSearchParams } from 'react-router';
import { Button, Card, EmptyState, ErrorState, Loading, PageHeader } from '../../../design-system';
import { formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { duplicateCode, linesTotal, toLines, useBudgets, useComparison, useCreateBudget, useProjectOptions, type LineInput } from '../api';
import { BudStatus, emptyLine, inputCls, LinesEditor } from './shared';

/** Budget versions of a project, the approved budget against issued purchase orders, and a new version (approved through workflow). */
export function BudgetsPage() {
  const { t } = useTranslation();
  const nav = useNavigate();
  const [sp, setSp] = useSearchParams();
  const projectId = Number(sp.get('projectId')) || undefined;
  const projects = useProjectOptions();
  const list = useBudgets(projectId);
  const cmp = useComparison(projectId);
  const canManage = useCan('bud.budget.manage');
  const create = useCreateBudget();
  const [f, setF] = useState({ title: '', note: '' });
  const [rows, setRows] = useState<LineInput[]>([emptyLine(), emptyLine()]);
  const dup = duplicateCode(rows);
  return (
    <>
      <PageHeader title={t('bud.title')} />
      <select className={`${inputCls} mb-3`} aria-label={t('bud.project')} value={projectId ?? ''} onChange={(e) => setSp(e.target.value ? { projectId: e.target.value } : {})}>
        <option value="">{t('bud.chooseProject')}</option>
        {(projects.data?.items ?? []).map((p) => <option key={p.id} value={p.id}>{p.projectCode} – {p.projectName}</option>)}
      </select>
      {!projectId ? <EmptyState>{t('bud.chooseProject')}</EmptyState> : (
        <>
          <Card title={t('bud.comparison')}>
            {cmp.isPending ? <Loading /> : cmp.isError ? <ErrorState error={cmp.error} /> : (
              <dl className="grid gap-3 text-sm sm:grid-cols-4">
                <div><dt className="text-ink-muted">{t('bud.approvedBudget')}{cmp.data.versionNo ? ` (v${cmp.data.versionNo})` : ''}</dt>
                  <dd className="text-lg font-semibold tabular-nums">{formatVnd(cmp.data.budgetAmount)}</dd></div>
                <div><dt className="text-ink-muted">{t('bud.committed')} ({cmp.data.orderCount})</dt><dd className="text-lg font-semibold tabular-nums">{formatVnd(cmp.data.committedAmount)}</dd></div>
                <div><dt className="text-ink-muted">{t('bud.received')}</dt><dd className="text-lg font-semibold tabular-nums">{formatVnd(cmp.data.receivedAmount)}</dd></div>
                <div><dt className="text-ink-muted">{t('bud.remaining')}{cmp.data.committedPercent != null ? ` · ${cmp.data.committedPercent}%` : ''}</dt>
                  <dd className={`text-lg font-semibold tabular-nums ${cmp.data.overBudget ? 'text-danger' : ''}`}>{formatVnd(cmp.data.remainingAmount)}</dd></div>
              </dl>
            )}
            {cmp.data && cmp.data.lines.length > 0 && (
              <table className="mt-3 w-full text-sm">
                <thead><tr className="text-left text-ink-muted"><th>{t('bud.costCode')}</th><th className="text-right">{t('bud.approvedBudget')}</th>
                  <th className="text-right">{t('bud.committed')}</th><th className="text-right">{t('bud.received')}</th><th className="text-right">{t('bud.remaining')}</th></tr></thead>
                <tbody>{cmp.data.lines.map((l) => (
                  <tr key={l.costCode ?? '-'} className="border-t border-line">
                    <td>{l.costCode ?? t('bud.noCostCode')}{l.description ? ` – ${l.description}` : ''}{!l.inBudget && l.costCode && <span className="ml-1 text-xs text-warning">{t('bud.notInBudget')}</span>}</td>
                    <td className="text-right tabular-nums">{formatVnd(l.budgetAmount)}</td><td className="text-right tabular-nums">{formatVnd(l.committedAmount)}</td>
                    <td className="text-right tabular-nums">{formatVnd(l.receivedAmount)}</td>
                    <td className={`text-right tabular-nums ${l.overBudget ? 'text-danger' : ''}`}>{formatVnd(l.remainingAmount)}</td></tr>
                ))}</tbody>
              </table>
            )}
            {cmp.data?.overBudget && <p className="mt-2 text-sm text-danger">{t('bud.overBudget')}</p>}
            <p className="mt-2 text-xs text-ink-muted">{t('bud.comparisonNote')}</p>
          </Card>
          <Card title={t('bud.versions')} className="mt-4">
            {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} /> : list.data.length === 0 ? <EmptyState>{t('bud.noBudgets')}</EmptyState> : (
              <table className="w-full text-sm">
                <thead><tr className="text-left text-ink-muted"><th>{t('bud.budgetNo')}</th><th>{t('bud.version')}</th><th>{t('bud.name')}</th>
                  <th className="text-right">{t('bud.total')}</th><th /></tr></thead>
                <tbody>
                  {list.data.map((b) => (
                    <tr key={b.id} className="border-t border-line">
                      <td><Link className="font-mono text-primary underline" to={`/app/bud/budgets/${b.id}`}>{b.budgetNo}</Link></td><td>v{b.versionNo}</td><td>{b.title}</td>
                      <td className="text-right tabular-nums">{formatVnd(b.totalAmount)}</td><td><BudStatus status={b.status} t={t} /></td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
          </Card>
          {canManage && (
            <Card title={t('bud.newVersion')} className="mt-4">
              {create.isError && <div className="mb-2"><ErrorState error={create.error} /></div>}
              <form onSubmit={(e) => {
                e.preventDefault();
                if (dup) return;
                create.mutate({ projectId, title: f.title, note: f.note || undefined, lines: toLines(rows) }, { onSuccess: (r) => nav(`/app/bud/budgets/${r.id}`) });
              }}>
                <div className="mb-2 grid gap-2 sm:grid-cols-2">
                  <input className={inputCls} placeholder={t('bud.name')} aria-label={t('bud.name')} value={f.title} onChange={(e) => setF({ ...f, title: e.target.value })} required />
                  <input className={inputCls} placeholder={t('bud.note')} aria-label={t('bud.note')} value={f.note} onChange={(e) => setF({ ...f, note: e.target.value })} />
                </div>
                <LinesEditor rows={rows} onChange={setRows} t={t} />
                {dup && <p className="mt-1 text-sm text-danger">{t('bud.duplicateCode', { code: dup })}</p>}
                <div className="mt-2 flex items-center gap-2">
                  <Button type="button" onClick={() => setRows([...rows, emptyLine()])}>{t('bud.addLine')}</Button>
                  <span className="text-sm">{t('bud.total')}: <b className="tabular-nums">{formatVnd(linesTotal(rows))}</b></span>
                  <Button className="ml-auto" variant="primary" type="submit" loading={create.isPending} disabled={!!dup}>{t('bud.saveDraft')}</Button>
                </div>
              </form>
            </Card>
          )}
        </>
      )}
    </>
  );
}
