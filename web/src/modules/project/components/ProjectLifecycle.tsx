import { CheckCircle2, CircleDashed, LayoutTemplate, ListChecks, MinusCircle, Plus } from 'lucide-react';
import { useState, type ReactElement } from 'react';
import { useTranslation } from 'react-i18next';
import { Badge, Button, Card, Dialog, EmptyState, ErrorState, Skeleton, useConfirm, useToast } from '../../../design-system';
import { formatDate } from '../../../platform/format';
import { DocumentPicker } from '../../../platform/pickers';
import {
  useAddStage, useAdjustStage, useCheckStatus, useInitLifecycle, useLifecycle, useStageTransition, type LifecycleStage, type StageAction, type StageCheck,
} from '../api';
import { actionNeedsReason, checksEditable, checkTargets, lifecycleProgress, stageActions, stageTone } from '../lifecycle';
import { StageTemplatesDialog } from './StageTemplatesDialog';

const CHECK_ICON: Record<string, ReactElement> = {
  DONE: <CheckCircle2 className="h-4 w-4 text-success-fg" aria-hidden />,
  NOT_APPLICABLE: <MinusCircle className="h-4 w-4 text-ink-subtle" aria-hidden />,
  PENDING: <CircleDashed className="h-4 w-4 text-warning-fg" aria-hidden />,
};

/**
 * ADR-113 (audit A02): the lifecycle of the project – stages from market research to closure with their gate checklist. Shows where the project
 * is, what must be done to finish the current stage and who did each item; every action is re-checked by the server.
 */
export function ProjectLifecycle({ projectId, projectClosed, canManage, projectType }: {
  projectId: number; projectClosed: boolean; canManage: boolean; projectType?: string;
}) {
  const { t } = useTranslation();
  const [templates, setTemplates] = useState(false);
  const templatesButton = canManage && (
    <Button size="sm" variant="ghost" icon={<LayoutTemplate className="h-4 w-4" aria-hidden />} onClick={() => setTemplates(true)}>{t('ld041.templates')}</Button>
  );
  const templatesDialog = templates && <StageTemplatesDialog initialType={projectType ?? 'RESIDENTIAL_APARTMENT'} onClose={() => setTemplates(false)} />;
  const q = useLifecycle(projectId);
  const init = useInitLifecycle(projectId);
  const addStage = useAddStage(projectId);
  const dialogs = useConfirm();
  const toast = useToast();
  if (q.isPending) return <Skeleton lines={6} />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const lc = q.data;
  const writable = canManage && !projectClosed;

  if (lc.totalStages === 0) {
    return (
      <Card title={t('audit02.title')} actions={templatesButton}>
        {templatesDialog}
        <EmptyState size="sm" icon={<ListChecks />} title={t('audit02.emptyTitle')} description={t('audit02.emptyHint')}
          action={writable ? (
            <Button variant="primary" loading={init.isPending} onClick={() => init.mutate(undefined, {
              onSuccess: () => toast.show({ title: t('audit02.initialized'), tone: 'success' }),
            })}>{t('audit02.init')}</Button>
          ) : undefined} />
        {init.isError && <ErrorState error={init.error} />}
      </Card>
    );
  }

  const prog = lifecycleProgress(lc.stages);
  const current = lc.stages.find((s) => s.stageCode === lc.currentStageCode);
  const onAddStage = async () => {
    const name = await dialogs.prompt({ title: t('audit02.addStage'), label: t('audit02.stageName'), maxLength: 255 });
    if (!name) return;
    const code = await dialogs.prompt({ title: t('audit02.addStage'), label: t('audit02.stageCode'), maxLength: 50 });
    if (!code) return;
    addStage.mutate({ stageCode: code.toUpperCase(), stageName: name });
  };

  return (
    <div className="flex flex-col gap-4">
      <Card title={t('audit02.title')} description={t('audit02.hint')}
        actions={<span className="flex flex-wrap gap-1">{templatesButton}
          {writable && <Button size="sm" icon={<Plus className="h-4 w-4" aria-hidden />} onClick={() => void onAddStage()}>{t('audit02.addStage')}</Button>}</span>}>
        {templatesDialog}
        <div className="flex flex-col gap-2">
          <div className="flex flex-wrap items-baseline justify-between gap-2 text-sm">
            <span>{current ? t('audit02.current', { name: current.stageName }) : t('audit02.noCurrent')}</span>
            <span className="num text-ink-muted">{t('audit02.progress', { done: prog.done, skipped: prog.skipped, total: prog.total })}</span>
          </div>
          <div role="progressbar" aria-label={t('audit02.title')} aria-valuemin={0} aria-valuemax={100} aria-valuenow={prog.pct}
            className="h-2 w-full overflow-hidden rounded-full bg-surface-2">
            <span className="block h-full rounded-full bg-primary" style={{ width: `${prog.pct}%` }} />
          </div>
          {projectClosed && <p role="note" className="text-caption text-ink-muted">{t('audit02.closed')}</p>}
          {addStage.isError && <ErrorState error={addStage.error} />}
        </div>
      </Card>
      <ol className="flex flex-col gap-3" aria-label={t('audit02.stages')}>
        {lc.stages.map((s, i) => (
          <li key={s.id}><StageCard projectId={projectId} stage={s} index={i + 1} projectClosed={projectClosed} canManage={canManage} /></li>
        ))}
      </ol>
    </div>
  );
}

function StageCard({ projectId, stage, index, projectClosed, canManage }: {
  projectId: number; stage: LifecycleStage; index: number; projectClosed: boolean; canManage: boolean;
}) {
  const { t } = useTranslation();
  const dialogs = useConfirm();
  const transition = useStageTransition(projectId);
  const adjust = useAdjustStage(projectId);
  const checkStatus = useCheckStatus(projectId);
  const [evidenceFor, setEvidenceFor] = useState<StageCheck | null>(null);
  const actions = canManage ? stageActions(stage, projectClosed) : [];
  const editable = canManage && checksEditable(stage.status, projectClosed);

  const run = async (action: StageAction) => {
    let reason: string | undefined;
    if (actionNeedsReason(action)) {
      const r = await dialogs.prompt({ title: t(`ld041.actions.${action}`, { defaultValue: t(`audit02.actions.${action}`) }), label: t('audit02.reason'),
        maxLength: 1000, minLength: action === 'ADJUST' ? 5 : 1 });
      if (!r) return;
      reason = r;
    }
    if (action === 'ADJUST') { adjust.mutate({ stageId: stage.id, reason: reason! }); return; }
    transition.mutate({ stageId: stage.id, action, reason, rowVersion: stage.rowVersion });
  };

  const setCheck = async (c: StageCheck, status: string) => {
    let note: string | undefined;
    if (status === 'NOT_APPLICABLE') {
      const n = await dialogs.prompt({ title: t('audit02.checkStatus.NOT_APPLICABLE'), label: t('audit02.naNote'), maxLength: 2000 });
      if (!n) return;
      note = n;
    }
    if (status === 'DONE' && c.requiresEvidence) {
      setEvidenceFor(c);   // the document is chosen in the dialog below
      return;
    }
    checkStatus.mutate({ stageId: stage.id, checkId: c.id, status, note, rowVersion: c.rowVersion });
  };

  return (
    <Card padding="none" title={
      <span className="flex flex-wrap items-center gap-2">
        <span className="num text-caption text-ink-muted">{index}.</span>
        <span>{stage.stageName}</span>
        <Badge size="sm" tone={stageTone(stage.status)} dot>{t(`audit02.stageStatus.${stage.status}`, { defaultValue: stage.status })}</Badge>
        {stage.requiresSecondApproval && <Badge size="sm" tone="info">{t('ld041.secondApproval')}</Badge>}
        {stage.adjustsStageId && <Badge size="sm" tone="neutral">{t('ld041.adjustment')}</Badge>}
      </span>
    } actions={actions.length > 0 && (
      <span className="flex flex-wrap gap-1">
        {actions.map((a) => (
          <Button key={a} size="sm" variant={a === 'COMPLETE' || a === 'START' ? 'primary' : 'ghost'} loading={transition.isPending || adjust.isPending}
            onClick={() => void run(a)}>
            {a === 'COMPLETE' && stage.requiresSecondApproval ? t('ld041.requestClose') : t(`ld041.actions.${a}`, { defaultValue: t(`audit02.actions.${a}`) })}
          </Button>
        ))}
      </span>
    )}>
      <div className="flex flex-col gap-2 px-4 pb-4">
        <p className="num text-caption text-ink-muted">
          {t('audit02.dates', { start: formatDate(stage.actualStart ?? stage.plannedStart), end: formatDate(stage.actualEnd ?? stage.plannedEnd) })}
          {stage.openRequiredChecks > 0 && stage.status === 'IN_PROGRESS' && <> · {t('audit02.openRequired', { count: stage.openRequiredChecks })}</>}
        </p>
        {stage.statusReason && <p className="text-caption text-ink-muted">{t('audit02.reasonShown', { reason: stage.statusReason })}</p>}
        {stage.status === 'PENDING_APPROVAL' && <p role="note" className="text-caption text-ink-muted">{t('ld041.pendingNote')}</p>}
        {stage.checks.length === 0 ? <p className="text-sm text-ink-muted">{t('audit02.noChecks')}</p> : (
          <ul className="flex flex-col divide-y divide-line" aria-label={t('audit02.checks', { name: stage.stageName })}>
            {stage.checks.map((c) => (
              <li key={c.id} className="flex flex-wrap items-center justify-between gap-2 py-1.5 text-sm">
                <span className="flex min-w-0 items-center gap-2">
                  {CHECK_ICON[c.status] ?? CHECK_ICON.PENDING}
                  <span>{c.checkName}</span>
                  {c.isRequired && <Badge size="sm" tone="neutral">{t('audit02.required')}</Badge>}
                  {c.requiresEvidence && <Badge size="sm" tone="info">{t('audit02.needsEvidence')}</Badge>}
                  {c.note && <span className="truncate text-caption text-ink-muted">· {c.note}</span>}
                </span>
                <span className="flex items-center gap-1">
                  <span className="text-caption text-ink-muted">{t(`audit02.checkStatus.${c.status}`, { defaultValue: c.status })}
                    {c.doneAt && <> · <span className="num">{formatDate(c.doneAt)}</span></>}</span>
                  {editable && checkTargets(c.status).map((target) => (
                    <Button key={target} size="sm" variant="ghost" loading={checkStatus.isPending} onClick={() => void setCheck(c, target)}>
                      {t(`audit02.checkActions.${target}`)}
                    </Button>
                  ))}
                </span>
              </li>
            ))}
          </ul>
        )}
        {transition.isError && <ErrorState error={transition.error} />}
        {adjust.isError && <ErrorState error={adjust.error} />}
        {checkStatus.isError && <ErrorState error={checkStatus.error} />}
      </div>
      {evidenceFor && (
        <EvidenceDialog check={evidenceFor} pending={checkStatus.isPending} onClose={() => setEvidenceFor(null)}
          onSave={(documentId) => checkStatus.mutate({ stageId: stage.id, checkId: evidenceFor.id, status: 'DONE', evidenceDocumentId: documentId,
            rowVersion: evidenceFor.rowVersion }, { onSuccess: () => setEvidenceFor(null) })} />
      )}
    </Card>
  );
}

/** DONE for a check that requires evidence: pick the document (Thư viện tài liệu, same legal entity – the server checks it). */
function EvidenceDialog({ check, pending, onClose, onSave }: { check: StageCheck; pending: boolean; onClose: () => void; onSave: (documentId: number) => void }) {
  const { t } = useTranslation();
  const [doc, setDoc] = useState<number | null>(check.evidenceDocumentId);
  return (
    <Dialog open title={t('audit02.checkStatus.DONE')} onClose={onClose}>
      <form className="grid gap-3" onSubmit={(e) => { e.preventDefault(); if (doc !== null) onSave(doc); }}>
        <p className="text-sm text-ink">{check.checkName}</p>
        <DocumentPicker label={t('audit02.evidence')} placeholder={t('audit02.evidence')} value={doc} onChange={setDoc} />
        <div className="flex flex-wrap justify-end gap-2 border-t border-line pt-3">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={pending} disabled={doc === null}>{t('app.save')}</Button>
        </div>
      </form>
    </Dialog>
  );
}
