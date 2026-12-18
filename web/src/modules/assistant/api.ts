import { useMutation, useQuery } from '@tanstack/react-query';
import { http } from '../../platform/http/client';

export type ChatReply = {
  conversationId: number; messageId: number; answer: string; status: string; contextStatus: string; toolsUsed: string[];
  model: string | null; fallbackUsed: boolean; notices: string[]; agent?: string; agentName?: string;
};
export type ChatTurn = { role: 'user' | 'assistant'; text: string; status?: string; toolsUsed?: string[]; notices?: string[]; agentName?: string };

/** Statuses where the assistant did not answer normally: shown as a notice, never as a fact. */
export const isRefusal = (status?: string) => status === 'BLOCKED_FORBIDDEN_ACTION' || status === 'MODEL_REFUSED';

export function useChat() {
  return useMutation({
    mutationFn: (b: { conversationId: number | null; message: string; context: { type: string; id: number } | null }) =>
      http.post<ChatReply>('/ai/chat', b),
  });
}

export type Conversation = { id: number; channel: string; title: string; contextStatus: string; status: string; createdAt: string; updatedAt: string | null };
export type StoredMessage = { id: number; role: string; content: string | null; contentRedacted: boolean; model: string | null; fallbackUsed: boolean;
  stopReason: string | null; createdAt: string };

/** The user's own earlier conversations (newest first); only loaded while the history list is open. */
export function useConversations(enabled: boolean) {
  return useQuery({ queryKey: ['ai', 'conversations'], queryFn: ({ signal }) => http.get<Conversation[]>('/ai/conversations', undefined, signal), enabled });
}

/** Stored messages back to chat turns. Content may have been redacted when it was logged (PII): say so instead of showing nothing. */
export function toTurns(messages: StoredMessage[], redactedText: string): ChatTurn[] {
  return messages.map((m) => ({ role: m.role === 'USER' ? 'user' : 'assistant', text: m.content ?? redactedText }));
}

export function loadMessages(id: number) {
  return http.get<StoredMessage[]>(`/ai/conversations/${id}/messages`);
}
