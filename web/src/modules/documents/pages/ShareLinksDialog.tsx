import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Dialog, EmptyState, ErrorState, Field, Loading } from '../../../design-system';
import { formatDateTime } from '../../../platform/format';
import { absoluteShareUrl, type CreatedShareLink, type Doc, shareDurations, useCreateShareLink, useRevokeShareLink, useShareLinks } from '../api';

const select = 'rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm';

/** "Chia sẻ ra ngoài" (ADR-070): create a time-limited link to one version – shown once with a copy button – and manage existing links. */
export function ShareLinksDialog({ doc, open, onClose }: { doc: Doc; open: boolean; onClose: () => void }) {
  const { t } = useTranslation();
  const links = useShareLinks(open ? doc.id : null);
  const create = useCreateShareLink();
  const revoke = useRevokeShareLink();
  const maxDays = links.data?.maxDays ?? 7;
  const [form, setForm] = useState({ versionNo: doc.currentVersionNo, hours: 72, maxDownloads: '', note: '' });
  const [created, setCreated] = useState<CreatedShareLink | null>(null);
  const [copied, setCopied] = useState(false);
  const durations = shareDurations(maxDays);
  const hours = durations.includes(form.hours as (typeof durations)[number]) ? form.hours : (durations[durations.length - 1] ?? 1);
  const fullUrl = created ? absoluteShareUrl(created.url, window.location.origin) : '';
  const close = () => { setCreated(null); setCopied(false); create.reset(); onClose(); };

  return (
    <Dialog open={open} title={t('docShare.title')} onClose={close}>
      <div className="grid max-h-[75vh] gap-3 overflow-y-auto text-sm">
        <p className="text-xs text-ink-muted">{t('docShare.hint', { days: maxDays })}</p>
        {created ? (
          <div className="grid gap-2 rounded border border-line bg-surface-2 p-3">
            <p className="font-medium">{t('docShare.createdOnce')}</p>
            <input readOnly className={`${select} font-mono text-xs`} aria-label={t('docShare.link')} value={fullUrl} onFocus={(e) => e.target.select()} />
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
            <label className="grid gap-1"><span className="font-medium">{t('docShare.version')}</span>
              <select className={select} value={form.versionNo} onChange={(e) => setForm({ ...form, versionNo: Number(e.target.value) })}>
                {(doc.versions ?? []).map((v) => <option key={v.versionNo} value={v.versionNo}>v{v.versionNo} – {v.fileName}</option>)}
              </select>
            </label>
            <label className="grid gap-1"><span className="font-medium">{t('docShare.expiry')}</span>
              <select className={select} value={hours} onChange={(e) => setForm({ ...form, hours: Number(e.target.value) })}>
                {durations.map((h) => <option key={h} value={h}>{t(`docShare.dur.${h}`)}</option>)}
              </select>
            </label>
            <Field label={t('docShare.maxDownloads')} type="number" min={1} max={1000} placeholder={t('docShare.unlimited')} value={form.maxDownloads}
              onChange={(e) => setForm({ ...form, maxDownloads: e.target.value })} />
            <Field label={t('docShare.note')} maxLength={500} value={form.note} onChange={(e) => setForm({ ...form, note: e.target.value })} />
            <Button variant="primary" type="submit" loading={create.isPending}>{t('docShare.create')}</Button>
            {create.isError && <ErrorState error={create.error} />}
          </form>
        )}

        <h3 className="mt-2 font-semibold">{t('docShare.links')}</h3>
        {links.isPending ? <Loading /> : links.isError ? <ErrorState error={links.error} onRetry={() => void links.refetch()} />
          : links.data.items.length === 0 ? <EmptyState>{t('docShare.none')}</EmptyState> : (
            <table className="w-full text-xs">
              <thead><tr className="text-left text-ink-muted"><th>{t('docShare.version')}</th><th>{t('docShare.state')}</th><th>{t('docShare.downloads')}</th>
                <th>{t('docShare.expiry')}</th><th /></tr></thead>
              <tbody>{links.data.items.map((l) => (
                <tr key={l.id} className="border-t border-line align-top">
                  <td>v{l.versionNo}{l.note && <div className="text-ink-muted">{l.note}</div>}</td>
                  <td>{t(`docShare.st.${l.state}`, { defaultValue: l.state })}</td>
                  <td>{l.downloadCount}{l.maxDownloads ? ` / ${l.maxDownloads}` : ''}</td>
                  <td>{formatDateTime(l.expiresAt)}</td>
                  <td>{l.status === 'ACTIVE' && (
                    <Button loading={revoke.isPending && revoke.variables?.id === l.id}
                      onClick={() => { if (window.confirm(t('docShare.revokeConfirm'))) revoke.mutate({ id: l.id, documentId: doc.id }); }}>
                      {t('docShare.revoke')}
                    </Button>
                  )}</td>
                </tr>
              ))}</tbody>
            </table>
          )}
        {revoke.isError && <ErrorState error={revoke.error} />}
      </div>
    </Dialog>
  );
}
