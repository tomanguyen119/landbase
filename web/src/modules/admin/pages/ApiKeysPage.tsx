import { Copy, KeySquare, Plus } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  Badge, Button, Card, Checkbox, DataTable, DatePicker, Dialog, EmptyState, ErrorState, Input, Loading, PageHeader, Select, useConfirm, useToast, type DataColumn,
} from '../../../design-system';
import { formatDateTime } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { useAssignments, useAssignRole, useLegalEntities, useRoles } from '../api';
import { isExpired, toNewApiClient, useApiClients, useCreateApiClient, useRevokeApiClient, useRevokeAssignment, type ApiClient, type CreatedApiClient } from '../apiKeysApi';
import { AdminEyebrow } from '../components/Settings';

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
  const { confirm } = useConfirm();
  const toast = useToast();
  const statusOf = (c: ApiClient) => (c.status === 'REVOKED' ? t('apiKeys.revoked') : isExpired(c) ? t('apiKeys.expired') : t('apiKeys.active'));
  const columns: DataColumn<ApiClient>[] = [
    { key: 'name', header: t('apiKeys.name'), sortable: true, value: (c) => c.clientName, cell: (c) => (
      <span>{c.clientName}<span className="block font-mono text-caption text-ink-muted">{c.serviceUserName}</span></span>
    ) },
    { key: 'prefix', header: t('apiKeys.prefix'), cell: (c) => <span className="font-mono">lck_{c.keyPrefix}_…</span> },
    { key: 'les', header: t('admin.les'), value: (c) => c.legalEntityIds.map(leName).join(', ') },
    { key: 'status', header: t('admin.status'), cell: (c) => (
      <Badge tone={c.status === 'REVOKED' ? 'danger' : isExpired(c) ? 'warning' : 'success'} dot>{statusOf(c)}</Badge>
    ) },
    { key: 'expires', header: t('apiKeys.expiresAt'), cell: (c) => <span className="num whitespace-nowrap">{c.expiresAt ? formatDateTime(c.expiresAt) : t('apiKeys.never')}</span> },
    { key: 'lastUsed', header: t('apiKeys.lastUsed'), cell: (c) => <span className="num whitespace-nowrap">{c.lastUsedAt ? formatDateTime(c.lastUsedAt) : '–'}</span> },
    { key: 'actions', header: <span className="sr-only">{t('admin.actions')}</span>, align: 'right', cell: (c) => (
      <span className="flex justify-end gap-1">
        {canAssign && c.status === 'ACTIVE' && <Button size="sm" onClick={() => setRoles(c)}>{t('admin.roles')}</Button>}
        {c.status === 'ACTIVE' && <Button size="sm" variant="danger" loading={revoke.isPending && revoke.variables === c.id} onClick={async () => {
          if (await confirm({ title: t('apiKeys.revoke'), message: t('apiKeys.revokeConfirm', { name: c.clientName }), confirmLabel: t('apiKeys.revoke'), tone: 'danger' }))
            revoke.mutate(c.id, { onSuccess: () => toast.show({ title: t('apiKeys.revokedToast', { name: c.clientName }) }) });
        }}>{t('apiKeys.revoke')}</Button>}
      </span>
    ) },
  ];
  return (
    <div className="flex flex-col gap-4">
      <PageHeader eyebrow={<AdminEyebrow />} title={t('apiKeys.title')} description={t('apiKeys.hint')}
        actions={<Button variant="primary" icon={<Plus className="h-4 w-4" aria-hidden />} onClick={() => { create.reset(); setF(empty); setOpen(true); }}>{t('apiKeys.create')}</Button>} />
      <Card padding="none">
        <DataTable caption={t('apiKeys.title')} columns={columns} rows={list.data ?? []} rowKey={(c) => c.id} loading={list.isPending}
          error={list.isError ? list.error : undefined} onRetry={() => void list.refetch()}
          empty={<EmptyState size="sm" icon={<KeySquare />} title={t('apiKeys.empty')} />} />
        {revoke.isError && <div className="p-3"><ErrorState error={revoke.error} /></div>}
      </Card>

      <Dialog open={open} title={t('apiKeys.create')} onClose={() => setOpen(false)}>
        <form className="grid gap-3" onSubmit={(e) => {
          e.preventDefault();
          create.mutate(toNewApiClient(f.name, f.le, f.expiry), { onSuccess: (r) => { setOpen(false); setCreated(r); } });
        }}>
          <Input label={t('apiKeys.name')} required maxLength={150} value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} />
          <fieldset className="grid gap-1.5"><legend className="mb-1 text-sm font-medium text-ink">{t('admin.les')}</legend>
            {les.data?.map((l) => (
              <Checkbox key={l.id} label={`${l.legalEntityCode} – ${l.legalName}`} checked={f.le.includes(l.id)}
                onChange={(e) => setF({ ...f, le: e.target.checked ? [...f.le, l.id] : f.le.filter((x) => x !== l.id) })} />
            ))}
          </fieldset>
          <DatePicker label={t('apiKeys.expiryDate')} hint={t('apiKeys.expiryHint')} value={f.expiry} onChange={(v) => setF({ ...f, expiry: v })} />
          {create.isError && <ErrorState error={create.error} />}
          <div className="flex justify-end gap-2">
            <Button type="button" onClick={() => setOpen(false)}>{t('app.cancel')}</Button>
            <Button variant="primary" type="submit" disabled={!f.name.trim() || f.le.length === 0} loading={create.isPending}>{t('apiKeys.create')}</Button>
          </div>
        </form>
      </Dialog>

      {created && <ShowKeyDialog created={created} onClose={() => setCreated(null)} />}
      {roles && <ServiceRolesDialog client={roles} onClose={() => setRoles(null)} />}
    </div>
  );
}

/** The key, once: copy button and a warning that it cannot be shown again. */
function ShowKeyDialog({ created, onClose }: { created: CreatedApiClient; onClose: () => void }) {
  const { t } = useTranslation();
  const [copied, setCopied] = useState(false);
  return (
    <Dialog open title={t('apiKeys.keyTitle', { name: created.clientName })} onClose={onClose}>
      <p role="alert" className="mb-3 rounded-md border border-warning/40 bg-warning-soft p-3 text-sm text-warning-fg">{t('apiKeys.keyWarning')}</p>
      <code data-testid="api-key" className="block select-all break-all rounded-md border border-line bg-surface-2 p-3 font-mono text-sm text-ink">{created.key}</code>
      <div className="mt-3 flex items-center gap-2">
        <Button variant="primary" icon={<Copy className="h-4 w-4" aria-hidden />} onClick={() => void navigator.clipboard?.writeText(created.key).then(() => setCopied(true))}>{t('apiKeys.copy')}</Button>
        {copied && <span role="status" className="text-sm text-success-fg">{t('apiKeys.copied')}</span>}
      </div>
      <p className="mt-4 text-caption text-ink-muted">{t('apiKeys.usage')}</p>
      <p className="mt-1 text-caption text-ink-muted">{t('apiKeys.nextStep')}</p>
      <div className="mt-4 flex justify-end"><Button onClick={onClose}>{t('apiKeys.done')}</Button></div>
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
  const { confirm } = useConfirm();
  const [roleId, setRoleId] = useState(0);
  return (
    <Dialog open title={`${t('admin.roles')} · ${client.clientName}`} onClose={onClose}>
      <p className="mb-3 text-caption text-ink-muted">{t('apiKeys.rolesHint')}</p>
      {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} /> : (
        <ul className="mb-4 flex flex-col divide-y divide-line rounded-md border border-line text-sm">
          {list.data.length === 0 && <li className="px-3 py-2 text-ink-muted">{t('app.none')}</li>}
          {list.data.map((a) => (
            <li key={a.id} className="flex items-center justify-between gap-2 px-3 py-1.5">
              <span className="flex items-center gap-2"><span className="font-mono">{a.roleCode}</span><Badge size="sm">{a.status}</Badge></span>
              <Button size="sm" variant="ghost" loading={unassign.isPending && unassign.variables?.assignmentId === a.id}
                onClick={async () => {
                  if (await confirm({ title: t('apiKeys.unassign'), message: t('apiKeys.unassignConfirm', { role: a.roleCode }), confirmLabel: t('apiKeys.unassign'), tone: 'danger' }))
                    unassign.mutate({ userId: client.serviceUserId, assignmentId: a.id });
                }}>
                {t('apiKeys.unassign')}</Button>
            </li>))}
        </ul>
      )}
      {unassign.isError && <ErrorState error={unassign.error} />}
      {assign.isSuccess && <p role="status" className="mb-3 rounded-md bg-success-soft p-2 text-sm text-success-fg">{t('admin.assigned', { status: assign.data.status })}</p>}
      <form className="grid gap-3 border-t border-line pt-4" onSubmit={(e) => {
        e.preventDefault();
        assign.mutate({ userId: client.serviceUserId, roleId, scope: { v: 1, legalEntityIds: client.legalEntityIds } });
      }}>
        <Select label={t('admin.role')} required value={roleId ? String(roleId) : ''} placeholder="" onChange={(e) => setRoleId(Number(e.target.value))}
          options={(roles.data ?? []).map((r) => ({ value: String(r.id), label: `${r.roleCode} – ${r.roleName}` }))} />
        {assign.isError && <ErrorState error={assign.error} />}
        <div className="flex justify-end"><Button variant="primary" type="submit" disabled={!roleId} loading={assign.isPending}>{t('admin.assign')}</Button></div>
      </form>
    </Dialog>
  );
}
