import { Building2, Plus } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Badge, Button, Card, Checkbox, DataTable, Dialog, EmptyState, ErrorState, Input, PageHeader, Select, useToast, type DataColumn } from '../../../design-system';
import { useCan } from '../../../platform/permissions/useCan';
import { useCreateLegalEntity, useLegalEntities, type LegalEntity } from '../api';
import { AdminEyebrow } from '../components/Settings';
import { LegalEntityEditDialog } from './LegalEntityEditDialog';

const TYPES = ['HOLDING', 'PROJECT_COMPANY', 'DISTRIBUTION', 'OPERATIONS', 'CONSTRUCTION', 'OTHER'];

/** Legal entities of the tenant (M02/M20): the companies of the group (multi-company); each record is edited in a dialog. */
export function LegalEntitiesPage() {
  const { t } = useTranslation();
  const toast = useToast();
  const q = useLegalEntities();
  const can = useCan('core.legalentity.manage');
  const create = useCreateLegalEntity();
  const [open, setOpen] = useState(false);
  const empty = { code: '', legalName: '', shortName: '', taxCode: '', entityType: 'PROJECT_COMPANY', isDeveloper: true };
  const [f, setF] = useState(empty);
  const [editId, setEditId] = useState<number | null>(null);
  const columns: DataColumn<LegalEntity>[] = [
    { key: 'code', header: t('admin.code'), sortable: true, value: (l) => l.legalEntityCode, cell: (l) => <span className="font-mono">{l.legalEntityCode}</span> },
    { key: 'name', header: t('admin.name'), sortable: true, value: (l) => l.legalName, cell: (l) => (
      <span className="inline-flex flex-wrap items-center gap-1.5">{l.legalName}{l.isDeveloper && <Badge size="sm" tone="primary">{t('admin.developer')}</Badge>}</span>
    ) },
    { key: 'tax', header: t('admin.taxCode'), value: (l) => l.taxCode ?? '–', cell: (l) => <span className="num">{l.taxCode ?? '–'}</span> },
    { key: 'type', header: t('admin.type'), sortable: true, value: (l) => t(`adminGaps.entityTypes.${l.entityType}`, { defaultValue: l.entityType }) },
    { key: 'status', header: t('admin.status'), value: (l) => l.status, cell: (l) => <Badge tone={l.status === 'ACTIVE' ? 'success' : 'neutral'} dot>{l.status}</Badge> },
    ...(can ? [{ key: 'actions', header: <span className="sr-only">{t('adminGaps.edit')}</span>, align: 'right' as const,
      cell: (l: LegalEntity) => <Button size="sm" onClick={() => setEditId(l.id)}>{t('adminGaps.edit')}</Button> }] : []),
  ];
  return (
    <div className="flex flex-col gap-4">
      <PageHeader eyebrow={<AdminEyebrow />} title={t('admin.les')} description={t('admin.lesHint')}
        actions={can && <Button variant="primary" icon={<Plus className="h-4 w-4" aria-hidden />} onClick={() => { create.reset(); setF(empty); setOpen(true); }}>{t('admin.create')}</Button>} />
      <Card padding="none">
        <DataTable caption={t('admin.les')} columns={columns} rows={q.data ?? []} rowKey={(l) => l.id} loading={q.isPending}
          error={q.isError ? q.error : undefined} onRetry={() => void q.refetch()}
          onRowClick={can ? (l) => setEditId(l.id) : undefined} rowLabel={(l) => `${l.legalEntityCode} – ${l.legalName}`}
          empty={<EmptyState size="sm" icon={<Building2 />} title={t('app.none')} />} />
      </Card>
      <Dialog open={open} title={t('admin.newLe')} onClose={() => setOpen(false)}>
        <form className="grid gap-3" onSubmit={(e) => {
          e.preventDefault();
          create.mutate({ ...f, shortName: f.shortName || undefined, taxCode: f.taxCode || undefined },
            { onSuccess: () => { setOpen(false); toast.show({ title: t('admin.saved'), tone: 'success' }); } });
        }}>
          <Input label={t('admin.code')} required value={f.code} onChange={(e) => setF({ ...f, code: e.target.value })} />
          <Input label={t('admin.name')} required value={f.legalName} onChange={(e) => setF({ ...f, legalName: e.target.value })} />
          <div className="grid gap-3 sm:grid-cols-2">
            <Input label={t('admin.shortName')} value={f.shortName} onChange={(e) => setF({ ...f, shortName: e.target.value })} />
            <Input label={t('admin.taxCode')} value={f.taxCode} onChange={(e) => setF({ ...f, taxCode: e.target.value })} />
          </div>
          <Select label={t('admin.type')} value={f.entityType} onChange={(e) => setF({ ...f, entityType: e.target.value })}
            options={TYPES.map((x) => ({ value: x, label: t(`adminGaps.entityTypes.${x}`) }))} />
          <Checkbox label={t('admin.developer')} checked={f.isDeveloper} onChange={(e) => setF({ ...f, isDeveloper: e.target.checked })} />
          {create.isError && <ErrorState error={create.error} />}
          <div className="flex justify-end gap-2">
            <Button type="button" onClick={() => setOpen(false)}>{t('app.cancel')}</Button>
            <Button variant="primary" type="submit" loading={create.isPending}>{t('admin.save')}</Button>
          </div>
        </form>
      </Dialog>
      {editId != null && <LegalEntityEditDialog id={editId} onClose={() => setEditId(null)} />}
    </div>
  );
}
