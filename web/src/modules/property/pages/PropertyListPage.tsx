import { Plus, Upload } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import { Button, Card, DataTable, FilterBar, PageHeader, Pagination, Select, type DataColumn } from '../../../design-system';
import { CustomFieldFilterBar } from '../../../domain-ui/CustomFieldFilterBar';
import { filterParams, type CustomFieldFilterState } from '../../../domain-ui/customFields';
import { useStatusCatalog } from '../../../domain-ui/propertyStatus';
import { StatusBadge } from '../../../domain-ui/StatusBadge';
import { formatArea } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { useProperties, type Property } from '../api';
import { ProjectSelect } from '../components/ProjectSelect';
import { PropertyForm } from './PropertyForm';
import { PropertyImportDialog } from './PropertyImportDialog';

const PAGE_SIZE = 50;

export function PropertyListPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const [projectId, setProjectId] = useState('');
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
    ...filterParams(cf) });
  const salesDim = catalog?.dimensions.find((d) => d.code === 'SALES');
  const salesName = salesDim?.name ?? 'SALES';
  const handoverName = catalog?.dimensions.find((d) => d.code === 'HANDOVER')?.name ?? 'HANDOVER';

  const columns: DataColumn<Property>[] = [
    {
      key: 'code', header: t('property.code'), width: '10rem',
      cell: (p) => <Link className="num font-mono text-caption font-medium text-primary hover:underline" to={`/app/properties/${p.id}`}>{p.propertyCode}</Link>,
    },
    { key: 'type', header: t('property.type'), cell: (p) => p.propertyTypeCode },
    { key: 'floor', header: t('property.floor'), cell: (p) => <span className="num">{p.floorNo ?? '—'}</span> },
    { key: 'area', header: t('property.netArea'), numeric: true, cell: (p) => formatArea(p.netAreaM2) },
    { key: 'sales', header: salesName, cell: (p) => <StatusBadge dimension="SALES" code={p.statuses.sales} /> },
    { key: 'handover', header: handoverName, cell: (p) => <StatusBadge dimension="HANDOVER" code={p.statuses.handover} /> },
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
        <ProjectSelect value={projectId} onChange={(v) => { setProjectId(v); setPage(1); }} className="w-full sm:w-72" />
        <Select label={salesName} hideLabel className="w-full sm:w-56" value={salesStatus} placeholder={salesName}
          onChange={(e) => { setSalesStatus(e.target.value); setPage(1); }}
          options={(salesDim?.statuses ?? []).map((s) => ({ value: s.code, label: s.labelVi }))} />
      </FilterBar>
      <CustomFieldFilterBar entityType="PROPERTY" filters={cf} onChange={(f) => { setCf(f); setPage(1); }} />
      <Card padding="none">
        <DataTable
          caption={t('property.list')}
          columns={columns}
          rows={q.data?.items ?? []}
          rowKey={(p) => p.id}
          loading={q.isPending}
          error={q.isError ? q.error : undefined}
          onRetry={() => void q.refetch()}
          onRowClick={(p) => navigate(`/app/properties/${p.id}`)}
          rowLabel={(p) => p.propertyCode}
          empty={t('property.emptyList')}
        />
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
