import type { TFunction } from 'i18next';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  Badge, Button, Card, Checkbox, DataTable, DatePicker, Dialog, Drawer, ErrorState, Input, Loading, PageHeader, Pagination, Select, Tabs, useConfirm,
  type DataColumn, type SelectOption,
} from '../../../design-system';
import { GenerateDocumentButton } from '../../../domain-ui/GeneratedDocuments';
import { formatDate, formatNumber, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { type InstallmentAging, useInstallments } from '../api';
import {
  CAP_BASES, GRACE_SOURCES, NOTICE_STATUSES, PENALTY_COMPONENTS, RATE_TYPES, START_RULES, actionNeedsReason, noticeActions, type PenaltyNotice,
  type PenaltyPolicy, annualPct, useCreatePenaltyPolicy, usePenaltyLimits, usePenaltyNoticeAction, usePenaltyNotices, usePenaltyPolicies, usePenaltyPolicyAction, usePenaltyPreview,
  usePenaltyProjects, useRunPenaltyNotices, type NoticeAction,
} from '../penaltyApi';
import { businessToday } from './shared';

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
      <p className="mb-4 rounded-md border border-warning/25 bg-warning-soft px-3 py-2 text-sm text-warning-fg">{t('latePenalty.openQuestion')}</p>
      <Tabs label={t('latePenalty.title')} value={tab} onChange={setTab}
        items={(['overdue', 'notices', 'policies'] as const).map((x) => ({ id: x, label: t(`latePenalty.tab.${x}`) }))}>
        {tab === 'policies' && <PoliciesTab />}
        {tab === 'overdue' && <OverdueTab />}
        {tab === 'notices' && <NoticesTab />}
      </Tabs>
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
  const { confirm } = useConfirm();
  const manage = useCan('col.penalty.policy.manage');
  const approve = useCan('col.penalty.policy.approve');
  const q = usePenaltyPolicies({});
  const act = usePenaltyPolicyAction();
  const [open, setOpen] = useState(false);
  const columns: DataColumn<PenaltyPolicy>[] = [
    { key: 'name', header: t('latePenalty.policyName'), cell: (p) => (
      <>
        {p.policyName} <span className="text-caption text-ink-muted">v{p.versionNo}{p.projectId == null && ` · ${t('latePenalty.allProjects')}`}</span>
        {p.contractTemplateCode && <span className="block text-caption text-ink-muted">{p.contractTemplateCode}{p.clauseReference && ` · ${p.clauseReference}`}</span>}
      </>
    ) },
    { key: 'rate', header: t('latePenalty.rateLabel'), cell: (p) => (
      <>{rateText(p, t)}<span className="block text-caption text-ink-muted">{p.components.split(',').map((c) => t(`latePenalty.component.${c}`)).join(', ')}</span></>
    ) },
    { key: 'grace', header: t('latePenalty.graceDays'), cell: (p) => (
      <>{t(`latePenalty.graceSource.${p.graceSource}`, { days: p.graceDays })}<span className="block text-caption text-ink-muted">{t(`latePenalty.startRule.${p.startRule}`)}</span></>
    ) },
    { key: 'cap', header: t('latePenalty.cap'), cell: (p) => (p.capBasis === 'NONE' ? t('latePenalty.capBasis.NONE') : `${formatNumber(p.capPct)}% · ${t(`latePenalty.capBasis.${p.capBasis}`)}`) },
    { key: 'effective', header: t('latePenalty.effective'), numeric: true, cell: (p) => `${formatDate(p.effectiveFrom)}${p.effectiveTo ? ` – ${formatDate(p.effectiveTo)}` : ''}` },
    { key: 'status', header: t('col.statusLabel'), cell: (p) => <Badge tone={policyTone[p.status] ?? 'neutral'} dot>{t(`latePenalty.policyStatus.${p.status}`)}</Badge> },
    { key: 'actions', header: <span className="sr-only">{t('col.actions')}</span>, align: 'right', cell: (p) => (
      <span className="flex flex-wrap justify-end gap-2">
        {manage && p.status === 'DRAFT' && <Button size="sm" loading={act.isPending} onClick={() => act.mutate({ id: p.id, action: 'submit' })}>{t('latePenalty.submit')}</Button>}
        {approve && p.status === 'APPROVED' && (
          <Button size="sm" loading={act.isPending} onClick={async () => {
            if (await confirm({ title: t('latePenalty.retireConfirm'), confirmLabel: t('latePenalty.retire'), tone: 'danger' })) act.mutate({ id: p.id, action: 'retire' });
          }}>
            {t('latePenalty.retire')}
          </Button>
        )}
      </span>
    ) },
  ];
  return (
    <Card padding="none" title={t('latePenalty.policies')} description={t('latePenalty.policyHint')}
      actions={manage && <Button size="sm" variant="primary" onClick={() => setOpen(true)}>{t('latePenalty.newPolicy')}</Button>}>
      {act.isError && <div className="p-3"><ErrorState error={act.error} /></div>}
      <DataTable caption={t('latePenalty.policies')} columns={columns} rows={q.data ?? []} rowKey={(p) => p.id} loading={q.isPending}
        error={q.isError ? q.error : undefined} onRetry={() => void q.refetch()} empty={t('latePenalty.noPolicy')} className="[&_td]:align-top" />
      {open && <PolicyDialog onClose={() => setOpen(false)} />}
    </Card>
  );
}

const policyTone: Record<string, 'neutral' | 'warning' | 'success' | 'danger'> = {
  DRAFT: 'neutral', PENDING_APPROVAL: 'warning', APPROVED: 'success', REJECTED: 'danger', RETIRED: 'neutral',
};
const noticeTone: Record<string, 'neutral' | 'warning' | 'success' | 'info'> = {
  DRAFT: 'neutral', APPROVED: 'info', ISSUED: 'success', WAIVE_PENDING: 'warning', WAIVED: 'neutral', CANCELLED: 'neutral',
};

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
    <Select label={t(`latePenalty.${k}`)} {...f(k)}
      options={values.map((x): SelectOption => ({ value: x, label: t(`latePenalty.${prefix}.${x}`, { days: v.graceDays, pct: '…', amount: '…' }) }))} />
  );
  const date = (k: 'effectiveFrom' | 'effectiveTo') => ({ value: v[k], onChange: (iso: string) => setV({ ...v, [k]: iso }) });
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
    <Dialog open size="lg" title={t('latePenalty.newPolicy')} onClose={onClose}>
      <form className="grid gap-3" onSubmit={(e) => {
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
        <p className="text-caption text-ink-muted">{t('latePenalty.noDefault')}</p>
        {limits.data?.lateInterestMax && (
          <p className="text-caption text-ink-muted">{t('latePenalty.legalCapHint', { pct: formatNumber(limits.data.lateInterestMax.valuePct),
            ref: limits.data.lateInterestMax.legalReference })} {settings && t('latePenalty.settingsHint', {
            basis: t(`latePenalty.basis.${settings.basis}`), rounding: t(`latePenalty.rounding.${settings.rounding}`) })}</p>
        )}
        <Select label={t('latePenalty.project')} {...f('projectId')} placeholder={t('latePenalty.allProjects')}
          options={(projects.data?.items ?? []).map((p) => ({ value: String(p.id), label: `${p.projectCode} · ${p.projectName}` }))} />
        <Input label={t('latePenalty.policyName')} required maxLength={200} {...f('policyName')} />
        <div className="grid gap-3 sm:grid-cols-2">
          {sel('rateType', RATE_TYPES, 'rateType')}
          {fixed ? <Input label={t('latePenalty.fixedAmountPerDay')} type="number" numeric suffix="₫" min={1} step={1} required {...f('fixedAmountPerDay')} />
            : none ? <span />
              : <Input label={t('latePenalty.ratePct')} type="number" numeric suffix="%" min={0.0001} max={100} step={0.0001} required {...f('ratePct')}
                  title={yearly != null ? t('latePenalty.annualized', { pct: formatNumber(yearly) }) : undefined}
                  hint={yearly != null ? t('latePenalty.annualized', { pct: formatNumber(yearly) }) : undefined}
                  error={overCap ? t('latePenalty.overLegalCap', { pct: formatNumber(cap) }) : undefined} />}
          <Input label={t('latePenalty.contractPenaltyPct')} type="number" numeric suffix="%" min={0.0001} max={100} step={0.0001} required={none}
            title={t('latePenalty.contractPenaltyHint', { pct: limits.data?.commercialPenaltyMax ? formatNumber(limits.data.commercialPenaltyMax.valuePct) : '…' })} {...f('contractPenaltyPct')} />
          <Input label={t('latePenalty.graceDays')} type="number" numeric min={0} max={365} {...f('graceDays')} />
          {sel('graceSource', GRACE_SOURCES, 'graceSource')}
          {sel('startRule', START_RULES, 'startRule')}
          {sel('capBasis', CAP_BASES, 'capBasis')}
          {v.capBasis !== 'NONE' && <Input label={t('latePenalty.capPct')} type="number" numeric suffix="%" min={0.01} max={100} step={0.01} required {...f('capPct')} />}
        </div>
        <fieldset className="grid gap-1 text-sm"><legend className="mb-1 font-medium text-ink">{t('latePenalty.components')}</legend>
          <div className="flex flex-wrap gap-x-4 gap-y-2">
            {PENALTY_COMPONENTS.map((c) => (
              <Checkbox key={c} label={t(`latePenalty.component.${c}`)} checked={v.components.includes(c)} disabled={componentBlocked(c) && !v.components.includes(c)}
                onChange={(e) => setV({ ...v, components: e.target.checked ? [...v.components, c] : v.components.filter((x) => x !== c) })} />
            ))}
          </div>
          {settings && (!settings.allowDepositComponent || !settings.allowMaintenanceFeeComponent) && (
            <span className="text-caption text-ink-muted">{t('latePenalty.componentBlockedHint')}</span>
          )}
        </fieldset>
        <div className="grid gap-3 sm:grid-cols-2">
          <Input label={t('latePenalty.contractTemplateCode')} maxLength={50} {...f('contractTemplateCode')} />
          <Input label={t('latePenalty.clauseReference')} maxLength={200} {...f('clauseReference')} />
          <DatePicker label={t('latePenalty.effectiveFrom')} required {...date('effectiveFrom')} />
          <DatePicker label={t('latePenalty.effectiveTo')} {...date('effectiveTo')} />
        </div>
        <Input label={t('latePenalty.legalReference')} maxLength={500} {...f('legalReference')} />
        <Input label={t('latePenalty.note')} maxLength={1000} {...f('note')} />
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
  const columns: DataColumn<InstallmentAging>[] = [
    { key: 'transaction', header: t('latePenalty.transaction'), cell: (i) => <span className="num">{i.transactionNo ?? `#${i.transactionId}`}</span> },
    { key: 'installment', header: t('latePenalty.installment'), cell: (i) => `${i.seqNo}. ${i.installmentName}` },
    { key: 'dueDate', header: t('latePenalty.dueDate'), numeric: true, cell: (i) => formatDate(i.dueDate) },
    { key: 'days', header: t('latePenalty.daysPastDue'), numeric: true, cell: (i) => i.daysPastDue },
    { key: 'outstanding', header: t('latePenalty.outstanding'), numeric: true, cell: (i) => formatVnd(i.outstanding) },
    { key: 'actions', header: <span className="sr-only">{t('col.actions')}</span>, align: 'right', cell: (i) => (
      <Button size="sm" onClick={() => setTx({ id: i.transactionId, no: i.transactionNo })}>{t('latePenalty.preview')}</Button>
    ) },
  ];
  return (
    <Card padding="none" title={t('latePenalty.overdue')} description={t('latePenalty.overdueHint')}>
      <DataTable caption={t('latePenalty.overdue')} columns={columns} rows={q.data?.items ?? []} rowKey={(i) => i.id} loading={q.isPending}
        error={q.isError ? q.error : undefined} onRetry={() => void q.refetch()} empty={t('latePenalty.noOverdue')}
        onRowClick={(i) => setTx({ id: i.transactionId, no: i.transactionNo })} rowLabel={(i) => `${i.transactionNo ?? `#${i.transactionId}`} – ${i.seqNo}. ${i.installmentName}`} />
      {q.data && q.data.total > 0 && (
        <Pagination className="border-t border-line px-3 py-2" page={page} pageSize={q.data.pageSize} total={q.data.total} onPageChange={setPage} />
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
    <Dialog open size="wide" title={t('latePenalty.previewTitle', { no: transactionNo ?? `#${transactionId}` })} onClose={onClose}>
      <div className="mb-3 grid gap-3 sm:grid-cols-2">
        <DatePicker label={t('latePenalty.asOf')} max={businessToday()} value={asOf} onChange={setAsOf} />
        <Select label={t('latePenalty.trialPolicy')} value={policyId} onChange={(e) => setPolicyId(e.target.value)} placeholder={t('latePenalty.approvedPolicies')}
          options={trialPolicies.map((p) => ({ value: String(p.id), label: `${p.policyName} v${p.versionNo} (${t(`latePenalty.policyStatus.${p.status}`)})` }))} />
      </div>
      {policyId && <p className="mb-2 rounded-md bg-warning-soft px-3 py-1.5 text-caption text-warning-fg">{t('latePenalty.trialOnly')}</p>}
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} /> : (
        <>
          <div className="overflow-x-auto rounded-md border border-line scrollbar-thin">
          <table className="w-full text-sm [&_td]:px-3 [&_td]:py-1.5 [&_th]:px-3 [&_th]:py-2">
            <caption className="sr-only">{t('latePenalty.previewTitle', { no: transactionNo ?? `#${transactionId}` })}</caption>
            <thead className="bg-surface-2"><tr className="text-left text-caption text-ink-muted">
              <th scope="col" className="font-medium">{t('latePenalty.installment')}</th><th scope="col" className="font-medium">{t('latePenalty.outcomeLabel')}</th>
              <th scope="col" className="text-right font-medium">{t('latePenalty.days')}</th>
              <th scope="col" className="text-right font-medium">{t('latePenalty.cumulative')}</th><th scope="col" className="text-right font-medium">{t('latePenalty.assessed')}</th>
              <th scope="col" className="text-right font-medium">{t('latePenalty.newAmount')}</th>
            </tr></thead>
            <tbody>{q.data.lines.map((l) => (
              <tr key={l.installmentId} className="border-t border-line align-top">
                <td>{l.seqNo}. {l.installmentName}<span className="num block text-caption text-ink-muted">{formatDate(l.dueDate)} · {formatVnd(l.principal)}</span></td>
                <td>{t(`latePenalty.outcome.${l.outcome}`, { defaultValue: l.outcome })}
                  {l.policyName && <span className="block text-caption text-ink-muted">{l.policyName} v{l.policyVersion}{l.capApplied && ` · ${t('latePenalty.capApplied')}`}</span>}
                  {l.segments.map((s) => (
                    <span key={s.from} className="num block text-caption text-ink-muted">
                      {t('latePenalty.segment', { from: formatDate(s.from), to: formatDate(s.to), days: s.days, balance: formatVnd(s.balance), amount: formatVnd(s.amount) })}
                    </span>
                  ))}
                </td>
                <td className="num whitespace-nowrap text-right">{l.accrualDays}</td>
                <td className="num whitespace-nowrap text-right">{formatVnd(l.cumulative)}</td>
                <td className="num whitespace-nowrap text-right">{formatVnd(l.previouslyAssessed)}</td>
                <td className="num whitespace-nowrap text-right font-medium text-ink">{formatVnd(l.newAmount)}</td>
              </tr>
            ))}</tbody>
            <tfoot><tr className="border-t border-line bg-surface-2 font-semibold text-ink">
              <th scope="row" colSpan={3} className="text-left">{t('latePenalty.total')}</th><td className="num whitespace-nowrap text-right">{formatVnd(q.data.totalCumulative)}</td><td />
              <td className="num whitespace-nowrap text-right">{formatVnd(q.data.totalNew)}</td>
            </tr></tfoot>
          </table>
          </div>
          <p className="mt-2 text-caption text-ink-muted">{t('latePenalty.previewNote')}</p>
        </>
      )}
      {run.isError && <div className="mt-2"><ErrorState error={run.error} /></div>}
      {run.data && (
        <p role="status" className="mt-2 text-sm">
          {run.data.created.length > 0 ? t('latePenalty.created', { no: run.data.created.map((n) => n.noticeNo).join(', ') })
            : run.data.skipped.map((s) => t(`latePenalty.skip.${s.reason}`, { defaultValue: s.reason })).join('; ')}
        </p>
      )}
      <div className="mt-3 flex flex-wrap justify-end gap-2">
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
  const { prompt } = useConfirm();
  const [status, setStatus] = useState('');
  const q = usePenaltyNotices({ status: status || undefined });
  const can = { manage: useCan('col.penalty.notice.manage'), approve: useCan('col.penalty.notice.approve'), waive: useCan('col.penalty.waive.approve') };
  const act = usePenaltyNoticeAction();
  const [openId, setOpenId] = useState<number | null>(null);
  const onAct = async (n: PenaltyNotice, action: NoticeAction) => {
    let reason: string | undefined;
    let amount: number | undefined;
    if (action === 'waive-request') {
      // ADR-095: partial waiver – the amount (default: everything not yet waived), approved by a second person
      const left = n.outstandingAmount ?? n.totalAmount - (n.waivedAmount ?? 0);
      const typed = await prompt({ title: t('latePenalty.act.waive-request'), label: t('latePenalty.waiveAmountAsk', { amount: formatVnd(left) }),
        defaultValue: String(left), confirmLabel: t('app.confirm') });
      if (typed == null) return;
      amount = Number(typed.replace(/[^\d]/g, ''));
      if (!amount || amount <= 0 || amount > left) return;
    }
    if (actionNeedsReason(action)) {
      reason = (await prompt({ title: t(`latePenalty.act.${action}`), label: t('latePenalty.reasonAsk'), confirmLabel: t(`latePenalty.act.${action}`),
        tone: action === 'cancel' || action === 'waive-reject' ? 'danger' : 'default', maxLength: 1000 })) ?? '';
      if (!reason.trim()) return;
    }
    act.mutate({ id: n.id, action, reason, amount });
  };
  const opened = q.data?.find((n) => n.id === openId) ?? null;
  const columns: DataColumn<PenaltyNotice>[] = [
    { key: 'no', header: t('latePenalty.noticeNo'), cell: (n) => (
      <button type="button" className="num rounded-sm font-medium text-primary hover:underline focus-visible:outline focus-visible:outline-2 focus-visible:outline-focus"
        aria-haspopup="dialog" onClick={() => setOpenId(n.id)}>{n.noticeNo}</button>
    ) },
    { key: 'transaction', header: t('latePenalty.transaction'), cell: (n) => <span className="num">{n.transactionNo ?? `#${n.transactionId}`}</span> },
    { key: 'periodTo', header: t('latePenalty.periodTo'), numeric: true, cell: (n) => formatDate(n.periodTo) },
    { key: 'amount', header: t('latePenalty.amount'), numeric: true, cell: (n) => (
      <>
        {formatVnd(n.totalAmount)}
        {(n.waivedAmount ?? 0) > 0 && <div className="text-caption text-ink-muted">{t('latePenalty.waivedPart', { amount: formatVnd(n.waivedAmount) })}</div>}
      </>
    ) },
    { key: 'status', header: t('col.statusLabel'), cell: (n) => (
      <>
        <Badge tone={noticeTone[n.status] ?? 'neutral'} dot>{t(`latePenalty.status.${n.status}`)}</Badge>
        {n.status === 'WAIVE_PENDING' && n.waiveRequestAmount != null
          && <div className="num mt-0.5 text-caption text-ink-muted">{t('latePenalty.waiveRequested', { amount: formatVnd(n.waiveRequestAmount) })}</div>}
      </>
    ) },
    { key: 'actions', header: <span className="sr-only">{t('col.actions')}</span>, align: 'right', cell: (n) => (
      <span className="flex flex-wrap justify-end gap-1">
        {noticeActions(n.status, can).map((a) => (
          <Button key={a} size="sm" loading={act.isPending} variant={a === 'approve' || a === 'waive-approve' ? 'primary' : undefined}
            onClick={() => void onAct(n, a)}>{t(`latePenalty.act.${a}`)}</Button>
        ))}
        {n.status !== 'CANCELLED' && <GenerateDocumentButton documentType="LATE_PENALTY_NOTICE" recordId={n.id} />}
      </span>
    ) },
  ];
  return (
    <Card padding="none" title={t('latePenalty.notices')} description={t('latePenalty.noticeHint')}>
      <div className="p-3">
        <Select label={t('col.statusLabel')} hideLabel className="w-52" value={status} onChange={(e) => setStatus(e.target.value)} placeholder={t('col.all')}
          options={NOTICE_STATUSES.map((s) => ({ value: s, label: t(`latePenalty.status.${s}`) }))} />
      </div>
      {act.isError && <div className="px-3 pb-3"><ErrorState error={act.error} /></div>}
      <DataTable caption={t('latePenalty.notices')} columns={columns} rows={q.data ?? []} rowKey={(n) => n.id} loading={q.isPending}
        error={q.isError ? q.error : undefined} onRetry={() => void q.refetch()} empty={t('latePenalty.noNotices')} className="[&_td]:align-top"
        onRowClick={(n) => setOpenId(n.id)} rowLabel={(n) => n.noticeNo} selectedKey={openId} />
      <NoticeDrawer n={opened} onClose={() => setOpenId(null)} />
    </Card>
  );
}

/** Quick view of a notice: its lines as computed and stored by the server, and the waiver / cancel reasons. */
function NoticeDrawer({ n, onClose }: { n: PenaltyNotice | null; onClose: () => void }) {
  const { t } = useTranslation();
  return (
    <Drawer open={n !== null} onClose={onClose} title={n ? `${t('latePenalty.noticeNo')} ${n.noticeNo}` : ''}>
      {n && (
        <div className="flex flex-col gap-3 text-sm">
          <dl className="grid grid-cols-[auto_1fr] gap-x-3 gap-y-1">
            <dt className="text-ink-muted">{t('latePenalty.transaction')}</dt><dd className="num">{n.transactionNo ?? `#${n.transactionId}`}</dd>
            <dt className="text-ink-muted">{t('latePenalty.periodTo')}</dt><dd className="num">{formatDate(n.periodTo)}</dd>
            <dt className="text-ink-muted">{t('latePenalty.amount')}</dt><dd className="num font-semibold">{formatVnd(n.totalAmount)}</dd>
            <dt className="text-ink-muted">{t('col.statusLabel')}</dt>
            <dd><Badge tone={noticeTone[n.status] ?? 'neutral'} dot>{t(`latePenalty.status.${n.status}`)}</Badge></dd>
          </dl>
          <ul className="flex flex-col divide-y divide-line rounded-md border border-line">
            {n.lines.map((l) => (
              <li key={l.id} className="px-3 py-2 text-caption">
                <div className="font-medium text-ink">{l.seqNo}. {l.installmentName}</div>
                <div className="num text-ink-muted">
                  {formatDate(l.periodFrom)} – {formatDate(l.periodTo)} · {t('latePenalty.daysN', { days: l.accrualDays })} ·
                  {' '}{t('latePenalty.cumulative')} {formatVnd(l.cumulativeAmount)} − {t('latePenalty.assessed')} {formatVnd(l.previouslyAssessed)} = {formatVnd(l.amount)}
                  {l.capApplied && ` · ${t('latePenalty.capApplied')}`}
                </div>
              </li>
            ))}
          </ul>
          {n.waiveReason && <p>{t('latePenalty.waiveReason')}: {n.waiveReason}</p>}
          {n.cancelReason && <p>{t('latePenalty.cancelReason')}: {n.cancelReason}</p>}
        </div>
      )}
    </Drawer>
  );
}
