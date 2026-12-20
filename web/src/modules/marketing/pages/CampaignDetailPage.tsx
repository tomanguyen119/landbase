import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useParams } from 'react-router';
import { Button, Card, ErrorState, Field, Loading, PageHeader } from '../../../design-system';
import { formatDate, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { CATALOGUES, catalogueLabel, useCatalogue } from '../../../platform/catalogue/catalogue';
import { businessToday, MktStatus } from './shared';
import { campaignActions, needsReason, useAddCost, useCampaign, useCampaignAction, useVoidCost } from '../api';
import { AiContextActions } from '../../../domain-ui/AiContextActions';
import { DateField } from '../../../design-system/DateInput';

/** One campaign: lead / cost figures, lifecycle, recorded costs (voided, never edited). */
export function CampaignDetailPage() {
  const { t } = useTranslation();
  const id = Number(useParams().id);
  const q = useCampaign(id);
  const manage = useCan('mkt.campaign.manage');
  const costOk = useCan('mkt.cost.manage');
  const act = useCampaignAction();
  const add = useAddCost();
  const voidCost = useVoidCost();
  const channels = useCatalogue(CATALOGUES.leadSource);
  const [cost, setCost] = useState({ costDate: businessToday(), amount: '', description: '', vendorName: '' });
  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const c = q.data;
  const s = c.stats;
  const pct = (v: number | null) => (v == null ? '–' : `${v.toLocaleString('vi-VN')} %`);
  const vnd = (v: number | null) => (v == null ? '–' : formatVnd(v));
  return (
    <>
      <PageHeader title={`${c.campaignCode} · ${c.campaignName}`} actions={
        <span className="flex gap-2">
          {campaignActions(c.status, manage).map((a) => (
            <Button key={a} variant={a === 'activate' ? 'primary' : undefined} loading={act.isPending} onClick={() => {
              const reason = needsReason(a) ? window.prompt(t('mkt.reasonAsk')) ?? '' : undefined;
              if (needsReason(a) && !reason?.trim()) return;
              act.mutate({ id: c.id, action: a, rowVersion: c.rowVersion, reason });
            }}>{t(`mkt.act.${a}`)}</Button>
          ))}
        </span>
      }>
        <span className="flex items-center gap-2 text-sm"><MktStatus status={c.status} t={t} />
          {catalogueLabel(channels.data, c.channel)} · {formatDate(c.startDate)}{c.endDate && ` – ${formatDate(c.endDate)}`}
          {c.utmCampaign && <span className="font-mono text-xs">utm: {c.utmCampaign}</span>}</span>
      </PageHeader>
      <AiContextActions entity={{ type: 'mkt.Campaign', id, label: `${c.campaignCode} – ${c.campaignName}` }} />
      {[act, add, voidCost].map((m, n) => m.isError && <div key={n} className="mb-3"><ErrorState error={m.error} /></div>)}
      {c.statusReason && <p className="mb-3 text-sm text-ink-muted">{t('mkt.reason')}: {c.statusReason}</p>}
      <div className="mb-4 grid grid-cols-2 gap-3 md:grid-cols-4">
        {([['mkt.cost', vnd(s.costTotal)], ['mkt.budget', vnd(c.plannedBudget)], ['mkt.budgetUsed', pct(s.budgetUsedPct)], ['mkt.leads', String(s.leads)],
          ['mkt.openLeads', String(s.openLeads)], ['mkt.converted', String(s.converted)], ['mkt.cpl', vnd(s.costPerLead)], ['mkt.cpa', vnd(s.costPerConversion)]] as const)
          .map(([k, v]) => (
            <div key={k} className="rounded border border-line p-3">
              <div className="text-xs text-ink-muted">{t(k)}</div><div className="mt-1 text-lg font-semibold tabular-nums">{v}</div>
            </div>
          ))}
      </div>
      <p className="mb-3 text-xs text-ink-muted">{t('mkt.figuresHint')}</p>
      <Card title={t('mkt.costs')}>
        {c.costs.length === 0 ? <p className="text-sm text-ink-muted">{t('mkt.noCosts')}</p> : (
          <table className="w-full text-sm">
            <thead><tr className="text-left text-ink-muted">
              <th>{t('mkt.costDate')}</th><th>{t('mkt.description')}</th><th>{t('mkt.vendor')}</th><th className="text-right">{t('mkt.amount')}</th>
              <th>{t('mkt.statusLabel')}</th><th />
            </tr></thead>
            <tbody>
              {c.costs.map((x) => (
                <tr key={x.id} className="border-t border-line">
                  <td>{formatDate(x.costDate)}</td><td>{x.description}</td><td>{x.vendorName ?? '–'}</td>
                  <td className="text-right tabular-nums">{formatVnd(x.amount)}</td>
                  <td><MktStatus status={x.status} t={t} />{x.voidReason && <span className="ml-1 text-xs text-ink-muted">{x.voidReason}</span>}</td>
                  <td>{costOk && x.status === 'RECORDED' && (
                    <Button onClick={() => {
                      const reason = window.prompt(t('mkt.reasonAsk')) ?? '';
                      if (reason.trim()) voidCost.mutate({ costId: x.id, reason });
                    }}>{t('mkt.voidCost')}</Button>
                  )}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        {costOk && ['ACTIVE', 'PAUSED', 'ENDED'].includes(c.status) && (
          <form className="mt-3 flex flex-wrap items-end gap-2" onSubmit={(e) => {
            e.preventDefault();
            add.mutate({ id: c.id, costDate: cost.costDate, amount: Number(cost.amount), description: cost.description, vendorName: cost.vendorName || undefined },
              { onSuccess: () => setCost({ ...cost, amount: '', description: '', vendorName: '' }) });
          }}>
            <DateField label={t('mkt.costDate')} required value={cost.costDate} max={businessToday()} onChange={(e) => setCost({ ...cost, costDate: e.target.value })} />
            <Field label={t('mkt.amount')} type="number" min={1} step={1} required value={cost.amount} onChange={(e) => setCost({ ...cost, amount: e.target.value })} />
            <Field label={t('mkt.description')} required value={cost.description} onChange={(e) => setCost({ ...cost, description: e.target.value })} />
            <Field label={t('mkt.vendor')} value={cost.vendorName} onChange={(e) => setCost({ ...cost, vendorName: e.target.value })} />
            <Button type="submit" loading={add.isPending}>{t('mkt.addCost')}</Button>
          </form>
        )}
      </Card>
    </>
  );
}
