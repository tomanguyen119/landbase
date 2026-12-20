import { useQuery } from '@tanstack/react-query';
import {
  Activity, BellRing, Fingerprint, KeyRound, KeySquare, Lock, ScrollText, ShieldAlert, ShieldCheck, ShieldHalf, UserCog, UserX,
} from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Badge, ErrorState, PageHeader, Skeleton, type Tone } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { formatDateTime, formatNumber } from '../../../platform/format';
import { http } from '../../../platform/http/client';
import { useCan } from '../../../platform/permissions/useCan';
import type { Role, User } from '../api';
import type { AuditLogItem, Paged } from '../adminGapsApi';
import { isExpired, type ApiClient } from '../apiKeysApi';
import { AdminEyebrow, SettingsRow, SettingsSection } from '../components/Settings';

/** Counts the Security Center shows about internal user accounts – straight from GET /core/users, nothing estimated. */
export function userStats(users: User[]) {
  const internal = users.filter((u) => u.userType === 'INTERNAL');
  return {
    internal: internal.length,
    locked: internal.filter((u) => u.isLocked).length,
    withoutMfa: internal.filter((u) => !u.isLocked && u.mfaEnabled === false).length,
    mfaKnown: internal.some((u) => u.mfaEnabled !== undefined),
    mustChange: internal.filter((u) => !u.isLocked && u.mustChangePassword).length,
    neverSignedIn: internal.filter((u) => !u.isLocked && !u.lastLoginAt).length,
  };
}

/** Counts of partner API keys (GET /core/api-clients): in use, expired but not revoked, revoked. */
export function apiKeyStats(keys: ApiClient[], now: Date = new Date()) {
  const active = keys.filter((k) => k.status === 'ACTIVE');
  return {
    active: active.filter((k) => !isExpired(k, now)).length,
    expired: active.filter((k) => isExpired(k, now)).length,
    revoked: keys.filter((k) => k.status === 'REVOKED').length,
  };
}

const count = (n: number, tone: Tone = 'neutral') => <Badge tone={n > 0 ? tone : 'neutral'}>{formatNumber(n)}</Badge>;
const AUDIT_PREVIEW = { page: 1, pageSize: 8 };

/**
 * Security Center (/app/admin/security): one overview of what the existing APIs already expose – the user's own sign-in protection, and,
 * by permission, user accounts, roles requiring two-step sign-in, partner API keys and the latest activity log entries. Every figure is a
 * count of real records with a link to the screen that manages it; there is no invented score.
 */
export function SecurityCenterPage() {
  const { t } = useTranslation();
  const me = useAuthStore((s) => s.me);
  const canUsers = useCan('core.user.view');
  const canRoles = useCan('core.role.view');
  const canKeys = useCan('core.apiclient.manage');
  const canAudit = useCan('core.audit.view');
  const mfa = useQuery({ queryKey: ['auth', 'mfa'],
    queryFn: ({ signal }) => http.get<{ enabled: boolean; recoveryCodesLeft: number; required?: boolean }>('/auth/mfa', undefined, signal) });
  const pref = useQuery({ queryKey: ['auth', 'preferences'], queryFn: ({ signal }) => http.get<{ notifyByEmail: boolean }>('/auth/preferences', undefined, signal) });
  const users = useQuery({ queryKey: ['admin', 'users'], enabled: canUsers, queryFn: ({ signal }) => http.get<User[]>('/core/users', undefined, signal) });
  const roles = useQuery({ queryKey: ['admin', 'roles'], enabled: canRoles, queryFn: ({ signal }) => http.get<Role[]>('/core/roles', undefined, signal) });
  const keys = useQuery({ queryKey: ['admin', 'apiClients'], enabled: canKeys, queryFn: ({ signal }) => http.get<ApiClient[]>('/core/api-clients', undefined, signal) });
  const audit = useQuery({ queryKey: ['auditLog', AUDIT_PREVIEW], enabled: canAudit,
    queryFn: ({ signal }) => http.get<Paged<AuditLogItem>>('/core/audit-log', AUDIT_PREVIEW, signal) });

  const loading = <Skeleton className="h-4 w-12" />;
  const u = users.data ? userStats(users.data) : null;
  const k = keys.data ? apiKeyStats(keys.data) : null;
  const mfaRoles = roles.data?.filter((r) => r.requiresMfa).length;

  return (
    <div className="mx-auto flex max-w-3xl flex-col gap-6">
      <PageHeader eyebrow={<AdminEyebrow />} title={t('admin.security.title')} description={t('admin.security.description')} />

      <SettingsSection title={t('admin.security.mine')} id="sc-mine">
        <SettingsRow icon={Fingerprint} tone={mfa.data?.enabled ? 'success' : 'warning'} to="/app/security" title={t('mfa.title')}
          description={mfa.data ? (mfa.data.enabled ? t('mfa.recoveryLeft', { n: mfa.data.recoveryCodesLeft }) : mfa.data.required ? t('mfa.requiredByRole') : t('mfa.off'))
            : undefined}
          trailing={mfa.isPending ? loading : mfa.isError ? <Badge tone="danger">{t('admin.security.loadFailed')}</Badge>
            : <Badge tone={mfa.data.enabled ? 'success' : 'warning'} dot>{mfa.data.enabled ? t('admin.security.on') : t('admin.security.off')}</Badge>} />
        <SettingsRow icon={KeyRound} tone="primary" to="/auth/change-password" title={t('auth.changePassword')} description={t('admin.security.passwordHint')} />
        <SettingsRow icon={BellRing} tone="info" to="/app/security" title={t('prefs.notifyByEmail')}
          trailing={pref.isPending ? loading : pref.isError ? <Badge tone="danger">{t('admin.security.loadFailed')}</Badge>
            : <Badge tone={pref.data.notifyByEmail ? 'success' : 'neutral'}>{pref.data.notifyByEmail ? t('admin.security.on') : t('admin.security.off')}</Badge>} />
        {me?.stepUpUntil && new Date(me.stepUpUntil) > new Date() && (
          <SettingsRow icon={ShieldCheck} tone="success" title={t('admin.security.stepUp')} value={formatDateTime(me.stepUpUntil)} />
        )}
      </SettingsSection>

      {canUsers && (
        <SettingsSection title={t('admin.security.accounts')} id="sc-users" footer={t('admin.security.accountsHint')}>
          {users.isError ? <li className="p-3"><ErrorState error={users.error} onRetry={() => void users.refetch()} /></li> : (
            <>
              <SettingsRow icon={UserCog} tone="primary" to="/app/admin/users" title={t('admin.security.internalUsers')} trailing={u ? count(u.internal, 'primary') : loading} />
              <SettingsRow icon={Lock} tone="warning" to="/app/admin/users" title={t('admin.security.locked')} trailing={u ? count(u.locked, 'warning') : loading} />
              {(!u || u.mfaKnown) && (
                <SettingsRow icon={ShieldAlert} tone="danger" to="/app/admin/users" title={t('admin.security.withoutMfa')} trailing={u ? count(u.withoutMfa, 'warning') : loading} />
              )}
              <SettingsRow icon={KeyRound} tone="neutral" to="/app/admin/users" title={t('admin.security.mustChange')} trailing={u ? count(u.mustChange, 'info') : loading} />
              <SettingsRow icon={UserX} tone="neutral" to="/app/admin/users" title={t('admin.security.neverSignedIn')} trailing={u ? count(u.neverSignedIn, 'info') : loading} />
            </>
          )}
        </SettingsSection>
      )}

      {(canRoles || canKeys) && (
        <SettingsSection title={t('admin.security.access')} id="sc-access">
          {canRoles && (
            <SettingsRow icon={ShieldHalf} tone="primary" to="/app/admin/roles" title={t('admin.security.mfaRoles')}
              description={roles.isError ? t('admin.security.loadFailed') : undefined}
              trailing={roles.data ? <span className="num">{t('admin.security.ofTotal', { n: formatNumber(mfaRoles ?? 0), total: formatNumber(roles.data.length) })}</span>
                : roles.isError ? undefined : loading} />
          )}
          {canKeys && (
            <>
              <SettingsRow icon={KeySquare} tone="primary" to="/app/admin/api-keys" title={t('admin.security.keysActive')}
                description={keys.isError ? t('admin.security.loadFailed') : undefined} trailing={k ? count(k.active, 'primary') : keys.isError ? undefined : loading} />
              <SettingsRow icon={KeySquare} tone="warning" to="/app/admin/api-keys" title={t('admin.security.keysExpired')}
                description={t('admin.security.keysExpiredHint')} trailing={k ? count(k.expired, 'warning') : keys.isError ? undefined : loading} />
              <SettingsRow icon={KeySquare} tone="neutral" to="/app/admin/api-keys" title={t('admin.security.keysRevoked')}
                trailing={k ? count(k.revoked) : keys.isError ? undefined : loading} />
            </>
          )}
        </SettingsSection>
      )}

      {canAudit && (
        <section aria-labelledby="sc-audit" className="flex flex-col gap-1.5">
          <div className="flex items-center justify-between gap-2 px-1">
            <h2 id="sc-audit" className="text-caption font-semibold uppercase tracking-wide text-ink-muted">{t('admin.security.recent')}</h2>
            <Link to="/app/admin/audit-log" className="text-caption font-medium text-primary hover:underline">{t('admin.security.openAudit')}</Link>
          </div>
          <ul className="divide-y divide-line overflow-hidden rounded-lg border border-line bg-surface shadow-card">
            {audit.isPending ? <li className="p-4"><Skeleton lines={3} /></li>
              : audit.isError ? <li className="p-3"><ErrorState error={audit.error} onRetry={() => void audit.refetch()} /></li>
                : audit.data.items.length === 0 ? <li className="p-4 text-sm text-ink-muted">{t('adminGaps.auditEmpty')}</li>
                  : audit.data.items.map((r) => (
                    <SettingsRow key={r.id} icon={r.action.includes('DELETE') ? ScrollText : Activity} tone="neutral"
                      title={<><span className="font-mono">{r.action}</span> · <span className="font-mono">{r.entityName}</span>{r.entityId != null && ` #${r.entityId}`}</>}
                      description={`${r.userFullName ?? (r.userId != null ? `#${r.userId}` : t('adminGaps.system'))} · ${formatDateTime(r.createdAt)}`} />
                  ))}
          </ul>
          <p className="px-1 text-caption text-ink-muted">{t('admin.security.recentHint')}</p>
        </section>
      )}
    </div>
  );
}
