import { Plus, Trash2 } from 'lucide-react';
import { Fragment, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useSearchParams } from 'react-router';
import { Button, Card, Dialog, EmptyState, ErrorState, Field, Loading, PageHeader, cx } from '../../../design-system';
import { PaymentMethodSummary } from '../../../domain-ui/PaymentMethodSummary';
import { formatDate, formatDateTime, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import {
  BASIS_TYPES, PLAN_TYPES, TRIGGER_TYPES, useDueTermSuggestion, usePaymentPlan, usePaymentPlanAction, usePaymentPlans, usePenaltyPolicyOptions, usePriceFormulaOptions,
  useProjectOptions, useSavePaymentPlan, useScheduleCheck, type CapCheck, type PaymentPlan, type PlanLine,
  type DueTermTemplate, usePaymentMethodSettings, useProposePaymentMethodSettings, useSaveDueTermTemplate,
} from '../api';
import { DUE_TERM_PLACEHOLDERS, unknownPlaceholders } from '../dueTerms';
import { StatusBadge } from './SalesPoliciesPage';
import { DateField, DateInput } from '../../../design-system/DateInput';

const select = 'rounded-md border border-line-strong bg-surface px-1.5 py-1 text-sm';
const cell = 'w-full rounded-md border border-line-strong bg-surface px-1.5 py-1 text-sm';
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
    <div className="overflow-x-auto">
      <table className="w-full text-sm">
        <thead className="text-left text-ink-muted">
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
              <td className="px-1 py-1 tabular-nums">{l.seqNo}</td>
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
                {l.triggerType === 'FIXED_DATE' && <DateInput className={cell} aria-label={t('plan.fixedDate')} value={l.fixedDate ?? ''} onChange={(e) => set(i, { fixedDate: e.target.value })} />}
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
                <Button type="button" variant="ghost" aria-label={t('plan.removeLine')} onClick={() => onChange(lines.filter((_, j) => j !== i).map((x, j) => ({ ...x, seqNo: j + 1 })))}>
                  <Trash2 className="h-4 w-4" aria-hidden />
                </Button>
              </td>
            </tr>
            <tr className="align-top">
              <td />
              <td className="px-1 pb-2 text-xs text-ink-muted">{t('plan.dueTerm')}</td>
              <td className="px-1 pb-2" colSpan={6}>
                <DueTermInput projectId={projectId} line={l} onChange={(text) => set(i, { dueTermText: text })} />
              </td>
            </tr>
            </Fragment>
          ))}
        </tbody>
      </table>
      <Button type="button" className="mt-2" onClick={() => onChange([...lines, blankLine(lines.length + 1)])}>
        <Plus className="h-4 w-4" aria-hidden />
        {t('plan.addLine')}
      </Button>
    </div>
  );
}

function PlanForm({ projectId, plan, onClose }: { projectId: number; plan: PaymentPlan | null; onClose: () => void }) {
  const { t } = useTranslation();
  const m = useSavePaymentPlan();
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
    <Dialog open title={plan ? t('plan.edit') : t('plan.new')} onClose={onClose}>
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
            { onSuccess: onClose },
          );
        }}
      >
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label={t('plan.code')} required maxLength={50} value={code} disabled={!!plan} onChange={(e) => setCode(e.target.value)} />
          <Field label={t('plan.name')} required maxLength={255} value={name} onChange={(e) => setName(e.target.value)} />
          <label className="flex flex-col gap-1 text-sm font-medium">
            {t('plan.type')}
            <select className={select} value={type} onChange={(e) => setType(e.target.value)}>
              {PLAN_TYPES.map((p) => (
                <option key={p} value={p}>
                  {t(`plan.types.${p}`)}
                </option>
              ))}
            </select>
          </label>
          <Field label={t('plan.description')} maxLength={2000} value={description} onChange={(e) => setDescription(e.target.value)} />
          <DateField label={t('policy.effectiveFrom')} required value={from} onChange={(e) => setFrom(e.target.value)} />
          <DateField label={t('policy.effectiveTo')} value={to} onChange={(e) => setTo(e.target.value)} />
        </div>
        <label className="flex flex-col gap-1 text-sm font-medium">
          {t('plan.penaltyPolicy')}
          <select className={select} value={penaltyPolicyId ?? ''} onChange={(e) => setPenaltyPolicyId(e.target.value ? Number(e.target.value) : null)}>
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
          <span className="text-xs font-normal text-ink-muted">{t('plan.penaltyPolicyHint')}</span>
        </label>
        {policies.isError && <ErrorState error={policies.error} />}
        <label className="flex flex-col gap-1 text-sm font-medium">
          {t('plan.priceFormula')}
          <select className={select} value={priceFormulaCode} onChange={(e) => setPriceFormulaCode(e.target.value)}>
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
          <span className="text-xs font-normal text-ink-muted">{t('plan.priceFormulaHint')}</span>
        </label>
        {formulas.isError && <ErrorState error={formulas.error} />}
        <LinesEditor projectId={projectId} lines={lines} onChange={setLines} />
        <p className="text-xs text-ink-muted">{t('plan.linesHint')}</p>
        <p className="text-xs text-ink-muted">{t('plan.dueTermHint')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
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
  return (
    <table className="w-full text-sm">
      <thead className="text-left text-ink-muted">
        <tr>
          <th className="px-2 py-1 font-medium">{t('plan.cap')}</th>
          <th className="px-2 py-1 text-right font-medium">{t('plan.collected')}</th>
          <th className="px-2 py-1 text-right font-medium">{t('plan.ceiling')}</th>
          <th className="px-2 py-1 font-medium" />
        </tr>
      </thead>
      <tbody>
        {caps.limits.map((l) => (
          <tr key={l.code} className={cx('border-t border-line', !l.passed && 'bg-danger-soft')}>
            <td className="px-2 py-1">{t(`plan.caps.${l.code}`)}</td>
            <td className="px-2 py-1 text-right tabular-nums">
              {formatVnd(l.amount)} ({l.pct}%)
            </td>
            <td className="px-2 py-1 text-right tabular-nums">{l.maxPct}%</td>
            <td className="px-2 py-1">{l.passed ? t('plan.ok') : t('plan.exceeded')}</td>
          </tr>
        ))}
      </tbody>
    </table>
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
  return (
    <div className="mt-4">
      <h3 className="mb-2 text-sm font-semibold">{t('plan.whatIf')}</h3>
      <form
        className="grid gap-2 sm:grid-cols-5"
        onSubmit={(e) => {
          e.preventDefault();
          m.mutate({ id: plan.id, netPriceExVat: money(net), vat: money(vat), maintenanceFee: money(fee), depositsPaid: money(deposit), signDate: sign || null });
        }}
      >
        <Field label={t('plan.netPrice')} inputMode="numeric" value={net} onChange={(e) => setNet(e.target.value)} />
        <Field label={t('plan.vat')} inputMode="numeric" value={vat} onChange={(e) => setVat(e.target.value)} />
        <Field label={t('plan.fee')} inputMode="numeric" value={fee} onChange={(e) => setFee(e.target.value)} />
        <Field label={t('plan.deposit')} inputMode="numeric" value={deposit} onChange={(e) => setDeposit(e.target.value)} />
        <DateField label={t('plan.signDate')} value={sign} onChange={(e) => setSign(e.target.value)} />
        <div className="sm:col-span-5 flex justify-end">
          <Button type="submit" loading={m.isPending}>
            {t('plan.runWhatIf')}
          </Button>
        </div>
      </form>
      {m.isError && <ErrorState error={m.error} />}
      {m.data && (
        <div className="mt-2 flex flex-col gap-3">
          <table className="w-full text-sm">
            <thead className="text-left text-ink-muted">
              <tr>
                <th className="px-2 py-1 font-medium">#</th>
                <th className="px-2 py-1 font-medium">{t('plan.lineName')}</th>
                <th className="px-2 py-1 font-medium">{t('plan.dueDate')}</th>
                <th className="px-2 py-1 text-right font-medium">{t('plan.principal')}</th>
                <th className="px-2 py-1 text-right font-medium">{t('plan.vat')}</th>
                <th className="px-2 py-1 text-right font-medium">{t('plan.amountDue')}</th>
              </tr>
            </thead>
            <tbody>
              {m.data.items.map((x) => (
                <tr key={x.seqNo} className="border-t border-line">
                  <td className="px-2 py-1 tabular-nums">{x.seqNo}</td>
                  <td className="px-2 py-1">
                    {x.lineName}
                    {x.coveredByDeposit && <span className="ml-1 text-xs text-ink-muted">({t('plan.coveredByDeposit')})</span>}
                  </td>
                  <td className="px-2 py-1">{x.dueDate ? formatDate(x.dueDate) : (x.dueTermText ?? t(`plan.triggers.${x.triggerType}`))}</td>
                  <td className="px-2 py-1 text-right tabular-nums">{formatVnd(x.principalExVat)}</td>
                  <td className="px-2 py-1 text-right tabular-nums">{formatVnd(x.vat)}</td>
                  <td className="px-2 py-1 text-right tabular-nums">{formatVnd(x.amountDue)}</td>
                </tr>
              ))}
            </tbody>
          </table>
          <CapTable caps={m.data.caps} />
          <p className="text-xs text-ink-muted">{t('plan.whatIfNote', { version: m.data.capRuleVersionNo })}</p>
        </div>
      )}
    </div>
  );
}

function RetireDialog({ plan, onClose }: { plan: PaymentPlan; onClose: () => void }) {
  const { t } = useTranslation();
  const m = usePaymentPlanAction();
  const [reason, setReason] = useState('');
  return (
    <Dialog open title={t('policy.retire')} onClose={onClose}>
      <form
        className="flex flex-col gap-3"
        onSubmit={(e) => {
          e.preventDefault();
          if (!reason.trim()) return;
          m.mutate({ id: plan.id, action: 'retire', rowVersion: plan.rowVersion, reason: reason.trim() }, { onSuccess: onClose });
        }}
      >
        <Field label={t('policy.retireReason')} required maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} />
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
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
  const q = usePaymentPlan(id);
  const act = usePaymentPlanAction();
  const canManage = useCan('prop.paymentplan.manage');
  const canApprove = useCan('prop.paymentplan.approve');
  const [editing, setEditing] = useState(false);
  const [retiring, setRetiring] = useState(false);
  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const p = q.data;
  return (
    <Card
      title={`${p.planCode} v${p.versionNo} · ${p.planName}`}
      actions={
        <div className="flex flex-wrap gap-2">
          {canManage && p.status === 'DRAFT' && <Button onClick={() => setEditing(true)}>{t('plan.edit')}</Button>}
          {canManage && p.status === 'DRAFT' && (
            <Button variant="primary" loading={act.isPending} onClick={() => act.mutate({ id: p.id, action: 'submit', rowVersion: p.rowVersion })}>
              {t('policy.submit')}
            </Button>
          )}
          {canManage && p.status !== 'DRAFT' && p.status !== 'PENDING_APPROVAL' && (
            <Button loading={act.isPending} onClick={() => act.mutate({ id: p.id, action: 'versions' }, { onSuccess: (r) => onVersion(r.id) })}>
              {t('policy.newVersion')}
            </Button>
          )}
          {canApprove && p.status === 'APPROVED' && (
            <Button variant="danger" onClick={() => setRetiring(true)}>
              {t('policy.retire')}
            </Button>
          )}
        </div>
      }
    >
      <dl className="mb-3 grid grid-cols-2 gap-x-4 gap-y-1 text-sm sm:grid-cols-4">
        <dt className="text-ink-muted">{t('policy.status')}</dt>
        <dd>
          <StatusBadge status={p.status} />
        </dd>
        <dt className="text-ink-muted">{t('plan.type')}</dt>
        <dd>{t(`plan.types.${p.planType}`)}</dd>
        <dt className="text-ink-muted">{t('policy.period')}</dt>
        <dd>
          {formatDate(p.effectiveFrom)} – {p.effectiveTo ? formatDate(p.effectiveTo) : '∞'}
        </dd>
        <dt className="text-ink-muted">{t('policy.approvedAt')}</dt>
        <dd>{formatDateTime(p.approvedAt)}</dd>
      </dl>
      {p.description && <p className="mb-3 text-sm">{p.description}</p>}
      <div className="mb-3 rounded-md border border-line p-2">
        <PaymentMethodSummary methodName={`${p.planCode} v${p.versionNo} · ${p.planName}`} penalty={p.penalty} />
        <p className="mt-1 text-xs text-ink-muted">
          {p.priceFormulaCode ? t('plan.priceFormulaUsed', { code: p.priceFormulaCode }) : t('plan.noPriceFormula')}
        </p>
      </div>
      <table className="w-full text-sm">
        <thead className="text-left text-ink-muted">
          <tr>
            <th className="px-2 py-1 font-medium">#</th>
            <th className="px-2 py-1 font-medium">{t('plan.lineName')}</th>
            <th className="px-2 py-1 font-medium">{t('plan.trigger')}</th>
            <th className="px-2 py-1 font-medium">{t('plan.dueTerm')}</th>
            <th className="px-2 py-1 font-medium">{t('plan.basis')}</th>
            <th className="px-2 py-1 text-right font-medium">{t('plan.value')}</th>
          </tr>
        </thead>
        <tbody>
          {p.lines?.map((l) => (
            <tr key={l.seqNo} className="border-t border-line">
              <td className="px-2 py-1 tabular-nums">{l.seqNo}</td>
              <td className="px-2 py-1">{l.lineName}</td>
              <td className="px-2 py-1">
                {t(`plan.triggers.${l.triggerType}`)}
                {l.daysOffset !== null && ` +${l.daysOffset}`}
                {l.fixedDate && ` ${formatDate(l.fixedDate)}`}
                {l.milestoneCode && ` ${l.milestoneCode}`}
              </td>
              <td className="px-2 py-1">{l.dueTermText ?? '—'}</td>
              <td className="px-2 py-1">{t(`plan.bases.${l.basisType}`)}</td>
              <td className="px-2 py-1 text-right tabular-nums">{l.pct !== null ? `${l.pct}%` : l.amount !== null ? formatVnd(l.amount) : '—'}</td>
            </tr>
          ))}
        </tbody>
      </table>
      {p.capCheck && (
        <div className="mt-4">
          <h3 className="mb-1 text-sm font-semibold">{t('plan.capCheckAtSubmit')}</h3>
          <CapTable caps={p.capCheck} />
        </div>
      )}
      <WhatIf plan={p} />
      {act.isError && <ErrorState error={act.error} />}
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
        actions={
          canManage &&
          projectId !== null && (
            <Button variant="primary" onClick={() => setCreating(true)}>
              <Plus className="h-4 w-4" aria-hidden />
              {t('plan.new')}
            </Button>
          )
        }
      />
      <div className="mb-3 flex flex-wrap gap-2">
        <select className={select} aria-label={t('property.chooseProject')} value={projectId ?? ''} onChange={(e) => go({ projectId: e.target.value ? Number(e.target.value) : null, id: null })}>
          <option value="">{t('property.chooseProject')}</option>
          {projects.data?.map((p) => (
            <option key={p.id} value={p.id}>
              {p.projectCode} · {p.projectName}
            </option>
          ))}
        </select>
      </div>
      {projectId === null ? (
        <EmptyState>{t('plan.chooseProjectHint')}</EmptyState>
      ) : list.isPending ? (
        <Loading />
      ) : list.isError ? (
        <ErrorState error={list.error} onRetry={() => void list.refetch()} />
      ) : (
        <div className="grid gap-4 lg:grid-cols-5">
          <div className="lg:col-span-2">
            {list.data.length === 0 ? (
              <EmptyState>{t('plan.none')}</EmptyState>
            ) : (
              <ul className="flex flex-col gap-1 rounded-lg border border-line bg-surface p-2 text-sm">
                {list.data.map((p) => (
                  <li key={p.id}>
                    <button
                      type="button"
                      className={cx('w-full rounded-md px-3 py-2 text-left hover:bg-surface-2', p.id === id && 'bg-surface-2')}
                      onClick={() => go({ id: p.id })}
                    >
                      <div className="flex items-center justify-between gap-2">
                        <span className="font-mono text-xs">
                          {p.planCode} v{p.versionNo}
                        </span>
                        <StatusBadge status={p.status} />
                      </div>
                      <div>{p.planName}</div>
                      <div className="text-xs text-ink-muted">
                        {t(`plan.types.${p.planType}`)} · {formatDate(p.effectiveFrom)}
                      </div>
                    </button>
                  </li>
                ))}
              </ul>
            )}
          </div>
          <div className="lg:col-span-3">{id === null ? <EmptyState>{t('plan.choose')}</EmptyState> : <PlanDetail key={id} id={id} onVersion={(v) => go({ id: v })} />}</div>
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
  if (settings.isPending) return <Loading />;
  if (settings.isError) return <ErrorState error={settings.error} />;
  const s = settings.data;
  return (
    <Card className="mt-4" title={t('plan.settings.title')}>
      <div className="flex flex-wrap items-center gap-3 text-sm">
        <span>{t('plan.settings.requirePenalty')}: <strong>{s.requirePenaltyPolicy ? t('plan.settings.yes') : t('plan.settings.no')}</strong></span>
        {s.ruleVersionNo !== null && <span className="text-xs text-ink-muted">{t('plan.settings.ruleVersion', { no: s.ruleVersionNo })}</span>}
        {canRules && legalEntityId !== null && (
          <Button loading={propose.isPending} onClick={() => propose.mutate({ legalEntityId, requirePenaltyPolicy: !s.requirePenaltyPolicy, effectiveFrom: today(),
            changeNote: t('plan.settings.changeNote') })}>
            {s.requirePenaltyPolicy ? t('plan.settings.proposeOff') : t('plan.settings.proposeOn')}
          </Button>
        )}
      </div>
      {propose.isSuccess && <p className="mt-1 text-xs text-success">{t('plan.settings.proposed')}</p>}
      {propose.isError && <ErrorState error={propose.error} />}
      <p className="mt-3 text-sm font-semibold">{t('plan.settings.dueTerms')}</p>
      <p className="text-xs text-ink-muted">{t('plan.settings.dueTermsHint', { placeholders: DUE_TERM_PLACEHOLDERS.join(', ') })}</p>
      <ul className="mt-2 flex flex-col gap-2">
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
      <span className="text-xs text-ink-muted">{t(`plan.triggers.${d.triggerType}`, { defaultValue: d.triggerType })}{d.isDefault && ` · ${t('plan.settings.default')}`}</span>
      <div className="flex gap-2">
        <input className={cell} aria-label={d.triggerType} value={text} maxLength={255} disabled={!canEdit} onChange={(e) => setText(e.target.value)} />
        {canEdit && d.catalogueItemId !== null && d.rowVersion !== null && (
          <>
            <Button disabled={!text.trim() || text === d.template} loading={save.isPending}
              onClick={() => save.mutate({ id: d.catalogueItemId!, label: text.trim(), sortOrder: d.sortOrder, rowVersion: d.rowVersion! })}>{t('app.save')}</Button>
            {!d.isDefault && <Button onClick={() => setText(d.defaultTemplate)}>{t('plan.settings.reset')}</Button>}
          </>
        )}
      </div>
      {unknown.length > 0 && <p className="text-xs text-warning">{t('plan.settings.unknownPlaceholders', { list: unknown.join(', ') })}</p>}
      {save.isError && <ErrorState error={save.error} />}
    </li>
  );
}
