import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Button, Card, EmptyState, ErrorState, Field, Loading, PageHeader } from '../../../design-system';
import { formatDate, formatDateTime, formatVnd } from '../../../platform/format';
import { useReminderCandidates, useSendReminders } from '../api';

const DEFAULT_SMS = 'Kinh gui {customer}: dot {installment} (giao dich {transaction}) so tien {amount} dong den han {dueDate}. Tran trong.';

/** ADR-065: a person reviews the installments due soon and sends one reminder each by SMS or Zalo OA (channels connected by configuration). */
export function RemindersPage() {
  const { t } = useTranslation();
  const [days, setDays] = useState(7);
  const [channel, setChannel] = useState<'SMS' | 'ZALO'>('SMS');
  const [smsText, setSmsText] = useState(DEFAULT_SMS);
  const [templateId, setTemplateId] = useState('');
  const q = useReminderCandidates(days);
  const send = useSendReminders();
  const pending = q.data?.filter((c) => !c.reminderSentAt).length ?? 0;
  return (
    <>
      <PageHeader title={t('remind.title')} />
      <Card>
        <form className="grid max-w-xl gap-2" onSubmit={(e) => { e.preventDefault(); send.mutate(channel === 'SMS' ? { daysAhead: days, channel, smsText } : { daysAhead: days, channel, templateId }); }}>
          <Field label={t('remind.daysAhead')} type="number" min={0} max={60} value={days} onChange={(e) => setDays(Math.max(0, Math.min(60, Number(e.target.value) || 0)))} />
          <label className="text-sm">{t('remind.channel')}
            <select className="mt-1 block w-full rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm" value={channel} onChange={(e) => setChannel(e.target.value as 'SMS' | 'ZALO')}>
              <option value="SMS">SMS brandname</option><option value="ZALO">Zalo OA (ZNS)</option>
            </select>
          </label>
          {channel === 'SMS' ? (
            <label className="text-sm">{t('remind.smsText')}
              <textarea className="mt-1 block w-full rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm" rows={3} value={smsText} onChange={(e) => setSmsText(e.target.value)} />
            </label>
          ) : <Field label={t('remind.templateId')} required value={templateId} onChange={(e) => setTemplateId(e.target.value)} />}
          <p className="text-xs text-ink-muted">{channel === 'SMS' ? t('remind.smsHint') : t('remind.zaloHint')}</p>
          {send.isError && <ErrorState error={send.error} />}
          {send.data && (
            <p role="status" className="rounded bg-surface-2 p-2 text-sm">
              {t('remind.result', { sent: send.data.sent, failed: send.data.failed, skipped: send.data.skipped.length })}
              {send.data.skipped.length > 0 && <> – {[...new Set(send.data.skipped.map((s) => t(`remind.skip.${s.reason}`, { defaultValue: s.reason })))].join(', ')}</>}
            </p>
          )}
          <Button variant="primary" type="submit" disabled={pending === 0} loading={send.isPending}>{t('remind.send', { n: pending })}</Button>
        </form>
      </Card>
      <Card title={t('remind.list')}>
        {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : q.data.length === 0
          ? <EmptyState>{t('remind.none')}</EmptyState> : (
            <table className="w-full text-sm">
              <thead><tr className="text-left text-ink-muted"><th>{t('remind.transaction')}</th><th>{t('remind.customer')}</th><th>{t('remind.installment')}</th>
                <th>{t('remind.dueDate')}</th><th className="text-right">{t('remind.amount')}</th><th>{t('remind.sentAt')}</th></tr></thead>
              <tbody>
                {q.data.map((c) => (
                  <tr key={c.installmentId} className="border-t border-line">
                    <td><Link className="text-primary hover:underline" to={`/app/transactions/${c.transactionId}`}>{c.transactionNo ?? `#${c.transactionId}`}</Link></td>
                    <td>{c.customerName ?? '—'}</td><td>{c.installmentName}</td><td>{formatDate(c.dueDate)}</td>
                    <td className="text-right">{formatVnd(c.amountOutstanding)}</td><td>{c.reminderSentAt ? formatDateTime(c.reminderSentAt) : '—'}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
      </Card>
    </>
  );
}
