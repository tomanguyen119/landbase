import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useParams } from 'react-router';
import {
  Button, Card, DataTable, DatePicker, ErrorState, Input, Loading, PageHeader, useConfirm, useToast, type DataColumn,
} from '../../../design-system';
import { formatDate, formatNumber, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { CATALOGUES, catalogueLabel, useCatalogue } from '../../../platform/catalogue/catalogue';
import { businessToday, MetricTile, MktStatus } from './shared';
import { campaignActions, needsReason, useAddCost, useCampaign, useCampaignAction, useVoidCost, type CampaignCost } from '../api';
import { AiContextActions } from '../../../domain-ui/AiContextActions';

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
  const { prompt } = useConfirm();
  const toast = useToast();
  const [cost, setCost] = useState({ costDate: businessToday(), amount: '', description: '', vendorName: '' });
  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const c = q.data;
  const s = c.stats;
  const pct = (v: number | null) => (v == null ? '–' : `${formatNumber(v)} %`);
  const vnd = (v: number | null) => (v == null ? '–' : formatVnd(v));
  const columns: DataColumn<CampaignCost>[] = [
    { key: 'date', header: t('mkt.costDate'), numeric: true, cell: (x) => formatDate(x.costDate) },
    { key: 'description', header: t('mkt.description'), cell: (x) => <span className="text-ink">{x.description}</span> },
    { key: 'vendor', header: t('mkt.vendor'), cell: (x) => x.vendorName ?? '–' },
    { key: 'amount', header: t('mkt.amount'), numeric: true, cell: (x) => formatVnd(x.amount) },
    { key: 'status', header: t('mkt.statusLabel'), cell: (x) => (
      <span className="flex flex-wrap items-center gap-1.5"><MktStatus status={x.status} t={t} />{x.voidReason && <span className="text-caption text-ink-muted">{x.voidReason}</span>}</span>
    ) },
    { key: 'actions', header: <span className="sr-only">{t('mkt.voidCost')}</span>, align: 'right', cell: (x) => costOk && x.status === 'RECORDED' && (
      <Button size="sm" variant="ghost" onClick={async () => {
        const reason = await prompt({ title: t('mkt.voidCost'), label: t('mkt.reasonAsk'), tone: 'danger', confirmLabel: t('mkt.voidCost') });
        if (reason?.trim()) voidCost.mutate({ costId: x.id, reason }, { onSuccess: () => toast.show({ tone: 'success', title: t('mkt.costVoided') }) });
      }}>{t('mkt.voidCost')}</Button>
    ) },
  ];
  return (
    <>
      <PageHeader title={`${c.campaignCode} · ${c.campaignName}`} actions={
        <span className="flex flex-wrap gap-2">
          {campaignActions(c.status, manage).map((a) => (
            <Button key={a} variant={a === 'activate' ? 'primary' : undefined} loading={act.isPending} onClick={async () => {
              const reason = needsReason(a) ? (await prompt({ title: t(`mkt.act.${a}`), label: t('mkt.reasonAsk'), confirmLabel: t(`mkt.act.${a}`),
                tone: a === 'cancel' ? 'danger' : 'default' })) ?? '' : undefined;
              if (needsReason(a) && !reason?.trim()) return;
              act.mutate({ id: c.id, action: a, rowVersion: c.rowVersion, reason },
                { onSuccess: () => toast.show({ tone: 'success', title: t('mkt.actDone', { action: t(`mkt.act.${a}`) }) }) });
            }}>{t(`mkt.act.${a}`)}</Button>
          ))}
        </span>
      }>
        <span className="flex flex-wrap items-center gap-2 text-sm"><MktStatus status={c.status} t={t} />
          {catalogueLabel(channels.data, c.channel)} · <span className="num">{formatDate(c.startDate)}{c.endDate && ` – ${formatDate(c.endDate)}`}</span>
          {c.utmCampaign && <span className="num rounded-sm bg-surface-2 px-1.5 text-caption">utm: {c.utmCampaign}</span>}</span>
      </PageHeader>
      <AiContextActions entity={{ type: 'mkt.Campaign', id, label: `${c.campaignCode} – ${c.campaignName}` }} />
      {[act, add, voidCost].map((m, n) => m.isError && <div key={n} className="mb-3"><ErrorState error={m.error} /></div>)}
      {c.statusReason && <p className="mb-3 text-sm text-ink-muted">{t('mkt.reason')}: {c.statusReason}</p>}
      <section aria-label={t('mkt.figures')} className="mb-2 grid grid-cols-2 gap-3 md:grid-cols-4">
        {([['mkt.cost', vnd(s.costTotal)], ['mkt.budget', vnd(c.plannedBudget)], ['mkt.budgetUsed', pct(s.budgetUsedPct)], ['mkt.leads', formatNumber(s.leads)],
          ['mkt.openLeads', formatNumber(s.openLeads)], ['mkt.converted', formatNumber(s.converted)], ['mkt.cpl', vnd(s.costPerLead)], ['mkt.cpa', vnd(s.costPerConversion)]] as const)
          .map(([k, v]) => <MetricTile key={k} label={t(k)} value={v} />)}
      </section>
      <p className="mb-4 text-caption text-ink-muted">{t('mkt.figuresHint')}</p>
      <Card title={t('mkt.costs')} padding="none">
        <DataTable caption={t('mkt.costs')} columns={columns} rows={c.costs} rowKey={(x) => x.id} empty={t('mkt.noCosts')} />
        {costOk && ['ACTIVE', 'PAUSED', 'ENDED'].includes(c.status) && (
          <form className="flex flex-wrap items-end gap-2 border-t border-line p-4" onSubmit={(e) => {
            e.preventDefault();
            add.mutate({ id: c.id, costDate: cost.costDate, amount: Number(cost.amount), description: cost.description, vendorName: cost.vendorName || undefined },
              { onSuccess: () => { setCost({ ...cost, amount: '', description: '', vendorName: '' }); toast.show({ tone: 'success', title: t('mkt.costAdded') }); } });
          }}>
            <DatePicker label={t('mkt.costDate')} className="w-full sm:w-44" required value={cost.costDate} max={businessToday()} hint=""
              onChange={(costDate) => setCost({ ...cost, costDate })} />
            <Input label={t('mkt.amount')} className="w-full sm:w-44" type="number" min={1} step={1} required numeric value={cost.amount}
              onChange={(e) => setCost({ ...cost, amount: e.target.value })} />
            <Input label={t('mkt.description')} className="w-full sm:w-64" required value={cost.description} onChange={(e) => setCost({ ...cost, description: e.target.value })} />
            <Input label={t('mkt.vendor')} className="w-full sm:w-48" value={cost.vendorName} onChange={(e) => setCost({ ...cost, vendorName: e.target.value })} />
            <Button type="submit" loading={add.isPending}>{t('mkt.addCost')}</Button>
          </form>
        )}
      </Card>
    </>
  );
}
