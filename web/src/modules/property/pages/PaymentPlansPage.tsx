import { CalendarClock, Plus, Trash2 } from 'lucide-react';
import { Fragment, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useSearchParams } from 'react-router';
import {
  Badge, Button, Card, DataTable, Dialog, EmptyState, ErrorState, IconButton, Input, Loading, PageHeader, Select, Skeleton, controlCls, cx, useToast,
  type DataColumn,
} from '../../../design-system';
import { PaymentMethodSummary } from '../../../domain-ui/PaymentMethodSummary';
import { formatDate, formatDateTime, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import {
  BASIS_TYPES, PLAN_TYPES, TRIGGER_TYPES, useDueTermSuggestion, usePaymentPlan, usePaymentPlanAction, usePaymentPlans, usePenaltyPolicyOptions, usePriceFormulaOptions,
  useProjectOptions, useSavePaymentPlan, useScheduleCheck, type CapCheck, type CapLimit, type PaymentPlan, type PlanLine, type ScheduleItem,
  type DueTermTemplate, usePaymentMethodSettings, useProposePaymentMethodSettings, useSaveDueTermTemplate,
} from '../api';
import { DUE_TERM_PLACEHOLDERS, unknownPlaceholders } from '../dueTerms';
import { CatalogStatusBadge } from '../components/CatalogStatusBadge';
import { MasterList } from '../components/MasterList';
import { ProjectSelect } from '../components/ProjectSelect';

// Compact controls of the installment editor grid (same look as design-system controls, tighter padding).
const select = cx(controlCls, 'appearance-auto px-2 py-1 pr-7');
const cell = cx(controlCls, 'px-2 py-1');
const today = () => new Date(Date.now() + 7 * 3600_000).toISOString().slice(0, 10);
const money = (v: string) => (v.trim() ? Number(v.replace(/[\s,.]/g, '')) : 0);
const usesPct = (b: string) => b === 'PCT_OF_PRICE_EX_VAT' || b === 'PCT_OF_PRICE_INC_VAT';

const blankLine = (seqNo: number, basisType = 'PCT_OF_PRICE_EX_VAT'): PlanLine => ({
  seqNo, lineName: '', triggerType: seqNo === 1 ? 'ON_SIGNING' : 'DAYS_AFTER_SIGNING', daysOffset: seqNo === 1 ? null : 30, fixedDate: null,
  milestoneCode: null, basisType, pct: usesPct(basisType) ? 10 : null, amount: null, component: basisType === 'MAINTENANCE_FEE' ? 'MAINTENANCE_FEE' : 'PRINCIPAL',
  graceDays: 0, dueTermText: null,
});

/** Keeps a line coherent with its trigger and basis (the server checks the same rules, 02 §5). */
function normalise(l: PlanLine): PlanLine {
  return {
    ...l,
    daysOffset: l.triggerType === 'DAYS_AFTER_SIGNING' ? (l.daysOffset ?? 0) : null,
    fixedDate: l.triggerType === 'FIXED_DATE' ? (l.fixedDate ?? today()) : null,
    milestoneCode: l.triggerType === 'MILESTONE' ? (l.milestoneCode ?? '') : null,
    pct: usesPct(l.basisType) ? (l.pct ?? 0) : null,
    amount: l.basisType === 'FIXED_AMOUNT' ? (l.amount ?? 0) : null,
    component: l.basisType === 'MAINTENANCE_FEE' ? 'MAINTENANCE_FEE' : 'PRINCIPAL',
  };
}

/** ADR-089: the due term in words, printed in the contract when the installment has no date yet; the server suggests it from the trigger. */
function DueTermInput({ projectId, line, onChange }: { projectId: number; line: PlanLine; onChange: (text: string | null) => void }) {
  const { t } = useTranslation();
  const m = useDueTermSuggestion();
  return (
    <div className="flex flex-col gap-1">
      <div className="flex items-center gap-2">
        <input
          className={cell}
          aria-label={t('plan.dueTerm')}
          placeholder={t('plan.dueTermPlaceholder')}
          maxLength={500}
          value={line.dueTermText ?? ''}
          onChange={(e) => onChange(e.target.value || null)}
        />
        <Button
          type="button"
          size="sm"
          className="shrink-0"
          loading={m.isPending}
          onClick={() =>
            m.mutate(
              { projectId, triggerType: line.triggerType, daysOffset: line.daysOffset, fixedDate: line.fixedDate, milestoneCode: line.milestoneCode },
              { onSuccess: (r) => onChange(r.text) },
            )
          }
        >
          {t('plan.useSuggestion')}
        </Button>
      </div>
      {m.isError && <ErrorState error={m.error} />}
    </div>
  );
}

function LinesEditor({ projectId, lines, onChange }: { projectId: number; lines: PlanLine[]; onChange: (l: PlanLine[]) => void }) {
  const { t } = useTranslation();
  const set = (i: number, patch: Partial<PlanLine>) => onChange(lines.map((l, j) => (j === i ? normalise({ ...l, ...patch }) : l)));
  return (
    <div className="overflow-x-auto rounded-lg border border-line scrollbar-thin">
      <table className="w-full min-w-[56rem] text-sm">
        <caption className="sr-only">{t('plan.linesCaption')}</caption>
        <thead className="bg-surface-2 text-left text-caption text-ink-muted">
          <tr>
            <th className="px-1 py-1 font-medium">#</th>
            <th className="px-1 py-1 font-medium">{t('plan.lineName')}</th>
            <th className="px-1 py-1 font-medium">{t('plan.trigger')}</th>
            <th className="px-1 py-1 font-medium">{t('plan.when')}</th>
            <th className="px-1 py-1 font-medium">{t('plan.basis')}</th>
            <th className="px-1 py-1 font-medium">{t('plan.value')}</th>
            <th className="px-1 py-1 font-medium">{t('plan.graceDays')}</th>
            <th />
          </tr>
        </thead>
        <tbody>
          {lines.map((l, i) => (
            <Fragment key={i}>
            <tr className="border-t border-line align-top">
              <td className="num px-2 py-1.5 text-caption text-ink-muted">{l.seqNo}</td>
              <td className="px-1 py-1">
                <input className={cell} aria-label={t('plan.lineName')} maxLength={255} value={l.lineName} onChange={(e) => set(i, { lineName: e.target.value })} />
              </td>
              <td className="px-1 py-1">
                <select className={select} aria-label={t('plan.trigger')} value={l.triggerType} onChange={(e) => set(i, { triggerType: e.target.value })}>
                  {TRIGGER_TYPES.map((x) => (
                    <option key={x} value={x}>
                      {t(`plan.triggers.${x}`)}
                    </option>
                  ))}
                </select>
              </td>
              <td className="px-1 py-1">
                {l.triggerType === 'DAYS_AFTER_SIGNING' && (
                  <input className={cell} aria-label={t('plan.daysOffset')} inputMode="numeric" value={l.daysOffset ?? ''} onChange={(e) => set(i, { daysOffset: Number(e.target.value) || 0 })} />
                )}
                {l.triggerType === 'FIXED_DATE' && <input className={cell} type="date" aria-label={t('plan.fixedDate')} value={l.fixedDate ?? ''} onChange={(e) => set(i, { fixedDate: e.target.value })} />}
                {l.triggerType === 'MILESTONE' && (
                  <input className={cell} aria-label={t('plan.milestone')} maxLength={50} value={l.milestoneCode ?? ''} onChange={(e) => set(i, { milestoneCode: e.target.value.toUpperCase() })} />
                )}
              </td>
              <td className="px-1 py-1">
                <select className={select} aria-label={t('plan.basis')} value={l.basisType} onChange={(e) => set(i, { basisType: e.target.value })}>
                  {BASIS_TYPES.map((x) => (
                    <option key={x} value={x}>
                      {t(`plan.bases.${x}`)}
                    </option>
                  ))}
                </select>
              </td>
              <td className="px-1 py-1">
                {usesPct(l.basisType) && (
                  <input className={cell} aria-label={t('plan.pct')} inputMode="decimal" value={l.pct ?? ''} onChange={(e) => set(i, { pct: Number(e.target.value) || 0 })} />
                )}
                {l.basisType === 'FIXED_AMOUNT' && (
                  <input className={cell} aria-label={t('plan.amount')} inputMode="numeric" value={l.amount ?? ''} onChange={(e) => set(i, { amount: money(e.target.value) })} />
                )}
              </td>
              <td className="px-1 py-1">
                <input className={cell} aria-label={t('plan.graceDays')} inputMode="numeric" value={l.graceDays} onChange={(e) => set(i, { graceDays: Number(e.target.value) || 0 })} />
              </td>
              <td className="px-1 py-1">
                <IconButton size="sm" variant="ghost" label={t('plan.removeLine')} icon={<Trash2 />}
                  onClick={() => onChange(lines.filter((_, j) => j !== i).map((x, j) => ({ ...x, seqNo: j + 1 })))} />
              </td>
            </tr>
            <tr className="align-top">
              <td />
              <td className="px-1 pb-2 pt-1.5 text-caption text-ink-muted">{t('plan.dueTerm')}</td>
              <td className="px-1 pb-2" colSpan={6}>
                <DueTermInput projectId={projectId} line={l} onChange={(text) => set(i, { dueTermText: text })} />
              </td>
            </tr>
            </Fragment>
          ))}
        </tbody>
      </table>
      <div className="border-t border-line p-2">
        <Button type="button" size="sm" variant="ghost" icon={<Plus className="h-3.5 w-3.5" aria-hidden />}
          onClick={() => onChange([...lines, blankLine(lines.length + 1)])}>
          {t('plan.addLine')}
        </Button>
      </div>
    </div>
  );
}

function PlanForm({ projectId, plan, onClose }: { projectId: number; plan: PaymentPlan | null; onClose: () => void }) {
  const { t } = useTranslation();
  const m = useSavePaymentPlan();
  const toast = useToast();
  const [code, setCode] = useState(plan?.planCode ?? '');
  const [name, setName] = useState(plan?.planName ?? '');
  const [type, setType] = useState(plan?.planType ?? 'STANDARD');
  const [from, setFrom] = useState(plan?.effectiveFrom ?? today());
  const [to, setTo] = useState(plan?.effectiveTo ?? '');
  const [description, setDescription] = useState(plan?.description ?? '');
  const [penaltyPolicyId, setPenaltyPolicyId] = useState<number | null>(plan?.penaltyPolicyId ?? null);
  const policies = usePenaltyPolicyOptions(projectId);
  const [priceFormulaCode, setPriceFormulaCode] = useState<string>(plan?.priceFormulaCode ?? '');
  const formulas = usePriceFormulaOptions(projectId);
  const [lines, setLines] = useState<PlanLine[]>(
    plan?.lines ?? [{ ...blankLine(1), lineName: 'Ký hợp đồng', pct: 30 }, { ...blankLine(2, 'REMAINDER'), lineName: 'Bàn giao', triggerType: 'ON_HANDOVER', daysOffset: null }],
  );
  const invalid = !code.trim() || !name.trim() || !from || lines.length === 0 || lines.some((l) => !l.lineName.trim());
  return (
    <Dialog open size="wide" title={plan ? t('plan.edit') : t('plan.new')} onClose={onClose}>
      <form
        className="flex flex-col gap-3"
        onSubmit={(e) => {
          e.preventDefault();
          if (invalid) return;
          m.mutate(
            {
              id: plan?.id,
              body: {
                projectId, planCode: code.trim().toUpperCase(), planName: name.trim(), planType: type, effectiveFrom: from, effectiveTo: to || null,
                description: description.trim() || null, rowVersion: plan?.rowVersion, penaltyPolicyId,
                priceFormulaCode: priceFormulaCode || null,
                lines: lines.map((l) => ({ ...l, lineName: l.lineName.trim(), dueTermText: l.dueTermText?.trim() || null })),
              },
            },
            { onSuccess: () => { toast.show({ title: t('plan.saved'), tone: 'success' }); onClose(); } },
          );
        }}
      >
        <div className="grid gap-3 sm:grid-cols-2">
          <Input label={t('plan.code')} required maxLength={50} value={code} disabled={!!plan} onChange={(e) => setCode(e.target.value)} />
          <Input label={t('plan.name')} required maxLength={255} value={name} onChange={(e) => setName(e.target.value)} />
          <Select label={t('plan.type')} value={type} onChange={(e) => setType(e.target.value)}
            options={PLAN_TYPES.map((p) => ({ value: p, label: t(`plan.types.${p}`) }))} />
          <Input label={t('plan.description')} maxLength={2000} value={description} onChange={(e) => setDescription(e.target.value)} />
          <Input label={t('policy.effectiveFrom')} type="date" required value={from} onChange={(e) => setFrom(e.target.value)} />
          <Input label={t('policy.effectiveTo')} type="date" value={to} onChange={(e) => setTo(e.target.value)} />
        </div>
        <label className="flex flex-col gap-1 text-sm font-medium text-ink">
          {t('plan.penaltyPolicy')}
          <select className={cx(controlCls, 'appearance-auto pr-8 font-normal')} value={penaltyPolicyId ?? ''} onChange={(e) => setPenaltyPolicyId(e.target.value ? Number(e.target.value) : null)}>
            <option value="">{t('plan.noPenaltyPolicy')}</option>
            {plan?.penaltyPolicyId && !policies.data?.some((x) => x.id === plan.penaltyPolicyId) && (
              <option value={plan.penaltyPolicyId}>{plan.penalty ? `${plan.penalty.policyName} v${plan.penalty.versionNo}` : `#${plan.penaltyPolicyId}`}</option>
            )}
            {policies.data?.map((x) => (
              <option key={x.id} value={x.id}>
                {x.policyName} v{x.versionNo} · {x.projectId === null ? t('latePenalty.allProjects') : t('latePenalty.project')}
              </option>
            ))}
          </select>
          <span className="text-caption font-normal text-ink-muted">{t('plan.penaltyPolicyHint')}</span>
        </label>
        {policies.isError && <ErrorState error={policies.error} />}
        <label className="flex flex-col gap-1 text-sm font-medium text-ink">
          {t('plan.priceFormula')}
          <select className={cx(controlCls, 'appearance-auto pr-8 font-normal')} value={priceFormulaCode} onChange={(e) => setPriceFormulaCode(e.target.value)}>
            <option value="">{t('plan.noPriceFormula')}</option>
            {plan?.priceFormulaCode && !formulas.data?.some((x) => x.code === plan.priceFormulaCode) && (
              <option value={plan.priceFormulaCode}>{plan.priceFormulaCode}</option>
            )}
            {formulas.data?.map((x) => (
              <option key={x.code} value={x.code}>
                {x.code} – {x.name} · {x.approvedVersionNo !== null ? t('plan.priceFormulaVersion', { version: x.approvedVersionNo }) : t('plan.priceFormulaNoVersion')}
              </option>
            ))}
          </select>
          <span className="text-caption font-normal text-ink-muted">{t('plan.priceFormulaHint')}</span>
        </label>
        {formulas.isError && <ErrorState error={formulas.error} />}
        <LinesEditor projectId={projectId} lines={lines} onChange={setLines} />
        <p className="text-caption text-ink-muted">{t('plan.linesHint')}</p>
        <p className="text-caption text-ink-muted">{t('plan.dueTermHint')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2 border-t border-line pt-3">
          <Button type="button" onClick={onClose}>
            {t('app.cancel')}
          </Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={invalid}>
            {t('app.save')}
          </Button>
        </div>
      </form>
    </Dialog>
  );
}

function CapTable({ caps }: { caps: CapCheck }) {
  const { t } = useTranslation();
  const columns: DataColumn<CapLimit>[] = [
    { key: 'cap', header: t('plan.cap'), cell: (l) => t(`plan.caps.${l.code}`) },
    { key: 'collected', header: t('plan.collected'), numeric: true, cell: (l) => `${formatVnd(l.amount)} (${l.pct}%)` },
    { key: 'ceiling', header: t('plan.ceiling'), numeric: true, cell: (l) => `${l.maxPct}%` },
    {
      key: 'result', header: <span className="sr-only">{t('policy.result')}</span>,
      cell: (l) => <Badge size="sm" tone={l.passed ? 'success' : 'danger'} dot>{l.passed ? t('plan.ok') : t('plan.exceeded')}</Badge>,
    },
  ];
  return (
    <div className="rounded-md border border-line">
      <DataTable caption={t('plan.capsCaption')} columns={columns} rows={caps.limits} rowKey={(l) => l.code} density="compact" />
    </div>
  );
}

function WhatIf({ plan }: { plan: PaymentPlan }) {
  const { t } = useTranslation();
  const m = useScheduleCheck();
  const [net, setNet] = useState('3000000000');
  const [vat, setVat] = useState('300000000');
  const [fee, setFee] = useState('60000000');
  const [deposit, setDeposit] = useState('0');
  const [sign, setSign] = useState(today());
  const columns: DataColumn<ScheduleItem>[] = [
    { key: 'seq', header: '#', numeric: true, width: '3rem', cell: (x) => x.seqNo },
    {
      key: 'name', header: t('plan.lineName'),
      cell: (x) => <>{x.lineName}{x.coveredByDeposit && <span className="ml-1 text-caption text-ink-muted">({t('plan.coveredByDeposit')})</span>}</>,
    },
    { key: 'due', header: t('plan.dueDate'), cell: (x) => (x.dueDate ? <span className="num">{formatDate(x.dueDate)}</span> : (x.dueTermText ?? t(`plan.triggers.${x.triggerType}`))) },
    { key: 'principal', header: t('plan.principal'), numeric: true, cell: (x) => formatVnd(x.principalExVat) },
    { key: 'vat', header: t('plan.vat'), numeric: true, cell: (x) => formatVnd(x.vat) },
    { key: 'amountDue', header: t('plan.amountDue'), numeric: true, cell: (x) => <span className="font-semibold">{formatVnd(x.amountDue)}</span> },
  ];
  return (
    <section className="mt-6 border-t border-line pt-4" aria-labelledby={`whatif-${plan.id}`}>
      <h3 id={`whatif-${plan.id}`} className="mb-3 flex items-center gap-2 text-sm font-semibold text-ink">
        <CalendarClock className="h-4 w-4 text-ink-muted" aria-hidden />
        {t('plan.whatIf')}
      </h3>
      <form
        className="grid gap-3 sm:grid-cols-2 lg:grid-cols-5"
        onSubmit={(e) => {
          e.preventDefault();
          m.mutate({ id: plan.id, netPriceExVat: money(net), vat: money(vat), maintenanceFee: money(fee), depositsPaid: money(deposit), signDate: sign || null });
        }}
      >
        <Input label={t('plan.netPrice')} inputMode="numeric" numeric value={net} onChange={(e) => setNet(e.target.value)} />
        <Input label={t('plan.vat')} inputMode="numeric" numeric value={vat} onChange={(e) => setVat(e.target.value)} />
        <Input label={t('plan.fee')} inputMode="numeric" numeric value={fee} onChange={(e) => setFee(e.target.value)} />
        <Input label={t('plan.deposit')} inputMode="numeric" numeric value={deposit} onChange={(e) => setDeposit(e.target.value)} />
        <Input label={t('plan.signDate')} type="date" value={sign} onChange={(e) => setSign(e.target.value)} />
        <div className="flex justify-end sm:col-span-2 lg:col-span-5">
          <Button type="submit" loading={m.isPending}>
            {t('plan.runWhatIf')}
          </Button>
        </div>
      </form>
      {m.isError && <div className="mt-3"><ErrorState error={m.error} /></div>}
      {m.data && (
        <div className="mt-3 flex flex-col gap-3">
          <div className="rounded-md border border-line">
            <DataTable caption={t('plan.scheduleCaption')} columns={columns} rows={m.data.items} rowKey={(x) => x.seqNo} density="compact" />
          </div>
          <CapTable caps={m.data.caps} />
          <p className="text-caption text-ink-muted">{t('plan.whatIfNote', { version: m.data.capRuleVersionNo })}</p>
        </div>
      )}
    </section>
  );
}

function RetireDialog({ plan, onClose }: { plan: PaymentPlan; onClose: () => void }) {
  const { t } = useTranslation();
  const toast = useToast();
  const m = usePaymentPlanAction();
  const [reason, setReason] = useState('');
  return (
    <Dialog open title={t('policy.retire')} onClose={onClose}>
      <form
        className="flex flex-col gap-3"
        onSubmit={(e) => {
          e.preventDefault();
          if (!reason.trim()) return;
          m.mutate({ id: plan.id, action: 'retire', rowVersion: plan.rowVersion, reason: reason.trim() }, {
            onSuccess: () => { toast.show({ title: t('policy.retired'), tone: 'success' }); onClose(); },
          });
        }}
      >
        <Input label={t('policy.retireReason')} required maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} />
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2 border-t border-line pt-3">
          <Button type="button" onClick={onClose}>
            {t('app.cancel')}
          </Button>
          <Button type="submit" variant="danger" loading={m.isPending} disabled={!reason.trim()}>
            {t('policy.retire')}
          </Button>
        </div>
      </form>
    </Dialog>
  );
}

function PlanDetail({ id, onVersion }: { id: number; onVersion: (id: number) => void }) {
  const { t } = useTranslation();
  const toast = useToast();
  const q = usePaymentPlan(id);
  const act = usePaymentPlanAction();
  const canManage = useCan('prop.paymentplan.manage');
  const canApprove = useCan('prop.paymentplan.approve');
  const [editing, setEditing] = useState(false);
  const [retiring, setRetiring] = useState(false);
  if (q.isPending) return <Card><Skeleton lines={6} /></Card>;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const p = q.data;
  const columns: DataColumn<PlanLine>[] = [
    { key: 'seq', header: '#', numeric: true, width: '3rem', cell: (l) => l.seqNo },
    { key: 'name', header: t('plan.lineName'), cell: (l) => <span className="font-medium">{l.lineName}</span> },
    {
      key: 'trigger', header: t('plan.trigger'),
      cell: (l) => (
        <span>
          {t(`plan.triggers.${l.triggerType}`)}
          {l.daysOffset !== null && <span className="num"> +{l.daysOffset}</span>}
          {l.fixedDate && <span className="num"> {formatDate(l.fixedDate)}</span>}
          {l.milestoneCode && <span className="font-mono text-caption"> {l.milestoneCode}</span>}
        </span>
      ),
    },
    { key: 'dueTerm', header: t('plan.dueTerm'), cell: (l) => l.dueTermText ?? '—' },
    { key: 'basis', header: t('plan.basis'), cell: (l) => t(`plan.bases.${l.basisType}`) },
    { key: 'value', header: t('plan.value'), numeric: true, cell: (l) => (l.pct !== null ? `${l.pct}%` : l.amount !== null ? formatVnd(l.amount) : '—') },
  ];
  return (
    <Card
      title={<span><span className="num font-mono text-caption text-ink-muted">{p.planCode} v{p.versionNo}</span> · {p.planName}</span>}
      actions={
        <div className="flex flex-wrap justify-end gap-2">
          {canManage && p.status === 'DRAFT' && <Button size="sm" onClick={() => setEditing(true)}>{t('plan.edit')}</Button>}
          {canManage && p.status === 'DRAFT' && (
            <Button size="sm" variant="primary" loading={act.isPending}
              onClick={() => act.mutate({ id: p.id, action: 'submit', rowVersion: p.rowVersion }, { onSuccess: () => toast.show({ title: t('policy.submitted'), tone: 'success' }) })}>
              {t('policy.submit')}
            </Button>
          )}
          {canManage && p.status !== 'DRAFT' && p.status !== 'PENDING_APPROVAL' && (
            <Button size="sm" loading={act.isPending} onClick={() => act.mutate({ id: p.id, action: 'versions' }, {
              onSuccess: (r) => { toast.show({ title: t('policy.versionCreated'), tone: 'success' }); onVersion(r.id); },
            })}>
              {t('policy.newVersion')}
            </Button>
          )}
          {canApprove && p.status === 'APPROVED' && (
            <Button size="sm" variant="danger" onClick={() => setRetiring(true)}>
              {t('policy.retire')}
            </Button>
          )}
        </div>
      }
    >
      <dl className="mb-4 grid grid-cols-2 gap-x-4 gap-y-2 text-sm sm:grid-cols-4 [&>dt]:text-caption">
        <dt className="text-ink-muted">{t('policy.status')}</dt>
        <dd>
          <CatalogStatusBadge status={p.status} />
        </dd>
        <dt className="text-ink-muted">{t('plan.type')}</dt>
        <dd>{t(`plan.types.${p.planType}`)}</dd>
        <dt className="text-ink-muted">{t('policy.period')}</dt>
        <dd className="num">
          {formatDate(p.effectiveFrom)} – {p.effectiveTo ? formatDate(p.effectiveTo) : '∞'}
        </dd>
        <dt className="text-ink-muted">{t('policy.approvedAt')}</dt>
        <dd className="num">{formatDateTime(p.approvedAt)}</dd>
      </dl>
      {p.description && <p className="mb-3 text-sm">{p.description}</p>}
      <div className="mb-4 rounded-md border border-line bg-surface-2/40 p-3">
        <PaymentMethodSummary methodName={`${p.planCode} v${p.versionNo} · ${p.planName}`} penalty={p.penalty} />
        <p className="mt-1 text-caption text-ink-muted">
          {p.priceFormulaCode ? t('plan.priceFormulaUsed', { code: p.priceFormulaCode }) : t('plan.noPriceFormula')}
        </p>
      </div>
      <div className="rounded-md border border-line">
        <DataTable caption={t('plan.linesCaption')} columns={columns} rows={p.lines ?? []} rowKey={(l) => l.seqNo} density="compact" />
      </div>
      {p.capCheck && (
        <div className="mt-4">
          <h3 className="mb-2 text-sm font-semibold text-ink">{t('plan.capCheckAtSubmit')}</h3>
          <CapTable caps={p.capCheck} />
        </div>
      )}
      <WhatIf plan={p} />
      {act.isError && <div className="mt-3"><ErrorState error={act.error} /></div>}
      {editing && <PlanForm projectId={p.projectId} plan={p} onClose={() => setEditing(false)} />}
      {retiring && <RetireDialog plan={p} onClose={() => setRetiring(false)} />}
    </Card>
  );
}

/** Payment methods ("Phương thức thanh toán", ADR-089; table PaymentPlanTemplate, 03 §2.6): installments by trigger and basis; checked against the legal ceilings COL_PAYMENT_CAPS before approval. */
export function PaymentPlansPage() {
  const { t } = useTranslation();
  const [params, setParams] = useSearchParams();
  const id = params.get('id') ? Number(params.get('id')) : null;
  const selected = usePaymentPlan(id);
  const projectId = params.get('projectId') ? Number(params.get('projectId')) : (selected.data?.projectId ?? null);
  const projects = useProjectOptions();
  const list = usePaymentPlans(projectId);
  const canManage = useCan('prop.paymentplan.manage');
  const [creating, setCreating] = useState(false);
  const go = (next: { projectId?: number | null; id?: number | null }) => {
    const p = new URLSearchParams();
    const pid = next.projectId === undefined ? projectId : next.projectId;
    if (pid) p.set('projectId', String(pid));
    if (next.id) p.set('id', String(next.id));
    setParams(p);
  };

  return (
    <>
      <PageHeader
        title={t('plan.title')}
        description={t('plan.pageDescription')}
        actions={canManage && projectId !== null && (
          <Button variant="primary" icon={<Plus className="h-4 w-4" aria-hidden />} onClick={() => setCreating(true)}>{t('plan.new')}</Button>
        )}
        toolbar={<ProjectSelect value={projectId === null ? '' : String(projectId)} onChange={(v) => go({ projectId: v ? Number(v) : null, id: null })} />}
      />
      {projectId === null ? (
        <EmptyState icon={<CalendarClock />} description={t('plan.chooseProjectHint')} />
      ) : list.isPending ? (
        <Loading />
      ) : list.isError ? (
        <ErrorState error={list.error} onRetry={() => void list.refetch()} />
      ) : (
        <div className="grid gap-4 lg:grid-cols-5">
          <div className="min-w-0 lg:col-span-2">
            {list.data.length === 0 ? (
              <EmptyState icon={<CalendarClock />} description={t('plan.none')} />
            ) : (
              <MasterList items={list.data} label={t('plan.listLabel')} selectedId={id} itemKey={(p) => p.id} onSelect={(p) => go({ id: p.id })}
                render={(p) => (
                  <>
                    <div className="flex items-center justify-between gap-2">
                      <span className="num font-mono text-caption text-ink-muted">{p.planCode} v{p.versionNo}</span>
                      <CatalogStatusBadge status={p.status} />
                    </div>
                    <div className="font-medium text-ink">{p.planName}</div>
                    <div className="num text-caption text-ink-muted">
                      {t(`plan.types.${p.planType}`)} · {formatDate(p.effectiveFrom)}
                    </div>
                  </>
                )} />
            )}
          </div>
          <div className="min-w-0 lg:col-span-3">{id === null ? <EmptyState description={t('plan.choose')} /> : <PlanDetail key={id} id={id} onVersion={(v) => go({ id: v })} />}</div>
        </div>
      )}
      {projectId !== null && <SettingsPanel projectId={projectId} legalEntityId={projects.data?.find((p) => p.id === projectId)?.legalEntityId ?? null} />}
      {creating && projectId !== null && <PlanForm projectId={projectId} plan={null} onClose={() => setCreating(false)} />}
    </>
  );
}

/**
 * Settings of each business (ADR-090): whether a payment method must carry a late-penalty policy (BQ-186, rule PROP_PAYMENT_METHOD_SETTINGS –
 * proposed here, approved by someone else) and the due-term phrases suggested per trigger (BQ-185, catalogue PROP_DUE_TERM_TEMPLATE).
 */
function SettingsPanel({ projectId, legalEntityId }: { projectId: number; legalEntityId: number | null }) {
  const { t } = useTranslation();
  const settings = usePaymentMethodSettings(projectId);
  const canRules = useCan('core.rule.manage');
  const canCatalogue = useCan('core.catalogue.manage');
  const propose = useProposePaymentMethodSettings();
  if (settings.isPending) return <Card className="mt-6"><Skeleton lines={3} /></Card>;
  if (settings.isError) return <div className="mt-6"><ErrorState error={settings.error} /></div>;
  const s = settings.data;
  return (
    <Card className="mt-6" title={t('plan.settings.title')}>
      <div className="flex flex-wrap items-center gap-3 text-sm">
        <span className="inline-flex items-center gap-2">{t('plan.settings.requirePenalty')}:
          <Badge size="sm" tone={s.requirePenaltyPolicy ? 'primary' : 'neutral'}>{s.requirePenaltyPolicy ? t('plan.settings.yes') : t('plan.settings.no')}</Badge></span>
        {s.ruleVersionNo !== null && <span className="text-caption text-ink-muted">{t('plan.settings.ruleVersion', { no: s.ruleVersionNo })}</span>}
        {canRules && legalEntityId !== null && (
          <Button size="sm" loading={propose.isPending} onClick={() => propose.mutate({ legalEntityId, requirePenaltyPolicy: !s.requirePenaltyPolicy, effectiveFrom: today(),
            changeNote: t('plan.settings.changeNote') })}>
            {s.requirePenaltyPolicy ? t('plan.settings.proposeOff') : t('plan.settings.proposeOn')}
          </Button>
        )}
      </div>
      {propose.isSuccess && <p role="status" className="mt-2 text-caption font-medium text-success-fg">{t('plan.settings.proposed')}</p>}
      {propose.isError && <ErrorState error={propose.error} />}
      <h3 className="mt-4 border-t border-line pt-4 text-sm font-semibold text-ink">{t('plan.settings.dueTerms')}</h3>
      <p className="text-caption text-ink-muted">{t('plan.settings.dueTermsHint', { placeholders: DUE_TERM_PLACEHOLDERS.join(', ') })}</p>
      <ul className="mt-3 flex flex-col gap-3">
        {s.dueTermTemplates.map((d) => <DueTermRow key={d.triggerType} d={d} canEdit={canCatalogue} />)}
      </ul>
    </Card>
  );
}

function DueTermRow({ d, canEdit }: { d: DueTermTemplate; canEdit: boolean }) {
  const { t } = useTranslation();
  const save = useSaveDueTermTemplate();
  const [text, setText] = useState(d.template);
  const unknown = unknownPlaceholders(text);
  return (
    <li className="text-sm">
      <span className="text-caption text-ink-muted">{t(`plan.triggers.${d.triggerType}`, { defaultValue: d.triggerType })}{d.isDefault && ` · ${t('plan.settings.default')}`}</span>
      <div className="mt-1 flex flex-wrap gap-2 sm:flex-nowrap">
        <input className={cx(cell, 'py-1.5')} aria-label={t(`plan.triggers.${d.triggerType}`, { defaultValue: d.triggerType })} value={text} maxLength={255} disabled={!canEdit} onChange={(e) => setText(e.target.value)} />
        {canEdit && d.catalogueItemId !== null && d.rowVersion !== null && (
          <>
            <Button size="sm" className="shrink-0" disabled={!text.trim() || text === d.template} loading={save.isPending}
              onClick={() => save.mutate({ id: d.catalogueItemId!, label: text.trim(), sortOrder: d.sortOrder, rowVersion: d.rowVersion! })}>{t('app.save')}</Button>
            {!d.isDefault && <Button size="sm" variant="ghost" className="shrink-0" onClick={() => setText(d.defaultTemplate)}>{t('plan.settings.reset')}</Button>}
          </>
        )}
      </div>
      {unknown.length > 0 && <p className="mt-1 text-caption text-warning-fg">{t('plan.settings.unknownPlaceholders', { list: unknown.join(', ') })}</p>}
      {save.isError && <ErrorState error={save.error} />}
    </li>
  );
}
