import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Dialog, ErrorState, Field, Loading } from '../../../design-system';
import { GENERATED_DOCUMENT_TYPES, type GeneratedDocumentType } from '../../../domain-ui/documentGeneration';
import { type ContractTemplate, SALE_KINDS, previewTemplate, useDocumentFields, useUploadMergeTemplate } from '../api';
import { RECORD_HINT_KEY, fieldRows, templateFileProblem } from '../docgenLogic';
import { businessToday, inputCls, useWorkingLegalEntity } from './shared';
import { ContractPicker, SalesTransactionPicker } from '../../../platform/pickers';
import { DateField } from '../../../design-system/DateInput';

/**
 * Upload of a .docx merge template (ADR-085). The server lists unknown fields, refuses sensitive custom fields, macro-enabled files and files
 * over 5 MB; the template is a draft until approved through DOC_TEMPLATE by someone other than the uploader.
 */
export function MergeTemplateDialog({ onClose }: { onClose: () => void }) {
  const { t } = useTranslation();
  const le = useWorkingLegalEntity();
  const m = useUploadMergeTemplate();
  const [f, setF] = useState({ code: '', name: '', type: 'SALE_CONTRACT' as GeneratedDocumentType, kind: 'SALE_APARTMENT', from: businessToday(), to: '' });
  const [handwriting, setHandwriting] = useState(false);
  const [file, setFile] = useState<File | null>(null);
  const set = (k: keyof typeof f) => (e: { target: { value: string } }) => setF({ ...f, [k]: e.target.value });
  const problem = templateFileProblem(file);
  const invalid = !le || !f.code.trim() || !f.name.trim() || problem !== null;
  return (
    <Dialog open title={t('docgen.upload.title')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        if (invalid || !file || !le) return;
        m.mutate({ legalEntityId: le, templateCode: f.code.trim(), templateName: f.name.trim(), documentType: f.type,
          contractKind: f.type === 'SALE_CONTRACT' ? f.kind : undefined, effectiveFrom: f.from, effectiveTo: f.to || undefined, file,
          allowHandwriting: f.type === 'HANDOVER_MINUTES' && handwriting }, { onSuccess: onClose });
      }}>
        {!le && <p className="text-sm text-warning">{t('ctr.chooseLegalEntity')}</p>}
        <Field label={t('ctr.template.code')} value={f.code} onChange={set('code')} maxLength={50} required />
        <Field label={t('ctr.template.name')} value={f.name} onChange={set('name')} maxLength={255} required />
        <label className="flex flex-col gap-1 text-sm">
          <span className="font-medium">{t('docgen.upload.type')}</span>
          <select className={inputCls} value={f.type} onChange={set('type')}>
            {GENERATED_DOCUMENT_TYPES.map((x) => <option key={x} value={x}>{t(`docgen.type.${x}`)}</option>)}
          </select>
        </label>
        {f.type === 'SALE_CONTRACT' && (
          <label className="flex flex-col gap-1 text-sm">
            <span className="font-medium">{t('ctr.template.kind')}</span>
            <select className={inputCls} value={f.kind} onChange={set('kind')}>
              {SALE_KINDS.map((k) => <option key={k} value={k}>{t(`ctr.kind.${k}`)}</option>)}
            </select>
          </label>
        )}
        {f.type === 'HANDOVER_MINUTES' && (
          <label className="flex items-center gap-1 text-sm"><input type="checkbox" checked={handwriting} onChange={(e) => setHandwriting(e.target.checked)} />
            {t('docgen.upload.allowHandwriting')}</label>
        )}
        <DateField label={t('ctr.template.effectiveFrom')} value={f.from} onChange={set('from')} required />
        <DateField label={t('ctr.template.effectiveTo')} value={f.to} onChange={set('to')} />
        <label className="flex flex-col gap-1 text-sm">
          <span className="font-medium">{t('docgen.upload.file')}</span>
          <input type="file" accept=".docx,application/vnd.openxmlformats-officedocument.wordprocessingml.document" className="text-sm"
            onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
        </label>
        {problem && problem !== 'none' && <p className="text-sm text-danger">{t(`docgen.upload.problem.${problem}`)}</p>}
        <p className="text-xs text-ink-muted">{t('docgen.upload.hint', { example: '{{buyer.fullName}}', blockOpen: '{{#installments}}', blockClose: '{{/installments}}' })}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={invalid}>{t('docgen.upload.save')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

/** The field reference of a document type: the tokens to type in Word, by group, searchable. */
export function FieldReferenceDialog({ onClose, initialType }: { onClose: () => void; initialType?: GeneratedDocumentType }) {
  const { t } = useTranslation();
  const [type, setType] = useState<GeneratedDocumentType>(initialType ?? 'SALE_CONTRACT');
  const [query, setQuery] = useState('');
  const q = useDocumentFields(type);
  const rows = q.data ? fieldRows(q.data, query) : [];
  let lastGroup = '';
  return (
    <Dialog open title={t('docgen.fields.title')} onClose={onClose}>
      <div className="flex flex-col gap-3">
        <div className="flex flex-wrap gap-2">
          <select aria-label={t('docgen.upload.type')} className={inputCls} value={type} onChange={(e) => setType(e.target.value as GeneratedDocumentType)}>
            {GENERATED_DOCUMENT_TYPES.map((x) => <option key={x} value={x}>{t(`docgen.type.${x}`)}</option>)}
          </select>
          <input aria-label={t('docgen.fields.search')} placeholder={t('docgen.fields.search')} className={inputCls} value={query}
            onChange={(e) => setQuery(e.target.value)} />
        </div>
        <p className="text-xs text-ink-muted">{t('docgen.fields.hint')}</p>
        {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} /> : (
          <div className="max-h-[60vh] overflow-y-auto">
            <table className="w-full text-sm">
              <tbody>
                {rows.flatMap((r) => {
                  const header = r.group !== lastGroup ? (
                    <tr key={`g-${r.group}`}><th colSpan={3} className="bg-surface-2 px-2 py-1 text-left font-medium">{r.group}</th></tr>
                  ) : null;
                  lastGroup = r.group;
                  return [header, (
                    <tr key={`${r.group}-${r.token}`} className="border-t border-line">
                      <td className="px-2 py-1 font-mono text-xs">{r.token}</td>
                      <td className="px-2 py-1">{r.label}</td>
                      <td className="px-2 py-1 text-xs text-ink-muted">
                        {t(`docgen.kind.${r.kind}`)}{r.pii && <span className="ml-1 rounded bg-warning-soft px-1">{t('docgen.card.pii')}</span>}
                      </td>
                    </tr>
                  )];
                })}
              </tbody>
            </table>
          </div>
        )}
        <div className="flex justify-end"><Button onClick={onClose}>{t('app.close')}</Button></div>
      </div>
    </Dialog>
  );
}

/** Preview with the data of a chosen record: the merged file is downloaded, nothing is stored. */
export function PreviewDialog({ template, onClose }: { template: ContractTemplate; onClose: () => void }) {
  const { t } = useTranslation();
  const [recordId, setRecordId] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const id = Number(recordId);
  const valid = Number.isInteger(id) && id > 0;
  return (
    <Dialog open title={t('docgen.preview.title', { code: template.templateCode, version: template.versionNo })} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={async (e) => {
        e.preventDefault();
        if (!valid) return;
        setBusy(true);
        setError(null);
        try {
          const { blob, fileName } = await previewTemplate(template.id, id);
          const url = URL.createObjectURL(blob);
          const a = document.createElement('a');
          a.href = url;
          a.download = fileName;
          a.click();
          setTimeout(() => URL.revokeObjectURL(url), 10_000);
        } catch (err) {
          setError(err);
        } finally {
          setBusy(false);
        }
      }}>
        {/* ADR-105: contracts and deals are searched by number; the other record kinds have no search list yet and keep the id box. */}
        {(template.documentType ?? 'SALE_CONTRACT') === 'SALE_CONTRACT' ? (
          <ContractPicker label={t('pickers.label.contract')} value={valid ? id : null} onChange={(v) => setRecordId(v === null ? '' : String(v))} required />
        ) : template.documentType === 'DEPOSIT_AGREEMENT' ? (
          <SalesTransactionPicker label={t('pickers.label.transaction')} value={valid ? id : null} onChange={(v) => setRecordId(v === null ? '' : String(v))} required />
        ) : (
          <>
            <Field label={t('docgen.preview.recordId')} inputMode="numeric" value={recordId} onChange={(e) => setRecordId(e.target.value.replace(/\D/g, ''))} required />
            <p className="text-xs text-ink-muted">{t(RECORD_HINT_KEY[template.documentType!] ?? 'docgen.record.SALE_CONTRACT')}</p>
          </>
        )}
        <p className="text-xs text-ink-muted">{t('docgen.preview.hint')}</p>
        {error !== null && <ErrorState error={error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.close')}</Button>
          <Button type="submit" variant="primary" loading={busy} disabled={!valid}>{t('docgen.preview.run')}</Button>
        </div>
      </form>
    </Dialog>
  );
}
