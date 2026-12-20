import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useNavigate } from 'react-router';
import { Button, Dialog, ErrorState, Field } from '../../../design-system';
import { AdminUnitPicker } from '../../../domain-ui/AdminUnitPicker';
import { PROJECT_TYPES, SUBDIVISION_TYPES, useSaveProject, useSaveSubdivision, type Phase, type Project, type Subdivision } from '../api';
import { DateField } from '../../../design-system/DateInput';

const select = 'rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm';
const num = (s: string) => (s.trim() === '' ? null : Number(s));
const str = (v: number | null | undefined) => (v === null || v === undefined ? '' : String(v));
const opt = (s: string) => s.trim() || null;

function Actions({ pending, disabled, onClose }: { pending: boolean; disabled: boolean; onClose: () => void }) {
  const { t } = useTranslation();
  return (
    <div className="flex justify-end gap-2">
      <Button type="button" onClick={onClose}>
        {t('app.cancel')}
      </Button>
      <Button type="submit" variant="primary" loading={pending} disabled={disabled}>
        {t('app.save')}
      </Button>
    </div>
  );
}

export function ProjectForm({ project, onClose }: { project: Project | null; onClose: () => void }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const m = useSaveProject();
  const [f, setF] = useState({
    projectCode: project?.projectCode ?? '',
    projectName: project?.projectName ?? '',
    shortName: project?.shortName ?? '',
    projectType: project?.projectType ?? '',
    provinceCode: project?.provinceCode ?? '',
    wardCode: project?.wardCode ?? '',
    address: project?.address ?? '',
    landAreaM2: str(project?.landAreaM2),
    grossFloorAreaM2: str(project?.grossFloorAreaM2),
    plannedUnits: str(project?.plannedUnits),
    startDate: project?.startDate ?? '',
    expectedHandoverDate: project?.expectedHandoverDate ?? '',
    description: project?.description ?? '',
  });
  const set = (k: keyof typeof f) => (e: { target: { value: string } }) => setF({ ...f, [k]: e.target.value });
  const invalid = !f.projectCode.trim() || !f.projectName.trim() || !f.projectType || !f.provinceCode.trim();

  return (
    <Dialog open title={project ? t('project.edit') : t('project.create')} onClose={onClose}>
      <form
        className="flex flex-col gap-3"
        onSubmit={(e) => {
          e.preventDefault();
          if (invalid) return;
          m.mutate(
            {
              id: project?.id,
              body: {
                projectCode: project ? undefined : f.projectCode.trim().toUpperCase(),
                projectName: f.projectName.trim(),
                shortName: opt(f.shortName),
                projectType: f.projectType,
                provinceCode: f.provinceCode.trim(),
                wardCode: opt(f.wardCode),
                address: opt(f.address),
                landAreaM2: num(f.landAreaM2),
                grossFloorAreaM2: num(f.grossFloorAreaM2),
                plannedUnits: num(f.plannedUnits),
                projectDirectorUserId: project?.projectDirectorUserId ?? null,
                startDate: f.startDate || null,
                expectedHandoverDate: f.expectedHandoverDate || null,
                description: opt(f.description),
                rowVersion: project?.rowVersion,
              },
            },
            { onSuccess: (p) => (project ? onClose() : navigate(`/app/projects/${p.id}`)) },
          );
        }}
      >
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label={t('project.code')} required maxLength={50} disabled={!!project} value={f.projectCode} onChange={set('projectCode')} />
          <label className="flex flex-col gap-1 text-sm font-medium">
            {t('project.type')}
            <select className={select} value={f.projectType} required onChange={set('projectType')}>
              <option value="">{t('project.chooseType')}</option>
              {PROJECT_TYPES.map((x) => (
                <option key={x} value={x}>
                  {t(`project.types.${x}`)}
                </option>
              ))}
            </select>
          </label>
          <Field label={t('project.name')} required maxLength={255} value={f.projectName} onChange={set('projectName')} />
          <Field label={t('project.shortName')} maxLength={100} value={f.shortName} onChange={set('shortName')} />
          <AdminUnitPicker required provinceLabel={t('project.province')} communeLabel={t('project.ward')}
            value={{ provinceCode: f.provinceCode, communeCode: f.wardCode }}
            onChange={(v) => setF({ ...f, provinceCode: v.provinceCode, wardCode: v.communeCode })} />
          <Field label={t('project.landArea')} type="number" step="0.01" min="0" value={f.landAreaM2} onChange={set('landAreaM2')} />
          <Field label={t('project.grossFloorArea')} type="number" step="0.01" min="0" value={f.grossFloorAreaM2} onChange={set('grossFloorAreaM2')} />
          <Field label={t('project.plannedUnits')} type="number" min="0" value={f.plannedUnits} onChange={set('plannedUnits')} />
          <DateField label={t('project.startDate')} value={f.startDate} onChange={set('startDate')} />
          <DateField label={t('project.handover')} value={f.expectedHandoverDate} onChange={set('expectedHandoverDate')} />
        </div>
        <Field label={t('project.address')} maxLength={500} value={f.address} onChange={set('address')} />
        <Field label={t('project.description')} maxLength={4000} value={f.description} onChange={set('description')} />
        {m.isError && <ErrorState error={m.error} />}
        <Actions pending={m.isPending} disabled={invalid} onClose={onClose} />
      </form>
    </Dialog>
  );
}

export function SubdivisionForm({
  projectId,
  subdivision,
  all,
  phases,
  onClose,
}: {
  projectId: number;
  subdivision: Subdivision | null;
  all: Subdivision[];
  phases: Phase[];
  onClose: () => void;
}) {
  const { t } = useTranslation();
  const m = useSaveSubdivision(projectId);
  const [f, setF] = useState({
    subdivisionCode: subdivision?.subdivisionCode ?? '',
    subdivisionName: subdivision?.subdivisionName ?? '',
    subdivisionType: subdivision?.subdivisionType ?? '',
    parentSubdivisionId: str(subdivision?.parentSubdivisionId),
    phaseId: str(subdivision?.phaseId),
    floorsAbove: str(subdivision?.floorsAbove),
    floorsBelow: str(subdivision?.floorsBelow),
    landAreaM2: str(subdivision?.landAreaM2),
    sortOrder: str(subdivision?.sortOrder),
    status: subdivision?.status ?? 'ACTIVE',
  });
  const set = (k: keyof typeof f) => (e: { target: { value: string } }) => setF({ ...f, [k]: e.target.value });
  const invalid = !f.subdivisionCode.trim() || !f.subdivisionName.trim() || !f.subdivisionType;

  return (
    <Dialog open title={subdivision ? t('project.editSubdivision') : t('project.createSubdivision')} onClose={onClose}>
      <form
        className="flex flex-col gap-3"
        onSubmit={(e) => {
          e.preventDefault();
          if (invalid) return;
          m.mutate(
            {
              id: subdivision?.id,
              body: {
                subdivisionCode: f.subdivisionCode.trim().toUpperCase(),
                subdivisionName: f.subdivisionName.trim(),
                subdivisionType: f.subdivisionType,
                parentSubdivisionId: f.parentSubdivisionId ? Number(f.parentSubdivisionId) : null,
                phaseId: f.phaseId ? Number(f.phaseId) : null,
                floorsAbove: num(f.floorsAbove),
                floorsBelow: num(f.floorsBelow),
                landAreaM2: num(f.landAreaM2),
                sortOrder: num(f.sortOrder),
                status: f.status,
                rowVersion: subdivision?.rowVersion,
              },
            },
            { onSuccess: onClose },
          );
        }}
      >
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label={t('project.subdivisionCode')} required maxLength={50} value={f.subdivisionCode} onChange={set('subdivisionCode')} />
          <Field label={t('project.subdivisionName')} required maxLength={255} value={f.subdivisionName} onChange={set('subdivisionName')} />
          <label className="flex flex-col gap-1 text-sm font-medium">
            {t('project.type')}
            <select className={select} value={f.subdivisionType} required onChange={set('subdivisionType')}>
              <option value="">{t('project.chooseType')}</option>
              {SUBDIVISION_TYPES.map((x) => (
                <option key={x} value={x}>
                  {t(`project.subdivisionTypes.${x}`)}
                </option>
              ))}
            </select>
          </label>
          <label className="flex flex-col gap-1 text-sm font-medium">
            {t('project.parent')}
            <select className={select} value={f.parentSubdivisionId} onChange={set('parentSubdivisionId')}>
              <option value="">—</option>
              {all
                .filter((s) => s.id !== subdivision?.id)
                .map((s) => (
                  <option key={s.id} value={s.id}>
                    {s.subdivisionCode} · {s.subdivisionName}
                  </option>
                ))}
            </select>
          </label>
          <label className="flex flex-col gap-1 text-sm font-medium">
            {t('project.phase')}
            <select className={select} value={f.phaseId} onChange={set('phaseId')}>
              <option value="">—</option>
              {phases.map((p) => (
                <option key={p.id} value={p.id}>
                  {p.phaseCode} · {p.phaseName}
                </option>
              ))}
            </select>
          </label>
          <label className="flex flex-col gap-1 text-sm font-medium">
            {t('project.status')}
            <select className={select} value={f.status} onChange={set('status')}>
              <option value="ACTIVE">{t('project.subdivisionStatuses.ACTIVE')}</option>
              <option value="INACTIVE">{t('project.subdivisionStatuses.INACTIVE')}</option>
            </select>
          </label>
          <Field label={t('project.floors')} type="number" min="0" value={f.floorsAbove} onChange={set('floorsAbove')} />
          <Field label={t('project.floorsBelow')} type="number" min="0" value={f.floorsBelow} onChange={set('floorsBelow')} />
          <Field label={t('project.landArea')} type="number" step="0.01" min="0" value={f.landAreaM2} onChange={set('landAreaM2')} />
          <Field label={t('project.sortOrder')} type="number" value={f.sortOrder} onChange={set('sortOrder')} />
        </div>
        <p className="text-xs text-ink-muted">{t('project.gateNotEditable')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <Actions pending={m.isPending} disabled={invalid} onClose={onClose} />
      </form>
    </Dialog>
  );
}
