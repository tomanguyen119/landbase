import { Filter, ScrollText } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import type { TFunction } from 'i18next';
import { Button, Card, DataTable, DatePicker, Drawer, EmptyState, ErrorState, Input, Loading, PageHeader, Pagination, Select, type DataColumn } from '../../../design-system';
import { codeLabel, formatDateTime } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { useUsers } from '../api';
import { showValue, useAuditEntry, useAuditLog, type AuditLogFilter, type AuditLogItem } from '../adminGapsApi';
import { AdminEyebrow } from '../components/Settings';

const PAGE_SIZE = 50;

/** "crm.Customer" → "Khách hàng"; an unknown entity keeps its class name without the module prefix ("Customer"). Codes stay in the tooltip. */
function entityLabel(t: TFunction, name: string | null | undefined): string {
  if (!name) return '—';
  return t(`auditLabels.entity.${name.replace(/\./g, '_')}`, { defaultValue: name.replace(/^[a-z]+\./, '') });
}

/** ADR-103: read-only activity log (core.audit.view). Personal data arrives masked from the server; nothing here edits or deletes. */
export function AuditLogPage() {
  const { t } = useTranslation();
  const canUsers = useCan('core.user.view');
  const users = useUsers();
  const [draft, setDraft] = useState({ from: '', to: '', userId: '', entityName: '', entityId: '', action: '' });
  const [filter, setFilter] = useState<AuditLogFilter>({ page: 1, pageSize: PAGE_SIZE });
  const [open, setOpen] = useState<number | null>(null);
  const q = useAuditLog(filter);
  // filters by name, not by typing "crm.Customer" / "UPDATE": the labelled entities and actions, alphabetical (ui-polish 2026-12)
  const labels = t('auditLabels', { returnObjects: true }) as unknown as { action?: Record<string, string>; entity?: Record<string, string> };
  const byLabel = (a: [string, string], b: [string, string]) => a[1].localeCompare(b[1], 'vi');
  const entityOptions = Object.entries(labels?.entity ?? {}).map(([k, v]) => [k.replace('_', '.'), v] as [string, string]).sort(byLabel);
  const actionOptions = Object.entries(labels?.action ?? {}).sort(byLabel);
  const apply = () => setFilter({
    page: 1, pageSize: PAGE_SIZE, from: draft.from || undefined, to: draft.to || undefined, userId: draft.userId ? Number(draft.userId) : undefined,
    entityName: draft.entityName.trim() || undefined, entityId: draft.entityId ? Number(draft.entityId) : undefined, action: draft.action.trim() || undefined,
  });
  const hasDetail = (r: AuditLogItem) => r.hasBefore || r.hasAfter;
  const columns: DataColumn<AuditLogItem>[] = [
    { key: 'time', header: t('adminGaps.time'), cell: (r) => <span className="num whitespace-nowrap">{formatDateTime(r.createdAt)}</span> },
    { key: 'user', header: t('adminGaps.user'), value: (r) => r.userFullName ?? (r.userId != null ? `#${r.userId}` : t('adminGaps.system')) },
    { key: 'action', header: t('adminGaps.action'), cell: (r) => <span title={r.action}>{codeLabel(t, 'auditLabels.action', r.action)}</span> },
    { key: 'entity', header: t('adminGaps.entityName'), cell: (r) => <span title={r.entityName}>{entityLabel(t, r.entityName)}</span> },
    { key: 'entityId', header: t('adminGaps.entityId'), numeric: true, value: (r) => r.entityId ?? '–' },
    { key: 'details', header: <span className="sr-only">{t('adminGaps.details')}</span>, align: 'right', cell: (r) => hasDetail(r) && (
      <Button size="sm" variant="ghost" onClick={() => setOpen(r.id)}>{t('adminGaps.details')}</Button>
    ) },
  ];
  return (
    <div className="flex flex-col gap-4">
      <PageHeader eyebrow={<AdminEyebrow />} title={t('adminGaps.auditTitle')} description={t('adminGaps.auditHint')} />
      <Card padding="none">
        <form role="search" className="grid grid-cols-2 gap-3 border-b border-line p-3 md:grid-cols-4 xl:grid-cols-7" onSubmit={(e) => { e.preventDefault(); apply(); }}>
          <DatePicker label={t('adminGaps.from')} hint="" value={draft.from} onChange={(v) => setDraft({ ...draft, from: v })} />
          <DatePicker label={t('adminGaps.to')} hint="" value={draft.to} onChange={(v) => setDraft({ ...draft, to: v })} />
          {canUsers && users.data ? (
            <Select label={t('adminGaps.user')} value={draft.userId} onChange={(e) => setDraft({ ...draft, userId: e.target.value })}
              options={[{ value: '', label: t('adminGaps.all') }, ...users.data.map((u) => ({ value: String(u.id), label: `${u.fullName} (${u.userName})` }))]} />
          ) : (
            <Input label={t('adminGaps.userId')} inputMode="numeric" value={draft.userId} onChange={(e) => setDraft({ ...draft, userId: e.target.value.replace(/\D/g, '') })} />
          )}
          <Select label={t('adminGaps.entityName')} value={draft.entityName} onChange={(e) => setDraft({ ...draft, entityName: e.target.value })}
            options={[{ value: '', label: t('adminGaps.all') }, ...entityOptions.map(([value, label]) => ({ value, label }))]} />
          <Input label={t('adminGaps.entityId')} inputMode="numeric" value={draft.entityId} onChange={(e) => setDraft({ ...draft, entityId: e.target.value.replace(/\D/g, '') })} />
          <Select label={t('adminGaps.action')} value={draft.action} onChange={(e) => setDraft({ ...draft, action: e.target.value })}
            options={[{ value: '', label: t('adminGaps.all') }, ...actionOptions.map(([value, label]) => ({ value, label }))]} />
          <div className="flex items-end"><Button variant="primary" type="submit" icon={<Filter className="h-4 w-4" aria-hidden />}>{t('adminGaps.filter')}</Button></div>
        </form>
        <DataTable caption={t('adminGaps.auditTitle')} columns={columns} rows={q.data?.items ?? []} rowKey={(r) => r.id} loading={q.isPending}
          error={q.isError ? q.error : undefined} onRetry={() => void q.refetch()}
          onRowClick={(r) => { if (hasDetail(r)) setOpen(r.id); }} rowLabel={(r) => `${codeLabel(t, 'auditLabels.action', r.action)} ${entityLabel(t, r.entityName)} ${r.entityId ?? ''}`}
          empty={<EmptyState size="sm" icon={<ScrollText />} description={t('adminGaps.auditEmpty')} />} />
        {q.data && q.data.total > 0 && (
          <div className="border-t border-line p-3">
            <Pagination page={filter.page} pageSize={q.data.pageSize} total={q.data.total} onPageChange={(page) => setFilter({ ...filter, page })} />
          </div>
        )}
      </Card>
      {open != null && <AuditEntryDrawer id={open} onClose={() => setOpen(null)} />}
    </div>
  );
}

function AuditEntryDrawer({ id, onClose }: { id: number; onClose: () => void }) {
  const { t } = useTranslation();
  const q = useAuditEntry(id);
  return (
    <Drawer open size="lg" title={t('adminGaps.entryTitle', { id })} onClose={onClose}>
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} /> : (
        <div className="grid gap-4 text-sm">
          <p className="text-ink">
            <span className="font-medium" title={q.data.entry.action}>{codeLabel(t, 'auditLabels.action', q.data.entry.action)}</span> · <span title={q.data.entry.entityName}>{entityLabel(t, q.data.entry.entityName)}</span>
            {q.data.entry.entityId != null && ` #${q.data.entry.entityId}`} · <span className="num">{formatDateTime(q.data.entry.createdAt)}</span> ·{' '}
            {q.data.entry.userFullName ?? t('adminGaps.system')}
          </p>
          {q.data.changes.length === 0 ? <EmptyState size="sm">{t('adminGaps.noChanges')}</EmptyState> : (
            <ul className="flex flex-col divide-y divide-line rounded-md border border-line">
              {q.data.changes.map((c) => (
                <li key={c.field} className="grid gap-1 p-3">
                  <span className="font-mono text-caption font-medium text-ink">{c.field}</span>
                  <span className="grid gap-1 sm:grid-cols-2">
                    <span className="break-all rounded-sm bg-danger-soft px-2 py-1 text-danger-fg"><span className="sr-only">{t('adminGaps.before')}: </span>{showValue(c.before)}</span>
                    <span className="break-all rounded-sm bg-success-soft px-2 py-1 text-success-fg"><span className="sr-only">{t('adminGaps.after')}: </span>{showValue(c.after)}</span>
                  </span>
                </li>
              ))}
            </ul>
          )}
          {q.data.changes.length > 0 && (
            <p className="flex gap-4 text-caption text-ink-muted">
              <span className="inline-flex items-center gap-1"><span aria-hidden className="h-2.5 w-2.5 rounded-sm bg-danger-soft ring-1 ring-danger/30" />{t('adminGaps.before')}</span>
              <span className="inline-flex items-center gap-1"><span aria-hidden className="h-2.5 w-2.5 rounded-sm bg-success-soft ring-1 ring-success/30" />{t('adminGaps.after')}</span>
            </p>
          )}
          <p className="text-caption text-ink-muted">{t('adminGaps.maskHint')}</p>
        </div>
      )}
    </Drawer>
  );
}
