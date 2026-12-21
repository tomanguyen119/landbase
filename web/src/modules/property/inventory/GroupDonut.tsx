import { useTranslation } from 'react-i18next';
import { palette } from '../../../design-system/tokens';
import { cx, focusRing } from '../../../design-system/utils';
import { formatNumber } from '../../../platform/format';
import { useTheme } from '../../../platform/theme';
import { GROUP_TOKEN, STATUS_GROUPS, type StatusGroup } from './statusGroups';

/** Building statistics of the overview (Master Prompt §6.1): a donut of the display groups with the total in the middle and a clickable legend. */
export function GroupDonut({ counts, title, active, onPick }: {
  counts: Record<StatusGroup, number>; title: string; active?: StatusGroup | null; onPick?: (g: StatusGroup) => void;
}) {
  const { t } = useTranslation();
  const mode = useTheme((s) => s.mode);
  const total = STATUS_GROUPS.reduce((n, g) => n + counts[g], 0);
  const R = 42, C = 2 * Math.PI * R;
  let acc = 0;
  const pct = (n: number) => (total ? `${formatNumber(Math.round((n / total) * 1000) / 10)}%` : '0%');
  return (
    <section aria-label={title} className="flex flex-col gap-2 rounded-xl border border-line bg-surface p-3 shadow-card">
      <h2 className="text-sm font-semibold text-ink">{title}</h2>
      <div className="relative mx-auto h-32 w-32">
        <svg viewBox="0 0 100 100" className="h-full w-full -rotate-90" role="img"
          aria-label={STATUS_GROUPS.filter((g) => counts[g] > 0).map((g) => `${t(`property.groups.${g}`)} ${counts[g]}`).join(', ')}>
          <circle cx={50} cy={50} r={R} fill="none" strokeWidth={12} className="stroke-surface-2" />
          {total > 0 && STATUS_GROUPS.filter((g) => counts[g] > 0).map((g) => {
            const len = (counts[g] / total) * C;
            const el = <circle key={g} cx={50} cy={50} r={R} fill="none" strokeWidth={12} stroke={palette[GROUP_TOKEN[g]][mode].border}
              strokeDasharray={`${len} ${C - len}`} strokeDashoffset={-acc} />;
            acc += len;
            return el;
          })}
        </svg>
        <div className="absolute inset-0 flex flex-col items-center justify-center">
          <span className="num font-display text-2xl font-semibold text-ink">{formatNumber(total)}</span>
          <span className="text-caption text-ink-muted">{t('property.groupsUnit')}</span>
        </div>
      </div>
      <ul className="flex flex-col gap-0.5">
        {STATUS_GROUPS.filter((g) => g !== 'OTHER' || counts.OTHER > 0).map((g) => {
          const body = (
            <>
              <span aria-hidden className="h-2.5 w-2.5 shrink-0 rounded-sm" style={{ background: palette[GROUP_TOKEN[g]][mode].border }} />
              <span className="flex-1 truncate text-left">{t(`property.groups.${g}`)}</span>
              <span className="num font-semibold text-ink">{formatNumber(counts[g])}</span>
              <span className="num w-12 text-right text-ink-subtle">({pct(counts[g])})</span>
            </>
          );
          return (
            <li key={g}>
              {onPick ? (
                <button type="button" aria-pressed={active === g} onClick={() => onPick(g)} disabled={counts[g] === 0}
                  className={cx('flex w-full items-center gap-2 rounded px-1 py-0.5 text-caption hover:bg-surface-2 disabled:opacity-50', focusRing, active === g && 'bg-primary-soft')}>
                  {body}
                </button>
              ) : <div className="flex items-center gap-2 px-1 py-0.5 text-caption">{body}</div>}
            </li>
          );
        })}
      </ul>
    </section>
  );
}
