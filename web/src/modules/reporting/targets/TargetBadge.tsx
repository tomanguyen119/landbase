import { useTranslation } from 'react-i18next';
import { cx } from '../../../design-system';
import { formatCompact, formatFull, type Unit } from '../../../design-system/charts';
import { achievementTone, type TargetComparison } from './api';

const toneCls = { good: 'text-success-fg', warn: 'text-warning-fg', bad: 'text-danger-fg' } as const;
export const formatAchievement = (p: number | null) => p === null ? '—' : `${new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 1 }).format(p)} %`;

/** "Vs target" line under a KPI (ADR-102): plan, % achieved, variance – or why there is no comparison (never a guessed number). */
export function TargetBadge({ target, unit }: { target: TargetComparison | null | undefined; unit: Unit }) {
  const { t } = useTranslation();
  if (!target || target.status === 'NO_TARGET') return null;
  if (target.status !== 'OK')
    return <div className="text-footnote text-ink-subtle" data-testid="target-status">{t(`targets.status.${target.status}`)}</div>;
  const tone = achievementTone(target.achievementPct);
  return (
    <div className="text-footnote text-ink-muted" data-testid="target-badge" title={`${t('targets.plan')}: ${formatFull(target.target, unit)}`}>
      {t('targets.plan')} {formatCompact(target.target, unit, true)}
      {' · '}<span className={cx('font-medium', tone && toneCls[tone])}>{t('targets.achieved')} {formatAchievement(target.achievementPct)}</span>
      {' · '}{t('targets.variance')} {formatCompact(target.variance, unit, true)}
    </div>
  );
}
