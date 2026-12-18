import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import type { TFunction } from 'i18next';
import { Link, useSearchParams } from 'react-router';
import { Button, Card, Dialog, EmptyState, ErrorState, Loading, PageHeader, cx } from '../../../design-system';
import { formatDateTime, formatNumber } from '../../../platform/format';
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
          <textarea className="min-h-20 rounded-md border border-line-strong bg-surface px-2 py-1.5 text-sm" maxLength={2000} value={comment} onChange={(e) => setComment(e.target.value)} />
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
    <Card
      title={task.title}
      actions={
        inbox &&
        task.status === 'PENDING' && (
          <div className="flex flex-wrap gap-2">
            <Button onClick={() => setAction('RETURN')}>{t('approval.actions.RETURN')}</Button>
            <Button variant="danger" onClick={() => setAction('REJECT')}>
              {t('approval.actions.REJECT')}
            </Button>
            <Button variant="primary" onClick={() => setAction('APPROVE')}>
              {t('approval.actions.APPROVE')}
            </Button>
          </div>
        )
      }
    >
      <dl className="mb-3 grid grid-cols-2 gap-x-4 gap-y-1 text-sm sm:grid-cols-4">
        <dt className="text-ink-muted">{t('approval.documentType')}</dt>
        <dd>{docLabel(t, task.documentType)}</dd>
        <dt className="text-ink-muted">{t('approval.documentNo')}</dt>
        <dd className="font-mono">{task.documentNo ?? '—'}</dd>
        <dt className="text-ink-muted">{t('approval.step')}</dt>
        <dd>
          {task.stepNo}. {task.stepName}
        </dd>
        <dt className="text-ink-muted">{t('approval.amount')}</dt>
        <dd className="tabular-nums">{formatNumber(task.amount)}</dd>
        <dt className="text-ink-muted">{t('approval.submittedAt')}</dt>
        <dd>{formatDateTime(task.submittedAt)}</dd>
        <dt className="text-ink-muted">{t('approval.dueAt')}</dt>
        <dd className={cx(task.isOverdue && 'font-medium text-danger-fg')}>{formatDateTime(task.dueAt)}</dd>
      </dl>
      {link ? (
        <Link className="text-sm text-primary hover:underline" to={link}>
          {t('approval.openDocument')}
        </Link>
      ) : (
        <p className="text-sm text-ink-muted">{t('approval.noDocumentScreen')}</p>
      )}
      <h3 className="mb-1 mt-4 text-sm font-semibold">{t('approval.history')}</h3>
      {q.isPending ? (
        <Loading />
      ) : q.isError ? (
        <ErrorState error={q.error} onRetry={() => void q.refetch()} />
      ) : (
        <ol className="flex flex-col gap-1 text-sm">
          {q.data.history.map((h) => (
            <li key={h.id} className="border-l-2 border-line pl-2">
              <span className="font-medium">{t(`approval.historyActions.${h.action}`, { defaultValue: h.action })}</span> · {h.actorName ?? '—'} ·{' '}
              <span className="text-ink-muted">{formatDateTime(h.createdAt)}</span>
              {h.comment && <div className="text-ink-muted">“{h.comment}”</div>}
            </li>
          ))}
        </ol>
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

  return (
    <>
      <PageHeader title={t('approval.title')} />
      <div className="mb-3 flex gap-1" role="tablist">
        {(['inbox', 'done'] as const).map((b) => (
          <button
            key={b}
            role="tab"
            aria-selected={box === b}
            type="button"
            className={cx('rounded-md px-3 py-1.5 text-sm', box === b ? 'bg-primary text-white dark:text-navy' : 'hover:bg-surface-2')}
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
          <div className="lg:col-span-2">
            <ul className="flex flex-col gap-1 rounded-lg border border-line bg-surface p-2 text-sm">
              {q.data.items.map((x) => (
                <li key={x.taskId}>
                  <button
                    type="button"
                    className={cx('w-full rounded-md px-3 py-2 text-left hover:bg-surface-2', x.taskId === selected && 'bg-surface-2')}
                    onClick={() => set({ page: String(page), task: String(x.taskId) })}
                  >
                    <div className="flex items-center justify-between gap-2">
                      <span className="text-xs text-ink-muted">{docLabel(t, x.documentType)}</span>
                      {x.isOverdue && <span className="rounded bg-danger-soft px-1.5 text-xs text-danger-fg">{t('approval.overdue')}</span>}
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
          <div className="lg:col-span-3">{task ? <TaskDetail key={task.taskId} task={task} inbox={box === 'inbox'} /> : <EmptyState>{t('approval.choose')}</EmptyState>}</div>
        </div>
      )}
    </>
  );
}
