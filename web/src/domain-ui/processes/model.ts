import { layoutFlow, readingOrder } from '../../design-system/FlowDiagramLayout';
import type { FlowEdge, FlowNode } from '../../design-system/FlowDiagram';
import type {
  CommonError, EnterpriseType, ModuleKey, ProcessDefinition, ProcessLevel, ProcessStep, StepState,
} from '../../platform/processes/types';
import { fold, navigation, visibleNavigation } from '../../shells/internal/navigation';
import { findNavItem, PARENTS } from '../../shells/internal/shellModel';

/** Display order of the filters (labels in vi.json processes.module.* / processes.enterprise.* / processes.level.*). */
export const LEVELS: ProcessLevel[] = ['enterprise', 'department', 'module', 'transaction'];
export const MODULE_KEYS: ModuleKey[] = [
  'land', 'investment', 'legal', 'project', 'property', 'pricing', 'marketing', 'crm', 'sales', 'agency', 'contract', 'collection', 'finance',
  'accounting', 'budget', 'procurement', 'construction', 'handover', 'customer-service', 'asset', 'hr', 'documents', 'workflow', 'reporting', 'ai',
  'admin', 'gis', 'portals',
];
export const ENTERPRISE_TYPES: EnterpriseType[] = [
  'DEVELOPER', 'PROJECT_DEVELOPMENT', 'DISTRIBUTOR', 'EXCHANGE', 'BROKERAGE', 'ASSET_MANAGEMENT', 'LEASING', 'INVESTMENT', 'URBAN_INDUSTRIAL_PARK', 'CONGLOMERATE',
];

export type ProcessFilter = { q?: string; level?: ProcessLevel | ''; department?: string; module?: ModuleKey | ''; enterprise?: EnterpriseType | '' };

/** Departments = swim lanes used by the steps (the catalogue names them as users know them). */
export function departmentsOf(processes: ProcessDefinition[]): string[] {
  const set = new Set<string>();
  for (const p of processes) for (const s of p.steps) if (s.lane) set.add(s.lane);
  return [...set].sort((a, b) => a.localeCompare(b, 'vi'));
}

const haystack = (p: ProcessDefinition) =>
  fold([p.title, p.summary, ...p.users, ...p.inputs, ...p.outputs, ...p.steps.flatMap((s) => [s.label, s.lane ?? '', s.owner, s.purpose])].join(' '));

/** Accent-insensitive search + filters. A process without enterpriseTypes applies to every business model. */
export function filterProcesses(processes: ProcessDefinition[], f: ProcessFilter, moduleLabel: (m: ModuleKey) => string = (m) => m): ProcessDefinition[] {
  const q = fold((f.q ?? '').trim());
  return processes.filter((p) =>
    (!f.level || p.level === f.level)
    && (!f.department || p.steps.some((s) => s.lane === f.department))
    && (!f.module || p.modules.includes(f.module) || p.steps.some((s) => s.module === f.module))
    && (!f.enterprise || !p.enterpriseTypes?.length || p.enterpriseTypes.includes(f.enterprise))
    && (!q || haystack(p).includes(q) || p.modules.some((m) => fold(moduleLabel(m)).includes(q))));
}

/** child id → parent id (from `children` and from subprocess steps). */
export function parentIndex(processes: ProcessDefinition[]): Map<string, string> {
  const parent = new Map<string, string>();
  for (const p of processes) {
    for (const c of p.children ?? []) if (!parent.has(c)) parent.set(c, p.id);
  }
  for (const p of processes) for (const s of p.steps) if (s.subprocess && !parent.has(s.subprocess) && s.subprocess !== p.id) parent.set(s.subprocess, p.id);
  return parent;
}

/** Ancestors of a process, top first (cycle-safe). */
export function ancestry(id: string, byId: (id: string) => ProcessDefinition | undefined, parents: Map<string, string>): ProcessDefinition[] {
  const out: ProcessDefinition[] = [];
  const seen = new Set([id]);
  let cur = parents.get(id);
  while (cur && !seen.has(cur)) {
    seen.add(cur);
    const p = byId(cur);
    if (!p) break;
    out.unshift(p);
    cur = parents.get(cur);
  }
  return out;
}

/** Roots of the drill-down tree: processes nobody lists as a child, enterprise level first. */
export function roots(processes: ProcessDefinition[]): ProcessDefinition[] {
  const parents = parentIndex(processes);
  return processes.filter((p) => !parents.has(p.id)).sort((a, b) => LEVELS.indexOf(a.level) - LEVELS.indexOf(b.level));
}

/** Steps of a process in reading order (layout ranks). */
export function orderedSteps(p: ProcessDefinition): ProcessStep[] {
  const order = readingOrder(layoutFlow(p.steps.map((s) => ({ id: s.id, lane: s.lane })), p.edges, 'LR'));
  const byId = new Map(p.steps.map((s) => [s.id, s]));
  return order.map((id) => byId.get(id)!).filter(Boolean);
}

/** Diagram nodes of a process (optionally with live states). */
export function toFlow(p: ProcessDefinition, states?: Record<string, StepState>, moduleLabel?: (m: ModuleKey) => string): { nodes: FlowNode[]; edges: FlowEdge[] } {
  return {
    nodes: p.steps.map((s) => ({
      id: s.id, label: s.label, kind: s.kind, lane: s.lane, state: states?.[s.id],
      optional: (s.necessity ?? 'required') !== 'required',
      caption: s.module && moduleLabel ? moduleLabel(s.module) : undefined,
    })),
    edges: p.edges.map((e) => ({ from: e.from, to: e.to, label: e.label, kind: e.kind })),
  };
}

/** Business Process Guide of a process: what the "Sơ đồ nghiệp vụ" drawer explains. */
export function guideOf(p: ProcessDefinition) {
  const steps = orderedSteps(p).filter((s) => s.kind !== 'start' && s.kind !== 'end');
  const own = new Set(p.modules);
  const next = new Set<ModuleKey>();
  for (const s of p.steps) for (const m of s.nextModules) if (!own.has(m)) next.add(m);
  const errors: Array<CommonError & { step: string }> = [];
  const seen = new Set<string>();
  for (const s of steps) for (const e of s.commonErrors ?? []) {
    const key = `${e.problem}\u0000${e.fix}`;
    if (!seen.has(key)) { seen.add(key); errors.push({ ...e, step: s.label }); }
  }
  return { steps, nextModules: [...next], errors, transitions: steps.filter((s) => s.exitCriteria.length > 0) };
}

export type ModuleFlow = { from: ModuleKey; to: ModuleKey; steps: Array<{ processId: string; processTitle: string; stepId: string; stepLabel: string }> };

/** "Luồng dữ liệu liên module": modules as nodes, one edge per (module → next module) aggregated over every step of the given processes. */
export function moduleDataFlow(processes: ProcessDefinition[]): { modules: ModuleKey[]; flows: ModuleFlow[] } {
  const flows = new Map<string, ModuleFlow>();
  const modules = new Set<ModuleKey>();
  for (const p of processes) for (const s of p.steps) {
    if (!s.module) continue;
    for (const to of s.nextModules) {
      if (to === s.module) continue;
      modules.add(s.module); modules.add(to);
      const key = `${s.module}>${to}`;
      if (!flows.has(key)) flows.set(key, { from: s.module, to, steps: [] });
      flows.get(key)!.steps.push({ processId: p.id, processTitle: p.title, stepId: s.id, stepLabel: s.label });
    }
  }
  const order = (m: ModuleKey) => MODULE_KEYS.indexOf(m);
  return { modules: [...modules].sort((a, b) => order(a) - order(b)), flows: [...flows.values()] };
}

/**
 * May the user open this in-app route? Reuses the menu permissions (visibleNavigation): the route's menu entry (or the entry its detail page
 * belongs to) must be visible to the user. Routes with parameters (":id") are not links. Unknown routes are not offered – the step still
 * names the screen, the user just gets no shortcut. The server checks every request anyway.
 */
export function canOpenRoute(route: string | undefined, permissions: readonly string[]): boolean {
  if (!route || !route.startsWith('/app') || route.includes(':')) return false;
  const path = route.split(/[?#]/)[0]!;
  const parent = PARENTS.find(([prefix]) => path === prefix || path.startsWith(`${prefix}/`));
  const target = parent ? parent[1] : path;
  const hit = findNavItem(target, navigation);
  if (!hit) return target === '/app/processes' || target === '/app/help' || target === '/app/security' || target === '/app/notifications';
  return findNavItem(target, visibleNavigation(permissions))?.item.to === hit.item.to;
}
