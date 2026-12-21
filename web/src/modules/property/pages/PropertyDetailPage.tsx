import { AlertCircle, Grid3x3, Lock, PauseCircle, Pencil, PlayCircle, Rocket, Unlock } from 'lucide-react';
import { useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import {
  Badge, Button, Card, DataTable, Dialog, EmptyState, ErrorState, Loading, PageHeader, Select, Skeleton, Tabs, Textarea, useToast, type DataColumn,
} from '../../../design-system';
import { AiContextActions } from '../../../domain-ui/AiContextActions';
import { CustomFieldsSection } from '../../../domain-ui/CustomFieldsSection';
import { useStatusCatalog } from '../../../domain-ui/propertyStatus';
import { PropertyStatusStrip } from '../../../domain-ui/PropertyStatusStrip';
import { StatusBadge } from '../../../domain-ui/StatusBadge';
import { formatArea, formatDateTime, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import {
  manualTargets, SUSPENDABLE, useActivePrice, useLockMutation, useProperty, useReleaseProperties, useStatusChange, useStatusHistory, useSuspendMutation,
  type Property, type StatusHistory,
} from '../api';
import { PropertyForm } from './PropertyForm';

function DialogActions({ onClose, children }: { onClose: () => void; children: ReactNode }) {
  const { t } = useTranslation();
  return (
    <div className="flex flex-wrap justify-end gap-2 border-t border-line pt-3">
      <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
      {children}
    </div>
  );
}

function LockAction({ p }: { p: Property }) {
  const { t } = useTranslation();
  const toast = useToast();
  const [open, setOpen] = useState(false);
  const [reason, setReason] = useState('');
  const m = useLockMutation(p.id);
  const lock = p.statuses.sales !== 'LOCKED';
  // Only the transitions M06 owns are offered: AVAILABLE → LOCKED and back (10 §5.1). The server re-checks everything.
  if (!(p.statuses.sales === 'AVAILABLE' || p.statuses.sales === 'LOCKED')) return null;

  return (
    <>
      <Button icon={lock ? <Lock className="h-4 w-4" aria-hidden /> : <Unlock className="h-4 w-4" aria-hidden />}
        onClick={() => { setReason(''); m.reset(); setOpen(true); }}>
        {lock ? t('property.lock') : t('property.unlock')}
      </Button>
      <Dialog open={open} title={lock ? t('property.lock') : t('property.unlock')} onClose={() => setOpen(false)}>
        <form
          className="flex flex-col gap-3"
          onSubmit={(e) => {
            e.preventDefault();
            if (!reason.trim()) return;
            m.mutate({ lock, reason: reason.trim(), rowVersion: p.rowVersion }, {
              onSuccess: () => { toast.show({ title: lock ? t('property.lockDone') : t('property.unlockDone'), tone: 'success' }); setOpen(false); },
            });
          }}
        >
          <Textarea label={t('property.reason')} required rows={2} maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} />
          {m.isError && <ErrorState error={m.error} />}
          <DialogActions onClose={() => setOpen(false)}>
            <Button type="submit" variant="primary" loading={m.isPending} disabled={!reason.trim()}>{t('app.confirm')}</Button>
          </DialogActions>
        </form>
      </Dialog>
    </>
  );
}

/** Suspend / resume (ADR-114): legal or technical withdrawal of an unsold unit; resuming never opens it for sale directly. */
function SuspendAction({ p }: { p: Property }) {
  const { t } = useTranslation();
  const toast = useToast();
  const [open, setOpen] = useState(false);
  const [reason, setReason] = useState('');
  const m = useSuspendMutation(p.id);
  const suspend = p.statuses.sales !== 'SUSPENDED';
  if (suspend && !(SUSPENDABLE as readonly string[]).includes(p.statuses.sales)) return null;
  const title = suspend ? t('property.suspend') : t('property.resume');

  return (
    <>
      <Button icon={suspend ? <PauseCircle className="h-4 w-4" aria-hidden /> : <PlayCircle className="h-4 w-4" aria-hidden />}
        onClick={() => { setReason(''); m.reset(); setOpen(true); }}>
        {title}
      </Button>
      <Dialog open={open} title={title} onClose={() => setOpen(false)}>
        <form
          className="flex flex-col gap-3"
          onSubmit={(e) => {
            e.preventDefault();
            if (!reason.trim()) return;
            m.mutate({ suspend, reason: reason.trim(), rowVersion: p.rowVersion }, {
              onSuccess: () => { toast.show({ title: suspend ? t('property.suspendDone') : t('property.resumeDone'), tone: 'success' }); setOpen(false); },
            });
          }}
        >
          <p className="text-caption text-ink-muted">{suspend ? t('property.suspendHint') : t('property.resumeHint')}</p>
          <Textarea label={t('property.reason')} required rows={2} maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} />
          {m.isError && <ErrorState error={m.error} />}
          <DialogActions onClose={() => setOpen(false)}>
            <Button type="submit" variant="primary" loading={m.isPending} disabled={!reason.trim()}>{t('app.confirm')}</Button>
          </DialogActions>
        </form>
      </Dialog>
    </>
  );
}

/** Manual change of a status M06 lets users set (e.g. construction progress, 10 §5): preview first, then apply with a reason (step-up). */
function ManualStatusAction({ p }: { p: Property }) {
  const { t } = useTranslation();
  const toast = useToast();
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
          apply.mutate({ dimension, toStatus, reason: reason.trim(), rowVersion: p.rowVersion }, {
            onSuccess: () => { toast.show({ title: t('property.statusChanged'), tone: 'success' }); setOpen(false); },
          });
        }}>
          <Select label={t('property.newStatus')} value={target} required placeholder=""
            onChange={(e) => { setTarget(e.target.value); preview.reset(); }}
            options={targets.map((x) => ({
              value: `${x.dimension}|${x.to}`,
              label: `${catalog.data?.dimensions.find((d) => d.code === x.dimension)?.name ?? x.dimension}: ${label(x.dimension, x.to)}`,
            }))} />
          <Textarea label={t('property.reason')} required rows={2} maxLength={1000} value={reason} onChange={(e) => { setReason(e.target.value); preview.reset(); }} />
          {preview.data && (
            <div role="status" className={preview.data.allowed
              ? 'rounded-md border border-success/20 bg-success-soft p-2 text-sm text-success-fg'
              : 'rounded-md border border-danger/20 bg-danger-soft p-2 text-sm text-danger-fg'}>
              {preview.data.allowed ? t('property.previewOk') : preview.data.message ?? preview.data.errorCode}
              {preview.data.warnings.map((w) => <div key={w.constraintCode} className="mt-1 text-warning-fg">{w.message}</div>)}
            </div>
          )}
          {(preview.isError || apply.isError) && <ErrorState error={preview.error ?? apply.error} />}
          <DialogActions onClose={() => setOpen(false)}>
            <Button type="button" loading={preview.isPending} disabled={!target || !reason.trim()}
              onClick={() => preview.mutate({ dimension, toStatus, reason: reason.trim() })}>{t('property.preview')}</Button>
            <Button type="submit" variant="primary" loading={apply.isPending} disabled={!preview.data?.allowed}>{t('app.confirm')}</Button>
          </DialogActions>
        </form>
      </Dialog>
    </>
  );
}

/** READY_FOR_SALE → AVAILABLE for one unit (03 §3.9); the server re-checks the sales gate and the active price. */
function ReleaseAction({ p }: { p: Property }) {
  const { t } = useTranslation();
  const toast = useToast();
  const [open, setOpen] = useState(false);
  const [reason, setReason] = useState('');
  const m = useReleaseProperties();
  if (p.statuses.sales !== 'READY_FOR_SALE') return null;
  return (
    <>
      <Button variant="primary" icon={<Rocket className="h-4 w-4" aria-hidden />} onClick={() => { setReason(''); m.reset(); setOpen(true); }}>
        {t('price.release')}
      </Button>
      <Dialog open={open} title={t('price.release')} onClose={() => setOpen(false)}>
        <form
          className="flex flex-col gap-3"
          onSubmit={(e) => {
            e.preventDefault();
            if (!reason.trim()) return;
            m.mutate({ propertyIds: [p.id], reason: reason.trim() }, {
              onSuccess: () => { toast.show({ title: t('price.released', { count: 1 }), tone: 'success' }); setOpen(false); },
            });
          }}
        >
          <Textarea label={t('property.reason')} required rows={2} maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} />
          {m.isError && <ErrorState error={m.error} />}
          <DialogActions onClose={() => setOpen(false)}>
            <Button type="submit" variant="primary" loading={m.isPending} disabled={!reason.trim()}>{t('app.confirm')}</Button>
          </DialogActions>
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
        <Skeleton lines={5} />
      ) : q.isError ? (
        <ErrorState error={q.error} />
      ) : q.data === null ? (
        <EmptyState size="sm">{t('price.noActivePrice')}</EmptyState>
      ) : (
        <div className="flex flex-col gap-3">
          <div>
            <div className="text-caption text-ink-muted">{t('price.totalPrice')}</div>
            <div className="num text-title-sm text-ink">{formatVnd(q.data.totalPrice)}</div>
          </div>
          <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-1.5 text-sm">
            <dt className="text-ink-muted">{t('price.list')}</dt>
            <dd className="text-right">
              <Link className="text-primary hover:underline" to={`/app/price-list-versions/${q.data.priceListVersionId}`}>
                {q.data.priceListCode} · v{q.data.versionNo}
              </Link>
            </dd>
            <dt className="text-ink-muted">{t('price.unitPriceExVat')}</dt>
            <dd className="num text-right">{formatVnd(q.data.unitPriceExVat)}</dd>
            <dt className="text-ink-muted">{t('price.priceExVat')}</dt>
            <dd className="num text-right">{formatVnd(q.data.priceExVat)}</dd>
            <dt className="text-ink-muted">{t('price.vat')}</dt>
            <dd className="num text-right">{formatVnd(q.data.vatAmount)}</dd>
            <dt className="text-ink-muted">{t('price.maintenance')}</dt>
            <dd className="num text-right">{formatVnd(q.data.maintenanceFee)}</dd>
          </dl>
        </div>
      )}
    </Card>
  );
}

function HistoryTable({ id }: { id: number }) {
  const { t } = useTranslation();
  const history = useStatusHistory(id);
  const { data: catalog } = useStatusCatalog();
  const dimName = (d: string) => catalog?.dimensions.find((x) => x.code === d)?.name ?? d;
  const columns: DataColumn<StatusHistory>[] = [
    { key: 'at', header: t('property.at'), value: (h) => h.effectiveAt, sortable: true, cell: (h) => <span className="num whitespace-nowrap">{formatDateTime(h.effectiveAt)}</span> },
    { key: 'dim', header: t('property.statuses'), value: (h) => dimName(h.dimension), sortable: true },
    { key: 'from', header: t('property.from'), cell: (h) => <StatusBadge dimension={h.dimension} code={h.fromStatus} /> },
    { key: 'to', header: t('property.to'), cell: (h) => <StatusBadge dimension={h.dimension} code={h.toStatus} /> },
    { key: 'reason', header: t('property.reason'), cell: (h) => h.reason ?? '—' },
    {
      key: 'by', header: t('property.changedBy'),
      cell: (h) => <span className="text-caption text-ink-muted">{h.sourceModule} · {h.triggerKind} · {h.changedByType}{h.changedBy !== null && ` #${h.changedBy}`}</span>,
    },
  ];
  return (
    <Card title={t('property.history')} padding="none">
      <DataTable caption={t('property.history')} columns={columns} rows={history.data ?? []} rowKey={(h) => h.id}
        loading={history.isPending} error={history.isError ? history.error : undefined} empty={t('property.noHistory')} />
    </Card>
  );
}

function Fact({ label, value }: { label: string; value: ReactNode }) {
  return (
    <div className="min-w-0 rounded-lg border border-line bg-surface px-4 py-3 shadow-card">
      <dt className="truncate text-caption text-ink-muted">{label}</dt>
      <dd className="num mt-0.5 truncate text-headline text-ink">{value}</dd>
    </div>
  );
}

export function PropertyDetailPage() {
  const { t } = useTranslation();
  const id = Number(useParams().id);
  const q = useProperty(id);
  const canLock = useCan('prop.property.lock');
  const canSuspend = useCan('prop.property.suspend');
  const canStatus = useCan('prop.status.change');
  const canManage = useCan('prop.property.manage');
  const canRelease = useCan('prop.property.release');
  const canSeePrice = useCan('prop.pricelist.view');
  const [editing, setEditing] = useState(false);
  const [tab, setTab] = useState<'overview' | 'history'>('overview');

  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const p = q.data;

  return (
    <>
      <PageHeader
        eyebrow={t('property.list')}
        title={<span className="num">{p.propertyCode}</span>}
        actions={
          <>
            {canManage && <Button icon={<Pencil className="h-4 w-4" aria-hidden />} onClick={() => setEditing(true)}>{t('property.edit')}</Button>}
            {canRelease && <ReleaseAction p={p} />}
            {canLock && <LockAction p={p} />}
            {canSuspend && <SuspendAction p={p} />}
            {canStatus && <ManualStatusAction p={p} />}
          </>
        }
      >
        <span className="flex flex-wrap items-center gap-2">
          <StatusBadge dimension="SALES" code={p.statuses.sales} />
          <Link className="inline-flex items-center gap-1 text-primary hover:underline" to={`/app/inventory/${p.projectId}`}>
            <Grid3x3 className="h-3.5 w-3.5" aria-hidden />
            {t('property.inventory')}
          </Link>
          <span aria-hidden>·</span>
          <span>{p.propertyTypeCode}</span>
          <span aria-hidden>·</span>
          <span>{t('property.statusVersion')} <span className="num">{p.statusVersion}</span></span>
        </span>
      </PageHeader>
      <AiContextActions entity={{ type: 'prop.Property', id: p.id, label: p.propertyCode }} />

      <dl className="mb-6 grid grid-cols-2 gap-3 md:grid-cols-4">
        <Fact label={t('property.netArea')} value={formatArea(p.netAreaM2)} />
        <Fact label={t('property.grossArea')} value={formatArea(p.grossAreaM2)} />
        <Fact label={t('property.floor')} value={p.floorNo ?? '—'} />
        <Fact label={t('property.bedrooms')} value={p.bedrooms ?? '—'} />
      </dl>

      <Tabs label={t('property.tabsLabel')} value={tab} onChange={setTab}
        items={[{ id: 'overview', label: t('property.tabs.overview') }, { id: 'history', label: t('property.history') }]}>
        {tab === 'overview' ? (
          <div className="grid gap-4 lg:grid-cols-3">
            <Card title={t('property.detail')}>
              <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-2 text-sm">
                <dt className="text-ink-muted">{t('property.type')}</dt>
                <dd>{p.propertyTypeCode}</dd>
                <dt className="text-ink-muted">{t('property.floor')}</dt>
                <dd className="num">{p.floorNo ?? '—'}</dd>
                <dt className="text-ink-muted">{t('property.netArea')}</dt>
                <dd className="num">{formatArea(p.netAreaM2)}</dd>
                <dt className="text-ink-muted">{t('property.grossArea')}</dt>
                <dd className="num">{formatArea(p.grossAreaM2)}</dd>
                {p.landAreaM2 !== null && (
                  <>
                    <dt className="text-ink-muted">{t('property.landArea')}</dt>
                    <dd className="num">{formatArea(p.landAreaM2)}</dd>
                  </>
                )}
                <dt className="text-ink-muted">{t('property.bedrooms')}</dt>
                <dd className="num">{p.bedrooms ?? '—'}</dd>
                <dt className="text-ink-muted">{t('property.direction')}</dt>
                <dd>{p.direction ?? '—'}</dd>
                <dt className="text-ink-muted">{t('property.viewDescription')}</dt>
                <dd>{p.viewDescription ?? '—'}</dd>
                <dt className="text-ink-muted">{t('property.openDefects')}</dt>
                <dd>
                  {p.openDefectCount > 0
                    ? <Badge size="sm" tone="warning" icon={<AlertCircle />}>{p.openDefectCount}</Badge>
                    : <span className="num">{p.openDefectCount}</span>}
                </dd>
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
          </div>
        ) : (
          <HistoryTable id={p.id} />
        )}
      </Tabs>
      {editing && <PropertyForm property={p} onClose={() => setEditing(false)} />}
    </>
  );
}
