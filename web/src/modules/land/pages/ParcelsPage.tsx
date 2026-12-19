import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Button, Card, cx, EmptyState, ErrorState, Loading, PageHeader } from '../../../design-system';
import { AiAskButtons } from '../../../domain-ui/AiContextActions';
import { useAuthStore } from '../../../platform/auth/authStore';
import { useCan } from '../../../platform/permissions/useCan';
import { parcelActions, useParcelAction, useParcels, type Parcel } from '../api';
import { EditParcelDialog, NewParcelForm, inputCls } from './ParcelEditor';

export { inputCls };
const tone: Record<string, string> = { UNVERIFIED: 'bg-warning-soft text-warning', VERIFIED: 'bg-success-soft text-success', DISPUTED: 'bg-danger-soft text-danger' };

/** Land parcels; legal data verified by a second person against the original certificate. */
export function ParcelsPage() {
  const { t } = useTranslation();
  const [status, setStatus] = useState('');
  const [q, setQ] = useState('');
  const list = useParcels({ legalStatus: status || undefined, q: q || undefined });
  const me = useAuthStore((s) => s.me?.userId);
  const canManage = useCan('land.parcel.manage');
  const canVerify = useCan('land.parcel.verify');
  const act = useParcelAction();
  const [editing, setEditing] = useState<Parcel | null>(null);
  return (
    <>
      <PageHeader title={t('land.title')}>
        <Link className="text-sm text-primary underline" to="/app/ivm/cases">{t('land.casesTitle')}</Link>
      </PageHeader>
      <div className="mb-3 flex gap-2">
        <select className={inputCls} aria-label={t('land.legalStatus')} value={status} onChange={(e) => setStatus(e.target.value)}>
          <option value="">{t('land.allStatuses')}</option>
          {Object.keys(tone).map((s) => <option key={s} value={s}>{t(`land.status.${s}`)}</option>)}
        </select>
        <input className={inputCls} placeholder={t('land.search')} aria-label={t('land.search')} value={q} onChange={(e) => setQ(e.target.value)} />
      </div>
      {act.isError && <div className="mb-3"><ErrorState error={act.error} /></div>}
      <Card>
        {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} /> : list.data.length === 0 ? <EmptyState>{t('land.none')}</EmptyState> : (
          <table className="w-full text-sm">
            <thead><tr className="text-left text-ink-muted"><th>{t('land.parcelCode')}</th><th>{t('land.parcelName')}</th><th>{t('land.location')}</th>
              <th className="text-right">{t('land.areaM2')}</th><th>{t('land.landUsePurpose')}</th><th>{t('land.certificateNo')}</th><th /><th /></tr></thead>
            <tbody>
              {list.data.map((p) => (
                <tr key={p.id} className="border-t border-line align-top">
                  <td className="font-mono">{p.parcelCode}</td><td>{p.parcelName}</td>
                  <td>{[p.mapSheetNo && `${t('land.sheet')} ${p.mapSheetNo}`, p.parcelNo && `${t('land.parcel')} ${p.parcelNo}`, p.ward, p.district && t('bizGaps.parcel.oldDistrict', { district: p.district }), p.province].filter(Boolean).join(', ')}
                    {p.addressCodeStatus === 'INVALID' && <div className="text-xs text-danger">{t(`adminUnit.problems.${p.addressCodeProblem ?? 'PROVINCE_UNKNOWN'}`)}</div>}</td>
                  <td className="text-right tabular-nums">{p.areaM2.toLocaleString('vi-VN')}</td><td className="font-mono">{p.landUsePurpose}</td><td>{p.certificateNo ?? '–'}</td>
                  <td><span className={cx('rounded px-1.5 py-0.5 text-xs font-medium', tone[p.legalStatus])}>{t(`land.status.${p.legalStatus}`)}</span>
                    {p.statusReason && <div className="text-xs text-ink-muted">{p.statusReason}</div>}</td>
                  <td className="flex gap-1">
                    {canManage && <Button onClick={() => setEditing(p)}>{t('bizGaps.edit')}</Button>}
                    {parcelActions(p, me, canVerify).map((a) => (
                      <Button key={a} variant={a === 'verify' ? 'primary' : undefined} loading={act.isPending} onClick={() => {
                        if (a === 'verify') { if (window.confirm(t('land.verifyAsk', { code: p.parcelCode }))) act.mutate({ id: p.id, action: a, rowVersion: p.rowVersion }); return; }
                        const reason = window.prompt(t('land.reasonAsk')) ?? '';
                        if (reason.trim()) act.mutate({ id: p.id, action: a, rowVersion: p.rowVersion, reason });
                      }}>{t(`land.act.${a}`)}</Button>
                    ))}
                    <AiAskButtons compact entity={{ type: 'land.Parcel', id: p.id, label: p.parcelCode }} />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        <p className="mt-2 text-xs text-ink-muted">{t('land.note')}</p>
      </Card>
      {canManage && (
        <Card title={t('land.new')} className="mt-4">
          <NewParcelForm />
        </Card>
      )}
      {editing && <EditParcelDialog parcel={editing} onClose={() => setEditing(null)} />}
    </>
  );
}
