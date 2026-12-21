import { ChevronDown } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Badge, Button, Card, Checkbox, DataTable, EmptyState, ErrorState, Field, Input, Loading, Select, Textarea, cx, focusRing, useToast, type DataColumn, type Tone } from '../../../design-system';
import { BarChart } from '../../../design-system/charts';
import { formatDateTime, formatNumber } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import {
  ACTION_LEVELS, MEMORY_POLICIES, USAGE_GROUPS, splitList, toRequest, useAgentTools, useAgentVersions, useAgents, useConfirmAgentDraft,
  useCreateAgentDraft, useDiscardAgentDraft, useUpdateAgentDraft, useUsageReport, type AgentPromptRequest, type AgentPromptVersion, type AgentSummary,
  type UsageReportRow,
} from '../aiAgentsApi';
import { currentMonth } from '../aiApi';

const MAX_BARS = 12;

/**
 * Usage of AI as a bar chart (design-system/charts): one series – cost or calls – per agent / user / feature / model (horizontal, largest
 * first, top 12) or per day (columns, in date order). Figures are the server's aggregates; nothing is estimated.
 */
export function UsageChart({ rows, groupBy, metric, title }: {
  rows: Pick<UsageReportRow, 'key' | 'label' | 'calls' | 'cost'>[]; groupBy: string; metric: 'cost' | 'calls'; title: string;
}) {
  const { t } = useTranslation();
  const day = groupBy === 'day';
  const shown = day ? [...rows].sort((a, b) => a.key.localeCompare(b.key)) : [...rows].sort((a, b) => b[metric] - a[metric]).slice(0, MAX_BARS);
  return (
    <div className={day ? 'h-56' : 'h-64'}>
      <BarChart title={title} orientation={day ? 'VERTICAL' : 'HORIZONTAL'}
        data={{ categories: shown.map((r) => (day ? r.key : r.label)), unit: 'NUMBER',
          series: [{ key: metric, label: t(`aiAdmin.chart.${metric}`), values: shown.map((r) => r[metric]) }] }} />
    </div>
  );
}

/**
 * ADR-099 – agent definitions (prompts) with version history. Viewing needs ai.prompt.manage or ai.usage.view; drafting, confirming and
 * discarding need ai.prompt.manage (critical, step-up). A confirmed version is never edited: a change is a new version, and every answer records
 * the version it used. Agents only read, suggest or draft – whatever the prompt says.
 */
export function AiAgentsTab() {
  const { t } = useTranslation();
  const agents = useAgents();
  const [selected, setSelected] = useState<string | null>(null);
  const columns: DataColumn<AgentSummary>[] = [
    { key: 'agent', header: t('aiAgents.agent'), value: (a) => a.name, sortable: true,
      cell: (a) => (
        <div className="min-w-0">
          <button type="button" className={cx('rounded-sm text-left font-medium text-link hover:underline', focusRing)} onClick={() => setSelected(a.code)}>{a.name}</button>
          <div className="font-mono text-footnote text-ink-muted">{a.code}</div>
        </div>
      ) },
    { key: 'version', header: t('aiAgents.version'), value: (a) => a.activeVersion,
      cell: (a) => (
        <span className="inline-flex flex-wrap items-center gap-1">
          <span className="num font-medium">v{a.activeVersion}</span>
          <span className="text-caption text-ink-muted">{t(`aiAgents.source.${a.source}`)}</span>
          {a.draftId && <Badge size="sm" tone="warning">{t('aiAgents.hasDraft')}</Badge>}
        </span>
      ) },
    { key: 'level', header: t('aiAgents.level'), value: (a) => a.maxActionLevel,
      cell: (a) => <Badge size="sm" tone={a.maxActionLevel === 'DRAFT' ? 'ai' : 'neutral'}>{t(`aiAgents.levels.${a.maxActionLevel}`)}</Badge> },
    { key: 'tools', header: t('aiAgents.tools'), numeric: true, value: (a) => a.toolCount, cell: (a) => formatNumber(a.toolCount) },
  ];
  if (agents.isPending) return <Loading />;
  if (agents.isError) return <ErrorState error={agents.error} onRetry={() => void agents.refetch()} />;
  return (
    <div className="grid gap-4 lg:grid-cols-[minmax(0,2fr)_minmax(0,3fr)]">
      <Card title={t('aiAgents.list')} description={t('aiAgents.hint')} padding="none">
        <DataTable caption={t('aiAgents.list')} columns={columns} rows={agents.data} rowKey={(a) => a.code} selectedKey={selected}
          onRowClick={(a) => setSelected(a.code)} rowLabel={(a) => a.name} />
      </Card>
      {selected ? <AgentVersions code={selected} /> : <Card><EmptyState>{t('aiAgents.pick')}</EmptyState></Card>}
    </div>
  );
}

const versionTone = (s: string): Tone => (s === 'ACTIVE' ? 'success' : s === 'DRAFT' ? 'warning' : 'neutral');

function AgentVersions({ code }: { code: string }) {
  const { t } = useTranslation();
  const toast = useToast();
  const manage = useCan('ai.prompt.manage');
  const versions = useAgentVersions(code);
  const confirm = useConfirmAgentDraft();
  const discard = useDiscardAgentDraft();
  const [editing, setEditing] = useState<AgentPromptVersion | 'new' | null>(null);
  const [open, setOpen] = useState<number | null>(null);
  if (versions.isPending) return <Card><Loading /></Card>;
  if (versions.isError) return <Card><ErrorState error={versions.error} onRetry={() => void versions.refetch()} /></Card>;
  const list = [...versions.data].sort((a, b) => b.versionNo - a.versionNo);
  const active = list.find((v) => v.status === 'ACTIVE') ?? list[0];
  const draft = list.find((v) => v.status === 'DRAFT');
  const error = confirm.error ?? discard.error;
  return (
    <Card title={t('aiAgents.history', { code })} description={manage ? t('aiAgents.confirmHint') : undefined}>
      {manage && !editing && (
        <div className="mb-3 flex flex-wrap gap-2">
          {draft ? (
            <>
              <Button onClick={() => setEditing(draft)}>{t('aiAgents.editDraft', { version: draft.versionNo })}</Button>
              <Button variant="primary" loading={confirm.isPending}
                onClick={() => confirm.mutate(draft.id, { onSuccess: () => toast.show({ tone: 'success', title: t('aiAgents.status.ACTIVE') }) })}>{t('aiAgents.confirm')}</Button>
              <Button variant="danger" loading={discard.isPending} onClick={() => discard.mutate(draft.id)}>{t('aiAgents.discard')}</Button>
            </>
          ) : (
            <Button onClick={() => setEditing('new')}>{t('aiAgents.newDraft')}</Button>
          )}
        </div>
      )}
      {error && <p className="mb-2 text-sm text-danger-fg" role="alert">{error.message}</p>}
      {editing && active && (
        <DraftEditor code={code} base={editing === 'new' ? active : editing} draftId={editing === 'new' ? null : editing.id} onDone={() => setEditing(null)} />
      )}
      <ol className="flex flex-col gap-2">
        {list.map((v) => (
          <li key={`${v.versionNo}-${v.id}`} className="rounded-md border border-line bg-surface text-sm">
            <button type="button" className={cx('flex w-full flex-wrap items-center gap-2 rounded-md px-3 py-2 text-left hover:bg-surface-2', focusRing)}
              aria-expanded={open === v.versionNo} onClick={() => setOpen(open === v.versionNo ? null : v.versionNo)}>
              <span className="num font-semibold">v{v.versionNo}</span>
              <Badge size="sm" tone={versionTone(v.status)} dot>{t(`aiAgents.status.${v.status}`)}</Badge>
              <span className="text-caption text-ink-muted">{t(`aiAgents.source.${v.source}`)}</span>
              {v.confirmedAt && <span className="num text-caption text-ink-muted">{t('aiAgents.confirmedAt', { at: formatDateTime(v.confirmedAt) })}</span>}
              {v.changeNote && <span className="text-caption">– {v.changeNote}</span>}
              <ChevronDown aria-hidden className={cx('ml-auto h-4 w-4 text-ink-muted transition-transform duration-fast', open === v.versionNo && 'rotate-180')} />
            </button>
            {open === v.versionNo && (
              <dl className="grid gap-x-4 gap-y-1.5 border-t border-line px-3 py-2 text-caption sm:grid-cols-[10rem_minmax(0,1fr)]">
                <dt className="font-medium text-ink-muted">{t('aiAgents.role')}</dt><dd>{v.role}</dd>
                <dt className="font-medium text-ink-muted">{t('aiAgents.scope')}</dt><dd>{v.scope}</dd>
                <dt className="font-medium text-ink-muted">{t('aiAgents.systemPrompt')}</dt>
                <dd className="whitespace-pre-wrap rounded-sm bg-surface-2 p-2 font-mono text-footnote">{v.systemPrompt}</dd>
                <dt className="font-medium text-ink-muted">{t('aiAgents.tools')}</dt>
                <dd className="flex flex-wrap gap-1">{v.toolCodes.map((c) => <Badge key={c} size="sm" tone="map">{c}</Badge>)}</dd>
                <dt className="font-medium text-ink-muted">{t('aiAgents.permissions')}</dt><dd className="font-mono">{v.requiredPermissions.join(', ') || '—'}</dd>
                <dt className="font-medium text-ink-muted">{t('aiAgents.level')}</dt><dd>{t(`aiAgents.levels.${v.maxActionLevel}`)}</dd>
                <dt className="font-medium text-ink-muted">{t('aiAgents.memory')}</dt><dd>{t(`aiAgents.memoryPolicies.${v.memoryPolicy}`)}</dd>
                <dt className="font-medium text-ink-muted">{t('aiAgents.guardrails')}</dt><dd className="whitespace-pre-wrap">{v.guardrails.join('\n') || '—'}</dd>
                <dt className="font-medium text-ink-muted">{t('aiAgents.contextTypes')}</dt><dd className="font-mono">{v.contextTypes.join(', ') || '—'}</dd>
              </dl>
            )}
          </li>
        ))}
      </ol>
    </Card>
  );
}

function DraftEditor({ code, base, draftId, onDone }: { code: string; base: AgentPromptVersion; draftId: number | null; onDone: () => void }) {
  const { t } = useTranslation();
  const toast = useToast();
  const tools = useAgentTools();
  const create = useCreateAgentDraft();
  const update = useUpdateAgentDraft();
  const [f, setF] = useState<AgentPromptRequest>(() => toRequest(base, draftId ? base.changeNote ?? '' : ''));
  const [lists, setLists] = useState(() => ({
    permissions: base.requiredPermissions.join(', '), guardrails: base.guardrails.join('\n'), lexicon: base.lexicon.join(', '),
    contextTypes: base.contextTypes.join(', '),
  }));
  const busy = create.isPending || update.isPending;
  const error = create.error ?? update.error;
  const done = () => { toast.show({ tone: 'success', title: t('aiAdmin.saved') }); onDone(); };
  const save = () => {
    const body: AgentPromptRequest = { ...f, requiredPermissions: splitList(lists.permissions), guardrails: splitList(lists.guardrails, /\n/),
      lexicon: splitList(lists.lexicon), contextTypes: splitList(lists.contextTypes) };
    if (draftId) update.mutate({ id: draftId, body }, { onSuccess: done });
    else create.mutate({ code, body }, { onSuccess: done });
  };
  const toggleTool = (c: string) =>
    setF((x) => ({ ...x, toolCodes: x.toolCodes.includes(c) ? x.toolCodes.filter((y) => y !== c) : [...x.toolCodes, c] }));
  return (
    <form className="mb-4 grid gap-3 rounded-lg border border-line bg-surface-2/50 p-3" onSubmit={(e) => { e.preventDefault(); save(); }}>
      <Input label={t('aiAgents.displayName')} value={f.displayName} onChange={(e) => setF({ ...f, displayName: e.target.value })} required maxLength={255} />
      <Textarea label={t('aiAgents.role')} rows={2} maxLength={1000} value={f.role} onChange={(e) => setF({ ...f, role: e.target.value })} required />
      <Textarea label={t('aiAgents.scope')} rows={2} maxLength={2000} value={f.scope} onChange={(e) => setF({ ...f, scope: e.target.value })} required />
      <Textarea label={t('aiAgents.systemPrompt')} rows={8} maxLength={8000} value={f.systemPrompt} onChange={(e) => setF({ ...f, systemPrompt: e.target.value })}
        required hint={t('aiAgents.promptHint')} />
      <div className="grid gap-3 sm:grid-cols-2">
        <Select label={t('aiAgents.level')} value={f.maxActionLevel} onChange={(e) => setF({ ...f, maxActionLevel: e.target.value })}
          options={ACTION_LEVELS.map((l) => ({ value: l, label: t(`aiAgents.levels.${l}`) }))} />
        <Select label={t('aiAgents.memory')} value={f.memoryPolicy} onChange={(e) => setF({ ...f, memoryPolicy: e.target.value })}
          options={MEMORY_POLICIES.map((m) => ({ value: m, label: t(`aiAgents.memoryPolicies.${m}`) }))} />
      </div>
      <fieldset className="grid max-h-48 gap-1.5 overflow-y-auto rounded-md border border-line bg-surface p-2">
        <legend className="px-1 text-sm font-medium">{t('aiAgents.tools')}</legend>
        {tools.isPending ? <Loading /> : tools.isError ? <p className="text-caption text-danger-fg">{tools.error.message}</p> : tools.data.map((o) => (
          <Checkbox key={o.code} checked={f.toolCodes.includes(o.code)} onChange={() => toggleTool(o.code)} title={o.description}
            label={<><code className="text-caption">{o.code}</code> <span className="text-caption text-ink-muted">({o.level}{o.requiredPermission ? ` · ${o.requiredPermission}` : ''})</span></>} />
        ))}
      </fieldset>
      <Input label={t('aiAgents.permissions')} value={lists.permissions} onChange={(e) => setLists({ ...lists, permissions: e.target.value })} />
      <Textarea label={t('aiAgents.guardrails')} rows={3} value={lists.guardrails} onChange={(e) => setLists({ ...lists, guardrails: e.target.value })} />
      <Input label={t('aiAgents.lexicon')} value={lists.lexicon} onChange={(e) => setLists({ ...lists, lexicon: e.target.value })} />
      <Input label={t('aiAgents.contextTypes')} value={lists.contextTypes} onChange={(e) => setLists({ ...lists, contextTypes: e.target.value })} />
      <Input label={t('aiAgents.changeNote')} value={f.changeNote} onChange={(e) => setF({ ...f, changeNote: e.target.value })} maxLength={1000} required />
      {error && <p className="text-sm text-danger-fg" role="alert">{error.message}</p>}
      <div className="flex flex-wrap gap-2">
        <Button variant="primary" type="submit" loading={busy}>{t('aiAgents.saveDraft')}</Button>
        <Button type="button" onClick={onDone}>{t('aiAgents.cancel')}</Button>
      </div>
    </form>
  );
}

/** Usage and cost by agent / user / legal entity / feature / model / day for a month, with filters (ai.usage.view). */
export function AiUsageReportTab() {
  const { t } = useTranslation();
  const [periodMonth, setMonth] = useState(currentMonth());
  const [groupBy, setGroupBy] = useState<string>('agent');
  const [agentCode, setAgent] = useState('');
  const [feature, setFeature] = useState('');
  const r = useUsageReport({ periodMonth, groupBy, agentCode, feature });
  const columns: DataColumn<UsageReportRow>[] = [
    { key: 'label', header: r.data ? t(`aiAgents.groups.${r.data.groupBy}`) : t(`aiAgents.groups.${groupBy}`), value: (x) => (groupBy === 'day' ? x.key : x.label),
      sortable: true, cell: (x) => x.label },
    { key: 'calls', header: t('aiAdmin.calls'), numeric: true, sortable: true, value: (x) => x.calls, cell: (x) => formatNumber(x.calls) },
    { key: 'tokens', header: t('aiAgents.tokens'), numeric: true, sortable: true, value: (x) => x.tokensIn, cell: (x) => `${formatNumber(x.tokensIn)} / ${formatNumber(x.tokensOut)}` },
    { key: 'errors', header: t('aiAgents.errors'), numeric: true, sortable: true, value: (x) => x.errors,
      cell: (x) => (x.errors > 0 ? <Badge size="sm" tone="danger">{formatNumber(x.errors)}</Badge> : formatNumber(x.errors)) },
    { key: 'cost', header: t('aiAdmin.cost'), numeric: true, sortable: true, value: (x) => x.cost, cell: (x) => formatNumber(x.cost) },
  ];
  return (
    <Card title={t('aiAgents.usageTitle')}>
      <div role="search" className="mb-4 grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <Field label={t('aiAdmin.month')} type="month" value={periodMonth} onChange={(e) => setMonth(e.target.value)} />
        <Select label={t('aiAgents.groupBy')} value={groupBy} onChange={(e) => setGroupBy(e.target.value)}
          options={USAGE_GROUPS.map((g) => ({ value: g, label: t(`aiAgents.groups.${g}`) }))} />
        <Input label={t('aiAgents.filterAgent')} value={agentCode} onChange={(e) => setAgent(e.target.value.toUpperCase())} placeholder="CONTRACT" />
        <Input label={t('aiAdmin.feature')} value={feature} onChange={(e) => setFeature(e.target.value.toUpperCase())} placeholder="ASSISTANT" />
      </div>
      {r.isPending ? <Loading /> : r.isError ? <ErrorState error={r.error} onRetry={() => void r.refetch()} /> : r.data.rows.length === 0 ? (
        <EmptyState>{t('aiAdmin.noUsage')}</EmptyState>
      ) : (
        <div className="grid gap-4">
          <dl className="grid gap-3 sm:grid-cols-3" aria-label={t('aiAgents.total')}>
            {[
              [`${t('aiAgents.total')} – ${t('aiAdmin.calls')}`, formatNumber(r.data.calls)],
              [`${t('aiAgents.total')} – ${t('aiAgents.tokens')}`, `${formatNumber(r.data.tokensIn)} / ${formatNumber(r.data.tokensOut)}`],
              [`${t('aiAgents.total')} – ${t('aiAdmin.cost')}`, formatNumber(r.data.cost)],
            ].map(([k, v]) => (
              <div key={k} className="rounded-md bg-surface-2 px-3 py-2">
                <dt className="text-caption text-ink-muted">{k}</dt><dd className="num text-headline text-ink">{v}</dd>
              </div>
            ))}
          </dl>
          <UsageChart rows={r.data.rows} groupBy={r.data.groupBy} metric="cost" title={t('aiAgents.usageTitle')} />
          <DataTable caption={t('aiAgents.usageTitle')} columns={columns} rows={r.data.rows} rowKey={(x) => x.key} />
        </div>
      )}
    </Card>
  );
}
