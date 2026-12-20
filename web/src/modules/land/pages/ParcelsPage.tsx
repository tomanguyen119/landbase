import { Plus } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useSearchParams } from 'react-router';
import {
  Button, Card, cx, DataTable, ErrorState, FilterBar, focusRing, PageHeader, Select, Tabs, type ActiveFilter, type DataColumn,
} from '../../../design-system';
import { AiAskButtons } from '../../../domain-ui/AiContextActions';
import { formatNumber } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { useParcels, type Parcel } from '../api';
import { PARCEL_STATUSES, ParcelStatusBadge } from '../components/badges';
import { LandBankOverview } from '../components/LandBankOverview';
import { ParcelDetailDrawer, verifiedOn } from '../components/ParcelDetailDrawer';
import { useParcelActions } from '../components/useParcelActions';
import { useProjectNames } from '../detailApi';
import { EditParcelDialog, NewParcelDialog } from './ParcelEditor';

type View = 'list' | 'bank';

/**
 * Land parcels; legal data verified by a second person against the original certificate. Two views on the same route: the register (list + quick
 * view drawer) and the land bank overview ("Quản lý quỹ đất", ?view=bank) computed from the same register.
 */
export function ParcelsPage() {
  const { t } = useTranslation();
  const [sp, setSp] = useSearchParams();
  const view: View = sp.get('view') === 'bank' ? 'bank' : 'list';
  const canManage = useCan('land.parcel.manage');
  const [adding, setAdding] = useState(false);
  return (
    <>
      <PageHeader title={t('land.title')} description={t('land.description')}
        actions={(
          <>
            <Link className={cx('rounded-md px-2 py-1.5 text-sm font-medium text-primary hover:bg-primary-soft', focusRing)} to="/app/ivm/cases">{t('land.casesTitle')}</Link>
            {canManage && <Button variant="primary" icon={<Plus className="h-4 w-4" aria-hidden />} onClick={() => setAdding(true)}>{t('land.new')}</Button>}
          </>
        )} />
      <Tabs label={t('land.viewTabs')} value={view} onChange={(v) => setSp(v === 'bank' ? { view: 'bank' } : {}, { replace: true })}
        items={[{ id: 'list', label: t('land.tabs.list') }, { id: 'bank', label: t('land.tabs.bank') }]}>
        {view === 'bank' ? <LandBankOverview /> : <ParcelRegister />}
      </Tabs>
      {adding && <NewParcelDialog onClose={() => setAdding(false)} />}
    </>
  );
}

function ParcelRegister() {
  const { t } = useTranslation();
  const [status, setStatus] = useState('');
  const [q, setQ] = useState('');
  const list = useParcels({ legalStatus: status || undefined, q: q || undefined });
  const canManage = useCan('land.parcel.manage');
  const { actionsFor, run, act } = useParcelActions();
  const projects = useProjectNames();
  const [editing, setEditing] = useState<Parcel | null>(null);
  const [openId, setOpenId] = useState<number | null>(null);
  const open = openId === null ? null : list.data?.find((p) => p.id === openId) ?? null;

  const projectCell = (p: Parcel) => {
    if (p.projectId === null) return '—';
    const pr = projects.byId.get(p.projectId);
    return pr ? <span title={pr.projectName} className="font-mono">{pr.projectCode}</span> : <span className="num text-ink-muted">#{p.projectId}</span>;
  };
  const columns: DataColumn<Parcel>[] = [
    { key: 'code', header: t('land.parcelCode'), sortable: true, value: (p) => p.parcelCode,
      cell: (p) => <><span className="font-mono font-medium">{p.parcelCode}</span><div className="max-w-[16rem] truncate text-caption text-ink-muted">{p.parcelName}</div></> },
    { key: 'sheet', header: t('land.mapSheetShort'), headerLabel: t('land.mapSheetNo'), sortable: true, numeric: true, value: (p) => p.mapSheetNo },
    { key: 'no', header: t('land.parcelNoShort'), headerLabel: t('land.parcelNo'), sortable: true, numeric: true, value: (p) => p.parcelNo },
    { key: 'area', header: t('land.areaM2'), sortable: true, numeric: true, value: (p) => p.areaM2, cell: (p) => formatNumber(p.areaM2) },
    { key: 'purpose', header: t('land.landUsePurpose'), sortable: true, value: (p) => p.landUsePurpose, cell: (p) => <span className="font-mono">{p.landUsePurpose}</span> },
    { key: 'location', header: t('land.location'), value: (p) => p.province,
      cell: (p) => <>{[p.ward, p.district && t('bizGaps.parcel.oldDistrict', { district: p.district }), p.province].filter(Boolean).join(', ')}
        {p.addressCodeStatus === 'INVALID' && <div className="text-caption text-danger-fg">{t(`adminUnit.problems.${p.addressCodeProblem ?? 'PROVINCE_UNKNOWN'}`)}</div>}</> },
    { key: 'cert', header: t('land.certificateNo'), value: (p) => p.certificateNo },
    { key: 'status', header: t('land.legalStatus'), sortable: true, value: (p) => p.legalStatus,
      cell: (p) => <><ParcelStatusBadge status={p.legalStatus} />{p.statusReason && <div className="mt-0.5 max-w-[14rem] text-caption text-ink-muted">{p.statusReason}</div>}</> },
    { key: 'verified', header: t('land.verification'), sortable: true, value: (p) => (p.legalStatus === 'VERIFIED' ? p.verifiedAt ?? '' : ''),
      cell: (p) => <span className="num text-caption">{verifiedOn(p) ?? '—'}</span> },
    { key: 'project', header: t('land.project'), value: (p) => p.projectId, cell: projectCell },
    { key: 'actions', header: <span className="sr-only">{t('land.actions')}</span>, headerLabel: t('land.actions'),
      cell: (p) => (
        <div className="flex flex-wrap gap-1">
          {canManage && <Button size="sm" onClick={() => setEditing(p)}>{t('bizGaps.edit')}</Button>}
          {actionsFor(p).map((a) => (
            <Button key={a} size="sm" variant={a === 'verify' ? 'primary' : 'secondary'} loading={act.isPending} onClick={() => void run(p, a)}>{t(`land.act.${a}`)}</Button>
          ))}
          <AiAskButtons compact entity={{ type: 'land.Parcel', id: p.id, label: p.parcelCode }} />
        </div>
      ) },
  ];
  const active: ActiveFilter[] = [
    ...(status ? [{ key: 'status', label: `${t('land.legalStatus')}: ${t(`land.status.${status}`)}`, onRemove: () => setStatus('') }] : []),
    ...(q ? [{ key: 'q', label: `“${q}”`, onRemove: () => setQ('') }] : []),
  ];
  return (
    <>
      <FilterBar search={q} onSearch={setQ} searchLabel={t('land.search')} active={active} onClearAll={active.length > 1 ? () => { setStatus(''); setQ(''); } : undefined}
        resultCount={list.data?.length ?? null} className="mb-3">
        <Select hideLabel label={t('land.legalStatus')} value={status} onChange={(e) => setStatus(e.target.value)} className="w-full sm:w-48"
          placeholder={t('land.allStatuses')} options={PARCEL_STATUSES.map((s) => ({ value: s, label: t(`land.status.${s}`) }))} />
      </FilterBar>
      {act.isError && <div className="mb-3"><ErrorState error={act.error} /></div>}
      <Card padding="none" footer={<p className="mr-auto text-caption text-ink-muted">{t('land.note')}</p>}>
        <DataTable caption={t('land.caption')} columns={columns} rows={list.data ?? []} rowKey={(p) => p.id} loading={list.isPending}
          error={list.isError ? list.error : undefined} onRetry={() => void list.refetch()} empty={t('land.none')}
          density={(list.data?.length ?? 0) > 50 ? 'compact' : 'regular'} maxHeight="70vh"
          onRowClick={(p) => setOpenId(p.id)} rowLabel={(p) => t('land.openDetail', { code: p.parcelCode })} selectedKey={openId} />
      </Card>
      {open && (
        <ParcelDetailDrawer parcel={open} project={open.projectId !== null ? projects.byId.get(open.projectId) : undefined} canManage={canManage}
          actions={actionsFor(open)} busy={act.isPending} onAction={(a) => void run(open, a)} onEdit={() => setEditing(open)} onClose={() => setOpenId(null)} />
      )}
      {editing && <EditParcelDialog parcel={editing} onClose={() => setEditing(null)} />}
    </>
  );
}
