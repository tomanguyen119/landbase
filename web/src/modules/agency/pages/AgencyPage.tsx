import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Button, Card, Dialog, EmptyState, ErrorState, Field, Loading, PageHeader } from '../../../design-system';
import { uploadDocument } from '../../../platform/documents/upload';
import { formatDate } from '../../../platform/format';
import { PortalAccountButton } from '../../../domain-ui/PortalAccountButton';
import { useAuthStore } from '../../../platform/auth/authStore';
import { useCan } from '../../../platform/permissions/useCan';
import { AgyStatus, businessToday, inputCls } from './shared';
import { PayeeProfileDialog } from './CommissionTax';
import {
  BASES, CONTRACT_STATUSES, type Partner, useContracts, useCreateContract, useProjectOptions, useCreatePartner, usePartnerAction, usePartners,
} from '../api';
import { DateField } from '../../../design-system/DateInput';

/** Agency partners and distribution contracts (M10 slice 1, ADR-024). Contracts are approved in the approval inbox. */
export function AgencyPage() {
  const { t } = useTranslation();
  const managePartner = useCan('agy.partner.manage');
  const activate = useCan('agy.partner.activate');
  const manageContract = useCan('agy.contract.manage');
  const partners = usePartners({});
  const me = useAuthStore((s) => s.me);
  const workingLes = me?.workingLegalEntityIds ?? [];
  const [status, setStatus] = useState('');
  const contracts = useContracts({ status: status || undefined });
  const act = usePartnerAction();
  const [dialog, setDialog] = useState<'partner' | 'contract' | null>(null);
  const [taxOf, setTaxOf] = useState<number | null>(null);
  const step = (p: Partner, action: 'activate' | 'suspend' | 'terminate') => {
    const reason = action === 'activate' ? undefined : window.prompt(t('agy.reasonAsk')) ?? '';
    if (action !== 'activate' && !reason?.trim()) return;
    act.mutate({ id: p.id, action, rowVersion: p.rowVersion, reason });
  };
  return (
    <>
      <PageHeader title={t('agy.title')} actions={
        <span className="flex gap-2">
          {managePartner && <Button onClick={() => setDialog('partner')}>{t('agy.partner.create')}</Button>}
          {manageContract && <Button variant="primary" onClick={() => setDialog('contract')}>{t('agy.contract.create')}</Button>}
        </span>
      } />
      <p className="mb-3 text-sm text-ink-muted">{t('agy.hint')}</p>
      {act.isError && <div className="mb-3"><ErrorState error={act.error} /></div>}
      <Card title={t('agy.partner.list')}>
        {partners.isPending ? <Loading /> : partners.isError ? <ErrorState error={partners.error} /> : partners.data.items.length === 0 ? (
          <EmptyState>{t('agy.partner.empty')}</EmptyState>
        ) : (
          <table className="w-full text-sm">
            <thead><tr className="text-left text-ink-muted">
              <th>{t('agy.partner.code')}</th><th>{t('agy.partner.name')}</th><th>{t('agy.partner.taxCode')}</th><th>{t('agy.partner.contracts')}</th>
              <th>{t('agy.statusLabel')}</th><th />
            </tr></thead>
            <tbody>
              {partners.data.items.map((p) => (
                <tr key={p.id} className="border-t border-line">
                  <td className="font-mono">{p.partnerCode}</td><td>{p.partnerName}</td><td>{p.taxCode}</td><td>{p.activeContracts}</td>
                  <td><AgyStatus status={p.status} t={t} />{p.statusReason && <span className="ml-1 text-xs text-ink-muted">{p.statusReason}</span>}</td>
                  <td className="flex gap-1 py-1">
                    {activate && (p.status === 'DRAFT' || p.status === 'SUSPENDED') && <Button onClick={() => step(p, 'activate')}>{t('agy.partner.activate')}</Button>}
                    {activate && p.status === 'ACTIVE' && <Button onClick={() => step(p, 'suspend')}>{t('agy.partner.suspend')}</Button>}
                    {activate && (p.status === 'ACTIVE' || p.status === 'SUSPENDED') && <Button onClick={() => step(p, 'terminate')}>{t('agy.partner.terminate')}</Button>}
                    <Button onClick={() => setTaxOf(p.id)}>{t('commission.tax.profile')}</Button>
                    {p.status === 'ACTIVE' && <PortalAccountButton owner={{ userType: 'AGENCY', partnerId: p.id }} legalEntityIds={workingLes} defaultName={p.partnerName} />}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </Card>
      <Card className="mt-4" title={t('agy.contract.list')}>
        <select aria-label={t('agy.statusLabel')} className={`${inputCls} mb-2`} value={status} onChange={(e) => setStatus(e.target.value)}>
          <option value="">{t('agy.all')}</option>
          {CONTRACT_STATUSES.map((s) => <option key={s} value={s}>{t(`agy.status.${s}`)}</option>)}
        </select>
        {contracts.isPending ? <Loading /> : contracts.isError ? <ErrorState error={contracts.error} /> : contracts.data.items.length === 0 ? (
          <EmptyState>{t('agy.contract.empty')}</EmptyState>
        ) : (
          <table className="w-full text-sm">
            <thead><tr className="text-left text-ink-muted">
              <th>{t('agy.contract.no')}</th><th>{t('agy.partner.name')}</th><th>{t('agy.contract.period')}</th><th>{t('agy.statusLabel')}</th>
            </tr></thead>
            <tbody>
              {contracts.data.items.map((c) => (
                <tr key={c.id} className="border-t border-line">
                  <td><Link className="font-mono text-primary hover:underline" to={`/app/agency-contracts/${c.id}`}>{c.contractNo}</Link></td>
                  <td>{c.partnerName}</td><td>{formatDate(c.validFrom)} – {formatDate(c.validTo)}</td><td><AgyStatus status={c.status} t={t} /></td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </Card>
      {dialog === 'partner' && <PartnerDialog onClose={() => setDialog(null)} />}
      {dialog === 'contract' && <ContractDialog partners={partners.data?.items ?? []} onClose={() => setDialog(null)} />}
      {taxOf !== null && <PayeeProfileDialog partnerId={taxOf} onClose={() => setTaxOf(null)} />}
    </>
  );
}

function PartnerDialog({ onClose }: { onClose: () => void }) {
  const { t } = useTranslation();
  const m = useCreatePartner();
  const [v, setV] = useState({ partnerCode: '', partnerName: '', taxCode: '', representative: '', contactPhone: '', contactEmail: '', address: '' });
  const f = (k: keyof typeof v) => ({ value: v[k], onChange: (e: React.ChangeEvent<HTMLInputElement>) => setV({ ...v, [k]: e.target.value }) });
  return (
    <Dialog open title={t('agy.partner.create')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        m.mutate({ ...v, representative: v.representative || undefined, contactPhone: v.contactPhone || undefined, contactEmail: v.contactEmail || undefined,
          address: v.address || undefined }, { onSuccess: onClose });
      }}>
        <div className="grid grid-cols-2 gap-3">
          <Field label={t('agy.partner.code')} required {...f('partnerCode')} />
          <Field label={t('agy.partner.taxCode')} required {...f('taxCode')} />
        </div>
        <Field label={t('agy.partner.name')} required {...f('partnerName')} />
        <Field label={t('agy.partner.representative')} {...f('representative')} />
        <div className="grid grid-cols-2 gap-3">
          <Field label={t('agy.partner.phone')} {...f('contactPhone')} />
          <Field label={t('agy.partner.email')} type="email" {...f('contactEmail')} />
        </div>
        <Field label={t('agy.partner.address')} {...f('address')} />
        <p className="text-xs text-ink-muted">{t('agy.partner.hint')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending}>{t('agy.partner.create')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

function ContractDialog({ partners, onClose }: { partners: Partner[]; onClose: () => void }) {
  const { t } = useTranslation();
  const projects = useProjectOptions();
  const m = useCreateContract();
  const [partnerId, setPartnerId] = useState('');
  const [projectId, setProjectId] = useState('');
  const [from, setFrom] = useState(businessToday());
  const [to, setTo] = useState('');
  const [basis, setBasis] = useState<string>('NET_EX_VAT');
  const [rate, setRate] = useState('');
  const [fixed, setFixed] = useState('');
  const [condition, setCondition] = useState('');
  const [clause, setClause] = useState('');
  const [maxHolds, setMaxHolds] = useState('');
  const [file, setFile] = useState<File | null>(null);
  const [err, setErr] = useState<unknown>(null);
  const num = (s: string) => (s.trim() === '' ? undefined : Number(s));
  return (
    <Dialog open title={t('agy.contract.create')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={async (e) => {
        e.preventDefault();
        setErr(null);
        try {
          const doc = file ? await uploadDocument(file, { title: `HĐPP ${partners.find((p) => p.id === Number(partnerId))?.partnerCode ?? ''}`,
            category: 'CONTRACT', confidentiality: 'INTERNAL' }) : null;
          m.mutate({ partnerId: Number(partnerId), projectId: Number(projectId), validFrom: from, validTo: to, signedDocumentId: doc?.id,
            maxActiveHolds: num(maxHolds), commissionTerms: { basis, ratePct: num(rate) ?? null, fixedAmountPerUnit: num(fixed) ?? null,
              paymentCondition: condition, contractClause: clause || null } }, { onSuccess: onClose });
        } catch (x) { setErr(x); }
      }}>
        <label className="flex flex-col gap-1 text-sm"><span className="font-medium">{t('agy.partner.name')}</span>
          <select className={inputCls} required value={partnerId} onChange={(e) => setPartnerId(e.target.value)}>
            <option value="" />
            {partners.filter((p) => p.status !== 'TERMINATED').map((p) => <option key={p.id} value={p.id}>{p.partnerCode} – {p.partnerName}</option>)}
          </select>
        </label>
        <label className="flex flex-col gap-1 text-sm"><span className="font-medium">{t('agy.contract.project')}</span>
          <select className={inputCls} required value={projectId} onChange={(e) => setProjectId(e.target.value)}>
            <option value="" />
            {projects.data?.items.map((p) => <option key={p.id} value={p.id}>{p.projectCode} – {p.projectName}</option>)}
          </select>
        </label>
        <div className="grid grid-cols-2 gap-3">
          <DateField label={t('agy.contract.from')} required value={from} onChange={(e) => setFrom(e.target.value)} />
          <DateField label={t('agy.contract.to')} required value={to} onChange={(e) => setTo(e.target.value)} />
        </div>
        <fieldset className="flex flex-col gap-2 rounded border border-line p-2">
          <legend className="px-1 text-sm font-medium">{t('agy.terms.title')}</legend>
          <select aria-label={t('agy.terms.basis')} className={inputCls} value={basis} onChange={(e) => setBasis(e.target.value)}>
            {BASES.map((b) => <option key={b} value={b}>{t(`agy.terms.basisValue.${b}`)}</option>)}
          </select>
          <div className="grid grid-cols-2 gap-3">
            <Field label={t('agy.terms.rate')} type="number" step="0.01" min={0} max={100} value={rate} onChange={(e) => setRate(e.target.value)} />
            <Field label={t('agy.terms.fixed')} type="number" min={0} value={fixed} onChange={(e) => setFixed(e.target.value)} />
          </div>
          <Field label={t('agy.terms.condition')} required value={condition} onChange={(e) => setCondition(e.target.value)} maxLength={1000} />
          <Field label={t('agy.terms.clause')} value={clause} onChange={(e) => setClause(e.target.value)} maxLength={255} />
          <p className="text-xs text-ink-muted">{t('agy.terms.hint')}</p>
        </fieldset>
        <Field label={t('agy.contract.maxHolds')} type="number" min={1} value={maxHolds} onChange={(e) => setMaxHolds(e.target.value)} />
        <label className="flex flex-col gap-1 text-sm"><span className="font-medium">{t('agy.contract.file')}</span>
          <input type="file" accept=".pdf" onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
        </label>
        {err !== null && <ErrorState error={err} />}
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={!partnerId || !projectId || !to || !condition || (!rate && !fixed)}>
            {t('agy.contract.create')}
          </Button>
        </div>
      </form>
    </Dialog>
  );
}
