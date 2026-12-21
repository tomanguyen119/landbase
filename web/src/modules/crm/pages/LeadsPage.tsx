import { BarChart3, Bookmark, FileSpreadsheet, FileText, FileUp, Info, KanbanSquare, List, Megaphone, Plus, RotateCcw, Trash2 } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useSearchParams } from 'react-router';
import {
  Avatar, Button, ButtonLink, Card, Checkbox, DateInput, Dialog, ErrorState, Input, MobileCardList, PageHeader, Popover, SearchInput, Select, Tabs,
  Textarea, Tooltip, controlCls, cx, useToast,
} from '../../../design-system';
import { useMediaQuery } from '../../../design-system/shell/useMediaQuery';
import { CustomFieldFilterBar } from '../../../domain-ui/CustomFieldFilterBar';
import { filterParams, type CustomFieldFilterState } from '../../../domain-ui/customFields';
import { UserPicker, useUserNames } from '../../../domain-ui/UserPicker';
import { CatalogueSelect } from '../../../domain-ui/CatalogueSelect';
import { CATALOGUES, catalogueLabel, useCatalogue } from '../../../platform/catalogue/catalogue';
import { formatDate } from '../../../platform/format';
import { http } from '../../../platform/http/client';
import { useCan } from '../../../platform/permissions/useCan';
import {
  LEAD_STATUSES, useCampaignOptions, useCreateLead, useLeadSummary, useLeads, useProjectOptions, type LeadListItem, type LeadSummary,
  type LeadSummaryParams, type Paged,
} from '../api';
import { LeadDrawer } from './LeadDrawer';
import { LeadKanban, type LeadBoardFilters } from './LeadKanban';
import { DueCell, LeadList, useLeadExporter } from './LeadList';
import { LeadReport, type LeadDrill } from './LeadReport';
import { CrmStatus, duplicateCandidates } from './shared';

function CreateLeadDialog({ onClose, onCreated }: { onClose: () => void; onCreated: (id: number) => void }) {
  const { t } = useTranslation();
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
          }, { onSuccess: (l) => onCreated(l.id) });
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
                {candidates.map((id) => <Link key={id} className="num text-link underline" to={`/app/leads/${id}`}>#{id}</Link>)}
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


type View = 'list' | 'kanban' | 'report';
const VIEWS: View[] = ['list', 'kanban', 'report'];
/** URL keys of the shared filters (one set for the three views, so a link or a refresh keeps what the user is looking at). */
const FILTER_KEYS = ['q', 'status', 'source', 'project', 'staff', 'campaign', 'from', 'to', 'overdue'] as const;
type FilterKey = (typeof FILTER_KEYS)[number];
type Filters = Partial<Record<FilterKey, string>>;
const SAVED_KEY = 'lb.leads.savedFilters';
type SavedFilter = { name: string; query: string };

function readSaved(): SavedFilter[] {
  try {
    const v = JSON.parse(localStorage.getItem(SAVED_KEY) ?? '[]') as SavedFilter[];
    return Array.isArray(v) ? v.filter((x) => typeof x?.name === 'string' && typeof x?.query === 'string') : [];
  } catch { return []; }
}

const num = (v: string | undefined) => (v && /^\d+$/.test(v) ? Number(v) : undefined);

/** GET /crm/leads parameters from the shared filters. */
export function listParams(f: Filters): Record<string, string | number | undefined> {
  return {
    search: f.q?.trim() || undefined, status: f.status || undefined, sourceChannel: f.source || undefined, projectId: num(f.project),
    assignedUserId: num(f.staff), campaignId: num(f.campaign), createdFrom: f.from || undefined, createdTo: f.to || undefined,
    overdue: f.overdue === '1' ? 'true' : undefined,
  };
}

/** GET /crm/leads/summary parameters: the summary takes project, source, staff, campaign and the created-date range (not status, text or overdue). */
export function summaryParams(f: Filters): LeadSummaryParams {
  return { projectId: num(f.project), sourceChannel: f.source || undefined, assignedUserId: num(f.staff), campaignId: num(f.campaign),
    from: f.from || undefined, to: f.to || undefined };
}

/** % change vs the previous period; null when there is nothing to compare with (no period, or the previous figure is 0). */
export function deltaPct(cur: number | null, prev: number | null | undefined): number | null {
  if (cur === null || prev === null || prev === undefined || prev === 0) return null;
  return Math.round(((cur - prev) / prev) * 1000) / 10;
}

type Kpi = { key: string; value: number | null; prev: number | null; unit?: '%'; tone: string };

/** The six KPI tiles, from the summary only (no client-side sampling). Rate = converted / total of the same cohort. */
export function leadKpis(s: LeadSummary | undefined): Kpi[] {
  if (s && typeof s.total !== 'number') s = undefined;
  const by = (m: Record<string, number> | undefined, k: string) => (m ? m[k] ?? 0 : null);
  const rate = (c: number | null, tot: number | null) => (c === null || !tot ? null : Math.round((c / tot) * 1000) / 10);
  const p = s?.previous ?? null;
  return [
    { key: 'total', value: s ? s.total : null, prev: p ? p.total : null, tone: 'bg-primary-soft text-primary' },
    { key: 'new', value: by(s?.byStatus, 'NEW'), prev: p ? by(p.byStatus, 'NEW') : null, tone: 'bg-info-soft text-info-fg' },
    { key: 'contacting', value: by(s?.byStatus, 'CONTACTING'), prev: p ? by(p.byStatus, 'CONTACTING') : null, tone: 'bg-warning-soft text-warning-fg' },
    { key: 'qualified', value: by(s?.byStatus, 'QUALIFIED'), prev: p ? by(p.byStatus, 'QUALIFIED') : null, tone: 'bg-accent-soft text-accent-fg' },
    { key: 'converted', value: by(s?.byStatus, 'CONVERTED'), prev: p ? by(p.byStatus, 'CONVERTED') : null, tone: 'bg-success-soft text-success-fg' },
    { key: 'rate', value: s ? rate(by(s.byStatus, 'CONVERTED'), s.total) : null, prev: p ? rate(by(p.byStatus, 'CONVERTED'), p.total) : null, unit: '%',
      tone: 'bg-success-soft text-success-fg' },
  ];
}

function KpiTiles({ params }: { params: LeadSummaryParams }) {
  const { t } = useTranslation();
  const q = useLeadSummary(params);
  const kpis = leadKpis(q.data);
  const hasPeriod = !!(params.from && params.to);
  return (
    <div className="mb-4">
      <div className="grid grid-cols-2 gap-3 md:grid-cols-3 xl:grid-cols-6" data-testid="lead-kpis">
        {kpis.map((k) => {
          const d = k.unit === '%' ? (k.value !== null && k.prev !== null ? Math.round((k.value - k.prev) * 10) / 10 : null) : deltaPct(k.value, k.prev);
          return (
            <div key={k.key} className="flex flex-col gap-1.5 rounded-xl border border-line bg-surface p-3 shadow-card">
              <div className="flex items-center justify-between gap-1">
                <span className="truncate text-caption font-medium text-ink-muted">{t(`crm.leadWs.kpi.${k.key}`)}</span>
                <Tooltip content={t(`crm.leadWs.kpi.${k.key}Formula`)}>
                  <button type="button" className="rounded text-ink-subtle hover:text-ink" aria-label={t(`crm.leadWs.kpi.${k.key}Formula`)}>
                    <Info className="h-3.5 w-3.5" aria-hidden />
                  </button>
                </Tooltip>
              </div>
              <div className={cx('font-display text-[1.6rem] font-semibold leading-none tracking-tight num', q.isPending && 'animate-pulse text-ink-subtle')}
                data-testid={`kpi-${k.key}`}>
                {q.isError ? '—' : k.value === null ? '…' : k.unit ? `${k.value.toLocaleString('vi-VN')} %` : k.value.toLocaleString('vi-VN')}
              </div>
              <div className="min-h-[1.25rem] text-caption">
                {hasPeriod && d !== null ? (
                  <span className={cx('inline-flex items-center rounded-full px-1.5 py-0.5 font-medium num', d === 0 ? 'bg-surface-2 text-ink-muted' : d > 0 ? 'bg-success-soft text-success-fg' : 'bg-danger-soft text-danger-fg')}>
                    {d > 0 ? '▲' : d < 0 ? '▼' : '•'} {Math.abs(d).toLocaleString('vi-VN')}{k.unit ? ' điểm %' : ' %'}
                  </span>
                ) : <span className="text-ink-subtle">{hasPeriod ? t('crm.leadWs.kpi.noPrev') : t('crm.leadWs.kpi.pickPeriod')}</span>}
                {hasPeriod && d !== null && <span className="ml-1 text-ink-subtle">{t('crm.leadWs.kpi.vsPrev')}</span>}
              </div>
            </div>
          );
        })}
      </div>
      {q.isError && <div className="mt-2"><ErrorState error={q.error} onRetry={() => void q.refetch()} /></div>}
      <p className="mt-1.5 text-caption text-ink-subtle">
        {t('crm.leadWs.kpi.scope')}{q.data?.previous ? ` ${t('crm.leadWs.kpi.prevRange', { from: formatDate(q.data.previous.from), to: formatDate(q.data.previous.to) })}` : ''}
      </p>
    </div>
  );
}

export function LeadsPage() {
  const { t } = useTranslation();
  const toast = useToast();
  const [sp, setSp] = useSearchParams();
  const canCreate = useCan('crm.lead.create');
  const canCampaigns = useCan('mkt.campaign.view');
  const [creating, setCreating] = useState(false);
  const [exporting, setExporting] = useState(false);
  const [saved, setSaved] = useState<SavedFilter[]>(readSaved);
  const [saveName, setSaveName] = useState('');
  const [cf, setCf] = useState<CustomFieldFilterState[]>([]);
  const view: View = VIEWS.includes(sp.get('view') as View) ? (sp.get('view') as View) : 'list';
  const f: Filters = Object.fromEntries(FILTER_KEYS.map((k) => [k, sp.get(k) ?? undefined]).filter(([, v]) => v)) as Filters;
  const openId = num(sp.get('lead') ?? undefined) ?? null;
  const [search, setSearch] = useState(f.q ?? '');
  const sources = useCatalogue(CATALOGUES.leadSource);
  const projects = useProjectOptions();
  const campaigns = useCampaignOptions(canCampaigns);
  const staffName = useUserNames([num(f.staff)]);
  const exporter = useLeadExporter();
  const narrow = useMediaQuery('(max-width: 767px)');

  const patch = (next: Partial<Record<FilterKey | 'view' | 'lead', string | undefined>>) => setSp((cur) => {
    const n = new URLSearchParams(cur);
    for (const [k, v] of Object.entries(next)) { if (v) n.set(k, v); else n.delete(k); }
    return n;
  }, { replace: true });
  const setF = (k: FilterKey, v: string | undefined) => patch({ [k]: v });
  const reset = () => { setSearch(''); setCf([]); setSp(view === 'list' ? new URLSearchParams() : new URLSearchParams({ view }), { replace: true }); };
  const open = (id: number) => patch({ lead: String(id) });
  const drill = (d: LeadDrill) => patch({
    view: 'list', status: d.status ?? f.status, source: d.sourceChannel ?? f.source,
    campaign: d.campaignId != null ? String(d.campaignId) : f.campaign, staff: d.assignedUserId != null ? String(d.assignedUserId) : f.staff,
  });

  const lp = { ...listParams(f), ...filterParams(cf) };
  const board: LeadBoardFilters = {
    projectId: num(f.project), sourceChannel: f.source, assignedUserId: num(f.staff), campaignId: num(f.campaign), search: f.q?.trim() || undefined,
    createdFrom: f.from, createdTo: f.to,
  };
  const chips = [
    f.q && { k: 'q' as const, label: `“${f.q}”` },
    f.status && { k: 'status' as const, label: t(`crm.status.${f.status}`) },
    f.source && { k: 'source' as const, label: catalogueLabel(sources.data, f.source) },
    f.project && { k: 'project' as const, label: projects.data?.find((p) => String(p.id) === f.project)?.projectCode ?? `#${f.project}` },
    f.campaign && { k: 'campaign' as const, label: campaigns.data?.find((c) => String(c.id) === f.campaign)?.campaignName ?? `#${f.campaign}` },
    f.staff && { k: 'staff' as const, label: staffName.data?.[Number(f.staff)] ?? `#${f.staff}` },
    f.from && { k: 'from' as const, label: `${t('crm.leadWs.filter.from')} ${formatDate(f.from)}` },
    f.to && { k: 'to' as const, label: `${t('crm.leadWs.filter.to')} ${formatDate(f.to)}` },
    f.overdue === '1' && { k: 'overdue' as const, label: t('crm.leadWs.filter.overdue') },
  ].filter((c): c is { k: FilterKey; label: string } => !!c);

  const exportAll = async () => {
    setExporting(true);
    try {
      const all: LeadListItem[] = [];
      for (let page = 1; page <= 10; page += 1) {
        const r = await http.get<Paged<LeadListItem>>('/crm/leads', { ...lp, page, pageSize: 200 });
        all.push(...r.items);
        if (all.length >= r.total || r.items.length === 0) {
          await exporter(all);
          if (r.total > all.length) toast.show({ tone: 'warning', title: t('crm.leadWs.exportCapped', { n: all.length, total: r.total }) });
          return;
        }
      }
      await exporter(all);
      toast.show({ tone: 'warning', title: t('crm.leadWs.exportCapped', { n: all.length, total: '2000+' }) });
    } catch (e) {
      toast.show({ tone: 'danger', title: e instanceof Error ? e.message : String(e) });
    } finally { setExporting(false); }
  };

  const saveCurrent = () => {
    const name = saveName.trim();
    if (!name) return;
    const query = new URLSearchParams(Object.entries(f) as [string, string][]).toString();
    const next = [...saved.filter((s) => s.name !== name), { name, query }];
    setSaved(next); localStorage.setItem(SAVED_KEY, JSON.stringify(next)); setSaveName('');
  };
  const applySaved = (s: SavedFilter) => {
    const n = new URLSearchParams(s.query);
    if (view !== 'list') n.set('view', view);
    setSearch(n.get('q') ?? '');
    setSp(n, { replace: true });
  };
  const dropSaved = (name: string) => { const next = saved.filter((s) => s.name !== name); setSaved(next); localStorage.setItem(SAVED_KEY, JSON.stringify(next)); };

  return (
    <>
      <PageHeader
        title={t('crm.leadWs.title')}
        description={t('crm.leadWs.description')}
        actions={(
          <>
            {canCreate && <Button variant="primary" icon={<Plus className="h-4 w-4" aria-hidden />} onClick={() => setCreating(true)}>{t('crm.leadWs.add')}</Button>}
            {canCampaigns && <ButtonLink to="/app/campaigns" icon={<Megaphone className="h-4 w-4" aria-hidden />}>{t('crm.leadWs.campaigns')}</ButtonLink>}
            <Tooltip content={t('crm.leadWs.importGap')}>
              <span><Button disabled icon={<FileUp className="h-4 w-4" aria-hidden />}>{t('crm.leadWs.importExcel')}</Button></span>
            </Tooltip>
            <Button icon={<FileSpreadsheet className="h-4 w-4" aria-hidden />} loading={exporting} onClick={() => void exportAll()}>{t('crm.leadWs.exportExcel')}</Button>
          </>
        )}
      />
      <Tabs label={t('crm.leadWs.title')} value={view} onChange={(v) => patch({ view: v === 'list' ? undefined : v })} className="mb-4"
        items={[
          { id: 'list', label: <span className="inline-flex items-center gap-1.5"><List className="h-4 w-4" aria-hidden />{t('crm.leadWs.view.list')}</span> },
          { id: 'kanban', label: <span className="inline-flex items-center gap-1.5"><KanbanSquare className="h-4 w-4" aria-hidden />{t('crm.leadWs.view.kanban')}</span> },
          { id: 'report', label: <span className="inline-flex items-center gap-1.5"><BarChart3 className="h-4 w-4" aria-hidden />{t('crm.leadWs.view.report')}</span> },
        ]} />

      {view !== 'report' && <KpiTiles params={summaryParams(f)} />}

      <Card className="mb-4" padding="sm">
        <div className="flex flex-wrap items-center gap-2" data-testid="lead-filters">
          <form className="min-w-[14rem] flex-1" role="search" onSubmit={(e) => { e.preventDefault(); setF('q', search.trim() || undefined); }}>
            <SearchInput value={search} onChange={(v) => { setSearch(v); if (!v) setF('q', undefined); }} onBlur={() => setF('q', search.trim() || undefined)}
              placeholder={t('crm.leadWs.filter.search')} label={t('crm.leadWs.filter.search')} />
          </form>
          {view === 'list' && (
            <Select label={t('crm.lead.status')} hideLabel className="w-40" value={f.status ?? ''} onChange={(e) => setF('status', e.target.value || undefined)}
              placeholder={t('crm.lead.allStatuses')} options={LEAD_STATUSES.map((s) => ({ value: s, label: t(`crm.status.${s}`) }))} />
          )}
          <Select label={t('crm.lead.source')} hideLabel className="w-40" value={f.source ?? ''} onChange={(e) => setF('source', e.target.value || undefined)}
            placeholder={t('crm.leadWs.filter.allSources')} options={(sources.data ?? []).map((s) => ({ value: s.code, label: catalogueLabel(sources.data, s.code) }))} />
          <Select label={t('crm.lead.project')} hideLabel className="w-44" value={f.project ?? ''} onChange={(e) => setF('project', e.target.value || undefined)}
            placeholder={t('crm.leadWs.filter.allProjects')} options={(projects.data ?? []).map((p) => ({ value: String(p.id), label: `${p.projectCode} · ${p.projectName}` }))} />
          {canCampaigns && (
            <Select label={t('crm.lead.campaign')} hideLabel className="w-44" value={f.campaign ?? ''} onChange={(e) => setF('campaign', e.target.value || undefined)}
              placeholder={t('crm.leadWs.filter.allCampaigns')} options={(campaigns.data ?? []).map((c) => ({ value: String(c.id), label: c.campaignName }))} />
          )}
          <div className="flex items-center gap-1.5">
            <DateInput aria-label={t('crm.leadWs.filter.from')} placeholder={t('crm.leadWs.filter.from')} className={cx(controlCls, 'w-36')} value={f.from ?? ''} max={f.to}
              onChange={(e) => setF('from', e.target.value || undefined)} />
            <span aria-hidden className="text-ink-subtle">–</span>
            <DateInput aria-label={t('crm.leadWs.filter.to')} placeholder={t('crm.leadWs.filter.to')} className={cx(controlCls, 'w-36')} value={f.to ?? ''} min={f.from}
              onChange={(e) => setF('to', e.target.value || undefined)} />
          </div>
          <Popover label={t('crm.leadWs.filter.more')} align="end"
            trigger={<Button variant="secondary">{t('crm.leadWs.filter.more')}</Button>}>
            <div className="flex w-72 flex-col gap-3 p-1">
              <div>
                <div className="mb-1 text-sm font-medium text-ink">{t('crm.lead.assigned')}</div>
                <UserPicker value={num(f.staff) ?? null} currentName={staffName.data?.[Number(f.staff)]} onChange={(id) => setF('staff', id ? String(id) : undefined)}
                  className={controlCls} label={t('crm.lead.assigned')} />
              </div>
              {view === 'list' && (
                <Checkbox label={t('crm.leadWs.filter.overdue')} checked={f.overdue === '1'} onChange={(e) => setF('overdue', e.target.checked ? '1' : undefined)} />
              )}
              {view === 'list' && <CustomFieldFilterBar entityType="LEAD" filters={cf} onChange={setCf} />}
            </div>
          </Popover>
          <Popover label={t('crm.leadWs.saved.title')} align="end"
            trigger={<Button variant="secondary" icon={<Bookmark className="h-4 w-4" aria-hidden />}>{t('crm.leadWs.saved.title')}</Button>}>
            <div className="flex w-72 flex-col gap-2 p-1">
              {saved.length === 0 && <p className="text-caption text-ink-muted">{t('crm.leadWs.saved.empty')}</p>}
              {saved.map((s) => (
                <div key={s.name} className="flex items-center justify-between gap-2">
                  <button type="button" className="truncate text-left text-sm text-link hover:underline" onClick={() => applySaved(s)}>{s.name}</button>
                  <button type="button" className="rounded p-1 text-ink-subtle hover:text-danger-fg" aria-label={t('crm.leadWs.saved.remove', { name: s.name })}
                    onClick={() => dropSaved(s.name)}><Trash2 className="h-3.5 w-3.5" aria-hidden /></button>
                </div>
              ))}
              <form className="flex items-end gap-2 border-t border-line pt-2" onSubmit={(e) => { e.preventDefault(); saveCurrent(); }}>
                <Input label={t('crm.leadWs.saved.name')} value={saveName} onChange={(e) => setSaveName(e.target.value)} maxLength={60} />
                <Button type="submit" size="sm" variant="primary" disabled={!saveName.trim() || chips.length === 0}>{t('crm.leadWs.saved.save')}</Button>
              </form>
              <p className="text-caption text-ink-subtle">{t('crm.leadWs.saved.local')}</p>
            </div>
          </Popover>
          <Button variant="ghost" icon={<RotateCcw className="h-4 w-4" aria-hidden />} onClick={reset} disabled={chips.length === 0 && cf.length === 0}>
            {t('crm.leadWs.filter.reset')}
          </Button>
        </div>
        {chips.length > 0 && (
          <div className="mt-2 flex flex-wrap items-center gap-1.5" aria-label={t('crm.leadWs.filter.active')}>
            {chips.map((c) => (
              <span key={c.k} className="inline-flex items-center gap-1 rounded-full bg-primary-soft px-2.5 py-0.5 text-caption font-medium text-primary">
                {c.label}
                <button type="button" className="rounded-full px-0.5 hover:bg-primary/10" aria-label={t('crm.leadWs.filter.remove', { label: c.label })}
                  onClick={() => { if (c.k === 'q') setSearch(''); setF(c.k, undefined); }}>×</button>
              </span>
            ))}
          </div>
        )}
      </Card>

      {view === 'list' && (narrow ? <MobileLeads params={lp} onOpen={open} /> : <LeadList params={lp} onOpen={open} openId={openId} />)}
      {view === 'kanban' && <LeadKanban filters={board} onOpen={open} />}
      {view === 'report' && (
        <>
          <div className="mb-3 flex flex-wrap items-center justify-between gap-2 print:hidden">
            <p className="text-caption text-ink-subtle">{t('crm.leadWs.kpi.scope')}</p>
            <div className="flex gap-2">
              <Button size="sm" icon={<FileText className="h-3.5 w-3.5" aria-hidden />} onClick={() => window.print()}>{t('crm.leadWs.exportPdf')}</Button>
              <Button size="sm" icon={<FileSpreadsheet className="h-3.5 w-3.5" aria-hidden />} loading={exporting} onClick={() => void exportAll()}>{t('crm.leadWs.exportExcel')}</Button>
            </div>
          </div>
          <LeadReport params={summaryParams(f)} onDrill={drill} onOpen={open} />
        </>
      )}

      <LeadDrawer id={openId} onClose={() => patch({ lead: undefined })} />
      {creating && <CreateLeadDialog onClose={() => setCreating(false)} onCreated={(id) => { setCreating(false); open(id); }} />}
    </>
  );
}

/** Phones: one card per lead (avatar, name, code · phone, status, overdue first contact) – the drawer opens on tap. */
function MobileLeads({ params, onOpen }: { params: Record<string, string | number | undefined>; onOpen: (id: number) => void }) {
  const { t } = useTranslation();
  const [page, setPage] = useState(1);
  const q = useLeads({ ...params, page, pageSize: 20 });
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const items = q.data?.items ?? [];
  return (
    <Card padding="none">
      <MobileCardList items={items.map((l) => ({
        key: l.id, onClick: () => onOpen(l.id), leading: <Avatar name={l.fullName} size="md" />,
        title: l.fullName, subtitle: `${l.leadCode} · ${l.phoneMasked ?? l.emailMasked ?? '—'}`,
        trailing: <CrmStatus status={l.status} t={t} />,
        detail: l.isOverdue ? <DueCell due={l.firstContactDueAt} overdue start /> : undefined,
      }))} />
      {q.data && q.data.total > page * 20 && (
        <div className="border-t border-line p-2 text-center"><Button size="sm" onClick={() => setPage((p) => p + 1)}>{t('crm.leadWs.next')}</Button></div>
      )}
    </Card>
  );
}
