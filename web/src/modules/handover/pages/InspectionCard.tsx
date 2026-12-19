import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, Dialog, ErrorState, Field, Loading } from '../../../design-system';
import { uploadDocument } from '../../../platform/documents/upload';
import { formatDateTime } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import {
  SEVERITIES, type HandoverItem, useChecklistTemplates, useDefectCategories, useInspection, useInspectionAction, useRecordResults, useStartInspection,
} from '../api';
import {
  RESULT_VALUES, draftChanged, draftOf, draftProblem, inspectionKinds, missingMandatory, purposeOfKind, resultPayload, type Inspection, type ResultDraft,
} from '../inspection';
import { HdoStatus, inputCls } from './shared';

/**
 * ADR-104: checklist inspections of a handover unit – start one from an active template, record pass / fail / not applicable with a value, note and
 * photos per checklist item, optionally raise a defect from a failed item, then complete (every mandatory item checked) or cancel with a reason.
 */
export function InspectionCard({ item }: { item: HandoverItem }) {
  const { t } = useTranslation();
  const canPerform = useCan('hdo.inspection.perform');
  const [starting, setStarting] = useState(false);
  const [openId, setOpenId] = useState<number | null>(null);
  const kinds = inspectionKinds(item.status);
  const hasOpen = item.inspections.some((x) => x.status === 'IN_PROGRESS');
  return (
    <Card className="mt-4" title={t('bizGaps.inspection.title')}
      actions={canPerform && item.isActive && kinds.length > 0 && !hasOpen && <Button onClick={() => setStarting(true)}>{t('bizGaps.inspection.start')}</Button>}>
      {item.inspections.length === 0 ? <p className="text-sm text-ink-muted">{t('bizGaps.inspection.none')}</p> : (
        <table className="w-full text-sm">
          <thead><tr className="text-left text-ink-muted"><th className="py-1">{t('bizGaps.inspection.no')}</th><th>{t('bizGaps.inspection.kind')}</th>
            <th>{t('bizGaps.inspection.startedAt')}</th><th>{t('bizGaps.status')}</th><th /></tr></thead>
          <tbody>
            {item.inspections.map((x) => (
              <tr key={x.id} className="border-t border-line">
                <td className="py-1 font-mono">{x.inspectionNo}</td>
                <td>{t(`hdo.inspection.kind.${x.inspectionKind}`, { defaultValue: x.inspectionKind })}</td>
                <td>{formatDateTime(x.startedAt)}</td>
                <td><HdoStatus status={x.outcome ?? x.status} t={t} /></td>
                <td className="text-right">
                  <Button onClick={() => setOpenId(x.id)}>{x.status === 'IN_PROGRESS' && canPerform ? t('bizGaps.inspection.record') : t('bizGaps.inspection.view')}</Button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {starting && <StartDialog item={item} kinds={kinds} onClose={() => setStarting(false)} onStarted={(id) => { setStarting(false); setOpenId(id); }} />}
      {openId !== null && <InspectionDialog id={openId} item={item} canPerform={canPerform} onClose={() => setOpenId(null)} />}
    </Card>
  );
}

function StartDialog({ item, kinds, onClose, onStarted }: { item: HandoverItem; kinds: string[]; onClose: () => void; onStarted: (id: number) => void }) {
  const { t } = useTranslation();
  const [kind, setKind] = useState(kinds[0] ?? '');
  const templates = useChecklistTemplates('ACTIVE');
  const options = (templates.data ?? []).filter((x) => x.purpose === purposeOfKind(kind) && (x.projectId === null || x.projectId === item.projectId));
  const [templateId, setTemplateId] = useState('');
  const [note, setNote] = useState('');
  const m = useStartInspection();
  return (
    <Dialog open title={t('bizGaps.inspection.start')} onClose={onClose}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        m.mutate({ itemId: item.id, templateId: Number(templateId), inspectionKind: kind, note: note.trim() || undefined }, { onSuccess: (r) => onStarted(r.id) });
      }}>
        <label className="flex flex-col gap-1 text-sm font-medium">{t('bizGaps.inspection.kind')}
          <select className={inputCls} value={kind} onChange={(e) => { setKind(e.target.value); setTemplateId(''); }}>
            {kinds.map((k) => <option key={k} value={k}>{t(`hdo.inspection.kind.${k}`)}</option>)}
          </select>
        </label>
        <label className="flex flex-col gap-1 text-sm font-medium">{t('bizGaps.inspection.template')}
          <select className={inputCls} value={templateId} required onChange={(e) => setTemplateId(e.target.value)}>
            <option value="">{templates.isPending ? t('app.loading') : t('bizGaps.choose')}</option>
            {options.map((x) => <option key={x.id} value={x.id}>{x.templateCode} v{x.versionNo} – {x.templateName}</option>)}
          </select>
          {templates.data && options.length === 0 && <span className="text-xs text-danger">{t('bizGaps.inspection.noTemplate')}</span>}
        </label>
        <Field label={t('bizGaps.note')} value={note} maxLength={2000} onChange={(e) => setNote(e.target.value)} />
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={!templateId}>{t('bizGaps.inspection.start')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

function InspectionDialog({ id, item, canPerform, onClose }: { id: number; item: HandoverItem; canPerform: boolean; onClose: () => void }) {
  const { t } = useTranslation();
  const q = useInspection(id);
  return (
    <Dialog open size="wide" title={q.data ? `${q.data.inspectionNo} · ${q.data.templateCode} v${q.data.templateVersionNo}` : t('bizGaps.inspection.title')} onClose={onClose}>
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} />
        : <InspectionForm key={q.data.rowVersion} inspection={q.data} item={item} editable={canPerform && q.data.status === 'IN_PROGRESS'} onClose={onClose} />}
    </Dialog>
  );
}

function InspectionForm({ inspection: x, item, editable, onClose }: { inspection: Inspection; item: HandoverItem; editable: boolean; onClose: () => void }) {
  const { t } = useTranslation();
  const save = useRecordResults();
  const act = useInspectionAction();
  const categories = useDefectCategories();
  const [drafts, setDrafts] = useState<Record<number, ResultDraft>>(() => Object.fromEntries(x.results.map((r) => [r.templateItemId, draftOf(r)])));
  const [files, setFiles] = useState<Record<number, File[]>>({});
  const [err, setErr] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const changed = x.results.filter((r) => draftChanged(r, drafts[r.templateItemId]!));
  const problems = changed.map((r) => [r, draftProblem(r, drafts[r.templateItemId]!)] as const).filter(([, p]) => p !== null);
  const missing = missingMandatory(x.results);
  const set = (itemId: number, patch: Partial<ResultDraft>) => setDrafts((d) => ({ ...d, [itemId]: { ...d[itemId]!, ...patch } }));
  const saveAll = async () => {
    setErr(null);
    setBusy(true);
    try {
      const results = [];
      for (const r of changed) {
        const ids = await Promise.all((files[r.templateItemId] ?? []).map(async (f) =>
          (await uploadDocument(f, { title: `${x.inspectionNo} ${r.itemCode}`, category: 'HANDOVER', confidentiality: 'INTERNAL' })).id));
        results.push(resultPayload(r, drafts[r.templateItemId]!, ids));
      }
      await save.mutateAsync({ id: x.id, rowVersion: x.rowVersion, results });
      setFiles({});
    } catch (e) { setErr(e); } finally { setBusy(false); }
  };
  return (
    <div className="flex flex-col gap-3">
      <p className="flex flex-wrap items-center gap-2 text-sm">
        <HdoStatus status={x.outcome ?? x.status} t={t} /> {t(`hdo.inspection.kind.${x.inspectionKind}`, { defaultValue: x.inspectionKind })} · {formatDateTime(x.startedAt)}
        {x.cancelReason && <span className="text-ink-muted">· {x.cancelReason}</span>}
      </p>
      <div className="max-h-[60vh] overflow-auto">
        <table className="w-full text-sm">
          <thead className="sticky top-0 bg-surface"><tr className="text-left text-ink-muted">
            <th className="py-1">{t('hdoTpl.area')}</th><th>{t('hdoTpl.itemName')}</th><th>{t('bizGaps.inspection.result')}</th>
            <th>{t('bizGaps.inspection.value')}</th><th>{t('bizGaps.note')}</th><th>{t('hdoTpl.photo')}</th>
          </tr></thead>
          <tbody>
            {x.results.map((r) => {
              const d = drafts[r.templateItemId]!;
              const locked = !editable || r.defectId !== null;
              const problem = draftChanged(r, d) ? draftProblem(r, d) : null;
              return (
                <tr key={r.templateItemId} className="border-t border-line align-top">
                  <td className="py-1 font-mono text-xs">{r.areaCode}</td>
                  <td>
                    {r.itemName}{r.isMandatory && <span className="text-danger"> *</span>}
                    <div className="font-mono text-xs text-ink-muted">{r.itemCode}</div>
                    {r.defectNo && <div className="text-xs text-danger">{t('bizGaps.inspection.defectRaised', { no: r.defectNo })}</div>}
                    {problem && <div className="text-xs text-danger">{t(`bizGaps.inspection.problems.${problem}`)}</div>}
                  </td>
                  <td>
                    <select className={inputCls} aria-label={`${t('bizGaps.inspection.result')} ${r.itemCode}`} value={d.result} disabled={locked}
                      onChange={(e) => set(r.templateItemId, { result: e.target.value })}>
                      <option value="">—</option>
                      {RESULT_VALUES.map((v) => <option key={v} value={v}>{t(`bizGaps.inspection.results.${v}`)}</option>)}
                    </select>
                    {editable && !locked && d.result === 'FAIL' && (
                      <label className="mt-1 flex items-center gap-1 text-xs">
                        <input type="checkbox" checked={d.defect.raise} onChange={(e) => set(r.templateItemId, { defect: { ...d.defect, raise: e.target.checked } })} />
                        {t('bizGaps.inspection.raiseDefect')}
                      </label>
                    )}
                    {d.defect.raise && d.result === 'FAIL' && !locked && (
                      <div className="mt-1 flex flex-col gap-1">
                        <select className={inputCls} aria-label={t('hdo.defect.category')} value={d.defect.categoryCode}
                          onChange={(e) => set(r.templateItemId, { defect: { ...d.defect, categoryCode: e.target.value } })}>
                          <option value="">{t('bizGaps.inspection.categoryFromTemplate')}</option>
                          {categories.data?.map((c) => <option key={c.id} value={c.categoryCode}>{c.categoryCode} – {c.categoryName}</option>)}
                        </select>
                        <select className={inputCls} aria-label={t('hdo.defect.severity')} value={d.defect.severity}
                          onChange={(e) => set(r.templateItemId, { defect: { ...d.defect, severity: e.target.value } })}>
                          <option value="">{t('bizGaps.inspection.severityFromCategory')}</option>
                          {SEVERITIES.map((s) => <option key={s} value={s}>{t(`hdo.severity.${s}`)}</option>)}
                        </select>
                        <label className="flex items-center gap-1 text-xs">
                          <input type="checkbox" checked={d.defect.blocksHandover}
                            onChange={(e) => set(r.templateItemId, { defect: { ...d.defect, blocksHandover: e.target.checked } })} />
                          {t('hdo.defect.blocksHandover')}
                        </label>
                      </div>
                    )}
                  </td>
                  <td>
                    {r.resultType === 'NUMBER' && (
                      <input className={`${inputCls} w-24`} inputMode="decimal" aria-label={`${t('bizGaps.inspection.value')} ${r.itemCode}`} value={d.numericValue} disabled={locked}
                        placeholder={[r.minValue, r.maxValue].some((v) => v != null) ? `${r.minValue ?? '…'}–${r.maxValue ?? '…'} ${r.unit ?? ''}` : r.unit ?? ''}
                        onChange={(e) => set(r.templateItemId, { numericValue: e.target.value })} />
                    )}
                    {r.resultType === 'TEXT' && (
                      <input className={inputCls} aria-label={`${t('bizGaps.inspection.value')} ${r.itemCode}`} value={d.textValue} disabled={locked} maxLength={1000}
                        onChange={(e) => set(r.templateItemId, { textValue: e.target.value })} />
                    )}
                  </td>
                  <td>
                    <input className={inputCls} aria-label={`${t('bizGaps.note')} ${r.itemCode}`} value={d.note} disabled={locked} maxLength={1000}
                      onChange={(e) => set(r.templateItemId, { note: e.target.value })} />
                  </td>
                  <td className="text-xs">
                    {r.photoDocumentIds.length > 0 && <div>{t('bizGaps.inspection.photos', { n: r.photoDocumentIds.length })}</div>}
                    {r.photoRequired !== 'NEVER' && <div className="text-ink-muted">{t(`hdoTpl.photoRule.${r.photoRequired}`)}</div>}
                    {!locked && (
                      <input type="file" accept="image/*" multiple aria-label={`${t('hdoTpl.photo')} ${r.itemCode}`} onChange={(e) => {
                        const list = Array.from(e.target.files ?? []);
                        setFiles((f) => ({ ...f, [r.templateItemId]: list }));
                        set(r.templateItemId, { photos: list.length });
                      }} />
                    )}
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>
      {(err || save.isError) && <ErrorState error={err ?? save.error} />}
      {act.isError && <ErrorState error={act.error} />}
      {editable && missing.length > 0 && <p className="text-xs text-ink-muted">{t('bizGaps.inspection.missing', { n: missing.length })}</p>}
      <div className="flex flex-wrap justify-end gap-2">
        <Button type="button" onClick={onClose}>{t('app.close')}</Button>
        {editable && (
          <>
            <Button loading={act.isPending} onClick={() => {
              const reason = window.prompt(t('bizGaps.inspection.cancelAsk')) ?? '';
              if (reason.trim()) act.mutate({ id: x.id, action: 'cancel', rowVersion: x.rowVersion, reason: reason.trim() });
            }}>{t('bizGaps.inspection.cancel')}</Button>
            <Button loading={busy} disabled={changed.length === 0 || problems.length > 0} onClick={() => void saveAll()}>
              {t('bizGaps.inspection.save', { n: changed.length })}
            </Button>
            <Button variant="primary" loading={act.isPending} disabled={changed.length > 0 || missing.length > 0} onClick={() => {
              if (window.confirm(t('bizGaps.inspection.completeAsk'))) act.mutate({ id: x.id, action: 'complete', rowVersion: x.rowVersion });
            }}>{t('bizGaps.inspection.complete')}</Button>
          </>
        )}
      </div>
      {editable && <p className="text-xs text-ink-muted">{t('bizGaps.inspection.hint', { unit: item.propertyCode ?? `#${item.propertyId}` })}</p>}
    </div>
  );
}
