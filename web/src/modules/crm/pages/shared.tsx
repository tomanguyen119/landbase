import type { TFunction } from 'i18next';
import { Badge, Select as DsSelect, type Tone } from '../../../design-system';
import { isHttpError } from '../../../platform/http/errors';

/** Design-system Select fed by a list of codes translated under `prefix` (same props as before ADR-111). */
export function Select({ label, value, onChange, options, t, prefix, allowEmpty, className, required }: {
  label: string; value: string; onChange: (v: string) => void; options: readonly string[]; t: TFunction; prefix: string; allowEmpty?: string;
  className?: string; required?: boolean;
}) {
  return (
    <DsSelect label={label} value={value} onChange={(e) => onChange(e.target.value)} className={className} required={required}
      placeholder={allowEmpty} options={options.map((o) => ({ value: o, label: t(`${prefix}.${o}`, { defaultValue: o }) }))} />
  );
}

const tone: Record<string, Tone> = {
  ACTIVE: 'success', NEW: 'info', CONTACTING: 'info', QUALIFIED: 'success', CONVERTED: 'success', UNQUALIFIED: 'neutral', LOST: 'neutral',
  DUPLICATE: 'warning', INACTIVE: 'neutral', MERGED: 'neutral',
};

export function CrmStatus({ status, t }: { status: string; t: TFunction }) {
  return <Badge tone={tone[status] ?? 'neutral'} dot>{t(`crm.status.${status}`, { defaultValue: status })}</Badge>;
}

/** Ids of visible duplicate candidates from a 409 CRM_DUPLICATE_SUSPECTED (06 §2); empty when the match is not visible (BQ-37). */
export function duplicateCandidates(error: unknown): number[] | null {
  if (!isHttpError(error) || error.code !== 'CRM_DUPLICATE_SUSPECTED') return null;
  return (error.details?.candidates ?? []).map(Number);
}

export const splitCodes = (s: string) => s.split(',').map((x) => x.trim().toUpperCase()).filter(Boolean);
