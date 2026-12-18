import { useTranslation } from 'react-i18next';
import { cx } from '../../../design-system';
import { formatNumber, formatVnd } from '../../../platform/format';
import type { QuotePolicyLine } from '../api';
import { benefitTerms, resultTone, splitLines } from '../promotions';

const toneCls = { success: 'bg-success-soft text-success', warning: 'bg-warning-soft text-warning', muted: 'bg-surface-2 text-ink-muted' } as const;

/** Every policy the calculator looked at: what was applied (base, amount) and why the others were not (ADR-083 explanation). */
export function PromotionLines({ lines }: { lines: QuotePolicyLine[] }) {
  const { t } = useTranslation();
  if (lines.length === 0) return <p className="text-sm text-ink-muted">{t('promotions.noPolicies')}</p>;
  const { applied, skipped } = splitLines(lines);
  return (
    <div className="overflow-x-auto">
    <table className="w-full text-sm">
      <thead className="text-left text-ink-muted">
        <tr>
          <th className="py-1 pr-2 font-medium">{t('promotions.policy')}</th>
          <th className="py-1 pr-2 font-medium">{t('promotions.resultLabel')}</th>
          <th className="py-1 pr-2 text-right font-medium">{t('promotions.base')}</th>
          <th className="py-1 pr-2 text-right font-medium">{t('promotions.amount')}</th>
          <th className="py-1 font-medium">{t('promotions.why')}</th>
        </tr>
      </thead>
      <tbody>
        {[...applied, ...skipped].map((l) => {
          const terms = benefitTerms(l.benefit);
          return (
            <tr key={l.policyCode} className="border-t border-line align-top">
              <td className="py-1 pr-2">
                <div className="font-medium">{l.policyCode}</div>
                {l.policyName && l.policyName !== l.policyCode && <div className="text-xs text-ink-muted">{l.policyName}</div>}
                {l.stackGroup && <div className="text-xs text-ink-muted">{t('promotions.group', { group: l.stackGroup })}</div>}
              </td>
              <td className="py-1 pr-2">
                <span className={cx('rounded px-1.5 py-0.5 text-xs font-medium', toneCls[resultTone(l.result)])}>
                  {t(`promotions.result.${l.result}`, { defaultValue: l.result })}
                </span>
                {l.benefit && <div className="mt-1 text-xs">{t(`promotions.benefit.${l.benefit.kind}`, { defaultValue: l.benefit.kind })}</div>}
                {(l.conditional || l.isConditional) && l.result === 'APPLIED' && (
                  <div className="mt-1"><span className="rounded bg-warning-soft px-1.5 py-0.5 text-xs font-medium text-warning">{t('promotions.conditional')}</span></div>
                )}
              </td>
              <td className="whitespace-nowrap py-1 pr-2 text-right">{l.baseAmount == null ? '' : l.baseAmount >= 10_000 ? formatVnd(l.baseAmount) : formatNumber(l.baseAmount)}</td>
              <td className="whitespace-nowrap py-1 pr-2 text-right">{l.result === 'APPLIED' && l.amount > 0 ? (l.effect === 'PRICE_REDUCTION' ? `−${formatVnd(l.amount)}` : formatVnd(l.amount)) : ''}</td>
              <td className="py-1 text-xs text-ink-muted">{l.detail}{terms && <div>{terms}</div>}
                {l.displaySeqNo != null && l.result === 'APPLIED' && <div>{t('promotions.displaySeqNo', { seq: l.displaySeqNo })}</div>}
                {l.conditionNote && l.result === 'APPLIED' && <div>{l.conditionNote}</div>}
              </td>
            </tr>
          );
        })}
      </tbody>
    </table>
    </div>
  );
}
