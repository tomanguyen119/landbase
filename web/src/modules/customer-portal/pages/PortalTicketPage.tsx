import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useParams } from 'react-router';
import { Badge, Button, Card, ErrorState, Loading, PageHeader, Textarea, useToast } from '../../../design-system';
import { formatDateTime } from '../../../platform/format';
import { canReply, useMyTicket, useReply } from '../api';

/** One of my requests: what I wrote, the answers sent to me and the status changes; I can add a message while it is open. */
export function PortalTicketPage() {
  const { t } = useTranslation();
  const id = Number(useParams().id);
  const q = useMyTicket(id);
  const reply = useReply();
  const toast = useToast();
  const [text, setText] = useState('');
  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const x = q.data;
  return (
    <>
      <PageHeader title={`${x.ticketNo} · ${x.subject}`} />
      <div className="grid gap-4">
        <Card>
          <p className="flex flex-wrap items-center gap-2 text-sm text-ink-muted">{t(`cs.categoryValue.${x.category}`)}
            <Badge tone={x.status === 'RESOLVED' || x.status === 'CLOSED' ? 'success' : x.status === 'CANCELLED' ? 'neutral' : 'info'}>{t(`cs.status.${x.status}`, { defaultValue: x.status })}</Badge></p>
          <p className="mt-2 whitespace-pre-wrap text-sm">{x.description}</p>
          {x.resolution && <p className="mt-2 rounded-md bg-success-soft p-2 text-sm text-success-fg">{t('cs.resolution')}: {x.resolution}</p>}
        </Card>
        <Card title={t('cs.activity')}>
          <ul className="grid gap-2 text-sm">
            {x.activities.map((a, i) => (
              <li key={i} className={a.byCustomer ? 'ml-6 rounded-lg bg-primary-soft p-2.5 sm:ml-12' : 'mr-6 rounded-lg bg-surface-2 p-2.5 sm:mr-12'}>
                <div className="text-caption text-ink-muted">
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
              reply.mutate({ id: x.id, content: text }, { onSuccess: () => { setText(''); toast.show({ tone: 'success', title: t('portal.mobile.replied') }); } });
            }}>
              <Textarea label={t('portal.reply')} hideLabel rows={3} maxLength={4000} required value={text} onChange={(e) => setText(e.target.value)} />
              {reply.isError && <ErrorState error={reply.error} />}
              <Button type="submit" variant="primary" className="min-h-11 sm:min-h-8 sm:justify-self-end" loading={reply.isPending}>{t('portal.reply')}</Button>
            </form>
          )}
        </Card>
      </div>
    </>
  );
}
