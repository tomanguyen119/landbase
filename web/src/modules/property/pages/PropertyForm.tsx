import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useNavigate } from 'react-router';
import { Button, Checkbox, Dialog, ErrorState, Input, Select, useToast } from '../../../design-system';
import { AREA_BASES, usePropertyTypes, useProjectOptions, useSaveProperty, useSubdivisionOptions, type Property } from '../api';

const DIRECTIONS = ['N', 'S', 'E', 'W', 'NE', 'NW', 'SE', 'SW'] as const;
const num = (s: string) => (s.trim() === '' ? null : Number(s));
const str = (v: number | null | undefined) => (v === null || v === undefined ? '' : String(v));

/**
 * Create / edit a property (03 §3.8). Statuses are not fields here (10 §4). The server freezes type, areas, floor, direction and
 * price basis while a transaction is active (PROPERTY_LOCKED, LD-042) and never lets the code or project change.
 */
export function PropertyForm({ property, defaultProjectId, onClose }: { property: Property | null; defaultProjectId?: number | null; onClose: () => void }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const projects = useProjectOptions();
  const types = usePropertyTypes();
  const save = useSaveProperty();
  const toast = useToast();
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
    <Dialog open size="lg" title={property ? t('property.edit') : t('property.create')} onClose={onClose}>
      <form
        className="flex flex-col gap-4"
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
            {
              onSuccess: (p) => {
                toast.show({ title: t('property.saved'), tone: 'success' });
                if (property) onClose(); else navigate(`/app/properties/${p.id}`);
              },
            },
          );
        }}
      >
        <div className="grid gap-3 sm:grid-cols-2">
          <Select label={t('property.chooseProject')} required disabled={!!property} value={projectId === null ? '' : String(projectId)}
            placeholder={t('property.chooseProject')}
            onChange={(e) => {
              setProjectId(e.target.value ? Number(e.target.value) : null);
              setF({ ...f, subdivisionId: '' });
            }}
            options={(projects.data ?? []).map((p) => ({ value: String(p.id), label: `${p.projectCode} · ${p.projectName}` }))} />
          <Select label={t('property.subdivision')} required value={f.subdivisionId} onChange={set('subdivisionId')} placeholder={t('property.allSubdivisions')}
            options={(subs.data ?? []).map((s) => ({ value: String(s.id), label: `${s.subdivisionCode} · ${s.subdivisionName}` }))} />
          <Input label={t('property.code')} required maxLength={50} disabled={!!property} value={f.propertyCode} onChange={set('propertyCode')} />
          <Select label={t('property.type')} required value={f.propertyTypeId} onChange={set('propertyTypeId')} placeholder={t('property.chooseType')}
            options={(types.data ?? []).filter((x) => x.status === 'ACTIVE' || String(x.id) === f.propertyTypeId)
              .map((x) => ({ value: String(x.id), label: `${x.typeCode} · ${x.typeName}` }))} />
          <Input label={t('property.floor')} maxLength={10} value={f.floorNo} onChange={set('floorNo')} />
          <Input label={t('property.unitNo')} maxLength={20} value={f.unitNo} onChange={set('unitNo')} />
          <Input label={t('property.netArea')} type="number" step="0.01" min="0" numeric suffix="m²" value={f.netAreaM2} onChange={set('netAreaM2')} />
          <Input label={t('property.grossArea')} type="number" step="0.01" min="0" numeric suffix="m²" value={f.grossAreaM2} onChange={set('grossAreaM2')} />
          <Input label={t('property.landArea')} type="number" step="0.01" min="0" numeric suffix="m²" value={f.landAreaM2} onChange={set('landAreaM2')} />
          <Input label={t('property.floorArea')} type="number" step="0.01" min="0" numeric suffix="m²" value={f.floorAreaM2} onChange={set('floorAreaM2')} />
          <Select label={t('property.priceAreaBasis')} value={f.priceAreaBasis} onChange={set('priceAreaBasis')} placeholder={t('property.basisFromType')}
            options={AREA_BASES.map((b) => ({ value: b, label: t(`property.bases.${b}`) }))} />
          <Select label={t('property.direction')} value={f.direction} onChange={set('direction')} placeholder="—"
            options={DIRECTIONS.map((d) => ({ value: d, label: t(`property.directions.${d}`) }))} />
          <Input label={t('property.bedrooms')} type="number" min="0" max="50" numeric value={f.bedrooms} onChange={set('bedrooms')} />
          <Input label={t('property.bathrooms')} type="number" min="0" max="50" numeric value={f.bathrooms} onChange={set('bathrooms')} />
        </div>
        <Input label={t('property.viewDescription')} maxLength={200} value={f.viewDescription} onChange={set('viewDescription')} />
        <Checkbox label={t('property.foreignBuyerEligible')} checked={f.foreignBuyerEligible} onChange={(e) => setF({ ...f, foreignBuyerEligible: e.target.checked })} />
        {save.isError && <ErrorState error={save.error} />}
        <div className="flex flex-wrap justify-end gap-2 border-t border-line pt-3">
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
