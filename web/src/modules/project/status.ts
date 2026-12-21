/** Project statuses (prj.Project.Status) in lifecycle order; the server is the authority on what a change may do (BQ-76). */
export const PROJECT_STATUSES = ['PLANNING', 'PRE_DEVELOPMENT', 'UNDER_CONSTRUCTION', 'SELLING', 'HANDING_OVER', 'COMPLETED', 'SUSPENDED', 'CANCELLED'] as const;
/** No change leaves these (ProjectCatalog.TerminalStatuses). */
export const TERMINAL_PROJECT_STATUSES: readonly string[] = ['COMPLETED', 'CANCELLED'];

/** Every other status, none once completed or cancelled – used only to show the button; the dialog offers the server's allowed moves (ADR-113). */
export function projectStatusTargets(current: string): string[] {
  if (TERMINAL_PROJECT_STATUSES.includes(current)) return [];
  return PROJECT_STATUSES.filter((s) => s !== current);
}

/** The API requires a reason (1–1000 characters) for every status change. */
export const statusReasonValid = (reason: string) => reason.trim().length > 0 && reason.trim().length <= 1000;

/** Badge tone of a project status – presentation only (the status itself and its rules come from the server). */
export type StatusTone = 'neutral' | 'primary' | 'success' | 'warning' | 'danger' | 'info' | 'map';
const TONES: Record<string, StatusTone> = {
  PLANNING: 'neutral', PRE_DEVELOPMENT: 'info', UNDER_CONSTRUCTION: 'warning', SELLING: 'primary', HANDING_OVER: 'map', COMPLETED: 'success',
  SUSPENDED: 'warning', CANCELLED: 'danger',
};
export const projectStatusTone = (status: string): StatusTone => TONES[status] ?? 'neutral';

const PHASE_TONES: Record<string, StatusTone> = { PLANNED: 'neutral', ACTIVE: 'primary', COMPLETED: 'success', CANCELLED: 'danger' };
export const phaseStatusTone = (status: string): StatusTone => PHASE_TONES[status] ?? 'neutral';

/** Sales-gate levels in order (lgl, 02 §4): CLOSED is "not selling", each level includes the ones below. Used only to order and colour. */
export const GATE_LEVELS = ['CLOSED', 'HOLD', 'DEPOSIT', 'CONTRACT'] as const;
const GATE_TONES: Record<string, StatusTone> = { CLOSED: 'neutral', HOLD: 'warning', DEPOSIT: 'info', CONTRACT: 'success' };
export const gateTone = (level: string): StatusTone => GATE_TONES[level] ?? 'neutral';

/** Phases counted by status (completed / all except cancelled) – a count of stored statuses, not an estimate. */
export function phaseProgress(phases: { status: string }[]): { done: number; total: number } {
  const counted = phases.filter((p) => p.status !== 'CANCELLED');
  return { done: counted.filter((p) => p.status === 'COMPLETED').length, total: counted.length };
}

/** Number of subdivisions (whole tree) at each sales-gate level, in level order; unknown levels kept at the end. */
export function gateLevelCounts(nodes: { salesGateLevel: string; children?: unknown[] | null }[]): { level: string; count: number }[] {
  const counts = new Map<string, number>();
  const walk = (ns: { salesGateLevel: string; children?: unknown[] | null }[]) => {
    for (const n of ns) {
      counts.set(n.salesGateLevel, (counts.get(n.salesGateLevel) ?? 0) + 1);
      walk((n.children ?? []) as typeof ns);
    }
  };
  walk(nodes);
  const known = GATE_LEVELS.filter((l) => counts.has(l)).map((level) => ({ level, count: counts.get(level)! }));
  const other = [...counts.keys()].filter((l) => !(GATE_LEVELS as readonly string[]).includes(l)).sort().map((level) => ({ level, count: counts.get(level)! }));
  return [...known, ...other];
}
