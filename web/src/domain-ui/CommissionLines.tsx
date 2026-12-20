import type { TFunction } from 'i18next';
import { useTranslation } from 'react-i18next';
import { Button, cx, MobileCardList } from '../design-system';
import { formatDate, formatVnd } from '../platform/format';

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

const tone: Record<string, string> = {
  DRAFT: 'bg-surface-2 text-ink-muted', PENDING_APPROVAL: 'bg-warning-soft text-warning-fg', ACTIVE: 'bg-success-soft text-success-fg', RETIRED: 'bg-surface-2 text-ink-muted',
  PENDING: 'bg-surface-2 text-ink-muted', EARNED: 'bg-success-soft text-success-fg', IN_STATEMENT: 'bg-warning-soft text-warning-fg', PAID: 'bg-success-soft text-success-fg',
  REVERSED: 'bg-danger-soft text-danger-fg', SUBMITTED: 'bg-warning-soft text-warning-fg', APPROVED: 'bg-success-soft text-success-fg', CANCELLED: 'bg-surface-2 text-ink-muted',
};
export function CmStatus({ status, t }: { status: string; t: TFunction }) {
  return <span className={cx('lb-pill', tone[status] ?? 'bg-surface-2')}>{t(`commission.status.${status}`, { defaultValue: status })}</span>;
}



/** showPartner=false where every line has the same partner (one statement, the agency's own portal). Scrolls sideways on a phone. */
export function LineTable({ lines, onEvidence, onRemove, showPartner = true }: { lines: Line[]; onEvidence?: (l: Line) => void; onRemove?: (l: Line) => void;
  showPartner?: boolean }) {
  const { t } = useTranslation();
  const stage = (l: Line) => (l.stageKey ? t(`commission.stageKey.${l.stageKey.replace(/_\d+$/, '')}`, { defaultValue: l.stageKey }) + (/_\d+$/.test(l.stageKey) ? ` ${l.stageKey.split('_').at(-1)}%` : '')
    : l.periodKey ?? l.reason ?? '–');
  return (
    <div className="shrink-0 overflow-x-auto">
    <MobileCardList items={lines.map((l) => ({
      key: l.id,
      title: <>{l.transactionNo ?? '–'}{showPartner && <span className="font-normal text-ink-muted"> · {l.partnerName}</span>}</>,
      subtitle: `${t(`commission.lineType.${l.lineType}`)} · ${stage(l)} · ${formatDate(l.earnedOn)}`,
      trailing: <span className="flex flex-col items-end gap-1"><span className={cx('font-medium tabular-nums', l.amount < 0 ? 'text-danger-fg' : 'text-ink')}>{formatVnd(l.amount)}</span><CmStatus status={l.status} t={t} /></span>,
      detail: (onEvidence && l.evidenceJson !== '{}') || (onRemove && l.lineType === 'MANUAL' && l.status === 'IN_STATEMENT') ? (
        <span className="flex gap-2">
          {onEvidence && l.evidenceJson !== '{}' && <Button onClick={() => onEvidence(l)}>{t('commission.lines.evidence')}</Button>}
          {onRemove && l.lineType === 'MANUAL' && l.status === 'IN_STATEMENT' && <Button onClick={() => onRemove(l)}>{t('commission.remove')}</Button>}
        </span>
      ) : l.statementNo ?? undefined,
    }))} />
    <table className="hidden md:table w-full text-sm">
      <thead><tr className="text-left text-ink-muted">
        <th>{t('commission.lines.deal')}</th>{showPartner && <th>{t('commission.partner')}</th>}<th>{t('commission.lines.type')}</th><th>{t('commission.lines.stage')}</th>
        <th>{t('commission.lines.policy')}</th><th>{t('commission.lines.earnedOn')}</th><th>{t('commission.statusLabel')}</th>
        <th className="text-right">{t('commission.amount')}</th><th />
      </tr></thead>
      <tbody>
        {lines.map((l) => (
          <tr key={l.id} className="border-t border-line">
            <td className="font-mono">{l.transactionNo ?? '–'}</td>{showPartner && <td>{l.partnerName}</td>}<td className="whitespace-nowrap">{t(`commission.lineType.${l.lineType}`)}</td>
            <td>{l.stageKey ? t(`commission.stageKey.${l.stageKey.replace(/_\d+$/, '')}`, { defaultValue: l.stageKey }) + (/_\d+$/.test(l.stageKey) ? ` ${l.stageKey.split('_').at(-1)}%` : '')
              : l.periodKey ?? l.reason ?? '–'}</td>
            <td className="whitespace-nowrap">{l.policyCode ? `${l.policyCode} v${l.policyVersionNo}` : '–'}</td><td className="whitespace-nowrap">{formatDate(l.earnedOn)}</td>
            <td className="whitespace-nowrap"><CmStatus status={l.status} t={t} />{l.statementNo && <span className="ml-1 font-mono text-xs">{l.statementNo}</span>}</td>
            <td className={cx('whitespace-nowrap text-right tabular-nums', l.amount < 0 && 'text-danger')}>{formatVnd(l.amount)}</td>
            <td className="flex gap-1 py-1">
              {onEvidence && l.evidenceJson !== '{}' && <Button onClick={() => onEvidence(l)}>{t('commission.lines.evidence')}</Button>}
              {onRemove && l.lineType === 'MANUAL' && l.status === 'IN_STATEMENT' && <Button onClick={() => onRemove(l)}>{t('commission.remove')}</Button>}
            </td>
          </tr>
        ))}
      </tbody>
    </table>
    </div>
  );
}

