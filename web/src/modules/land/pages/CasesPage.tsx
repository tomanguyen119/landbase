import { Plus } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import {
  Button, Card, cx, DataTable, Dialog, ErrorState, focusRing, Input, PageHeader, useConfirm, useToast, type DataColumn,
} from '../../../design-system';
import { AiAskButtons } from '../../../domain-ui/AiContextActions';
import { formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { DocumentPicker, ProjectPicker } from '../../../platform/pickers';
import { billions, canLinkProject, caseActions, useCaseAction, useCases, useCreateCase, useLinkCaseProject, type InvestmentCase } from '../api';
import { CaseStatusBadge } from '../components/badges';
import { caseEditable } from '../edit';
import { CaseComparisonCard } from './CaseComparisonCard';
import { CaseParcelPicker, EditCaseDialog } from './CaseEditor';

const empty = { title: '', total: '', revenue: '', profit: '', irr: '', payback: '', assumptions: '', feasibilityDocumentId: '' };
const moneyFields = new Set(['total', 'revenue', 'profit', 'irr', 'payback']);

/** Investment cases: figures typed from the feasibility study, approved through workflow INVESTMENT_CASE (never by the author). */
export function CasesPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const list = useCases();
  const canManage = useCan('ivm.case.manage');
  const act = useCaseAction();
  const { prompt } = useConfirm();
  const toast = useToast();
  const [compare, setCompare] = useState<number[]>([]);
  const [editing, setEditing] = useState<InvestmentCase | null>(null);
  const [adding, setAdding] = useState(false);
  const [linking, setLinking] = useState<InvestmentCase | null>(null);

  const runAction = async (c: InvestmentCase, a: 'submit' | 'cancel') => {
    const reason = a === 'cancel' ? (await prompt({ title: t('ivm.cancelTitle', { no: c.caseNo }), label: t('land.reasonAsk'), required: true, tone: 'danger',
      confirmLabel: t('ivm.act.cancel') })) ?? '' : undefined;
    if (a === 'cancel' && !reason?.trim()) return;
    act.mutate({ id: c.id, action: a, rowVersion: c.rowVersion, reason },
      { onSuccess: () => toast.show({ tone: 'success', title: t(`ivm.toast.${a}`, { no: c.caseNo }) }) });
  };

  const columns: DataColumn<InvestmentCase>[] = [
    { key: 'pick', header: <span className="sr-only">{t('ivmAnalytics.compare')}</span>, headerLabel: t('ivmAnalytics.compare'), width: '2.5rem',
      cell: (c) => (
        <input type="checkbox" className={cx("h-4 w-4 cursor-pointer rounded-sm accent-primary", focusRing)} aria-label={`${t('ivmAnalytics.compare')} ${c.caseNo}`} checked={compare.includes(c.id)}
          onChange={(e) => setCompare(e.target.checked ? [...compare, c.id].slice(-10) : compare.filter((x) => x !== c.id))} />
      ) },
    { key: 'no', header: t('ivm.caseNo'), sortable: true, value: (c) => c.caseNo,
      cell: (c) => <Link className={cx('rounded-sm font-mono text-primary underline', focusRing)} to={`/app/ivm/cases/${c.id}/analytics`}>{c.caseNo}</Link> },
    { key: 'title', header: t('ivm.title'), sortable: true, value: (c) => c.title,
      cell: (c) => <>{c.title}{c.statusReason && <div className="text-caption text-ink-muted">{c.statusReason}</div>}</> },
    { key: 'total', header: t('ivm.total'), numeric: true, sortable: true, value: (c) => c.totalInvestment, cell: (c) => formatVnd(c.totalInvestment) },
    { key: 'profit', header: t('ivm.profit'), numeric: true, sortable: true, value: (c) => c.expectedProfit, cell: (c) => formatVnd(c.expectedProfit) },
    { key: 'irr', header: <span title={t('ivmAnalytics.manualIrrHint')}>{t('ivmAnalytics.manualIrr')}</span>, headerLabel: t('ivmAnalytics.manualIrr'), numeric: true,
      sortable: true, value: (c) => c.irrPct, cell: (c) => (c.irrPct != null ? `${c.irrPct}%` : '–') },
    { key: 'status', header: t('ivm.statusCol'), sortable: true, value: (c) => c.status, cell: (c) => <CaseStatusBadge status={c.status} /> },
    { key: 'actions', header: <span className="sr-only">{t('land.actions')}</span>, headerLabel: t('land.actions'),
      cell: (c) => (
        <div className="flex flex-wrap gap-1">
          {caseEditable(c.status, canManage) && <Button size="sm" onClick={() => setEditing(c)}>{t('bizGaps.edit')}</Button>}
          {caseActions(c.status, canManage).map((a) => (
            <Button key={a} size="sm" variant={a === 'submit' ? 'primary' : 'secondary'} loading={act.isPending} onClick={() => void runAction(c, a)}>{t(`ivm.act.${a}`)}</Button>
          ))}
          {canLinkProject(c, canManage) && <Button size="sm" onClick={() => setLinking(c)}>{t('audit02.linkProject')}</Button>}
          <AiAskButtons compact entity={{ type: 'ivm.InvestmentCase', id: c.id, label: c.caseNo }} />
        </div>
      ) },
  ];

  return (
    <>
      <PageHeader title={t('land.casesTitle')} description={t('ivm.description')}
        actions={(
          <>
            <Link className={cx('rounded-md px-2 py-1.5 text-sm font-medium text-primary hover:bg-primary-soft', focusRing)} to="/app/land/parcels">{t('land.title')}</Link>
            {canManage && <Button variant="primary" icon={<Plus className="h-4 w-4" aria-hidden />} onClick={() => setAdding(true)}>{t('ivm.new')}</Button>}
          </>
        )} />
      {act.isError && <div className="mb-3"><ErrorState error={act.error} /></div>}
      <Card padding="none" footer={<p className="mr-auto text-caption text-ink-muted">{t('ivm.note')}</p>}>
        <DataTable caption={t('land.casesTitle')} columns={columns} rows={list.data ?? []} rowKey={(c) => c.id} loading={list.isPending}
          error={list.isError ? list.error : undefined} onRetry={() => void list.refetch()} empty={t('ivm.none')}
          onRowClick={(c) => navigate(`/app/ivm/cases/${c.id}/analytics`)} rowLabel={(c) => t('ivm.openAnalytics', { no: c.caseNo })} />
      </Card>
      {compare.length > 0 && <CaseComparisonCard ids={compare} />}
      {editing && <EditCaseDialog value={editing} onClose={() => setEditing(null)} />}
      {adding && <NewCaseDialog onClose={() => setAdding(false)} />}
      {linking && <LinkProjectDialog value={linking} onClose={() => setLinking(null)} />}
    </>
  );
}

/** "Lập phương án" – same fields and payload as before, in a dialog opened from the page header. */
function NewCaseDialog({ onClose }: { onClose: () => void }) {
  const { t } = useTranslation();
  const create = useCreateCase();
  const toast = useToast();
  const [f, setF] = useState(empty);
  const [picked, setPicked] = useState<number[]>([]);
  const field = (k: keyof typeof f, required = false) => (
    <Input label={t(`ivm.${k}`)} value={f[k]} required={required} numeric={moneyFields.has(k)} inputMode={moneyFields.has(k) ? 'decimal' : undefined}
      onChange={(e) => setF({ ...f, [k]: e.target.value })} />
  );
  return (
    <Dialog open size="wide" title={t('ivm.new')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        create.mutate({ title: f.title, totalInvestment: billions(f.total), expectedRevenue: billions(f.revenue), expectedProfit: billions(f.profit),
          irrPct: f.irr ? Number(f.irr.replace(',', '.')) : undefined, paybackMonths: f.payback ? Number(f.payback) : undefined, assumptions: f.assumptions || undefined,
          feasibilityDocumentId: f.feasibilityDocumentId ? Number(f.feasibilityDocumentId) : undefined, parcelIds: picked },
        { onSuccess: (r) => { toast.show({ tone: 'success', title: t('ivm.toast.created', { no: r?.caseNo ?? f.title }) }); setF(empty); setPicked([]); onClose(); } });
      }}>
        <div className="grid gap-3 sm:grid-cols-4">
          {field('title', true)}{field('total', true)}{field('revenue', true)}{field('profit', true)}
          {field('irr')}{field('payback')}
          <DocumentPicker label={t('pickers.label.feasibilityDocument')} placeholder={t('pickers.label.feasibilityDocument')}
            value={f.feasibilityDocumentId ? Number(f.feasibilityDocumentId) : null} onChange={(v) => setF({ ...f, feasibilityDocumentId: v === null ? '' : String(v) })} />
          {field('assumptions')}
        </div>
        <CaseParcelPicker picked={picked} onChange={setPicked} />
        {create.isError && <ErrorState error={create.error} />}
        <div className="flex flex-wrap justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button variant="primary" type="submit" loading={create.isPending}>{t('ivm.save')}</Button>
        </div>
      </form>
    </Dialog>
  );
}


/** A02 / ADR-113: an approved case created before its project is linked to the project once (POST /ivm/cases/{id}/link-project). */
function LinkProjectDialog({ value, onClose }: { value: InvestmentCase; onClose: () => void }) {
  const { t } = useTranslation();
  const link = useLinkCaseProject();
  const toast = useToast();
  const [projectId, setProjectId] = useState<number | null>(null);
  return (
    <Dialog open title={t('audit02.linkProjectTitle', { no: value.caseNo })} onClose={onClose}>
      <form className="grid gap-3" onSubmit={(e) => {
        e.preventDefault();
        if (projectId === null) return;
        link.mutate({ id: value.id, projectId, rowVersion: value.rowVersion },
          { onSuccess: () => { toast.show({ tone: 'success', title: t('audit02.linked', { no: value.caseNo }) }); onClose(); } });
      }}>
        <p className="text-caption text-ink-muted">{t('audit02.linkProjectHint')}</p>
        <ProjectPicker label={t('project.list')} placeholder={t('project.list')} value={projectId} onChange={setProjectId} />
        {link.isError && <ErrorState error={link.error} />}
        <div className="flex flex-wrap justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button variant="primary" type="submit" loading={link.isPending} disabled={projectId === null}>{t('app.save')}</Button>
        </div>
      </form>
    </Dialog>
  );
}
