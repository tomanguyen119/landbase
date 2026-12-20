import { Plus, Users } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import { Avatar, Button, Dialog, EmptyState, ErrorState, Field, Loading, PageHeader } from '../../../design-system';
import { formatDate, formatNumber, formatVnd } from '../../../platform/format';
import { formatCompact } from '../../../design-system/charts';
import { useCustomerDeals, type CustomerDeals } from '../../../domain-ui/transactionParties';
import { useCan } from '../../../platform/permissions/useCan';
import { CONSENT_CHANNELS, useCreateCustomer, useCustomers } from '../api';
import { CrmStatus, Select, duplicateCandidates, inputCls, splitCodes } from './shared';
import { CustomFieldFilterBar } from '../../../domain-ui/CustomFieldFilterBar';
import { filterParams, type CustomFieldFilterState } from '../../../domain-ui/customFields';
import { TagChips, TagFilter } from './closeAndTags';
import { DateField } from '../../../design-system/DateInput';

const ID_TYPES = ['CCCD', 'PASSPORT', 'CMND', 'BUSINESS_REG', 'OTHER'] as const;

/** Creating a customer (06 §3.9): raw values only go in; consent purposes and policy version must match the approved CRM_CONSENT_PURPOSES. */
function CreateCustomerDialog({ onClose }: { onClose: () => void }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const m = useCreateCustomer();
  const [f, setF] = useState({
    customerType: 'INDIVIDUAL', fullName: '', dateOfBirth: '', gender: '', phone: '', email: '', idType: 'CCCD', idNumber: '', purposes: '',
    policyVersion: '', consentChannel: 'PAPER',
  });
  const [confirm, setConfirm] = useState(false);
  const set = (k: keyof typeof f) => (v: string) => setF((s) => ({ ...s, [k]: v }));
  const candidates = duplicateCandidates(m.error);
  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    m.mutate(
      {
        customerType: f.customerType, fullName: f.fullName.trim(), dateOfBirth: f.dateOfBirth || null, gender: f.gender || null,
        identities: f.idNumber.trim() ? [{ idType: f.idType, idNumber: f.idNumber.trim(), isPrimary: true }] : [],
        contactPoints: [
          ...(f.phone.trim() ? [{ channel: 'PHONE', value: f.phone.trim(), isPrimary: true }] : []),
          ...(f.email.trim() ? [{ channel: 'EMAIL', value: f.email.trim() }] : []),
        ],
        consents: splitCodes(f.purposes).map((p) => ({ purposeCode: p, policyVersion: f.policyVersion.trim(), granted: true, channel: f.consentChannel })),
        confirmNotDuplicate: confirm,
      },
      { onSuccess: (c) => navigate(`/app/customers/${c.id}`) },
    );
  };
  return (
    <Dialog open title={t('crm.customer.create')} onClose={onClose}>
      <form className="grid grid-cols-1 gap-3 sm:grid-cols-2" onSubmit={submit} autoComplete="off">
        <Select label={t('crm.customer.type')} value={f.customerType} onChange={set('customerType')} options={['INDIVIDUAL', 'ORGANIZATION']} t={t} prefix="crm.customerType" />
        <Field label={t('crm.customer.fullName')} value={f.fullName} onChange={(e) => set('fullName')(e.target.value)} required maxLength={255} />
        <DateField label={t('crm.customer.dateOfBirth')} value={f.dateOfBirth} onChange={(e) => set('dateOfBirth')(e.target.value)} />
        <Select label={t('crm.customer.gender')} value={f.gender} onChange={set('gender')} options={['M', 'F', 'O']} t={t} prefix="crm.gender" allowEmpty="—" />
        <Field label={t('crm.customer.phone')} value={f.phone} onChange={(e) => set('phone')(e.target.value)} inputMode="tel" />
        <Field label={t('crm.customer.email')} type="email" value={f.email} onChange={(e) => set('email')(e.target.value)} />
        <Select label={t('crm.customer.idType')} value={f.idType} onChange={set('idType')} options={ID_TYPES} t={t} prefix="crm.idType" />
        <Field label={t('crm.customer.idNumber')} value={f.idNumber} onChange={(e) => set('idNumber')(e.target.value)} />
        <Field label={t('crm.consent.purposes')} value={f.purposes} onChange={(e) => set('purposes')(e.target.value)} placeholder="CONTRACT, MARKETING" />
        <Field label={t('crm.consent.policyVersion')} value={f.policyVersion} onChange={(e) => set('policyVersion')(e.target.value)} />
        <Select label={t('crm.consent.channel')} value={f.consentChannel} onChange={set('consentChannel')} options={CONSENT_CHANNELS} t={t} prefix="crm.consentChannel" />
        <p className="text-xs text-ink-muted sm:col-span-2">{t('crm.consent.hint')}</p>
        {m.isError && (
          <div className="sm:col-span-2">
            <ErrorState error={m.error} />
            {candidates && candidates.length > 0 && (
              <div className="mt-2 flex flex-col gap-1 text-sm">
                <span>{t('crm.duplicate.candidates')}</span>
                {candidates.map((id) => (
                  <Link key={id} className="text-link underline" to={`/app/customers/${id}`}>
                    #{id}
                  </Link>
                ))}
                <label className="flex items-center gap-2">
                  <input type="checkbox" checked={confirm} onChange={(e) => setConfirm(e.target.checked)} />
                  {t('crm.duplicate.confirmDifferent')}
                </label>
              </div>
            )}
          </div>
        )}
        <div className="flex justify-end gap-2 sm:col-span-2">
          <Button type="button" onClick={onClose}>
            {t('app.cancel')}
          </Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={!f.fullName.trim()}>
            {t('app.save')}
          </Button>
        </div>
      </form>
    </Dialog>
  );
}

export function CustomersPage() {
  const { t } = useTranslation();
  const canCreate = useCan('crm.customer.create');
  const [creating, setCreating] = useState(false);
  const [search, setSearch] = useState('');
  const [phone, setPhone] = useState('');
  const [page, setPage] = useState(1);
  const [cf, setCf] = useState<CustomFieldFilterState[]>([]);
  const deals = useCustomerDeals();
  const [tags, setTags] = useState<string[]>([]);
  const [tagMatch, setTagMatch] = useState<'ANY' | 'ALL'>('ANY');
  const q = useCustomers({ search: search.trim() || undefined, phone: phone.trim() || undefined, page, pageSize: 50, ...filterParams(cf),
    tags: tags.length ? tags.join(',') : undefined, tagMatch: tags.length > 1 ? tagMatch : undefined });
  return (
    <>
      <PageHeader
        title={t('crm.customer.list')}
        actions={
          canCreate && (
            <Button variant="primary" onClick={() => setCreating(true)}>
              <Plus className="h-4 w-4" aria-hidden />
              {t('crm.customer.create')}
            </Button>
          )
        }
      />
      <div className="mb-3 flex flex-wrap gap-2">
        <input type="search" aria-label={t('crm.customer.search')} placeholder={t('crm.customer.search')} className={`${inputCls} w-full sm:w-64`} value={search}
          onChange={(e) => { setSearch(e.target.value); setPage(1); }} />
        <input type="search" aria-label={t('crm.customer.phoneExact')} placeholder={t('crm.customer.phoneExact')} className={`${inputCls} w-full sm:w-56`} value={phone}
          onChange={(e) => { setPhone(e.target.value); setPage(1); }} />
      </div>
      <TagFilter value={tags} match={tagMatch} onChange={(v, m) => { setTags(v); setTagMatch(m); setPage(1); }} />
      <CustomFieldFilterBar entityType="CUSTOMER" filters={cf} onChange={(f) => { setCf(f); setPage(1); }} />
      {q.isPending ? (
        <Loading />
      ) : q.isError ? (
        <ErrorState error={q.error} onRetry={() => void q.refetch()} />
      ) : q.data.items.length === 0 ? (
        <EmptyState icon={Users} title={t('crm.customer.empty')} action={canCreate && <Button variant="primary" onClick={() => setCreating(true)}><Plus className="h-4 w-4" aria-hidden />{t('crm.customer.create')}</Button>} />
      ) : (
        <div className="lb-table-wrap lb-table-sticky">
          <ul className="divide-y divide-line sm:hidden">
            {q.data.items.map((c) => (
              <li key={c.id}>
                <Link to={`/app/customers/${c.id}`} className="flex items-center gap-3 px-4 py-3 transition-colors active:bg-surface-2">
                  <Avatar name={c.fullName} size="md" />
                  <span className="min-w-0 flex-1">
                    <span className="block truncate font-medium text-ink">{c.fullName}</span>
                    <span className="block truncate text-xs text-ink-muted tabular-nums">{c.customerCode} · {c.phoneMasked ?? '—'}</span>
                  </span>
                  {c.status !== 'ACTIVE' ? <CrmStatus status={c.status} t={t} /> : deals?.get(c.id)?.signedValue ? (
                    <span className="shrink-0 text-sm font-medium tabular-nums text-ink">{formatCompact(deals.get(c.id)!.signedValue, 'VND', true)}</span>) : null}
                </Link>
              </li>
            ))}
          </ul>
          <table className="hidden w-full text-sm sm:table">
            <thead className="text-left text-ink-muted">
              <tr>
                <th className="px-4 py-2.5">{t('crm.customer.code')}</th>
                <th className="px-4 py-2.5">{t('crm.customer.fullName')}</th>
                <th className="px-4 py-2.5">{t('crm.customer.phone')}</th>
                <th className="px-4 py-2.5">{t('crm.customer.idNumber')}</th>
                {deals && <th className="px-4 py-2.5 text-right">{t('crm.customer.deals')}</th>}
                <th className="px-4 py-2.5">{t('crm.createdAt')}</th>
              </tr>
            </thead>
            <tbody>
              {q.data.items.map((c) => (
                <tr key={c.id} className="border-t border-line">
                  <td className="px-4 py-2.5 font-mono">
                    <Link className="text-link underline-offset-2 hover:underline" to={`/app/customers/${c.id}`}>
                      {c.customerCode}
                    </Link>
                  </td>
                  <td className="px-4 py-2.5">
                    <span className="flex items-center gap-2.5"><Avatar name={c.fullName} />
                      <span className="min-w-0">
                        <span className="flex items-center gap-2"><span className="font-medium text-ink">{c.fullName}</span>
                          {/* every customer is "đang hoạt động" by default: only another state earns a pill */}
                          {c.status !== 'ACTIVE' && <CrmStatus status={c.status} t={t} />}</span>
                        {/* tags ride under the name instead of a column that is empty for most rows */}
                        {(c.tags ?? []).length > 0 && <span className="mt-1 block" aria-label={t('crm.tags.title')}><TagChips codes={c.tags ?? []} /></span>}
                      </span>
                    </span>
                  </td>
                  <td className="px-4 py-2.5 font-mono">{c.phoneMasked ?? '—'}</td>
                  <td className="px-4 py-2.5 font-mono">{c.idNumberMasked ?? '—'}</td>
                  {deals && <td className="whitespace-nowrap px-4 py-2.5 text-right"><DealsCell d={deals.get(c.id)} /></td>}
                  <td className="px-4 py-2.5">{formatDate(c.createdAt)}</td>
                </tr>
              ))}
            </tbody>
          </table>
          <div className="flex items-center justify-between border-t border-line px-3 py-2 text-xs text-ink-muted">
            <span>{t('crm.total', { count: q.data.total, value: formatNumber(q.data.total) })}</span>
            <span className="flex gap-2">
              <Button disabled={page <= 1} onClick={() => setPage((p) => p - 1)}>‹</Button>
              <Button disabled={page * q.data.pageSize >= q.data.total} onClick={() => setPage((p) => p + 1)}>›</Button>
            </span>
          </div>
        </div>
      )}
      {creating && <CreateCustomerDialog onClose={() => setCreating(false)} />}
    </>
  );
}

/** Live deals and signed contract value of a customer: "2 giao dịch" over "8,5 tỷ ₫ · 1 HĐ"; a muted dash for none. */
function DealsCell({ d }: { d: CustomerDeals | undefined }) {
  const { t } = useTranslation();
  if (!d || (d.open === 0 && d.signedCount === 0)) return <span className="text-ink-subtle">—</span>;
  return (
    <span className="flex flex-col items-end leading-tight">
      {d.signedCount > 0
        ? <span className="font-medium tabular-nums text-ink" title={formatVnd(d.signedValue)}>{formatCompact(d.signedValue, 'VND', true)}</span>
        : <span className="text-ink-muted">{t('crm.customer.noContract')}</span>}
      <span className="text-xs text-ink-subtle tabular-nums">{t('crm.customer.dealCount', { count: d.open })}{d.signedCount > 0 && ` · ${t('crm.customer.contractCount', { count: d.signedCount })}`}</span>
    </span>
  );
}
