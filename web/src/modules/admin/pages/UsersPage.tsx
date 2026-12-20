import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { KeyRound, Lock, LockOpen, ShieldCheck, ShieldOff, UserCog } from 'lucide-react';
import { Avatar, Button, Card, Dialog, ErrorState, Field, Loading, PageHeader } from '../../../design-system';
import { OverflowMenu } from '../../../design-system/OverflowMenu';
import { formatDate, formatDateTime, formatRelative } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { toScope, usePortalAccountReview, useAssignments, useAssignRole, useCreateUser, useLegalEntities, useLockUser, useResetMfa, useResetPassword, useRoles, useUsers, type User } from '../api';
import { inputCls, th } from './shared';
import { DateField } from '../../../design-system/DateInput';

/** Users of the tenant (M20): create internal users, lock / unlock, assign roles with a scope. Critical roles go through approval. */
export function UsersPage() {
  const { t } = useTranslation();
  const users = useUsers();
  const les = useLegalEntities();
  const manage = useCan('core.user.manage');
  const canAssign = useCan('core.roleassignment.manage');
  const create = useCreateUser();
  const lock = useLockUser();
  const resetMfa = useResetMfa();
  const resetPw = useResetPassword();
  const [open, setOpen] = useState(false);
  const [sel, setSel] = useState<User | null>(null);
  const empty = { userName: '', email: '', fullName: '', initialPassword: '', le: [] as number[] };
  const [f, setF] = useState(empty);
  return (
    <>
      <PageHeader title={t('admin.users')} actions={manage && <Button variant="primary" onClick={() => { create.reset(); setF(empty); setOpen(true); }}>{t('admin.create')}</Button>} />
      <Card>
        {users.isPending ? <Loading /> : users.isError ? <ErrorState error={users.error} onRetry={() => void users.refetch()} /> : (
          <div className="-mx-5 -mt-5 overflow-x-auto">
          <table className="w-full text-sm">
            <thead className="bg-surface-2 text-left text-xs text-ink-muted"><tr>
              <th className="px-5 py-2.5 font-medium">{t('admin.user')}</th><th className="px-3 py-2.5 font-medium">Email</th>
              <th className="px-3 py-2.5 font-medium">{t('admin.type')}</th><th className="px-3 py-2.5 font-medium">{t('admin.status')}</th>
              <th className="px-3 py-2.5 font-medium">{t('admin.lastLogin')}</th><th className="px-3 py-2.5 font-medium">{t('mfa.mfaCol')}</th>
              <th className="w-12 px-3 py-2.5"><span className="sr-only">{t('admin.rowActions', { name: '' })}</span></th></tr></thead>
            <tbody>{users.data.map((u) => (
              <tr key={u.id} className="border-t border-line">
                <td className="px-5 py-2.5">
                  <div className="flex items-center gap-3">
                    <Avatar name={u.fullName} />
                    <div className="min-w-0">
                      <div className="flex items-center gap-2 font-medium text-ink">{u.fullName}
                        {u.isTenantAdmin && <span className="lb-pill bg-ai-soft text-ai">{t('admin.tenantAdmin')}</span>}</div>
                      <div className="font-mono text-xs text-ink-subtle">{u.userName}</div>
                    </div>
                  </div>
                </td>
                <td className="px-3 py-2.5 text-ink-muted">{u.email}</td>
                <td className="whitespace-nowrap px-3 py-2.5">{t(`admin.userTypes.${u.userType}`, { defaultValue: u.userType })}</td>
                <td className="px-3 py-2.5">{u.isLocked
                  ? <span className="lb-pill bg-danger-soft text-danger-fg">{t('admin.locked')}</span>
                  : <span className={u.status === 'ACTIVE' ? 'lb-pill bg-success-soft text-success-fg' : 'lb-pill bg-surface-2 text-ink-muted'}>
                      {t(`admin.userStatuses.${u.status}`, { defaultValue: u.status })}</span>}</td>
                <td className="whitespace-nowrap px-3 py-2.5 tabular-nums text-ink-muted" title={formatDateTime(u.lastLoginAt)}>{formatRelative(u.lastLoginAt)}</td>
                <td className="whitespace-nowrap px-3 py-2.5">{u.mfaEnabled
                  ? <span className="lb-pill inline-flex items-center gap-1 bg-success-soft text-success-fg" title={t('admin.mfaOn')}><ShieldCheck className="h-3.5 w-3.5" aria-hidden />{t('admin.mfaOnShort')}</span>
                  : <span className="text-xs text-ink-subtle">{t('admin.mfaOff')}</span>}</td>
                <td className="px-3 py-1.5 text-right">
                  <OverflowMenu label={t('admin.rowActions', { name: u.fullName })} items={[
                    canAssign && u.userType === 'INTERNAL' && { key: 'roles', label: t('admin.roles'), icon: UserCog, onSelect: () => setSel(u) },
                    manage && u.userType !== 'SYSTEM' && { key: 'pw', label: t('admin.resetPassword'), icon: KeyRound, onSelect: () => {
                      const temporaryPassword = window.prompt(t('admin.resetPasswordAsk', { user: u.userName }));
                      if (temporaryPassword) resetPw.mutate({ id: u.id, temporaryPassword });
                    } },
                    manage && u.mfaEnabled && { key: 'mfa', label: t('mfa.reset'), icon: ShieldOff, onSelect: () => { if (window.confirm(t('mfa.resetConfirm'))) resetMfa.mutate(u.id); } },
                    manage && { key: 'lock', label: u.isLocked ? t('admin.unlock') : t('admin.lock'), icon: u.isLocked ? LockOpen : Lock, danger: !u.isLocked,
                      separated: true, disabled: lock.isPending, onSelect: () => lock.mutate({ id: u.id, locked: !u.isLocked }) },
                  ]} />
                </td>
              </tr>))}</tbody>
          </table>
          </div>
        )}
        {lock.isError && <ErrorState error={lock.error} />}
        {resetMfa.isError && <ErrorState error={resetMfa.error} />}
        {resetPw.isError && <ErrorState error={resetPw.error} />}
        {resetPw.isSuccess && <p role="status" className="mt-2 text-sm text-success">{t('admin.resetPasswordDone')}</p>}
      </Card>
      <Dialog open={open} title={t('admin.newUser')} onClose={() => setOpen(false)}>
        <form className="grid gap-2" onSubmit={(e) => {
          e.preventDefault();
          create.mutate({ userName: f.userName.trim(), email: f.email.trim(), fullName: f.fullName.trim(), initialPassword: f.initialPassword,
            legalEntityIds: f.le, defaultLegalEntityId: f.le[0] ?? null }, { onSuccess: () => setOpen(false) });
        }}>
          <Field label={t('auth.username')} required value={f.userName} onChange={(e) => setF({ ...f, userName: e.target.value })} />
          <Field label="Email" type="email" required value={f.email} onChange={(e) => setF({ ...f, email: e.target.value })} />
          <Field label={t('admin.name')} required value={f.fullName} onChange={(e) => setF({ ...f, fullName: e.target.value })} />
          <Field label={t('portalAccount.initialPassword')} type="password" autoComplete="new-password" required value={f.initialPassword}
            onChange={(e) => setF({ ...f, initialPassword: e.target.value })} />
          <fieldset className="grid gap-1 text-sm"><legend className="mb-1">{t('admin.les')}</legend>
            {les.data?.map((l) => (
              <label key={l.id} className="flex items-center gap-2"><input type="checkbox" checked={f.le.includes(l.id)}
                onChange={(e) => setF({ ...f, le: e.target.checked ? [...f.le, l.id] : f.le.filter((x) => x !== l.id) })} />{l.legalEntityCode} – {l.legalName}</label>
            ))}
          </fieldset>
          {create.isError && <ErrorState error={create.error} />}
          <Button variant="primary" type="submit" loading={create.isPending}>{t('admin.save')}</Button>
        </form>
      </Dialog>
      {sel && <AssignmentsDialog user={sel} onClose={() => setSel(null)} />}
      <PortalReviewCard />
    </>
  );
}

function AssignmentsDialog({ user, onClose }: { user: User; onClose: () => void }) {
  const { t } = useTranslation();
  const list = useAssignments(user.id);
  const roles = useRoles();
  const les = useLegalEntities();
  const assign = useAssignRole();
  const [f, setF] = useState({ roleId: 0, all: false, le: [] as number[], validFrom: '' });
  return (
    <Dialog open title={`${t('admin.roles')} · ${user.userName}`} onClose={onClose}>
      {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} /> : (
        <ul className="mb-3 grid gap-1 text-sm">
          {list.data.length === 0 && <li className="text-ink-muted">{t('app.none')}</li>}
          {list.data.map((a) => <li key={a.id}><span className="font-mono">{a.roleCode}</span> · {a.status} · <span className="text-xs text-ink-muted">{a.scopeJson}</span>
            {a.validFrom && <span className="text-xs"> · {formatDate(a.validFrom)}</span>}</li>)}
        </ul>
      )}
      {assign.isSuccess && <p className="mb-2 text-sm text-success">{t('admin.assigned', { status: assign.data.status })}</p>}
      <form className="grid gap-2 border-t border-line pt-3" onSubmit={(e) => {
        e.preventDefault();
        assign.mutate({ userId: user.id, roleId: f.roleId, scope: toScope(f.all, f.le), validFrom: f.validFrom });
      }}>
        <label className="grid gap-1 text-sm">{t('admin.role')}
          <select className={inputCls} required value={f.roleId || ''} onChange={(e) => setF({ ...f, roleId: Number(e.target.value) })}>
            <option value="" />
            {roles.data?.map((r) => <option key={r.id} value={r.id}>{r.roleCode} – {r.roleName}</option>)}
          </select>
        </label>
        <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={f.all} onChange={(e) => setF({ ...f, all: e.target.checked })} />{t('admin.scopeAll')}</label>
        {!f.all && les.data?.map((l) => (
          <label key={l.id} className="flex items-center gap-2 text-sm"><input type="checkbox" checked={f.le.includes(l.id)}
            onChange={(e) => setF({ ...f, le: e.target.checked ? [...f.le, l.id] : f.le.filter((x) => x !== l.id) })} />{l.legalEntityCode}</label>
        ))}
        <DateField label={t('admin.validFrom')} value={f.validFrom} onChange={(e) => setF({ ...f, validFrom: e.target.value })} />
        {assign.isError && <ErrorState error={assign.error} />}
        <Button variant="primary" type="submit" disabled={!f.roleId || (!f.all && f.le.length === 0)} loading={assign.isPending}>{t('admin.assign')}</Button>
      </form>
    </Dialog>
  );
}

/** ADR-096 (BQ-181): periodic review of portal accounts – idle accounts first, with who opened them; lock the ones no longer needed above. */
function PortalReviewCard() {
  const { t } = useTranslation();
  const can = useCan('core.user.view');
  const [type, setType] = useState('');
  const [open, setOpen] = useState(false);
  const q = usePortalAccountReview(can && open, type || undefined);
  if (!can) return null;
  return (
    <Card title={t('admin.portalReview.title')} className="mt-4">
      <p className="mb-2 text-xs text-ink-muted">{t('admin.portalReview.hint')}</p>
      <div className="mb-2 flex gap-2">
        <select className={inputCls} aria-label={t('admin.type')} value={type} onChange={(e) => setType(e.target.value)}>
          <option value="">{t('admin.portalReview.allTypes')}</option>
          {['CUSTOMER', 'AGENCY', 'VENDOR'].map((x) => <option key={x} value={x}>{t(`admin.userTypes.${x}`)}</option>)}
        </select>
        {!open && <Button onClick={() => setOpen(true)}>{t('admin.portalReview.load')}</Button>}
      </div>
      {open && (q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} /> : (
        <table className="w-full text-sm">
          <thead><tr className={th}><th>{t('auth.username')}</th><th>{t('admin.name')}</th><th>{t('admin.type')}</th><th>{t('admin.portalReview.owner')}</th>
            <th>{t('admin.portalReview.createdBy')}</th><th>{t('admin.lastLogin')}</th><th>{t('admin.portalReview.idleDays')}</th></tr></thead>
          <tbody>{q.data.map((u) => (
            <tr key={u.id} className="border-t border-line">
              <td className="font-mono">{u.userName}</td><td>{u.fullName}</td><td>{t(`admin.userTypes.${u.userType}`, { defaultValue: u.userType })}</td><td>#{u.partnerId ?? u.customerId ?? '–'}</td>
              <td>{u.createdByName ?? (u.createdBy ? `#${u.createdBy}` : '–')} · {formatDate(u.createdAt)}</td>
              <td>{u.lastLoginAt ? formatDateTime(u.lastLoginAt) : t('admin.portalReview.never')}</td>
              <td>{u.isLocked ? t('admin.locked') : u.daysSinceLastLogin ?? '–'}</td>
            </tr>
          ))}</tbody>
        </table>
      ))}
    </Card>
  );
}
