import { Download, FileText } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, ErrorState, Loading } from '../design-system';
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
        <Button variant="primary" loading={gen.isPending} onClick={() => gen.mutate({ documentType, recordId }, {
          onSuccess: (d) => open(d.documentId, d.documentVersionNo),
        })}>
          <FileText className="h-4 w-4" aria-hidden /> {t('docgen.generate')}
        </Button>
      )}>
      {/* nothing generated yet: one quiet line with the hint as its tooltip, not a hint paragraph above a large empty box */}
      {!(canView && q.data?.length === 0) && <p className="mb-2 text-xs text-ink-muted">{t('docgen.card.hint')}</p>}
      {gen.isError && <div className="mb-2"><ErrorState error={gen.error} /></div>}
      {openError !== null && <div className="mb-2"><ErrorState error={openError} /></div>}
      {!canView ? null : q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : q.data.length === 0 ? (
        <p className="flex items-center gap-2 text-sm text-ink-muted" title={t('docgen.card.hint')}>
          <FileText className="h-4 w-4 shrink-0 text-ink-subtle" aria-hidden />{t('docgen.card.empty')}</p>
      ) : (
        <ul className="text-sm">
          {withLatestFlag(q.data).map((d) => (
            <li key={d.id} className="flex flex-wrap items-center gap-2 border-t border-line py-1 first:border-t-0">
              <span className="font-mono">{d.fileName}</span>
              <span>{t('docgen.card.version', { version: d.documentVersionNo })}</span>
              {d.latest && <span className="rounded bg-surface-2 px-1 text-xs">{t('docgen.card.latest')}</span>}
              {d.containsPii && <span className="rounded bg-warning-soft px-1 text-xs">{t('docgen.card.pii')}</span>}
              <span className="text-xs text-ink-muted">
                {t('docgen.card.template', { code: d.templateCode, version: d.templateVersionNo })} · {formatDateTime(d.createdAt)} · {who(d.createdBy)}
                {' '}· <span title={d.dataSha256}>{t('docgen.card.dataHash')} {shortHash(d.dataSha256)}</span>
              </span>
              <Button className="ml-auto" onClick={() => open(d.documentId, d.documentVersionNo)} aria-label={t('docgen.download')}>
                <Download className="h-4 w-4" aria-hidden /> {t('docgen.download')}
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
      <Button loading={gen.isPending} title={t(`docgen.type.${documentType}`)} onClick={() => {
        setOpenError(null);
        gen.mutate({ documentType, recordId }, { onSuccess: (d) => openGeneratedDocument(d.documentId, d.documentVersionNo).catch(setOpenError) });
      }}>
        <FileText className="h-4 w-4" aria-hidden /> {t('docgen.generateShort')}
      </Button>
      {error !== null && error !== undefined && <ErrorState error={error} />}
    </span>
  );
}
