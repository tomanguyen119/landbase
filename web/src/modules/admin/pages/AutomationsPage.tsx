import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Cake, CalendarClock, KeyRound, type LucideIcon } from 'lucide-react';
import { Button, Card, ErrorState, Loading, PageHeader } from '../../../design-system';
import { formatDate, formatNumber } from '../../../platform/format';
import { automationKeys, useAutomations, useRunAutomation, useSaveAutomation, type Automation, type AutomationCode } from '../messagingApi';
import { inputCls } from './shared';

const icons: Record<AutomationCode, LucideIcon> = { BIRTHDAY: Cake, PAYMENT_DUE: CalendarClock, HANDOVER_APPOINTMENT: KeyRound };
const samples: Record<AutomationCode, string> = {
  BIRTHDAY: 'Chuc mung sinh nhat {customer_name}! Chuc Quy khach mot nam moi an khang thinh vuong.',
  PAYMENT_DUE: 'Kinh gui {customer_name}: dot {installment_name} (GD {transaction_no}) so tien {amount} dong den han {due_date}.',
  HANDOVER_APPOINTMENT: 'Kinh gui {customer_name}: lich ban giao can ho luc {appointment_time} tai {location}.',
};

/** ADR-066: turn on scheduled customer messages (birthday, payment due, handover appointment); a person can also run one now. */
export function AutomationsPage() {
  const { t } = useTranslation();
  const q = useAutomations();
  return (
    <>
      <PageHeader title={t('auto.title')} />
      <p className="mb-4 max-w-3xl text-sm text-ink-muted">{t('auto.intro')}</p>
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : (
        <div className="grid gap-4 xl:grid-cols-3">{q.data.map((a) => <AutomationCard key={a.code} a={a} />)}</div>
      )}
    </>
  );
}

function AutomationCard({ a }: { a: Automation }) {
  const { t } = useTranslation();
  const save = useSaveAutomation();
  const run = useRunAutomation();
  const [f, setF] = useState({ isEnabled: a.isEnabled, channel: a.channel, daysBefore: a.daysBefore, sendHour: a.sendHour,
    smsText: a.smsText ?? samples[a.code], templateId: a.templateId ?? '' });
  const Icon = icons[a.code];
  return (
    <Card title={<span className="flex items-center gap-2"><Icon className="h-4 w-4 text-gold" aria-hidden />{t(`auto.code.${a.code}`)}</span>}>
      <form className="grid gap-2 text-sm" onSubmit={(e) => { e.preventDefault(); save.mutate({ code: a.code, ...f,
        smsText: f.channel === 'SMS' ? f.smsText : undefined, templateId: f.channel === 'ZALO' ? f.templateId : undefined }); }}>
        <label className="flex items-center gap-2 font-medium">
          <input type="checkbox" checked={f.isEnabled} onChange={(e) => setF({ ...f, isEnabled: e.target.checked })} />
          {t('auto.enabled')}
        </label>
        <div className="grid grid-cols-3 gap-2">
          <label className="block">{t('auto.channel')}
            <select className={`mt-1 block w-full ${inputCls}`} value={f.channel} onChange={(e) => setF({ ...f, channel: e.target.value as 'SMS' | 'ZALO' })}>
              <option value="SMS">SMS</option><option value="ZALO">Zalo ZNS</option>
            </select>
          </label>
          <label className="block">{t(a.code === 'BIRTHDAY' ? 'auto.daysBeforeBirthday' : 'auto.daysBefore')}
            <input type="number" min={0} max={60} className={`mt-1 block w-full ${inputCls}`} value={f.daysBefore}
              onChange={(e) => setF({ ...f, daysBefore: Math.max(0, Math.min(60, Number(e.target.value) || 0)) })} />
          </label>
          <label className="block">{t('auto.sendHour')}
            <select className={`mt-1 block w-full ${inputCls}`} value={f.sendHour} onChange={(e) => setF({ ...f, sendHour: Number(e.target.value) })}>
              {Array.from({ length: 14 }, (_, i) => i + 7).map((h) => <option key={h} value={h}>{`${h}:00`}</option>)}
            </select>
          </label>
        </div>
        {f.channel === 'SMS' ? (
          <label className="block">{t('auto.smsText')}
            <textarea className={`mt-1 block w-full ${inputCls}`} rows={3} maxLength={1000} value={f.smsText} onChange={(e) => setF({ ...f, smsText: e.target.value })} />
          </label>
        ) : (
          <label className="block">{t('auto.templateId')}
            <input className={`mt-1 block w-full ${inputCls}`} value={f.templateId} onChange={(e) => setF({ ...f, templateId: e.target.value })} />
          </label>
        )}
        <p className="text-xs text-ink-muted">{t('auto.keys')}: {automationKeys[a.code].map((k) => (f.channel === 'SMS' ? `{${k}}` : k)).join(' ')}</p>
        <p className="text-xs text-ink-muted">
          {t('auto.stats', { sent: formatNumber(a.sentTotal), failed: formatNumber(a.failedTotal) })}
          {a.lastRunDate && <> · {t('auto.lastRun')} {formatDate(a.lastRunDate)}</>}
        </p>
        {save.isError && <ErrorState error={save.error} />}
        {run.isError && <ErrorState error={run.error} />}
        {run.data && <p role="status" className="rounded bg-surface-2 p-2">{t('auto.runResult', run.data)}</p>}
        <div className="flex gap-2">
          <Button variant="primary" type="submit" loading={save.isPending}>{t('auto.save')}</Button>
          <Button type="button" disabled={!a.isEnabled} loading={run.isPending} onClick={() => { if (window.confirm(t('auto.runConfirm'))) run.mutate(a.code); }}>
            {t('auto.runNow')}
          </Button>
        </div>
      </form>
    </Card>
  );
}
