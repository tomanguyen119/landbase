import type { TFunction } from 'i18next';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, Dialog, EmptyState, ErrorState, Field, Loading, PageHeader, cx } from '../../../design-system';
import { GenerateDocumentButton } from '../../../domain-ui/GeneratedDocuments';
import { formatDate, formatNumber, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { useInstallments } from '../api';
import {
  CAP_BASES, GRACE_SOURCES, NOTICE_STATUSES, PENALTY_COMPONENTS, RATE_TYPES, START_RULES, actionNeedsReason, noticeActions, type PenaltyNotice,
  type PenaltyPolicy, annualPct, useCreatePenaltyPolicy, usePenaltyLimits, usePenaltyNoticeAction, usePenaltyNotices, usePenaltyPolicies, usePenaltyPolicyAction, usePenaltyPreview,
  usePenaltyProjects, useRunPenaltyNotices,
} from '../penaltyApi';
import { businessToday, inputCls } from './shared';
import { DateField } from '../../../design-system/DateInput';

type Tab = 'policies' | 'overdue' | 'notices';

/**
 * Phạt chậm thanh toán (ADR-082, BQ-18 chưa chốt): chính sách theo pháp nhân / dự án có phiên bản và hiệu lực, duyệt bốn mắt; "Tính thử" không lưu gì;
 * "Lập thông báo phạt" do người dùng bấm, người khác duyệt rồi phát hành. Không tự thu tiền, không đổi công nợ, không ghi sổ.
 */
export function LatePenaltiesPage() {
  const { t } = useTranslation();
  const [tab, setTab] = useState<Tab>('overdue');
  return (
    <>
      <PageHeader title={t('latePenalty.title')} />
      <p className="mb-3 rounded-md border border-line bg-warning-soft px-3 py-2 text-sm text-warning-fg">{t('latePenalty.openQuestion')}</p>
      <div role="tablist" className="mb-3 flex gap-2">
        {(['overdue', 'notices', 'policies'] as const).map((x) => (
          <Button key={x} role="tab" aria-selected={tab === x} variant={tab === x ? 'primary' : undefined} onClick={() => setTab(x)}>{t(`latePenalty.tab.${x}`)}</Button>
        ))}
      </div>
      {tab === 'policies' && <PoliciesTab />}
      {tab === 'overdue' && <OverdueTab />}
      {tab === 'notices' && <NoticesTab />}
    </>
  );
}

const rateText = (p: PenaltyPolicy, t: TFunction) =>
  (p.rateType === 'FIXED_PER_DAY' ? t('latePenalty.rate.fixed', { amount: formatVnd(p.fixedAmountPerDay) })
    : p.rateType === 'NONE' ? t('latePenalty.rate.none')
      : t(`latePenalty.rate.${p.rateType}`, { pct: formatNumber(p.ratePct) }))
  + (p.contractPenaltyPct != null ? ` · ${t('latePenalty.contractPenaltyShort', { pct: formatNumber(p.contractPenaltyPct) })}` : '');

function PoliciesTab() {
  const { t } = useTranslation();
  const manage = useCan('col.penalty.policy.manage');
  const approve = useCan('col.penalty.policy.approve');
  const q = usePenaltyPolicies({});
  const act = usePenaltyPolicyAction();
  const [open, setOpen] = useState(false);
  return (
    <Card title={t('latePenalty.policies')} actions={manage && <Button variant="primary" onClick={() => setOpen(true)}>{t('latePenalty.newPolicy')}</Button>}>
      <p className="mb-3 text-sm text-ink-muted">{t('latePenalty.policyHint')}</p>
      {act.isError && <div className="mb-3"><ErrorState error={act.error} /></div>}
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : q.data.length === 0 ? (
        <EmptyState>{t('latePenalty.noPolicy')}</EmptyState>
      ) : (
        <table className="w-full text-sm">
          <thead><tr className="text-left text-ink-muted">
            <th>{t('latePenalty.policyName')}</th><th>{t('latePenalty.rateLabel')}</th><th>{t('latePenalty.graceDays')}</th><th>{t('latePenalty.cap')}</th>
            <th>{t('latePenalty.effective')}</th><th>{t('col.statusLabel')}</th><th />
          </tr></thead>
          <tbody>{q.data.map((p) => (
            <tr key={p.id} className="border-t border-line align-top">
              <td>{p.policyName} <span className="text-xs text-ink-muted">v{p.versionNo}{p.projectId == null && ` · ${t('latePenalty.allProjects')}`}</span>
                {p.contractTemplateCode && <span className="block text-xs text-ink-muted">{p.contractTemplateCode}{p.clauseReference && ` · ${p.clauseReference}`}</span>}
              </td>
              <td>{rateText(p, t)}<span className="block text-xs text-ink-muted">{p.components.split(',').map((c) => t(`latePenalty.component.${c}`)).join(', ')}</span></td>
              <td>{t(`latePenalty.graceSource.${p.graceSource}`, { days: p.graceDays })}<span className="block text-xs text-ink-muted">{t(`latePenalty.startRule.${p.startRule}`)}</span></td>
              <td>{p.capBasis === 'NONE' ? t('latePenalty.capBasis.NONE') : `${formatNumber(p.capPct)}% · ${t(`latePenalty.capBasis.${p.capBasis}`)}`}</td>
              <td>{formatDate(p.effectiveFrom)}{p.effectiveTo ? ` – ${formatDate(p.effectiveTo)}` : ''}</td>
              <td>{t(`latePenalty.policyStatus.${p.status}`)}</td>
              <td className="text-right">
                {manage && p.status === 'DRAFT' && <Button loading={act.isPending} onClick={() => act.mutate({ id: p.id, action: 'submit' })}>{t('latePenalty.submit')}</Button>}
                {approve && p.status === 'APPROVED' && (
                  <Button loading={act.isPending} onClick={() => { if (window.confirm(t('latePenalty.retireConfirm'))) act.mutate({ id: p.id, action: 'retire' }); }}>
                    {t('latePenalty.retire')}
                  </Button>
                )}
              </td>
            </tr>
          ))}</tbody>
        </table>
      )}
      {open && <PolicyDialog onClose={() => setOpen(false)} />}
    </Card>
  );
}

function PolicyDialog({ onClose }: { onClose: () => void }) {
  const { t } = useTranslation();
  const projects = usePenaltyProjects();
  const m = useCreatePenaltyPolicy();
  const [v, setV] = useState({ projectId: '', policyName: '', rateType: 'PCT_PER_DAY', ratePct: '', fixedAmountPerDay: '', graceDays: '0', graceSource: 'POLICY',
    startRule: 'AFTER_GRACE', capBasis: 'NONE', capPct: '', components: ['PRINCIPAL'] as string[], contractTemplateCode: '', clauseReference: '',
    legalReference: '', effectiveFrom: businessToday(), effectiveTo: '', note: '', contractPenaltyPct: '' });
  const limits = usePenaltyLimits(v.projectId ? Number(v.projectId) : undefined);
  const f = (k: Exclude<keyof typeof v, 'components'>) => ({ value: v[k], onChange: (e: React.ChangeEvent<HTMLInputElement | HTMLSelectElement>) =>
    setV({ ...v, [k]: e.target.value }) });
  const sel = (k: 'rateType' | 'graceSource' | 'startRule' | 'capBasis', values: readonly string[], prefix: string) => (
    <label className="grid gap-1 text-sm">{t(`latePenalty.${k}`)}
      <select className={inputCls} {...f(k)}>{values.map((x) => <option key={x} value={x}>{t(`latePenalty.${prefix}.${x}`, { days: v.graceDays, pct: '…', amount: '…' })}</option>)}</select>
    </label>
  );
  const fixed = v.rateType === 'FIXED_PER_DAY';
  const none = v.rateType === 'NONE';
  const num = (s: string) => (s.trim() === '' ? undefined : Number(s));
  // ADR-095 (BQ-175): the agreed late interest may not exceed the legal cap (system-level, by effective date) – the server refuses it too
  const cap = limits.data?.lateInterestMax?.valuePct;
  const yearly = annualPct(v.rateType, num(v.ratePct));
  const overCap = cap != null && yearly != null && yearly > cap;
  const settings = limits.data?.settings;
  const componentBlocked = (c: string) => (c === 'DEPOSIT' && settings?.allowDepositComponent === false)
    || (c === 'MAINTENANCE_FEE' && settings?.allowMaintenanceFeeComponent === false);
  return (
    <Dialog open title={t('latePenalty.newPolicy')} onClose={onClose}>
      <form className="grid gap-2" onSubmit={(e) => {
        e.preventDefault();
        m.mutate({
          projectId: v.projectId ? Number(v.projectId) : undefined, policyName: v.policyName.trim(), rateType: v.rateType,
          ratePct: fixed || none ? undefined : num(v.ratePct), contractPenaltyPct: num(v.contractPenaltyPct), fixedAmountPerDay: fixed ? num(v.fixedAmountPerDay) : undefined, graceDays: Number(v.graceDays) || 0,
          graceSource: v.graceSource, startRule: v.startRule, capBasis: v.capBasis, capPct: v.capBasis === 'NONE' ? undefined : num(v.capPct),
          components: v.components, contractTemplateCode: v.contractTemplateCode.trim() || undefined, clauseReference: v.clauseReference.trim() || undefined,
          legalReference: v.legalReference.trim() || undefined, effectiveFrom: v.effectiveFrom, effectiveTo: v.effectiveTo || undefined,
          note: v.note.trim() || undefined,
        }, { onSuccess: onClose });
      }}>
        <p className="text-xs text-ink-muted">{t('latePenalty.noDefault')}</p>
        {limits.data?.lateInterestMax && (
          <p className="text-xs text-ink-muted">{t('latePenalty.legalCapHint', { pct: formatNumber(limits.data.lateInterestMax.valuePct),
            ref: limits.data.lateInterestMax.legalReference })} {settings && t('latePenalty.settingsHint', {
            basis: t(`latePenalty.basis.${settings.basis}`), rounding: t(`latePenalty.rounding.${settings.rounding}`) })}</p>
        )}
        <label className="grid gap-1 text-sm">{t('latePenalty.project')}
          <select className={inputCls} {...f('projectId')}>
            <option value="">{t('latePenalty.allProjects')}</option>
            {projects.data?.items.map((p) => <option key={p.id} value={p.id}>{p.projectCode} · {p.projectName}</option>)}
          </select>
        </label>
        <Field label={t('latePenalty.policyName')} required maxLength={200} {...f('policyName')} />
        <div className="grid grid-cols-2 gap-2">
          {sel('rateType', RATE_TYPES, 'rateType')}
          {fixed ? <Field label={t('latePenalty.fixedAmountPerDay')} type="number" min={1} step={1} required {...f('fixedAmountPerDay')} />
            : none ? <span />
              : <Field label={t('latePenalty.ratePct')} type="number" min={0.0001} max={100} step={0.0001} required {...f('ratePct')}
                  title={yearly != null ? t('latePenalty.annualized', { pct: formatNumber(yearly) }) : undefined}
                  error={overCap ? t('latePenalty.overLegalCap', { pct: formatNumber(cap) }) : undefined} />}
          <Field label={t('latePenalty.contractPenaltyPct')} type="number" min={0.0001} max={100} step={0.0001} required={none}
            title={t('latePenalty.contractPenaltyHint', { pct: limits.data?.commercialPenaltyMax ? formatNumber(limits.data.commercialPenaltyMax.valuePct) : '…' })} {...f('contractPenaltyPct')} />
          <Field label={t('latePenalty.graceDays')} type="number" min={0} max={365} {...f('graceDays')} />
          {sel('graceSource', GRACE_SOURCES, 'graceSource')}
          {sel('startRule', START_RULES, 'startRule')}
          {sel('capBasis', CAP_BASES, 'capBasis')}
          {v.capBasis !== 'NONE' && <Field label={t('latePenalty.capPct')} type="number" min={0.01} max={100} step={0.01} required {...f('capPct')} />}
        </div>
        <fieldset className="grid gap-1 text-sm"><legend>{t('latePenalty.components')}</legend>
          <div className="flex flex-wrap gap-3">
            {PENALTY_COMPONENTS.map((c) => (
              <label key={c} className="flex items-center gap-1">
                <input type="checkbox" checked={v.components.includes(c)} disabled={componentBlocked(c) && !v.components.includes(c)}
                  onChange={(e) => setV({ ...v, components: e.target.checked ? [...v.components, c] : v.components.filter((x) => x !== c) })} />
                {t(`latePenalty.component.${c}`)}
              </label>
            ))}
          </div>
          {settings && (!settings.allowDepositComponent || !settings.allowMaintenanceFeeComponent) && (
            <span className="text-xs text-ink-muted">{t('latePenalty.componentBlockedHint')}</span>
          )}
        </fieldset>
        <div className="grid grid-cols-2 gap-2">
          <Field label={t('latePenalty.contractTemplateCode')} maxLength={50} {...f('contractTemplateCode')} />
          <Field label={t('latePenalty.clauseReference')} maxLength={200} {...f('clauseReference')} />
          <DateField label={t('latePenalty.effectiveFrom')} required {...f('effectiveFrom')} />
          <DateField label={t('latePenalty.effectiveTo')} {...f('effectiveTo')} />
        </div>
        <Field label={t('latePenalty.legalReference')} maxLength={500} {...f('legalReference')} />
        <Field label={t('latePenalty.note')} maxLength={1000} {...f('note')} />
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={v.components.length === 0 || overCap}>{t('latePenalty.saveDraft')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

function OverdueTab() {
  const { t } = useTranslation();
  const [page, setPage] = useState(1);
  const q = useInstallments({ overdueOnly: true, page, pageSize: 50 });
  const [tx, setTx] = useState<{ id: number; no: string | null } | null>(null);
  return (
    <Card title={t('latePenalty.overdue')}>
      <p className="mb-3 text-sm text-ink-muted">{t('latePenalty.overdueHint')}</p>
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : q.data.items.length === 0 ? (
        <EmptyState>{t('latePenalty.noOverdue')}</EmptyState>
      ) : (
        <>
          <table className="w-full text-sm">
            <thead><tr className="text-left text-ink-muted">
              <th>{t('latePenalty.transaction')}</th><th>{t('latePenalty.installment')}</th><th>{t('latePenalty.dueDate')}</th>
              <th className="text-right">{t('latePenalty.daysPastDue')}</th><th className="text-right">{t('latePenalty.outstanding')}</th><th />
            </tr></thead>
            <tbody>{q.data.items.map((i) => (
              <tr key={i.id} className="border-t border-line">
                <td className="font-mono">{i.transactionNo ?? `#${i.transactionId}`}</td>
                <td>{i.seqNo}. {i.installmentName}</td><td>{formatDate(i.dueDate)}</td>
                <td className="text-right tabular-nums">{i.daysPastDue}</td><td className="text-right tabular-nums">{formatVnd(i.outstanding)}</td>
                <td className="text-right"><Button onClick={() => setTx({ id: i.transactionId, no: i.transactionNo })}>{t('latePenalty.preview')}</Button></td>
              </tr>
            ))}</tbody>
          </table>
          <div className="mt-3 flex items-center justify-end gap-2 text-sm">
            <Button disabled={page <= 1} onClick={() => setPage(page - 1)}>‹</Button>
            <span>{page}</span>
            <Button disabled={page * q.data.pageSize >= q.data.total} onClick={() => setPage(page + 1)}>›</Button>
          </div>
        </>
      )}
      {tx && <PreviewDialog transactionId={tx.id} transactionNo={tx.no} onClose={() => setTx(null)} />}
    </Card>
  );
}

function PreviewDialog({ transactionId, transactionNo, onClose }: { transactionId: number; transactionNo: string | null; onClose: () => void }) {
  const { t } = useTranslation();
  const canRun = useCan('col.penalty.notice.manage');
  const [asOf, setAsOf] = useState(businessToday());
  const [policyId, setPolicyId] = useState('');
  const trialPolicies = usePenaltyPolicies({}).data?.filter((p) => p.status === 'DRAFT' || p.status === 'PENDING_APPROVAL') ?? [];
  const q = usePenaltyPreview({ transactionId, asOf, policyId: policyId ? Number(policyId) : undefined });
  const run = useRunPenaltyNotices();
  return (
    <Dialog open title={t('latePenalty.previewTitle', { no: transactionNo ?? `#${transactionId}` })} onClose={onClose}>
      <div className="mb-3 flex flex-wrap items-end gap-2 text-sm">
        <DateField label={t('latePenalty.asOf')} max={businessToday()} value={asOf} onChange={(e) => setAsOf(e.target.value)} />
        <label className="grid gap-1">{t('latePenalty.trialPolicy')}
          <select className={inputCls} value={policyId} onChange={(e) => setPolicyId(e.target.value)}>
            <option value="">{t('latePenalty.approvedPolicies')}</option>
            {trialPolicies.map((p) => <option key={p.id} value={p.id}>{p.policyName} v{p.versionNo} ({t(`latePenalty.policyStatus.${p.status}`)})</option>)}
          </select>
        </label>
      </div>
      {policyId && <p className="mb-2 text-xs text-warning-fg">{t('latePenalty.trialOnly')}</p>}
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} /> : (
        <>
          <table className="w-full text-sm">
            <thead><tr className="text-left text-ink-muted">
              <th>{t('latePenalty.installment')}</th><th>{t('latePenalty.outcomeLabel')}</th><th className="text-right">{t('latePenalty.days')}</th>
              <th className="text-right">{t('latePenalty.cumulative')}</th><th className="text-right">{t('latePenalty.assessed')}</th>
              <th className="text-right">{t('latePenalty.newAmount')}</th>
            </tr></thead>
            <tbody>{q.data.lines.map((l) => (
              <tr key={l.installmentId} className="border-t border-line align-top">
                <td>{l.seqNo}. {l.installmentName}<span className="block text-xs text-ink-muted">{formatDate(l.dueDate)} · {formatVnd(l.principal)}</span></td>
                <td>{t(`latePenalty.outcome.${l.outcome}`, { defaultValue: l.outcome })}
                  {l.policyName && <span className="block text-xs text-ink-muted">{l.policyName} v{l.policyVersion}{l.capApplied && ` · ${t('latePenalty.capApplied')}`}</span>}
                  {l.segments.map((s) => (
                    <span key={s.from} className="block text-xs text-ink-muted">
                      {t('latePenalty.segment', { from: formatDate(s.from), to: formatDate(s.to), days: s.days, balance: formatVnd(s.balance), amount: formatVnd(s.amount) })}
                    </span>
                  ))}
                </td>
                <td className="text-right tabular-nums">{l.accrualDays}</td>
                <td className="text-right tabular-nums">{formatVnd(l.cumulative)}</td>
                <td className="text-right tabular-nums">{formatVnd(l.previouslyAssessed)}</td>
                <td className="text-right font-medium tabular-nums">{formatVnd(l.newAmount)}</td>
              </tr>
            ))}</tbody>
            <tfoot><tr className="border-t border-line font-medium">
              <td colSpan={3}>{t('latePenalty.total')}</td><td className="text-right tabular-nums">{formatVnd(q.data.totalCumulative)}</td><td />
              <td className="text-right tabular-nums">{formatVnd(q.data.totalNew)}</td>
            </tr></tfoot>
          </table>
          <p className="mt-2 text-xs text-ink-muted">{t('latePenalty.previewNote')}</p>
        </>
      )}
      {run.isError && <div className="mt-2"><ErrorState error={run.error} /></div>}
      {run.data && (
        <p className="mt-2 text-sm">
          {run.data.created.length > 0 ? t('latePenalty.created', { no: run.data.created.map((n) => n.noticeNo).join(', ') })
            : run.data.skipped.map((s) => t(`latePenalty.skip.${s.reason}`, { defaultValue: s.reason })).join('; ')}
        </p>
      )}
      <div className="mt-3 flex justify-end gap-2">
        <Button onClick={onClose}>{t('app.close')}</Button>
        {canRun && !policyId && (
          <Button variant="primary" loading={run.isPending} disabled={!q.data || q.data.totalNew <= 0}
            onClick={() => run.mutate({ transactionId, periodTo: asOf })}>{t('latePenalty.run')}</Button>
        )}
      </div>
    </Dialog>
  );
}

function NoticesTab() {
  const { t } = useTranslation();
  const [status, setStatus] = useState('');
  const q = usePenaltyNotices({ status: status || undefined });
  const can = { manage: useCan('col.penalty.notice.manage'), approve: useCan('col.penalty.notice.approve'), waive: useCan('col.penalty.waive.approve') };
  const act = usePenaltyNoticeAction();
  const [openId, setOpenId] = useState<number | null>(null);
  return (
    <Card title={t('latePenalty.notices')}>
      <p className="mb-3 text-sm text-ink-muted">{t('latePenalty.noticeHint')}</p>
      <select aria-label={t('col.statusLabel')} className={cx(inputCls, 'mb-3')} value={status} onChange={(e) => setStatus(e.target.value)}>
        <option value="">{t('col.all')}</option>
        {NOTICE_STATUSES.map((s) => <option key={s} value={s}>{t(`latePenalty.status.${s}`)}</option>)}
      </select>
      {act.isError && <div className="mb-3"><ErrorState error={act.error} /></div>}
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : q.data.length === 0 ? (
        <EmptyState>{t('latePenalty.noNotices')}</EmptyState>
      ) : (
        <table className="w-full text-sm">
          <thead><tr className="text-left text-ink-muted">
            <th>{t('latePenalty.noticeNo')}</th><th>{t('latePenalty.transaction')}</th><th>{t('latePenalty.periodTo')}</th>
            <th className="text-right">{t('latePenalty.amount')}</th><th>{t('col.statusLabel')}</th><th />
          </tr></thead>
          <tbody>{q.data.map((n) => (
            <NoticeRow key={n.id} n={n} open={openId === n.id} onToggle={() => setOpenId(openId === n.id ? null : n.id)}
              actions={noticeActions(n.status, can)} busy={act.isPending} onAct={(action) => {
                let reason: string | undefined;
                let amount: number | undefined;
                if (action === 'waive-request') {
                  // ADR-095: partial waiver – the amount (default: everything not yet waived), approved by a second person
                  const left = n.outstandingAmount ?? n.totalAmount - (n.waivedAmount ?? 0);
                  const typed = window.prompt(t('latePenalty.waiveAmountAsk', { amount: formatVnd(left) }), String(left));
                  if (typed == null) return;
                  amount = Number(typed.replace(/[^\d]/g, ''));
                  if (!amount || amount <= 0 || amount > left) return;
                }
                if (actionNeedsReason(action)) {
                  reason = window.prompt(t('latePenalty.reasonAsk')) ?? '';
                  if (!reason.trim()) return;
                }
                act.mutate({ id: n.id, action, reason, amount });
              }} />
          ))}</tbody>
        </table>
      )}
    </Card>
  );
}

function NoticeRow({ n, open, onToggle, actions, busy, onAct }: {
  n: PenaltyNotice; open: boolean; onToggle: () => void; actions: ReturnType<typeof noticeActions>; busy: boolean; onAct: (a: ReturnType<typeof noticeActions>[number]) => void;
}) {
  const { t } = useTranslation();
  return (
    <>
      <tr className="border-t border-line">
        <td><button type="button" className="font-mono text-primary hover:underline" onClick={onToggle}>{n.noticeNo}</button></td>
        <td className="font-mono">{n.transactionNo ?? `#${n.transactionId}`}</td><td>{formatDate(n.periodTo)}</td>
        <td className="text-right tabular-nums">
          {formatVnd(n.totalAmount)}
          {(n.waivedAmount ?? 0) > 0 && <div className="text-xs text-ink-muted">{t('latePenalty.waivedPart', { amount: formatVnd(n.waivedAmount) })}</div>}
        </td>
        <td>{t(`latePenalty.status.${n.status}`)}
          {n.status === 'WAIVE_PENDING' && n.waiveRequestAmount != null
            && <div className="text-xs text-ink-muted">{t('latePenalty.waiveRequested', { amount: formatVnd(n.waiveRequestAmount) })}</div>}
        </td>
        <td className="whitespace-nowrap text-right">
          <span className="flex justify-end gap-1">
            {actions.map((a) => <Button key={a} loading={busy} variant={a === 'approve' || a === 'waive-approve' ? 'primary' : undefined} onClick={() => onAct(a)}>{t(`latePenalty.act.${a}`)}</Button>)}
            {n.status !== 'CANCELLED' && <GenerateDocumentButton documentType="LATE_PENALTY_NOTICE" recordId={n.id} />}
          </span>
        </td>
      </tr>
      {open && (
        <tr className="bg-surface-2">
          <td colSpan={6} className="px-2 py-2 text-xs">
            {n.lines.map((l) => (
              <div key={l.id}>
                {l.seqNo}. {l.installmentName}: {formatDate(l.periodFrom)} – {formatDate(l.periodTo)} · {t('latePenalty.daysN', { days: l.accrualDays })} ·
                {' '}{t('latePenalty.cumulative')} {formatVnd(l.cumulativeAmount)} − {t('latePenalty.assessed')} {formatVnd(l.previouslyAssessed)} = {formatVnd(l.amount)}
                {l.capApplied && ` · ${t('latePenalty.capApplied')}`}
              </div>
            ))}
            {n.waiveReason && <div className="mt-1">{t('latePenalty.waiveReason')}: {n.waiveReason}</div>}
            {n.cancelReason && <div className="mt-1">{t('latePenalty.cancelReason')}: {n.cancelReason}</div>}
          </td>
        </tr>
      )}
    </>
  );
}
