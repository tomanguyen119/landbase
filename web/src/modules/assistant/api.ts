import { useMutation } from '@tanstack/react-query';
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
