import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, EmptyState, ErrorState, Field, Loading, cx } from '../../../design-system';
import {
  type CompareResult, type EdgeCase, type SimulationResult, compareVersions, edgeCases, formatValue, simulate, toInputs, useFormula, useFormulaVariables,
  useFormulas,
} from '../formulasApi';
import { inputCls, th } from './shared';
import { DateField } from '../../../design-system/DateInput';

const today = () => new Date().toISOString().slice(0, 10);
const ENGINE = 0; // "the version the engine would choose for the date"

/**
 * Formula simulator (ADR-091 §6): try a version (draft included) or the engine's choice for a date with sample inputs; see the result, every
 * variable value and where it came from, and each step; compare two versions on the same inputs; run the edge cases (zero, negative, missing,
 * around the effective dates). Nothing is stored.
 */
export function FormulaSimulatorPanel({ formulaId, versionId }: { formulaId?: number; versionId?: number }) {
  const { t } = useTranslation();
  const list = useFormulas('', '');
  const [fid, setFid] = useState<number | null>(formulaId ?? null);
  const detail = useFormula(fid);
  const vars = useFormulaVariables(false);
  const [vid, setVid] = useState<number>(versionId ?? ENGINE);
  const [vidB, setVidB] = useState<number | null>(null);
  const [asOf, setAsOf] = useState(today());
  const [values, setValues] = useState<Record<string, string>>({});
  const [refs, setRefs] = useState<Record<string, string>>({});
  const [showAll, setShowAll] = useState(false);
  const [result, setResult] = useState<SimulationResult | null>(null);
  const [compare, setCompare] = useState<CompareResult | null>(null);
  const [edges, setEdges] = useState<EdgeCase[] | null>(null);
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);

  const versions = detail.data?.versions ?? [];
  const chosen = versions.find((v) => v.id === vid);
  const used = new Set(chosen ? chosen.variables : versions.flatMap((v) => v.variables));
  const shown = (vars.data ?? []).filter((v) => showAll || used.has(v.code));
  const entityTypes = [...new Set(shown.filter((v) => v.sourceType === 'SYSTEM' && v.systemFieldKey).map((v) => v.systemFieldKey!.split('.')[0]!))];
  const request = () => ({
    asOf, inputs: toInputs(values, vars.data ?? []),
    entityRefs: Object.fromEntries(Object.entries(refs).filter(([, v]) => /^\d+$/.test(v.trim())).map(([k, v]) => [k, Number(v)])),
  });
  const go = async (what: 'run' | 'compare' | 'edges') => {
    setBusy(true);
    setError(null);
    try {
      const body = request();
      if (what === 'run') { setResult(await simulate(vid === ENGINE ? { ...body, formulaCode: detail.data!.code } : { ...body, versionId: vid })); setCompare(null); setEdges(null); }
      if (what === 'compare' && vidB !== null && vid !== ENGINE) { setCompare(await compareVersions({ ...body, versionIdA: vid, versionIdB: vidB })); }
      if (what === 'edges' && vid !== ENGINE) setEdges(await edgeCases({ ...body, versionId: vid }));
    } catch (e) {
      setError(e);
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="flex flex-col gap-4">
      <div className="flex flex-wrap items-end gap-3">
        {formulaId === undefined && (
          <label className="flex flex-col gap-1 text-sm font-medium">{t('formula.formula')}
            <select className={inputCls} value={fid ?? ''} onChange={(e) => { setFid(e.target.value ? Number(e.target.value) : null); setVid(ENGINE); setVidB(null); setResult(null); }}>
              <option value="">—</option>
              {list.data?.map((f) => <option key={f.id} value={f.id}>{f.code} – {f.name}</option>)}
            </select>
          </label>
        )}
        {fid !== null && (
          <label className="flex flex-col gap-1 text-sm font-medium">{t('formula.version')}
            <select className={inputCls} value={vid} onChange={(e) => setVid(Number(e.target.value))}>
              <option value={ENGINE}>{t('formula.engineChoice')}</option>
              {versions.map((v) => <option key={v.id} value={v.id}>v{v.versionNo} · {t(`formula.status${v.status}`)}</option>)}
            </select>
          </label>
        )}
        <DateField label={t('formula.asOf')} value={asOf} onChange={(e) => setAsOf(e.target.value)} />
      </div>
      {fid === null ? <EmptyState>{t('formula.pickFormula')}</EmptyState> : detail.isPending || vars.isPending ? <Loading /> : (
        <>
          <div>
            <div className="mb-2 flex items-center justify-between">
              <h3 className="text-sm font-semibold">{t('formula.inputs')}</h3>
              <label className="flex items-center gap-2 text-xs"><input type="checkbox" checked={showAll} onChange={(e) => setShowAll(e.target.checked)} />{t('formula.showAllVariables')}</label>
            </div>
            {shown.length === 0 ? <p className="text-sm text-ink-muted">{t('formula.noInputs')}</p> : (
              <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
                {shown.map((v) => v.dataType === 'BOOLEAN' ? (
                  <label key={v.code} className="flex flex-col gap-1 text-sm font-medium"><span className="font-mono">{v.code}</span>
                    <select className={inputCls} value={values[v.code] ?? ''} onChange={(e) => setValues({ ...values, [v.code]: e.target.value })}>
                      <option value="">{t('formula.blank')}</option><option value="true">TRUE</option><option value="false">FALSE</option>
                    </select>
                  </label>
                ) : (
                v.dataType === 'DATE' ? (
                  <DateField key={v.code} label={`${v.code}${v.isRequired ? ' *' : ''}`} title={v.name}
                    value={values[v.code] ?? ''}
                    placeholder={v.sourceType === 'SYSTEM' ? t('formula.fromSystem', { key: v.systemFieldKey }) : v.defaultValue ?? v.allowedValues?.join(' | ') ?? v.unit ?? ''}
                    onChange={(e) => setValues({ ...values, [v.code]: e.target.value })} />
                ) : (
                  <Field key={v.code} label={`${v.code}${v.isRequired ? ' *' : ''}`} title={v.name}
                    inputMode={v.dataType === 'DECIMAL' || v.dataType === 'INTEGER' ? 'decimal' : undefined} value={values[v.code] ?? ''}
                    placeholder={v.sourceType === 'SYSTEM' ? t('formula.fromSystem', { key: v.systemFieldKey }) : v.defaultValue ?? v.allowedValues?.join(' | ') ?? v.unit ?? ''}
                    onChange={(e) => setValues({ ...values, [v.code]: e.target.value })} />
                )
                ))}
                {entityTypes.map((et) => (
                  <Field key={et} label={t('formula.entityRef', { type: et })} inputMode="numeric" value={refs[et] ?? ''} onChange={(e) => setRefs({ ...refs, [et]: e.target.value })} />
                ))}
              </div>
            )}
          </div>
          <div className="flex flex-wrap items-end gap-2">
            <Button variant="primary" loading={busy} onClick={() => void go('run')}>{t('formula.run')}</Button>
            <Button disabled={vid === ENGINE || busy} onClick={() => void go('edges')}>{t('formula.edgeCases')}</Button>
            <select className={inputCls} value={vidB ?? ''} aria-label={t('formula.compareWith')} disabled={vid === ENGINE}
              onChange={(e) => setVidB(e.target.value ? Number(e.target.value) : null)}>
              <option value="">{t('formula.compareWith')}</option>
              {versions.filter((v) => v.id !== vid).map((v) => <option key={v.id} value={v.id}>v{v.versionNo} · {t(`formula.status${v.status}`)}</option>)}
            </select>
            <Button disabled={vid === ENGINE || vidB === null || busy} onClick={() => void go('compare')}>{t('formula.compare')}</Button>
          </div>
          {error !== null && <ErrorState error={error} />}
          {result && <ResultView r={result} />}
          {compare && (
            <div className="rounded-md border border-line p-3 text-sm">
              <div className="mb-2 font-semibold">{compare.sameValue ? t('formula.sameValue') : t('formula.differentValue', { diff: compare.difference ?? '—' })}</div>
              <div className="grid gap-3 md:grid-cols-2"><ResultView r={compare.a} /><ResultView r={compare.b} /></div>
            </div>
          )}
          {edges && (
            <table className="w-full text-sm">
              <thead><tr className={th}><th>{t('formula.scenario')}</th><th>{t('formula.variable')}</th><th>{t('formula.asOf')}</th><th>{t('formula.inEffect')}</th><th className="text-right">{t('formula.result')}</th></tr></thead>
              <tbody>{edges.map((e, i) => (
                <tr key={i} className="border-t border-line">
                  <td className="text-xs">{e.scenario}</td><td className="font-mono text-xs">{e.variable ?? ''}</td><td className="text-xs">{e.asOf}</td>
                  <td className="text-xs">{e.inEffect === null ? '' : e.inEffect ? '✓' : '✗'}</td>
                  <td className={cx('text-right text-xs tabular-nums', !e.ok && 'text-danger-fg')}>{e.ok ? formatValue(e.value, 'DECIMAL') : `${e.errorCode}: ${e.errorMessage}`}</td>
                </tr>
              ))}</tbody>
            </table>
          )}
        </>
      )}
    </div>
  );
}

function ResultView({ r }: { r: SimulationResult }) {
  const { t } = useTranslation();
  return (
    <div className="flex flex-col gap-2 text-sm">
      <div className={cx('rounded-md border p-3', r.ok ? 'border-line' : 'border-danger/40 bg-danger-soft text-danger-fg')}>
        {r.versionNo !== null && <div className="text-xs text-ink-muted">{r.formulaCode} v{r.versionNo} · {r.versionStatus}{r.applies === false && ` · ${t('formula.conditionFalse')}`}</div>}
        {r.ok ? <div className="text-lg font-semibold tabular-nums">{formatValue(r.value, r.resultType)} <span className="text-xs font-normal text-ink-muted">({r.value ?? 'null'})</span></div>
          : <div>{r.errorCode}: {r.errorMessage}{r.errorDetails && Object.entries(r.errorDetails).map(([k, v]) => <div key={k} className="text-xs">{k}: {v.join('; ')}</div>)}</div>}
      </div>
      {r.inputs && Object.keys(r.inputs).length > 0 && (
        <table className="w-full text-xs">
          <thead><tr className={th}><th>{t('formula.variable')}</th><th>{t('formula.dataType')}</th><th className="text-right">{t('formula.value')}</th><th>{t('formula.origin')}</th></tr></thead>
          <tbody>{Object.entries(r.inputs).map(([k, v]) => (
            <tr key={k} className="border-t border-line"><td className="font-mono">{k}</td><td>{v.type}</td><td className="text-right tabular-nums">{formatValue(v.value, v.type)}</td><td>{v.origin}</td></tr>
          ))}</tbody>
        </table>
      )}
      {r.trace.length > 0 && (
        <details>
          <summary className="cursor-pointer text-xs font-semibold">{t('formula.trace', { count: r.trace.length })}{r.traceTruncated && ` – ${t('formula.traceTruncated')}`}</summary>
          <table className="mt-1 w-full text-xs">
            <thead><tr className={th}><th>#</th><th>{t('formula.step')}</th><th>{t('formula.kind')}</th><th className="text-right">{t('formula.value')}</th></tr></thead>
            <tbody>{r.trace.map((s, i) => (
              <tr key={i} className="border-t border-line">
                <td className="text-ink-muted">{i + 1}</td>
                <td className="font-mono" style={{ paddingLeft: `${s.depth * 1}rem` }}>{s.depth > 0 && <span className="text-ink-muted">{s.formulaCode}: </span>}{s.text}</td>
                <td>{s.kind}</td>
                <td className="text-right tabular-nums">{formatValue(s.value, s.type)}</td>
              </tr>
            ))}</tbody>
          </table>
        </details>
      )}
    </div>
  );
}
