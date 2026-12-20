import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Dialog, ErrorState, Loading } from '../../../design-system';
import { errorMessage } from '../../../platform/http/errorMessage';
import {
  useColleagues, useDeleteSchedule, useReportSchedule, useRunSchedule, useSaveSchedule, type ExportFormat, type Frequency, type SavedReport,
} from '../studio';

const input = 'rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm';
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
    <Dialog open title={t('reportStudio.schedule.title', { name: report.name })} onClose={onClose}>
      {view.isPending ? <Loading /> : view.isError ? <ErrorState error={view.error} onRetry={() => void view.refetch()} /> : (
        <div className="flex flex-col gap-3 text-sm">
          <p className="text-xs text-ink-muted">{t('reportStudio.schedule.hint')}</p>
          <div className="flex flex-wrap items-end gap-2">
            <label>{t('reportStudio.schedule.frequency')}
              <select className={`${input} ml-1`} value={frequency} onChange={(e) => setFrequency(e.target.value as Frequency)}>
                {(['DAILY', 'WEEKLY', 'MONTHLY'] as const).map((f) => <option key={f} value={f}>{t(`reportStudio.schedule.frequencies.${f}`)}</option>)}
              </select>
            </label>
            {frequency === 'WEEKLY' && (
              <label>{t('reportStudio.schedule.dayOfWeek')}
                <select className={`${input} ml-1`} value={dayOfWeek} onChange={(e) => setDayOfWeek(Number(e.target.value))}>
                  {[1, 2, 3, 4, 5, 6, 7].map((d) => <option key={d} value={d}>{t(`reportStudio.schedule.weekdays.${d}`)}</option>)}
                </select>
              </label>
            )}
            {frequency === 'MONTHLY' && (
              <label>{t('reportStudio.schedule.dayOfMonth')}
                <select className={`${input} ml-1`} value={dayOfMonth} onChange={(e) => setDayOfMonth(Number(e.target.value))}>
                  {Array.from({ length: 28 }, (_, i) => i + 1).map((d) => <option key={d} value={d}>{d}</option>)}
                </select>
              </label>
            )}
            <label>{t('reportStudio.schedule.hour')}
              <select className={`${input} ml-1`} value={sendHour} onChange={(e) => setSendHour(Number(e.target.value))}>
                {Array.from({ length: 24 }, (_, i) => i).map((h) => <option key={h} value={h}>{`${String(h).padStart(2, '0')}:00`}</option>)}
              </select>
            </label>
            <label>{t('reportStudio.schedule.format')}
              <select className={`${input} ml-1`} value={format} onChange={(e) => setFormat(e.target.value as ExportFormat)}>
                <option value="XLSX">Excel (.xlsx)</option><option value="CSV">CSV</option>
              </select>
            </label>
            <label className="flex items-center gap-1">
              <input type="checkbox" checked={isEnabled} onChange={(e) => setIsEnabled(e.target.checked)} />{t('reportStudio.schedule.enabled')}
            </label>
          </div>

          <div>
            <h3 className="font-medium">{t('reportStudio.schedule.recipients')}</h3>
            <ul className="my-1 flex flex-wrap gap-1">
              {recipients.map((r) => (
                <li key={r.userId} className="flex items-center gap-1 rounded border border-line px-2 py-0.5">
                  {r.fullName ?? `#${r.userId}`}
                  <button type="button" className="text-ink-muted hover:text-danger" aria-label={t('reportStudio.schedule.removeRecipient', { name: r.fullName ?? r.userId })}
                    onClick={() => setRecipients(recipients.filter((x) => x.userId !== r.userId))}>×</button>
                </li>
              ))}
              {recipients.length === 0 && <li className="text-xs text-ink-muted">{t('reportStudio.schedule.noRecipient')}</li>}
            </ul>
            <input aria-label={t('reportStudio.schedule.searchUser')} placeholder={t('reportStudio.schedule.searchUser')} className={`${input} w-full`}
              value={search} onChange={(e) => setSearch(e.target.value)} />
            {(people.data ?? []).filter((p) => !recipients.some((r) => r.userId === p.id)).slice(0, 8).map((p) => (
              <button key={p.id} type="button" className="block w-full px-2 py-1 text-left hover:bg-surface-2" onClick={() => {
                setRecipients([...recipients, { userId: p.id, fullName: p.fullName }]); setSearch('');
              }}>{p.fullName} <span className="text-xs text-ink-muted">{p.userName}</span></button>
            ))}
          </div>

          {s && <p className="text-xs text-ink-muted">{t('reportStudio.schedule.next', { at: dateTime(s.nextRunAt) })}
            {s.lastRunAt && ` · ${t('reportStudio.schedule.last', { at: dateTime(s.lastRunAt) })}`}</p>}
          {runNow.data && <p className="text-xs">{t('reportStudio.schedule.runResult', runNow.data)}</p>}
          {err && <p className="text-danger">{errorMessage(err)}</p>}
          <div className="flex flex-wrap justify-end gap-2">
            {s && <Button loading={remove.isPending} onClick={() => {
              if (window.confirm(t('reportStudio.schedule.confirmDelete'))) remove.mutate(undefined, { onSuccess: () => setRecipients([]) });
            }}>{t('reportStudio.schedule.delete')}</Button>}
            {s && <Button loading={runNow.isPending} onClick={() => runNow.mutate(undefined)}>{t('reportStudio.schedule.runNow')}</Button>}
            <Button onClick={onClose}>{t('reportStudio.cancel')}</Button>
            <Button variant="primary" loading={save.isPending} disabled={recipients.length === 0} onClick={() => save.mutate({
              frequency, dayOfWeek: frequency === 'WEEKLY' ? dayOfWeek : null, dayOfMonth: frequency === 'MONTHLY' ? dayOfMonth : null, sendHour, format,
              recipientUserIds: recipients.map((r) => r.userId), isEnabled,
            })}>{t('reportStudio.schedule.save')}</Button>
          </div>

          <h3 className="font-medium">{t('reportStudio.schedule.log')}</h3>
          {(view.data?.deliveries ?? []).length === 0 ? <p className="text-xs text-ink-muted">{t('reportStudio.schedule.noLog')}</p> : (
            <div className="max-h-64 overflow-auto">
              <table className="w-full text-xs">
                <thead><tr className="text-left text-ink-muted">
                  <th>{t('reportStudio.schedule.runAt')}</th><th>{t('reportStudio.schedule.recipient')}</th><th>{t('reportStudio.schedule.status')}</th>
                  <th>{t('reportStudio.schedule.reason')}</th><th className="text-right">{t('reportStudio.schedule.rows')}</th>
                </tr></thead>
                <tbody>
                  {view.data!.deliveries.map((d) => (
                    <tr key={d.id} className="border-t border-line">
                      <td>{dateTime(d.runAt)}{d.isManual && ` (${t('reportStudio.schedule.manual')})`}</td>
                      <td>{d.recipientName ?? `#${d.recipientUserId}`}</td>
                      <td className={d.status === 'SENT' ? 'text-success' : d.status === 'FAILED' ? 'text-danger' : ''}>
                        {t(`reportStudio.schedule.statuses.${d.status}`)}</td>
                      <td>{d.reason ? t(`reportStudio.schedule.reasons.${d.reason}`, { defaultValue: d.reason }) : ''}</td>
                      <td className="text-right tabular-nums">{d.rowCount ?? ''}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </div>
      )}
    </Dialog>
  );
}
