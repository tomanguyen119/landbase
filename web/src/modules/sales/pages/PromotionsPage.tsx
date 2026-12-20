import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  Button, Card, Checkbox, DataTable, DatePicker, EmptyState, ErrorState, Input, Loading, PageHeader, Select, Tabs, type DataColumn,
} from '../../../design-system';
import { formatNumber, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { type PromotionSimulation, type PromotionUsageRow, useAgencyPartnerOptions, useCustomerOptions, usePlanOptions, usePromotionPolicies, usePromotionProjects, usePromotionUnits, usePromotionUsage, useSimulatePromotions } from '../api';
import { remainingUnitsText } from '../promotions';
import { MoneyList } from '../components/MoneyList';
import { PromotionLines } from './PromotionLines';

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
      <PageHeader title={t('promotions.title')} description={t('promotions.subtitle')} toolbar={(
        <Select label={t('promotions.project')} hideLabel className="w-full sm:w-80" value={projectId ?? ''} onChange={(e) => setProjectId(Number(e.target.value) || null)}
          placeholder={t('promotions.pickProject')} options={(projects.data ?? []).map((p) => ({ value: String(p.id), label: `${p.projectCode} – ${p.projectName}` }))} />
      )} />
      <Tabs label={t('promotions.title')} value={tab} onChange={setTab}
        items={(['simulate', 'usage'] as const).map((x) => ({ id: x, label: t(`promotions.tab.${x}`) }))}>
        {projectId === null ? <EmptyState>{t('promotions.pickProjectHint')}</EmptyState>
          : tab === 'simulate' ? <Simulator key={projectId} projectId={projectId} /> : <Usage projectId={projectId} />}
      </Tabs>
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
              <div className="flex max-h-48 flex-col gap-1 overflow-auto rounded-md border border-line p-2 scrollbar-thin">
                {units.data.items.map((u) => (
                  <Checkbox key={u.id} label={u.propertyCode} checked={picked.includes(u.id)} disabled={!picked.includes(u.id) && picked.length >= MAX_UNITS}
                    onChange={() => { setPicked(toggle(picked, u.id)); simulate.reset(); }} />
                ))}
              </div>
            )}
          </fieldset>
          <Select label={t('promotions.plan')} value={planId ?? ''} onChange={(e) => { setPlanId(Number(e.target.value) || null); simulate.reset(); }}
            placeholder={t('promotions.pickPlan')}
            options={(plans.data ?? []).map((x) => ({ value: String(x.id), label: `${x.planCode} – ${x.planName} (${t(`plan.types.${x.planType}`, { defaultValue: x.planType })})` }))} />
          <Input type="search" label={t('promotions.customerSearch')} hideLabel placeholder={t('promotions.customerSearch')} value={search}
            onChange={(e) => setSearch(e.target.value)} />
          <Select label={t('promotions.customer')} value={customerId ?? ''} onChange={(e) => { setCustomerId(Number(e.target.value) || null); simulate.reset(); }}
            placeholder={t('promotions.noCustomer')} options={(customers.data ?? []).map((c) => ({ value: String(c.id), label: `${c.customerCode} – ${c.fullName}` }))} />
          <Select label={t('promotions.channel')} value={channel} onChange={(e) => { setChannel(e.target.value as 'DIRECT' | 'AGENCY'); simulate.reset(); }}
            options={[{ value: 'DIRECT', label: t('promotions.channelDirect') }, { value: 'AGENCY', label: t('promotions.channelAgency') }]} />
          {channel === 'AGENCY' && (
            <Select label={t('promotions.partner')} value={partnerId ?? ''} onChange={(e) => { setPartnerId(Number(e.target.value) || null); simulate.reset(); }}
              placeholder={t('promotions.pickPartner')} options={(partners.data?.items ?? []).map((p) => ({ value: String(p.id), label: `${p.partnerCode} – ${p.partnerName}` }))} />
          )}
          <DatePicker label={t('promotions.quoteDate')} value={quoteDate} onChange={(v) => { setQuoteDate(v); simulate.reset(); }} />
          <DatePicker label={t('promotions.signDate')} value={signDate} onChange={(v) => { setSignDate(v); simulate.reset(); }} />
          {draftOptions.length > 0 && (
            <fieldset className="flex flex-col gap-1">
              <legend className="mb-1 font-medium">{t('promotions.drafts')}</legend>
              {draftOptions.map((p) => (
                <Checkbox key={p.id} label={`${p.policyCode} v${p.versionNo} – ${p.policyName}`} checked={drafts.includes(p.id)}
                  onChange={() => { setDrafts(toggle(drafts, p.id)); simulate.reset(); }} />
              ))}
            </fieldset>
          )}
          <Button variant="primary" disabled={!ready} loading={simulate.isPending} onClick={run}>{t('promotions.run')}</Button>
          <p className="text-caption text-ink-muted">{t('promotions.readOnly')}</p>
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
        <MoneyList columns={2} rows={[
          { key: 'list', label: t('sal.price.list'), value: formatVnd(r.listPriceExVat) },
          { key: 'discount', label: t('sal.price.discount'), value: `−${formatVnd(r.discountTotal)}` },
          { key: 'net', label: t('sal.price.net'), value: formatVnd(r.netPriceExVat) },
          { key: 'total', label: t('sal.price.total'), value: formatVnd(r.totalPrice), strong: true },
          { key: 'benefits', label: t('promotions.benefits'), value: formatVnd(r.nonPriceBenefitTotal) },
        ]} />
        {r.warnings.map((w) => <p key={w} className="mt-1 text-caption text-warning-fg">{w}</p>)}
        <p className="mt-2 text-caption text-ink-muted">{r.note}</p>
      </Card>
      {r.units.map((u) => (
        <Card key={u.propertyId} title={codes[u.propertyId] ?? `#${u.propertyId}`}>
          {u.pricing === null ? <p className="text-sm text-danger-fg">{t(`errors.${u.errorCode}`, { defaultValue: u.error ?? u.errorCode ?? '' })}</p> : (
            <div className="flex flex-col gap-3">
              <MoneyList columns={2} rows={[
                { key: 'list', label: t('sal.price.list'), value: formatVnd(u.pricing.priceExVat) },
                { key: 'discount', label: t('sal.price.discount'), value: `−${formatVnd(u.pricing.discountTotal)} (${u.pricing.discountPctOfList}%)` },
                { key: 'net', label: t('sal.price.net'), value: formatVnd(u.pricing.netPriceExVat) },
                { key: 'vat', label: t('sal.price.vat'), value: formatVnd(u.pricing.vatAmount) },
                { key: 'fund', label: t('sal.price.fund'), value: formatVnd(u.pricing.maintenanceFee) },
                { key: 'total', label: t('sal.price.total'), value: formatVnd(u.pricing.totalPrice), strong: true },
              ]} />
              {u.pricing.exceedsMaxTotal && (
                <p className="text-sm text-warning-fg">{t('promotions.exceedsMax', { pct: u.pricing.maxTotalDiscountPct, role: t(`sal.level.${u.pricing.exceedApproverRole}`, { defaultValue: u.pricing.exceedApproverRole ?? '' }) })}</p>
              )}
              {u.discountApproval?.requiresApproval && (
                <p className="text-sm text-warning-fg">{t('sal.quotation.needsApproval', { role: t(`sal.level.${u.discountApproval.approverRole}`) })}</p>
              )}
              {u.discountApproval?.exceedsLimit && <p className="text-sm text-danger-fg">{t('promotions.exceedsLimit')}</p>}
              <PromotionLines lines={u.pricing.policies} />
              <details className="text-sm">
                <summary className="cursor-pointer rounded-sm text-ink-muted hover:text-ink focus-visible:outline focus-visible:outline-2 focus-visible:outline-focus">{t('promotions.schedule')}</summary>
                <table className="mt-1 w-full">
                  <tbody>
                    {u.pricing.schedule.map((i) => (
                      <tr key={i.seqNo} className="border-t border-line">
                        <td className="py-1 pr-2">{i.seqNo}. {i.lineName}</td>
                        <td className="num whitespace-nowrap py-1 pr-2 text-right">{formatVnd(i.amountDue)}</td>
                        <td className="num py-1 text-ink-muted">{i.dueDate ?? t(`plan.triggers.${i.triggerType}`, { defaultValue: i.triggerType })}</td>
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
  const columns: DataColumn<PromotionUsageRow>[] = [
    { key: 'policy', header: t('promotions.col.policy'), cell: (r) => <><div className="font-medium">{r.policyCode}</div><div className="text-caption text-ink-muted">{r.policyName}</div></> },
    { key: 'reserved', header: t('promotions.col.reserved'), numeric: true, cell: (r) => formatNumber(r.reservedUnits) },
    { key: 'confirmed', header: t('promotions.col.confirmed'), numeric: true, cell: (r) => formatNumber(r.confirmedUnits) },
    { key: 'released', header: t('promotions.col.released'), numeric: true, cell: (r) => formatNumber(r.releasedUnits) },
    { key: 'reservedAmount', header: t('promotions.col.reservedAmount'), numeric: true, cell: (r) => formatVnd(r.reservedAmount) },
    { key: 'confirmedAmount', header: t('promotions.col.confirmedAmount'), numeric: true, cell: (r) => formatVnd(r.confirmedAmount) },
    { key: 'remaining', header: t('promotions.col.remaining'), numeric: true, cell: (r) => (
      <>
        {remainingUnitsText(r.quota, r.remainingUnits) ?? '—'}
        {r.remainingAmount !== null && <div className="text-caption text-ink-muted">{formatVnd(r.remainingAmount)}</div>}
      </>
    ) },
  ];
  return (
    <Card title={t('promotions.usageTitle')} padding="none" footer={<p className="mr-auto text-caption text-ink-muted">{t('promotions.usageNote')}</p>}>
      <div className="flex flex-wrap gap-3 p-4">
        <DatePicker label={t('promotions.from')} value={from} onChange={setFrom} />
        <DatePicker label={t('promotions.to')} value={to} onChange={setTo} />
      </div>
      <DataTable caption={t('promotions.usageTitle')} columns={columns} rows={q.data ?? []} rowKey={(r) => r.policyCode} loading={q.isPending}
        error={q.isError ? q.error : undefined} onRetry={() => void q.refetch()} empty={t('promotions.noUsage')} />
    </Card>
  );
}
