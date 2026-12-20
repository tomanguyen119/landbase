import { Download, FileUp, History } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  Button, Card, DataTable, Dialog, EmptyState, ErrorState, FilterBar, IconButton, Input, PageHeader, Pagination, Select, useToast,
  type DataColumn,
} from '../../../design-system';
import { FileDropzone } from '../../../platform/documents/FileDropzone';
import { uploadDocument } from '../../../platform/documents/upload';
import { formatDateTime } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { DOC_CATEGORIES, openDocument, useDocuments, type Doc } from '../api';
import { ConfidentialityBadge } from '../components/ConfidentialityBadge';
import { DocumentDrawer } from '../components/DocumentDrawer';
import { CategoryIcon } from '../components/FileTypeIcon';

type Confidentiality = 'INTERNAL' | 'PII' | 'LEGAL_CONFIDENTIAL';
const CLASSES: Confidentiality[] = ['INTERNAL', 'LEGAL_CONFIDENTIAL', 'PII'];

function UploadDialog({ onClose, onUploaded }: { onClose: () => void; onUploaded: (id: number) => void }) {
  const { t } = useTranslation();
  const toast = useToast();
  const [up, setUp] = useState({ title: '', category: 'OTHER', confidentiality: 'INTERNAL' as Confidentiality, file: null as File | null });
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>(null);
  return (
    <Dialog open title={t('docLib.upload')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={async (e) => {
        e.preventDefault();
        if (!up.file) return;
        setBusy(true); setError(null);
        try {
          const d = await uploadDocument(up.file, { title: up.title.trim(), category: up.category, confidentiality: up.confidentiality });
          toast.show({ tone: 'success', title: t('docLib.uploaded'), description: d.title });
          onUploaded(d.id);
        } catch (err) { setError(err); } finally { setBusy(false); }
      }}>
        <Input label={t('docLib.docTitle')} required value={up.title} onChange={(e) => setUp({ ...up, title: e.target.value })} />
        <div className="grid gap-3 sm:grid-cols-2">
          <Select label={t('docLib.category')} value={up.category} onChange={(e) => setUp({ ...up, category: e.target.value })}
            options={DOC_CATEGORIES.map((c) => ({ value: c, label: t(`docLib.cat.${c}`) }))} />
          <Select label={t('docLib.class')} value={up.confidentiality} onChange={(e) => setUp({ ...up, confidentiality: e.target.value as Confidentiality })}
            options={CLASSES.map((c) => ({ value: c, label: t(`docLib.cls.${c}`) }))} />
        </div>
        <FileDropzone label={t('docLib.file')} required file={up.file} onFile={(file) => setUp({ ...up, file })} hint={t('docLib.drop.hint')} />
        {error !== null && <ErrorState error={error} />}
        <div className="flex flex-wrap justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button variant="primary" type="submit" disabled={!up.file} loading={busy}>{t('docLib.uploadBtn')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

/** Document library of the working legal entity: title search, versions, new version, preview, download through a signed link (ADR-051). */
export function DocumentsPage() {
  const { t } = useTranslation();
  const canUpload = useCan('doc.document.upload');
  const canShare = useCan('doc.document.share');
  const [category, setCategory] = useState('');
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);
  const list = useDocuments(category, search.trim(), page);
  const [sel, setSel] = useState<number | null>(null);
  const [uploading, setUploading] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const toast = useToast();
  const open = (id: number, v?: number) => {
    setError(null);
    openDocument(id, v).catch((e: unknown) => { setError(e); toast.show({ tone: 'danger', title: t('docLib.openFailed') }); });
  };

  const columns: DataColumn<Doc>[] = [
    { key: 'title', header: t('docLib.docTitle'), value: (d) => d.title, cell: (d) => (
      <div className="flex min-w-[12rem] items-center gap-3">
        <CategoryIcon category={d.category} />
        <span className="min-w-0 font-medium text-ink">{d.title}</span>
      </div>
    ) },
    { key: 'category', header: t('docLib.category'), value: (d) => t(`docLib.cat.${d.category}`, { defaultValue: d.category }) },
    { key: 'class', header: t('docLib.class'), value: (d) => d.confidentiality, cell: (d) => <ConfidentialityBadge value={d.confidentiality} /> },
    { key: 'version', header: t('docLib.version'), numeric: true, value: (d) => d.currentVersionNo, cell: (d) => `v${d.currentVersionNo}` },
    { key: 'created', header: t('docLib.created'), numeric: true, value: (d) => d.createdAt, cell: (d) => formatDateTime(d.createdAt) },
    { key: 'actions', header: <span className="sr-only">{t('docLib.actions')}</span>, align: 'right', cell: (d) => (
      <div className="flex justify-end gap-1">
        <Button size="sm" icon={<History className="h-4 w-4" aria-hidden />} onClick={() => setSel(d.id)}>{t('docLib.versions')}</Button>
        <IconButton size="sm" label={`${t('docLib.download')} ${d.title}`} icon={<Download className="h-4 w-4" aria-hidden />} onClick={() => open(d.id)} />
      </div>
    ) },
  ];

  return (
    <>
      <PageHeader title={t('docLib.title')} description={t('docLib.intro')}
        actions={canUpload && (
          <Button variant="primary" icon={<FileUp className="h-4 w-4" aria-hidden />} onClick={() => setUploading(true)}>{t('docLib.upload')}</Button>
        )} />
      <Card padding="none">
        <div className="border-b border-line p-3">
          <FilterBar search={search} onSearch={(v) => { setSearch(v); setPage(1); }} searchLabel={t('docLib.search')}
            resultCount={list.data?.total}
            active={category ? [{ key: 'category', label: `${t('docLib.category')}: ${t(`docLib.cat.${category}`)}`, onRemove: () => { setCategory(''); setPage(1); } }] : []}>
            <Select label={t('docLib.category')} hideLabel value={category} className="w-full sm:w-52"
              onChange={(e) => { setCategory(e.target.value); setPage(1); }}
              options={[{ value: '', label: t('docLib.allCategories') }, ...DOC_CATEGORIES.map((c) => ({ value: c, label: t(`docLib.cat.${c}`) }))]} />
          </FilterBar>
          <p className="mt-1 text-caption text-ink-muted">{t('docLib.searchScope')}</p>
        </div>
        {list.isPending || list.isError || list.data.items.length > 0 ? (
          <DataTable<Doc> caption={t('docLib.title')} columns={columns} rows={list.data?.items ?? []} rowKey={(d) => d.id}
            loading={list.isPending} error={list.isError ? list.error : undefined} onRetry={() => void list.refetch()}
            onRowClick={(d) => setSel(d.id)} rowLabel={(d) => t('docLib.openDetail', { title: d.title })} selectedKey={sel} />
        ) : (
          <EmptyState icon={<FileUp className="h-6 w-6" aria-hidden />} title={t('docLib.none')}
            description={search.trim() ? t('docLib.noneSearch') : undefined}
            action={canUpload && <Button onClick={() => setUploading(true)}>{t('docLib.upload')}</Button>} />
        )}
        {list.data && list.data.total > list.data.pageSize && (
          <Pagination className="border-t border-line px-3 py-2" page={page} pageSize={list.data.pageSize} total={list.data.total} onPageChange={setPage} />
        )}
        {error !== null && <div className="p-3"><ErrorState error={error} /></div>}
      </Card>

      {sel !== null && <DocumentDrawer key={sel} id={sel} onClose={() => setSel(null)} onOpen={open} canUpload={canUpload} canShare={canShare} />}
      {canUpload && uploading && (
        <UploadDialog onClose={() => setUploading(false)} onUploaded={(id) => { setUploading(false); setSel(id); void list.refetch(); }} />
      )}
    </>
  );
}
