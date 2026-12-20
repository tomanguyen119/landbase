import { Plus, UserPlus } from 'lucide-react';
import { useState } from 'react';
import { CustomFieldFilterBar } from '../../../domain-ui/CustomFieldFilterBar';
import { filterParams, type CustomFieldFilterState } from '../../../domain-ui/customFields';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import { Avatar, Button, Dialog, EmptyState, ErrorState, Field, Loading, PageHeader, cx } from '../../../design-system';
import { elapsedSince, formatDateTime, formatNumber } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { CatalogueSelect } from '../../../domain-ui/CatalogueSelect';
import { CATALOGUES, catalogueLabel, useCatalogue } from '../../../platform/catalogue/catalogue';
import { useCampaignOptions, useCreateLead, useLeads, useProjectOptions } from '../api';
import { CrmStatus, duplicateCandidates, inputCls } from './shared';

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
    <Dialog open title={t('crm.lead.create')} onClose={onClose}>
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
        <label className="flex flex-col gap-1 text-sm font-medium sm:col-span-2">
          {t('crm.lead.project')}
          <select className={inputCls} value={f.projectId} onChange={(e) => setF({ ...f, projectId: e.target.value })}>
            <option value="">{t('crm.lead.noProject')}</option>
            {(projects.data ?? []).map((p) => (
              <option key={p.id} value={p.id}>{p.projectCode} · {p.projectName}</option>
            ))}
          </select>
        </label>
        <Field label={t('crm.customer.fullName')} value={f.fullName} onChange={(e) => setF({ ...f, fullName: e.target.value })} required maxLength={255} />
        <CatalogueSelect typeCode={CATALOGUES.leadSource} label={t('crm.lead.source')} value={f.sourceChannel} onChange={(v) => setF({ ...f, sourceChannel: v })} required />
        {canCampaigns && (
          <label className="flex flex-col gap-1 text-sm font-medium sm:col-span-2">
            {t('crm.lead.campaign')}
            <select className={inputCls} value={f.campaignId} onChange={(e) => {
              const c = campaignChoices.find((x) => String(x.id) === e.target.value);
              setF({ ...f, campaignId: e.target.value, sourceChannel: c?.channel ?? f.sourceChannel });
            }}>
              <option value="">{t('crm.lead.noCampaign')}</option>
              {campaignChoices.map((c) => <option key={c.id} value={c.id}>{c.campaignCode} · {c.campaignName}</option>)}
            </select>
          </label>
        )}
        <Field label={t('crm.customer.phone')} value={f.phone} onChange={(e) => setF({ ...f, phone: e.target.value })} inputMode="tel" />
        <Field label={t('crm.customer.email')} type="email" value={f.email} onChange={(e) => setF({ ...f, email: e.target.value })} />
        <label className="flex flex-col gap-1 text-sm font-medium sm:col-span-2">
          {t('crm.lead.note')}
          <textarea className={`${inputCls} min-h-16`} maxLength={2000} value={f.note} onChange={(e) => setF({ ...f, note: e.target.value })} />
        </label>
        {m.isError && (
          <div className="sm:col-span-2">
            <ErrorState error={m.error} />
            {candidates && candidates.length > 0 && (
              <div className="mt-2 flex flex-col gap-1 text-sm">
                <span>{t('crm.duplicate.openLeads')}</span>
                {candidates.map((id) => <Link key={id} className="text-link underline" to={`/app/leads/${id}`}>#{id}</Link>)}
                <label className="flex items-center gap-2">
                  <input type="checkbox" checked={allowDuplicate} onChange={(e) => setAllowDuplicate(e.target.checked)} />
                  {t('crm.duplicate.createAnyway')}
                </label>
              </div>
            )}
          </div>
        )}
        <div className="flex justify-end gap-2 sm:col-span-2">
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
  const canCreate = useCan('crm.lead.create');
  const [creating, setCreating] = useState(false);
  const [status, setStatus] = useState('');
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const [cf, setCf] = useState<CustomFieldFilterState[]>([]);
  const q = useLeads({ status: status || undefined, search: search.trim() || undefined, page, pageSize: 50, ...filterParams(cf) });
  const sources = useCatalogue(CATALOGUES.leadSource);
  return (
    <>
      <PageHeader
        title={t('crm.lead.list')}
        actions={canCreate && (
          <Button variant="primary" onClick={() => setCreating(true)}>
            <Plus className="h-4 w-4" aria-hidden />
            {t('crm.lead.create')}
          </Button>
        )}
      />
      <div className="mb-3 flex flex-wrap items-end gap-2">
        <input type="search" aria-label={t('crm.lead.search')} placeholder={t('crm.lead.search')} className={`${inputCls} w-full sm:w-64`} value={search}
          onChange={(e) => { setSearch(e.target.value); setPage(1); }} />
        <select aria-label={t('crm.lead.status')} className={inputCls} value={status} onChange={(e) => { setStatus(e.target.value); setPage(1); }}>
          <option value="">{t('crm.lead.allStatuses')}</option>
          {STATUSES.map((s) => <option key={s} value={s}>{t(`crm.status.${s}`)}</option>)}
        </select>
      </div>
      <CustomFieldFilterBar entityType="LEAD" filters={cf} onChange={(f) => { setCf(f); setPage(1); }} />
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : q.data.items.length === 0 ? (
        <EmptyState icon={UserPlus} title={t('crm.lead.empty')} action={canCreate && <Button variant="primary" onClick={() => setCreating(true)}><Plus className="h-4 w-4" aria-hidden />{t('crm.lead.create')}</Button>} />
      ) : (
        <div className="lb-table-wrap lb-table-sticky">
          <ul className="divide-y divide-line sm:hidden">
            {q.data.items.map((l) => (
              <li key={l.id}>
                <Link to={`/app/leads/${l.id}`} className="flex items-center gap-3 px-4 py-3 transition-colors active:bg-surface-2">
                  <Avatar name={l.fullName} size="md" />
                  <span className="min-w-0 flex-1">
                    <span className="block truncate font-medium text-ink">{l.fullName}</span>
                    <span className="block truncate text-xs text-ink-muted tabular-nums">{l.leadCode} · {l.phoneMasked ?? l.emailMasked ?? '—'}</span>
                  </span>
                  <CrmStatus status={l.status} t={t} />
                </Link>
              </li>
            ))}
          </ul>
          <table className="hidden w-full text-sm sm:table">
            <thead className="text-left text-ink-muted">
              <tr>
                <th className="px-4 py-2.5">{t('crm.lead.code')}</th>
                <th className="px-4 py-2.5">{t('crm.customer.fullName')}</th>
                <th className="px-4 py-2.5">{t('crm.customer.phone')}</th>
                <th className="px-4 py-2.5">{t('crm.lead.source')}</th>
                <th className="px-4 py-2.5">{t('crm.lead.status')}</th>
                <th className="px-4 py-2.5">{t('crm.lead.firstContactDue')}</th>
              </tr>
            </thead>
            <tbody>
              {q.data.items.map((l) => (
                <tr key={l.id} className="border-t border-line">
                  <td className="px-4 py-2.5 font-mono">
                    <Link className="text-link underline-offset-2 hover:underline" to={`/app/leads/${l.id}`}>{l.leadCode}</Link>
                  </td>
                  <td className="px-4 py-2.5"><span className="flex items-center gap-2.5"><Avatar name={l.fullName} /><span className="font-medium text-ink">{l.fullName}</span></span></td>
                  <td className="px-4 py-2.5 font-mono">{l.phoneMasked ?? l.emailMasked ?? '—'}</td>
                  <td className="px-4 py-2.5">{catalogueLabel(sources.data, l.sourceChannel)}</td>
                  <td className="px-4 py-2.5"><CrmStatus status={l.status} t={t} /></td>
                  <td className="px-4 py-2.5"><DueCell due={l.firstContactDueAt} overdue={l.isOverdue} /></td>
                </tr>
              ))}
            </tbody>
          </table>
          <div className="flex items-center justify-between border-t border-line px-3 py-2 text-xs text-ink-muted">
            <span>{t('crm.total', { count: q.data.total, value: formatNumber(q.data.total) })}</span>
            <span className="flex gap-2">
              <Button disabled={page <= 1} onClick={() => setPage((p) => p - 1)}>‹</Button>
              <Button disabled={page * q.data.pageSize >= q.data.total} onClick={() => setPage((p) => p + 1)}>›</Button>
            </span>
          </div>
        </div>
      )}
      {creating && <CreateLeadDialog onClose={() => setCreating(false)} />}
    </>
  );
}

/**
 * First-contact deadline: the date in the normal ink, and only when it has passed a small dot with how long ago ("quá hạn 3 giờ") – amber in the
 * first day, red after – so a list of fresh leads does not read as a wall of red.
 */
function DueCell({ due, overdue }: { due: string | null; overdue: boolean }) {
  const { t } = useTranslation();
  if (!due) return <span className="text-ink-subtle">—</span>;
  const late = overdue ? elapsedSince(due) : null;
  return (
    <span className="flex flex-col leading-tight">
      <span className="tabular-nums text-ink-muted">{formatDateTime(due)}</span>
      {overdue && (
        <span className={cx('mt-0.5 inline-flex items-center gap-1.5 text-xs', late && late.hours >= 24 ? 'text-danger-fg' : 'text-warning-fg')}>
          <span aria-hidden className={cx('h-1.5 w-1.5 rounded-full', late && late.hours >= 24 ? 'bg-danger' : 'bg-warning')} />
          {late ? t('crm.lead.overdueFor', { time: late.text }) : t('crm.lead.overdue')}
        </span>
      )}
    </span>
  );
}
