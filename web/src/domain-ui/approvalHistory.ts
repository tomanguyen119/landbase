/**
 * Approval history with repeated system entries folded together: the scheduler can write the same reminder or escalation for several tasks of one
 * step at the same moment, which reads as a stutter ("Nhắc duyệt quá hạn" twice at 08:00). Consecutive entries with the same action, actor,
 * comment and minute become one entry with a count; anything that differs stays its own line.
 */
export type HistoryEntry = { id: number; action: string; actorName: string | null; comment: string | null; createdAt: string; isSelfApproval?: boolean };

export function collapseHistory<T extends HistoryEntry>(history: readonly T[]): (T & { count: number })[] {
  const out: (T & { count: number })[] = [];
  const minute = (s: string) => s.slice(0, 16);
  for (const h of history) {
    const last = out[out.length - 1];
    if (last && last.action === h.action && last.actorName === h.actorName && (last.comment ?? '') === (h.comment ?? '') && !last.isSelfApproval && !h.isSelfApproval
      && minute(last.createdAt) === minute(h.createdAt)) last.count += 1;
    else out.push({ ...h, count: 1 });
  }
  return out;
}

/** "Nhắc duyệt quá hạn (hệ thống) ×2" for a folded entry. */
export const withCount = (title: string, count: number) => (count > 1 ? `${title} ×${count}` : title);

/** ADR-129: "Duyệt · Tự duyệt" – an approval by the maker, allowed by the workflow, is never shown as an ordinary one. */
export const withSelfApproval = (title: string, entry: { isSelfApproval?: boolean }, label: string) =>
  (entry.isSelfApproval ? `${title} · ${label}` : title);
