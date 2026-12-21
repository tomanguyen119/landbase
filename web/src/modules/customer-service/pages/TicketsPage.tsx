import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import {
  Button, Card, Checkbox, DataTable, Dialog, EmptyState, ErrorState, FilterBar, Input, Loading, MobileCardList, PageHeader, Select, Textarea, useToast,
  type DataColumn,
} from '../../../design-system';
import { useMediaQuery } from '../../../design-system/shell/useMediaQuery';
import { formatDateTime } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { CatalogueSelect } from '../../../domain-ui/CatalogueSelect';
import { CATALOGUES } from '../../../platform/catalogue/catalogue';
import { CsStatus, Overdue } from './shared';
import { CATEGORIES, CHANNELS, PRIORITIES, TICKET_STATUSES, type Ticket, useCreateTicket, useCustomerSearch, useTickets } from '../api';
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
  const navigate = useNavigate();
  // phones: one card per ticket instead of a table cut off at the right edge (ui-polish 2026-12); DataTable from md up
  const narrow = useMediaQuery('(max-width: 767px)');
  const columns: DataColumn<Ticket>[] = [
    { key: 'no', header: t('cs.no'), cell: (x) => <Link className="font-mono text-link hover:underline" to={`/app/tickets/${x.id}`}>{x.ticketNo}</Link> },
    { key: 'subject', header: t('cs.subject'), className: 'min-w-[12rem]',
      cell: (x) => <>{x.subject}{x.propertyCode && <span className="ml-1 text-caption text-ink-muted">· {x.propertyCode}</span>}</> },
    { key: 'customer', header: t('cs.customer'), value: (x) => x.customerName ?? `#${x.customerId}` },
    { key: 'category', header: t('cs.category'), value: (x) => t(`cs.categoryValue.${x.category}`) },
    { key: 'priority', header: t('cs.priority'), value: (x) => t(`cs.priorityValue.${x.priority}`) },
    { key: 'due', header: t('cs.resolutionDue'), cell: (x) => <span className="num whitespace-nowrap">{x.resolutionDueAt ? formatDateTime(x.resolutionDueAt) : '–'}</span> },
    { key: 'status', header: t('cs.statusLabel'), cell: (x) => (
      // the calm overdue mark; how long ago is on the phone card and the ticket page (the desktop row already shows the due time)
      <span className="flex flex-col items-start gap-1"><CsStatus status={x.status} t={t} /><Overdue show={x.responseOverdue || x.resolutionOverdue} label={t('cs.overdue')} /></span>
    ) },
  ];
  const active = [
    ...(status ? [{ key: 'status', label: t(`cs.status.${status}`), onRemove: () => setStatus('') }] : []),
    ...(category ? [{ key: 'category', label: t(`cs.categoryValue.${category}`), onRemove: () => setCategory('') }] : []),
    ...(overdue ? [{ key: 'overdue', label: t('cs.overdueOnly'), onRemove: () => setOverdue(false) }] : []),
  ];
  return (
    <>
      <PageHeader title={t('cs.title')} description={t('cs.hint')}
        actions={canCreate && <Button variant="primary" onClick={() => setOpen(true)}>{t('cs.create')}</Button>}
        toolbar={(
          <FilterBar className="w-full" search={q} onSearch={setQ} searchLabel={t('cs.search')} resultCount={list.data?.total} active={active}
            onClearAll={() => { setStatus(''); setCategory(''); setOverdue(false); }}>
            <Select label={t('cs.statusLabel')} hideLabel className="w-full sm:w-48" value={status} placeholder={t('cs.allStatuses')}
              options={TICKET_STATUSES.map((s) => ({ value: s, label: t(`cs.status.${s}`) }))} onChange={(e) => setStatus(e.target.value)} />
            <Select label={t('cs.category')} hideLabel className="w-full sm:w-48" value={category} placeholder={t('cs.allCategories')}
              options={CATEGORIES.map((c) => ({ value: c, label: t(`cs.categoryValue.${c}`) }))} onChange={(e) => setCategory(e.target.value)} />
            <Checkbox label={t('cs.overdueOnly')} checked={overdue} onChange={(e) => setOverdue(e.target.checked)} className="min-h-11 items-center sm:min-h-0" />
          </FilterBar>
        )} />
      <Card padding="none">
        {narrow ? (
          list.isPending ? <Loading /> : list.isError ? <div className="p-4"><ErrorState error={list.error} onRetry={() => void list.refetch()} /></div>
            : list.data.items.length === 0 ? <EmptyState>{t('cs.empty')}</EmptyState> : (
              <MobileCardList items={list.data.items.map((x) => ({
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
            )
        ) : <DataTable caption={t('cs.title')} columns={columns} rows={list.data?.items ?? []} rowKey={(x) => x.id} loading={list.isPending}
          error={list.isError ? list.error : undefined} onRetry={() => void list.refetch()} empty={t('cs.empty')}
          onRowClick={(x) => void navigate(`/app/tickets/${x.id}`)} rowLabel={(x) => `${x.ticketNo} – ${x.subject}`} />}
      </Card>
      {open && <TicketDialog onClose={() => setOpen(false)} />}
    </>
  );
}

function TicketDialog({ onClose }: { onClose: () => void }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const m = useCreateTicket();
  const toast = useToast();
  const [search, setSearch] = useState('');
  const customers = useCustomerSearch(search);
  const [v, setV] = useState({ customerId: '', propertyId: '', category: 'INQUIRY', subCategory: '', priority: 'NORMAL', channel: 'HOTLINE', subject: '',
    description: '' });
  const f = (k: keyof typeof v) => ({ value: v[k], onChange: (e: React.ChangeEvent<HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement>) =>
    setV({ ...v, [k]: e.target.value, ...(k === 'category' ? { subCategory: '' } : {}) }) });
  const sel = (k: 'category' | 'priority' | 'channel', values: readonly string[], prefix: string) => (
    <Select label={t(`cs.${k}`)} {...f(k)} options={values.map((x) => ({ value: x, label: t(`cs.${prefix}.${x}`) }))} />
  );
  return (
    <Dialog open title={t('cs.create')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        m.mutate({ customerId: Number(v.customerId), propertyId: v.propertyId ? Number(v.propertyId) : undefined, category: v.category,
          subCategory: v.subCategory || undefined, priority: v.priority, channel: v.channel, subject: v.subject, description: v.description }, { onSuccess: (x) => {
          toast.show({ tone: 'success', title: t('cs.mobile.created', { no: x.ticketNo }) });
          void navigate(`/app/tickets/${x.id}`);
        } });
      }}>
        <Input label={t('cs.customerSearch')} value={search} onChange={(e) => setSearch(e.target.value)} />
        <Select label={t('cs.customer')} hideLabel required {...f('customerId')} placeholder={t('cs.pickCustomer')}
          options={(customers.data ?? []).map((c) => ({ value: String(c.id), label: `${c.customerCode} · ${c.fullName}${c.phoneMasked ? ` · ${c.phoneMasked}` : ''}` }))} />
        <PropertyPicker label={t('pickers.label.property')} value={v.propertyId ? Number(v.propertyId) : null}
          onChange={(x) => setV({ ...v, propertyId: x === null ? '' : String(x) })} />
        <div className="grid grid-cols-1 gap-3 sm:grid-cols-3">
          {sel('category', CATEGORIES, 'categoryValue')}{sel('priority', PRIORITIES, 'priorityValue')}{sel('channel', CHANNELS, 'channelValue')}
        </div>
        <CatalogueSelect typeCode={CATALOGUES.ticketCategory} parentCode={v.category} label={t('catalogues.subCategory')} className="grid gap-1 text-sm"
          value={v.subCategory} onChange={(subCategory) => setV({ ...v, subCategory })} allowEmpty="—" />
        <Input label={t('cs.subject')} required maxLength={255} {...f('subject')} />
        <Textarea label={t('cs.description')} required maxLength={4000} rows={4} {...f('description')} />
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-col-reverse gap-2 sm:flex-row sm:justify-end [&_button]:min-h-11 sm:[&_button]:min-h-8">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending}>{t('cs.create')}</Button>
        </div>
      </form>
    </Dialog>
  );
}
