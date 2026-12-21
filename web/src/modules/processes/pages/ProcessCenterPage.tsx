import { ChevronRight, Network, Workflow } from 'lucide-react';
import { useMemo, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router';
import { Badge, Card, cx, EmptyState, FilterBar, focusRing, PageHeader, SegmentedControl, Select, type ActiveFilter, type Tone } from '../../../design-system';
import { FlowDiagram } from '../../../design-system/FlowDiagram';
import { PROCESSES, processById } from '../../../platform/processes/catalog';
import type { EnterpriseType, ModuleKey, ProcessDefinition, ProcessLevel } from '../../../platform/processes/types';
import { Bullets, ModuleChips, ProcessNotes, StepDetails } from '../../../domain-ui/processes/components/StepDetails';
import {
  ancestry, departmentsOf, ENTERPRISE_TYPES, filterProcesses, LEVELS, MODULE_KEYS, moduleDataFlow, parentIndex, roots, toFlow, type ProcessFilter,
} from '../../../domain-ui/processes/model';

const LEVEL_TONE: Record<ProcessLevel, Tone> = { enterprise: 'primary', department: 'info', module: 'map', transaction: 'neutral' };

export function LevelBadge({ level }: { level: ProcessLevel }) {
  const { t } = useTranslation();
  return <Badge size="sm" tone={LEVEL_TONE[level]}>{t(`processes.level.${level}`)}</Badge>;
}

/**
 * Business Process Center (ADR-121), /app/processes(/:id): the processes LandCore really implements, at four levels (Doanh nghiệp → Phòng
 * ban → Phân hệ → Giao dịch) with drill-down, search and filters (department = swim lane, module, business model), the process diagram with
 * step details, and the "Luồng dữ liệu liên module" view. Documentation – visible to every internal user; "Mở màn hình" follows permissions.
 * URL state: ?view=data, ?step=<id>, ?q, ?level, ?dept, ?module, ?ent.
 */
export function ProcessCenterPage() {
  const { t } = useTranslation();
  const { id } = useParams();
  const nav = useNavigate();
  const [params, setParams] = useSearchParams();
  const view = params.get('view') === 'data' ? 'data' : 'processes';
  const filter: ProcessFilter = {
    q: params.get('q') ?? '',
    level: (params.get('level') ?? '') as ProcessLevel | '',
    department: params.get('dept') ?? '',
    module: (params.get('module') ?? '') as ModuleKey | '',
    enterprise: (params.get('ent') ?? '') as EnterpriseType | '',
  };
  const set = (key: string, value: string | null) => setParams((p) => {
    const next = new URLSearchParams(p);
    if (value) next.set(key, value); else next.delete(key);
    if (key !== 'step') next.delete('step');
    return next;
  }, { replace: true });

  const moduleLabel = (m: ModuleKey) => t(`processes.module.${m}`);
  const filtered = useMemo(() => filterProcesses(PROCESSES, filter, moduleLabel),
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [filter.q, filter.level, filter.department, filter.module, filter.enterprise]);
  const departments = useMemo(() => departmentsOf(PROCESSES), []);
  // Business models: the known list plus any the catalogue uses (the type list may grow, e.g. URBAN_INDUSTRIAL_PARK).
  const enterprises = useMemo(() => [...new Set<string>([...ENTERPRISE_TYPES, ...PROCESSES.flatMap((p) => p.enterpriseTypes ?? [])])], []);
  const filtering = !!(filter.q || filter.level || filter.department || filter.module || filter.enterprise);

  const active: ActiveFilter[] = [
    filter.level && { key: 'level', label: `${t('processes.filter.level')}: ${t(`processes.level.${filter.level}`)}`, onRemove: () => set('level', null) },
    filter.department && { key: 'dept', label: `${t('processes.filter.department')}: ${filter.department}`, onRemove: () => set('dept', null) },
    filter.module && { key: 'module', label: `${t('processes.filter.module')}: ${moduleLabel(filter.module)}`, onRemove: () => set('module', null) },
    filter.enterprise && { key: 'ent', label: `${t('processes.filter.enterprise')}: ${t(`processes.enterprise.${filter.enterprise}`)}`, onRemove: () => set('ent', null) },
  ].filter(Boolean) as ActiveFilter[];

  const selected = (id ? processById(id) : undefined) ?? (id ? undefined : (filtering ? filtered[0] : roots(PROCESSES)[0]));

  return (
    <div className="flex flex-col gap-4">
      <PageHeader title={t('processes.title')} description={t('processes.description')}
        toolbar={
          <SegmentedControl label={t('processes.view.label')} value={view} onChange={(v) => set('view', v === 'data' ? 'data' : null)}
            options={[
              { value: 'processes', label: t('processes.view.processes'), icon: <Workflow /> },
              { value: 'data', label: t('processes.view.dataFlow'), icon: <Network /> },
            ]} />
        } />
      <FilterBar search={filter.q} onSearch={(q) => set('q', q || null)} searchLabel={t('processes.filter.search')} active={active}
        onClearAll={active.length ? () => setParams(new URLSearchParams(view === 'data' ? { view: 'data' } : {}), { replace: true }) : undefined}
        resultCount={filtered.length}>
        <FilterSelect label={t('processes.filter.level')} all={t('processes.filter.allLevels')} value={filter.level ?? ''} onChange={(v) => set('level', v)}
          options={LEVELS.map((l) => ({ value: l, label: t(`processes.level.${l}`) }))} />
        <FilterSelect label={t('processes.filter.department')} all={t('processes.filter.allDepartments')} value={filter.department ?? ''}
          onChange={(v) => set('dept', v)} options={departments.map((d) => ({ value: d, label: d }))} />
        <FilterSelect label={t('processes.filter.module')} all={t('processes.filter.allModules')} value={filter.module ?? ''} onChange={(v) => set('module', v)}
          options={MODULE_KEYS.map((m) => ({ value: m, label: moduleLabel(m) }))} />
        <FilterSelect label={t('processes.filter.enterprise')} all={t('processes.filter.allEnterprises')} value={filter.enterprise ?? ''}
          onChange={(v) => set('ent', v)} options={enterprises.map((e) => ({ value: e, label: t(`processes.enterprise.${e}`, { defaultValue: e }) }))} />
      </FilterBar>

      {PROCESSES.length === 0 ? <EmptyState title={t('processes.emptyCatalog')} /> : view === 'data' ? (
        <DataFlowView processes={filtered} onOpenProcess={(pid) => nav(`/app/processes/${encodeURIComponent(pid)}`)} />
      ) : (
        <div className="grid items-start gap-4 lg:grid-cols-[minmax(240px,300px)_minmax(0,1fr)]">
          <Card padding="sm" title={t(filtering ? 'processes.list.label' : 'processes.list.tree')}>
            <nav aria-label={t('processes.list.label')} className="max-h-[70vh] overflow-y-auto">
              {filtering
                ? (filtered.length === 0 ? <p className="p-2 text-sm text-ink-muted">{t('processes.list.empty')}</p>
                  : <ul className="flex flex-col gap-0.5">{filtered.map((p) => <li key={p.id}><ProcessLink p={p} current={selected?.id === p.id} search={params} /></li>)}</ul>)
                : <ProcessTree currentId={selected?.id} search={params} />}
            </nav>
          </Card>
          {selected ? (
            <ProcessView process={selected} stepId={params.get('step')} onStep={(s) => set('step', s)}
              onOpenProcess={(pid) => nav({ pathname: `/app/processes/${encodeURIComponent(pid)}`, search: keepFilters(params) })} search={params} />
          ) : <EmptyState title={t(id ? 'processes.notFound' : 'processes.list.empty')} />}
        </div>
      )}
    </div>
  );
}

const keepFilters = (params: URLSearchParams) => {
  const next = new URLSearchParams(params);
  next.delete('step');
  const s = next.toString();
  return s ? `?${s}` : '';
};

function FilterSelect({ label, all, value, onChange, options }: {
  label: string; all: string; value: string; onChange: (v: string | null) => void; options: { value: string; label: string }[];
}) {
  return <Select label={label} hideLabel value={value} onChange={(e) => onChange(e.target.value || null)} placeholder={all} options={options} className="w-full sm:w-48" />;
}

function ProcessLink({ p, current, search, depth = 0 }: { p: ProcessDefinition; current: boolean; search: URLSearchParams; depth?: number }) {
  return (
    <Link to={{ pathname: `/app/processes/${encodeURIComponent(p.id)}`, search: keepFilters(search) }} aria-current={current ? 'page' : undefined}
      className={cx('flex items-start gap-2 rounded-md px-2 py-1.5 text-sm', focusRing,
        current ? 'bg-primary-soft text-primary-dark' : 'text-ink hover:bg-surface-2')}>
      {depth > 0 && <ChevronRight className="mt-0.5 h-3.5 w-3.5 shrink-0 text-ink-subtle" aria-hidden />}
      <span className="min-w-0 flex-1">{p.title}</span>
      <LevelBadge level={p.level} />
    </Link>
  );
}

/** Drill-down tree: enterprise → department → module → transaction (children; cycle-safe, depth ≤ 6). */
function ProcessTree({ currentId, search }: { currentId?: string; search: URLSearchParams }) {
  const render = (list: ProcessDefinition[], depth: number, seen: Set<string>): ReactNode => (
    <ul className={cx('flex flex-col gap-0.5', depth > 0 && 'ml-3 border-l border-line pl-1')}>
      {list.map((p) => {
        const kids = depth < 6 ? (p.children ?? []).filter((c) => !seen.has(c)).map((c) => processById(c)).filter((x): x is ProcessDefinition => !!x) : [];
        return (
          <li key={p.id}>
            <ProcessLink p={p} current={currentId === p.id} search={search} depth={depth} />
            {kids.length > 0 && render(kids, depth + 1, new Set([...seen, p.id]))}
          </li>
        );
      })}
    </ul>
  );
  return <>{render(roots(PROCESSES), 0, new Set())}</>;
}

function ProcessView({ process, stepId, onStep, onOpenProcess, search }: {
  process: ProcessDefinition; stepId: string | null; onStep: (id: string | null) => void; onOpenProcess: (id: string) => void; search: URLSearchParams;
}) {
  const { t } = useTranslation();
  const parents = useMemo(() => parentIndex(PROCESSES), []);
  const path = ancestry(process.id, processById, parents);
  const children = (process.children ?? []).map((c) => processById(c)).filter((x): x is ProcessDefinition => !!x);
  const flow = useMemo(() => toFlow(process, undefined, (m) => t(`processes.module.${m}`)), [process, t]);
  const step = process.steps.find((s) => s.id === stepId);
  return (
    <div className="flex min-w-0 flex-col gap-4">
      <Card>
        {path.length > 0 && (
          <nav aria-label={t('processes.detail.path')} className="mb-2">
            <ol className="flex flex-wrap items-center gap-1 text-caption text-ink-muted">
              {path.map((p) => (
                <li key={p.id} className="flex items-center gap-1">
                  <Link to={{ pathname: `/app/processes/${encodeURIComponent(p.id)}`, search: keepFilters(search) }} className={cx('rounded-sm hover:text-ink hover:underline', focusRing)}>{p.title}</Link>
                  <ChevronRight className="h-3 w-3" aria-hidden />
                </li>
              ))}
              <li aria-current="page" className="text-ink">{process.title}</li>
            </ol>
          </nav>
        )}
        <div className="flex flex-wrap items-center gap-2">
          <h2 className="text-title-sm text-ink">{process.title}</h2>
          <LevelBadge level={process.level} />
        </div>
        <p className="mt-1 max-w-3xl text-sm text-ink-muted">{process.summary}</p>
        <div className="mt-3 grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
          <Info title={t('processes.detail.users')}><Bullets items={process.users} /></Info>
          <Info title={t('processes.detail.inputs')}><Bullets items={process.inputs} /></Info>
          <Info title={t('processes.detail.outputs')}><Bullets items={process.outputs} /></Info>
          <Info title={t('processes.detail.modules')}>
            <ModuleChips modules={process.modules} />
            <p className="mt-2 text-caption text-ink-muted">{t('processes.detail.enterprises')}:{' '}
              {process.enterpriseTypes?.length ? process.enterpriseTypes.map((e) => t(`processes.enterprise.${e}`)).join(', ') : t('processes.detail.allEnterprises')}
            </p>
          </Info>
        </div>
        {process.notes?.length ? <div className="mt-3 border-t border-line pt-3"><ProcessNotes notes={process.notes} /></div> : null}
      </Card>

      {children.length > 0 && (
        <section aria-label={t('processes.detail.children')}>
          <h2 className="mb-2 text-sm font-semibold text-ink">{t('processes.detail.children')}</h2>
          <ul className="grid gap-2 sm:grid-cols-2 xl:grid-cols-3">
            {children.map((c) => (
              <li key={c.id}>
                <Link to={{ pathname: `/app/processes/${encodeURIComponent(c.id)}`, search: keepFilters(search) }}
                  className={cx('flex h-full flex-col gap-1 rounded-lg border border-line bg-surface p-3 shadow-card hover:border-primary/40', focusRing)}>
                  <span className="flex items-center justify-between gap-2"><span className="font-medium text-ink">{c.title}</span><LevelBadge level={c.level} /></span>
                  <span className="line-clamp-2 text-caption text-ink-muted">{c.summary}</span>
                </Link>
              </li>
            ))}
          </ul>
        </section>
      )}

      {process.steps.length > 0 && (
        <div className={cx('grid items-start gap-4', step && 'xl:grid-cols-[minmax(0,1fr)_380px]')}>
          <FlowDiagram nodes={flow.nodes} edges={flow.edges} label={t('processes.detail.diagram', { title: process.title })} heightClass="h-[480px]"
            selectedId={stepId} onSelect={(s) => onStep(s === stepId ? null : s)} />
          {step ? (
            <Card padding="sm" className="xl:sticky xl:top-16">
              <StepDetails step={step} onClose={() => onStep(null)} onOpenProcess={onOpenProcess} />
            </Card>
          ) : <p className="text-sm text-ink-muted">{t('processes.detail.selectStep')}</p>}
        </div>
      )}
    </div>
  );
}

function Info({ title, children }: { title: string; children: ReactNode }) {
  return (
    <div className="min-w-0">
      <h3 className="mb-1 text-caption font-semibold uppercase tracking-wide text-ink-muted">{title}</h3>
      {children}
    </div>
  );
}

/** "Luồng dữ liệu liên module": modules as nodes, aggregated data edges from the steps' nextModules (of the filtered processes). */
function DataFlowView({ processes, onOpenProcess }: { processes: ProcessDefinition[]; onOpenProcess: (id: string) => void }) {
  const { t } = useTranslation();
  const [params, setParams] = useSearchParams();
  const selected = params.get('m') as ModuleKey | null;
  const select = (m: string | null) => setParams((p) => { const n = new URLSearchParams(p); if (m) n.set('m', m); else n.delete('m'); return n; }, { replace: true });
  const data = useMemo(() => moduleDataFlow(processes), [processes]);
  const nodes = useMemo(() => data.modules.map((m) => ({ id: m, label: t(`processes.module.${m}`), kind: 'task' as const, caption: '' })), [data, t]);
  const edges = useMemo(() => data.flows.map((f) => ({ from: f.from, to: f.to, kind: 'data' as const, label: t('processes.dataFlow.edgeLabel', { count: f.steps.length }) })), [data, t]);
  if (data.flows.length === 0) return <EmptyState title={t('processes.dataFlow.empty')} />;
  const out = data.flows.filter((f) => f.from === selected), inc = data.flows.filter((f) => f.to === selected);
  const list = (flows: typeof out, other: 'from' | 'to') => flows.length === 0 ? <p className="text-sm text-ink-subtle">—</p> : (
    <ul className="flex flex-col gap-2">
      {flows.map((f) => (
        <li key={`${f.from}-${f.to}`}>
          <p className="text-sm font-medium text-ink">{t(`processes.module.${f[other]}`)}</p>
          <ul className="ml-3 list-disc pl-3 text-caption text-ink-muted">
            {f.steps.map((s) => (
              <li key={`${s.processId}-${s.stepId}`}>
                <button type="button" className={cx('text-left text-primary hover:underline', focusRing)} onClick={() => onOpenProcess(s.processId)}>{s.processTitle}</button>
                {' › '}{s.stepLabel}
              </li>
            ))}
          </ul>
        </li>
      ))}
    </ul>
  );
  return (
    <div className={cx('grid items-start gap-4', selected && 'xl:grid-cols-[minmax(0,1fr)_380px]')}>
      <div className="flex flex-col gap-2">
        <p className="text-sm text-ink-muted">{t('processes.dataFlow.description')}</p>
        <FlowDiagram nodes={nodes} edges={edges} label={t('processes.dataFlow.diagram')} heightClass="h-[560px]" selectedId={selected}
          onSelect={(m) => select(m === selected ? null : m)} legend={false} />
      </div>
      {selected ? (
        <Card padding="sm" title={t(`processes.module.${selected}`)}>
          <h3 className="mb-1 text-caption font-semibold uppercase tracking-wide text-ink-muted">{t('processes.dataFlow.outgoing')}</h3>
          {list(out, 'to')}
          <h3 className="mb-1 mt-3 text-caption font-semibold uppercase tracking-wide text-ink-muted">{t('processes.dataFlow.incoming')}</h3>
          {list(inc, 'from')}
        </Card>
      ) : <p className="text-sm text-ink-muted">{t('processes.dataFlow.selectModule')}</p>}
    </div>
  );
}
