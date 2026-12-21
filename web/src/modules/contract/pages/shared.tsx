import type { TFunction } from 'i18next';
import { useTranslation } from 'react-i18next';
import { Badge, type Tone } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { formatDate } from '../../../platform/format';
import { useLegalEntityStore } from '../../../platform/legal-entity/legalEntityStore';
import type { ContractCheck } from '../api';
import { useServerText } from '../../../domain-ui/serverText';
import { checkSummary } from '../logic';

/** Today in the business time zone (UTC+7), for defaults only. */
export const businessToday = (now: Date = new Date()) => new Date(now.getTime() + 7 * 3600_000).toISOString().slice(0, 10);

/** The single working legal entity (records are created in one), or null when the user works on several. */
export function useWorkingLegalEntity(): number | null {
  const current = useLegalEntityStore((s) => s.current);
  const me = useAuthStore((s) => s.me);
  if (current && current !== 'ALL') return Number(current);
  return me?.workingLegalEntityIds.length === 1 ? (me.workingLegalEntityIds[0] ?? null) : null;
}

/** Status → badge tone (the text carries the meaning; the tone only reinforces it). */
const tone: Record<string, Tone> = {
  DRAFT: 'neutral', LEGAL_REVIEW: 'info', PENDING_APPROVAL: 'warning', APPROVED: 'info', SIGNED: 'signed', CANCELLED: 'neutral', REJECTED: 'danger',
  RETIRED: 'neutral', ACTIVE: 'success', REVOKED: 'neutral', PASS: 'success', WARN: 'warning', FAIL: 'danger',
};

export function CtrStatus({ status, t }: { status: string; t: TFunction }) {
  return <Badge tone={tone[status] ?? 'neutral'} dot>{t(`ctr.status.${status}`, { defaultValue: status })}</Badge>;
}

/** The latest run of the ten checks (03 §2.5 #3): FAIL blocks review, approval and signing; WARN needs a legal note. */
export function ChecksTable({ checks }: { checks: ContractCheck[] }) {
  const { t } = useTranslation();
  const serverText = useServerText();
  if (checks.length === 0) return <p className="text-sm text-ink-muted">{t('ctr.check.none')}</p>;
  const s = checkSummary(checks);
  const first = checks[0]!;
  return (
    <>
      <p className="mb-2 text-sm text-ink-muted">
        {t('ctr.check.summary', { run: first.runNo, version: first.versionNo, date: formatDate(first.asOfDate), pass: s.pass, warn: s.warn,
          fail: s.fail })}
      </p>
      <div className="overflow-x-auto scrollbar-thin">
        <table className="w-full text-sm">
          <caption className="sr-only">{t('ctr.check.title')}</caption>
          <tbody>
            {checks.map((c) => (
              <tr key={c.checkCode} className="border-t border-line align-top first:border-t-0">
                <th scope="row" className="px-3 py-1.5 text-left font-medium text-ink">{t(`ctr.check.code.${c.checkCode}`, { defaultValue: c.checkCode })}</th>
                <td className="px-3 py-1.5"><CtrStatus status={c.result} t={t} /></td>
                <td className="px-3 py-1.5 text-ink-muted">{serverText(c.message)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </>
  );
}

/** Styling of a native file input in the design-system look (button part as a secondary button). */
export const fileInputCls = 'block w-full min-w-0 text-sm text-ink-muted file:mr-3 file:cursor-pointer file:rounded-md file:border file:border-line-strong '
  + 'file:bg-surface file:px-3 file:py-1.5 file:text-sm file:font-medium file:text-ink hover:file:bg-surface-2 '
  + 'focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-focus';

/** A file input; the file is uploaded to the document store by the caller on submit. */
export function FileInput({ label, onChange, accept = '.pdf,.docx,.png,.jpg,.jpeg' }: { label: string; onChange: (f: File | null) => void; accept?: string }) {
  return (
    <label className="flex flex-col gap-1 text-sm">
      <span className="font-medium text-ink">{label}</span>
      <input type="file" accept={accept} className={fileInputCls} onChange={(e) => onChange(e.target.files?.[0] ?? null)} />
    </label>
  );
}
