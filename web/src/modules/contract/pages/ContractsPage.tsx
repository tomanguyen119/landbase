import {
  Ban, CheckCircle2, Coins, FilePen, FileSpreadsheet, FileText, FileUp, Filter, Hourglass, LayoutGrid, List, Plus, Send, Wallet, X,
} from 'lucide-react';
import { useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useSearchParams } from 'react-router';
import {
  Avatar, Button, ButtonLink, DataTable, DateInput, EmptyState, ErrorState, Loading, MobileCardList, OverflowMenu, PageHeader, Pagination, Popover,
  SearchInput, Select, Tooltip, controlCls, cx, useToast, type DataColumn, type SortState,
} from '../../../design-system';
import { useMediaQuery } from '../../../design-system/shell/useMediaQuery';
import { CustomFieldFilterBar } from '../../../domain-ui/CustomFieldFilterBar';
import { filterParams, type CustomFieldFilterState } from '../../../domain-ui/customFields';
import { useTransactionParties, type TransactionParty } from '../../../domain-ui/transactionParties';
import { useAuthStore } from '../../../platform/auth/authStore';
import { formatDate, formatVnd } from '../../../platform/format';
import { http } from '../../../platform/http/client';
import { useCan } from '../../../platform/permissions/useCan';
import {
  useContractProgress, useContractSummary, useContracts, useProjectOptions, type Contract, type ContractProgress, type ContractSummary, type Paged,
} from '../api';
import { contractActions } from '../logic';
import { CtrStatus } from './shared';

/** The real contract statuses (no new enum), offered one by one in the advanced filter. */
export const CONTRACT_STATUS_FILTER = ['DRAFT', 'CHECKING', 'LEGAL_REVIEW', 'PENDING_APPROVAL', 'APPROVED', 'SENT_FOR_SIGNING', 'SIGNED', 'LIQUIDATED',
  'TERMINATED', 'CANCELLED'] as const;
/** The KPI tiles filter the list too (no separate tab row): each tile filters exactly what it counts. "SETTLED" is the settled filter. */
const TILE_STATUSES: Record<string, string> = { DRAFTING: 'DRAFT,CHECKING', PENDING: 'LEGAL_REVIEW,PENDING_APPROVAL', SIGNED: 'SIGNED' };
export const CONTRACT_FILTERS = ['ALL', 'DRAFTING', 'PENDING', 'SETTLED', ...CONTRACT_STATUS_FILTER] as const;
type Tab = (typeof CONTRACT_FILTERS)[number];
const PAGE_SIZES = [10, 20, 50, 100] as const;
const SORT_KEYS: Record<string, string> = { no: 'no', value: 'value', date: 'date' };

export function contractSort(s: SortState): string | undefined {
  if (!s || !SORT_KEYS[s.key]) return undefined;
  return (s.dir === 'desc' ? '-' : '') + SORT_KEYS[s.key];
}

/** Request parameters of the list from the tab and the filters. */
export function contractListParams(tab: Tab, f: { q?: string; project?: string; from?: string; to?: string }) {
  return {
    status: tab === 'ALL' || tab === 'SETTLED' ? undefined : TILE_STATUSES[tab] ?? tab, settled: tab === 'SETTLED' ? 'true' : undefined, q: f.q?.trim() || undefined,
    projectId: f.project && /^\d+$/.test(f.project) ? Number(f.project) : undefined, dateFrom: f.from || undefined, dateTo: f.to || undefined,
  };
}

/** The summary only when it has the expected shape; anything else counts as "not loaded" (never shown as zero). */
export function validSummary(s: unknown): ContractSummary | undefined {
  const o = s as ContractSummary | null | undefined;
  return o && typeof o === 'object' && typeof o.total === 'number' && o.byStatus && typeof o.byStatus === 'object' ? o : undefined;
}

/** Paid share of the scheduled amount (0–100, one decimal); null without a schedule. */
export function paidPct(p: ContractProgress | undefined): number | null {
  if (!p || !p.hasSchedule || p.due <= 0) return null;
  return Math.min(100, Math.round((p.paid / p.due) * 1000) / 10);
}

const compactVnd = (v: number) =>
  v >= 1e9 ? `${(v / 1e9).toLocaleString('vi-VN', { maximumFractionDigits: 2 })} tỷ` : v >= 1e6 ? `${(v / 1e6).toLocaleString('vi-VN', { maximumFractionDigits: 1 })} triệu` : formatVnd(v);

function Kpis({ s: raw, error, onRetry, active, onPick }: {
  s: ContractSummary | undefined; error: unknown; onRetry: () => void; active: Tab; onPick: (tab: Tab) => void;
}) {
  const { t } = useTranslation();
  const s = validSummary(raw);
  const by = (k: string) => (s ? s.byStatus[k] ?? 0 : null);
  const sum = (...ks: string[]) => (s ? ks.reduce((a, k) => a + (s.byStatus[k] ?? 0), 0) : null);
  const delta = s && s.createdPrev30 > 0 ? Math.round(((s.createdLast30 - s.createdPrev30) / s.createdPrev30) * 1000) / 10 : null;
  const tiles: { key: string; filter?: Tab; icon: ReactNode; tone: string; value: string | null; hint?: ReactNode; title: string }[] = [
    { key: 'total', filter: 'ALL', icon: <FileText className="h-5 w-5" aria-hidden />, tone: 'bg-primary-soft text-primary', value: s ? s.total.toLocaleString('vi-VN') : null,
      title: t('ctr.list2.kpi.totalHint'),
      hint: delta !== null ? (
        <span className={cx('num font-medium', delta >= 0 ? 'text-success-fg' : 'text-danger-fg')}>{delta >= 0 ? '↑' : '↓'} {Math.abs(delta).toLocaleString('vi-VN')} %</span>
      ) : s ? <span className="num text-ink-subtle">{t('ctr.list2.kpi.new30', { n: s.createdLast30 })}</span> : null },
    { key: 'draft', filter: 'DRAFTING', icon: <FilePen className="h-5 w-5" aria-hidden />, tone: 'bg-info-soft text-info-fg', value: sum('DRAFT', 'CHECKING')?.toLocaleString('vi-VN') ?? null,
      title: t('ctr.list2.kpi.draftHint') },
    { key: 'pending', filter: 'PENDING', icon: <Hourglass className="h-5 w-5" aria-hidden />, tone: 'bg-warning-soft text-warning-fg',
      value: sum('LEGAL_REVIEW', 'PENDING_APPROVAL')?.toLocaleString('vi-VN') ?? null, title: t('ctr.list2.kpi.pendingHint') },
    { key: 'signed', filter: 'SIGNED', icon: <CheckCircle2 className="h-5 w-5" aria-hidden />, tone: 'bg-success-soft text-success-fg', value: by('SIGNED')?.toLocaleString('vi-VN') ?? null,
      title: t('ctr.list2.kpi.signedHint') },
    { key: 'settled', filter: 'SETTLED', icon: <Wallet className="h-5 w-5" aria-hidden />, tone: 'bg-map-accent-soft text-map-accent-fg', value: s ? s.settled.toLocaleString('vi-VN') : null,
      title: t('ctr.list2.kpi.settledHint') },
    { key: 'value', icon: <Coins className="h-5 w-5" aria-hidden />, tone: 'bg-warning-soft text-warning-fg', value: s ? compactVnd(s.valueIncVat) : null,
      title: t('ctr.list2.kpi.valueHint') },
  ];
  return (
    <div className="mb-4">
      <div className="grid grid-cols-2 gap-3 md:grid-cols-3 xl:grid-cols-6" data-testid="contract-kpis">
        {tiles.map((k) => {
          const on = !!k.filter && active === k.filter;
          const Tag = k.filter ? 'button' : 'div';
          return (
          <Tag key={k.key} {...(k.filter ? { type: 'button' as const, 'aria-pressed': on, onClick: () => onPick(k.filter!) } : {})} title={k.title}
            className={cx('flex items-center gap-3 rounded-xl border bg-surface p-3 text-left shadow-card transition-colors',
              on ? 'border-primary ring-1 ring-primary' : 'border-line', k.filter && !on && 'hover:border-line-strong')}>
            <span className={cx('flex h-11 w-11 shrink-0 items-center justify-center rounded-full', k.tone)}>{k.icon}</span>
            <div className="min-w-0">
              <div className="truncate text-caption font-medium text-ink-muted">{t(`ctr.list2.kpi.${k.key}`)}</div>
              <div className="flex items-baseline gap-2">
                <span className="font-display text-[1.45rem] font-semibold leading-tight tracking-tight num" data-testid={`ctr-kpi-${k.key}`}
                  title={k.key === 'value' && s ? formatVnd(s.valueIncVat) : undefined}>{k.value ?? '…'}</span>
                {k.hint && <span className="text-caption">{k.hint}</span>}
              </div>
            </div>
          </Tag>
          );
        })}
      </div>
      {!!error && <div className="mt-2"><ErrorState error={error} onRetry={onRetry} /></div>}
    </div>
  );
}

function ProgressBar({ p }: { p: ContractProgress | undefined }) {
  const { t } = useTranslation();
  const pct = paidPct(p);
  if (!p) return <div className="h-2 animate-pulse rounded-full bg-surface-2" />;
  if (!p.hasSchedule) return <p className="text-caption text-ink-muted">{t('ctr.list2.noSchedule')}</p>;
  return (
    <div data-testid="contract-progress">
      <div className="mb-1.5 flex items-center justify-between gap-2 text-caption">
        <span className="text-ink-muted">{t('ctr.list2.paidOf')} <span className="num font-medium text-ink">{formatVnd(p.paid)}</span> / <span className="num">{formatVnd(p.due)}</span></span>
        <span className="num font-semibold text-ink">{pct === null ? '—' : `${pct.toLocaleString('vi-VN')}%`}</span>
      </div>
      <div className="h-2 overflow-hidden rounded-full bg-surface-2" role="progressbar" aria-valuemin={0} aria-valuemax={100} aria-valuenow={pct ?? 0}
        aria-label={t('ctr.list2.progress')}>
        <div className={cx('h-full rounded-full', p.settled ? 'bg-success' : 'bg-primary')} style={{ width: `${Math.max(pct ?? 0, pct ? 1 : 0)}%` }} />
      </div>
      {p.outstanding > 0 && <p className="mt-1 text-caption text-ink-subtle">{t('ctr.list2.outstanding')} <span className="num">{formatVnd(p.outstanding)}</span></p>}
      {p.settled && <p className="mt-1 text-caption font-medium text-success-fg">{t('ctr.list2.settledNote')}</p>}
    </div>
  );
}

/** Side panel of the selected contract (as in the list mockup): buyer, deal, project, unit, value, date, status, payment progress, actions. */
function ContractPanel({ c, party, projectLabel, progress, onClose, onSubmit, submitting }: {
  c: Contract; party: TransactionParty | undefined; projectLabel: string; progress: ContractProgress | undefined; onClose: () => void;
  onSubmit: (() => void) | null; submitting: boolean;
}) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const name = party?.customerName ?? null;
  const row = (label: string, value: ReactNode) => (
    <div className="flex items-start justify-between gap-3 py-1.5 text-sm"><span className="text-ink-muted">{label}</span><span className="min-w-0 text-right font-medium text-ink">{value}</span></div>
  );
  return (
    <aside className="flex flex-col gap-4 rounded-xl border border-line bg-surface p-4 shadow-card lg:sticky lg:top-4" aria-label={t('ctr.list2.panel', { no: c.contractNo })}
      data-testid="contract-panel">
      <div className="flex items-start justify-between gap-2">
        <div className="flex min-w-0 flex-col items-start gap-1"><span className="num break-all text-base font-semibold text-ink">{c.contractNo}</span><CtrStatus status={c.status} t={t} /></div>
        <button type="button" className="rounded p-1 text-ink-subtle hover:text-ink" aria-label={t('app.close')} onClick={onClose}><X className="h-4 w-4" aria-hidden /></button>
      </div>
      <div className="flex items-center gap-3">
        <Avatar name={name ?? c.contractNo} size="lg" />
        <div className="min-w-0">
          <div className="truncate font-semibold text-ink">{name ?? t('ctr.list2.buyerHidden')}</div>
          {party?.propertyCode && <div className="num text-caption text-ink-muted">{party.propertyCode}</div>}
        </div>
      </div>
      <div className="divide-y divide-line">
        {row(t('ctr.contract.transaction'), <Link className="num text-link hover:underline" to={`/app/transactions/${c.transactionId}`}>{c.transactionNo ?? `#${c.transactionId}`}</Link>)}
        {row(t('ctr.list2.project'), projectLabel)}
        {row(t('ctr.list2.unit'), <span className="num">{party?.propertyCode ?? '—'}</span>)}
        {row(t('ctr.contract.valueIncVat'), <span className="num">{formatVnd(c.contractValueIncVat)}</span>)}
        {row(c.signedDate ? t('ctr.contract.signedDate') : t('ctr.contract.expectedSignDate'), <span className="num">{formatDate(c.signedDate ?? c.expectedSignDate)}</span>)}
        {row(t('ctr.statusLabel'), <CtrStatus status={c.status} t={t} />)}
      </div>
      <section>
        <h3 className="mb-2 text-sm font-semibold text-ink">{t('ctr.list2.progress')}</h3>
        <ProgressBar p={progress} />
      </section>
      <div className="flex flex-col gap-2">
        <Button variant="primary" icon={<FileText className="h-4 w-4" aria-hidden />} onClick={() => navigate(`/app/contracts/${c.id}`)}>{t('ctr.list2.viewDetail')}</Button>
        {onSubmit && (
          <Button icon={<Send className="h-4 w-4" aria-hidden />} loading={submitting} onClick={onSubmit}>{t('ctr.action.submitReview')}</Button>
        )}
      </div>
    </aside>
  );
}

/**
 * Hợp đồng mua bán (ADR-127): KPI tiles from GET /ctr/contracts/summary, status tabs with server counts, list or card view, server sort and paging,
 * side panel with the payment progress from M12, bulk "Trình duyệt" (the same checks/run step as the contract page, one contract at a time) and
 * CSV export. Status changes only through the contract's own steps; contracts are never deleted (cancel with a reason on the contract page).
 */
export function ContractsPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const toast = useToast();
  const [sp, setSp] = useSearchParams();
  const tab = (CONTRACT_FILTERS as readonly string[]).includes(sp.get('tab') ?? '') ? (sp.get('tab') as Tab) : 'ALL';
  const f = { q: sp.get('q') ?? undefined, project: sp.get('project') ?? undefined, from: sp.get('from') ?? undefined, to: sp.get('to') ?? undefined };
  const view = sp.get('view') === 'grid' ? 'grid' : 'list';
  const [search, setSearch] = useState(f.q ?? '');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState<number>(10);
  const [sort, setSort] = useState<SortState>(null);
  const [cf, setCf] = useState<CustomFieldFilterState[]>([]);
  const [checked, setChecked] = useState<Map<number, Contract>>(new Map());
  const [selected, setSelected] = useState<number | null>(null);
  const [busy, setBusy] = useState(false);
  const me = useAuthStore((s) => s.me);
  const perms = { create: useCan('ctr.contract.create'), check: useCan('ctr.contract.check'), legalReview: false, signRecord: false, signVerify: false };
  const canTx = useCan('sal.transaction.view');
  const params = { ...contractListParams(tab, f), ...filterParams(cf), sort: contractSort(sort), page, pageSize };
  const q = useContracts(params);
  const summary = useContractSummary({ projectId: contractListParams(tab, f).projectId });
  const rows = q.data?.items ?? [];
  const progress = useContractProgress(rows.map((c) => c.id));
  const parties = useTransactionParties();
  const projects = useProjectOptions();
  const narrow = useMediaQuery('(max-width: 767px)');
  const party = (txId: number) => parties.data?.[txId];
  const projectLabel = (id: number) => { const p = projects.data?.find((x) => x.id === id); return p ? `${p.projectCode} – ${p.projectName}` : `#${id}`; };
  const current = rows.find((c) => c.id === selected) ?? null;

  const patch = (next: Record<string, string | undefined>) => {
    setSp((cur) => { const n = new URLSearchParams(cur); for (const [k, v] of Object.entries(next)) { if (v) n.set(k, v); else n.delete(k); } return n; }, { replace: true });
    setPage(1); setChecked(new Map());
  };
  const canSubmit = (c: Contract) => contractActions(c, me?.userId ?? null, perms).includes('submitReview');

  // one contract after another through the same step the contract page uses; the server re-checks everything (status, checks, permission)
  const submitMany = async (list: Contract[]) => {
    setBusy(true);
    let ok = 0; const failed: string[] = [];
    for (const c of list) {
      try {
        const fresh = await http.get<Contract>(`/ctr/contracts/${c.id}`);
        await http.post(`/ctr/contracts/${c.id}/checks/run`, { submitForReview: true, rowVersion: fresh.rowVersion });
        ok += 1;
      } catch (e) { failed.push(`${c.contractNo}: ${e instanceof Error ? e.message : String(e)}`); }
    }
    await q.refetch(); void summary.refetch(); void progress.refetch();
    setBusy(false); setChecked(new Map());
    toast.show({ tone: failed.length ? 'warning' : 'success', title: t('ctr.list2.submitted', { n: ok }), description: failed.join('\n') || undefined });
  };

  const exportCsv = async (list?: Contract[]) => {
    let items = list;
    if (!items) {
      items = [];
      for (let p = 1; p <= 10; p += 1) {
        const r = await http.get<Paged<Contract>>('/ctr/contracts', { ...params, page: p, pageSize: 200 });
        items.push(...r.items);
        if (items.length >= r.total || r.items.length === 0) break;
      }
    }
    const esc = (v: unknown) => { let s = v === null || v === undefined ? '' : String(v); if (/^[=+\-@]/.test(s)) s = `'${s}`; return /[",\n\r]/.test(s) ? `"${s.replace(/"/g, '""')}"` : s; };
    const head = [t('ctr.contract.no'), t('ctr.contract.buyer'), t('ctr.list2.unit'), t('ctr.contract.transaction'), t('ctr.list2.project'),
      t('ctr.contract.valueIncVat'), t('ctr.contract.signedOrExpected'), t('ctr.statusLabel')];
    const body = items.map((c) => [c.contractNo, party(c.transactionId)?.customerName, party(c.transactionId)?.propertyCode, c.transactionNo, projectLabel(c.projectId),
      c.contractValueIncVat, formatDate(c.signedDate ?? c.expectedSignDate), t(`ctr.status.${c.status}`)]);
    const csv = '\uFEFF' + [head, ...body].map((r) => r.map(esc).join(',')).join('\r\n');
    const url = URL.createObjectURL(new Blob([csv], { type: 'text/csv;charset=utf-8' }));
    const a = document.createElement('a'); a.href = url; a.download = `hop-dong-${new Date().toISOString().slice(0, 10)}.csv`; document.body.appendChild(a); a.click(); a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 0);
  };

  const box = 'h-4 w-4 rounded border-line-strong accent-[var(--color-primary)]';
  const allOnPage = rows.length > 0 && rows.every((c) => checked.has(c.id));
  const toggle = (c: Contract, on: boolean) => setChecked((m) => { const n = new Map(m); if (on) n.set(c.id, c); else n.delete(c.id); return n; });
  const columns: DataColumn<Contract>[] = [
    { key: 'pick', width: '2.5rem', headerLabel: t('ctr.list2.selectPage'),
      header: <input type="checkbox" className={box} aria-label={t('ctr.list2.selectPage')} checked={allOnPage}
        onChange={(e) => setChecked((m) => { const n = new Map(m); rows.forEach((c) => (e.target.checked ? n.set(c.id, c) : n.delete(c.id))); return n; })} />,
      cell: (c) => <input type="checkbox" className={box} aria-label={t('ctr.list2.selectRow', { no: c.contractNo })} checked={checked.has(c.id)}
        onClick={(e) => e.stopPropagation()} onChange={(e) => toggle(c, e.target.checked)} /> },
    { key: 'no', header: t('ctr.contract.no'), sortable: true, cell: (c) => (
      <Link className="num whitespace-nowrap font-semibold text-link underline-offset-2 hover:underline" to={`/app/contracts/${c.id}`} onClick={(e) => e.stopPropagation()}>{c.contractNo}</Link>
    ) },
    { key: 'buyer', header: t('ctr.list2.customer'), cell: (c) => {
      const p = party(c.transactionId);
      return p?.customerName ? (
        <div className="flex items-center gap-2.5">
          <Avatar name={p.customerName} size="sm" />
          <div className="min-w-0 max-w-[12rem]"><div className="truncate font-medium text-ink">{p.customerName}</div><div className="num text-caption text-ink-muted">{p.propertyCode}</div></div>
        </div>
      ) : <span className="text-ink-subtle">{canTx ? '—' : t('ctr.list2.buyerHidden')}</span>;
    } },
    { key: 'transaction', header: t('ctr.contract.transaction'), cell: (c) => (
      <Link className="num whitespace-nowrap text-link underline-offset-2 hover:underline" to={`/app/transactions/${c.transactionId}`} onClick={(e) => e.stopPropagation()}>{c.transactionNo}</Link>
    ) },
    { key: 'value', header: t('ctr.contract.valueIncVat'), numeric: true, sortable: true, cell: (c) => <span className="font-semibold">{formatVnd(c.contractValueIncVat)}</span> },
    { key: 'date', header: t('ctr.contract.signedOrExpected'), numeric: true, sortable: true, cell: (c) => formatDate(c.signedDate ?? c.expectedSignDate) },
    { key: 'status', header: t('ctr.statusLabel'), cell: (c) => <span className="whitespace-nowrap"><CtrStatus status={c.status} t={t} /></span> },
    { key: 'menu', width: '3rem', headerLabel: t('ctr.list2.actions'), header: <span className="sr-only">{t('ctr.list2.actions')}</span>, cell: (c) => (
      <span onClick={(e) => e.stopPropagation()} onKeyDown={(e) => e.stopPropagation()}>
        <OverflowMenu label={t('ctr.list2.actionsFor', { no: c.contractNo })} items={[
          { key: 'open', label: t('ctr.list2.viewDetail'), onSelect: () => navigate(`/app/contracts/${c.id}`) },
          { key: 'tx', label: t('ctr.list2.openTransaction'), onSelect: () => navigate(`/app/transactions/${c.transactionId}`) },
          ...(canSubmit(c) ? [{ key: 'submit', label: t('ctr.action.submitReview'), onSelect: () => void submitMany([c]) }] : []),
        ]} />
      </span>
    ) },
  ];
  const chosen = [...checked.values()];
  const submittable = chosen.filter(canSubmit);
  const statusPicked = (CONTRACT_STATUS_FILTER as readonly string[]).includes(tab);
  const activeFilters = [f.project, f.from, f.to, statusPicked].filter(Boolean).length + cf.length;

  return (
    <>
      <PageHeader title={t('ctr.contract.list')} description={t('ctr.list2.description')} actions={(
        <>
          <Tooltip content={t('ctr.list2.importGap')}>
            <span><Button disabled icon={<FileUp className="h-4 w-4" aria-hidden />}>{t('ctr.list2.importExcel')}</Button></span>
          </Tooltip>
          <Button icon={<FileSpreadsheet className="h-4 w-4" aria-hidden />} onClick={() => void exportCsv()}>{t('ctr.list2.exportExcel')}</Button>
          {perms.create && (
            <Tooltip content={t('ctr.list2.createHint')}>
              <span><ButtonLink to="/app/transactions" variant="primary" icon={<Plus className="h-4 w-4" aria-hidden />}>{t('ctr.list2.create')}</ButtonLink></span>
            </Tooltip>
          )}
        </>
      )} />
      <Kpis s={summary.data} error={summary.isError ? summary.error : null} onRetry={() => void summary.refetch()} active={tab}
        onPick={(k) => patch({ tab: k === 'ALL' || k === tab ? undefined : k })} />

      <div className="mb-3 flex flex-wrap items-center gap-2">
        <div className="ml-auto flex flex-wrap items-center gap-2">
          <div className="flex rounded-lg border border-line p-0.5" role="group" aria-label={t('ctr.list2.viewMode')}>
            <button type="button" aria-pressed={view === 'list'} aria-label={t('ctr.list2.viewList')} onClick={() => patch({ view: undefined })}
              className={cx('rounded-md p-1.5', view === 'list' ? 'bg-primary-soft text-primary' : 'text-ink-muted hover:text-ink')}><List className="h-4 w-4" aria-hidden /></button>
            <button type="button" aria-pressed={view === 'grid'} aria-label={t('ctr.list2.viewGrid')} onClick={() => patch({ view: 'grid' })}
              className={cx('rounded-md p-1.5', view === 'grid' ? 'bg-primary-soft text-primary' : 'text-ink-muted hover:text-ink')}><LayoutGrid className="h-4 w-4" aria-hidden /></button>
          </div>
          <form role="search" className="w-64" onSubmit={(e) => { e.preventDefault(); patch({ q: search.trim() || undefined }); }}>
            <SearchInput value={search} onChange={(v) => { setSearch(v); if (!v) patch({ q: undefined }); }} onBlur={() => patch({ q: search.trim() || undefined })}
              label={t('ctr.list2.search')} placeholder={t('ctr.list2.search')} />
          </form>
          <Popover label={t('ctr.list2.advanced')} align="end" trigger={(
            <Button variant="secondary" icon={<Filter className="h-4 w-4" aria-hidden />}>
              {t('ctr.list2.advanced')}{activeFilters > 0 && <span className="num ml-1 rounded-full bg-primary px-1.5 text-caption text-on-primary">{activeFilters}</span>}
            </Button>
          )}>
            <div className="flex w-80 flex-col gap-3 p-1">
              <Select label={t('ctr.statusLabel')} value={(CONTRACT_STATUS_FILTER as readonly string[]).includes(tab) ? tab : ''}
                onChange={(e) => patch({ tab: e.target.value || undefined })} placeholder={t('ctr.list2.allStatuses')}
                options={CONTRACT_STATUS_FILTER.map((k) => ({ value: k, label: t(`ctr.status.${k}`) }))} />
              <Select label={t('ctr.list2.project')} value={f.project ?? ''} onChange={(e) => patch({ project: e.target.value || undefined })} placeholder={t('ctr.list2.allProjects')}
                options={(projects.data ?? []).map((p) => ({ value: String(p.id), label: `${p.projectCode} – ${p.projectName}` }))} />
              <div>
                <div className="mb-1 text-sm font-medium text-ink">{t('ctr.contract.signedOrExpected')}</div>
                <div className="flex items-center gap-1.5">
                  <DateInput aria-label={t('ctr.list2.from')} className={cx(controlCls, 'w-full')} value={f.from ?? ''} max={f.to} onChange={(e) => patch({ from: e.target.value || undefined })} />
                  <span aria-hidden>–</span>
                  <DateInput aria-label={t('ctr.list2.to')} className={cx(controlCls, 'w-full')} value={f.to ?? ''} min={f.from} onChange={(e) => patch({ to: e.target.value || undefined })} />
                </div>
              </div>
              <CustomFieldFilterBar entityType="CONTRACT" filters={cf} onChange={(x) => { setCf(x); setPage(1); }} />
              <Button size="sm" variant="ghost" disabled={activeFilters === 0} onClick={() => { setCf([]); patch({ project: undefined, from: undefined, to: undefined, ...(statusPicked ? { tab: undefined } : {}) }); }}>
                {t('ctr.list2.clearFilters')}
              </Button>
            </div>
          </Popover>
        </div>
      </div>

      <div className={cx('grid items-start gap-4', current && !narrow && 'lg:grid-cols-[minmax(0,1fr)_22rem]')}>
        <div className="min-w-0 overflow-hidden rounded-xl border border-line bg-surface shadow-card">
          {narrow ? (
            q.isPending ? <Loading /> : q.isError ? <div className="p-4"><ErrorState error={q.error} onRetry={() => void q.refetch()} /></div>
              : rows.length === 0 ? <EmptyState>{t('ctr.contract.empty')}</EmptyState> : (
                <MobileCardList items={rows.map((c) => ({
                  key: c.id, to: `/app/contracts/${c.id}`, title: <span className="num">{c.contractNo}</span>,
                  subtitle: [party(c.transactionId)?.customerName, party(c.transactionId)?.propertyCode, formatDate(c.signedDate ?? c.expectedSignDate)].filter(Boolean).join(' · '),
                  trailing: <span className="flex flex-col items-end gap-1"><span className="num font-medium text-ink">{formatVnd(c.contractValueIncVat)}</span><CtrStatus status={c.status} t={t} /></span>,
                }))} />
              )
          ) : view === 'grid' ? (
            q.isPending ? <Loading /> : q.isError ? <div className="p-4"><ErrorState error={q.error} onRetry={() => void q.refetch()} /></div>
              : rows.length === 0 ? <EmptyState>{t('ctr.contract.empty')}</EmptyState> : (
                <div className="grid gap-3 p-3 sm:grid-cols-2 2xl:grid-cols-3" data-testid="contract-grid">
                  {rows.map((c) => (
                    <button key={c.id} type="button" onClick={() => setSelected(c.id)} aria-pressed={selected === c.id}
                      className={cx('flex flex-col gap-2 rounded-xl border p-3 text-left transition-colors hover:border-primary', selected === c.id ? 'border-primary bg-primary-soft/40' : 'border-line')}>
                      <div className="flex flex-wrap items-center justify-between gap-2"><span className="num whitespace-nowrap font-semibold text-link">{c.contractNo}</span><CtrStatus status={c.status} t={t} /></div>
                      <div className="flex items-center gap-2"><Avatar name={party(c.transactionId)?.customerName ?? c.contractNo} size="sm" />
                        <div className="min-w-0"><div className="truncate text-sm font-medium">{party(c.transactionId)?.customerName ?? '—'}</div>
                          <div className="num text-caption text-ink-muted">{party(c.transactionId)?.propertyCode ?? c.transactionNo}</div></div></div>
                      <div className="flex items-center justify-between text-sm"><span className="num font-semibold">{formatVnd(c.contractValueIncVat)}</span>
                        <span className="num text-caption text-ink-muted">{formatDate(c.signedDate ?? c.expectedSignDate)}</span></div>
                      <ProgressBar p={progress.data?.[c.id]} />
                    </button>
                  ))}
                </div>
              )
          ) : (
            <DataTable caption={t('ctr.contract.list')} columns={current && !narrow ? columns.filter((c) => c.key !== 'transaction') : columns} rows={rows} rowKey={(c) => c.id} loading={q.isPending}
              error={q.isError ? q.error : undefined} onRetry={() => void q.refetch()} empty={t('ctr.contract.empty')} sort={sort}
              onSortChange={(s) => { setSort(s); setPage(1); }} onRowClick={(c) => setSelected(c.id)} rowLabel={(c) => c.contractNo} selectedKey={selected} />
          )}
          <div className="flex flex-wrap items-center justify-between gap-2 border-t border-line px-3 py-2">
            {chosen.length > 0 ? (
              <div className="flex flex-wrap items-center gap-2" role="toolbar" aria-label={t('ctr.list2.bulk')} data-testid="contract-bulk">
                <span className="text-sm text-ink-muted">{t('ctr.list2.selected', { n: chosen.length })}</span>
                {perms.create && perms.check && (
                  <Tooltip content={t('ctr.list2.submitHint', { n: submittable.length, total: chosen.length })}>
                    <span><Button size="sm" icon={<Send className="h-3.5 w-3.5" aria-hidden />} disabled={submittable.length === 0} loading={busy}
                      onClick={() => void submitMany(submittable)}>{t('ctr.action.submitReview')} ({submittable.length})</Button></span>
                  </Tooltip>
                )}
                <Button size="sm" icon={<FileSpreadsheet className="h-3.5 w-3.5" aria-hidden />} onClick={() => void exportCsv(chosen)}>{t('ctr.list2.exportExcel')}</Button>
                <Tooltip content={t('ctr.list2.noDelete')}>
                  <span><Button size="sm" disabled icon={<Ban className="h-3.5 w-3.5" aria-hidden />}>{t('ctr.list2.delete')}</Button></span>
                </Tooltip>
                <Button size="sm" variant="ghost" icon={<X className="h-3.5 w-3.5" aria-hidden />} onClick={() => setChecked(new Map())}>{t('ctr.list2.clear')}</Button>
              </div>
            ) : <span className="num text-caption text-ink-muted">{t('ctr.list2.count', { n: q.data?.total ?? 0 })}</span>}
            <div className="flex flex-wrap items-center gap-3">
              <label className="flex items-center gap-2 text-caption text-ink-muted">
                {t('ctr.list2.show')}
                <select className="h-8 rounded-md border border-line-strong bg-surface px-2 text-sm text-ink" value={pageSize} aria-label={t('ctr.list2.pageSize')}
                  onChange={(e) => { setPageSize(Number(e.target.value)); setPage(1); }}>
                  {PAGE_SIZES.map((n) => <option key={n} value={n}>{t('ctr.list2.perPage', { n })}</option>)}
                </select>
              </label>
              {q.data && q.data.total > 0 && <Pagination page={page} pageSize={q.data.pageSize} total={q.data.total} onPageChange={setPage} />}
            </div>
          </div>
        </div>
        {current && !narrow && (
          <ContractPanel c={current} party={party(current.transactionId)} projectLabel={projectLabel(current.projectId)} progress={progress.data?.[current.id]}
            onClose={() => setSelected(null)} submitting={busy} onSubmit={canSubmit(current) ? () => void submitMany([current]) : null} />
        )}
      </div>
    </>
  );
}
