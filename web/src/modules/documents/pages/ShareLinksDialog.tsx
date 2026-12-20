import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  Badge, Button, controlCls, DataTable, Dialog, ErrorState, Input, Select, useConfirm, useToast, type DataColumn, type Tone,
} from '../../../design-system';
import { formatDateTime } from '../../../platform/format';
import {
  absoluteShareUrl, type CreatedShareLink, type Doc, type ShareLink, shareDurations, useCreateShareLink, useRevokeShareLink, useShareLinks,
} from '../api';

const STATE_TONES: Record<ShareLink['state'], Tone> = { ACTIVE: 'success', EXPIRED: 'neutral', REVOKED: 'danger', LIMIT_REACHED: 'warning' };

/** "Chia sẻ ra ngoài" (ADR-070): create a time-limited link to one version – shown once with a copy button – and manage existing links. */
export function ShareLinksDialog({ doc, open, onClose }: { doc: Doc; open: boolean; onClose: () => void }) {
  const { t } = useTranslation();
  const links = useShareLinks(open ? doc.id : null);
  const create = useCreateShareLink();
  const revoke = useRevokeShareLink();
  const { confirm } = useConfirm();
  const toast = useToast();
  const maxDays = links.data?.maxDays ?? 7;
  const [form, setForm] = useState({ versionNo: doc.currentVersionNo, hours: 72, maxDownloads: '', note: '' });
  const [created, setCreated] = useState<CreatedShareLink | null>(null);
  const [copied, setCopied] = useState(false);
  const durations = shareDurations(maxDays);
  const hours = durations.includes(form.hours as (typeof durations)[number]) ? form.hours : (durations[durations.length - 1] ?? 1);
  const fullUrl = created ? absoluteShareUrl(created.url, window.location.origin) : '';
  const close = () => { setCreated(null); setCopied(false); create.reset(); onClose(); };

  const columns: DataColumn<ShareLink>[] = [
    { key: 'version', header: t('docShare.version'), cell: (l) => (
      <>v{l.versionNo}{l.note && <div className="text-caption text-ink-muted">{l.note}</div>}</>
    ) },
    { key: 'state', header: t('docShare.state'), cell: (l) => <Badge size="sm" tone={STATE_TONES[l.state] ?? 'neutral'}>{t(`docShare.st.${l.state}`, { defaultValue: l.state })}</Badge> },
    { key: 'downloads', header: t('docShare.downloads'), numeric: true, cell: (l) => `${l.downloadCount}${l.maxDownloads ? ` / ${l.maxDownloads}` : ''}` },
    { key: 'expiry', header: t('docShare.expiry'), numeric: true, cell: (l) => formatDateTime(l.expiresAt) },
    { key: 'actions', header: <span className="sr-only">{t('docShare.revoke')}</span>, align: 'right', cell: (l) => l.status === 'ACTIVE' && (
      <Button size="sm" loading={revoke.isPending && revoke.variables?.id === l.id}
        onClick={async () => {
          if (!(await confirm({ title: t('docShare.revokeConfirm'), confirmLabel: t('docShare.revoke'), tone: 'danger' }))) return;
          revoke.mutate({ id: l.id, documentId: doc.id }, { onSuccess: () => toast.show({ tone: 'success', title: t('docShare.revoked') }) });
        }}>
        {t('docShare.revoke')}
      </Button>
    ) },
  ];

  return (
    <Dialog open={open} title={t('docShare.title')} onClose={close}>
      <div className="grid max-h-[75vh] gap-3 overflow-y-auto text-sm">
        <p className="text-xs text-ink-muted">{t('docShare.hint', { days: maxDays })}</p>
        {created ? (
          <div className="grid gap-2 rounded-lg border border-line bg-surface-2 p-3">
            <p className="font-medium">{t('docShare.createdOnce')}</p>
            <input readOnly className={`${controlCls} font-mono text-xs`} aria-label={t('docShare.link')} value={fullUrl} onFocus={(e) => e.target.select()} />
            <div className="flex gap-2">
              <Button variant="primary" onClick={() => { void navigator.clipboard?.writeText(fullUrl).then(() => setCopied(true)); }}>
                {copied ? t('docShare.copied') : t('docShare.copy')}
              </Button>
              <Button onClick={() => { setCreated(null); setCopied(false); }}>{t('docShare.another')}</Button>
            </div>
            <p className="text-xs text-ink-muted">{t('docShare.expiresAt', { at: formatDateTime(created.expiresAt) })}</p>
          </div>
        ) : (
          <form className="grid gap-2" onSubmit={(e) => {
            e.preventDefault();
            const max = form.maxDownloads.trim() ? Number(form.maxDownloads) : undefined;
            create.mutate({ documentId: doc.id, versionNo: form.versionNo, expiresInHours: hours, maxDownloads: max, note: form.note.trim() || undefined },
              { onSuccess: (r) => { setCreated(r); setForm({ ...form, maxDownloads: '', note: '' }); } });
          }}>
            <Select label={t('docShare.version')} value={form.versionNo} onChange={(e) => setForm({ ...form, versionNo: Number(e.target.value) })}
              options={(doc.versions ?? []).map((v) => ({ value: String(v.versionNo), label: `v${v.versionNo} – ${v.fileName}` }))} />
            <Select label={t('docShare.expiry')} value={hours} onChange={(e) => setForm({ ...form, hours: Number(e.target.value) })}
              options={durations.map((h) => ({ value: String(h), label: t(`docShare.dur.${h}`) }))} />
            <Input label={t('docShare.maxDownloads')} numeric type="number" min={1} max={1000} placeholder={t('docShare.unlimited')} value={form.maxDownloads}
              onChange={(e) => setForm({ ...form, maxDownloads: e.target.value })} />
            <Input label={t('docShare.note')} maxLength={500} value={form.note} onChange={(e) => setForm({ ...form, note: e.target.value })} />
            <Button variant="primary" type="submit" loading={create.isPending}>{t('docShare.create')}</Button>
            {create.isError && <ErrorState error={create.error} />}
          </form>
        )}

        <h3 className="mt-2 text-sm font-semibold text-ink">{t('docShare.links')}</h3>
        <DataTable<ShareLink> caption={t('docShare.links')} density="compact" columns={columns} rows={links.data?.items ?? []} rowKey={(l) => l.id}
          loading={links.isPending} error={links.isError ? links.error : undefined} onRetry={() => void links.refetch()} empty={t('docShare.none')} />
        {revoke.isError && <ErrorState error={revoke.error} />}
      </div>
    </Dialog>
  );
}
