import { Plus, Upload } from 'lucide-react';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import { Button, Card, DataTable, EmptyState, ErrorState, FilterBar, Loading, MobileCardList, PageHeader, Pagination, Select, type DataColumn } from '../../../design-system';
import { useMediaQuery } from '../../../design-system/shell/useMediaQuery';
import { CustomFieldFilterBar } from '../../../domain-ui/CustomFieldFilterBar';
import { filterParams, type CustomFieldFilterState } from '../../../domain-ui/customFields';
import { useStatusCatalog } from '../../../domain-ui/propertyStatus';
import { StatusBadge } from '../../../domain-ui/StatusBadge';
import { formatArea } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { useProjectOptions, useProperties, usePropertyTypeName, type Property } from '../api';
import { ProjectSelect } from '../components/ProjectSelect';
import { PropertyForm } from './PropertyForm';
import { PropertyImportDialog } from './PropertyImportDialog';

const PAGE_SIZE = 50;
const LAST_PROJECT = 'lb.properties.project';

export function PropertyListPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const typeName = usePropertyTypeName();
  const narrow = useMediaQuery('(max-width: 767px)');
  // opens on the project last looked at, else the largest one, instead of every project mixed together ('' = all, still one click away)
  const [projectId, setProjectIdState] = useState<string | null>(() => localStorage.getItem(LAST_PROJECT));
  const setProjectId = (v: string) => { setProjectIdState(v); localStorage.setItem(LAST_PROJECT, v); };
  const projects = useProjectOptions();
  useEffect(() => {
    if (projectId !== null && (projectId === '' || projects.data?.some((p) => String(p.id) === projectId))) return;
    if (projects.isPending) return;
    if (!projects.data?.length) { setProjectIdState(''); return; }   // no project to choose (or none readable): all, as before
    const largest = [...projects.data].sort((a, b) => (b.plannedUnits ?? 0) - (a.plannedUnits ?? 0))[0]!;
    setProjectIdState(String(largest.id));
  }, [projectId, projects.data, projects.isPending]);
  const [salesStatus, setSalesStatus] = useState('');
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const canManage = useCan('prop.property.manage');
  const [creating, setCreating] = useState(false);
  const canImport = useCan('prop.property.import');
  const [importing, setImporting] = useState(false);
  const { data: catalog } = useStatusCatalog();
  const [cf, setCf] = useState<CustomFieldFilterState[]>([]);
  const q = useProperties({ projectId: projectId || undefined, salesStatus: salesStatus || undefined, search: search.trim() || undefined, page, pageSize: PAGE_SIZE,
    ...filterParams(cf) }, projectId !== null);
  const salesDim = catalog?.dimensions.find((d) => d.code === 'SALES');
  const salesName = salesDim?.name ?? 'SALES';
  const handoverName = catalog?.dimensions.find((d) => d.code === 'HANDOVER')?.name ?? 'HANDOVER';
  // the handover column only earns its place once some unit has a handover plan
  const showHandover = !!q.data?.items.some((p) => p.statuses.handover !== 'NOT_PLANNED');
  const area = (p: Property) => p.netAreaM2 ?? p.landAreaM2;

  const columns: DataColumn<Property>[] = [
    {
      key: 'code', header: t('property.code'), width: '10rem',
      cell: (p) => <Link className="num font-mono text-caption font-medium text-link hover:underline" to={`/app/properties/${p.id}`}>{p.propertyCode}</Link>,
    },
    { key: 'type', header: t('property.type'), cell: (p) => typeName(p.propertyTypeCode) },
    { key: 'floor', header: t('property.floor'), cell: (p) => (p.floorNo && p.floorNo !== '-' ? <span className="num">{p.floorNo}</span> : <span className="text-ink-subtle">—</span>) },
    // low-rise units are sold by land area: show it, marked, when there is no net floor area
    { key: 'area', header: t('property.area'), numeric: true, cell: (p) => (p.netAreaM2 == null && p.landAreaM2 != null
      ? <>{formatArea(p.landAreaM2)} <span className="text-caption text-ink-subtle">{t('property.landShort')}</span></>
      : formatArea(p.netAreaM2)) },
    { key: 'sales', header: salesName, cell: (p) => <StatusBadge dimension="SALES" code={p.statuses.sales} /> },
    ...(showHandover ? [{ key: 'handover', header: handoverName, cell: (p: Property) => <StatusBadge dimension="HANDOVER" code={p.statuses.handover} /> }] : []),
  ];

  return (
    <>
      <PageHeader
        title={t('property.list')}
        description={t('property.listDescription')}
        actions={
          <>
            {canImport && <Button icon={<Upload className="h-4 w-4" aria-hidden />} onClick={() => setImporting(true)}>{t('adminGaps.importButton')}</Button>}
            {canManage && <Button variant="primary" icon={<Plus className="h-4 w-4" aria-hidden />} onClick={() => setCreating(true)}>{t('property.create')}</Button>}
          </>
        }
      />
      <FilterBar className="mb-3" search={search} onSearch={(v) => { setSearch(v); setPage(1); }} searchLabel={t('property.code')} resultCount={q.data?.total ?? null}>
        <ProjectSelect value={projectId ?? ''} onChange={(v) => { setProjectId(v); setPage(1); }} className="w-full sm:w-72"
          placeholder={t('property.allProjects')} />
        <Select label={salesName} hideLabel className="w-full sm:w-56" value={salesStatus} placeholder={salesName}
          onChange={(e) => { setSalesStatus(e.target.value); setPage(1); }}
          options={(salesDim?.statuses ?? []).map((s) => ({ value: s.code, label: s.labelVi }))} />
      </FilterBar>
      <CustomFieldFilterBar entityType="PROPERTY" filters={cf} onChange={(f) => { setCf(f); setPage(1); }} />
      <Card padding="none">
        {narrow ? (
          q.isPending || projectId === null ? <Loading /> : q.isError ? <div className="p-4"><ErrorState error={q.error} onRetry={() => void q.refetch()} /></div>
            : q.data.items.length === 0 ? <EmptyState>{t('property.emptyList')}</EmptyState> : (
              // phones (ui-polish): a card per unit – code, type · floor · area, sales status on the right
              <MobileCardList items={q.data.items.map((p) => ({
                key: p.id, to: `/app/properties/${p.id}`,
                title: <span className="num">{p.propertyCode}</span>,
                subtitle: [typeName(p.propertyTypeCode), p.floorNo && p.floorNo !== '-' ? `${t('property.floor')} ${p.floorNo}` : null,
                  area(p) ? formatArea(area(p)) : null].filter(Boolean).join(' · '),
                trailing: <StatusBadge dimension="SALES" code={p.statuses.sales} />,
              }))} />
            )
        ) : <DataTable
          caption={t('property.list')}
          columns={columns}
          rows={q.data?.items ?? []}
          rowKey={(p) => p.id}
          loading={q.isPending || projectId === null}
          error={q.isError ? q.error : undefined}
          onRetry={() => void q.refetch()}
          onRowClick={(p) => navigate(`/app/properties/${p.id}`)}
          rowLabel={(p) => p.propertyCode}
          empty={t('property.emptyList')}
        />}
        {q.data && q.data.total > 0 && (
          <div className="border-t border-line px-3 py-2">
            <Pagination page={page} pageSize={q.data.pageSize || PAGE_SIZE} total={q.data.total} onPageChange={setPage} />
          </div>
        )}
      </Card>
      {importing && <PropertyImportDialog defaultProjectId={projectId ? Number(projectId) : null} onClose={() => setImporting(false)} />}
      {creating && <PropertyForm property={null} defaultProjectId={projectId ? Number(projectId) : null} onClose={() => setCreating(false)} />}
    </>
  );
}
