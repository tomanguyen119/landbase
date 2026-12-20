import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, Dialog, EmptyState, ErrorState, Field, Loading, PageHeader, cx } from '../../../design-system';
import { useCan } from '../../../platform/permissions/useCan';
import {
  type FormulaCatalog, type FormulaDataType, type FormulaVariable, type ReplayResult, formatValue, replaySnapshot, useCopySample, useFormulaCatalog,
  useFormulaVariables, useFormulas, useSaveFormula, useSaveVariable, useSetVariableActive, useSnapshots,
} from '../formulasApi';
import { FormulaBuilder } from './FormulaBuilder';
import { FormulaSimulatorPanel } from './FormulaSimulatorPanel';
import { inputCls, th } from './shared';
import { DateField } from '../../../design-system/DateInput';

type Tab = 'formulas' | 'variables' | 'simulator' | 'snapshots';
const today = () => new Date().toISOString().slice(0, 10);

/**
 * "Công thức tính" (ADR-091): every price / tax / fee / allocation formula is configured here, never in code. A formula has versions; only an
 * APPROVED version (four eyes, workflow FORMULA_VERSION) is used by the system, chosen by its effective dates. Policy changes = a new version.
 * Nothing is pre-configured: the owner's examples are "mẫu tham khảo" that can only be copied into a draft.
 */
export function FormulasPage() {
  const { t } = useTranslation();
  const catalog = useFormulaCatalog();
  const canSimulate = useCan('core.formula.simulate');
  const [tab, setTab] = useState<Tab>('formulas');
  const [selected, setSelected] = useState<number | null>(null);
  const tabs: Array<[Tab, string]> = [['formulas', t('formula.tabFormulas')], ['variables', t('formula.tabVariables')],
    ...(canSimulate ? [['simulator', t('formula.tabSimulator')] as [Tab, string]] : []), ['snapshots', t('formula.tabSnapshots')]];
  return (
    <>
      <PageHeader title={t('formula.title')} />
      <p className="mb-3 text-sm text-ink-muted">{t('formula.hint')}</p>
      <div role="tablist" className="mb-4 flex flex-wrap gap-1 border-b border-line">
        {tabs.map(([k, label]) => (
          <button key={k} role="tab" type="button" aria-selected={tab === k} onClick={() => { setTab(k); setSelected(null); }}
            className={cx('-mb-px border-b-2 px-3 py-2 text-sm', tab === k ? 'border-primary font-medium' : 'border-transparent text-ink-muted hover:text-ink')}>
            {label}
          </button>
        ))}
      </div>
      {catalog.isPending ? <Loading /> : catalog.isError ? <ErrorState error={catalog.error} onRetry={() => void catalog.refetch()} /> : (
        <>
          {tab === 'formulas' && (selected === null
            ? <FormulaList catalog={catalog.data} onOpen={setSelected} />
            : <FormulaBuilder id={selected} catalog={catalog.data} onBack={() => setSelected(null)} />)}
          {tab === 'variables' && <VariableDictionary catalog={catalog.data} />}
          {tab === 'simulator' && <FormulaSimulatorPanel />}
          {tab === 'snapshots' && <Snapshots />}
        </>
      )}
    </>
  );
}

function FormulaList({ catalog, onOpen }: { catalog: FormulaCatalog; onOpen: (id: number) => void }) {
  const { t } = useTranslation();
  const can = useCan('core.formula.manage');
  const [group, setGroup] = useState('');
  const [search, setSearch] = useState('');
  const list = useFormulas(group, search);
  const [creating, setCreating] = useState(false);
  const [samples, setSamples] = useState(false);
  const groupName = (code: string) => catalog.groups.find((g) => g.code === code)?.name ?? code;
  return (
    <Card title={t('formula.listTitle')} actions={can && (
      <div className="flex gap-2">
        <Button onClick={() => setSamples(true)}>{t('formula.samples')}</Button>
        <Button variant="primary" onClick={() => setCreating(true)}>{t('formula.create')}</Button>
      </div>
    )}>
      <div className="mb-3 flex flex-wrap gap-2">
        <select className={inputCls} value={group} onChange={(e) => setGroup(e.target.value)} aria-label={t('formula.group')}>
          <option value="">{t('formula.allGroups')}</option>
          {catalog.groups.map((g) => <option key={g.code} value={g.code}>{g.name}</option>)}
        </select>
        <input className={inputCls} value={search} onChange={(e) => setSearch(e.target.value)} placeholder={t('formula.search')} aria-label={t('formula.search')} />
      </div>
      {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} onRetry={() => void list.refetch()} /> : list.data.length === 0 ? (
        <EmptyState>{t('formula.empty')}</EmptyState>
      ) : (
        <table className="w-full text-sm">
          <thead><tr className={th}>
            <th>{t('formula.code')}</th><th>{t('formula.name')}</th><th>{t('formula.group')}</th><th>{t('formula.resultType')}</th>
            <th>{t('formula.current')}</th><th>{t('formula.pendingDrafts')}</th>
          </tr></thead>
          <tbody>{list.data.map((f) => (
            <tr key={f.id} className={cx('cursor-pointer border-t border-line hover:bg-surface-2', !f.isActive && 'text-ink-muted')} onClick={() => onOpen(f.id)}>
              <td className="font-mono"><button type="button" className="text-primary underline-offset-2 hover:underline" onClick={() => onOpen(f.id)}>{f.code}</button></td>
              <td>{f.name}</td>
              <td className="text-xs">{groupName(f.groupCode)}</td>
              <td className="text-xs">{f.resultType}{f.unit ? ` · ${f.unit}` : ''}</td>
              <td>{f.currentVersionNo === null ? <span className="text-xs text-warning-fg">{t('formula.notInEffect')}</span> : `v${f.currentVersionNo}`}</td>
              <td className="text-xs">{t('formula.counts', { pending: f.pendingCount, drafts: f.draftCount })}</td>
            </tr>
          ))}</tbody>
        </table>
      )}
      {creating && <CreateFormulaDialog catalog={catalog} onClose={() => setCreating(false)} onCreated={(id) => { setCreating(false); onOpen(id); }} />}
      {samples && <SamplesDialog catalog={catalog} onClose={() => setSamples(false)} onCreated={(id) => { setSamples(false); onOpen(id); }} />}
    </Card>
  );
}

function CreateFormulaDialog({ catalog, onClose, onCreated }: { catalog: FormulaCatalog; onClose: () => void; onCreated: (id: number) => void }) {
  const { t } = useTranslation();
  const save = useSaveFormula();
  const [f, setF] = useState({ code: '', name: '', groupCode: catalog.groups[0]?.code ?? 'OTHER', resultType: 'DECIMAL', unit: '', description: '' });
  const submit = () => save.mutate({ id: null, body: { ...f, code: f.code.trim().toUpperCase(), unit: f.unit || null, description: f.description || null } },
    { onSuccess: (d) => onCreated(d.id) });
  return (
    <Dialog open title={t('formula.create')} onClose={onClose}>
      <div className="flex flex-col gap-3">
        <Field label={t('formula.code')} value={f.code} onChange={(e) => setF({ ...f, code: e.target.value.toUpperCase() })} placeholder="VAT_CAN_HO" />
        <Field label={t('formula.name')} value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} />
        <label className="flex flex-col gap-1 text-sm font-medium">{t('formula.group')}
          <select className={inputCls} value={f.groupCode} onChange={(e) => setF({ ...f, groupCode: e.target.value })}>
            {catalog.groups.map((g) => <option key={g.code} value={g.code}>{g.name}</option>)}
          </select>
        </label>
        <label className="flex flex-col gap-1 text-sm font-medium">{t('formula.resultType')}
          <select className={inputCls} value={f.resultType} onChange={(e) => setF({ ...f, resultType: e.target.value })}>
            {catalog.dataTypes.map((d) => <option key={d} value={d}>{d}</option>)}
          </select>
        </label>
        <Field label={t('formula.unit')} value={f.unit} onChange={(e) => setF({ ...f, unit: e.target.value })} placeholder="VND" />
        <Field label={t('formula.description')} value={f.description} onChange={(e) => setF({ ...f, description: e.target.value })} />
        <p className="text-xs text-ink-muted">{t('formula.typeFixed')}</p>
        {save.isError && <ErrorState error={save.error} />}
        <div className="flex justify-end gap-2">
          <Button onClick={onClose}>{t('app.cancel')}</Button>
          <Button variant="primary" loading={save.isPending} disabled={!f.code.trim() || !f.name.trim()} onClick={submit}>{t('app.save')}</Button>
        </div>
      </div>
    </Dialog>
  );
}

/** The owner's examples: shown with the disclaimer; copying creates the missing variables, the formula and a DRAFT only. */
function SamplesDialog({ catalog, onClose, onCreated }: { catalog: FormulaCatalog; onClose: () => void; onCreated: (id: number) => void }) {
  const { t } = useTranslation();
  const copy = useCopySample();
  const [code, setCode] = useState<string | null>(null);
  const [formulaCode, setFormulaCode] = useState('');
  const [effectiveFrom, setEffectiveFrom] = useState(today());
  return (
    <Dialog open size="wide" title={t('formula.samples')} onClose={onClose}>
      <p role="note" className="mb-3 rounded-md border border-warning/40 bg-warning-soft p-3 text-sm text-warning-fg">{catalog.sampleDisclaimer}</p>
      <ul className="flex flex-col gap-3">
        {catalog.samples.map((s) => (
          <li key={s.code} className={cx('rounded-md border border-line p-3', code === s.code && 'border-primary')}>
            <div className="flex items-start justify-between gap-2">
              <div>
                <div className="font-medium">{s.name}</div>
                <code className="block whitespace-pre-wrap break-all text-xs">{s.expression}</code>
                <p className="mt-1 text-xs text-ink-muted">{s.note}</p>
              </div>
              <Button onClick={() => { setCode(s.code); setFormulaCode(s.code); }}>{t('formula.copyAsDraft')}</Button>
            </div>
            {code === s.code && (
              <div className="mt-3 flex flex-wrap items-end gap-2">
                <Field label={t('formula.code')} value={formulaCode} onChange={(e) => setFormulaCode(e.target.value.toUpperCase())} />
                <DateField label={t('formula.effectiveFrom')} value={effectiveFrom} onChange={(e) => setEffectiveFrom(e.target.value)} />
                <Button variant="primary" loading={copy.isPending} disabled={!formulaCode.trim()}
                  onClick={() => copy.mutate({ code: s.code, formulaCode, effectiveFrom }, { onSuccess: (d) => onCreated(d.id) })}>
                  {t('formula.copyAsDraft')}
                </Button>
              </div>
            )}
          </li>
        ))}
      </ul>
      {copy.isError && <div className="mt-3"><ErrorState error={copy.error} /></div>}
    </Dialog>
  );
}

// ------------------------------------------------------------------------------------------------------------------- variable dictionary

type VariableForm = { code: string; name: string; description: string; dataType: FormulaDataType; unit: string; sourceType: 'INPUT' | 'SYSTEM';
  systemFieldKey: string; defaultValue: string; allowedValues: string; isRequired: boolean; accessPermission: string };

const toForm = (v: FormulaVariable | null): VariableForm => ({ code: v?.code ?? '', name: v?.name ?? '', description: v?.description ?? '',
  dataType: v?.dataType ?? 'DECIMAL', unit: v?.unit ?? '', sourceType: v?.sourceType ?? 'INPUT', systemFieldKey: v?.systemFieldKey ?? '',
  defaultValue: v?.defaultValue ?? '', allowedValues: (v?.allowedValues ?? []).join(', '), isRequired: v?.isRequired ?? false,
  accessPermission: v?.accessPermission ?? '' });

function VariableDictionary({ catalog }: { catalog: FormulaCatalog }) {
  const { t } = useTranslation();
  const can = useCan('core.formula.manage');
  const vars = useFormulaVariables(true);
  const setActive = useSetVariableActive();
  const [editing, setEditing] = useState<{ v: FormulaVariable | null } | null>(null);
  return (
    <Card title={t('formula.dictionary')} actions={can && <Button variant="primary" onClick={() => setEditing({ v: null })}>{t('formula.addVariable')}</Button>}>
      <p className="mb-3 text-xs text-ink-muted">{t('formula.dictionaryHint')}</p>
      {setActive.isError && <div className="mb-3"><ErrorState error={setActive.error} /></div>}
      {vars.isPending ? <Loading /> : vars.isError ? <ErrorState error={vars.error} onRetry={() => void vars.refetch()} /> : vars.data.length === 0 ? (
        <EmptyState>{t('formula.noVariables')}</EmptyState>
      ) : (
        <table className="w-full text-sm">
          <thead><tr className={th}>
            <th>{t('formula.code')}</th><th>{t('formula.name')}</th><th>{t('formula.dataType')}</th><th>{t('formula.unit')}</th>
            <th>{t('formula.source')}</th><th>{t('formula.defaultValue')}</th><th>{t('formula.access')}</th><th />
          </tr></thead>
          <tbody>{vars.data.map((v) => (
            <tr key={v.id} className={cx('border-t border-line', !v.isActive && 'text-ink-muted')}>
              <td className="font-mono">{v.code}{v.isRequired && <span className="text-danger-fg" title={t('formula.required')}> *</span>}</td>
              <td>{v.name}{v.description && <span className="block text-xs text-ink-muted">{v.description}</span>}</td>
              <td className="text-xs">{v.dataType}</td>
              <td className="text-xs">{v.unit}</td>
              <td className="text-xs">{v.sourceType === 'SYSTEM' ? v.systemFieldKey : t('formula.sourceInput')}</td>
              <td className="text-xs">{v.defaultValue ?? ''}{v.allowedValues && v.allowedValues.length > 0 && <span className="block">{v.allowedValues.join(' | ')}</span>}</td>
              <td className="text-xs">{v.accessPermission ?? ''}</td>
              <td className="whitespace-nowrap text-right">
                {can && <>
                  <Button variant="ghost" onClick={() => setEditing({ v })}>{t('formula.edit')}</Button>
                  <Button variant="ghost" onClick={() => setActive.mutate({ id: v.id, active: !v.isActive })}>
                    {v.isActive ? t('formula.deactivate') : t('formula.activate')}
                  </Button>
                </>}
              </td>
            </tr>
          ))}</tbody>
        </table>
      )}
      {editing && <VariableDialog catalog={catalog} v={editing.v} onClose={() => setEditing(null)} />}
    </Card>
  );
}

function VariableDialog({ catalog, v, onClose }: { catalog: FormulaCatalog; v: FormulaVariable | null; onClose: () => void }) {
  const { t } = useTranslation();
  const save = useSaveVariable();
  const [f, setF] = useState<VariableForm>(toForm(v));
  const fields = catalog.systemFields.filter((x) => x.dataType === f.dataType || (f.dataType === 'DECIMAL' && x.dataType === 'INTEGER'));
  const submit = () => save.mutate({ id: v?.id ?? null, body: {
    code: f.code.trim().toUpperCase(), name: f.name, description: f.description || null, dataType: f.dataType, unit: f.unit || null, sourceType: f.sourceType,
    systemFieldKey: f.sourceType === 'SYSTEM' ? f.systemFieldKey || null : null, defaultValue: f.defaultValue.trim() || null,
    allowedValues: f.allowedValues.split(',').map((x) => x.trim()).filter(Boolean), isRequired: f.isRequired, accessPermission: f.accessPermission.trim() || null,
    ...(v ? { rowVersion: v.rowVersion } : {}),
  } }, { onSuccess: onClose });
  return (
    <Dialog open title={v ? t('formula.editVariable') : t('formula.addVariable')} onClose={onClose}>
      <div className="flex flex-col gap-3">
        <Field label={t('formula.code')} value={f.code} disabled={v !== null} onChange={(e) => setF({ ...f, code: e.target.value.toUpperCase() })} placeholder="DIEN_TICH" />
        <Field label={t('formula.name')} value={f.name} onChange={(e) => setF({ ...f, name: e.target.value })} />
        <Field label={t('formula.description')} value={f.description} onChange={(e) => setF({ ...f, description: e.target.value })} />
        <div className="grid grid-cols-2 gap-3">
          <label className="flex flex-col gap-1 text-sm font-medium">{t('formula.dataType')}
            <select className={inputCls} value={f.dataType} disabled={v !== null} onChange={(e) => setF({ ...f, dataType: e.target.value as FormulaDataType, systemFieldKey: '' })}>
              {catalog.dataTypes.map((d) => <option key={d} value={d}>{d}</option>)}
            </select>
          </label>
          <Field label={t('formula.unit')} value={f.unit} onChange={(e) => setF({ ...f, unit: e.target.value })} />
        </div>
        <label className="flex flex-col gap-1 text-sm font-medium">{t('formula.source')}
          <select className={inputCls} value={f.sourceType} onChange={(e) => setF({ ...f, sourceType: e.target.value as 'INPUT' | 'SYSTEM' })}>
            <option value="INPUT">{t('formula.sourceInput')}</option>
            <option value="SYSTEM">{t('formula.sourceSystem')}</option>
          </select>
        </label>
        {f.sourceType === 'SYSTEM' && (
          <label className="flex flex-col gap-1 text-sm font-medium">{t('formula.systemField')}
            <select className={inputCls} value={f.systemFieldKey} onChange={(e) => setF({ ...f, systemFieldKey: e.target.value })}>
              <option value="">—</option>
              {fields.map((x) => <option key={x.key} value={x.key}>{x.key} – {x.label}</option>)}
            </select>
            <span className="text-xs font-normal text-ink-muted">{t('formula.systemFieldHint')}</span>
          </label>
        )}
        <Field label={t('formula.defaultValue')} value={f.defaultValue} onChange={(e) => setF({ ...f, defaultValue: e.target.value })} />
        {f.dataType === 'STRING' && (
          <Field label={t('formula.allowedValues')} value={f.allowedValues} onChange={(e) => setF({ ...f, allowedValues: e.target.value })} placeholder="FAST, STANDARD" />
        )}
        <label className="flex items-center gap-2 text-sm">
          <input type="checkbox" checked={f.isRequired} onChange={(e) => setF({ ...f, isRequired: e.target.checked })} />{t('formula.required')}
        </label>
        <Field label={t('formula.access')} value={f.accessPermission} onChange={(e) => setF({ ...f, accessPermission: e.target.value })} placeholder="prop.pricelist.view" />
        <p className="text-xs text-ink-muted">{t('formula.accessHint')}</p>
        {save.isError && <ErrorState error={save.error} />}
        <div className="flex justify-end gap-2">
          <Button onClick={onClose}>{t('app.cancel')}</Button>
          <Button variant="primary" loading={save.isPending} disabled={!f.code.trim() || !f.name.trim()} onClick={submit}>{t('app.save')}</Button>
        </div>
      </div>
    </Dialog>
  );
}

// ------------------------------------------------------------------------------------------------------------------------------ snapshots

/** Results stored by business documents: the exact formula texts and inputs used, replayable to prove the stored figure. */
function Snapshots() {
  const { t } = useTranslation();
  const canReplay = useCan('core.formula.simulate');
  const [code, setCode] = useState('');
  const list = useSnapshots(code.trim().toUpperCase());
  const [replay, setReplay] = useState<ReplayResult | null>(null);
  const [error, setError] = useState<unknown>(null);
  const run = async (id: number) => {
    setError(null);
    try { setReplay(await replaySnapshot(id)); } catch (e) { setError(e); }
  };
  return (
    <Card title={t('formula.snapshots')}>
      <p className="mb-3 text-xs text-ink-muted">{t('formula.snapshotsHint')}</p>
      <input className={cx(inputCls, 'mb-3')} value={code} onChange={(e) => setCode(e.target.value)} placeholder={t('formula.code')} aria-label={t('formula.code')} />
      {error !== null && <div className="mb-3"><ErrorState error={error} /></div>}
      {replay && (
        <div role="status" className={cx('mb-3 rounded-md border p-3 text-sm', replay.identical ? 'border-success/40 bg-success-soft' : 'border-danger/40 bg-danger-soft')}>
          {replay.identical ? t('formula.replayIdentical') : t('formula.replayDifferent')} — {t('formula.stored')}: {replay.storedValue ?? '—'} · {t('formula.replayed')}: {replay.replayedValue ?? replay.errorMessage ?? '—'}
        </div>
      )}
      {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} onRetry={() => void list.refetch()} /> : list.data.length === 0 ? (
        <EmptyState>{t('formula.noSnapshots')}</EmptyState>
      ) : (
        <table className="w-full text-sm">
          <thead><tr className={th}>
            <th>{t('formula.code')}</th><th>{t('formula.version')}</th><th>{t('formula.asOf')}</th><th className="text-right">{t('formula.result')}</th>
            <th>{t('formula.sourceDocument')}</th><th>{t('formula.createdAt')}</th><th />
          </tr></thead>
          <tbody>{list.data.map((s) => (
            <tr key={s.id} className="border-t border-line">
              <td className="font-mono">{s.formulaCode}</td><td>v{s.versionNo}</td><td>{s.asOfDate}</td>
              <td className="text-right tabular-nums">{formatValue(s.resultValue, s.resultType)}</td>
              <td className="text-xs">{s.sourceType} #{s.sourceId}</td>
              <td className="text-xs">{new Date(s.createdAt).toLocaleString('vi-VN')}</td>
              <td className="text-right">{canReplay && <Button variant="ghost" onClick={() => void run(s.id)}>{t('formula.replay')}</Button>}</td>
            </tr>
          ))}</tbody>
        </table>
      )}
    </Card>
  );
}
