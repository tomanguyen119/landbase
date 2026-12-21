import { Plus } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import { Badge, Button, Card, DataTable, FilterBar, MobileCardList, PageHeader, Pagination, type DataColumn } from '../../../design-system';
import { useMediaQuery } from '../../../design-system/shell/useMediaQuery';
import { AdminUnitLabel } from '../../../domain-ui/AdminUnitPicker';
import { CustomFieldFilterBar } from '../../../domain-ui/CustomFieldFilterBar';
import { filterParams, type CustomFieldFilterState } from '../../../domain-ui/customFields';
import { formatDate, formatNumber, codeLabel } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { useProjects, type Project } from '../api';
import { projectStatusTone } from '../status';
import { ProjectForm } from './ProjectForms';

const PAGE_SIZE = 50;

export function ProjectListPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const canCreate = useCan('prj.project.create');
  const [creating, setCreating] = useState(false);
  const [cf, setCf] = useState<CustomFieldFilterState[]>([]);
  // page is sent only beyond the first page, so the first request stays exactly as before.
  // phones get one card per project instead of a cut-off table (ui-polish 2026-12); never both rendered
  const narrow = useMediaQuery('(max-width: 767px)');
  const q = useProjects({ search: search.trim() || undefined, ...(page > 1 ? { page } : {}), ...filterParams(cf) });

  const columns: DataColumn<Project>[] = [
    { key: 'code', header: t('project.code'), value: (p) => p.projectCode, cell: (p) => <span className="num font-mono text-caption">{p.projectCode}</span>, width: '9rem' },
    {
      key: 'name', header: t('project.name'), value: (p) => p.projectName,
      cell: (p) => <Link className="font-medium text-link underline-offset-2 hover:underline" to={`/app/projects/${p.id}`}>{p.projectName}</Link>,
    },
    { key: 'type', header: t('project.type'), value: (p) => codeLabel(t, 'project.types', p.projectType) },
    { key: 'province', header: t('project.province'), cell: (p) => <AdminUnitLabel code={p.provinceCode} name={p.provinceName} status={p.addressCodeStatus} /> },
    { key: 'units', header: t('project.plannedUnits'), numeric: true, value: (p) => p.plannedUnits, cell: (p) => formatNumber(p.plannedUnits) },
    { key: 'handover', header: t('project.handover'), value: (p) => p.expectedHandoverDate, cell: (p) => <span className="num">{formatDate(p.expectedHandoverDate)}</span> },
    {
      key: 'status', header: t('project.status'),
      cell: (p) => <Badge tone={projectStatusTone(p.status)} dot>{t(`bizGaps.projectStatuses.${p.status}`, { defaultValue: p.status })}</Badge>,
    },
  ];

  return (
    <>
      <PageHeader
        title={t('project.list')}
        description={t('project.listDescription')}
        actions={canCreate && <Button variant="primary" icon={<Plus className="h-4 w-4" aria-hidden />} onClick={() => setCreating(true)}>{t('project.create')}</Button>}
      />
      <FilterBar search={search} onSearch={(v) => { setSearch(v); setPage(1); }} searchLabel={t('project.search')}
        className="mb-3"
        actions={q.data && <span className="num text-caption text-ink-muted" aria-live="polite">{t('project.countLabel', { count: q.data.total, n: formatNumber(q.data.total) })}</span>} />
      <CustomFieldFilterBar entityType="PROJECT" filters={cf} onChange={(f) => { setCf(f); setPage(1); }} />
      <Card padding="none">
        {narrow && q.data && q.data.items.length > 0 ? (
          <MobileCardList items={q.data.items.map((p) => ({
            key: p.id, to: `/app/projects/${p.id}`,
            title: p.projectName,
            subtitle: [p.projectCode, p.provinceName].filter(Boolean).join(' · '),
            trailing: <Badge tone={projectStatusTone(p.status)} dot>{t(`bizGaps.projectStatuses.${p.status}`, { defaultValue: p.status })}</Badge>,
            detail: `${t('project.plannedUnits')}: ${formatNumber(p.plannedUnits)} · ${t('project.handover')}: ${formatDate(p.expectedHandoverDate)}`,
          }))} />
        ) : <DataTable
          caption={t('project.list')}
          columns={columns}
          rows={q.data?.items ?? []}
          rowKey={(p) => p.id}
          loading={q.isPending}
          error={q.isError ? q.error : undefined}
          onRetry={() => void q.refetch()}
          onRowClick={(p) => navigate(`/app/projects/${p.id}`)}
          rowLabel={(p) => `${p.projectCode} – ${p.projectName}`}
          empty={t('project.empty')}
        />}
        {q.data && q.data.total > PAGE_SIZE && (
          <div className="border-t border-line px-3 py-2">
            <Pagination page={page} pageSize={PAGE_SIZE} total={q.data.total} onPageChange={setPage} />
          </div>
        )}
      </Card>
      {creating && <ProjectForm project={null} onClose={() => setCreating(false)} />}
    </>
  );
}
