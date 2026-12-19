import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Dialog, ErrorState } from '../../../design-system';
import { billions, useParcels, useUpdateCase, type InvestmentCase } from '../api';
import { caseToForm, type CaseForm } from '../edit';
import { inputCls } from './ParcelEditor';
import { DocumentPicker } from '../../../platform/pickers';

/** ADR-104: edit a draft investment case (figures from the feasibility study, parcels of the case). Submitted cases are locked by the server. */
export function EditCaseDialog({ value, onClose }: { value: InvestmentCase; onClose: () => void }) {
  const { t } = useTranslation();
  const m = useUpdateCase();
  const parcels = useParcels({});
  const [f, setF] = useState<CaseForm>(caseToForm(value));
  const [picked, setPicked] = useState<number[]>(value.parcels.map((p) => p.parcelId));
  const field = (k: keyof CaseForm, required = false) => (
    <label className="flex flex-col gap-1 text-sm font-medium">{t(`ivm.${k}`)}
      <input className={inputCls} value={f[k]} required={required} onChange={(e) => setF({ ...f, [k]: e.target.value })} />
    </label>
  );
  return (
    <Dialog open size="wide" title={t('bizGaps.case.edit', { no: value.caseNo })} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        m.mutate({ id: value.id, body: { rowVersion: value.rowVersion, projectId: value.projectId ?? undefined, title: f.title.trim(),
          totalInvestment: billions(f.total), expectedRevenue: billions(f.revenue), expectedProfit: billions(f.profit),
          irrPct: f.irr ? Number(f.irr.replace(',', '.')) : undefined, paybackMonths: f.payback ? Number(f.payback) : undefined,
          assumptions: f.assumptions.trim() || undefined, feasibilityDocumentId: f.feasibilityDocumentId ? Number(f.feasibilityDocumentId) : undefined,
          parcelIds: picked } }, { onSuccess: onClose });
      }}>
        <div className="grid gap-3 sm:grid-cols-4">
          {field('title', true)}{field('total', true)}{field('revenue', true)}{field('profit', true)}
          {field('irr')}{field('payback')}
          <DocumentPicker label={t('pickers.label.feasibilityDocument')} value={f.feasibilityDocumentId ? Number(f.feasibilityDocumentId) : null}
            onChange={(v) => setF({ ...f, feasibilityDocumentId: v === null ? '' : String(v) })} />
          {field('assumptions')}
        </div>
        <fieldset className="flex flex-wrap gap-3 text-sm">
          <legend className="text-ink-muted">{t('ivm.parcels')}</legend>
          {(parcels.data ?? []).map((p) => (
            <label key={p.id} className="flex items-center gap-1">
              <input type="checkbox" checked={picked.includes(p.id)} onChange={(e) => setPicked(e.target.checked ? [...picked, p.id] : picked.filter((x) => x !== p.id))} />
              <span className="font-mono">{p.parcelCode}</span> <span className="text-xs text-ink-muted">({t(`land.status.${p.legalStatus}`)})</span>
            </label>
          ))}
        </fieldset>
        <p className="text-xs text-ink-muted">{t('bizGaps.case.draftOnly')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending}>{t('app.save')}</Button>
        </div>
      </form>
    </Dialog>
  );
}
