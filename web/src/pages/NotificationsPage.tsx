import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Bell, BellOff, Calculator, CheckCheck, CheckSquare, ShoppingCart, Zap, type LucideIcon } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Button, EmptyState, ErrorState, NotificationItem, PageHeader, SegmentedControl, Skeleton, useToast } from '../design-system';
import { type Notification } from '../domain-ui/NotificationBell';
import { formatDate } from '../platform/format';
import { http } from '../platform/http/client';

/** The server returns at most this many notifications per request (GET /me/notifications, take 1–200). */
export const MAX_TAKE = 200;
const STEP = 50;

/** Icon of a notification category (approvals, automations, formulas, purchasing); anything else gets the bell. */
export function categoryIcon(category: string): LucideIcon {
  if (category.startsWith('APPROVAL')) return CheckSquare;
  if (category === 'AUTOMATION') return Zap;
  if (category === 'FORMULA') return Calculator;
  if (category.startsWith('PURCHASE')) return ShoppingCart;
  return Bell;
}

/**
 * History list (GET /me/notifications, newest first). Its key sits under ['me','notifications'], so whatever the bell invalidates after
 * a new notification or a "read" also refreshes this page, and the page's own invalidation refreshes the bell.
 */
function useNotifications(take: number, unreadOnly: boolean) {
  return useQuery({
    queryKey: ['me', 'notifications', 'history', unreadOnly, take],
    placeholderData: keepPreviousData,
    queryFn: ({ signal }) => http.get<{ items: Notification[]; unread: number }>('/me/notifications', unreadOnly ? { take, unreadOnly } : { take }, signal),
  });
}

function useNotificationActions() {
  const qc = useQueryClient();
  const done = () => qc.invalidateQueries({ queryKey: ['me', 'notifications'] });
  const read = useMutation({ mutationFn: (id: number) => http.post(`/me/notifications/${id}/read`, {}), onSuccess: done });
  const readAll = useMutation({ mutationFn: () => http.post('/me/notifications/read-all', {}), onSuccess: done });
  return { read, readAll };
}

/** Calendar day of an instant in Vietnam time (yyyy-mm-dd), for grouping. */
export const dayKey = (iso: string) => new Date(iso).toLocaleDateString('sv-SE', { timeZone: 'Asia/Ho_Chi_Minh' });

/** Groups notifications (newest first) by Vietnam calendar day, keeping the order. */
export function groupByDay(items: Notification[]): { day: string; items: Notification[] }[] {
  const out: { day: string; items: Notification[] }[] = [];
  for (const n of items) {
    const day = dayKey(n.createdAt);
    const last = out[out.length - 1];
    if (last && last.day === day) last.items.push(n);
    else out.push({ day, items: [n] });
  }
  return out;
}

/**
 * Notification history (/app/notifications): the same in-app notifications as the bell (GET /me/notifications), newest first, all or unread
 * only, grouped by day. Opening one marks it read; "Đánh dấu đã đọc hết" marks all. The server keeps the list; it returns at most 200 at once.
 */
export function NotificationsPage() {
  const { t } = useTranslation();
  const toast = useToast();
  const [filter, setFilter] = useState<'all' | 'unread'>('all');
  const [take, setTake] = useState(STEP);
  const q = useNotifications(take, filter === 'unread');
  const { read, readAll } = useNotificationActions();
  const unread = q.data?.unread ?? 0;
  const today = dayKey(new Date().toISOString());
  const yesterday = dayKey(new Date(Date.now() - 86_400_000).toISOString());
  const dayLabel = (d: string) => (d === today ? t('notify.today') : d === yesterday ? t('notify.yesterday') : formatDate(d));
  const items = q.data?.items ?? [];
  const more = items.length >= take && take < MAX_TAKE;

  return (
    <div className="mx-auto flex max-w-3xl flex-col gap-4">
      <PageHeader title={t('notify.title')} description={t('notify.pageHint')}
        actions={unread > 0 && (
          <Button icon={<CheckCheck className="h-4 w-4" aria-hidden />} loading={readAll.isPending}
            onClick={() => readAll.mutate(undefined, { onSuccess: () => toast.show({ title: t('notify.allRead'), tone: 'success' }) })}>
            {t('notify.readAll')}
          </Button>
        )}
        toolbar={(
          <>
            <SegmentedControl label={t('notify.filter')} value={filter} onChange={(v) => { setFilter(v); setTake(STEP); }}
              options={[{ value: 'all', label: t('notify.all') }, { value: 'unread', label: unread > 0 ? `${t('notify.unread')} (${unread})` : t('notify.unread') }]} />
          </>
        )} />
      {readAll.isError && <ErrorState error={readAll.error} />}
      {read.isError && <ErrorState error={read.error} />}
      {q.isPending ? (
        <div className="rounded-lg border border-line bg-surface p-4 shadow-card"><Skeleton lines={5} /></div>
      ) : q.isError ? (
        <ErrorState error={q.error} onRetry={() => void q.refetch()} />
      ) : items.length === 0 ? (
        <div className="rounded-lg border border-line bg-surface shadow-card">
          <EmptyState icon={<BellOff />} title={t(filter === 'unread' ? 'notify.noUnread' : 'notify.empty')} description={t('notify.emptyHint')} />
        </div>
      ) : (
        <>
          {groupByDay(items).map((g) => (
            <section key={g.day} aria-label={dayLabel(g.day)} className="flex flex-col gap-1.5">
              <h2 className="px-1 text-caption font-semibold uppercase tracking-wide text-ink-muted">{dayLabel(g.day)}</h2>
              <ul className="flex flex-col gap-0.5 rounded-lg border border-line bg-surface p-1.5 shadow-card">
                {g.items.map((n) => {
                  const Icon = categoryIcon(n.category);
                  return (
                    <li key={n.id}>
                      <NotificationItem title={n.title} body={n.body} at={n.createdAt} unread={!n.readAt} icon={<Icon />}
                        onClick={() => { if (!n.readAt) read.mutate(n.id); }}
                        actions={n.category.startsWith('APPROVAL') ? (
                          <Link to="/app/approvals" className="whitespace-nowrap rounded-sm text-caption font-medium text-primary hover:underline">
                            {t('notify.openApprovals')}
                          </Link>
                        ) : undefined} />
                    </li>
                  );
                })}
              </ul>
            </section>
          ))}
          <div className="flex flex-col items-center gap-1 pb-2">
            {more && <Button loading={q.isFetching} onClick={() => setTake((x) => Math.min(MAX_TAKE, x + STEP))}>{t('notify.more')}</Button>}
            {!more && items.length >= MAX_TAKE && <p className="text-caption text-ink-muted">{t('notify.limit', { n: MAX_TAKE })}</p>}
          </div>
        </>
      )}
    </div>
  );
}
