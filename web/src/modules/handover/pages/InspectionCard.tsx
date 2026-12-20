import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Badge, Button, Card, Checkbox, DataTable, Dialog, ErrorState, Input, Loading, Select, useConfirm, useToast, type DataColumn } from '../../../design-system';
import { uploadDocument } from '../../../platform/documents/upload';
import { formatDateTime } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import {
  SEVERITIES, type HandoverItem, type InspectionSummary, useChecklistTemplates, useDefectCategories, useInspection, useInspectionAction, useRecordResults, useStartInspection,
} from '../api';
import {
  RESULT_VALUES, draftChanged, draftOf, draftProblem, inspectionKinds, missingMandatory, purposeOfKind, resultPayload, type Inspection, type ResultDraft,
} from '../inspection';
import { PhotoPicker, ToggleGroup, type ToggleOption } from '../components/FieldKit';
import { HdoStatus } from './shared';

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
  const columns: DataColumn<InspectionSummary>[] = [
    { key: 'no', header: t('bizGaps.inspection.no'), cell: (x) => <span className="font-mono">{x.inspectionNo}</span> },
    { key: 'kind', header: t('bizGaps.inspection.kind'), value: (x) => t(`hdo.inspection.kind.${x.inspectionKind}`, { defaultValue: x.inspectionKind }) },
    { key: 'started', header: t('bizGaps.inspection.startedAt'), cell: (x) => <span className="num whitespace-nowrap">{formatDateTime(x.startedAt)}</span> },
    { key: 'status', header: t('bizGaps.status'), cell: (x) => <HdoStatus status={x.outcome ?? x.status} t={t} /> },
    { key: 'open', header: <span className="sr-only">{t('bizGaps.inspection.view')}</span>, align: 'right', cell: (x) => (
      <Button variant={x.status === 'IN_PROGRESS' && canPerform ? 'primary' : 'secondary'} className="min-h-11 sm:min-h-8" onClick={() => setOpenId(x.id)}>
        {x.status === 'IN_PROGRESS' && canPerform ? t('bizGaps.inspection.record') : t('bizGaps.inspection.view')}
      </Button>
    ) },
  ];
  return (
    <Card className="mt-4" title={t('bizGaps.inspection.title')} padding={item.inspections.length === 0 ? 'md' : 'none'}
      actions={canPerform && item.isActive && kinds.length > 0 && !hasOpen && <Button onClick={() => setStarting(true)}>{t('bizGaps.inspection.start')}</Button>}>
      {item.inspections.length === 0 ? <p className="text-sm text-ink-muted">{t('bizGaps.inspection.none')}</p> : (
        <DataTable caption={t('bizGaps.inspection.title')} columns={columns} rows={item.inspections} rowKey={(x) => x.id}
          onRowClick={(x) => setOpenId(x.id)} rowLabel={(x) => x.inspectionNo} />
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
        <Select label={t('bizGaps.inspection.kind')} value={kind} onChange={(e) => { setKind(e.target.value); setTemplateId(''); }}
          options={kinds.map((k) => ({ value: k, label: t(`hdo.inspection.kind.${k}`) }))} />
        <Select label={t('bizGaps.inspection.template')} value={templateId} required onChange={(e) => setTemplateId(e.target.value)}
          placeholder={templates.isPending ? t('app.loading') : t('bizGaps.choose')}
          options={options.map((x) => ({ value: String(x.id), label: `${x.templateCode} v${x.versionNo} – ${x.templateName}` }))}
          error={templates.data && options.length === 0 ? t('bizGaps.inspection.noTemplate') : undefined} />
        <Input label={t('bizGaps.note')} value={note} maxLength={2000} onChange={(e) => setNote(e.target.value)} />
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-col-reverse gap-2 sm:flex-row sm:justify-end">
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
  const ask = useConfirm();
  const toast = useToast();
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
  const setPhotos = (itemId: number, list: File[]) => {
    setFiles((f) => ({ ...f, [itemId]: list }));
    set(itemId, { photos: list.length });
  };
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
      toast.show({ tone: 'success', title: t('hdo.mobile.saved', { n: results.length }) });
    } catch (e) { setErr(e); } finally { setBusy(false); }
  };
  const resultOptions: ToggleOption[] = RESULT_VALUES.map((v) => ({ value: v, label: t(`bizGaps.inspection.results.${v}`),
    tone: v === 'PASS' ? 'success' : v === 'FAIL' ? 'danger' : 'neutral' }));
  const areas = [...new Set(x.results.map((r) => r.areaCode))];
  const checkedCount = x.results.filter((r) => { const d = drafts[r.templateItemId]!; return d.result !== '' && d.result !== 'NOT_CHECKED'; }).length;
  return (
    <div className="flex flex-col gap-3">
      <p className="flex flex-wrap items-center gap-2 text-sm">
        <HdoStatus status={x.outcome ?? x.status} t={t} /> {t(`hdo.inspection.kind.${x.inspectionKind}`, { defaultValue: x.inspectionKind })} · <span className="num">{formatDateTime(x.startedAt)}</span>
        {x.cancelReason && <span className="text-ink-muted">· {x.cancelReason}</span>}
        <span className="num ml-auto text-caption text-ink-muted" data-testid="hdo-checked-count">{t('hdo.mobile.progress', { done: checkedCount, total: x.results.length })}</span>
      </p>
      {/* One card per checklist item, grouped by area: large result toggles, value, note and photos – one column on phones. */}
      <div className="-mx-1 flex max-h-[60vh] flex-col gap-4 overflow-y-auto px-1 overscroll-contain">
        {areas.map((area) => (
          <section key={area} aria-label={`${t('hdoTpl.area')} ${area}`} className="flex flex-col gap-2">
            <h3 className="sticky top-0 z-10 bg-surface-elevated/95 py-1 font-mono text-caption font-semibold uppercase text-ink-muted backdrop-blur">{t('hdoTpl.area')} {area}</h3>
            {x.results.filter((r) => r.areaCode === area).map((r) => {
              const d = drafts[r.templateItemId]!;
              const locked = !editable || r.defectId !== null;
              const problem = draftChanged(r, d) ? draftProblem(r, d) : null;
              return (
                <article key={r.templateItemId} aria-label={`${r.itemCode} ${r.itemName}`}
                  className={problem ? 'rounded-lg border border-danger/50 bg-surface p-3' : 'rounded-lg border border-line bg-surface p-3'}>
                  <div className="mb-2 flex flex-wrap items-start gap-x-2 gap-y-1">
                    <div className="min-w-0 flex-1">
                      <p className="text-sm font-medium text-ink">{r.itemName}{r.isMandatory && <span className="text-danger-fg" aria-label={t('hdoTpl.mandatory')}> *</span>}</p>
                      <p className="font-mono text-caption text-ink-muted">{r.itemCode}</p>
                    </div>
                    {r.photoRequired !== 'NEVER' && <Badge size="sm" tone="info">{t('hdoTpl.photo')}: {t(`hdoTpl.photoRule.${r.photoRequired}`)}</Badge>}
                    {r.photoDocumentIds.length > 0 && <Badge size="sm">{t('bizGaps.inspection.photos', { n: r.photoDocumentIds.length })}</Badge>}
                  </div>
                  {r.defectNo && <p className="mb-2 text-caption text-danger-fg">{t('bizGaps.inspection.defectRaised', { no: r.defectNo })}</p>}
                  <ToggleGroup label={`${t('bizGaps.inspection.result')} ${r.itemCode}`} hideLabel value={d.result} options={resultOptions} disabled={locked}
                    onChange={(v) => set(r.templateItemId, { result: v })} />
                  <div className="mt-2 grid grid-cols-1 gap-2 sm:grid-cols-2">
                    {r.resultType === 'NUMBER' && (
                      <Input label={`${t('bizGaps.inspection.value')} ${r.itemCode}`} hideLabel inputMode="decimal" numeric value={d.numericValue} disabled={locked}
                        suffix={r.unit ?? undefined}
                        placeholder={[r.minValue, r.maxValue].some((v) => v != null) ? `${r.minValue ?? '…'}–${r.maxValue ?? '…'}` : t('bizGaps.inspection.value')}
                        onChange={(e) => set(r.templateItemId, { numericValue: e.target.value })} />
                    )}
                    {r.resultType === 'TEXT' && (
                      <Input label={`${t('bizGaps.inspection.value')} ${r.itemCode}`} hideLabel value={d.textValue} disabled={locked} maxLength={1000}
                        placeholder={t('bizGaps.inspection.value')} onChange={(e) => set(r.templateItemId, { textValue: e.target.value })} />
                    )}
                    <Input label={`${t('bizGaps.note')} ${r.itemCode}`} hideLabel value={d.note} disabled={locked} maxLength={1000} placeholder={t('bizGaps.note')}
                      onChange={(e) => set(r.templateItemId, { note: e.target.value })} />
                  </div>
                  {editable && !locked && d.result === 'FAIL' && (
                    <div className="mt-2 flex flex-col gap-2 rounded-md bg-surface-2 p-2">
                      <Checkbox label={t('bizGaps.inspection.raiseDefect')} checked={d.defect.raise}
                        onChange={(e) => set(r.templateItemId, { defect: { ...d.defect, raise: e.target.checked } })} />
                      {d.defect.raise && (
                        <div className="grid grid-cols-1 gap-2 sm:grid-cols-2">
                          <Select label={t('hdo.defect.category')} value={d.defect.categoryCode} placeholder={t('bizGaps.inspection.categoryFromTemplate')}
                            options={(categories.data ?? []).map((c) => ({ value: c.categoryCode, label: `${c.categoryCode} – ${c.categoryName}` }))}
                            onChange={(e) => set(r.templateItemId, { defect: { ...d.defect, categoryCode: e.target.value } })} />
                          <Select label={t('hdo.defect.severity')} value={d.defect.severity} placeholder={t('bizGaps.inspection.severityFromCategory')}
                            options={SEVERITIES.map((sv) => ({ value: sv, label: t(`hdo.severity.${sv}`) }))}
                            onChange={(e) => set(r.templateItemId, { defect: { ...d.defect, severity: e.target.value } })} />
                          <Checkbox className="sm:col-span-2" label={t('hdo.defect.blocksHandover')} checked={d.defect.blocksHandover}
                            onChange={(e) => set(r.templateItemId, { defect: { ...d.defect, blocksHandover: e.target.checked } })} />
                        </div>
                      )}
                    </div>
                  )}
                  {!locked && (
                    <div className="mt-2">
                      <PhotoPicker compact label={`${t('hdoTpl.photo')} ${r.itemCode}`} accept="image/*" files={files[r.templateItemId] ?? []}
                        onChange={(list) => setPhotos(r.templateItemId, list)} />
                    </div>
                  )}
                  {problem && <p role="status" className="mt-2 text-caption text-danger-fg">{t(`bizGaps.inspection.problems.${problem}`)}</p>}
                </article>
              );
            })}
          </section>
        ))}
      </div>
      {(err || save.isError) && <ErrorState error={err ?? save.error} />}
      {act.isError && <ErrorState error={act.error} />}
      {editable && missing.length > 0 && <p className="text-caption text-ink-muted">{t('bizGaps.inspection.missing', { n: missing.length })}</p>}
      <div className="flex flex-col-reverse gap-2 border-t border-line pt-3 sm:flex-row sm:flex-wrap sm:justify-end [&_button]:min-h-11 sm:[&_button]:min-h-8">
        <Button type="button" onClick={onClose}>{t('app.close')}</Button>
        {editable && (
          <>
            <Button loading={act.isPending} onClick={async () => {
              const reason = (await ask.prompt({ title: t('bizGaps.inspection.cancel'), label: t('bizGaps.inspection.cancelAsk'), confirmLabel: t('bizGaps.inspection.cancel'),
                tone: 'danger', maxLength: 1000 })) ?? '';
              if (reason.trim()) act.mutate({ id: x.id, action: 'cancel', rowVersion: x.rowVersion, reason: reason.trim() });
            }}>{t('bizGaps.inspection.cancel')}</Button>
            <Button loading={busy} disabled={changed.length === 0 || problems.length > 0} onClick={() => void saveAll()}>
              {t('bizGaps.inspection.save', { n: changed.length })}
            </Button>
            <Button variant="primary" loading={act.isPending} disabled={changed.length > 0 || missing.length > 0} onClick={async () => {
              if (await ask.confirm({ title: t('bizGaps.inspection.completeAsk'), confirmLabel: t('bizGaps.inspection.complete') }))
                act.mutate({ id: x.id, action: 'complete', rowVersion: x.rowVersion },
                  { onSuccess: () => toast.show({ tone: 'success', title: t('hdo.mobile.done', { action: t('bizGaps.inspection.complete') }) }) });
            }}>{t('bizGaps.inspection.complete')}</Button>
          </>
        )}
      </div>
      {editable && <p className="text-caption text-ink-muted">{t('bizGaps.inspection.hint', { unit: item.propertyCode ?? `#${item.propertyId}` })}</p>}
    </div>
  );
}
