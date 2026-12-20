import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Bell } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { http } from '../platform/http/client';
import { formatDateTime } from '../platform/format';
import { useNotificationStream } from '../platform/realtime/useNotificationStream';

export type Notification = { id: number; category: string; title: string; body: string | null; entityType: string | null; entityId: number | null;
  createdAt: string; readAt: string | null };

/** Badge text for the unread count: nothing at 0, "9+" above 9 – a quiet cue, the exact count is in the button's label and the panel. */
export const badge = (n: number) => (n <= 0 ? '' : n > 9 ? '9+' : String(n));

/**
 * In-app notifications of the signed-in user (approvals due, SLA reminders …); opening one marks it read. A Server-Sent Events stream
 * (ADR-071) refetches the list as soon as a notification arrives; while the stream is not live the list is polled every minute.
 */
export function NotificationBell() {
  const { t } = useTranslation();
  const qc = useQueryClient();
  const [open, setOpen] = useState(false);
  const done = () => qc.invalidateQueries({ queryKey: ['me', 'notifications'] });
  const stream = useNotificationStream(() => void done());
  // Live stream: a slow safety refetch only; otherwise the 60 s polling of ADR-048.
  const q = useQuery({ queryKey: ['me', 'notifications'], refetchInterval: stream === 'live' ? 5 * 60_000 : 60_000,
    queryFn: ({ signal }) => http.get<{ items: Notification[]; unread: number }>('/me/notifications', { take: 30 }, signal) });
  const read = useMutation({ mutationFn: (id: number) => http.post(`/me/notifications/${id}/read`, {}), onSuccess: done });
  const readAll = useMutation({ mutationFn: () => http.post('/me/notifications/read-all', {}), onSuccess: done });
  const unread = q.data?.unread ?? 0;
  return (
    <div className="relative">
      <button className="relative flex h-9 w-9 items-center justify-center rounded-lg text-white/80 transition-colors duration-150 hover:bg-white/10 hover:text-white" aria-label={unread > 0 ? `${t('notify.title')} (${unread})` : t('notify.title')} aria-expanded={open} onClick={() => setOpen(!open)}>
        <Bell className="h-4 w-4" aria-hidden />
        {unread > 0 && <span aria-hidden className="absolute right-1 top-1 h-3.5 min-w-3.5 rounded-full bg-danger/85 px-[3px] text-center text-[8.5px] font-semibold leading-[14px] text-white ring-[1.5px] ring-navy tabular-nums">{badge(unread)}</span>}
      </button>
      {open && (
        <div className="absolute right-0 z-50 mt-2 w-[22rem] max-w-[calc(100vw-1.5rem)] overflow-hidden rounded-xl border border-line bg-surface text-ink shadow-2xl shadow-navy/20" role="dialog" aria-label={t('notify.title')}>
          <div className="flex items-center justify-between border-b border-line px-4 py-3 text-sm">
            <span>
              <strong>{t('notify.title')}</strong>
              <span className="ml-2 text-[10px] text-ink-muted" data-testid="realtime-status">{t(`realtime.${stream}`)}</span>
            </span>
            {unread > 0 && <button className="text-xs text-primary hover:underline" onClick={() => readAll.mutate()}>{t('notify.readAll')}</button>}
          </div>
          <ul className="max-h-96 overflow-auto text-sm">
            {q.isError && <li className="p-3 text-danger">{t('notify.error')}</li>}
            {q.data?.items.length === 0 && <li className="p-3 text-ink-muted">{t('notify.empty')}</li>}
            {q.data?.items.map((n) => (
              <li key={n.id} className={n.readAt ? 'border-b border-line px-4 py-2.5 transition-colors hover:bg-surface-2' : 'border-b border-line bg-primary-soft/60 px-4 py-2.5 transition-colors hover:bg-primary-soft'}>
                <button className="w-full text-left" onClick={() => { if (!n.readAt) read.mutate(n.id); }}>
                  <div className="font-medium">{n.title}</div>
                  {n.body && <div className="text-xs">{n.body}</div>}
                  <div className="text-xs text-ink-muted">{formatDateTime(n.createdAt)}</div>
                </button>
              </li>
            ))}
          </ul>
        </div>
      )}
    </div>
  );
}
