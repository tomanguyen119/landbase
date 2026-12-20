import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ChevronRight } from 'lucide-react';
import { Link } from 'react-router';
import { Badge, Button, Card, EmptyState, ErrorState, Input, Loading, PageHeader, Select, Textarea, useToast } from '../../../design-system';
import { formatDateTime } from '../../../platform/format';
import { PORTAL_CATEGORIES, useMyTickets, useOpenTicket } from '../api';

/** My requests (ADR-043): list and a form to open one. Staff triage, answer and close it; the customer confirms the closing with them. */
export function PortalTicketsPage() {
  const { t } = useTranslation();
  const q = useMyTickets();
  const open = useOpenTicket();
  const toast = useToast();
  const [form, setForm] = useState({ category: 'INQUIRY', subject: '', description: '' });
  return (
    <>
      <PageHeader title={t('portal.tickets')} />
      <div className="grid gap-4 lg:grid-cols-[1fr_22rem]">
        <Card padding="sm">
          {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : q.data.length === 0
            ? <EmptyState>{t('portal.noTickets')}</EmptyState> : (
              <ul className="flex flex-col text-sm">
                {q.data.map((x) => (
                  <li key={x.id} className="border-b border-line last:border-0">
                    <Link to={`/portal/tickets/${x.id}`}
                      className="flex min-h-14 items-center gap-3 rounded-md px-2 py-2 outline-none hover:bg-surface-2 focus-visible:ring-2 focus-visible:ring-primary/60">
                      <span className="min-w-0 flex-1">
                        <span className="block truncate font-medium text-primary">{x.ticketNo} · {x.subject}</span>
                        <span className="mt-0.5 flex flex-wrap items-center gap-1.5 text-caption text-ink-muted">
                          {t(`cs.categoryValue.${x.category}`)}
                          <Badge size="sm" tone={x.status === 'RESOLVED' || x.status === 'CLOSED' ? 'success' : x.status === 'CANCELLED' ? 'neutral' : 'info'}>
                            {t(`cs.status.${x.status}`, { defaultValue: x.status })}
                          </Badge>
                          <span className="num">{formatDateTime(x.createdAt)}</span>
                        </span>
                      </span>
                      <ChevronRight className="h-4 w-4 shrink-0 text-ink-subtle" aria-hidden />
                    </Link>
                  </li>
                ))}
              </ul>
            )}
        </Card>
        <Card title={t('portal.newTicket')}>
          <form className="grid gap-3" onSubmit={(e) => {
            e.preventDefault();
            open.mutate(form, { onSuccess: (x) => {
              setForm({ category: 'INQUIRY', subject: '', description: '' });
              toast.show({ tone: 'success', title: t('portal.mobile.sent', { no: x.ticketNo }) });
            } });
          }}>
            <Select label={t('cs.category')} value={form.category} onChange={(e) => setForm({ ...form, category: e.target.value })}
              options={PORTAL_CATEGORIES.map((c) => ({ value: c, label: t(`cs.categoryValue.${c}`) }))} />
            <Input label={t('cs.subject')} value={form.subject} maxLength={255} required onChange={(e) => setForm({ ...form, subject: e.target.value })} />
            <Textarea label={t('cs.description')} rows={5} maxLength={4000} required value={form.description}
              onChange={(e) => setForm({ ...form, description: e.target.value })} />
            {open.isError && <ErrorState error={open.error} />}
            <Button variant="primary" type="submit" className="min-h-11 sm:min-h-8" loading={open.isPending}>{t('portal.send')}</Button>
          </form>
        </Card>
      </div>
    </>
  );
}
