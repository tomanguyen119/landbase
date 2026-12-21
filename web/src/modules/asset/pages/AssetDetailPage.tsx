import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useParams } from 'react-router';
import { Button, Card, DataTable, DatePicker, ErrorState, Input, Loading, PageHeader, Select, useConfirm, useToast } from '../../../design-system';
import { codeLabel, formatDate, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { UserPicker } from '../../../platform/pickers';
import { assetActions, parseVnd, useAsset, useAssetDepreciation, useDisposal, useProjectOptions, useSetupDepreciation, useTransfer, type Movement } from '../api';
import { AstStatus } from './shared';
import { ApprovalTrail } from '../../../domain-ui/ApprovalTrail';
import { AiContextActions } from '../../../domain-ui/AiContextActions';
import { useUserLabel } from '../../../domain-ui/UserPicker';

/** One asset: data, movement log, transfer (location / custodian / project), disposal request through workflow. */
export function AssetDetailPage() {
  const { t } = useTranslation();
  const { prompt } = useConfirm();
  const toast = useToast();
  const id = Number(useParams().id);
  const q = useAsset(id);
  const canManage = useCan('ast.asset.manage');
  const projects = useProjectOptions();
  const transfer = useTransfer();
  const disposal = useDisposal();
  const [tf, setTf] = useState({ location: '', projectId: '', custodianUserId: '', note: '' });
  const [d, setD] = useState({ reason: '', value: '' });
  const dep = useAssetDepreciation(id);
  const setup = useSetupDepreciation();
  const canDep = useCan('ast.depreciation.prepare');
  const [ds, setDs] = useState({ life: '', start: '', residual: '' });
  const who = useUserLabel([q.data?.custodianUserId, ...(q.data?.movements ?? []).map((m) => m.toCustodianUserId)]);
  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const a = q.data;
  const actions = assetActions(a.status, canManage);
  const prj = (pid: number | null) => (pid ? projects.data?.items.find((p) => p.id === pid)?.projectCode ?? `#${pid}` : '–');
  return (
    <>
      <PageHeader title={`${a.assetCode} · ${a.assetName}`} actions={actions.includes('withdraw') && (
        <Button loading={disposal.isPending} onClick={async () => {
          const reason = await prompt({ title: t('ast.withdraw'), label: t('ast.reasonAsk'), confirmLabel: t('ast.withdraw'), cancelLabel: t('app.back') }) ?? '';
          if (reason.trim()) disposal.mutate({ id: a.id, action: 'withdraw-disposal', rowVersion: a.rowVersion, reason });
        }}>{t('ast.withdraw')}</Button>
      )}>
        <span className="flex flex-wrap items-center gap-2"><AstStatus status={a.status} t={t} /><span title={a.category}>{codeLabel(t, 'ast.categories', a.category)}</span> · {t('ast.acquisitionCost')}
          <span className="num font-medium text-ink">{formatVnd(a.acquisitionCost)}</span> · <span className="num">{formatDate(a.acquisitionDate)}</span></span>
      </PageHeader>
      <AiContextActions entity={{ type: 'ast.Asset', id, label: `${a.assetCode} – ${a.assetName}` }} />
      {[transfer, disposal].map((m, n) => m.isError && <div key={n} className="mb-3"><ErrorState error={m.error} /></div>)}
      <div className="flex flex-col gap-4 xl:gap-6">
        <Card>
          <dl className="grid gap-3 text-sm sm:grid-cols-2 lg:grid-cols-4">
            <Item label={t('ast.location')}>{a.location ?? '–'}</Item>
            <Item label={t('ast.project')}>{prj(a.projectId)}</Item>
            <Item label={t('ast.custodian')}>{who(a.custodianUserId)}</Item>
            <Item label={t('ast.serialNo')}><span className="font-mono">{a.serialNo ?? '–'}</span></Item>
            {a.disposalReason && <Item label={t('ast.disposalReason')} wide>
              {a.disposalReason}{a.disposalValue != null && <> · {t('ast.disposalValue')} <span className="num">{formatVnd(a.disposalValue)}</span></>}</Item>}
          </dl>
          {a.status === 'PENDING_DISPOSAL' && <p className="mt-3 rounded-md bg-info-soft px-3 py-2 text-caption text-info-fg">{t('ast.pendingHint')}</p>}
        </Card>
        {actions.includes('transfer') && (
          <Card title={t('ast.transfer')} footer={<p className="mr-auto text-caption text-ink-muted">{t('ast.transferNote')}</p>}>
            <form className="grid items-end gap-3 sm:grid-cols-2 lg:grid-cols-5" onSubmit={(e) => {
              e.preventDefault();
              transfer.mutate({ id: a.id, rowVersion: a.rowVersion, location: tf.location || undefined, projectId: tf.projectId ? Number(tf.projectId) : undefined,
                custodianUserId: tf.custodianUserId ? Number(tf.custodianUserId) : undefined, note: tf.note || undefined },
                { onSuccess: () => { setTf({ location: '', projectId: '', custodianUserId: '', note: '' }); toast.show({ title: t('ast.transferred'), tone: 'success' }); } });
            }}>
              <Input label={t('ast.location')} value={tf.location} onChange={(e) => setTf({ ...tf, location: e.target.value })} />
              <Select label={t('ast.project')} value={tf.projectId} onChange={(e) => setTf({ ...tf, projectId: e.target.value })} placeholder={t('ast.noProject')}
                options={(projects.data?.items ?? []).map((p) => ({ value: String(p.id), label: `${p.projectCode} – ${p.projectName}` }))} />
              <UserPicker label={t('pickers.label.custodian')} placeholder={t('pickers.label.custodian')} value={tf.custodianUserId ? Number(tf.custodianUserId) : null}
                onChange={(v) => setTf({ ...tf, custodianUserId: v === null ? '' : String(v) })} />
              <Input label={t('ast.note')} value={tf.note} onChange={(e) => setTf({ ...tf, note: e.target.value })} />
              <div><Button variant="primary" type="submit" loading={transfer.isPending}>{t('ast.doTransfer')}</Button></div>
            </form>
          </Card>
        )}
        {actions.includes('dispose') && (
          <Card title={t('ast.dispose')}>
            <form className="grid items-end gap-3 sm:grid-cols-3" onSubmit={(e) => {
              e.preventDefault();
              disposal.mutate({ id: a.id, action: 'dispose', rowVersion: a.rowVersion, reason: d.reason, disposalValue: parseVnd(d.value) },
                { onSuccess: () => toast.show({ title: t('ast.disposalRequested'), tone: 'success' }) });
            }}>
              <Input label={t('ast.disposalReason')} value={d.reason} minLength={5} required onChange={(e) => setD({ ...d, reason: e.target.value })} />
              <Input label={t('ast.disposalValue')} numeric suffix="₫" inputMode="numeric" value={d.value} onChange={(e) => setD({ ...d, value: e.target.value })} />
              <div><Button type="submit" variant="danger" loading={disposal.isPending}>{t('ast.requestDisposal')}</Button></div>
            </form>
          </Card>
        )}
        <Card title={t('ast.depreciation')}>
          {setup.isError && <div className="mb-3"><ErrorState error={setup.error} /></div>}
          {dep.data && (
            <dl className="grid gap-3 text-sm sm:grid-cols-2 lg:grid-cols-4">
              <Item label={t('ast.usefulLife')}>{dep.data.usefulLifeMonths ? t('ast.months', { n: dep.data.usefulLifeMonths }) : t('ast.notSet')}</Item>
              <Item label={t('ast.monthly')} num>{formatVnd(dep.data.monthlyAmount)}</Item>
              <Item label={t('ast.accumulated')} num>{formatVnd(dep.data.accumulated)}</Item>
              <Item label={t('ast.netBookValue')} num>{formatVnd(dep.data.netBookValue)}</Item>
            </dl>
          )}
          {canDep && dep.data && !dep.data.setupLocked && a.status !== 'DISPOSED' && (
            <form className="mt-4 grid items-end gap-3 border-t border-line pt-4 sm:grid-cols-2 lg:grid-cols-4" onSubmit={(e) => {
              e.preventDefault();
              setup.mutate({ id: a.id, rowVersion: a.rowVersion, usefulLifeMonths: Number(ds.life), depreciationStartDate: ds.start, residualValue: parseVnd(ds.residual) || 0 },
                { onSuccess: () => toast.show({ title: t('ast.depSaved'), tone: 'success' }) });
            }}>
              <Input label={t('ast.usefulLife')} numeric inputMode="numeric" value={ds.life} onChange={(e) => setDs({ ...ds, life: e.target.value })} />
              <DatePicker label={t('ast.depStart')} value={ds.start} onChange={(v) => setDs({ ...ds, start: v })} />
              <Input label={t('ast.residual')} numeric suffix="₫" inputMode="numeric" value={ds.residual} onChange={(e) => setDs({ ...ds, residual: e.target.value })} />
              <div><Button type="submit" loading={setup.isPending} disabled={!ds.life || !ds.start}>{t('ast.saveDep')}</Button></div>
            </form>
          )}
          {dep.data?.setupLocked && <p className="mt-3 text-caption text-ink-muted">{t('ast.depLocked')}</p>}
        </Card>
        <Card title={t('ast.movements')} padding="none">
          <DataTable<Movement> caption={t('ast.movements')} rows={a.movements} rowKey={(m) => m.id} columns={[
            { key: 'on', header: t('ast.movedOn'), cell: (m) => <span className="num">{formatDate(m.movedOn)}</span> },
            { key: 'type', header: t('ast.movementType'), cell: (m) => t(`ast.move.${m.movementType}`, { defaultValue: m.movementType }) },
            { key: 'location', header: t('ast.location'), cell: (m) => (m.fromLocation !== m.toLocation ? `${m.fromLocation ?? '–'} → ${m.toLocation ?? '–'}` : m.toLocation ?? '–') },
            { key: 'project', header: t('ast.project'), cell: (m) => (m.fromProjectId !== m.toProjectId ? `${prj(m.fromProjectId)} → ${prj(m.toProjectId)}` : prj(m.toProjectId)) },
            { key: 'custodian', header: t('ast.custodian'), cell: (m) => who(m.toCustodianUserId) },
            { key: 'note', header: t('ast.note'), value: (m) => m.note },
          ]} />
        </Card>
        <ApprovalTrail documentType="ASSET_DISPOSAL" documentId={id} />
      </div>
    </>
  );
}

function Item({ label, children, wide, num }: { label: string; children: React.ReactNode; wide?: boolean; num?: boolean }) {
  return (
    <div className={wide ? 'sm:col-span-2' : undefined}>
      <dt className="text-caption text-ink-muted">{label}</dt>
      <dd className={num ? 'num font-medium text-ink' : 'text-ink'}>{children}</dd>
    </div>
  );
}
