import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import { Mail, MapPin, Phone, UserRound } from 'lucide-react';
import {
  Button, Card, DataTable, DatePicker, Dialog, Drawer, ErrorState, Input, PageHeader, Select, useConfirm, useToast, type DataColumn,
} from '../../../design-system';
import { uploadDocument } from '../../../platform/documents/upload';
import { formatDate, formatDateTime, formatNumber } from '../../../platform/format';
import { PortalAccountButton } from '../../../domain-ui/PortalAccountButton';
import { useAuthStore } from '../../../platform/auth/authStore';
import { useCan } from '../../../platform/permissions/useCan';
import { AgyStatus, businessToday } from './shared';
import { ContactCard, PartnerCell } from '../components/ContactCard';
import { PayeeProfileDialog } from './CommissionTax';
import {
  BASES, CONTRACT_STATUSES, type AgencyContract, type Partner, useContracts, useCreateContract, useProjectOptions, useCreatePartner, usePartnerAction, usePartners,
} from '../api';

/** Agency partners and distribution contracts (M10 slice 1, ADR-024). Contracts are approved in the approval inbox. */
export function AgencyPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const managePartner = useCan('agy.partner.manage');
  const manageContract = useCan('agy.contract.manage');
  const partners = usePartners({});
  const [status, setStatus] = useState('');
  const contracts = useContracts({ status: status || undefined });
  const [dialog, setDialog] = useState<'partner' | 'contract' | null>(null);
  const [taxOf, setTaxOf] = useState<number | null>(null);
  const [selectedId, setSelectedId] = useState<number | null>(null);
  const selected = partners.data?.items.find((p) => p.id === selectedId) ?? null;
  const partnerColumns: DataColumn<Partner>[] = [
    { key: 'partner', header: t('agy.partner.name'), cell: (p) => <PartnerCell name={p.partnerName} code={p.partnerCode} /> },
    { key: 'tax', header: t('agy.partner.taxCode'), cell: (p) => <span className="num">{p.taxCode}</span> },
    { key: 'rep', header: t('agy.partner.representative'), cell: (p) => p.representative ?? '–' },
    { key: 'contracts', header: t('agy.partner.contracts'), numeric: true, cell: (p) => formatNumber(p.activeContracts) },
    { key: 'status', header: t('agy.statusLabel'), cell: (p) => (
      <span className="flex flex-wrap items-center gap-1.5"><AgyStatus status={p.status} t={t} />
        {p.statusReason && <span className="text-caption text-ink-muted">{p.statusReason}</span>}</span>
    ) },
  ];
  const contractColumns: DataColumn<AgencyContract>[] = [
    { key: 'no', header: t('agy.contract.no'), cell: (c) => <Link className="num text-primary hover:underline" to={`/app/agency-contracts/${c.id}`}>{c.contractNo}</Link> },
    { key: 'partner', header: t('agy.partner.name'), cell: (c) => <PartnerCell name={c.partnerName} code={c.partnerCode} /> },
    { key: 'period', header: t('agy.contract.period'), numeric: true, cell: (c) => `${formatDate(c.validFrom)} – ${formatDate(c.validTo)}` },
    { key: 'status', header: t('agy.statusLabel'), cell: (c) => <AgyStatus status={c.status} t={t} /> },
  ];
  return (
    <>
      <PageHeader title={t('agy.title')} description={t('agy.hint')} actions={
        <span className="flex flex-wrap gap-2">
          {managePartner && <Button onClick={() => setDialog('partner')}>{t('agy.partner.create')}</Button>}
          {manageContract && <Button variant="primary" onClick={() => setDialog('contract')}>{t('agy.contract.create')}</Button>}
        </span>
      } />
      <div className="flex flex-col gap-6">
        <Card title={t('agy.partner.list')} description={t('agy.partner.listHint')} padding="none">
          {partners.isError ? <div className="p-4"><ErrorState error={partners.error} onRetry={() => void partners.refetch()} /></div> : (
            <DataTable caption={t('agy.partner.list')} columns={partnerColumns} rows={partners.data?.items ?? []} rowKey={(p) => p.id} loading={partners.isPending}
              onRowClick={(p) => setSelectedId(p.id)} rowLabel={(p) => `${p.partnerCode} · ${p.partnerName}`} selectedKey={selectedId}
              empty={t('agy.partner.empty')} />
          )}
        </Card>
        <Card title={t('agy.contract.list')} padding="none" actions={(
          <Select label={t('agy.statusLabel')} hideLabel className="w-44" value={status} onChange={(e) => setStatus(e.target.value)} placeholder={t('agy.all')}
            options={CONTRACT_STATUSES.map((s) => ({ value: s, label: t(`agy.status.${s}`) }))} />
        )}>
          {contracts.isError ? <div className="p-4"><ErrorState error={contracts.error} onRetry={() => void contracts.refetch()} /></div> : (
            <DataTable caption={t('agy.contract.list')} columns={contractColumns} rows={contracts.data?.items ?? []} rowKey={(c) => c.id} loading={contracts.isPending}
              onRowClick={(c) => navigate(`/app/agency-contracts/${c.id}`)} rowLabel={(c) => `${c.contractNo} · ${c.partnerName}`} empty={t('agy.contract.empty')} />
          )}
        </Card>
      </div>
      {selected && (
        <PartnerDrawer partner={selected} onClose={() => setSelectedId(null)} onTax={() => { setSelectedId(null); setTaxOf(selected.id); }} />
      )}
      {dialog === 'partner' && <PartnerDialog onClose={() => setDialog(null)} />}
      {dialog === 'contract' && <ContractDialog partners={partners.data?.items ?? []} onClose={() => setDialog(null)} />}
      {taxOf !== null && <PayeeProfileDialog partnerId={taxOf} onClose={() => setTaxOf(null)} />}
    </>
  );
}

/** Quick view of a partner beside the list: contact card, lifecycle steps (another person activates – the server checks), tax profile, portal account. */
function PartnerDrawer({ partner: p, onClose, onTax }: { partner: Partner; onClose: () => void; onTax: () => void }) {
  const { t } = useTranslation();
  const activate = useCan('agy.partner.activate');
  const me = useAuthStore((s) => s.me);
  const workingLes = me?.workingLegalEntityIds ?? [];
  const act = usePartnerAction();
  const { prompt } = useConfirm();
  const toast = useToast();
  const step = async (action: 'activate' | 'suspend' | 'terminate') => {
    const reason = action === 'activate' ? undefined
      : (await prompt({ title: `${t(`agy.partner.${action}`)} · ${p.partnerCode}`, label: t('agy.reasonAsk'), confirmLabel: t(`agy.partner.${action}`),
        tone: action === 'terminate' ? 'danger' : 'default' })) ?? '';
    if (action !== 'activate' && !reason?.trim()) return;
    act.mutate({ id: p.id, action, rowVersion: p.rowVersion, reason },
      { onSuccess: () => toast.show({ tone: 'success', title: t('agy.partner.stepDone', { action: t(`agy.partner.${action}`) }) }) });
  };
  const dash = (v: string | null) => v || '–';
  return (
    <Drawer open title={p.partnerName} description={p.partnerCode} onClose={onClose} footer={(
      <>
        {activate && (p.status === 'DRAFT' || p.status === 'SUSPENDED') && <Button variant="primary" onClick={() => void step('activate')}>{t('agy.partner.activate')}</Button>}
        {activate && p.status === 'ACTIVE' && <Button onClick={() => void step('suspend')}>{t('agy.partner.suspend')}</Button>}
        {activate && (p.status === 'ACTIVE' || p.status === 'SUSPENDED') && <Button variant="danger" onClick={() => void step('terminate')}>{t('agy.partner.terminate')}</Button>}
        <Button onClick={onTax}>{t('commission.tax.profile')}</Button>
        {p.status === 'ACTIVE' && <PortalAccountButton owner={{ userType: 'AGENCY', partnerId: p.id }} legalEntityIds={workingLes} defaultName={p.partnerName} />}
      </>
    )}>
      <div className="flex flex-col gap-4">
        <ContactCard name={p.partnerName} subtitle={<span className="num">{p.partnerCode} · {t('agy.partner.taxCode')} {p.taxCode}</span>}
          badges={<AgyStatus status={p.status} t={t} />}
          lines={[
            { key: 'rep', icon: <UserRound />, label: t('agy.partner.representative'), value: dash(p.representative) },
            { key: 'phone', icon: <Phone />, label: t('agy.partner.phone'), value: p.contactPhone ? <a className="num text-primary hover:underline" href={`tel:${p.contactPhone}`}>{p.contactPhone}</a> : '–' },
            { key: 'email', icon: <Mail />, label: t('agy.partner.email'), value: p.contactEmail ? <a className="text-primary hover:underline" href={`mailto:${p.contactEmail}`}>{p.contactEmail}</a> : '–' },
            { key: 'address', icon: <MapPin />, label: t('agy.partner.address'), value: dash(p.address) },
          ]} />
        <dl className="grid grid-cols-[minmax(0,10rem)_minmax(0,1fr)] gap-x-4 gap-y-2 text-sm">
          <dt className="text-ink-muted">{t('agy.partner.contracts')}</dt><dd className="num">{formatNumber(p.activeContracts)}</dd>
          {p.activatedAt && <><dt className="text-ink-muted">{t('agy.partner.activatedAt')}</dt><dd className="num">{formatDateTime(p.activatedAt)}</dd></>}
          {p.statusReason && <><dt className="text-ink-muted">{t('agy.reason')}</dt><dd>{p.statusReason}</dd></>}
          <dt className="text-ink-muted">{t('agy.partner.createdAt')}</dt><dd className="num">{formatDateTime(p.createdAt)}</dd>
        </dl>
        <p className="text-caption text-ink-muted">{t('agy.partner.hint')}</p>
        {act.isError && <ErrorState error={act.error} />}
      </div>
    </Drawer>
  );
}

function PartnerDialog({ onClose }: { onClose: () => void }) {
  const { t } = useTranslation();
  const toast = useToast();
  const m = useCreatePartner();
  const [v, setV] = useState({ partnerCode: '', partnerName: '', taxCode: '', representative: '', contactPhone: '', contactEmail: '', address: '' });
  const f = (k: keyof typeof v) => ({ value: v[k], onChange: (e: React.ChangeEvent<HTMLInputElement>) => setV({ ...v, [k]: e.target.value }) });
  return (
    <Dialog open title={t('agy.partner.create')} onClose={onClose} size="lg">
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        m.mutate({ ...v, representative: v.representative || undefined, contactPhone: v.contactPhone || undefined, contactEmail: v.contactEmail || undefined,
          address: v.address || undefined }, { onSuccess: () => { toast.show({ tone: 'success', title: t('agy.partner.created') }); onClose(); } });
      }}>
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
          <Input label={t('agy.partner.code')} required {...f('partnerCode')} />
          <Input label={t('agy.partner.taxCode')} required {...f('taxCode')} />
        </div>
        <Input label={t('agy.partner.name')} required {...f('partnerName')} />
        <Input label={t('agy.partner.representative')} {...f('representative')} />
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
          <Input label={t('agy.partner.phone')} inputMode="tel" {...f('contactPhone')} />
          <Input label={t('agy.partner.email')} type="email" {...f('contactEmail')} />
        </div>
        <Input label={t('agy.partner.address')} {...f('address')} />
        <p className="text-caption text-ink-muted">{t('agy.partner.hint')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending}>{t('agy.partner.create')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

function ContractDialog({ partners, onClose }: { partners: Partner[]; onClose: () => void }) {
  const { t } = useTranslation();
  const toast = useToast();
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
    <Dialog open title={t('agy.contract.create')} onClose={onClose} size="lg">
      <form className="flex flex-col gap-3" onSubmit={async (e) => {
        e.preventDefault();
        setErr(null);
        try {
          const doc = file ? await uploadDocument(file, { title: `HĐPP ${partners.find((p) => p.id === Number(partnerId))?.partnerCode ?? ''}`,
            category: 'CONTRACT', confidentiality: 'INTERNAL' }) : null;
          m.mutate({ partnerId: Number(partnerId), projectId: Number(projectId), validFrom: from, validTo: to, signedDocumentId: doc?.id,
            maxActiveHolds: num(maxHolds), commissionTerms: { basis, ratePct: num(rate) ?? null, fixedAmountPerUnit: num(fixed) ?? null,
              paymentCondition: condition, contractClause: clause || null } },
            { onSuccess: () => { toast.show({ tone: 'success', title: t('agy.contract.created') }); onClose(); } });
        } catch (x) { setErr(x); }
      }}>
        <Select label={t('agy.partner.name')} required value={partnerId} onChange={(e) => setPartnerId(e.target.value)} placeholder=""
          options={partners.filter((p) => p.status !== 'TERMINATED').map((p) => ({ value: String(p.id), label: `${p.partnerCode} – ${p.partnerName}` }))} />
        <Select label={t('agy.contract.project')} required value={projectId} onChange={(e) => setProjectId(e.target.value)} placeholder=""
          options={(projects.data?.items ?? []).map((p) => ({ value: String(p.id), label: `${p.projectCode} – ${p.projectName}` }))} />
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
          <DatePicker label={t('agy.contract.from')} required value={from} onChange={setFrom} />
          <DatePicker label={t('agy.contract.to')} required value={to} onChange={setTo} />
        </div>
        <fieldset className="flex flex-col gap-3 rounded-lg border border-line p-3">
          <legend className="px-1 text-sm font-medium text-ink">{t('agy.terms.title')}</legend>
          <Select label={t('agy.terms.basis')} value={basis} onChange={(e) => setBasis(e.target.value)}
            options={BASES.map((b) => ({ value: b, label: t(`agy.terms.basisValue.${b}`) }))} />
          <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
            <Input label={t('agy.terms.rate')} type="number" step="0.01" min={0} max={100} numeric suffix="%" value={rate} onChange={(e) => setRate(e.target.value)} />
            <Input label={t('agy.terms.fixed')} type="number" min={0} numeric suffix="₫" value={fixed} onChange={(e) => setFixed(e.target.value)} />
          </div>
          <Input label={t('agy.terms.condition')} required value={condition} onChange={(e) => setCondition(e.target.value)} maxLength={1000} />
          <Input label={t('agy.terms.clause')} value={clause} onChange={(e) => setClause(e.target.value)} maxLength={255} />
          <p className="text-caption text-ink-muted">{t('agy.terms.hint')}</p>
        </fieldset>
        <Input label={t('agy.contract.maxHolds')} type="number" min={1} numeric value={maxHolds} onChange={(e) => setMaxHolds(e.target.value)} />
        <Input label={t('agy.contract.file')} type="file" accept=".pdf" onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
        {err !== null && <ErrorState error={err} />}
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={!partnerId || !projectId || !to || !condition || (!rate && !fixed)}>
            {t('agy.contract.create')}
          </Button>
        </div>
      </form>
    </Dialog>
  );
}
