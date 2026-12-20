import { Download, Eye, Share2 } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Badge, Button, Drawer, EmptyState, ErrorState, Input, Loading, Tabs, useToast } from '../../../design-system';
import { FileDropzone } from '../../../platform/documents/FileDropzone';
import { formatDateTime } from '../../../platform/format';
import { fileSize, getDownloadLink, previewKind, useDocument, useNewVersion, type Doc, type DocVersion } from '../api';
import { ShareLinksDialog } from '../pages/ShareLinksDialog';
import { ConfidentialityBadge } from './ConfidentialityBadge';
import { FileTypeIcon } from './FileTypeIcon';

type Tab = 'preview' | 'versions' | 'info';

/**
 * Preview of one version. Images are shown inline through a signed link (the same audited download link as "Tải xuống"), only when the user asks.
 * PDFs cannot be framed today: the file endpoint answers as an attachment with X-Frame-Options DENY and the web CSP has frame-src 'none'
 * (CR-UI-011) – so the drawer says so instead of pretending. Other types: download only.
 */
export function FilePreview({ doc, version }: { doc: Doc; version: DocVersion }) {
  const { t } = useTranslation();
  const kind = previewKind(version.contentType, version.fileName);
  const [url, setUrl] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const [broken, setBroken] = useState(false);

  const load = () => {
    setBusy(true); setError(null); setBroken(false);
    getDownloadLink(doc.id, version.versionNo).then((l) => setUrl(l.url)).catch(setError).finally(() => setBusy(false));
  };

  if (kind === 'pdf') return <EmptyState size="sm" icon={<FileTypeIcon contentType={version.contentType} fileName={version.fileName} />}
    title={t('docLib.preview.pdfTitle')} description={t('docLib.preview.pdfUnsupported')} />;
  if (kind === 'none') return <EmptyState size="sm" icon={<FileTypeIcon contentType={version.contentType} fileName={version.fileName} />}
    title={t('docLib.preview.noneTitle')} description={t('docLib.preview.notSupported')} />;
  return (
    <div className="flex flex-col gap-2">
      {url && !broken ? (
        <figure className="overflow-hidden rounded-lg border border-line bg-surface-2">
          <img src={url} alt={t('docLib.preview.imageAlt', { name: version.fileName })} className="mx-auto max-h-[60vh] w-auto object-contain"
            onError={() => setBroken(true)} />
          <figcaption className="border-t border-line px-3 py-1.5 text-caption text-ink-muted">{version.fileName} · v{version.versionNo}</figcaption>
        </figure>
      ) : (
        <EmptyState size="sm" icon={<FileTypeIcon contentType={version.contentType} fileName={version.fileName} />}
          title={version.fileName}
          description={broken ? t('docLib.preview.loadFailed') : t('docLib.preview.audited')}
          action={<Button icon={<Eye className="h-4 w-4" aria-hidden />} loading={busy} onClick={load}>{t('docLib.preview.show')}</Button>} />
      )}
      {error !== null && <ErrorState error={error} />}
    </div>
  );
}

/** Quick view of a library document beside the list: preview, versions (append-only) with new version upload, metadata, share. */
export function DocumentDrawer({ id, onClose, onOpen, canUpload, canShare }: {
  id: number; onClose: () => void; onOpen: (id: number, version?: number) => void; canUpload: boolean; canShare: boolean;
}) {
  const { t } = useTranslation();
  const toast = useToast();
  const q = useDocument(id);
  const newVersion = useNewVersion();
  const [tab, setTab] = useState<Tab>('preview');
  const [pick, setPick] = useState<number | null>(null);
  const [file, setFile] = useState<File | null>(null);
  const [note, setNote] = useState('');
  const [sharing, setSharing] = useState(false);
  const d = q.data;
  const versions = d?.versions ?? [];
  const current = versions.find((v) => v.versionNo === (pick ?? d?.currentVersionNo)) ?? versions[0];

  return (
    <Drawer open size="lg" title={d?.title ?? t('docLib.details')} onClose={onClose}
      description={d ? `${t(`docLib.cat.${d.category}`, { defaultValue: d.category })} · v${d.currentVersionNo}` : undefined}
      footer={d && (
        <>
          {canShare && (d.confidentiality === 'LEGAL_CONFIDENTIAL'
            ? <span className="mr-auto text-caption text-ink-muted">{t('docShare.confidential')}</span>
            : <Button icon={<Share2 className="h-4 w-4" aria-hidden />} onClick={() => setSharing(true)}>{t('docShare.open')}</Button>)}
          <Button variant="primary" icon={<Download className="h-4 w-4" aria-hidden />} onClick={() => onOpen(d.id, current?.versionNo)}>
            {t('docLib.download')}{current ? ` v${current.versionNo}` : ''}
          </Button>
        </>
      )}>
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : (
        <div className="flex flex-col gap-4">
          <div className="flex flex-wrap items-center gap-2">
            <ConfidentialityBadge value={q.data.confidentiality} />
            <Badge size="sm">{t(`docLib.cat.${q.data.category}`, { defaultValue: q.data.category })}</Badge>
            {current && <Badge size="sm" tone={current.scanStatus === 'CLEAN' ? 'success' : 'neutral'}>
              {t(`docLib.scanStatus.${current.scanStatus}`, { defaultValue: current.scanStatus })}</Badge>}
          </div>
          <Tabs<Tab> label={t('docLib.details')} value={tab} onChange={setTab} items={[
            { id: 'preview', label: t('docLib.preview.title') },
            { id: 'versions', label: t('docLib.versions'), badge: versions.length },
            { id: 'info', label: t('docLib.info') },
          ]}>
          {tab === 'preview' && (current
            ? <FilePreview key={`${q.data.id}-${current.versionNo}`} doc={q.data} version={current} />
            : <EmptyState size="sm">{t('docLib.noVersions')}</EmptyState>)}
          {tab === 'versions' && (
            <div className="flex flex-col gap-3">
              <p className="text-caption text-ink-muted">{t('docLib.scanNote')}</p>
              {versions.length === 0 ? <EmptyState size="sm">{t('docLib.noVersions')}</EmptyState> : (
                <ol className="flex flex-col divide-y divide-line rounded-lg border border-line" aria-label={t('docLib.versions')}>
                  {versions.map((v) => (
                    <li key={v.versionNo} className="flex flex-wrap items-center gap-3 px-3 py-2">
                      <FileTypeIcon contentType={v.contentType} fileName={v.fileName} />
                      <div className="min-w-0 flex-1">
                        <div className="flex flex-wrap items-center gap-2">
                          <span className="font-medium text-ink">v{v.versionNo}</span>
                          {v.versionNo === q.data.currentVersionNo && <Badge size="sm" tone="primary">{t('docLib.current')}</Badge>}
                          <span className="truncate text-sm text-ink" title={v.fileName}>{v.fileName}</span>
                        </div>
                        <div className="text-caption text-ink-muted">
                          <span className="num">{fileSize(v.fileSize)}</span> · <span className="num">{formatDateTime(v.createdAt)}</span>
                          {' · '}{t(`docLib.scanStatus.${v.scanStatus}`, { defaultValue: v.scanStatus })}
                        </div>
                        {v.changeNote && <div className="text-caption text-ink-muted">{t('docLib.note')}: {v.changeNote}</div>}
                      </div>
                      <div className="flex shrink-0 gap-1">
                        <Button size="sm" variant="ghost" onClick={() => { setPick(v.versionNo); setTab('preview'); }}
                          aria-label={t('docLib.preview.versionLabel', { version: v.versionNo })}>
                          <Eye className="h-4 w-4" aria-hidden />
                        </Button>
                        <Button size="sm" onClick={() => onOpen(q.data.id, v.versionNo)} aria-label={`${t('docLib.download')} v${v.versionNo}`}>
                          <Download className="h-4 w-4" aria-hidden />
                        </Button>
                      </div>
                    </li>
                  ))}
                </ol>
              )}
              {canUpload && (
                <form className="flex flex-col gap-3 rounded-lg border border-line p-3" onSubmit={(e) => {
                  e.preventDefault();
                  if (file) newVersion.mutate({ id: q.data.id, file, changeNote: note.trim() }, {
                    onSuccess: () => { setFile(null); setNote(''); setPick(null); toast.show({ tone: 'success', title: t('docLib.versionUploaded') }); },
                  });
                }}>
                  <h3 className="text-sm font-semibold text-ink">{t('docLib.newVersion')}</h3>
                  <FileDropzone label={t('docLib.file')} file={file} onFile={setFile} />
                  <Input label={t('docLib.note')} value={note} onChange={(e) => setNote(e.target.value)} />
                  {newVersion.isError && <ErrorState error={newVersion.error} />}
                  <div className="flex justify-end">
                    <Button variant="primary" type="submit" disabled={!file} loading={newVersion.isPending}>{t('docLib.newVersion')}</Button>
                  </div>
                </form>
              )}
            </div>
          )}
          {tab === 'info' && (
            <dl className="grid grid-cols-[minmax(7rem,auto)_1fr] gap-x-4 gap-y-2 text-sm">
              <dt className="text-ink-muted">{t('docLib.docTitle')}</dt><dd className="min-w-0 break-words text-ink">{q.data.title}</dd>
              <dt className="text-ink-muted">{t('docLib.category')}</dt><dd>{t(`docLib.cat.${q.data.category}`, { defaultValue: q.data.category })}</dd>
              <dt className="text-ink-muted">{t('docLib.class')}</dt><dd><ConfidentialityBadge value={q.data.confidentiality} /></dd>
              <dt className="text-ink-muted">{t('docLib.statusLabel')}</dt><dd>{t(`docLib.status.${q.data.status}`, { defaultValue: q.data.status })}</dd>
              <dt className="text-ink-muted">{t('docLib.version')}</dt><dd className="num">v{q.data.currentVersionNo}</dd>
              {current && <><dt className="text-ink-muted">{t('docLib.fileType')}</dt><dd className="break-all">{current.contentType}</dd></>}
              {current && <><dt className="text-ink-muted">{t('docLib.size')}</dt><dd className="num">{fileSize(current.fileSize)}</dd></>}
              {current && <><dt className="text-ink-muted">SHA-256</dt><dd className="num break-all font-mono text-caption">{current.sha256}</dd></>}
              <dt className="text-ink-muted">{t('docLib.created')}</dt><dd className="num">{formatDateTime(q.data.createdAt)}</dd>
              <dt className="text-ink-muted">{t('docLib.description')}</dt><dd className="min-w-0 whitespace-pre-wrap break-words">{q.data.description || '—'}</dd>
            </dl>
          )}
          </Tabs>
          {canShare && sharing && <ShareLinksDialog key={q.data.id} doc={q.data} open onClose={() => setSharing(false)} />}
        </div>
      )}
    </Drawer>
  );
}
