import { ChevronDown, RefreshCw, SlidersHorizontal } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { DatePicker, IconButton, Select } from '../../../design-system';
import { formatDate } from '../../../platform/format';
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
  const [open, setOpen] = useState(false);
  const refreshBtn = (
    <IconButton label={t('dashboards.refreshNow')} onClick={onRefresh} className="mb-0.5 shrink-0"
      icon={<RefreshCw className={refreshing ? 'motion-safe:animate-spin' : undefined} aria-hidden />} />
  );
  // phone summary: what is filtered, in words, so the collapsed bar still says what the numbers cover
  const project = (projects.data?.items ?? []).find((p) => String(p.id) === value.projectId);
  const le = (les.data ?? []).find((l) => String(l.id) === value.legalEntityId);
  const summary = [
    value.preset === 'CUSTOM' ? `${value.from ? formatDate(value.from) : '…'} – ${value.to ? formatDate(value.to) : '…'}` : t(`dashboards.preset.${value.preset}`),
    project ? project.projectCode : t('dashboards.allProjects'),
    le ? le.shortName ?? le.legalName : null,
    value.refreshMin > 0 ? t('dashboards.refreshEvery', { n: value.refreshMin }) : null,
  ].filter(Boolean).join(' · ');
  return (
    <>
    {/* phones: one row — a "Bộ lọc" chip carrying the active-filter summary, plus refresh now (ui-polish 2026-12) */}
    <div className="mb-3 flex items-center gap-2 sm:hidden">
      <button type="button" aria-expanded={open} aria-controls="lb-dash-filters" onClick={() => setOpen((o) => !o)}
        className="flex h-11 min-w-0 flex-1 items-center gap-2 rounded-md border border-line-strong bg-surface px-3 text-left text-sm text-ink transition-colors duration-fast hover:bg-surface-2 focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-focus">
        <SlidersHorizontal className="h-4 w-4 shrink-0 text-ink-subtle" aria-hidden />
        <span className="shrink-0 font-medium">{t('dashboards.filterChip')}</span>
        <span className="min-w-0 truncate text-ink-muted">· {summary}</span>
        <ChevronDown className={`ml-auto h-4 w-4 shrink-0 text-ink-subtle transition-transform duration-fast ${open ? 'rotate-180' : ''}`} aria-hidden />
      </button>
      {refreshBtn}
    </div>
    <div id="lb-dash-filters" className={`mb-4 grid-cols-2 items-end gap-2 rounded-lg border border-line bg-surface p-3 shadow-card sm:flex sm:flex-wrap sm:gap-3 ${open ? 'grid' : 'hidden'}`}
      role="search" aria-label={t('dashboards.filters')}>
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
      {/* on phones refresh-now lives on the chip row instead */}
      <span className="hidden sm:contents">{refreshBtn}</span>
    </div>
    </>
  );
}
