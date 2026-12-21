import { Download, FileText } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Badge, Button, Card, ErrorState, Loading } from '../design-system';
import { formatDateTime } from '../platform/format';
import { useCan } from '../platform/permissions/useCan';
import { useUserLabel } from './UserPicker';
import {
  type GeneratedDocumentType, openGeneratedDocument, shortHash, useGenerateDocument, useGeneratedDocuments, withLatestFlag,
} from './documentGeneration';

/**
 * "Tạo tài liệu" for one record (ADR-085): generates the .docx from the approved template of the type and lists what was generated, with
 * download. Generating changes no status of the record. Renders nothing without doc.document.view or doc.document.generate.
 */
export function GeneratedDocumentsCard({ documentType, recordId, className }: { documentType: GeneratedDocumentType; recordId: number; className?: string }) {
  const { t } = useTranslation();
  const canView = useCan('doc.document.view');
  const canGenerate = useCan('doc.document.generate');
  const q = useGeneratedDocuments(documentType, recordId, canView);
  const who = useUserLabel((q.data ?? []).map((d) => d.createdBy));
  const gen = useGenerateDocument();
  const [openError, setOpenError] = useState<unknown>(null);
  if (!canView && !canGenerate) return null;
  const open = (documentId: number, versionNo: number) => {
    setOpenError(null);
    openGeneratedDocument(documentId, versionNo).catch(setOpenError);
  };
  return (
    <Card className={className} title={t('docgen.card.title', { type: t(`docgen.type.${documentType}`) })}
      actions={canGenerate && (
        <Button variant="primary" size="sm" icon={<FileText className="h-4 w-4" aria-hidden />} loading={gen.isPending}
          onClick={() => gen.mutate({ documentType, recordId }, { onSuccess: (d) => open(d.documentId, d.documentVersionNo) })}>
          {t('docgen.generate')}
        </Button>
      )}>
      {/* nothing generated yet: one quiet line with the hint as its tooltip, not a hint paragraph above a large empty box (ui-polish) */}
      {!(canView && q.data?.length === 0) && <p className="mb-3 text-caption text-ink-muted">{t('docgen.card.hint')}</p>}
      {gen.isError && <div className="mb-2"><ErrorState error={gen.error} /></div>}
      {openError !== null && <div className="mb-2"><ErrorState error={openError} /></div>}
      {!canView ? null : q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : q.data.length === 0 ? (
        <p className="flex items-center gap-2 text-sm text-ink-muted" title={t('docgen.card.hint')}>
          <FileText className="h-4 w-4 shrink-0 text-ink-subtle" aria-hidden />{t('docgen.card.empty')}</p>
      ) : (
        <ul className="divide-y divide-line text-sm">
          {withLatestFlag(q.data).map((d) => (
            <li key={d.id} className="flex flex-wrap items-center gap-x-3 gap-y-1 py-2 first:pt-0 last:pb-0">
              <span aria-hidden className="inline-flex h-8 w-8 shrink-0 items-center justify-center rounded-md bg-primary-soft text-primary-dark">
                <FileText className="h-4 w-4" />
              </span>
              <div className="min-w-0 flex-1">
                <div className="flex flex-wrap items-center gap-2">
                  <span className="break-all font-mono text-caption text-ink">{d.fileName}</span>
                  <span className="text-caption text-ink-muted">{t('docgen.card.version', { version: d.documentVersionNo })}</span>
                  {d.latest && <Badge size="sm" tone="primary">{t('docgen.card.latest')}</Badge>}
                  {d.containsPii && <Badge size="sm" tone="warning">{t('docgen.card.pii')}</Badge>}
                </div>
                <div className="text-caption text-ink-muted">
                  {t('docgen.card.template', { code: d.templateCode, version: d.templateVersionNo })} · <span className="num">{formatDateTime(d.createdAt)}</span> · {who(d.createdBy)}
                  {' '}· <span title={d.dataSha256}>{t('docgen.card.dataHash')} <span className="font-mono">{shortHash(d.dataSha256)}</span></span>
                </div>
              </div>
              <Button size="sm" icon={<Download className="h-4 w-4" aria-hidden />} onClick={() => open(d.documentId, d.documentVersionNo)} aria-label={t('docgen.download')}>
                {t('docgen.download')}
              </Button>
            </li>
          ))}
        </ul>
      )}
    </Card>
  );
}

/** Compact "Tạo tài liệu" button for a row (installments): generates and opens the file. */
export function GenerateDocumentButton({ documentType, recordId }: { documentType: GeneratedDocumentType; recordId: number }) {
  const { t } = useTranslation();
  const canGenerate = useCan('doc.document.generate');
  const gen = useGenerateDocument();
  const [openError, setOpenError] = useState<unknown>(null);
  if (!canGenerate) return null;
  const error = gen.error ?? openError;
  return (
    <span className="inline-flex flex-col items-end gap-1">
      <Button size="sm" icon={<FileText className="h-4 w-4" aria-hidden />} loading={gen.isPending} title={t(`docgen.type.${documentType}`)} onClick={() => {
        setOpenError(null);
        gen.mutate({ documentType, recordId }, { onSuccess: (d) => openGeneratedDocument(d.documentId, d.documentVersionNo).catch(setOpenError) });
      }}>
        {t('docgen.generateShort')}
      </Button>
      {error !== null && error !== undefined && <ErrorState error={error} />}
    </span>
  );
}
