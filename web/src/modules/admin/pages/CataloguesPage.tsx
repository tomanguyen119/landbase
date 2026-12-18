import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, Dialog, EmptyState, ErrorState, Field, Loading, PageHeader, cx } from '../../../design-system';
import { useCatalogue, type CatalogueItem } from '../../../platform/catalogue/catalogue';
import { useCan } from '../../../platform/permissions/useCan';
import { type CatalogueType, useCatalogueTypes, useCreateCatalogueItem, useDeleteCatalogueItem, useSetCatalogueItemActive, useUpdateCatalogueItem } from '../api';
import { inputCls, th } from './shared';

type Editing = { item: CatalogueItem | null; parentCode: string };

/**
 * "Danh mục" (ADR-082): business lists each tenant tailors – label, order, colour, active – without changing system behaviour. The code is fixed once
 * created; a deactivated item is hidden from new entry but kept on existing records; only an item never used can be deleted.
 */
export function CataloguesPage() {
  const { t } = useTranslation();
  const can = useCan('core.catalogue.manage');
  const types = useCatalogueTypes();
  const [selected, setSelected] = useState<string | null>(null);
  const type = types.data?.find((x) => x.typeCode === selected) ?? types.data?.[0];
  return (
    <>
      <PageHeader title={t('catalogues.title')} />
      <p className="mb-3 text-sm text-ink-muted">{t('catalogues.hint')}</p>
      {types.isPending ? <Loading /> : types.isError ? <ErrorState error={types.error} onRetry={() => void types.refetch()} /> : (
        <div className="grid gap-4 lg:grid-cols-[18rem_1fr]">
          <Card title={t('catalogues.types')}>
            <ul className="flex flex-col gap-1 text-sm">
              {types.data.map((x) => (
                <li key={x.typeCode}>
                  <button type="button" onClick={() => setSelected(x.typeCode)}
                    className={cx('w-full rounded-md px-2 py-1.5 text-left hover:bg-surface-2', type?.typeCode === x.typeCode && 'bg-surface-2 font-medium')}>
                    {x.name}
                    <span className="block text-xs text-ink-muted">{t('catalogues.counts', { active: x.activeCount, total: x.itemCount })}</span>
                  </button>
                </li>
              ))}
            </ul>
          </Card>
          {type ? <TypeItems key={type.typeCode} type={type} can={can} /> : <EmptyState>{t('catalogues.noTypes')}</EmptyState>}
        </div>
      )}
    </>
  );
}

function TypeItems({ type, can }: { type: CatalogueType; can: boolean }) {
  const { t } = useTranslation();
  const items = useCatalogue(type.typeCode);
  const setActive = useSetCatalogueItemActive();
  const del = useDeleteCatalogueItem();
  const [editing, setEditing] = useState<Editing | null>(null);
  const canAddRoot = can && type.allowCustomItems;
  return (
    <Card title={type.name} actions={canAddRoot && <Button variant="primary" onClick={() => setEditing({ item: null, parentCode: '' })}>{t('catalogues.add')}</Button>}>
      <p className="mb-3 text-sm text-ink-muted">{type.description}</p>
      {!type.allowCustomItems && <p className="mb-3 text-xs text-ink-muted">{t('catalogues.fixedRoots')}</p>}
      {[setActive, del].map((m, n) => m.isError && <div key={n} className="mb-3"><ErrorState error={m.error} /></div>)}
      {items.isPending ? <Loading /> : items.isError ? <ErrorState error={items.error} onRetry={() => void items.refetch()} /> : items.data.length === 0 ? (
        <EmptyState>{t('catalogues.empty')}</EmptyState>
      ) : (
        <table className="w-full text-sm">
          <thead><tr className={th}>
            <th>{t('catalogues.code')}</th><th>{t('catalogues.label')}</th><th className="text-right">{t('catalogues.order')}</th>
            <th>{t('catalogues.state')}</th><th />
          </tr></thead>
          <tbody>{items.data.map((i) => (
            <tr key={i.id} className={cx('border-t border-line', !i.isActive && 'text-ink-muted')}>
              <td className={cx('font-mono', i.parentCode && 'pl-6')}>{i.parentCode ? `↳ ${i.code}` : i.code}</td>
              <td>
                {i.colorHex && <span className="mr-1 inline-block h-3 w-3 rounded-full align-middle" style={{ backgroundColor: i.colorHex }} aria-hidden />}
                {i.label}
              </td>
              <td className="text-right tabular-nums">{i.sortOrder}</td>
              <td className="text-xs">
                {i.isActive ? t('catalogues.active') : t('catalogues.inactive')}
                {i.isSystem && ` · ${t('catalogues.system')}`}{i.isUsed && ` · ${t('catalogues.used')}`}
              </td>
              <td className="whitespace-nowrap text-right">
                {can && (
                  <span className="flex justify-end gap-1">
                    <Button onClick={() => setEditing({ item: i, parentCode: i.parentCode ?? '' })}>{t('catalogues.edit')}</Button>
                    {type.allowChildren && !i.parentCode && i.isActive && (
                      <Button onClick={() => setEditing({ item: null, parentCode: i.code })}>{t('catalogues.addChild')}</Button>
                    )}
                    {!(i.isSystem && type.systemItemsLocked) && (
                      <Button loading={setActive.isPending} onClick={() => setActive.mutate({ id: i.id, active: !i.isActive })}>
                        {i.isActive ? t('catalogues.deactivate') : t('catalogues.activate')}
                      </Button>
                    )}
                    {!i.isSystem && !i.isUsed && (
                      <Button loading={del.isPending} onClick={() => { if (window.confirm(t('catalogues.deleteConfirm', { code: i.code }))) del.mutate(i.id); }}>
                        {t('catalogues.delete')}
                      </Button>
                    )}
                  </span>
                )}
              </td>
            </tr>
          ))}</tbody>
        </table>
      )}
      {editing && <ItemDialog type={type} editing={editing} onClose={() => setEditing(null)} />}
    </Card>
  );
}

function ItemDialog({ type, editing, onClose }: { type: CatalogueType; editing: Editing; onClose: () => void }) {
  const { t } = useTranslation();
  const create = useCreateCatalogueItem();
  const update = useUpdateCatalogueItem();
  const it = editing.item;
  const [f, setF] = useState({ code: it?.code ?? '', label: it?.label ?? '', sortOrder: String(it?.sortOrder ?? 100), colorHex: it?.colorHex ?? '' });
  const m = it ? update : create;
  return (
    <Dialog open title={it ? t('catalogues.editTitle', { code: it.code }) : editing.parentCode ? t('catalogues.addChildTitle', { parent: editing.parentCode })
      : t('catalogues.add')} onClose={onClose}>
      <form className="grid gap-2" onSubmit={(e) => {
        e.preventDefault();
        const sortOrder = Number(f.sortOrder) || 0;
        const colorHex = type.allowColor && f.colorHex ? f.colorHex : undefined;
        if (it) update.mutate({ id: it.id, label: f.label.trim(), sortOrder, colorHex, rowVersion: it.rowVersion }, { onSuccess: onClose });
        else create.mutate({ typeCode: type.typeCode, code: f.code.trim().toUpperCase(), label: f.label.trim(), sortOrder,
          parentCode: editing.parentCode || undefined, colorHex }, { onSuccess: onClose });
      }}>
        <Field label={t('catalogues.code')} required disabled={!!it} value={f.code} maxLength={50} pattern="[A-Za-z0-9][A-Za-z0-9_.\-]*"
          onChange={(e) => setF({ ...f, code: e.target.value })} />
        <p className="text-xs text-ink-muted">{t('catalogues.codeHint')}</p>
        <Field label={t('catalogues.label')} required value={f.label} maxLength={255} onChange={(e) => setF({ ...f, label: e.target.value })} />
        <Field label={t('catalogues.order')} type="number" min={0} max={100000} value={f.sortOrder} onChange={(e) => setF({ ...f, sortOrder: e.target.value })} />
        {type.allowColor && (
          <label className="grid gap-1 text-sm">{t('catalogues.color')}
            <span className="flex items-center gap-2">
              <input type="color" className="h-8 w-12" value={f.colorHex || '#888888'} onChange={(e) => setF({ ...f, colorHex: e.target.value })} />
              <input className={inputCls} value={f.colorHex} placeholder="#RRGGBB" maxLength={7} onChange={(e) => setF({ ...f, colorHex: e.target.value })} />
            </span>
          </label>
        )}
        {m.isError && <ErrorState error={m.error} />}
        <Button variant="primary" type="submit" loading={m.isPending}>{t('admin.save')}</Button>
      </form>
    </Dialog>
  );
}
