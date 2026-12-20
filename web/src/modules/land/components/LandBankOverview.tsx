import { Banknote, Factory, UserRound } from 'lucide-react';
import { useMemo, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Card, DataTable, EmptyState, ErrorState, Loading, type DataColumn } from '../../../design-system';
import { BarChart, PieChart, type CategoryData } from '../../../design-system/charts';
import { formatNumber } from '../../../platform/format';
import { useParcels } from '../api';
import { useCaseLinks, useProjectNames } from '../detailApi';
import { NONE, summarize, toHectares, type Group } from '../landBank';

/**
 * "Quản lý quỹ đất" (land bank overview): totals and groupings of the parcel register by recorded area, land-use purpose, legal status, project
 * and province – computed from GET /land/parcels only. Value, exploitation status and land user are not stored yet: shown as "chưa có dữ liệu"
 * with the change request, never estimated.
 */
export function LandBankOverview() {
  const { t } = useTranslation();
  const list = useParcels({});
  const projects = useProjectNames();
  const cases = useCaseLinks();
  const caseIds = useMemo(() => (cases.can && cases.query.data ? new Set(cases.query.data.flatMap((c) => c.parcels.map((p) => p.parcelId))) : null),
    [cases.can, cases.query.data]);
  const s = useMemo(() => (list.data ? summarize(list.data, caseIds) : null), [list.data, caseIds]);
  if (list.isPending) return <Loading />;
  if (list.isError) return <ErrorState error={list.error} onRetry={() => void list.refetch()} />;
  if (!s || s.count === 0) return <Card><EmptyState title={t('land.bank.emptyTitle')} description={t('land.none')} /></Card>;

  const none = t('land.bank.notRecorded');
  const verified = s.byStatus.find((g) => g.key === 'VERIFIED');
  const disputed = s.byStatus.find((g) => g.key === 'DISPUTED');
  const statusLabel = (k: string) => t(`land.status.${k}`, { defaultValue: k });
  const projectLabel = (k: string) => {
    if (k === NONE) return t('land.bank.noProject');
    const p = projects.byId.get(Number(k));
    return p ? `${p.projectCode} – ${p.projectName}` : t('land.detail.projectId', { id: k });
  };
  const purposeChart: CategoryData = { unit: 'NUMBER', categories: s.byPurpose.slice(0, 10).map((g) => g.key || none),
    series: [{ key: 'area', label: t('land.bank.areaM2'), values: s.byPurpose.slice(0, 10).map((g) => g.areaM2) }] };

  return (
    <div className="flex flex-col gap-6" data-testid="land-bank">
      <div className="grid grid-cols-2 gap-3 lg:grid-cols-4">
        <Kpi label={t('land.bank.parcels')} value={formatNumber(s.count)} />
        <Kpi label={t('land.bank.totalArea')} value={`${formatNumber(s.areaM2)} m²`} sub={t('land.bank.hectares', { n: formatNumber(toHectares(s.areaM2)) })} />
        <Kpi label={t('land.bank.verifiedArea')} value={`${formatNumber(verified?.areaM2 ?? 0)} m²`}
          sub={t('land.bank.parcelsShare', { count: verified?.count ?? 0, n: formatNumber(verified?.count ?? 0), pct: formatNumber(verified?.sharePct ?? 0) })} />
        <Kpi label={t('land.bank.disputedArea')} value={`${formatNumber(disputed?.areaM2 ?? 0)} m²`}
          sub={t('land.bank.parcelsShare', { count: disputed?.count ?? 0, n: formatNumber(disputed?.count ?? 0), pct: formatNumber(disputed?.sharePct ?? 0) })} />
      </div>

      <div className="grid gap-4 lg:grid-cols-2">
        <Card title={t('land.bank.byPurpose')} description={t('land.bank.byPurposeHint')}>
          <div className="h-64"><BarChart data={purposeChart} orientation="HORIZONTAL" title={t('land.bank.byPurpose')} /></div>
        </Card>
        <Card title={t('land.bank.byStatus')} description={t('land.bank.byStatusHint')}>
          <div className="h-64"><PieChart donut unit="NUMBER" title={t('land.bank.byStatus')}
            items={s.byStatus.map((g) => ({ label: statusLabel(g.key), value: g.areaM2 }))} /></div>
        </Card>
      </div>

      <div className="grid gap-4 lg:grid-cols-2">
        <GroupTable title={t('land.bank.byPurpose')} keyHeader={t('land.landUsePurpose')} rows={s.byPurpose} label={(k) => <span className="font-mono">{k || none}</span>} />
        <GroupTable title={t('land.bank.byStatus')} keyHeader={t('land.legalStatus')} rows={s.byStatus} label={statusLabel} />
        <GroupTable title={t('land.bank.byProject')} keyHeader={t('land.project')} rows={s.byProject} label={projectLabel}
          note={!projects.can ? t('land.detail.reasons.permission', { perm: 'prj.project.view' }) : undefined} />
        <GroupTable title={t('land.bank.byProvince')} keyHeader={t('land.detail.province')} rows={s.byProvince} label={(k) => k || none} />
      </div>

      <Card title={t('land.bank.inCases')} description={t('land.bank.inCasesHint')}>
        {s.inCases ? (
          <p className="text-sm text-ink"><span className="num text-title-sm font-semibold">{formatNumber(s.inCases.count)}</span> {t('land.bank.parcelsUnit')} ·{' '}
            <span className="num">{formatNumber(s.inCases.areaM2)} m²</span></p>
        ) : cases.can && cases.query.isPending ? <Loading /> : cases.can && cases.query.isError ? <ErrorState error={cases.query.error} />
          : <p className="text-sm text-ink-muted">{t('land.detail.noData')} – {t('land.detail.reasons.permission', { perm: 'ivm.case.view' })}</p>}
      </Card>

      <section aria-labelledby="land-bank-missing" className="flex flex-col gap-3">
        <h2 id="land-bank-missing" className="text-headline text-ink">{t('land.bank.missingTitle')}</h2>
        <div className="grid gap-4 md:grid-cols-3">
          <Missing icon={<Banknote />} title={t('land.bank.value')} reason={t('land.bank.valueReason')} cr="CR-UI-003b" />
          <Missing icon={<Factory />} title={t('land.bank.exploitation')} reason={t('land.bank.exploitationReason')} cr="CR-UI-003b" />
          <Missing icon={<UserRound />} title={t('land.bank.owner')} reason={t('land.bank.ownerReason')} cr="CR-UI-003" />
        </div>
      </section>
      <p className="text-caption text-ink-muted">{t('land.bank.footnote')}</p>
    </div>
  );
}

function Kpi({ label, value, sub }: { label: string; value: string; sub?: string }) {
  return (
    <section className="flex min-w-0 flex-col gap-1 rounded-lg border border-line bg-surface p-4 shadow-card">
      <h3 className="truncate text-caption font-medium text-ink-muted">{label}</h3>
      <p className="num truncate text-title font-semibold text-ink">{value}</p>
      {sub && <p className="num text-caption text-ink-muted">{sub}</p>}
    </section>
  );
}

function GroupTable({ title, keyHeader, rows, label, note }: { title: string; keyHeader: string; rows: Group[]; label: (k: string) => ReactNode; note?: string }) {
  const { t } = useTranslation();
  const columns: DataColumn<Group>[] = [
    { key: 'key', header: keyHeader, value: (g) => g.key, cell: (g) => label(g.key) },
    { key: 'count', header: t('land.bank.count'), numeric: true, sortable: true, value: (g) => g.count, cell: (g) => formatNumber(g.count) },
    { key: 'area', header: t('land.bank.areaM2'), numeric: true, sortable: true, value: (g) => g.areaM2, cell: (g) => formatNumber(g.areaM2) },
    { key: 'share', header: t('land.bank.share'), numeric: true, value: (g) => g.sharePct, cell: (g) => `${formatNumber(g.sharePct)} %` },
  ];
  return (
    <Card title={title} padding="none" description={note}>
      <DataTable caption={title} columns={columns} rows={rows} rowKey={(g) => g.key || '∅'} density="compact" defaultSort={{ key: 'area', dir: 'desc' }} />
    </Card>
  );
}

function Missing({ icon, title, reason, cr }: { icon: ReactNode; title: string; reason: string; cr: string }) {
  const { t } = useTranslation();
  return (
    <div data-nodata={cr}><Card tone="flat" className="h-full">
      <EmptyState size="sm" icon={icon} title={title}
        description={<><span className="font-medium">{t('land.detail.noData')}</span> – {reason} <span className="whitespace-nowrap">({t('land.bank.cr', { cr })})</span></>} />
    </Card></div>
  );
}
