import { useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, Dialog, ErrorState, Field, Loading, cx, useConfirm } from '../../../design-system';
import { useCan } from '../../../platform/permissions/useCan';
import {
  type FormulaCatalog, type FormulaDetail, type FormulaVersion, type ValidateResult, type VersionAction, type VersionDraft, emptyVersionDraft,
  functionToken, highlight, insertToken, lineColumn, useDeleteDraft, useFormula, useFormulaVariables, useFormulas, useSaveVersion, useVersionAction,
  validateFormula, versionBody, versionToDraft,
} from '../formulasApi';
import { FormulaSimulatorPanel } from './FormulaSimulatorPanel';
import { inputCls, th } from './shared';
import { LegalEntityPicker, ProjectPicker } from '../../../platform/pickers';
import { DateField } from '../../../design-system/DateInput';

const today = () => new Date().toISOString().slice(0, 10);
const statusCls: Record<string, string> = {
  DRAFT: 'bg-surface-2 text-ink-muted', PENDING: 'bg-warning-soft text-warning-fg', APPROVED: 'bg-success-soft text-success-fg', EXPIRED: 'bg-surface-2 text-ink-muted line-through',
};

/** One formula: version history with the confirm / expire / rollback actions, and the builder for a draft (palette, inline errors from the server's parser). */
export function FormulaBuilder({ id, catalog, onBack }: { id: number; catalog: FormulaCatalog; onBack: () => void }) {
  const { t } = useTranslation();
  const detail = useFormula(id);
  const [editing, setEditing] = useState<{ version: FormulaVersion | null } | null>(null);
  const [simulating, setSimulating] = useState<number | null>(null);
  if (detail.isPending) return <Loading />;
  if (detail.isError) return <ErrorState error={detail.error} onRetry={() => void detail.refetch()} />;
  const f = detail.data;
  return (
    <div className="flex flex-col gap-4">
      <div><Button variant="ghost" onClick={onBack}>← {t('app.back')}</Button></div>
      <Card title={<span><span className="font-mono">{f.code}</span> · {f.name}</span>}>
        <dl className="grid grid-cols-2 gap-2 text-sm md:grid-cols-4">
          <div><dt className="text-xs text-ink-muted">{t('formula.group')}</dt><dd>{catalog.groups.find((g) => g.code === f.groupCode)?.name ?? f.groupCode}</dd></div>
          <div><dt className="text-xs text-ink-muted">{t('formula.resultType')}</dt><dd>{f.resultType}{f.unit ? ` · ${f.unit}` : ''}</dd></div>
          <div className="col-span-2"><dt className="text-xs text-ink-muted">{t('formula.description')}</dt><dd>{f.description ?? '—'}</dd></div>
        </dl>
      </Card>
      <Versions detail={f} onEdit={(v) => setEditing({ version: v })} onNew={() => setEditing({ version: null })} onSimulate={setSimulating} />
      {editing && <VersionEditor key={editing.version?.id ?? 'new'} detail={f} catalog={catalog} version={editing.version} onClose={() => setEditing(null)} />}
      {simulating !== null && (
        <Card title={t('formula.tabSimulator')} actions={<Button variant="ghost" onClick={() => setSimulating(null)}>{t('app.close')}</Button>}>
          <FormulaSimulatorPanel key={simulating} formulaId={f.id} versionId={simulating} />
        </Card>
      )}
    </div>
  );
}

function Versions({ detail, onEdit, onNew, onSimulate }: { detail: FormulaDetail; onEdit: (v: FormulaVersion) => void; onNew: () => void;
  onSimulate: (id: number) => void }) {
  const { t } = useTranslation();
  const canManage = useCan('core.formula.manage');
  const canSimulate = useCan('core.formula.simulate');
  const act = useVersionAction();
  const del = useDeleteDraft();
  const [rollingBack, setRollingBack] = useState<FormulaVersion | null>(null);
  const [retiring, setRetiring] = useState<FormulaVersion | null>(null);
  const { confirm } = useConfirm();
  const run = async (v: FormulaVersion, action: VersionAction, body?: Record<string, unknown>) => {
    if (action === 'confirm' && !(await confirm({ title: t('formula.confirmVersion'), message: t('formula.confirmConfirm', { no: v.versionNo, from: v.effectiveFrom }), confirmLabel: t('formula.confirmVersion') }))) return;
    act.mutate({ id: v.id, action, body });
  };
  return (
    <Card title={t('formula.versions')} actions={canManage && <Button variant="primary" onClick={onNew}>{t('formula.newVersion')}</Button>}>
      <p className="mb-3 text-xs text-ink-muted">{t('formula.versionsHint')}</p>
      {[act, del].map((m, n) => m.isError && <div key={n} className="mb-3"><ErrorState error={m.error} /></div>)}
      {detail.versions.length === 0 ? <p className="text-sm text-ink-muted">{t('formula.noVersions')}</p> : (
        <table className="w-full text-sm">
          <thead><tr className={th}>
            <th>{t('formula.version')}</th><th>{t('formula.status')}</th><th>{t('formula.expression')}</th><th>{t('formula.effective')}</th>
            <th>{t('formula.scope')}</th><th>{t('formula.legalBasis')}</th><th />
          </tr></thead>
          <tbody>{detail.versions.map((v) => (
            <tr key={v.id} className="border-t border-line align-top">
              <td className="whitespace-nowrap">v{v.versionNo}{v.sourceVersionId !== null && <span className="block text-xs text-ink-muted">{t('formula.rolledBackFrom', { id: v.sourceVersionId })}</span>}</td>
              <td><span className={cx('lb-pill', statusCls[v.status])}>{t(`formula.status${v.status}`)}</span>
                {v.approvedAt && <span className="mt-1 block text-xs text-ink-muted">{t('formula.confirmedAt', { at: v.approvedAt.slice(0, 16).replace('T', ' '), by: v.approvedBy ?? '' })}</span>}
                {v.returnNote && <span className="mt-1 block text-xs text-danger-fg">{v.returnNote}</span>}
                {v.expireReason && <span className="mt-1 block text-xs text-ink-muted">{t('formula.expireReasonShown', { reason: v.expireReason })}</span>}</td>
              <td className="max-w-md">
                <code className="block whitespace-pre-wrap break-all text-xs">{v.expression}</code>
                {v.conditionExpression && <code className="block whitespace-pre-wrap break-all text-xs text-ink-muted">{t('formula.when')}: {v.conditionExpression}</code>}
              </td>
              <td className="whitespace-nowrap text-xs">{v.effectiveFrom} → {v.effectiveTo ?? '∞'}</td>
              <td className="text-xs">{v.scopeProjectId ? t('formula.scopeProject', { id: v.scopeProjectId }) : v.scopeLegalEntityId ? t('formula.scopeLe', { id: v.scopeLegalEntityId }) : t('formula.scopeTenant')}</td>
              <td className="max-w-xs text-xs">{v.legalBasis ?? ''}</td>
              <td className="whitespace-nowrap text-right">
                {canSimulate && <Button variant="ghost" onClick={() => onSimulate(v.id)}>{t('formula.simulate')}</Button>}
                {canManage && v.status === 'DRAFT' && <>
                  <Button variant="ghost" onClick={() => onEdit(v)}>{t('formula.edit')}</Button>
                  <Button variant="primary" onClick={() => void run(v, 'confirm')}>{t('formula.confirmVersion')}</Button>
                  <Button variant="ghost" onClick={async () => { if (await confirm({ title: t('formula.delete'), message: t('formula.confirmDelete'), confirmLabel: t('formula.delete'), tone: 'danger' })) del.mutate(v.id); }}>{t('formula.delete')}</Button>
                </>}
                {canManage && v.status === 'PENDING' && <Button variant="ghost" onClick={() => void run(v, 'confirm')}>{t('formula.confirmVersion')}</Button>}
                {canManage && v.status === 'APPROVED' && <Button variant="ghost" onClick={() => setRetiring(v)}>{t('formula.expire')}</Button>}
                {canManage && v.status !== 'DRAFT' && <Button variant="ghost" onClick={() => setRollingBack(v)}>{t('formula.rollback')}</Button>}
              </td>
            </tr>
          ))}</tbody>
        </table>
      )}
      {retiring && <RetireDialog version={retiring} onClose={() => setRetiring(null)}
        onOk={(reason, retireFrom) => { void run(retiring, 'expire', { reason, retireFrom }); setRetiring(null); }} />}
      {rollingBack && <RollbackDialog version={rollingBack} onClose={() => setRollingBack(null)}
        onOk={(effectiveFrom) => { void run(rollingBack, 'rollback', { effectiveFrom }); setRollingBack(null); }} />}
    </Card>
  );
}

/** ADR-094 (BQ-202): "cho hết hiệu lực" – a reason and the first day the version no longer applies (today or later, never back-dated). The server
 *  refuses (FORMULA_RETIRE_IN_USE) while an approved payment method or another formula still uses it without a confirmed successor version. */
function RetireDialog({ version, onClose, onOk }: { version: FormulaVersion; onClose: () => void; onOk: (reason: string, retireFrom: string) => void }) {
  const { t } = useTranslation();
  const [reason, setReason] = useState('');
  const [from, setFrom] = useState(today());
  return (
    <Dialog open title={t('formula.retireTitle', { no: version.versionNo })} onClose={onClose}>
      <div className="flex flex-col gap-3">
        <p className="text-sm text-ink-muted">{t('formula.retireHint')}</p>
        <label className="block text-sm">{t('formula.retireReason')}
          <textarea className={inputCls} rows={3} maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} /></label>
        <DateField label={t('formula.retireFrom')} min={today()} value={from} onChange={(e) => setFrom(e.target.value)} />
        <div className="flex justify-end gap-2">
          <Button onClick={onClose}>{t('app.cancel')}</Button>
          <Button variant="primary" disabled={reason.trim().length === 0 || from < today()} onClick={() => onOk(reason.trim(), from)}>{t('formula.expire')}</Button>
        </div>
      </div>
    </Dialog>
  );
}

function RollbackDialog({ version, onClose, onOk }: { version: FormulaVersion; onClose: () => void; onOk: (effectiveFrom: string) => void }) {
  const { t } = useTranslation();
  const [from, setFrom] = useState(today());
  return (
    <Dialog open title={t('formula.rollbackTitle', { no: version.versionNo })} onClose={onClose}>
      <div className="flex flex-col gap-3">
        <p className="text-sm text-ink-muted">{t('formula.rollbackHint')}</p>
        <DateField label={t('formula.effectiveFrom')} value={from} onChange={(e) => setFrom(e.target.value)} />
        <div className="flex justify-end gap-2">
          <Button onClick={onClose}>{t('app.cancel')}</Button>
          <Button variant="primary" onClick={() => onOk(from)}>{t('formula.rollback')}</Button>
        </div>
      </div>
    </Dialog>
  );
}

// -------------------------------------------------------------------------------------------------------------------------- the builder

type Target = 'expression' | 'conditionExpression';

function VersionEditor({ detail, catalog, version, onClose }: { detail: FormulaDetail; catalog: FormulaCatalog; version: FormulaVersion | null;
  onClose: () => void }) {
  const { t } = useTranslation();
  const vars = useFormulaVariables(false);
  const others = useFormulas('', '');
  const save = useSaveVersion();
  const latest = detail.versions[0];
  const [d, setD] = useState<VersionDraft>(() => version ? versionToDraft(version)
    : latest ? { ...versionToDraft(latest), effectiveFrom: today(), effectiveTo: '', changeNote: '' } : emptyVersionDraft(today()));
  const [target, setTarget] = useState<Target>('expression');
  const [paletteSearch, setPaletteSearch] = useState('');
  const [check, setCheck] = useState<ValidateResult | null>(null);
  const exprRef = useRef<HTMLTextAreaElement>(null);
  const condRef = useRef<HTMLTextAreaElement>(null);

  // Syntax / type check against the dictionary while typing (debounced; the server's parser is the only one).
  useEffect(() => {
    if (!d.expression.trim()) { setCheck(null); return; }
    let live = true;
    const h = window.setTimeout(() => {
      validateFormula({ formulaCode: detail.code, expression: d.expression, conditionExpression: d.conditionExpression.trim() || null, resultType: detail.resultType,
        resultDecimals: d.resultDecimals.trim() === '' ? null : Number(d.resultDecimals), roundingMode: d.roundingMode })
        .then((r) => live && setCheck(r)).catch(() => live && setCheck(null));
    }, 400);
    return () => { live = false; window.clearTimeout(h); };
  }, [d.expression, d.conditionExpression, d.resultDecimals, d.roundingMode, detail.code, detail.resultType]);

  const insert = (token: string, back = 0) => {
    const el = (target === 'expression' ? exprRef : condRef).current;
    const text = d[target];
    const r = insertToken(text, el?.selectionStart ?? text.length, el?.selectionEnd ?? text.length, token);
    setD({ ...d, [target]: r.text });
    requestAnimationFrame(() => { el?.focus(); el?.setSelectionRange(r.caret - back, r.caret - back); });
  };
  const q = paletteSearch.trim().toUpperCase();
  const match = (s: string) => !q || s.toUpperCase().includes(q);
  const submit = () => save.mutate({ formulaId: detail.id, versionId: version?.id ?? null, body: versionBody(d, version?.rowVersion) }, { onSuccess: onClose });
  const set = (k: keyof VersionDraft) => (e: { target: { value: string } }) => setD({ ...d, [k]: e.target.value });

  return (
    <Card title={version ? t('formula.editDraft', { no: version.versionNo }) : t('formula.newVersion')}>
      <div className="grid gap-4 lg:grid-cols-[16rem_1fr]">
        <aside aria-label={t('formula.palette')} className="flex max-h-[32rem] flex-col gap-2 overflow-y-auto rounded-md border border-line p-2 text-sm">
          <input className={inputCls} value={paletteSearch} onChange={(e) => setPaletteSearch(e.target.value)} placeholder={t('formula.paletteSearch')} aria-label={t('formula.paletteSearch')} />
          <PaletteGroup title={t('formula.paletteOperators')}>
            {catalog.operators.map((o) => <Chip key={o} onClick={() => insert(o)} draggable={o}>{o}</Chip>)}
            <Chip onClick={() => insert('(')} draggable="(">(</Chip><Chip onClick={() => insert(')')} draggable=")">)</Chip>
          </PaletteGroup>
          <PaletteGroup title={t('formula.paletteVariables')}>
            {catalog.builtInVariables.filter((v) => match(v.code)).map((v) => <Chip key={v.code} title={v.name} onClick={() => insert(v.code)} draggable={v.code}>{v.code}</Chip>)}
            {vars.data?.filter((v) => match(v.code) || match(v.name)).map((v) => (
              <Chip key={v.code} title={`${v.name} · ${v.dataType}${v.unit ? ` · ${v.unit}` : ''}`} onClick={() => insert(v.code)} draggable={v.code}>{v.code}</Chip>
            ))}
          </PaletteGroup>
          <PaletteGroup title={t('formula.paletteFunctions')}>
            {catalog.functions.filter((fn) => fn.name !== 'FORMULA' && match(fn.name)).map((fn) => {
              const tk = functionToken(fn.name);
              return <Chip key={fn.name} title={`${fn.signature} – ${fn.description}`} onClick={() => insert(tk.token, tk.back)} draggable={tk.token}>{fn.name}</Chip>;
            })}
          </PaletteGroup>
          <PaletteGroup title={t('formula.paletteFormulas')}>
            {others.data?.filter((o) => o.code !== detail.code && match(o.code)).map((o) => (
              <Chip key={o.code} title={o.name} onClick={() => insert(`FORMULA("${o.code}")`)} draggable={`FORMULA("${o.code}")`}>{o.code}</Chip>
            ))}
          </PaletteGroup>
          <p className="text-xs text-ink-muted">{t('formula.paletteHint')}</p>
        </aside>
        <div className="flex flex-col gap-3">
          <ExpressionBox label={t('formula.expression')} value={d.expression} refEl={exprRef} onFocus={() => setTarget('expression')}
            onChange={(v) => setD({ ...d, expression: v })} errors={check?.expressionErrors ?? []} onDropToken={(tk) => { setTarget('expression'); setD({ ...d, expression: insertToken(d.expression, d.expression.length, d.expression.length, tk).text }); }} />
          <ExpressionBox label={t('formula.condition')} hint={t('formula.conditionHint')} value={d.conditionExpression} refEl={condRef} rows={2}
            onFocus={() => setTarget('conditionExpression')} onChange={(v) => setD({ ...d, conditionExpression: v })} errors={check?.conditionErrors ?? []}
            onDropToken={(tk) => setD({ ...d, conditionExpression: insertToken(d.conditionExpression, d.conditionExpression.length, d.conditionExpression.length, tk).text })} />
          {check && (
            <p role="status" className={cx('text-xs', check.ok ? 'text-success-fg' : 'text-danger-fg')}>
              {check.ok ? t('formula.checkOk', { type: check.expressionType ?? '' }) : t('formula.checkFailed')}
              {check.variables.length > 0 && <span className="text-ink-muted"> · {t('formula.uses')}: {check.variables.join(', ')}</span>}
              {check.formulas.length > 0 && <span className="text-ink-muted"> · {t('formula.calls')}: {check.formulas.join(', ')}</span>}
            </p>
          )}
          <div className="grid grid-cols-2 gap-3 md:grid-cols-4">
            <DateField label={t('formula.effectiveFrom')} value={d.effectiveFrom} onChange={set('effectiveFrom')} />
            <DateField label={t('formula.effectiveTo')} value={d.effectiveTo} onChange={set('effectiveTo')} />
            <Field label={t('formula.decimals')} type="number" min={-12} max={10} value={d.resultDecimals} onChange={set('resultDecimals')} placeholder={t('formula.noRounding')} />
            <label className="flex flex-col gap-1 text-sm font-medium">{t('formula.rounding')}
              <select className={inputCls} value={d.roundingMode} onChange={set('roundingMode')}>
                {catalog.roundingModes.map((m) => <option key={m} value={m}>{m}</option>)}
              </select>
              <span className="text-xs font-normal text-ink-muted">{t('formula.roundingHint')}</span>
            </label>
            <LegalEntityPicker label={t('pickers.label.legalEntityScope')} placeholder={t('formula.scopeTenant')}
              value={d.scopeLegalEntityId ? Number(d.scopeLegalEntityId) : null} onChange={(v) => setD({ ...d, scopeLegalEntityId: v === null ? '' : String(v) })} />
            <ProjectPicker label={t('pickers.label.projectScope')} placeholder={t('formula.scopeTenant')}
              value={d.scopeProjectId ? Number(d.scopeProjectId) : null} onChange={(v) => setD({ ...d, scopeProjectId: v === null ? '' : String(v) })} />
          </div>
          <p className="text-xs text-ink-muted">{t('formula.decimalsHint')}</p>
          <Field label={t('formula.legalBasis')} value={d.legalBasis} onChange={set('legalBasis')} placeholder={t('formula.legalBasisPlaceholder')} />
          <Field label={t('formula.changeNote')} value={d.changeNote} onChange={set('changeNote')} />
          {save.isError && <ErrorState error={save.error} />}
          <div className="flex justify-end gap-2">
            <Button onClick={onClose}>{t('app.cancel')}</Button>
            <Button variant="primary" loading={save.isPending} disabled={!d.expression.trim() || !d.effectiveFrom} onClick={submit}>{t('formula.saveDraft')}</Button>
          </div>
        </div>
      </div>
    </Card>
  );
}

function PaletteGroup({ title, children }: { title: string; children: React.ReactNode }) {
  return (
    <section>
      <h3 className="mb-1 text-xs font-semibold uppercase text-ink-muted">{title}</h3>
      <div className="flex flex-wrap gap-1">{children}</div>
    </section>
  );
}

/** A palette entry: click inserts at the caret; it can also be dragged onto an expression box (appended at the end). */
function Chip({ children, onClick, title, draggable }: { children: React.ReactNode; onClick: () => void; title?: string; draggable: string }) {
  return (
    <button type="button" title={title} onClick={onClick} draggable onDragStart={(e) => e.dataTransfer.setData('text/x-formula-token', draggable)}
      className="rounded border border-line bg-surface-2 px-1.5 py-0.5 font-mono text-xs hover:border-primary">
      {children}
    </button>
  );
}

function ExpressionBox({ label, hint, value, onChange, onFocus, errors, refEl, rows = 4, onDropToken }: { label: string; hint?: string; value: string;
  onChange: (v: string) => void; onFocus: () => void; errors: ValidateResult['expressionErrors']; refEl: React.RefObject<HTMLTextAreaElement>; rows?: number;
  onDropToken: (token: string) => void }) {
  const { t } = useTranslation();
  const segments = highlight(value, errors);
  return (
    <div className="flex flex-col gap-1">
      <label className="text-sm font-medium">{label}
        <textarea ref={refEl} rows={rows} spellCheck={false} value={value} onFocus={onFocus} onChange={(e) => onChange(e.target.value)}
          aria-invalid={errors.length > 0 || undefined}
          onDragOver={(e) => { if (e.dataTransfer.types.includes('text/x-formula-token')) e.preventDefault(); }}
          onDrop={(e) => { const tk = e.dataTransfer.getData('text/x-formula-token'); if (tk) { e.preventDefault(); onDropToken(tk); } }}
          className={cx(inputCls, 'mt-1 w-full font-mono', errors.length > 0 && 'border-danger')} />
      </label>
      {hint && <span className="text-xs text-ink-muted">{hint}</span>}
      {errors.length > 0 && (
        <>
          <pre aria-hidden className="whitespace-pre-wrap break-all rounded bg-surface-2 p-2 font-mono text-xs">
            {segments.map((s, i) => s.error ? <mark key={i} title={s.error.message} className="rounded-sm bg-danger-soft text-danger-fg underline decoration-wavy">{s.text}</mark> : <span key={i}>{s.text}</span>)}
          </pre>
          <ul className="text-xs text-danger-fg">
            {errors.map((e, i) => {
              const lc = lineColumn(value, e.position);
              return <li key={i}>{t('formula.errorAt', { line: lc.line, column: lc.column })}: {e.message} <span className="opacity-70">({e.code})</span></li>;
            })}
          </ul>
        </>
      )}
    </div>
  );
}
