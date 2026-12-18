import { useQuery } from '@tanstack/react-query';
import { Sparkles } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Button } from '../design-system';
import { http } from '../platform/http/client';
import { useCan } from '../platform/permissions/useCan';

/** A draft written by AI (ADR-072). Nothing was sent or saved: the person edits it and uses the normal screen. */
export type AiDraftReply = { draft: string; status: string; model: string | null; fallbackUsed: boolean; notices: string[]; traceId: string };

/**
 * Draft buttons show only when the server says drafting can run for this user now (assistant permission, AI on, a model allowed for the
 * data). The module's own view permission is checked by the caller.
 */
export function useAiDraftAvailable() {
  const can = useCan('ai.assistant.use');
  const q = useQuery({
    queryKey: ['ai', 'drafts', 'availability'],
    queryFn: ({ signal }) => http.get<{ available: boolean }>('/ai/drafts/availability', undefined, signal),
    enabled: can, staleTime: 60_000, retry: false,
  });
  return can && q.data?.available === true;
}

export function AiDraftButton({ onClick, loading, label }: { onClick: () => void; loading?: boolean; label: string }) {
  return (
    <Button type="button" onClick={onClick} loading={loading}>
      <Sparkles aria-hidden className="mr-1 inline h-4 w-4" />{label}
    </Button>
  );
}

/** Notices of a draft (personal data masked, suspicious text, missing amount…) – shown above the text, never hidden. */
export function AiDraftNotices({ notices }: { notices: string[] }) {
  if (notices.length === 0) return null;
  return (
    <ul className="mb-1 list-disc pl-5 text-xs text-warning" role="status">
      {notices.map((n) => <li key={n}>{n}</li>)}
    </ul>
  );
}

/** The editable draft box, labelled as an AI suggestion to check before sending. */
export function AiDraftTextarea({ id, value, onChange, notices, rows = 6 }: { id: string; value: string; onChange: (v: string) => void; notices: string[];
  rows?: number }) {
  const { t } = useTranslation();
  return (
    <div className="flex flex-col gap-1">
      <label htmlFor={id} className="text-sm font-medium text-warning">{t('aiDraft.label')}</label>
      <AiDraftNotices notices={notices} />
      <textarea id={id} rows={rows} className="rounded-md border border-warning bg-surface px-2 py-1 text-sm" value={value}
        onChange={(e) => onChange(e.target.value)} />
    </div>
  );
}
