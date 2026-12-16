import { BadgeCheck, Ban, Pencil, Plus } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Dialog, EmptyState, ErrorState, Field, Loading, PageHeader, cx } from '../../../design-system';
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

const select = 'rounded-md border border-line-strong bg-surface px-2 py-1.5 text-sm';
const STATUSES = ['DRAFT', 'VERIFIED', 'EXPIRED', 'SUPERSEDED', 'REVOKED'] as const;

function DocumentForm({ doc, projectId, onClose }: { doc: LegalDocument | null; projectId: number; onClose: () => void }) {
  const { t } = useTranslation();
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
      { onSuccess: onClose },
    );
  }

  return (
    <Dialog open title={doc ? t('legal.editDocument') : t('legal.newDocument')} onClose={onClose}>
      <form
        className="flex flex-col gap-3"
        onSubmit={(e) => {
          e.preventDefault();
          if (!invalid) void submit();
        }}
      >
        <label className="flex flex-col gap-1 text-sm font-medium">
          {t('legal.docType')}
          <select className={select} value={f.typeId} onChange={set('typeId')} required>
            <option value="">{t('legal.chooseDocType')}</option>
            {types.data
              ?.filter((x) => x.status === 'ACTIVE')
              .map((x) => (
                <option key={x.id} value={x.id}>
                  {x.typeCode} · {x.typeName}
                </option>
              ))}
          </select>
        </label>
        <label className="flex flex-col gap-1 text-sm font-medium">
          {t('legal.subdivision')}
          <select className={select} value={f.subdivisionId} onChange={set('subdivisionId')}>
            <option value="">{t('legal.wholeProject')}</option>
            {subdivisions.data?.map((s) => (
              <option key={s.id} value={s.id}>
                {s.subdivisionCode} · {s.subdivisionName}
              </option>
            ))}
          </select>
        </label>
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label={t('legal.documentNo')} required maxLength={100} value={f.documentNo} onChange={set('documentNo')} />
          <Field label={t('legal.issuedBy')} required maxLength={300} value={f.issuedBy} onChange={set('issuedBy')} />
          <Field label={t('legal.issuedDate')} type="date" required value={f.issuedDate} onChange={set('issuedDate')} />
          <Field label={t('legal.effectiveFrom')} type="date" value={f.effectiveFrom} onChange={set('effectiveFrom')} />
          <Field label={t('legal.expiry')} type="date" required={type?.hasExpiry === true} value={f.expiryDate} onChange={set('expiryDate')} />
        </div>
        <Field label={t('legal.summary')} maxLength={2000} value={f.summary} onChange={set('summary')} />
        <label className="flex flex-col gap-1 text-sm font-medium">
          {t('legal.file')}
          <input type="file" className="text-sm" onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
          {doc?.documentId && !file && <span className="text-xs text-ink-muted">{t('legal.fileAttached')}</span>}
        </label>
        {file && (
          <label className="flex items-center gap-2 text-sm">
            <input type="checkbox" checked={f.confidential} onChange={(e) => setF({ ...f, confidential: e.target.checked })} />
            {t('legal.confidentialFile')}
          </label>
        )}
        {uploadError !== null && <ErrorState error={uploadError} />}
        {save.isError && <ErrorState error={save.error} />}
        <div className="flex justify-end gap-2">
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
          m.mutate({ id: doc.id, action, reason: reason.trim() || undefined, rowVersion: doc.rowVersion }, { onSuccess: onClose });
        }}
      >
        <p className="text-sm text-ink-muted">{t(`legal.actionHints.${action}`)}</p>
        <Field label={t('legal.reason')} required={needsReason} maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} />
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>
            {t('app.cancel')}
          </Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={needsReason && !reason.trim()}>
            {t('app.confirm')}
          </Button>
        </div>
      </form>
    </Dialog>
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
  const projects = useProjectOptions();
  const canManage = useCan('lgl.document.manage');
  const canVerify = useCan('lgl.document.verify');
  const q = useLegalDocuments(
    { projectId: projectId ?? undefined, status: status || undefined, expiringWithinDays: expiring ? 60 : undefined, page, pageSize: 50 },
    projectId !== null,
  );
  const pages = q.data ? Math.max(1, Math.ceil(q.data.total / q.data.pageSize)) : 1;

  return (
    <>
      <PageHeader
        title={t('legal.documents')}
        actions={
          canManage &&
          projectId !== null && (
            <Button variant="primary" onClick={() => setEditing('new')}>
              <Plus className="h-4 w-4" aria-hidden />
              {t('legal.newDocument')}
            </Button>
          )
        }
      />
      <div className="mb-3 flex flex-wrap items-center gap-2">
        <select
          className={select}
          aria-label={t('legal.chooseProject')}
          value={projectId ?? ''}
          onChange={(e) => {
            setProjectId(e.target.value ? Number(e.target.value) : null);
            setPage(1);
          }}
        >
          <option value="">{t('legal.chooseProject')}</option>
          {projects.data?.map((p) => (
            <option key={p.id} value={p.id}>
              {p.projectCode} · {p.projectName}
            </option>
          ))}
        </select>
        <select className={select} aria-label={t('legal.status')} value={status} onChange={(e) => { setStatus(e.target.value); setPage(1); }}>
          <option value="">{t('legal.allStatuses')}</option>
          {STATUSES.map((s) => (
            <option key={s} value={s}>
              {t(`legal.docStatuses.${s}`)}
            </option>
          ))}
        </select>
        <label className="flex items-center gap-2 text-sm">
          <input type="checkbox" checked={expiring} onChange={(e) => { setExpiring(e.target.checked); setPage(1); }} />
          {t('legal.expiringSoon')}
        </label>
      </div>
      {projectId === null ? (
        <EmptyState>{t('legal.chooseProjectHint')}</EmptyState>
      ) : q.isPending ? (
        <Loading />
      ) : q.isError ? (
        <ErrorState error={q.error} onRetry={() => void q.refetch()} />
      ) : q.data.items.length === 0 ? (
        <EmptyState>{t('legal.noDocuments')}</EmptyState>
      ) : (
        <>
          <div className="overflow-x-auto rounded-lg border border-line bg-surface">
            <table className="w-full text-sm">
              <thead className="bg-surface-2 text-left text-ink-muted">
                <tr>
                  <th className="px-3 py-2 font-medium">{t('legal.docType')}</th>
                  <th className="px-3 py-2 font-medium">{t('legal.documentNo')}</th>
                  <th className="px-3 py-2 font-medium">{t('legal.issuedBy')}</th>
                  <th className="px-3 py-2 font-medium">{t('legal.issuedDate')}</th>
                  <th className="px-3 py-2 font-medium">{t('legal.expiry')}</th>
                  <th className="px-3 py-2 font-medium">{t('legal.status')}</th>
                  <th className="px-3 py-2" />
                </tr>
              </thead>
              <tbody>
                {q.data.items.map((d) => (
                  <tr key={d.id} className="border-t border-line align-top">
                    <td className="px-3 py-2">
                      <span className="font-mono text-xs">{d.typeCode}</span> · {d.typeName}
                    </td>
                    <td className="px-3 py-2">
                      {d.documentNo}
                      {d.masked ? (
                        <div className="text-xs text-ink-muted">{t('legal.masked')}</div>
                      ) : (
                        d.summary && <div className="text-xs text-ink-muted">{d.summary}</div>
                      )}
                    </td>
                    <td className="px-3 py-2">{d.issuedBy}</td>
                    <td className="px-3 py-2 tabular-nums">{formatDate(d.issuedDate)}</td>
                    <td className={cx('px-3 py-2 tabular-nums', d.isExpired && 'text-danger-fg', !d.isExpired && d.daysToExpiry !== null && d.daysToExpiry <= 30 && 'text-warning-fg')}>
                      {formatDate(d.expiryDate)}
                      {d.daysToExpiry !== null && !d.isExpired && <div className="text-xs">{t('legal.daysLeft', { count: d.daysToExpiry })}</div>}
                    </td>
                    <td className="px-3 py-2">{t(`legal.docStatuses.${d.status}`)}</td>
                    <td className="whitespace-nowrap px-3 py-2 text-right">
                      {canManage && d.status === 'DRAFT' && (
                        <Button onClick={() => setEditing(d)} aria-label={t('legal.editDocument')}>
                          <Pencil className="h-4 w-4" aria-hidden />
                        </Button>
                      )}
                      {canVerify && d.status === 'DRAFT' && (
                        <Button className="ml-2" variant="primary" onClick={() => setActing({ doc: d, action: 'verify' })}>
                          <BadgeCheck className="h-4 w-4" aria-hidden />
                          {t('legal.actions.verify')}
                        </Button>
                      )}
                      {canVerify && (d.status === 'VERIFIED' || d.status === 'EXPIRED') && (
                        <Button className="ml-2" onClick={() => setActing({ doc: d, action: 'revoke' })}>
                          <Ban className="h-4 w-4" aria-hidden />
                          {t('legal.actions.revoke')}
                        </Button>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          {pages > 1 && (
            <div className="mt-3 flex items-center justify-end gap-2 text-sm">
              <Button disabled={page <= 1} onClick={() => setPage(page - 1)}>
                ‹
              </Button>
              <span>
                {page}/{pages}
              </span>
              <Button disabled={page >= pages} onClick={() => setPage(page + 1)}>
                ›
              </Button>
            </div>
          )}
        </>
      )}
      {editing !== null && projectId !== null && <DocumentForm doc={editing === 'new' ? null : editing} projectId={projectId} onClose={() => setEditing(null)} />}
      {acting && <ActionDialog doc={acting.doc} action={acting.action} onClose={() => setActing(null)} />}
    </>
  );
}
