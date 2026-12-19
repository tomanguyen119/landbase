import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';

/**
 * ADR-099: AI agent definitions versioned per tenant (version 1 = the product prompt in code; DRAFT → confirmed ACTIVE → RETIRED), and usage /
 * cost by agent, user, legal entity, feature, model or day. Changing a definition needs ai.prompt.manage (critical, step-up – the HTTP client
 * asks for the password when the server says so).
 */
export type AgentSummary = { code: string; name: string; role: string; activeVersion: number; source: string; maxActionLevel: string; toolCount: number;
  draftId: number | null; confirmedAt: string | null };
export type AgentToolOption = { code: string; description: string; level: string; requiredPermission: string | null };
export type AgentPromptVersion = { id: number; agentCode: string; versionNo: number; status: string; source: string; displayName: string; role: string;
  scope: string; systemPrompt: string; toolCodes: string[]; requiredPermissions: string[]; maxActionLevel: string; memoryPolicy: string;
  guardrails: string[]; lexicon: string[]; contextTypes: string[]; changeNote: string | null; createdBy: number | null; createdAt: string | null;
  confirmedBy: number | null; confirmedAt: string | null };
export type AgentPromptRequest = { displayName: string; role: string; scope: string; systemPrompt: string; toolCodes: string[];
  requiredPermissions: string[]; maxActionLevel: string; memoryPolicy: string; guardrails: string[]; lexicon: string[]; contextTypes: string[];
  changeNote: string };
export type UsageReportRow = { key: string; label: string; calls: number; tokensIn: number; tokensOut: number; cost: number; errors: number };
export type UsageReport = { periodMonth: string; groupBy: string; calls: number; tokensIn: number; tokensOut: number; cost: number; rows: UsageReportRow[] };
export type UsageReportQuery = { periodMonth: string; groupBy: string; agentCode?: string; userId?: string; legalEntityId?: string; feature?: string };

export const USAGE_GROUPS = ['agent', 'user', 'legalEntity', 'feature', 'model', 'day'] as const;
export const ACTION_LEVELS = ['READ', 'SUGGEST', 'DRAFT'] as const;
export const MEMORY_POLICIES = ['CONVERSATION', 'NONE'] as const;

const base = '/ai/admin';
export const useAgents = () =>
  useQuery({ queryKey: ['ai-agents', 'list'], queryFn: ({ signal }) => http.get<AgentSummary[]>(`${base}/agents`, undefined, signal) });
export const useAgentTools = () =>
  useQuery({ queryKey: ['ai-agents', 'tools'], queryFn: ({ signal }) => http.get<AgentToolOption[]>(`${base}/agents/tools`, undefined, signal) });
export const useAgentVersions = (code: string | null) =>
  useQuery({ queryKey: ['ai-agents', 'versions', code], enabled: !!code,
    queryFn: ({ signal }) => http.get<AgentPromptVersion[]>(`${base}/agents/${code}/versions`, undefined, signal) });

/** Drops empty filters so the query string only carries what the administrator chose. */
export function usageParams(q: UsageReportQuery): Record<string, string> {
  return Object.fromEntries(Object.entries(q).filter(([, v]) => typeof v === 'string' && v.trim() !== '').map(([k, v]) => [k, (v as string).trim()]));
}
export const useUsageReport = (q: UsageReportQuery) =>
  useQuery({ queryKey: ['ai-agents', 'usage', q], queryFn: ({ signal }) => http.get<UsageReport>(`${base}/usage/report`, usageParams(q), signal) });

function useAgentMutation<V>(fn: (v: V) => Promise<unknown>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSuccess: () => qc.invalidateQueries({ queryKey: ['ai-agents'] }) });
}
export const useCreateAgentDraft = () =>
  useAgentMutation((v: { code: string; body: AgentPromptRequest }) => http.post<AgentPromptVersion>(`${base}/agents/${v.code}/drafts`, v.body));
export const useUpdateAgentDraft = () =>
  useAgentMutation((v: { id: number; body: AgentPromptRequest }) => http.put<AgentPromptVersion>(`${base}/agent-prompts/${v.id}`, v.body));
export const useConfirmAgentDraft = () => useAgentMutation((id: number) => http.post(`${base}/agent-prompts/${id}/confirm`));
export const useDiscardAgentDraft = () => useAgentMutation((id: number) => http.post(`${base}/agent-prompts/${id}/discard`));

/** A version as an editable request (lists become one item per line; comma lists for codes). */
export function toRequest(v: AgentPromptVersion, changeNote = ''): AgentPromptRequest {
  return { displayName: v.displayName, role: v.role, scope: v.scope, systemPrompt: v.systemPrompt, toolCodes: [...v.toolCodes],
    requiredPermissions: [...v.requiredPermissions], maxActionLevel: v.maxActionLevel, memoryPolicy: v.memoryPolicy, guardrails: [...v.guardrails],
    lexicon: [...v.lexicon], contextTypes: [...v.contextTypes], changeNote };
}

/** "a, b\nc" → ["a", "b", "c"] without blanks or repeats. */
export function splitList(text: string, separator: RegExp = /[\n,]/): string[] {
  return [...new Set(text.split(separator).map((s) => s.trim()).filter((s) => s.length > 0))];
}
