import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useNavigate } from 'react-router';
import { Button, Dialog, ErrorState, Field } from '../../../design-system';
import { AREA_BASES, usePropertyTypes, useProjectOptions, useSaveProperty, useSubdivisionOptions, type Property } from '../api';

const select = 'rounded-md border border-line-strong bg-surface px-2 py-1.5 text-sm';
const DIRECTIONS = ['N', 'S', 'E', 'W', 'NE', 'NW', 'SE', 'SW'] as const;
const num = (s: string) => (s.trim() === '' ? null : Number(s));
const str = (v: number | null | undefined) => (v === null || v === undefined ? '' : String(v));

/**
 * Create / edit a property (03 §3.8). Statuses are not fields here (10 §4). The server freezes type, areas and price basis
 * while a transaction exists (PROP_HAS_ACTIVE_TRANSACTION) and never lets the code or project change.
 */
export function PropertyForm({ property, defaultProjectId, onClose }: { property: Property | null; defaultProjectId?: number | null; onClose: () => void }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const projects = useProjectOptions();
  const types = usePropertyTypes();
  const save = useSaveProperty();
  const [projectId, setProjectId] = useState<number | null>(property?.projectId ?? defaultProjectId ?? null);
  const subs = useSubdivisionOptions(projectId);
  const [f, setF] = useState({
    subdivisionId: str(property?.subdivisionId),
    propertyCode: property?.propertyCode ?? '',
    propertyTypeId: str(property?.propertyTypeId),
    floorNo: property?.floorNo ?? '',
    unitNo: property?.unitNo ?? '',
    direction: property?.direction ?? '',
    viewDescription: property?.viewDescription ?? '',
    bedrooms: str(property?.bedrooms),
    bathrooms: str(property?.bathrooms),
    netAreaM2: str(property?.netAreaM2),
    grossAreaM2: str(property?.grossAreaM2),
    landAreaM2: str(property?.landAreaM2),
    floorAreaM2: str(property?.floorAreaM2),
    priceAreaBasis: property?.priceAreaBasis ?? '',
    foreignBuyerEligible: property?.foreignBuyerEligible ?? true,
  });
  const set = (k: keyof typeof f) => (e: { target: { value: string } }) => setF({ ...f, [k]: e.target.value });
  const invalid = projectId === null || !f.subdivisionId || !f.propertyCode.trim() || !f.propertyTypeId;

  return (
    <Dialog open title={property ? t('property.edit') : t('property.create')} onClose={onClose}>
      <form
        className="flex flex-col gap-3"
        onSubmit={(e) => {
          e.preventDefault();
          if (invalid) return;
          save.mutate(
            {
              id: property?.id,
              body: {
                projectId: projectId!,
                phaseId: property?.phaseId ?? null,
                subdivisionId: Number(f.subdivisionId),
                propertyCode: f.propertyCode.trim().toUpperCase(),
                propertyTypeId: Number(f.propertyTypeId),
                floorNo: f.floorNo.trim() || null,
                unitNo: f.unitNo.trim() || null,
                direction: f.direction.trim() || null,
                viewDescription: f.viewDescription.trim() || null,
                bedrooms: num(f.bedrooms),
                bathrooms: num(f.bathrooms),
                netAreaM2: num(f.netAreaM2),
                grossAreaM2: num(f.grossAreaM2),
                landAreaM2: num(f.landAreaM2),
                constructionAreaM2: property?.constructionAreaM2 ?? null,
                floorAreaM2: num(f.floorAreaM2),
                priceAreaBasis: f.priceAreaBasis || null,
                landUseTerm: property?.landUseTerm ?? null,
                landUseExpiry: property?.landUseExpiry ?? null,
                foreignBuyerEligible: f.foreignBuyerEligible,
                // Attributes are not edited here; send them back so an update keeps them.
                attributes: property?.attributes ?? undefined,
                rowVersion: property?.rowVersion,
              },
            },
            { onSuccess: (p) => (property ? onClose() : navigate(`/app/properties/${p.id}`)) },
          );
        }}
      >
        <div className="grid gap-3 sm:grid-cols-2">
          <label className="flex flex-col gap-1 text-sm font-medium">
            {t('property.chooseProject')}
            <select
              className={select}
              value={projectId ?? ''}
              disabled={!!property}
              required
              onChange={(e) => {
                setProjectId(e.target.value ? Number(e.target.value) : null);
                setF({ ...f, subdivisionId: '' });
              }}
            >
              <option value="">{t('property.chooseProject')}</option>
              {projects.data?.map((p) => (
                <option key={p.id} value={p.id}>
                  {p.projectCode} · {p.projectName}
                </option>
              ))}
            </select>
          </label>
          <label className="flex flex-col gap-1 text-sm font-medium">
            {t('property.subdivision')}
            <select className={select} value={f.subdivisionId} required onChange={set('subdivisionId')}>
              <option value="">{t('property.allSubdivisions')}</option>
              {subs.data?.map((s) => (
                <option key={s.id} value={s.id}>
                  {s.subdivisionCode} · {s.subdivisionName}
                </option>
              ))}
            </select>
          </label>
          <Field label={t('property.code')} required maxLength={50} disabled={!!property} value={f.propertyCode} onChange={set('propertyCode')} />
          <label className="flex flex-col gap-1 text-sm font-medium">
            {t('property.type')}
            <select className={select} value={f.propertyTypeId} required onChange={set('propertyTypeId')}>
              <option value="">{t('property.chooseType')}</option>
              {types.data
                ?.filter((x) => x.status === 'ACTIVE' || String(x.id) === f.propertyTypeId)
                .map((x) => (
                  <option key={x.id} value={x.id}>
                    {x.typeCode} · {x.typeName}
                  </option>
                ))}
            </select>
          </label>
          <Field label={t('property.floor')} maxLength={10} value={f.floorNo} onChange={set('floorNo')} />
          <Field label={t('property.unitNo')} maxLength={20} value={f.unitNo} onChange={set('unitNo')} />
          <Field label={t('property.netArea')} type="number" step="0.01" min="0" value={f.netAreaM2} onChange={set('netAreaM2')} />
          <Field label={t('property.grossArea')} type="number" step="0.01" min="0" value={f.grossAreaM2} onChange={set('grossAreaM2')} />
          <Field label={t('property.landArea')} type="number" step="0.01" min="0" value={f.landAreaM2} onChange={set('landAreaM2')} />
          <Field label={t('property.floorArea')} type="number" step="0.01" min="0" value={f.floorAreaM2} onChange={set('floorAreaM2')} />
          <label className="flex flex-col gap-1 text-sm font-medium">
            {t('property.priceAreaBasis')}
            <select className={select} value={f.priceAreaBasis} onChange={set('priceAreaBasis')}>
              <option value="">{t('property.basisFromType')}</option>
              {AREA_BASES.map((b) => (
                <option key={b} value={b}>
                  {t(`property.bases.${b}`)}
                </option>
              ))}
            </select>
          </label>
          <label className="flex flex-col gap-1 text-sm font-medium">
            {t('property.direction')}
            <select className={select} value={f.direction} onChange={set('direction')}>
              <option value="">—</option>
              {DIRECTIONS.map((d) => (
                <option key={d} value={d}>
                  {t(`property.directions.${d}`)}
                </option>
              ))}
            </select>
          </label>
          <Field label={t('property.bedrooms')} type="number" min="0" max="50" value={f.bedrooms} onChange={set('bedrooms')} />
          <Field label={t('property.bathrooms')} type="number" min="0" max="50" value={f.bathrooms} onChange={set('bathrooms')} />
        </div>
        <Field label={t('property.viewDescription')} maxLength={200} value={f.viewDescription} onChange={set('viewDescription')} />
        <label className="flex items-center gap-2 text-sm">
          <input type="checkbox" checked={f.foreignBuyerEligible} onChange={(e) => setF({ ...f, foreignBuyerEligible: e.target.checked })} />
          {t('property.foreignBuyerEligible')}
        </label>
        {save.isError && <ErrorState error={save.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>
            {t('app.cancel')}
          </Button>
          <Button type="submit" variant="primary" loading={save.isPending} disabled={invalid}>
            {t('app.save')}
          </Button>
        </div>
      </form>
    </Dialog>
  );
}
