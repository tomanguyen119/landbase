import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Dialog, ErrorState } from '../../../design-system';
import { useProjectOptions } from '../api';
import { canCommit, downloadImportTemplate, usePropertyImport } from '../importApi';

const select = 'rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm';

/** ADR-103: "Nhập sản phẩm từ tệp" – check the file (nothing stored), then create every row at once. */
export function PropertyImportDialog({ defaultProjectId, onClose }: { defaultProjectId: number | null; onClose: () => void }) {
  const { t } = useTranslation();
  const projects = useProjectOptions();
  const [projectId, setProjectId] = useState(defaultProjectId ? String(defaultProjectId) : '');
  const [file, setFile] = useState<File | null>(null);
  const { preview, commit } = usePropertyImport();
  const result = preview.data;
  const reset = () => { preview.reset(); commit.reset(); };
  return (
    <Dialog open size="wide" title={t('adminGaps.importTitle')} onClose={onClose}>
      <div className="grid gap-3 text-sm">
        <p className="text-ink-muted">{t('adminGaps.importHint')}</p>
        <div className="flex flex-wrap items-end gap-2">
          <select className={select} aria-label={t('property.chooseProject')} value={projectId} onChange={(e) => { setProjectId(e.target.value); reset(); }}>
            <option value="">{t('property.chooseProject')}</option>
            {projects.data?.map((p) => <option key={p.id} value={p.id}>{p.projectCode} · {p.projectName}</option>)}
          </select>
          <input type="file" accept=".xlsx,.csv" aria-label={t('adminGaps.importFile')} onChange={(e) => { setFile(e.target.files?.[0] ?? null); reset(); }} />
          <Button onClick={() => void downloadImportTemplate()}>{t('adminGaps.importTemplate')}</Button>
          <Button variant="primary" disabled={!projectId || !file} loading={preview.isPending}
            onClick={() => file && preview.mutate({ projectId: Number(projectId), file })}>{t('adminGaps.importCheck')}</Button>
        </div>
        {preview.isError && <ErrorState error={preview.error} />}
        {result && (
          <>
            {result.fileErrors.map((e) => <p key={e} className="text-danger">{e}</p>)}
            {result.fileErrors.length === 0 && (
              <p>{t('adminGaps.importSummary', { total: result.totalRows, valid: result.validRows, errors: result.errorRows })}</p>
            )}
            {result.rows.length > 0 && (
              <div className="max-h-80 overflow-auto rounded border border-line">
                <table className="w-full">
                  <thead className="bg-surface-2 text-left text-ink-muted"><tr>
                    <th className="px-2 py-1">{t('adminGaps.importLine')}</th><th className="px-2 py-1">{t('property.code')}</th>
                    <th className="px-2 py-1">{t('adminGaps.importSubdivision')}</th><th className="px-2 py-1">{t('property.type')}</th>
                    <th className="px-2 py-1">{t('property.floor')}</th><th className="px-2 py-1">{t('adminGaps.importResult')}</th></tr></thead>
                  <tbody>{result.rows.map((r) => (
                    <tr key={r.line} className="border-t border-line align-top">
                      <td className="px-2 py-1">{r.line}</td><td className="px-2 py-1 font-mono">{r.propertyCode ?? '–'}</td>
                      <td className="px-2 py-1">{r.subdivisionCode ?? '–'}</td><td className="px-2 py-1">{r.typeCode ?? '–'}</td><td className="px-2 py-1">{r.floorNo ?? '–'}</td>
                      <td className={r.errors.length ? 'px-2 py-1 text-danger' : 'px-2 py-1 text-success'}>{r.errors.length ? r.errors.join(' ') : t('adminGaps.importRowOk')}</td>
                    </tr>))}</tbody>
                </table>
              </div>
            )}
          </>
        )}
        {commit.isError && <ErrorState error={commit.error} />}
        {commit.data ? (
          <p className="text-success">{t('adminGaps.importDone', { count: commit.data.createdIds.length })}</p>
        ) : (
          <div><Button variant="primary" disabled={!canCommit(result) || !file} loading={commit.isPending}
            onClick={() => file && commit.mutate({ projectId: Number(projectId), file })}>{t('adminGaps.importCommit')}</Button></div>
        )}
      </div>
    </Dialog>
  );
}
