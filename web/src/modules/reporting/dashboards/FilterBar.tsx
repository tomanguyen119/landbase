import { RefreshCw } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { useProjectOptions } from '../api';
import type { DashFilter } from './api';
import { DATE_PRESETS, presetRange, type DatePreset } from './transform';
import { useMyLegalEntities } from './widgets';

const input = 'rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm';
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
    <div className="mb-3 flex flex-wrap items-end gap-2" role="search" aria-label={t('dashboards.filters')}>
      <label className="flex flex-col gap-0.5 text-xs text-ink-muted">{t('dashboards.filter.DATE')}
        <select className={input} value={value.preset} onChange={(e) => set({ preset: e.target.value as DatePreset })}>
          {DATE_PRESETS.map((p) => <option key={p} value={p}>{t(`dashboards.preset.${p}`)}</option>)}
        </select>
      </label>
      {value.preset === 'CUSTOM' && (
        <>
          <label className="flex flex-col gap-0.5 text-xs text-ink-muted">{t('dashboards.from')}
            <input type="date" className={input} value={value.from} onChange={(e) => set({ from: e.target.value })} /></label>
          <label className="flex flex-col gap-0.5 text-xs text-ink-muted">{t('dashboards.to')}
            <input type="date" className={input} value={value.to} onChange={(e) => set({ to: e.target.value })} /></label>
        </>
      )}
      <label className="flex flex-col gap-0.5 text-xs text-ink-muted">{t('dashboards.filter.PROJECT')}
        <select className={`${input} max-w-56`} value={value.projectId} onChange={(e) => set({ projectId: e.target.value })}>
          <option value="">{t('dashboards.allProjects')}</option>
          {(projects.data?.items ?? []).map((p) => <option key={p.id} value={p.id}>{p.projectCode} – {p.projectName}</option>)}
        </select>
      </label>
      {(les.data?.length ?? 0) > 1 && (
        <label className="flex flex-col gap-0.5 text-xs text-ink-muted">{t('dashboards.filter.LEGAL_ENTITY')}
          <select className={`${input} max-w-56`} value={value.legalEntityId} onChange={(e) => set({ legalEntityId: e.target.value })}>
            <option value="">{t('dashboards.allLegalEntities')}</option>
            {(les.data ?? []).map((l) => <option key={l.id} value={l.id}>{l.shortName ?? l.legalName}</option>)}
          </select>
        </label>
      )}
      <label className="flex flex-col gap-0.5 text-xs text-ink-muted">{t('dashboards.autoRefresh')}
        <select className={input} value={value.refreshMin} onChange={(e) => set({ refreshMin: Number(e.target.value) })}>
          {REFRESH_OPTIONS.map((m) => <option key={m} value={m}>{m === 0 ? t('dashboards.refreshOff') : t('dashboards.refreshEvery', { n: m })}</option>)}
        </select>
      </label>
      <button type="button" onClick={onRefresh} className="mb-0.5 rounded p-2 text-ink-muted hover:bg-surface-2" aria-label={t('dashboards.refreshNow')}
        title={t('dashboards.refreshNow')}>
        <RefreshCw className={`h-4 w-4 ${refreshing ? 'animate-spin' : ''}`} aria-hidden />
      </button>
    </div>
  );
}
