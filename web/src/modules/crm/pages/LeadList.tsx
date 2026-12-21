import { CalendarPlus, Columns3, FileSpreadsheet, Megaphone, RefreshCw, UserCheck, X } from 'lucide-react';
import { useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, DataTable, PersonCell, Popover, Tooltip, cx, type DataColumn, type SortState } from '../../../design-system';
import { useUserNames, type DirectoryUser } from '../../../domain-ui/UserPicker';
import { http } from '../../../platform/http/client';
import { CATALOGUES, catalogueLabel, useCatalogue } from '../../../platform/catalogue/catalogue';
import { elapsedSince, formatDate, formatDateTime } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { useCampaignOptions, useLeads, useProjectOptions, type LeadListItem } from '../api';
import { downloadText, toCsv } from '../csv';
import { BulkDialog, type BulkKind } from './leadBulk';
import { CrmStatus } from './shared';

export const PAGE_SIZES = [10, 20, 50, 100] as const;
const COLS = ['source', 'campaign', 'project', 'assignee', 'status', 'score', 'firstContact', 'due', 'updated', 'created'] as const;
type Col = (typeof COLS)[number];
const DEFAULT_HIDDEN: Col[] = ['updated'];
const HIDDEN_KEY = 'lb.leads.hiddenCols';
/** Table column → GET /crm/leads `sort` value (server whitelist; "-" = descending). */
const SORT_PARAM: Record<string, string> = { code: 'code', name: 'name', score: 'score', due: 'due', updated: 'updated', created: 'created' };

function readHidden(): Set<Col> {
  try {
    const v = JSON.parse(localStorage.getItem(HIDDEN_KEY) ?? 'null') as Col[] | null;
    return new Set(Array.isArray(v) ? v.filter((c) => (COLS as readonly string[]).includes(c)) : DEFAULT_HIDDEN);
  } catch { return new Set(DEFAULT_HIDDEN); }
}

export function sortParam(s: SortState): string | undefined {
  if (!s || !SORT_PARAM[s.key]) return undefined;
  return (s.dir === 'desc' ? '-' : '') + SORT_PARAM[s.key];
}

/**
 * "Danh sách" view: server paging, server sort (whitelisted keys), 10/20/50/100 rows, column chooser (kept on this device), multi-select with
 * bulk actions that go through the single-lead commands (see leadBulk). A row click opens the shared drawer; the code still links to the page.
 */
export function LeadList({ params, onOpen, openId }: {
  params: Record<string, string | number | undefined>; onOpen: (id: number) => void; openId: number | null;
}) {
  const { t } = useTranslation();
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState<number>(20);
  const [sort, setSort] = useState<SortState>(null);
  const [checked, setChecked] = useState<Map<number, LeadListItem>>(new Map());
  const [hidden, setHidden] = useState<Set<Col>>(readHidden);
  const [bulk, setBulk] = useState<BulkKind | null>(null);
  const key = JSON.stringify(params);
  const [lastKey, setLastKey] = useState(key);
  if (key !== lastKey) { setLastKey(key); setPage(1); setChecked(new Map()); }
  const q = useLeads({ ...params, sort: sortParam(sort), page, pageSize });
  const rows = q.data?.items ?? [];
  const sources = useCatalogue(CATALOGUES.leadSource);
  const projects = useProjectOptions();
  const canCampaigns = useCan('mkt.campaign.view');
  const campaigns = useCampaignOptions(canCampaigns);
  const names = useUserNames(rows.map((r) => r.assignedUserId));
  const canAssign = useCan('crm.lead.assign');
  const canUpdate = useCan('crm.lead.update');
  const canActivity = useCan('crm.activity.manage');

  const projectLabel = (id: number | null) => (id ? projects.data?.find((p) => p.id === id)?.projectCode ?? `#${id}` : '—');
  const campaignLabel = (id: number | null | undefined) => (id ? campaigns.data?.find((c) => c.id === id)?.campaignName ?? `#${id}` : '—');
  const userLabel = (id: number | null) => (id ? names.data?.[id] ?? `#${id}` : t('crm.lead.kpiUnassigned'));
  const allOnPage = rows.length > 0 && rows.every((r) => checked.has(r.id));
  const toggle = (r: LeadListItem, on: boolean) => setChecked((m) => { const n = new Map(m); if (on) n.set(r.id, r); else n.delete(r.id); return n; });
  const togglePage = (on: boolean) => setChecked((m) => { const n = new Map(m); rows.forEach((r) => (on ? n.set(r.id, r) : n.delete(r.id))); return n; });
  const setCol = (c: Col, show: boolean) => setHidden((h) => {
    const n = new Set(h); if (show) n.delete(c); else n.add(c);
    localStorage.setItem(HIDDEN_KEY, JSON.stringify([...n])); return n;
  });

  const box = 'h-4 w-4 rounded border-line-strong accent-[var(--color-primary)]';
  const all: (DataColumn<LeadListItem> & { col?: Col })[] = [
    { key: 'pick', width: '2.5rem', headerLabel: t('crm.leadWs.selectPage'),
      header: <input type="checkbox" className={box} aria-label={t('crm.leadWs.selectPage')} checked={allOnPage} onChange={(e) => togglePage(e.target.checked)} />,
      cell: (l) => (
        <input type="checkbox" className={box} aria-label={t('crm.leadWs.selectRow', { code: l.leadCode })} checked={checked.has(l.id)}
          onClick={(e) => e.stopPropagation()} onChange={(e) => toggle(l, e.target.checked)} />
      ) },
    { key: 'code', header: t('crm.lead.code'), sortable: true, width: '7.5rem', cell: (l) => <span className="num font-medium text-link">{l.leadCode}</span> },
    { key: 'name', header: t('crm.customer.fullName'), sortable: true, cell: (l) => (
      <div className="min-w-0"><PersonCell name={l.fullName} /><div className="num truncate pl-9 text-caption text-ink-muted">{l.phoneMasked ?? l.emailMasked ?? '—'}</div></div>
    ) },
    { key: 'source', col: 'source', header: t('crm.lead.source'), cell: (l) => catalogueLabel(sources.data, l.sourceChannel) },
    { key: 'campaign', col: 'campaign', header: t('crm.leadWs.col.campaign'), cell: (l) => <span className="line-clamp-2">{campaignLabel(l.campaignId)}</span> },
    { key: 'project', col: 'project', header: t('crm.lead.project'), cell: (l) => <span className="num">{projectLabel(l.projectId)}</span> },
    { key: 'assignee', col: 'assignee', header: t('crm.lead.assigned'), cell: (l) => <span className={cx('whitespace-nowrap', !l.assignedUserId && 'text-ink-subtle')}>{userLabel(l.assignedUserId)}</span> },
    { key: 'status', col: 'status', header: t('crm.lead.status'), cell: (l) => <CrmStatus status={l.status} t={t} /> },
    { key: 'score', col: 'score', header: t('crm.leadWs.col.score'), sortable: true, numeric: true,
      cell: (l) => (l.score == null ? <span className="text-ink-subtle">—</span> : <ScorePill score={l.score} />) },
    { key: 'firstContact', col: 'firstContact', header: t('crm.leadWs.col.firstContact'), numeric: true,
      cell: (l) => <span className="num text-ink-muted">{l.firstContactedAt ? formatDateTime(l.firstContactedAt) : '—'}</span> },
    { key: 'due', col: 'due', header: t('crm.lead.firstContactDue'), sortable: true, numeric: true,
      cell: (l) => <DueCell due={l.firstContactedAt ? null : l.firstContactDueAt} overdue={l.isOverdue} done={!!l.firstContactedAt} /> },
    { key: 'updated', col: 'updated', header: t('crm.leadWs.col.updated'), sortable: true, numeric: true,
      cell: (l) => <span className="num text-ink-muted">{l.updatedAt ? formatDateTime(l.updatedAt) : '—'}</span> },
    { key: 'created', col: 'created', header: t('crm.leadWs.col.created'), sortable: true, numeric: true,
      cell: (l) => <span className="num text-ink-muted">{formatDate(l.createdAt)}</span> },
  ];
  const columns = all.filter((c) => !c.col || !hidden.has(c.col));
  const chosen = useMemo(() => [...checked.values()], [checked]);

  const exportRows = useLeadExporter();

  const total = q.data?.total ?? 0;
  const pages = Math.max(1, Math.ceil(total / pageSize));
  return (
    <Card padding="none" className="overflow-hidden">
      <div className="flex flex-wrap items-center justify-between gap-2 border-b border-line px-3 py-2">
        {chosen.length > 0 ? (
          <div className="flex flex-wrap items-center gap-2" role="toolbar" aria-label={t('crm.leadWs.bulk.label')} data-testid="bulk-bar">
            <span className="rounded-full bg-primary-soft px-2.5 py-1 text-caption font-semibold text-primary num">{t('crm.leadWs.bulk.selected', { n: chosen.length })}</span>
            {canAssign && <Button size="sm" icon={<UserCheck className="h-3.5 w-3.5" aria-hidden />} onClick={() => setBulk('assign')}>{t('crm.leadWs.bulk.assign')}</Button>}
            <Tooltip content={t('crm.leadWs.bulk.campaignGap')}>
              <span><Button size="sm" disabled icon={<Megaphone className="h-3.5 w-3.5" aria-hidden />}>{t('crm.leadWs.bulk.campaign')}</Button></span>
            </Tooltip>
            {canUpdate && <Button size="sm" icon={<RefreshCw className="h-3.5 w-3.5" aria-hidden />} onClick={() => setBulk('status')}>{t('crm.leadWs.bulk.status')}</Button>}
            {canActivity && <Button size="sm" icon={<CalendarPlus className="h-3.5 w-3.5" aria-hidden />} onClick={() => setBulk('task')}>{t('crm.leadWs.bulk.task')}</Button>}
            <Button size="sm" icon={<FileSpreadsheet className="h-3.5 w-3.5" aria-hidden />} onClick={() => void exportRows(chosen)}>{t('crm.leadWs.exportExcel')}</Button>
            <Button size="sm" variant="ghost" icon={<X className="h-3.5 w-3.5" aria-hidden />} onClick={() => setChecked(new Map())}>{t('crm.leadWs.bulk.clear')}</Button>
          </div>
        ) : (
          <span className="text-caption text-ink-muted num">{t('crm.leadWs.count', { n: total })}</span>
        )}
        <div className="flex items-center gap-2">
          <Popover label={t('crm.leadWs.columns')} align="end"
            trigger={<Button size="sm" variant="secondary" icon={<Columns3 className="h-3.5 w-3.5" aria-hidden />}>{t('crm.leadWs.columns')}</Button>}>
            <div className="flex min-w-[12rem] flex-col gap-1.5 p-1">
              {COLS.map((c) => (
                <label key={c} className="flex items-center gap-2 text-sm">
                  <input type="checkbox" className={box} checked={!hidden.has(c)} onChange={(e) => setCol(c, e.target.checked)} />
                  {String(all.find((x) => x.col === c)?.header ?? c)}
                </label>
              ))}
            </div>
          </Popover>
        </div>
      </div>
      <DataTable caption={t('crm.lead.list')} columns={columns} rows={rows} rowKey={(l) => l.id} loading={q.isPending} error={q.isError ? q.error : undefined}
        onRetry={() => void q.refetch()} sort={sort} onSortChange={(s) => { setSort(s); setPage(1); }} onRowClick={(l) => onOpen(l.id)}
        rowLabel={(l) => `${l.leadCode} · ${l.fullName}`} selectedKey={openId} empty={t('crm.lead.empty')} density="compact" maxHeight="calc(100vh - 22rem)" />
      <div className="flex flex-wrap items-center justify-between gap-2 border-t border-line px-3 py-2 text-caption text-ink-muted">
        <label className="flex items-center gap-2">
          {t('crm.leadWs.rowsPerPage')}
          <select className="h-8 rounded-md border border-line-strong bg-surface px-2 text-sm text-ink" value={pageSize}
            onChange={(e) => { setPageSize(Number(e.target.value)); setPage(1); }} aria-label={t('crm.leadWs.rowsPerPage')}>
            {PAGE_SIZES.map((n) => <option key={n} value={n}>{n}</option>)}
          </select>
        </label>
        <span className="num">{total === 0 ? '0' : `${(page - 1) * pageSize + 1}–${Math.min(page * pageSize, total)}`} / {total}</span>
        <div className="flex items-center gap-1">
          <Button size="sm" variant="ghost" disabled={page <= 1} onClick={() => setPage((p) => p - 1)}>{t('crm.leadWs.prev')}</Button>
          <span className="num px-1">{page} / {pages}</span>
          <Button size="sm" variant="ghost" disabled={page >= pages} onClick={() => setPage((p) => p + 1)}>{t('crm.leadWs.next')}</Button>
        </div>
      </div>
      {bulk && <BulkDialog kind={bulk} rows={chosen} onClose={() => { setBulk(null); setChecked(new Map()); }} />}
    </Card>
  );
}

/**
 * CSV export of leads with readable labels (source catalogue, campaign, project, assignee). Assignee names are read from the user directory for
 * the ids in the export; masked phone / email only – the export never reveals more than the list shows.
 */
export function useLeadExporter() {
  const { t } = useTranslation();
  const sources = useCatalogue(CATALOGUES.leadSource);
  const projects = useProjectOptions();
  const campaigns = useCampaignOptions(useCan('mkt.campaign.view'));
  return async (list: LeadListItem[]) => {
    const ids = [...new Set(list.map((l) => l.assignedUserId).filter((x): x is number => !!x))];
    const users = ids.length ? await http.get<DirectoryUser[]>('/core/user-directory', { ids: ids.join(',') }).catch(() => []) : [];
    const name = (id: number | null) => (id ? users.find((u) => u.id === id)?.fullName ?? `#${id}` : '');
    const header = [t('crm.lead.code'), t('crm.customer.fullName'), t('crm.customer.phone'), t('crm.customer.email'), t('crm.lead.source'),
      t('crm.lead.campaign'), t('crm.lead.project'), t('crm.lead.assigned'), t('crm.lead.status'), t('crm.leadWs.col.score'),
      t('crm.leadWs.col.firstContact'), t('crm.lead.firstContactDue'), t('crm.lead.overdue'), t('crm.leadWs.col.updated'), t('crm.leadWs.col.created')];
    const body = list.map((l) => [l.leadCode, l.fullName, l.phoneMasked, l.emailMasked, catalogueLabel(sources.data, l.sourceChannel),
      l.campaignId ? campaigns.data?.find((c) => c.id === l.campaignId)?.campaignName ?? `#${l.campaignId}` : '',
      l.projectId ? projects.data?.find((p) => p.id === l.projectId)?.projectCode ?? `#${l.projectId}` : '', name(l.assignedUserId),
      t(`crm.status.${l.status}`), l.score, l.firstContactedAt ? formatDateTime(l.firstContactedAt) : '', l.firstContactDueAt ? formatDateTime(l.firstContactDueAt) : '',
      l.isOverdue ? t('crm.leadWs.yes') : '', l.updatedAt ? formatDateTime(l.updatedAt) : '', formatDateTime(l.createdAt)]);
    downloadText(`khach-tiem-nang-${new Date().toISOString().slice(0, 10)}.csv`, toCsv(header, body));
  };
}

/** Score as stored by a scoring model (crm.Lead.Score); this screen never computes one. */
function ScorePill({ score }: { score: number }) {
  const tone = score >= 70 ? 'bg-success-soft text-success-fg' : score >= 40 ? 'bg-warning-soft text-warning-fg' : 'bg-surface-2 text-ink-muted';
  return <span className={cx('num inline-block min-w-[2.25rem] rounded-full px-2 py-0.5 text-center text-caption font-semibold', tone)}>{score}</span>;
}

/** First-contact SLA (the existing CRM_LEAD_ASSIGNMENT rule): due time, and how long overdue – amber the first day, red after. */
export function DueCell({ due, overdue, done, start }: { due: string | null; overdue: boolean; done?: boolean; start?: boolean }) {
  const { t } = useTranslation();
  if (done) return <span className="text-caption text-success-fg">{t('crm.leadWs.contacted')}</span>;
  if (!due) return <span className="text-ink-subtle">—</span>;
  const late = overdue ? elapsedSince(due) : null;
  const red = !late || late.hours >= 24;
  return (
    <span className={cx('inline-flex flex-col leading-tight', start ? 'items-start' : 'items-end')}>
      <span className="num text-ink-muted">{formatDateTime(due)}</span>
      {overdue && (
        <span className={cx('mt-0.5 inline-flex items-center gap-1.5 text-caption font-medium', red ? 'text-danger-fg' : 'text-warning-fg')}>
          <span aria-hidden className={cx('h-1.5 w-1.5 rounded-full', red ? 'bg-danger' : 'bg-warning')} />
          <span>{t('crm.lead.overdue')}</span>{late && <span className="num">· {late.text}</span>}
        </span>
      )}
    </span>
  );
}
