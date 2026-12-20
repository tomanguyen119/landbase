import { BarChart3, ChartLine, ChartPie, Gauge, Info, Table2 } from 'lucide-react';
import { useEffect, useMemo, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { ChartFrame } from '../../../design-system/charts';
import { WidgetBody } from '../dashboards/widgets';
import type { LabelFn } from '../dashboards/transform';
import type { StudioResult } from '../studio';
import { chartChoices, keepChart, STUDIO_CHART_TYPES, studioVisual, type StudioChartType } from '../studioChart';

const ICONS: Record<StudioChartType, typeof Table2> = { TABLE: Table2, BAR: BarChart3, LINE: ChartLine, PIE: ChartPie, KPI: Gauge };

/**
 * The studio result as a chart of the shared library (ADR-077 / ADR-084) with a chart-type picker. Types that do not fit the result's shape are
 * disabled (same rules as dashboard widgets). "Bảng" hides the chart; with a chart, the table can be shown or hidden underneath.
 */
export function StudioChart({ result, label, title, table }: { result: StudioResult; label: LabelFn; title: string; table: ReactNode }) {
  const { t } = useTranslation();
  const choices = useMemo(() => chartChoices(result), [result]);
  const unfit = STUDIO_CHART_TYPES.filter((ct) => !choices.includes(ct));
  const [type, setType] = useState<StudioChartType>(() => keepChart(null, result));
  const [showTable, setShowTable] = useState(true);
  useEffect(() => setType((cur) => keepChart(cur, result)), [result]);
  const visual = useMemo(() => studioVisual(type, result), [type, result]);
  const data = useMemo(() => ({ result: { ...result, rows: result.rows.slice(0, 500) }, visual, appliedFilters: [], ignoredFilters: [] }), [result, visual]);
  return (
    <div className="flex flex-col gap-3">
      <div className="flex flex-wrap items-center gap-2">
      <div role="radiogroup" aria-label={t('reportStudio.chartType')} className="inline-flex flex-wrap gap-0.5 rounded-lg border border-line bg-surface-2 p-0.5">
        {/* only the types that fit the result are offered; the others are named in the hint beside the group, not shown as dead buttons */}
        {STUDIO_CHART_TYPES.filter((ct) => choices.includes(ct)).map((ct) => {
          const Icon = ICONS[ct];
          return (
            <button key={ct} type="button" role="radio" aria-checked={type === ct} onClick={() => setType(ct)}
              className={`flex items-center gap-1.5 rounded-md px-2.5 py-1.5 text-xs font-medium transition-colors focus-visible:outline focus-visible:outline-2 focus-visible:outline-teal ${type === ct ? 'bg-surface text-ink shadow-sm ring-1 ring-line' : 'text-ink-muted hover:text-ink'}`}>
              <Icon className="h-3.5 w-3.5" aria-hidden />{t(`reportStudio.chartTypes.${ct}`)}
            </button>
          );
        })}
      </div>
        {unfit.length > 0 && (
          <span className="inline-flex items-center gap-1 text-xs text-ink-subtle" title={t('reportStudio.chartUnfit')} data-testid="chart-unfit">
            <Info className="h-3.5 w-3.5 shrink-0" aria-hidden />{t('reportStudio.chartUnavailable', { list: unfit.map((ct) => t(`reportStudio.chartTypes.${ct}`)).join(', ') })}
          </span>
        )}
        {type !== 'TABLE' && (
          <button type="button" aria-pressed={showTable} onClick={() => setShowTable((v) => !v)}
            className="ml-auto rounded-md px-2.5 py-1.5 text-xs font-medium text-ink-muted transition-colors hover:bg-surface-2 hover:text-ink">
            {showTable ? t('reportStudio.hideTable') : t('reportStudio.showTable')}
          </button>
        )}
      </div>
      {type !== 'TABLE' && result.rows.length > 0 && (
        <div className={type === 'KPI' ? 'h-32 max-w-sm' : 'h-80'} data-testid="studio-chart">
          <ChartFrame>
            <WidgetBody type={type} title={title} data={data} label={label} />
          </ChartFrame>
        </div>
      )}
      {(type === 'TABLE' || showTable) && table}
    </div>
  );
}
