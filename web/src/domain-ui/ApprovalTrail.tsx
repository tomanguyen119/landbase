import { useQuery } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { Card, ErrorState, Loading } from '../design-system';
import { formatDateTime } from '../platform/format';
import { http } from '../platform/http/client';

type Trail = {
  id: number; status: string; currentStepNo: number; submittedByName: string | null; submittedAt: string; completedAt: string | null;
  tasks: { id: number; stepNo: number; stepName: string; assigneeName: string | null; status: string; actedAt: string | null; comment: string | null }[];
  history: { id: number; action: string; actorName: string | null; comment: string | null; createdAt: string }[];
};

/**
 * Approval trail of a document (GET /wf/documents/{type}/{id}): the latest workflow instance the user may see – steps, who acted, comments.
 * Read-only: acting happens in the approval inbox.
 */
export function ApprovalTrail({ documentType, documentId }: { documentType: string; documentId: number }) {
  const { t } = useTranslation();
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
