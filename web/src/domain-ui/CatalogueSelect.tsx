import { useTranslation } from 'react-i18next';
import { controlCls } from '../design-system';
import { activeItems, useCatalogue } from '../platform/catalogue/catalogue';

const selectCls = controlCls.replace('block w-full ', '');

/**
 * Dropdown fed by a tenant catalogue (ADR-082). Shows active items; the current value stays selectable even when it has since been deactivated,
 * so editing an old record does not silently change it. parentCode: children of that parent only; null: top-level items only.
 */
export function CatalogueSelect({ typeCode, label, value, onChange, parentCode, allowEmpty, required, className }: {
  typeCode: string; label: string; value: string; onChange: (code: string) => void; parentCode?: string | null; allowEmpty?: string; required?: boolean;
  className?: string;
}) {
  const { t } = useTranslation();
  const q = useCatalogue(typeCode);
  const options = activeItems(q.data, parentCode);
  const current = value && !options.some((o) => o.code === value) ? q.data?.find((i) => i.code === value) : undefined;
  return (
    <label className={className ?? 'flex flex-col gap-1 text-sm font-medium'}>
      {label}
      <select className={selectCls} value={value} required={required} disabled={q.isPending} onChange={(e) => onChange(e.target.value)}>
        {allowEmpty !== undefined && <option value="">{allowEmpty}</option>}
        {q.isPending && <option value={value}>{t('catalogues.loading')}</option>}
        {current && <option value={current.code}>{current.label} ({t('catalogues.inactive')})</option>}
        {value && !current && !q.isPending && !q.data?.some((i) => i.code === value) && <option value={value}>{value}</option>}
        {options.map((o) => <option key={o.code} value={o.code}>{o.label}</option>)}
      </select>
      {q.isError && <span className="text-caption text-danger-fg">{t('catalogues.loadFailed')}</span>}
    </label>
  );
}
