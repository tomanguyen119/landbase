import { Lock, Pencil, Rocket, Unlock } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { Button, Card, Dialog, EmptyState, ErrorState, Field, KeyFigures, Loading, PageHeader, Timeline } from '../../../design-system';
import { PropertyStatusStrip } from '../../../domain-ui/PropertyStatusStrip';
import { StatusBadge } from '../../../domain-ui/StatusBadge';
import { useStatusCatalog } from '../../../domain-ui/propertyStatus';
import { useUserNames } from '../../../domain-ui/UserPicker';
import { formatArea, formatDateTime, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { manualTargets, useActivePrice, useLockMutation, useProperty, useReleaseProperties, useStatusChange, useStatusHistory, type Property, usePropertyTypeName } from '../api';
import { PropertyForm } from './PropertyForm';
import { CustomFieldsSection } from '../../../domain-ui/CustomFieldsSection';
import { AiContextActions } from '../../../domain-ui/AiContextActions';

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

/** Manual change of a status M06 lets users set (e.g. construction progress, 10 §5): preview first, then apply with a reason (step-up). */
function ManualStatusAction({ p }: { p: Property }) {
  const { t } = useTranslation();
  const catalog = useStatusCatalog();
  const { preview, apply } = useStatusChange(p.id);
  const [open, setOpen] = useState(false);
  const [target, setTarget] = useState('');
  const [reason, setReason] = useState('');
  const targets = catalog.data ? manualTargets(catalog.data.transitions, p.statuses) : [];
  if (targets.length === 0) return null;
  const [dimension, toStatus] = target ? target.split('|') as [string, string] : ['', ''];
  const label = (d: string, c: string) => catalog.data?.dimensions.find((x) => x.code === d)?.statuses.find((x) => x.code === c)?.labelVi ?? c;
  return (
    <>
      <Button onClick={() => { setTarget(''); setReason(''); preview.reset(); apply.reset(); setOpen(true); }}>{t('property.manualStatus')}</Button>
      <Dialog open={open} title={t('property.manualStatus')} onClose={() => setOpen(false)}>
        <form className="flex flex-col gap-3" onSubmit={(e) => {
          e.preventDefault();
          apply.mutate({ dimension, toStatus, reason: reason.trim(), rowVersion: p.rowVersion }, { onSuccess: () => setOpen(false) });
        }}>
          <label className="flex flex-col gap-1 text-sm font-medium">{t('property.newStatus')}
            <select className="rounded border border-line bg-surface px-2 py-1.5" value={target} required
              onChange={(e) => { setTarget(e.target.value); preview.reset(); }}>
              <option value="" />
              {targets.map((x) => <option key={`${x.dimension}|${x.to}`} value={`${x.dimension}|${x.to}`}>
                {catalog.data?.dimensions.find((d) => d.code === x.dimension)?.name ?? x.dimension}: {label(x.dimension, x.to)}</option>)}
            </select>
          </label>
          <Field label={t('property.reason')} required maxLength={1000} value={reason} onChange={(e) => { setReason(e.target.value); preview.reset(); }} />
          {preview.data && (
            <div className={`rounded p-2 text-sm ${preview.data.allowed ? 'bg-success-soft' : 'bg-danger-soft text-danger-fg'}`}>
              {preview.data.allowed ? t('property.previewOk') : preview.data.message ?? preview.data.errorCode}
              {preview.data.warnings.map((w) => <div key={w.constraintCode} className="text-warning-fg">{w.message}</div>)}
            </div>
          )}
          {(preview.isError || apply.isError) && <ErrorState error={preview.error ?? apply.error} />}
          <div className="flex justify-end gap-2">
            <Button type="button" onClick={() => setOpen(false)}>{t('app.cancel')}</Button>
            <Button type="button" loading={preview.isPending} disabled={!target || !reason.trim()}
              onClick={() => preview.mutate({ dimension, toStatus, reason: reason.trim() })}>{t('property.preview')}</Button>
            <Button type="submit" variant="primary" loading={apply.isPending} disabled={!preview.data?.allowed}>{t('app.confirm')}</Button>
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
            <Link className="text-link hover:underline" to={`/app/price-list-versions/${q.data.priceListVersionId}`}>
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
  const typeName = usePropertyTypeName();
  const { t } = useTranslation();
  const id = Number(useParams().id);
  const q = useProperty(id);
  const history = useStatusHistory(id);
  const canLock = useCan('prop.property.lock');
  const canStatus = useCan('prop.status.change');
  const canManage = useCan('prop.property.manage');
  const canRelease = useCan('prop.property.release');
  const canSeePrice = useCan('prop.pricelist.view');
  const [editing, setEditing] = useState(false);
  const { data: catalog } = useStatusCatalog();
  const dimName = (d: string) => catalog?.dimensions.find((x) => x.code === d)?.name ?? d;
  const price = useActivePrice(id, canSeePrice);
  const names = useUserNames((history.data ?? []).map((h) => (h.changedByType === 'USER' ? h.changedBy : null)));
  const actor = (h: { changedBy: number | null; changedByType: string }) =>
    h.changedByType === 'USER' && h.changedBy !== null ? names.data?.[h.changedBy] ?? `#${h.changedBy}` : t('property.systemActor');

  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const p = q.data;

  return (
    <>
      <PageHeader
        title={p.propertyCode}
        back={{ to: `/app/inventory/${p.projectId}`, label: t('property.inventory') }}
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
            {canStatus && <ManualStatusAction p={p} />}
          </div>
        }
      >
        <span className="flex flex-wrap items-center gap-2 text-sm">
          <StatusBadge dimension="SALES" code={p.statuses.sales} />
          {typeName(p.propertyTypeCode)} · {t('property.statusVersion')} {p.statusVersion}
        </span>
      </PageHeader>
      <KeyFigures items={[
        ...(canSeePrice && price.data ? [{ label: t('price.totalPrice'), value: formatVnd(price.data.totalPrice), emphasis: true,
          hint: `${price.data.priceListCode} · v${price.data.versionNo}` }] : []),
        { label: t('property.netArea'), value: formatArea(p.netAreaM2) },
        { label: t('property.grossArea'), value: formatArea(p.grossAreaM2) },
        { label: t('property.floor'), value: p.floorNo ?? '—' },
        { label: t('property.bedrooms'), value: p.bedrooms ?? '—' },
        ...(p.direction ? [{ label: t('property.direction'), value: t(`property.directions.${p.direction}`, { defaultValue: p.direction }) }] : []),
      ]} />
      <AiContextActions entity={{ type: 'prop.Property', id: p.id, label: p.propertyCode }} />
      <div className="grid gap-4 lg:grid-cols-3">
        <Card title={t('property.detail')}>
          <dl className="grid grid-cols-[minmax(7rem,auto)_1fr] gap-x-6 gap-y-2.5 text-sm">
            <dt className="text-ink-muted">{t('property.type')}</dt>
            <dd>{typeName(p.propertyTypeCode)}</dd>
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
            <dd>{p.direction ? t(`property.directions.${p.direction}`, { defaultValue: p.direction }) : '—'}</dd>
            <dt className="text-ink-muted">{t('property.viewDescription')}</dt>
            <dd>{p.viewDescription ?? '—'}</dd>
            {/* open defects only when there are any: a zero row is noise on every healthy unit */}
            {p.openDefectCount > 0 && (
              <>
                <dt className="text-ink-muted">{t('property.openDefects')}</dt>
                <dd className="font-medium text-danger-fg">{p.openDefectCount}</dd>
              </>
            )}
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
        <CustomFieldsSection entityType="PROPERTY" entityId={p.id} className="lg:col-span-3" />
        <Card title={t('property.history')} className="lg:col-span-3">
          {history.isPending ? (
            <Loading />
          ) : history.isError ? (
            <ErrorState error={history.error} />
          ) : history.data.length === 0 ? (
            <EmptyState>{t('property.noHistory')}</EmptyState>
          ) : (
            <Timeline items={history.data.map((h) => ({
              key: String(h.id),
              title: (
                <span className="flex flex-wrap items-center gap-1.5">
                  <span className="text-ink-muted">{dimName(h.dimension)}:</span>
                  <StatusBadge dimension={h.dimension} code={h.fromStatus} />
                  <span aria-hidden className="text-ink-subtle">→</span>
                  <span className="sr-only">{t('property.to')}</span>
                  <StatusBadge dimension={h.dimension} code={h.toStatus} />
                </span>
              ),
              meta: `${actor(h)} · ${formatDateTime(h.effectiveAt)}`,
              note: h.reason ?? undefined,
            }))} />
          )}
        </Card>
      </div>
      {editing && <PropertyForm property={p} onClose={() => setEditing(false)} />}
    </>
  );
}
