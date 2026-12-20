import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, EmptyState, ErrorState, Loading, PageHeader } from '../../../design-system';
import { formatNumber, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { type PromotionSimulation, useAgencyPartnerOptions, useCustomerOptions, usePlanOptions, usePromotionPolicies, usePromotionProjects, usePromotionUnits, usePromotionUsage, useSimulatePromotions } from '../api';
import { remainingUnitsText } from '../promotions';
import { PromotionLines } from './PromotionLines';
import { inputCls } from './shared';
import { DateField } from '../../../design-system/DateInput';

const MAX_UNITS = 20;

/**
 * Promotions (ADR-083): the read-only simulator – units + customer + payment method → the price breakdown the quotation calculator would give,
 * with draft policies tried before they are submitted – and the quota usage per policy. Nothing here applies, reserves or approves a promotion.
 */
export function PromotionsPage() {
  const { t } = useTranslation();
  const projects = usePromotionProjects();
  const [projectId, setProjectId] = useState<number | null>(null);
  const [tab, setTab] = useState<'simulate' | 'usage'>('simulate');
  return (
    <>
      <PageHeader title={t('promotions.title')}>
        <p className="text-sm text-ink-muted">{t('promotions.subtitle')}</p>
      </PageHeader>
      <div className="mb-3 flex flex-wrap items-center gap-3 text-sm">
        <select aria-label={t('promotions.project')} className={inputCls} value={projectId ?? ''} onChange={(e) => setProjectId(Number(e.target.value) || null)}>
          <option value="">{t('promotions.pickProject')}</option>
          {(projects.data ?? []).map((p) => <option key={p.id} value={p.id}>{p.projectCode} – {p.projectName}</option>)}
        </select>
        <div className="flex gap-1" role="tablist">
          {(['simulate', 'usage'] as const).map((x) => (
            <Button key={x} role="tab" aria-selected={tab === x} variant={tab === x ? 'primary' : 'secondary'} onClick={() => setTab(x)}>{t(`promotions.tab.${x}`)}</Button>
          ))}
        </div>
      </div>
      {projectId === null ? <EmptyState>{t('promotions.pickProjectHint')}</EmptyState>
        : tab === 'simulate' ? <Simulator key={projectId} projectId={projectId} /> : <Usage projectId={projectId} />}
    </>
  );
}

function Simulator({ projectId }: { projectId: number }) {
  const { t } = useTranslation();
  const canAgency = useCan('agy.partner.view');
  const units = usePromotionUnits(projectId);
  const plans = usePlanOptions(projectId);
  const policies = usePromotionPolicies(projectId);
  const [search, setSearch] = useState('');
  const customers = useCustomerOptions(search);
  const partners = useAgencyPartnerOptions(canAgency);
  const simulate = useSimulatePromotions();
  const [picked, setPicked] = useState<number[]>([]);
  const [planId, setPlanId] = useState<number | null>(null);
  const [customerId, setCustomerId] = useState<number | null>(null);
  const [channel, setChannel] = useState<'DIRECT' | 'AGENCY'>('DIRECT');
  const [partnerId, setPartnerId] = useState<number | null>(null);
  const [drafts, setDrafts] = useState<number[]>([]);
  const [quoteDate, setQuoteDate] = useState('');
  const [signDate, setSignDate] = useState('');
  const draftOptions = (policies.data ?? []).filter((p) => p.status === 'DRAFT' || p.status === 'PENDING_APPROVAL');
  const toggle = (list: number[], id: number) => (list.includes(id) ? list.filter((x) => x !== id) : [...list, id]);
  const ready = picked.length > 0 && planId !== null && (channel === 'DIRECT' || partnerId !== null);
  const run = () => planId !== null && simulate.mutate({
    propertyIds: picked, paymentPlanTemplateId: planId, customerId, channel, agencyPartnerId: channel === 'AGENCY' ? partnerId : null,
    draftPolicyIds: drafts, quoteDate: quoteDate || null, expectedSignDate: signDate || null,
  });

  return (
    <div className="grid gap-4 lg:grid-cols-[22rem_1fr]">
      <Card title={t('promotions.inputs')}>
        <div className="flex flex-col gap-3 text-sm">
          <fieldset>
            <legend className="mb-1 font-medium">{t('promotions.units', { count: picked.length, max: MAX_UNITS })}</legend>
            {units.isPending ? <Loading /> : units.isError ? <ErrorState error={units.error} /> : (
              <div className="max-h-48 overflow-auto rounded border border-line p-2">
                {units.data.items.map((u) => (
                  <label key={u.id} className="flex items-center gap-2">
                    <input type="checkbox" checked={picked.includes(u.id)} disabled={!picked.includes(u.id) && picked.length >= MAX_UNITS}
                      onChange={() => { setPicked(toggle(picked, u.id)); simulate.reset(); }} />
                    {u.propertyCode}
                  </label>
                ))}
              </div>
            )}
          </fieldset>
          <select aria-label={t('promotions.plan')} className={inputCls} value={planId ?? ''} onChange={(e) => { setPlanId(Number(e.target.value) || null); simulate.reset(); }}>
            <option value="">{t('promotions.pickPlan')}</option>
            {(plans.data ?? []).map((x) => <option key={x.id} value={x.id}>{x.planCode} – {x.planName} ({t(`plan.types.${x.planType}`, { defaultValue: x.planType })})</option>)}
          </select>
          <input type="search" aria-label={t('promotions.customerSearch')} placeholder={t('promotions.customerSearch')} className={inputCls} value={search}
            onChange={(e) => setSearch(e.target.value)} />
          <select aria-label={t('promotions.customer')} className={inputCls} value={customerId ?? ''} onChange={(e) => { setCustomerId(Number(e.target.value) || null); simulate.reset(); }}>
            <option value="">{t('promotions.noCustomer')}</option>
            {(customers.data ?? []).map((c) => <option key={c.id} value={c.id}>{c.customerCode} – {c.fullName}</option>)}
          </select>
          <select aria-label={t('promotions.channel')} className={inputCls} value={channel} onChange={(e) => { setChannel(e.target.value as 'DIRECT' | 'AGENCY'); simulate.reset(); }}>
            <option value="DIRECT">{t('promotions.channelDirect')}</option>
            <option value="AGENCY">{t('promotions.channelAgency')}</option>
          </select>
          {channel === 'AGENCY' && (
            <select aria-label={t('promotions.partner')} className={inputCls} value={partnerId ?? ''} onChange={(e) => { setPartnerId(Number(e.target.value) || null); simulate.reset(); }}>
              <option value="">{t('promotions.pickPartner')}</option>
              {(partners.data?.items ?? []).map((p) => <option key={p.id} value={p.id}>{p.partnerCode} – {p.partnerName}</option>)}
            </select>
          )}
          <DateField label={t('promotions.quoteDate')} value={quoteDate} onChange={(e) => { setQuoteDate(e.target.value); simulate.reset(); }} />
          <DateField label={t('promotions.signDate')} value={signDate} onChange={(e) => { setSignDate(e.target.value); simulate.reset(); }} />
          {draftOptions.length > 0 && (
            <fieldset>
              <legend className="mb-1 font-medium">{t('promotions.drafts')}</legend>
              {draftOptions.map((p) => (
                <label key={p.id} className="flex items-center gap-2">
                  <input type="checkbox" checked={drafts.includes(p.id)} onChange={() => { setDrafts(toggle(drafts, p.id)); simulate.reset(); }} />
                  {p.policyCode} v{p.versionNo} – {p.policyName}
                </label>
              ))}
            </fieldset>
          )}
          <Button variant="primary" disabled={!ready} loading={simulate.isPending} onClick={run}>{t('promotions.run')}</Button>
          <p className="text-xs text-ink-muted">{t('promotions.readOnly')}</p>
        </div>
      </Card>
      <div className="flex min-w-0 flex-col gap-4">
        {simulate.isError && <ErrorState error={simulate.error} />}
        {simulate.data ? <SimulationResult r={simulate.data} codes={Object.fromEntries((units.data?.items ?? []).map((u) => [u.id, u.propertyCode]))} />
          : <EmptyState>{t('promotions.resultHint')}</EmptyState>}
      </div>
    </div>
  );
}

function SimulationResult({ r, codes }: { r: PromotionSimulation; codes: Record<number, string> }) {
  const { t } = useTranslation();
  return (
    <>
      <Card title={t('promotions.total', { count: r.units.length })}>
        <dl className="grid grid-cols-2 gap-x-4 gap-y-1 text-sm sm:grid-cols-4">
          <dt>{t('sal.price.list')}</dt><dd className="text-right">{formatVnd(r.listPriceExVat)}</dd>
          <dt>{t('sal.price.discount')}</dt><dd className="text-right">−{formatVnd(r.discountTotal)}</dd>
          <dt>{t('sal.price.net')}</dt><dd className="text-right">{formatVnd(r.netPriceExVat)}</dd>
          <dt className="font-semibold">{t('sal.price.total')}</dt><dd className="text-right font-semibold">{formatVnd(r.totalPrice)}</dd>
          <dt>{t('promotions.benefits')}</dt><dd className="text-right">{formatVnd(r.nonPriceBenefitTotal)}</dd>
        </dl>
        {r.warnings.map((w) => <p key={w} className="mt-1 text-xs text-warning">{w}</p>)}
        <p className="mt-2 text-xs text-ink-muted">{r.note}</p>
      </Card>
      {r.units.map((u) => (
        <Card key={u.propertyId} title={codes[u.propertyId] ?? `#${u.propertyId}`}>
          {u.pricing === null ? <p className="text-sm text-danger">{t(`errors.${u.errorCode}`, { defaultValue: u.error ?? u.errorCode ?? '' })}</p> : (
            <div className="flex flex-col gap-3">
              <dl className="grid grid-cols-2 gap-x-4 gap-y-1 text-sm sm:grid-cols-4">
                <dt>{t('sal.price.list')}</dt><dd className="text-right">{formatVnd(u.pricing.priceExVat)}</dd>
                <dt>{t('sal.price.discount')}</dt><dd className="text-right">−{formatVnd(u.pricing.discountTotal)} ({u.pricing.discountPctOfList}%)</dd>
                <dt>{t('sal.price.net')}</dt><dd className="text-right">{formatVnd(u.pricing.netPriceExVat)}</dd>
                <dt>{t('sal.price.vat')}</dt><dd className="text-right">{formatVnd(u.pricing.vatAmount)}</dd>
                <dt>{t('sal.price.fund')}</dt><dd className="text-right">{formatVnd(u.pricing.maintenanceFee)}</dd>
                <dt className="font-semibold">{t('sal.price.total')}</dt><dd className="text-right font-semibold">{formatVnd(u.pricing.totalPrice)}</dd>
              </dl>
              {u.pricing.exceedsMaxTotal && (
                <p className="text-sm text-warning">{t('promotions.exceedsMax', { pct: u.pricing.maxTotalDiscountPct, role: t(`sal.level.${u.pricing.exceedApproverRole}`, { defaultValue: u.pricing.exceedApproverRole ?? '' }) })}</p>
              )}
              {u.discountApproval?.requiresApproval && (
                <p className="text-sm text-warning">{t('sal.quotation.needsApproval', { role: t(`sal.level.${u.discountApproval.approverRole}`) })}</p>
              )}
              {u.discountApproval?.exceedsLimit && <p className="text-sm text-danger">{t('promotions.exceedsLimit')}</p>}
              <PromotionLines lines={u.pricing.policies} />
              <details className="text-sm">
                <summary className="cursor-pointer text-ink-muted">{t('promotions.schedule')}</summary>
                <table className="mt-1 w-full">
                  <tbody>
                    {u.pricing.schedule.map((i) => (
                      <tr key={i.seqNo} className="border-t border-line">
                        <td className="py-1 pr-2">{i.seqNo}. {i.lineName}</td>
                        <td className="py-1 pr-2 text-right">{formatVnd(i.amountDue)}</td>
                        <td className="py-1 text-ink-muted">{i.dueDate ?? t(`plan.triggers.${i.triggerType}`, { defaultValue: i.triggerType })}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </details>
            </div>
          )}
        </Card>
      ))}
    </>
  );
}

function Usage({ projectId }: { projectId: number }) {
  const { t } = useTranslation();
  const [from, setFrom] = useState('');
  const [to, setTo] = useState('');
  const q = usePromotionUsage(projectId, from, to);
  return (
    <Card title={t('promotions.usageTitle')}>
      <div className="mb-3 flex flex-wrap gap-3">
        <DateField label={t('promotions.from')} value={from} onChange={(e) => setFrom(e.target.value)} />
        <DateField label={t('promotions.to')} value={to} onChange={(e) => setTo(e.target.value)} />
      </div>
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : q.data.length === 0 ? (
        <EmptyState>{t('promotions.noUsage')}</EmptyState>
      ) : (
        <div className="overflow-x-auto">
          <table className="w-full text-sm">
            <thead className="text-left text-ink-muted">
              <tr>{['policy', 'reserved', 'confirmed', 'released', 'reservedAmount', 'confirmedAmount', 'remaining'].map((h) => (
                <th key={h} className="px-2 py-1 font-medium">{t(`promotions.col.${h}`)}</th>))}
              </tr>
            </thead>
            <tbody>
              {q.data.map((r) => (
                <tr key={r.policyCode} className="border-t border-line">
                  <td className="px-2 py-1"><div className="font-medium">{r.policyCode}</div><div className="text-xs text-ink-muted">{r.policyName}</div></td>
                  <td className="px-2 py-1 text-right">{formatNumber(r.reservedUnits)}</td>
                  <td className="px-2 py-1 text-right">{formatNumber(r.confirmedUnits)}</td>
                  <td className="px-2 py-1 text-right">{formatNumber(r.releasedUnits)}</td>
                  <td className="px-2 py-1 text-right">{formatVnd(r.reservedAmount)}</td>
                  <td className="px-2 py-1 text-right">{formatVnd(r.confirmedAmount)}</td>
                  <td className="px-2 py-1 text-right">
                    {remainingUnitsText(r.quota, r.remainingUnits) ?? '—'}
                    {r.remainingAmount !== null && <div className="text-xs text-ink-muted">{formatVnd(r.remainingAmount)}</div>}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      <p className="mt-2 text-xs text-ink-muted">{t('promotions.usageNote')}</p>
    </Card>
  );
}
