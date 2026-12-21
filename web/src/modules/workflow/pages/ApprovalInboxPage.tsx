import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import type { TFunction } from 'i18next';
import { Link, useSearchParams } from 'react-router';
import { ArrowLeft, ArrowRight } from 'lucide-react';
import { Button, Card, Dialog, EmptyState, ErrorState, Loading, PageHeader, Timeline, cx } from '../../../design-system';
import { OverdueMark } from '../../../domain-ui/OverdueMark';
import { collapseHistory, withCount } from '../../../domain-ui/approvalHistory';
import { formatDateTime, formatVnd } from '../../../platform/format';
import { documentLink, useActTask, useInstance, useMyTasks, type TaskAction, type TaskItem } from '../api';

const docLabel = (t: TFunction, type: string): string => t(`approval.documentTypes.${type}`, { defaultValue: type });

function ActDialog({ task, action, onClose }: { task: TaskItem; action: TaskAction; onClose: () => void }) {
  const { t } = useTranslation();
  const m = useActTask();
  const [comment, setComment] = useState('');
  const needsComment = action !== 'APPROVE';
  const invalid = needsComment && !comment.trim();
  return (
    <Dialog open title={t(`approval.actions.${action}`)} onClose={onClose}>
      <form
        className="flex flex-col gap-3"
        onSubmit={(e) => {
          e.preventDefault();
          if (invalid) return;
          m.mutate({ taskId: task.taskId, action, comment: comment.trim() || null, rowVersion: task.rowVersion }, { onSuccess: onClose });
        }}
      >
        <p className="text-sm">
          <span className="text-ink-muted">{docLabel(t, task.documentType)}:</span> {task.title}
        </p>
        <label className="flex flex-col gap-1 text-sm font-medium">
          {t('approval.comment')}
          {needsComment && <span className="text-xs font-normal text-ink-muted">{t('approval.commentRequired')}</span>}
          <textarea className="min-h-20 rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm" maxLength={2000} value={comment} onChange={(e) => setComment(e.target.value)} />
        </label>
        {action === 'APPROVE' && <p className="text-xs text-ink-muted">{t('approval.approveHint')}</p>}
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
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

function TaskDetail({ task, inbox }: { task: TaskItem; inbox: boolean }) {
  const { t } = useTranslation();
  const q = useInstance(task.instanceId);
  const [action, setAction] = useState<TaskAction | null>(null);
  const link = documentLink(task.documentType, task.documentId);
  return (
    <Card title={task.title}>
      {/* every document type gets the same fact sheet: label over value, one line each, so nothing wraps mid-fact */}
      <dl className="grid grid-cols-2 gap-px overflow-hidden rounded-lg border border-line bg-line text-sm sm:grid-cols-3">
        {[
          { k: 'type', label: t('approval.documentType'), value: docLabel(t, task.documentType) },
          { k: 'no', label: t('approval.documentNo'), value: task.documentNo ?? '—', mono: true },
          { k: 'step', label: t('approval.step'), value: `${task.stepNo}. ${task.stepName}` },
          { k: 'amount', label: t('approval.amount'), value: task.amount == null ? '—' : formatVnd(task.amount), num: true },
          { k: 'by', label: t('approval.submittedBy'), value: q.data?.submittedByName ?? '—', sub: formatDateTime(task.submittedAt) },
          { k: 'due', label: t('approval.dueAt'), value: task.dueAt ? formatDateTime(task.dueAt) : '—', danger: task.isOverdue },
        ].map((f) => (
          <div key={f.k} className="min-w-0 bg-surface px-3 py-2.5">
            <dt className="truncate text-xs text-ink-subtle">{f.label}</dt>
            <dd className={cx('mt-0.5 truncate font-medium', f.danger ? 'text-danger-fg' : 'text-ink', f.mono && 'font-mono text-[13px]', f.num && 'tabular-nums')} title={String(f.value)}>{f.value}</dd>
            {f.sub && <dd className="truncate text-xs tabular-nums text-ink-subtle">{f.sub}</dd>}
          </div>
        ))}
      </dl>
      {link && (
        <Link className="mt-3 inline-flex items-center gap-1 text-sm font-medium text-link hover:underline" to={link}>
          {t('approval.openDocument')} <ArrowRight className="h-3.5 w-3.5" aria-hidden />
        </Link>
      )}
      {inbox && task.status === 'PENDING' && (
        // the decision sits right under the facts it is about; reject and return are secondary, approve is the one primary button
        <div className="-mx-5 mt-4 flex flex-wrap items-center justify-end gap-2 border-y border-line bg-surface-2/50 px-5 py-3">
          <Button variant="ghost" onClick={() => setAction('RETURN')}>{t('approval.actions.RETURN')}</Button>
          <Button className="!text-danger-fg" onClick={() => setAction('REJECT')}>{t('approval.actions.REJECT')}</Button>
          <Button variant="primary" onClick={() => setAction('APPROVE')}>{t('approval.actions.APPROVE')}</Button>
        </div>
      )}
      <h3 className="mb-3 mt-5 text-sm font-semibold">{t('approval.history')}</h3>
      {q.isPending ? (
        <Loading />
      ) : q.isError ? (
        <ErrorState error={q.error} onRetry={() => void q.refetch()} />
      ) : (
        <Timeline items={collapseHistory(q.data.history).map((h) => ({
          key: String(h.id),
          title: withCount(t(`approval.historyActions.${h.action}`, { defaultValue: h.action }), h.count),
          meta: h.actorName ? `${h.actorName} · ${formatDateTime(h.createdAt)}` : formatDateTime(h.createdAt),
          note: h.comment ?? undefined,
          tone: /APPROV/.test(h.action) ? 'success' : /REJECT/.test(h.action) ? 'danger' : /RETURN|ESCALAT|REMIND/.test(h.action) ? 'warning' : 'default',
        }))} />
      )}
      {action && <ActDialog task={task} action={action} onClose={() => setAction(null)} />}
    </Card>
  );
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
  const pages = q.data ? Math.max(1, Math.ceil(q.data.total / q.data.pageSize)) : 1;
  // two-pane on large screens: open the first task instead of an empty right pane (phones keep the list until a task is tapped)
  const first = q.data?.items[0]?.taskId;
  useEffect(() => {
    if (selected === null && first !== undefined && window.matchMedia?.('(min-width: 1024px)').matches)
      setParams({ box, page: String(page), task: String(first) }, { replace: true });
  }, [selected, first, box, page, setParams]);

  return (
    <>
      <PageHeader title={t('approval.title')} />
      <div className="mb-4 inline-flex gap-1 rounded-lg border border-line bg-surface p-1" role="tablist">
        {(['inbox', 'done'] as const).map((b) => (
          <button
            key={b}
            role="tab"
            aria-selected={box === b}
            type="button"
            className={cx('rounded-md px-3 py-1.5 text-sm font-medium transition-colors', box === b ? 'bg-primary text-white dark:text-navy' : 'text-ink-muted hover:bg-surface-2 hover:text-ink')}
            onClick={() => setParams({ box: b })}
          >
            {t(`approval.boxes.${b}`)}
          </button>
        ))}
      </div>
      {q.isPending ? (
        <Loading />
      ) : q.isError ? (
        <ErrorState error={q.error} onRetry={() => void q.refetch()} />
      ) : q.data.items.length === 0 ? (
        <EmptyState>{t(box === 'inbox' ? 'approval.emptyInbox' : 'approval.emptyDone')}</EmptyState>
      ) : (
        <div className="grid gap-4 lg:grid-cols-5">
          {/* phones: list or detail, never both stacked (the decision buttons would sit below the whole list) */}
          <div className={cx('lg:col-span-2', task && 'hidden lg:block')}>
            <ul className="lb-card flex flex-col gap-1 rounded-xl border border-line bg-surface p-2 text-sm">
              {q.data.items.map((x) => (
                <li key={x.taskId}>
                  <button
                    type="button"
                    aria-current={x.taskId === selected || undefined}
                    className={cx('w-full rounded-lg px-3 py-2.5 text-left transition-colors hover:bg-surface-2', x.taskId === selected && 'bg-primary-soft hover:bg-primary-soft')}
                    onClick={() => set({ page: String(page), task: String(x.taskId) })}
                  >
                    <div className="flex items-center justify-between gap-2">
                      <span className="text-xs text-ink-muted">{docLabel(t, x.documentType)}</span>
                      <OverdueMark show={x.isOverdue} label={t('approval.overdue')} since={x.dueAt} />
                      {box === 'done' && <span className="text-xs text-ink-muted">{t(`approval.taskStatuses.${x.status}`, { defaultValue: x.status })}</span>}
                    </div>
                    <div className="font-medium">{x.title}</div>
                    <div className="text-xs text-ink-muted">{formatDateTime(box === 'done' ? x.actedAt : x.submittedAt)}</div>
                  </button>
                </li>
              ))}
            </ul>
            {pages > 1 && (
              <div className="mt-2 flex items-center justify-between text-sm">
                <Button disabled={page <= 1} onClick={() => set({ page: String(page - 1) })}>
                  ‹
                </Button>
                <span>
                  {page} / {pages}
                </span>
                <Button disabled={page >= pages} onClick={() => set({ page: String(page + 1) })}>
                  ›
                </Button>
              </div>
            )}
          </div>
          <div className={cx('lg:col-span-3', !task && 'hidden lg:block')}>
            {task && (
              <button type="button" className="mb-3 inline-flex items-center gap-1.5 text-sm text-ink-muted hover:text-ink lg:hidden"
                onClick={() => set({ page: String(page) })}>
                <ArrowLeft className="h-4 w-4" aria-hidden />
                {t(`approval.boxes.${box}`)}
              </button>
            )}
            {task ? <TaskDetail key={task.taskId} task={task} inbox={box === 'inbox'} /> : <EmptyState>{t('approval.choose')}</EmptyState>}
          </div>
        </div>
      )}
    </>
  );
}
