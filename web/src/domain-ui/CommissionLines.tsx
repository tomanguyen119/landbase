import type { TFunction } from 'i18next';
import { useTranslation } from 'react-i18next';
import { Badge, Button, DataTable, MobileCardList, cx, type DataColumn, type Tone } from '../design-system';
import { formatDate, formatVnd } from '../platform/format';
import { useMediaQuery } from '../design-system/shell/useMediaQuery';

/** Agency commission lines and statements as both the internal screens and the agency portal show them (ADR-076). Amounts are VND before VAT. */
export type Line = {
  id: number; legalEntityId: number; partnerId: number; partnerName: string; policyId: number | null; policyCode: string | null; policyVersionNo: number | null;
  transactionId: number | null; transactionNo: string | null; projectId: number | null; propertyId: number | null; lineType: string; stageKey: string | null;
  periodKey: string | null; amount: number; baseAmount: number | null; status: string; earnedOn: string | null; statementId: number | null;
  statementNo: string | null; reason: string | null; reverseReason: string | null; evidenceJson: string; createdAt: string;
};
export type UnitTotal = { propertyId: number | null; transactionId: number | null; transactionNo: string | null; amount: number; lines: number;
  projectId?: number | null; propertyCode?: string | null; projectCode?: string | null };

/** "SAL · A-1201" – the unit as people know it; the id only when the code is not visible. */
export function unitLabel(u: UnitTotal): string {
  if (u.propertyId === null) return '–';
  const unit = u.propertyCode ?? `#${u.propertyId}`;
  return u.projectCode ? `${u.projectCode} · ${unit}` : unit;
}
export type Statement = {
  id: number; statementNo: string; legalEntityId: number; partnerId: number; partnerName: string; periodFrom: string; periodTo: string; totalAmount: number;
  lineCount: number; status: string; submittedBy: number | null; approvedBy: number | null; approvedAt: string | null; paymentReference: string | null;
  paidDate: string | null; agencyResponse: string | null; agencyResponseNote: string | null; agencyRespondedAt: string | null; cancelReason: string | null;
  createdBy: number | null; createdAt: string; rowVersion: string; lines: Line[]; units: UnitTotal[];
};

const tone: Record<string, Tone> = {
  DRAFT: 'neutral', PENDING_APPROVAL: 'warning', ACTIVE: 'success', RETIRED: 'neutral', PENDING: 'neutral', EARNED: 'success', IN_STATEMENT: 'warning',
  PAID: 'success', REVERSED: 'danger', SUBMITTED: 'warning', APPROVED: 'success', CANCELLED: 'neutral',
};
export function CmStatus({ status, t }: { status: string; t: TFunction }) {
  return <Badge tone={tone[status] ?? 'neutral'} dot>{t(`commission.status.${status}`, { defaultValue: status })}</Badge>;
}

/** "Đặt cọc 30%" – the earning stage as people read it; a period key or the reason for other lines. */
export function stageLabel(l: Line, t: TFunction): string {
  if (!l.stageKey) return l.periodKey ?? l.reason ?? '–';
  const pct = /_\d+$/.test(l.stageKey) ? ` ${l.stageKey.split('_').at(-1)}%` : '';
  return t(`commission.stageKey.${l.stageKey.replace(/_\d+$/, '')}`, { defaultValue: l.stageKey }) + pct;
}

/** showPartner=false where every line has the same partner (one statement, the agency's own portal). Scrolls sideways on a phone. */
export function LineTable({ lines, onEvidence, onRemove, showPartner = true }: { lines: Line[]; onEvidence?: (l: Line) => void; onRemove?: (l: Line) => void;
  showPartner?: boolean }) {
  const { t } = useTranslation();
  const columns: DataColumn<Line>[] = [
    { key: 'deal', header: t('commission.lines.deal'), cell: (l) => <span className="num">{l.transactionNo ?? '–'}</span> },
    ...(showPartner ? [{ key: 'partner', header: t('commission.partner'), cell: (l: Line) => l.partnerName }] : []),
    { key: 'type', header: t('commission.lines.type'), cell: (l) => <span className="whitespace-nowrap">{t(`commission.lineType.${l.lineType}`)}</span> },
    { key: 'stage', header: t('commission.lines.stage'), cell: (l) => stageLabel(l, t) },
    { key: 'policy', header: t('commission.lines.policy'), cell: (l) => <span className="num whitespace-nowrap">{l.policyCode ? `${l.policyCode} v${l.policyVersionNo}` : '–'}</span> },
    { key: 'earnedOn', header: t('commission.lines.earnedOn'), numeric: true, cell: (l) => formatDate(l.earnedOn) },
    { key: 'status', header: t('commission.statusLabel'), cell: (l) => (
      <span className="flex items-center gap-1.5 whitespace-nowrap"><CmStatus status={l.status} t={t} />{l.statementNo && <span className="num text-caption">{l.statementNo}</span>}</span>
    ) },
    { key: 'amount', header: t('commission.amount'), numeric: true, cell: (l) => <span className={cx(l.amount < 0 && 'text-danger')}>{formatVnd(l.amount)}</span> },
    { key: 'actions', header: <span className="sr-only">{t('commission.lines.evidence')}</span>, align: 'right', cell: (l) => (
      <span className="flex justify-end gap-1">
        {onEvidence && l.evidenceJson !== '{}' && <Button size="sm" variant="ghost" onClick={() => onEvidence(l)}>{t('commission.lines.evidence')}</Button>}
        {onRemove && l.lineType === 'MANUAL' && l.status === 'IN_STATEMENT' && <Button size="sm" variant="ghost" onClick={() => onRemove(l)}>{t('commission.remove')}</Button>}
      </span>
    ) },
  ];
  // Phones (< md): one card per line (deal · partner, type · stage · date, amount + status) instead of the table (ui-polish 2026-12).
  const evidence = (l: Line) => onEvidence && l.evidenceJson !== '{}';
  const removable = (l: Line) => onRemove && l.lineType === 'MANUAL' && l.status === 'IN_STATEMENT';
  const narrow = useMediaQuery('(max-width: 767px)');
  if (!narrow) return <DataTable className="shrink-0" caption={t('commission.lines.title')} columns={columns} rows={lines} rowKey={(l) => l.id} density="compact" />;
  return (
    <div className="shrink-0">
      <MobileCardList items={lines.map((l) => ({
        key: l.id,
        title: <span className="num">{l.transactionNo ?? '–'}{showPartner && <span className="font-normal text-ink-muted"> · {l.partnerName}</span>}</span>,
        subtitle: `${t(`commission.lineType.${l.lineType}`)} · ${stageLabel(l, t)} · ${formatDate(l.earnedOn)}`,
        trailing: <span className="flex flex-col items-end gap-1"><span className={cx('num font-medium', l.amount < 0 ? 'text-danger-fg' : 'text-ink')}>{formatVnd(l.amount)}</span><CmStatus status={l.status} t={t} /></span>,
        detail: evidence(l) || removable(l) ? (
          <span className="flex gap-2">
            {evidence(l) && <Button size="sm" onClick={() => onEvidence!(l)}>{t('commission.lines.evidence')}</Button>}
            {removable(l) && <Button size="sm" onClick={() => onRemove!(l)}>{t('commission.remove')}</Button>}
          </span>
        ) : l.statementNo ?? undefined,
      }))} />
    </div>
  );
}
