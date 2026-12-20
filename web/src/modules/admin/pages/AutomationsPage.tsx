import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Cake, CalendarClock, KeyRound, type LucideIcon } from 'lucide-react';
import { Badge, Button, Card, ErrorState, Input, PageHeader, Select, Skeleton, Switch, Textarea, useConfirm, useToast } from '../../../design-system';
import { formatDate, formatNumber } from '../../../platform/format';
import { automationKeys, useAutomations, useRunAutomation, useSaveAutomation, type Automation, type AutomationCode } from '../messagingApi';
import { AdminEyebrow, SettingsIcon } from '../components/Settings';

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
    <div className="flex flex-col gap-4">
      <PageHeader eyebrow={<AdminEyebrow />} title={t('auto.title')} description={t('auto.intro')} />
      {q.isPending ? <div className="grid gap-4 xl:grid-cols-3">{[0, 1, 2].map((i) => <Card key={i}><Skeleton lines={6} /></Card>)}</div>
        : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : (
          <div className="grid gap-4 xl:grid-cols-3">{q.data.map((a) => <AutomationCard key={a.code} a={a} />)}</div>
        )}
    </div>
  );
}

function AutomationCard({ a }: { a: Automation }) {
  const { t } = useTranslation();
  const save = useSaveAutomation();
  const run = useRunAutomation();
  const [f, setF] = useState({ isEnabled: a.isEnabled, channel: a.channel, daysBefore: a.daysBefore, sendHour: a.sendHour,
    smsText: a.smsText ?? samples[a.code], templateId: a.templateId ?? '' });
  const Icon = icons[a.code];
  const { confirm } = useConfirm();
  const toast = useToast();
  return (
    <Card title={<span className="flex items-center gap-2"><SettingsIcon icon={Icon} tone={a.isEnabled ? 'primary' : 'neutral'} />{t(`auto.code.${a.code}`)}</span>}
      actions={<Badge tone={a.isEnabled ? 'success' : 'neutral'} dot>{a.isEnabled ? t('auto.on') : t('auto.off')}</Badge>}>
      <form className="grid gap-3 text-sm" onSubmit={(e) => { e.preventDefault(); save.mutate({ code: a.code, ...f,
        smsText: f.channel === 'SMS' ? f.smsText : undefined, templateId: f.channel === 'ZALO' ? f.templateId : undefined },
        { onSuccess: () => toast.show({ title: t('auto.saved'), tone: 'success' }) }); }}>
        <Switch checked={f.isEnabled} onChange={(v) => setF({ ...f, isEnabled: v })} label={t('auto.enabled')} />
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-3">
          <Select label={t('auto.channel')} value={f.channel} onChange={(e) => setF({ ...f, channel: e.target.value as 'SMS' | 'ZALO' })}
            options={[{ value: 'SMS', label: 'SMS' }, { value: 'ZALO', label: 'Zalo ZNS' }]} />
          <Input label={t(a.code === 'BIRTHDAY' ? 'auto.daysBeforeBirthday' : 'auto.daysBefore')} type="number" numeric min={0} max={60} value={f.daysBefore}
            onChange={(e) => setF({ ...f, daysBefore: Math.max(0, Math.min(60, Number(e.target.value) || 0)) })} />
          <Select label={t('auto.sendHour')} value={String(f.sendHour)} onChange={(e) => setF({ ...f, sendHour: Number(e.target.value) })}
            options={Array.from({ length: 14 }, (_, i) => i + 7).map((h) => ({ value: String(h), label: `${h}:00` }))} />
        </div>
        {f.channel === 'SMS' ? (
          <Textarea label={t('auto.smsText')} rows={3} maxLength={1000} value={f.smsText} onChange={(e) => setF({ ...f, smsText: e.target.value })} />
        ) : (
          <Input label={t('auto.templateId')} value={f.templateId} onChange={(e) => setF({ ...f, templateId: e.target.value })} />
        )}
        <p className="text-caption text-ink-muted">{t('auto.keys')}: <span className="font-mono">{automationKeys[a.code].map((k) => (f.channel === 'SMS' ? `{${k}}` : k)).join(' ')}</span></p>
        <p className="text-caption text-ink-muted">
          <span className="num">{t('auto.stats', { sent: formatNumber(a.sentTotal), failed: formatNumber(a.failedTotal) })}</span>
          {a.lastRunDate && <> · {t('auto.lastRun')} <span className="num">{formatDate(a.lastRunDate)}</span></>}
        </p>
        {save.isError && <ErrorState error={save.error} />}
        {run.isError && <ErrorState error={run.error} />}
        {run.data && <p role="status" className="rounded-md bg-surface-2 p-2">{t('auto.runResult', run.data)}</p>}
        <div className="flex flex-wrap gap-2">
          <Button variant="primary" type="submit" loading={save.isPending}>{t('auto.save')}</Button>
          <Button type="button" disabled={!a.isEnabled} loading={run.isPending}
            onClick={async () => { if (await confirm({ title: t('auto.runNow'), message: t('auto.runConfirm'), confirmLabel: t('auto.runNow') })) run.mutate(a.code); }}>
            {t('auto.runNow')}
          </Button>
        </div>
      </form>
    </Card>
  );
}
