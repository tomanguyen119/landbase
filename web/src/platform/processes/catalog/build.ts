import type { EdgeKind, ProcessEdge, ProcessStep, StepKind } from '../types';

/**
 * Small builders for the process catalogue (ADR-119): every list field of a step defaults to empty so a definition only spells out what it
 * knows; the catalogue test (catalog.test.ts) then checks ids, edges, routes, statuses and permissions against the real code.
 */
type StepInput = Omit<Partial<ProcessStep>, 'id' | 'label' | 'kind'> & Pick<ProcessStep, 'purpose' | 'owner' | 'source'>;

export function step(id: string, label: string, kind: StepKind, s: StepInput): ProcessStep {
  return {
    id, label, kind, inputs: [], actions: [], creates: [], updates: [], nextModules: [], exitCriteria: [], ...s,
  };
}

/** Start / end events need no business content beyond the purpose. */
export const start = (id = 'start', label = 'Bắt đầu', purpose = 'Điểm bắt đầu quy trình.', source: string[] = ['ADR-119']) =>
  step(id, label, 'start', { purpose, owner: '—', source });
export const end = (id = 'end', label = 'Kết thúc', purpose = 'Quy trình hoàn tất.', source: string[] = ['ADR-119']) =>
  step(id, label, 'end', { purpose, owner: '—', source });

/** A subprocess node pointing at another ProcessDefinition (drill-down). */
export function sub(id: string, label: string, subprocess: string, s: Omit<StepInput, 'source'> & { source?: string[] }): ProcessStep {
  const { source, ...rest } = s;
  return step(id, label, 'subprocess', { ...rest, subprocess, source: source ?? ['ADR-119'] });
}

/** Edges a→b→c… of one kind. */
export function chain(ids: string[], kind: EdgeKind = 'normal'): ProcessEdge[] {
  return ids.slice(1).map((to, i) => ({ from: ids[i]!, to, ...(kind === 'normal' ? {} : { kind }) }));
}

export const edge = (from: string, to: string, label?: string, kind?: EdgeKind): ProcessEdge =>
  ({ from, to, ...(label ? { label } : {}), ...(kind ? { kind } : {}) });
