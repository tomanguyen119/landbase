import { Plus } from 'lucide-react';
import { useState } from 'react';
import { CustomFieldFilterBar } from '../../../domain-ui/CustomFieldFilterBar';
import { filterParams, type CustomFieldFilterState } from '../../../domain-ui/customFields';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import {
  Badge, Button, Card, Checkbox, DataTable, Dialog, ErrorState, FilterBar, Input, PageHeader, Pagination, Select, Textarea, type DataColumn,
} from '../../../design-system';
import { formatDateTime } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { CatalogueSelect } from '../../../domain-ui/CatalogueSelect';
import { CATALOGUES, catalogueLabel, useCatalogue } from '../../../platform/catalogue/catalogue';
import { useCampaignOptions, useCreateLead, useLeads, useProjectOptions, type LeadListItem } from '../api';
import { CrmStatus, duplicateCandidates } from './shared';
import { PersonCell } from '../components/ContactCard';

const PAGE_SIZE = 50;
const STATUSES = ['NEW', 'CONTACTING', 'QUALIFIED', 'UNQUALIFIED', 'CONVERTED', 'DUPLICATE', 'LOST'] as const;

function CreateLeadDialog({ onClose }: { onClose: () => void }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const projects = useProjectOptions();
  const m = useCreateLead();
  const canCampaigns = useCan('mkt.campaign.view');
  const campaigns = useCampaignOptions(canCampaigns);
  const [f, setF] = useState({ projectId: '', fullName: '', phone: '', email: '', sourceChannel: 'WEBSITE', note: '', campaignId: '' });
  const campaignChoices = (campaigns.data ?? []).filter((c) => c.projectId == null || !f.projectId || String(c.projectId) === f.projectId);
  const [allowDuplicate, setAllowDuplicate] = useState(false);
  const candidates = duplicateCandidates(m.error);
  return (
    <Dialog open title={t('crm.lead.create')} onClose={onClose} size="lg">
      <form
        className="grid grid-cols-1 gap-3 sm:grid-cols-2"
        autoComplete="off"
        onSubmit={(e) => {
          e.preventDefault();
          m.mutate({
            projectId: f.projectId ? Number(f.projectId) : null, fullName: f.fullName.trim(), phone: f.phone.trim() || undefined,
            email: f.email.trim() || undefined, sourceChannel: f.sourceChannel, note: f.note.trim() || undefined, allowDuplicate,
            campaignId: f.campaignId ? Number(f.campaignId) : undefined,
          }, { onSuccess: (l) => navigate(`/app/leads/${l.id}`) });
        }}
      >
        <Select label={t('crm.lead.project')} className="sm:col-span-2" value={f.projectId} onChange={(e) => setF({ ...f, projectId: e.target.value })}
          placeholder={t('crm.lead.noProject')} options={(projects.data ?? []).map((p) => ({ value: String(p.id), label: `${p.projectCode} · ${p.projectName}` }))} />
        <Input label={t('crm.customer.fullName')} value={f.fullName} onChange={(e) => setF({ ...f, fullName: e.target.value })} required maxLength={255} />
        <CatalogueSelect typeCode={CATALOGUES.leadSource} label={t('crm.lead.source')} value={f.sourceChannel} onChange={(v) => setF({ ...f, sourceChannel: v })} required />
        {canCampaigns && (
          <Select label={t('crm.lead.campaign')} className="sm:col-span-2" value={f.campaignId} onChange={(e) => {
            const c = campaignChoices.find((x) => String(x.id) === e.target.value);
            setF({ ...f, campaignId: e.target.value, sourceChannel: c?.channel ?? f.sourceChannel });
          }} placeholder={t('crm.lead.noCampaign')} options={campaignChoices.map((c) => ({ value: String(c.id), label: `${c.campaignCode} · ${c.campaignName}` }))} />
        )}
        <Input label={t('crm.customer.phone')} value={f.phone} onChange={(e) => setF({ ...f, phone: e.target.value })} inputMode="tel" />
        <Input label={t('crm.customer.email')} type="email" value={f.email} onChange={(e) => setF({ ...f, email: e.target.value })} />
        <Textarea label={t('crm.lead.note')} className="sm:col-span-2" maxLength={2000} value={f.note} onChange={(e) => setF({ ...f, note: e.target.value })} />
        {m.isError && (
          <div className="sm:col-span-2">
            <ErrorState error={m.error} />
            {candidates && candidates.length > 0 && (
              <div className="mt-2 flex flex-col gap-1 text-sm">
                <span>{t('crm.duplicate.openLeads')}</span>
                {candidates.map((id) => <Link key={id} className="num text-primary underline" to={`/app/leads/${id}`}>#{id}</Link>)}
                <Checkbox label={t('crm.duplicate.createAnyway')} checked={allowDuplicate} onChange={(e) => setAllowDuplicate(e.target.checked)} />
              </div>
            )}
          </div>
        )}
        <div className="flex flex-wrap justify-end gap-2 sm:col-span-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={!f.fullName.trim() || (!f.phone.trim() && !f.email.trim())}>
            {t('app.save')}
          </Button>
        </div>
      </form>
    </Dialog>
  );
}

export function LeadsPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const canCreate = useCan('crm.lead.create');
  const [creating, setCreating] = useState(false);
  const [status, setStatus] = useState('');
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const [cf, setCf] = useState<CustomFieldFilterState[]>([]);
  const q = useLeads({ status: status || undefined, search: search.trim() || undefined, page, pageSize: PAGE_SIZE, ...filterParams(cf) });
  const sources = useCatalogue(CATALOGUES.leadSource);
  const columns: DataColumn<LeadListItem>[] = [
    { key: 'code', header: t('crm.lead.code'), width: '8rem', cell: (l) => (
      <Link className="num text-primary underline-offset-2 hover:underline" to={`/app/leads/${l.id}`}>{l.leadCode}</Link>
    ) },
    { key: 'name', header: t('crm.customer.fullName'), cell: (l) => <PersonCell name={l.fullName} /> },
    { key: 'phone', header: t('crm.customer.phone'), cell: (l) => <span className="num">{l.phoneMasked ?? l.emailMasked ?? '—'}</span> },
    { key: 'source', header: t('crm.lead.source'), cell: (l) => catalogueLabel(sources.data, l.sourceChannel) },
    { key: 'status', header: t('crm.lead.status'), cell: (l) => <CrmStatus status={l.status} t={t} /> },
    { key: 'due', header: t('crm.lead.firstContactDue'), numeric: true, cell: (l) => (
      <span className="inline-flex items-center justify-end gap-1.5">
        {l.firstContactDueAt ? formatDateTime(l.firstContactDueAt) : '—'}
        {l.isOverdue && <Badge size="sm" tone="danger">{t('crm.lead.overdue')}</Badge>}
      </span>
    ) },
  ];
  const statusActive = status ? [{ key: 'status', label: t(`crm.status.${status}`), onRemove: () => { setStatus(''); setPage(1); } }] : [];
  return (
    <>
      <PageHeader
        title={t('crm.lead.list')}
        description={t('crm.lead.listHint')}
        actions={canCreate && (
          <Button variant="primary" icon={<Plus className="h-4 w-4" aria-hidden />} onClick={() => setCreating(true)}>
            {t('crm.lead.create')}
          </Button>
        )}
      />
      <div className="mb-3 flex flex-col gap-2">
        <FilterBar search={search} onSearch={(v) => { setSearch(v); setPage(1); }} searchLabel={t('crm.lead.search')} resultCount={q.data?.total ?? null}
          active={statusActive}>
          <Select label={t('crm.lead.status')} hideLabel className="w-full sm:w-48" value={status} onChange={(e) => { setStatus(e.target.value); setPage(1); }}
            placeholder={t('crm.lead.allStatuses')} options={STATUSES.map((s) => ({ value: s, label: t(`crm.status.${s}`) }))} />
        </FilterBar>
        <CustomFieldFilterBar entityType="LEAD" filters={cf} onChange={(f) => { setCf(f); setPage(1); }} />
      </div>
      <Card padding="none">
        {q.isError ? <div className="p-4"><ErrorState error={q.error} onRetry={() => void q.refetch()} /></div> : (
          <DataTable caption={t('crm.lead.list')} columns={columns} rows={q.data?.items ?? []} rowKey={(l) => l.id} loading={q.isPending}
            onRowClick={(l) => navigate(`/app/leads/${l.id}`)} rowLabel={(l) => `${l.leadCode} · ${l.fullName}`} empty={t('crm.lead.empty')} />
        )}
        {q.data && q.data.total > 0 && (
          <div className="border-t border-line px-3 py-2">
            <Pagination page={page} pageSize={q.data.pageSize || PAGE_SIZE} total={q.data.total} onPageChange={setPage} />
          </div>
        )}
      </Card>
      {creating && <CreateLeadDialog onClose={() => setCreating(false)} />}
    </>
  );
}
