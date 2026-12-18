import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';
import type { CustomFieldDefinition, CustomFieldEntityType, CustomFieldType, CustomFieldValue } from '../../domain-ui/customFields';

/** Custom field definitions (ADR-079, core.customfield.manage). */
export type CustomFieldMeta = {
  entityTypes: Array<{ entityType: CustomFieldEntityType; label: string; supportedScopes: string[] }>;
  presets: string[];
  dataTypes: CustomFieldType[];
};

export type OptionDraft = { code: string; label: string; isActive: boolean; usageCount: number; isNew: boolean };
export type DefinitionDraft = {
  fieldCode: string; label: string; dataType: CustomFieldType; isRequired: boolean; isSensitive: boolean; isActive: boolean; decimals: string;
  minValue: string; maxValue: string; maxLength: string; validationPreset: string; defaultValue: string; helpText: string; groupName: string;
  scopeProjectIds: string; scopePropertyTypeIds: string; options: OptionDraft[];
  /** ADR-096 (BQ-172): purpose of processing (required), lock after the contract is signed. The classification follows isSensitive. */
  processingPurpose: string; lockAfterSign: boolean;
};

export const useCustomFieldMeta = () =>
  useQuery({ queryKey: ['admin', 'customFields', 'meta'], queryFn: ({ signal }) => http.get<CustomFieldMeta>('/core/custom-fields/entity-types', undefined, signal) });

export const useAdminDefinitions = (entityType: CustomFieldEntityType) =>
  useQuery({
    queryKey: ['customFields', 'definitions', entityType, true],
    queryFn: ({ signal }) => http.get<CustomFieldDefinition[]>('/core/custom-fields/definitions', { entityType, includeInactive: 'true' }, signal),
  });

export const useSaveDefinition = () => {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (v: { id: number | null; body: Record<string, unknown> }) =>
      v.id === null ? http.post<CustomFieldDefinition>('/core/custom-fields/definitions', v.body)
        : http.put<CustomFieldDefinition>(`/core/custom-fields/definitions/${v.id}`, v.body),
    onSettled: () => void qc.invalidateQueries({ queryKey: ['customFields'] }),
  });
};

export const useReorderDefinitions = () => {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (v: { entityType: CustomFieldEntityType; fieldIds: number[] }) => http.post<CustomFieldDefinition[]>('/core/custom-fields/definitions/reorder', v),
    onSettled: () => void qc.invalidateQueries({ queryKey: ['customFields'] }),
  });
};

const str = (v: number | null | undefined) => (v === null || v === undefined ? '' : String(v));
const defaultText = (v: CustomFieldValue) => (v === null ? '' : Array.isArray(v) ? v.join(',') : String(v));

export function emptyDraft(): DefinitionDraft {
  return {
    fieldCode: '', label: '', dataType: 'TEXT', isRequired: false, isSensitive: false, isActive: true, decimals: '', minValue: '', maxValue: '', maxLength: '',
    validationPreset: '', defaultValue: '', helpText: '', groupName: '', scopeProjectIds: '', scopePropertyTypeIds: '', options: [],
    processingPurpose: '', lockAfterSign: true,
  };
}

export function toDraft(d: CustomFieldDefinition): DefinitionDraft {
  return {
    fieldCode: d.fieldCode, label: d.label, dataType: d.dataType, isRequired: d.isRequired, isSensitive: d.isSensitive, isActive: d.isActive,
    decimals: str(d.decimals), minValue: str(d.minValue), maxValue: str(d.maxValue), maxLength: str(d.maxLength), validationPreset: d.validationPreset ?? '',
    defaultValue: defaultText(d.defaultValue), helpText: d.helpText ?? '', groupName: d.groupName ?? '',
    scopeProjectIds: d.scopeProjectIds.join(', '), scopePropertyTypeIds: d.scopePropertyTypeIds.join(', '),
    options: d.options.map((o) => ({ code: o.code, label: o.label, isActive: o.isActive, usageCount: o.usageCount, isNew: false })),
    processingPurpose: d.processingPurpose ?? '', lockAfterSign: d.lockAfterSign ?? true,
  };
}

const num = (s: string) => (s.trim() === '' ? null : Number(s.trim()));
const ids = (s: string) => s.split(/[,;\s]+/).map((x) => x.trim()).filter(Boolean).map(Number).filter((n) => Number.isInteger(n) && n > 0);

/** Draft → request body. The default value is typed by the field type; codes are upper-cased like the server does. */
export function toBody(entityType: CustomFieldEntityType, d: DefinitionDraft, rowVersion?: string): Record<string, unknown> {
  const hasOptions = d.dataType === 'SELECT' || d.dataType === 'MULTI_SELECT';
  const numeric = d.dataType === 'NUMBER' || d.dataType === 'MONEY';
  const text = d.dataType === 'TEXT' || d.dataType === 'LONG_TEXT';
  let defaultValue: CustomFieldValue = null;
  const dv = d.defaultValue.trim();
  if (dv) {
    if (numeric) defaultValue = Number(dv);
    else if (d.dataType === 'BOOLEAN') defaultValue = dv === 'true';
    else if (d.dataType === 'MULTI_SELECT') defaultValue = dv.split(',').map((x) => x.trim().toUpperCase()).filter(Boolean);
    else if (d.dataType === 'SELECT') defaultValue = dv.toUpperCase();
    else if (d.dataType === 'USER') defaultValue = Number(dv);
    else defaultValue = dv;
  }
  return {
    entityType, fieldCode: d.fieldCode.trim().toUpperCase(), label: d.label.trim(), dataType: d.dataType, isRequired: d.isRequired, isSensitive: d.isSensitive,
    isActive: d.isActive, decimals: numeric ? num(d.decimals) : null, minValue: numeric ? num(d.minValue) : null, maxValue: numeric ? num(d.maxValue) : null,
    maxLength: text ? num(d.maxLength) : null, validationPreset: d.dataType === 'TEXT' && d.validationPreset ? d.validationPreset : null,
    defaultValue, helpText: d.helpText.trim() || null, groupName: d.groupName.trim() || null,
    scopeProjectIds: ids(d.scopeProjectIds), scopePropertyTypeIds: ids(d.scopePropertyTypeIds),
    options: hasOptions ? d.options.map((o) => ({ code: o.code.trim().toUpperCase(), label: o.label.trim(), isActive: o.isActive })) : null,
    dataClassification: d.isSensitive ? 'NHAY_CAM' : 'THONG_THUONG', processingPurpose: d.processingPurpose.trim() || null, lockAfterSign: d.lockAfterSign,
    rowVersion,
  };
}

/** Moves the item at index `from` to index `to` (drag and drop / up-down buttons). */
export function move<T>(list: T[], from: number, to: number): T[] {
  if (from === to || from < 0 || to < 0 || from >= list.length || to >= list.length) return list;
  const copy = [...list];
  const [item] = copy.splice(from, 1);
  copy.splice(to, 0, item!);
  return copy;
}

/** A field code suggestion from the Vietnamese label: unaccented, upper case, underscores. */
export function codeFromLabel(label: string): string {
  return label.normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/đ/g, 'd').replace(/Đ/g, 'D')
    .toUpperCase().replace(/[^A-Z0-9]+/g, '_').replace(/^_+|_+$/g, '').replace(/^(\d)/, 'F_$1').slice(0, 50);
}

/** Scope pickers (ADR-084): the projects / property types a field can be limited to, instead of typing ids. */
export type ScopeOption = { id: number; label: string };
export const useScopeProjects = (enabled: boolean) =>
  useQuery({ queryKey: ['admin', 'customFields', 'scopeProjects'], enabled, staleTime: 60_000,
    queryFn: async ({ signal }) => (await http.get<{ items: Array<{ id: number; projectCode: string; projectName: string }> }>('/prj/projects', { pageSize: 200 }, signal))
      .items.map((p): ScopeOption => ({ id: p.id, label: `${p.projectCode} – ${p.projectName}` })) });
export const useScopePropertyTypes = (enabled: boolean) =>
  useQuery({ queryKey: ['admin', 'customFields', 'scopePropertyTypes'], enabled, staleTime: 60_000,
    queryFn: async ({ signal }) => (await http.get<Array<{ id: number; typeCode: string; typeName: string }>>('/prop/property-types', undefined, signal))
      .map((p): ScopeOption => ({ id: p.id, label: `${p.typeCode} – ${p.typeName}` })) });

/** Ids of a draft's comma list (order kept, duplicates and junk dropped). */
export function idList(csv: string): number[] {
  const out: number[] = [];
  for (const s of csv.split(/[,;\s]+/)) { const n = Number(s); if (s && Number.isInteger(n) && n > 0 && !out.includes(n)) out.push(n); }
  return out;
}
/** Adds or removes one id of a draft's comma list. */
export function toggleId(csv: string, id: number, on: boolean): string {
  const ids = idList(csv).filter((x) => x !== id);
  return (on ? [...ids, id] : ids).join(', ');
}
