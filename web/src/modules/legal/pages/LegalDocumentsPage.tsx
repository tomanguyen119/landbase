import { BadgeCheck, Ban, FileCheck2, Paperclip, Pencil, Plus, Scale, ShieldAlert } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import {
  Button, Card, Checkbox, DataTable, DatePicker, Dialog, Drawer, EmptyState, ErrorState, FilterBar, IconButton, Input, PageHeader, Pagination, Select,
  useToast, type DataColumn,
} from '../../../design-system';
import { FileDropzone } from '../../../platform/documents/FileDropzone';
import { uploadDocument } from '../../../platform/documents/upload';
import { formatDate } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import {
  useDocTypes,
  useLegalDocumentAction,
  useLegalDocuments,
  useProjectOptions,
  useSaveLegalDocument,
  useSubdivisionOptions,
  type LegalDocument,
} from '../api';
import { DocumentTimeline } from '../components/DocumentTimeline';
import { DocStatusBadge, ExpiryBadge, expiryState } from '../components/LegalBadges';

const STATUSES = ['DRAFT', 'VERIFIED', 'EXPIRED', 'SUPERSEDED', 'REVOKED'] as const;

function DocumentForm({ doc, projectId, onClose }: { doc: LegalDocument | null; projectId: number; onClose: () => void }) {
  const { t } = useTranslation();
  const toast = useToast();
  const types = useDocTypes();
  const subdivisions = useSubdivisionOptions(projectId);
  const save = useSaveLegalDocument();
  const [f, setF] = useState({
    typeId: doc ? String(doc.typeId) : '',
    subdivisionId: doc?.subdivisionId ? String(doc.subdivisionId) : '',
    documentNo: doc?.documentNo ?? '',
    issuedBy: doc?.issuedBy ?? '',
    issuedDate: doc?.issuedDate ?? '',
    effectiveFrom: doc?.effectiveFrom ?? '',
    expiryDate: doc?.expiryDate ?? '',
    summary: doc?.masked ? '' : (doc?.summary ?? ''),
    confidential: false,
  });
  const [file, setFile] = useState<File | null>(null);
  const [uploading, setUploading] = useState(false);
  const [uploadError, setUploadError] = useState<unknown>(null);
  const type = types.data?.find((x) => String(x.id) === f.typeId);
  const set = (k: keyof typeof f) => (e: { target: { value: string } }) => setF({ ...f, [k]: e.target.value });
  const setDate = (k: 'issuedDate' | 'effectiveFrom' | 'expiryDate') => (v: string) => setF({ ...f, [k]: v });
  const invalid = !f.typeId || !f.documentNo.trim() || !f.issuedBy.trim() || !f.issuedDate || (type?.hasExpiry === true && !f.expiryDate);

  async function submit() {
    setUploadError(null);
    let documentId = doc?.documentId ?? null;
    if (file) {
      setUploading(true);
      try {
        const stored = await uploadDocument(file, {
          title: `${type?.typeCode ?? 'LEGAL'} ${f.documentNo.trim()}`,
          category: 'LEGAL',
          confidentiality: f.confidential ? 'LEGAL_CONFIDENTIAL' : 'INTERNAL',
        });
        documentId = stored.id;
      } catch (e) {
        setUploadError(e);
        return;
      } finally {
        setUploading(false);
      }
    }
    save.mutate(
      {
        id: doc?.id,
        body: {
          projectId,
          subdivisionId: f.subdivisionId ? Number(f.subdivisionId) : null,
          typeId: Number(f.typeId),
          documentNo: f.documentNo.trim(),
          issuedBy: f.issuedBy.trim(),
          issuedDate: f.issuedDate || null,
          effectiveFrom: f.effectiveFrom || null,
          expiryDate: f.expiryDate || null,
          summary: f.summary.trim() || null,
          documentId,
          rowVersion: doc?.rowVersion,
        },
      },
      { onSuccess: () => { toast.show({ tone: 'success', title: t('legal.saved'), description: f.documentNo.trim() }); onClose(); } },
    );
  }

  return (
    <Dialog open size="lg" title={doc ? t('legal.editDocument') : t('legal.newDocument')} onClose={onClose}>
      <form
        className="flex flex-col gap-3"
        onSubmit={(e) => {
          e.preventDefault();
          if (!invalid) void submit();
        }}
      >
        <div className="grid gap-3 sm:grid-cols-2">
          <Select label={t('legal.docType')} required value={f.typeId} onChange={set('typeId')} placeholder={t('legal.chooseDocType')}
            options={(types.data ?? []).filter((x) => x.status === 'ACTIVE').map((x) => ({ value: String(x.id), label: `${x.typeCode} · ${x.typeName}` }))} />
          <Select label={t('legal.subdivision')} value={f.subdivisionId} onChange={set('subdivisionId')}
            options={[{ value: '', label: t('legal.wholeProject') },
              ...(subdivisions.data ?? []).map((s) => ({ value: String(s.id), label: `${s.subdivisionCode} · ${s.subdivisionName}` }))]} />
          <Input label={t('legal.documentNo')} required maxLength={100} value={f.documentNo} onChange={set('documentNo')} />
          <Input label={t('legal.issuedBy')} required maxLength={300} value={f.issuedBy} onChange={set('issuedBy')} />
          <DatePicker label={t('legal.issuedDate')} required value={f.issuedDate} onChange={setDate('issuedDate')} />
          <DatePicker label={t('legal.effectiveFrom')} value={f.effectiveFrom} onChange={setDate('effectiveFrom')} />
          <DatePicker label={t('legal.expiry')} required={type?.hasExpiry === true} value={f.expiryDate} onChange={setDate('expiryDate')} />
        </div>
        <Input label={t('legal.summary')} maxLength={2000} value={f.summary} onChange={set('summary')} />
        <FileDropzone label={t('legal.file')} file={file} onFile={setFile}
          hint={doc?.documentId && !file ? t('legal.fileAttached') : undefined} />
        {file && <Checkbox label={t('legal.confidentialFile')} checked={f.confidential} onChange={(e) => setF({ ...f, confidential: e.target.checked })} />}
        {uploadError !== null && <ErrorState error={uploadError} />}
        {save.isError && <ErrorState error={save.error} />}
        <div className="flex flex-wrap justify-end gap-2">
          <Button type="button" onClick={onClose}>
            {t('app.cancel')}
          </Button>
          <Button type="submit" variant="primary" loading={uploading || save.isPending} disabled={invalid}>
            {t('app.save')}
          </Button>
        </div>
      </form>
    </Dialog>
  );
}

function ActionDialog({ doc, action, onClose }: { doc: LegalDocument; action: 'verify' | 'revoke'; onClose: () => void }) {
  const { t } = useTranslation();
  const toast = useToast();
  const [reason, setReason] = useState('');
  const m = useLegalDocumentAction();
  const needsReason = action === 'revoke';
  return (
    <Dialog open title={`${t(`legal.actions.${action}`)} · ${doc.documentNo}`} onClose={onClose}>
      <form
        className="flex flex-col gap-3"
        onSubmit={(e) => {
          e.preventDefault();
          if (needsReason && !reason.trim()) return;
          m.mutate({ id: doc.id, action, reason: reason.trim() || undefined, rowVersion: doc.rowVersion }, {
            onSuccess: () => { toast.show({ tone: 'success', title: t(`legal.actionDone.${action}`), description: doc.documentNo }); onClose(); },
          });
        }}
      >
        <p className="text-sm text-ink-muted">{t(`legal.actionHints.${action}`)}</p>
        <Input label={t('legal.reason')} required={needsReason} maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} />
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2">
          <Button type="button" onClick={onClose}>
            {t('app.cancel')}
          </Button>
          <Button type="submit" variant={action === 'revoke' ? 'danger' : 'primary'} loading={m.isPending} disabled={needsReason && !reason.trim()}>
            {t('app.confirm')}
          </Button>
        </div>
      </form>
    </Dialog>
  );
}

type RowActions = { canManage: boolean; canVerify: boolean; onEdit: (d: LegalDocument) => void; onAct: (d: LegalDocument, a: 'verify' | 'revoke') => void };

/** The same buttons, with the same rules, in the row and in the quick view. */
function DocActions({ d, canManage, canVerify, onEdit, onAct, labelled }: RowActions & { d: LegalDocument; labelled?: boolean }) {
  const { t } = useTranslation();
  return (
    <div className="flex flex-wrap justify-end gap-2">
      {canManage && d.status === 'DRAFT' && (labelled
        ? <Button icon={<Pencil className="h-4 w-4" aria-hidden />} onClick={() => onEdit(d)}>{t('legal.editDocument')}</Button>
        : <IconButton variant="secondary" label={t('legal.editDocument')} icon={<Pencil className="h-4 w-4" aria-hidden />} onClick={() => onEdit(d)} />)}
      {canVerify && d.status === 'DRAFT' && (
        <Button variant="primary" icon={<BadgeCheck className="h-4 w-4" aria-hidden />} onClick={() => onAct(d, 'verify')}>
          {t('legal.actions.verify')}
        </Button>
      )}
      {canVerify && (d.status === 'VERIFIED' || d.status === 'EXPIRED') && (
        <Button icon={<Ban className="h-4 w-4" aria-hidden />} onClick={() => onAct(d, 'revoke')}>
          {t('legal.actions.revoke')}
        </Button>
      )}
    </div>
  );
}

/** Quick view of one legal document: status, expiry, metadata and its timeline (only dates the API returns). */
function DocumentDetail({ doc, onClose, ...actions }: RowActions & { doc: LegalDocument; onClose: () => void }) {
  const { t } = useTranslation();
  return (
    <Drawer open title={`${doc.typeCode} · ${doc.documentNo}`} description={doc.typeName} onClose={onClose}
      footer={<DocActions d={doc} labelled {...actions} />}>
      <div className="flex flex-col gap-5">
        <div className="flex flex-wrap items-center gap-2">
          <DocStatusBadge status={doc.status} />
          <ExpiryBadge doc={doc} />
        </div>
        <dl className="grid grid-cols-[minmax(7rem,auto)_1fr] gap-x-4 gap-y-2 text-sm">
          <dt className="text-ink-muted">{t('legal.docType')}</dt><dd>{doc.typeName}</dd>
          <dt className="text-ink-muted">{t('legal.documentNo')}</dt><dd className="break-words">{doc.documentNo}</dd>
          <dt className="text-ink-muted">{t('legal.issuedBy')}</dt><dd className="break-words">{doc.issuedBy}</dd>
          <dt className="text-ink-muted">{t('legal.issuedDate')}</dt><dd className="num">{formatDate(doc.issuedDate)}</dd>
          <dt className="text-ink-muted">{t('legal.effectiveFrom')}</dt><dd className="num">{formatDate(doc.effectiveFrom)}</dd>
          <dt className="text-ink-muted">{t('legal.expiry')}</dt><dd className="num">{doc.expiryDate ? formatDate(doc.expiryDate) : t('legal.noExpiry')}</dd>
          <dt className="text-ink-muted">{t('legal.subdivision')}</dt><dd>{doc.subdivisionId ? `#${doc.subdivisionId}` : t('legal.wholeProject')}</dd>
          <dt className="text-ink-muted">{t('legal.file')}</dt>
          <dd className="flex items-center gap-1">
            <Paperclip className="h-3.5 w-3.5 text-ink-muted" aria-hidden />
            {doc.documentId ? t('legal.fileYes') : t('legal.fileNo')}
          </dd>
          <dt className="text-ink-muted">{t('legal.summary')}</dt>
          <dd className="whitespace-pre-wrap break-words">{doc.masked ? <span className="text-ink-muted">{t('legal.masked')}</span> : (doc.summary || '—')}</dd>
        </dl>
        <section>
          <h3 className="mb-3 text-sm font-semibold text-ink">{t('legal.timeline.title')}</h3>
          <DocumentTimeline doc={doc} />
        </section>
      </div>
    </Drawer>
  );
}

/** Legal documents of a project (06 §3.6): entered as DRAFT with the scanned file, verified by a second person, then usable by the sales gate. */
export function LegalDocumentsPage() {
  const { t } = useTranslation();
  const [projectId, setProjectId] = useState<number | null>(null);
  const [status, setStatus] = useState('');
  const [expiring, setExpiring] = useState(false);
  const [page, setPage] = useState(1);
  const [editing, setEditing] = useState<LegalDocument | 'new' | null>(null);
  const [acting, setActing] = useState<{ doc: LegalDocument; action: 'verify' | 'revoke' } | null>(null);
  const [viewing, setViewing] = useState<number | null>(null);
  const projects = useProjectOptions();
  const canManage = useCan('lgl.document.manage');
  const canRisk = useCan('lgl.risk.view');
  const canVerify = useCan('lgl.document.verify');
  const q = useLegalDocuments(
    { projectId: projectId ?? undefined, status: status || undefined, expiringWithinDays: expiring ? 60 : undefined, page, pageSize: 50 },
    projectId !== null,
  );
  const rowActions: RowActions = { canManage, canVerify, onEdit: (d) => setEditing(d), onAct: (doc, action) => setActing({ doc, action }) };
  const viewed = viewing !== null ? q.data?.items.find((d) => d.id === viewing) ?? null : null;

  const columns: DataColumn<LegalDocument>[] = [
    { key: 'type', header: t('legal.docType'), value: (d) => d.typeCode, cell: (d) => (
      <span className="inline-flex min-w-[10rem] items-baseline gap-1"><span className="font-mono text-caption">{d.typeCode}</span> · {d.typeName}</span>
    ) },
    { key: 'no', header: t('legal.documentNo'), value: (d) => d.documentNo, cell: (d) => (
      <div className="min-w-[8rem]">
        <span className="font-medium text-ink">{d.documentNo}</span>
        {d.masked ? <div className="text-caption text-ink-muted">{t('legal.masked')}</div> : d.summary && <div className="line-clamp-2 text-caption text-ink-muted">{d.summary}</div>}
      </div>
    ) },
    { key: 'issuedBy', header: t('legal.issuedBy'), value: (d) => d.issuedBy },
    { key: 'issuedDate', header: t('legal.issuedDate'), numeric: true, value: (d) => d.issuedDate, cell: (d) => formatDate(d.issuedDate) },
    { key: 'expiry', header: t('legal.expiry'), numeric: true, value: (d) => d.expiryDate, cell: (d) => {
      const s = expiryState(d);
      return (
        <div className="flex flex-col items-end gap-0.5">
          <span className={s === 'expired' ? 'text-danger-fg' : s === 'soon' ? 'text-warning-fg' : undefined}>{formatDate(d.expiryDate)}</span>
          {d.daysToExpiry !== null && !d.isExpired && <span className="text-caption text-ink-muted">{t('legal.daysLeft', { count: d.daysToExpiry })}</span>}
          <ExpiryBadge doc={d} />
        </div>
      );
    } },
    { key: 'status', header: t('legal.status'), value: (d) => d.status, cell: (d) => <DocStatusBadge status={d.status} /> },
    { key: 'actions', header: <span className="sr-only">{t('legal.actionsColumn')}</span>, align: 'right', className: 'whitespace-nowrap',
      cell: (d) => <DocActions d={d} {...rowActions} /> },
  ];

  const statusLabel = status ? t(`legal.docStatuses.${status}`) : '';
  return (
    <>
      <PageHeader
        title={t('legal.documents')}
        description={t('legal.documentsIntro')}
        actions={
          <>
            {canRisk && (
              <Link to="/app/legal-risk" className="inline-flex items-center gap-1.5 rounded-md border border-line px-3 py-1.5 text-sm hover:bg-surface-2">
                <ShieldAlert className="h-4 w-4" aria-hidden />
                {t('legal.risk.open')}
              </Link>
            )}
            {canManage && projectId !== null && (
              <Button variant="primary" icon={<Plus className="h-4 w-4" aria-hidden />} onClick={() => setEditing('new')}>
                {t('legal.newDocument')}
              </Button>
            )}
          </>
        }
      />
      <Card padding="none">
        <div className="border-b border-line p-3">
          <FilterBar
            resultCount={q.data?.total}
            active={[
              ...(status ? [{ key: 'status', label: `${t('legal.status')}: ${statusLabel}`, onRemove: () => { setStatus(''); setPage(1); } }] : []),
              ...(expiring ? [{ key: 'expiring', label: t('legal.expiringSoon'), onRemove: () => { setExpiring(false); setPage(1); } }] : []),
            ]}
          >
            <Select label={t('legal.chooseProject')} hideLabel className="w-full sm:w-72" value={projectId === null ? '' : String(projectId)}
              onChange={(e) => { setProjectId(e.target.value ? Number(e.target.value) : null); setPage(1); setViewing(null); }}
              options={[{ value: '', label: t('legal.chooseProject') },
                ...(projects.data ?? []).map((p) => ({ value: String(p.id), label: `${p.projectCode} · ${p.projectName}` }))]} />
            <Select label={t('legal.status')} hideLabel className="w-full sm:w-48" value={status} onChange={(e) => { setStatus(e.target.value); setPage(1); }}
              options={[{ value: '', label: t('legal.allStatuses') }, ...STATUSES.map((s) => ({ value: s, label: t(`legal.docStatuses.${s}`) }))]} />
            <Checkbox label={t('legal.expiringSoon')} checked={expiring} onChange={(e) => { setExpiring(e.target.checked); setPage(1); }} />
          </FilterBar>
        </div>
        {projectId === null ? (
          <EmptyState icon={<Scale className="h-6 w-6" aria-hidden />} title={t('legal.chooseProjectHint')} />
        ) : !q.isPending && !q.isError && q.data.items.length === 0 ? (
          <EmptyState icon={<FileCheck2 className="h-6 w-6" aria-hidden />} title={t('legal.noDocuments')}
            action={canManage && <Button onClick={() => setEditing('new')}>{t('legal.newDocument')}</Button>} />
        ) : (
          <DataTable<LegalDocument> caption={t('legal.documents')} columns={columns} rows={q.data?.items ?? []} rowKey={(d) => d.id}
            loading={q.isPending} error={q.isError ? q.error : undefined} onRetry={() => void q.refetch()}
            onRowClick={(d) => setViewing(d.id)} rowLabel={(d) => t('legal.openDetail', { no: d.documentNo })} selectedKey={viewing} />
        )}
        {q.data && q.data.total > q.data.pageSize && (
          <Pagination className="border-t border-line px-3 py-2" page={page} pageSize={q.data.pageSize} total={q.data.total} onPageChange={setPage} />
        )}
      </Card>
      {viewed && <DocumentDetail doc={viewed} onClose={() => setViewing(null)} {...rowActions} />}
      {editing !== null && projectId !== null && <DocumentForm doc={editing === 'new' ? null : editing} projectId={projectId} onClose={() => setEditing(null)} />}
      {acting && <ActionDialog doc={acting.doc} action={acting.action} onClose={() => setActing(null)} />}
    </>
  );
}
