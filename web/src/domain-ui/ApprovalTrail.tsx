import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, ErrorState, Loading } from '../design-system';
import { useCan } from '../platform/permissions/useCan';
import { formatDateTime } from '../platform/format';
import { http } from '../platform/http/client';

type Trail = {
  id: number; status: string; currentStepNo: number; submittedByName: string | null; submittedAt: string; completedAt: string | null;
  tasks: { id: number; stepNo: number; stepName: string; assigneeName: string | null; status: string; actedAt: string | null; comment: string | null }[];
  history: { id: number; action: string; actorName: string | null; comment: string | null; createdAt: string }[];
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
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : !q.data ? (
        <p className="text-sm text-ink-muted">{t('approval.notSubmitted')}</p>
      ) : (
        <div className="grid gap-2 text-sm">
          <p>{t(`approval.instanceStatus.${q.data.status}`, { defaultValue: q.data.status })} · {q.data.submittedByName ?? '—'} · {formatDateTime(q.data.submittedAt)}</p>
          <ul className="grid gap-1">{q.data.tasks.map((x) => (
            <li key={x.id} className="flex flex-wrap gap-2">
              <span className="text-ink-muted">{x.stepNo}. {x.stepName}</span><span>{x.assigneeName ?? '—'}</span>
              <span>{t(`approval.taskStatuses.${x.status}`, { defaultValue: x.status })}</span>
              {x.actedAt && <span className="text-ink-muted">{formatDateTime(x.actedAt)}</span>}
              {x.comment && <span className="text-ink-muted">“{x.comment}”</span>}
              {canReassign && q.data?.status === 'PENDING' && x.status === 'PENDING' && moving !== x.id &&
                <button type="button" className="text-xs text-primary underline" onClick={() => setMoving(x.id)}>{t('approval.reassign')}</button>}
              {moving === x.id && <ReassignForm taskId={x.id} onDone={() => { setMoving(null); void q.refetch(); }} />}
            </li>
          ))}</ul>
          <details><summary className="cursor-pointer text-ink-muted">{t('approval.history')}</summary>
            <ol className="mt-1 grid gap-1">{q.data.history.map((h) => (
              <li key={h.id} className="border-l-2 border-line pl-2">
                {t(`approval.historyActions.${h.action}`, { defaultValue: h.action })} · {h.actorName ?? '—'} · <span className="text-ink-muted">{formatDateTime(h.createdAt)}</span>
                {h.comment && <div className="text-ink-muted">“{h.comment}”</div>}
              </li>
            ))}</ol>
          </details>
        </div>
      )}
    </Card>
  );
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
    <form className="mt-1 grid w-full gap-1 rounded border border-line p-2" onSubmit={(e) => { e.preventDefault(); if (to) move.mutate(); }}>
      <input className="rounded border border-line bg-surface px-2 py-1" placeholder={t('approval.reassignSearch')} aria-label={t('approval.reassignSearch')}
        value={to ? `${to.fullName} (${to.userName})` : search} onChange={(e) => { setTo(null); setSearch(e.target.value); }} />
      {!to && (people.data ?? []).length > 0 && (
        <ul className="rounded border border-line">{people.data!.map((c) => (
          <li key={c.id}><button type="button" className="w-full px-2 py-1 text-left hover:bg-surface-2" onClick={() => setTo(c)}>{c.fullName} ({c.userName})</button></li>
        ))}</ul>
      )}
      <input className="rounded border border-line bg-surface px-2 py-1" required placeholder={t('approval.reassignReason')} aria-label={t('approval.reassignReason')}
        value={reason} onChange={(e) => setReason(e.target.value)} />
      {move.isError && <ErrorState error={move.error} />}
      <div className="flex gap-2">
        <Button variant="primary" type="submit" disabled={!to || !reason.trim()} loading={move.isPending}>{t('approval.reassignConfirm')}</Button>
        <Button type="button" onClick={onDone}>{t('app.cancel')}</Button>
      </div>
    </form>
  );
}
