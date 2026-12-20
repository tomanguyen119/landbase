import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Badge, Button, Checkbox, DataTable, Dialog, ErrorState, Loading, SearchInput, Select, useConfirm } from '../../../design-system';
import { errorMessage } from '../../../platform/http/errorMessage';
import {
  useColleagues, useDeleteSchedule, useReportSchedule, useRunSchedule, useSaveSchedule, type ExportFormat, type Frequency, type SavedReport,
} from '../studio';

const dateTime = (iso: string | null) => (iso ? new Date(iso.endsWith('Z') ? iso : `${iso}Z`).toLocaleString('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' }) : '—');

/**
 * Scheduled e-mail delivery of a saved report (ADR-078): daily / weekly / monthly at a Vietnam-time hour, CSV or Excel, to internal users.
 * Each recipient receives the data of their own permissions and scope; recipients without access are skipped and the delivery log says why.
 */
export function ScheduleDialog({ report, onClose }: { report: SavedReport; onClose: () => void }) {
  const { t } = useTranslation();
  const view = useReportSchedule(report.id);
  const save = useSaveSchedule(report.id);
  const remove = useDeleteSchedule(report.id);
  const runNow = useRunSchedule(report.id);
  const { confirm } = useConfirm();
  const [frequency, setFrequency] = useState<Frequency>('WEEKLY');
  const [dayOfWeek, setDayOfWeek] = useState(1);
  const [dayOfMonth, setDayOfMonth] = useState(1);
  const [sendHour, setSendHour] = useState(8);
  const [format, setFormat] = useState<ExportFormat>('XLSX');
  const [isEnabled, setIsEnabled] = useState(true);
  const [recipients, setRecipients] = useState<{ userId: number; fullName: string | null }[]>([]);
  const [search, setSearch] = useState('');
  const people = useColleagues(search);
  const s = view.data?.schedule;
  useEffect(() => {
    if (!s) return;
    setFrequency(s.frequency); setDayOfWeek(s.dayOfWeek ?? 1); setDayOfMonth(s.dayOfMonth ?? 1); setSendHour(s.sendHour); setFormat(s.format);
    setIsEnabled(s.isEnabled); setRecipients(s.recipients);
  }, [s]);
  const err = save.error ?? remove.error ?? runNow.error;

  return (
    <Dialog open size="lg" title={t('reportStudio.schedule.title', { name: report.name })} onClose={onClose}>
      {view.isPending ? <Loading /> : view.isError ? <ErrorState error={view.error} onRetry={() => void view.refetch()} /> : (
        <div className="flex flex-col gap-3 text-sm">
          <p className="text-xs text-ink-muted">{t('reportStudio.schedule.hint')}</p>
          <div className="grid grid-cols-1 gap-3 min-[420px]:grid-cols-2 sm:grid-cols-4">
            <Select label={t('reportStudio.schedule.frequency')} value={frequency} onChange={(e) => setFrequency(e.target.value as Frequency)}
              options={(['DAILY', 'WEEKLY', 'MONTHLY'] as const).map((f) => ({ value: f, label: t(`reportStudio.schedule.frequencies.${f}`) }))} />
            {frequency === 'WEEKLY' && (
              <Select label={t('reportStudio.schedule.dayOfWeek')} value={dayOfWeek} onChange={(e) => setDayOfWeek(Number(e.target.value))}
                options={[1, 2, 3, 4, 5, 6, 7].map((d) => ({ value: String(d), label: t(`reportStudio.schedule.weekdays.${d}`) }))} />
            )}
            {frequency === 'MONTHLY' && (
              <Select label={t('reportStudio.schedule.dayOfMonth')} value={dayOfMonth} onChange={(e) => setDayOfMonth(Number(e.target.value))}
                options={Array.from({ length: 28 }, (_, i) => ({ value: String(i + 1), label: String(i + 1) }))} />
            )}
            <Select label={t('reportStudio.schedule.hour')} value={sendHour} onChange={(e) => setSendHour(Number(e.target.value))}
              options={Array.from({ length: 24 }, (_, h) => ({ value: String(h), label: `${String(h).padStart(2, '0')}:00` }))} />
            <Select label={t('reportStudio.schedule.format')} value={format} onChange={(e) => setFormat(e.target.value as ExportFormat)}
              options={[{ value: 'XLSX', label: 'Excel (.xlsx)' }, { value: 'CSV', label: 'CSV' }]} />
          </div>
          <Checkbox label={t('reportStudio.schedule.enabled')} checked={isEnabled} onChange={(e) => setIsEnabled(e.target.checked)} />

          <div>
            <h3 className="font-medium text-ink">{t('reportStudio.schedule.recipients')}</h3>
            <ul className="my-1 flex flex-wrap gap-1">
              {recipients.map((r) => (
                <li key={r.userId} className="flex items-center gap-1 rounded-full border border-line bg-surface py-0.5 pl-2.5 pr-1">
                  {r.fullName ?? `#${r.userId}`}
                  <button type="button" className="rounded-full px-1 text-ink-muted hover:bg-surface-2 hover:text-danger-fg focus-visible:outline focus-visible:outline-2 focus-visible:outline-focus" aria-label={t('reportStudio.schedule.removeRecipient', { name: r.fullName ?? r.userId })}
                    onClick={() => setRecipients(recipients.filter((x) => x.userId !== r.userId))}>×</button>
                </li>
              ))}
              {recipients.length === 0 && <li className="text-xs text-ink-muted">{t('reportStudio.schedule.noRecipient')}</li>}
            </ul>
            <SearchInput label={t('reportStudio.schedule.searchUser')} placeholder={t('reportStudio.schedule.searchUser')} value={search} onChange={setSearch} />
            {(people.data ?? []).filter((p) => !recipients.some((r) => r.userId === p.id)).slice(0, 8).map((p) => (
              <button key={p.id} type="button" className="block w-full rounded-md px-2 py-1.5 text-left hover:bg-surface-2 focus-visible:outline focus-visible:outline-2 focus-visible:outline-focus" onClick={() => {
                setRecipients([...recipients, { userId: p.id, fullName: p.fullName }]); setSearch('');
              }}>{p.fullName} <span className="text-xs text-ink-muted">{p.userName}</span></button>
            ))}
          </div>

          {s && <p className="text-xs text-ink-muted">{t('reportStudio.schedule.next', { at: dateTime(s.nextRunAt) })}
            {s.lastRunAt && ` · ${t('reportStudio.schedule.last', { at: dateTime(s.lastRunAt) })}`}</p>}
          {runNow.data && <p className="text-xs">{t('reportStudio.schedule.runResult', runNow.data)}</p>}
          {err && <p role="alert" className="text-danger-fg">{errorMessage(err)}</p>}
          <div className="flex flex-wrap justify-end gap-2">
            {s && <Button variant="danger" loading={remove.isPending} onClick={async () => {
              if (await confirm({ title: t('reportStudio.schedule.confirmDelete'), tone: 'danger', confirmLabel: t('reportStudio.schedule.delete') }))
                remove.mutate(undefined, { onSuccess: () => setRecipients([]) });
            }}>{t('reportStudio.schedule.delete')}</Button>}
            {s && <Button loading={runNow.isPending} onClick={() => runNow.mutate(undefined)}>{t('reportStudio.schedule.runNow')}</Button>}
            <Button onClick={onClose}>{t('reportStudio.cancel')}</Button>
            <Button variant="primary" loading={save.isPending} disabled={recipients.length === 0} onClick={() => save.mutate({
              frequency, dayOfWeek: frequency === 'WEEKLY' ? dayOfWeek : null, dayOfMonth: frequency === 'MONTHLY' ? dayOfMonth : null, sendHour, format,
              recipientUserIds: recipients.map((r) => r.userId), isEnabled,
            })}>{t('reportStudio.schedule.save')}</Button>
          </div>

          <h3 className="font-medium text-ink">{t('reportStudio.schedule.log')}</h3>
          {(view.data?.deliveries ?? []).length === 0 ? <p className="text-xs text-ink-muted">{t('reportStudio.schedule.noLog')}</p> : (
            <DataTable caption={t('reportStudio.schedule.log')} density="compact" maxHeight="16rem" rows={view.data!.deliveries} rowKey={(d) => d.id} columns={[
              { key: 'at', header: t('reportStudio.schedule.runAt'), cell: (d) => <span className="num">{dateTime(d.runAt)}{d.isManual && ` (${t('reportStudio.schedule.manual')})`}</span> },
              { key: 'to', header: t('reportStudio.schedule.recipient'), cell: (d) => d.recipientName ?? `#${d.recipientUserId}` },
              { key: 'st', header: t('reportStudio.schedule.status'), cell: (d) => (
                <Badge size="sm" tone={d.status === 'SENT' ? 'success' : d.status === 'FAILED' ? 'danger' : 'neutral'}>{t(`reportStudio.schedule.statuses.${d.status}`)}</Badge>
              ) },
              { key: 'why', header: t('reportStudio.schedule.reason'), cell: (d) => (d.reason ? t(`reportStudio.schedule.reasons.${d.reason}`, { defaultValue: d.reason }) : '') },
              { key: 'n', header: t('reportStudio.schedule.rows'), numeric: true, cell: (d) => d.rowCount ?? '' },
            ]} />
          )}
        </div>
      )}
    </Dialog>
  );
}
