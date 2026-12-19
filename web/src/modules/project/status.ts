/** Project statuses (prj.Project.Status) in lifecycle order; the server is the authority on what a change may do (BQ-76). */
export const PROJECT_STATUSES = ['PLANNING', 'PRE_DEVELOPMENT', 'UNDER_CONSTRUCTION', 'SELLING', 'HANDING_OVER', 'COMPLETED', 'SUSPENDED', 'CANCELLED'] as const;
/** No change leaves these (ProjectCatalog.TerminalStatuses). */
export const TERMINAL_PROJECT_STATUSES: readonly string[] = ['COMPLETED', 'CANCELLED'];

/** Statuses offered in the change dialog: every other status, none once the project is completed or cancelled. */
export function projectStatusTargets(current: string): string[] {
  if (TERMINAL_PROJECT_STATUSES.includes(current)) return [];
  return PROJECT_STATUSES.filter((s) => s !== current);
}

/** The API requires a reason (1–1000 characters) for every status change. */
export const statusReasonValid = (reason: string) => reason.trim().length > 0 && reason.trim().length <= 1000;
