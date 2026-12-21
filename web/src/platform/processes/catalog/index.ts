import type { ProcessDefinition, ProcessLevel } from '../types';
import { DEPARTMENT_PROCESSES, enterpriseDeveloper } from './enterprise';
import { BACK_MODULES } from './modulesBack';
import { FRONT_MODULES } from './modulesFront';
import { TRANSACTION_PROCESSES } from './transactions';

/**
 * Business Process Center catalogue (ADR-119): the processes really implemented in LandCore at four levels – enterprise → department →
 * module → transaction. Content is data only; the server enforces every rule. catalog.test.ts keeps it honest (ids, edges, routes, statuses,
 * permissions, source files, reachability from the enterprise flow).
 */
export const PROCESSES: ProcessDefinition[] = [enterpriseDeveloper, ...DEPARTMENT_PROCESSES, ...FRONT_MODULES, ...BACK_MODULES, ...TRANSACTION_PROCESSES];

const byId = new Map(PROCESSES.map((p) => [p.id, p]));

export function processById(id: string): ProcessDefinition | undefined {
  return byId.get(id);
}

const LEVEL_ORDER: Record<ProcessLevel, number> = { transaction: 0, module: 1, department: 2, enterprise: 3 };

/** Whether a route pattern (may contain ":param" segments, e.g. "/app/contracts/:id") covers the pathname as a prefix, segment by segment. */
export function routeMatches(pattern: string, pathname: string): boolean {
  const p = pattern.split('/').filter(Boolean);
  const s = pathname.split(/[?#]/)[0]!.split('/').filter(Boolean);
  if (p.length > s.length) return false;
  return p.every((seg, i) => seg.startsWith(':') || seg === s[i]);
}

/**
 * Processes whose "Sơ đồ nghiệp vụ" applies to a screen: every process with a route covering the pathname, most specific first (longest
 * matching route, then transaction → module → department → enterprise); the enterprise flow ("/app") comes last as the fallback.
 */
export function processesForRoute(pathname: string): ProcessDefinition[] {
  const scored = PROCESSES.flatMap((p) => {
    const best = Math.max(-1, ...(p.routes ?? []).filter((r) => routeMatches(r, pathname)).map((r) => r.split('/').filter(Boolean).length));
    return best < 0 ? [] : [{ p, best }];
  });
  return scored
    .sort((a, b) => b.best - a.best || LEVEL_ORDER[a.p.level] - LEVEL_ORDER[b.p.level])
    .map(({ p }) => p);
}

export { DEPARTMENT_PROCESSES, enterpriseDeveloper, FRONT_MODULES, BACK_MODULES, TRANSACTION_PROCESSES };
