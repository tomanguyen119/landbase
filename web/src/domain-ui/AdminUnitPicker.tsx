import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { controlCls } from '../design-system';
import { filterUnits, useCommunes, useProvinces, type AdminUnit } from '../platform/admin-units/adminUnits';

const selectCls = controlCls.replace('block w-full ', '');

export type AdminUnitValue = { provinceCode: string; communeCode: string; province?: AdminUnit; commune?: AdminUnit };

/**
 * Province → commune picker from the administrative unit list in force (ADR-093, two tiers since 01/7/2025). The commune list follows the chosen
 * province and can be searched without accents. A stored code that is no longer in the list stays visible as "mã cũ / không hợp lệ" until
 * the user picks a valid one (the server refuses to save it again).
 */
export function AdminUnitPicker({ value, onChange, required, communeRequired, provinceLabel, communeLabel }: {
  value: { provinceCode: string; communeCode: string }; onChange: (v: AdminUnitValue) => void; required?: boolean; communeRequired?: boolean;
  provinceLabel?: string; communeLabel?: string;
}) {
  const { t } = useTranslation();
  const provinces = useProvinces();
  const communes = useCommunes(value.provinceCode);
  const [q, setQ] = useState('');
  const options = filterUnits(communes.data, q);
  const provinceKnown = !value.provinceCode || !provinces.data || provinces.data.some((p) => p.code === value.provinceCode);
  const communeKnown = !value.communeCode || !communes.data || communes.data.some((c) => c.code === value.communeCode);
  const empty = provinces.data?.length === 0;
  return (
    <div className="grid gap-3 sm:col-span-2 sm:grid-cols-2">
      <label className="flex flex-col gap-1 text-sm font-medium">
        {provinceLabel ?? t('adminUnit.province')}
        <select className={selectCls} value={value.provinceCode} required={required} disabled={provinces.isPending || empty}
          aria-invalid={!provinceKnown}
          onChange={(e) => onChange({ provinceCode: e.target.value, communeCode: '', province: provinces.data?.find((p) => p.code === e.target.value) })}>
          <option value="">{provinces.isPending ? t('adminUnit.loading') : t('adminUnit.chooseProvince')}</option>
          {!provinceKnown && <option value={value.provinceCode}>{t('adminUnit.legacyOption', { code: value.provinceCode })}</option>}
          {provinces.data?.map((p) => <option key={p.code} value={p.code}>{p.fullName}</option>)}
        </select>
        {!provinceKnown && <span className="text-caption text-danger-fg">{t('adminUnit.legacyHint')}</span>}
        {provinces.isError && <span className="text-caption text-danger-fg">{t('adminUnit.loadFailed')}</span>}
        {empty && <span className="text-caption text-danger-fg">{t('adminUnit.noData')}</span>}
      </label>
      <div className="flex flex-col gap-1 text-sm font-medium">
        <label htmlFor="admin-unit-commune">{communeLabel ?? t('adminUnit.commune')}</label>
        <input className={selectCls} type="search" value={q} placeholder={t('adminUnit.searchCommune')} aria-label={t('adminUnit.searchCommune')}
          disabled={!value.provinceCode || communes.isPending} onChange={(e) => setQ(e.target.value)} />
        <select id="admin-unit-commune" className={selectCls} value={value.communeCode} required={communeRequired}
          disabled={!value.provinceCode || communes.isPending} aria-invalid={!communeKnown}
          onChange={(e) => onChange({ provinceCode: value.provinceCode, communeCode: e.target.value,
            province: provinces.data?.find((p) => p.code === value.provinceCode), commune: communes.data?.find((c) => c.code === e.target.value) })}>
          <option value="">{!value.provinceCode ? t('adminUnit.chooseProvinceFirst') : t('adminUnit.chooseCommune', { count: options.length })}</option>
          {!communeKnown && <option value={value.communeCode}>{t('adminUnit.legacyOption', { code: value.communeCode })}</option>}
          {value.communeCode && communeKnown && !options.some((c) => c.code === value.communeCode) && (
            <option value={value.communeCode}>{communes.data?.find((c) => c.code === value.communeCode)?.fullName ?? value.communeCode}</option>
          )}
          {options.map((c) => <option key={c.code} value={c.code}>{c.fullName} ({c.code})</option>)}
        </select>
        {!communeKnown && <span className="text-caption text-danger-fg">{t('adminUnit.legacyHint')}</span>}
      </div>
    </div>
  );
}

/** "Thành phố Hồ Chí Minh" or the bare code flagged as old / invalid (read-only display). */
export function AdminUnitLabel({ code, name, status }: { code: string | null | undefined; name: string | null | undefined; status?: string | null }) {
  const { t } = useTranslation();
  if (!code) return <>—</>;
  if (status === 'INVALID' && !name) return <span className="text-danger-fg">{t('adminUnit.legacyOption', { code })}</span>;
  return <>{name ?? code}</>;
}
