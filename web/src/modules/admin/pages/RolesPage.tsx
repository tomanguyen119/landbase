import { Plus } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import type { TFunction } from 'i18next';
import { Badge, Button, Card, Checkbox, cx, DataTable, Dialog, ErrorState, focusRing, Input, Loading, PageHeader, SearchInput, Switch, useToast, type DataColumn } from '../../../design-system';
import { useCan } from '../../../platform/permissions/useCan';
import { fold } from '../../../shells/internal/navigation';
import { groupPermissions, useCreateRole, usePermissions, useRoleMfa, useRoles, useUpdateRole, type Role } from '../api';
import { AdminEyebrow } from '../components/Settings';

/** Roles = named sets of permissions (05 §3). Critical permissions are marked; assigning them needs a second administrator. */
export function RolesPage() {
  const { t } = useTranslation();
  const toast = useToast();
  const roles = useRoles();
  const perms = usePermissions();
  const describe = new Map((perms.data ?? []).map((p) => [p.permissionCode, p.description || p.permissionCode]));
  const can = useCan('core.role.manage');
  const create = useCreateRole();
  const mfa = useRoleMfa();
  const update = useUpdateRole();
  const [open, setOpen] = useState(false);
  const [editId, setEditId] = useState<number | null>(null);
  const save = editId == null ? create : update;
  const [f, setF] = useState({ code: '', name: '', description: '', permissions: [] as string[] });
  const [permQuery, setPermQuery] = useState('');
  const toggle = (p: string, on: boolean) => setF({ ...f, permissions: on ? [...f.permissions, p] : f.permissions.filter((x) => x !== p) });
  const pq = fold(permQuery.trim());

  const columns: DataColumn<Role>[] = [
    { key: 'code', header: t('admin.code'), sortable: true, value: (r) => r.roleCode, cell: (r) => <span className="whitespace-nowrap font-mono text-caption text-ink-muted">{r.roleCode}</span> },
    { key: 'name', header: t('admin.name'), sortable: true, value: (r) => r.roleName, className: 'min-w-40', cell: (r) => (
      <><div className="font-medium text-ink">{r.roleName}</div>{r.description && <div className="text-caption text-ink-muted">{r.description}</div>}</>
    ) },
    { key: 'perms', header: t('admin.permissions'), cell: (r) => <RolePermissions codes={r.permissions} describe={describe} /> },
    { key: 'mfa', header: t('admin.requiresMfa'), cell: (r) => (
      <Switch size="sm" hideLabel label={`${t('admin.requiresMfa')} ${r.roleCode}`} checked={r.requiresMfa} disabled={!can || mfa.isPending}
        onChange={(v) => mfa.mutate({ id: r.id, requiresMfa: v })} />
    ) },
    { key: 'actions', header: <span className="sr-only">{t('admin.edit')}</span>, align: 'right', cell: (r) => can && (
      <Button size="sm" onClick={() => { update.reset(); setEditId(r.id); setPermQuery('');
        setF({ code: r.roleCode, name: r.roleName, description: r.description ?? '', permissions: r.permissions }); setOpen(true); }}>{t('admin.edit')}</Button>
    ) },
  ];

  return (
    <div className="flex flex-col gap-4">
      <PageHeader eyebrow={<AdminEyebrow />} title={t('admin.rolesTitle')} description={t('admin.rolesHint')}
        actions={can && <Button variant="primary" icon={<Plus className="h-4 w-4" aria-hidden />}
          onClick={() => { create.reset(); setEditId(null); setPermQuery(''); setF({ code: '', name: '', description: '', permissions: [] }); setOpen(true); }}>{t('admin.create')}</Button>} />
      {mfa.isError && <ErrorState error={mfa.error} />}
      <Card padding="none">
        <DataTable caption={t('admin.rolesTitle')} columns={columns} rows={roles.data ?? []} rowKey={(r) => r.id} loading={roles.isPending}
          error={roles.isError ? roles.error : undefined} onRetry={() => void roles.refetch()} className="[&_td]:align-top" />
      </Card>
      <Dialog open={open} size="lg" title={editId == null ? t('admin.newRole') : t('admin.editRole')} onClose={() => setOpen(false)}>
        <form className="grid gap-3" onSubmit={(e) => {
          e.preventDefault();
          const done = { onSuccess: () => { setOpen(false); setF({ code: '', name: '', description: '', permissions: [] }); toast.show({ title: t('admin.saved'), tone: 'success' as const }); } };
          if (editId == null) create.mutate({ ...f, description: f.description || undefined }, done);
          else update.mutate({ id: editId, name: f.name, description: f.description || undefined, permissions: f.permissions }, done);
        }}>
          <div className="grid gap-3 sm:grid-cols-2">
            <Input label={t('admin.code')} required disabled={editId != null} value={f.code} onChange={(e) => setF({ ...f, code: e.target.value })} />
            <Input label={t('admin.name')} required value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} />
          </div>
          <Input label={t('admin.description')} value={f.description} onChange={(e) => setF({ ...f, description: e.target.value })} />
          {editId != null && <p className="text-caption text-ink-muted">{t('admin.editRoleHint')}</p>}
          <div className="flex flex-wrap items-center justify-between gap-2">
            <span className="text-sm font-medium text-ink">{t('admin.permissions')} <span className="num text-ink-muted">({f.permissions.length})</span></span>
            <SearchInput value={permQuery} onChange={setPermQuery} label={t('admin.searchPermissions')} placeholder={t('admin.searchPermissions')} className="w-full sm:w-64" />
          </div>
          <div className="max-h-80 overflow-y-auto rounded-md border border-line p-3">
            {perms.isPending ? <Loading /> : groupPermissions(perms.data ?? []).map(([m, list]) => {
              const shown = list.filter((p) => !pq || fold(`${p.permissionCode} ${p.description ?? ''}`).includes(pq));
              if (shown.length === 0) return null;
              return (
                <fieldset key={m} className="mb-3 grid gap-1.5 last:mb-0"><legend className="mb-1 text-caption font-semibold uppercase tracking-wide text-ink-muted">{moduleName(t, list[0]?.permissionCode ?? m)}</legend>
                  {shown.map((p) => (
                    <Checkbox key={p.permissionCode} title={p.description ?? ''} checked={f.permissions.includes(p.permissionCode)}
                      onChange={(e) => toggle(p.permissionCode, e.target.checked)}
                      label={<span>{p.description || p.permissionCode}{p.risk === 'CRITICAL' && <span className="ml-1 text-danger-fg" title={t('admin.critical')}>★</span>}</span>}
                      description={<span className="font-mono">{p.permissionCode}</span>} />
                  ))}
                </fieldset>
              );
            })}
          </div>
          {save.isError && <ErrorState error={save.error} />}
          <div className="flex justify-end gap-2">
            <Button type="button" onClick={() => setOpen(false)}>{t('app.cancel')}</Button>
            <Button variant="primary" type="submit" loading={save.isPending}>{t('admin.save')}</Button>
          </div>
        </form>
      </Dialog>
    </div>
  );
}

/** "crm.customer.view" → "Khách hàng": the module a permission belongs to, read from its code prefix. */
function moduleName(t: TFunction, code: string): string {
  const prefix = code.split('.')[0] ?? code;
  return t(`permGroups.module.${prefix}`, { defaultValue: prefix.toUpperCase() });
}

/**
 * A role's permissions as a short summary – how many, in which modules (a chip per module with its count) – and the full list, grouped by
 * module and in plain words, one click away. A role with 60 permissions no longer fills the row with 60 chips (ui-polish 2026-12).
 */
function RolePermissions({ codes, describe }: { codes: string[]; describe: Map<string, string> }) {
  const { t } = useTranslation();
  const [open, setOpen] = useState(false);
  const groups = [...codes.reduce((m, c) => m.set(moduleName(t, c), [...(m.get(moduleName(t, c)) ?? []), c]), new Map<string, string[]>())]
    .sort((a, b) => b[1].length - a[1].length || a[0].localeCompare(b[0], 'vi'));
  if (codes.length === 0) return <span className="text-ink-subtle">—</span>;
  return (
    <div className="flex flex-col gap-1.5 text-caption text-ink-muted">
      <div className="flex flex-wrap items-center gap-1">
        <span className="mr-1 font-medium text-ink">{t('permGroups.summary', { count: codes.length })}{' '}<span className="font-normal text-ink-muted">{t('permGroups.groups', { count: groups.length })}</span></span>
        {(open ? [] : groups.slice(0, 5)).map(([name, list]) => (
          <Badge key={name} size="sm">{name}<span className="num ml-1 text-ink-subtle">{list.length}</span></Badge>
        ))}
        {!open && groups.length > 5 && <span className="text-ink-subtle">{t('permGroups.more', { count: groups.length - 5 })}</span>}
        <button type="button" className={cx('ml-1 rounded-sm text-link hover:underline', focusRing)} aria-expanded={open} onClick={() => setOpen((v) => !v)}>
          {open ? t('permGroups.hideAll') : t('permGroups.showAll')}</button>
      </div>
      {open && (
        <dl className="grid gap-x-3 gap-y-1 sm:grid-cols-[minmax(7rem,auto)_1fr]">
          {groups.map(([name, list]) => (
            <div key={name} className="contents">
              <dt className="font-medium text-ink">{name}</dt>
              <dd>{list.map((c) => describe.get(c) ?? c).sort((a, b) => a.localeCompare(b, 'vi')).join(' · ')}</dd>
            </div>
          ))}
        </dl>
      )}
    </div>
  );
}
