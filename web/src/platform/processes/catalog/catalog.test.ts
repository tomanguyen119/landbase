import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { describe, expect, it } from 'vitest';
import { navigation } from '../../../shells/internal/navigation';
import type { ProcessDefinition } from '../types';
import { PROCESSES, processById, processesForRoute, routeMatches } from './index';

/**
 * ADR-119: the process catalogue describes the system as built, so it is checked against the code:
 * ids and edges, routes (router.tsx / navigation.ts), drill-down links, live status values (CHECK constraints of the canonical model),
 * permission codes (*.Contracts + Platform Authorization), cited source files, and reachability of every process from the enterprise flow.
 */
const root = resolve(__dirname, '../../../../..');
const read = (rel: string) => readFileSync(join(root, rel), 'utf8');

// ---- routes of the web app: top-level paths ("/app", "/portal"…) and their children, as written in router.tsx
const routerText = read('web/src/app/router.tsx');
const ROUTES = (() => {
  const out = new Set<string>();
  let parent = '';
  for (const m of routerText.matchAll(/path:\s*'([^']+)'/g)) {
    const p = m[1]!;
    if (p.startsWith('/')) { parent = p === '/' ? '' : p; out.add(p); continue; }
    if (p === '*') continue;
    out.add(`${parent}/${p.replace(/\/:slug\?$/, '')}`);
  }
  for (const g of navigation) for (const i of g.items) out.add(i.to);
  return out;
})();
const routeExists = (r: string) => ROUTES.has(r);
/** A process route is a prefix: it must be a route or the leading segments of one. */
const routePrefixExists = (r: string) => [...ROUTES].some((x) => x === r || x.startsWith(`${r}/`));

// ---- status values: enum(...) of a column in database/model/landbase.model.mjs (prop.Property dimensions from PROPERTY_STATUS)
const model = read('database/model/landbase.model.mjs');
const DIMENSION: Record<string, string> = { SalesStatus: 'SALES', PaymentStatus: 'PAYMENT', ConstructionStatus: 'CONSTRUCTION',
  HandoverStatus: 'HANDOVER', LegalStatus: 'LEGAL', OccupancyStatus: 'OCCUPANCY', WarrantyStatus: 'WARRANTY' };
function allowedStatuses(entity: string, field: string): string[] {
  const [schema, table] = entity.split('.');
  if (entity === 'prop.Property') {
    const dim = DIMENSION[field];
    const m = dim ? model.match(new RegExp(`\\b${dim}: \\[([^\\]]+)\\]`)) : null;
    return m ? [...m[1]!.matchAll(/'([A-Z_]+)'/g)].map((x) => x[1]!) : [];
  }
  const s = model.indexOf(`schema: '${schema}'`);
  if (s < 0) return [];
  const next = model.indexOf('schema: \'', s + 10);
  const block = model.slice(s, next < 0 ? undefined : next);
  const t = block.indexOf(`{ name: '${table}'`);
  if (t < 0) return [];
  const tEnd = block.indexOf('{ name: \'', t + 5);
  const tableText = block.slice(t, tEnd < 0 ? undefined : tEnd);
  const m = tableText.match(new RegExp(`\\b${field} enum\\(([^)]*)\\)`));
  return m ? m[1]!.split(',').map((x) => x.trim()) : [];
}

// ---- permission codes declared by the modules and the platform
const PERMISSIONS = (() => {
  const files = [
    ...readdirSync(join(root, 'src/Modules')).flatMap((m) => {
      const dir = join(root, 'src/Modules', m, `LandBase.Modules.${m}.Contracts`);
      return existsSync(dir) ? readdirSync(dir).filter((n) => n.endsWith('.cs')).map((n) => join(dir, n)) : [];
    }),
    join(root, 'src/Platform/LandBase.Platform.Abstractions/Authorization.cs'),
  ];
  const out = new Set<string>();
  for (const f of files) for (const m of readFileSync(f, 'utf8').matchAll(/"([a-z]+(?:\.[a-z_]+){2,3})"/g)) out.add(m[1]!);
  return out;
})();

const steps = (p: ProcessDefinition) => p.steps;

describe('process catalogue (ADR-119)', () => {
  it('has unique process ids and the four levels', () => {
    const ids = PROCESSES.map((p) => p.id);
    expect(new Set(ids).size).toBe(ids.length);
    for (const level of ['enterprise', 'department', 'module', 'transaction'] as const)
      expect(PROCESSES.some((p) => p.level === level), level).toBe(true);
    for (const p of PROCESSES) expect(processById(p.id)).toBe(p);
  });

  it('covers the required departments, modules and transaction flows', () => {
    const required = ['enterprise.developer',
      'department.sales', 'department.legal', 'department.finance', 'department.project', 'department.procurement', 'department.customer-care',
      'department.marketing', 'department.agency',
      'module.land', 'module.investment', 'module.legal', 'module.project', 'module.property', 'module.pricing', 'module.crm', 'module.sales',
      'module.agency', 'module.contract', 'module.collection', 'module.finance', 'module.accounting', 'module.budget', 'module.procurement',
      'module.construction', 'module.handover', 'module.customer-service', 'module.documents', 'module.marketing',
      'transaction.sales-transaction', 'transaction.contract', 'transaction.receipt', 'transaction.payment-request', 'transaction.purchase-order',
      'transaction.handover-item', 'transaction.legal-document', 'transaction.ticket'];
    for (const id of required) expect(processById(id), id).toBeDefined();
  });

  for (const p of PROCESSES) {
    describe(p.id, () => {
      it('has unique step ids, one start, at least one end, and edges between existing steps', () => {
        const ids = steps(p).map((s) => s.id);
        expect(new Set(ids).size, ids.join(',')).toBe(ids.length);
        expect(steps(p).filter((s) => s.kind === 'start')).toHaveLength(1);
        expect(steps(p).some((s) => s.kind === 'end')).toBe(true);
        for (const e of p.edges) {
          expect(ids, `${e.from} → ${e.to}`).toContain(e.from);
          expect(ids, `${e.from} → ${e.to}`).toContain(e.to);
        }
      });

      it('connects every step: reachable from the start and able to reach an end', () => {
        const out = new Map<string, string[]>();
        const inc = new Map<string, string[]>();
        for (const e of p.edges) {
          out.set(e.from, [...(out.get(e.from) ?? []), e.to]);
          inc.set(e.to, [...(inc.get(e.to) ?? []), e.from]);
        }
        const walk = (from: string[], next: Map<string, string[]>) => {
          const seen = new Set(from);
          const q = [...from];
          while (q.length) for (const n of next.get(q.shift()!) ?? []) if (!seen.has(n)) { seen.add(n); q.push(n); }
          return seen;
        };
        const fromStart = walk(steps(p).filter((s) => s.kind === 'start').map((s) => s.id), out);
        const toEnd = walk(steps(p).filter((s) => s.kind === 'end').map((s) => s.id), inc);
        for (const s of steps(p)) {
          expect(fromStart.has(s.id), `${s.id} not reachable from start`).toBe(true);
          expect(toEnd.has(s.id), `${s.id} cannot reach an end`).toBe(true);
        }
      });

      it('uses only real routes', () => {
        for (const r of p.routes ?? []) expect(routePrefixExists(r), r).toBe(true);
        for (const s of steps(p)) if (s.route) expect(routeExists(s.route), `${s.id}: ${s.route}`).toBe(true);
      });

      it('links only existing processes (subprocess, children)', () => {
        for (const c of p.children ?? []) expect(processById(c), c).toBeDefined();
        for (const s of steps(p)) {
          if (s.kind === 'subprocess') expect(s.subprocess, s.id).toBeTruthy();
          if (s.subprocess) expect(processById(s.subprocess), `${s.id} → ${s.subprocess}`).toBeDefined();
        }
      });

      it('describes every business step and cites where it comes from', () => {
        for (const s of steps(p)) {
          expect(s.purpose.length, s.id).toBeGreaterThan(5);
          expect(s.owner.length, s.id).toBeGreaterThan(0);
          expect(s.source.length, s.id).toBeGreaterThan(0);
          if (s.kind === 'task' || s.kind === 'approval') {
            expect(s.actions.length, `${s.id}: actions`).toBeGreaterThan(0);
            expect(s.exitCriteria.length, `${s.id}: exitCriteria`).toBeGreaterThan(0);
          }
          for (const src of s.source) if (src.includes('/')) expect(existsSync(join(root, src)), `${s.id}: ${src}`).toBe(true);
        }
      });

      it('maps live status only to values the database allows', () => {
        for (const s of steps(p)) {
          if (!s.status) continue;
          const allowed = allowedStatuses(s.status.entity, s.status.field);
          expect(allowed.length, `${s.id}: ${s.status.entity}.${s.status.field} not found in the model`).toBeGreaterThan(0);
          for (const v of [...(s.status.reached ?? []), ...(s.status.current ?? []), ...(s.status.failed ?? [])])
            expect(allowed, `${s.id}: ${s.status.entity}.${s.status.field} = ${v}`).toContain(v);
        }
      });

      it('names only declared permission codes', () => {
        for (const s of steps(p)) for (const perm of s.permissions ?? []) expect(PERMISSIONS.has(perm), `${s.id}: ${perm}`).toBe(true);
      });
    });
  }

  it('reaches every process from the enterprise flow (children and subprocess links)', () => {
    const seen = new Set(['enterprise.developer']);
    const q = ['enterprise.developer'];
    while (q.length) {
      const p = processById(q.shift()!)!;
      const next = [...(p.children ?? []), ...p.steps.flatMap((s) => (s.subprocess ? [s.subprocess] : []))];
      for (const n of next) if (!seen.has(n)) { seen.add(n); q.push(n); }
    }
    expect(PROCESSES.map((p) => p.id).filter((id) => !seen.has(id))).toEqual([]);
  });

  it('every transaction flow follows a live status', () => {
    for (const p of PROCESSES.filter((x) => x.level === 'transaction')) {
      const mapped = p.steps.filter((s) => s.status);
      expect(mapped.length, p.id).toBeGreaterThan(0);
    }
  });

  it('finds the processes of a screen, most specific first', () => {
    expect(processesForRoute('/app/contracts/12')[0]!.id).toBe('transaction.contract');
    expect(processesForRoute('/app/transactions/7')[0]!.id).toBe('transaction.sales-transaction');
    expect(processesForRoute('/app/pur/orders/3')[0]!.id).toBe('transaction.purchase-order');
    expect(processesForRoute('/app/land/parcels')[0]!.id).toBe('module.land');
    expect(processesForRoute('/app').map((p) => p.id)).toEqual(['enterprise.developer']);
    expect(processesForRoute('/app/contracts/12').at(-1)!.id).toBe('enterprise.developer');
    expect(routeMatches('/app/contracts/:id', '/app/contracts/5?tab=1')).toBe(true);
    expect(routeMatches('/app/contracts', '/app/contract-templates')).toBe(false);
  });

  it('gives every menu screen of a business module at least one process', () => {
    const skip = /^\/app(\/(admin(\/.*)?|help|security|notifications|map|processes|report-studio|dashboards|targets|hr\/org|ast\/assets|crm-duplicates))?$/;
    const missing = navigation.flatMap((g) => g.items.map((i) => i.to)).filter((to) => !skip.test(to) && processesForRoute(to).length < 2);
    expect(missing).toEqual([]);
  });
});
