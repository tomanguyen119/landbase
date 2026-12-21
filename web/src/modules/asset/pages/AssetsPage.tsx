import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import { Button, Card, EmptyState, ErrorState, Loading, PageHeader } from '../../../design-system';
import { formatDate, formatVnd, codeLabel } from '../../../platform/format';
import { TypedInput } from '../../../design-system/DateInput';
import { useCan } from '../../../platform/permissions/useCan';
import { parseVnd, useAssets, useRegisterAsset } from '../api';
import { AstStatus, inputCls } from './shared';

const STATUSES = ['ACTIVE', 'PENDING_DISPOSAL', 'DISPOSED'];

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
  const field = (k: keyof typeof f, type = 'text') => (
    <TypedInput type={type} className={inputCls} placeholder={t(`ast.${k}`)} aria-label={t(`ast.${k}`)} value={f[k]} onChange={(e) => setF({ ...f, [k]: e.target.value })}
      required={['assetCode', 'assetName', 'category', 'acquisitionDate', 'acquisitionCost'].includes(k)} />
  );
  return (
    <>
      <PageHeader title={t('ast.title')} />
      <div className="mb-3 flex gap-2">
        <select className={inputCls} aria-label={t('ast.statusLabel')} value={status} onChange={(e) => setStatus(e.target.value)}>
          <option value="">{t('ast.allStatuses')}</option>
          {STATUSES.map((s) => <option key={s} value={s}>{t(`ast.statuses.${s}`)}</option>)}
        </select>
        <input className={inputCls} placeholder={t('ast.search')} aria-label={t('ast.search')} value={q} onChange={(e) => setQ(e.target.value)} />
      </div>
      <Card>
        {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} /> : list.data.items.length === 0 ? <EmptyState>{t('ast.none')}</EmptyState> : (
          <table className="w-full text-sm">
            <thead><tr className="text-left text-ink-muted"><th>{t('ast.assetCode')}</th><th>{t('ast.assetName')}</th><th>{t('ast.category')}</th>
              <th>{t('ast.acquisitionDate')}</th><th className="text-right">{t('ast.acquisitionCost')}</th><th>{t('ast.location')}</th><th /></tr></thead>
            <tbody>
              {list.data.items.map((a) => (
                <tr key={a.id} className="border-t border-line">
                  <td className="whitespace-nowrap"><Link className="font-mono text-link underline-offset-2 hover:underline" to={`/app/ast/assets/${a.id}`}>{a.assetCode}</Link></td><td className="font-medium text-ink">{a.assetName}</td>
                  <td title={a.category}>{codeLabel(t, 'ast.categories', a.category)}</td><td>{formatDate(a.acquisitionDate)}</td>
                  <td className="whitespace-nowrap text-right tabular-nums">{formatVnd(a.acquisitionCost)}</td><td className="min-w-56 text-ink-muted">{a.location}</td><td><AstStatus status={a.status} t={t} /></td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </Card>
      {canManage && (
        <Card title={t('ast.register')} className="mt-4">
          {reg.isError && <div className="mb-2"><ErrorState error={reg.error} /></div>}
          <form className="grid gap-2 sm:grid-cols-4" onSubmit={(e) => {
            e.preventDefault();
            reg.mutate({ ...f, serialNo: f.serialNo || undefined, location: f.location || undefined, acquisitionCost: parseVnd(f.acquisitionCost) },
              { onSuccess: (a) => nav(`/app/ast/assets/${a.id}`) });
          }}>
            {field('assetCode')}{field('assetName')}{field('category')}{field('serialNo')}
            {field('acquisitionDate', 'date')}{field('acquisitionCost')}{field('location')}
            <Button variant="primary" type="submit" loading={reg.isPending}>{t('ast.save')}</Button>
          </form>
          <p className="mt-2 text-xs text-ink-muted">{t('ast.costNote')}</p>
        </Card>
      )}
    </>
  );
}
