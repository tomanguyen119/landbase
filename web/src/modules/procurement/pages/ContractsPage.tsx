import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import type { TFunction } from 'i18next';
import { Badge, Button, Card, DataTable, DatePicker, ErrorState, FilterBar, Input, PageHeader, Select, type Tone } from '../../../design-system';
import { formatDate, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { DocumentPicker, ProjectPicker, SupplierPicker } from '../../../platform/pickers';
import { itemsTotal, toItems, type ItemInput } from '../api';
import { CONTRACT_TYPES, PRICE_TYPES, useContracts, useCreateContract, type ContractListItem, type ContractStatus } from '../contractsApi';
import { emptyItem, ItemsEditor } from './shared';

const STATUSES: ContractStatus[] = ['DRAFT', 'ACTIVE', 'SETTLEMENT_PENDING', 'SETTLED', 'CANCELLED'];
const tone: Record<string, Tone> = { DRAFT: 'neutral', ACTIVE: 'primary', SETTLEMENT_PENDING: 'warning', SETTLED: 'success', CANCELLED: 'neutral',
  APPROVED: 'success', REJECTED: 'danger' };
export function CtrStatus({ status, t }: { status: string; t: TFunction }) {
  return <Badge tone={tone[status] ?? 'neutral'} size="sm">{t(`pur.ctr.status.${status}`, { defaultValue: status })}</Badge>;
}
const num = (s: string) => Number(s.replace(/\s/g, '').replace(/\./g, '').replace(',', '.')) || 0;

/** Contractor contracts of the projects in scope (ADR-118) and a new draft contract with its BOQ. */
export function ContractsPage() {
  const { t } = useTranslation();
  const nav = useNavigate();
  const [status, setStatus] = useState('');
  const list = useContracts({ status: status || undefined });
  const canManage = useCan('pur.contract.manage');
  const create = useCreateContract();
  const [f, setF] = useState({ supplierId: null as number | null, projectId: null as number | null, contractType: 'CONSTRUCTION', priceType: 'FIXED_UNIT_PRICE',
    title: '', signedDate: '', advance: '0', recoveryPct: '0', retentionPct: '0', paymentTermDays: '', documentId: null as number | null });
  const [rows, setRows] = useState<ItemInput[]>([emptyItem(), emptyItem()]);
  return (
    <>
      <PageHeader title={t('pur.ctr.title')} description={t('pur.ctr.hint')}
        actions={<Link className="rounded-sm text-sm font-medium text-primary underline-offset-2 hover:underline focus-ring" to="/app/pur/requests">{t('pur.requestsTitle')}</Link>} />
      <Card padding="none">
        <FilterBar className="border-b border-line p-3" resultCount={list.data?.length}
          active={status ? [{ key: 'status', label: t(`pur.ctr.status.${status}`), onRemove: () => setStatus('') }] : []}>
          <Select hideLabel label={t('pur.statusLabel')} className="w-56" value={status} onChange={(e) => setStatus(e.target.value)} placeholder={t('pur.allStatuses')}
            options={STATUSES.map((s) => ({ value: s, label: t(`pur.ctr.status.${s}`) }))} />
        </FilterBar>
        <DataTable<ContractListItem> caption={t('pur.ctr.title')} rows={list.data ?? []} rowKey={(r) => r.id} loading={list.isPending} error={list.error}
          empty={t('pur.ctr.none')} onRowClick={(r) => nav(`/app/pur/contracts/${r.id}`)} rowLabel={(r) => `${r.contractNo} – ${r.title}`}
          columns={[
            { key: 'no', header: t('pur.ctr.no'), cell: (r) => <Link className="num font-mono text-primary underline-offset-2 hover:underline" to={`/app/pur/contracts/${r.id}`}>{r.contractNo}</Link> },
            { key: 'title', header: t('pur.title'), value: (r) => r.title },
            { key: 'supplier', header: t('pur.ctr.contractor'), value: (r) => r.supplierName },
            { key: 'signed', header: t('pur.ctr.signedDate'), cell: (r) => (r.signedDate ? formatDate(r.signedDate) : '—') },
            { key: 'value', header: t('pur.ctr.currentValue'), numeric: true, cell: (r) => formatVnd(r.currentValue) },
            { key: 'accepted', header: t('pur.ctr.acceptedValue'), numeric: true, cell: (r) => formatVnd(r.acceptedValue) },
            { key: 'status', header: t('pur.statusLabel'), cell: (r) => <CtrStatus status={r.status} t={t} /> },
          ]} />
      </Card>
      {canManage && (
        <Card title={t('pur.ctr.new')} className="mt-4 xl:mt-6">
          {create.isError && <div className="mb-3"><ErrorState error={create.error} /></div>}
          <p className="mb-3 rounded-md bg-info-soft px-3 py-2 text-caption text-info-fg">{t('pur.ctr.newHint')}</p>
          <form onSubmit={(e) => {
            e.preventDefault();
            if (!f.supplierId || !f.projectId) return;
            create.mutate({ supplierId: f.supplierId, projectId: f.projectId, contractType: f.contractType, priceType: f.priceType, title: f.title,
              signedDate: f.signedDate || undefined, advanceAmount: Math.round(num(f.advance)), advanceRecoveryPct: num(f.recoveryPct), retentionPct: num(f.retentionPct),
              paymentTermDays: f.paymentTermDays ? Number(f.paymentTermDays) : undefined, documentId: f.documentId ?? undefined, lines: toItems(rows) },
            { onSuccess: (r) => nav(`/app/pur/contracts/${r.id}`) });
          }}>
            <div className="mb-3 grid gap-3 sm:grid-cols-3">
              <ProjectPicker label={t('pur.project')} required value={f.projectId} onChange={(v) => setF({ ...f, projectId: v })} />
              <SupplierPicker label={t('pur.ctr.contractor')} status="ACTIVE" required value={f.supplierId} onChange={(v) => setF({ ...f, supplierId: v })} />
              <Input label={t('pur.title')} value={f.title} onChange={(e) => setF({ ...f, title: e.target.value })} required />
              <Select label={t('pur.ctr.type')} value={f.contractType} onChange={(e) => setF({ ...f, contractType: e.target.value })}
                options={CONTRACT_TYPES.map((x) => ({ value: x, label: t(`pur.ctr.types.${x}`) }))} />
              <Select label={t('pur.ctr.priceType')} value={f.priceType} onChange={(e) => setF({ ...f, priceType: e.target.value })}
                options={PRICE_TYPES.map((x) => ({ value: x, label: t(`pur.ctr.priceTypes.${x}`) }))} />
              <DatePicker label={t('pur.ctr.signedDate')} value={f.signedDate} onChange={(v) => setF({ ...f, signedDate: v })} />
              <Input numeric inputMode="numeric" label={t('pur.ctr.advance')} value={f.advance} onChange={(e) => setF({ ...f, advance: e.target.value })} />
              <Input numeric inputMode="decimal" label={t('pur.ctr.recoveryPct')} value={f.recoveryPct} onChange={(e) => setF({ ...f, recoveryPct: e.target.value })} />
              <Input numeric inputMode="decimal" label={t('pur.ctr.retentionPct')} value={f.retentionPct} onChange={(e) => setF({ ...f, retentionPct: e.target.value })} />
              <Input numeric inputMode="numeric" label={t('pur.paymentTermDays')} value={f.paymentTermDays} onChange={(e) => setF({ ...f, paymentTermDays: e.target.value })} />
              <DocumentPicker label={t('pur.ctr.signedCopy')} value={f.documentId} onChange={(v) => setF({ ...f, documentId: v })} />
            </div>
            <div className="-mx-4 border-y border-line"><ItemsEditor rows={rows} onChange={setRows} t={t} projectId={f.projectId} /></div>
            <div className="mt-3 flex flex-wrap items-center gap-2">
              <Button type="button" onClick={() => setRows([...rows, emptyItem()])}>{t('pur.addLine')}</Button>
              <span className="text-sm">{t('pur.ctr.originalValue')}: <b className="num">{formatVnd(itemsTotal(rows))}</b></span>
              <Button className="ml-auto" variant="primary" type="submit" loading={create.isPending}>{t('pur.saveDraft')}</Button>
            </div>
          </form>
        </Card>
      )}
    </>
  );
}
