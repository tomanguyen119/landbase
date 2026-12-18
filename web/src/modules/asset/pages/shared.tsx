import type { TFunction } from 'i18next';
import { cx } from '../../../design-system';

export const inputCls = 'rounded-md border border-line-strong bg-surface px-2 py-1.5 text-sm';
const tone: Record<string, string> = { ACTIVE: 'bg-success-soft text-success', PENDING_DISPOSAL: 'bg-warning-soft text-warning', DISPOSED: 'bg-surface-2 text-ink-muted' };
export function AstStatus({ status, t }: { status: string; t: TFunction }) {
  return <span className={cx('rounded px-1.5 py-0.5 text-xs font-medium', tone[status] ?? 'bg-surface-2')}>{t(`ast.status.${status}`, { defaultValue: status })}</span>;
}
