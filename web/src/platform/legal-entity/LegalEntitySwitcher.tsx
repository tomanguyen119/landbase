import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { useAuthStore } from '../auth/authStore';
import { loadMe } from '../auth/session';
import { http } from '../http/client';
import { useLegalEntityStore } from './legalEntityStore';

type MyLegalEntity = { id: number; legalEntityCode: string; legalName: string; shortName: string | null; isDefault: boolean };
export const GROUP_VIEW = 'core.legalentity.group_view';

/** 08 §4.3: memberships only; "ALL" only with group-view permission. Switching invalidates every cached query. */
export function LegalEntitySwitcher() {
  const { t } = useTranslation();
  const qc = useQueryClient();
  const current = useLegalEntityStore((s) => s.current);
  const setCurrent = useLegalEntityStore((s) => s.setCurrent);
  const canAll = useAuthStore((s) => s.me?.permissions.includes(GROUP_VIEW) ?? false);
  const { data } = useQuery({ queryKey: ['core', 'me', 'legal-entities'], queryFn: () => http.get<MyLegalEntity[]>('/core/me/legal-entities'), staleTime: 3600_000 });
  if (!data || (data.length <= 1 && !canAll)) {
    const only = data?.[0];
    return only ? <span className="hidden truncate text-sm text-white/90 sm:inline">{only.shortName ?? only.legalName}</span> : null;
  }

  const change = async (v: string) => {
    setCurrent(v === '' ? null : v);
    await loadMe().catch(() => undefined);
    await qc.invalidateQueries();
  };

  return (
    <label className="flex min-w-0 shrink items-center gap-2 text-sm">
      <span className="sr-only">{t('shell.legalEntity')}</span>
      <select
        value={current ?? ''}
        onChange={(e) => void change(e.target.value)}
        className="h-9 w-full min-w-0 max-w-[16rem] rounded-lg border border-white/15 bg-navy pl-3 text-sm font-medium text-white transition-colors hover:border-white/30"
      >
        <option value="">{t('shell.defaultEntity')}</option>
        {canAll && <option value="ALL">{t('shell.allEntities')}</option>}
        {data.map((le) => (
          <option key={le.id} value={String(le.id)}>
            {le.shortName ?? le.legalName}
          </option>
        ))}
      </select>
    </label>
  );
}
