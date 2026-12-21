import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useParams } from 'react-router';
import { Button, Card, ErrorState, Loading, PageHeader } from '../../../design-system';
import { formatDate, formatVnd, codeLabel } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { UserPicker } from '../../../platform/pickers';
import { assetActions, parseVnd, useAsset, useAssetDepreciation, useDisposal, useProjectOptions, useSetupDepreciation, useTransfer } from '../api';
import { AstStatus, inputCls } from './shared';
import { ApprovalTrail } from '../../../domain-ui/ApprovalTrail';
import { AiContextActions } from '../../../domain-ui/AiContextActions';
import { DateInput } from '../../../design-system/DateInput';
import { useUserLabel } from '../../../domain-ui/UserPicker';

/** One asset: data, movement log, transfer (location / custodian / project), disposal request through workflow. */
export function AssetDetailPage() {
  const { t } = useTranslation();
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
        <Button loading={disposal.isPending} onClick={() => {
          const reason = window.prompt(t('ast.reasonAsk')) ?? '';
          if (reason.trim()) disposal.mutate({ id: a.id, action: 'withdraw-disposal', rowVersion: a.rowVersion, reason });
        }}>{t('ast.withdraw')}</Button>
      )}>
        <span className="flex items-center gap-2 text-sm"><AstStatus status={a.status} t={t} />{codeLabel(t, 'ast.categories', a.category)} · {t('ast.acquisitionCost')} {formatVnd(a.acquisitionCost)} ·
          {formatDate(a.acquisitionDate)}</span>
      </PageHeader>
      <AiContextActions entity={{ type: 'ast.Asset', id, label: `${a.assetCode} – ${a.assetName}` }} />
      {[transfer, disposal].map((m, n) => m.isError && <div key={n} className="mb-3"><ErrorState error={m.error} /></div>)}
      <Card>
        <dl className="grid gap-2 text-sm sm:grid-cols-3">
          <div><dt className="text-ink-muted">{t('ast.location')}</dt><dd>{a.location ?? '–'}</dd></div>
          <div><dt className="text-ink-muted">{t('ast.project')}</dt><dd>{prj(a.projectId)}</dd></div>
          <div><dt className="text-ink-muted">{t('ast.custodian')}</dt><dd>{who(a.custodianUserId)}</dd></div>
          <div><dt className="text-ink-muted">{t('ast.serialNo')}</dt><dd>{a.serialNo ?? '–'}</dd></div>
          {a.disposalReason && <div className="sm:col-span-2"><dt className="text-ink-muted">{t('ast.disposalReason')}</dt>
            <dd>{a.disposalReason}{a.disposalValue != null && ` · ${t('ast.disposalValue')} ${formatVnd(a.disposalValue)}`}</dd></div>}
        </dl>
        {a.status === 'PENDING_DISPOSAL' && <p className="mt-2 text-sm text-ink-muted">{t('ast.pendingHint')}</p>}
      </Card>
      {actions.includes('transfer') && (
        <Card title={t('ast.transfer')} className="mt-4">
          <form className="grid gap-2 sm:grid-cols-5" onSubmit={(e) => {
            e.preventDefault();
            transfer.mutate({ id: a.id, rowVersion: a.rowVersion, location: tf.location || undefined, projectId: tf.projectId ? Number(tf.projectId) : undefined,
              custodianUserId: tf.custodianUserId ? Number(tf.custodianUserId) : undefined, note: tf.note || undefined },
              { onSuccess: () => setTf({ location: '', projectId: '', custodianUserId: '', note: '' }) });
          }}>
            <input className={inputCls} placeholder={t('ast.location')} aria-label={t('ast.location')} value={tf.location} onChange={(e) => setTf({ ...tf, location: e.target.value })} />
            <select className={inputCls} aria-label={t('ast.project')} value={tf.projectId} onChange={(e) => setTf({ ...tf, projectId: e.target.value })}>
              <option value="">{t('ast.noProject')}</option>
              {(projects.data?.items ?? []).map((p) => <option key={p.id} value={p.id}>{p.projectCode} – {p.projectName}</option>)}
            </select>
            <UserPicker hideLabel label={t('pickers.label.custodian')} placeholder={t('pickers.label.custodian')} value={tf.custodianUserId ? Number(tf.custodianUserId) : null}
              onChange={(v) => setTf({ ...tf, custodianUserId: v === null ? '' : String(v) })} />
            <input className={inputCls} placeholder={t('ast.note')} aria-label={t('ast.note')} value={tf.note} onChange={(e) => setTf({ ...tf, note: e.target.value })} />
            <Button variant="primary" type="submit" loading={transfer.isPending}>{t('ast.doTransfer')}</Button>
          </form>
          <p className="mt-2 text-xs text-ink-muted">{t('ast.transferNote')}</p>
        </Card>
      )}
      {actions.includes('dispose') && (
        <Card title={t('ast.dispose')} className="mt-4">
          <form className="grid gap-2 sm:grid-cols-3" onSubmit={(e) => {
            e.preventDefault();
            disposal.mutate({ id: a.id, action: 'dispose', rowVersion: a.rowVersion, reason: d.reason, disposalValue: parseVnd(d.value) });
          }}>
            <input className={inputCls} placeholder={t('ast.disposalReason')} aria-label={t('ast.disposalReason')} value={d.reason} minLength={5} required
              onChange={(e) => setD({ ...d, reason: e.target.value })} />
            <input className={inputCls} placeholder={t('ast.disposalValue')} aria-label={t('ast.disposalValue')} value={d.value} onChange={(e) => setD({ ...d, value: e.target.value })} />
            <Button type="submit" loading={disposal.isPending}>{t('ast.requestDisposal')}</Button>
          </form>
        </Card>
      )}
      <Card title={t('ast.depreciation')} className="mt-4">
        {setup.isError && <div className="mb-2"><ErrorState error={setup.error} /></div>}
        {dep.data && (
          <dl className="grid gap-2 text-sm sm:grid-cols-4">
            <div><dt className="text-ink-muted">{t('ast.usefulLife')}</dt><dd>{dep.data.usefulLifeMonths ? t('ast.months', { n: dep.data.usefulLifeMonths }) : t('ast.notSet')}</dd></div>
            <div><dt className="text-ink-muted">{t('ast.monthly')}</dt><dd className="tabular-nums">{formatVnd(dep.data.monthlyAmount)}</dd></div>
            <div><dt className="text-ink-muted">{t('ast.accumulated')}</dt><dd className="tabular-nums">{formatVnd(dep.data.accumulated)}</dd></div>
            <div><dt className="text-ink-muted">{t('ast.netBookValue')}</dt><dd className="tabular-nums">{formatVnd(dep.data.netBookValue)}</dd></div>
          </dl>
        )}
        {canDep && dep.data && !dep.data.setupLocked && a.status !== 'DISPOSED' && (
          <form className="mt-3 flex flex-wrap items-end gap-2 text-sm" onSubmit={(e) => {
            e.preventDefault();
            setup.mutate({ id: a.id, rowVersion: a.rowVersion, usefulLifeMonths: Number(ds.life), depreciationStartDate: ds.start, residualValue: parseVnd(ds.residual) || 0 });
          }}>
            <label>{t('ast.usefulLife')}<input className={`${inputCls} ml-1 w-20`} inputMode="numeric" value={ds.life} onChange={(e) => setDs({ ...ds, life: e.target.value })} /></label>
            <label>{t('ast.depStart')}<DateInput className={`${inputCls} ml-1`} value={ds.start} onChange={(e) => setDs({ ...ds, start: e.target.value })} /></label>
            <label>{t('ast.residual')}<input className={`${inputCls} ml-1 w-32`} inputMode="numeric" value={ds.residual} onChange={(e) => setDs({ ...ds, residual: e.target.value })} /></label>
            <Button type="submit" loading={setup.isPending} disabled={!ds.life || !ds.start}>{t('ast.saveDep')}</Button>
          </form>
        )}
        {dep.data?.setupLocked && <p className="mt-2 text-xs text-ink-muted">{t('ast.depLocked')}</p>}
      </Card>
      <Card title={t('ast.movements')} className="mt-4">
        <table className="w-full text-sm">
          <thead><tr className="text-left text-ink-muted"><th>{t('ast.movedOn')}</th><th>{t('ast.movementType')}</th><th>{t('ast.location')}</th><th>{t('ast.project')}</th>
            <th>{t('ast.custodian')}</th><th>{t('ast.note')}</th></tr></thead>
          <tbody>{a.movements.map((m) => (
            <tr key={m.id} className="border-t border-line">
              <td>{formatDate(m.movedOn)}</td><td>{t(`ast.move.${m.movementType}`, { defaultValue: m.movementType })}</td>
              <td>{m.fromLocation !== m.toLocation ? `${m.fromLocation ?? '–'} → ${m.toLocation ?? '–'}` : m.toLocation ?? '–'}</td>
              <td>{m.fromProjectId !== m.toProjectId ? `${prj(m.fromProjectId)} → ${prj(m.toProjectId)}` : prj(m.toProjectId)}</td>
              <td>{who(m.toCustodianUserId)}</td><td>{m.note}</td>
            </tr>
          ))}</tbody>
        </table>
      </Card>
      <div className="mt-4"><ApprovalTrail documentType="ASSET_DISPOSAL" documentId={id} /></div>
    </>
  );
}
