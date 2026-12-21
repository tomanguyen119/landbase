import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import type { TFunction } from 'i18next';
import { Button, Card, Dialog, ErrorState, Field, Loading, PageHeader } from '../../../design-system';
import { useCan } from '../../../platform/permissions/useCan';
import { groupPermissions, useCreateRole, usePermissions, useRoleMfa, useRoles, useUpdateRole } from '../api';
import { th } from './shared';

/** Roles = named sets of permissions (05 §3). Critical permissions are marked; assigning them needs a second administrator. */
export function RolesPage() {
  const { t } = useTranslation();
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
  const toggle = (p: string, on: boolean) => setF({ ...f, permissions: on ? [...f.permissions, p] : f.permissions.filter((x) => x !== p) });
  return (
    <>
      <PageHeader title={t('admin.rolesTitle')} actions={can && <Button variant="primary" onClick={() => { create.reset(); setEditId(null); setF({ code: '', name: '', description: '', permissions: [] }); setOpen(true); }}>{t('admin.create')}</Button>} />
      {mfa.isError && <div className="mb-3"><ErrorState error={mfa.error} /></div>}
      <Card>
        {roles.isPending ? <Loading /> : roles.isError ? <ErrorState error={roles.error} onRetry={() => void roles.refetch()} /> : (
          <table className="w-full text-sm">
            <thead><tr className={th}><th>{t('admin.code')}</th><th>{t('admin.name')}</th><th>{t('admin.permissions')}</th><th>{t('admin.requiresMfa')}</th><th /></tr></thead>
            <tbody>{roles.data.map((r) => (
              <tr key={r.id} className="border-t border-line align-top">
                <td className="whitespace-nowrap font-mono text-xs text-ink-muted">{r.roleCode}</td>
                <td className="min-w-40"><div className="font-medium text-ink">{r.roleName}</div>{r.description && <div className="text-xs text-ink-muted">{r.description}</div>}</td>
                <td className="text-xs text-ink-muted"><RolePermissions codes={r.permissions} describe={describe} /></td>
                <td>
                  <input type="checkbox" aria-label={`${t('admin.requiresMfa')} ${r.roleCode}`} checked={r.requiresMfa} disabled={!can || mfa.isPending}
                    onChange={(e) => mfa.mutate({ id: r.id, requiresMfa: e.target.checked })} />
                </td>
                <td>{can && <Button onClick={() => { update.reset(); setEditId(r.id);
                  setF({ code: r.roleCode, name: r.roleName, description: r.description ?? '', permissions: r.permissions }); setOpen(true); }}>{t('admin.edit')}</Button>}</td>
              </tr>))}</tbody>
          </table>
        )}
      </Card>
      <Dialog open={open} title={editId == null ? t('admin.newRole') : t('admin.editRole')} onClose={() => setOpen(false)}>
        <form className="grid gap-2" onSubmit={(e) => {
          e.preventDefault();
          const done = { onSuccess: () => { setOpen(false); setF({ code: '', name: '', description: '', permissions: [] }); } };
          if (editId == null) create.mutate({ ...f, description: f.description || undefined }, done);
          else update.mutate({ id: editId, name: f.name, description: f.description || undefined, permissions: f.permissions }, done);
        }}>
          <Field label={t('admin.code')} required disabled={editId != null} value={f.code} onChange={(e) => setF({ ...f, code: e.target.value })} />
          <Field label={t('admin.name')} required value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} />
          <Field label={t('admin.description')} value={f.description} onChange={(e) => setF({ ...f, description: e.target.value })} />
          {editId != null && <p className="text-xs text-ink-muted">{t('admin.editRoleHint')}</p>}
          <div className="max-h-72 overflow-y-auto rounded border border-line p-2 text-xs">
            {perms.isPending ? <Loading /> : groupPermissions(perms.data ?? []).map(([m, list]) => (
              <fieldset key={m} className="mb-2"><legend className="font-semibold">{moduleName(t, list[0]?.permissionCode ?? m)}</legend>
                {list.map((p) => (
                  <label key={p.permissionCode} className="flex items-center gap-1" title={p.description ?? ''}>
                    <input type="checkbox" checked={f.permissions.includes(p.permissionCode)} onChange={(e) => toggle(p.permissionCode, e.target.checked)} />
                    <span>{p.description || p.permissionCode}</span> <span className="font-mono text-xs text-ink-muted">{p.permissionCode}</span>{p.risk === 'CRITICAL' && <span className="text-danger">★</span>}
                  </label>
                ))}
              </fieldset>
            ))}
          </div>
          {save.isError && <ErrorState error={save.error} />}
          <Button variant="primary" type="submit" loading={save.isPending}>{t('admin.save')}</Button>
        </form>
      </Dialog>
    </>
  );
}

/** "crm.customer.view" → "Khách hàng": the module a permission belongs to, read from its code prefix. */
function moduleName(t: TFunction, code: string): string {
  const prefix = code.split('.')[0] ?? code;
  return t(`permGroups.module.${prefix}`, { defaultValue: prefix.toUpperCase() });
}

/**
 * A role's permissions as a short summary – how many, in which modules (a chip per module with its count) – and the full list, grouped by
 * module and in plain words, one click away. A role with 60 permissions no longer fills the row with 60 chips.
 */
function RolePermissions({ codes, describe }: { codes: string[]; describe: Map<string, string> }) {
  const { t } = useTranslation();
  const [open, setOpen] = useState(false);
  const groups = [...codes.reduce((m, c) => m.set(moduleName(t, c), [...(m.get(moduleName(t, c)) ?? []), c]), new Map<string, string[]>())]
    .sort((a, b) => b[1].length - a[1].length || a[0].localeCompare(b[0], 'vi'));
  if (codes.length === 0) return <span className="text-ink-subtle">—</span>;
  return (
    <div className="flex flex-col gap-1.5">
      <div className="flex flex-wrap items-center gap-1">
        <span className="mr-1 font-medium text-ink">{t('permGroups.summary', { count: codes.length })}{' '}<span className="font-normal text-ink-muted">{t('permGroups.groups', { count: groups.length })}</span></span>
        {(open ? [] : groups.slice(0, 5)).map(([name, list]) => (
          <span key={name} className="inline-flex items-center gap-1 rounded-full bg-surface-2 px-2 py-0.5 ring-1 ring-inset ring-line">
            {name}<span className="tabular-nums text-ink-subtle">{list.length}</span></span>
        ))}
        {!open && groups.length > 5 && <span className="text-ink-subtle">{t('permGroups.more', { count: groups.length - 5 })}</span>}
        <button type="button" className="ml-1 text-link hover:underline" aria-expanded={open} onClick={() => setOpen((v) => !v)}>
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
