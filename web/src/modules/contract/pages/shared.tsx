import type { TFunction } from 'i18next';
import { useTranslation } from 'react-i18next';
import { cx } from '../../../design-system';
import { palette } from '../../../design-system/tokens';
import { defaults } from '../../../domain-ui/propertyStatus';
import { useTheme } from '../../../platform/theme';
import { useAuthStore } from '../../../platform/auth/authStore';
import { formatDate } from '../../../platform/format';
import { useLegalEntityStore } from '../../../platform/legal-entity/legalEntityStore';
import type { ContractCheck } from '../api';
import { useServerText } from '../../../domain-ui/serverText';
import { checkSummary } from '../logic';

export const inputCls = 'rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm';

/** Today in the business time zone (UTC+7), for defaults only. */
export const businessToday = (now: Date = new Date()) => new Date(now.getTime() + 7 * 3600_000).toISOString().slice(0, 10);

/** The single working legal entity (records are created in one), or null when the user works on several. */
export function useWorkingLegalEntity(): number | null {
  const current = useLegalEntityStore((s) => s.current);
  const me = useAuthStore((s) => s.me);
  if (current && current !== 'ALL') return Number(current);
  return me?.workingLegalEntityIds.length === 1 ? (me.workingLegalEntityIds[0] ?? null) : null;
}

const tone: Record<string, string> = {
  DRAFT: 'bg-surface-2 text-ink-muted', LEGAL_REVIEW: 'bg-info-soft text-info-fg', PENDING_APPROVAL: 'bg-warning-soft text-warning-fg',
  APPROVED: 'bg-info-soft text-info-fg', SIGNED: 'bg-success-soft text-success-fg', CANCELLED: 'bg-surface-2 text-ink-muted', REJECTED: 'bg-danger-soft text-danger-fg',
  RETIRED: 'bg-surface-2 text-ink-muted', ACTIVE: 'bg-success-soft text-success-fg', REVOKED: 'bg-surface-2 text-ink-muted',
  PASS: 'bg-success-soft text-success-fg', WARN: 'bg-warning-soft text-warning-fg', FAIL: 'bg-danger-soft text-danger-fg',
};

/** A signed contract wears the "Đã ký hợp đồng" token of the unit and transaction (indigo, 08 §2.2), so one state has one colour everywhere. */
export function CtrStatus({ status, t }: { status: string; t: TFunction }) {
  const mode = useTheme((m) => m.mode);
  const signed = status === 'SIGNED' ? palette[defaults.SALES.CONTRACT_SIGNED!.token][mode] : null;
  return (
    <span className={cx('lb-pill', !signed && (tone[status] ?? 'bg-surface-2'))} style={signed ? { color: signed.fg, backgroundColor: signed.bg } : undefined}>
      {t(`ctr.status.${status}`, { defaultValue: status })}</span>
  );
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
      <table className="w-full text-sm">
        <tbody>
          {checks.map((c) => (
            <tr key={c.checkCode} className="border-t border-line align-top">
              <td className="px-3 py-1 font-medium">{t(`ctr.check.code.${c.checkCode}`, { defaultValue: c.checkCode })}</td>
              <td className="px-3 py-1"><CtrStatus status={c.result} t={t} /></td>
              <td className="px-3 py-1 text-ink-muted">{serverText(c.message)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </>
  );
}

/** A file input; the file is uploaded to the document store by the caller on submit. */
export function FileInput({ label, onChange }: { label: string; onChange: (f: File | null) => void }) {
  return (
    <label className="flex flex-col gap-1 text-sm">
      <span className="font-medium">{label}</span>
      <input type="file" accept=".pdf,.docx,.png,.jpg,.jpeg" className="text-sm" onChange={(e) => onChange(e.target.files?.[0] ?? null)} />
    </label>
  );
}
