import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Button, Card, Dialog, EmptyState, ErrorState, Field, Loading, PageHeader } from '../../../design-system';
import { formatDate, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { CatalogueSelect } from '../../../domain-ui/CatalogueSelect';
import { CATALOGUES, catalogueLabel, useCatalogue } from '../../../platform/catalogue/catalogue';
import { businessToday, inputCls, MktStatus } from './shared';
import { CAMPAIGN_STATUSES, useCampaigns, useCreateCampaign, useProjectOptions } from '../api';
import { DateField } from '../../../design-system/DateInput';

/** Marketing campaigns (M07 slice 1, ADR-026): leads and recorded cost per campaign; costs are management figures, not accounting entries. */
export function CampaignsPage() {
  const { t } = useTranslation();
  const manage = useCan('mkt.campaign.manage');
  const [status, setStatus] = useState('');
  const [channel, setChannel] = useState('');
  const [q, setQ] = useState('');
  const list = useCampaigns({ status: status || undefined, channel: channel || undefined, q: q || undefined });
  const channels = useCatalogue(CATALOGUES.leadSource);
  const [open, setOpen] = useState(false);
  return (
    <>
      <PageHeader title={t('mkt.title')} actions={manage && <Button variant="primary" onClick={() => setOpen(true)}>{t('mkt.create')}</Button>} />
      <p className="mb-3 text-sm text-ink-muted">{t('mkt.hint')}</p>
      <Card>
        <div className="mb-3 flex flex-wrap gap-2">
          <input aria-label={t('mkt.search')} placeholder={t('mkt.search')} className={inputCls} value={q} onChange={(e) => setQ(e.target.value)} />
          <select aria-label={t('mkt.statusLabel')} className={inputCls} value={status} onChange={(e) => setStatus(e.target.value)}>
            <option value="">{t('mkt.allStatuses')}</option>
            {CAMPAIGN_STATUSES.map((s) => <option key={s} value={s}>{t(`mkt.status.${s}`)}</option>)}
          </select>
          <select aria-label={t('mkt.channel')} className={inputCls} value={channel} onChange={(e) => setChannel(e.target.value)}>
            <option value="">{t('mkt.allChannels')}</option>
            {(channels.data ?? []).map((c) => <option key={c.code} value={c.code}>{c.label}</option>)}
          </select>
        </div>
        {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} /> : list.data.items.length === 0 ? (
          <EmptyState>{t('mkt.empty')}</EmptyState>
        ) : (
          <table className="w-full text-sm">
            <thead><tr className="text-left text-ink-muted">
              <th>{t('mkt.code')}</th><th>{t('mkt.name')}</th><th>{t('mkt.channel')}</th><th>{t('mkt.period')}</th><th className="text-right">{t('mkt.cost')}</th>
              <th className="text-right">{t('mkt.leads')}</th><th className="text-right">{t('mkt.cpl')}</th><th>{t('mkt.statusLabel')}</th>
            </tr></thead>
            <tbody>
              {list.data.items.map((c) => (
                <tr key={c.id} className="border-t border-line">
                  <td><Link className="font-mono text-primary hover:underline" to={`/app/campaigns/${c.id}`}>{c.campaignCode}</Link></td>
                  <td>{c.campaignName}</td><td>{catalogueLabel(channels.data, c.channel)}</td>
                  <td>{formatDate(c.startDate)}{c.endDate && ` – ${formatDate(c.endDate)}`}</td>
                  <td className="text-right tabular-nums">{formatVnd(c.stats.costTotal)}</td>
                  <td className="text-right tabular-nums">{c.stats.leads}</td>
                  <td className="text-right tabular-nums">{c.stats.costPerLead == null ? '–' : formatVnd(c.stats.costPerLead)}</td>
                  <td><MktStatus status={c.status} t={t} /></td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </Card>
      {open && <CampaignDialog onClose={() => setOpen(false)} />}
    </>
  );
}

function CampaignDialog({ onClose }: { onClose: () => void }) {
  const { t } = useTranslation();
  const projects = useProjectOptions();
  const m = useCreateCampaign();
  const [v, setV] = useState({ projectId: '', campaignCode: '', campaignName: '', channel: 'FACEBOOK', utmCampaign: '', startDate: businessToday(),
    endDate: '', plannedBudget: '', note: '' });
  const f = (k: keyof typeof v) => ({ value: v[k], onChange: (e: React.ChangeEvent<HTMLInputElement | HTMLSelectElement>) => setV({ ...v, [k]: e.target.value }) });
  return (
    <Dialog open title={t('mkt.create')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        m.mutate({ projectId: v.projectId ? Number(v.projectId) : undefined, campaignCode: v.campaignCode, campaignName: v.campaignName, channel: v.channel,
          utmCampaign: v.utmCampaign || undefined, startDate: v.startDate, endDate: v.endDate || undefined,
          plannedBudget: v.plannedBudget ? Number(v.plannedBudget) : undefined, note: v.note || undefined }, { onSuccess: onClose });
      }}>
        <div className="grid grid-cols-2 gap-3">
          <Field label={t('mkt.code')} required {...f('campaignCode')} />
          <Field label={t('mkt.utm')} {...f('utmCampaign')} />
        </div>
        <Field label={t('mkt.name')} required {...f('campaignName')} />
        <div className="grid grid-cols-2 gap-3">
          <CatalogueSelect typeCode={CATALOGUES.leadSource} label={t('mkt.channel')} className="grid gap-1 text-sm" value={v.channel}
            onChange={(channel) => setV({ ...v, channel })} required />
          <label className="text-sm"><span className="mb-1 block">{t('mkt.project')}</span>
            <select className={`${inputCls} w-full`} {...f('projectId')}>
              <option value="">{t('mkt.noProject')}</option>
              {projects.data?.items.map((p) => <option key={p.id} value={p.id}>{p.projectCode} · {p.projectName}</option>)}
            </select>
          </label>
          <DateField label={t('mkt.start')} required {...f('startDate')} />
          <DateField label={t('mkt.end')} {...f('endDate')} />
        </div>
        <Field label={t('mkt.budget')} type="number" min={0} {...f('plannedBudget')} />
        <Field label={t('mkt.note')} {...f('note')} />
        <p className="text-xs text-ink-muted">{t('mkt.budgetHint')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending}>{t('mkt.create')}</Button>
        </div>
      </form>
    </Dialog>
  );
}
