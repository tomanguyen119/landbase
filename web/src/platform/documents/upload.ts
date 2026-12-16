import { http } from '../http/client';

export type StoredDocument = { id: number; title: string; category: string; confidentiality: string; currentVersionNo: number; status: string };

/** Uploads one file to the document store (/doc/documents). The file is scanned server-side before anyone can download it. */
export function uploadDocument(file: File, meta: { title: string; category: string; confidentiality: 'INTERNAL' | 'PII' | 'LEGAL_CONFIDENTIAL' }) {
  const form = new FormData();
  form.set('file', file);
  form.set('title', meta.title);
  form.set('category', meta.category);
  form.set('confidentiality', meta.confidentiality);
  return http.upload<StoredDocument>('/doc/documents', form);
}
