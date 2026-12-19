import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, Dialog, ErrorState, Field, Loading, PageHeader } from '../../../design-system';
import { useCan } from '../../../platform/permissions/useCan';
import { useCreateLegalEntity, useLegalEntities } from '../api';
import { LegalEntityEditDialog } from './LegalEntityEditDialog';
import { inputCls, th } from './shared';

/** Legal entities of the tenant (M02/M20). */
export function LegalEntitiesPage() {
  const { t } = useTranslation();
  const q = useLegalEntities();
  const can = useCan('core.legalentity.manage');
  const create = useCreateLegalEntity();
  const [open, setOpen] = useState(false);
  const empty = { code: '', legalName: '', shortName: '', taxCode: '', entityType: 'PROJECT_COMPANY', isDeveloper: true };
  const [f, setF] = useState(empty);
  const [editId, setEditId] = useState<number | null>(null);
  return (
    <>
      <PageHeader title={t('admin.les')} actions={can && <Button variant="primary" onClick={() => { create.reset(); setF(empty); setOpen(true); }}>{t('admin.create')}</Button>} />
      <Card>
        {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : (
          <table className="w-full text-sm">
            <thead><tr className={th}><th>{t('admin.code')}</th><th>{t('admin.name')}</th><th>{t('admin.taxCode')}</th><th>{t('admin.type')}</th><th>{t('admin.status')}</th>{can && <th />}</tr></thead>
            <tbody>{q.data.map((l) => (
              <tr key={l.id} className="border-t border-line">
                <td className="font-mono">{l.legalEntityCode}</td><td>{l.legalName}{l.isDeveloper && <span className="ml-1 text-xs text-primary">({t('admin.developer')})</span>}</td>
                <td>{l.taxCode ?? '–'}</td><td>{t(`adminGaps.entityTypes.${l.entityType}`, { defaultValue: l.entityType })}</td><td>{l.status}</td>
                {can && <td className="text-right"><Button onClick={() => setEditId(l.id)}>{t('adminGaps.edit')}</Button></td>}
              </tr>))}</tbody>
          </table>
        )}
      </Card>
      <Dialog open={open} title={t('admin.newLe')} onClose={() => setOpen(false)}>
        <form className="grid gap-2" onSubmit={(e) => {
          e.preventDefault();
          create.mutate({ ...f, shortName: f.shortName || undefined, taxCode: f.taxCode || undefined }, { onSuccess: () => setOpen(false) });
        }}>
          <Field label={t('admin.code')} required value={f.code} onChange={(e) => setF({ ...f, code: e.target.value })} />
          <Field label={t('admin.name')} required value={f.legalName} onChange={(e) => setF({ ...f, legalName: e.target.value })} />
          <Field label={t('admin.shortName')} value={f.shortName} onChange={(e) => setF({ ...f, shortName: e.target.value })} />
          <Field label={t('admin.taxCode')} value={f.taxCode} onChange={(e) => setF({ ...f, taxCode: e.target.value })} />
          <label className="grid gap-1 text-sm">{t('admin.type')}
            <select className={inputCls} value={f.entityType} onChange={(e) => setF({ ...f, entityType: e.target.value })}>
              {['HOLDING', 'PROJECT_COMPANY', 'DISTRIBUTION', 'OPERATIONS', 'CONSTRUCTION', 'OTHER'].map((x) => <option key={x} value={x}>{t(`adminGaps.entityTypes.${x}`)}</option>)}
            </select>
          </label>
          <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={f.isDeveloper} onChange={(e) => setF({ ...f, isDeveloper: e.target.checked })} />{t('admin.developer')}</label>
          {create.isError && <ErrorState error={create.error} />}
          <Button variant="primary" type="submit" loading={create.isPending}>{t('admin.save')}</Button>
        </form>
      </Dialog>
      {editId != null && <LegalEntityEditDialog id={editId} onClose={() => setEditId(null)} />}
    </>
  );
}
