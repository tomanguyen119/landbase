import { lazy, Suspense } from 'react';
import { useTranslation } from 'react-i18next';
import { PageHeader, Skeleton } from '../design-system';
import { DashboardPanel } from '../modules/reporting/DashboardPanel';
import { useUserNames } from '../domain-ui/UserPicker';
import { useAuthStore } from '../platform/auth/authStore';

/** Executive board on top (polish "Điều hành kinh doanh"): the dashboard chosen as home (ADR-077) or the built-in board – lazy, with the charts. */
const ExecutiveBoard = lazy(async () => ({ default: (await import('../modules/reporting/home/ExecutiveBoard')).ExecutiveBoard }));
/** Executive overview (wave 2): KPI row, cash flow, approvals, notifications, land portfolio, projects – same lazy chunk as the charts. */
const ExecutiveOverview = lazy(async () => ({ default: (await import('../modules/reporting/home/ExecutiveOverview')).ExecutiveOverview }));

const today = () => new Intl.DateTimeFormat('vi-VN', { weekday: 'long', day: '2-digit', month: '2-digit', year: 'numeric', timeZone: 'Asia/Ho_Chi_Minh' }).format(new Date());

export function HomePage() {
  const { t } = useTranslation();
  const me = useAuthStore((s) => s.me);
  const perms = me?.permissions ?? [];
  const names = useUserNames(me ? [me.userId] : []);
  // Vietnamese names put the given name last: "Trần Minh Quân" → "Quân"
  const given = me ? names.data?.[me.userId]?.trim().split(/\s+/).pop() : undefined;
  return (
    <>
      <PageHeader eyebrow={<span className="num">{given ? t('home.welcomeName', { name: given }) : t('home.welcome')} · {today()}</span>} title={t('home.title')} description={t('home.description')} />
      <Suspense fallback={<div className="grid grid-cols-1 gap-3 min-[420px]:grid-cols-2 md:grid-cols-3 xl:grid-cols-4">
        {[0, 1, 2, 3].map((i) => <Skeleton key={i} className="h-28" />)}</div>}>
        {perms.includes('rpt.report.view') && <div className="mb-6"><ExecutiveBoard /></div>}
        <ExecutiveOverview />
      </Suspense>
      {perms.includes('rpt.dashboard.view') && <div className="mt-6"><DashboardPanel canViewProjects={perms.includes('prj.project.view')} /></div>}
      <footer className="mt-6 border-t border-line pt-3 text-caption text-ink-muted">
        <p>{t('home.hint')}</p>
        {me && <p className="mt-1 text-footnote text-ink-muted" data-testid="home-signed-in">
          {t('home.signedInAs', { type: t(`home.userType.${me.userType}`, { defaultValue: t('home.userType.OTHER') }) })}</p>}
      </footer>
    </>
  );
}
