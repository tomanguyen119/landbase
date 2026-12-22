import { CheckCircle2, ChevronRight, Clock, CornerUpLeft, FileText, Inbox, XCircle } from 'lucide-react';
import { useEffect, useRef, useState, type KeyboardEvent } from 'react';
import { useTranslation } from 'react-i18next';
import type { TFunction } from 'i18next';
import { Link, useSearchParams } from 'react-router';
import {
  Badge, Button, Dialog, Drawer, EmptyState, ErrorState, PageHeader, Pagination, Skeleton, Tabs, Textarea, Timeline, cx, focusRing, useToast,
} from '../../../design-system';
import { collapseHistory, withCount, withSelfApproval } from '../../../domain-ui/approvalHistory';
import { OverdueMark } from '../../../domain-ui/OverdueMark';
import { useAuthStore } from '../../../platform/auth/authStore';
import { formatDateTime, formatNumber, formatVnd } from '../../../platform/format';
import { documentLink, useActTask, useInstance, useMyTasks, type TaskAction, type TaskItem } from '../api';

const docLabel = (t: TFunction, type: string): string => t(`approval.documentTypes.${type}`, { defaultValue: type });
const PAGE_SIZE = 20;

/** Single-key shortcuts of the open task (ignored while typing in a field): a = duyệt, r = từ chối, t = trả lại. */
export const SHORTCUTS: Record<string, TaskAction> = { a: 'APPROVE', r: 'REJECT', t: 'RETURN' };
const typing = (el: EventTarget | null) => el instanceof HTMLElement && (el.isContentEditable || /^(INPUT|TEXTAREA|SELECT)$/.test(el.tagName));

/** Approve / reject / return with a comment – required when rejecting or returning (the server checks it too). */
function ActDialog({ task, action, onClose }: { task: TaskItem; action: TaskAction; onClose: () => void }) {
  const { t } = useTranslation();
  const toast = useToast();
  const m = useActTask();
  const [comment, setComment] = useState('');
  const needsComment = action !== 'APPROVE';
  const invalid = needsComment && !comment.trim();
  return (
    <Dialog open title={t(`approval.actions.${action}`)} onClose={onClose} description={`${docLabel(t, task.documentType)}: ${task.title}`}>
      <form
        className="flex flex-col gap-3"
        onSubmit={(e) => {
          e.preventDefault();
          if (invalid) return;
          m.mutate({ taskId: task.taskId, action, comment: comment.trim() || null, rowVersion: task.rowVersion }, {
            onSuccess: () => { toast.show({ title: t(`approval.done.${action}`), description: task.title, tone: 'success' }); onClose(); },
          });
        }}
      >
        <Textarea label={t('approval.comment')} required={needsComment} hint={needsComment ? t('approval.commentRequired') : undefined}
          maxLength={2000} rows={4} value={comment} onChange={(e) => setComment(e.target.value)} />
        {action === 'APPROVE' && <p className="text-caption text-ink-muted">{t('approval.approveHint')}</p>}
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2">
          <Button type="button" onClick={onClose}>
            {t('app.cancel')}
          </Button>
          <Button type="submit" variant={action === 'APPROVE' ? 'primary' : 'danger'} loading={m.isPending} disabled={invalid}>
            {t(`approval.actions.${action}`)}
          </Button>
        </div>
      </form>
    </Dialog>
  );
}

/** One fact of the sheet: label over value, one line each so nothing wraps mid-fact; `sub` is a quiet second line (ui-polish 2026-12). */
function Fact({ label, children, className, sub }: { label: string; children: React.ReactNode; className?: string; sub?: React.ReactNode }) {
  return (
    <div className="min-w-0 bg-surface px-3 py-2.5">
      <dt className="truncate text-caption text-ink-subtle">{label}</dt>
      <dd className={cx('mt-0.5 truncate text-sm font-medium text-ink', className)}>{children}</dd>
      {sub && <dd className="num truncate text-caption text-ink-subtle">{sub}</dd>}
    </div>
  );
}

/** Detail of a task in a side drawer (full screen on phones), actions in the footer within thumb reach. */
function TaskDrawer({ task, inbox, onClose }: { task: TaskItem; inbox: boolean; onClose: () => void }) {
  const { t } = useTranslation();
  const myId = useAuthStore((st) => st.me?.userId);
  const q = useInstance(task.instanceId);
  const [action, setAction] = useState<TaskAction | null>(null);
  const link = documentLink(task.documentType, task.documentId);
  const canAct = inbox && task.status === 'PENDING';

  useEffect(() => {
    if (!canAct || action) return;
    const onKey = (e: globalThis.KeyboardEvent) => {
      if (e.ctrlKey || e.metaKey || e.altKey || typing(e.target)) return;
      const a = SHORTCUTS[e.key.toLowerCase()];
      if (a) { e.preventDefault(); setAction(a); }
    };
    document.addEventListener('keydown', onKey);
    return () => document.removeEventListener('keydown', onKey);
  }, [canAct, action]);

  return (
    <Drawer open size="lg" title={task.title} description={docLabel(t, task.documentType)} onClose={onClose}
      footer={canAct ? (
        <>
          <Button icon={<CornerUpLeft className="h-4 w-4" aria-hidden />} aria-keyshortcuts="t" onClick={() => setAction('RETURN')}>{t('approval.actions.RETURN')}</Button>
          <Button variant="danger" icon={<XCircle className="h-4 w-4" aria-hidden />} aria-keyshortcuts="r" onClick={() => setAction('REJECT')}>
            {t('approval.actions.REJECT')}
          </Button>
          <Button variant="primary" icon={<CheckCircle2 className="h-4 w-4" aria-hidden />} aria-keyshortcuts="a" onClick={() => setAction('APPROVE')}>
            {t('approval.actions.APPROVE')}
          </Button>
        </>
      ) : undefined}>
      <div className="flex flex-col gap-5">
        <div className="flex flex-wrap items-center gap-2">
          <Badge tone={task.status === 'PENDING' ? 'primary' : task.status === 'APPROVED' ? 'success' : task.status === 'REJECTED' ? 'danger' : 'neutral'} dot>
            {t(`approval.taskStatuses.${task.status}`, { defaultValue: task.status })}
          </Badge>
          {task.isOverdue && <Badge tone="danger" icon={<Clock />}>{t('approval.overdue')}</Badge>}
          {task.delegatedFromUserId != null && <Badge tone="info">{t('approval.delegated')}</Badge>}
          {/* ADR-129: the workflow lets the maker approve their own document – say so before they act (recorded as self-approval) */}
          {myId != null && task.submittedBy === myId && <Badge tone="warning">{t('approval.selfApproval')}</Badge>}
        </div>
        <dl className="grid grid-cols-2 gap-px overflow-hidden rounded-lg border border-line bg-line sm:grid-cols-3">
          <Fact label={t('approval.documentType')}>{docLabel(t, task.documentType)}</Fact>
          <Fact label={t('approval.documentNo')} className="font-mono">{task.documentNo ?? '—'}</Fact>
          <Fact label={t('approval.step')}>{task.stepNo}. {task.stepName}</Fact>
          <Fact label={t('approval.amount')} className="num">{task.amount == null ? '—' : formatVnd(task.amount)}</Fact>
          <Fact label={t('approval.submittedBy')} sub={formatDateTime(task.submittedAt)}>{q.data?.submittedByName ?? '—'}</Fact>
          <Fact label={t('approval.dueAt')} className={cx('num', task.isOverdue && 'text-danger-fg')}>{task.dueAt ? formatDateTime(task.dueAt) : '—'}</Fact>
        </dl>
        {link ? (
          <Link className={cx('inline-flex items-center gap-1 self-start rounded-sm text-sm font-medium text-link hover:underline', focusRing)} to={link}>
            <FileText className="h-4 w-4" aria-hidden />{t('approval.openDocument')}
          </Link>
        ) : (
          <p className="text-sm text-ink-muted">{t('approval.noDocumentScreen')}</p>
        )}
        <section aria-labelledby="approval-history">
          <h3 id="approval-history" className="mb-2 text-sm font-semibold text-ink">{t('approval.history')}</h3>
          {q.isPending ? (
            <Skeleton lines={3} />
          ) : q.isError ? (
            <ErrorState error={q.error} onRetry={() => void q.refetch()} />
          ) : (
            // repeated system reminders / escalations of the same minute fold into one line with a count (ui-polish 2026-12)
            <Timeline label={t('approval.history')} items={collapseHistory(q.data.history).map((h) => ({
              key: String(h.id),
              title: withSelfApproval(withCount(t(`approval.historyActions.${h.action}`, { defaultValue: h.action }), h.count), h, t('approval.selfApproval')),
              meta: h.actorName ? `${h.actorName} · ${formatDateTime(h.createdAt)}` : formatDateTime(h.createdAt),
              note: h.comment ?? undefined,
              tone: h.isSelfApproval ? 'warning' : /APPROV/.test(h.action) ? 'success' : /REJECT/.test(h.action) ? 'danger' : /RETURN|ESCALAT|REMIND/.test(h.action) ? 'warning' : 'default',
            }))} />
          )}
        </section>
        {canAct && <p className="hidden text-caption text-ink-subtle sm:block">{t('approval.shortcuts')}</p>}
      </div>
      {action && <ActDialog task={task} action={action} onClose={() => setAction(null)} />}
    </Drawer>
  );
}

/** ↑ / ↓ (and Home / End) move between the tasks of the list; Enter / Space open one. */
function moveFocus(e: KeyboardEvent<HTMLUListElement>) {
  const keys = ['ArrowDown', 'ArrowUp', 'Home', 'End'];
  if (!keys.includes(e.key)) return;
  const items = [...e.currentTarget.querySelectorAll<HTMLButtonElement>('button[data-task]')];
  const i = items.indexOf(document.activeElement as HTMLButtonElement);
  const next = e.key === 'Home' ? 0 : e.key === 'End' ? items.length - 1 : e.key === 'ArrowDown' ? Math.min(items.length - 1, i + 1) : Math.max(0, i - 1);
  e.preventDefault();
  items[next]?.focus();
}

/** My approval tasks across modules (03 §4): approve / reject / return. Critical approvals ask for step-up; nobody approves their own document. */
export function ApprovalInboxPage() {
  const { t } = useTranslation();
  const [params, setParams] = useSearchParams();
  const box = params.get('box') === 'done' ? 'done' : 'inbox';
  const page = Number(params.get('page') ?? '1') || 1;
  const selected = params.get('task') ? Number(params.get('task')) : null;
  const q = useMyTasks(box, page);
  const set = (next: Record<string, string>) => setParams({ box, ...next });
  const task = q.data?.items.find((x) => x.taskId === selected) ?? null;
  const lastOpened = useRef<number | null>(null);
  const close = () => {
    lastOpened.current = selected;
    set({ page: String(page) });
  };
  // Focus returns to the row of the task that was open (the drawer unmounts with the URL change).
  useEffect(() => {
    if (selected === null && lastOpened.current !== null) {
      document.querySelector<HTMLElement>(`button[data-task="${lastOpened.current}"]`)?.focus();
      lastOpened.current = null;
    }
  }, [selected]);

  const list = q.isPending ? (
    <div className="rounded-lg border border-line bg-surface p-4 shadow-card"><Skeleton lines={6} /></div>
  ) : q.isError ? (
    <ErrorState error={q.error} onRetry={() => void q.refetch()} />
  ) : q.data.items.length === 0 ? (
    <div className="rounded-lg border border-line bg-surface shadow-card">
      <EmptyState icon={box === 'inbox' ? <CheckCircle2 /> : <Inbox />} title={t(box === 'inbox' ? 'approval.emptyInbox' : 'approval.emptyDone')} />
    </div>
  ) : (
    <>
      <ul aria-label={t(`approval.boxes.${box}`)} onKeyDown={moveFocus}
        className="divide-y divide-line overflow-hidden rounded-lg border border-line bg-surface shadow-card">
        {q.data.items.map((x) => (
          <li key={x.taskId}>
            <button type="button" data-task={x.taskId} aria-current={x.taskId === selected || undefined}
              className={cx('flex w-full items-start gap-3 px-4 py-3 text-left transition-colors duration-fast hover:bg-surface-2 [@media(pointer:coarse)]:py-4',
                focusRing, 'focus-visible:-outline-offset-2', x.taskId === selected && 'bg-primary-soft')}
              onClick={() => set({ page: String(page), task: String(x.taskId) })}>
              <span className="min-w-0 flex-1">
                <span className="flex flex-wrap items-center gap-2">
                  <span className="text-caption text-ink-muted">{docLabel(t, x.documentType)}</span>
                  {x.documentNo && <span className="font-mono text-caption text-ink-muted">{x.documentNo}</span>}
                  {/* one calm overdue signal (dot + "Quá hạn · 3 giờ") instead of a red badge plus a red date */}
                  <OverdueMark show={x.isOverdue} label={t('approval.overdue')} since={x.dueAt} />
                  {box === 'done' && <Badge size="sm">{t(`approval.taskStatuses.${x.status}`, { defaultValue: x.status })}</Badge>}
                </span>
                <span className="mt-0.5 block font-medium text-ink">{x.title}</span>
                <span className="mt-0.5 block text-caption text-ink-muted">
                  {x.stepNo}. {x.stepName} · <span className="num">{formatDateTime(box === 'done' ? x.actedAt : x.submittedAt)}</span>
                  {box === 'inbox' && x.dueAt && <> · {t('approval.dueAt')} <span className="num">{formatDateTime(x.dueAt)}</span></>}
                </span>
              </span>
              {x.amount != null && <span className="num shrink-0 whitespace-nowrap pt-4 text-sm font-medium text-ink">{formatVnd(x.amount)}</span>}
              <ChevronRight className="mt-4 h-4 w-4 shrink-0 text-ink-subtle" aria-hidden />
            </button>
          </li>
        ))}
      </ul>
      {q.data.total > q.data.pageSize && (
        <Pagination className="mt-3" page={page} pageSize={q.data.pageSize || PAGE_SIZE} total={q.data.total} onPageChange={(p) => set({ page: String(p) })} />
      )}
    </>
  );

  return (
    <div className="mx-auto flex max-w-4xl flex-col">
      <PageHeader title={t('approval.title')} description={t('approval.description')} />
      <Tabs label={t('approval.title')} value={box} onChange={(b) => setParams({ box: b })}
        items={(['inbox', 'done'] as const).map((b) => ({ id: b, label: t(`approval.boxes.${b}`),
          badge: b === box && q.data && q.data.total > 0 ? formatNumber(q.data.total) : undefined }))}>
        {list}
      </Tabs>
      {task && <TaskDrawer key={task.taskId} task={task} inbox={box === 'inbox'} onClose={close} />}
    </div>
  );
}
