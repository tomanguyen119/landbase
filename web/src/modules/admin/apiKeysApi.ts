import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';

/** Partner API keys (ADR-069). The full key comes back only from create; the list shows the prefix. */
export type ApiClient = {
  id: number; clientName: string; keyPrefix: string; status: 'ACTIVE' | 'REVOKED'; expiresAt: string | null; lastUsedAt: string | null;
  serviceUserId: number; serviceUserName: string; createdAt: string; revokedAt: string | null; legalEntityIds: number[];
};
export type CreatedApiClient = { id: number; serviceUserId: number; clientName: string; keyPrefix: string; key: string; expiresAt: string | null };
export type NewApiClient = { clientName: string; legalEntityIds: number[]; expiresAt?: string };

const key = ['admin', 'apiClients'];
export const useApiClients = () =>
  useQuery({ queryKey: key, queryFn: ({ signal }) => http.get<ApiClient[]>('/core/api-clients', undefined, signal) });
export const useCreateApiClient = () => {
  const qc = useQueryClient();
  return useMutation({ mutationFn: (v: NewApiClient) => http.post<CreatedApiClient>('/core/api-clients', v),
    onSettled: () => void qc.invalidateQueries({ queryKey: key }) });
};
export const useRevokeApiClient = () => {
  const qc = useQueryClient();
  return useMutation({ mutationFn: (id: number) => http.post(`/core/api-clients/${id}/revoke`),
    onSettled: () => void qc.invalidateQueries({ queryKey: key }) });
};
export const useRevokeAssignment = () => {
  const qc = useQueryClient();
  return useMutation({ mutationFn: (v: { userId: number; assignmentId: number }) => http.del(`/core/users/${v.userId}/role-assignments/${v.assignmentId}`),
    onSettled: () => void qc.invalidateQueries({ queryKey: ['admin'] }) });
};

/** Request body from the create form: trimmed name; the expiry date (yyyy-mm-dd) ends at 23:59:59 Vietnam time. */
export function toNewApiClient(name: string, legalEntityIds: number[], expiryDate: string): NewApiClient {
  const body: NewApiClient = { clientName: name.trim(), legalEntityIds: [...new Set(legalEntityIds)] };
  if (expiryDate) body.expiresAt = new Date(`${expiryDate}T23:59:59+07:00`).toISOString();
  return body;
}

/** A key counts as expired once its expiry has passed (the server refuses it from then on). */
export const isExpired = (c: Pick<ApiClient, 'expiresAt'>, now: Date = new Date()) => c.expiresAt != null && new Date(c.expiresAt) <= now;
