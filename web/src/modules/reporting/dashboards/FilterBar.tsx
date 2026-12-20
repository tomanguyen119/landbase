import { ChevronDown, RefreshCw, SlidersHorizontal } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useProjectOptions } from '../api';
import type { DashFilter } from './api';
import { DATE_PRESETS, presetRange, type DatePreset } from './transform';
import { useMyLegalEntities } from './widgets';
import { DateInput } from '../../../design-system/DateInput';

const input = 'h-9 w-full rounded-lg border border-line-strong bg-surface px-3 text-sm text-ink sm:w-auto';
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
    <button type="button" onClick={onRefresh} className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg border border-line-strong bg-surface text-ink-muted transition-colors duration-150 hover:bg-surface-2 hover:text-ink" aria-label={t('dashboards.refreshNow')}
      title={t('dashboards.refreshNow')}>
      <RefreshCw className={`h-4 w-4 ${refreshing ? 'animate-spin' : ''}`} aria-hidden />
    </button>
  );
  // phone summary: what is filtered, in words, so the collapsed bar still says what the numbers cover
  const project = (projects.data?.items ?? []).find((p) => String(p.id) === value.projectId);
  const le = (les.data ?? []).find((l) => String(l.id) === value.legalEntityId);
  const summary = [
    value.preset === 'CUSTOM' ? `${value.from || '…'} – ${value.to || '…'}` : t(`dashboards.preset.${value.preset}`),
    project ? project.projectCode : t('dashboards.allProjects'),
    le ? le.shortName ?? le.legalName : null,
    value.refreshMin > 0 ? t('dashboards.refreshEvery', { n: value.refreshMin }) : null,
  ].filter(Boolean).join(' · ');
  return (
    <>
    {/* phones: one row — a "Bộ lọc" chip carrying the active-filter summary, plus refresh now */}
    <div className="mb-3 flex items-center gap-2 sm:hidden">
      <button type="button" aria-expanded={open} aria-controls="lb-dash-filters" onClick={() => setOpen((o) => !o)}
        className="flex h-9 min-w-0 flex-1 items-center gap-2 rounded-lg border border-line-strong bg-surface px-3 text-left text-sm text-ink transition-colors duration-150 hover:bg-surface-2">
        <SlidersHorizontal className="h-4 w-4 shrink-0 text-ink-subtle" aria-hidden />
        <span className="shrink-0 font-medium">{t('dashboards.filterChip')}</span>
        <span className="min-w-0 truncate text-ink-muted">· {summary}</span>
        <ChevronDown className={`ml-auto h-4 w-4 shrink-0 text-ink-subtle transition-transform duration-150 ${open ? 'rotate-180' : ''}`} aria-hidden />
      </button>
      {refreshBtn}
    </div>
    <div id="lb-dash-filters" className={`mb-4 grid-cols-2 items-end gap-2 sm:flex sm:flex-wrap sm:gap-3 ${open ? 'grid' : 'hidden'}`} role="search" aria-label={t('dashboards.filters')}>
      <label className="flex min-w-0 flex-col gap-1 text-xs font-medium text-ink-subtle">{t('dashboards.filter.DATE')}
        <select className={input} value={value.preset} onChange={(e) => set({ preset: e.target.value as DatePreset })}>
          {DATE_PRESETS.map((p) => <option key={p} value={p}>{t(`dashboards.preset.${p}`)}</option>)}
        </select>
      </label>
      {value.preset === 'CUSTOM' && (
        <>
          <label className="flex min-w-0 flex-col gap-1 text-xs font-medium text-ink-subtle">{t('dashboards.from')}
            <DateInput className={input} value={value.from} onChange={(e) => set({ from: e.target.value })} /></label>
          <label className="flex min-w-0 flex-col gap-1 text-xs font-medium text-ink-subtle">{t('dashboards.to')}
            <DateInput className={input} value={value.to} onChange={(e) => set({ to: e.target.value })} /></label>
        </>
      )}
      <label className="flex min-w-0 flex-col gap-1 text-xs font-medium text-ink-subtle">{t('dashboards.filter.PROJECT')}
        <select className={`${input} max-w-56`} value={value.projectId} onChange={(e) => set({ projectId: e.target.value })}>
          <option value="">{t('dashboards.allProjects')}</option>
          {(projects.data?.items ?? []).map((p) => <option key={p.id} value={p.id}>{p.projectCode} – {p.projectName}</option>)}
        </select>
      </label>
      {(les.data?.length ?? 0) > 1 && (
        <label className="flex min-w-0 flex-col gap-1 text-xs font-medium text-ink-subtle">{t('dashboards.filter.LEGAL_ENTITY')}
          <select className={`${input} max-w-56`} value={value.legalEntityId} onChange={(e) => set({ legalEntityId: e.target.value })}>
            <option value="">{t('dashboards.allLegalEntities')}</option>
            {(les.data ?? []).map((l) => <option key={l.id} value={l.id}>{l.shortName ?? l.legalName}</option>)}
          </select>
        </label>
      )}
      {/* auto-refresh and "refresh now" share one cell; on phones refresh-now lives on the chip row instead */}
      <div className="flex min-w-0 items-end gap-2">
        <label className="flex min-w-0 flex-1 flex-col gap-1 text-xs font-medium text-ink-subtle">{t('dashboards.autoRefresh')}
          <select className={input} value={value.refreshMin} onChange={(e) => set({ refreshMin: Number(e.target.value) })}>
            {REFRESH_OPTIONS.map((m) => <option key={m} value={m}>{m === 0 ? t('dashboards.refreshOff') : t('dashboards.refreshEvery', { n: m })}</option>)}
          </select>
        </label>
        <span className="hidden sm:contents">{refreshBtn}</span>
      </div>
    </div>
    </>
  );
}
