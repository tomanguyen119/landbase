import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Dialog, ErrorState } from '../../../design-system';
import { AdminUnitPicker } from '../../../domain-ui/AdminUnitPicker';
import { DocumentPicker } from '../../../platform/pickers';
import { useCreateParcel, useUpdateParcel, type Parcel } from '../api';
import { emptyParcelForm, parcelBody, parcelLegalChanged, parcelToForm, type ParcelForm } from '../edit';

export const inputCls = 'rounded-md border border-line-strong bg-surface px-2 py-1.5 text-sm';

/**
 * ADR-104: one form for creating and editing a parcel. Location is province → commune from the two-tier list in force (ADR-093); there is no
 * district field. An old district stored before stays readable (shown under the form) and is sent back unchanged.
 */
function ParcelFields({ original, onDone, submitLabel }: { original?: Parcel; onDone: () => void; submitLabel: string }) {
  const { t } = useTranslation();
  const create = useCreateParcel();
  const update = useUpdateParcel();
  const m = original ? update : create;
  const [f, setF] = useState<ParcelForm>(original ? parcelToForm(original) : emptyParcelForm);
  const field = (k: keyof ParcelForm, required = false, disabled = false) => (
    <label className="flex flex-col gap-1 text-sm font-medium">{k === 'address' || k === 'note' ? t(`bizGaps.parcel.${k}`) : t(`land.${k}`)}
      <input className={inputCls} value={f[k]} required={required} disabled={disabled} onChange={(e) => setF({ ...f, [k]: e.target.value })} />
    </label>
  );
  const resetsVerification = !!original && original.legalStatus === 'VERIFIED' && parcelLegalChanged(f, original);
  return (
    <form className="grid gap-3 sm:grid-cols-4" onSubmit={(e) => {
      e.preventDefault();
      const body = parcelBody(f, original);
      if (original) update.mutate({ id: original.id, body }, { onSuccess: onDone });
      else create.mutate(body, { onSuccess: () => { setF(emptyParcelForm); onDone(); } });
    }}>
      {field('parcelCode', true, !!original)}{field('parcelName', true)}
      <div className="sm:col-span-2">{field('address')}</div>
      <AdminUnitPicker value={{ provinceCode: f.provinceCode, communeCode: f.communeCode }} required={!original?.province}
        onChange={(v) => setF({ ...f, provinceCode: v.provinceCode, communeCode: v.communeCode })} />
      <div className="self-center text-xs text-ink-muted sm:col-span-2">
        <p>{t('bizGaps.parcel.unitsHint')}</p>
        {original?.district && <p className="mt-1">{t('bizGaps.parcel.legacyDistrict', { district: original.district })}</p>}
        {original && !original.provinceCode && original.province && <p className="mt-1">{t('bizGaps.parcel.legacyProvince', { province: original.province })}</p>}
      </div>
      {field('mapSheetNo')}{field('parcelNo')}{field('areaM2', true)}{field('landUsePurpose', true)}
      {field('useTerm')}{field('certificateNo')}
      <DocumentPicker label={t('pickers.label.certificateDocument')} value={f.certificateDocumentId ? Number(f.certificateDocumentId) : null}
        onChange={(v) => setF({ ...f, certificateDocumentId: v === null ? '' : String(v) })} />
      {field('note')}
      {resetsVerification && <p className="text-sm text-warning sm:col-span-4">{t('bizGaps.parcel.resetsVerification')}</p>}
      {m.isError && <div className="sm:col-span-4"><ErrorState error={m.error} /></div>}
      <div className="flex justify-end gap-2 sm:col-span-4">
        {original && <Button type="button" onClick={onDone}>{t('app.cancel')}</Button>}
        <Button variant="primary" type="submit" loading={m.isPending}>{submitLabel}</Button>
      </div>
    </form>
  );
}

export function NewParcelForm() {
  const { t } = useTranslation();
  return <ParcelFields onDone={() => undefined} submitLabel={t('land.save')} />;
}

export function EditParcelDialog({ parcel, onClose }: { parcel: Parcel; onClose: () => void }) {
  const { t } = useTranslation();
  return (
    <Dialog open size="wide" title={t('bizGaps.parcel.edit', { code: parcel.parcelCode })} onClose={onClose}>
      <ParcelFields original={parcel} onDone={onClose} submitLabel={t('app.save')} />
    </Dialog>
  );
}
