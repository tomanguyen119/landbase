import { useMutation, useQuery } from '@tanstack/react-query';
import { http } from '../../platform/http/client';

export type ChatReply = {
  conversationId: number; messageId: number; answer: string; status: string; contextStatus: string; toolsUsed: string[];
  model: string | null; fallbackUsed: boolean; notices: string[]; agent?: string; agentName?: string;
  /** ADR-099: the version of the agent's prompt that answered, and how the agent was chosen (PRESET, CONTEXT, LEXICON, DEFAULT). */
  promptVersion?: number | null; routeMethod?: string | null;
  /** Deterministic check that every figure in the answer comes from the data the tools returned (ADR-100). */
  grounding?: ChatGrounding | null;
};
export type ChatGrounding = { status: string; checked: number; unmatched: string[]; warning: string | null };
export type ChatTurn = {
  role: 'user' | 'assistant'; text: string; status?: string; toolsUsed?: string[]; notices?: string[]; agentName?: string; promptVersion?: number | null;
  grounding?: string;
};

/** Grounding statuses that must be shown next to the answer: some figures could not be traced to the data (ADR-100). */
export const isFlaggedGrounding = (status?: string | null): status is 'PARTIAL' | 'UNGROUNDED' => status === 'PARTIAL' || status === 'UNGROUNDED';

/** Statuses where the assistant did not answer normally: shown as a notice, never as a fact. */
export const isRefusal = (status?: string) => status === 'BLOCKED_FORBIDDEN_ACTION' || status === 'MODEL_REFUSED';

export function useChat() {
  return useMutation({
    mutationFn: (b: { conversationId: number | null; message: string; context: { type: string; id: number } | null; agent?: string | null }) =>
      http.post<ChatReply>('/ai/chat', b),
  });
}

export type Conversation = { id: number; channel: string; title: string; contextStatus: string; status: string; createdAt: string; updatedAt: string | null };
export type StoredMessage = { id: number; role: string; content: string | null; contentRedacted: boolean; model: string | null; fallbackUsed: boolean;
  stopReason: string | null; createdAt: string; agentCode?: string | null; promptVersion?: number | null; groundingStatus?: string };

/** The user's own earlier conversations (newest first); only loaded while the history list is open. */
export function useConversations(enabled: boolean) {
  return useQuery({ queryKey: ['ai', 'conversations'], queryFn: ({ signal }) => http.get<Conversation[]>('/ai/conversations', undefined, signal), enabled });
}

/** Stored messages back to chat turns. Content may have been redacted when it was logged (PII): say so instead of showing nothing. */
export function toTurns(messages: StoredMessage[], redactedText: string): ChatTurn[] {
  return messages.map((m) => {
    const turn: ChatTurn = { role: m.role === 'USER' ? 'user' : 'assistant', text: m.content ?? redactedText };
    if (m.role !== 'USER' && m.promptVersion != null) turn.promptVersion = m.promptVersion;
    if (isFlaggedGrounding(m.groundingStatus)) turn.grounding = m.groundingStatus;
    return turn;
  });
}

export function loadMessages(id: number) {
  return http.get<StoredMessage[]>(`/ai/conversations/${id}/messages`);
}
