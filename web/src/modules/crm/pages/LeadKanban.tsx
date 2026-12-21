import { useQueryClient } from '@tanstack/react-query';
import {
  Ban, BadgeCheck, ChevronsLeftRight, ChevronsRightLeft, CircleCheck, CircleX, Clock, LoaderCircle, Megaphone, PhoneCall, UserPlus, type LucideIcon,
} from 'lucide-react';
import { memo, useCallback, useEffect, useMemo, useRef, useState, type DragEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { Avatar, Button, Dialog, ErrorState, IconButton, SegmentedControl, Skeleton, cx, useToast } from '../../../design-system';
import { OverflowMenu as MenuButton, type MenuItem } from '../../../design-system/OverflowMenu';
import { useUserNames } from '../../../domain-ui/UserPicker';
import { CATALOGUES, catalogueLabel, useCatalogue } from '../../../platform/catalogue/catalogue';
import { elapsedSince, formatDateTime, formatRelative } from '../../../platform/format';
import { http } from '../../../platform/http/client';
import { useCan } from '../../../platform/permissions/useCan';
import { LEAD_NEXT, useCampaignOptions, useLeads, useProjectOptions, type Lead, type LeadListItem } from '../api';
import { ActivityForm, ConvertDialog, LeadLostDialog, LeadReopenDialog, StatusDialog } from './leadDialogs';

/** Filters shared with the list and the report views (one data source: GET /crm/leads with the same parameters). */
export type LeadBoardFilters = {
  projectId?: number; sourceChannel?: string; assignedUserId?: number; campaignId?: number; search?: string; createdFrom?: string; createdTo?: string;
};

/** Board columns, in pipeline order: the real crm.Lead statuses (DUPLICATE is handled on the duplicates page, not on the board). */
export const BOARD_STATUSES = ['NEW', 'CONTACTING', 'QUALIFIED', 'CONVERTED', 'LOST', 'UNQUALIFIED'] as const;
type BoardStatus = (typeof BOARD_STATUSES)[number];

/** What the current user may do to a lead, mirroring the gates of LeadDetailPage (UX only – the server checks again). */
export type LeadMovePerms = { update: boolean; convert: boolean; reopen: boolean; activity: boolean };
const ALL_PERMS: LeadMovePerms = { update: true, convert: true, reopen: true, activity: true };

/** The command behind a move: every one of them needs a reason or a confirmation (backend state machine, LeadService.ManualTransitions). */
export type MoveKind = 'activity' | 'status' | 'lost' | 'convert' | 'reopen';

/**
 * Columns a lead in `status` may be moved to on the board.
 * - LEAD_NEXT (manual transitions, crm.lead.update): CONTACTING → QUALIFIED / UNQUALIFIED, and → LOST from NEW / CONTACTING / QUALIFIED (close-lost).
 * - NEW → CONTACTING only through a completed activity (crm.activity.manage): the first contact moves the lead.
 * - QUALIFIED → CONVERTED only through /convert (crm.lead.convert).
 * - LOST / UNQUALIFIED → CONTACTING only through /reopen (crm.lead.update + crm.lead.reopen, reason required).
 */
export function allowedTargets(status: string, perms: LeadMovePerms): string[] {
  const out: string[] = [];
  if (status === 'NEW' && perms.activity) out.push('CONTACTING');
  if ((status === 'LOST' || status === 'UNQUALIFIED') && perms.update && perms.reopen) out.push('CONTACTING');
  if (perms.update) for (const s of LEAD_NEXT[status] ?? []) if (!out.includes(s)) out.push(s);
  if (status === 'QUALIFIED' && perms.convert) out.push('CONVERTED');
  return BOARD_STATUSES.filter((s) => out.includes(s));
}

/** Which dialog carries a move (only meaningful for a pair returned by allowedTargets). */
export function moveKind(from: string, to: string): MoveKind {
  if (to === 'LOST') return 'lost';
  if (to === 'CONVERTED') return 'convert';
  if (to === 'CONTACTING') return from === 'NEW' ? 'activity' : 'reopen';
  return 'status';
}

/** i18n key (under crm.kanban.reason) explaining why a column does not accept the dragged lead. */
export function blockedReason(from: string, to: string): 'noPermission' | 'toNew' | 'toConverted' | 'closed' | 'notAllowed' {
  if (allowedTargets(from, ALL_PERMS).includes(to)) return 'noPermission';
  if (from === 'CONVERTED' || from === 'DUPLICATE') return 'closed';
  if (to === 'NEW') return 'toNew';
  if (to === 'CONVERTED') return 'toConverted';
  return 'notAllowed';
}

const TONES: Record<BoardStatus, { icon: LucideIcon; chip: string; dot: string }> = {
  NEW: { icon: UserPlus, chip: 'bg-primary-soft text-primary', dot: 'bg-primary' },
  CONTACTING: { icon: PhoneCall, chip: 'bg-ai-soft text-ai', dot: 'bg-ai' },
  QUALIFIED: { icon: BadgeCheck, chip: 'bg-warning-soft text-warning-fg', dot: 'bg-warning' },
  CONVERTED: { icon: CircleCheck, chip: 'bg-success-soft text-success-fg', dot: 'bg-success' },
  LOST: { icon: CircleX, chip: 'bg-surface-2 text-ink-muted', dot: 'bg-ink-subtle' },
  UNQUALIFIED: { icon: Ban, chip: 'bg-surface-2 text-ink-subtle', dot: 'bg-line-strong' },
};

const FIRST_PAGE = 30;
const PAGE_STEP = 30;
const MAX_PAGE = 200;
const CAMPAIGN_PAGE = 200;

type Drag = { id: number; from: string } | null;
type Move = { id: number; from: string; to: string; kind: MoveKind; lead: Lead | null } | null;
type Lookups = { project: (id: number | null) => string | null; source: (code: string) => string };

const columnBodyCls = 'flex max-h-[calc(100vh-21rem)] min-h-[10rem] flex-col gap-2 overflow-y-auto overscroll-contain p-2';

export function LeadKanban({ filters, onOpen }: { filters: LeadBoardFilters; onOpen: (id: number) => void }) {
  const { t } = useTranslation();
  const toast = useToast();
  const qc = useQueryClient();
  const [mode, setMode] = useState<'pipeline' | 'campaign'>('pipeline');
  // same gates as LeadDetailPage (crm.lead.update / convert / reopen, crm.activity.manage for the first contact)
  const update = useCan('crm.lead.update');
  const convert = useCan('crm.lead.convert');
  const reopen = useCan('crm.lead.reopen');
  const activity = useCan('crm.activity.manage');
  // one stable array per status, so memoised cards do not re-render when the board state changes
  const targets = useMemo(() => {
    const perms = { update, convert, reopen, activity };
    return Object.fromEntries(BOARD_STATUSES.map((s) => [s, allowedTargets(s, perms)])) as Record<string, string[]>;
  }, [update, convert, reopen, activity]);

  const projects = useProjectOptions();
  const sources = useCatalogue(CATALOGUES.leadSource);
  const lookups = useMemo<Lookups>(() => {
    const byId = new Map((projects.data ?? []).map((p) => [p.id, `${p.projectCode} · ${p.projectName}`]));
    return { project: (id) => (id == null ? null : byId.get(id) ?? `#${id}`), source: (code) => catalogueLabel(sources.data, code) };
  }, [projects.data, sources.data]);

  const [collapsed, setCollapsed] = useState<Set<string>>(() => new Set(['UNQUALIFIED']));
  const toggle = useCallback((s: string) => setCollapsed((c) => { const n = new Set(c); if (n.has(s)) n.delete(s); else n.add(s); return n; }), []);

  const [drag, setDrag] = useState<Drag>(null);
  const dragRef = useRef<Drag>(null);
  const [move, setMove] = useState<Move>(null);
  const token = useRef(0);

  /**
   * No optimistic move: the backend is the source of truth. Every transition needs a reason or a confirmation under the backend rules
   * (first contact = a completed activity, close-lost = a catalogue reason, unqualified = a reason code, reopen = permission + reason, convert =
   * customer + consents), and the lead's current rowVersion. So a drop only reads the full lead and opens the matching dialog; the card stays in
   * its column with a "moving" style meanwhile. When the dialog's command succeeds, the mutation invalidates ['crm'] and every view (board, list,
   * report, drawer) refetches; a cancel or an error leaves the board exactly as the server has it.
   */
  const requestMove = useCallback((id: number, from: string, to: string) => {
    if (from === to || !targets[from]?.includes(to)) return;
    const mine = ++token.current;
    setMove({ id, from, to, kind: moveKind(from, to), lead: null });
    http.get<Lead>(`/crm/leads/${id}`).then((lead) => {
      if (token.current !== mine) return;
      if (lead.status !== from) {
        // changed elsewhere since the board was loaded: refresh instead of acting on a stale card
        setMove(null);
        toast.show({ tone: 'warning', title: t('crm.kanban.staleStatus') });
        void qc.invalidateQueries({ queryKey: ['crm'] });
        return;
      }
      setMove((m) => (m && m.id === id ? { ...m, lead } : m));
    }, () => {
      if (token.current !== mine) return;
      setMove(null);
      toast.show({ tone: 'danger', title: t('crm.kanban.loadFailed') });
    });
  }, [targets, toast, t, qc]);
  useEffect(() => () => { token.current++; }, []);
  const closeMove = useCallback(() => { token.current++; setMove(null); }, []);

  const onDragStart = useCallback((id: number, from: string) => { dragRef.current = { id, from }; setDrag(dragRef.current); }, []);
  const onDragEnd = useCallback(() => { dragRef.current = null; setDrag(null); }, []);
  const onDropOn = useCallback((to: string) => {
    const d = dragRef.current;
    dragRef.current = null;
    setDrag(null);
    if (d) requestMove(d.id, d.from, to);
  }, [requestMove]);

  const filterKey = JSON.stringify(filters);
  return (
    <div className="flex flex-col gap-3">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <SegmentedControl label={t('crm.kanban.mode')} value={mode} onChange={setMode}
          options={[{ value: 'pipeline', label: t('crm.kanban.modePipeline') }, { value: 'campaign', label: t('crm.kanban.modeCampaign'), icon: <Megaphone /> }]} />
        <p className="text-caption text-ink-muted">{mode === 'pipeline' ? t('crm.kanban.dragHint') : null}</p>
      </div>
      {mode === 'pipeline' ? (
        <div role="list" aria-label={t('crm.kanban.board')} className="flex items-start gap-3 overflow-x-auto pb-2">
          {BOARD_STATUSES.map((s) => (
            <StatusColumn key={`${s}|${filterKey}`} status={s} filters={filters} collapsed={collapsed.has(s)} onToggle={toggle}
              drag={drag} targets={targets} lookups={lookups} movingId={move?.id ?? null}
              onOpen={onOpen} onDragStart={onDragStart} onDragEnd={onDragEnd} onDropOn={onDropOn} onMove={requestMove} />
          ))}
        </div>
      ) : (
        <CampaignBoard filters={filters} lookups={lookups} onOpen={onOpen} />
      )}
      {move?.lead && move.kind === 'activity' && (
        <Dialog open title={t('crm.kanban.firstContactTitle')} description={t('crm.kanban.firstContactHint')} onClose={closeMove}>
          <ActivityForm leadId={move.lead.id} onDone={closeMove} />
        </Dialog>
      )}
      {move?.lead && move.kind === 'status' && <StatusDialog lead={move.lead} to={move.to} onClose={closeMove} />}
      {move?.lead && move.kind === 'lost' && <LeadLostDialog lead={move.lead} onClose={closeMove} />}
      {move?.lead && move.kind === 'reopen' && <LeadReopenDialog lead={move.lead} onClose={closeMove} />}
      {move?.lead && move.kind === 'convert' && <ConvertDialog lead={move.lead} onClose={closeMove} />}
    </div>
  );
}

function ColumnHeader({ title, count, caption, chip, dot, icon: Icon, collapseLabel, onCollapse }: {
  title: string; count: number | null; caption: string | null; chip: string; dot: string; icon: LucideIcon; collapseLabel?: string; onCollapse?: () => void;
}) {
  return (
    <div className="sticky top-0 z-[1] flex items-start gap-2.5 rounded-t-lg border-b border-line bg-surface px-3 py-2.5">
      <span aria-hidden className={cx('mt-0.5 inline-flex h-8 w-8 shrink-0 items-center justify-center rounded-md', chip)}><Icon className="h-4 w-4" /></span>
      <div className="min-w-0 flex-1">
        <h3 className="flex items-center gap-1.5 truncate text-sm font-semibold text-ink">
          <span aria-hidden className={cx('h-1.5 w-1.5 shrink-0 rounded-full', dot)} />{title}
        </h3>
        <div className="flex items-baseline gap-2">
          <span className="num text-title-sm font-semibold text-ink">{count ?? '–'}</span>
          {caption && <span className="truncate text-caption text-ink-muted">{caption}</span>}
        </div>
      </div>
      {onCollapse && collapseLabel && (
        <IconButton size="sm" label={collapseLabel} icon={<ChevronsRightLeft className="h-4 w-4" aria-hidden />} onClick={onCollapse} />
      )}
    </div>
  );
}

function StatusColumn({ status, filters, collapsed, onToggle, drag, targets, lookups, movingId, onOpen, onDragStart, onDragEnd, onDropOn, onMove }: {
  status: BoardStatus; filters: LeadBoardFilters; collapsed: boolean; onToggle: (s: string) => void; drag: Drag;
  targets: Record<string, string[]>; lookups: Lookups; movingId: number | null; onOpen: (id: number) => void;
  onDragStart: (id: number, from: string) => void; onDragEnd: () => void; onDropOn: (to: string) => void; onMove: (id: number, from: string, to: string) => void;
}) {
  const { t } = useTranslation();
  const [pageSize, setPageSize] = useState(FIRST_PAGE);
  const q = useLeads({ ...filters, status, page: 1, pageSize });
  const items = q.data?.items ?? [];
  const names = useUserNames(items.map((l) => l.assignedUserId));
  const [over, setOver] = useState(false);
  const tone = TONES[status];
  const title = t(`crm.kanban.col.${status}`);
  const total = q.data?.total ?? null;

  const dragging = !!drag && drag.from !== status;
  const accepts = dragging && !!targets[drag.from]?.includes(status);
  const reason = dragging && !accepts
    ? t(`crm.kanban.reason.${blockedReason(drag.from, status)}`, { from: t(`crm.kanban.col.${drag.from}`, { defaultValue: drag.from }), to: title })
    : null;

  const dropProps = {
    onDragOver: (e: DragEvent) => { if (!accepts) return; e.preventDefault(); if (e.dataTransfer) e.dataTransfer.dropEffect = 'move'; if (!over) setOver(true); },
    onDragLeave: (e: DragEvent) => { if (!e.currentTarget.contains(e.relatedTarget as Node | null)) setOver(false); },
    onDrop: (e: DragEvent) => { e.preventDefault(); setOver(false); if (accepts) onDropOn(status); },
  };

  if (collapsed) {
    return (
      <section role="listitem" aria-label={title} title={reason ?? undefined} {...dropProps}
        className={cx('flex w-12 shrink-0 flex-col items-center gap-2 rounded-lg border border-line bg-surface py-2 shadow-card transition-opacity',
          accepts && 'ring-2 ring-primary/40', reason && 'opacity-50', over && 'bg-primary-soft')}>
        <IconButton size="sm" label={t('crm.kanban.expand', { name: title })} icon={<ChevronsLeftRight className="h-4 w-4" aria-hidden />}
          onClick={() => onToggle(status)} />
        <span aria-hidden className={cx('h-2 w-2 rounded-full', tone.dot)} />
        <span className="num text-sm font-semibold text-ink">{total ?? '–'}</span>
        <span className="text-caption font-medium text-ink-muted [writing-mode:vertical-rl]">{title}</span>
      </section>
    );
  }

  return (
    <section role="listitem" aria-label={title} title={reason ?? undefined} {...dropProps}
      className={cx('relative flex w-[17.5rem] shrink-0 flex-col rounded-lg border border-line bg-canvas shadow-card transition-[opacity,box-shadow] duration-fast 2xl:w-auto 2xl:min-w-[16rem] 2xl:flex-1',
        accepts && 'ring-2 ring-primary/40', over && 'ring-primary', reason && 'opacity-50')}>
      <ColumnHeader title={title} count={total} chip={tone.chip} dot={tone.dot} icon={tone.icon}
        caption={total === null ? null : items.length < total ? t('crm.kanban.totalShown', { count: total, shown: items.length }) : t('crm.kanban.total', { count: total })}
        collapseLabel={t('crm.kanban.collapse', { name: title })} onCollapse={() => onToggle(status)} />
      {reason && <p className="border-b border-line bg-surface-2 px-3 py-1.5 text-caption text-ink-muted">{reason}</p>}
      {accepts && <p className={cx('border-b border-line px-3 py-1.5 text-caption font-medium', over ? 'bg-primary-soft text-primary' : 'text-primary')}>{t('crm.kanban.dropHere')}</p>}
      <div className={columnBodyCls}>
        {q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} />
          : q.isPending ? <><Skeleton className="h-24" /><Skeleton className="h-24" /></>
          : items.length === 0 ? <p className="py-6 text-center text-caption text-ink-subtle">{t('crm.kanban.empty')}</p>
          : items.map((l) => (
            <LeadCard key={l.id} lead={l} projectLabel={lookups.project(l.projectId)} sourceLabel={lookups.source(l.sourceChannel)}
              assigneeName={l.assignedUserId ? names.data?.[l.assignedUserId] ?? `#${l.assignedUserId}` : null}
              targets={targets[l.status] ?? NONE} pending={movingId === l.id} draggable
              onOpen={onOpen} onDragStart={onDragStart} onDragEnd={onDragEnd} onMove={onMove} />
          ))}
        {total !== null && items.length < total && pageSize < MAX_PAGE && (
          <Button variant="ghost" size="sm" loading={q.isFetching} onClick={() => setPageSize((n) => Math.min(MAX_PAGE, n + PAGE_STEP))}>
            {t('crm.kanban.loadMore')}
          </Button>
        )}
      </div>
    </section>
  );
}

const NONE: string[] = [];

const LeadCard = memo(function LeadCard({ lead: l, projectLabel, sourceLabel, assigneeName, targets, pending, draggable, onOpen, onDragStart, onDragEnd, onMove }: {
  lead: LeadListItem; projectLabel: string | null; sourceLabel: string; assigneeName: string | null; targets: string[]; pending: boolean; draggable: boolean;
  onOpen: (id: number) => void; onDragStart?: (id: number, from: string) => void; onDragEnd?: () => void; onMove?: (id: number, from: string, to: string) => void;
}) {
  const { t } = useTranslation();
  const canDrag = draggable && !pending && targets.length > 0 && !!onDragStart;
  const late = l.isOverdue ? elapsedSince(l.firstContactDueAt) : null;
  const red = !late || late.hours >= 24;
  const menu: MenuItem[] = [
    { key: 'open', label: t('crm.kanban.open'), onSelect: () => onOpen(l.id) },
    ...(onMove && !pending ? targets.map((to, i) => ({
      key: to, label: t('crm.kanban.moveTo', { name: t(`crm.kanban.col.${to}`) }), danger: to === 'LOST', separated: i === 0,
      onSelect: () => onMove(l.id, l.status, to),
    })) : []),
  ];
  return (
    <article draggable={canDrag} aria-busy={pending || undefined}
      onDragStart={canDrag ? (e) => { e.dataTransfer?.setData('text/plain', String(l.id)); if (e.dataTransfer) e.dataTransfer.effectAllowed = 'move'; onDragStart(l.id, l.status); } : undefined}
      onDragEnd={canDrag ? onDragEnd : undefined}
      className={cx('group relative rounded-md border border-line bg-surface p-3 shadow-card transition-shadow duration-fast hover:shadow-popover',
        canDrag && 'cursor-grab active:cursor-grabbing', pending && 'animate-pulse border-dashed border-primary/50 opacity-70')}>
      {/* the whole card opens the lead; the "…" menu sits above this stretched button */}
      <button type="button" className="absolute inset-0 z-0 rounded-md focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-focus"
        aria-label={`${l.leadCode} · ${l.fullName}`} onClick={() => onOpen(l.id)} />
      <div className="pointer-events-none relative flex items-start gap-2.5">
        <Avatar name={l.fullName} size="sm" />
        <div className="min-w-0 flex-1">
          <p className="truncate text-sm font-semibold text-ink">{l.fullName}</p>
          <p className="num truncate text-caption"><span className="text-link">{l.leadCode}</span>
            {(l.phoneMasked ?? l.emailMasked) && <span className="text-ink-muted"> · {l.phoneMasked ?? l.emailMasked}</span>}</p>
        </div>
        <span className="pointer-events-auto relative z-[1] -mr-1 -mt-1">
          <MenuButton items={menu} label={t('crm.kanban.cardActions', { code: l.leadCode })} />
        </span>
      </div>
      <dl className="pointer-events-none relative mt-2 grid grid-cols-[auto_minmax(0,1fr)] gap-x-2 gap-y-0.5 text-caption">
        <dt className="text-ink-subtle">{t('crm.lead.source')}</dt><dd className="truncate text-ink-muted">{sourceLabel}</dd>
        <dt className="text-ink-subtle">{t('crm.lead.project')}</dt><dd className="truncate text-ink-muted">{projectLabel ?? t('crm.kanban.noProject')}</dd>
        <dt className="text-ink-subtle">{t('crm.lead.assigned')}</dt><dd className="truncate text-ink-muted">{assigneeName ?? t('crm.kanban.noAssignee')}</dd>
      </dl>
      <div className="pointer-events-none relative mt-2 flex flex-wrap items-center gap-1.5 text-caption">
        <span className="inline-flex items-center gap-1 text-ink-subtle" title={formatDateTime(l.createdAt)}>
          <Clock className="h-3 w-3" aria-hidden /><span className="num">{formatRelative(l.createdAt)}</span>
        </span>
        <span className="flex-1" />
        {l.score != null && <span className="num rounded-sm bg-primary-soft px-1.5 py-0.5 font-medium text-primary">{t('crm.kanban.score', { score: l.score })}</span>}
        {l.isOverdue && (
          <span className={cx('inline-flex items-center gap-1 rounded-sm px-1.5 py-0.5 font-medium', red ? 'bg-danger-soft text-danger-fg' : 'bg-warning-soft text-warning-fg')}
            title={late ? `${t('crm.kanban.overdue')} · ${late.text}` : undefined}>
            {t('crm.kanban.overdue')}
          </span>
        )}
        {l.status === 'CONVERTED' && <span className="rounded-sm bg-success-soft px-1.5 py-0.5 font-medium text-success-fg">{t('crm.kanban.converted')}</span>}
        {l.status === 'LOST' && <span className="rounded-sm bg-surface-2 px-1.5 py-0.5 font-medium text-ink-muted">{t('crm.kanban.lost')}</span>}
        {pending && (
          <span className="inline-flex items-center gap-1 font-medium text-primary"><LoaderCircle className="h-3 w-3 animate-spin" aria-hidden />{t('crm.kanban.moving')}</span>
        )}
      </div>
    </article>
  );
});

/** Campaign grouping, client-side over at most CAMPAIGN_PAGE latest leads of the same filters (read-only: no drag here). */
export function groupByCampaign(items: readonly LeadListItem[], order: readonly number[]): { key: string; campaignId: number | null; items: LeadListItem[] }[] {
  const groups = new Map<number | null, LeadListItem[]>();
  for (const l of items) {
    const k = l.campaignId ?? null;
    const g = groups.get(k);
    if (g) g.push(l); else groups.set(k, [l]);
  }
  const rank = (k: number | null) => (k === null ? Number.MAX_SAFE_INTEGER : order.includes(k) ? order.indexOf(k) : order.length);
  return [...groups.entries()]
    .sort(([a, x], [b, y]) => rank(a) - rank(b) || y.length - x.length || (a ?? 0) - (b ?? 0))
    .map(([campaignId, list]) => ({ key: campaignId === null ? 'none' : String(campaignId), campaignId, items: list }));
}

function CampaignBoard({ filters, lookups, onOpen }: { filters: LeadBoardFilters; lookups: Lookups; onOpen: (id: number) => void }) {
  const { t } = useTranslation();
  const canCampaigns = useCan('mkt.campaign.view');
  const campaigns = useCampaignOptions(canCampaigns);
  const q = useLeads({ ...filters, page: 1, pageSize: CAMPAIGN_PAGE });
  const items = useMemo(() => q.data?.items ?? [], [q.data]);
  const names = useUserNames(items.map((l) => l.assignedUserId));
  const options = campaigns.data;
  const groups = useMemo(() => groupByCampaign(items, (options ?? []).map((c) => c.id)), [items, options]);
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const title = (id: number | null) => {
    if (id === null) return t('crm.kanban.noCampaign');
    const c = options?.find((x) => x.id === id);
    // a campaign that is not in the (active) option list keeps its own column: it is not "no campaign"
    return c ? `${c.campaignCode} · ${c.campaignName}` : t('crm.kanban.campaignUnknown', { id });
  };
  return (
    <>
      <p className="text-caption text-ink-muted">
        {t('crm.kanban.campaignCaption', { max: CAMPAIGN_PAGE, shown: items.length, total: q.data?.total ?? 0 })}
      </p>
      <div role="list" aria-label={t('crm.kanban.modeCampaign')} className="flex items-start gap-3 overflow-x-auto pb-2">
        {q.isPending ? <Skeleton className="h-64 w-[17.5rem]" />
          : groups.length === 0 ? <p className="py-6 text-caption text-ink-subtle">{t('crm.kanban.empty')}</p>
          : groups.map((g) => (
            <section key={g.key} role="listitem" aria-label={title(g.campaignId)}
              className="flex w-[17.5rem] shrink-0 flex-col rounded-lg border border-line bg-canvas shadow-card">
              <ColumnHeader title={title(g.campaignId)} count={g.items.length} caption={t('crm.kanban.groupCount', { count: g.items.length })}
                chip={g.campaignId === null ? 'bg-surface-2 text-ink-muted' : 'bg-primary-soft text-primary'} dot={g.campaignId === null ? 'bg-ink-subtle' : 'bg-primary'}
                icon={Megaphone} />
              <div className={columnBodyCls}>
                {g.items.map((l) => (
                  <LeadCard key={l.id} lead={l} projectLabel={lookups.project(l.projectId)} sourceLabel={lookups.source(l.sourceChannel)}
                    assigneeName={l.assignedUserId ? names.data?.[l.assignedUserId] ?? `#${l.assignedUserId}` : null}
                    targets={NONE} pending={false} draggable={false} onOpen={onOpen} />
                ))}
              </div>
            </section>
          ))}
      </div>
    </>
  );
}
