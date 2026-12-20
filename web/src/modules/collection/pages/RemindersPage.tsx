import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Button, Card, DataTable, ErrorState, Input, PageHeader, Select, Textarea, type DataColumn } from '../../../design-system';
import { formatDate, formatDateTime, formatVnd } from '../../../platform/format';
import { type ReminderCandidate, useReminderCandidates, useSendReminders } from '../api';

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
  const columns: DataColumn<ReminderCandidate>[] = [
    { key: 'transaction', header: t('remind.transaction'), cell: (c) => (
      <Link className="num text-primary underline-offset-2 hover:underline" to={`/app/transactions/${c.transactionId}`}>{c.transactionNo ?? `#${c.transactionId}`}</Link>
    ) },
    { key: 'customer', header: t('remind.customer'), cell: (c) => c.customerName ?? '—' },
    { key: 'installment', header: t('remind.installment'), cell: (c) => c.installmentName },
    { key: 'dueDate', header: t('remind.dueDate'), numeric: true, cell: (c) => formatDate(c.dueDate) },
    { key: 'amount', header: t('remind.amount'), numeric: true, cell: (c) => formatVnd(c.amountOutstanding) },
    { key: 'sentAt', header: t('remind.sentAt'), numeric: true, cell: (c) => (c.reminderSentAt ? formatDateTime(c.reminderSentAt) : '—') },
  ];
  return (
    <>
      <PageHeader title={t('remind.title')} description={t('remind.description')} />
      <div className="grid gap-4 xl:grid-cols-[24rem_1fr]">
        <Card title={t('remind.compose')}>
          <form className="grid gap-3" onSubmit={(e) => { e.preventDefault(); send.mutate(channel === 'SMS' ? { daysAhead: days, channel, smsText } : { daysAhead: days, channel, templateId }); }}>
            <Input label={t('remind.daysAhead')} type="number" numeric min={0} max={60} value={days} onChange={(e) => setDays(Math.max(0, Math.min(60, Number(e.target.value) || 0)))} />
            <Select label={t('remind.channel')} value={channel} onChange={(e) => setChannel(e.target.value as 'SMS' | 'ZALO')}
              options={[{ value: 'SMS', label: 'SMS brandname' }, { value: 'ZALO', label: 'Zalo OA (ZNS)' }]} />
            {channel === 'SMS' ? (
              <Textarea label={t('remind.smsText')} rows={3} value={smsText} onChange={(e) => setSmsText(e.target.value)} />
            ) : <Input label={t('remind.templateId')} required value={templateId} onChange={(e) => setTemplateId(e.target.value)} />}
            <p className="text-caption text-ink-muted">{channel === 'SMS' ? t('remind.smsHint') : t('remind.zaloHint')}</p>
            {send.isError && <ErrorState error={send.error} />}
            {send.data && (
              <p role="status" className="rounded-md bg-surface-2 p-2 text-sm">
                {t('remind.result', { sent: send.data.sent, failed: send.data.failed, skipped: send.data.skipped.length })}
                {send.data.skipped.length > 0 && <> – {[...new Set(send.data.skipped.map((s) => t(`remind.skip.${s.reason}`, { defaultValue: s.reason })))].join(', ')}</>}
              </p>
            )}
            <Button variant="primary" type="submit" disabled={pending === 0} loading={send.isPending}>{t('remind.send', { n: pending })}</Button>
          </form>
        </Card>
        <Card title={t('remind.list')} padding="none">
          <DataTable caption={t('remind.list')} columns={columns} rows={q.data ?? []} rowKey={(c) => c.installmentId} loading={q.isPending}
            error={q.isError ? q.error : undefined} onRetry={() => void q.refetch()} empty={t('remind.none')} />
        </Card>
      </div>
    </>
  );
}
