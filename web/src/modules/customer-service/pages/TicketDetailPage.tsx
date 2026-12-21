import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useParams } from 'react-router';
import {
  ActionBar, Button, Card, Checkbox, controlCls, ErrorState, Input, Loading, PageHeader, Select, useConfirm, useToast,
} from '../../../design-system';
import { PHONE_QUERY, useMediaQuery } from '../../../design-system/shell/useMediaQuery';
import { useAuthStore } from '../../../platform/auth/authStore';
import { formatDateTime } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { CATALOGUES, catalogueLabel, useCatalogue } from '../../../platform/catalogue/catalogue';
import { useAiContext } from '../../../platform/ai-context/aiContextStore';
import { CsStatus, Overdue } from './shared';
import { AiDraftButton, AiDraftNotices, useAiDraftAvailable } from '../../../domain-ui/AiDraft';
import { AiAskButtons } from '../../../domain-ui/AiContextActions';
import { useUserLabel } from '../../../domain-ui/UserPicker';
import { CHANNELS, isOpen, stepNeedsText, ticketSteps, useAiDraftReply, useAssignTicket, useCloseTicket, useComment, useTicket, useTicketStep } from '../api';

/** One ticket: details and deadlines, the service flow, replies / internal notes, closing with the customer's confirmation. */
export function TicketDetailPage() {
  const { t } = useTranslation();
  const id = Number(useParams().id);
  const q = useTicket(id);
  useAiContext(q.data ? { type: 'cs.Ticket', id, label: `${q.data.ticketNo} – ${q.data.subject}` } : null);
  const categories = useCatalogue(CATALOGUES.ticketCategory, !!q.data?.subCategoryCode);
  const manage = useCan('cs.ticket.manage');
  const me = useAuthStore((s) => s.me);
  const step = useTicketStep();
  const assign = useAssignTicket();
  const close = useCloseTicket();
  const comment = useComment();
  const [text, setText] = useState('');
  const [internal, setInternal] = useState(true);
  // AI draft (ADR-072): goes into the reply box as a customer reply; the person edits and sends it with the normal reply.
  const aiAvailable = useAiDraftAvailable();
  const canView = useCan('cs.ticket.view');
  const canDraft = aiAvailable && canView;
  const draft = useAiDraftReply();
  const [fromAi, setFromAi] = useState<string[] | null>(null);
  const [confirm, setConfirm] = useState({ channel: 'HOTLINE', rating: '', feedback: '' });
  const ask = useConfirm();
  const toast = useToast();
  const phone = useMediaQuery(PHONE_QUERY);
  const who = useUserLabel([q.data?.assignedUserId, ...(q.data?.activities ?? []).map((a) => a.createdBy)]);
  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const x = q.data;
  const row = (k: string, v: React.ReactNode) => <><dt className="text-ink-muted">{t(k)}</dt><dd className="mb-1.5 sm:mb-0">{v ?? '–'}</dd></>;
  const done = (label: string) => () => toast.show({ tone: 'success', title: t('cs.mobile.done', { action: label }) });
  const showAssign = isOpen(x.status) && x.status !== 'RESOLVED' && !!me && x.assignedUserId !== me.userId;
  const steps = ticketSteps(x.status);
  const buttons = manage && (showAssign || steps.length > 0) && (
    <>
      {showAssign && me && (
        <Button loading={assign.isPending} onClick={() => assign.mutate({ id: x.id, assignedUserId: me.userId, rowVersion: x.rowVersion }, { onSuccess: done(t('cs.assignMe')) })}>
          {t('cs.assignMe')}
        </Button>
      )}
      {steps.map((a) => (
        <Button key={a} variant={a === 'resolve' ? 'primary' : undefined} loading={step.isPending} onClick={async () => {
          const content = stepNeedsText(a)
            ? (await ask.prompt({ title: t(`cs.act.${a}`), label: t(`cs.ask.${a}`), confirmLabel: t(`cs.act.${a}`), cancelLabel: t('app.close'), maxLength: 4000, tone: a === 'cancel' ? 'danger' : 'default' })) ?? ''
            : undefined;
          if (stepNeedsText(a) && !content?.trim()) return;
          step.mutate({ id: x.id, action: a, rowVersion: x.rowVersion, content }, { onSuccess: done(t(`cs.act.${a}`)) });
        }}>{t(`cs.act.${a}`)}</Button>
      ))}
    </>
  );
  return (
    <>
      <PageHeader title={`${x.ticketNo} · ${x.subject}`} actions={!phone && buttons}>
        <span className="flex flex-wrap items-center gap-2 text-sm"><CsStatus status={x.status} t={t} />
          {t(`cs.categoryValue.${x.category}`)}{x.subCategoryCode && ` / ${catalogueLabel(categories.data, x.subCategoryCode)}`} · {t(`cs.priorityValue.${x.priority}`)} · {x.customerName ?? `#${x.customerId}`}
          <Overdue show={x.responseOverdue} label={t('cs.responseOverdue')} since={x.firstResponseDueAt} /><Overdue show={x.resolutionOverdue} label={t('cs.resolutionOverdueLabel')} since={x.resolutionDueAt} /></span>
      </PageHeader>
      <div className="-mt-2 mb-3"><AiAskButtons entity={{ type: 'cs.Ticket', id, label: `${x.ticketNo} – ${x.subject}` }} /></div>
      {[step, assign, close, comment, draft].map((m, n) => m.isError && <div key={n} className="mb-3"><ErrorState error={m.error} /></div>)}
      <div className="grid gap-4 lg:grid-cols-2">
        <Card title={t('cs.info')}>
          <p className="mb-3 whitespace-pre-wrap text-sm">{x.description}</p>
          <dl className="grid grid-cols-1 gap-x-3 gap-y-1 text-sm sm:grid-cols-[minmax(9rem,auto)_1fr]">
            {row('cs.channel', t(`cs.channelValue.${x.channel}`))}
            {row('cs.property', x.propertyCode)}
            {row('cs.assignee', x.assignedUserId ? who(x.assignedUserId) : null)}
            {row('cs.responseDue', x.firstResponseDueAt && formatDateTime(x.firstResponseDueAt))}
            {row('cs.respondedAt', x.firstRespondedAt && formatDateTime(x.firstRespondedAt))}
            {row('cs.resolutionDue', x.resolutionDueAt && formatDateTime(x.resolutionDueAt))}
            {row('cs.resolution', x.resolution)}
            {row('cs.reopenCount', x.reopenCount)}
            {x.customerRating != null && row('cs.rating', `${x.customerRating}/5`)}
            {x.statusReason && row('cs.reason', x.statusReason)}
          </dl>
        </Card>
        {manage && x.status === 'RESOLVED' && (
          <Card title={t('cs.closeTitle')}>
            <p className="mb-2 text-caption text-ink-muted">{t('cs.closeHint')}</p>
            <form className="flex flex-col gap-3" onSubmit={(e) => {
              e.preventDefault();
              close.mutate({ id: x.id, rowVersion: x.rowVersion, confirmationChannel: confirm.channel, customerRating: confirm.rating ? Number(confirm.rating) : undefined,
                customerFeedback: confirm.feedback || undefined }, { onSuccess: done(t('cs.close')) });
            }}>
              <div className="grid grid-cols-1 gap-3 sm:grid-cols-2">
                <Select label={t('cs.confirmationChannel')} value={confirm.channel} onChange={(e) => setConfirm({ ...confirm, channel: e.target.value })}
                  options={CHANNELS.map((c) => ({ value: c, label: t(`cs.channelValue.${c}`) }))} />
                <Select label={t('cs.rating')} value={confirm.rating} onChange={(e) => setConfirm({ ...confirm, rating: e.target.value })} placeholder="–"
                  options={[1, 2, 3, 4, 5].map((n) => ({ value: String(n), label: String(n) }))} />
              </div>
              <Input label={t('cs.feedback')} hideLabel placeholder={t('cs.feedback')} value={confirm.feedback}
                onChange={(e) => setConfirm({ ...confirm, feedback: e.target.value })} />
              <Button type="submit" variant="primary" className="min-h-11 sm:min-h-8" loading={close.isPending}>{t('cs.close')}</Button>
            </form>
          </Card>
        )}
      </div>
      <Card className="mt-4" title={t('cs.activity')}>
        <ol className="flex flex-col gap-2 text-sm">
          {x.activities.map((a) => (
            <li key={a.id} className="border-l-2 border-line pl-3">
              <span className="text-caption text-ink-muted"><span className="num">{formatDateTime(a.createdAt)}</span> · {who(a.createdBy)} · {t(`cs.action.${a.actionType}`)}
                {a.toStatus && a.fromStatus && ` (${t(`cs.status.${a.fromStatus}`)} → ${t(`cs.status.${a.toStatus}`)})`}
                {a.isInternal ? ` · ${t('cs.internal')}` : ` · ${t('cs.toCustomer')}`}</span>
              {a.content && <p className="whitespace-pre-wrap">{a.content}</p>}
            </li>
          ))}
        </ol>
        {manage && isOpen(x.status) && (
          <form className="mt-3 flex flex-col gap-2" onSubmit={(e) => {
            e.preventDefault();
            comment.mutate({ id: x.id, content: text, isInternal: internal }, { onSuccess: () => {
              setText('');
              setFromAi(null);
              toast.show({ tone: 'success', title: t('cs.mobile.done', { action: t('cs.addComment') }) });
            } });
          }}>
            {fromAi && <label htmlFor="cs-reply" className="text-sm font-medium text-warning-fg">{t('aiDraft.label')}</label>}
            {fromAi && <AiDraftNotices notices={fromAi} />}
            <textarea id="cs-reply" aria-label={t('cs.comment')} required maxLength={4000}
              className={`${controlCls} min-h-16 ${fromAi ? 'min-h-40 border-warning' : ''}`} value={text} onChange={(e) => setText(e.target.value)} />
            <div className="flex flex-wrap items-center gap-3">
              {canDraft && (
                <AiDraftButton label={t('aiDraft.ticketReply')} loading={draft.isPending} onClick={async () => {
                  if (text.trim() && !(await ask.confirm({ title: t('aiDraft.replaceConfirm') }))) return;
                  draft.mutate(x.id, { onSuccess: (r) => { setText(r.draft); setInternal(false); setFromAi(r.notices); } });
                }} />
              )}
              <Checkbox label={t('cs.internal')} checked={internal} onChange={(e) => setInternal(e.target.checked)} />
              <Button type="submit" className="ml-auto min-h-11 sm:min-h-8" loading={comment.isPending}>{t('cs.addComment')}</Button>
            </div>
          </form>
        )}
      </Card>
      {phone && buttons && <ActionBar label={t('cs.mobile.actions')} testId="cs-action-bar">{buttons}</ActionBar>}
    </>
  );
}
