import { Lock, Pencil, Rocket, Unlock } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { Button, Card, Dialog, EmptyState, ErrorState, Field, Loading, PageHeader } from '../../../design-system';
import { PropertyStatusStrip } from '../../../domain-ui/PropertyStatusStrip';
import { StatusBadge } from '../../../domain-ui/StatusBadge';
import { useStatusCatalog } from '../../../domain-ui/propertyStatus';
import { formatArea, formatDateTime, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { useActivePrice, useLockMutation, useProperty, useReleaseProperties, useStatusHistory, type Property } from '../api';
import { PropertyForm } from './PropertyForm';

function LockAction({ p }: { p: Property }) {
  const { t } = useTranslation();
  const [open, setOpen] = useState(false);
  const [reason, setReason] = useState('');
  const m = useLockMutation(p.id);
  const lock = p.statuses.sales !== 'LOCKED';
  // Only the transitions M06 owns are offered: AVAILABLE → LOCKED and back (10 §5.1). The server re-checks everything.
  if (!(p.statuses.sales === 'AVAILABLE' || p.statuses.sales === 'LOCKED')) return null;

  return (
    <>
      <Button onClick={() => { setReason(''); m.reset(); setOpen(true); }}>
        {lock ? <Lock className="h-4 w-4" aria-hidden /> : <Unlock className="h-4 w-4" aria-hidden />}
        {lock ? t('property.lock') : t('property.unlock')}
      </Button>
      <Dialog open={open} title={lock ? t('property.lock') : t('property.unlock')} onClose={() => setOpen(false)}>
        <form
          className="flex flex-col gap-3"
          onSubmit={(e) => {
            e.preventDefault();
            if (!reason.trim()) return;
            m.mutate({ lock, reason: reason.trim(), rowVersion: p.rowVersion }, { onSuccess: () => setOpen(false) });
          }}
        >
          <Field label={t('property.reason')} required maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} />
          {m.isError && <ErrorState error={m.error} />}
          <div className="flex justify-end gap-2">
            <Button type="button" onClick={() => setOpen(false)}>
              {t('app.cancel')}
            </Button>
            <Button type="submit" variant="primary" loading={m.isPending} disabled={!reason.trim()}>
              {t('app.confirm')}
            </Button>
          </div>
        </form>
      </Dialog>
    </>
  );
}

/** READY_FOR_SALE → AVAILABLE for one unit (03 §3.9); the server re-checks the sales gate and the active price. */
function ReleaseAction({ p }: { p: Property }) {
  const { t } = useTranslation();
  const [open, setOpen] = useState(false);
  const [reason, setReason] = useState('');
  const m = useReleaseProperties();
  if (p.statuses.sales !== 'READY_FOR_SALE') return null;
  return (
    <>
      <Button variant="primary" onClick={() => { setReason(''); m.reset(); setOpen(true); }}>
        <Rocket className="h-4 w-4" aria-hidden />
        {t('price.release')}
      </Button>
      <Dialog open={open} title={t('price.release')} onClose={() => setOpen(false)}>
        <form
          className="flex flex-col gap-3"
          onSubmit={(e) => {
            e.preventDefault();
            if (!reason.trim()) return;
            m.mutate({ propertyIds: [p.id], reason: reason.trim() }, { onSuccess: () => setOpen(false) });
          }}
        >
          <Field label={t('property.reason')} required maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} />
          {m.isError && <ErrorState error={m.error} />}
          <div className="flex justify-end gap-2">
            <Button type="button" onClick={() => setOpen(false)}>
              {t('app.cancel')}
            </Button>
            <Button type="submit" variant="primary" loading={m.isPending} disabled={!reason.trim()}>
              {t('app.confirm')}
            </Button>
          </div>
        </form>
      </Dialog>
    </>
  );
}

function PriceCard({ id }: { id: number }) {
  const { t } = useTranslation();
  const q = useActivePrice(id, true);
  return (
    <Card title={t('price.activePrice')}>
      {q.isPending ? (
        <Loading />
      ) : q.isError ? (
        <ErrorState error={q.error} />
      ) : q.data === null ? (
        <EmptyState>{t('price.noActivePrice')}</EmptyState>
      ) : (
        <dl className="grid grid-cols-2 gap-x-3 gap-y-2 text-sm">
          <dt className="text-ink-muted">{t('price.list')}</dt>
          <dd>
            <Link className="text-primary hover:underline" to={`/app/price-list-versions/${q.data.priceListVersionId}`}>
              {q.data.priceListCode} · v{q.data.versionNo}
            </Link>
          </dd>
          <dt className="text-ink-muted">{t('price.unitPriceExVat')}</dt>
          <dd className="tabular-nums">{formatVnd(q.data.unitPriceExVat)}</dd>
          <dt className="text-ink-muted">{t('price.priceExVat')}</dt>
          <dd className="tabular-nums">{formatVnd(q.data.priceExVat)}</dd>
          <dt className="text-ink-muted">{t('price.vat')}</dt>
          <dd className="tabular-nums">{formatVnd(q.data.vatAmount)}</dd>
          <dt className="text-ink-muted">{t('price.maintenance')}</dt>
          <dd className="tabular-nums">{formatVnd(q.data.maintenanceFee)}</dd>
          <dt className="text-ink-muted">{t('price.totalPrice')}</dt>
          <dd className="font-semibold tabular-nums">{formatVnd(q.data.totalPrice)}</dd>
        </dl>
      )}
    </Card>
  );
}

export function PropertyDetailPage() {
  const { t } = useTranslation();
  const id = Number(useParams().id);
  const q = useProperty(id);
  const history = useStatusHistory(id);
  const canLock = useCan('prop.property.lock');
  const canManage = useCan('prop.property.manage');
  const canRelease = useCan('prop.property.release');
  const canSeePrice = useCan('prop.pricelist.view');
  const [editing, setEditing] = useState(false);
  const { data: catalog } = useStatusCatalog();
  const dimName = (d: string) => catalog?.dimensions.find((x) => x.code === d)?.name ?? d;

  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const p = q.data;

  return (
    <>
      <PageHeader
        title={p.propertyCode}
        actions={
          <div className="flex flex-wrap gap-2">
            {canManage && (
              <Button onClick={() => setEditing(true)}>
                <Pencil className="h-4 w-4" aria-hidden />
                {t('property.edit')}
              </Button>
            )}
            {canRelease && <ReleaseAction p={p} />}
            {canLock && <LockAction p={p} />}
          </div>
        }
      >
        <Link className="text-primary hover:underline" to={`/app/inventory/${p.projectId}`}>
          {t('property.inventory')}
        </Link>{' '}
        · {p.propertyTypeCode} · {t('property.statusVersion')} {p.statusVersion}
      </PageHeader>
      <div className="grid gap-4 lg:grid-cols-3">
        <Card title={t('property.detail')}>
          <dl className="grid grid-cols-2 gap-x-3 gap-y-2 text-sm">
            <dt className="text-ink-muted">{t('property.type')}</dt>
            <dd>{p.propertyTypeCode}</dd>
            <dt className="text-ink-muted">{t('property.floor')}</dt>
            <dd>{p.floorNo ?? '—'}</dd>
            <dt className="text-ink-muted">{t('property.netArea')}</dt>
            <dd>{formatArea(p.netAreaM2)}</dd>
            <dt className="text-ink-muted">{t('property.grossArea')}</dt>
            <dd>{formatArea(p.grossAreaM2)}</dd>
            {p.landAreaM2 !== null && (
              <>
                <dt className="text-ink-muted">{t('property.landArea')}</dt>
                <dd>{formatArea(p.landAreaM2)}</dd>
              </>
            )}
            <dt className="text-ink-muted">{t('property.bedrooms')}</dt>
            <dd>{p.bedrooms ?? '—'}</dd>
            <dt className="text-ink-muted">{t('property.direction')}</dt>
            <dd>{p.direction ?? '—'}</dd>
            <dt className="text-ink-muted">{t('property.view')}</dt>
            <dd>{p.viewDescription ?? '—'}</dd>
            <dt className="text-ink-muted">{t('property.openDefects')}</dt>
            <dd>{p.openDefectCount}</dd>
            {p.lockReason && (
              <>
                <dt className="text-ink-muted">{t('property.lockReason')}</dt>
                <dd>{p.lockReason}</dd>
              </>
            )}
          </dl>
        </Card>
        <Card title={t('property.statuses')} className={canSeePrice ? undefined : 'lg:col-span-2'}>
          <PropertyStatusStrip statuses={p.statuses} />
        </Card>
        {canSeePrice && <PriceCard id={p.id} />}
        <Card title={t('property.history')} className="lg:col-span-3">
          {history.isPending ? (
            <Loading />
          ) : history.isError ? (
            <ErrorState error={history.error} />
          ) : history.data.length === 0 ? (
            <EmptyState>{t('property.noHistory')}</EmptyState>
          ) : (
            <div className="overflow-x-auto">
              <table className="w-full text-sm">
                <thead className="text-left text-ink-muted">
                  <tr>
                    <th className="px-3 py-2 font-medium">{t('property.at')}</th>
                    <th className="px-3 py-2 font-medium">{t('property.statuses')}</th>
                    <th className="px-3 py-2 font-medium">{t('property.from')}</th>
                    <th className="px-3 py-2 font-medium">{t('property.to')}</th>
                    <th className="px-3 py-2 font-medium">{t('property.reason')}</th>
                    <th className="px-3 py-2 font-medium">{t('property.changedBy')}</th>
                  </tr>
                </thead>
                <tbody>
                  {history.data.map((h) => (
                    <tr key={h.id} className="border-t border-line align-top">
                      <td className="whitespace-nowrap px-3 py-2 tabular-nums">{formatDateTime(h.effectiveAt)}</td>
                      <td className="px-3 py-2">{dimName(h.dimension)}</td>
                      <td className="px-3 py-2"><StatusBadge dimension={h.dimension} code={h.fromStatus} /></td>
                      <td className="px-3 py-2"><StatusBadge dimension={h.dimension} code={h.toStatus} /></td>
                      <td className="px-3 py-2">{h.reason ?? '—'}</td>
                      <td className="px-3 py-2 text-ink-muted">
                        {h.sourceModule} · {h.triggerKind} · {h.changedByType}
                        {h.changedBy !== null && ` #${h.changedBy}`}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </Card>
      </div>
      {editing && <PropertyForm property={p} onClose={() => setEditing(false)} />}
    </>
  );
}
