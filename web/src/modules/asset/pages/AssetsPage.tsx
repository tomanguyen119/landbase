import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import { Button, Card, DataTable, DatePicker, ErrorState, FilterBar, Input, PageHeader, Select } from '../../../design-system';
import { codeLabel, formatDate, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { parseVnd, useAssets, useRegisterAsset, type Asset } from '../api';
import { AstStatus } from './shared';

const STATUSES = ['ACTIVE', 'PENDING_DISPOSAL', 'DISPOSED'];
const REQUIRED = ['assetCode', 'assetName', 'category', 'acquisitionDate', 'acquisitionCost'];

/** Asset register of the legal entity and registration of a new asset (cost is fixed once registered). */
export function AssetsPage() {
  const { t } = useTranslation();
  const nav = useNavigate();
  const [status, setStatus] = useState('ACTIVE');
  const [q, setQ] = useState('');
  const list = useAssets({ status: status || undefined, q: q || undefined });
  const canManage = useCan('ast.asset.manage');
  const reg = useRegisterAsset();
  const [f, setF] = useState({ assetCode: '', assetName: '', category: '', serialNo: '', acquisitionDate: '', acquisitionCost: '', location: '' });
  const field = (k: Exclude<keyof typeof f, 'acquisitionDate'>, extra?: { numeric?: boolean }) => (
    <Input label={t(`ast.${k}`)} value={f[k]} onChange={(e) => setF({ ...f, [k]: e.target.value })} required={REQUIRED.includes(k)}
      {...(extra?.numeric ? { numeric: true, suffix: '₫', inputMode: 'numeric' as const } : {})} />
  );
  return (
    <>
      <PageHeader title={t('ast.title')} description={t('ast.titleHint')} />
      <Card padding="none">
        <FilterBar className="border-b border-line p-3" search={q} onSearch={setQ} searchLabel={t('ast.search')} resultCount={list.data?.total}>
          <Select hideLabel label={t('ast.statusLabel')} className="w-48" value={status} onChange={(e) => setStatus(e.target.value)} placeholder={t('ast.allStatuses')}
            options={STATUSES.map((s) => ({ value: s, label: t(`ast.statusValue.${s}`, { defaultValue: s }) }))} />
        </FilterBar>
        <DataTable<Asset> caption={t('ast.title')} rows={list.data?.items ?? []} rowKey={(a) => a.id} loading={list.isPending} error={list.error}
          empty={t('ast.none')} onRowClick={(a) => nav(`/app/ast/assets/${a.id}`)} rowLabel={(a) => `${a.assetCode} – ${a.assetName}`}
          columns={[
            { key: 'code', header: t('ast.assetCode'), cell: (a) => <Link className="num font-mono text-link underline-offset-2 hover:underline" to={`/app/ast/assets/${a.id}`}>{a.assetCode}</Link> },
            { key: 'name', header: t('ast.assetName'), value: (a) => a.assetName, cell: (a) => <span className="font-medium text-ink">{a.assetName}</span> },
            { key: 'category', header: t('ast.category'), cell: (a) => <span title={a.category}>{codeLabel(t, 'ast.categories', a.category)}</span> },
            { key: 'date', header: t('ast.acquisitionDate'), cell: (a) => <span className="num">{formatDate(a.acquisitionDate)}</span> },
            { key: 'cost', header: t('ast.acquisitionCost'), numeric: true, cell: (a) => formatVnd(a.acquisitionCost) },
            { key: 'location', header: t('ast.location'), value: (a) => a.location, cell: (a) => <span className="text-ink-muted">{a.location}</span> },
            { key: 'status', header: t('ast.statusLabel'), cell: (a) => <AstStatus status={a.status} t={t} /> },
          ]} />
      </Card>
      {canManage && (
        <Card title={t('ast.register')} className="mt-4 xl:mt-6" footer={<p className="mr-auto text-caption text-ink-muted">{t('ast.costNote')}</p>}>
          {reg.isError && <div className="mb-3"><ErrorState error={reg.error} /></div>}
          <form className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4" onSubmit={(e) => {
            e.preventDefault();
            reg.mutate({ ...f, serialNo: f.serialNo || undefined, location: f.location || undefined, acquisitionCost: parseVnd(f.acquisitionCost) },
              { onSuccess: (a) => nav(`/app/ast/assets/${a.id}`) });
          }}>
            {field('assetCode')}{field('assetName')}{field('category')}{field('serialNo')}
            <DatePicker label={t('ast.acquisitionDate')} value={f.acquisitionDate} onChange={(v) => setF({ ...f, acquisitionDate: v })} required />
            {field('acquisitionCost', { numeric: true })}{field('location')}
            <div className="flex items-end"><Button variant="primary" type="submit" loading={reg.isPending}>{t('ast.save')}</Button></div>
          </form>
        </Card>
      )}
    </>
  );
}
