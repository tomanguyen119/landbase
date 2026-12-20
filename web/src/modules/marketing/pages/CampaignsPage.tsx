import { Plus } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import {
  Button, Card, DataTable, DatePicker, Dialog, ErrorState, FilterBar, Input, PageHeader, Select, type DataColumn,
} from '../../../design-system';
import { formatDate, formatNumber, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { CatalogueSelect } from '../../../domain-ui/CatalogueSelect';
import { CATALOGUES, catalogueLabel, useCatalogue } from '../../../platform/catalogue/catalogue';
import { businessToday, MktStatus } from './shared';
import { CAMPAIGN_STATUSES, useCampaigns, useCreateCampaign, useProjectOptions, type Campaign } from '../api';

/** Marketing campaigns (M07 slice 1, ADR-026): leads and recorded cost per campaign; costs are management figures, not accounting entries. */
export function CampaignsPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const manage = useCan('mkt.campaign.manage');
  const [status, setStatus] = useState('');
  const [channel, setChannel] = useState('');
  const [q, setQ] = useState('');
  const list = useCampaigns({ status: status || undefined, channel: channel || undefined, q: q || undefined });
  const channels = useCatalogue(CATALOGUES.leadSource);
  const [open, setOpen] = useState(false);
  const columns: DataColumn<Campaign>[] = [
    { key: 'code', header: t('mkt.code'), cell: (c) => <Link className="num text-primary hover:underline" to={`/app/campaigns/${c.id}`}>{c.campaignCode}</Link> },
    { key: 'name', header: t('mkt.name'), cell: (c) => <span className="text-ink">{c.campaignName}</span> },
    { key: 'channel', header: t('mkt.channel'), cell: (c) => catalogueLabel(channels.data, c.channel) },
    { key: 'period', header: t('mkt.period'), cell: (c) => <span className="num whitespace-nowrap">{formatDate(c.startDate)}{c.endDate && ` – ${formatDate(c.endDate)}`}</span> },
    { key: 'cost', header: t('mkt.cost'), numeric: true, cell: (c) => formatVnd(c.stats.costTotal) },
    { key: 'leads', header: t('mkt.leads'), numeric: true, cell: (c) => formatNumber(c.stats.leads) },
    { key: 'cpl', header: t('mkt.cpl'), numeric: true, cell: (c) => (c.stats.costPerLead == null ? '–' : formatVnd(c.stats.costPerLead)) },
    { key: 'status', header: t('mkt.statusLabel'), cell: (c) => <MktStatus status={c.status} t={t} /> },
  ];
  const active = [
    ...(status ? [{ key: 'status', label: t(`mkt.status.${status}`), onRemove: () => setStatus('') }] : []),
    ...(channel ? [{ key: 'channel', label: catalogueLabel(channels.data, channel), onRemove: () => setChannel('') }] : []),
  ];
  return (
    <>
      <PageHeader title={t('mkt.title')} description={t('mkt.hint')}
        actions={manage && <Button variant="primary" icon={<Plus className="h-4 w-4" aria-hidden />} onClick={() => setOpen(true)}>{t('mkt.create')}</Button>} />
      <FilterBar className="mb-3" search={q} onSearch={setQ} searchLabel={t('mkt.search')} resultCount={list.data?.total ?? null} active={active}
        onClearAll={active.length > 1 ? () => { setStatus(''); setChannel(''); } : undefined}>
        <Select label={t('mkt.statusLabel')} hideLabel className="w-full sm:w-44" value={status} onChange={(e) => setStatus(e.target.value)}
          placeholder={t('mkt.allStatuses')} options={CAMPAIGN_STATUSES.map((s) => ({ value: s, label: t(`mkt.status.${s}`) }))} />
        <Select label={t('mkt.channel')} hideLabel className="w-full sm:w-44" value={channel} onChange={(e) => setChannel(e.target.value)}
          placeholder={t('mkt.allChannels')} options={(channels.data ?? []).map((c) => ({ value: c.code, label: c.label }))} />
      </FilterBar>
      <Card padding="none">
        {list.isError ? <div className="p-4"><ErrorState error={list.error} onRetry={() => void list.refetch()} /></div> : (
          <DataTable caption={t('mkt.title')} columns={columns} rows={list.data?.items ?? []} rowKey={(c) => c.id} loading={list.isPending}
            onRowClick={(c) => navigate(`/app/campaigns/${c.id}`)} rowLabel={(c) => `${c.campaignCode} · ${c.campaignName}`} empty={t('mkt.empty')} />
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
    <Dialog open title={t('mkt.create')} onClose={onClose} size="lg">
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        m.mutate({ projectId: v.projectId ? Number(v.projectId) : undefined, campaignCode: v.campaignCode, campaignName: v.campaignName, channel: v.channel,
          utmCampaign: v.utmCampaign || undefined, startDate: v.startDate, endDate: v.endDate || undefined,
          plannedBudget: v.plannedBudget ? Number(v.plannedBudget) : undefined, note: v.note || undefined }, { onSuccess: onClose });
      }}>
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
          <Input label={t('mkt.code')} required {...f('campaignCode')} />
          <Input label={t('mkt.utm')} {...f('utmCampaign')} />
        </div>
        <Input label={t('mkt.name')} required {...f('campaignName')} />
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
          <CatalogueSelect typeCode={CATALOGUES.leadSource} label={t('mkt.channel')} className="flex flex-col gap-1 text-sm font-medium" value={v.channel}
            onChange={(channel) => setV({ ...v, channel })} required />
          <Select label={t('mkt.project')} {...f('projectId')} placeholder={t('mkt.noProject')}
            options={(projects.data?.items ?? []).map((p) => ({ value: String(p.id), label: `${p.projectCode} · ${p.projectName}` }))} />
          <DatePicker label={t('mkt.start')} required value={v.startDate} onChange={(startDate) => setV({ ...v, startDate })} />
          <DatePicker label={t('mkt.end')} value={v.endDate} onChange={(endDate) => setV({ ...v, endDate })} />
        </div>
        <Input label={t('mkt.budget')} type="number" min={0} numeric suffix="₫" hint={t('mkt.budgetHint')} {...f('plannedBudget')} />
        <Input label={t('mkt.note')} {...f('note')} />
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending}>{t('mkt.create')}</Button>
        </div>
      </form>
    </Dialog>
  );
}
