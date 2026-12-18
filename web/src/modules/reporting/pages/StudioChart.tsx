import { BarChart3, ChartLine, ChartPie, Gauge, Table2 } from 'lucide-react';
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
  const [type, setType] = useState<StudioChartType>(() => keepChart(null, result));
  const [showTable, setShowTable] = useState(true);
  useEffect(() => setType((cur) => keepChart(cur, result)), [result]);
  const visual = useMemo(() => studioVisual(type, result), [type, result]);
  const data = useMemo(() => ({ result: { ...result, rows: result.rows.slice(0, 500) }, visual, appliedFilters: [], ignoredFilters: [] }), [result, visual]);
  return (
    <div className="flex flex-col gap-3">
      <div role="radiogroup" aria-label={t('reportStudio.chartType')} className="flex flex-wrap gap-1">
        {STUDIO_CHART_TYPES.map((ct) => {
          const Icon = ICONS[ct];
          const ok = choices.includes(ct);
          return (
            <button key={ct} type="button" role="radio" aria-checked={type === ct} disabled={!ok} title={ok ? undefined : t('reportStudio.chartUnfit')}
              onClick={() => setType(ct)}
              className={`flex items-center gap-1 rounded border px-2 py-1 text-xs ${type === ct ? 'border-primary bg-primary/10 text-primary' : 'border-line text-ink-muted'} disabled:opacity-40`}>
              <Icon className="h-3.5 w-3.5" aria-hidden />{t(`reportStudio.chartTypes.${ct}`)}
            </button>
          );
        })}
        {type !== 'TABLE' && (
          <button type="button" aria-pressed={showTable} onClick={() => setShowTable((v) => !v)}
            className="ml-auto rounded border border-line px-2 py-1 text-xs text-ink-muted">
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
