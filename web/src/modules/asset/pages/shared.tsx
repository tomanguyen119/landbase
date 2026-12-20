import type { TFunction } from 'i18next';
import { cx } from '../../../design-system';

export const inputCls = 'rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm';
const tone: Record<string, string> = { ACTIVE: 'bg-success-soft text-success-fg', PENDING_DISPOSAL: 'bg-warning-soft text-warning-fg', DISPOSED: 'bg-surface-2 text-ink-muted' };
export function AstStatus({ status, t }: { status: string; t: TFunction }) {
  return <span className={cx('lb-pill', tone[status] ?? 'bg-surface-2')}>{t(`ast.statuses.${status}`, { defaultValue: status })}</span>;
}
