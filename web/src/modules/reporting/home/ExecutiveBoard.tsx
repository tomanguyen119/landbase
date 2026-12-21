import { ArrowRight, CalendarRange } from 'lucide-react';
import { useMemo } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { cx, focusRing, Skeleton } from '../../../design-system';
import { formatCategory } from '../../../design-system/charts';
import { useCan } from '../../../platform/permissions/useCan';
import { useHomeDashboard, type DashFilter, type WidgetInput } from '../dashboards/api';
import { HomeDashboard } from '../dashboards/HomeDashboard';
import { PreviewWidget, useLabels } from '../dashboards/widgets';
import { useDatasets, type Filter, type Measure, type Sort } from '../studio';

const pad = (n: number) => String(n).padStart(2, '0');
const isoDate = (d: Date) => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;

/**
 * The board's period: the last 12 CLOSED months (the running month is left out, so "this month vs last month" never compares a part-month with a
 * full one). `to` is the last day of the previous month.
 */
export function closedMonths(today = new Date(), months = 12): { from: string; to: string } {
  const end = new Date(today.getFullYear(), today.getMonth(), 0);
  const start = new Date(end.getFullYear(), end.getMonth() - (months - 1), 1);
  return { from: isoDate(start), to: isoDate(end) };
}

const SIGNED: Filter = { column: 'Status', op: 'in', value: ['SIGNED', 'LIQUIDATED'] };
type BoardWidget = { key: string; dataset: string; input: WidgetInput; dated: boolean };
const widget = (key: string, title: string, type: WidgetInput['type'], dataset: string, dims: string[], measure: Measure,
  visual: WidgetInput['visual'], filters: Filter[] = [], dated = true, sort: Sort[] = []): BoardWidget => ({
  key, dataset, dated,
  input: { title, type, savedReportId: null, x: 0, y: 0, w: 3, h: 2,
    query: { dataset, dimensions: dims, measures: [measure], filters, sort, limit: 1000 },
    visual: { x: dims[0] ?? null, measures: [`${measure.agg}_${measure.column}`], goodWhen: 'UP', ...visual } },
});

/**
 * "Điều hành kinh doanh" – the top of the home (polish executive board, ADR-077 widgets). When the viewer chose a dashboard as home
 * ("Đặt làm trang chủ") that dashboard is shown; otherwise a built-in board of the same widgets. Every number comes from the dashboard preview
 * endpoint (POST /rpt/dashboards/preview), run on the server with the viewer's permissions and scope; a widget whose dataset the viewer may not
 * read is left out, never zeroed.
 */
export function ExecutiveBoard() {
  const can = useCan('rpt.report.view');
  const home = useHomeDashboard(can);
  if (!can) return null;
  if (home.isPending) return <BoardSkeleton />;
  if (home.data?.dashboardId) return <HomeDashboard />;
  return <BuiltInBoard />;
}

function BoardSkeleton() {
  return (
    <div className="grid grid-cols-1 gap-3 min-[420px]:grid-cols-2 xl:grid-cols-4" aria-hidden>
      {[0, 1, 2, 3].map((i) => <Skeleton key={i} className="h-40" />)}
    </div>
  );
}

function BuiltInBoard() {
  const { t } = useTranslation();
  const label = useLabels();
  const datasets = useDatasets();
  const period = useMemo(() => closedMonths(), []);
  const dated: DashFilter = period;
  const kpis = useMemo(() => [
    widget('value', t('home.board.contractValue'), 'KPI', 'CONTRACTS', ['SignedMonth'], { column: 'ContractValueIncVat', agg: 'sum' }, {}, [SIGNED]),
    widget('cash', t('home.board.cashIn'), 'KPI', 'RECEIPTS', ['ReceiptMonth'], { column: 'Amount', agg: 'sum' }, {}),
    widget('debt', t('home.board.outstanding'), 'KPI', 'INSTALLMENTS', [], { column: 'OutstandingAmount', agg: 'sum' }, { goodWhen: 'DOWN' },
      [{ column: 'Status', op: 'in', value: ['DUE', 'OVERDUE', 'PARTIALLY_PAID'] }], false),
    widget('count', t('home.board.contractCount'), 'KPI', 'CONTRACTS', ['SignedMonth'], { column: 'Id', agg: 'count' }, {}, [SIGNED]),
  ], [t]);
  const charts = useMemo(() => [
    widget('trend', t('home.board.contractTrend'), 'LINE', 'CONTRACTS', ['SignedMonth'], { column: 'ContractValueIncVat', agg: 'sum' }, { area: true }, [SIGNED]),
    widget('stock', t('home.board.inventory'), 'PIE', 'INVENTORY', ['SalesStatus'], { column: 'Id', agg: 'count' }, { donut: true }, [], false),
    widget('project', t('home.board.byProject'), 'BAR', 'CONTRACTS', ['ProjectId'], { column: 'ContractValueIncVat', agg: 'sum' }, { orientation: 'HORIZONTAL' },
      [SIGNED], true, [{ key: 'sum_ContractValueIncVat', dir: 'desc' }]),
    widget('receipts', t('home.board.receipts'), 'BAR', 'RECEIPTS', ['ReceiptMonth'], { column: 'Amount', agg: 'sum' }, {}),
  ], [t]);
  const readable = new Set((datasets.data ?? []).map((d) => d.code));
  const show = (w: BoardWidget) => readable.has(w.dataset);
  const visibleKpis = kpis.filter(show);
  const [trend, stock, project, receipts] = charts.map((c) => (show(c) ? c : null));
  if (datasets.isPending) return <BoardSkeleton />;
  if (visibleKpis.length === 0 && !trend && !stock && !project && !receipts) return null;
  const render = (w: BoardWidget) => <PreviewWidget input={w.input} filter={w.dated ? dated : {}} label={label} datasets={datasets.data} />;
  const range = `${formatCategory(period.from.slice(0, 7))} – ${formatCategory(period.to.slice(0, 7))}`;
  return (
    <section aria-labelledby="home-board" data-testid="home-board">
      <div className="mb-3 flex flex-wrap items-center gap-x-3 gap-y-1">
        <h2 id="home-board" className="text-headline tracking-tight text-ink">{t('home.board.title')}</h2>
        <span className="num order-last inline-flex items-center gap-1.5 rounded-full border border-line bg-surface px-2.5 py-0.5 text-caption text-ink-muted sm:order-none"
          title={t('home.board.periodHint')}>
          <CalendarRange className="h-3.5 w-3.5" aria-hidden />{t('home.board.period', { range })}
        </span>
        <Link to="/app/dashboards" className={cx('ml-auto inline-flex shrink-0 items-center gap-1 rounded-md px-2 py-1 text-sm font-medium text-primary-dark transition-colors duration-fast hover:bg-primary-soft', focusRing)}>
          {t('dashboards.open')}<ArrowRight className="h-4 w-4" aria-hidden /></Link>
      </div>
      {visibleKpis.length > 0 && (
        <div className="grid grid-cols-1 gap-3 min-[420px]:grid-cols-2 xl:grid-cols-4">
          {visibleKpis.map((w) => <div key={w.key} className="h-40">{render(w)}</div>)}
        </div>
      )}
      {(trend || stock) && (
        <div className="mt-3 grid gap-3 lg:grid-cols-3">
          {trend && <div className={cx('h-72 min-w-0 sm:h-80', stock && 'lg:col-span-2', !stock && 'lg:col-span-3')}>{render(trend)}</div>}
          {stock && <div className={cx('h-80 min-w-0', !trend && 'lg:col-span-3')}>{render(stock)}</div>}
        </div>
      )}
      {(project || receipts) && (
        <div className="mt-3 grid gap-3 lg:grid-cols-2">
          {project && <div className={cx('h-72 min-w-0 sm:h-80', !receipts && 'lg:col-span-2')}>{render(project)}</div>}
          {receipts && <div className={cx('h-72 min-w-0 sm:h-80', !project && 'lg:col-span-2')}>{render(receipts)}</div>}
        </div>
      )}
    </section>
  );
}
