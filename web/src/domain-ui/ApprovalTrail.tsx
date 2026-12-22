import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Badge, Button, Card, ErrorState, Input, Skeleton, Timeline, controlCls, cx, focusRing, type Tone } from '../design-system';
import { useCan } from '../platform/permissions/useCan';
import { formatDateTime } from '../platform/format';
import { collapseHistory, withCount, withSelfApproval } from './approvalHistory';
import { http } from '../platform/http/client';

type Trail = {
  id: number; status: string; currentStepNo: number; submittedByName: string | null; submittedAt: string; completedAt: string | null;
  tasks: { id: number; stepNo: number; stepName: string; assigneeName: string | null; status: string; actedAt: string | null; comment: string | null }[];
  history: { id: number; action: string; actorName: string | null; comment: string | null; createdAt: string; isSelfApproval?: boolean }[];
};

/**
 * Approval trail of a document (GET /wf/documents/{type}/{id}): the latest workflow instance the user may see – steps, who acted, comments.
 * Acting happens in the approval inbox. An administrator holding wf.instance.admin may move a stuck pending task to another approver
 * (ADR-068: reason required, never to themselves; the server checks the new approver holds the approve permission).
 */
export function ApprovalTrail({ documentType, documentId }: { documentType: string; documentId: number }) {
  const { t } = useTranslation();
  const canReassign = useCan('wf.instance.admin');
  const [moving, setMoving] = useState<number | null>(null);
  const q = useQuery({
    queryKey: ['wf', 'document', documentType, documentId],
    queryFn: ({ signal }) => http.get<Trail | null>(`/wf/documents/${documentType}/${documentId}`, undefined, signal),
  });
  return (
    <Card title={t('approval.trail')}>
      {q.isPending ? <Skeleton lines={3} /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : !q.data ? (
        <p className="text-sm text-ink-muted">{t('approval.notSubmitted')}</p>
      ) : (
        <div className="grid gap-3 text-sm">
          <p className="flex flex-wrap items-center gap-2">
            <Badge tone={trailTone(q.data.status)} dot>{t(`approval.instanceStatus.${q.data.status}`, { defaultValue: q.data.status })}</Badge>
            <span>{q.data.submittedByName ?? '—'}</span>
            <span className="num text-caption text-ink-muted">{formatDateTime(q.data.submittedAt)}</span>
          </p>
          <ol className="grid gap-0">{q.data.tasks.map((x, i) => (
            <li key={x.id} className="relative flex gap-3 pb-3 last:pb-0">
              {i < q.data!.tasks.length - 1 && <span aria-hidden className="absolute left-3 top-6 h-[calc(100%-1.25rem)] w-px bg-line" />}
              <span aria-hidden className={cx('num z-[1] flex h-6 w-6 shrink-0 items-center justify-center rounded-full text-caption font-semibold',
                x.status === 'PENDING' ? 'bg-primary-soft text-primary-dark' : 'bg-surface-2 text-ink-muted')}>{x.stepNo}</span>
              <div className="flex min-w-0 flex-1 flex-col gap-0.5">
                <div className="flex flex-wrap items-center gap-2">
                  <span className="font-medium">{x.stepName}</span>
                  <Badge size="sm" tone={trailTone(x.status)}>{t(`approval.taskStatuses.${x.status}`, { defaultValue: x.status })}</Badge>
                </div>
                <div className="flex flex-wrap gap-x-2 text-caption text-ink-muted">
                  <span className="text-ink">{x.assigneeName ?? '—'}</span>
                  {x.actedAt && <span className="num">{formatDateTime(x.actedAt)}</span>}
                </div>
                {x.comment && <p className="text-ink-muted">“{x.comment}”</p>}
                {canReassign && q.data?.status === 'PENDING' && x.status === 'PENDING' && moving !== x.id && (
                  <button type="button" className={cx('self-start rounded text-caption font-medium text-primary hover:underline', focusRing)} onClick={() => setMoving(x.id)}>
                    {t('approval.reassign')}
                  </button>
                )}
                {moving === x.id && <ReassignForm taskId={x.id} onDone={() => { setMoving(null); void q.refetch(); }} />}
              </div>
            </li>
          ))}</ol>
          {q.data.history.length > 0 && (
            // repeated reminders / escalations collapse into one step with a count (ui-polish 2026-12)
            <details className="rounded-lg border border-line px-3 py-2">
              <summary className={cx('cursor-pointer rounded text-ink-muted hover:text-ink', focusRing)}>{t('approval.history')}</summary>
              <div className="mt-3">
                <Timeline label={t('approval.history')} items={collapseHistory(q.data.history).map((h) => ({
                  key: String(h.id),
                  title: withSelfApproval(withCount(t(`approval.historyActions.${h.action}`, { defaultValue: h.action }), h.count), h, t('approval.selfApproval')),
                  meta: <><span>{h.actorName ?? '—'}</span><span className="num">{formatDateTime(h.createdAt)}</span></>,
                  note: h.comment ? `“${h.comment}”` : undefined,
                  tone: h.isSelfApproval ? 'warning' as const : 'neutral' as const,
                }))} />
              </div>
            </details>
          )}
        </div>
      )}
    </Card>
  );
}

/** Badge colour of an instance or task status. */
export function trailTone(status: string): Tone {
  if (status === 'APPROVED') return 'success';
  if (status === 'REJECTED') return 'danger';
  if (status === 'PENDING') return 'warning';
  if (status === 'RETURNED') return 'info';
  return 'neutral';
}

type Colleague = { id: number; userName: string; fullName: string };

function ReassignForm({ taskId, onDone }: { taskId: number; onDone: () => void }) {
  const { t } = useTranslation();
  const qc = useQueryClient();
  const [search, setSearch] = useState('');
  const [to, setTo] = useState<Colleague | null>(null);
  const [reason, setReason] = useState('');
  const people = useQuery({ queryKey: ['core', 'user-directory', search], enabled: search.trim().length >= 2,
    queryFn: ({ signal }) => http.get<Colleague[]>('/core/user-directory', { q: search.trim() }, signal) });
  const move = useMutation({
    mutationFn: () => http.post(`/wf/tasks/${taskId}/reassign`, { toUserId: to!.id, reason }),
    onSuccess: () => { void qc.invalidateQueries({ queryKey: ['wf'] }); onDone(); },
  });
  return (
    <form className="mt-1 grid w-full gap-2 rounded-lg border border-line bg-surface-2/50 p-3" onSubmit={(e) => { e.preventDefault(); if (to) move.mutate(); }}>
      <input className={controlCls} placeholder={t('approval.reassignSearch')} aria-label={t('approval.reassignSearch')}
        value={to ? `${to.fullName} (${to.userName})` : search} onChange={(e) => { setTo(null); setSearch(e.target.value); }} />
      {!to && (people.data ?? []).length > 0 && (
        <ul className="divide-y divide-line overflow-hidden rounded-md border border-line bg-surface">{people.data!.map((c) => (
          <li key={c.id}><button type="button" className={cx('w-full px-3 py-1.5 text-left hover:bg-surface-2', focusRing)} onClick={() => setTo(c)}>{c.fullName} ({c.userName})</button></li>
        ))}</ul>
      )}
      <Input label={t('approval.reassignReason')} hideLabel required placeholder={t('approval.reassignReason')} value={reason} onChange={(e) => setReason(e.target.value)} />
      {move.isError && <ErrorState error={move.error} />}
      <div className="flex gap-2">
        <Button variant="primary" size="sm" type="submit" disabled={!to || !reason.trim()} loading={move.isPending}>{t('approval.reassignConfirm')}</Button>
        <Button type="button" size="sm" variant="ghost" onClick={onDone}>{t('app.cancel')}</Button>
      </div>
    </form>
  );
}
