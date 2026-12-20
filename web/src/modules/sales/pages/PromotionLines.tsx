import { useTranslation } from 'react-i18next';
import { Badge, DataTable, type DataColumn } from '../../../design-system';
import { formatNumber, formatVnd } from '../../../platform/format';
import type { QuotePolicyLine } from '../api';
import { benefitTerms, resultTone, splitLines } from '../promotions';

const toneOf = { success: 'success', warning: 'warning', muted: 'neutral' } as const;

/** Every policy the calculator looked at: what was applied (base, amount) and why the others were not (ADR-083 explanation). */
export function PromotionLines({ lines }: { lines: QuotePolicyLine[] }) {
  const { t } = useTranslation();
  if (lines.length === 0) return <p className="text-sm text-ink-muted">{t('promotions.noPolicies')}</p>;
  const { applied, skipped } = splitLines(lines);
  const columns: DataColumn<QuotePolicyLine>[] = [
    { key: 'policy', header: t('promotions.policy'), cell: (l) => (
      <>
        <div className="font-medium">{l.policyCode}</div>
        {l.policyName && l.policyName !== l.policyCode && <div className="text-caption text-ink-muted">{l.policyName}</div>}
        {l.stackGroup && <div className="text-caption text-ink-muted">{t('promotions.group', { group: l.stackGroup })}</div>}
      </>
    ) },
    { key: 'result', header: t('promotions.resultLabel'), cell: (l) => (
      <>
        <Badge tone={toneOf[resultTone(l.result)]}>{t(`promotions.result.${l.result}`, { defaultValue: l.result })}</Badge>
        {l.benefit && <div className="mt-1 text-caption">{t(`promotions.benefit.${l.benefit.kind}`, { defaultValue: l.benefit.kind })}</div>}
        {(l.conditional || l.isConditional) && l.result === 'APPLIED' && (
          <div className="mt-1"><Badge tone="warning">{t('promotions.conditional')}</Badge></div>
        )}
      </>
    ) },
    { key: 'base', header: t('promotions.base'), numeric: true,
      cell: (l) => (l.baseAmount == null ? '' : l.baseAmount >= 10_000 ? formatVnd(l.baseAmount) : formatNumber(l.baseAmount)) },
    { key: 'amount', header: t('promotions.amount'), numeric: true,
      cell: (l) => (l.result === 'APPLIED' && l.amount > 0 ? (l.effect === 'PRICE_REDUCTION' ? `−${formatVnd(l.amount)}` : formatVnd(l.amount)) : '') },
    { key: 'why', header: t('promotions.why'), cell: (l) => {
      const terms = benefitTerms(l.benefit);
      return (
        <div className="text-caption text-ink-muted">{l.detail}{terms && <div>{terms}</div>}
          {l.displaySeqNo != null && l.result === 'APPLIED' && <div>{t('promotions.displaySeqNo', { seq: l.displaySeqNo })}</div>}
          {l.conditionNote && l.result === 'APPLIED' && <div>{l.conditionNote}</div>}
        </div>
      );
    } },
  ];
  return (
    <div className="overflow-hidden rounded-md border border-line">
      <DataTable caption={t('promotions.linesCaption')} columns={columns} rows={[...applied, ...skipped]} rowKey={(l) => l.policyCode} density="compact"
        className="[&_td]:align-top" />
    </div>
  );
}
