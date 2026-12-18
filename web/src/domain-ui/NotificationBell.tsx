import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Bell } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { http } from '../platform/http/client';
import { formatDateTime } from '../platform/format';

export type Notification = { id: number; category: string; title: string; body: string | null; entityType: string | null; entityId: number | null;
  createdAt: string; readAt: string | null };

/** Badge text for the unread count: nothing at 0, "99+" above 99. */
export const badge = (n: number) => (n <= 0 ? '' : n > 99 ? '99+' : String(n));

/** In-app notifications of the signed-in user (approvals due, SLA reminders …), refreshed every minute; opening one marks it read. */
export function NotificationBell() {
  const { t } = useTranslation();
  const qc = useQueryClient();
  const [open, setOpen] = useState(false);
  const q = useQuery({ queryKey: ['me', 'notifications'], refetchInterval: 60_000,
    queryFn: ({ signal }) => http.get<{ items: Notification[]; unread: number }>('/me/notifications', { take: 30 }, signal) });
  const done = () => qc.invalidateQueries({ queryKey: ['me', 'notifications'] });
  const read = useMutation({ mutationFn: (id: number) => http.post(`/me/notifications/${id}/read`, {}), onSuccess: done });
  const readAll = useMutation({ mutationFn: () => http.post('/me/notifications/read-all', {}), onSuccess: done });
  const unread = q.data?.unread ?? 0;
  return (
    <div className="relative">
      <button className="relative rounded p-1.5 hover:bg-white/10" aria-label={t('notify.title')} aria-expanded={open} onClick={() => setOpen(!open)}>
        <Bell className="h-4 w-4" aria-hidden />
        {unread > 0 && <span className="absolute -right-1 -top-1 rounded-full bg-danger px-1 text-[10px] leading-4 text-white">{badge(unread)}</span>}
      </button>
      {open && (
        <div className="absolute right-0 z-50 mt-1 w-80 rounded border border-line bg-surface text-ink shadow-lg" role="dialog" aria-label={t('notify.title')}>
          <div className="flex items-center justify-between border-b border-line px-3 py-2 text-sm">
            <strong>{t('notify.title')}</strong>
            {unread > 0 && <button className="text-xs text-primary hover:underline" onClick={() => readAll.mutate()}>{t('notify.readAll')}</button>}
          </div>
          <ul className="max-h-96 overflow-auto text-sm">
            {q.isError && <li className="p-3 text-danger">{t('notify.error')}</li>}
            {q.data?.items.length === 0 && <li className="p-3 text-ink-muted">{t('notify.empty')}</li>}
            {q.data?.items.map((n) => (
              <li key={n.id} className={n.readAt ? 'border-b border-line p-2' : 'border-b border-line bg-primary-soft p-2'}>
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
