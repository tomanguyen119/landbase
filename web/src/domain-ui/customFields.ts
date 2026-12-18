import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../platform/http/client';
import { useLegalEntityStore } from '../platform/legal-entity/legalEntityStore';

/** Custom fields (ADR-079): tenant-defined extra data on projects, properties, customers, leads and contracts. */
export type CustomFieldEntityType = 'PROJECT' | 'PROPERTY' | 'CUSTOMER' | 'LEAD' | 'CONTRACT';
export type CustomFieldType = 'TEXT' | 'LONG_TEXT' | 'NUMBER' | 'MONEY' | 'DATE' | 'BOOLEAN' | 'SELECT' | 'MULTI_SELECT' | 'USER';
export const CUSTOM_FIELD_TYPES: CustomFieldType[] = ['TEXT', 'LONG_TEXT', 'NUMBER', 'MONEY', 'DATE', 'BOOLEAN', 'SELECT', 'MULTI_SELECT', 'USER'];

export type CustomFieldOption = { code: string; label: string; displayOrder: number; isActive: boolean; usageCount: number };
export type CustomFieldValue = string | number | boolean | string[] | null;

export type CustomFieldItem = {
  fieldId: number; code: string; label: string; dataType: CustomFieldType; isRequired: boolean; decimals: number | null; minValue: number | null;
  maxValue: number | null; maxLength: number | null; validationPreset: string | null; helpText: string | null; groupName: string | null;
  displayOrder: number; isSensitive: boolean; options: CustomFieldOption[]; defaultValue: CustomFieldValue; value: CustomFieldValue; displayValue: string | null;
};
export type CustomFieldValues = { entityType: CustomFieldEntityType; entityId: number; canEdit: boolean; fields: CustomFieldItem[] };

export type CustomFieldDefinition = {
  id: number; entityType: CustomFieldEntityType; fieldCode: string; label: string; dataType: CustomFieldType; isRequired: boolean; decimals: number | null;
  minValue: number | null; maxValue: number | null; maxLength: number | null; validationPreset: string | null; defaultValue: CustomFieldValue;
  helpText: string | null; groupName: string | null; displayOrder: number; scopeProjectIds: number[]; scopePropertyTypeIds: number[];
  isSensitive: boolean; isActive: boolean; valueCount: number; options: CustomFieldOption[]; rowVersion: string;
  /** ADR-096 (BQ-172): THONG_THUONG / NHAY_CAM, why the data is processed, locked once the contract is signed. */
  dataClassification?: 'THONG_THUONG' | 'NHAY_CAM'; processingPurpose?: string | null; lockAfterSign?: boolean;
};

const useLe = () => useLegalEntityStore((s) => s.current);
const valuesKey = (entityType: string, entityId: number, le: string | null) => ['customFields', 'values', entityType, entityId, le];

export function useCustomFieldValues(entityType: CustomFieldEntityType, entityId: number) {
  const le = useLe();
  return useQuery({
    queryKey: valuesKey(entityType, entityId, le),
    queryFn: ({ signal }) => http.get<CustomFieldValues>(`/core/custom-fields/values/${entityType}/${entityId}`, undefined, signal),
  });
}

export function useSaveCustomFieldValues(entityType: CustomFieldEntityType, entityId: number) {
  const qc = useQueryClient();
  const le = useLe();
  return useMutation({
    mutationFn: (values: Record<string, CustomFieldValue>) =>
      http.put<CustomFieldValues>(`/core/custom-fields/values/${entityType}/${entityId}`, { values }),
    onSuccess: (data) => qc.setQueryData(valuesKey(entityType, entityId, le), data),
  });
}

/** Active definitions visible to the user (for list filters). */
export function useCustomFieldDefinitions(entityType: CustomFieldEntityType, includeInactive = false, enabled = true) {
  return useQuery({
    queryKey: ['customFields', 'definitions', entityType, includeInactive],
    queryFn: ({ signal }) => http.get<CustomFieldDefinition[]>('/core/custom-fields/definitions', { entityType, includeInactive: includeInactive ? 'true' : undefined }, signal),
    enabled,
  });
}

// ---------------------------------------------------------------------------------------------------- form logic (pure)

/** Value → text of an input. Multi-select keeps its array; boolean becomes 'true' / 'false' / ''. */
export type DraftValue = string | string[];

export function toDraft(f: Pick<CustomFieldItem, 'dataType' | 'value' | 'defaultValue'>, useDefault = false): DraftValue {
  const v = f.value ?? (useDefault ? f.defaultValue : null);
  if (f.dataType === 'MULTI_SELECT') return Array.isArray(v) ? v : [];
  if (v === null || v === undefined) return '';
  if (typeof v === 'boolean') return v ? 'true' : 'false';
  return String(v);
}

/** Draft → request value (null clears). Numbers stay strings when not numeric so the server reports the error. */
export function fromDraft(f: Pick<CustomFieldItem, 'dataType'>, d: DraftValue): CustomFieldValue {
  if (f.dataType === 'MULTI_SELECT') return Array.isArray(d) && d.length > 0 ? d : null;
  const s = (Array.isArray(d) ? d.join(',') : d).trim();
  if (s === '') return null;
  switch (f.dataType) {
    case 'NUMBER':
    case 'MONEY': {
      const n = Number(s.replace(/\s/g, ''));
      return Number.isFinite(n) ? n : s;
    }
    case 'BOOLEAN':
      return s === 'true';
    case 'USER': {
      const n = Number(s);
      return Number.isInteger(n) ? n : s;
    }
    default:
      return s;
  }
}

/** Client-side check before sending (the server validates again): required, number range / decimals, text length. Returns field code → message key + args. */
export function validateDraft(fields: CustomFieldItem[], drafts: Record<string, DraftValue>): Record<string, { key: string; args?: Record<string, unknown> }> {
  const errors: Record<string, { key: string; args?: Record<string, unknown> }> = {};
  for (const f of fields) {
    const v = fromDraft(f, drafts[f.code] ?? '');
    if (v === null) {
      if (f.isRequired) errors[f.code] = { key: 'customFields.err.required' };
      continue;
    }
    if (f.dataType === 'NUMBER' || f.dataType === 'MONEY') {
      if (typeof v !== 'number') { errors[f.code] = { key: 'customFields.err.number' }; continue; }
      const decimals = f.decimals ?? 0;
      if (Math.round(v * 10 ** decimals) / 10 ** decimals !== v) errors[f.code] = { key: 'customFields.err.decimals', args: { n: decimals } };
      else if (f.minValue !== null && v < f.minValue) errors[f.code] = { key: 'customFields.err.min', args: { n: f.minValue } };
      else if (f.maxValue !== null && v > f.maxValue) errors[f.code] = { key: 'customFields.err.max', args: { n: f.maxValue } };
    }
    if ((f.dataType === 'TEXT' || f.dataType === 'LONG_TEXT') && typeof v === 'string' && f.maxLength !== null && v.length > f.maxLength)
      errors[f.code] = { key: 'customFields.err.maxLength', args: { n: f.maxLength } };
  }
  return errors;
}

/** Only the fields whose value changed are sent. */
export function changedValues(fields: CustomFieldItem[], drafts: Record<string, DraftValue>): Record<string, CustomFieldValue> {
  const out: Record<string, CustomFieldValue> = {};
  for (const f of fields) {
    const next = fromDraft(f, drafts[f.code] ?? '');
    if (JSON.stringify(next) !== JSON.stringify(f.value ?? null)) out[f.code] = next;
  }
  return out;
}

/** Fields grouped by their group name (null group first), keeping the display order. */
export function groupFields<T extends { groupName: string | null }>(fields: T[]): Array<{ group: string | null; fields: T[] }> {
  const groups: Array<{ group: string | null; fields: T[] }> = [];
  for (const f of fields) {
    const g = groups.find((x) => x.group === f.groupName);
    if (g) g.fields.push(f);
    else groups.push({ group: f.groupName, fields: [f] });
  }
  return groups.sort((a, b) => (a.group === null ? -1 : b.group === null ? 1 : 0));
}

// ---------------------------------------------------------------------------------------------------- list filters

/** empty (ADR-096, BQ-172): records where the field has no value ("Chưa nhập"); it excludes a value / range on the same field. */
export type CustomFieldFilterState = { code: string; value: string; min: string; max: string; empty?: boolean };

/** Filter rows → query parameters cf.CODE / cf.CODE.min / cf.CODE.max / cf.CODE.empty (empty parts omitted). */
export function filterParams(filters: CustomFieldFilterState[]): Record<string, string> {
  const out: Record<string, string> = {};
  for (const f of filters) {
    if (!f.code) continue;
    if (f.empty) { out[`cf.${f.code}.empty`] = 'true'; continue; }
    if (f.value.trim()) out[`cf.${f.code}`] = f.value.trim();
    if (f.min.trim()) out[`cf.${f.code}.min`] = f.min.trim();
    if (f.max.trim()) out[`cf.${f.code}.max`] = f.max.trim();
  }
  return out;
}

export const isRangeType = (t: CustomFieldType) => t === 'NUMBER' || t === 'MONEY' || t === 'DATE';
/** Types a list can be filtered by (long text and users are left out of the filter bar). */
export const isFilterable = (t: CustomFieldType) => t !== 'LONG_TEXT' && t !== 'USER';
