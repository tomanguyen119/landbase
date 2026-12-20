import { lazy, Suspense } from 'react';
import { useTranslation } from 'react-i18next';
import { Card, PageHeader } from '../design-system';
import { DashboardPanel } from '../modules/reporting/DashboardPanel';
import { useAuthStore } from '../platform/auth/authStore';

/** The dashboard chosen as home (ADR-077), loaded on demand with the chart library. */
const HomeDashboard = lazy(async () => ({ default: (await import('../modules/reporting/dashboards/HomeDashboard')).HomeDashboard }));

export function HomePage() {
  const { t } = useTranslation();
  const me = useAuthStore((s) => s.me);
  const perms = me?.permissions ?? [];
  return (
    <>
      <PageHeader title={t('home.welcome')}>
        <span className="inline-block first-letter:uppercase">{new Intl.DateTimeFormat('vi-VN', { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' }).format(new Date())}</span>
      </PageHeader>
      {perms.includes('rpt.report.view') && <Suspense fallback={null}><HomeDashboard /></Suspense>}
      {perms.includes('rpt.dashboard.view') && <div className="mb-4"><DashboardPanel canViewProjects={perms.includes('prj.project.view')} /></div>}
      <Card>
        <p className="text-sm text-ink-muted">{t('home.hint')}</p>
        {me && <p className="mt-2 text-xs text-ink-subtle">#{me.userId} · {me.userType}</p>}
      </Card>
    </>
  );
}
