import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useNavigate } from 'react-router';
import { Button, DatePicker, Dialog, ErrorState, Input, Select, Textarea, useToast } from '../../../design-system';
import { AdminUnitPicker } from '../../../domain-ui/AdminUnitPicker';
import {
  PHASE_STATUSES, PROJECT_TYPES, SUBDIVISION_TYPES, useSavePhase, useSaveProject, useSaveSubdivision, type Phase, type Project, type Subdivision,
} from '../api';

const num = (s: string) => (s.trim() === '' ? null : Number(s));
const str = (v: number | null | undefined) => (v === null || v === undefined ? '' : String(v));
const opt = (s: string) => s.trim() || null;

function Actions({ pending, disabled, onClose }: { pending: boolean; disabled: boolean; onClose: () => void }) {
  const { t } = useTranslation();
  return (
    <div className="flex flex-wrap justify-end gap-2 border-t border-line pt-3">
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
  const toast = useToast();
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
    <Dialog open size="lg" title={project ? t('project.edit') : t('project.create')} onClose={onClose}>
      <form
        className="flex flex-col gap-4"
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
            {
              onSuccess: (p) => {
                toast.show({ title: t('project.saved'), tone: 'success' });
                if (project) onClose(); else navigate(`/app/projects/${p.id}`);
              },
            },
          );
        }}
      >
        <div className="grid gap-3 sm:grid-cols-2">
          <Input label={t('project.code')} required maxLength={50} disabled={!!project} value={f.projectCode} onChange={set('projectCode')} />
          <Select label={t('project.type')} required value={f.projectType} onChange={set('projectType')} placeholder={t('project.chooseType')}
            options={PROJECT_TYPES.map((x) => ({ value: x, label: t(`project.types.${x}`) }))} />
          <Input label={t('project.name')} required maxLength={255} value={f.projectName} onChange={set('projectName')} />
          <Input label={t('project.shortName')} maxLength={100} value={f.shortName} onChange={set('shortName')} />
          <AdminUnitPicker required provinceLabel={t('project.province')} communeLabel={t('project.ward')}
            value={{ provinceCode: f.provinceCode, communeCode: f.wardCode }}
            onChange={(v) => setF({ ...f, provinceCode: v.provinceCode, wardCode: v.communeCode })} />
          <Input label={t('project.landArea')} type="number" step="0.01" min="0" numeric suffix="m²" value={f.landAreaM2} onChange={set('landAreaM2')} />
          <Input label={t('project.grossFloorArea')} type="number" step="0.01" min="0" numeric suffix="m²" value={f.grossFloorAreaM2} onChange={set('grossFloorAreaM2')} />
          <Input label={t('project.plannedUnits')} type="number" min="0" numeric value={f.plannedUnits} onChange={set('plannedUnits')} />
          <DatePicker label={t('project.startDate')} value={f.startDate} onChange={(v) => setF({ ...f, startDate: v })} />
          <DatePicker label={t('project.handover')} value={f.expectedHandoverDate} onChange={(v) => setF({ ...f, expectedHandoverDate: v })} />
        </div>
        <Input label={t('project.address')} maxLength={500} value={f.address} onChange={set('address')} />
        <Textarea label={t('project.description')} maxLength={4000} value={f.description} onChange={set('description')} />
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
  const toast = useToast();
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
    <Dialog open size="lg" title={subdivision ? t('project.editSubdivision') : t('project.createSubdivision')} onClose={onClose}>
      <form
        className="flex flex-col gap-4"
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
            { onSuccess: () => { toast.show({ title: t('project.subdivisionSaved'), tone: 'success' }); onClose(); } },
          );
        }}
      >
        <div className="grid gap-3 sm:grid-cols-2">
          <Input label={t('project.subdivisionCode')} required maxLength={50} value={f.subdivisionCode} onChange={set('subdivisionCode')} />
          <Input label={t('project.subdivisionName')} required maxLength={255} value={f.subdivisionName} onChange={set('subdivisionName')} />
          <Select label={t('project.type')} required value={f.subdivisionType} onChange={set('subdivisionType')} placeholder={t('project.chooseType')}
            options={SUBDIVISION_TYPES.map((x) => ({ value: x, label: t(`project.subdivisionTypes.${x}`) }))} />
          <Select label={t('project.parent')} value={f.parentSubdivisionId} onChange={set('parentSubdivisionId')} placeholder="—"
            options={all.filter((s) => s.id !== subdivision?.id).map((s) => ({ value: String(s.id), label: `${s.subdivisionCode} · ${s.subdivisionName}` }))} />
          <Select label={t('project.phase')} value={f.phaseId} onChange={set('phaseId')} placeholder="—"
            options={phases.map((p) => ({ value: String(p.id), label: `${p.phaseCode} · ${p.phaseName}` }))} />
          <Select label={t('project.status')} value={f.status} onChange={set('status')}
            options={['ACTIVE', 'INACTIVE'].map((s) => ({ value: s, label: t(`project.subdivisionStatuses.${s}`) }))} />
          <Input label={t('project.floors')} type="number" min="0" numeric value={f.floorsAbove} onChange={set('floorsAbove')} />
          <Input label={t('project.floorsBelow')} type="number" min="0" numeric value={f.floorsBelow} onChange={set('floorsBelow')} />
          <Input label={t('project.landArea')} type="number" step="0.01" min="0" numeric suffix="m²" value={f.landAreaM2} onChange={set('landAreaM2')} />
          <Input label={t('project.sortOrder')} type="number" numeric value={f.sortOrder} onChange={set('sortOrder')} />
        </div>
        <p className="text-caption text-ink-muted">{t('project.gateNotEditable')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <Actions pending={m.isPending} disabled={invalid} onClose={onClose} />
      </form>
    </Dialog>
  );
}

export function PhaseForm({ projectId, phase, onClose }: { projectId: number; phase: Phase | null; onClose: () => void }) {
  const { t } = useTranslation();
  const toast = useToast();
  const m = useSavePhase(projectId);
  const [f, setF] = useState({ phaseCode: phase?.phaseCode ?? '', phaseName: phase?.phaseName ?? '', sortOrder: String(phase?.sortOrder ?? ''),
    plannedStart: phase?.plannedStart ?? '', plannedEnd: phase?.plannedEnd ?? '', status: phase?.status ?? 'PLANNED' });
  return (
    <Dialog open title={phase ? t('project.editPhase') : t('project.addPhase')} onClose={onClose}>
      <form className="grid gap-3" onSubmit={(e) => {
        e.preventDefault();
        m.mutate({ id: phase?.id, body: { phaseCode: f.phaseCode.trim(), phaseName: f.phaseName.trim(), sortOrder: f.sortOrder ? Number(f.sortOrder) : undefined,
          plannedStart: f.plannedStart || null, plannedEnd: f.plannedEnd || null, status: f.status, rowVersion: phase?.rowVersion } },
        { onSuccess: () => { toast.show({ title: t('project.phaseSaved'), tone: 'success' }); onClose(); } });
      }}>
        <div className="grid gap-3 sm:grid-cols-2">
          <Input label={t('project.phaseCode')} required value={f.phaseCode} onChange={(e) => setF({ ...f, phaseCode: e.target.value })} />
          <Input label={t('project.phaseName')} required value={f.phaseName} onChange={(e) => setF({ ...f, phaseName: e.target.value })} />
          <DatePicker label={t('project.plannedStart')} value={f.plannedStart} onChange={(v) => setF({ ...f, plannedStart: v })} />
          <DatePicker label={t('project.plannedEnd')} value={f.plannedEnd} onChange={(v) => setF({ ...f, plannedEnd: v })} />
          <Input label={t('project.sortOrder')} inputMode="numeric" numeric value={f.sortOrder} onChange={(e) => setF({ ...f, sortOrder: e.target.value.replace(/\D/g, '') })} />
          <Select label={t('project.status')} value={f.status} onChange={(e) => setF({ ...f, status: e.target.value })}
            options={PHASE_STATUSES.map((x) => ({ value: x, label: t(`project.phaseStatus.${x}`) }))} />
        </div>
        {m.isError && <ErrorState error={m.error} />}
        <Actions pending={m.isPending} disabled={false} onClose={onClose} />
      </form>
    </Dialog>
  );
}
