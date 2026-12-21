import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import type { TFunction } from 'i18next';
import { Button, Card, Dialog, EmptyState, ErrorState, Field, Loading, PageHeader } from '../../../design-system';
import { formatDateTime, codeLabel } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { useUsers } from '../api';
import { showValue, useAuditEntry, useAuditLog, type AuditLogFilter } from '../adminGapsApi';
import { inputCls, th } from './shared';
import { DateField } from '../../../design-system/DateInput';

const PAGE_SIZE = 50;

/** ADR-103: read-only activity log (core.audit.view). Personal data arrives masked from the server; nothing here edits or deletes. */
/** "crm.Customer" → "Khách hàng"; an unknown entity keeps its class name without the module prefix ("Customer"). Codes stay in the tooltip. */
function entityLabel(t: TFunction, name: string | null | undefined): string {
  if (!name) return '—';
  return t(`auditLabels.entity.${name.replace(/\./g, '_')}`, { defaultValue: name.replace(/^[a-z]+\./, '') });
}

export function AuditLogPage() {
  const { t } = useTranslation();
  const canUsers = useCan('core.user.view');
  const users = useUsers();
  const [draft, setDraft] = useState({ from: '', to: '', userId: '', entityName: '', entityId: '', action: '' });
  const [filter, setFilter] = useState<AuditLogFilter>({ page: 1, pageSize: PAGE_SIZE });
  const [open, setOpen] = useState<number | null>(null);
  const q = useAuditLog(filter);
  // filters by name, not by typing "crm.Customer" / "UPDATE": the labelled entities and actions, alphabetical
  const labels = t('auditLabels', { returnObjects: true }) as unknown as { action?: Record<string, string>; entity?: Record<string, string> };
  const byLabel = (a: [string, string], b: [string, string]) => a[1].localeCompare(b[1], 'vi');
  const entityOptions = Object.entries(labels?.entity ?? {}).map(([k, v]) => [k.replace('_', '.'), v] as [string, string]).sort(byLabel);
  const actionOptions = Object.entries(labels?.action ?? {}).sort(byLabel);
  const pages = q.data ? Math.max(1, Math.ceil(q.data.total / q.data.pageSize)) : 1;
  const apply = () => setFilter({
    page: 1, pageSize: PAGE_SIZE, from: draft.from || undefined, to: draft.to || undefined, userId: draft.userId ? Number(draft.userId) : undefined,
    entityName: draft.entityName.trim() || undefined, entityId: draft.entityId ? Number(draft.entityId) : undefined, action: draft.action.trim() || undefined,
  });
  return (
    <>
      <PageHeader title={t('adminGaps.auditTitle')} />
      <p className="mb-3 text-sm text-ink-muted">{t('adminGaps.auditHint')}</p>
      <Card>
        <form className="mb-3 grid grid-cols-2 gap-2 md:grid-cols-7" onSubmit={(e) => { e.preventDefault(); apply(); }}>
          <DateField label={t('adminGaps.from')} value={draft.from} onChange={(e) => setDraft({ ...draft, from: e.target.value })} />
          <DateField label={t('adminGaps.to')} value={draft.to} onChange={(e) => setDraft({ ...draft, to: e.target.value })} />
          {canUsers && users.data ? (
            <label className="grid min-w-0 gap-1 text-sm font-medium">{t('adminGaps.user')}
              <select className={`${inputCls} h-9 w-full min-w-0`} value={draft.userId} onChange={(e) => setDraft({ ...draft, userId: e.target.value })}>
                <option value="">{t('adminGaps.all')}</option>
                {users.data.map((u) => <option key={u.id} value={u.id}>{u.fullName} ({u.userName})</option>)}
              </select>
            </label>
          ) : (
            <Field label={t('adminGaps.userId')} inputMode="numeric" value={draft.userId} onChange={(e) => setDraft({ ...draft, userId: e.target.value.replace(/\D/g, '') })} />
          )}
          <label className="grid min-w-0 gap-1 text-sm font-medium">{t('adminGaps.entityName')}
            <select className={`${inputCls} h-9 w-full min-w-0`} value={draft.entityName} onChange={(e) => setDraft({ ...draft, entityName: e.target.value })}>
              <option value="">{t('adminGaps.all')}</option>
              {entityOptions.map(([code, label]) => <option key={code} value={code}>{label}</option>)}
            </select>
          </label>
          <Field label={t('adminGaps.entityId')} inputMode="numeric" value={draft.entityId} onChange={(e) => setDraft({ ...draft, entityId: e.target.value.replace(/\D/g, '') })} />
          <label className="grid min-w-0 gap-1 text-sm font-medium">{t('adminGaps.action')}
            <select className={`${inputCls} h-9 w-full min-w-0`} value={draft.action} onChange={(e) => setDraft({ ...draft, action: e.target.value })}>
              <option value="">{t('adminGaps.all')}</option>
              {actionOptions.map(([code, label]) => <option key={code} value={code}>{label}</option>)}
            </select>
          </label>
          <div className="flex items-end"><Button variant="primary" type="submit">{t('adminGaps.filter')}</Button></div>
        </form>
        {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : q.data.items.length === 0 ? (
          <EmptyState>{t('adminGaps.auditEmpty')}</EmptyState>
        ) : (
          <>
            <table className="w-full text-sm">
              <thead><tr className={th}><th>{t('adminGaps.time')}</th><th>{t('adminGaps.user')}</th><th>{t('adminGaps.action')}</th>
                <th>{t('adminGaps.entityName')}</th><th>{t('adminGaps.entityId')}</th><th /></tr></thead>
              <tbody>{q.data.items.map((r) => (
                <tr key={r.id} className="border-t border-line">
                  <td className="whitespace-nowrap">{formatDateTime(r.createdAt)}</td>
                  <td>{r.userFullName ?? (r.userId != null ? `#${r.userId}` : t('adminGaps.system'))}</td>
                  <td title={r.action}>{codeLabel(t, 'auditLabels.action', r.action)}</td>
                  <td title={r.entityName}>{entityLabel(t, r.entityName)}</td><td className="tabular-nums">{r.entityId ?? '–'}</td>
                  <td className="text-right">{(r.hasBefore || r.hasAfter) && <Button variant="ghost" onClick={() => setOpen(r.id)}>{t('adminGaps.details')}</Button>}</td>
                </tr>))}</tbody>
            </table>
            <div className="mt-3 flex items-center justify-between text-sm">
              <span className="text-ink-muted">{t('adminGaps.total', { count: q.data.total })}</span>
              <span className="flex items-center gap-2">
                <Button disabled={filter.page <= 1} onClick={() => setFilter({ ...filter, page: filter.page - 1 })}>{t('adminGaps.prev')}</Button>
                {filter.page} / {pages}
                <Button disabled={filter.page >= pages} onClick={() => setFilter({ ...filter, page: filter.page + 1 })}>{t('adminGaps.next')}</Button>
              </span>
            </div>
          </>
        )}
      </Card>
      {open != null && <AuditEntryDialog id={open} onClose={() => setOpen(null)} />}
    </>
  );
}

function AuditEntryDialog({ id, onClose }: { id: number; onClose: () => void }) {
  const { t } = useTranslation();
  const q = useAuditEntry(id);
  return (
    <Dialog open size="wide" title={t('adminGaps.entryTitle', { id })} onClose={onClose}>
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} /> : (
        <div className="grid gap-3 text-sm">
          <p>
            <span className="font-medium" title={q.data.entry.action}>{codeLabel(t, 'auditLabels.action', q.data.entry.action)}</span> · <span title={q.data.entry.entityName}>{entityLabel(t, q.data.entry.entityName)}</span>
            {q.data.entry.entityId != null && ` #${q.data.entry.entityId}`} · {formatDateTime(q.data.entry.createdAt)} ·{' '}
            {q.data.entry.userFullName ?? t('adminGaps.system')}
          </p>
          {q.data.changes.length === 0 ? <EmptyState>{t('adminGaps.noChanges')}</EmptyState> : (
            <table className="w-full">
              <thead><tr className={th}><th>{t('adminGaps.field')}</th><th>{t('adminGaps.before')}</th><th>{t('adminGaps.after')}</th></tr></thead>
              <tbody>{q.data.changes.map((c) => (
                <tr key={c.field} className="border-t border-line align-top">
                  <td className="font-mono">{c.field}</td>
                  <td className="break-all text-danger">{showValue(c.before)}</td>
                  <td className="break-all text-success">{showValue(c.after)}</td>
                </tr>))}</tbody>
            </table>
          )}
          <p className="text-xs text-ink-muted">{t('adminGaps.maskHint')}</p>
        </div>
      )}
    </Dialog>
  );
}
