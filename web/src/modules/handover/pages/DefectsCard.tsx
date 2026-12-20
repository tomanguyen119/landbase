import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, Dialog, ErrorState, Field } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { uploadDocument } from '../../../platform/documents/upload';
import { formatDate, formatDateTime } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { UserPicker } from '../../../platform/pickers';
import {
  type DefectAction, type HandoverItem, OPEN_DEFECT, SEVERITIES, useCreateDefect, useDefect, useDefectAction, useDefectCategories,
} from '../api';
import { HdoStatus, inputCls } from './shared';
import { useUserLabel } from '../../../domain-ui/UserPicker';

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
  // the category's name from the tenant catalogue ("Thấm dột"), the code only while the catalogue loads or lacks it
  const cats = useDefectCategories();
  const catName = (code: string) => cats.data?.find((c) => c.categoryCode === code)?.categoryName ?? code;
  const manage = useCan('hdo.defect.manage');
  const verify = useCan('hdo.defect.verify');
  const [adding, setAdding] = useState(false);
  const [openId, setOpenId] = useState<number | null>(null);
  const open = item.defects.filter((d) => OPEN_DEFECT.includes(d.status)).length;
  const canAdd = manage && item.isActive && item.status !== 'HANDED_OVER' && item.status !== 'HANDED_OVER_WITH_DEFECTS';
  return (
    <Card className="mt-4" title={`${t('hdo.defect.title')} (${t('hdo.defect.openCount', { n: open })})`}>
      {item.inspections.length > 0 && (
        <ul className="mb-3 flex flex-col gap-1 text-sm">
          {item.inspections.map((x) => (
            <li key={x.id} className="flex flex-wrap items-center gap-2">
              <span className="font-mono">{x.inspectionNo}</span> {t(`hdo.inspection.kind.${x.inspectionKind}`, { defaultValue: x.inspectionKind })}
              <HdoStatus status={x.outcome ?? x.status} t={t} /> {formatDateTime(x.startedAt)}
            </li>
          ))}
        </ul>
      )}
      {item.defects.length === 0 ? <p className="text-sm text-ink-muted">{t('hdo.defect.none')}</p> : (
        <table className="w-full text-sm">
          <thead><tr className="text-left text-ink-muted">
            <th>{t('hdo.defect.no')}</th><th>{t('hdo.defect.category')}</th><th>{t('hdo.defect.severity')}</th><th>{t('hdo.defect.description')}</th>
            <th>{t('hdo.defect.due')}</th><th>{t('hdo.statusLabel')}</th>
          </tr></thead>
          <tbody>
            {item.defects.map((d) => (
              <tr key={d.id} className="border-t border-line">
                <td><button type="button" className="font-mono text-link hover:underline" onClick={() => setOpenId(d.id)}>{d.defectNo}</button></td>
                <td>{catName(d.categoryCode)}</td>
                <td>{t(`hdo.severity.${d.severity}`, { defaultValue: d.severity })}{d.blocksHandover && <span className="ml-1 text-danger">● {t('hdo.defect.blocking')}</span>}</td>
                <td>{d.description}</td>
                <td>{d.dueDate ? formatDate(d.dueDate) : '–'}</td>
                <td><HdoStatus status={d.status} t={t} /></td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {canAdd && <div className="mt-3"><Button onClick={() => setAdding(true)}>{t('hdo.defect.add')}</Button></div>}
      {adding && <NewDefectDialog item={item} onClose={() => setAdding(false)} />}
      {openId !== null && <DefectDialog id={openId} manage={manage} verify={verify} onClose={() => setOpenId(null)} />}
    </Card>
  );
}

function NewDefectDialog({ item, onClose }: { item: HandoverItem; onClose: () => void }) {
  const { t } = useTranslation();
  const cats = useDefectCategories();
  const m = useCreateDefect();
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
            photoDocumentIds }, { onSuccess: onClose });
        } catch (x) { setErr(x); }
      }}>
        <label className="flex flex-col gap-1 text-sm"><span className="font-medium">{t('hdo.defect.category')}</span>
          <select className={inputCls} value={category} required onChange={(e) => {
            setCategory(e.target.value);
            const c = cats.data?.find((x) => x.categoryCode === e.target.value);
            if (c) setSeverity(c.defaultSeverity);
          }}>
            <option value="" />
            {cats.data?.map((c) => <option key={c.id} value={c.categoryCode}>{c.categoryCode} – {c.categoryName}</option>)}
          </select>
        </label>
        <label className="flex flex-col gap-1 text-sm"><span className="font-medium">{t('hdo.defect.severity')}</span>
          <select className={inputCls} value={severity} onChange={(e) => setSeverity(e.target.value)}>
            {SEVERITIES.map((s) => <option key={s} value={s}>{t(`hdo.severity.${s}`)}</option>)}
          </select>
        </label>
        <label className="flex items-center gap-2 text-sm">
          <input type="checkbox" checked={blocks} onChange={(e) => setBlocks(e.target.checked)} /> {t('hdo.defect.blocksHandover')}
        </label>
        <Field label={t('hdo.defect.description')} value={description} onChange={(e) => setDescription(e.target.value)} maxLength={2000} required />
        <Field label={t('hdo.defect.location')} value={area} onChange={(e) => setArea(e.target.value)} maxLength={50} />
        <label className="flex flex-col gap-1 text-sm"><span className="font-medium">{t('hdo.defect.photosBefore')}</span>
          <input type="file" multiple accept=".png,.jpg,.jpeg" onChange={(e) => setFiles(Array.from(e.target.files ?? []))} />
        </label>
        <p className="text-xs text-ink-muted">{t('hdo.defect.hint')}</p>
        {err !== null && <ErrorState error={err} />}
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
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
  const [note, setNote] = useState('');
  const [assignee, setAssignee] = useState('');
  const [files, setFiles] = useState<File[]>([]);
  const [err, setErr] = useState<unknown>(null);
  const d = q.data;
  const cats = useDefectCategories();
  const category = d ? cats.data?.find((c) => c.categoryCode === d.categoryCode)?.categoryName ?? d.categoryCode : '';
  const who = useUserLabel(d?.actions.map((a) => a.performedBy) ?? []);
  const acts = d ? defectActions(d.status, manage, verify).filter((a) => !(a === 'verify' && me?.userId === d.lastFixedBy)) : [];
  const run = async (action: DefectAction, pass?: boolean) => {
    if (!d) return;
    setErr(null);
    try {
      const photoDocumentIds = (action === 'fix' || action === 'close') && files.length > 0 ? await uploadAll(files, d.defectNo) : undefined;
      m.mutate({ id: d.id, action, body: { rowVersion: d.rowVersion, note: note.trim() || undefined, pass, photoDocumentIds,
        responsibleUserId: action === 'assign' && assignee ? Number(assignee) : undefined } }, { onSuccess: () => { setNote(''); setFiles([]); } });
    } catch (x) { setErr(x); }
  };
  return (
    <Dialog open title={d ? `${d.defectNo} · ${category}` : t('hdo.defect.title')} onClose={onClose}>
      {q.isError && <ErrorState error={q.error} />}
      {d && (
        <div className="flex flex-col gap-3 text-sm">
          <p><HdoStatus status={d.status} t={t} /> {d.description}</p>
          <ul className="flex flex-col gap-1 text-xs text-ink-muted">
            {d.actions.map((a) => <li key={a.seqNo}>{formatDateTime(a.createdAt)} · {t(`hdo.defect.act.${a.actionType.toLowerCase()}`, { defaultValue: a.actionType })} → {t(`hdo.status.${a.toStatus}`, { defaultValue: a.toStatus })} · {who(a.performedBy)}{a.note && ` · ${a.note}`}</li>)}
          </ul>
          {d.photos.length > 0 && <p className="text-xs">{t('hdo.defect.photos')}: {d.photos.map((p) => `${t(`hdo.defect.phase.${p.phase}`, { defaultValue: p.phase })} #${p.documentId}`).join(', ')}</p>}
          {acts.length > 0 && (
            <>
              <Field label={t('hdo.defect.note')} value={note} onChange={(e) => setNote(e.target.value)} maxLength={2000} />
              {acts.includes('assign') && <UserPicker label={t('pickers.label.assignee')} value={assignee ? Number(assignee) : null}
                onChange={(v) => setAssignee(v === null ? '' : String(v))} />}
              {(acts.includes('fix') || acts.includes('close')) && (
                <label className="flex flex-col gap-1"><span className="font-medium">{t(acts.includes('fix') ? 'hdo.defect.photosAfter' : 'hdo.defect.photosEvidence')}</span>
                  <input type="file" multiple accept=".png,.jpg,.jpeg,.pdf" onChange={(e) => setFiles(Array.from(e.target.files ?? []))} />
                </label>
              )}
              <div className="flex flex-wrap gap-2">
                {acts.map((a) => a === 'verify' ? (
                  <span key={a} className="flex gap-2">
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
