import type { TFunction } from 'i18next';
import { cx } from '../../../design-system';
import { isHttpError } from '../../../platform/http/errors';

export const inputCls = 'rounded-md border border-line-strong bg-surface px-2 py-1.5 text-sm';

export function Select({ label, value, onChange, options, t, prefix, allowEmpty }: {
  label: string; value: string; onChange: (v: string) => void; options: readonly string[]; t: TFunction; prefix: string; allowEmpty?: string;
}) {
  return (
    <label className="flex flex-col gap-1 text-sm font-medium">
      {label}
      <select className={inputCls} value={value} onChange={(e) => onChange(e.target.value)}>
        {allowEmpty !== undefined && <option value="">{allowEmpty}</option>}
        {options.map((o) => (
          <option key={o} value={o}>
            {t(`${prefix}.${o}`, { defaultValue: o })}
          </option>
        ))}
      </select>
    </label>
  );
}

const tone: Record<string, string> = {
  ACTIVE: 'bg-success-soft text-success', NEW: 'bg-info-soft text-info', CONTACTING: 'bg-info-soft text-info', QUALIFIED: 'bg-success-soft text-success',
  CONVERTED: 'bg-success-soft text-success', UNQUALIFIED: 'bg-surface-2 text-ink-muted', LOST: 'bg-surface-2 text-ink-muted',
  DUPLICATE: 'bg-warning-soft text-warning', INACTIVE: 'bg-surface-2 text-ink-muted', MERGED: 'bg-surface-2 text-ink-muted',
};

export function CrmStatus({ status, t }: { status: string; t: TFunction }) {
  return <span className={cx('rounded px-1.5 py-0.5 text-xs font-medium', tone[status] ?? 'bg-surface-2')}>{t(`crm.status.${status}`, { defaultValue: status })}</span>;
}

/** Ids of visible duplicate candidates from a 409 CRM_DUPLICATE_SUSPECTED (06 §2); empty when the match is not visible (BQ-37). */
export function duplicateCandidates(error: unknown): number[] | null {
  if (!isHttpError(error) || error.code !== 'CRM_DUPLICATE_SUSPECTED') return null;
  return (error.details?.candidates ?? []).map(Number);
}

export const splitCodes = (s: string) => s.split(',').map((x) => x.trim().toUpperCase()).filter(Boolean);
