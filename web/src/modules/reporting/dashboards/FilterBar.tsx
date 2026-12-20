import { RefreshCw } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { DatePicker, IconButton, Select } from '../../../design-system';
import { useProjectOptions } from '../api';
import type { DashFilter } from './api';
import { DATE_PRESETS, presetRange, type DatePreset } from './transform';
import { useMyLegalEntities } from './widgets';

export type FilterState = { preset: DatePreset; from: string; to: string; projectId: string; legalEntityId: string; refreshMin: number };
export const initialFilter: FilterState = { preset: 'ALL', from: '', to: '', projectId: '', legalEntityId: '', refreshMin: 0 };
export const REFRESH_OPTIONS = [0, 1, 5, 15];

export function toDashFilter(f: FilterState): DashFilter {
  const range = f.preset === 'CUSTOM' ? { from: f.from || undefined, to: f.to || undefined } : presetRange(f.preset);
  return { ...range, projectId: f.projectId ? Number(f.projectId) : undefined, legalEntityId: f.legalEntityId ? Number(f.legalEntityId) : undefined };
}

/** One row above the widgets: date range first (presets, then custom), project, legal entity (when several), auto-refresh, refresh now. */
export function FilterBar({ value, onChange, onRefresh, refreshing }: { value: FilterState; onChange: (f: FilterState) => void; onRefresh: () => void;
  refreshing?: boolean }) {
  const { t } = useTranslation();
  const projects = useProjectOptions();
  const les = useMyLegalEntities();
  const set = (p: Partial<FilterState>) => onChange({ ...value, ...p });
  return (
    <div className="mb-4 flex flex-wrap items-end gap-3 rounded-lg border border-line bg-surface p-3 shadow-card" role="search" aria-label={t('dashboards.filters')}>
      <Select label={t('dashboards.filter.DATE')} className="w-full min-[420px]:w-44" value={value.preset} onChange={(e) => set({ preset: e.target.value as DatePreset })}
        options={DATE_PRESETS.map((p) => ({ value: p, label: t(`dashboards.preset.${p}`) }))} />
      {value.preset === 'CUSTOM' && (
        <>
          <DatePicker label={t('dashboards.from')} hint="" className="w-full min-[420px]:w-44" value={value.from} onChange={(from) => set({ from })} />
          <DatePicker label={t('dashboards.to')} hint="" className="w-full min-[420px]:w-44" value={value.to} onChange={(to) => set({ to })} />
        </>
      )}
      <Select label={t('dashboards.filter.PROJECT')} className="w-full sm:w-56" value={value.projectId} onChange={(e) => set({ projectId: e.target.value })}
        placeholder={t('dashboards.allProjects')}
        options={(projects.data?.items ?? []).map((p) => ({ value: String(p.id), label: `${p.projectCode} – ${p.projectName}` }))} />
      {(les.data?.length ?? 0) > 1 && (
        <Select label={t('dashboards.filter.LEGAL_ENTITY')} className="w-full sm:w-56" value={value.legalEntityId} onChange={(e) => set({ legalEntityId: e.target.value })}
          placeholder={t('dashboards.allLegalEntities')}
          options={(les.data ?? []).map((l) => ({ value: String(l.id), label: l.shortName ?? l.legalName }))} />
      )}
      <Select label={t('dashboards.autoRefresh')} className="w-full min-[420px]:w-40" value={String(value.refreshMin)} onChange={(e) => set({ refreshMin: Number(e.target.value) })}
        options={REFRESH_OPTIONS.map((m) => ({ value: String(m), label: m === 0 ? t('dashboards.refreshOff') : t('dashboards.refreshEvery', { n: m }) }))} />
      <IconButton label={t('dashboards.refreshNow')} onClick={onRefresh} className="mb-0.5"
        icon={<RefreshCw className={refreshing ? 'motion-safe:animate-spin' : undefined} aria-hidden />} />
    </div>
  );
}
