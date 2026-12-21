import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import { Button, Card, Dialog, EmptyState, ErrorState, Field, Loading, MobileCardList, PageHeader } from '../../../design-system';
import { formatDateTime } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { CatalogueSelect } from '../../../domain-ui/CatalogueSelect';
import { CATALOGUES } from '../../../platform/catalogue/catalogue';
import { CsStatus, inputCls, Overdue } from './shared';
import { CATEGORIES, CHANNELS, PRIORITIES, TICKET_STATUSES, useCreateTicket, useCustomerSearch, useTickets } from '../api';
import { PropertyPicker } from '../../../platform/pickers';

/** Customer service tickets (M13 slice 1, ADR-027): requests and complaints received by phone, Zalo, e-mail or at the counter. */
export function TicketsPage() {
  const { t } = useTranslation();
  const canCreate = useCan('cs.ticket.create');
  const [status, setStatus] = useState('');
  const [category, setCategory] = useState('');
  const [overdue, setOverdue] = useState(false);
  const [q, setQ] = useState('');
  const list = useTickets({ status: status || undefined, category: category || undefined, overdue: overdue || undefined, q: q || undefined });
  const [open, setOpen] = useState(false);
  return (
    <>
      <PageHeader title={t('cs.title')} actions={canCreate && <Button variant="primary" onClick={() => setOpen(true)}>{t('cs.create')}</Button>} />
      <p className="mb-3 text-sm text-ink-muted">{t('cs.hint')}</p>
      <Card>
        <div className="mb-3 grid grid-cols-2 items-center gap-2 sm:flex sm:flex-wrap">
          <input type="search" aria-label={t('cs.search')} placeholder={t('cs.search')} className={`${inputCls} col-span-2 sm:w-64`} value={q} onChange={(e) => setQ(e.target.value)} />
          <select aria-label={t('cs.statusLabel')} className={`${inputCls} min-w-0`} value={status} onChange={(e) => setStatus(e.target.value)}>
            <option value="">{t('cs.allStatuses')}</option>
            {TICKET_STATUSES.map((s) => <option key={s} value={s}>{t(`cs.status.${s}`)}</option>)}
          </select>
          <select aria-label={t('cs.category')} className={`${inputCls} min-w-0`} value={category} onChange={(e) => setCategory(e.target.value)}>
            <option value="">{t('cs.allCategories')}</option>
            {CATEGORIES.map((c) => <option key={c} value={c}>{t(`cs.categoryValue.${c}`)}</option>)}
          </select>
          <label className="col-span-2 flex items-center gap-2 text-sm"><input type="checkbox" checked={overdue} onChange={(e) => setOverdue(e.target.checked)} />{t('cs.overdueOnly')}</label>
        </div>
        {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} /> : list.data.items.length === 0 ? (
          <EmptyState>{t('cs.empty')}</EmptyState>
        ) : (
          <>
          <MobileCardList className="-mx-5 -my-3" items={list.data.items.map((x) => ({
            key: x.id, to: `/app/tickets/${x.id}`,
            title: x.subject,
            subtitle: [x.ticketNo, x.customerName ?? `#${x.customerId}`, x.propertyCode].filter(Boolean).join(' · '),
            trailing: <CsStatus status={x.status} t={t} />,
            detail: (
              <span className="flex flex-wrap items-center gap-x-2 gap-y-1">
                <Overdue show={x.responseOverdue || x.resolutionOverdue} label={t('cs.overdue')} since={x.resolutionOverdue ? x.resolutionDueAt : x.firstResponseDueAt} />
                <span>{t(`cs.categoryValue.${x.category}`)} · {t(`cs.priorityValue.${x.priority}`)}{x.resolutionDueAt && ` · ${t('cs.resolutionDue')} ${formatDateTime(x.resolutionDueAt)}`}</span>
              </span>
            ),
          }))} />
          <table className="hidden md:table w-full text-sm">
            <thead><tr className="text-left text-ink-muted">
              <th>{t('cs.no')}</th><th>{t('cs.subject')}</th><th>{t('cs.customer')}</th><th>{t('cs.category')}</th><th>{t('cs.priority')}</th>
              <th>{t('cs.resolutionDue')}</th><th>{t('cs.statusLabel')}</th>
            </tr></thead>
            <tbody>
              {list.data.items.map((x) => (
                <tr key={x.id} className="border-t border-line">
                  <td><Link className="font-mono text-link hover:underline" to={`/app/tickets/${x.id}`}>{x.ticketNo}</Link></td>
                  <td>{x.subject}{x.propertyCode && <span className="ml-1 text-xs text-ink-muted">· {x.propertyCode}</span>}</td>
                  <td>{x.customerName ?? `#${x.customerId}`}</td><td>{t(`cs.categoryValue.${x.category}`)}</td><td>{t(`cs.priorityValue.${x.priority}`)}</td>
                  <td>{x.resolutionDueAt ? formatDateTime(x.resolutionDueAt) : '–'}</td>
                  <td><span className="flex flex-col items-start gap-1"><CsStatus status={x.status} t={t} /><Overdue show={x.responseOverdue || x.resolutionOverdue} label={t('cs.overdue')} since={x.resolutionOverdue ? x.resolutionDueAt : x.firstResponseDueAt} /></span></td>
                </tr>
              ))}
            </tbody>
          </table>
          </>
        )}
      </Card>
      {open && <TicketDialog onClose={() => setOpen(false)} />}
    </>
  );
}

function TicketDialog({ onClose }: { onClose: () => void }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const m = useCreateTicket();
  const [search, setSearch] = useState('');
  const customers = useCustomerSearch(search);
  const [v, setV] = useState({ customerId: '', propertyId: '', category: 'INQUIRY', subCategory: '', priority: 'NORMAL', channel: 'HOTLINE', subject: '',
    description: '' });
  const f = (k: keyof typeof v) => ({ value: v[k], onChange: (e: React.ChangeEvent<HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement>) =>
    setV({ ...v, [k]: e.target.value, ...(k === 'category' ? { subCategory: '' } : {}) }) });
  const sel = (k: 'category' | 'priority' | 'channel', values: readonly string[], prefix: string) => (
    <label className="text-sm"><span className="mb-1 block">{t(`cs.${k}`)}</span>
      <select className={`${inputCls} w-full`} {...f(k)}>{values.map((x) => <option key={x} value={x}>{t(`cs.${prefix}.${x}`)}</option>)}</select>
    </label>
  );
  return (
    <Dialog open title={t('cs.create')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        m.mutate({ customerId: Number(v.customerId), propertyId: v.propertyId ? Number(v.propertyId) : undefined, category: v.category,
          subCategory: v.subCategory || undefined, priority: v.priority, channel: v.channel, subject: v.subject, description: v.description }, { onSuccess: (x) => navigate(`/app/tickets/${x.id}`) });
      }}>
        <Field label={t('cs.customerSearch')} value={search} onChange={(e) => setSearch(e.target.value)} />
        <select aria-label={t('cs.customer')} required className={inputCls} {...f('customerId')}>
          <option value="">{t('cs.pickCustomer')}</option>
          {customers.data?.map((c) => <option key={c.id} value={c.id}>{c.customerCode} · {c.fullName}{c.phoneMasked ? ` · ${c.phoneMasked}` : ''}</option>)}
        </select>
        <PropertyPicker label={t('pickers.label.property')} value={v.propertyId ? Number(v.propertyId) : null}
          onChange={(x) => setV({ ...v, propertyId: x === null ? '' : String(x) })} />
        <div className="grid grid-cols-3 gap-3">
          {sel('category', CATEGORIES, 'categoryValue')}{sel('priority', PRIORITIES, 'priorityValue')}{sel('channel', CHANNELS, 'channelValue')}
        </div>
        <CatalogueSelect typeCode={CATALOGUES.ticketCategory} parentCode={v.category} label={t('catalogues.subCategory')} className="grid gap-1 text-sm"
          value={v.subCategory} onChange={(subCategory) => setV({ ...v, subCategory })} allowEmpty="—" />
        <Field label={t('cs.subject')} required maxLength={255} {...f('subject')} />
        <label className="flex flex-col gap-1 text-sm">{t('cs.description')}
          <textarea required maxLength={4000} className={`${inputCls} min-h-20`} {...f('description')} />
        </label>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending}>{t('cs.create')}</Button>
        </div>
      </form>
    </Dialog>
  );
}
