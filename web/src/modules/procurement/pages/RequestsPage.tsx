import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import { Button, Card, EmptyState, ErrorState, Loading, PageHeader } from '../../../design-system';
import { formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { itemsTotal, toItems, useCreateRequest, useProjectOptions, useRequests, type ItemInput } from '../api';
import { emptyItem, inputCls, ItemsEditor, PurStatus } from './shared';
import { DateInput } from '../../../design-system/DateInput';

const STATUSES = ['DRAFT', 'PENDING_APPROVAL', 'APPROVED', 'CLOSED', 'CANCELLED'];

/** Purchase requests of the projects in scope, and a new request (approved through workflow). */
export function RequestsPage() {
  const { t } = useTranslation();
  const nav = useNavigate();
  const [status, setStatus] = useState('');
  const list = useRequests({ status: status || undefined });
  const canCreate = useCan('pur.request.create');
  const projects = useProjectOptions();
  const create = useCreateRequest();
  const [f, setF] = useState({ projectId: '', title: '', purpose: '', neededBy: '' });
  const [rows, setRows] = useState<ItemInput[]>([emptyItem(), emptyItem()]);
  return (
    <>
      <PageHeader title={t('pur.requestsTitle')}>
        <span className="flex gap-3 text-sm"><Link className="text-primary underline" to="/app/pur/suppliers">{t('pur.suppliersTitle')}</Link></span>
      </PageHeader>
      <select className={`${inputCls} mb-3`} aria-label={t('pur.statusLabel')} value={status} onChange={(e) => setStatus(e.target.value)}>
        <option value="">{t('pur.allStatuses')}</option>
        {STATUSES.map((s) => <option key={s} value={s}>{t(`pur.status.${s}`)}</option>)}
      </select>
      <Card>
        {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} /> : list.data.items.length === 0 ? <EmptyState>{t('pur.noRequests')}</EmptyState> : (
          <table className="w-full text-sm">
            <thead><tr className="text-left text-ink-muted"><th>{t('pur.requestNo')}</th><th>{t('pur.title')}</th><th className="text-right">{t('pur.estimate')}</th>
              <th className="text-right">{t('pur.ordered')}</th><th /></tr></thead>
            <tbody>
              {list.data.items.map((r) => (
                <tr key={r.id} className="border-t border-line">
                  <td><Link className="font-mono text-primary underline" to={`/app/pur/requests/${r.id}`}>{r.requestNo}</Link></td><td>{r.title}</td>
                  <td className="text-right tabular-nums">{formatVnd(r.estimatedAmount)}</td><td className="text-right tabular-nums">{formatVnd(r.orderedAmount)}</td>
                  <td><PurStatus status={r.status} t={t} /></td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </Card>
      {canCreate && (
        <Card title={t('pur.newRequest')} className="mt-4">
          {create.isError && <div className="mb-2"><ErrorState error={create.error} /></div>}
          <form onSubmit={(e) => {
            e.preventDefault();
            create.mutate({ projectId: Number(f.projectId), title: f.title, purpose: f.purpose || undefined, neededBy: f.neededBy || undefined, lines: toItems(rows) },
              { onSuccess: (r) => nav(`/app/pur/requests/${r.id}`) });
          }}>
            <div className="mb-2 grid gap-2 sm:grid-cols-3">
              <select className={inputCls} aria-label={t('pur.project')} value={f.projectId} onChange={(e) => setF({ ...f, projectId: e.target.value })} required>
                <option value="">{t('pur.project')}</option>
                {(projects.data?.items ?? []).map((p) => <option key={p.id} value={p.id}>{p.projectCode} – {p.projectName}</option>)}
              </select>
              <input className={inputCls} placeholder={t('pur.title')} aria-label={t('pur.title')} value={f.title} onChange={(e) => setF({ ...f, title: e.target.value })} required />
              <DateInput className={inputCls} aria-label={t('pur.neededBy')} value={f.neededBy} onChange={(e) => setF({ ...f, neededBy: e.target.value })} />
            </div>
            <ItemsEditor rows={rows} onChange={setRows} t={t} projectId={f.projectId ? Number(f.projectId) : null} />
            <div className="mt-2 flex items-center gap-2">
              <Button type="button" onClick={() => setRows([...rows, emptyItem()])}>{t('pur.addLine')}</Button>
              <span className="text-sm">{t('pur.estimate')}: <b className="tabular-nums">{formatVnd(itemsTotal(rows))}</b></span>
              <Button className="ml-auto" variant="primary" type="submit" loading={create.isPending}>{t('pur.saveDraft')}</Button>
            </div>
          </form>
        </Card>
      )}
    </>
  );
}
