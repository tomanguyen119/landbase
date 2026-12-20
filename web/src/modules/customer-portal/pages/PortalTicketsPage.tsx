import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Button, Card, EmptyState, ErrorState, Field, Loading, PageHeader } from '../../../design-system';
import { formatDateTime } from '../../../platform/format';
import { PORTAL_CATEGORIES, useMyTickets, useOpenTicket } from '../api';

const inputCls = 'rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm';

/** My requests (ADR-043): list and a form to open one. Staff triage, answer and close it; the customer confirms the closing with them. */
export function PortalTicketsPage() {
  const { t } = useTranslation();
  const q = useMyTickets();
  const open = useOpenTicket();
  const [form, setForm] = useState({ category: 'INQUIRY', subject: '', description: '' });
  return (
    <>
      <PageHeader title={t('portal.tickets')} />
      <div className="grid gap-4 lg:grid-cols-[1fr_22rem]">
        <Card>
          {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : q.data.length === 0
            ? <EmptyState>{t('portal.noTickets')}</EmptyState> : (
              <ul className="divide-y divide-line text-sm">
                {q.data.map((x) => (
                  <li key={x.id} className="py-2">
                    <Link to={`/portal/tickets/${x.id}`} className="font-medium text-primary hover:underline">{x.ticketNo} · {x.subject}</Link>
                    <div className="text-xs text-ink-muted">
                      {t(`cs.categoryValue.${x.category}`)} · {t(`cs.status.${x.status}`, { defaultValue: x.status })} · {formatDateTime(x.createdAt)}
                    </div>
                  </li>
                ))}
              </ul>
            )}
        </Card>
        <Card title={t('portal.newTicket')}>
          <form className="grid gap-2" onSubmit={(e) => {
            e.preventDefault();
            open.mutate(form, { onSuccess: () => setForm({ category: 'INQUIRY', subject: '', description: '' }) });
          }}>
            <label className="grid gap-1 text-sm">{t('cs.category')}
              <select className={inputCls} value={form.category} onChange={(e) => setForm({ ...form, category: e.target.value })}>
                {PORTAL_CATEGORIES.map((c) => <option key={c} value={c}>{t(`cs.categoryValue.${c}`)}</option>)}
              </select>
            </label>
            <Field label={t('cs.subject')} value={form.subject} maxLength={255} required onChange={(e) => setForm({ ...form, subject: e.target.value })} />
            <label className="grid gap-1 text-sm">{t('cs.description')}
              <textarea className={inputCls} rows={5} maxLength={4000} required value={form.description}
                onChange={(e) => setForm({ ...form, description: e.target.value })} />
            </label>
            {open.isError && <ErrorState error={open.error} />}
            <Button variant="primary" type="submit" loading={open.isPending}>{t('portal.send')}</Button>
          </form>
        </Card>
      </div>
    </>
  );
}
