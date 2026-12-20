import { ArrowDown, ArrowUp, GripVertical, Lock, Plus, Trash2 } from 'lucide-react';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Badge, Button, Card, Checkbox, Dialog, EmptyState, ErrorState, IconButton, Input, Loading, PageHeader, Select, Skeleton, Tabs, cx } from '../../../design-system';
import type { CustomFieldDefinition, CustomFieldEntityType, CustomFieldType } from '../../../domain-ui/customFields';
import { useCan } from '../../../platform/permissions/useCan';
import {
  codeFromLabel, emptyDraft, idList, move, toBody, toDraft, toggleId, useAdminDefinitions, useCustomFieldMeta, useReorderDefinitions, useSaveDefinition,
  useScopeProjects, useScopePropertyTypes, type DefinitionDraft, type ScopeOption,
} from '../customFieldsApi';
import { AdminEyebrow } from '../components/Settings';
import { inputCls } from './shared';

/**
 * "Trường dữ liệu tùy chỉnh" (ADR-079): fields per entity type with drag-and-drop order and an option editor. The code and, once values exist,
 * the type are fixed; fields and used options are deactivated, never deleted. Identity numbers / bank accounts are refused by the server.
 */
export function CustomFieldsPage() {
  const { t } = useTranslation();
  const canManage = useCan('core.customfield.manage');
  const meta = useCustomFieldMeta();
  const [entityType, setEntityType] = useState<CustomFieldEntityType>('PROPERTY');
  const list = useAdminDefinitions(entityType);
  const reorder = useReorderDefinitions();
  const [order, setOrder] = useState<CustomFieldDefinition[]>([]);
  const [dragIndex, setDragIndex] = useState<number | null>(null);
  const [editing, setEditing] = useState<CustomFieldDefinition | 'new' | null>(null);

  useEffect(() => setOrder(list.data ?? []), [list.data]);

  if (!canManage) return <ErrorState error={new Error(t('errors.FORBIDDEN'))} />;
  const commitOrder = (next: CustomFieldDefinition[]) => {
    setOrder(next);
    reorder.mutate({ entityType, fieldIds: next.map((d) => d.id) });
  };

  const cell = 'px-3 py-2 align-middle';
  const head = 'sticky top-0 border-b border-line bg-surface/95 px-3 py-2 text-left text-caption font-medium text-ink-muted';
  const table = list.isPending ? <div className="p-4"><Skeleton lines={5} /></div> : list.isError ? <div className="p-3"><ErrorState error={list.error} onRetry={() => void list.refetch()} /></div>
    : order.length === 0 ? <EmptyState size="sm">{t('customFields.empty')}</EmptyState> : (
      // Hand-written table: rows are draggable (DataTable has no drag-and-drop); arrow buttons give the same reordering by keyboard.
      <div className="overflow-x-auto scrollbar-thin">
        <table className="w-full border-separate border-spacing-0 text-sm">
          <caption className="sr-only">{t('customFields.title')}</caption>
          <thead>
            <tr>
              <th scope="col" className={cx(head, 'w-24')}><span className="sr-only">{t('customFields.order')}</span></th>
              <th scope="col" className={head}>{t('customFields.label')}</th><th scope="col" className={head}>{t('customFields.code')}</th>
              <th scope="col" className={head}>{t('customFields.type')}</th><th scope="col" className={head}>{t('customFields.group')}</th>
              <th scope="col" className={head}>{t('customFields.flags')}</th><th scope="col" className={cx(head, 'text-right')}>{t('customFields.usage')}</th>
              <th scope="col" className={head}><span className="sr-only">{t('customFields.edit')}</span></th>
            </tr>
          </thead>
          <tbody>
            {order.map((d, i) => (
              <tr key={d.id} draggable onDragStart={() => setDragIndex(i)} onDragOver={(e) => e.preventDefault()}
                onDrop={() => { if (dragIndex !== null) commitOrder(move(order, dragIndex, i)); setDragIndex(null); }}
                className={cx('border-b border-line transition-colors hover:bg-surface-2 [&>td]:border-b [&>td]:border-line', !d.isActive && 'text-ink-muted', dragIndex === i && 'opacity-50')}>
                <td className={cx(cell, 'whitespace-nowrap')}>
                  <span className="inline-flex items-center gap-0.5">
                    <GripVertical className="h-4 w-4 cursor-grab text-ink-subtle" aria-hidden />
                    <IconButton size="sm" label={t('customFields.moveUp')} icon={<ArrowUp />} disabled={i === 0} onClick={() => commitOrder(move(order, i, i - 1))} />
                    <IconButton size="sm" label={t('customFields.moveDown')} icon={<ArrowDown />} disabled={i === order.length - 1} onClick={() => commitOrder(move(order, i, i + 1))} />
                  </span>
                </td>
                <td className={cell}>{d.label}{d.isSensitive && <Lock className="ml-1 inline h-3 w-3" aria-label={t('customFields.sensitive')} />}</td>
                <td className={cx(cell, 'font-mono text-caption')}>{d.fieldCode}</td>
                <td className={cell}>{t(`customFields.types.${d.dataType}`)}</td>
                <td className={cell}>{d.groupName ?? '—'}</td>
                <td className={cell}>
                  <span className="flex flex-wrap gap-1">
                    {d.isRequired && <Badge size="sm" tone="primary">{t('customFields.required')}</Badge>}
                    {!d.isActive && <Badge size="sm">{t('customFields.inactive')}</Badge>}
                    {(d.scopeProjectIds.length > 0 || d.scopePropertyTypeIds.length > 0) && <Badge size="sm" tone="info">{t('customFields.scoped')}</Badge>}
                    {!d.isRequired && d.isActive && d.scopeProjectIds.length === 0 && d.scopePropertyTypeIds.length === 0 && <span className="text-ink-subtle">—</span>}
                  </span>
                </td>
                <td className={cx(cell, 'num text-right')}>{d.valueCount}</td>
                <td className={cx(cell, 'text-right')}><Button size="sm" variant="ghost" onClick={() => setEditing(d)}>{t('customFields.edit')}</Button></td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    );

  return (
    <div className="flex flex-col gap-4">
      <PageHeader eyebrow={<AdminEyebrow />} title={t('customFields.title')} description={t('customFields.hint')}
        actions={<Button variant="primary" icon={<Plus className="h-4 w-4" aria-hidden />} onClick={() => setEditing('new')}>{t('customFields.create')}</Button>} />
      {meta.isError && <ErrorState error={meta.error} />}
      <Tabs label={t('customFields.entityType')} value={entityType} onChange={setEntityType}
        items={(meta.data?.entityTypes ?? []).map((e) => ({ id: e.entityType, label: e.label }))}>
        <Card padding="none">
          {table}
          {reorder.isError && <div className="p-3"><ErrorState error={reorder.error} /></div>}
        </Card>
      </Tabs>
      {editing !== null && (
        <DefinitionDialog entityType={entityType} definition={editing === 'new' ? null : editing} presets={meta.data?.presets ?? []}
          scopes={meta.data?.entityTypes.find((e) => e.entityType === entityType)?.supportedScopes ?? []}
          dataTypes={meta.data?.dataTypes ?? []} onClose={() => setEditing(null)} />
      )}
    </div>
  );
}

function DefinitionDialog({ entityType, definition, presets, scopes, dataTypes, onClose }: {
  entityType: CustomFieldEntityType; definition: CustomFieldDefinition | null; presets: string[]; scopes: string[]; dataTypes: CustomFieldType[];
  onClose: () => void;
}) {
  const { t } = useTranslation();
  const save = useSaveDefinition();
  const projects = useScopeProjects(scopes.includes('PROJECT'));
  const types = useScopePropertyTypes(scopes.includes('PROPERTY_TYPE'));
  const [d, setD] = useState<DefinitionDraft>(definition ? toDraft(definition) : emptyDraft());
  const set = (patch: Partial<DefinitionDraft>) => setD((x) => ({ ...x, ...patch }));
  const isNew = definition === null;
  const typeLocked = !isNew && definition.valueCount > 0;
  const hasOptions = d.dataType === 'SELECT' || d.dataType === 'MULTI_SELECT';
  const numeric = d.dataType === 'NUMBER' || d.dataType === 'MONEY';
  const setOption = (i: number, patch: Partial<DefinitionDraft['options'][number]>) =>
    set({ options: d.options.map((o, j) => (j === i ? { ...o, ...patch } : o)) });

  return (
    <Dialog open size="lg" title={isNew ? t('customFields.create') : t('customFields.editTitle', { code: definition.fieldCode })} onClose={onClose}>
      <form className="flex max-h-[70vh] flex-col gap-3 overflow-y-auto pr-1"
        onSubmit={(e) => { e.preventDefault(); save.mutate({ id: definition?.id ?? null, body: toBody(entityType, d, definition?.rowVersion) }, { onSuccess: onClose }); }}>
        <Input label={t('customFields.label')} required value={d.label} maxLength={200}
          onChange={(e) => set({ label: e.target.value, ...(isNew && (d.fieldCode === '' || d.fieldCode === codeFromLabel(d.label)) ? { fieldCode: codeFromLabel(e.target.value) } : {}) })} />
        <Input label={t('customFields.code')} required value={d.fieldCode} disabled={!isNew} maxLength={50} onChange={(e) => set({ fieldCode: e.target.value.toUpperCase() })} />
        <Select label={t('customFields.type')} value={d.dataType} disabled={typeLocked} hint={typeLocked ? t('customFields.typeLocked') : undefined}
          onChange={(e) => set({ dataType: e.target.value as CustomFieldType })}
          options={dataTypes.map((dt) => ({ value: dt, label: t(`customFields.types.${dt}`) }))} />
        <Input label={t('customFields.group')} value={d.groupName} maxLength={100} onChange={(e) => set({ groupName: e.target.value })} />
        <Input label={t('customFields.helpText')} value={d.helpText} maxLength={500} onChange={(e) => set({ helpText: e.target.value })} />
        <Input label={t('customFields.processingPurpose')} required value={d.processingPurpose} maxLength={500}
          onChange={(e) => set({ processingPurpose: e.target.value })} />
        {numeric && (
          <div className="grid grid-cols-3 gap-2">
            <Input numeric label={t('customFields.decimals')} inputMode="numeric" value={d.decimals} onChange={(e) => set({ decimals: e.target.value })} />
            <Input label={t('customFields.min')} inputMode="decimal" value={d.minValue} onChange={(e) => set({ minValue: e.target.value })} />
            <Input label={t('customFields.max')} inputMode="decimal" value={d.maxValue} onChange={(e) => set({ maxValue: e.target.value })} />
          </div>
        )}
        {(d.dataType === 'TEXT' || d.dataType === 'LONG_TEXT') && (
          <Input label={t('customFields.maxLength')} inputMode="numeric" value={d.maxLength} onChange={(e) => set({ maxLength: e.target.value })} />
        )}
        {d.dataType === 'TEXT' && (
          <Select label={t('customFields.preset')} value={d.validationPreset} onChange={(e) => set({ validationPreset: e.target.value })}
            options={[{ value: '', label: t('customFields.noPreset') }, ...presets.map((p) => ({ value: p, label: t(`customFields.presets.${p}`, { defaultValue: p }) }))]} />
        )}
        {hasOptions && (
          <fieldset className="flex flex-col gap-2">
            <legend className="mb-1 text-sm font-medium text-ink">{t('customFields.options')}</legend>
            {d.options.map((o, i) => (
              <div key={i} className="flex items-center gap-1">
                <input className={`${inputCls} w-28 font-mono`} aria-label={t('customFields.optionCode')} placeholder={t('customFields.optionCode')} value={o.code}
                  disabled={!o.isNew} onChange={(e) => setOption(i, { code: e.target.value.toUpperCase() })} />
                <input className={`${inputCls} flex-1`} aria-label={t('customFields.optionLabel')} placeholder={t('customFields.optionLabel')} value={o.label}
                  onChange={(e) => setOption(i, { label: e.target.value, ...(o.isNew && (o.code === '' || o.code === codeFromLabel(o.label)) ? { code: codeFromLabel(e.target.value) } : {}) })} />
                <Checkbox label={<span className="text-caption">{t('customFields.active')}</span>} checked={o.isActive} onChange={(e) => setOption(i, { isActive: e.target.checked })} />
                <IconButton size="sm" label={t('customFields.moveUp')} icon={<ArrowUp />} disabled={i === 0} onClick={() => set({ options: move(d.options, i, i - 1) })} />
                <IconButton size="sm" label={t('customFields.removeOption')} icon={<Trash2 />} disabled={o.usageCount > 0}
                  title={o.usageCount > 0 ? t('customFields.optionInUse', { n: o.usageCount }) : undefined}
                  onClick={() => set({ options: d.options.filter((_, j) => j !== i) })} />
              </div>
            ))}
            <div><Button type="button" variant="ghost" onClick={() => set({ options: [...d.options, { code: '', label: '', isActive: true, usageCount: 0, isNew: true }] })}>
              <Plus className="h-4 w-4" aria-hidden />{t('customFields.addOption')}</Button></div>
          </fieldset>
        )}
        <Input label={t('customFields.defaultValue')} value={d.defaultValue} placeholder={t('customFields.defaultHint')} onChange={(e) => set({ defaultValue: e.target.value })} />
        {scopes.includes('PROJECT') && (
          <ScopePicker label={t('customFields.scopeProjects')} value={d.scopeProjectIds} options={projects.data ?? []} loading={projects.isPending}
            onChange={(v) => set({ scopeProjectIds: v })} />
        )}
        {scopes.includes('PROPERTY_TYPE') && (
          <ScopePicker label={t('customFields.scopePropertyTypes')} value={d.scopePropertyTypeIds} options={types.data ?? []} loading={types.isPending}
            onChange={(v) => set({ scopePropertyTypeIds: v })} />
        )}
        <div className="flex flex-wrap gap-x-5 gap-y-2">
          <Checkbox label={t('customFields.required')} checked={d.isRequired} onChange={(e) => set({ isRequired: e.target.checked })} />
          <Checkbox label={t('customFields.sensitive')} checked={d.isSensitive} onChange={(e) => set({ isSensitive: e.target.checked })} />
          {entityType === 'CONTRACT' && (
            <Checkbox label={t('customFields.lockAfterSign')} checked={d.lockAfterSign} onChange={(e) => set({ lockAfterSign: e.target.checked })} />
          )}
          <Checkbox label={t('customFields.active')} checked={d.isActive} onChange={(e) => set({ isActive: e.target.checked })} />
        </div>
        <p className="rounded-md border border-warning/40 bg-warning-soft p-2 text-caption text-warning-fg">{t('customFields.piiWarning')}</p>
        {save.isError && <ErrorState error={save.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" variant="ghost" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={save.isPending}>{t('app.save')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

/** Checklist of projects / property types for a field's scope; none ticked = all. Ids no longer listed (no access, deleted) stay and can be removed. */
export function ScopePicker({ label, value, options, loading, onChange }: { label: string; value: string; options: ScopeOption[]; loading: boolean;
  onChange: (csv: string) => void }) {
  const { t } = useTranslation();
  const ids = idList(value);
  const known = new Set(options.map((o) => o.id));
  const all = [...options, ...ids.filter((id) => !known.has(id)).map((id) => ({ id, label: `#${id}` }))];
  return (
    <fieldset className="flex flex-col gap-1 text-sm">
      <legend className="font-medium text-ink">{label}</legend>
      <span className="text-caption text-ink-muted">{ids.length === 0 ? t('customFields.scopeAll') : t('customFields.scopeCount', { n: ids.length })}</span>
      {loading ? <Loading /> : all.length === 0 ? <span className="text-xs text-ink-muted">{t('customFields.scopeNone')}</span> : (
        <div className="grid max-h-40 grid-cols-1 gap-x-4 overflow-y-auto sm:grid-cols-2">
          {all.map((o) => (
            <label key={o.id} className="flex items-center gap-1">
              <input type="checkbox" checked={ids.includes(o.id)} onChange={(e) => onChange(toggleId(value, o.id, e.target.checked))} />{o.label}
            </label>
          ))}
        </div>
      )}
    </fieldset>
  );
}
