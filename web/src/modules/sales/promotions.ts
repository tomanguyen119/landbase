import type { PromotionBenefit, PromotionQuota, QuotePolicyLine } from './api';

/** Results of the policy evaluator (ADR-083) – APPLIED or why not. */
export const PROMOTION_RESULTS = ['APPLIED', 'NOT_EFFECTIVE', 'CONDITION_FALSE', 'SKIPPED_STACK', 'SKIPPED_GROUP', 'SKIPPED_COMBINATION', 'NO_TIER',
  'FACT_MISSING', 'MANUAL_NOT_ENTERED', 'QUOTA_EXHAUSTED', 'BUDGET_EXHAUSTED', 'CUSTOMER_LIMIT', 'MAX_TOTAL_REACHED', 'INSTALLMENT_NOT_FOUND'] as const;

/** Applied lines first (in apply order), then the skipped ones – the order the server returned within each part. */
export function splitLines(lines: QuotePolicyLine[]): { applied: QuotePolicyLine[]; skipped: QuotePolicyLine[] } {
  return { applied: lines.filter((l) => l.result === 'APPLIED'), skipped: lines.filter((l) => l.result !== 'APPLIED') };
}

/** Tone of a result: applied, blocked by quota / budget (supply), or simply not applicable. */
export function resultTone(result: string): 'success' | 'warning' | 'muted' {
  if (result === 'APPLIED') return 'success';
  if (['QUOTA_EXHAUSTED', 'BUDGET_EXHAUSTED', 'CUSTOMER_LIMIT', 'MAX_TOTAL_REACHED'].includes(result)) return 'warning';
  return 'muted';
}

/** Short terms of a benefit for the table, e.g. "18 tháng · ≤ 8.5%/năm"; null when nothing to add. */
export function benefitTerms(b: PromotionBenefit | null | undefined): string | null {
  if (!b) return null;
  const parts: string[] = [];
  if (b.description) parts.push(b.description);
  if (b.months) parts.push(`${b.months} tháng`);
  if (b.maxRatePct) parts.push(`≤ ${b.maxRatePct}%/năm`);
  if (b.maxLoanPctOfPrice) parts.push(`vay ≤ ${b.maxLoanPctOfPrice}% giá`);
  return parts.length ? parts.join(' · ') : null;
}

/** "còn 3/10 căn" style remaining text of a quota row, or null without a unit quota. */
export function remainingUnitsText(quota: PromotionQuota | null, remaining: number | null): string | null {
  if (!quota?.maxUnits || remaining === null) return null;
  return `${remaining}/${quota.maxUnits}`;
}
