import { ChevronRight, ListTree, Plus } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  Badge, Button, Card, DataTable, Dialog, EmptyState, ErrorState, Input, PageHeader, Skeleton, cx, focusRing, useConfirm, useToast, type DataColumn,
} from '../../../design-system';
import { useCatalogue, type CatalogueItem } from '../../../platform/catalogue/catalogue';
import { useCan } from '../../../platform/permissions/useCan';
import { type CatalogueType, useCatalogueTypes, useCreateCatalogueItem, useDeleteCatalogueItem, useSetCatalogueItemActive, useUpdateCatalogueItem } from '../api';
import { AdminEyebrow } from '../components/Settings';
import { inputCls } from './shared';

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
    <div className="flex flex-col gap-4">
      <PageHeader eyebrow={<AdminEyebrow />} title={t('catalogues.title')} description={t('catalogues.hint')} />
      {types.isPending ? <Card><Skeleton lines={6} /></Card> : types.isError ? <ErrorState error={types.error} onRetry={() => void types.refetch()} /> : (
        <div className="grid gap-4 lg:grid-cols-[18rem_1fr] lg:items-start">
          <nav aria-label={t('catalogues.types')} className="flex flex-col gap-1.5 lg:sticky lg:top-16">
            <h2 className="px-1 text-caption font-semibold uppercase tracking-wide text-ink-muted">{t('catalogues.types')}</h2>
            <ul className="divide-y divide-line overflow-hidden rounded-lg border border-line bg-surface shadow-card">
              {types.data.map((x) => {
                const current = type?.typeCode === x.typeCode;
                return (
                  <li key={x.typeCode}>
                    <button type="button" onClick={() => setSelected(x.typeCode)} aria-current={current || undefined}
                      className={cx('flex w-full items-center gap-2 px-3 py-2.5 text-left text-sm hover:bg-surface-2', focusRing, 'focus-visible:-outline-offset-2',
                        current && 'bg-primary-soft')}>
                      <span className="min-w-0 flex-1">
                        <span className={cx('block text-ink', current && 'font-semibold')}>{x.name}</span>
                        <span className="num block text-caption text-ink-muted">{t('catalogues.counts', { active: x.activeCount, total: x.itemCount })}</span>
                      </span>
                      <ChevronRight className="h-4 w-4 shrink-0 text-ink-subtle" aria-hidden />
                    </button>
                  </li>
                );
              })}
            </ul>
          </nav>
          {type ? <TypeItems key={type.typeCode} type={type} can={can} /> : <EmptyState icon={<ListTree />}>{t('catalogues.noTypes')}</EmptyState>}
        </div>
      )}
    </div>
  );
}

function TypeItems({ type, can }: { type: CatalogueType; can: boolean }) {
  const { t } = useTranslation();
  const items = useCatalogue(type.typeCode);
  const setActive = useSetCatalogueItemActive();
  const del = useDeleteCatalogueItem();
  const [editing, setEditing] = useState<Editing | null>(null);
  const canAddRoot = can && type.allowCustomItems;
  const { confirm } = useConfirm();
  const toast = useToast();
  const columns: DataColumn<CatalogueItem>[] = [
    { key: 'code', header: t('catalogues.code'), cell: (i) => <span className={cx('font-mono', i.parentCode && 'pl-5')}>{i.parentCode ? `↳ ${i.code}` : i.code}</span> },
    { key: 'label', header: t('catalogues.label'), cell: (i) => (
      <span className={cx('inline-flex items-center gap-1.5', !i.isActive && 'text-ink-muted')}>
        {i.colorHex && <span className="inline-block h-3 w-3 rounded-full ring-1 ring-line" style={{ backgroundColor: i.colorHex }} aria-hidden />}
        {i.label}
      </span>
    ) },
    { key: 'order', header: t('catalogues.order'), numeric: true, value: (i) => i.sortOrder },
    { key: 'state', header: t('catalogues.state'), cell: (i) => (
      <span className="flex flex-wrap gap-1">
        <Badge size="sm" tone={i.isActive ? 'success' : 'neutral'}>{i.isActive ? t('catalogues.active') : t('catalogues.inactive')}</Badge>
        {i.isSystem && <Badge size="sm" tone="info">{t('catalogues.system')}</Badge>}
        {i.isUsed && <Badge size="sm">{t('catalogues.used')}</Badge>}
      </span>
    ) },
    { key: 'actions', header: <span className="sr-only">{t('catalogues.edit')}</span>, align: 'right', cell: (i) => can && (
      <span className="flex flex-wrap justify-end gap-1">
        <Button size="sm" onClick={() => setEditing({ item: i, parentCode: i.parentCode ?? '' })}>{t('catalogues.edit')}</Button>
        {type.allowChildren && !i.parentCode && i.isActive && (
          <Button size="sm" variant="ghost" onClick={() => setEditing({ item: null, parentCode: i.code })}>{t('catalogues.addChild')}</Button>
        )}
        {!(i.isSystem && type.systemItemsLocked) && (
          <Button size="sm" variant="ghost" loading={setActive.isPending && setActive.variables?.id === i.id} onClick={() => setActive.mutate({ id: i.id, active: !i.isActive })}>
            {i.isActive ? t('catalogues.deactivate') : t('catalogues.activate')}
          </Button>
        )}
        {!i.isSystem && !i.isUsed && (
          <Button size="sm" variant="ghost" loading={del.isPending && del.variables === i.id} onClick={async () => {
            if (await confirm({ title: t('catalogues.delete'), message: t('catalogues.deleteConfirm', { code: i.code }), confirmLabel: t('catalogues.delete'), tone: 'danger' }))
              del.mutate(i.id, { onSuccess: () => toast.show({ title: t('catalogues.deleted', { code: i.code }) }) });
          }}>
            {t('catalogues.delete')}
          </Button>
        )}
      </span>
    ) },
  ];
  return (
    <Card title={type.name} description={type.description} padding="none"
      actions={canAddRoot && <Button variant="primary" icon={<Plus className="h-4 w-4" aria-hidden />} onClick={() => setEditing({ item: null, parentCode: '' })}>{t('catalogues.add')}</Button>}>
      {!type.allowCustomItems && <p className="border-b border-line px-4 py-2 text-caption text-ink-muted">{t('catalogues.fixedRoots')}</p>}
      {[setActive, del].map((m, n) => m.isError && <div key={n} className="p-3"><ErrorState error={m.error} /></div>)}
      <DataTable caption={type.name} columns={columns} rows={items.data ?? []} rowKey={(i) => i.id} loading={items.isPending}
        error={items.isError ? items.error : undefined} onRetry={() => void items.refetch()} empty={t('catalogues.empty')} />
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
      <form className="grid gap-3" onSubmit={(e) => {
        e.preventDefault();
        const sortOrder = Number(f.sortOrder) || 0;
        const colorHex = type.allowColor && f.colorHex ? f.colorHex : undefined;
        if (it) update.mutate({ id: it.id, label: f.label.trim(), sortOrder, colorHex, rowVersion: it.rowVersion }, { onSuccess: onClose });
        else create.mutate({ typeCode: type.typeCode, code: f.code.trim().toUpperCase(), label: f.label.trim(), sortOrder,
          parentCode: editing.parentCode || undefined, colorHex }, { onSuccess: onClose });
      }}>
        <Input label={t('catalogues.code')} required disabled={!!it} value={f.code} maxLength={50} pattern="[A-Za-z0-9][A-Za-z0-9_.\-]*"
          hint={t('catalogues.codeHint')} onChange={(e) => setF({ ...f, code: e.target.value })} />
        <Input label={t('catalogues.label')} required value={f.label} maxLength={255} onChange={(e) => setF({ ...f, label: e.target.value })} />
        <Input label={t('catalogues.order')} type="number" numeric min={0} max={100000} value={f.sortOrder} onChange={(e) => setF({ ...f, sortOrder: e.target.value })} />
        {type.allowColor && (
          <label className="grid gap-1 text-sm font-medium text-ink">{t('catalogues.color')}
            <span className="flex items-center gap-2">
              <input type="color" className="h-8 w-12 cursor-pointer rounded-md border border-line-strong bg-surface" value={f.colorHex || '#888888'} onChange={(e) => setF({ ...f, colorHex: e.target.value })} />
              <input className={inputCls} value={f.colorHex} placeholder="#RRGGBB" maxLength={7} onChange={(e) => setF({ ...f, colorHex: e.target.value })} />
            </span>
          </label>
        )}
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button variant="primary" type="submit" loading={m.isPending}>{t('admin.save')}</Button>
        </div>
      </form>
    </Dialog>
  );
}
