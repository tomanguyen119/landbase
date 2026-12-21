import { KeyRound, Lock, LockOpen, ShieldCheck, ShieldOff, UserCog, UserPlus, Users } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  Avatar, Badge, Button, Card, Checkbox, DataTable, DatePicker, Dialog, EmptyState, ErrorState, FilterBar, Input, Loading, PageHeader, Select, Switch, useConfirm, useToast,
  type DataColumn,
} from '../../../design-system';
import { OverflowMenu } from '../../../design-system/OverflowMenu';
import { fold } from '../../../shells/internal/navigation';
import { formatDate, formatDateTime, formatRelative } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import {
  toScope, usePortalAccountReview, useAssignments, useAssignRole, useCreateUser, useLegalEntities, useLockUser, useResetMfa, useResetPassword, useRoles, useUsers,
  type PortalAccountReviewItem, type User,
} from '../api';
import { AdminEyebrow } from '../components/Settings';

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
  const { confirm, prompt } = useConfirm();
  const toast = useToast();
  const [open, setOpen] = useState(false);
  const [sel, setSel] = useState<User | null>(null);
  const [q, setQ] = useState('');
  const empty = { userName: '', email: '', fullName: '', initialPassword: '', le: [] as number[] };
  const [f, setF] = useState(empty);
  const query = fold(q.trim());
  const rows = (users.data ?? []).filter((u) => !query || fold(`${u.userName} ${u.fullName} ${u.email}`).includes(query));

  const columns: DataColumn<User>[] = [
    // one person column: avatar, name and the login name under it (ui-polish 2026-12)
    { key: 'user', header: t('admin.user'), sortable: true, value: (u) => u.fullName, cell: (u) => (
      <span className="flex items-center gap-3">
        <Avatar name={u.fullName} size="sm" />
        <span className="min-w-0">
          <span className="flex items-center gap-2 font-medium text-ink">{u.fullName}{u.isTenantAdmin && <Badge size="sm" tone="primary">{t('admin.tenantAdmin')}</Badge>}</span>
          <span className="block font-mono text-caption text-ink-subtle">{u.userName}</span>
        </span>
      </span>
    ) },
    { key: 'email', header: 'Email', value: (u) => u.email, cell: (u) => <span className="text-ink-muted">{u.email}</span> },
    { key: 'type', header: t('admin.type'), sortable: true, value: (u) => u.userType, cell: (u) => <span className="whitespace-nowrap">{t(`admin.userTypes.${u.userType}`, { defaultValue: u.userType })}</span> },
    { key: 'status', header: t('admin.status'), value: (u) => (u.isLocked ? 'LOCKED' : u.status), cell: (u) =>
      u.isLocked ? <Badge tone="danger" dot>{t('admin.locked')}</Badge> : <Badge tone={u.status === 'ACTIVE' ? 'success' : 'neutral'} dot>{t(`admin.userStatuses.${u.status}`, { defaultValue: u.status })}</Badge> },
    { key: 'lastLogin', header: t('admin.lastLogin'), sortable: true, value: (u) => u.lastLoginAt, cell: (u) => (
      <span className="num whitespace-nowrap text-ink-muted" title={formatDateTime(u.lastLoginAt)}>{formatRelative(u.lastLoginAt)}</span>
    ) },
    { key: 'mfa', header: t('mfa.mfaCol'), value: (u) => u.mfaEnabled, cell: (u) =>
      u.mfaEnabled ? <Badge size="sm" tone="success" icon={<ShieldCheck className="h-3.5 w-3.5" aria-hidden />} title={t('admin.mfaOn')}>{t('admin.mfaOnShort')}</Badge>
        : <span className="text-caption text-ink-subtle">{t('admin.mfaOff')}</span> },
    // one quiet "…" menu per row instead of up to four outlined buttons (ui-polish 2026-12); confirm / prompt stay on useConfirm
    { key: 'actions', header: <span className="sr-only">{t('admin.actions')}</span>, align: 'right', cell: (u) => (
      <OverflowMenu label={t('admin.rowActions', { name: u.fullName })} items={[
        canAssign && u.userType === 'INTERNAL' && { key: 'roles', label: t('admin.roles'), icon: UserCog, onSelect: () => setSel(u) },
        manage && u.userType !== 'SYSTEM' && { key: 'pw', label: t('admin.resetPassword'), icon: KeyRound, disabled: resetPw.isPending && resetPw.variables?.id === u.id,
          onSelect: async () => {
            const temporaryPassword = await prompt({ title: t('admin.resetPassword'), label: t('admin.resetPasswordAsk', { user: u.userName }),
              confirmLabel: t('admin.resetPassword') });
            if (temporaryPassword) resetPw.mutate({ id: u.id, temporaryPassword }, { onSuccess: () => toast.show({ title: t('admin.resetPasswordDone'), tone: 'success' }) });
          } },
        manage && u.mfaEnabled && { key: 'mfa', label: t('mfa.reset'), icon: ShieldOff, disabled: resetMfa.isPending && resetMfa.variables === u.id,
          onSelect: async () => { if (await confirm({ title: t('mfa.reset'), message: t('mfa.resetConfirm'), confirmLabel: t('mfa.reset'), tone: 'danger' })) resetMfa.mutate(u.id); } },
        manage && { key: 'lock', label: u.isLocked ? t('admin.unlock') : t('admin.lock'), icon: u.isLocked ? LockOpen : Lock, danger: !u.isLocked, separated: true,
          disabled: lock.isPending && lock.variables?.id === u.id, onSelect: () => lock.mutate({ id: u.id, locked: !u.isLocked }) },
      ]} />
    ) },
  ];

  return (
    <div className="flex flex-col gap-4">
      <PageHeader eyebrow={<AdminEyebrow />} title={t('admin.users')} description={t('admin.usersHint')}
        actions={manage && <Button variant="primary" icon={<UserPlus className="h-4 w-4" aria-hidden />}
          onClick={() => { create.reset(); setF(empty); setOpen(true); }}>{t('admin.create')}</Button>} />
      <Card padding="none">
        <div className="border-b border-line p-3">
          <FilterBar search={q} onSearch={setQ} searchLabel={t('admin.searchUsers')} resultCount={users.data ? rows.length : null} />
        </div>
        <DataTable caption={t('admin.users')} columns={columns} rows={rows} rowKey={(u) => u.id} loading={users.isPending}
          error={users.isError ? users.error : undefined} onRetry={() => void users.refetch()}
          empty={<EmptyState size="sm" icon={<Users />} title={t('app.none')} />} />
        {(lock.isError || resetMfa.isError || resetPw.isError) && (
          <div className="flex flex-col gap-2 p-3">
            {lock.isError && <ErrorState error={lock.error} />}
            {resetMfa.isError && <ErrorState error={resetMfa.error} />}
            {resetPw.isError && <ErrorState error={resetPw.error} />}
          </div>
        )}
        {resetPw.isSuccess && <p role="status" className="px-3 pb-3 text-sm text-success-fg">{t('admin.resetPasswordDone')}</p>}
      </Card>
      <Dialog open={open} title={t('admin.newUser')} onClose={() => setOpen(false)}>
        <form className="grid gap-3" onSubmit={(e) => {
          e.preventDefault();
          create.mutate({ userName: f.userName.trim(), email: f.email.trim(), fullName: f.fullName.trim(), initialPassword: f.initialPassword,
            legalEntityIds: f.le, defaultLegalEntityId: f.le[0] ?? null }, { onSuccess: () => { setOpen(false); toast.show({ title: t('admin.userCreated'), tone: 'success' }); } });
        }}>
          <Input label={t('auth.username')} required value={f.userName} onChange={(e) => setF({ ...f, userName: e.target.value })} />
          <Input label="Email" type="email" required value={f.email} onChange={(e) => setF({ ...f, email: e.target.value })} />
          <Input label={t('admin.name')} required value={f.fullName} onChange={(e) => setF({ ...f, fullName: e.target.value })} />
          <Input label={t('portalAccount.initialPassword')} type="password" autoComplete="new-password" required value={f.initialPassword}
            onChange={(e) => setF({ ...f, initialPassword: e.target.value })} />
          <fieldset className="grid gap-1.5"><legend className="mb-1 text-sm font-medium text-ink">{t('admin.les')}</legend>
            {les.data?.map((l) => (
              <Checkbox key={l.id} label={`${l.legalEntityCode} – ${l.legalName}`} checked={f.le.includes(l.id)}
                onChange={(e) => setF({ ...f, le: e.target.checked ? [...f.le, l.id] : f.le.filter((x) => x !== l.id) })} />
            ))}
          </fieldset>
          {create.isError && <ErrorState error={create.error} />}
          <div className="flex justify-end gap-2">
            <Button type="button" onClick={() => setOpen(false)}>{t('app.cancel')}</Button>
            <Button variant="primary" type="submit" loading={create.isPending}>{t('admin.save')}</Button>
          </div>
        </form>
      </Dialog>
      {sel && <AssignmentsDialog user={sel} onClose={() => setSel(null)} />}
      <PortalReviewCard />
    </div>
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
        <ul className="mb-4 flex flex-col divide-y divide-line rounded-md border border-line text-sm">
          {list.data.length === 0 && <li className="px-3 py-2 text-ink-muted">{t('app.none')}</li>}
          {list.data.map((a) => (
            <li key={a.id} className="flex flex-wrap items-center gap-2 px-3 py-2">
              <span className="font-mono font-medium">{a.roleCode}</span>
              <Badge size="sm" tone={a.status === 'ACTIVE' ? 'success' : a.status.startsWith('PENDING') ? 'warning' : 'neutral'}>{a.status}</Badge>
              <span className="min-w-0 break-all text-caption text-ink-muted">{a.scopeJson}</span>
              {a.validFrom && <span className="num text-caption text-ink-muted">· {formatDate(a.validFrom)}</span>}
            </li>
          ))}
        </ul>
      )}
      {assign.isSuccess && <p role="status" className="mb-3 rounded-md bg-success-soft p-2 text-sm text-success-fg">{t('admin.assigned', { status: assign.data.status })}</p>}
      <form className="grid gap-3 border-t border-line pt-4" onSubmit={(e) => {
        e.preventDefault();
        assign.mutate({ userId: user.id, roleId: f.roleId, scope: toScope(f.all, f.le), validFrom: f.validFrom });
      }}>
        <Select label={t('admin.role')} required value={f.roleId ? String(f.roleId) : ''} placeholder="" onChange={(e) => setF({ ...f, roleId: Number(e.target.value) })}
          options={(roles.data ?? []).map((r) => ({ value: String(r.id), label: `${r.roleCode} – ${r.roleName}` }))} />
        <Switch checked={f.all} onChange={(v) => setF({ ...f, all: v })} label={t('admin.scopeAll')} />
        {!f.all && (
          <fieldset className="grid gap-1.5"><legend className="sr-only">{t('admin.les')}</legend>
            {les.data?.map((l) => (
              <Checkbox key={l.id} label={l.legalEntityCode} checked={f.le.includes(l.id)}
                onChange={(e) => setF({ ...f, le: e.target.checked ? [...f.le, l.id] : f.le.filter((x) => x !== l.id) })} />
            ))}
          </fieldset>
        )}
        <DatePicker label={t('admin.validFrom')} value={f.validFrom} onChange={(v) => setF({ ...f, validFrom: v })} />
        {assign.isError && <ErrorState error={assign.error} />}
        <div className="flex justify-end">
          <Button variant="primary" type="submit" disabled={!f.roleId || (!f.all && f.le.length === 0)} loading={assign.isPending}>{t('admin.assign')}</Button>
        </div>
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
  const columns: DataColumn<PortalAccountReviewItem>[] = [
    { key: 'userName', header: t('auth.username'), value: (u) => u.userName, cell: (u) => <span className="font-mono">{u.userName}</span> },
    { key: 'fullName', header: t('admin.name'), value: (u) => u.fullName },
    { key: 'type', header: t('admin.type'), value: (u) => u.userType, cell: (u) => t(`admin.userTypes.${u.userType}`, { defaultValue: u.userType }) },
    { key: 'owner', header: t('admin.portalReview.owner'), value: (u) => `#${u.partnerId ?? u.customerId ?? '–'}` },
    { key: 'createdBy', header: t('admin.portalReview.createdBy'), cell: (u) => <>{u.createdByName ?? (u.createdBy ? `#${u.createdBy}` : '–')} · <span className="num">{formatDate(u.createdAt)}</span></> },
    { key: 'lastLogin', header: t('admin.lastLogin'), cell: (u) => <span className="num">{u.lastLoginAt ? formatDateTime(u.lastLoginAt) : t('admin.portalReview.never')}</span> },
    { key: 'idle', header: t('admin.portalReview.idleDays'), numeric: true, cell: (u) => (u.isLocked ? <Badge size="sm" tone="danger">{t('admin.locked')}</Badge> : u.daysSinceLastLogin ?? '–') },
  ];
  return (
    <Card title={t('admin.portalReview.title')} description={t('admin.portalReview.hint')} padding="none">
      <div className="flex flex-wrap items-end gap-2 border-b border-line p-3">
        <Select label={t('admin.type')} hideLabel className="w-56" value={type} onChange={(e) => setType(e.target.value)}
          options={[{ value: '', label: t('admin.portalReview.allTypes') }, ...['CUSTOMER', 'AGENCY', 'VENDOR'].map((x) => ({ value: x, label: t(`admin.userTypes.${x}`, { defaultValue: x }) }))]} />
        {!open && <Button onClick={() => setOpen(true)}>{t('admin.portalReview.load')}</Button>}
      </div>
      {open && (
        <DataTable caption={t('admin.portalReview.title')} columns={columns} rows={q.data ?? []} rowKey={(u) => u.id} loading={q.isPending}
          error={q.isError ? q.error : undefined} />
      )}
    </Card>
  );
}
