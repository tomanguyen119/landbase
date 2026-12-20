import { useTranslation } from 'react-i18next';
import { formatDate, formatVnd } from '../platform/format';

/**
 * ADR-089: the late-payment penalty a payment method ("phương thức thanh toán") carries, read-only. The shape is the subset shared by the
 * property module's PaymentPenaltyTerms and the collection module's PenaltyPolicyInfo; nothing here invents a rate when none is set.
 */
export type PenaltyTermsView = {
  policyName: string; versionNo: number; status?: string; rateType: string; ratePct: number | null; fixedAmountPerDay: number | null;
  graceDays: number; graceSource: string; capBasis: string; capPct: number | null; effectiveFrom?: string; effectiveTo?: string | null;
};

/** One line: "0,05%/ngày trên nợ gốc quá hạn · ân hạn 5 ngày · tối đa 8% giá trị hợp đồng". */
export function usePenaltyText() {
  const { t } = useTranslation();
  return (p: PenaltyTermsView) => {
    const rate = p.rateType === 'FIXED_PER_DAY'
      ? t('latePenalty.rate.fixed', { amount: formatVnd(p.fixedAmountPerDay) })
      : t(`latePenalty.rate.${p.rateType}`, { pct: p.ratePct, defaultValue: p.rateType });
    const grace = p.graceSource === 'INSTALLMENT' ? t('latePenalty.graceSource.INSTALLMENT') : t('latePenalty.methodGrace', { days: p.graceDays });
    const cap = p.capBasis === 'NONE' ? t('latePenalty.capBasis.NONE') : t('latePenalty.methodCap', { pct: p.capPct, basis: t(`latePenalty.capBasis.${p.capBasis}`) });
    return `${rate} · ${grace} · ${cap}`;
  };
}

export function PaymentMethodSummary({ methodName, penalty, className }: { methodName: string | null | undefined; penalty: PenaltyTermsView | null | undefined; className?: string }) {
  const { t } = useTranslation();
  const text = usePenaltyText();
  if (!methodName && !penalty) return null;
  return (
    <dl className={className ?? 'grid grid-cols-[auto_1fr] gap-x-3 gap-y-1 text-sm'}>
      <dt className="text-ink-muted">{t('plan.method')}</dt>
      <dd className="text-ink">{methodName ?? '—'}</dd>
      <dt className="text-ink-muted">{t('latePenalty.methodPenalty')}</dt>
      <dd className="text-ink">
        {penalty ? (
          <>
            {text(penalty)}
            <span className="num block text-caption text-ink-muted">
              {penalty.policyName} v{penalty.versionNo}
              {penalty.effectiveFrom && ` · ${formatDate(penalty.effectiveFrom)} – ${penalty.effectiveTo ? formatDate(penalty.effectiveTo) : '∞'}`}
            </span>
          </>
        ) : (
          <span className="text-ink-muted">{t('latePenalty.methodNoPenalty')}</span>
        )}
      </dd>
    </dl>
  );
}
