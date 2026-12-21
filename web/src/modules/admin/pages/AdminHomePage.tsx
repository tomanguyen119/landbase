import { ShieldCheck } from 'lucide-react';
import { useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { EmptyState, PageHeader, SearchInput } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { useDisabledModules } from '../../../platform/businessModel/api';
import { filterNavigationByModules } from '../../../platform/businessModel/navModules';
import { fold, visibleNavigation, type NavItem } from '../../../shells/internal/navigation';
import { SettingsRow, SettingsSection, type IconTone } from '../components/Settings';

/** Sections of the settings overview: menu entries of the administration group, grouped by purpose (anything new lands in "Khác"). */
export const ADMIN_SECTIONS: ReadonlyArray<{ key: string; tone: IconTone; routes: readonly string[] }> = [
  { key: 'access', tone: 'primary', routes: ['/app/admin/users', '/app/admin/roles', '/app/admin/api-keys'] },
  { key: 'organization', tone: 'map', routes: ['/app/admin/legal-entities', '/app/hr/org', '/app/admin/admin-units'] },
  { key: 'monitoring', tone: 'info', routes: ['/app/admin/audit-log'] },
  { key: 'business', tone: 'warning', routes: ['/app/admin/business-model', '/app/admin/rules', '/app/admin/formulas', '/app/admin/catalogues', '/app/admin/custom-fields'] },
  { key: 'automation', tone: 'success', routes: ['/app/admin/workflows', '/app/admin/automation-rules', '/app/admin/automations', '/app/admin/messaging'] },
  { key: 'ai', tone: 'ai', routes: ['/app/admin/ai'] },
];

const ADMIN_GROUP = 'nav.adminGroup';
const SECURITY_CENTER = '/app/admin/security';

/** The administration entries the user may open, grouped by {@link ADMIN_SECTIONS}; unknown entries go to a last "other" section. */
export function adminSections(permissions: readonly string[], disabledModules: readonly string[] = []): { key: string; tone: IconTone; items: NavItem[] }[] {
  const items = filterNavigationByModules(visibleNavigation(permissions), disabledModules).find((g) => g.label === ADMIN_GROUP)?.items.filter((i) => i.to !== '/app/admin') ?? [];
  const known = new Set(ADMIN_SECTIONS.flatMap((s) => s.routes));
  const out = ADMIN_SECTIONS.map((s) => ({ key: s.key, tone: s.tone, items: s.routes.map((r) => items.find((i) => i.to === r)).filter((i): i is NavItem => !!i) }));
  out.push({ key: 'other', tone: 'neutral', items: items.filter((i) => !known.has(i.to)) });
  return out.filter((s) => s.items.length > 0);
}

/**
 * "Quản trị hệ thống" (/app/admin): a settings-style overview of every administration screen the user may open, grouped by purpose and
 * searchable without accents, plus the Security Center. Only menu entries the user already has appear – nothing new is unlocked here.
 */
export function AdminHomePage() {
  const { t } = useTranslation();
  const permissions = useAuthStore((s) => s.me?.permissions ?? []);
  const disabledModules = useDisabledModules().data?.disabledModules;
  const [q, setQ] = useState('');
  const sections = useMemo(() => adminSections(permissions, disabledModules ?? []), [permissions, disabledModules]);
  const desc = (to: string) => t(`admin.home.desc.${to.replace(/^\/app\//, '').replace(/[/-]/g, '_')}`, { defaultValue: '' });
  const query = fold(q.trim());
  const match = (label: string, extra = '') => !query || fold(`${label} ${extra}`).includes(query);
  const security = match(t('admin.security.title'), t('admin.security.keywords'));
  const shown = sections
    .map((s) => ({ ...s, items: s.items.filter((i) => match(t(i.label), `${i.keywords ?? ''} ${desc(i.to)}`)) }))
    .filter((s) => s.items.length > 0);

  return (
    <div className="mx-auto flex max-w-3xl flex-col gap-6">
      <PageHeader title={t('admin.home.title')} description={t('admin.home.description')}
        toolbar={<SearchInput value={q} onChange={setQ} label={t('admin.home.search')} placeholder={t('admin.home.search')} className="w-full sm:w-80" />} />
      {security && (
        <SettingsSection title={t('admin.home.sections.security')} id="admin-sec-security">
          <SettingsRow icon={ShieldCheck} tone="danger" to={SECURITY_CENTER} title={t('admin.security.title')} description={t('admin.security.short')} />
        </SettingsSection>
      )}
      {shown.map((s) => (
        <SettingsSection key={s.key} title={t(`admin.home.sections.${s.key}`)} id={`admin-sec-${s.key}`}>
          {s.items.map((i) => <SettingsRow key={i.to} icon={i.icon} tone={s.tone} to={i.to} title={t(i.label)} description={desc(i.to) || undefined} />)}
        </SettingsSection>
      ))}
      {!security && shown.length === 0 && <EmptyState title={t('admin.home.noMatch')} />}
    </div>
  );
}
