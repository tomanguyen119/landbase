import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  Badge, Button, Card, DataTable, DateField, Dialog, ErrorState, Field, PageHeader, SearchInput, Select, Skeleton, Tabs, cx, type DataColumn,
} from '../../../design-system';
import { formatDateTime } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import {
  type FormulaCatalog, type FormulaDataType, type FormulaListItem, type FormulaVariable, type ReplayResult, type SnapshotItem, formatValue, replaySnapshot, useCopySample, useFormulaCatalog,
  useFormulaVariables, useFormulas, useSaveFormula, useSaveVariable, useSetVariableActive, useSnapshots,
} from '../formulasApi';
import { FormulaBuilder } from './FormulaBuilder';
import { FormulaSimulatorPanel } from './FormulaSimulatorPanel';
import { AdminEyebrow } from '../components/Settings';
import { inputCls } from './shared';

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
    <div className="flex flex-col gap-4">
      <PageHeader eyebrow={<AdminEyebrow />} title={t('formula.title')} description={t('formula.hint')} />
      <Tabs label={t('formula.title')} value={tab} onChange={(k) => { setTab(k); setSelected(null); }} items={tabs.map(([id, label]) => ({ id, label }))}>
        {catalog.isPending ? <Card><Skeleton lines={6} /></Card> : catalog.isError ? <ErrorState error={catalog.error} onRetry={() => void catalog.refetch()} /> : (
          <>
            {tab === 'formulas' && (selected === null
              ? <FormulaList catalog={catalog.data} onOpen={setSelected} />
              : <FormulaBuilder id={selected} catalog={catalog.data} onBack={() => setSelected(null)} />)}
            {tab === 'variables' && <VariableDictionary catalog={catalog.data} />}
            {tab === 'simulator' && <FormulaSimulatorPanel />}
            {tab === 'snapshots' && <Snapshots />}
          </>
        )}
      </Tabs>
    </div>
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
  const columns: DataColumn<FormulaListItem>[] = [
    { key: 'code', header: t('formula.code'), sortable: true, value: (f) => f.code, cell: (f) => <span className={cx('font-mono', f.isActive ? 'text-link' : 'text-ink-muted')}>{f.code}</span> },
    { key: 'name', header: t('formula.name'), sortable: true, value: (f) => f.name, cell: (f) => <span className={cx(!f.isActive && 'text-ink-muted')}>{f.name}</span> },
    { key: 'group', header: t('formula.group'), sortable: true, value: (f) => groupName(f.groupCode) },
    { key: 'type', header: t('formula.resultType'), value: (f) => `${f.resultType}${f.unit ? ` · ${f.unit}` : ''}` },
    { key: 'current', header: t('formula.current'), cell: (f) => (f.currentVersionNo === null
      ? <Badge size="sm" tone="warning">{t('formula.notInEffect')}</Badge> : <Badge size="sm" tone="success">v{f.currentVersionNo}</Badge>) },
    { key: 'pending', header: t('formula.pendingDrafts'), cell: (f) => <span className="num text-caption">{t('formula.counts', { pending: f.pendingCount, drafts: f.draftCount })}</span> },
  ];
  return (
    <Card title={t('formula.listTitle')} padding="sm" actions={can && (
      <div className="flex gap-2">
        <Button onClick={() => setSamples(true)}>{t('formula.samples')}</Button>
        <Button variant="primary" onClick={() => setCreating(true)}>{t('formula.create')}</Button>
      </div>
    )}>
      <div className="mb-3 flex flex-wrap items-end gap-2">
        <Select label={t('formula.group')} hideLabel className="w-full sm:w-64" value={group} onChange={(e) => setGroup(e.target.value)}
          options={[{ value: '', label: t('formula.allGroups') }, ...catalog.groups.map((g) => ({ value: g.code, label: g.name }))]} />
        <SearchInput value={search} onChange={setSearch} label={t('formula.search')} placeholder={t('formula.search')} className="w-full sm:w-72" />
      </div>
      <DataTable caption={t('formula.listTitle')} columns={columns} rows={list.data ?? []} rowKey={(f) => f.id} loading={list.isPending}
        error={list.isError ? list.error : undefined} onRetry={() => void list.refetch()} empty={t('formula.empty')}
        onRowClick={(f) => onOpen(f.id)} rowLabel={(f) => `${f.code} – ${f.name}`} />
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
  const varColumns: DataColumn<FormulaVariable>[] = [
    { key: 'code', header: t('formula.code'), sortable: true, value: (v) => v.code, cell: (v) => (
      <span className={cx('font-mono', !v.isActive && 'text-ink-muted')}>{v.code}{v.isRequired && <span className="text-danger-fg" title={t('formula.required')}> *</span>}</span>
    ) },
    { key: 'name', header: t('formula.name'), cell: (v) => <span className={cx(!v.isActive && 'text-ink-muted')}>{v.name}{v.description && <span className="block text-caption text-ink-muted">{v.description}</span>}</span> },
    { key: 'type', header: t('formula.dataType'), value: (v) => v.dataType },
    { key: 'unit', header: t('formula.unit'), value: (v) => v.unit ?? '' },
    { key: 'source', header: t('formula.source'), value: (v) => (v.sourceType === 'SYSTEM' ? v.systemFieldKey ?? '' : t('formula.sourceInput')) },
    { key: 'default', header: t('formula.defaultValue'), cell: (v) => (
      <span className="text-caption">{v.defaultValue ?? ''}{v.allowedValues && v.allowedValues.length > 0 && <span className="block">{v.allowedValues.join(' | ')}</span>}</span>
    ) },
    { key: 'access', header: t('formula.access'), cell: (v) => <span className="font-mono text-caption">{v.accessPermission ?? ''}</span> },
    { key: 'actions', header: <span className="sr-only">{t('formula.edit')}</span>, align: 'right', cell: (v) => can && (
      <span className="flex justify-end gap-1 whitespace-nowrap">
        <Button size="sm" variant="ghost" onClick={() => setEditing({ v })}>{t('formula.edit')}</Button>
        <Button size="sm" variant="ghost" onClick={() => setActive.mutate({ id: v.id, active: !v.isActive })}>{v.isActive ? t('formula.deactivate') : t('formula.activate')}</Button>
      </span>
    ) },
  ];
  return (
    <Card title={t('formula.dictionary')} padding="sm" actions={can && <Button variant="primary" onClick={() => setEditing({ v: null })}>{t('formula.addVariable')}</Button>}>
      <p className="mb-3 text-xs text-ink-muted">{t('formula.dictionaryHint')}</p>
      {setActive.isError && <div className="mb-3"><ErrorState error={setActive.error} /></div>}
      <DataTable caption={t('formula.dictionary')} columns={varColumns} rows={vars.data ?? []} rowKey={(v) => v.id} loading={vars.isPending}
        error={vars.isError ? vars.error : undefined} onRetry={() => void vars.refetch()} empty={t('formula.noVariables')} />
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
  const snapColumns: DataColumn<SnapshotItem>[] = [
    { key: 'code', header: t('formula.code'), cell: (x) => <span className="font-mono">{x.formulaCode}</span> },
    { key: 'version', header: t('formula.version'), value: (x) => `v${x.versionNo}` },
    { key: 'asOf', header: t('formula.asOf'), cell: (x) => <span className="num">{x.asOfDate}</span> },
    { key: 'result', header: t('formula.result'), numeric: true, cell: (x) => formatValue(x.resultValue, x.resultType) },
    { key: 'source', header: t('formula.sourceDocument'), cell: (x) => <span className="text-caption">{x.sourceType} #{x.sourceId}</span> },
    { key: 'createdAt', header: t('formula.createdAt'), cell: (x) => <span className="num text-caption">{formatDateTime(x.createdAt)}</span> },
    { key: 'replay', header: <span className="sr-only">{t('formula.replay')}</span>, align: 'right', cell: (x) => canReplay && (
      <Button size="sm" variant="ghost" onClick={() => void run(x.id)}>{t('formula.replay')}</Button>
    ) },
  ];
  return (
    <Card title={t('formula.snapshots')} padding="sm">
      <p className="mb-3 text-xs text-ink-muted">{t('formula.snapshotsHint')}</p>
      <SearchInput value={code} onChange={setCode} label={t('formula.code')} placeholder={t('formula.code')} className="mb-3 w-full sm:w-72" />
      {error !== null && <div className="mb-3"><ErrorState error={error} /></div>}
      {replay && (
        <div role="status" className={cx('mb-3 rounded-md border p-3 text-sm', replay.identical ? 'border-success/40 bg-success-soft text-success-fg' : 'border-danger/40 bg-danger-soft text-danger-fg')}>
          {replay.identical ? t('formula.replayIdentical') : t('formula.replayDifferent')} — {t('formula.stored')}: {replay.storedValue ?? '—'} · {t('formula.replayed')}: {replay.replayedValue ?? replay.errorMessage ?? '—'}
        </div>
      )}
      <DataTable caption={t('formula.snapshots')} columns={snapColumns} rows={list.data ?? []} rowKey={(x) => x.id} loading={list.isPending}
        error={list.isError ? list.error : undefined} onRetry={() => void list.refetch()} empty={t('formula.noSnapshots')} />
    </Card>
  );
}
