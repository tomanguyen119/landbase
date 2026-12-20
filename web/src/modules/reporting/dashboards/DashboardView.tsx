import { useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { EmptyState } from '../../../design-system';
import { useCan } from '../../../platform/permissions/useCan';
import { useDatasets } from '../studio';
import type { DashboardDetail } from './api';
import { DashboardGrid } from './DashboardGrid';
import { FilterBar, initialFilter, toDashFilter, type FilterState } from './FilterBar';
import { SavedWidget, shareBase, useLabels } from './widgets';

/** Read-only dashboard: filter bar + grid; every widget fetches its own data as the viewer (also used on the overview page). */
export function DashboardView({ dashboard }: { dashboard: DashboardDetail }) {
  const { t } = useTranslation();
  const qc = useQueryClient();
  const label = useLabels();
  const datasets = useDatasets();
  const canExport = useCan('rpt.report.export');
  const [f, setF] = useState<FilterState>(initialFilter);
  const filter = toDashFilter(f);
  const refreshMs = f.refreshMin > 0 ? f.refreshMin * 60_000 : false;
  const byKey = new Map(dashboard.widgets.map((w) => [String(w.id), w]));
  return (
    <>
      <FilterBar value={f} onChange={setF} onRefresh={() => void qc.invalidateQueries({ queryKey: ['rpt', 'dashboards', 'data', dashboard.id] })} />
      {dashboard.widgets.length === 0 ? <EmptyState>{t('dashboards.noWidgets')}</EmptyState> : (
        <DashboardGrid editing={false} boxes={dashboard.widgets.map((w) => ({ key: String(w.id), x: w.x, y: w.y, w: w.w, h: w.h }))}
          render={(key) => {
            const w = byKey.get(key)!;
            return <SavedWidget dashboardId={dashboard.id} widget={w} filter={filter} refreshMs={refreshMs} label={label} datasets={datasets.data}
              canExport={canExport} base={shareBase(w, dashboard.widgets)} subtitle={w.savedReportName ? t('dashboards.fromReportNamed', { name: w.savedReportName }) : w.datasetName ?? undefined} />;
          }} />
      )}
    </>
  );
}
