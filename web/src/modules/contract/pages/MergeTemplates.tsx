import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Badge, Button, Checkbox, DatePicker, Dialog, ErrorState, Input, Loading, Select, useToast } from '../../../design-system';
import { GENERATED_DOCUMENT_TYPES, type GeneratedDocumentType } from '../../../domain-ui/documentGeneration';
import { type ContractTemplate, SALE_KINDS, previewTemplate, useDocumentFields, useUploadMergeTemplate } from '../api';
import { RECORD_HINT_KEY, fieldRows, templateFileProblem } from '../docgenLogic';
import { businessToday, fileInputCls, useWorkingLegalEntity } from './shared';
import { ContractPicker, SalesTransactionPicker } from '../../../platform/pickers';

/**
 * Upload of a .docx merge template (ADR-085). The server lists unknown fields, refuses sensitive custom fields, macro-enabled files and files
 * over 5 MB; the template is a draft until approved through DOC_TEMPLATE by someone other than the uploader.
 */
export function MergeTemplateDialog({ onClose }: { onClose: () => void }) {
  const { t } = useTranslation();
  const le = useWorkingLegalEntity();
  const toast = useToast();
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
          allowHandwriting: f.type === 'HANDOVER_MINUTES' && handwriting }, {
          onSuccess: () => { toast.show({ tone: 'success', title: t('ctr.template.saved', { code: f.code.trim() }) }); onClose(); },
        });
      }}>
        {!le && <p className="text-sm text-warning-fg">{t('ctr.chooseLegalEntity')}</p>}
        <Input label={t('ctr.template.code')} value={f.code} onChange={set('code')} maxLength={50} required />
        <Input label={t('ctr.template.name')} value={f.name} onChange={set('name')} maxLength={255} required />
        <Select label={t('docgen.upload.type')} value={f.type} onChange={set('type')}
          options={GENERATED_DOCUMENT_TYPES.map((x) => ({ value: x, label: t(`docgen.type.${x}`) }))} />
        {f.type === 'SALE_CONTRACT' && (
          <Select label={t('ctr.template.kind')} value={f.kind} onChange={set('kind')} options={SALE_KINDS.map((k) => ({ value: k, label: t(`ctr.kind.${k}`) }))} />
        )}
        {f.type === 'HANDOVER_MINUTES' && (
          <Checkbox label={t('docgen.upload.allowHandwriting')} checked={handwriting} onChange={(e) => setHandwriting(e.target.checked)} />
        )}
        <div className="grid gap-3 sm:grid-cols-2">
          <DatePicker label={t('ctr.template.effectiveFrom')} value={f.from} onChange={(v) => setF({ ...f, from: v })} required />
          <DatePicker label={t('ctr.template.effectiveTo')} value={f.to} onChange={(v) => setF({ ...f, to: v })} />
        </div>
        <label className="flex flex-col gap-1 text-sm">
          <span className="font-medium text-ink">{t('docgen.upload.file')}</span>
          <input type="file" accept=".docx,application/vnd.openxmlformats-officedocument.wordprocessingml.document" className={fileInputCls}
            onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
        </label>
        {problem && problem !== 'none' && <p className="text-sm text-danger-fg">{t(`docgen.upload.problem.${problem}`)}</p>}
        <p className="text-caption text-ink-muted">{t('docgen.upload.hint', { example: '{{buyer.fullName}}', blockOpen: '{{#installments}}', blockClose: '{{/installments}}' })}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2">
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
    <Dialog open size="lg" title={t('docgen.fields.title')} onClose={onClose}>
      <div className="flex flex-col gap-3">
        <div className="grid gap-2 sm:grid-cols-2">
          <Select label={t('docgen.upload.type')} hideLabel value={type} onChange={(e) => setType(e.target.value as GeneratedDocumentType)}
            options={GENERATED_DOCUMENT_TYPES.map((x) => ({ value: x, label: t(`docgen.type.${x}`) }))} />
          <Input label={t('docgen.fields.search')} hideLabel placeholder={t('docgen.fields.search')} value={query} onChange={(e) => setQuery(e.target.value)} />
        </div>
        <p className="text-caption text-ink-muted">{t('docgen.fields.hint')}</p>
        {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} /> : (
          <div className="max-h-[60vh] overflow-auto rounded-md border border-line scrollbar-thin">
            <table className="w-full text-sm">
              <caption className="sr-only">{t('docgen.fields.title')}</caption>
              <tbody>
                {rows.flatMap((r) => {
                  const header = r.group !== lastGroup ? (
                    <tr key={`g-${r.group}`}><th colSpan={3} scope="colgroup" className="sticky top-0 bg-surface-2 px-3 py-1.5 text-left text-caption font-semibold text-ink">{r.group}</th></tr>
                  ) : null;
                  lastGroup = r.group;
                  return [header, (
                    <tr key={`${r.group}-${r.token}`} className="border-t border-line">
                      <td className="break-all px-3 py-1.5 font-mono text-caption">{r.token}</td>
                      <td className="px-3 py-1.5">{r.label}</td>
                      <td className="px-3 py-1.5 text-caption text-ink-muted">
                        {t(`docgen.kind.${r.kind}`)}{r.pii && <Badge tone="warning" size="sm" className="ml-1">{t('docgen.card.pii')}</Badge>}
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
            <Input label={t('docgen.preview.recordId')} inputMode="numeric" numeric value={recordId} onChange={(e) => setRecordId(e.target.value.replace(/\D/g, ''))} required />
            <p className="text-caption text-ink-muted">{t(RECORD_HINT_KEY[template.documentType!] ?? 'docgen.record.SALE_CONTRACT')}</p>
          </>
        )}
        <p className="text-caption text-ink-muted">{t('docgen.preview.hint')}</p>
        {error !== null && <ErrorState error={error} />}
        <div className="flex flex-wrap justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.close')}</Button>
          <Button type="submit" variant="primary" loading={busy} disabled={!valid}>{t('docgen.preview.run')}</Button>
        </div>
      </form>
    </Dialog>
  );
}
