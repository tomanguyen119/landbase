import { Grid3x3, Pencil, Plus, RefreshCw, ShieldCheck } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { Button, Card, Dialog, EmptyState, ErrorState, Field, Loading, PageHeader } from '../../../design-system';
import { formatArea, formatDate, formatNumber, codeLabel } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { PHASE_STATUSES, useMembers, useProject, useSavePhase, useSubdivisionTree, type Phase, type Subdivision } from '../api';
import { ProjectForm, SubdivisionForm } from './ProjectForms';
import { ProjectStatusDialog } from './ProjectStatusDialog';
import { projectStatusTargets } from '../status';
import { CustomFieldsSection } from '../../../domain-ui/CustomFieldsSection';
import { AdminUnitLabel } from '../../../domain-ui/AdminUnitPicker';
import { AiContextActions } from '../../../domain-ui/AiContextActions';
import { DateField } from '../../../design-system/DateInput';

type RowActions = { onEdit?: (s: Subdivision) => void; gateLink: boolean };

function SubdivisionRows({ nodes, depth = 0, actions }: { nodes: Subdivision[]; depth?: number; actions: RowActions }) {
  return (
    <>
      {nodes.map((s) => (
        <FragmentRow key={s.id} s={s} depth={depth} actions={actions} />
      ))}
    </>
  );
}

function FragmentRow({ s, depth, actions }: { s: Subdivision; depth: number; actions: RowActions }) {
  const { t } = useTranslation();
  return (
    <>
      <tr className="border-t border-line">
        <td className="px-3 py-2" style={{ paddingLeft: `${0.75 + depth * 1.25}rem` }}>
          <span className="font-mono text-xs">{s.subdivisionCode}</span> · {s.subdivisionName}
        </td>
        <td className="px-3 py-2">{codeLabel(t, 'project.subdivisionTypes', s.subdivisionType)}</td>
        <td className="px-3 py-2 tabular-nums">{s.floorsAbove ?? '—'}</td>
        <td className="px-3 py-2">{codeLabel(t, 'legal.levels', s.salesGateLevel)}</td>
        <td className="px-3 py-2">{codeLabel(t, 'project.subdivisionStatuses', s.status)}</td>
        <td className="whitespace-nowrap px-3 py-2 text-right">
          {actions.gateLink && (
            <Link
              className="inline-flex items-center gap-1 text-link hover:underline"
              to={`/app/sales-gate?projectId=${s.projectId}&subdivisionId=${s.id}`}
            >
              <ShieldCheck className="h-4 w-4" aria-hidden />
              {t('project.salesGate')}
            </Link>
          )}
          {actions.onEdit && (
            <Button className="ml-2" aria-label={t('project.editSubdivision')} onClick={() => actions.onEdit!(s)}>
              <Pencil className="h-4 w-4" aria-hidden />
            </Button>
          )}
        </td>
      </tr>
      {s.children && s.children.length > 0 && <SubdivisionRows nodes={s.children} depth={depth + 1} actions={actions} />}
    </>
  );
}

const flatten = (nodes: Subdivision[]): Subdivision[] => nodes.flatMap((n) => [n, ...flatten(n.children ?? [])]);

export function ProjectDetailPage() {
  const { t } = useTranslation();
  const id = Number(useParams().id);
  const project = useProject(id);
  const tree = useSubdivisionTree(id);
  const canSeeInventory = useCan('prop.property.view');
  const members = useMembers(id, useCan('prj.project.view'));
  const canEdit = useCan('prj.project.update');
  const canStructure = useCan('prj.structure.manage');
  const canGate = useCan('lgl.salesgate.view');
  const canStatus = useCan('prj.project.status.change');
  const [editing, setEditing] = useState(false);
  const [changingStatus, setChangingStatus] = useState(false);
  const [sub, setSub] = useState<Subdivision | 'new' | null>(null);
  const [phase, setPhase] = useState<Phase | 'new' | null>(null);

  if (project.isPending) return <Loading />;
  if (project.isError) return <ErrorState error={project.error} onRetry={() => void project.refetch()} />;
  const p = project.data;

  return (
    <>
      <PageHeader
        title={p.projectName}
        actions={
          <div className="flex flex-wrap gap-2">
            {canEdit && (
              <Button onClick={() => setEditing(true)}>
                <Pencil className="h-4 w-4" aria-hidden />
                {t('project.edit')}
              </Button>
            )}
            {canStatus && projectStatusTargets(p.status).length > 0 && (
              <Button onClick={() => setChangingStatus(true)}>
                <RefreshCw className="h-4 w-4" aria-hidden />
                {t('bizGaps.project.changeStatus')}
              </Button>
            )}
          {canSeeInventory && (
            <Link to={`/app/inventory/${p.id}`} className="inline-flex items-center gap-2 rounded-md bg-primary px-3 py-1.5 text-sm font-medium text-white hover:bg-primary-dark">
              <Grid3x3 className="h-4 w-4" aria-hidden />
              {t('project.openInventory')}
            </Link>
          )}
          </div>
        }
      >
        <span className="font-mono">{p.projectCode}</span> · {t(`project.types.${p.projectType}`, { defaultValue: p.projectType })} · {t(`bizGaps.projectStatuses.${p.status}`, { defaultValue: p.status })}
      </PageHeader>
      <AiContextActions entity={{ type: 'prj.Project', id: p.id, label: `${p.projectCode} – ${p.projectName}` }} />

      <div className="grid gap-4 lg:grid-cols-3">
        <Card title={t('project.name')} className="lg:col-span-1">
          <dl className="grid grid-cols-2 gap-x-3 gap-y-2 text-sm">
            <dt className="text-ink-muted">{t('project.province')}</dt>
            <dd><AdminUnitLabel code={p.provinceCode} name={p.provinceName} status={p.addressCodeStatus} /></dd>
            <dt className="text-ink-muted">{t('project.ward')}</dt>
            <dd><AdminUnitLabel code={p.wardCode} name={p.wardName} status={p.addressCodeStatus} /></dd>
            {p.addressCodeStatus === 'INVALID' && (
              <dd className="col-span-2 text-xs text-danger">{t(`adminUnit.problems.${p.addressCodeProblem ?? 'PROVINCE_UNKNOWN'}`)} {t('adminUnit.fixWhenEditing')}</dd>
            )}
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
                  <span className="flex items-center gap-2 text-ink-muted">
                    {formatDate(ph.plannedStart)} – {formatDate(ph.plannedEnd)} · {t(`project.phaseStatus.${ph.status}`, { defaultValue: ph.status })}
                    {canStructure && <Button onClick={() => setPhase(ph)} aria-label={t('project.editPhase')}><Pencil size={14} /></Button>}
                  </span>
                </li>
              ))}
            </ul>
          ) : (
            <EmptyState>{t('project.noPhases')}</EmptyState>
          )}
          {canStructure && <Button className="mt-2" onClick={() => setPhase('new')}><Plus size={14} /> {t('project.addPhase')}</Button>}
        </Card>

        <Card
          title={t('project.subdivisions')}
          className="lg:col-span-3"
          actions={
            canStructure && (
              <Button onClick={() => setSub('new')}>
                <Plus className="h-4 w-4" aria-hidden />
                {t('project.createSubdivision')}
              </Button>
            )
          }
        >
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
                    <th className="px-3 py-2" />
                  </tr>
                </thead>
                <tbody>
                  <SubdivisionRows nodes={tree.data} actions={{ gateLink: canGate, onEdit: canStructure ? setSub : undefined }} />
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
      <CustomFieldsSection entityType="PROJECT" entityId={p.id} className="mt-4" />
      {editing && <ProjectForm project={p} onClose={() => setEditing(false)} />}
      {changingStatus && <ProjectStatusDialog project={p} onClose={() => setChangingStatus(false)} />}
      {phase !== null && <PhaseForm projectId={p.id} phase={phase === 'new' ? null : phase} onClose={() => setPhase(null)} />}
      {sub !== null && (
        <SubdivisionForm
          projectId={p.id}
          subdivision={sub === 'new' ? null : sub}
          all={flatten(tree.data ?? [])}
          phases={p.phases ?? []}
          onClose={() => setSub(null)}
        />
      )}
    </>
  );
}

function PhaseForm({ projectId, phase, onClose }: { projectId: number; phase: Phase | null; onClose: () => void }) {
  const { t } = useTranslation();
  const m = useSavePhase(projectId);
  const [f, setF] = useState({ phaseCode: phase?.phaseCode ?? '', phaseName: phase?.phaseName ?? '', sortOrder: String(phase?.sortOrder ?? ''),
    plannedStart: phase?.plannedStart ?? '', plannedEnd: phase?.plannedEnd ?? '', status: phase?.status ?? 'PLANNED' });
  return (
    <Dialog open title={phase ? t('project.editPhase') : t('project.addPhase')} onClose={onClose}>
      <form className="grid gap-3" onSubmit={(e) => {
        e.preventDefault();
        m.mutate({ id: phase?.id, body: { phaseCode: f.phaseCode.trim(), phaseName: f.phaseName.trim(), sortOrder: f.sortOrder ? Number(f.sortOrder) : undefined,
          plannedStart: f.plannedStart || null, plannedEnd: f.plannedEnd || null, status: f.status, rowVersion: phase?.rowVersion } }, { onSuccess: onClose });
      }}>
        <Field label={t('project.phaseCode')} required value={f.phaseCode} onChange={(e) => setF({ ...f, phaseCode: e.target.value })} />
        <Field label={t('project.phaseName')} required value={f.phaseName} onChange={(e) => setF({ ...f, phaseName: e.target.value })} />
        <Field label={t('project.sortOrder')} inputMode="numeric" value={f.sortOrder} onChange={(e) => setF({ ...f, sortOrder: e.target.value.replace(/\D/g, '') })} />
        <DateField label={t('project.plannedStart')} value={f.plannedStart} onChange={(e) => setF({ ...f, plannedStart: e.target.value })} />
        <DateField label={t('project.plannedEnd')} value={f.plannedEnd} onChange={(e) => setF({ ...f, plannedEnd: e.target.value })} />
        <label className="grid gap-1 text-sm font-medium">{t('project.status')}
          <select className="rounded border border-line bg-surface px-2 py-1.5" value={f.status} onChange={(e) => setF({ ...f, status: e.target.value })}>
            {PHASE_STATUSES.map((x) => <option key={x} value={x}>{t(`project.phaseStatus.${x}`)}</option>)}
          </select>
        </label>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending}>{t('app.save')}</Button>
        </div>
      </form>
    </Dialog>
  );
}
