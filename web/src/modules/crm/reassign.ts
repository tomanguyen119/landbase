/** The user to send to POST /crm/leads/{id}/assign, or null when nobody is chosen or the choice is the current assignee. */
export function reassignTarget(current: number | null, chosen: number | null): number | null {
  if (chosen === null || chosen <= 0 || chosen === current) return null;
  return chosen;
}
