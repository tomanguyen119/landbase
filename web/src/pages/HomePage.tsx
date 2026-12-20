import { lazy, Suspense } from 'react';
import { useTranslation } from 'react-i18next';
import { Card, PageHeader } from '../design-system';
import { DashboardPanel } from '../modules/reporting/DashboardPanel';
import { useUserNames } from '../domain-ui/UserPicker';
import { useAuthStore } from '../platform/auth/authStore';

/** The dashboard chosen as home (ADR-077), loaded on demand with the chart library. */
const HomeDashboard = lazy(async () => ({ default: (await import('../modules/reporting/dashboards/HomeDashboard')).HomeDashboard }));

export function HomePage() {
  const { t } = useTranslation();
  const me = useAuthStore((s) => s.me);
  const perms = me?.permissions ?? [];
  const names = useUserNames(me ? [me.userId] : []);
  // Vietnamese names put the given name last: "Trần Minh Quân" → "Quân"
  const given = me ? names.data?.[me.userId]?.trim().split(/\s+/).pop() : undefined;
  return (
    <>
      <PageHeader title={given ? t('home.welcomeName', { name: given }) : t('home.welcome')}>
        <span className="inline-block first-letter:uppercase">{new Intl.DateTimeFormat('vi-VN', { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' }).format(new Date())}</span>
      </PageHeader>
      {perms.includes('rpt.report.view') && <Suspense fallback={null}><HomeDashboard /></Suspense>}
      {perms.includes('rpt.dashboard.view') && <div className="mb-4"><DashboardPanel canViewProjects={perms.includes('prj.project.view')} /></div>}
      <Card>
        <p className="text-sm text-ink-muted">{t('home.hint')}</p>
      </Card>
    </>
  );
}
