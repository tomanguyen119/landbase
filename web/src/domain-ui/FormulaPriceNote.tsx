import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { Button, Dialog, ErrorState, Loading } from '../design-system';
import { http } from '../platform/http/client';
import { useCan } from '../platform/permissions/useCan';

/** One step of a formula evaluation, as the engine records it (ADR-091 FormulaTraceStep). */
export type FormulaTraceStepView = { depth: number; formulaCode: string; position: number; length: number; text: string; kind: string; type: string;
  value: string | null };
export type FormulaInputView = { type: string; value: string | null; origin: string };
type SnapshotView = { id: number; formulaCode: string; versionNo: number; expression: string; condition: string | null; asOfDate: string;
  resultType: string; resultValue: string | null; inputs: Record<string, FormulaInputView>; trace: FormulaTraceStepView[]; traceTruncated: boolean };

/** "1234567.5" → "1.234.567,5" (vi-VN grouping, exact decimal text from the server – nothing is recomputed here). */
export function formatFormulaValue(value: string | null, type: string | null): string {
  if (value === null) return '—';
  if ((type === 'DECIMAL' || type === 'INTEGER') && /^-?\d+(\.\d+)?$/.test(value)) {
    const [int, frac] = value.split('.');
    const neg = int!.startsWith('-');
    const digits = neg ? int!.slice(1) : int!;
    return `${neg ? '-' : ''}${digits.replace(/\B(?=(\d{3})+(?!\d))/g, '.')}${frac !== undefined ? `,${frac}` : ''}`;
  }
  return value;
}

/**
 * ADR-092: "Giá tính theo công thức GIA_PT_NHANH v2" under a price that a payment method's formula set, with the step trace – from the stored
 * evaluation snapshot (issued quotation, change request; needs core.formula.view) or from the trace the preview returned (nothing stored).
 */
export function FormulaPriceNote({ code, versionNo, snapshotId, trace, inputs, className }: { code: string; versionNo: number | null;
  snapshotId?: number | null; trace?: FormulaTraceStepView[] | null; inputs?: Record<string, FormulaInputView> | null; className?: string }) {
  const { t } = useTranslation();
  const canView = useCan('core.formula.view');
  const [open, setOpen] = useState(false);
  const hasTrace = (trace?.length ?? 0) > 0;
  const canOpen = hasTrace || (snapshotId != null && canView);
  return (
    <div className={className ?? 'text-xs text-ink-muted'}>
      <span>{t('formula.priceBy', { code, version: versionNo ?? '' })}</span>
      {canOpen && <Button variant="ghost" onClick={() => setOpen(true)}>{t('formula.showSteps')}</Button>}
      {open && (
        <Dialog open size="wide" title={t('formula.priceBy', { code, version: versionNo ?? '' })} onClose={() => setOpen(false)}>
          {snapshotId != null && canView
            ? <SnapshotSteps id={snapshotId} />
            : <Steps trace={trace ?? []} inputs={inputs ?? null} />}
        </Dialog>
      )}
    </div>
  );
}

function SnapshotSteps({ id }: { id: number }) {
  const { t } = useTranslation();
  const q = useQuery({ queryKey: ['formula-snapshot', id], staleTime: Infinity,
    queryFn: ({ signal }) => http.get<SnapshotView>(`/core/formulas/snapshots/${id}`, undefined, signal) });
  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} />;
  const s = q.data;
  return (
    <div className="flex flex-col gap-2 text-sm">
      <p className="text-xs text-ink-muted">{t('formula.snapshotOf', { id: s.id, date: s.asOfDate })}</p>
      <code className="block whitespace-pre-wrap break-all rounded bg-surface-2 p-2 text-xs">{s.expression}</code>
      <p>{t('formula.result')}: <span className="tabular-nums font-semibold">{formatFormulaValue(s.resultValue, s.resultType)}</span></p>
      <Steps trace={s.trace} inputs={s.inputs} truncated={s.traceTruncated} />
    </div>
  );
}

function Steps({ trace, inputs, truncated }: { trace: FormulaTraceStepView[]; inputs: Record<string, FormulaInputView> | null; truncated?: boolean }) {
  const { t } = useTranslation();
  return (
    <div className="flex flex-col gap-2">
      {inputs && Object.keys(inputs).length > 0 && (
        <table className="w-full text-xs">
          <thead><tr className="text-left text-ink-muted"><th>{t('formula.variable')}</th><th className="text-right">{t('formula.value')}</th><th>{t('formula.origin')}</th></tr></thead>
          <tbody>{Object.entries(inputs).map(([k, v]) => (
            <tr key={k} className="border-t border-line"><td className="font-mono">{k}</td><td className="text-right tabular-nums">{formatFormulaValue(v.value, v.type)}</td><td>{v.origin}</td></tr>
          ))}</tbody>
        </table>
      )}
      <table className="w-full text-xs">
        <thead><tr className="text-left text-ink-muted"><th>#</th><th>{t('formula.step')}</th><th className="text-right">{t('formula.value')}</th></tr></thead>
        <tbody>{trace.map((s, i) => (
          <tr key={i} className="border-t border-line">
            <td className="text-ink-muted">{i + 1}</td>
            <td className="font-mono" style={{ paddingLeft: `${s.depth}rem` }}>{s.depth > 0 && <span className="text-ink-muted">{s.formulaCode}: </span>}{s.text}</td>
            <td className="text-right tabular-nums">{formatFormulaValue(s.value, s.type)}</td>
          </tr>
        ))}</tbody>
      </table>
      {truncated && <p className="text-xs text-ink-muted">{t('formula.traceTruncated')}</p>}
    </div>
  );
}
