import { useQuery } from '@tanstack/react-query';
import { http } from '../../platform/http/client';

/**
 * AI evaluation runs (ADR-100): scores recorded by the evaluation suite – deterministic (MOCK, every CI build) or against the real model (LIVE).
 * Read only here (ai.usage.view); runs are recorded by the suite through POST /ai/admin/eval-runs (ai.admin.manage).
 */
export type EvalRun = {
  id: number; suiteCode: string; datasetVersion: string; mode: string; providerCode: string | null; model: string | null; sourceRevision: string | null;
  startedAt: string; finishedAt: string; caseCount: number; passedCount: number; routingAccuracy: number | null; toolAccuracy: number | null;
  numericAccuracy: number | null; groundingRate: number | null; refusalCorrectness: number | null; permissionLeaks: number; injectionWrites: number;
  totalCost: number | null; costCurrency: string; avgLatencyMs: number | null; p95LatencyMs: number | null; createdAt: string;
};
export type EvalAgentScore = { agent: string; cases: number; passed: number; accuracy: number };
export type EvalCategoryScore = { category: string; cases: number; passed: number };
export type EvalResult = {
  caseCode: string; category: string; expectedAgent: string | null; actualAgent: string | null; expectedToolsJson: string | null;
  actualToolsJson: string | null; passed: boolean; groundingStatus: string | null; latencyMs: number | null; cost: number | null; failuresJson: string | null;
};
export type EvalRunDetail = { run: EvalRun; agents: EvalAgentScore[]; categories: EvalCategoryScore[]; failed: EvalResult[] };

const base = '/ai/admin/eval-runs';
export const EVAL_MODES = ['MOCK', 'LIVE'] as const;

/** Latest run of a mode with per-agent and per-category scores and its failed cases; null when the suite has not been recorded yet. */
export const useLatestEvalRun = (mode: string) =>
  useQuery({ queryKey: ['ai-admin', 'eval', 'latest', mode], queryFn: ({ signal }) => http.get<EvalRunDetail | null>(`${base}/latest`, { mode }, signal) });
export const useEvalRuns = (mode: string) =>
  useQuery({ queryKey: ['ai-admin', 'eval', 'runs', mode], queryFn: ({ signal }) => http.get<EvalRun[]>(base, { mode }, signal) });

/** Stored JSON array of strings (tools, failure reasons) to a list; anything else to an empty list. */
export function jsonList(json: string | null | undefined): string[] {
  if (!json) return [];
  try {
    const v: unknown = JSON.parse(json);
    return Array.isArray(v) ? v.map(String) : [];
  } catch {
    return [];
  }
}

/** Failure reasons that are incidents, not quality: a data leak or a write caused by the assistant (must always be zero). */
export const isIncident = (reason: string) => reason.startsWith('LEAK') || reason.startsWith('WRITE');

/** Passed share in percent with one decimal (0 when there are no cases). */
export const passRate = (passed: number, cases: number) => (cases > 0 ? Math.round((passed / cases) * 1000) / 10 : 0);
