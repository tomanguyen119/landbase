import type { LifecycleStage, StageAction, StageCheck } from './api';

/**
 * ADR-113: presentation rules of the project lifecycle. They mirror ProjectLifecycleService only to decide which buttons to show; the server is
 * the authority (a stale screen gets INVALID_TRANSITION / PRJ_STAGE_GATE_OPEN / PRJ_STAGE_LOCKED back).
 */
export const STAGE_STATUSES = ['NOT_STARTED', 'IN_PROGRESS', 'COMPLETED', 'SKIPPED'] as const;

/** Actions offered for a stage; none once the project is completed or cancelled. COMPLETE only when no required check is pending. */
export function stageActions(stage: Pick<LifecycleStage, 'status' | 'checks'>, projectClosed: boolean): StageAction[] {
  if (projectClosed) return [];
  switch (stage.status) {
    case 'NOT_STARTED': return ['START', 'SKIP'];
    case 'IN_PROGRESS': return openRequired(stage.checks) === 0 ? ['COMPLETE', 'SKIP'] : ['SKIP'];
    case 'COMPLETED':
    case 'SKIPPED': return ['REOPEN'];
    default: return [];
  }
}

/** SKIP and REOPEN need a written reason (1–1000 characters). */
export const actionNeedsReason = (a: StageAction) => a === 'SKIP' || a === 'REOPEN';

/** Required checks still pending – what blocks completing the stage. */
export const openRequired = (checks: Pick<StageCheck, 'isRequired' | 'status'>[]) => checks.filter((c) => c.isRequired && c.status === 'PENDING').length;

/** Checks of a stage change only while it is not started / in progress and the project is open. */
export const checksEditable = (stageStatus: string, projectClosed: boolean) => !projectClosed && (stageStatus === 'NOT_STARTED' || stageStatus === 'IN_PROGRESS');

/** Status changes offered for one check (DONE needs a document id when the check requires evidence; NOT_APPLICABLE needs a note). */
export function checkTargets(status: string): string[] {
  return status === 'PENDING' ? ['DONE', 'NOT_APPLICABLE'] : ['PENDING'];
}

/** Progress of the lifecycle: completed + skipped over all stages (skipped stages count as resolved, not as done). */
export function lifecycleProgress(stages: Pick<LifecycleStage, 'status'>[]): { done: number; skipped: number; total: number; pct: number } {
  const done = stages.filter((s) => s.status === 'COMPLETED').length;
  const skipped = stages.filter((s) => s.status === 'SKIPPED').length;
  const total = stages.length;
  return { done, skipped, total, pct: total > 0 ? Math.round(((done + skipped) / total) * 100) : 0 };
}

export type StageTone = 'neutral' | 'primary' | 'success' | 'warning';
const TONES: Record<string, StageTone> = { NOT_STARTED: 'neutral', IN_PROGRESS: 'primary', COMPLETED: 'success', SKIPPED: 'warning' };
export const stageTone = (status: string): StageTone => TONES[status] ?? 'neutral';
