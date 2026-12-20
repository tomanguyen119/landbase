import { FolderOpen, Pencil, Plus } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import {
  Badge, Button, Card, Checkbox, DataTable, Dialog, EmptyState, ErrorState, IconButton, Input, PageHeader, Select, Switch, useConfirm, useToast,
  type DataColumn,
} from '../../../design-system';
import { useCan } from '../../../platform/permissions/useCan';
import { DOC_TYPE_CATEGORIES, toggledDocType, useDocTypes, useSaveDocType, type DocType } from '../api';

/** ADR-104: catalogue of legal document types (danh mục loại giấy tờ pháp lý) – list, create, edit, deactivate / reactivate. */
export function LegalDocumentTypesPage() {
  const { t } = useTranslation();
  const types = useDocTypes();
  const canManage = useCan('lgl.doctype.manage');
  const toggle = useSaveDocType();
  const { confirm } = useConfirm();
  const toast = useToast();
  const [editing, setEditing] = useState<DocType | 'new' | null>(null);
  const [showInactive, setShowInactive] = useState(true);
  const rows = (types.data ?? []).filter((x) => showInactive || x.status === 'ACTIVE');

  const flip = async (x: DocType) => {
    if (x.status === 'ACTIVE' && !(await confirm({ title: t('bizGaps.docTypes.deactivateAsk', { code: x.typeCode }), confirmLabel: t('bizGaps.deactivate'), tone: 'danger' }))) return;
    toggle.mutate({ id: x.id, body: toggledDocType(x) }, {
      onSuccess: () => toast.show({ tone: 'success', title: x.status === 'ACTIVE' ? t('legal.typeDeactivated', { code: x.typeCode }) : t('legal.typeActivated', { code: x.typeCode }) }),
    });
  };

  const columns: DataColumn<DocType>[] = [
    { key: 'code', header: t('bizGaps.code'), value: (x) => x.typeCode, cell: (x) => <span className="font-mono">{x.typeCode}</span> },
    { key: 'name', header: t('bizGaps.name'), value: (x) => x.typeName },
    { key: 'category', header: t('bizGaps.docTypes.category'), value: (x) => t(`bizGaps.docTypeCategories.${x.category}`, { defaultValue: x.category }) },
    { key: 'expiry', header: t('bizGaps.docTypes.hasExpiry'), value: (x) => (x.hasExpiry ? t('bizGaps.yes') : t('bizGaps.no')) },
    { key: 'status', header: t('bizGaps.status'), value: (x) => x.status, cell: (x) => (
      <Badge dot tone={x.status === 'ACTIVE' ? 'success' : 'neutral'}>{t(`bizGaps.statuses.${x.status}`, { defaultValue: x.status })}</Badge>
    ) },
    ...(canManage ? [{ key: 'actions', header: <span className="sr-only">{t('legal.actionsColumn')}</span>, align: 'right' as const, className: 'whitespace-nowrap',
      cell: (x: DocType) => (
        <div className="flex justify-end gap-2">
          <IconButton variant="secondary" label={t('bizGaps.edit')} icon={<Pencil className="h-4 w-4" aria-hidden />} onClick={() => setEditing(x)} />
          <Button size="sm" loading={toggle.isPending && toggle.variables?.id === x.id} onClick={() => void flip(x)}>
            {x.status === 'ACTIVE' ? t('bizGaps.deactivate') : t('bizGaps.activate')}
          </Button>
        </div>
      ) }] : []),
  ];

  return (
    <>
      <PageHeader title={t('bizGaps.docTypes.title')} description={t('bizGaps.docTypes.hint')}
        actions={canManage && (
          <Button variant="primary" icon={<Plus className="h-4 w-4" aria-hidden />} onClick={() => setEditing('new')}>{t('bizGaps.docTypes.create')}</Button>
        )}>
        <Link className="text-sm text-primary underline" to="/app/legal-documents">{t('nav.legalDocuments')}</Link>
      </PageHeader>
      {toggle.isError && <div className="mb-3"><ErrorState error={toggle.error} /></div>}
      <Card padding="none">
        <div className="border-b border-line px-3 py-2.5">
          <Switch label={t('bizGaps.showInactive')} checked={showInactive} onChange={setShowInactive} />
        </div>
        {!types.isPending && !types.isError && rows.length === 0 ? (
          <EmptyState icon={<FolderOpen className="h-6 w-6" aria-hidden />} title={t('bizGaps.docTypes.empty')}
            action={canManage && <Button onClick={() => setEditing('new')}>{t('bizGaps.docTypes.create')}</Button>} />
        ) : (
          <DataTable<DocType> caption={t('bizGaps.docTypes.title')} columns={columns} rows={rows} rowKey={(x) => x.id}
            loading={types.isPending} error={types.isError ? types.error : undefined} onRetry={() => void types.refetch()}
            onRowClick={canManage ? (x) => setEditing(x) : undefined} rowLabel={(x) => `${t('bizGaps.edit')} ${x.typeCode}`} />
        )}
      </Card>
      {editing !== null && <DocTypeDialog value={editing === 'new' ? null : editing} onClose={() => setEditing(null)} />}
    </>
  );
}

function DocTypeDialog({ value, onClose }: { value: DocType | null; onClose: () => void }) {
  const { t } = useTranslation();
  const m = useSaveDocType();
  const toast = useToast();
  const [f, setF] = useState({ typeCode: value?.typeCode ?? '', typeName: value?.typeName ?? '', category: value?.category ?? '', hasExpiry: value?.hasExpiry ?? false });
  return (
    <Dialog open title={value ? t('bizGaps.docTypes.edit') : t('bizGaps.docTypes.create')} onClose={onClose}>
      <form className="grid gap-3" onSubmit={(e) => {
        e.preventDefault();
        m.mutate({ id: value?.id, body: { typeCode: f.typeCode.trim().toUpperCase(), typeName: f.typeName.trim(), category: f.category, hasExpiry: f.hasExpiry,
          status: value?.status === 'INACTIVE' ? 'INACTIVE' : 'ACTIVE', rowVersion: value?.rowVersion } },
          { onSuccess: () => { toast.show({ tone: 'success', title: t('legal.typeSaved') }); onClose(); } });
      }}>
        <Input label={t('bizGaps.code')} required maxLength={50} value={f.typeCode} onChange={(e) => setF({ ...f, typeCode: e.target.value })}
          hint={value ? t('bizGaps.docTypes.codeInUse') : undefined} />
        <Input label={t('bizGaps.name')} required maxLength={255} value={f.typeName} onChange={(e) => setF({ ...f, typeName: e.target.value })} />
        <Select label={t('bizGaps.docTypes.category')} required value={f.category} onChange={(e) => setF({ ...f, category: e.target.value })}
          placeholder={t('bizGaps.choose')} options={DOC_TYPE_CATEGORIES.map((c) => ({ value: c, label: t(`bizGaps.docTypeCategories.${c}`) }))} />
        <Checkbox label={t('bizGaps.docTypes.hasExpiry')} checked={f.hasExpiry} onChange={(e) => setF({ ...f, hasExpiry: e.target.checked })} />
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending}>{t('app.save')}</Button>
        </div>
      </form>
    </Dialog>
  );
}
