import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useParams } from 'react-router';
import {
  Button, Card, Checkbox, DataTable, ErrorState, Loading, PageHeader, SegmentedControl, useConfirm, useToast, type DataColumn,
} from '../../../design-system';
import { formatDate, formatNumber, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { AgyStatus } from './shared';
import { contractActions, parseTerms, useAllocate, useContract, useContractAction, useRevoke, type Allocation } from '../api';
import { AiContextActions } from '../../../domain-ui/AiContextActions';
import { PropertyPicker, SubdivisionPicker } from '../../../platform/pickers';
import { useUserLabel } from '../../../domain-ui/UserPicker';

/** One distribution contract: commission terms as signed (not computed), allocations, lifecycle. Approval is in the approval inbox. */
export function AgencyContractPage() {
  const { t } = useTranslation();
  const id = Number(useParams().id);
  const q = useContract(id);
  const manage = useCan('agy.contract.manage');
  const approve = useCan('agy.contract.approve');
  const allocateOk = useCan('agy.allocation.manage');
  const act = useContractAction();
  const allocate = useAllocate();
  const revoke = useRevoke();
  const [kind, setKind] = useState<'property' | 'subdivision'>('property');
  const [target, setTarget] = useState('');
  const [exclusive, setExclusive] = useState(false);
  const { prompt } = useConfirm();
  const toast = useToast();
  const who = useUserLabel([q.data?.approvedBy]);
  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const c = q.data;
  const terms = parseTerms(c.commissionTermsJson);
  const live = ['DRAFT', 'PENDING_APPROVAL', 'ACTIVE', 'SUSPENDED'].includes(c.status);
  const allocColumns: DataColumn<Allocation>[] = [
    { key: 'target', header: t('agy.alloc.target'), cell: (a) => (
      <span className="num">{a.propertyCode ?? (a.subdivisionCode ? `${t('agy.alloc.subdivision')} ${a.subdivisionCode}` : `#${a.propertyId ?? a.subdivisionId}`)}</span>
    ) },
    { key: 'exclusive', header: t('agy.alloc.exclusive'), align: 'center',
      cell: (a) => (a.isExclusive ? <span aria-label={t('agy.alloc.exclusive')}>✓</span> : '') },
    { key: 'period', header: t('agy.contract.period'), numeric: true, cell: (a) => <>{formatDate(a.validFrom)}{a.validTo && ` – ${formatDate(a.validTo)}`}</> },
    { key: 'status', header: t('agy.statusLabel'), cell: (a) => (
      <span className="flex flex-wrap items-center gap-1.5"><AgyStatus status={a.status} t={t} />{a.revokeReason && <span className="text-caption text-ink-muted">{a.revokeReason}</span>}</span>
    ) },
    { key: 'actions', header: <span className="sr-only">{t('agy.alloc.revoke')}</span>, align: 'right', cell: (a) => allocateOk && a.status === 'ACTIVE' && (
      <Button size="sm" variant="ghost" onClick={async () => {
        const reason = (await prompt({ title: t('agy.alloc.revoke'), label: t('agy.reasonAsk'), confirmLabel: t('agy.alloc.revoke'), tone: 'danger' })) ?? '';
        if (reason.trim()) revoke.mutate({ allocationId: a.id, reason }, { onSuccess: () => toast.show({ tone: 'success', title: t('agy.alloc.revoked') }) });
      }}>{t('agy.alloc.revoke')}</Button>
    ) },
  ];
  return (
    <>
      <PageHeader title={`${t('agy.contract.title')} ${c.contractNo}`} actions={
        <span className="flex flex-wrap gap-2">
          {contractActions(c.status, manage, approve).map((a) => (
            <Button key={a} variant={a === 'submit' ? 'primary' : a === 'terminate' || a === 'cancel' ? 'danger' : undefined} loading={act.isPending} onClick={async () => {
              const reason = a === 'submit' ? undefined
                : (await prompt({ title: `${t(`agy.contract.act.${a}`)} · ${c.contractNo}`, label: t('agy.reasonAsk'), confirmLabel: t(`agy.contract.act.${a}`),
                  tone: a === 'terminate' || a === 'cancel' ? 'danger' : 'default' })) ?? '';
              if (a !== 'submit' && !reason?.trim()) return;
              act.mutate({ id: c.id, action: a, rowVersion: c.rowVersion, reason },
                { onSuccess: () => toast.show({ tone: 'success', title: t('agy.contract.actDone', { action: t(`agy.contract.act.${a}`) }) }) });
            }}>{t(`agy.contract.act.${a}`)}</Button>
          ))}
        </span>
      }>
        <span className="flex flex-wrap items-center gap-2 text-sm"><AgyStatus status={c.status} t={t} /> {c.partnerCode} – {c.partnerName}
          · <span className="num">{formatDate(c.validFrom)} – {formatDate(c.validTo)}</span></span>
      </PageHeader>
      <AiContextActions entity={{ type: 'agy.AgencyContract', id, label: c.contractNo }} />
      {[act, allocate, revoke].map((m, n) => m.isError && <div key={n} className="mb-3"><ErrorState error={m.error} /></div>)}
      {c.status === 'PENDING_APPROVAL' && <p className="mb-3 rounded-md bg-info-soft px-3 py-2 text-sm text-info-fg" role="status">{t('agy.contract.pendingHint')}</p>}
      <div className="grid gap-4 lg:grid-cols-2">
        <Card title={t('agy.terms.title')}>
          {terms && (
            <dl className="grid grid-cols-[minmax(0,10rem)_minmax(0,1fr)] gap-x-4 gap-y-2 text-sm">
              <dt className="text-ink-muted">{t('agy.terms.basis')}</dt><dd>{t(`agy.terms.basisValue.${terms.basis}`, { defaultValue: terms.basis })}</dd>
              {terms.ratePct != null && <><dt className="text-ink-muted">{t('agy.terms.rate')}</dt><dd className="num">{formatNumber(terms.ratePct)}%</dd></>}
              {terms.fixedAmountPerUnit != null && <><dt className="text-ink-muted">{t('agy.terms.fixed')}</dt><dd className="num">{formatVnd(terms.fixedAmountPerUnit)}</dd></>}
              <dt className="text-ink-muted">{t('agy.terms.condition')}</dt><dd>{terms.paymentCondition}</dd>
              {terms.contractClause && <><dt className="text-ink-muted">{t('agy.terms.clause')}</dt><dd>{terms.contractClause}</dd></>}
            </dl>
          )}
          <p className="mt-3 text-caption text-ink-muted">{t('agy.terms.hint')}</p>
        </Card>
        <Card title={t('agy.contract.info')}>
          <dl className="grid grid-cols-[minmax(0,10rem)_minmax(0,1fr)] gap-x-4 gap-y-2 text-sm">
            <dt className="text-ink-muted">{t('agy.contract.maxHolds')}</dt><dd className="num">{c.maxActiveHolds ?? '–'}</dd>
            <dt className="text-ink-muted">{t('agy.contract.file')}</dt><dd className="num">{c.signedDocumentId ? `#${c.signedDocumentId}` : t('agy.contract.noFile')}</dd>
            {c.approvedBy && <><dt className="text-ink-muted">{t('agy.contract.approvedBy')}</dt><dd>{who(c.approvedBy)}</dd></>}
            {c.statusReason && <><dt className="text-ink-muted">{t('agy.reason')}</dt><dd>{c.statusReason}</dd></>}
          </dl>
        </Card>
      </div>
      <Card className="mt-4" title={t('agy.alloc.title')} padding="none">
        <DataTable caption={t('agy.alloc.title')} columns={allocColumns} rows={c.allocations} rowKey={(a) => a.id} empty={t('agy.alloc.empty')} />
        {allocateOk && live && (
          <form className="flex flex-wrap items-end gap-3 border-t border-line p-4" onSubmit={(e) => {
            e.preventDefault();
            allocate.mutate({ id: c.id, isExclusive: exclusive, ...(kind === 'property' ? { propertyId: Number(target) } : { subdivisionId: Number(target) }) },
              { onSuccess: () => { setTarget(''); toast.show({ tone: 'success', title: t('agy.alloc.added') }); } });
          }}>
            <SegmentedControl label={t('agy.alloc.kind')} value={kind} onChange={(v) => { setKind(v); setTarget(''); }}
              options={[{ value: 'property', label: t('agy.alloc.property') }, { value: 'subdivision', label: t('agy.alloc.subdivision') }]} />
            {kind === 'property'
              ? <PropertyPicker className="w-full sm:w-64" label={t('pickers.label.unit')} projectId={c.projectId} required value={target ? Number(target) : null}
                  onChange={(v) => setTarget(v === null ? '' : String(v))} />
              : <SubdivisionPicker className="w-full sm:w-64" label={t('agy.alloc.subdivision')} projectId={c.projectId} required value={target ? Number(target) : null}
                  onChange={(v) => setTarget(v === null ? '' : String(v))} />}
            <Checkbox className="pb-2" label={t('agy.alloc.exclusive')} checked={exclusive} onChange={(e) => setExclusive(e.target.checked)} />
            <Button type="submit" loading={allocate.isPending}>{t('agy.alloc.add')}</Button>
          </form>
        )}
      </Card>
    </>
  );
}
