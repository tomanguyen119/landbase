import { Plus } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  Badge, Button, Card, DataTable, DatePicker, Dialog, ErrorState, FilterBar, Input, PageHeader, Select, useToast, type DataColumn,
} from '../../../design-system';
import { uploadDocument } from '../../../platform/documents/upload';
import { formatDate } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { type ContractTemplate, type NumberWordsOptions, TEMPLATE_KINDS, useCreateTemplate, useNumberWords, useSaveNumberWords, useTemplateAction, useTemplates } from '../api';
import { MergeTemplateDialog, FieldReferenceDialog, PreviewDialog } from './MergeTemplates';
import { templateActions } from '../logic';
import { useReasonPrompt } from '../components/useReasonPrompt';
import { CtrStatus, FileInput, businessToday, useWorkingLegalEntity } from './shared';

const TEMPLATE_STATUSES = ['DRAFT', 'PENDING_APPROVAL', 'APPROVED', 'REJECTED', 'RETIRED', 'CANCELLED'] as const;

/** Contract templates (files written by legal), approved by someone other than the author through workflow CONTRACT_TEMPLATE. */
export function ContractTemplatesPage() {
  const { t } = useTranslation();
  const canManage = useCan('ctr.template.manage');
  const [status, setStatus] = useState('');
  const q = useTemplates({ status: status || undefined });
  const [dialog, setDialog] = useState<'file' | 'merge' | 'fields' | null>(null);
  const columns: DataColumn<ContractTemplate>[] = [
    { key: 'code', header: t('ctr.template.code'), cell: (x) => <span className="num font-medium">{x.templateCode} v{x.versionNo}</span> },
    { key: 'name', header: t('ctr.template.name'), cell: (x) => <>{x.templateName}{x.closeReason && <div className="text-caption text-ink-muted">{x.closeReason}</div>}</> },
    { key: 'kind', header: t('ctr.template.kind'), cell: (x) => (x.documentType ? (
      <>
        {t(`docgen.type.${x.documentType}`)} <span className="text-caption text-ink-muted">(.docx)</span>
        {x.contractKind && <div className="text-caption text-ink-muted">{t(`ctr.kind.${x.contractKind}`)}</div>}
        {x.containsPii && <div className="mt-0.5"><Badge tone="warning" size="sm">{t('docgen.card.pii')}</Badge></div>}
      </>
    ) : x.contractKind && t(`ctr.kind.${x.contractKind}`)) },
    { key: 'effective', header: t('ctr.template.effective'), numeric: true,
      cell: (x) => <>{formatDate(x.effectiveFrom)}{x.effectiveTo && ` – ${formatDate(x.effectiveTo)}`}</> },
    { key: 'status', header: t('ctr.statusLabel'), cell: (x) => <CtrStatus status={x.status} t={t} /> },
    { key: 'actions', header: <span className="sr-only">{t('ctr.actions')}</span>, align: 'right', cell: (x) => <TemplateActions x={x} canManage={canManage} /> },
  ];
  return (
    <>
      <PageHeader title={t('ctr.template.list')} description={`${t('ctr.template.pageHint')} ${t('docgen.pageHint')}`} actions={(
        <>
          <Button onClick={() => setDialog('fields')}>{t('docgen.fields.open')}</Button>
          {canManage && <Button onClick={() => setDialog('merge')}>{t('docgen.upload.open')}</Button>}
          {canManage && <Button variant="primary" icon={<Plus aria-hidden />} onClick={() => setDialog('file')}>{t('ctr.template.create')}</Button>}
        </>
      )} />
      <FilterBar className="mb-3" resultCount={q.data?.items.length ?? null}>
        <Select label={t('ctr.statusLabel')} hideLabel className="w-52" value={status} onChange={(e) => setStatus(e.target.value)} placeholder={t('ctr.all')}
          options={TEMPLATE_STATUSES.map((s) => ({ value: s, label: t(`ctr.status.${s}`) }))} />
      </FilterBar>
      <div className="overflow-hidden rounded-lg border border-line bg-surface shadow-card">
        <DataTable caption={t('ctr.template.list')} columns={columns} rows={q.data?.items ?? []} rowKey={(x) => x.id} loading={q.isPending}
          error={q.isError ? q.error : undefined} onRetry={() => void q.refetch()} empty={t('ctr.template.empty')} className="[&_td]:align-top" />
      </div>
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
    <Select label={t(`docgen.numberWords.${k}`)} className="w-44" disabled={!canManage} value={v[k]} onChange={(e) => setDraft({ ...v, [k]: e.target.value })}
      options={choices.map((c) => ({ value: c, label: c }))} />
  );
  return (
    <Card className="mt-4" title={t('docgen.numberWords.title')}>
      <div className="flex flex-wrap items-end gap-3">
        {pick('zero', q.data.zeroChoices)}
        {pick('thousand', q.data.thousandChoices)}
        {pick('fourAfterTens', q.data.fourChoices)}
        {canManage && draft && <Button variant="primary" loading={save.isPending} onClick={() => save.mutate(draft, { onSuccess: () => setDraft(null) })}>
          {t('app.save')}</Button>}
      </div>
      <p className="mt-2 text-caption text-ink-muted">{t('docgen.numberWords.sample', { text: q.data.sample })}</p>
      {save.isError && <ErrorState error={save.error} />}
    </Card>
  );
}

function TemplateActions({ x, canManage }: { x: ContractTemplate; canManage: boolean }) {
  const { t } = useTranslation();
  const askReason = useReasonPrompt();
  const m = useTemplateAction();
  const [preview, setPreview] = useState(false);
  const ask = async (action: 'discard' | 'retire') => {
    const reason = await askReason({ title: t(`ctr.template.${action}`), label: t('ctr.template.reason'), message: t('ctr.reasonMin'),
      confirmLabel: t(`ctr.template.${action}`), tone: 'danger', maxLength: 500 });
    if (reason) m.mutate({ id: x.id, action, rowVersion: x.rowVersion, reason });
  };
  return (
    <div className="flex flex-col items-end gap-2">
      <span className="flex flex-wrap justify-end gap-2">
        {templateActions(x.status, canManage).map((a) => (
          <Button key={a} size="sm" variant={a === 'submit' ? 'primary' : 'secondary'} loading={m.isPending}
            onClick={() => (a === 'submit' ? m.mutate({ id: x.id, action: 'submit', rowVersion: x.rowVersion }) : void ask(a))}>
            {t(`ctr.template.${a}`)}
          </Button>
        ))}
        {x.documentType && canManage && ['DRAFT', 'PENDING_APPROVAL', 'APPROVED'].includes(x.status) && (
          <Button size="sm" onClick={() => setPreview(true)}>{t('docgen.preview.open')}</Button>
        )}
      </span>
      {m.isError && <ErrorState error={m.error} />}
      {preview && <PreviewDialog template={x} onClose={() => setPreview(false)} />}
    </div>
  );
}

function TemplateDialog({ onClose }: { onClose: () => void }) {
  const { t } = useTranslation();
  const le = useWorkingLegalEntity();
  const toast = useToast();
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
            effectiveFrom: f.from, effectiveTo: f.to || undefined }, {
            onSuccess: () => { toast.show({ tone: 'success', title: t('ctr.template.saved', { code: f.code.trim() }) }); onClose(); },
          });
        } catch (err) {
          setUploadError(err);
        }
      }}>
        {!le && <p className="text-sm text-warning-fg">{t('ctr.chooseLegalEntity')}</p>}
        <Input label={t('ctr.template.code')} value={f.code} onChange={set('code')} maxLength={50} required />
        <Input label={t('ctr.template.name')} value={f.name} onChange={set('name')} maxLength={255} required />
        <Select label={t('ctr.template.kind')} value={f.kind} onChange={set('kind')} options={TEMPLATE_KINDS.map((k) => ({ value: k, label: t(`ctr.kind.${k}`) }))} />
        <div className="grid gap-3 sm:grid-cols-2">
          <DatePicker label={t('ctr.template.effectiveFrom')} value={f.from} onChange={(v) => setF({ ...f, from: v })} required />
          <DatePicker label={t('ctr.template.effectiveTo')} value={f.to} onChange={(v) => setF({ ...f, to: v })} />
        </div>
        <FileInput label={t('ctr.template.file')} onChange={setFile} />
        <p className="text-caption text-ink-muted">{t('ctr.template.hint')}</p>
        {uploadError !== null && <ErrorState error={uploadError} />}
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={invalid}>{t('ctr.template.save')}</Button>
        </div>
      </form>
    </Dialog>
  );
}
