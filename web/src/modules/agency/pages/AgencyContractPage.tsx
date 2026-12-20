import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useParams } from 'react-router';
import { Button, Card, ErrorState, Loading, PageHeader } from '../../../design-system';
import { formatDate, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { AgyStatus, inputCls } from './shared';
import { contractActions, parseTerms, useAllocate, useContract, useContractAction, useRevoke } from '../api';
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
  const who = useUserLabel([q.data?.approvedBy]);
  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const c = q.data;
  const terms = parseTerms(c.commissionTermsJson);
  const live = ['DRAFT', 'PENDING_APPROVAL', 'ACTIVE', 'SUSPENDED'].includes(c.status);
  return (
    <>
      <PageHeader title={`${t('agy.contract.title')} ${c.contractNo}`} actions={
        <span className="flex gap-2">
          {contractActions(c.status, manage, approve).map((a) => (
            <Button key={a} variant={a === 'submit' ? 'primary' : undefined} loading={act.isPending} onClick={() => {
              const reason = a === 'submit' ? undefined : window.prompt(t('agy.reasonAsk')) ?? '';
              if (a !== 'submit' && !reason?.trim()) return;
              act.mutate({ id: c.id, action: a, rowVersion: c.rowVersion, reason });
            }}>{t(`agy.contract.act.${a}`)}</Button>
          ))}
        </span>
      }>
        <span className="flex items-center gap-2 text-sm"><AgyStatus status={c.status} t={t} /> {c.partnerCode} – {c.partnerName}
          · {formatDate(c.validFrom)} – {formatDate(c.validTo)}</span>
      </PageHeader>
      <AiContextActions entity={{ type: 'agy.AgencyContract', id, label: c.contractNo }} />
      {[act, allocate, revoke].map((m, n) => m.isError && <div key={n} className="mb-3"><ErrorState error={m.error} /></div>)}
      {c.status === 'PENDING_APPROVAL' && <p className="mb-3 text-sm text-ink-muted">{t('agy.contract.pendingHint')}</p>}
      <div className="grid gap-4 lg:grid-cols-2">
        <Card title={t('agy.terms.title')}>
          {terms && (
            <dl className="grid grid-cols-2 gap-x-3 gap-y-1 text-sm">
              <dt className="text-ink-muted">{t('agy.terms.basis')}</dt><dd>{t(`agy.terms.basisValue.${terms.basis}`, { defaultValue: terms.basis })}</dd>
              {terms.ratePct != null && <><dt className="text-ink-muted">{t('agy.terms.rate')}</dt><dd>{terms.ratePct}%</dd></>}
              {terms.fixedAmountPerUnit != null && <><dt className="text-ink-muted">{t('agy.terms.fixed')}</dt><dd>{formatVnd(terms.fixedAmountPerUnit)}</dd></>}
              <dt className="text-ink-muted">{t('agy.terms.condition')}</dt><dd>{terms.paymentCondition}</dd>
              {terms.contractClause && <><dt className="text-ink-muted">{t('agy.terms.clause')}</dt><dd>{terms.contractClause}</dd></>}
            </dl>
          )}
          <p className="mt-2 text-xs text-ink-muted">{t('agy.terms.hint')}</p>
        </Card>
        <Card title={t('agy.contract.info')}>
          <dl className="grid grid-cols-2 gap-x-3 gap-y-1 text-sm">
            <dt className="text-ink-muted">{t('agy.contract.maxHolds')}</dt><dd>{c.maxActiveHolds ?? '–'}</dd>
            <dt className="text-ink-muted">{t('agy.contract.file')}</dt><dd>{c.signedDocumentId ? `#${c.signedDocumentId}` : t('agy.contract.noFile')}</dd>
            {c.approvedBy && <><dt className="text-ink-muted">{t('agy.contract.approvedBy')}</dt><dd>{who(c.approvedBy)}</dd></>}
            {c.statusReason && <><dt className="text-ink-muted">{t('agy.reason')}</dt><dd>{c.statusReason}</dd></>}
          </dl>
        </Card>
      </div>
      <Card className="mt-4" title={t('agy.alloc.title')}>
        <table className="w-full text-sm">
          <thead><tr className="text-left text-ink-muted">
            <th>{t('agy.alloc.target')}</th><th>{t('agy.alloc.exclusive')}</th><th>{t('agy.contract.period')}</th><th>{t('agy.statusLabel')}</th><th />
          </tr></thead>
          <tbody>
            {c.allocations.map((a) => (
              <tr key={a.id} className="border-t border-line">
                <td>{a.propertyCode ?? (a.subdivisionCode ? `${t('agy.alloc.subdivision')} ${a.subdivisionCode}` : `#${a.propertyId ?? a.subdivisionId}`)}</td>
                <td>{a.isExclusive ? '✓' : ''}</td>
                <td>{formatDate(a.validFrom)}{a.validTo && ` – ${formatDate(a.validTo)}`}</td>
                <td><AgyStatus status={a.status} t={t} />{a.revokeReason && <span className="ml-1 text-xs text-ink-muted">{a.revokeReason}</span>}</td>
                <td>{allocateOk && a.status === 'ACTIVE' && (
                  <Button onClick={() => {
                    const reason = window.prompt(t('agy.reasonAsk')) ?? '';
                    if (reason.trim()) revoke.mutate({ allocationId: a.id, reason });
                  }}>{t('agy.alloc.revoke')}</Button>
                )}</td>
              </tr>
            ))}
          </tbody>
        </table>
        {allocateOk && live && (
          <form className="mt-3 flex flex-wrap items-end gap-2" onSubmit={(e) => {
            e.preventDefault();
            allocate.mutate({ id: c.id, isExclusive: exclusive, ...(kind === 'property' ? { propertyId: Number(target) } : { subdivisionId: Number(target) }) },
              { onSuccess: () => setTarget('') });
          }}>
            <select aria-label={t('agy.alloc.kind')} className={inputCls} value={kind} onChange={(e) => { setKind(e.target.value as 'property' | 'subdivision'); setTarget(''); }}>
              <option value="property">{t('agy.alloc.property')}</option>
              <option value="subdivision">{t('agy.alloc.subdivision')}</option>
            </select>
            {kind === 'property'
              ? <PropertyPicker className="w-64" label={t('pickers.label.unit')} projectId={c.projectId} required value={target ? Number(target) : null}
                  onChange={(v) => setTarget(v === null ? '' : String(v))} />
              : <SubdivisionPicker className="w-64" label={t('agy.alloc.subdivision')} projectId={c.projectId} required value={target ? Number(target) : null}
                  onChange={(v) => setTarget(v === null ? '' : String(v))} />}
            <label className="flex items-center gap-1 text-sm"><input type="checkbox" checked={exclusive} onChange={(e) => setExclusive(e.target.checked)} />
              {t('agy.alloc.exclusive')}</label>
            <Button type="submit" loading={allocate.isPending}>{t('agy.alloc.add')}</Button>
          </form>
        )}
      </Card>
    </>
  );
}
