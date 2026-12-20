import { Link } from 'react-router';
import { useTranslation } from 'react-i18next';
import { useCan } from '../../../platform/permissions/useCan';
import { useDashboard, useHomeDashboard } from './api';
import { DashboardView } from './DashboardView';

/** The dashboard the user chose with "Đặt làm trang chủ", on the overview page (nothing when none is chosen). */
export function HomeDashboard() {
  const { t } = useTranslation();
  const can = useCan('rpt.report.view');
  const home = useHomeDashboard(can);
  const id = home.data?.dashboardId ?? null;
  const d = useDashboard(id);
  if (!can || id === null || !d.data) return null;
  return (
    <section aria-label={d.data.name}>
      <div className="mb-2 flex flex-wrap items-center justify-between gap-2">
        <h2 className="text-headline text-ink">{d.data.name}</h2>
        <Link to={`/app/dashboards/${d.data.id}`} className="rounded-sm text-sm font-medium text-primary-dark underline-offset-2 hover:underline focus-visible:outline focus-visible:outline-2 focus-visible:outline-focus">{t('dashboards.open')}</Link>
      </div>
      <DashboardView dashboard={d.data} />
    </section>
  );
}
