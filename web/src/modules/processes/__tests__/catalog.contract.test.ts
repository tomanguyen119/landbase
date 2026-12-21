import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { describe, expect, it } from 'vitest';
import { layoutFlow, overlaps } from '../../../design-system/FlowDiagramLayout';
import { PROCESSES, processById, processesForRoute } from '../../../platform/processes/catalog';
import { MODULE_KEYS } from '../../../domain-ui/processes/model';

/**
 * Contract between the process catalogue (Agent 08 / ADR-119) and the viewer (ADR-121): the REAL catalogue must be renderable and
 * consistent – unique ids, edges between existing steps, existing child / subprocess ids, known modules, routes that exist in the router.
 */
const router = readFileSync(resolve(__dirname, '../../../app/router.tsx'), 'utf8');
/** Full paths of router.tsx (top-level "/app", "/portal", "/vendor", "/agency" and their children). A process route may be a prefix
 * (the "Sơ đồ nghiệp vụ" button matches by prefix), so a route exists when a real path equals it or lies under it. */
const fullRoutes = (() => {
  const out: string[] = [];
  let parent = '';
  for (const m of router.matchAll(/path:\s*'([^']+)'/g)) {
    const p = m[1]!;
    if (p.startsWith('/')) { parent = p === '/' ? '' : p; out.push(p); continue; }
    if (p !== '*') out.push(`${parent}/${p}`);
  }
  return out;
})();
const matches = (real: string, route: string) => {
  const rs = real.split('/'); const seg = route.split('/');
  if (seg.length > rs.length) return false;
  return seg.every((s, i) => s === rs[i] || rs[i]!.startsWith(':') || s.startsWith(':'));
};
const routeExists = (route: string) => {
  const path = route.split(/[?#]/)[0]!.replace(/\/$/, '');
  return path === '/app' || fullRoutes.some((r) => matches(r, path));
};

describe('process catalogue contract', () => {
  it('has unique process ids and resolves every reference', () => {
    const problems: string[] = [];
    const ids = new Set<string>();
    for (const p of PROCESSES) {
      if (ids.has(p.id)) problems.push(`duplicate process ${p.id}`);
      ids.add(p.id);
      if (processById(p.id) !== p) problems.push(`processById(${p.id})`);
      const steps = new Set<string>();
      for (const s of p.steps) {
        if (steps.has(s.id)) problems.push(`${p.id}: duplicate step ${s.id}`);
        steps.add(s.id);
        if (s.module && !MODULE_KEYS.includes(s.module)) problems.push(`${p.id}/${s.id}: module ${s.module}`);
        for (const m of s.nextModules) if (!MODULE_KEYS.includes(m)) problems.push(`${p.id}/${s.id}: next module ${m}`);
        if (s.subprocess && !PROCESSES.some((x) => x.id === s.subprocess)) problems.push(`${p.id}/${s.id}: subprocess ${s.subprocess}`);
        if (s.route && !routeExists(s.route)) problems.push(`${p.id}/${s.id}: route ${s.route}`);
        if (s.source.length === 0) problems.push(`${p.id}/${s.id}: no source`);
      }
      for (const e of p.edges) if (!steps.has(e.from) || !steps.has(e.to)) problems.push(`${p.id}: edge ${e.from}→${e.to}`);
      for (const c of p.children ?? []) if (!PROCESSES.some((x) => x.id === c)) problems.push(`${p.id}: child ${c}`);
      for (const m of p.modules) if (!MODULE_KEYS.includes(m)) problems.push(`${p.id}: module ${m}`);
      for (const r of p.routes ?? []) if (!routeExists(r)) problems.push(`${p.id}: route ${r}`);
    }
    expect(problems).toEqual([]);
  });

  it('lays out every process without overlapping nodes', () => {
    for (const p of PROCESSES) {
      const l = layoutFlow(p.steps.map((s) => ({ id: s.id, lane: s.lane })), p.edges);
      for (let i = 0; i < l.nodes.length; i++)
        for (let j = i + 1; j < l.nodes.length; j++) expect(overlaps(l.nodes[i]!, l.nodes[j]!), `${p.id}: ${l.nodes[i]!.id}/${l.nodes[j]!.id}`).toBe(false);
    }
  });

  it('processesForRoute returns only processes declaring that route', () => {
    for (const p of PROCESSES) for (const r of p.routes ?? []) expect(processesForRoute(r)).toContain(p);
    // A screen without its own process still offers the enterprise overview (its route is "/app"), and nothing more specific.
    expect(processesForRoute('/app/__no_such_screen__').map((p) => p.level)).toEqual(['enterprise']);
    expect(processesForRoute('/portal/__no_such_screen__').every((p) => p.routes?.some((r) => '/portal/__no_such_screen__'.startsWith(r)))).toBe(true);
  });
});

describe('live overlay on detail pages uses real statuses', () => {
  it('maps the statuses shown on the transaction, contract and handover pages', async () => {
    const { computeStepStates } = await import('../../../domain-ui/processes/status');
    const cases: [string, string, string[]][] = [
      ['transaction.sales-transaction', 'sal.Transaction', ['HOLD', 'DEPOSITED', 'CONTRACT_SIGNED']],
      ['transaction.contract', 'ctr.Contract', ['DRAFT', 'SIGNED']],
      ['transaction.handover-item', 'hdo.HandoverItem', ['HANDED_OVER']],
    ];
    for (const [id, entity, values] of cases) {
      const p = processById(id);
      expect(p, id).toBeTruthy();
      for (const value of values) expect(computeStepStates(p!, { entity, value }).unmapped, `${id} ${value}`).toBe(false);
    }
  });
});
