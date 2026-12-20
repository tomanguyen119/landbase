import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { PortalAccountButton } from '../../../domain-ui/PortalAccountButton';
import { AiAskButtons } from '../../../domain-ui/AiContextActions';
import { Button, Card, DataTable, ErrorState, FilterBar, Input, PageHeader, useConfirm, useToast } from '../../../design-system';
import { useCan } from '../../../platform/permissions/useCan';
import { useCreateSupplier, useSupplierStatus, useSuppliers } from '../api';
import { PurStatus } from './shared';
import { SupplierBankDialog } from './SupplierBankChanges';
import type { Supplier } from '../api';

const FIELDS = ['supplierCode', 'supplierName', 'taxCode', 'contactName', 'contactPhone', 'email'] as const;

/** Suppliers of the legal entity; a blocked supplier gets no new order issued. */
export function SuppliersPage() {
  const { t } = useTranslation();
  const { prompt } = useConfirm();
  const toast = useToast();
  const [q, setQ] = useState('');
  const list = useSuppliers(q || undefined);
  const manage = useCan('pur.supplier.manage');
  const create = useCreateSupplier();
  const status = useSupplierStatus();
  const canBankRequest = useCan('pur.supplier.bank.request');
  const canBankApprove = useCan('pur.supplier.bank.approve');
  const canBank = canBankRequest || canBankApprove;
  const [bankOf, setBankOf] = useState<Supplier | null>(null);
  const [f, setF] = useState({ supplierCode: '', supplierName: '', taxCode: '', contactName: '', contactPhone: '', email: '' });
  return (
    <>
      <PageHeader title={t('pur.suppliersTitle')} description={t('pur.suppliersHint')} />
      {[create, status].map((m, n) => m.isError && <div key={n} className="mb-3"><ErrorState error={m.error} /></div>)}
      <Card padding="none">
        <FilterBar className="border-b border-line p-3" search={q} onSearch={setQ} searchLabel={t('pur.search')} resultCount={list.data?.length} />
        <DataTable<Supplier> caption={t('pur.suppliersTitle')} rows={list.data ?? []} rowKey={(s) => s.id} loading={list.isPending} error={list.error}
          empty={t('pur.noSuppliers')} columns={[
            { key: 'code', header: t('pur.code'), cell: (s) => <span className="num font-mono">{s.supplierCode}</span> },
            { key: 'name', header: t('pur.name'), value: (s) => s.supplierName },
            { key: 'tax', header: t('pur.taxCode'), cell: (s) => <span className="num">{s.taxCode}</span> },
            { key: 'contact', header: t('pur.contact'), value: (s) => [s.contactName, s.contactPhone].filter(Boolean).join(' · ') },
            { key: 'status', header: t('pur.statusLabel'), cell: (s) => <PurStatus status={s.status} t={t} /> },
            { key: 'act', header: <span className="sr-only">{t('pur.actions')}</span>, cell: (s) => (
              <div className="flex flex-wrap items-center gap-1.5">
                {manage && (
                  <Button size="sm" variant={s.status === 'ACTIVE' ? 'danger' : 'secondary'} loading={status.isPending} onClick={async () => {
                    const block = s.status === 'ACTIVE';
                    const reason = block
                      ? await prompt({ title: `${t('pur.block')} – ${s.supplierName}`, label: t('pur.reasonAsk'), confirmLabel: t('pur.block'), cancelLabel: t('app.back'),
                        tone: 'danger' }) ?? ''
                      : undefined;
                    if (block && !reason?.trim()) return;
                    status.mutate({ id: s.id, action: block ? 'block' : 'unblock', rowVersion: s.rowVersion, reason });
                  }}>{t(s.status === 'ACTIVE' ? 'pur.block' : 'pur.unblock')}</Button>
                )}
                {canBank && <Button size="sm" variant="ghost" onClick={() => setBankOf(s)}>{t('pur.bank.open')}</Button>}
                {s.status === 'ACTIVE' && <PortalAccountButton owner={{ userType: 'VENDOR', partnerId: s.id }} legalEntityIds={[s.legalEntityId]} defaultName={s.supplierName} />}
                <AiAskButtons compact entity={{ type: 'pur.Supplier', id: s.id, label: s.supplierName }} />
              </div>) },
          ]} />
      </Card>
      {bankOf && <SupplierBankDialog supplier={bankOf} onClose={() => setBankOf(null)} />}
      {manage && (
        <Card title={t('pur.newSupplier')} className="mt-4 xl:mt-6">
          <form className="grid items-end gap-3 sm:grid-cols-2 lg:grid-cols-3" onSubmit={(e) => {
            e.preventDefault();
            create.mutate(Object.fromEntries(Object.entries(f).map(([k, v]) => [k, v.trim() || undefined])),
              { onSuccess: () => {
                setF({ supplierCode: '', supplierName: '', taxCode: '', contactName: '', contactPhone: '', email: '' });
                toast.show({ title: t('pur.supplierAdded'), tone: 'success' });
              } });
          }}>
            {FIELDS.map((k) => (
              <Input key={k} label={t(`pur.field.${k}`)} value={f[k]}
                required={k === 'supplierCode' || k === 'supplierName'} onChange={(e) => setF({ ...f, [k]: e.target.value })} />
            ))}
            <div><Button variant="primary" type="submit" loading={create.isPending}>{t('pur.add')}</Button></div>
          </form>
        </Card>
      )}
    </>
  );
}
