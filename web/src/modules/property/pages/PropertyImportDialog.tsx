import { CheckCircle2, Download, FileUp, XCircle } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, DataTable, Dialog, ErrorState, FormField, controlCls, cx, type DataColumn } from '../../../design-system';
import { canCommit, downloadImportTemplate, usePropertyImport, type PropertyImportRow } from '../importApi';
import { ProjectSelect } from '../components/ProjectSelect';

type ImportRow = PropertyImportRow;

/** ADR-103: "Nhập sản phẩm từ tệp" – check the file (nothing stored), then create every row at once. */
export function PropertyImportDialog({ defaultProjectId, onClose }: { defaultProjectId: number | null; onClose: () => void }) {
  const { t } = useTranslation();
  const [projectId, setProjectId] = useState(defaultProjectId ? String(defaultProjectId) : '');
  const [file, setFile] = useState<File | null>(null);
  const { preview, commit } = usePropertyImport();
  const result = preview.data;
  const reset = () => { preview.reset(); commit.reset(); };
  const columns: DataColumn<ImportRow>[] = [
    { key: 'line', header: t('adminGaps.importLine'), numeric: true, width: '4rem', cell: (r) => r.line },
    { key: 'code', header: t('property.code'), cell: (r) => <span className="num font-mono text-caption">{r.propertyCode ?? '–'}</span> },
    { key: 'sub', header: t('adminGaps.importSubdivision'), cell: (r) => r.subdivisionCode ?? '–' },
    { key: 'type', header: t('property.type'), cell: (r) => r.typeCode ?? '–' },
    { key: 'floor', header: t('property.floor'), cell: (r) => r.floorNo ?? '–' },
    {
      key: 'result', header: t('adminGaps.importResult'),
      cell: (r) => r.errors.length
        ? <span className="inline-flex items-start gap-1 text-danger-fg"><XCircle className="mt-0.5 h-3.5 w-3.5 shrink-0" aria-hidden />{r.errors.join(' ')}</span>
        : <span className="inline-flex items-center gap-1 text-success-fg"><CheckCircle2 className="h-3.5 w-3.5 shrink-0" aria-hidden />{t('adminGaps.importRowOk')}</span>,
    },
  ];
  return (
    <Dialog open size="wide" title={t('adminGaps.importTitle')} onClose={onClose}>
      <div className="grid gap-4 text-sm">
        <p className="text-ink-muted">{t('adminGaps.importHint')}</p>
        <div className="flex flex-wrap items-end gap-2">
          <ProjectSelect value={projectId} onChange={(v) => { setProjectId(v); reset(); }} className="w-full sm:w-72" />
          <FormField label={t('adminGaps.importFile')} hideLabel className="w-full sm:w-auto">
            {(a) => (
              <input {...a} type="file" accept=".xlsx,.csv" onChange={(e) => { setFile(e.target.files?.[0] ?? null); reset(); }}
                className={cx(controlCls, 'file:mr-3 file:rounded-sm file:border-0 file:bg-surface-2 file:px-2 file:py-0.5 file:text-caption file:font-medium file:text-ink')} />
            )}
          </FormField>
          <Button icon={<Download className="h-4 w-4" aria-hidden />} onClick={() => void downloadImportTemplate()}>{t('adminGaps.importTemplate')}</Button>
          <Button variant="primary" icon={<FileUp className="h-4 w-4" aria-hidden />} disabled={!projectId || !file} loading={preview.isPending}
            onClick={() => file && preview.mutate({ projectId: Number(projectId), file })}>{t('adminGaps.importCheck')}</Button>
        </div>
        {preview.isError && <ErrorState error={preview.error} />}
        {result && (
          <>
            {result.fileErrors.map((e) => <p key={e} role="alert" className="rounded-md border border-danger/20 bg-danger-soft p-2 text-danger-fg">{e}</p>)}
            {result.fileErrors.length === 0 && (
              <p className={result.errorRows > 0 ? 'font-medium text-danger-fg' : 'font-medium text-success-fg'}>
                {t('adminGaps.importSummary', { total: result.totalRows, valid: result.validRows, errors: result.errorRows })}
              </p>
            )}
            {result.rows.length > 0 && (
              <div className="rounded-lg border border-line">
                <DataTable caption={t('adminGaps.importTitle')} columns={columns} rows={result.rows} rowKey={(r) => r.line} density="compact" maxHeight="20rem" />
              </div>
            )}
          </>
        )}
        {commit.isError && <ErrorState error={commit.error} />}
        {commit.data ? (
          <p role="status" className="inline-flex items-center gap-2 font-medium text-success-fg">
            <CheckCircle2 className="h-4 w-4" aria-hidden />
            {t('adminGaps.importDone', { count: commit.data.createdIds.length })}
          </p>
        ) : (
          <div className="flex justify-end border-t border-line pt-3">
            <Button variant="primary" disabled={!canCommit(result) || !file} loading={commit.isPending}
              onClick={() => file && commit.mutate({ projectId: Number(projectId), file })}>{t('adminGaps.importCommit')}</Button>
          </div>
        )}
      </div>
    </Dialog>
  );
}
