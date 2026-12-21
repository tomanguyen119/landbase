import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { Button, Card, DatePicker, ErrorState, Input, LedgerTable, Loading, PageHeader, Select, useConfirm } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { formatDate, formatNumber, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { DocumentPicker } from '../../../platform/pickers';
import {
  childActions, contractActions, interimPreview, useChildAction, useContract, useContractAction, useCreateAcceptance, useCreateCertificate, useCreateVariation,
  type CertificateKind, type ChildKind, type ContractAction, type ContractorContract,
} from '../contractsApi';
import { useOverBudgetApproval } from '../overBudget';
import { businessToday } from './shared';
import { CtrStatus } from './ContractsPage';

const num = (s: string) => Number(s.replace(/\s/g, '').replace(/\./g, '').replace(',', '.')) || 0;

/**
 * One contractor contract (ADR-118): BOQ with accepted quantities, the running position (accepted, certified, advance, retention, invoiced),
 * variation orders, work acceptances and payment certificates. Each step is prepared by one person and approved by another.
 * Chain to payment: approved acceptance → approved certificate → contractor invoice (Payables) → payment request (Finance).
 */
export function ContractDetailPage() {
  const { t } = useTranslation();
  const id = Number(useParams().id);
  const q = useContract(id);
  const me = useAuthStore((s) => s.me?.userId);
  const can = {
    manage: useCan('pur.contract.manage'), approve: useCan('pur.contract.approve'), accManage: useCan('pur.acceptance.manage'),
    accApprove: useCan('pur.acceptance.approve'), certManage: useCan('pur.certificate.manage'), certApprove: useCan('pur.certificate.approve'),
  };
  const act = useContractAction();
  const child = useChildAction();
  const { prompt } = useConfirm();
  const withOverBudgetReason = useOverBudgetApproval();
  const [doc, setDoc] = useState<number | null>(null);
  const [signed, setSigned] = useState(businessToday());
  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const c = q.data;
  const p = c.position;
  const lineName = (lineId: number | null) => c.lines.find((l) => l.id === lineId)?.description ?? '—';

  const runContract = async (a: ContractAction) => {
    const needsReason = a === 'cancel' || a === 'settlement/return';
    const reason = needsReason ? await prompt({ title: t(`pur.ctr.act.${a}`), label: t('pur.reasonAsk'), confirmLabel: t(`pur.ctr.act.${a}`), cancelLabel: t('app.back'),
      tone: 'danger' }) ?? '' : undefined;
    if (needsReason && !reason?.trim()) return;
    if (a !== 'activate') {
      act.mutate({ id: c.id, action: a, rowVersion: c.rowVersion, reason, documentId: doc ?? undefined });
      return;
    }
    // FIN_BUDGET_CONTROL = REQUIRE_APPROVAL: a contract over budget is put in force only with the approver's reason (LD-020)
    await withOverBudgetReason((overBudgetReason) => act.mutateAsync({ id: c.id, action: a, rowVersion: c.rowVersion, documentId: doc ?? undefined,
      signedDate: signed, overBudgetReason }), { confirmLabel: t('pur.ctr.act.activate'), reset: act.reset });
  };
  const runChild = async (kind: ChildKind, d: { id: number; rowVersion: string }, a: 'approve' | 'reject' | 'cancel') => {
    const reason = a !== 'approve' ? await prompt({ title: t(`pur.ctr.act.${a}`), label: t('pur.reasonAsk'), confirmLabel: t(`pur.ctr.act.${a}`), cancelLabel: t('app.back'),
      tone: 'danger' }) ?? '' : undefined;
    if (a !== 'approve' && !reason?.trim()) return;
    if (kind !== 'variations' || a !== 'approve') {
      child.mutate({ kind, id: d.id, action: a, rowVersion: d.rowVersion, reason });
      return;
    }
    // a variation that raises the contract value is a new commitment – same FIN_BUDGET_CONTROL dialog as the contract (LD-020)
    await withOverBudgetReason((overBudgetReason) => child.mutateAsync({ kind, id: d.id, action: a, rowVersion: d.rowVersion, overBudgetReason }),
      { confirmLabel: t('pur.ctr.act.approve'), reset: child.reset });
  };
  const actions = contractActions(c, me, can.manage, can.approve);
  const needsDoc = actions.includes('settlement/request') || (actions.includes('activate') && !c.documentId);

  return (
    <>
      <PageHeader title={`${c.contractNo} · ${c.title}`} back={{ to: '/app/pur/contracts', label: t('pur.ctr.title') }} actions={
        <>{actions.map((a) => (
          <Button key={a} variant={a === 'cancel' || a === 'settlement/return' ? 'danger' : 'primary'} loading={act.isPending}
            disabled={(a === 'settlement/request' && !doc) || (a === 'activate' && !c.documentId && !doc)} onClick={() => void runContract(a)}>
            {t(`pur.ctr.act.${a}`)}</Button>
        ))}</>
      }>
        <span className="flex flex-wrap items-center gap-2"><CtrStatus status={c.status} t={t} /> {c.supplierName} · {t(`pur.ctr.types.${c.contractType}`)} ·
          {t(`pur.ctr.priceTypes.${c.priceType}`)}{c.signedDate && <> · {t('pur.ctr.signedDate')} <span className="num">{formatDate(c.signedDate)}</span></>}</span>
      </PageHeader>
      {[act, child].map((m, n) => m.isError && <div key={n} className="mb-3"><ErrorState error={m.error} /></div>)}
      {c.statusReason && <p className="mb-3 text-sm text-ink-muted">{t('pur.reason')}: {c.statusReason}</p>}
      <p className="mb-3 rounded-md bg-info-soft px-3 py-2 text-caption text-info-fg">{t(`pur.ctr.next.${c.status}`)}</p>
      {needsDoc && (
        <Card className="mb-4" title={actions.includes('activate') ? t('pur.ctr.signedCopy') : t('pur.ctr.settlementRecord')}>
          <div className="grid gap-3 sm:grid-cols-2">
            <DocumentPicker label={actions.includes('activate') ? t('pur.ctr.signedCopy') : t('pur.ctr.settlementRecord')} value={doc} onChange={setDoc} />
            {actions.includes('activate') && <DatePicker label={t('pur.ctr.signedDate')} value={signed} max={businessToday()} onChange={setSigned} />}
          </div>
        </Card>
      )}
      <div className="flex flex-col gap-4 xl:gap-6">
        <Card title={t('pur.ctr.position')}>
          <dl className="grid gap-3 sm:grid-cols-3 xl:grid-cols-6">
            {([['originalValue', p.originalValue], ['approvedVariations', p.approvedVariations], ['currentValue', p.currentValue], ['acceptedValue', p.acceptedValue],
              ['certifiedNet', p.certifiedNet], ['invoicedAmount', p.invoicedAmount], ['advancePaid', p.advancePaid], ['advanceOutstanding', p.advanceOutstanding],
              ['retentionHeld', p.retentionHeld], ['retentionReleased', p.retentionReleased], ['remainingValue', p.remainingValue]] as [string, number][]).map(([k, v]) => (
              <div key={k} className="rounded-md border border-line bg-surface-2/60 px-3 py-2">
                <dt className="text-caption text-ink-muted">{t(`pur.ctr.${k}`)}</dt><dd className="num text-ink">{formatVnd(v)}</dd>
              </div>))}
          </dl>
          <p className="mt-2 text-caption text-ink-muted">{t('pur.ctr.terms', { advance: formatVnd(c.advanceAmount), recovery: c.advanceRecoveryPct, retention: c.retentionPct })}
            {' '}<Link className="text-link underline-offset-2 hover:underline" to={`/app/fin/payables`}>{t('pur.ctr.toPayables')}</Link></p>
        </Card>

        <Card title={t('pur.ctr.boq')} padding="none">
          <LedgerTable caption={t('pur.ctr.boq')} rows={c.lines} rowKey={(l) => l.id} columns={[
            { key: 'seq', header: '#', cell: (l) => <span className="num">{l.seq}</span> },
            { key: 'item', header: t('pur.item'), cell: (l) => <>{l.itemCode && <span className="mr-1 font-mono">{l.itemCode}</span>}{l.description}
              {l.variationId && <span className="ml-1 text-caption text-warning-fg">({t('pur.ctr.fromVariation')})</span>}</> },
            { key: 'code', header: t('pur.costCode'), cell: (l) => <span className="font-mono">{l.costCode ?? '—'}</span> },
            { key: 'unit', header: t('pur.unit'), cell: (l) => l.unit },
            { key: 'qty', header: t('pur.qty'), numeric: true, cell: (l) => formatNumber(l.quantity) },
            { key: 'price', header: t('pur.unitPrice'), numeric: true, cell: (l) => formatVnd(l.unitPrice) },
            { key: 'amount', header: t('pur.amount'), numeric: true, cell: (l) => formatVnd(l.amount) },
            { key: 'acc', header: t('pur.ctr.acceptedQty'), numeric: true, cell: (l) => formatNumber(l.acceptedQuantity) },
          ]} totals={[{ key: 'total', cells: { item: t('pur.ctr.currentValue'), amount: formatVnd(c.currentValue) } }]} />
        </Card>

        <Card title={t('pur.ctr.variations')} padding="none">
          <LedgerTable caption={t('pur.ctr.variations')} rows={c.variations} rowKey={(v) => v.id} empty={t('pur.ctr.noneYet')} columns={[
            { key: 'no', header: t('pur.ctr.no'), cell: (v) => <span className="num font-mono">{v.variationNo}</span> },
            { key: 'title', header: t('pur.title'), cell: (v) => <>{v.title}<div className="text-caption text-ink-muted">{v.lines.map((l) =>
              `${l.contractLineId ? lineName(l.contractLineId) : l.description}: ${l.quantityDelta > 0 ? '+' : ''}${formatNumber(l.quantityDelta)}`).join('; ')}</div></> },
            { key: 'amount', header: t('pur.amount'), numeric: true, cell: (v) => formatVnd(v.amount) },
            { key: 'status', header: t('pur.statusLabel'), cell: (v) => <CtrStatus status={v.status} t={t} /> },
            { key: 'act', header: t('pur.actions'), cell: (v) => <>{childActions(v, me, can.manage, can.approve, true).map((a) => (
              <Button key={a} size="sm" variant={a === 'approve' ? 'primary' : 'danger'} onClick={() => void runChild('variations', v, a)}>{t(`pur.ctr.act.${a}`)}</Button>))}</> },
          ]} />
          {c.status === 'ACTIVE' && can.manage && <VariationForm c={c} />}
        </Card>

        <Card title={t('pur.ctr.acceptances')} padding="none">
          <LedgerTable caption={t('pur.ctr.acceptances')} rows={c.acceptances} rowKey={(a) => a.id} empty={t('pur.ctr.noneYet')} columns={[
            { key: 'no', header: t('pur.ctr.no'), cell: (a) => <span className="num font-mono">{a.acceptanceNo}</span> },
            { key: 'date', header: t('pur.ctr.acceptanceDate'), cell: (a) => formatDate(a.acceptanceDate) },
            { key: 'lines', header: t('pur.items'), cell: (a) => a.lines.map((l) => `${lineName(l.contractLineId)}: ${formatNumber(l.quantity)}`).join('; ') },
            { key: 'amount', header: t('pur.amount'), numeric: true, cell: (a) => formatVnd(a.amount) },
            { key: 'status', header: t('pur.statusLabel'), cell: (a) => <CtrStatus status={a.status} t={t} /> },
            { key: 'act', header: t('pur.actions'), cell: (a) => <>{childActions(a, me, can.accManage, can.accApprove).map((x) => (
              <Button key={x} size="sm" variant={x === 'approve' ? 'primary' : 'danger'} onClick={() => void runChild('acceptances', a, x)}>{t(`pur.ctr.act.${x}`)}</Button>))}</> },
          ]} />
          {c.status === 'ACTIVE' && can.accManage && <AcceptanceForm c={c} />}
        </Card>

        <Card title={t('pur.ctr.certificates')} padding="none">
          <LedgerTable caption={t('pur.ctr.certificates')} rows={c.certificates} rowKey={(x) => x.id} empty={t('pur.ctr.noneYet')} columns={[
            { key: 'no', header: t('pur.ctr.no'), cell: (x) => <span className="num font-mono">{x.certificateNo}</span> },
            { key: 'kind', header: t('pur.ctr.kind'), cell: (x) => t(`pur.ctr.kinds.${x.kind}`) },
            { key: 'gross', header: t('pur.ctr.gross'), numeric: true, cell: (x) => formatVnd(x.grossAmount + x.advanceAmount + x.retentionReleased) },
            { key: 'ded', header: t('pur.ctr.deductions'), numeric: true, cell: (x) => formatVnd(x.advanceRecovery + x.retentionHeld) },
            { key: 'net', header: t('pur.ctr.net'), numeric: true, cell: (x) => formatVnd(x.netAmount) },
            { key: 'inv', header: t('pur.ctr.invoicedAmount'), numeric: true, cell: (x) => formatVnd(x.invoicedAmount) },
            { key: 'status', header: t('pur.statusLabel'), cell: (x) => <CtrStatus status={x.status} t={t} /> },
            { key: 'act', header: t('pur.actions'), cell: (x) => <>{childActions(x, me, can.certManage, can.certApprove).map((a) => (
              <Button key={a} size="sm" variant={a === 'approve' ? 'primary' : 'danger'} onClick={() => void runChild('certificates', x, a)}>{t(`pur.ctr.act.${a}`)}</Button>))}</> },
          ]} />
          {can.certManage && (c.status === 'ACTIVE' || c.status === 'SETTLED') && <CertificateForm c={c} />}
        </Card>
      </div>
    </>
  );
}

function VariationForm({ c }: { c: ContractorContract }) {
  const { t } = useTranslation();
  const create = useCreateVariation();
  const [f, setF] = useState({ title: '', reason: '' });
  const [delta, setDelta] = useState<Record<number, string>>({});
  const [item, setItem] = useState({ description: '', unit: '', quantity: '', unitPrice: '', costCode: '' });
  return (
    <form className="border-t border-line px-4 py-3" onSubmit={(e) => {
      e.preventDefault();
      const lines = [
        ...Object.entries(delta).map(([k, v]) => ({ contractLineId: Number(k), quantityDelta: Number(v.replace(',', '.')) })).filter((x) => x.quantityDelta !== 0 && !Number.isNaN(x.quantityDelta)),
        ...(item.description.trim() && num(item.quantity) > 0 ? [{ quantityDelta: num(item.quantity), description: item.description.trim(), unit: item.unit.trim() || '-',
          unitPrice: Math.round(num(item.unitPrice)), costCode: item.costCode.trim().toUpperCase() || undefined }] : []),
      ];
      create.mutate({ contractId: c.id, title: f.title, reason: f.reason, lines }, { onSuccess: () => { setDelta({}); setF({ title: '', reason: '' }); } });
    }}>
      <h3 className="mb-2 text-sm font-semibold">{t('pur.ctr.newVariation')}</h3>
      {create.isError && <div className="mb-3"><ErrorState error={create.error} /></div>}
      <div className="mb-2 grid gap-3 sm:grid-cols-2">
        <Input label={t('pur.title')} value={f.title} onChange={(e) => setF({ ...f, title: e.target.value })} required />
        <Input label={t('pur.reason')} value={f.reason} onChange={(e) => setF({ ...f, reason: e.target.value })} required />
      </div>
      <div className="mb-2 grid gap-2 sm:grid-cols-3">
        {c.lines.map((l) => (
          <Input key={l.id} numeric inputMode="decimal" label={`${t('pur.ctr.delta')} – ${l.description} (${l.unit})`} value={delta[l.id] ?? ''}
            onChange={(e) => setDelta({ ...delta, [l.id]: e.target.value })} />))}
      </div>
      <div className="mb-2 grid gap-2 sm:grid-cols-5">
        <Input label={t('pur.ctr.newItem')} value={item.description} onChange={(e) => setItem({ ...item, description: e.target.value })} />
        <Input label={t('pur.unit')} value={item.unit} onChange={(e) => setItem({ ...item, unit: e.target.value })} />
        <Input numeric inputMode="decimal" label={t('pur.qty')} value={item.quantity} onChange={(e) => setItem({ ...item, quantity: e.target.value })} />
        <Input numeric inputMode="numeric" label={t('pur.unitPrice')} value={item.unitPrice} onChange={(e) => setItem({ ...item, unitPrice: e.target.value })} />
        <Input label={t('pur.costCode')} value={item.costCode} onChange={(e) => setItem({ ...item, costCode: e.target.value })} />
      </div>
      <Button variant="primary" type="submit" loading={create.isPending}>{t('pur.ctr.saveVariation')}</Button>
    </form>
  );
}

function AcceptanceForm({ c }: { c: ContractorContract }) {
  const { t } = useTranslation();
  const create = useCreateAcceptance();
  const [date, setDate] = useState(businessToday());
  const [doc, setDoc] = useState<number | null>(null);
  const [qty, setQty] = useState<Record<number, string>>({});
  return (
    <form className="border-t border-line px-4 py-3" onSubmit={(e) => {
      e.preventDefault();
      if (!doc) return;
      const lines = Object.entries(qty).map(([k, v]) => ({ contractLineId: Number(k), quantity: Number(v.replace(',', '.')) })).filter((x) => x.quantity > 0);
      create.mutate({ contractId: c.id, acceptanceDate: date, documentId: doc, lines }, { onSuccess: () => setQty({}) });
    }}>
      <h3 className="mb-2 text-sm font-semibold">{t('pur.ctr.newAcceptance')}</h3>
      {create.isError && <div className="mb-3"><ErrorState error={create.error} /></div>}
      <div className="mb-2 grid gap-3 sm:grid-cols-2">
        <DatePicker label={t('pur.ctr.acceptanceDate')} value={date} max={businessToday()} onChange={setDate} />
        <DocumentPicker label={t('pur.ctr.acceptanceRecord')} required value={doc} onChange={setDoc} />
      </div>
      <div className="mb-2 grid gap-2 sm:grid-cols-3">
        {c.lines.map((l) => (
          <Input key={l.id} numeric inputMode="decimal" label={`${l.description} (${t('pur.ctr.remaining')} ${formatNumber(l.quantity - l.acceptedQuantity)} ${l.unit})`}
            value={qty[l.id] ?? ''} disabled={l.acceptedQuantity >= l.quantity} onChange={(e) => setQty({ ...qty, [l.id]: e.target.value })} />))}
      </div>
      <Button variant="primary" type="submit" loading={create.isPending} disabled={!doc}>{t('pur.ctr.saveAcceptance')}</Button>
    </form>
  );
}

function CertificateForm({ c }: { c: ContractorContract }) {
  const { t } = useTranslation();
  const create = useCreateCertificate();
  const settled = c.status === 'SETTLED';
  const [kind, setKind] = useState<CertificateKind>(settled ? 'RETENTION_RELEASE' : 'INTERIM');
  const [amount, setAmount] = useState('');
  const certified = new Set(c.certificates.filter((x) => x.status !== 'CANCELLED' && x.acceptanceId).map((x) => x.acceptanceId));
  const open = c.acceptances.filter((a) => a.status === 'APPROVED' && !certified.has(a.id));
  const [acc, setAcc] = useState('');
  const chosen = open.find((a) => String(a.id) === acc);
  const preview = chosen ? interimPreview(chosen.amount, c.retentionPct, c.advanceRecoveryPct, c.position.advanceOutstanding) : null;
  const kinds: CertificateKind[] = settled ? ['RETENTION_RELEASE'] : ['ADVANCE', 'INTERIM'];
  return (
    <form className="border-t border-line px-4 py-3" onSubmit={(e) => {
      e.preventDefault();
      create.mutate({ contractId: c.id, kind, acceptanceId: kind === 'INTERIM' ? Number(acc) : undefined,
        advanceAmount: kind === 'ADVANCE' ? Math.round(num(amount)) : undefined, retentionReleased: kind === 'RETENTION_RELEASE' ? Math.round(num(amount)) : undefined },
      { onSuccess: () => { setAmount(''); setAcc(''); } });
    }}>
      <h3 className="mb-2 text-sm font-semibold">{t('pur.ctr.newCertificate')}</h3>
      {create.isError && <div className="mb-3"><ErrorState error={create.error} /></div>}
      <div className="mb-2 grid gap-3 sm:grid-cols-3">
        <Select label={t('pur.ctr.kind')} value={kind} onChange={(e) => setKind(e.target.value as CertificateKind)}
          options={kinds.map((k) => ({ value: k, label: t(`pur.ctr.kinds.${k}`) }))} />
        {kind === 'INTERIM'
          ? <Select label={t('pur.ctr.acceptance')} value={acc} onChange={(e) => setAcc(e.target.value)} required placeholder={t('pur.ctr.pickAcceptance')}
            options={open.map((a) => ({ value: String(a.id), label: `${a.acceptanceNo} · ${formatVnd(a.amount)}` }))} />
          : <Input numeric inputMode="numeric" label={kind === 'ADVANCE' ? t('pur.ctr.advance') : t('pur.ctr.retentionReleased')} value={amount}
            onChange={(e) => setAmount(e.target.value)} required />}
      </div>
      {preview && <p className="mb-2 text-sm">{t('pur.ctr.preview', { retention: formatVnd(preview.retention), recovery: formatVnd(preview.recovery),
        net: formatVnd(preview.net) })}</p>}
      <Button variant="primary" type="submit" loading={create.isPending}>{t('pur.ctr.saveCertificate')}</Button>
    </form>
  );
}
