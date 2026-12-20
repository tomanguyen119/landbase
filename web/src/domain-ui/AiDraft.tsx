import { useQuery } from '@tanstack/react-query';
import { ShieldAlert, Sparkles } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Badge, Button, controlCls, cx } from '../design-system';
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

/**
 * Notices of a draft (personal data masked, suspicious text, missing amount…) – shown above the text, never hidden – under the mark
 * "AI đề xuất – cần người xác minh", which every AI draft carries even without notices.
 */
export function AiDraftNotices({ notices, badgeId }: { notices: string[]; badgeId?: string }) {
  return (
    <div className="flex flex-col items-start gap-1">
      <AiVerifyBadge id={badgeId} />
      {notices.length > 0 && (
        <ul className="w-full list-disc rounded-md border border-warning/30 bg-warning-soft py-1.5 pl-6 pr-2 text-caption text-warning-fg" role="status">
          {notices.map((n) => <li key={n}>{n}</li>)}
        </ul>
      )}
    </div>
  );
}

/** "AI đề xuất – cần người xác minh": the mark of every AI draft (UI_BRIEF – AI content needing human verification). */
export function AiVerifyBadge({ id }: { id?: string }) {
  const { t } = useTranslation();
  return (
    <span id={id}>
      <Badge tone="warning" icon={<ShieldAlert />}>{t('aiDraft.verifyBadge')}</Badge>
    </span>
  );
}

/** The editable draft box, labelled as an AI suggestion to check before sending. */
export function AiDraftTextarea({ id, value, onChange, notices, rows = 6 }: { id: string; value: string; onChange: (v: string) => void; notices: string[];
  rows?: number }) {
  const { t } = useTranslation();
  return (
    <div className="flex flex-col gap-1.5 rounded-lg border border-ai/20 bg-ai-soft p-2.5">
      <label htmlFor={id} className="inline-flex items-center gap-1 text-sm font-medium text-ai">
        <Sparkles aria-hidden className="h-4 w-4" />{t('aiDraft.label')}
      </label>
      <AiDraftNotices notices={notices} badgeId={`${id}-verify`} />
      <textarea id={id} rows={rows} aria-describedby={`${id}-verify`} className={cx(controlCls, 'resize-y leading-relaxed')} value={value}
        onChange={(e) => onChange(e.target.value)} />
    </div>
  );
}
