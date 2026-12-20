import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Dialog, ErrorState, Input } from '../../../design-system';
import { formatVnd } from '../../../platform/format';
import { useAuthStore } from '../../../platform/auth/authStore';
import { businessToday, inputCls } from './shared';
import { usePartners, useProjectOptions } from '../api';
import {
  BASES, CLAWBACK_MODES, TRIGGERS, type Component, type Policy, type PolicyInput, type Rules, type SimDealInput, type Stage, useCreatePolicy,
  useSimulate, useUpdatePolicy, validatePolicy,
} from '../commission/api';

const num = (s: string) => (s.trim() === '' ? undefined : Number(s));
const ids = (s: string) => s.split(/[\s,;]+/).filter(Boolean).map(Number).filter((n) => Number.isInteger(n) && n > 0);
const codes = (s: string) => s.split(/[\s,;]+/).filter(Boolean).map((x) => x.toUpperCase());

const emptyRules: Rules = { base: 'NET_PRICE_EX_VAT', components: [{ type: 'PERCENT', pct: 1 }], rounding: { mode: 'DOWN', unit: 1000 } };
const defaultStages: Stage[] = [{ trigger: 'DEPOSIT_PAID', pct: 30 }, { trigger: 'CONTRACT_SIGNED', pct: 70 }];

/**
 * Form-driven rule builder (no free-text formula): base, components (percent / fixed / tiered / bonus), overrides, caps, period, rounding, earning stages,
 * clawback and scope. Only a DRAFT can be saved; an ACTIVE version is shown read-only (a change means a new version).
 */
export function PolicyEditor({ policy, onClose }: { policy: Policy | null; onClose: () => void }) {
  const { t } = useTranslation();
  const me = useAuthStore((s) => s.me);
  const projects = useProjectOptions();
  const partners = usePartners({});
  const readOnly = policy !== null && policy.status !== 'DRAFT';
  const [v, setV] = useState<PolicyInput>(() => policy ? {
    legalEntityId: policy.legalEntityId, policyCode: policy.policyCode, policyName: policy.policyName, effectiveFrom: policy.effectiveFrom,
    effectiveTo: policy.effectiveTo, priority: policy.priority, scope: policy.scope ?? {}, rules: policy.rules, stages: policy.stages,
    clawbackMode: policy.clawbackMode, description: policy.description,
  } : {
    legalEntityId: me?.workingLegalEntityIds?.[0] ?? 0, policyCode: '', policyName: '', effectiveFrom: businessToday(), effectiveTo: null, priority: 0,
    scope: {}, rules: emptyRules, stages: defaultStages, clawbackMode: 'REVERSE_UNEARNED', description: null,
  });
  const create = useCreatePolicy();
  const update = useUpdatePolicy();
  const m = policy ? update : create;
  const rules = v.rules;
  const setRules = (r: Partial<Rules>) => setV({ ...v, rules: { ...rules, ...r } });
  const setComp = (i: number, c: Component) => setRules({ components: rules.components.map((x, j) => (j === i ? c : x)) });
  const errs = validatePolicy(v);
  const save = (e: React.FormEvent) => {
    e.preventDefault();
    if (errs.length > 0) return;
    if (policy) update.mutate({ id: policy.id, body: { ...v, rowVersion: policy.rowVersion } }, { onSuccess: onClose });
    else create.mutate(v, { onSuccess: onClose });
  };
  const scope = v.scope;
  return (
    <Dialog open size="wide" title={policy ? `${policy.policyCode} v${policy.versionNo}` : t('commission.policy.create')} onClose={onClose}>
      <form className="flex max-h-[75vh] flex-col gap-3 overflow-y-auto pr-1" onSubmit={save}>
        <fieldset disabled={readOnly} className="flex flex-col gap-3">
          <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
            <Input label={t('commission.policy.code')} required value={v.policyCode} disabled={policy !== null}
              onChange={(e) => setV({ ...v, policyCode: e.target.value })} />
            <Input label={t('commission.policy.name')} required value={v.policyName} onChange={(e) => setV({ ...v, policyName: e.target.value })} />
            <Input label={t('commission.policy.from')} type="date" required value={v.effectiveFrom} onChange={(e) => setV({ ...v, effectiveFrom: e.target.value })} />
            <Input label={t('commission.policy.to')} type="date" value={v.effectiveTo ?? ''} onChange={(e) => setV({ ...v, effectiveTo: e.target.value || null })} />
            <Input label={t('commission.policy.priority')} type="number" min={0} max={1000} required value={v.priority}
              onChange={(e) => setV({ ...v, priority: Number(e.target.value) })} />
            <label className="flex flex-col gap-1 text-sm"><span className="font-medium">{t('commission.policy.clawback')}</span>
              <select className={inputCls} value={v.clawbackMode} onChange={(e) => setV({ ...v, clawbackMode: e.target.value })}>
                {CLAWBACK_MODES.map((c) => <option key={c} value={c}>{t(`commission.clawback.${c}`)}</option>)}
              </select>
            </label>
          </div>
          <p className="text-caption text-ink-muted">{t('commission.policy.priorityHint')}</p>

          <fieldset className="flex flex-col gap-2 rounded-lg border border-line p-3">
            <legend className="px-1 text-sm font-medium text-ink">{t('commission.scope.title')}</legend>
            <label className="flex flex-col gap-1 text-sm"><span>{t('commission.scope.projects')}</span>
              <select multiple className={inputCls} value={(scope.projectIds ?? []).map(String)}
                onChange={(e) => setV({ ...v, scope: { ...scope, projectIds: [...e.target.selectedOptions].map((o) => Number(o.value)) } })}>
                {projects.data?.items.map((p) => <option key={p.id} value={p.id}>{p.projectCode} – {p.projectName}</option>)}
              </select>
            </label>
            <label className="flex flex-col gap-1 text-sm"><span>{t('commission.scope.partners')}</span>
              <select multiple className={inputCls} value={(scope.partnerIds ?? []).map(String)}
                onChange={(e) => setV({ ...v, scope: { ...scope, partnerIds: [...e.target.selectedOptions].map((o) => Number(o.value)) } })}>
                {partners.data?.items.map((p) => <option key={p.id} value={p.id}>{p.partnerCode} – {p.partnerName}</option>)}
              </select>
            </label>
            <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
              <Input label={t('commission.scope.propertyTypes')} value={(scope.propertyTypes ?? []).join(', ')}
                onChange={(e) => setV({ ...v, scope: { ...scope, propertyTypes: codes(e.target.value) } })} />
              <Input label={t('commission.scope.contracts')} value={(scope.distributionContractIds ?? []).join(', ')}
                onChange={(e) => setV({ ...v, scope: { ...scope, distributionContractIds: ids(e.target.value) } })} />
            </div>
            <p className="text-caption text-ink-muted">{t('commission.scope.hint')}</p>
          </fieldset>

          <fieldset className="flex flex-col gap-2 rounded-lg border border-line p-3">
            <legend className="px-1 text-sm font-medium text-ink">{t('commission.rules.title')}</legend>
            <label className="flex flex-col gap-1 text-sm"><span>{t('commission.rules.base')}</span>
              <select className={inputCls} value={rules.base} onChange={(e) => setRules({ base: e.target.value })}>
                {BASES.map((b) => <option key={b} value={b}>{t(`commission.base.${b}`)}</option>)}
              </select>
            </label>
            {rules.components.map((c, i) => (
              <ComponentRow key={i} c={c} onChange={(x) => setComp(i, x)} onRemove={() => setRules({ components: rules.components.filter((_, j) => j !== i) })} />
            ))}
            <div className="flex flex-wrap gap-1">
              {(['PERCENT', 'FIXED', 'TIERED', 'BONUS'] as const).map((type) => (
                <Button key={type} type="button" onClick={() => setRules({ components: [...rules.components, newComponent(type)] })}>
                  + {t(`commission.component.${type}`)}
                </Button>
              ))}
            </div>
            <div className="flex flex-col gap-1">
              <span className="text-sm font-medium">{t('commission.rules.overrides')}</span>
              {(rules.overrides ?? []).map((o, i) => (
                <div key={i} className="grid grid-cols-1 items-end gap-2 sm:grid-cols-5">
                  <label className="flex flex-col gap-1 text-caption"><span>{t('commission.scope.project')}</span>
                    <select className={inputCls} value={o.projectId ?? ''} onChange={(e) => setRules({ overrides: (rules.overrides ?? []).map((x, j) =>
                      j === i ? { ...x, projectId: num(e.target.value) } : x) })}>
                      <option value="">{t('commission.any')}</option>
                      {projects.data?.items.map((p) => <option key={p.id} value={p.id}>{p.projectCode}</option>)}
                    </select>
                  </label>
                  <Input label={t('commission.scope.propertyType')} value={o.propertyType ?? ''} onChange={(e) => setRules({ overrides: (rules.overrides ?? [])
                    .map((x, j) => (j === i ? { ...x, propertyType: e.target.value.toUpperCase() || undefined } : x)) })} />
                  <Input label={t('commission.rules.pct')} type="number" step="0.001" value={o.pct ?? ''} onChange={(e) => setRules({ overrides: (rules.overrides ?? [])
                    .map((x, j) => (j === i ? { ...x, pct: num(e.target.value) } : x)) })} />
                  <Input label={t('commission.rules.fixedAmount')} type="number" value={o.fixedAmount ?? ''} onChange={(e) => setRules({ overrides: (rules.overrides ?? [])
                    .map((x, j) => (j === i ? { ...x, fixedAmount: num(e.target.value) } : x)) })} />
                  <Button type="button" onClick={() => setRules({ overrides: (rules.overrides ?? []).filter((_, j) => j !== i) })}>{t('commission.remove')}</Button>
                </div>
              ))}
              <Button type="button" onClick={() => setRules({ overrides: [...(rules.overrides ?? []), {}] })}>+ {t('commission.rules.addOverride')}</Button>
              <p className="text-caption text-ink-muted">{t('commission.rules.overrideHint')}</p>
            </div>
            <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
              <Input label={t('commission.rules.capTx')} type="number" min={0} value={rules.caps?.perTransaction ?? ''}
                onChange={(e) => setRules({ caps: { ...rules.caps, perTransaction: num(e.target.value) } })} />
              <Input label={t('commission.rules.capPeriod')} type="number" min={0} value={rules.caps?.perPeriod ?? ''}
                onChange={(e) => setRules({ caps: { ...rules.caps, perPeriod: num(e.target.value) } })} />
            </div>
            <div className="grid grid-cols-1 items-end gap-2 sm:grid-cols-4">
              <label className="flex flex-col gap-1 text-sm"><span>{t('commission.period.kind')}</span>
                <select className={inputCls} value={rules.period?.kind ?? ''} onChange={(e) => setRules({ period: e.target.value
                  ? { countOn: rules.period?.countOn ?? 'DEPOSIT_PAID', kind: e.target.value as 'MONTH' } : undefined })}>
                  <option value="">{t('commission.period.none')}</option>
                  {['MONTH', 'QUARTER', 'CUSTOM'].map((k) => <option key={k} value={k}>{t(`commission.period.${k}`)}</option>)}
                </select>
              </label>
              {rules.period && <>
                <label className="flex flex-col gap-1 text-sm"><span>{t('commission.period.countOn')}</span>
                  <select className={inputCls} value={rules.period.countOn}
                    onChange={(e) => setRules({ period: { ...rules.period!, countOn: e.target.value as 'DEPOSIT_PAID' } })}>
                    {['DEPOSIT_PAID', 'CONTRACT_SIGNED'].map((k) => <option key={k} value={k}>{t(`commission.trigger.${k}`)}</option>)}
                  </select>
                </label>
                {rules.period.kind === 'CUSTOM' && <>
                  <Input label={t('commission.period.from')} type="date" value={rules.period.from ?? ''}
                    onChange={(e) => setRules({ period: { ...rules.period!, from: e.target.value } })} />
                  <Input label={t('commission.period.to')} type="date" value={rules.period.to ?? ''}
                    onChange={(e) => setRules({ period: { ...rules.period!, to: e.target.value } })} />
                </>}
              </>}
            </div>
            <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
              <label className="flex flex-col gap-1 text-sm"><span>{t('commission.rounding.mode')}</span>
                <select className={inputCls} value={rules.rounding.mode}
                  onChange={(e) => setRules({ rounding: { ...rules.rounding, mode: e.target.value as 'DOWN' } })}>
                  {['DOWN', 'HALF_UP'].map((k) => <option key={k} value={k}>{t(`commission.rounding.${k}`)}</option>)}
                </select>
              </label>
              <label className="flex flex-col gap-1 text-sm"><span>{t('commission.rounding.unit')}</span>
                <select className={inputCls} value={rules.rounding.unit}
                  onChange={(e) => setRules({ rounding: { ...rules.rounding, unit: Number(e.target.value) } })}>
                  {[1, 10, 100, 1000].map((k) => <option key={k} value={k}>{formatVnd(k)}</option>)}
                </select>
              </label>
            </div>
          </fieldset>

          <fieldset className="flex flex-col gap-2 rounded-lg border border-line p-3">
            <legend className="px-1 text-sm font-medium text-ink">{t('commission.stages.title')}</legend>
            {v.stages.map((s, i) => (
              <div key={i} className="grid grid-cols-1 items-end gap-2 sm:grid-cols-4">
                <label className="flex flex-col gap-1 text-sm"><span>{t('commission.stages.trigger')}</span>
                  <select className={inputCls} value={s.trigger} onChange={(e) => setV({ ...v, stages: v.stages.map((x, j) =>
                    j === i ? { trigger: e.target.value, pct: x.pct, paidPct: e.target.value === 'PAID_PCT' ? x.paidPct ?? 50 : undefined } : x) })}>
                    {TRIGGERS.map((k) => <option key={k} value={k}>{t(`commission.trigger.${k}`)}</option>)}
                  </select>
                </label>
                {s.trigger === 'PAID_PCT' ? <Input label={t('commission.stages.paidPct')} type="number" min={1} max={100} value={s.paidPct ?? ''}
                  onChange={(e) => setV({ ...v, stages: v.stages.map((x, j) => (j === i ? { ...x, paidPct: num(e.target.value) } : x)) })} /> : <span />}
                <Input label={t('commission.stages.pct')} type="number" min={0} max={100} step="0.01" value={s.pct}
                  onChange={(e) => setV({ ...v, stages: v.stages.map((x, j) => (j === i ? { ...x, pct: Number(e.target.value) } : x)) })} />
                <Button type="button" onClick={() => setV({ ...v, stages: v.stages.filter((_, j) => j !== i) })}>{t('commission.remove')}</Button>
              </div>
            ))}
            <Button type="button" onClick={() => setV({ ...v, stages: [...v.stages, { trigger: 'HANDOVER_COMPLETED', pct: 0 }] })}>+ {t('commission.stages.add')}</Button>
            <p className="text-caption text-ink-muted">{t('commission.stages.hint')}</p>
          </fieldset>
          <Input label={t('commission.policy.description')} value={v.description ?? ''} onChange={(e) => setV({ ...v, description: e.target.value || null })} />
        </fieldset>
        <p className="text-caption text-ink-muted">{t('commission.exVatNote')}</p>
        {!readOnly && errs.length > 0 && <ul className="list-inside list-disc text-sm text-danger" role="alert">{errs.map((x) => <li key={x}>{t(x)}</li>)}</ul>}
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          {!readOnly && <Button type="submit" variant="primary" loading={m.isPending} disabled={errs.length > 0}>{t('commission.save')}</Button>}
        </div>
      </form>
      {policy && <Simulator policyId={policy.id} />}
    </Dialog>
  );
}

function newComponent(type: Component['type']): Component {
  switch (type) {
    case 'PERCENT': return { type, pct: 1 };
    case 'FIXED': return { type, amount: 0 };
    case 'TIERED': return { type, measure: 'UNITS', mode: 'WHOLE', tiers: [{ from: 0, pct: 0 }] };
    default: return { type: 'BONUS', measure: 'UNITS', threshold: 1, amount: 0 };
  }
}

function ComponentRow({ c, onChange, onRemove }: { c: Component; onChange: (c: Component) => void; onRemove: () => void }) {
  const { t } = useTranslation();
  return (
    <div className="flex flex-col gap-2 rounded-md bg-surface-2 p-3">
      <div className="flex items-center justify-between">
        <span className="text-sm font-medium">{t(`commission.component.${c.type}`)}</span>
        <Button type="button" onClick={onRemove}>{t('commission.remove')}</Button>
      </div>
      {c.type === 'PERCENT' && <Input label={t('commission.rules.pct')} type="number" step="0.001" min={0} max={100} value={c.pct}
        onChange={(e) => onChange({ ...c, pct: Number(e.target.value) })} />}
      {c.type === 'FIXED' && <div className="grid grid-cols-1 gap-2 sm:grid-cols-2">
        <Input label={t('commission.rules.fixedAmount')} type="number" min={0} value={c.amount} onChange={(e) => onChange({ ...c, amount: Number(e.target.value) })} />
        <Input label={t('commission.rules.byType')} placeholder="SHOP=10000000, VILLA=20000000"
          value={Object.entries(c.byPropertyType ?? {}).map(([k, x]) => `${k}=${x}`).join(', ')}
          onChange={(e) => onChange({ ...c, byPropertyType: Object.fromEntries(e.target.value.split(',').map((p) => p.split('=').map((x) => x.trim()))
            .filter((p) => p.length === 2 && p[0] && !Number.isNaN(Number(p[1]))).map(([k, x]) => [(k ?? '').toUpperCase(), Number(x)])) })} />
      </div>}
      {(c.type === 'TIERED' || c.type === 'BONUS') && <div className="grid grid-cols-1 gap-2 sm:grid-cols-2">
        <label className="flex flex-col gap-1 text-sm"><span>{t('commission.rules.measure')}</span>
          <select className={inputCls} value={c.measure} onChange={(e) => onChange({ ...c, measure: e.target.value as 'UNITS' })}>
            {['UNITS', 'REVENUE'].map((k) => <option key={k} value={k}>{t(`commission.measure.${k}`)}</option>)}
          </select>
        </label>
        {c.type === 'TIERED' && <label className="flex flex-col gap-1 text-sm"><span>{t('commission.rules.mode')}</span>
          <select className={inputCls} value={c.mode} onChange={(e) => onChange({ ...c, mode: e.target.value as 'WHOLE' })}>
            {['WHOLE', 'MARGINAL'].map((k) => <option key={k} value={k}>{t(`commission.mode.${k}`)}</option>)}
          </select>
        </label>}
      </div>}
      {c.type === 'TIERED' && <>
        {c.tiers.map((x, i) => (
          <div key={i} className="grid grid-cols-1 items-end gap-2 sm:grid-cols-3">
            <Input label={t('commission.rules.tierFrom')} type="number" min={0} value={x.from} disabled={i === 0}
              onChange={(e) => onChange({ ...c, tiers: c.tiers.map((y, j) => (j === i ? { ...y, from: Number(e.target.value) } : y)) })} />
            <Input label={t('commission.rules.pct')} type="number" step="0.001" min={0} max={100} value={x.pct}
              onChange={(e) => onChange({ ...c, tiers: c.tiers.map((y, j) => (j === i ? { ...y, pct: Number(e.target.value) } : y)) })} />
            {i > 0 ? <Button type="button" onClick={() => onChange({ ...c, tiers: c.tiers.filter((_, j) => j !== i) })}>{t('commission.remove')}</Button> : <span />}
          </div>
        ))}
        <Button type="button" onClick={() => onChange({ ...c, tiers: [...c.tiers, { from: (c.tiers.at(-1)?.from ?? 0) + 1, pct: 0 }] })}>
          + {t('commission.rules.addTier')}
        </Button>
        <p className="text-caption text-ink-muted">{t('commission.rules.tierHint')}</p>
      </>}
      {c.type === 'BONUS' && <div className="grid grid-cols-1 gap-2 sm:grid-cols-3">
        <Input label={t('commission.rules.threshold')} type="number" min={0} value={c.threshold} onChange={(e) => onChange({ ...c, threshold: Number(e.target.value) })} />
        <Input label={t('commission.rules.bonusAmount')} type="number" min={0} value={c.amount ?? ''}
          onChange={(e) => onChange({ ...c, amount: num(e.target.value), pct: num(e.target.value) === undefined ? c.pct : undefined })} />
        <Input label={t('commission.rules.bonusPct')} type="number" step="0.001" min={0} value={c.pct ?? ''}
          onChange={(e) => onChange({ ...c, pct: num(e.target.value), amount: num(e.target.value) === undefined ? c.amount : undefined })} />
      </div>}
    </div>
  );
}

/** "Thử chính sách": runs the policy on sample deals (or a partner's real deals) without saving anything. */
function Simulator({ policyId }: { policyId: number }) {
  const { t } = useTranslation();
  const sim = useSimulate();
  const partners = usePartners({});
  const [deals, setDeals] = useState<SimDealInput[]>([{ label: 'Căn 1', listPriceExVat: 2_000_000_000, countDate: businessToday() }]);
  const [partnerId, setPartnerId] = useState('');
  const set = (i: number, d: Partial<SimDealInput>) => setDeals(deals.map((x, j) => (j === i ? { ...x, ...d } : x)));
  return (
    <section className="mt-4 flex flex-col gap-2 border-t border-line pt-3">
      <h3 className="text-headline text-ink">{t('commission.sim.title')}</h3>
      <p className="text-caption text-ink-muted">{t('commission.sim.hint')}</p>
      {deals.map((d, i) => (
        <div key={i} className="grid grid-cols-1 items-end gap-2 sm:grid-cols-6">
          <Input label={t('commission.sim.label')} value={d.label ?? ''} onChange={(e) => set(i, { label: e.target.value })} />
          <Input label={t('commission.scope.propertyType')} value={d.propertyType ?? ''} onChange={(e) => set(i, { propertyType: e.target.value.toUpperCase() || undefined })} />
          <Input label={t('commission.sim.listPrice')} type="number" min={0} value={d.listPriceExVat} onChange={(e) => set(i, { listPriceExVat: Number(e.target.value) })} />
          <Input label={t('commission.sim.discount')} type="number" min={0} value={d.discountTotal ?? ''} onChange={(e) => set(i, { discountTotal: num(e.target.value) })} />
          <Input label={t('commission.sim.countDate')} type="date" value={d.countDate ?? ''} onChange={(e) => set(i, { countDate: e.target.value || undefined })} />
          <Button type="button" onClick={() => setDeals(deals.filter((_, j) => j !== i))}>{t('commission.remove')}</Button>
        </div>
      ))}
      <div className="flex flex-wrap items-end gap-2">
        <Button type="button" onClick={() => setDeals([...deals, { label: `Căn ${deals.length + 1}`, listPriceExVat: 2_000_000_000, countDate: businessToday() }])}>
          + {t('commission.sim.addDeal')}
        </Button>
        <Button type="button" variant="primary" loading={sim.isPending} onClick={() => sim.mutate({ id: policyId, deals })}>{t('commission.sim.run')}</Button>
        <select aria-label={t('commission.sim.partner')} className={`${inputCls} w-auto`} value={partnerId} onChange={(e) => setPartnerId(e.target.value)}>
          <option value="">{t('commission.sim.partner')}</option>
          {partners.data?.items.map((p) => <option key={p.id} value={p.id}>{p.partnerCode}</option>)}
        </select>
        <Button type="button" disabled={!partnerId} onClick={() => sim.mutate({ id: policyId, partnerId: Number(partnerId) })}>{t('commission.sim.runReal')}</Button>
      </div>
      {sim.isError && <ErrorState error={sim.error} />}
      {sim.data && (
        <div className="overflow-x-auto">
        <table className="lc-table w-full text-sm">
          <thead><tr className="text-left text-ink-muted">
            <th>{t('commission.sim.label')}</th><th>{t('commission.sim.base')}</th><th>{t('commission.sim.items')}</th><th>{t('commission.stages.title')}</th>
            <th className="text-right">{t('commission.amount')}</th>
          </tr></thead>
          <tbody>
            {sim.data.deals.map((d) => (
              <tr key={d.ref} className="border-t border-line align-top">
                <td>{d.label}{d.result.provisional && <span className="ml-1 text-caption text-warning">{t('commission.sim.provisional')}</span>}</td>
                <td>{formatVnd(d.result.baseAmount)}</td>
                <td>{d.result.items.map((x, i) => <div key={i}>{t(`commission.component.${x.type}`, { defaultValue: x.type })}: {formatVnd(x.amount)}</div>)}
                  {d.result.cappedPerTransaction && <div className="text-caption text-warning">{t('commission.sim.capped')}</div>}</td>
                <td>{d.result.stages.map((s) => <div key={s.key}>{t(`commission.trigger.${s.trigger}`)}{s.paidPct ? ` ${s.paidPct}%` : ''}: {formatVnd(s.amount)}</div>)}</td>
                <td className="num text-right font-medium">{formatVnd(d.result.total)}</td>
              </tr>
            ))}
            {sim.data.bonuses.map((b) => (
              <tr key={`b${b.index}${b.periodKey}`} className="border-t border-line">
                <td colSpan={4}>{t('commission.component.BONUS')} {b.periodKey}: {b.met ? t('commission.sim.met') : t('commission.sim.notMet')} ({b.volume}/{b.threshold})</td>
                <td className="num text-right">{formatVnd(b.amount)}</td>
              </tr>
            ))}
            <tr className="border-t border-line font-semibold"><td colSpan={4}>{t('commission.total')}</td><td className="num text-right">{formatVnd(sim.data.total)}</td></tr>
          </tbody>
        </table>
        </div>
      )}
    </section>
  );
}
