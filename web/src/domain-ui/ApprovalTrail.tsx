import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, ErrorState, Loading, Timeline } from '../design-system';
import { useCan } from '../platform/permissions/useCan';
import { formatDateTime } from '../platform/format';
import { collapseHistory, withCount } from './approvalHistory';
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
        <div className="grid gap-4 text-sm">
          <p className="text-ink-muted">
            <span className="font-medium text-ink">{t(`approval.instanceStatus.${q.data.status}`, { defaultValue: q.data.status })}</span>
            {q.data.submittedByName && <> · {q.data.submittedByName}</>} · <span className="tabular-nums">{formatDateTime(q.data.submittedAt)}</span>
          </p>
          <Timeline items={q.data.tasks.map((x) => ({
            key: String(x.id),
            tone: /APPROV/.test(x.status) ? 'success' as const : /REJECT/.test(x.status) ? 'danger' as const : /RETURN/.test(x.status) ? 'warning' as const : 'default' as const,
            title: (
              <span className="flex flex-wrap items-center gap-2">
                {x.stepNo}. {x.stepName}
                <span className="text-xs font-normal text-ink-muted">{t(`approval.taskStatuses.${x.status}`, { defaultValue: x.status })}</span>
                {canReassign && q.data?.status === 'PENDING' && x.status === 'PENDING' && moving !== x.id &&
                  <button type="button" className="text-xs font-normal text-link underline" onClick={() => setMoving(x.id)}>{t('approval.reassign')}</button>}
              </span>
            ),
            meta: [x.assigneeName, x.actedAt && formatDateTime(x.actedAt)].filter(Boolean).join(' · ') || undefined,
            note: moving === x.id ? <ReassignForm taskId={x.id} onDone={() => { setMoving(null); void q.refetch(); }} /> : x.comment ?? undefined,
          }))} />
          {q.data.history.length > 0 && (
            <details className="group"><summary className="cursor-pointer text-ink-muted hover:text-ink">{t('approval.history')}</summary>
              <div className="mt-3">
                <Timeline items={collapseHistory(q.data.history).map((h) => ({
                  key: String(h.id),
                  title: withCount(t(`approval.historyActions.${h.action}`, { defaultValue: h.action }), h.count),
                  meta: [h.actorName, formatDateTime(h.createdAt)].filter(Boolean).join(' · '),
                  note: h.comment ?? undefined,
                }))} />
              </div>
            </details>
          )}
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
