/** ADR-116 helpers (pure, unit-tested). */

/** Whether a customer is protected for its owner at `now` (the server enforces it; this only labels it). */
export function protectionState(protectedUntil: string | null, now: Date): 'PROTECTED' | 'NONE' {
  return protectedUntil !== null && new Date(protectedUntil).getTime() > now.getTime() ? 'PROTECTED' : 'NONE';
}

/** The body of POST /crm/customers/{id}/owner, or null while the form is incomplete (owner and reason are required). */
export function ownerChange(f: { userId: number | null; agency: string; until: string; reason: string; rowVersion: string }) {
  const reason = f.reason.trim();
  if (f.userId === null || f.userId <= 0 || reason.length === 0) return null;
  const agency = Number(f.agency);
  return {
    ownerUserId: f.userId,
    ownerAgencyPartnerId: f.agency.trim() !== '' && agency > 0 ? agency : null,
    // end of the chosen business day (Vietnam, UTC+7)
    protectedUntil: f.until ? new Date(`${f.until}T23:59:59+07:00`).toISOString() : null,
    reason,
    rowVersion: f.rowVersion,
  };
}

/** Percentage label of a funnel rate; null (nothing to divide by) is shown as a dash, never as 0 %. */
export function rateLabel(pct: number | null | undefined): string {
  return pct === null || pct === undefined ? '—' : `${pct.toLocaleString('vi-VN', { maximumFractionDigits: 2 })} %`;
}
