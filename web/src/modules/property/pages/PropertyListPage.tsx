import { Plus } from 'lucide-react';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Button, EmptyState, ErrorState, Loading, MobileCardList, PageHeader } from '../../../design-system';
import { StatusBadge } from '../../../domain-ui/StatusBadge';
import { useStatusCatalog } from '../../../domain-ui/propertyStatus';
import { formatArea, formatNumber } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { useProjectOptions, useProperties, usePropertyTypeName } from '../api';
import { CustomFieldFilterBar } from '../../../domain-ui/CustomFieldFilterBar';
import { filterParams, type CustomFieldFilterState } from '../../../domain-ui/customFields';
import { PropertyForm } from './PropertyForm';
import { PropertyImportDialog } from './PropertyImportDialog';

const LAST_PROJECT = 'lb.properties.project';
const select = 'rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm';

export function PropertyListPage() {
  const typeName = usePropertyTypeName();
  const { t } = useTranslation();
  // opens on the project last looked at, else the largest one, instead of every project mixed together ('' = all, still one click away)
  const [projectId, setProjectIdState] = useState<string | null>(() => localStorage.getItem(LAST_PROJECT));
  const setProjectId = (v: string) => { setProjectIdState(v); localStorage.setItem(LAST_PROJECT, v); };
  const [salesStatus, setSalesStatus] = useState('');
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const projects = useProjectOptions();
  useEffect(() => {
    if (!projects.data?.length) return;
    if (projectId !== null && (projectId === '' || projects.data.some((p) => String(p.id) === projectId))) return;
    const largest = [...projects.data].sort((a, b) => (b.plannedUnits ?? 0) - (a.plannedUnits ?? 0))[0]!;
    setProjectIdState(String(largest.id));
  }, [projectId, projects.data]);
  const canManage = useCan('prop.property.manage');
  const [creating, setCreating] = useState(false);
  const canImport = useCan('prop.property.import');
  const [importing, setImporting] = useState(false);
  const { data: catalog } = useStatusCatalog();
  const [cf, setCf] = useState<CustomFieldFilterState[]>([]);
  const q = useProperties({ projectId: projectId || undefined, salesStatus: salesStatus || undefined, search: search.trim() || undefined, page, pageSize: 50,
    ...filterParams(cf) }, projectId !== null);
  // the handover column only earns its place once some unit has a handover plan
  const showHandover = !!q.data?.items.some((p) => p.statuses.handover !== 'NOT_PLANNED');
  const area = (p: { netAreaM2: number | null; landAreaM2: number | null }) => (p.netAreaM2 ?? p.landAreaM2);
  const pages = q.data ? Math.max(1, Math.ceil(q.data.total / q.data.pageSize)) : 1;

  return (
    <>
      <PageHeader
        title={t('property.list')}
        actions={
          <>
            {canImport && <Button onClick={() => setImporting(true)}>{t('adminGaps.importButton')}</Button>}
            {canManage && (
              <Button variant="primary" onClick={() => setCreating(true)}>
                <Plus className="h-4 w-4" aria-hidden />
                {t('property.create')}
              </Button>
            )}
          </>
        }
      />
      <div className="mb-3 flex flex-wrap gap-2">
        <select className={select} aria-label={t('property.chooseProject')} value={projectId ?? ''} onChange={(e) => { setProjectId(e.target.value); setPage(1); }}>
          <option value="">{t('property.allProjects')}</option>
          {projects.data?.map((p) => (
            <option key={p.id} value={p.id}>
              {p.projectCode} · {p.projectName}
            </option>
          ))}
        </select>
        <select className={select} aria-label={catalog?.dimensions.find((d) => d.code === 'SALES')?.name ?? 'SALES'} value={salesStatus} onChange={(e) => { setSalesStatus(e.target.value); setPage(1); }}>
          <option value="">{catalog?.dimensions.find((d) => d.code === 'SALES')?.name ?? 'SALES'}</option>
          {catalog?.dimensions.find((d) => d.code === 'SALES')?.statuses.map((s) => (
            <option key={s.code} value={s.code}>
              {s.labelVi}
            </option>
          ))}
        </select>
        <input type="search" className={select} aria-label={t('property.code')} placeholder={t('property.code')} value={search} onChange={(e) => { setSearch(e.target.value); setPage(1); }} />
      </div>
      <CustomFieldFilterBar entityType="PROPERTY" filters={cf} onChange={(f) => { setCf(f); setPage(1); }} />
      {q.isPending || projectId === null ? (
        <Loading />
      ) : q.isError ? (
        <ErrorState error={q.error} onRetry={() => void q.refetch()} />
      ) : q.data.items.length === 0 ? (
        <EmptyState>{t('property.emptyList')}</EmptyState>
      ) : (
        <div className="lb-table-wrap">
          <MobileCardList items={q.data.items.map((p) => ({
            key: p.id, to: `/app/properties/${p.id}`,
            title: p.propertyCode,
            subtitle: [typeName(p.propertyTypeCode), p.floorNo && p.floorNo !== '-' ? `${t('property.floor')} ${p.floorNo}` : null, area(p) ? formatArea(area(p)) : null].filter(Boolean).join(' · '),
            trailing: <StatusBadge dimension="SALES" code={p.statuses.sales} />,
          }))} />
          <table className="hidden w-full text-sm md:table">
            <thead className="bg-surface-2 text-left text-ink-muted">
              <tr>
                <th className="px-3 py-2 font-medium">{t('property.code')}</th>
                <th className="px-3 py-2 font-medium">{t('property.type')}</th>
                <th className="px-3 py-2 font-medium">{t('property.floor')}</th>
                <th className="px-3 py-2 text-right font-medium">{t('property.area')}</th>
                <th className="px-3 py-2 font-medium">{catalog?.dimensions.find((d) => d.code === 'SALES')?.name ?? 'SALES'}</th>
                {showHandover && <th className="px-3 py-2 font-medium">{catalog?.dimensions.find((d) => d.code === 'HANDOVER')?.name ?? 'HANDOVER'}</th>}
              </tr>
            </thead>
            <tbody>
              {q.data.items.map((p) => (
                <tr key={p.id} className="border-t border-line hover:bg-surface-2">
                  <td className="px-3 py-2">
                    <Link className="font-mono text-xs text-link hover:underline" to={`/app/properties/${p.id}`}>
                      {p.propertyCode}
                    </Link>
                  </td>
                  <td className="px-3 py-2">{typeName(p.propertyTypeCode)}</td>
                  <td className="px-3 py-2 tabular-nums">{p.floorNo && p.floorNo !== '-' ? p.floorNo : <span className="text-ink-subtle">—</span>}</td>
                  <td className="px-3 py-2 text-right tabular-nums">
                    {/* low-rise units are sold by land area: show it, marked, when there is no net floor area */}
                    {p.netAreaM2 == null && p.landAreaM2 != null
                      ? <>{formatArea(p.landAreaM2)} <span className="text-xs text-ink-subtle">{t('property.landShort')}</span></>
                      : formatArea(p.netAreaM2)}</td>
                  <td className="px-3 py-2"><StatusBadge dimension="SALES" code={p.statuses.sales} /></td>
                  {showHandover && <td className="px-3 py-2"><StatusBadge dimension="HANDOVER" code={p.statuses.handover} /></td>}
                </tr>
              ))}
            </tbody>
          </table>
          <div className="flex items-center justify-between border-t border-line px-3 py-2 text-xs text-ink-muted">
            <span>{formatNumber(q.data.total)}</span>
            <span className="flex items-center gap-2">
              <Button variant="ghost" disabled={page <= 1} onClick={() => setPage(page - 1)}>‹</Button>
              {page}/{pages}
              <Button variant="ghost" disabled={page >= pages} onClick={() => setPage(page + 1)}>›</Button>
            </span>
          </div>
        </div>
      )}
      {importing && <PropertyImportDialog defaultProjectId={projectId ? Number(projectId) : null} onClose={() => setImporting(false)} />}
      {creating && <PropertyForm property={null} defaultProjectId={projectId ? Number(projectId) : null} onClose={() => setCreating(false)} />}
    </>
  );
}
