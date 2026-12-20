import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Dialog, EmptyState, ErrorState, Field, Loading, PageHeader } from '../../../design-system';
import { uploadDocument } from '../../../platform/documents/upload';
import { formatDate } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { type ContractTemplate, type NumberWordsOptions, TEMPLATE_KINDS, useCreateTemplate, useNumberWords, useSaveNumberWords, useTemplateAction, useTemplates } from '../api';
import { MergeTemplateDialog, FieldReferenceDialog, PreviewDialog } from './MergeTemplates';
import { templateActions } from '../logic';
import { CtrStatus, FileInput, businessToday, inputCls, useWorkingLegalEntity } from './shared';
import { DateField } from '../../../design-system/DateInput';

/** Contract templates (files written by legal), approved by someone other than the author through workflow CONTRACT_TEMPLATE. */
export function ContractTemplatesPage() {
  const { t } = useTranslation();
  const canManage = useCan('ctr.template.manage');
  const [status, setStatus] = useState('');
  const q = useTemplates({ status: status || undefined });
  const [dialog, setDialog] = useState<'file' | 'merge' | 'fields' | null>(null);
  return (
    <>
      <PageHeader title={t('ctr.template.list')} actions={(
        <span className="flex flex-wrap gap-2">
          <Button onClick={() => setDialog('fields')}>{t('docgen.fields.open')}</Button>
          {canManage && <Button onClick={() => setDialog('merge')}>{t('docgen.upload.open')}</Button>}
          {canManage && <Button variant="primary" onClick={() => setDialog('file')}>{t('ctr.template.create')}</Button>}
        </span>
      )} />
      <p className="mb-3 text-sm text-ink-muted">{t('ctr.template.pageHint')} {t('docgen.pageHint')}</p>
      <div className="mb-3 text-sm">
        <select aria-label={t('ctr.statusLabel')} className={inputCls} value={status} onChange={(e) => setStatus(e.target.value)}>
          <option value="">{t('ctr.all')}</option>
          {['DRAFT', 'PENDING_APPROVAL', 'APPROVED', 'REJECTED', 'RETIRED', 'CANCELLED'].map((s) => <option key={s} value={s}>{t(`ctr.status.${s}`)}</option>)}
        </select>
      </div>
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : q.data.items.length === 0 ? (
        <EmptyState>{t('ctr.template.empty')}</EmptyState>
      ) : (
        <div className="lb-table-wrap">
          <table className="w-full text-sm">
            <thead className="bg-surface-2 text-left text-ink-muted">
              <tr>
                <th className="px-3 py-2 font-medium">{t('ctr.template.code')}</th>
                <th className="px-3 py-2 font-medium">{t('ctr.template.name')}</th>
                <th className="px-3 py-2 font-medium">{t('ctr.template.kind')}</th>
                <th className="px-3 py-2 font-medium">{t('ctr.template.effective')}</th>
                <th className="px-3 py-2 font-medium">{t('ctr.statusLabel')}</th>
                <th className="px-3 py-2" />
              </tr>
            </thead>
            <tbody>{q.data.items.map((x) => <TemplateRow key={x.id} x={x} canManage={canManage} />)}</tbody>
          </table>
        </div>
      )}
      {dialog === 'file' && <TemplateDialog onClose={() => setDialog(null)} />}
      {dialog === 'merge' && <MergeTemplateDialog onClose={() => setDialog(null)} />}
      {dialog === 'fields' && <FieldReferenceDialog onClose={() => setDialog(null)} />}
      <NumberWordsCard canManage={canManage} />
    </>
  );
}

/** ADR-096 (BQ-179): the tenant's way of writing amounts in words ("linh/lẻ", "nghìn/ngàn", "tư/bốn" after the tens); a template may override it. */
function NumberWordsCard({ canManage }: { canManage: boolean }) {
  const { t } = useTranslation();
  const q = useNumberWords();
  const save = useSaveNumberWords();
  const [draft, setDraft] = useState<NumberWordsOptions | null>(null);
  if (q.isPending || q.isError) return null;
  const v = draft ?? q.data.options;
  const pick = (k: keyof NumberWordsOptions, choices: string[]) => (
    <label className="flex flex-col gap-1">{t(`docgen.numberWords.${k}`)}
      <select className={inputCls} disabled={!canManage} value={v[k]} onChange={(e) => setDraft({ ...v, [k]: e.target.value })}>
        {choices.map((c) => <option key={c} value={c}>{c}</option>)}
      </select></label>
  );
  return (
    <section className="mt-4 rounded-lg border border-line p-3 text-sm">
      <h2 className="mb-2 font-medium">{t('docgen.numberWords.title')}</h2>
      <div className="flex flex-wrap items-end gap-3">
        {pick('zero', q.data.zeroChoices)}
        {pick('thousand', q.data.thousandChoices)}
        {pick('fourAfterTens', q.data.fourChoices)}
        {canManage && draft && <Button variant="primary" loading={save.isPending} onClick={() => save.mutate(draft, { onSuccess: () => setDraft(null) })}>
          {t('app.save')}</Button>}
      </div>
      <p className="mt-2 text-xs text-ink-muted">{t('docgen.numberWords.sample', { text: q.data.sample })}</p>
      {save.isError && <ErrorState error={save.error} />}
    </section>
  );
}

function TemplateRow({ x, canManage }: { x: ContractTemplate; canManage: boolean }) {
  const { t } = useTranslation();
  const m = useTemplateAction();
  const [preview, setPreview] = useState(false);
  const ask = (action: 'discard' | 'retire') => {
    const reason = window.prompt(t('ctr.template.reason'));
    if (reason && reason.trim().length >= 5) m.mutate({ id: x.id, action, rowVersion: x.rowVersion, reason: reason.trim() });
  };
  return (
    <tr className="border-t border-line align-top">
      <td className="px-3 py-2 font-mono">{x.templateCode} v{x.versionNo}</td>
      <td className="px-3 py-2">{x.templateName}{x.closeReason && <div className="text-xs text-ink-muted">{x.closeReason}</div>}</td>
      <td className="px-3 py-2">
        {x.documentType ? (
          <>
            {t(`docgen.type.${x.documentType}`)} <span className="text-xs text-ink-muted">(.docx)</span>
            {x.contractKind && <div className="text-xs text-ink-muted">{t(`ctr.kind.${x.contractKind}`)}</div>}
            {x.containsPii && <div><span className="rounded bg-warning-soft px-1 text-xs">{t('docgen.card.pii')}</span></div>}
          </>
        ) : x.contractKind && t(`ctr.kind.${x.contractKind}`)}
      </td>
      <td className="px-3 py-2">{formatDate(x.effectiveFrom)}{x.effectiveTo && ` – ${formatDate(x.effectiveTo)}`}</td>
      <td className="px-3 py-2"><CtrStatus status={x.status} t={t} /></td>
      <td className="px-3 py-2">
        <span className="flex flex-wrap justify-end gap-2">
          {templateActions(x.status, canManage).map((a) => (
            <Button key={a} variant={a === 'submit' ? 'primary' : 'secondary'} loading={m.isPending}
              onClick={() => (a === 'submit' ? m.mutate({ id: x.id, action: 'submit', rowVersion: x.rowVersion }) : ask(a))}>
              {t(`ctr.template.${a}`)}
            </Button>
          ))}
          {x.documentType && canManage && ['DRAFT', 'PENDING_APPROVAL', 'APPROVED'].includes(x.status) && (
            <Button onClick={() => setPreview(true)}>{t('docgen.preview.open')}</Button>
          )}
          {m.isError && <ErrorState error={m.error} />}
        </span>
        {preview && <PreviewDialog template={x} onClose={() => setPreview(false)} />}
      </td>
    </tr>
  );
}

function TemplateDialog({ onClose }: { onClose: () => void }) {
  const { t } = useTranslation();
  const le = useWorkingLegalEntity();
  const m = useCreateTemplate();
  const [f, setF] = useState({ code: '', name: '', kind: 'SALE_APARTMENT', from: businessToday(), to: '' });
  const [file, setFile] = useState<File | null>(null);
  const [uploadError, setUploadError] = useState<unknown>(null);
  const set = (k: keyof typeof f) => (e: { target: { value: string } }) => setF({ ...f, [k]: e.target.value });
  const invalid = !le || !f.code.trim() || !f.name.trim() || !file;
  return (
    <Dialog open title={t('ctr.template.create')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={async (e) => {
        e.preventDefault();
        if (invalid || !file || !le) return;
        setUploadError(null);
        try {
          const doc = await uploadDocument(file, { title: `${f.code.trim().toUpperCase()} – ${f.name.trim()}`, category: 'TEMPLATE', confidentiality: 'INTERNAL' });
          m.mutate({ legalEntityId: le, templateCode: f.code.trim(), templateName: f.name.trim(), contractKind: f.kind, documentId: doc.id,
            effectiveFrom: f.from, effectiveTo: f.to || undefined }, { onSuccess: onClose });
        } catch (err) {
          setUploadError(err);
        }
      }}>
        {!le && <p className="text-sm text-warning">{t('ctr.chooseLegalEntity')}</p>}
        <Field label={t('ctr.template.code')} value={f.code} onChange={set('code')} maxLength={50} required />
        <Field label={t('ctr.template.name')} value={f.name} onChange={set('name')} maxLength={255} required />
        <select aria-label={t('ctr.template.kind')} className={inputCls} value={f.kind} onChange={set('kind')}>
          {TEMPLATE_KINDS.map((k) => <option key={k} value={k}>{t(`ctr.kind.${k}`)}</option>)}
        </select>
        <DateField label={t('ctr.template.effectiveFrom')} value={f.from} onChange={set('from')} required />
        <DateField label={t('ctr.template.effectiveTo')} value={f.to} onChange={set('to')} />
        <FileInput label={t('ctr.template.file')} onChange={setFile} />
        <p className="text-xs text-ink-muted">{t('ctr.template.hint')}</p>
        {uploadError !== null && <ErrorState error={uploadError} />}
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={invalid}>{t('ctr.template.save')}</Button>
        </div>
      </form>
    </Dialog>
  );
}
