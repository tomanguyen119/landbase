import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { cx, focusRing } from '../design-system';
import { http } from '../platform/http/client';

export type DirectoryUser = { id: number; userName: string; fullName: string };

/** Active internal users of the tenant whose name or login contains the text (at least two letters) – the shared user directory. */
export function useUserDirectory(q: string) {
  const text = q.trim();
  return useQuery({
    queryKey: ['core', 'user-directory', text], enabled: text.length >= 2, staleTime: 30_000,
    queryFn: ({ signal }) => http.get<DirectoryUser[]>('/core/user-directory', { q: text }, signal),
  });
}

/** Names of saved internal user ids (e.g. a saved automation recipient), from the same directory by id; name only. */
export function useUserNames(ids: readonly (number | null | undefined)[]) {
  const list = [...new Set(ids.filter((x): x is number => typeof x === 'number' && x > 0))].sort((a, b) => a - b);
  return useQuery({
    queryKey: ['core', 'user-directory', 'ids', list.join(',')], enabled: list.length > 0, staleTime: 60_000,
    queryFn: ({ signal }) => http.get<DirectoryUser[]>('/core/user-directory', { ids: list.join(',') }, signal),
    select: (users) => Object.fromEntries(users.map((u) => [u.id, u.fullName])) as Record<number, string>,
  });
}

/**
 * Picks an internal user by name instead of typing an id (ADR-084): shows the current choice, a search box and the matching users.
 * The value stays the user id; `currentName` is the server's display text of the saved value.
 */
export function UserPicker({ id, value, currentName, onChange, className, label }: {
  id?: string; value: number | null; currentName?: string | null; onChange: (id: number | null) => void; className: string; label: string;
}) {
  const { t } = useTranslation();
  const [q, setQ] = useState('');
  const [picked, setPicked] = useState<DirectoryUser | null>(null);
  const people = useUserDirectory(q);
  const name = value === null ? null : picked?.id === value ? picked.fullName : currentName ?? `#${value}`;
  return (
    <div className="flex flex-col gap-1">
      <div className="flex items-center gap-2 text-sm">
        <span data-testid="user-picker-current">{name ?? '—'}</span>
        {value !== null && (
          <button type="button" className={cx('rounded text-caption font-medium text-primary hover:underline', focusRing)} onClick={() => { setPicked(null); onChange(null); }}>{t('customFields.clearUser')}</button>
        )}
      </div>
      <input id={id} className={className} placeholder={t('customFields.searchUser')} aria-label={`${label} – ${t('customFields.searchUser')}`}
        value={q} onChange={(e) => setQ(e.target.value)} />
      {people.data && people.data.length > 0 && (
        <select className={className} aria-label={`${label} – ${t('customFields.chooseUser')}`} value="" onChange={(e) => {
          const p = people.data.find((x) => x.id === Number(e.target.value));
          if (p) { setPicked(p); onChange(p.id); setQ(''); }
        }}>
          <option value="">{t('customFields.chooseUser')}</option>
          {people.data.map((p) => <option key={p.id} value={p.id}>{p.fullName} ({p.userName})</option>)}
        </select>
      )}
      {people.data && people.data.length === 0 && <span className="text-caption text-ink-muted">{t('customFields.noUser')}</span>}
    </div>
  );
}

/** People shown by name: `label(id)` gives the user's full name once the directory answers, `#id` until then (or for an unknown id), '–' for none. */
export function useUserLabel(ids: readonly (number | null | undefined)[]) {
  const names = useUserNames(ids);
  return (id: number | null | undefined) => (id ? names.data?.[id] ?? `#${id}` : '–');
}
