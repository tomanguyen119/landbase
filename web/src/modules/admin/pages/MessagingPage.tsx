import { MessageSquare, Send, Smartphone } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Badge, Button, Card, DataTable, ErrorState, Input, PageHeader, SegmentedControl, Skeleton, Textarea, type DataColumn } from '../../../design-system';
import { formatDateTime } from '../../../platform/format';
import { parseTemplateData, useChannels, useMessageLog, useSendTest, type MessageLogRow } from '../messagingApi';
import { AdminEyebrow, SettingsIcon } from '../components/Settings';

/**
 * SMS / Zalo OA (ADR-064): the operator fills the provider parameters in the server's secret store (Messaging__Sms__*, Messaging__Zalo__*);
 * this page shows which channels are connected, sends a test message and lists the send log (masked numbers, no content).
 */
export function MessagingPage() {
  const { t } = useTranslation();
  const channels = useChannels();
  const log = useMessageLog();
  const send = useSendTest();
  const [channel, setChannel] = useState<'SMS' | 'ZALO'>('SMS');
  const [phone, setPhone] = useState('');
  const [text, setText] = useState('');
  const [templateId, setTemplateId] = useState('');
  const [data, setData] = useState('');
  const submit = () => send.mutate(channel === 'SMS' ? { channel, phone, text } : { channel, phone, templateId, templateData: parseTemplateData(data) });
  const columns: DataColumn<MessageLogRow>[] = [
    { key: 'time', header: t('msg.time'), cell: (r) => <span className="num whitespace-nowrap">{formatDateTime(r.createdAt)}</span> },
    { key: 'channel', header: t('msg.channelLabel'), value: (r) => t(`msg.channel.${r.channel}`) },
    { key: 'phone', header: t('msg.phone'), cell: (r) => <span className="num">{r.phoneMasked}</span> },
    { key: 'template', header: t('msg.templateId'), value: (r) => r.templateCode ?? '—' },
    { key: 'result', header: t('msg.result'), cell: (r) => r.status === 'SENT'
      ? <Badge tone="success" dot>{t('msg.statusSent')}</Badge>
      : <span className="inline-flex flex-wrap items-center gap-1"><Badge tone="danger" dot>{t('msg.statusFailed')}</Badge><span className="text-caption text-ink-muted">{r.error ?? ''}</span></span> },
  ];
  return (
    <div className="flex flex-col gap-4">
      <PageHeader eyebrow={<AdminEyebrow />} title={t('msg.title')} description={t('msg.description')} />
      <Card title={t('msg.channels')}>
        {channels.isPending ? <Skeleton lines={2} /> : channels.isError ? <ErrorState error={channels.error} onRetry={() => void channels.refetch()} /> : (
          <ul className="grid gap-3 sm:grid-cols-2">
            {channels.data.map((c) => (
              <li key={c.channel} className="flex items-center gap-3 rounded-md border border-line p-3">
                <SettingsIcon icon={c.channel === 'SMS' ? Smartphone : MessageSquare} tone={c.configured ? 'success' : 'neutral'} />
                <span className="min-w-0 flex-1">
                  <span className="block text-sm font-medium text-ink">{t(`msg.channel.${c.channel}`)}</span>
                  <span className="block text-caption text-ink-muted">{c.configured ? t('msg.connected', { provider: c.provider }) : t('msg.notConnected')}</span>
                </span>
                <Badge tone={c.configured ? 'success' : 'neutral'} dot>{c.configured ? t('msg.on') : t('msg.off')}</Badge>
              </li>
            ))}
          </ul>
        )}
        <p className="mt-4 text-caption text-ink-muted">{t('msg.howTo')}</p>
        <pre className="mt-2 overflow-x-auto rounded-md bg-surface-2 p-3 font-mono text-caption text-ink">{`Messaging__Sms__Provider=ESMS | SPEEDSMS | HTTP
Messaging__Sms__ApiKey=…   Messaging__Sms__SecretKey=…   Messaging__Sms__BrandName=…
Messaging__Zalo__AppId=…   Messaging__Zalo__SecretKey=…   Messaging__Zalo__RefreshToken=…`}</pre>
      </Card>
      <Card title={t('msg.test')}>
        <form className="grid max-w-lg gap-3" onSubmit={(e) => { e.preventDefault(); submit(); }}>
          <div className="flex flex-col gap-1">
            <span className="text-sm font-medium text-ink" id="msg-channel">{t('msg.channelLabel')}</span>
            <SegmentedControl label={t('msg.channelLabel')} value={channel} onChange={setChannel}
              options={[{ value: 'SMS', label: t('msg.channel.SMS') }, { value: 'ZALO', label: t('msg.channel.ZALO') }]} />
          </div>
          <Input label={t('msg.phone')} required inputMode="tel" value={phone} onChange={(e) => setPhone(e.target.value)} />
          {channel === 'SMS' ? (
            <Textarea label={t('msg.text')} required maxLength={612} rows={3} value={text} onChange={(e) => setText(e.target.value)}
              hint={<span className="num">{text.length}/612</span>} />
          ) : (
            <>
              <Input label={t('msg.templateId')} required value={templateId} onChange={(e) => setTemplateId(e.target.value)} />
              <Textarea label={t('msg.templateData')} rows={3} placeholder={'customer_name=Nguyễn Văn A\ndue_date=25/12/2026'} value={data} onChange={(e) => setData(e.target.value)} />
            </>
          )}
          {send.isError && <ErrorState error={send.error} />}
          {send.data && (
            <p role="status" className={`rounded-md border p-3 text-sm ${send.data.sent ? 'border-success/30 bg-success-soft text-success-fg' : 'border-warning/40 bg-warning-soft text-warning-fg'}`}>
              {send.data.sent ? t('msg.sent', { id: send.data.providerMessageId ?? '' }) : t('msg.failed', { error: send.data.error ?? '' })}
            </p>
          )}
          <div><Button variant="primary" type="submit" icon={<Send className="h-4 w-4" aria-hidden />} loading={send.isPending}>{t('msg.send')}</Button></div>
        </form>
      </Card>
      <Card title={t('msg.log')} padding="none">
        <DataTable caption={t('msg.log')} columns={columns} rows={log.data ?? []} rowKey={(r) => r.id} loading={log.isPending}
          error={log.isError ? log.error : undefined} onRetry={() => void log.refetch()} empty={t('msg.noLog')} />
      </Card>
    </div>
  );
}
