import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { describe, expect, it } from 'vitest';
import { layoutFlow, overlaps } from '../../../design-system/FlowDiagramLayout';
import { PROCESSES, processById, processesForRoute } from '../../../platform/processes/catalog';
import { MODULE_KEYS } from '../model';

/**
 * Contract between the process catalogue (Agent 08 / ADR-119) and the viewer (ADR-121): the REAL catalogue must be renderable and
 * consistent – unique ids, edges between existing steps, existing child / subprocess ids, known modules, routes that exist in the router.
 */
const router = readFileSync(resolve(__dirname, '../../../app/router.tsx'), 'utf8');
const appRoutes = [...router.matchAll(/path: '([^']+)'/g)].map((m) => m[1]!).filter((p) => !p.startsWith('/') && p !== '*');
const routeExists = (route: string) => {
  const path = route.split(/[?#]/)[0]!.replace(/^\/app\/?/, '');
  if (path === '') return true;
  const seg = path.split('/');
  return appRoutes.some((r) => {
    const rs = r.replace(/\/:\w+\?$/, '').split('/');
    const optional = /\/:\w+\?$/.test(r);
    if (!(rs.length === seg.length || (optional && seg.length === rs.length + 1))) return false;
    return rs.every((s, i) => s.startsWith(':') || s === seg[i]);
  });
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
    expect(processesForRoute('/app/__no_such_screen__')).toEqual([]);
  });
});
