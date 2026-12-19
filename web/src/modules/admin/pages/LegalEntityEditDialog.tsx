import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Dialog, ErrorState, Field, Loading } from '../../../design-system';
import { LEGAL_ENTITY_TYPES, toLegalEntityForm, useLegalEntityDetail, useUpdateLegalEntity, type LegalEntityForm } from '../adminGapsApi';
import { inputCls } from './shared';

/** ADR-103: edit the information of a legal entity (core.legalentity.manage, step-up asked by the shell). The code is not editable. */
export function LegalEntityEditDialog({ id, onClose }: { id: number; onClose: () => void }) {
  const { t } = useTranslation();
  const q = useLegalEntityDetail(id);
  const save = useUpdateLegalEntity();
  const [f, setF] = useState<LegalEntityForm | null>(null);
  useEffect(() => {
    if (q.data) setF(toLegalEntityForm(q.data));
  }, [q.data]);
  const set = <K extends keyof LegalEntityForm>(k: K, v: LegalEntityForm[K]) => setF((x) => (x ? { ...x, [k]: v } : x));
  const taxChanged = !!(q.data && f && (q.data.taxCode ?? '') !== f.taxCode.trim());
  return (
    <Dialog open title={t('adminGaps.editLe', { code: q.data?.legalEntityCode ?? '' })} onClose={onClose}>
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : f && (
        <form className="grid gap-2" onSubmit={(e) => {
          e.preventDefault();
          save.mutate({ id, form: f, rowVersion: q.data.rowVersion }, { onSuccess: onClose });
        }}>
          <Field label={t('admin.name')} required maxLength={255} value={f.legalName} onChange={(e) => set('legalName', e.target.value)} />
          <Field label={t('admin.shortName')} maxLength={100} value={f.shortName} onChange={(e) => set('shortName', e.target.value)} />
          <Field label={t('admin.taxCode')} maxLength={20} value={f.taxCode} onChange={(e) => set('taxCode', e.target.value)} />
          {taxChanged && <p className="text-xs text-warning">{t('adminGaps.taxCodeWarning')}</p>}
          <Field label={t('adminGaps.enterpriseRegNo')} maxLength={50} value={f.enterpriseRegNo} onChange={(e) => set('enterpriseRegNo', e.target.value)} />
          <Field label={t('adminGaps.registeredAddress')} maxLength={500} value={f.registeredAddress} onChange={(e) => set('registeredAddress', e.target.value)} />
          <Field label={t('adminGaps.legalRepName')} maxLength={150} value={f.legalRepName} onChange={(e) => set('legalRepName', e.target.value)} />
          <Field label={t('adminGaps.legalRepTitle')} maxLength={100} value={f.legalRepTitle} onChange={(e) => set('legalRepTitle', e.target.value)} />
          <label className="grid gap-1 text-sm">{t('admin.type')}
            <select className={inputCls} value={f.entityType} onChange={(e) => set('entityType', e.target.value)}>
              {LEGAL_ENTITY_TYPES.map((x) => <option key={x} value={x}>{t(`adminGaps.entityTypes.${x}`)}</option>)}
            </select>
          </label>
          <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={f.isDeveloper} onChange={(e) => set('isDeveloper', e.target.checked)} />{t('admin.developer')}</label>
          <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={f.hasForeignInvestment} onChange={(e) => set('hasForeignInvestment', e.target.checked)} />{t('adminGaps.foreignInvestment')}</label>
          <p className="text-xs text-ink-muted">{t('adminGaps.editHint')}</p>
          {save.isError && <ErrorState error={save.error} />}
          <Button variant="primary" type="submit" loading={save.isPending}>{t('admin.save')}</Button>
        </form>
      )}
    </Dialog>
  );
}
