import { Plus } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Button, EmptyState, ErrorState, Loading, MobileCardList, PageHeader } from '../../../design-system';
import { AdminUnitLabel } from '../../../domain-ui/AdminUnitPicker';
import { CustomFieldFilterBar } from '../../../domain-ui/CustomFieldFilterBar';
import { filterParams, type CustomFieldFilterState } from '../../../domain-ui/customFields';
import { formatDate, formatNumber, codeLabel } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { useProjects } from '../api';
import { ProjectForm } from './ProjectForms';

export function ProjectListPage() {
  const { t } = useTranslation();
  const [search, setSearch] = useState('');
  const canCreate = useCan('prj.project.create');
  const [creating, setCreating] = useState(false);
  const [cf, setCf] = useState<CustomFieldFilterState[]>([]);
  const q = useProjects({ search: search.trim() || undefined, ...filterParams(cf) });

  return (
    <>
      <PageHeader
        title={t('project.list')}
        actions={
          canCreate && (
            <Button variant="primary" onClick={() => setCreating(true)}>
              <Plus className="h-4 w-4" aria-hidden />
              {t('project.create')}
            </Button>
          )
        }
      />
      <div className="mb-3">
        <input
          type="search"
          aria-label={t('project.search')}
          placeholder={t('project.search')}
          value={search}
          onChange={(e) => setSearch(e.target.value)}
          className="w-full max-w-sm rounded-md border border-line-strong bg-surface px-3 py-1.5 text-sm"
        />
      </div>
      <CustomFieldFilterBar entityType="PROJECT" filters={cf} onChange={setCf} />
      {q.isPending ? (
        <Loading />
      ) : q.isError ? (
        <ErrorState error={q.error} onRetry={() => void q.refetch()} />
      ) : q.data.items.length === 0 ? (
        <EmptyState>{t('project.empty')}</EmptyState>
      ) : (
        <div className="lb-table-wrap">
          <MobileCardList items={q.data.items.map((p) => ({
            key: p.id, to: `/app/projects/${p.id}`,
            title: p.projectName,
            subtitle: [p.projectCode, p.provinceName].filter(Boolean).join(' · '),
            trailing: <span className="lb-pill bg-surface-2 text-ink-muted">{t(`bizGaps.projectStatuses.${p.status}`, { defaultValue: p.status })}</span>,
            detail: `${t('project.plannedUnits')}: ${formatNumber(p.plannedUnits)} · ${t('project.handover')}: ${formatDate(p.expectedHandoverDate)}`,
          }))} />
          <table className="hidden md:table w-full text-sm">
            <thead className="bg-surface-2 text-left text-ink-muted">
              <tr>
                <th className="px-3 py-2 font-medium">{t('project.code')}</th>
                <th className="px-3 py-2 font-medium">{t('project.name')}</th>
                <th className="px-3 py-2 font-medium">{t('project.type')}</th>
                <th className="px-3 py-2 font-medium">{t('project.province')}</th>
                <th className="px-3 py-2 text-right font-medium">{t('project.plannedUnits')}</th>
                <th className="px-3 py-2 font-medium">{t('project.handover')}</th>
                <th className="px-3 py-2 font-medium">{t('project.status')}</th>
              </tr>
            </thead>
            <tbody>
              {q.data.items.map((p) => (
                <tr key={p.id} className="border-t border-line hover:bg-surface-2">
                  <td className="px-3 py-2 font-mono text-xs">{p.projectCode}</td>
                  <td className="px-3 py-2">
                    <Link className="text-link hover:underline" to={`/app/projects/${p.id}`}>
                      {p.projectName}
                    </Link>
                  </td>
                  <td className="px-3 py-2">{codeLabel(t, 'project.types', p.projectType)}</td>
                  <td className="px-3 py-2"><AdminUnitLabel code={p.provinceCode} name={p.provinceName} status={p.addressCodeStatus} /></td>
                  <td className="px-3 py-2 text-right tabular-nums">{formatNumber(p.plannedUnits)}</td>
                  <td className="px-3 py-2">{formatDate(p.expectedHandoverDate)}</td>
                  <td className="px-3 py-2"><span className="lb-pill bg-surface-2 text-ink-muted">{codeLabel(t, 'bizGaps.projectStatuses', p.status)}</span></td>
                </tr>
              ))}
            </tbody>
          </table>
          <div className="border-t border-line px-3 py-2 text-xs text-ink-muted">{formatNumber(q.data.total)}</div>
        </div>
      )}
      {creating && <ProjectForm project={null} onClose={() => setCreating(false)} />}
    </>
  );
}
