import { Grid3x3 } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { Card, EmptyState, ErrorState, Loading, PageHeader } from '../../../design-system';
import { formatArea, formatDate, formatNumber } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { useMembers, useProject, useSubdivisionTree, type Subdivision } from '../api';

function SubdivisionRows({ nodes, depth = 0 }: { nodes: Subdivision[]; depth?: number }) {
  return (
    <>
      {nodes.map((s) => (
        <FragmentRow key={s.id} s={s} depth={depth} />
      ))}
    </>
  );
}

function FragmentRow({ s, depth }: { s: Subdivision; depth: number }) {
  return (
    <>
      <tr className="border-t border-line">
        <td className="px-3 py-2" style={{ paddingLeft: `${0.75 + depth * 1.25}rem` }}>
          <span className="font-mono text-xs">{s.subdivisionCode}</span> · {s.subdivisionName}
        </td>
        <td className="px-3 py-2">{s.subdivisionType}</td>
        <td className="px-3 py-2 tabular-nums">{s.floorsAbove ?? '—'}</td>
        <td className="px-3 py-2">{s.salesGateLevel}</td>
        <td className="px-3 py-2">{s.status}</td>
      </tr>
      {s.children && s.children.length > 0 && <SubdivisionRows nodes={s.children} depth={depth + 1} />}
    </>
  );
}

export function ProjectDetailPage() {
  const { t } = useTranslation();
  const id = Number(useParams().id);
  const project = useProject(id);
  const tree = useSubdivisionTree(id);
  const canSeeInventory = useCan('prop.property.view');
  const members = useMembers(id, useCan('prj.project.view'));

  if (project.isPending) return <Loading />;
  if (project.isError) return <ErrorState error={project.error} onRetry={() => void project.refetch()} />;
  const p = project.data;

  return (
    <>
      <PageHeader
        title={p.projectName}
        actions={
          canSeeInventory && (
            <Link to={`/app/inventory/${p.id}`} className="inline-flex items-center gap-2 rounded-md bg-primary px-3 py-1.5 text-sm font-medium text-white hover:bg-primary-dark">
              <Grid3x3 className="h-4 w-4" aria-hidden />
              {t('project.openInventory')}
            </Link>
          )
        }
      >
        <span className="font-mono">{p.projectCode}</span> · {p.projectType} · {p.status}
      </PageHeader>

      <div className="grid gap-4 lg:grid-cols-3">
        <Card title={t('project.name')} className="lg:col-span-1">
          <dl className="grid grid-cols-2 gap-x-3 gap-y-2 text-sm">
            <dt className="text-ink-muted">{t('project.province')}</dt>
            <dd>{p.provinceCode}</dd>
            <dt className="text-ink-muted">{t('project.address')}</dt>
            <dd>{p.address ?? '—'}</dd>
            <dt className="text-ink-muted">{t('project.landArea')}</dt>
            <dd>{formatArea(p.landAreaM2)}</dd>
            <dt className="text-ink-muted">{t('project.plannedUnits')}</dt>
            <dd>{formatNumber(p.plannedUnits)}</dd>
            <dt className="text-ink-muted">{t('project.startDate')}</dt>
            <dd>{formatDate(p.startDate)}</dd>
            <dt className="text-ink-muted">{t('project.handover')}</dt>
            <dd>{formatDate(p.expectedHandoverDate)}</dd>
          </dl>
        </Card>

        <Card title={t('project.phases')} className="lg:col-span-2">
          {p.phases && p.phases.length > 0 ? (
            <ul className="divide-y divide-line text-sm">
              {p.phases.map((ph) => (
                <li key={ph.id} className="flex justify-between py-1.5">
                  <span>
                    <span className="font-mono text-xs">{ph.phaseCode}</span> · {ph.phaseName}
                  </span>
                  <span className="text-ink-muted">
                    {formatDate(ph.plannedStart)} – {formatDate(ph.plannedEnd)} · {ph.status}
                  </span>
                </li>
              ))}
            </ul>
          ) : (
            <EmptyState>{t('project.noPhases')}</EmptyState>
          )}
        </Card>

        <Card title={t('project.subdivisions')} className="lg:col-span-3">
          {tree.isPending ? (
            <Loading />
          ) : tree.isError ? (
            <ErrorState error={tree.error} onRetry={() => void tree.refetch()} />
          ) : tree.data.length === 0 ? (
            <EmptyState>{t('project.noSubdivisions')}</EmptyState>
          ) : (
            <div className="overflow-x-auto">
              <table className="w-full text-sm">
                <thead className="text-left text-ink-muted">
                  <tr>
                    <th className="px-3 py-2 font-medium">{t('project.subdivisions')}</th>
                    <th className="px-3 py-2 font-medium">{t('project.type')}</th>
                    <th className="px-3 py-2 font-medium">{t('project.floors')}</th>
                    <th className="px-3 py-2 font-medium">{t('project.salesGate')}</th>
                    <th className="px-3 py-2 font-medium">{t('project.status')}</th>
                  </tr>
                </thead>
                <tbody>
                  <SubdivisionRows nodes={tree.data} />
                </tbody>
              </table>
            </div>
          )}
        </Card>

        <Card title={t('project.members')} className="lg:col-span-3">
          {members.isPending ? (
            <Loading />
          ) : members.isError ? (
            <ErrorState error={members.error} />
          ) : members.data.length === 0 ? (
            <EmptyState>{t('project.noMembers')}</EmptyState>
          ) : (
            <ul className="divide-y divide-line text-sm">
              {members.data.map((m) => (
                <li key={m.id} className="flex justify-between py-1.5">
                  <span>{t('project.user', { id: m.userId })}</span>
                  <span className="text-ink-muted">
                    {m.projectRole} · {formatDate(m.validFrom)} – {formatDate(m.validTo)}
                  </span>
                </li>
              ))}
            </ul>
          )}
        </Card>
      </div>
    </>
  );
}
