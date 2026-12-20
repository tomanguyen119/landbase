import { Plus } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import {
  Button, Card, Checkbox, DataTable, DatePicker, Dialog, ErrorState, FilterBar, Input, PageHeader, Pagination, SearchInput,
  type DataColumn,
} from '../../../design-system';
import { formatDate } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { CONSENT_CHANNELS, useCreateCustomer, useCustomers, type CustomerListItem } from '../api';
import { CrmStatus, Select, duplicateCandidates, splitCodes } from './shared';
import { CustomFieldFilterBar } from '../../../domain-ui/CustomFieldFilterBar';
import { filterParams, type CustomFieldFilterState } from '../../../domain-ui/customFields';
import { TagChips, TagFilter } from './closeAndTags';
import { PersonCell } from '../components/ContactCard';

const ID_TYPES = ['CCCD', 'PASSPORT', 'CMND', 'BUSINESS_REG', 'OTHER'] as const;
const PAGE_SIZE = 50;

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
    <Dialog open title={t('crm.customer.create')} onClose={onClose} size="lg">
      <form className="grid grid-cols-1 gap-3 sm:grid-cols-2" onSubmit={submit} autoComplete="off">
        <Select label={t('crm.customer.type')} value={f.customerType} onChange={set('customerType')} options={['INDIVIDUAL', 'ORGANIZATION']} t={t} prefix="crm.customerType" />
        <Input label={t('crm.customer.fullName')} value={f.fullName} onChange={(e) => set('fullName')(e.target.value)} required maxLength={255} />
        <DatePicker label={t('crm.customer.dateOfBirth')} value={f.dateOfBirth} onChange={set('dateOfBirth')} />
        <Select label={t('crm.customer.gender')} value={f.gender} onChange={set('gender')} options={['M', 'F', 'O']} t={t} prefix="crm.gender" allowEmpty="—" />
        <Input label={t('crm.customer.phone')} value={f.phone} onChange={(e) => set('phone')(e.target.value)} inputMode="tel" />
        <Input label={t('crm.customer.email')} type="email" value={f.email} onChange={(e) => set('email')(e.target.value)} />
        <Select label={t('crm.customer.idType')} value={f.idType} onChange={set('idType')} options={ID_TYPES} t={t} prefix="crm.idType" />
        <Input label={t('crm.customer.idNumber')} value={f.idNumber} onChange={(e) => set('idNumber')(e.target.value)} />
        <Input label={t('crm.consent.purposes')} value={f.purposes} onChange={(e) => set('purposes')(e.target.value)} placeholder="CONTRACT, MARKETING" />
        <Input label={t('crm.consent.policyVersion')} value={f.policyVersion} onChange={(e) => set('policyVersion')(e.target.value)} />
        <Select label={t('crm.consent.channel')} value={f.consentChannel} onChange={set('consentChannel')} options={CONSENT_CHANNELS} t={t} prefix="crm.consentChannel" />
        <p className="text-caption text-ink-muted sm:col-span-2">{t('crm.consent.hint')}</p>
        {m.isError && (
          <div className="sm:col-span-2">
            <ErrorState error={m.error} />
            {candidates && candidates.length > 0 && (
              <div className="mt-2 flex flex-col gap-1 text-sm">
                <span>{t('crm.duplicate.candidates')}</span>
                {candidates.map((id) => (
                  <Link key={id} className="num text-primary underline" to={`/app/customers/${id}`}>
                    #{id}
                  </Link>
                ))}
                <Checkbox label={t('crm.duplicate.confirmDifferent')} checked={confirm} onChange={(e) => setConfirm(e.target.checked)} />
              </div>
            )}
          </div>
        )}
        <div className="flex flex-wrap justify-end gap-2 sm:col-span-2">
          <Button type="button" variant="secondary" onClick={onClose}>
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
  const navigate = useNavigate();
  const canCreate = useCan('crm.customer.create');
  const [creating, setCreating] = useState(false);
  const [search, setSearch] = useState('');
  const [phone, setPhone] = useState('');
  const [page, setPage] = useState(1);
  const [cf, setCf] = useState<CustomFieldFilterState[]>([]);
  const [tags, setTags] = useState<string[]>([]);
  const [tagMatch, setTagMatch] = useState<'ANY' | 'ALL'>('ANY');
  const q = useCustomers({ search: search.trim() || undefined, phone: phone.trim() || undefined, page, pageSize: PAGE_SIZE, ...filterParams(cf),
    tags: tags.length ? tags.join(',') : undefined, tagMatch: tags.length > 1 ? tagMatch : undefined });
  const columns: DataColumn<CustomerListItem>[] = [
    { key: 'code', header: t('crm.customer.code'), width: '8rem', cell: (c) => (
      <Link className="num text-primary underline-offset-2 hover:underline" to={`/app/customers/${c.id}`}>{c.customerCode}</Link>
    ) },
    { key: 'name', header: t('crm.customer.fullName'), cell: (c) => <PersonCell name={c.fullName} sub={t(`crm.customerType.${c.customerType}`, { defaultValue: c.customerType })} /> },
    { key: 'phone', header: t('crm.customer.phone'), cell: (c) => <span className="num">{c.phoneMasked ?? '—'}</span> },
    { key: 'id', header: t('crm.customer.idNumber'), cell: (c) => <span className="num">{c.idNumberMasked ?? '—'}</span> },
    { key: 'tags', header: t('crm.tags.title'), cell: (c) => <TagChips codes={c.tags ?? []} /> },
    { key: 'status', header: t('crm.customer.status'), cell: (c) => <CrmStatus status={c.status} t={t} /> },
    { key: 'createdAt', header: t('crm.createdAt'), numeric: true, cell: (c) => formatDate(c.createdAt) },
  ];
  const resetPage = <T,>(fn: (v: T) => void) => (v: T) => { fn(v); setPage(1); };
  const filtered = !!(search.trim() || phone.trim() || tags.length || cf.length);
  return (
    <>
      <PageHeader
        title={t('crm.customer.list')}
        description={t('crm.customer.listHint')}
        actions={
          canCreate && (
            <Button variant="primary" icon={<Plus className="h-4 w-4" aria-hidden />} onClick={() => setCreating(true)}>
              {t('crm.customer.create')}
            </Button>
          )
        }
      />
      <div className="mb-3 flex flex-col gap-2">
        <FilterBar search={search} onSearch={resetPage(setSearch)} searchLabel={t('crm.customer.search')}
          resultCount={q.data?.total ?? null}>
          <SearchInput value={phone} onChange={resetPage(setPhone)} label={t('crm.customer.phoneExact')} placeholder={t('crm.customer.phoneExact')}
            inputMode="tel" className="w-full sm:w-56" />
        </FilterBar>
        <TagFilter value={tags} match={tagMatch} onChange={(v, m) => { setTags(v); setTagMatch(m); setPage(1); }} />
        <CustomFieldFilterBar entityType="CUSTOMER" filters={cf} onChange={(f) => { setCf(f); setPage(1); }} />
      </div>
      <Card padding="none">
        {q.isError ? (
          <div className="p-4"><ErrorState error={q.error} onRetry={() => void q.refetch()} /></div>
        ) : (
          <DataTable caption={t('crm.customer.list')} columns={columns} rows={q.data?.items ?? []} rowKey={(c) => c.id} loading={q.isPending}
            onRowClick={(c) => navigate(`/app/customers/${c.id}`)} rowLabel={(c) => `${c.customerCode} · ${c.fullName}`}
            empty={filtered ? t('crm.customer.emptyFiltered') : t('crm.customer.empty')} />
        )}
        {q.data && q.data.total > 0 && (
          <div className="border-t border-line px-3 py-2">
            <Pagination page={page} pageSize={q.data.pageSize || PAGE_SIZE} total={q.data.total} onPageChange={setPage} />
          </div>
        )}
      </Card>
      {creating && <CreateCustomerDialog onClose={() => setCreating(false)} />}
    </>
  );
}
