import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useParams } from 'react-router';
import { Button, Card, ErrorState, Loading, PageHeader } from '../../../design-system';
import { formatDateTime } from '../../../platform/format';
import { canReply, useMyTicket, useReply } from '../api';

/** One of my requests: what I wrote, the answers sent to me and the status changes; I can add a message while it is open. */
export function PortalTicketPage() {
  const { t } = useTranslation();
  const id = Number(useParams().id);
  const q = useMyTicket(id);
  const reply = useReply();
  const [text, setText] = useState('');
  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const x = q.data;
  return (
    <>
      <PageHeader title={`${x.ticketNo} · ${x.subject}`} />
      <div className="grid gap-4">
        <Card>
          <p className="text-sm text-ink-muted">{t(`cs.categoryValue.${x.category}`)} · {t(`cs.status.${x.status}`, { defaultValue: x.status })}</p>
          <p className="mt-2 whitespace-pre-wrap text-sm">{x.description}</p>
          {x.resolution && <p className="mt-2 rounded bg-success-soft p-2 text-sm">{t('cs.resolution')}: {x.resolution}</p>}
        </Card>
        <Card title={t('cs.activity')}>
          <ul className="grid gap-2 text-sm">
            {x.activities.map((a, i) => (
              <li key={i} className={a.byCustomer ? 'rounded bg-primary-soft p-2' : 'rounded bg-surface-2 p-2'}>
                <div className="text-xs text-ink-muted">
                  {formatDateTime(a.createdAt)} · {a.actionType === 'COMMENT' ? (a.byCustomer ? t('portal.you') : t('portal.staff'))
                    : t(`cs.status.${a.toStatus ?? ''}`, { defaultValue: a.actionType })}
                </div>
                {a.content && <div className="whitespace-pre-wrap">{a.content}</div>}
              </li>
            ))}
          </ul>
          {canReply(x.status) && (
            <form className="mt-3 grid gap-2" onSubmit={(e) => {
              e.preventDefault();
              reply.mutate({ id: x.id, content: text }, { onSuccess: () => setText('') });
            }}>
              <textarea className="rounded-md border border-line-strong bg-surface px-2 py-1.5 text-sm" rows={3} maxLength={4000} required value={text}
                onChange={(e) => setText(e.target.value)} aria-label={t('portal.reply')} />
              {reply.isError && <ErrorState error={reply.error} />}
              <Button type="submit" loading={reply.isPending}>{t('portal.reply')}</Button>
            </form>
          )}
        </Card>
      </div>
    </>
  );
}
