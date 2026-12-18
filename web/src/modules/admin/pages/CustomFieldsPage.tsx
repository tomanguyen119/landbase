import { ArrowDown, ArrowUp, GripVertical, Lock, Plus, Trash2 } from 'lucide-react';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, Dialog, EmptyState, ErrorState, Field, Loading, PageHeader } from '../../../design-system';
import type { CustomFieldDefinition, CustomFieldEntityType, CustomFieldType } from '../../../domain-ui/customFields';
import { useCan } from '../../../platform/permissions/useCan';
import {
  codeFromLabel, emptyDraft, idList, move, toBody, toDraft, toggleId, useAdminDefinitions, useCustomFieldMeta, useReorderDefinitions, useSaveDefinition,
  useScopeProjects, useScopePropertyTypes, type DefinitionDraft, type ScopeOption,
} from '../customFieldsApi';
import { inputCls, th } from './shared';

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

  return (
    <>
      <PageHeader title={t('customFields.title')} actions={<Button variant="primary" onClick={() => setEditing('new')}><Plus className="h-4 w-4" aria-hidden />{t('customFields.create')}</Button>}>
        <p className="text-sm text-ink-muted">{t('customFields.hint')}</p>
      </PageHeader>
      <div role="tablist" aria-label={t('customFields.entityType')} className="mb-3 flex flex-wrap gap-2">
        {(meta.data?.entityTypes ?? []).map((e) => (
          <Button key={e.entityType} role="tab" aria-selected={e.entityType === entityType} variant={e.entityType === entityType ? 'primary' : 'secondary'}
            onClick={() => setEntityType(e.entityType)}>
            {e.label}
          </Button>
        ))}
      </div>
      {meta.isError && <ErrorState error={meta.error} />}
      <Card>
        {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} onRetry={() => void list.refetch()} /> : order.length === 0
          ? <EmptyState>{t('customFields.empty')}</EmptyState> : (
          <table className="w-full text-sm">
            <thead>
              <tr className={th}>
                <th className="w-16" /><th>{t('customFields.label')}</th><th>{t('customFields.code')}</th><th>{t('customFields.type')}</th>
                <th>{t('customFields.group')}</th><th>{t('customFields.flags')}</th><th>{t('customFields.usage')}</th><th />
              </tr>
            </thead>
            <tbody>
              {order.map((d, i) => (
                <tr key={d.id} draggable onDragStart={() => setDragIndex(i)} onDragOver={(e) => e.preventDefault()}
                  onDrop={() => { if (dragIndex !== null) commitOrder(move(order, dragIndex, i)); setDragIndex(null); }}
                  className={`border-t border-line ${d.isActive ? '' : 'text-ink-muted'}`}>
                  <td className="whitespace-nowrap py-1">
                    <GripVertical className="inline h-4 w-4 cursor-grab text-ink-muted" aria-hidden />
                    <button type="button" className="p-0.5" aria-label={t('customFields.moveUp')} disabled={i === 0} onClick={() => commitOrder(move(order, i, i - 1))}>
                      <ArrowUp className="h-3 w-3" aria-hidden />
                    </button>
                    <button type="button" className="p-0.5" aria-label={t('customFields.moveDown')} disabled={i === order.length - 1}
                      onClick={() => commitOrder(move(order, i, i + 1))}>
                      <ArrowDown className="h-3 w-3" aria-hidden />
                    </button>
                  </td>
                  <td className="py-1">{d.label}{d.isSensitive && <Lock className="ml-1 inline h-3 w-3" aria-label={t('customFields.sensitive')} />}</td>
                  <td className="py-1 font-mono text-xs">{d.fieldCode}</td>
                  <td className="py-1">{t(`customFields.types.${d.dataType}`)}</td>
                  <td className="py-1">{d.groupName ?? '—'}</td>
                  <td className="py-1 text-xs">
                    {[d.isRequired && t('customFields.required'), !d.isActive && t('customFields.inactive'),
                      (d.scopeProjectIds.length > 0 || d.scopePropertyTypeIds.length > 0) && t('customFields.scoped')].filter(Boolean).join(' · ') || '—'}
                  </td>
                  <td className="py-1 tabular-nums">{d.valueCount}</td>
                  <td className="py-1 text-right"><Button variant="ghost" onClick={() => setEditing(d)}>{t('customFields.edit')}</Button></td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        {reorder.isError && <ErrorState error={reorder.error} />}
      </Card>
      {editing !== null && (
        <DefinitionDialog entityType={entityType} definition={editing === 'new' ? null : editing} presets={meta.data?.presets ?? []}
          scopes={meta.data?.entityTypes.find((e) => e.entityType === entityType)?.supportedScopes ?? []}
          dataTypes={meta.data?.dataTypes ?? []} onClose={() => setEditing(null)} />
      )}
    </>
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
    <Dialog open title={isNew ? t('customFields.create') : t('customFields.editTitle', { code: definition.fieldCode })} onClose={onClose}>
      <form className="flex max-h-[70vh] flex-col gap-3 overflow-y-auto pr-1"
        onSubmit={(e) => { e.preventDefault(); save.mutate({ id: definition?.id ?? null, body: toBody(entityType, d, definition?.rowVersion) }, { onSuccess: onClose }); }}>
        <Field label={t('customFields.label')} required value={d.label} maxLength={200}
          onChange={(e) => set({ label: e.target.value, ...(isNew && (d.fieldCode === '' || d.fieldCode === codeFromLabel(d.label)) ? { fieldCode: codeFromLabel(e.target.value) } : {}) })} />
        <Field label={t('customFields.code')} required value={d.fieldCode} disabled={!isNew} maxLength={50} onChange={(e) => set({ fieldCode: e.target.value.toUpperCase() })} />
        <label className="flex flex-col gap-1 text-sm font-medium">
          {t('customFields.type')}
          <select className={inputCls} value={d.dataType} disabled={typeLocked} onChange={(e) => set({ dataType: e.target.value as CustomFieldType })}>
            {dataTypes.map((dt) => <option key={dt} value={dt}>{t(`customFields.types.${dt}`)}</option>)}
          </select>
          {typeLocked && <span className="text-xs font-normal text-ink-muted">{t('customFields.typeLocked')}</span>}
        </label>
        <Field label={t('customFields.group')} value={d.groupName} maxLength={100} onChange={(e) => set({ groupName: e.target.value })} />
        <Field label={t('customFields.helpText')} value={d.helpText} maxLength={500} onChange={(e) => set({ helpText: e.target.value })} />
        <Field label={t('customFields.processingPurpose')} required value={d.processingPurpose} maxLength={500}
          onChange={(e) => set({ processingPurpose: e.target.value })} />
        {numeric && (
          <div className="grid grid-cols-3 gap-2">
            <Field label={t('customFields.decimals')} inputMode="numeric" value={d.decimals} onChange={(e) => set({ decimals: e.target.value })} />
            <Field label={t('customFields.min')} inputMode="decimal" value={d.minValue} onChange={(e) => set({ minValue: e.target.value })} />
            <Field label={t('customFields.max')} inputMode="decimal" value={d.maxValue} onChange={(e) => set({ maxValue: e.target.value })} />
          </div>
        )}
        {(d.dataType === 'TEXT' || d.dataType === 'LONG_TEXT') && (
          <Field label={t('customFields.maxLength')} inputMode="numeric" value={d.maxLength} onChange={(e) => set({ maxLength: e.target.value })} />
        )}
        {d.dataType === 'TEXT' && (
          <label className="flex flex-col gap-1 text-sm font-medium">
            {t('customFields.preset')}
            <select className={inputCls} value={d.validationPreset} onChange={(e) => set({ validationPreset: e.target.value })}>
              <option value="">{t('customFields.noPreset')}</option>
              {presets.map((p) => <option key={p} value={p}>{t(`customFields.presets.${p}`, { defaultValue: p })}</option>)}
            </select>
          </label>
        )}
        {hasOptions && (
          <fieldset className="flex flex-col gap-2">
            <legend className="text-sm font-medium">{t('customFields.options')}</legend>
            {d.options.map((o, i) => (
              <div key={i} className="flex items-center gap-1">
                <input className={`${inputCls} w-28 font-mono`} aria-label={t('customFields.optionCode')} placeholder={t('customFields.optionCode')} value={o.code}
                  disabled={!o.isNew} onChange={(e) => setOption(i, { code: e.target.value.toUpperCase() })} />
                <input className={`${inputCls} flex-1`} aria-label={t('customFields.optionLabel')} placeholder={t('customFields.optionLabel')} value={o.label}
                  onChange={(e) => setOption(i, { label: e.target.value, ...(o.isNew && (o.code === '' || o.code === codeFromLabel(o.label)) ? { code: codeFromLabel(e.target.value) } : {}) })} />
                <label className="flex items-center gap-1 text-xs"><input type="checkbox" checked={o.isActive} onChange={(e) => setOption(i, { isActive: e.target.checked })} />{t('customFields.active')}</label>
                <button type="button" className="p-1" aria-label={t('customFields.moveUp')} disabled={i === 0} onClick={() => set({ options: move(d.options, i, i - 1) })}><ArrowUp className="h-3 w-3" aria-hidden /></button>
                <button type="button" className="p-1 disabled:opacity-40" aria-label={t('customFields.removeOption')} disabled={o.usageCount > 0}
                  title={o.usageCount > 0 ? t('customFields.optionInUse', { n: o.usageCount }) : undefined}
                  onClick={() => set({ options: d.options.filter((_, j) => j !== i) })}><Trash2 className="h-3 w-3" aria-hidden /></button>
              </div>
            ))}
            <div><Button type="button" variant="ghost" onClick={() => set({ options: [...d.options, { code: '', label: '', isActive: true, usageCount: 0, isNew: true }] })}>
              <Plus className="h-4 w-4" aria-hidden />{t('customFields.addOption')}</Button></div>
          </fieldset>
        )}
        <Field label={t('customFields.defaultValue')} value={d.defaultValue} placeholder={t('customFields.defaultHint')} onChange={(e) => set({ defaultValue: e.target.value })} />
        {scopes.includes('PROJECT') && (
          <ScopePicker label={t('customFields.scopeProjects')} value={d.scopeProjectIds} options={projects.data ?? []} loading={projects.isPending}
            onChange={(v) => set({ scopeProjectIds: v })} />
        )}
        {scopes.includes('PROPERTY_TYPE') && (
          <ScopePicker label={t('customFields.scopePropertyTypes')} value={d.scopePropertyTypeIds} options={types.data ?? []} loading={types.isPending}
            onChange={(v) => set({ scopePropertyTypeIds: v })} />
        )}
        <div className="flex flex-wrap gap-4 text-sm">
          <label className="flex items-center gap-1"><input type="checkbox" checked={d.isRequired} onChange={(e) => set({ isRequired: e.target.checked })} />{t('customFields.required')}</label>
          <label className="flex items-center gap-1"><input type="checkbox" checked={d.isSensitive} onChange={(e) => set({ isSensitive: e.target.checked })} />{t('customFields.sensitive')}</label>
          {entityType === 'CONTRACT' && (
            <label className="flex items-center gap-1"><input type="checkbox" checked={d.lockAfterSign} onChange={(e) => set({ lockAfterSign: e.target.checked })} />
              {t('customFields.lockAfterSign')}</label>
          )}
          <label className="flex items-center gap-1"><input type="checkbox" checked={d.isActive} onChange={(e) => set({ isActive: e.target.checked })} />{t('customFields.active')}</label>
        </div>
        <p className="text-xs text-ink-muted">{t('customFields.piiWarning')}</p>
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
      <legend className="font-medium">{label}</legend>
      <span className="text-xs text-ink-muted">{ids.length === 0 ? t('customFields.scopeAll') : t('customFields.scopeCount', { n: ids.length })}</span>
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
