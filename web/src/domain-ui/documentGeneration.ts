import { useQuery } from '@tanstack/react-query';
import { http } from '../platform/http/client';
import { useIdempotentMutation } from '../platform/http/idempotency';
import { useLegalEntityStore } from '../platform/legal-entity/legalEntityStore';

/** The document types generated from approved .docx merge templates (ADR-085). */
export const GENERATED_DOCUMENT_TYPES = [
  'SALE_CONTRACT', 'DEPOSIT_AGREEMENT', 'PAYMENT_NOTICE', 'HANDOVER_NOTICE', 'HANDOVER_MINUTES', 'LATE_PENALTY_NOTICE',
  'PAYMENT_METHOD_AMENDMENT',
] as const;
export type GeneratedDocumentType = (typeof GENERATED_DOCUMENT_TYPES)[number];

export type GeneratedDocument = {
  id: number; documentType: GeneratedDocumentType; sourceEntity: string; sourceId: number; sourceReference: string; templateId: number;
  templateCode: string; templateVersionNo: number; documentId: number; documentVersionNo: number; fileName: string; dataSha256: string;
  fileSha256: string; containsPii: boolean; createdBy: number | null; createdAt: string;
};

export function useGeneratedDocuments(documentType: GeneratedDocumentType, recordId: number, enabled = true) {
  const le = useLegalEntityStore((s) => s.current);
  return useQuery({
    queryKey: ['ctr', 'generated-documents', le, documentType, recordId],
    queryFn: ({ signal }) => http.get<GeneratedDocument[]>('/ctr/documents', { documentType, recordId }, signal),
    enabled,
  });
}

/** Generates a document (a new version of the same file when generated again). Changes no business status: only the lists are refreshed. */
export const useGenerateDocument = () =>
  useIdempotentMutation(
    (v: { documentType: GeneratedDocumentType; recordId: number; templateId?: number }, idempotencyKey) =>
      http.post<GeneratedDocument>('/ctr/documents/generate', v, { idempotencyKey }),
    [['ctr', 'generated-documents'], ['doc']],
  );

/** Asks for a signed link (valid a few minutes) to a version of a stored document and opens it. */
export async function openGeneratedDocument(documentId: number, versionNo?: number) {
  const link = await http.get<{ url: string }>(`/doc/documents/${documentId}/download-url`, versionNo ? { version: versionNo } : undefined);
  window.open(link.url, '_blank', 'noopener');
}

/** Generations newest first; the latest of each stored document is flagged (older ones are earlier versions of the same file). */
export function withLatestFlag(items: GeneratedDocument[]): (GeneratedDocument & { latest: boolean })[] {
  const sorted = [...items].sort((a, b) => b.id - a.id);
  const seen = new Set<number>();
  return sorted.map((x) => {
    const latest = !seen.has(x.documentId);
    seen.add(x.documentId);
    return { ...x, latest };
  });
}

/** Short form of a SHA-256 for display (the full value stays in the audit trail). */
export const shortHash = (hex: string) => (hex.length > 12 ? `${hex.slice(0, 12)}…` : hex);
