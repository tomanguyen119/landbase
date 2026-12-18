import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, EmptyState, ErrorState, Field, Loading, PageHeader } from '../../../design-system';
import { formatDateTime } from '../../../platform/format';
import { parseTemplateData, useChannels, useMessageLog, useSendTest } from '../messagingApi';
import { inputCls, th } from './shared';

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
  return (
    <>
      <PageHeader title={t('msg.title')} />
      <Card title={t('msg.channels')}>
        {channels.isPending ? <Loading /> : channels.isError ? <ErrorState error={channels.error} onRetry={() => void channels.refetch()} /> : (
          <ul className="grid gap-2 text-sm sm:grid-cols-2">
            {channels.data.map((c) => (
              <li key={c.channel} className="rounded border border-line p-3">
                <div className="font-medium">{t(`msg.channel.${c.channel}`)}</div>
                <div className={c.configured ? 'text-success' : 'text-ink-muted'}>
                  {c.configured ? t('msg.connected', { provider: c.provider }) : t('msg.notConnected')}
                </div>
              </li>
            ))}
          </ul>
        )}
        <p className="mt-3 text-xs text-ink-muted">{t('msg.howTo')}</p>
        <pre className="mt-2 overflow-x-auto rounded bg-surface-2 p-2 text-xs">{`Messaging__Sms__Provider=ESMS | SPEEDSMS | HTTP
Messaging__Sms__ApiKey=…   Messaging__Sms__SecretKey=…   Messaging__Sms__BrandName=…
Messaging__Zalo__AppId=…   Messaging__Zalo__SecretKey=…   Messaging__Zalo__RefreshToken=…`}</pre>
      </Card>
      <Card title={t('msg.test')}>
        <form className="grid max-w-lg gap-2" onSubmit={(e) => { e.preventDefault(); submit(); }}>
          <label className="block text-sm">{t('msg.channelLabel')}
            <select className={`mt-1 block w-full ${inputCls}`} value={channel} onChange={(e) => setChannel(e.target.value as 'SMS' | 'ZALO')}>
              <option value="SMS">{t('msg.channel.SMS')}</option><option value="ZALO">{t('msg.channel.ZALO')}</option>
            </select>
          </label>
          <Field label={t('msg.phone')} required inputMode="tel" value={phone} onChange={(e) => setPhone(e.target.value)} />
          {channel === 'SMS' ? (
            <label className="block text-sm">{t('msg.text')}
              <textarea className={`mt-1 block w-full ${inputCls}`} required maxLength={612} rows={3} value={text} onChange={(e) => setText(e.target.value)} />
            </label>
          ) : (
            <>
              <Field label={t('msg.templateId')} required value={templateId} onChange={(e) => setTemplateId(e.target.value)} />
              <label className="block text-sm">{t('msg.templateData')}
                <textarea className={`mt-1 block w-full ${inputCls}`} rows={3} placeholder={'customer_name=Nguyễn Văn A\ndue_date=25/12/2026'} value={data} onChange={(e) => setData(e.target.value)} />
              </label>
            </>
          )}
          {send.isError && <ErrorState error={send.error} />}
          {send.data && (
            <p role="status" className={`rounded p-2 text-sm ${send.data.sent ? 'bg-success-soft' : 'bg-warning-soft'}`}>
              {send.data.sent ? t('msg.sent', { id: send.data.providerMessageId ?? '' }) : t('msg.failed', { error: send.data.error ?? '' })}
            </p>
          )}
          <Button variant="primary" type="submit" loading={send.isPending}>{t('msg.send')}</Button>
        </form>
      </Card>
      <Card title={t('msg.log')}>
        {log.isPending ? <Loading /> : log.isError ? <ErrorState error={log.error} onRetry={() => void log.refetch()} /> : log.data.length === 0
          ? <EmptyState>{t('msg.noLog')}</EmptyState> : (
            <table className="w-full text-sm">
              <thead><tr className="text-left text-ink-muted">
                <th className={th}>{t('msg.time')}</th><th className={th}>{t('msg.channelLabel')}</th><th className={th}>{t('msg.phone')}</th>
                <th className={th}>{t('msg.templateId')}</th><th className={th}>{t('msg.result')}</th>
              </tr></thead>
              <tbody>
                {log.data.map((r) => (
                  <tr key={r.id} className="border-t border-line">
                    <td>{formatDateTime(r.createdAt)}</td><td>{t(`msg.channel.${r.channel}`)}</td><td>{r.phoneMasked}</td><td>{r.templateCode ?? '—'}</td>
                    <td>{r.status === 'SENT' ? t('msg.statusSent') : `${t('msg.statusFailed')}: ${r.error ?? ''}`}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
      </Card>
    </>
  );
}
