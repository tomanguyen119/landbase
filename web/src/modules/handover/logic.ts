import type { EligibilityCheck, HandoverItem, HandoverPlan } from './api';

export type ItemAction =
  | 'prepare' | 'confirm' | 'invite' | 'schedule' | 'notify' | 'startInspection' | 'finishInspection' | 'minutes' | 'complete' | 'refuse'
  | 'postpone' | 'cancelAppointment' | 'recheck';
export type HandoverPerms = {
  prepare: boolean; confirm: boolean; appointment: boolean; inspection: boolean; minutes: boolean; complete: boolean;
};

/**
 * What the screen offers on a handover unit (ADR-022). The server decides – four eyes, step-up, every condition again on completion – this
 * only hides buttons that would certainly be refused: the preparer never confirms a check, the recorder of the minutes never completes.
 * Neither a notice nor signed minutes hand the unit over: only "complete" does.
 */
export function itemActions(i: Pick<HandoverItem, 'status' | 'latestCheck' | 'minutes'>, me: number | null, p: HandoverPerms): ItemAction[] {
  const out: ItemAction[] = [];
  const s = i.status;
  const signed = i.minutes.find((m) => m.status === 'SIGNED');
  if ((s === 'PENDING_ELIGIBILITY' || s === 'NOT_ELIGIBLE') && p.prepare) out.push('prepare');
  if ((s === 'PENDING_ELIGIBILITY' || s === 'NOT_ELIGIBLE') && canConfirm(i.latestCheck, me, p.confirm)) out.push('confirm');
  if ((s === 'ELIGIBLE' || s === 'APPOINTMENT_CANCELLED') && p.appointment) out.push('invite');
  if ((s === 'ELIGIBLE' || s === 'AWAITING_REGISTRATION') && p.appointment) out.push('schedule');
  if (s === 'SCHEDULED' && p.appointment) out.push('notify');
  if (s === 'NOTIFIED' && p.inspection) out.push('startInspection');
  if (s === 'INSPECTING' && p.inspection) out.push('finishInspection');
  if (s === 'MINUTES_DRAFTING' && !signed && p.minutes) out.push('minutes');
  if (s === 'MINUTES_DRAFTING' && signed && p.complete && me !== null && me !== signed.createdBy) out.push('complete');
  if ((s === 'INSPECTING' || (s === 'MINUTES_DRAFTING' && !signed)) && p.inspection) out.push('refuse');
  if ((s === 'ELIGIBLE' || s === 'SCHEDULED' || s === 'NOTIFIED') && p.appointment) out.push('postpone');
  if ((s === 'SCHEDULED' || s === 'NOTIFIED') && p.appointment) out.push('cancelAppointment');
  if ((s === 'REFUSED' || s === 'POSTPONED') && p.prepare) out.push('recheck');
  return out;
}

/** A draft check is confirmed by someone holding the permission who did not prepare it. */
export const canConfirm = (c: Pick<EligibilityCheck, 'status' | 'createdBy'> | null, me: number | null, hasPermission: boolean) =>
  c !== null && c.status === 'DRAFT' && hasPermission && me !== null && me !== c.createdBy;

/** Plan steps offered on screen (the approver acts from the approval inbox). */
export function planActions(p: Pick<HandoverPlan, 'status' | 'itemCount'>, canManage: boolean): ('submit' | 'cancel' | 'addItem')[] {
  if (!canManage) return [];
  const out: ('submit' | 'cancel' | 'addItem')[] = [];
  if (p.status === 'DRAFT') out.push('submit');
  if (p.status === 'APPROVED' || p.status === 'IN_PROGRESS') out.push('addItem');
  if (['DRAFT', 'PENDING_APPROVAL', 'APPROVED'].includes(p.status) && p.itemCount === 0) out.push('cancel');
  return out;
}

/** Results grouped as on the check sheet (contract, financial, technical, documents), keeping the server's order. */
export function groupResults<T extends { groupCode: string }>(results: readonly T[]): [string, T[]][] {
  const groups = new Map<string, T[]>();
  for (const r of results) groups.set(r.groupCode, [...(groups.get(r.groupCode) ?? []), r]);
  return [...groups.entries()];
}

/** Progress of a plan for its list row. */
export const planProgress = (p: Pick<HandoverPlan, 'itemCount' | 'handedOverCount'>) =>
  p.itemCount === 0 ? 0 : Math.round((p.handedOverCount / p.itemCount) * 100);
