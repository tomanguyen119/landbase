import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, Dialog, EmptyState, ErrorState, Field, Loading, PageHeader } from '../../../design-system';
import { formatDateTime } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { useAssignments, useAssignRole, useLegalEntities, useRoles } from '../api';
import { isExpired, toNewApiClient, useApiClients, useCreateApiClient, useRevokeApiClient, useRevokeAssignment, type ApiClient, type CreatedApiClient } from '../apiKeysApi';
import { inputCls, th } from './shared';
import { DateField } from '../../../design-system/DateInput';

/**
 * Partner API keys (ADR-069): each key has its own service account limited to the chosen legal entities; what it may do comes from the roles
 * assigned here (critical roles wait for a second administrator). The full key is shown once, right after creation.
 */
export function ApiKeysPage() {
  const { t } = useTranslation();
  const list = useApiClients();
  const les = useLegalEntities();
  const create = useCreateApiClient();
  const revoke = useRevokeApiClient();
  const canAssign = useCan('core.roleassignment.manage');
  const [open, setOpen] = useState(false);
  const [created, setCreated] = useState<CreatedApiClient | null>(null);
  const [roles, setRoles] = useState<ApiClient | null>(null);
  const empty = { name: '', le: [] as number[], expiry: '' };
  const [f, setF] = useState(empty);
  const leName = (id: number) => les.data?.find((l) => l.id === id)?.legalEntityCode ?? `#${id}`;
  const statusOf = (c: ApiClient) => (c.status === 'REVOKED' ? t('apiKeys.revoked') : isExpired(c) ? t('apiKeys.expired') : t('apiKeys.active'));
  return (
    <>
      <PageHeader title={t('apiKeys.title')} actions={<Button variant="primary" onClick={() => { create.reset(); setF(empty); setOpen(true); }}>{t('apiKeys.create')}</Button>}>
        <p className="text-sm text-ink-muted">{t('apiKeys.hint')}</p>
      </PageHeader>
      <Card>
        {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} onRetry={() => void list.refetch()} /> : list.data.length === 0
          ? <EmptyState>{t('apiKeys.empty')}</EmptyState> : (
          <table className="w-full text-sm">
            <thead><tr className={th}><th>{t('apiKeys.name')}</th><th>{t('apiKeys.prefix')}</th><th>{t('admin.les')}</th><th>{t('admin.status')}</th>
              <th>{t('apiKeys.expiresAt')}</th><th>{t('apiKeys.lastUsed')}</th><th /></tr></thead>
            <tbody>{list.data.map((c) => (
              <tr key={c.id} className="border-t border-line">
                <td>{c.clientName}<div className="font-mono text-xs text-ink-muted">{c.serviceUserName}</div></td>
                <td className="font-mono">lck_{c.keyPrefix}_…</td>
                <td>{c.legalEntityIds.map(leName).join(', ')}</td>
                <td className={c.status === 'ACTIVE' && !isExpired(c) ? '' : 'text-danger'}>{statusOf(c)}</td>
                <td>{c.expiresAt ? formatDateTime(c.expiresAt) : t('apiKeys.never')}</td>
                <td>{c.lastUsedAt ? formatDateTime(c.lastUsedAt) : '–'}</td>
                <td className="flex gap-1 py-1">
                  {canAssign && c.status === 'ACTIVE' && <Button onClick={() => setRoles(c)}>{t('admin.roles')}</Button>}
                  {c.status === 'ACTIVE' && <Button variant="danger" loading={revoke.isPending && revoke.variables === c.id} onClick={() => {
                    if (window.confirm(t('apiKeys.revokeConfirm', { name: c.clientName }))) revoke.mutate(c.id);
                  }}>{t('apiKeys.revoke')}</Button>}
                </td>
              </tr>))}</tbody>
          </table>
        )}
        {revoke.isError && <ErrorState error={revoke.error} />}
      </Card>

      <Dialog open={open} title={t('apiKeys.create')} onClose={() => setOpen(false)}>
        <form className="grid gap-2" onSubmit={(e) => {
          e.preventDefault();
          create.mutate(toNewApiClient(f.name, f.le, f.expiry), { onSuccess: (r) => { setOpen(false); setCreated(r); } });
        }}>
          <Field label={t('apiKeys.name')} required maxLength={150} value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} />
          <fieldset className="grid gap-1 text-sm"><legend className="mb-1">{t('admin.les')}</legend>
            {les.data?.map((l) => (
              <label key={l.id} className="flex items-center gap-2"><input type="checkbox" checked={f.le.includes(l.id)}
                onChange={(e) => setF({ ...f, le: e.target.checked ? [...f.le, l.id] : f.le.filter((x) => x !== l.id) })} />{l.legalEntityCode} – {l.legalName}</label>
            ))}
          </fieldset>
          <DateField label={t('apiKeys.expiryDate')} value={f.expiry} onChange={(e) => setF({ ...f, expiry: e.target.value })} />
          <p className="text-xs text-ink-muted">{t('apiKeys.expiryHint')}</p>
          {create.isError && <ErrorState error={create.error} />}
          <Button variant="primary" type="submit" disabled={!f.name.trim() || f.le.length === 0} loading={create.isPending}>{t('apiKeys.create')}</Button>
        </form>
      </Dialog>

      {created && <ShowKeyDialog created={created} onClose={() => setCreated(null)} />}
      {roles && <ServiceRolesDialog client={roles} onClose={() => setRoles(null)} />}
    </>
  );
}

/** The key, once: copy button and a warning that it cannot be shown again. */
function ShowKeyDialog({ created, onClose }: { created: CreatedApiClient; onClose: () => void }) {
  const { t } = useTranslation();
  const [copied, setCopied] = useState(false);
  return (
    <Dialog open title={t('apiKeys.keyTitle', { name: created.clientName })} onClose={onClose}>
      <p role="alert" className="mb-2 rounded bg-warning-soft p-2 text-sm">{t('apiKeys.keyWarning')}</p>
      <code data-testid="api-key" className="block break-all rounded border border-line bg-surface-2 p-2 font-mono text-sm">{created.key}</code>
      <div className="mt-2 flex items-center gap-2">
        <Button variant="primary" onClick={() => void navigator.clipboard?.writeText(created.key).then(() => setCopied(true))}>{t('apiKeys.copy')}</Button>
        {copied && <span role="status" className="text-sm text-success">{t('apiKeys.copied')}</span>}
      </div>
      <p className="mt-3 text-xs text-ink-muted">{t('apiKeys.usage')}</p>
      <p className="mt-1 text-xs text-ink-muted">{t('apiKeys.nextStep')}</p>
      <div className="mt-3"><Button onClick={onClose}>{t('apiKeys.done')}</Button></div>
    </Dialog>
  );
}

/** Roles of the key's service account, scoped to the key's legal entities. */
function ServiceRolesDialog({ client, onClose }: { client: ApiClient; onClose: () => void }) {
  const { t } = useTranslation();
  const list = useAssignments(client.serviceUserId);
  const roles = useRoles();
  const assign = useAssignRole();
  const unassign = useRevokeAssignment();
  const [roleId, setRoleId] = useState(0);
  return (
    <Dialog open title={`${t('admin.roles')} · ${client.clientName}`} onClose={onClose}>
      <p className="mb-2 text-xs text-ink-muted">{t('apiKeys.rolesHint')}</p>
      {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} /> : (
        <ul className="mb-3 grid gap-1 text-sm">
          {list.data.length === 0 && <li className="text-ink-muted">{t('app.none')}</li>}
          {list.data.map((a) => (
            <li key={a.id} className="flex items-center justify-between gap-2">
              <span><span className="font-mono">{a.roleCode}</span> · {a.status}</span>
              <Button variant="ghost" loading={unassign.isPending && unassign.variables?.assignmentId === a.id}
                onClick={() => { if (window.confirm(t('apiKeys.unassignConfirm', { role: a.roleCode }))) unassign.mutate({ userId: client.serviceUserId, assignmentId: a.id }); }}>
                {t('apiKeys.unassign')}</Button>
            </li>))}
        </ul>
      )}
      {unassign.isError && <ErrorState error={unassign.error} />}
      {assign.isSuccess && <p className="mb-2 text-sm text-success">{t('admin.assigned', { status: assign.data.status })}</p>}
      <form className="grid gap-2 border-t border-line pt-3" onSubmit={(e) => {
        e.preventDefault();
        assign.mutate({ userId: client.serviceUserId, roleId, scope: { v: 1, legalEntityIds: client.legalEntityIds } });
      }}>
        <label className="grid gap-1 text-sm">{t('admin.role')}
          <select className={inputCls} required value={roleId || ''} onChange={(e) => setRoleId(Number(e.target.value))}>
            <option value="" />
            {roles.data?.map((r) => <option key={r.id} value={r.id}>{r.roleCode} – {r.roleName}</option>)}
          </select>
        </label>
        {assign.isError && <ErrorState error={assign.error} />}
        <Button variant="primary" type="submit" disabled={!roleId} loading={assign.isPending}>{t('admin.assign')}</Button>
      </form>
    </Dialog>
  );
}
