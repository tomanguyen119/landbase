import { Pencil, Plus } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, Dialog, EmptyState, ErrorState, Field, Loading, PageHeader, cx } from '../../../design-system';
import { useCan } from '../../../platform/permissions/useCan';
import { AREA_BASES, PROPERTY_CATEGORIES, RESIDENTIAL_CATEGORIES, usePropertyTypes, useSavePropertyType, type PropertyType } from '../api';

const select = 'rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm';

/** ADR-104: product types (loại sản phẩm) – create, edit and stop using a type. A type in use keeps its category (PROP_TYPE_IN_USE). */
export function PropertyTypesPage() {
  const { t } = useTranslation();
  const types = usePropertyTypes();
  const canManage = useCan('prop.propertytype.manage');
  const [editing, setEditing] = useState<PropertyType | 'new' | null>(null);
  return (
    <>
      <PageHeader title={t('bizGaps.propertyTypes.title')} actions={canManage && (
        <Button variant="primary" onClick={() => setEditing('new')}><Plus className="h-4 w-4" aria-hidden />{t('bizGaps.propertyTypes.create')}</Button>
      )} />
      <Card>
        {types.isPending ? <Loading /> : types.isError ? <ErrorState error={types.error} onRetry={() => void types.refetch()} />
          : types.data.length === 0 ? <EmptyState>{t('bizGaps.propertyTypes.empty')}</EmptyState> : (
            <table className="w-full text-sm">
              <thead><tr className="text-left text-ink-muted">
                <th className="py-2">{t('bizGaps.code')}</th><th>{t('bizGaps.name')}</th><th>{t('bizGaps.propertyTypes.category')}</th>
                <th>{t('bizGaps.propertyTypes.residential')}</th><th>{t('bizGaps.propertyTypes.areaBasis')}</th><th>{t('bizGaps.status')}</th><th />
              </tr></thead>
              <tbody>
                {types.data.map((x) => (
                  <tr key={x.id} className={cx('border-t border-line', x.status !== 'ACTIVE' && 'text-ink-muted')}>
                    <td className="py-2 font-mono">{x.typeCode}</td><td>{x.typeName}</td>
                    <td>{t(`bizGaps.propertyCategories.${x.category}`, { defaultValue: x.category })}</td>
                    <td>{x.isResidential ? t('bizGaps.yes') : t('bizGaps.no')}</td>
                    <td>{t(`property.bases.${x.defaultAreaBasis}`, { defaultValue: x.defaultAreaBasis })}</td>
                    <td>{t(`bizGaps.statuses.${x.status}`, { defaultValue: x.status })}</td>
                    <td className="text-right">
                      {canManage && <Button aria-label={t('bizGaps.edit')} onClick={() => setEditing(x)}><Pencil className="h-4 w-4" aria-hidden /></Button>}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        <p className="mt-2 text-xs text-ink-muted">{t('bizGaps.propertyTypes.hint')}</p>
      </Card>
      {editing !== null && <PropertyTypeDialog value={editing === 'new' ? null : editing} onClose={() => setEditing(null)} />}
    </>
  );
}

export function PropertyTypeDialog({ value, onClose }: { value: PropertyType | null; onClose: () => void }) {
  const { t } = useTranslation();
  const m = useSavePropertyType();
  const [f, setF] = useState({ typeCode: value?.typeCode ?? '', typeName: value?.typeName ?? '', category: value?.category ?? '',
    isResidential: value?.isResidential ?? false, defaultAreaBasis: value?.defaultAreaBasis ?? '', status: value?.status ?? 'ACTIVE' });
  return (
    <Dialog open title={value ? t('bizGaps.propertyTypes.edit') : t('bizGaps.propertyTypes.create')} onClose={onClose}>
      <form className="grid gap-3" onSubmit={(e) => {
        e.preventDefault();
        m.mutate({ id: value?.id, body: { ...f, typeCode: f.typeCode.trim().toUpperCase(), typeName: f.typeName.trim(), rowVersion: value?.rowVersion } },
          { onSuccess: onClose });
      }}>
        <Field label={t('bizGaps.code')} required maxLength={50} value={f.typeCode} onChange={(e) => setF({ ...f, typeCode: e.target.value })} />
        <Field label={t('bizGaps.name')} required maxLength={255} value={f.typeName} onChange={(e) => setF({ ...f, typeName: e.target.value })} />
        <label className="grid gap-1 text-sm font-medium">{t('bizGaps.propertyTypes.category')}
          <select className={select} required value={f.category}
            onChange={(e) => setF({ ...f, category: e.target.value, isResidential: value ? f.isResidential : RESIDENTIAL_CATEGORIES.includes(e.target.value) })}>
            <option value="">{t('bizGaps.choose')}</option>
            {PROPERTY_CATEGORIES.map((c) => <option key={c} value={c}>{t(`bizGaps.propertyCategories.${c}`)}</option>)}
          </select>
        </label>
        <label className="flex items-center gap-2 text-sm">
          <input type="checkbox" checked={f.isResidential} onChange={(e) => setF({ ...f, isResidential: e.target.checked })} /> {t('bizGaps.propertyTypes.residential')}
        </label>
        <label className="grid gap-1 text-sm font-medium">{t('bizGaps.propertyTypes.areaBasis')}
          <select className={select} required value={f.defaultAreaBasis} onChange={(e) => setF({ ...f, defaultAreaBasis: e.target.value })}>
            <option value="">{t('bizGaps.choose')}</option>
            {AREA_BASES.map((b) => <option key={b} value={b}>{t(`property.bases.${b}`)}</option>)}
          </select>
        </label>
        <label className="grid gap-1 text-sm font-medium">{t('bizGaps.status')}
          <select className={select} value={f.status} onChange={(e) => setF({ ...f, status: e.target.value })}>
            {['ACTIVE', 'INACTIVE'].map((s) => <option key={s} value={s}>{t(`bizGaps.statuses.${s}`)}</option>)}
          </select>
        </label>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending}>{t('app.save')}</Button>
        </div>
      </form>
    </Dialog>
  );
}
