import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';

/** SMS / Zalo OA connection (ADR-064). Keys live only in the server's secret store; the API returns whether a channel is configured. */
export type ChannelStatus = { channel: 'SMS' | 'ZALO'; configured: boolean; provider: string | null };
export type MessageLogRow = {
  id: number; channel: string; phoneMasked: string; templateCode: string | null; status: 'SENT' | 'FAILED'; providerMessageId: string | null;
  error: string | null; sourceType: string | null; sourceId: number | null; sentBy: number | null; createdAt: string;
};
export type TestMessage = { channel: 'SMS' | 'ZALO'; phone: string; text?: string; templateId?: string; templateData?: Record<string, string> };
export type MessageResult = { sent: boolean; providerMessageId: string | null; error: string | null };

export const useChannels = () =>
  useQuery({ queryKey: ['core', 'messaging', 'channels'], queryFn: ({ signal }) => http.get<ChannelStatus[]>('/core/messaging/channels', undefined, signal) });
export const useMessageLog = () =>
  useQuery({ queryKey: ['core', 'messaging', 'log'], queryFn: ({ signal }) => http.get<MessageLogRow[]>('/core/messaging/log', undefined, signal) });
export const useSendTest = () => {
  const qc = useQueryClient();
  return useMutation({ mutationFn: (v: TestMessage) => http.post<MessageResult>('/core/messaging/test', v),
    onSettled: () => void qc.invalidateQueries({ queryKey: ['core', 'messaging', 'log'] }) });
};

/** "key=value" lines → Zalo template data; blank lines ignored, the first '=' splits. */
export function parseTemplateData(text: string): Record<string, string> {
  const out: Record<string, string> = {};
  for (const line of text.split('\n')) {
    const i = line.indexOf('=');
    if (i > 0) out[line.slice(0, i).trim()] = line.slice(i + 1).trim();
  }
  return out;
}
