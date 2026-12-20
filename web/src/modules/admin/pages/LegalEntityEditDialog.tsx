import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Checkbox, Dialog, ErrorState, Input, Loading, Select, useToast } from '../../../design-system';
import { LEGAL_ENTITY_TYPES, toLegalEntityForm, useLegalEntityDetail, useUpdateLegalEntity, type LegalEntityForm } from '../adminGapsApi';

/** ADR-103: edit the information of a legal entity (core.legalentity.manage, step-up asked by the shell). The code is not editable. */
export function LegalEntityEditDialog({ id, onClose }: { id: number; onClose: () => void }) {
  const { t } = useTranslation();
  const q = useLegalEntityDetail(id);
  const save = useUpdateLegalEntity();
  const toast = useToast();
  const [f, setF] = useState<LegalEntityForm | null>(null);
  useEffect(() => {
    if (q.data) setF(toLegalEntityForm(q.data));
  }, [q.data]);
  const set = <K extends keyof LegalEntityForm>(k: K, v: LegalEntityForm[K]) => setF((x) => (x ? { ...x, [k]: v } : x));
  const taxChanged = !!(q.data && f && (q.data.taxCode ?? '') !== f.taxCode.trim());
  return (
    <Dialog open title={t('adminGaps.editLe', { code: q.data?.legalEntityCode ?? '' })} onClose={onClose}>
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : f && (
        <form className="grid gap-3" onSubmit={(e) => {
          e.preventDefault();
          save.mutate({ id, form: f, rowVersion: q.data.rowVersion }, { onSuccess: () => { toast.show({ title: t('admin.saved'), tone: 'success' }); onClose(); } });
        }}>
          <Input label={t('admin.name')} required maxLength={255} value={f.legalName} onChange={(e) => set('legalName', e.target.value)} />
          <Input label={t('admin.shortName')} maxLength={100} value={f.shortName} onChange={(e) => set('shortName', e.target.value)} />
          <Input label={t('admin.taxCode')} maxLength={20} value={f.taxCode} onChange={(e) => set('taxCode', e.target.value)} />
          {taxChanged && <p role="alert" className="rounded-md border border-warning/40 bg-warning-soft p-2 text-caption text-warning-fg">{t('adminGaps.taxCodeWarning')}</p>}
          <Input label={t('adminGaps.enterpriseRegNo')} maxLength={50} value={f.enterpriseRegNo} onChange={(e) => set('enterpriseRegNo', e.target.value)} />
          <Input label={t('adminGaps.registeredAddress')} maxLength={500} value={f.registeredAddress} onChange={(e) => set('registeredAddress', e.target.value)} />
          <Input label={t('adminGaps.legalRepName')} maxLength={150} value={f.legalRepName} onChange={(e) => set('legalRepName', e.target.value)} />
          <Input label={t('adminGaps.legalRepTitle')} maxLength={100} value={f.legalRepTitle} onChange={(e) => set('legalRepTitle', e.target.value)} />
          <Select label={t('admin.type')} value={f.entityType} onChange={(e) => set('entityType', e.target.value)}
            options={LEGAL_ENTITY_TYPES.map((x) => ({ value: x, label: t(`adminGaps.entityTypes.${x}`) }))} />
          <Checkbox label={t('admin.developer')} checked={f.isDeveloper} onChange={(e) => set('isDeveloper', e.target.checked)} />
          <Checkbox label={t('adminGaps.foreignInvestment')} checked={f.hasForeignInvestment} onChange={(e) => set('hasForeignInvestment', e.target.checked)} />
          <p className="text-caption text-ink-muted">{t('adminGaps.editHint')}</p>
          {save.isError && <ErrorState error={save.error} />}
          <div className="flex justify-end gap-2">
            <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
            <Button variant="primary" type="submit" loading={save.isPending}>{t('admin.save')}</Button>
          </div>
        </form>
      )}
    </Dialog>
  );
}
