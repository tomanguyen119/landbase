import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  Badge, Button, Card, Checkbox, DataTable, Dialog, ErrorState, Input, PhotoPicker, Select, Textarea, useToast, type DataColumn,
} from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { uploadDocument } from '../../../platform/documents/upload';
import { formatDate, formatDateTime } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { UserPicker } from '../../../platform/pickers';
import { useUserLabel } from '../../../domain-ui/UserPicker';
import {
  type DefectAction, type DefectSummary, type HandoverItem, OPEN_DEFECT, SEVERITIES, useCreateDefect, useDefect, useDefectAction, useDefectCategories,
} from '../api';
import { HdoStatus } from './shared';

/** Steps a defect offers by status (ADR-023). The server re-checks: the verifier is never the last fixer, photos are required. */
export function defectActions(status: string, manage: boolean, verify: boolean): DefectAction[] {
  const out: DefectAction[] = [];
  if (manage && ['NEW', 'ASSIGNED', 'ON_HOLD'].includes(status)) out.push('assign');
  if (manage && ['ASSIGNED', 'FAILED_VERIFICATION'].includes(status)) out.push('start');
  if (manage && status === 'IN_PROGRESS') out.push('fix');
  if (verify && status === 'AWAITING_VERIFICATION') out.push('verify');
  if (verify && status === 'DONE') out.push('close');
  if (manage && ['ASSIGNED', 'IN_PROGRESS'].includes(status)) out.push('hold');
  if (manage && status === 'ON_HOLD') out.push('resume');
  if (verify && ['NEW', 'ASSIGNED', 'ON_HOLD'].includes(status)) out.push('cancel');
  return out;
}

const uploadAll = async (files: File[], title: string) =>
  (await Promise.all(files.map((f) => uploadDocument(f, { title, category: 'HANDOVER', confidentiality: 'INTERNAL' })))).map((d) => d.id);

/** Punch list of one handover attempt: inspections done, defects recorded and their remediation. */
export function DefectsCard({ item }: { item: HandoverItem }) {
  const { t } = useTranslation();
  // the category's name from the tenant catalogue ("Thấm dột"), the code only while the catalogue loads or lacks it (ui-polish 2026-12)
  const cats = useDefectCategories();
  const catName = (code: string) => cats.data?.find((c) => c.categoryCode === code)?.categoryName ?? code;
  const manage = useCan('hdo.defect.manage');
  const verify = useCan('hdo.defect.verify');
  const [adding, setAdding] = useState(false);
  const [openId, setOpenId] = useState<number | null>(null);
  const open = item.defects.filter((d) => OPEN_DEFECT.includes(d.status)).length;
  const canAdd = manage && item.isActive && item.status !== 'HANDED_OVER' && item.status !== 'HANDED_OVER_WITH_DEFECTS';
  const columns: DataColumn<DefectSummary>[] = [
    { key: 'no', header: t('hdo.defect.no'), cell: (d) => (
      <button type="button" className="inline-flex min-h-11 items-center font-mono text-link hover:underline sm:min-h-0" onClick={() => setOpenId(d.id)}>{d.defectNo}</button>
    ) },
    { key: 'category', header: t('hdo.defect.category'), value: (d) => catName(d.categoryCode) },
    { key: 'severity', header: t('hdo.defect.severity'), cell: (d) => (
      <span className="flex flex-wrap items-center gap-1">{t(`hdo.severity.${d.severity}`, { defaultValue: d.severity })}
        {d.blocksHandover && <Badge size="sm" tone="danger" dot>{t('hdo.defect.blocking')}</Badge>}</span>
    ) },
    { key: 'description', header: t('hdo.defect.description'), value: (d) => d.description, className: 'min-w-[12rem]' },
    { key: 'due', header: t('hdo.defect.due'), cell: (d) => <span className="num whitespace-nowrap">{d.dueDate ? formatDate(d.dueDate) : '–'}</span> },
    { key: 'status', header: t('hdo.statusLabel'), cell: (d) => <HdoStatus status={d.status} t={t} /> },
  ];
  return (
    <Card className="mt-4" title={`${t('hdo.defect.title')} (${t('hdo.defect.openCount', { n: open })})`}
      actions={canAdd && <Button variant="primary" onClick={() => setAdding(true)}>{t('hdo.defect.add')}</Button>}>
      {item.inspections.length > 0 && (
        <ul className="mb-3 flex flex-col gap-1 text-sm">
          {item.inspections.map((x) => (
            <li key={x.id} className="flex flex-wrap items-center gap-2">
              <span className="font-mono">{x.inspectionNo}</span> {t(`hdo.inspection.kind.${x.inspectionKind}`, { defaultValue: x.inspectionKind })}
              <HdoStatus status={x.outcome ?? x.status} t={t} /> <span className="num">{formatDateTime(x.startedAt)}</span>
            </li>
          ))}
        </ul>
      )}
      {item.defects.length === 0 ? <p className="text-sm text-ink-muted">{t('hdo.defect.none')}</p> : (
        <div className="-mx-4">
          <DataTable caption={t('hdo.defect.title')} columns={columns} rows={item.defects} rowKey={(d) => d.id}
            onRowClick={(d) => setOpenId(d.id)} rowLabel={(d) => `${d.defectNo} – ${d.description}`} />
        </div>
      )}
      {adding && <NewDefectDialog item={item} onClose={() => setAdding(false)} />}
      {openId !== null && <DefectDialog id={openId} manage={manage} verify={verify} onClose={() => setOpenId(null)} />}
    </Card>
  );
}

function NewDefectDialog({ item, onClose }: { item: HandoverItem; onClose: () => void }) {
  const { t } = useTranslation();
  const cats = useDefectCategories();
  const m = useCreateDefect();
  const toast = useToast();
  const [category, setCategory] = useState('');
  const [severity, setSeverity] = useState<string>('MINOR');
  const [blocks, setBlocks] = useState(false);
  const [description, setDescription] = useState('');
  const [area, setArea] = useState('');
  const [files, setFiles] = useState<File[]>([]);
  const [err, setErr] = useState<unknown>(null);
  return (
    <Dialog open title={t('hdo.defect.add')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={async (e) => {
        e.preventDefault();
        setErr(null);
        try {
          const photoDocumentIds = await uploadAll(files, `${t('hdo.defect.title')} ${item.propertyCode ?? item.propertyId}`);
          m.mutate({ itemId: item.id, categoryCode: category, severity, description, blocksHandover: blocks, locationArea: area.trim() || undefined,
            photoDocumentIds }, { onSuccess: (d) => { toast.show({ tone: 'success', title: t('hdo.mobile.defectAdded', { no: d.defectNo }) }); onClose(); } });
        } catch (x) { setErr(x); }
      }}>
        <Select label={t('hdo.defect.category')} value={category} required placeholder=""
          options={(cats.data ?? []).map((c) => ({ value: c.categoryCode, label: `${c.categoryCode} – ${c.categoryName}` }))}
          onChange={(e) => {
            setCategory(e.target.value);
            const c = cats.data?.find((x) => x.categoryCode === e.target.value);
            if (c) setSeverity(c.defaultSeverity);
          }} />
        <Select label={t('hdo.defect.severity')} value={severity} onChange={(e) => setSeverity(e.target.value)}
          options={SEVERITIES.map((s) => ({ value: s, label: t(`hdo.severity.${s}`) }))} />
        <Checkbox label={t('hdo.defect.blocksHandover')} checked={blocks} onChange={(e) => setBlocks(e.target.checked)} />
        <Textarea label={t('hdo.defect.description')} value={description} onChange={(e) => setDescription(e.target.value)} maxLength={2000} required rows={3} />
        <Input label={t('hdo.defect.location')} value={area} onChange={(e) => setArea(e.target.value)} maxLength={50} />
        <PhotoPicker label={t('hdo.defect.photosBefore')} accept=".png,.jpg,.jpeg" files={files} onChange={setFiles} />
        <p className="text-caption text-ink-muted">{t('hdo.defect.hint')}</p>
        {err !== null && <ErrorState error={err} />}
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-col-reverse gap-2 sm:flex-row sm:justify-end [&_button]:min-h-11 sm:[&_button]:min-h-8">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={!category || !description.trim()}>{t('hdo.defect.add')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

function DefectDialog({ id, manage, verify, onClose }: { id: number; manage: boolean; verify: boolean; onClose: () => void }) {
  const { t } = useTranslation();
  const me = useAuthStore((s) => s.me);
  const q = useDefect(id);
  const m = useDefectAction();
  const toast = useToast();
  const [note, setNote] = useState('');
  const [assignee, setAssignee] = useState('');
  const [files, setFiles] = useState<File[]>([]);
  const [err, setErr] = useState<unknown>(null);
  const d = q.data;
  const acts = d ? defectActions(d.status, manage, verify).filter((a) => !(a === 'verify' && me?.userId === d.lastFixedBy)) : [];
  const cats = useDefectCategories();
  const category = d ? cats.data?.find((c) => c.categoryCode === d.categoryCode)?.categoryName ?? d.categoryCode : '';
  const who = useUserLabel(d?.actions.map((a) => a.performedBy) ?? []);
  const run = async (action: DefectAction, pass?: boolean) => {
    if (!d) return;
    setErr(null);
    try {
      const photoDocumentIds = (action === 'fix' || action === 'close') && files.length > 0 ? await uploadAll(files, d.defectNo) : undefined;
      m.mutate({ id: d.id, action, body: { rowVersion: d.rowVersion, note: note.trim() || undefined, pass, photoDocumentIds,
        responsibleUserId: action === 'assign' && assignee ? Number(assignee) : undefined } }, { onSuccess: () => {
        setNote('');
        setFiles([]);
        toast.show({ tone: 'success', title: t('hdo.mobile.done', { action: t(`hdo.defect.act.${action === 'verify' ? (pass ? 'verifyPass' : 'verifyFail') : action}`) }) });
      } });
    } catch (x) { setErr(x); }
  };
  return (
    <Dialog open title={d ? `${d.defectNo} · ${category}` : t('hdo.defect.title')} onClose={onClose}>
      {q.isError && <ErrorState error={q.error} />}
      {d && (
        <div className="flex flex-col gap-3 text-sm">
          <p><HdoStatus status={d.status} t={t} /> {d.description}</p>
          <ul className="flex flex-col gap-1 text-caption text-ink-muted">
            {d.actions.map((a) => <li key={a.seqNo}>{formatDateTime(a.createdAt)} · {t(`hdo.defect.act.${a.actionType.toLowerCase()}`, { defaultValue: a.actionType })} → {t(`hdo.status.${a.toStatus}`, { defaultValue: a.toStatus })} · {who(a.performedBy)}{a.note && ` · ${a.note}`}</li>)}
          </ul>
          {d.photos.length > 0 && <p className="text-caption">{t('hdo.defect.photos')}: {d.photos.map((p) => `${t(`hdo.defect.phase.${p.phase}`, { defaultValue: p.phase })} #${p.documentId}`).join(', ')}</p>}
          {acts.length > 0 && (
            <>
              <Textarea label={t('hdo.defect.note')} value={note} onChange={(e) => setNote(e.target.value)} maxLength={2000} rows={2} />
              {acts.includes('assign') && <UserPicker label={t('pickers.label.assignee')} value={assignee ? Number(assignee) : null}
                onChange={(v) => setAssignee(v === null ? '' : String(v))} />}
              {(acts.includes('fix') || acts.includes('close')) && (
                <PhotoPicker label={t(acts.includes('fix') ? 'hdo.defect.photosAfter' : 'hdo.defect.photosEvidence')} accept=".png,.jpg,.jpeg,.pdf"
                  files={files} onChange={setFiles} />
              )}
              <div className="flex flex-wrap gap-2 [&_button]:min-h-11 sm:[&_button]:min-h-8">
                {acts.map((a) => a === 'verify' ? (
                  <span key={a} className="flex flex-wrap gap-2">
                    <Button variant="primary" loading={m.isPending} onClick={() => void run('verify', true)}>{t('hdo.defect.act.verifyPass')}</Button>
                    <Button loading={m.isPending} onClick={() => void run('verify', false)}>{t('hdo.defect.act.verifyFail')}</Button>
                  </span>
                ) : <Button key={a} loading={m.isPending} onClick={() => void run(a)}>{t(`hdo.defect.act.${a}`)}</Button>)}
              </div>
            </>
          )}
          {err !== null && <ErrorState error={err} />}
          {m.isError && <ErrorState error={m.error} />}
        </div>
      )}
    </Dialog>
  );
}
