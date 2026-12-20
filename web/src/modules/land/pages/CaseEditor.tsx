import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Checkbox, Dialog, ErrorState, Input, useToast } from '../../../design-system';
import { DocumentPicker } from '../../../platform/pickers';
import { billions, useParcels, useUpdateCase, type InvestmentCase } from '../api';
import { caseToForm, type CaseForm } from '../edit';

const numericFields = new Set<keyof CaseForm>(['total', 'revenue', 'profit', 'irr', 'payback']);

/** Parcels of an investment case (checkbox list of the register the user may read). */
export function CaseParcelPicker({ picked, onChange }: { picked: number[]; onChange: (ids: number[]) => void }) {
  const { t } = useTranslation();
  const parcels = useParcels({});
  return (
    <fieldset className="rounded-md border border-line p-3">
      <legend className="px-1 text-sm font-medium text-ink">{t('ivm.parcels')}</legend>
      <div className="grid max-h-56 gap-2 overflow-y-auto sm:grid-cols-2 lg:grid-cols-3">
        {(parcels.data ?? []).map((p) => (
          <Checkbox key={p.id} checked={picked.includes(p.id)} onChange={(e) => onChange(e.target.checked ? [...picked, p.id] : picked.filter((x) => x !== p.id))}
            label={<span className="font-mono">{p.parcelCode}</span>} description={t(`land.status.${p.legalStatus}`)} />
        ))}
      </div>
    </fieldset>
  );
}

/** ADR-104: edit a draft investment case (figures from the feasibility study, parcels of the case). Submitted cases are locked by the server. */
export function EditCaseDialog({ value, onClose }: { value: InvestmentCase; onClose: () => void }) {
  const { t } = useTranslation();
  const m = useUpdateCase();
  const toast = useToast();
  const [f, setF] = useState<CaseForm>(caseToForm(value));
  const [picked, setPicked] = useState<number[]>(value.parcels.map((p) => p.parcelId));
  const field = (k: keyof CaseForm, required = false) => (
    <Input label={t(`ivm.${k}`)} value={f[k]} required={required} numeric={numericFields.has(k)} inputMode={numericFields.has(k) ? 'decimal' : undefined}
      onChange={(e) => setF({ ...f, [k]: e.target.value })} />
  );
  return (
    <Dialog open size="wide" title={t('bizGaps.case.edit', { no: value.caseNo })} description={t('bizGaps.case.draftOnly')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        m.mutate({ id: value.id, body: { rowVersion: value.rowVersion, projectId: value.projectId ?? undefined, title: f.title.trim(),
          totalInvestment: billions(f.total), expectedRevenue: billions(f.revenue), expectedProfit: billions(f.profit),
          irrPct: f.irr ? Number(f.irr.replace(',', '.')) : undefined, paybackMonths: f.payback ? Number(f.payback) : undefined,
          assumptions: f.assumptions.trim() || undefined, feasibilityDocumentId: f.feasibilityDocumentId ? Number(f.feasibilityDocumentId) : undefined,
          parcelIds: picked } }, { onSuccess: () => { toast.show({ tone: 'success', title: t('ivm.toast.updated', { no: value.caseNo }) }); onClose(); } });
      }}>
        <div className="grid gap-3 sm:grid-cols-4">
          {field('title', true)}{field('total', true)}{field('revenue', true)}{field('profit', true)}
          {field('irr')}{field('payback')}
          <DocumentPicker label={t('pickers.label.feasibilityDocument')} value={f.feasibilityDocumentId ? Number(f.feasibilityDocumentId) : null}
            onChange={(v) => setF({ ...f, feasibilityDocumentId: v === null ? '' : String(v) })} />
          {field('assumptions')}
        </div>
        <CaseParcelPicker picked={picked} onChange={setPicked} />
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending}>{t('app.save')}</Button>
        </div>
      </form>
    </Dialog>
  );
}
