import { Pencil, Plus } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Button, Card, Dialog, EmptyState, ErrorState, Field, Loading, PageHeader, cx } from '../../../design-system';
import { useCan } from '../../../platform/permissions/useCan';
import { DOC_TYPE_CATEGORIES, toggledDocType, useDocTypes, useSaveDocType, type DocType } from '../api';

const select = 'rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm';

/** ADR-104: catalogue of legal document types (danh mục loại giấy tờ pháp lý) – list, create, edit, deactivate / reactivate. */
export function LegalDocumentTypesPage() {
  const { t } = useTranslation();
  const types = useDocTypes();
  const canManage = useCan('lgl.doctype.manage');
  const toggle = useSaveDocType();
  const [editing, setEditing] = useState<DocType | 'new' | null>(null);
  const [showInactive, setShowInactive] = useState(true);
  const rows = (types.data ?? []).filter((x) => showInactive || x.status === 'ACTIVE');
  return (
    <>
      <PageHeader title={t('bizGaps.docTypes.title')} actions={canManage && (
        <Button variant="primary" onClick={() => setEditing('new')}><Plus className="h-4 w-4" aria-hidden />{t('bizGaps.docTypes.create')}</Button>
      )}>
        <Link className="text-sm text-primary underline" to="/app/legal-documents">{t('nav.legalDocuments')}</Link>
      </PageHeader>
      <label className="mb-3 flex items-center gap-2 text-sm">
        <input type="checkbox" checked={showInactive} onChange={(e) => setShowInactive(e.target.checked)} /> {t('bizGaps.showInactive')}
      </label>
      {toggle.isError && <div className="mb-3"><ErrorState error={toggle.error} /></div>}
      <Card>
        {types.isPending ? <Loading /> : types.isError ? <ErrorState error={types.error} onRetry={() => void types.refetch()} />
          : rows.length === 0 ? <EmptyState>{t('bizGaps.docTypes.empty')}</EmptyState> : (
            <table className="w-full text-sm">
              <thead><tr className="text-left text-ink-muted">
                <th className="py-2">{t('bizGaps.code')}</th><th>{t('bizGaps.name')}</th><th>{t('bizGaps.docTypes.category')}</th>
                <th>{t('bizGaps.docTypes.hasExpiry')}</th><th>{t('bizGaps.status')}</th><th />
              </tr></thead>
              <tbody>
                {rows.map((x) => (
                  <tr key={x.id} className={cx('border-t border-line', x.status !== 'ACTIVE' && 'text-ink-muted')}>
                    <td className="py-2 font-mono">{x.typeCode}</td><td>{x.typeName}</td>
                    <td>{t(`bizGaps.docTypeCategories.${x.category}`, { defaultValue: x.category })}</td>
                    <td>{x.hasExpiry ? t('bizGaps.yes') : t('bizGaps.no')}</td>
                    <td>{t(`bizGaps.statuses.${x.status}`, { defaultValue: x.status })}</td>
                    <td className="whitespace-nowrap text-right">
                      {canManage && (
                        <>
                          <Button aria-label={t('bizGaps.edit')} onClick={() => setEditing(x)}><Pencil className="h-4 w-4" aria-hidden /></Button>
                          <Button className="ml-2" loading={toggle.isPending} onClick={() => {
                            if (x.status !== 'ACTIVE' || window.confirm(t('bizGaps.docTypes.deactivateAsk', { code: x.typeCode }))) toggle.mutate({ id: x.id, body: toggledDocType(x) });
                          }}>{x.status === 'ACTIVE' ? t('bizGaps.deactivate') : t('bizGaps.activate')}</Button>
                        </>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        <p className="mt-2 text-xs text-ink-muted">{t('bizGaps.docTypes.hint')}</p>
      </Card>
      {editing !== null && <DocTypeDialog value={editing === 'new' ? null : editing} onClose={() => setEditing(null)} />}
    </>
  );
}

function DocTypeDialog({ value, onClose }: { value: DocType | null; onClose: () => void }) {
  const { t } = useTranslation();
  const m = useSaveDocType();
  const [f, setF] = useState({ typeCode: value?.typeCode ?? '', typeName: value?.typeName ?? '', category: value?.category ?? '', hasExpiry: value?.hasExpiry ?? false });
  return (
    <Dialog open title={value ? t('bizGaps.docTypes.edit') : t('bizGaps.docTypes.create')} onClose={onClose}>
      <form className="grid gap-3" onSubmit={(e) => {
        e.preventDefault();
        m.mutate({ id: value?.id, body: { typeCode: f.typeCode.trim().toUpperCase(), typeName: f.typeName.trim(), category: f.category, hasExpiry: f.hasExpiry,
          status: value?.status === 'INACTIVE' ? 'INACTIVE' : 'ACTIVE', rowVersion: value?.rowVersion } }, { onSuccess: onClose });
      }}>
        <Field label={t('bizGaps.code')} required maxLength={50} value={f.typeCode} onChange={(e) => setF({ ...f, typeCode: e.target.value })} />
        {value && <p className="-mt-2 text-xs text-ink-muted">{t('bizGaps.docTypes.codeInUse')}</p>}
        <Field label={t('bizGaps.name')} required maxLength={255} value={f.typeName} onChange={(e) => setF({ ...f, typeName: e.target.value })} />
        <label className="grid gap-1 text-sm font-medium">{t('bizGaps.docTypes.category')}
          <select className={select} required value={f.category} onChange={(e) => setF({ ...f, category: e.target.value })}>
            <option value="">{t('bizGaps.choose')}</option>
            {DOC_TYPE_CATEGORIES.map((c) => <option key={c} value={c}>{t(`bizGaps.docTypeCategories.${c}`)}</option>)}
          </select>
        </label>
        <label className="flex items-center gap-2 text-sm">
          <input type="checkbox" checked={f.hasExpiry} onChange={(e) => setF({ ...f, hasExpiry: e.target.checked })} /> {t('bizGaps.docTypes.hasExpiry')}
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
