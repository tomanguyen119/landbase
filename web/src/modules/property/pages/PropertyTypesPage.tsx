import { Pencil, Plus } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Badge, Button, Card, Checkbox, DataTable, Dialog, ErrorState, IconButton, Input, PageHeader, Select, useToast, type DataColumn } from '../../../design-system';
import { useCan } from '../../../platform/permissions/useCan';
import { AREA_BASES, PROPERTY_CATEGORIES, RESIDENTIAL_CATEGORIES, usePropertyTypes, useSavePropertyType, type PropertyType } from '../api';

/** ADR-104: product types (loại sản phẩm) – create, edit and stop using a type. A type in use keeps its category (PROP_TYPE_IN_USE). */
export function PropertyTypesPage() {
  const { t } = useTranslation();
  const types = usePropertyTypes();
  const canManage = useCan('prop.propertytype.manage');
  const [editing, setEditing] = useState<PropertyType | 'new' | null>(null);
  const columns: DataColumn<PropertyType>[] = [
    { key: 'code', header: t('bizGaps.code'), value: (x) => x.typeCode, sortable: true, cell: (x) => <span className="num font-mono text-caption font-medium">{x.typeCode}</span> },
    { key: 'name', header: t('bizGaps.name'), value: (x) => x.typeName, sortable: true },
    { key: 'category', header: t('bizGaps.propertyTypes.category'), value: (x) => t(`bizGaps.propertyCategories.${x.category}`, { defaultValue: x.category }), sortable: true },
    { key: 'residential', header: t('bizGaps.propertyTypes.residential'), cell: (x) => (x.isResidential ? t('bizGaps.yes') : t('bizGaps.no')) },
    { key: 'basis', header: t('bizGaps.propertyTypes.areaBasis'), cell: (x) => t(`property.bases.${x.defaultAreaBasis}`, { defaultValue: x.defaultAreaBasis }) },
    {
      key: 'status', header: t('bizGaps.status'),
      cell: (x) => <Badge size="sm" tone={x.status === 'ACTIVE' ? 'success' : 'neutral'} dot>{t(`bizGaps.statuses.${x.status}`, { defaultValue: x.status })}</Badge>,
    },
    ...(canManage ? [{
      key: 'edit', header: <span className="sr-only">{t('bizGaps.edit')}</span>, align: 'right' as const, width: '4rem',
      cell: (x: PropertyType) => <IconButton size="sm" label={`${t('bizGaps.edit')} ${x.typeCode}`} icon={<Pencil />} onClick={() => setEditing(x)} />,
    }] : []),
  ];
  return (
    <>
      <PageHeader title={t('bizGaps.propertyTypes.title')} description={t('property.typesDescription')} actions={canManage && (
        <Button variant="primary" icon={<Plus className="h-4 w-4" aria-hidden />} onClick={() => setEditing('new')}>{t('bizGaps.propertyTypes.create')}</Button>
      )} />
      <Card padding="none" footer={<p className="mr-auto text-caption text-ink-muted">{t('bizGaps.propertyTypes.hint')}</p>}>
        <DataTable caption={t('bizGaps.propertyTypes.title')} columns={columns} rows={types.data ?? []} rowKey={(x) => x.id}
          loading={types.isPending} error={types.isError ? types.error : undefined} onRetry={() => void types.refetch()}
          empty={t('bizGaps.propertyTypes.empty')} />
      </Card>
      {editing !== null && <PropertyTypeDialog value={editing === 'new' ? null : editing} onClose={() => setEditing(null)} />}
    </>
  );
}

export function PropertyTypeDialog({ value, onClose }: { value: PropertyType | null; onClose: () => void }) {
  const { t } = useTranslation();
  const toast = useToast();
  const m = useSavePropertyType();
  const [f, setF] = useState({ typeCode: value?.typeCode ?? '', typeName: value?.typeName ?? '', category: value?.category ?? '',
    isResidential: value?.isResidential ?? false, defaultAreaBasis: value?.defaultAreaBasis ?? '', status: value?.status ?? 'ACTIVE' });
  return (
    <Dialog open title={value ? t('bizGaps.propertyTypes.edit') : t('bizGaps.propertyTypes.create')} onClose={onClose}>
      <form className="grid gap-3" onSubmit={(e) => {
        e.preventDefault();
        m.mutate({ id: value?.id, body: { ...f, typeCode: f.typeCode.trim().toUpperCase(), typeName: f.typeName.trim(), rowVersion: value?.rowVersion } },
          { onSuccess: () => { toast.show({ title: t('property.typeSaved'), tone: 'success' }); onClose(); } });
      }}>
        <div className="grid gap-3 sm:grid-cols-2">
          <Input label={t('bizGaps.code')} required maxLength={50} value={f.typeCode} onChange={(e) => setF({ ...f, typeCode: e.target.value })} />
          <Input label={t('bizGaps.name')} required maxLength={255} value={f.typeName} onChange={(e) => setF({ ...f, typeName: e.target.value })} />
          <Select label={t('bizGaps.propertyTypes.category')} required value={f.category} placeholder={t('bizGaps.choose')}
            onChange={(e) => setF({ ...f, category: e.target.value, isResidential: value ? f.isResidential : RESIDENTIAL_CATEGORIES.includes(e.target.value) })}
            options={PROPERTY_CATEGORIES.map((c) => ({ value: c, label: t(`bizGaps.propertyCategories.${c}`) }))} />
          <Select label={t('bizGaps.propertyTypes.areaBasis')} required value={f.defaultAreaBasis} placeholder={t('bizGaps.choose')}
            onChange={(e) => setF({ ...f, defaultAreaBasis: e.target.value })} options={AREA_BASES.map((b) => ({ value: b, label: t(`property.bases.${b}`) }))} />
          <Select label={t('bizGaps.status')} value={f.status} onChange={(e) => setF({ ...f, status: e.target.value })}
            options={['ACTIVE', 'INACTIVE'].map((s) => ({ value: s, label: t(`bizGaps.statuses.${s}`) }))} />
        </div>
        <Checkbox label={t('bizGaps.propertyTypes.residential')} checked={f.isResidential} onChange={(e) => setF({ ...f, isResidential: e.target.checked })} />
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2 border-t border-line pt-3">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending}>{t('app.save')}</Button>
        </div>
      </form>
    </Dialog>
  );
}
