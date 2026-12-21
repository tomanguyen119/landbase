import { backEdgeKeys } from '../../design-system/FlowDiagramLayout';
import type { ProcessDefinition, StepState } from '../../platform/processes/types';

/** The live status of one record: entity name as in ProcessStep.status.entity (e.g. "SalesTransaction") and its current status value. */
export type RecordStatus = { entity: string; value: string };

export type StepStates = {
  states: Record<string, StepState>;
  /** No step maps the given status value: the diagram can only show "pending" – the UI says so instead of guessing. */
  unmapped: boolean;
  /** Steps the record is waiting at. */
  current: string[];
};

/**
 * Live overlay (ADR-121): the state of every step of a transaction process for one record, from the step.status mappings only.
 * Order of precedence for a mapped step: failed → error, current → current, reached → done, otherwise pending.
 * Steps still pending (no mapping, or a mapping that does not list the value) are inferred from the graph, never invented:
 * - an ancestor (over normal / parallel edges, loops ignored) of a done, current or failed step is done when required, skipped when optional
 *   or exception-only (we cannot know whether an optional step happened);
 * - a step after an error (downstream over non-exception edges, still pending) is blocked;
 * - every other step stays pending.
 * Several statuses (e.g. the transaction and its contract) can be passed; each maps only the steps of its own entity.
 */
export function computeStepStates(process: ProcessDefinition, status: RecordStatus | RecordStatus[] | null | undefined): StepStates {
  const list = (Array.isArray(status) ? status : status ? [status] : []).filter((s) => s.entity && s.value);
  const states: Record<string, StepState> = {};
  let matchedAny = false;
  for (const step of process.steps) {
    states[step.id] = 'pending';
    const m = step.status;
    if (!m) continue;
    const s = list.find((x) => x.entity === m.entity);
    if (!s) continue;
    if (m.failed?.includes(s.value)) { states[step.id] = 'error'; matchedAny = true; }
    else if (m.current?.includes(s.value)) { states[step.id] = 'current'; matchedAny = true; }
    else if (m.reached?.includes(s.value)) { states[step.id] = 'done'; matchedAny = true; }
  }

  const ids = new Set(process.steps.map((s) => s.id));
  const back = backEdgeKeys([...ids], process.edges.filter((e) => (e.kind ?? 'normal') !== 'data'));
  const preds = new Map<string, string[]>(), succs = new Map<string, string[]>();
  for (const e of process.edges) {
    if (!ids.has(e.from) || !ids.has(e.to)) continue;
    const kind = e.kind ?? 'normal';
    if (kind === 'data' || kind === 'exception' || back.has(`${e.from}\u0000${e.to}`)) continue;
    if (kind !== 'optional') (preds.get(e.to) ?? preds.set(e.to, []).get(e.to)!).push(e.from);
    (succs.get(e.from) ?? succs.set(e.from, []).get(e.from)!).push(e.to);
  }
  const necessity = new Map(process.steps.map((s) => [s.id, s.necessity ?? 'required']));
  const walk = (starts: string[], next: Map<string, string[]>) => {
    const seen = new Set<string>();
    const stack = [...starts];
    while (stack.length) {
      const id = stack.pop()!;
      for (const n of next.get(id) ?? []) if (!seen.has(n)) { seen.add(n); stack.push(n); }
    }
    return seen;
  };

  const reached = process.steps.filter((s) => states[s.id] !== 'pending').map((s) => s.id);
  for (const id of walk(reached, preds)) {
    if (states[id] !== 'pending') continue;
    states[id] = necessity.get(id) === 'required' ? 'done' : 'skipped';
  }
  const errors = process.steps.filter((s) => states[s.id] === 'error').map((s) => s.id);
  for (const id of walk(errors, succs)) if (states[id] === 'pending') states[id] = 'blocked';

  return {
    states,
    unmapped: list.length > 0 && !matchedAny,
    current: process.steps.filter((s) => states[s.id] === 'current').map((s) => s.id),
  };
}
