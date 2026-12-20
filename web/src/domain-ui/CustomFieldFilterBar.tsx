import { Plus, X } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Button } from '../design-system';
import { isFilterable, isRangeType, useCustomFieldDefinitions, type CustomFieldEntityType, type CustomFieldFilterState } from './customFields';
import { TypedInput } from '../design-system/DateInput';

const select = 'rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm';

/**
 * Filter rows on custom fields for a list page (ADR-079). The parent keeps the rows and sends {@link filterParams} with the list query; the
 * server intersects the matches with the list's own scope. Hidden when the tenant has no filterable field for the entity type.
 */
export function CustomFieldFilterBar({ entityType, filters, onChange }: {
  entityType: CustomFieldEntityType; filters: CustomFieldFilterState[]; onChange: (f: CustomFieldFilterState[]) => void;
}) {
  const { t } = useTranslation();
  const defs = useCustomFieldDefinitions(entityType);
  const fields = (defs.data ?? []).filter((d) => d.isActive && isFilterable(d.dataType));
  if (fields.length === 0) return null;
  const update = (i: number, patch: Partial<CustomFieldFilterState>) => onChange(filters.map((f, j) => (j === i ? { ...f, ...patch } : f)));

  return (
    <div className="mb-3 flex flex-col gap-2" aria-label={t('customFields.filters')}>
      {filters.map((f, i) => {
        const def = fields.find((d) => d.fieldCode === f.code);
        return (
          <div key={i} className="flex flex-wrap items-center gap-2">
            <select className={select} aria-label={t('customFields.filterField')} value={f.code}
              onChange={(e) => update(i, { code: e.target.value, value: '', min: '', max: '' })}>
              <option value="">{t('customFields.filterField')}</option>
              {fields.map((d) => <option key={d.id} value={d.fieldCode}>{d.label}</option>)}
            </select>
            {def && !f.empty && (def.dataType === 'SELECT' || def.dataType === 'MULTI_SELECT') && (
              <select className={select} aria-label={def.label} value={f.value} onChange={(e) => update(i, { value: e.target.value })}>
                <option value="">—</option>
                {def.options.map((o) => <option key={o.code} value={o.code}>{o.label}</option>)}
              </select>
            )}
            {def && !f.empty && def.dataType === 'BOOLEAN' && (
              <select className={select} aria-label={def.label} value={f.value} onChange={(e) => update(i, { value: e.target.value })}>
                <option value="">—</option>
                <option value="true">{t('customFields.yes')}</option>
                <option value="false">{t('customFields.no')}</option>
              </select>
            )}
            {def && !f.empty && def.dataType === 'TEXT' && (
              <input className={select} aria-label={def.label} placeholder={t('customFields.contains')} value={f.value}
                onChange={(e) => update(i, { value: e.target.value })} />
            )}
            {def && !f.empty && isRangeType(def.dataType) && (
              <>
                <TypedInput className={`${select} w-32`} type={def.dataType === 'DATE' ? 'date' : 'text'} inputMode="decimal" aria-label={t('customFields.from')}
                  placeholder={t('customFields.from')} value={f.min} onChange={(e) => update(i, { min: e.target.value })} />
                <TypedInput className={`${select} w-32`} type={def.dataType === 'DATE' ? 'date' : 'text'} inputMode="decimal" aria-label={t('customFields.to')}
                  placeholder={t('customFields.to')} value={f.max} onChange={(e) => update(i, { max: e.target.value })} />
              </>
            )}
            {def && (
              <label className="flex items-center gap-1 text-sm">
                <input type="checkbox" checked={!!f.empty} onChange={(e) => update(i, { empty: e.target.checked, value: '', min: '', max: '' })} />
                {t('customFields.emptyFilter')}</label>
            )}
            <Button variant="ghost" aria-label={t('customFields.removeFilter')} onClick={() => onChange(filters.filter((_, j) => j !== i))}>
              <X className="h-4 w-4" aria-hidden />
            </Button>
          </div>
        );
      })}
      <div>
        <Button variant="ghost" onClick={() => onChange([...filters, { code: '', value: '', min: '', max: '' }])}>
          <Plus className="h-4 w-4" aria-hidden />
          {t('customFields.addFilter')}
        </Button>
      </div>
    </div>
  );
}
