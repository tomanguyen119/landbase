import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, EmptyState, ErrorState, Field, Loading, PageHeader } from '../../../design-system';
import { uploadDocument } from '../../../platform/documents/upload';
import { formatDateTime } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { DOC_CATEGORIES, fileSize, openDocument, useDocument, useDocuments, useNewVersion } from '../api';
import { ShareLinksDialog } from './ShareLinksDialog';

const select = 'rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm';

/** Document library of the working legal entity: search, versions, new version, download through a signed link (ADR-051). */
export function DocumentsPage() {
  const { t } = useTranslation();
  const canUpload = useCan('doc.document.upload');
  const canShare = useCan('doc.document.share');
  const [sharing, setSharing] = useState(false);
  const [category, setCategory] = useState('');
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const list = useDocuments(category, search.trim(), page);
  const [sel, setSel] = useState<number | null>(null);
  const doc = useDocument(sel);
  const newVersion = useNewVersion();
  const [file, setFile] = useState<File | null>(null);
  const [note, setNote] = useState('');
  const [error, setError] = useState<unknown>(null);
  const [up, setUp] = useState({ title: '', category: 'OTHER', confidentiality: 'INTERNAL' as 'INTERNAL' | 'PII' | 'LEGAL_CONFIDENTIAL', file: null as File | null });
  const [busy, setBusy] = useState(false);
  const open = (id: number, v?: number) => { setError(null); openDocument(id, v).catch(setError); };

  return (
    <>
      <PageHeader title={t('docLib.title')} />
      <div className="grid gap-4">
        <Card>
          <div className="mb-2 flex flex-wrap gap-2">
            <select className={select} aria-label={t('docLib.category')} value={category} onChange={(e) => { setCategory(e.target.value); setPage(1); }}>
              <option value="">{t('docLib.allCategories')}</option>{DOC_CATEGORIES.map((c) => <option key={c} value={c}>{t(`docLib.cat.${c}`)}</option>)}
            </select>
            <input className={select} placeholder={t('docLib.search')} aria-label={t('docLib.search')} value={search} onChange={(e) => { setSearch(e.target.value); setPage(1); }} />
          </div>
          {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} onRetry={() => void list.refetch()} /> : list.data.items.length === 0
            ? <EmptyState>{t('docLib.none')}</EmptyState> : (
              <>
                <table className="w-full text-sm">
                  <thead><tr className="text-left text-ink-muted"><th>{t('docLib.docTitle')}</th><th>{t('docLib.category')}</th><th>{t('docLib.class')}</th><th>{t('docLib.version')}</th>
                    <th>{t('docLib.created')}</th><th /></tr></thead>
                  <tbody>{list.data.items.map((d) => (
                    <tr key={d.id} className="border-t border-line">
                      <td>{d.title}</td><td>{t(`docLib.cat.${d.category}`, { defaultValue: d.category })}</td><td>{t(`docLib.cls.${d.confidentiality}`, { defaultValue: d.confidentiality })}</td>
                      <td>v{d.currentVersionNo}</td><td>{formatDateTime(d.createdAt)}</td>
                      <td className="flex gap-1 py-1"><Button onClick={() => setSel(d.id)}>{t('docLib.versions')}</Button><Button onClick={() => open(d.id)}>{t('docLib.download')}</Button></td>
                    </tr>
                  ))}</tbody>
                </table>
                {list.data.total > list.data.pageSize && (
                  <div className="mt-2 flex gap-2 text-sm">
                    <Button disabled={page <= 1} onClick={() => setPage(page - 1)}>‹</Button><span>{page}</span>
                    <Button disabled={page * list.data.pageSize >= list.data.total} onClick={() => setPage(page + 1)}>›</Button>
                  </div>
                )}
              </>
            )}
          {error !== null && <ErrorState error={error} />}
        </Card>

        {sel && doc.data && (
          <Card title={doc.data.title} actions={canShare && (doc.data.confidentiality === 'LEGAL_CONFIDENTIAL'
            ? <span className="text-xs text-ink-muted">{t('docShare.confidential')}</span>
            : <Button onClick={() => setSharing(true)}>{t('docShare.open')}</Button>)}>
            <p className="mb-2 text-xs text-ink-muted">{t('docLib.scanNote')}</p>
            <table className="w-full text-sm">
              <thead><tr className="text-left text-ink-muted"><th>{t('docLib.version')}</th><th>{t('docLib.file')}</th><th>{t('docLib.size')}</th><th>{t('docLib.scan')}</th>
                <th>{t('docLib.note')}</th><th>{t('docLib.created')}</th><th /></tr></thead>
              <tbody>{(doc.data.versions ?? []).map((v) => (
                <tr key={v.versionNo} className="border-t border-line">
                  <td>v{v.versionNo}</td><td>{v.fileName}</td><td>{fileSize(v.fileSize)}</td><td>{t(`docLib.scanStatus.${v.scanStatus}`, { defaultValue: v.scanStatus })}</td>
                  <td>{v.changeNote}</td><td>{formatDateTime(v.createdAt)}</td><td><Button onClick={() => open(doc.data.id, v.versionNo)}>{t('docLib.download')}</Button></td>
                </tr>
              ))}</tbody>
            </table>
            {canUpload && (
              <form className="mt-3 flex flex-wrap items-end gap-2" onSubmit={(e) => {
                e.preventDefault();
                if (file) newVersion.mutate({ id: doc.data.id, file, changeNote: note.trim() }, { onSuccess: () => { setFile(null); setNote(''); } });
              }}>
                <input type="file" aria-label={t('docLib.file')} onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
                <Field label={t('docLib.note')} value={note} onChange={(e) => setNote(e.target.value)} />
                <Button variant="primary" type="submit" disabled={!file} loading={newVersion.isPending}>{t('docLib.newVersion')}</Button>
              </form>
            )}
            {newVersion.isError && <ErrorState error={newVersion.error} />}
            {canShare && sharing && <ShareLinksDialog key={doc.data.id} doc={doc.data} open onClose={() => setSharing(false)} />}
          </Card>
        )}

        {canUpload && (
          <Card title={t('docLib.upload')}>
            <form className="grid max-w-md gap-2" onSubmit={async (e) => {
              e.preventDefault();
              if (!up.file) return;
              setBusy(true); setError(null);
              try {
                const d = await uploadDocument(up.file, { title: up.title.trim(), category: up.category, confidentiality: up.confidentiality });
                setUp({ ...up, title: '', file: null }); setSel(d.id); void list.refetch();
              } catch (err) { setError(err); } finally { setBusy(false); }
            }}>
              <Field label={t('docLib.docTitle')} required value={up.title} onChange={(e) => setUp({ ...up, title: e.target.value })} />
              <select className={select} aria-label={t('docLib.category')} value={up.category} onChange={(e) => setUp({ ...up, category: e.target.value })}>
                {DOC_CATEGORIES.map((c) => <option key={c} value={c}>{t(`docLib.cat.${c}`)}</option>)}
              </select>
              <select className={select} aria-label={t('docLib.class')} value={up.confidentiality} onChange={(e) => setUp({ ...up, confidentiality: e.target.value as typeof up.confidentiality })}>
                {(['INTERNAL', 'LEGAL_CONFIDENTIAL', 'PII'] as const).map((c) => <option key={c} value={c}>{t(`docLib.cls.${c}`)}</option>)}
              </select>
              <input type="file" required aria-label={t('docLib.file')} onChange={(e) => setUp({ ...up, file: e.target.files?.[0] ?? null })} />
              <Button variant="primary" type="submit" disabled={!up.file} loading={busy}>{t('docLib.uploadBtn')}</Button>
            </form>
          </Card>
        )}
      </div>
    </>
  );
}
