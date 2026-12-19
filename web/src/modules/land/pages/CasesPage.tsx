import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Button, Card, cx, EmptyState, ErrorState, Loading, PageHeader } from '../../../design-system';
import { AiAskButtons } from '../../../domain-ui/AiContextActions';
import { formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { billions, caseActions, useCaseAction, useCases, useCreateCase, useParcels, type InvestmentCase } from '../api';
import { caseEditable } from '../edit';
import { EditCaseDialog } from './CaseEditor';
import { CaseComparisonCard } from './CaseComparisonCard';
import { inputCls } from './ParcelsPage';
import { DocumentPicker } from '../../../platform/pickers';

const tone: Record<string, string> = { DRAFT: 'bg-surface-2 text-ink-muted', PENDING_APPROVAL: 'bg-warning-soft text-warning', APPROVED: 'bg-success-soft text-success',
  CANCELLED: 'bg-surface-2 text-ink-muted' };

/** Investment cases: figures typed from the feasibility study, approved through workflow INVESTMENT_CASE (never by the author). */
export function CasesPage() {
  const { t } = useTranslation();
  const list = useCases();
  const parcels = useParcels({});
  const canManage = useCan('ivm.case.manage');
  const create = useCreateCase();
  const act = useCaseAction();
  const empty = { title: '', total: '', revenue: '', profit: '', irr: '', payback: '', assumptions: '', feasibilityDocumentId: '' };
  const [f, setF] = useState(empty);
  const [picked, setPicked] = useState<number[]>([]);
  const [compare, setCompare] = useState<number[]>([]);
  const [editing, setEditing] = useState<InvestmentCase | null>(null);
  const field = (k: keyof typeof f, required = false) => (
    <input className={inputCls} placeholder={t(`ivm.${k}`)} aria-label={t(`ivm.${k}`)} value={f[k]} required={required} onChange={(e) => setF({ ...f, [k]: e.target.value })} />
  );
  return (
    <>
      <PageHeader title={t('land.casesTitle')}><Link className="text-sm text-primary underline" to="/app/land/parcels">{t('land.title')}</Link></PageHeader>
      {act.isError && <div className="mb-3"><ErrorState error={act.error} /></div>}
      <Card>
        {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} /> : list.data.length === 0 ? <EmptyState>{t('ivm.none')}</EmptyState> : (
          <table className="w-full text-sm">
            <thead><tr className="text-left text-ink-muted"><th className="w-6"><span className="sr-only">{t('ivmAnalytics.compare')}</span></th><th>{t('ivm.caseNo')}</th><th>{t('ivm.title')}</th><th className="text-right">{t('ivm.total')}</th>
              <th className="text-right">{t('ivm.profit')}</th><th className="text-right" title={t('ivmAnalytics.manualIrrHint')}>{t('ivmAnalytics.manualIrr')}</th><th /><th /></tr></thead>
            <tbody>
              {list.data.map((c) => (
                <tr key={c.id} className="border-t border-line align-top">
                  <td><input type="checkbox" aria-label={`${t('ivmAnalytics.compare')} ${c.caseNo}`} checked={compare.includes(c.id)}
                    onChange={(e) => setCompare(e.target.checked ? [...compare, c.id].slice(-10) : compare.filter((x) => x !== c.id))} /></td>
                  <td className="font-mono"><Link className="text-primary underline" to={`/app/ivm/cases/${c.id}/analytics`}>{c.caseNo}</Link></td><td>{c.title}{c.statusReason && <div className="text-xs text-ink-muted">{c.statusReason}</div>}</td>
                  <td className="text-right tabular-nums">{formatVnd(c.totalInvestment)}</td><td className="text-right tabular-nums">{formatVnd(c.expectedProfit)}</td>
                  <td className="text-right">{c.irrPct != null ? `${c.irrPct}%` : '–'}</td>
                  <td><span className={cx('rounded px-1.5 py-0.5 text-xs font-medium', tone[c.status])}>{t(`ivm.status.${c.status}`)}</span></td>
                  <td className="flex gap-1">
                    {caseEditable(c.status, canManage) && <Button onClick={() => setEditing(c)}>{t('bizGaps.edit')}</Button>}
                    {caseActions(c.status, canManage).map((a) => (
                      <Button key={a} variant={a === 'submit' ? 'primary' : undefined} loading={act.isPending} onClick={() => {
                        const reason = a === 'cancel' ? window.prompt(t('land.reasonAsk')) ?? '' : undefined;
                        if (a === 'cancel' && !reason?.trim()) return;
                        act.mutate({ id: c.id, action: a, rowVersion: c.rowVersion, reason });
                      }}>{t(`ivm.act.${a}`)}</Button>
                    ))}
                    <AiAskButtons compact entity={{ type: 'ivm.InvestmentCase', id: c.id, label: c.caseNo }} />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        <p className="mt-2 text-xs text-ink-muted">{t('ivm.note')}</p>
      </Card>
      {compare.length > 0 && <CaseComparisonCard ids={compare} />}
      {editing && <EditCaseDialog value={editing} onClose={() => setEditing(null)} />}
      {canManage && (
        <Card title={t('ivm.new')} className="mt-4">
          {create.isError && <div className="mb-2"><ErrorState error={create.error} /></div>}
          <form onSubmit={(e) => {
            e.preventDefault();
            create.mutate({ title: f.title, totalInvestment: billions(f.total), expectedRevenue: billions(f.revenue), expectedProfit: billions(f.profit),
              irrPct: f.irr ? Number(f.irr.replace(',', '.')) : undefined, paybackMonths: f.payback ? Number(f.payback) : undefined, assumptions: f.assumptions || undefined,
              feasibilityDocumentId: f.feasibilityDocumentId ? Number(f.feasibilityDocumentId) : undefined, parcelIds: picked },
            { onSuccess: () => { setF(empty); setPicked([]); } });
          }}>
            <div className="grid gap-2 sm:grid-cols-4">
              {field('title', true)}{field('total', true)}{field('revenue', true)}{field('profit', true)}
              {field('irr')}{field('payback')}<DocumentPicker hideLabel label={t('pickers.label.feasibilityDocument')} placeholder={t('pickers.label.feasibilityDocument')} value={f.feasibilityDocumentId ? Number(f.feasibilityDocumentId) : null}
              onChange={(v) => setF({ ...f, feasibilityDocumentId: v === null ? '' : String(v) })} />{field('assumptions')}
            </div>
            <fieldset className="mt-2 flex flex-wrap gap-3 text-sm">
              <legend className="text-ink-muted">{t('ivm.parcels')}</legend>
              {(parcels.data ?? []).map((p) => (
                <label key={p.id} className="flex items-center gap-1">
                  <input type="checkbox" checked={picked.includes(p.id)} onChange={(e) => setPicked(e.target.checked ? [...picked, p.id] : picked.filter((x) => x !== p.id))} />
                  <span className="font-mono">{p.parcelCode}</span> <span className="text-xs text-ink-muted">({t(`land.status.${p.legalStatus}`)})</span>
                </label>
              ))}
            </fieldset>
            <Button className="mt-2" variant="primary" type="submit" loading={create.isPending}>{t('ivm.save')}</Button>
          </form>
        </Card>
      )}
    </>
  );
}
