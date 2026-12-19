import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { PortalAccountButton } from '../../../domain-ui/PortalAccountButton';
import { AiAskButtons } from '../../../domain-ui/AiContextActions';
import { Button, Card, EmptyState, ErrorState, Loading, PageHeader } from '../../../design-system';
import { useCan } from '../../../platform/permissions/useCan';
import { useCreateSupplier, useSupplierStatus, useSuppliers } from '../api';
import { inputCls, PurStatus } from './shared';
import { SupplierBankDialog } from './SupplierBankChanges';
import type { Supplier } from '../api';

/** Suppliers of the legal entity; a blocked supplier gets no new order issued. */
export function SuppliersPage() {
  const { t } = useTranslation();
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
      <PageHeader title={t('pur.suppliersTitle')} />
      {[create, status].map((m, n) => m.isError && <div key={n} className="mb-3"><ErrorState error={m.error} /></div>)}
      <input className={`${inputCls} mb-3`} placeholder={t('pur.search')} aria-label={t('pur.search')} value={q} onChange={(e) => setQ(e.target.value)} />
      <Card>
        {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} /> : list.data.length === 0 ? <EmptyState>{t('pur.noSuppliers')}</EmptyState> : (
          <table className="w-full text-sm">
            <thead><tr className="text-left text-ink-muted"><th>{t('pur.code')}</th><th>{t('pur.name')}</th><th>{t('pur.taxCode')}</th><th>{t('pur.contact')}</th><th /><th /></tr></thead>
            <tbody>
              {list.data.map((s) => (
                <tr key={s.id} className="border-t border-line">
                  <td className="font-mono">{s.supplierCode}</td><td>{s.supplierName}</td><td>{s.taxCode}</td>
                  <td>{[s.contactName, s.contactPhone].filter(Boolean).join(' · ')}</td><td><PurStatus status={s.status} t={t} /></td>
                  <td>{manage && (
                    <Button loading={status.isPending} onClick={() => {
                      const block = s.status === 'ACTIVE';
                      const reason = block ? window.prompt(t('pur.reasonAsk')) ?? '' : undefined;
                      if (block && !reason?.trim()) return;
                      status.mutate({ id: s.id, action: block ? 'block' : 'unblock', rowVersion: s.rowVersion, reason });
                    }}>{t(s.status === 'ACTIVE' ? 'pur.block' : 'pur.unblock')}</Button>
                  )}
                  {canBank && <Button variant="ghost" onClick={() => setBankOf(s)}>{t('pur.bank.open')}</Button>}
                  {s.status === 'ACTIVE' && <PortalAccountButton owner={{ userType: 'VENDOR', partnerId: s.id }} legalEntityIds={[s.legalEntityId]} defaultName={s.supplierName} />}
                  <AiAskButtons compact entity={{ type: 'pur.Supplier', id: s.id, label: s.supplierName }} /></td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </Card>
      {bankOf && <SupplierBankDialog supplier={bankOf} onClose={() => setBankOf(null)} />}
      {manage && (
        <Card title={t('pur.newSupplier')} className="mt-4">
          <form className="grid gap-2 sm:grid-cols-3" onSubmit={(e) => {
            e.preventDefault();
            create.mutate(Object.fromEntries(Object.entries(f).map(([k, v]) => [k, v.trim() || undefined])),
              { onSuccess: () => setF({ supplierCode: '', supplierName: '', taxCode: '', contactName: '', contactPhone: '', email: '' }) });
          }}>
            {(['supplierCode', 'supplierName', 'taxCode', 'contactName', 'contactPhone', 'email'] as const).map((k) => (
              <input key={k} className={inputCls} placeholder={t(`pur.field.${k}`)} aria-label={t(`pur.field.${k}`)} value={f[k]}
                required={k === 'supplierCode' || k === 'supplierName'} onChange={(e) => setF({ ...f, [k]: e.target.value })} />
            ))}
            <Button variant="primary" type="submit" loading={create.isPending}>{t('pur.add')}</Button>
          </form>
        </Card>
      )}
    </>
  );
}
