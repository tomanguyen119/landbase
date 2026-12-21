import { AlertTriangle, ArrowRight, Bell, CheckSquare } from 'lucide-react';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import {
  Badge, ChartCard, chartCardCls, ChartCardHeader, cx, DashboardWidget, EmptyState, ErrorState, focusRing, NotificationItem, Skeleton,
} from '../../../design-system';
import { BarChart, ChartFrame, formatCompact, PieChart, TableWidget, type CategoryData } from '../../../design-system/charts';
import { formatArea, formatDate, formatNumber, formatVnd } from '../../../platform/format';
import { useAuthStore } from '../../../platform/auth/authStore';
import { useBizConfig } from '../../../platform/businessModel/api';
import type { BizEnterpriseType } from '../../../platform/businessModel/navModules';
import { useCan } from '../../../platform/permissions/useCan';
import { formatKpi, useCashFlow, useDashboard, useProjectOptions, type Kpi } from '../api';
import { TargetBadge } from '../targets/TargetBadge';
import {
  countByStatus, foldBuckets, sumGates, summarizeParcels, useActiveAssetCount, useApprovalInbox, useLegalRiskSummary, useMaintenanceTicketCount,
  useNotificationsPreview, useParcelPortfolio,
} from './api';
import { DEFAULT_KPIS, homeKpiSet, homeProfile, type HomeExtra, type HomeKpiSet } from './homeKpis';

/** The headline metrics of the KPI dictionary shown first (ADR-025 codes) for the default set; each appears only when the server returns it. */
export const HOME_KPIS = DEFAULT_KPIS;
const HA = 10_000;

/** A link styled as a quiet text action in a card header. */
function MoreLink({ to, children }: { to: string; children: ReactNode }) {
  return (
    <Link to={to} className={cx('inline-flex items-center gap-1 rounded-sm px-1 text-caption font-medium text-primary-dark hover:underline', focusRing)}>
      {children}<ArrowRight className="h-3.5 w-3.5" aria-hidden />
    </Link>
  );
}

function SectionTitle({ children, id }: { children: ReactNode; id: string }) {
  return <h2 id={id} className="mb-2 text-headline text-ink">{children}</h2>;
}

/**
 * Executive home (wave 2, Agent 06): KPI row, cash flow, approvals waiting, unread notifications, land portfolio and projects by status.
 * Every block reads an existing endpoint with the viewer's permissions and scope, and is hidden without its permission (never zeroed);
 * a value the server does not provide (land-bank value) shows an honest empty state (CR-UI-017).
 */
export function ExecutiveOverview() {
  const { t } = useTranslation();
  const canDash = useCan('rpt.dashboard.view');
  const canLand = useCan('land.parcel.view');
  const canProjects = useCan('prj.project.view');
  return (
    <div className="flex flex-col">
      <KpiRow canDash={canDash} />
      <div className="mt-4 grid gap-4 lg:grid-cols-3 lg:items-start">
        {canDash && <div className="min-w-0 lg:col-span-2"><CashFlowCard /></div>}
        <div className={cx('flex min-w-0 flex-col gap-4', !canDash && 'lg:col-span-3 lg:grid lg:grid-cols-2')}>
          <ApprovalsCard />
          <NotificationsCard />
        </div>
      </div>
      {canLand && (
        <section aria-labelledby="home-land" className="mt-6">
          <SectionTitle id="home-land">{t('home.land.title')}</SectionTitle>
          <LandPortfolio />
        </section>
      )}
      {canProjects && (
        <section aria-labelledby="home-projects" className="mt-6">
          <SectionTitle id="home-projects">{t('home.projects.title')}</SectionTitle>
          <ProjectsByStatus />
        </section>
      )}
    </div>
  );
}

function KpiTile({ k }: { k: Kpi }) {
  const { t } = useTranslation();
  const vnd = k.unit === 'VND';
  return (
    <DashboardWidget title={<span title={k.definition}>{k.name}</span>} subtitle={t(`rpt.time.${k.timeKind}`)}
      value={<span title={vnd ? formatVnd(k.value) : undefined}>{vnd ? formatCompact(k.value, 'VND', true) : formatKpi(k)}</span>}>
      <TargetBadge target={k.target} unit={vnd ? 'VND' : 'NUMBER'} />
    </DashboardWidget>
  );
}

/**
 * LD-055: which KPI set the home shows. The primary enterprise type is read from GET /core/business-model, which needs core.bizconfig.view;
 * a viewer without it (or while the profile is not set up) gets the default set – the type is never guessed. `set` is null while loading.
 */
export function useHomeKpiSet(): { set: HomeKpiSet | null; primary: BizEnterpriseType | null } {
  const perms = useAuthStore((s) => s.me?.permissions);
  const canBiz = useCan('core.bizconfig.view');
  const cfg = useBizConfig(canBiz);
  const can = (p: string) => !!perms?.includes(p);
  if (canBiz && cfg.isPending) return { set: null, primary: null };
  const primary = (canBiz && cfg.data?.primaryEnterpriseType) || null;
  return { set: homeKpiSet(homeProfile(primary), can), primary };
}

/**
 * First row: the KPI set of the tenant's business model (LD-055, current month as the KPI board defaults), then the extra tiles of that set.
 * Dashboard KPIs keep the set's order and appear only when the server returns them for this viewer. No delta: the APIs give none.
 */
function KpiRow({ canDash }: { canDash: boolean }) {
  const { t } = useTranslation();
  const { set, primary } = useHomeKpiSet();
  const codes = set?.kpis ?? [];
  const q = useDashboard({}, canDash && codes.length > 0);
  const kpis = codes.map((c) => q.data?.kpis.find((k) => k.code === c)).filter((k): k is Kpi => !!k);
  const showDash = canDash && codes.length > 0;
  if (set && !showDash && set.extras.length === 0) return null;
  if (!set && !canDash) return null;
  return (
    <section aria-labelledby="home-kpis">
      <div className="mb-2 flex flex-wrap items-baseline gap-x-3 gap-y-1">
        <h2 id="home-kpis" className="text-headline text-ink">{t('home.kpis')}</h2>
        {primary && <span className="text-caption text-ink-muted" data-testid="home-kpi-profile">{t('home.kpiSet.byType', { type: t(`processes.enterprise.${primary}`, { defaultValue: primary }) })}</span>}
      </div>
      <div className="grid grid-cols-2 gap-3 md:grid-cols-3 xl:grid-cols-4">
        {(!set || (showDash && q.isPending)) && (set ? codes : DEFAULT_KPIS).map((c) => <DashboardWidget key={c} title={<Skeleton className="h-4 w-32" />} loading />)}
        {showDash && q.isError && <div className="col-span-full"><ErrorState error={q.error} onRetry={() => void q.refetch()} /></div>}
        {showDash && kpis.map((k) => <KpiTile key={k.code} k={k} />)}
        {set?.extras.map((e) => <ExtraTiles key={e} extra={e} />)}
      </div>
      {showDash && q.data && (
        <p className="num mt-2 text-footnote text-ink-muted">{t('rpt.period', { from: formatDate(q.data.from), to: formatDate(q.data.to), asOf: formatDate(q.data.asOf) })}</p>
      )}
    </section>
  );
}

function ExtraTiles({ extra }: { extra: HomeExtra }) {
  switch (extra) {
    case 'LAND': return <LandTiles />;
    case 'LEGAL_GATE': return <LegalGateTiles />;
    case 'COMMISSION': return <CommissionTile />;
    case 'ASSETS': return <AssetTile />;
    case 'MAINTENANCE': return <MaintenanceTiles />;
  }
}

/** Parcel count, total area and the honest empty land-bank value (the default set, unchanged). */
function LandTiles() {
  const { t } = useTranslation();
  const parcels = useParcelPortfolio(true);
  const sum = parcels.data ? summarizeParcels(parcels.data) : null;
  return (
    <>
      <DashboardWidget title={t('home.land.parcelCount')} subtitle={t('home.land.asOfNow')} loading={parcels.isPending} error={parcels.error}
        onRetry={() => void parcels.refetch()} value={sum ? formatNumber(sum.count) : undefined} />
      <DashboardWidget title={t('home.land.totalArea')} subtitle={t('home.land.asOfNow')} loading={parcels.isPending} error={parcels.error}
        onRetry={() => void parcels.refetch()}
        value={sum ? <span title={formatArea(sum.totalArea)}>{t('home.land.hectares', { v: formatNumber(Math.round((sum.totalArea / HA) * 100) / 100) })}</span> : undefined} />
      <DashboardWidget className="col-span-2 md:col-span-1" title={t('home.land.bankValue')} subtitle={t('home.land.bankValueSource')}>
        <p className="text-caption text-ink-muted" data-testid="land-value-empty">{t('home.land.bankValueEmpty')}</p>
      </DashboardWidget>
    </>
  );
}

/** Legal gate status from the legal risk dashboard (same request as its page): gates open, gates open above the dossier, high risks. */
function LegalGateTiles() {
  const { t } = useTranslation();
  const q = useLegalRiskSummary(true);
  const g = q.data ? sumGates(q.data.projects) : null;
  const state = { loading: q.isPending, error: q.error, onRetry: () => void q.refetch() };
  const sub = t('home.kpiSet.legalSource');
  const more = <MoreLink to="/app/legal-risk">{t('home.details')}</MoreLink>;
  return (
    <>
      <DashboardWidget {...state} title={t('legal.risk.gatesOpen')} subtitle={sub} value={g ? formatNumber(g.open) : undefined} />
      <DashboardWidget {...state} title={t('legal.risk.gatesAbove')} subtitle={sub} value={g ? formatNumber(g.aboveDossier) : undefined} />
      <DashboardWidget {...state} title={t('legal.risk.high')} subtitle={sub} actions={more} value={q.data ? formatNumber(q.data.high) : undefined} />
    </>
  );
}

/** AGY_COMMISSION_PAYABLE (07, phase E4) has no endpoint yet: say so and link to the commission ledger instead of showing a number. */
function CommissionTile() {
  const { t } = useTranslation();
  return (
    <DashboardWidget className="col-span-2 md:col-span-1" title={t('home.kpiSet.commission')} subtitle={t('home.land.bankValueSource')}
      actions={<MoreLink to="/app/agency-commission">{t('home.details')}</MoreLink>}>
      <p className="text-caption text-ink-muted" data-testid="commission-empty">{t('home.kpiSet.commissionEmpty')}</p>
    </DashboardWidget>
  );
}

/** Assets in use – the asset register's own total. */
function AssetTile() {
  const { t } = useTranslation();
  const q = useActiveAssetCount(true);
  return (
    <DashboardWidget title={t('home.kpiSet.assetsActive')} subtitle={t('home.kpiSet.assetSource')} loading={q.isPending} error={q.error}
      onRetry={() => void q.refetch()} actions={<MoreLink to="/app/ast/assets">{t('home.details')}</MoreLink>}
      value={q.data !== undefined ? formatNumber(q.data) : undefined} />
  );
}

/** Maintenance requests (customer-service tickets of category MAINTENANCE): new, and open past their deadline. Server totals. */
function MaintenanceTiles() {
  const { t } = useTranslation();
  const fresh = useMaintenanceTicketCount({ status: 'NEW' }, true);
  const late = useMaintenanceTicketCount({ overdue: true }, true);
  const sub = t('home.kpiSet.ticketSource');
  return (
    <>
      <DashboardWidget title={t('home.kpiSet.maintenanceNew')} subtitle={sub} loading={fresh.isPending} error={fresh.error} onRetry={() => void fresh.refetch()}
        value={fresh.data !== undefined ? formatNumber(fresh.data) : undefined} />
      <DashboardWidget title={t('home.kpiSet.maintenanceOverdue')} subtitle={sub} loading={late.isPending} error={late.error} onRetry={() => void late.refetch()}
        actions={<MoreLink to="/app/tickets">{t('home.details')}</MoreLink>} value={late.data !== undefined ? formatNumber(late.data) : undefined} />
    </>
  );
}

/** Next six months of expected inflow vs committed outflow (GET /rpt/cash-flow, ADR-052); a side the viewer may not see is left out. */
function CashFlowCard() {
  const { t } = useTranslation();
  const cf = useCashFlow({ months: 6 });
  const d = cf.data;
  const series = d ? [
    ...(d.inflowVisible ? [{ key: 'in', label: t('cashFlow.inflow'), values: d.months.map((m) => m.expectedInflow) }] : []),
    ...(d.outflowVisible ? [{ key: 'out', label: t('cashFlow.outflow'), values: d.months.map((m) => m.committedOutflow) }] : []),
  ] : [];
  const data: CategoryData = { categories: d?.months.map((m) => m.month) ?? [], series, unit: 'VND' };
  const empty = !!d && (series.length === 0 || d.months.length === 0);
  return (
    <ChartCard title={t('home.cashFlow.title')} subtitle={d ? t('home.cashFlow.subtitle', { asOf: formatDate(d.asOf) }) : undefined}
      actions={<MoreLink to="/app/cash-flow">{t('home.details')}</MoreLink>} bodyClassName="h-64 lg:h-80"
      table={d && !empty ? (
        <TableWidget caption={t('home.cashFlow.title')} columns={[{ key: 'm', label: t('cashFlow.month') },
          ...series.map((s) => ({ key: s.key, label: s.label, numeric: true, unit: 'VND' as const }))]}
          rows={d.months.map((m, i) => [m.month, ...series.map((s) => s.values[i])])} />
      ) : undefined}>
      <ChartFrame loading={cf.isPending} error={cf.error} onRetry={() => void cf.refetch()} empty={empty}>
        <BarChart data={data} title={t('home.cashFlow.title')} />
      </ChartFrame>
    </ChartCard>
  );
}

/** First five tasks of the approval inbox; the count is the server's total. */
function ApprovalsCard() {
  const { t } = useTranslation();
  const q = useApprovalInbox();
  return (
    <section className={chartCardCls} aria-labelledby="home-approvals">
      <ChartCardHeader title={<span id="home-approvals" className="inline-flex items-center gap-1.5"><CheckSquare className="h-4 w-4 text-ink-muted" aria-hidden />
        {t('home.approvals.title')}{q.data && <Badge tone={q.data.total > 0 ? 'primary' : 'neutral'} size="sm">{formatNumber(q.data.total)}</Badge>}</span>}
        actions={<MoreLink to="/app/approvals">{t('home.approvals.open')}</MoreLink>} />
      <div className="px-2 pb-2">
        {q.isPending ? <Skeleton lines={3} className="m-2" /> : q.isError ? <div className="p-2"><ErrorState error={q.error} onRetry={() => void q.refetch()} /></div>
          : q.data.items.length === 0 ? <EmptyState size="sm" icon={<CheckSquare />}>{t('home.approvals.none')}</EmptyState> : (
            <ul className="flex flex-col">
              {q.data.items.map((it) => (
                <li key={it.taskId}>
                  <Link to="/app/approvals" className={cx('flex items-start gap-3 rounded-md p-2 hover:bg-surface-2', focusRing)}>
                    <span className="min-w-0 flex-1">
                      <span className="block truncate text-sm text-ink">{it.title}</span>
                      <span className="block truncate text-caption text-ink-muted">{[it.documentNo, it.stepName].filter(Boolean).join(' · ')}</span>
                    </span>
                    <span className="flex shrink-0 flex-col items-end gap-0.5">
                      {it.amount !== null && <span className="num text-caption text-ink">{formatCompact(it.amount, 'VND', true)}</span>}
                      {it.isOverdue ? <Badge tone="danger" size="sm" icon={<AlertTriangle />}>{t('home.approvals.overdue')}</Badge>
                        : it.dueAt ? <span className="num text-footnote text-ink-subtle">{t('home.approvals.due', { at: formatDate(it.dueAt) })}</span> : null}
                    </span>
                  </Link>
                </li>
              ))}
            </ul>
          )}
      </div>
    </section>
  );
}

/** Unread notifications (the bell's list, newest first – opening and marking read stays in the bell). */
function NotificationsCard() {
  const { t } = useTranslation();
  const q = useNotificationsPreview();
  const unread = (q.data?.items ?? []).filter((n) => !n.readAt).slice(0, 4);
  return (
    <section className={chartCardCls} aria-labelledby="home-alerts">
      <ChartCardHeader title={<span id="home-alerts" className="inline-flex items-center gap-1.5"><Bell className="h-4 w-4 text-ink-muted" aria-hidden />
        {t('home.alerts.title')}{q.data && q.data.unread > 0 && <Badge tone="warning" size="sm">{formatNumber(q.data.unread)}</Badge>}</span>} />
      <div className="px-2 pb-2">
        {q.isPending ? <Skeleton lines={3} className="m-2" /> : q.isError ? <div className="p-2"><ErrorState error={q.error} onRetry={() => void q.refetch()} /></div>
          : unread.length === 0 ? <EmptyState size="sm" icon={<Bell />}>{t('home.alerts.none')}</EmptyState> : (
            <ul className="flex flex-col">
              {unread.map((n) => <li key={n.id}><NotificationItem title={n.title} body={n.body} at={n.createdAt} unread tone="warning" icon={<Bell />} /></li>)}
            </ul>
          )}
      </div>
      {q.data && q.data.unread > 0 && <p className="border-t border-line px-4 py-2 text-caption text-ink-muted">{t('home.alerts.hint')}</p>}
    </section>
  );
}

/** Land portfolio from the parcel register: area by legal status (donut) and by province (bars). Sums of stored areas only; no CRS involved. */
function LandPortfolio() {
  const { t } = useTranslation();
  const q = useParcelPortfolio(true);
  const sum = q.data ? summarizeParcels(q.data) : null;
  const statusLabel = (k: string) => t(`land.status.${k}`, { defaultValue: k });
  const provinces = sum ? foldBuckets(sum.byProvince, 8, t('home.land.otherProvinces')) : [];
  const state = { loading: q.isPending, error: q.error, onRetry: () => void q.refetch(), empty: !!sum && sum.count === 0 };
  const asOf = t('home.land.source');
  return (
    <div className="grid gap-4 lg:grid-cols-2">
      <ChartCard title={t('home.land.byLegalStatus')} subtitle={asOf} actions={<MoreLink to="/app/land/parcels">{t('home.land.open')}</MoreLink>}
        table={sum && sum.count > 0 ? (
          <TableWidget caption={t('home.land.byLegalStatus')} columns={[{ key: 's', label: t('land.legalStatus') },
            { key: 'n', label: t('home.land.parcels'), numeric: true }, { key: 'a', label: t('land.areaM2'), numeric: true }]}
            rows={sum.byLegalStatus.map((b) => [statusLabel(b.key), b.count, b.area])} />
        ) : undefined}>
        <ChartFrame {...state}>
          {sum && <PieChart donut title={t('home.land.byLegalStatus')} unit="NUMBER" items={sum.byLegalStatus.map((b) => ({ label: statusLabel(b.key), value: b.area }))} />}
        </ChartFrame>
      </ChartCard>
      <ChartCard title={t('home.land.byProvince')} subtitle={asOf}
        table={sum && sum.count > 0 ? (
          <TableWidget caption={t('home.land.byProvince')} columns={[{ key: 'p', label: t('land.province') },
            { key: 'n', label: t('home.land.parcels'), numeric: true }, { key: 'a', label: t('land.areaM2'), numeric: true }]}
            rows={provinces.map((b) => [b.key, b.count, b.area])} />
        ) : undefined}>
        <ChartFrame {...state}>
          {sum && <BarChart orientation="HORIZONTAL" title={t('home.land.byProvince')}
            data={{ categories: provinces.map((b) => b.key), unit: 'NUMBER', series: [{ key: 'area', label: t('land.areaM2'), values: provinces.map((b) => b.area) }] }} />}
        </ChartFrame>
      </ChartCard>
    </div>
  );
}

/** Projects per lifecycle status (first 200 projects of GET /prj/projects, the same list as the project pickers). */
function ProjectsByStatus() {
  const { t } = useTranslation();
  const q = useProjectOptions(true);
  const items = q.data?.items ?? [];
  const rows = countByStatus(items);
  const total = q.data?.total;
  const partial = total !== undefined && total > items.length;
  const label = (s: string) => t(`bizGaps.projectStatuses.${s}`, { defaultValue: s });
  return (
    <ChartCard title={t('home.projects.byStatus')} bodyClassName="h-56"
      subtitle={q.data ? (partial ? t('home.projects.partial', { n: formatNumber(items.length), total: formatNumber(total) })
        : t('home.projects.count', { n: formatNumber(items.length) })) : undefined}
      actions={<MoreLink to="/app/projects">{t('home.projects.open')}</MoreLink>}
      table={rows.length > 0 ? (
        <TableWidget caption={t('home.projects.byStatus')} columns={[{ key: 's', label: t('home.projects.status') }, { key: 'n', label: t('home.projects.projects'), numeric: true }]}
          rows={rows.map((r) => [label(r.status), r.count])} />
      ) : undefined}>
      <ChartFrame loading={q.isPending} error={q.error} onRetry={() => void q.refetch()} empty={!!q.data && rows.length === 0}>
        <BarChart orientation="HORIZONTAL" title={t('home.projects.byStatus')}
          data={{ categories: rows.map((r) => label(r.status)), unit: 'NUMBER', series: [{ key: 'n', label: t('home.projects.projects'), values: rows.map((r) => r.count) }] }} />
      </ChartFrame>
    </ChartCard>
  );
}

