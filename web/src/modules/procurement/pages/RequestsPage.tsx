import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import { Button, Card, DataTable, DatePicker, ErrorState, FilterBar, Input, PageHeader, Select } from '../../../design-system';
import { formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { itemsTotal, toItems, useCreateRequest, useProjectOptions, useRequests, type ItemInput, type PurchaseRequest } from '../api';
import { emptyItem, ItemsEditor, PurStatus } from './shared';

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
      <PageHeader title={t('pur.requestsTitle')} description={t('pur.requestsHint')}
        actions={<span className="flex gap-4">
          <Link className="rounded-sm text-sm font-medium text-primary underline-offset-2 hover:underline focus-ring" to="/app/pur/contracts">{t('pur.ctr.title')}</Link>
          <Link className="rounded-sm text-sm font-medium text-primary underline-offset-2 hover:underline focus-ring" to="/app/pur/suppliers">{t('pur.suppliersTitle')}</Link>
        </span>} />
      <Card padding="none">
        <FilterBar className="border-b border-line p-3" resultCount={list.data?.total}
          active={status ? [{ key: 'status', label: t(`pur.status.${status}`), onRemove: () => setStatus('') }] : []}>
          <Select hideLabel label={t('pur.statusLabel')} className="w-48" value={status} onChange={(e) => setStatus(e.target.value)} placeholder={t('pur.allStatuses')}
            options={STATUSES.map((s) => ({ value: s, label: t(`pur.status.${s}`) }))} />
        </FilterBar>
        <DataTable<PurchaseRequest> caption={t('pur.requestsTitle')} rows={list.data?.items ?? []} rowKey={(r) => r.id} loading={list.isPending} error={list.error}
          empty={t('pur.noRequests')} onRowClick={(r) => nav(`/app/pur/requests/${r.id}`)} rowLabel={(r) => `${r.requestNo} – ${r.title}`}
          columns={[
            { key: 'no', header: t('pur.requestNo'), cell: (r) => <Link className="num font-mono text-primary underline-offset-2 hover:underline" to={`/app/pur/requests/${r.id}`}>{r.requestNo}</Link> },
            { key: 'title', header: t('pur.title'), value: (r) => r.title },
            { key: 'estimate', header: t('pur.estimate'), numeric: true, cell: (r) => formatVnd(r.estimatedAmount) },
            { key: 'ordered', header: t('pur.ordered'), numeric: true, cell: (r) => formatVnd(r.orderedAmount) },
            { key: 'status', header: t('pur.statusLabel'), cell: (r) => <PurStatus status={r.status} t={t} /> },
          ]} />
      </Card>
      {canCreate && (
        <Card title={t('pur.newRequest')} className="mt-4 xl:mt-6">
          {create.isError && <div className="mb-3"><ErrorState error={create.error} /></div>}
          <form onSubmit={(e) => {
            e.preventDefault();
            create.mutate({ projectId: Number(f.projectId), title: f.title, purpose: f.purpose || undefined, neededBy: f.neededBy || undefined, lines: toItems(rows) },
              { onSuccess: (r) => nav(`/app/pur/requests/${r.id}`) });
          }}>
            <div className="mb-3 grid gap-3 sm:grid-cols-3">
              <Select label={t('pur.project')} value={f.projectId} onChange={(e) => setF({ ...f, projectId: e.target.value })} required placeholder={t('pur.project')}
                options={(projects.data?.items ?? []).map((p) => ({ value: String(p.id), label: `${p.projectCode} – ${p.projectName}` }))} />
              <Input label={t('pur.title')} value={f.title} onChange={(e) => setF({ ...f, title: e.target.value })} required />
              <DatePicker label={t('pur.neededBy')} value={f.neededBy} onChange={(v) => setF({ ...f, neededBy: v })} />
            </div>
            <div className="-mx-4 border-y border-line"><ItemsEditor rows={rows} onChange={setRows} t={t} projectId={f.projectId ? Number(f.projectId) : null} /></div>
            <div className="mt-3 flex flex-wrap items-center gap-2">
              <Button type="button" onClick={() => setRows([...rows, emptyItem()])}>{t('pur.addLine')}</Button>
              <span className="text-sm">{t('pur.estimate')}: <b className="num">{formatVnd(itemsTotal(rows))}</b></span>
              <Button className="ml-auto" variant="primary" type="submit" loading={create.isPending}>{t('pur.saveDraft')}</Button>
            </div>
          </form>
        </Card>
      )}
    </>
  );
}
