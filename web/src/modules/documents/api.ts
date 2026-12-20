import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';
import { useLegalEntityStore } from '../../platform/legal-entity/legalEntityStore';

/** Document library (06 §3.4): readable classes only, versions append-only, downloads through short-lived signed links (audited). */
export type DocVersion = { versionNo: number; fileName: string; contentType: string; fileSize: number; sha256: string; scanStatus: string; changeNote: string | null;
  uploadedBy: number; createdAt: string };
export type Doc = { id: number; legalEntityId: number; title: string; category: string; confidentiality: string; description: string | null; currentVersionNo: number;
  status: string; createdAt: string; createdBy?: number | null; versions?: DocVersion[] | null };
export const DOC_CATEGORIES = ['LEGAL', 'CONTRACT', 'IDENTITY', 'PROPERTY', 'HANDOVER', 'TEMPLATE', 'FINANCE', 'EVIDENCE', 'OTHER'] as const;

export const useDocuments = (category: string, search: string, page: number) => {
  const le = useLegalEntityStore((s) => s.current);
  return useQuery({ queryKey: ['doc', 'list', le, category, search, page],
    queryFn: ({ signal }) => http.get<{ items: Doc[]; total: number; page: number; pageSize: number }>('/doc/documents',
      { category: category || undefined, search: search || undefined, page, pageSize: 50 }, signal) });
};
export const useDocument = (id: number | null) => useQuery({ queryKey: ['doc', 'one', id], enabled: !!id,
  queryFn: ({ signal }) => http.get<Doc>(`/doc/documents/${id}`, undefined, signal) });
export const useNewVersion = () => {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (v: { id: number; file: File; changeNote: string }) => {
      const form = new FormData();
      form.set('file', v.file);
      form.set('changeNote', v.changeNote);
      return http.upload<Doc>(`/doc/documents/${v.id}/versions`, form);
    },
    onSuccess: () => qc.invalidateQueries({ queryKey: ['doc'] }),
  });
};

export type DownloadLink = { url: string; expiresAt: string; versionNo: number };

/** Signed link (valid a few minutes, audited) to one version; the server refuses classes the user may not read. */
export const getDownloadLink = (id: number, version?: number) =>
  http.get<DownloadLink>(`/doc/documents/${id}/download-url`, version ? { version } : undefined);

/** Asks for a signed link (valid a few minutes) and opens it; the server refuses classes the user may not read. */
export async function openDocument(id: number, version?: number) {
  const link = await getDownloadLink(id, version);
  window.open(link.url, '_blank', 'noopener');
}

/** Image types the browser shows inline in an <img> (no SVG: it is a document, not a picture). */
const PREVIEW_IMAGES = ['image/png', 'image/jpeg', 'image/gif', 'image/webp', 'image/bmp'];
export type PreviewKind = 'image' | 'pdf' | 'none';
/** What the preview drawer can show for a version, from the stored content type (file name as a fallback). */
export function previewKind(contentType: string, fileName = ''): PreviewKind {
  const ct = contentType.toLowerCase().split(';')[0]!.trim();
  const ext = fileName.toLowerCase().split('.').pop() ?? '';
  if (PREVIEW_IMAGES.includes(ct) || (ct === 'application/octet-stream' && ['png', 'jpg', 'jpeg', 'gif', 'webp', 'bmp'].includes(ext))) return 'image';
  if (ct === 'application/pdf' || (ct === 'application/octet-stream' && ext === 'pdf')) return 'pdf';
  return 'none';
}

export type FileFamily = 'image' | 'pdf' | 'word' | 'sheet' | 'archive' | 'text' | 'other';
/** Family of a file for its icon. */
export function fileFamily(contentType: string, fileName = ''): FileFamily {
  const ct = contentType.toLowerCase();
  const ext = fileName.toLowerCase().split('.').pop() ?? '';
  if (ct.startsWith('image/') || ['png', 'jpg', 'jpeg', 'gif', 'webp', 'bmp', 'tif', 'tiff', 'heic'].includes(ext)) return 'image';
  if (ct === 'application/pdf' || ext === 'pdf') return 'pdf';
  if (ct.includes('wordprocessing') || ct === 'application/msword' || ['doc', 'docx', 'odt', 'rtf'].includes(ext)) return 'word';
  if (ct.includes('spreadsheet') || ct === 'application/vnd.ms-excel' || ct === 'text/csv' || ['xls', 'xlsx', 'ods', 'csv'].includes(ext)) return 'sheet';
  if (ct.includes('zip') || ct.includes('compressed') || ['zip', '7z', 'rar'].includes(ext)) return 'archive';
  if (ct.startsWith('text/') || ['txt'].includes(ext)) return 'text';
  return 'other';
}

/** Human-readable file size. */
export function fileSize(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / 1024 / 1024).toFixed(1)} MB`;
}

/** External share links (ADR-070): one version, time-limited, optional download limit; the token is in the creation answer only. */
export type ShareLink = { id: number; documentId: number; versionNo: number; expiresAt: string; maxDownloads: number | null; downloadCount: number;
  note: string | null; status: string; state: 'ACTIVE' | 'EXPIRED' | 'REVOKED' | 'LIMIT_REACHED'; createdAt: string; revokedAt: string | null };
export type CreatedShareLink = { id: number; versionNo: number; token: string; url: string; expiresAt: string; maxDownloads: number | null };
export const SHARE_DURATIONS_HOURS = [1, 24, 72, 168, 336, 720] as const;

export const useShareLinks = (documentId: number | null) => useQuery({ queryKey: ['doc', 'share', documentId], enabled: !!documentId,
  queryFn: ({ signal }) => http.get<{ items: ShareLink[]; maxDays: number }>(`/doc/documents/${documentId}/share-links`, undefined, signal) });
export const useCreateShareLink = () => {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (v: { documentId: number; versionNo?: number; expiresInHours: number; maxDownloads?: number; note?: string }) =>
      http.post<CreatedShareLink>(`/doc/documents/${v.documentId}/share-links`,
        { versionNo: v.versionNo, expiresInHours: v.expiresInHours, maxDownloads: v.maxDownloads, note: v.note }),
    onSuccess: (_d, v) => qc.invalidateQueries({ queryKey: ['doc', 'share', v.documentId] }),
  });
};
export const useRevokeShareLink = () => {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (v: { id: number; documentId: number }) => http.post<ShareLink>(`/doc/share-links/${v.id}/revoke`),
    onSuccess: (_d, v) => qc.invalidateQueries({ queryKey: ['doc', 'share', v.documentId] }),
  });
};

/** Durations offered for a link, never above the server's maximum. */
export const shareDurations = (maxDays: number) => SHARE_DURATIONS_HOURS.filter((h) => h <= maxDays * 24);

/** Absolute link for the recipient (the API answers with a path on this origin). */
export const absoluteShareUrl = (url: string, origin: string) => new URL(url, origin).toString();
