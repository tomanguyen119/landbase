import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useSearchParams } from 'react-router';
import { Button, Card, DataTable, EmptyState, ErrorState, Input, LedgerTable, Loading, PageHeader, Select } from '../../../design-system';
import { formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { duplicateCode, linesTotal, toLines, useBudgets, useComparison, useCreateBudget, useProjectOptions, type Budget, type LineInput } from '../api';
import { BudStatus, emptyLine, LinesEditor } from './shared';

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
      <PageHeader title={t('bud.title')} description={t('bud.titleHint')} toolbar={
        <Select hideLabel label={t('bud.project')} className="w-full sm:w-80" value={projectId ? String(projectId) : ''} placeholder={t('bud.chooseProject')}
          onChange={(e) => setSp(e.target.value ? { projectId: e.target.value } : {})}
          options={(projects.data?.items ?? []).map((p) => ({ value: String(p.id), label: `${p.projectCode} – ${p.projectName}` }))} />} />
      {!projectId ? <Card><EmptyState>{t('bud.chooseProject')}</EmptyState></Card> : (
        <div className="flex flex-col gap-4 xl:gap-6">
          <Card title={t('bud.comparison')} footer={<p className="mr-auto text-caption text-ink-muted">{t('bud.comparisonNote')}</p>}>
            {cmp.isPending ? <Loading /> : cmp.isError ? <ErrorState error={cmp.error} /> : (
              <dl className="grid gap-3 sm:grid-cols-2 lg:grid-cols-5">
                <Figure label={`${t('bud.measures.budget')}${cmp.data.versionNo ? ` (v${cmp.data.versionNo})` : ''}`} value={formatVnd(cmp.data.budgetAmount)} />
                <Figure label={`${t('bud.measures.committed')} (${cmp.data.orderCount})`} value={formatVnd(cmp.data.committedAmount)} />
                <Figure label={t('bud.measures.actual')} value={formatVnd(cmp.data.actualAmount)} />
                <Figure label={t('bud.measures.paid')} value={formatVnd(cmp.data.paidAmount)} />
                <Figure label={`${t('bud.measures.remaining')}${cmp.data.committedPercent != null ? ` · ${cmp.data.committedPercent}%` : ''}`} value={formatVnd(cmp.data.remainingAmount)}
                  danger={cmp.data.overBudget} />
              </dl>
            )}
            {cmp.data?.overBudget && <p role="alert" className="mt-3 rounded-md bg-danger-soft px-3 py-2 text-sm text-danger-fg">{t('bud.overBudget')}</p>}
            {cmp.data && cmp.data.lines.length > 0 && (
              <div className="-mx-4 mt-4 border-y border-line">
                <LedgerTable caption={t('bud.comparison')} rows={cmp.data.lines} rowKey={(l) => l.costCode ?? '-'}
                  columns={[
                    { key: 'code', header: t('bud.costCode'), cell: (l) => (
                      <>{l.costCode ? <span className="font-mono">{l.costCode}</span> : t('bud.noCostCode')}{l.description ? ` – ${l.description}` : ''}
                        {!l.inBudget && l.costCode && <span className="ml-1.5 rounded-sm bg-warning-soft px-1.5 py-0.5 text-caption text-warning-fg">{t('bud.notInBudget')}</span>}</>) },
                    { key: 'budget', header: t('bud.measures.budget'), numeric: true, cell: (l) => formatVnd(l.budgetAmount) },
                    { key: 'committed', header: t('bud.measures.committed'), numeric: true, cell: (l) => formatVnd(l.committedAmount) },
                    { key: 'actual', header: t('bud.measures.actual'), numeric: true, cell: (l) => formatVnd(l.actualAmount) },
                    { key: 'paid', header: t('bud.measures.paid'), numeric: true, cell: (l) => formatVnd(l.paidAmount) },
                    { key: 'remaining', header: t('bud.measures.remaining'), numeric: true, cell: (l) => <span className={l.overBudget ? 'text-danger' : undefined}>{formatVnd(l.remainingAmount)}</span> },
                  ]}
                  totals={[{ key: 'total', cells: { code: t('bud.total'), budget: formatVnd(cmp.data.budgetAmount), committed: formatVnd(cmp.data.committedAmount),
                    actual: formatVnd(cmp.data.actualAmount), paid: formatVnd(cmp.data.paidAmount),
                    remaining: <span className={cmp.data.overBudget ? 'text-danger' : undefined}>{formatVnd(cmp.data.remainingAmount)}</span> } }]} />
              </div>
            )}
          </Card>
          <Card title={t('bud.versions')} padding="none">
            <DataTable<Budget> caption={t('bud.versions')} rows={list.data ?? []} rowKey={(b) => b.id} loading={list.isPending} error={list.error}
              empty={t('bud.noBudgets')} onRowClick={(b) => nav(`/app/bud/budgets/${b.id}`)} rowLabel={(b) => `${b.budgetNo} v${b.versionNo} – ${b.title}`}
              columns={[
                { key: 'no', header: t('bud.budgetNo'), cell: (b) => <Link className="num font-mono text-link underline-offset-2 hover:underline" to={`/app/bud/budgets/${b.id}`}>{b.budgetNo}</Link> },
                { key: 'version', header: t('bud.version'), cell: (b) => <span className="num">v{b.versionNo}</span> },
                { key: 'name', header: t('bud.name'), value: (b) => b.title },
                { key: 'total', header: t('bud.total'), numeric: true, cell: (b) => formatVnd(b.totalAmount) },
                { key: 'status', header: t('bud.statusLabel'), cell: (b) => <BudStatus status={b.status} t={t} /> },
              ]} />
          </Card>
          {canManage && (
            <Card title={t('bud.newVersion')}>
              {create.isError && <div className="mb-3"><ErrorState error={create.error} /></div>}
              <form onSubmit={(e) => {
                e.preventDefault();
                if (dup) return;
                create.mutate({ projectId, title: f.title, note: f.note || undefined, lines: toLines(rows) }, { onSuccess: (r) => nav(`/app/bud/budgets/${r.id}`) });
              }}>
                <div className="mb-3 grid gap-3 sm:grid-cols-2">
                  <Input label={t('bud.name')} value={f.title} onChange={(e) => setF({ ...f, title: e.target.value })} required />
                  <Input label={t('bud.note')} value={f.note} onChange={(e) => setF({ ...f, note: e.target.value })} />
                </div>
                <div className="-mx-4 border-y border-line"><LinesEditor rows={rows} onChange={setRows} t={t} /></div>
                {dup && <p role="alert" className="mt-2 text-sm text-danger-fg">{t('bud.duplicateCode', { code: dup })}</p>}
                <div className="mt-3 flex flex-wrap items-center gap-2">
                  <Button type="button" onClick={() => setRows([...rows, emptyLine()])}>{t('bud.addLine')}</Button>
                  <span className="text-sm">{t('bud.total')}: <b className="num">{formatVnd(linesTotal(rows))}</b></span>
                  <Button className="ml-auto" variant="primary" type="submit" loading={create.isPending} disabled={!!dup}>{t('bud.saveDraft')}</Button>
                </div>
              </form>
            </Card>
          )}
        </div>
      )}
    </>
  );
}

function Figure({ label, value, danger }: { label: string; value: string; danger?: boolean }) {
  return (
    <div className="rounded-md border border-line bg-surface-2/60 px-3 py-2">
      <dt className="text-caption text-ink-muted">{label}</dt>
      <dd className={`num text-headline ${danger ? 'text-danger' : 'text-ink'}`}>{value}</dd>
    </div>
  );
}
