import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, EmptyState, ErrorState, Field, Loading } from '../../../design-system';
import { formatDateTime, formatNumber } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import {
  ACTION_LEVELS, MEMORY_POLICIES, USAGE_GROUPS, splitList, toRequest, useAgentTools, useAgentVersions, useAgents, useConfirmAgentDraft,
  useCreateAgentDraft, useDiscardAgentDraft, useUpdateAgentDraft, useUsageReport, type AgentPromptRequest, type AgentPromptVersion,
} from '../aiAgentsApi';
import { currentMonth } from '../aiApi';
import { inputCls, th } from './shared';

/**
 * ADR-099 – agent definitions (prompts) with version history. Viewing needs ai.prompt.manage or ai.usage.view; drafting, confirming and
 * discarding need ai.prompt.manage (critical, step-up). A confirmed version is never edited: a change is a new version, and every answer records
 * the version it used. Agents only read, suggest or draft – whatever the prompt says.
 */
export function AiAgentsTab() {
  const { t } = useTranslation();
  const agents = useAgents();
  const [selected, setSelected] = useState<string | null>(null);
  if (agents.isPending) return <Loading />;
  if (agents.isError) return <ErrorState error={agents.error} onRetry={() => void agents.refetch()} />;
  return (
    <div className="grid gap-4 lg:grid-cols-[minmax(0,2fr)_minmax(0,3fr)]">
      <Card title={t('aiAgents.list')}>
        <p className="mb-2 text-xs text-ink-muted">{t('aiAgents.hint')}</p>
        <table className="w-full text-sm">
          <thead><tr><th className={th}>{t('aiAgents.agent')}</th><th className={th}>{t('aiAgents.version')}</th><th className={th}>{t('aiAgents.level')}</th>
            <th className={th}>{t('aiAgents.tools')}</th></tr></thead>
          <tbody>
            {agents.data.map((a) => (
              <tr key={a.code} className={selected === a.code ? 'bg-primary-soft' : undefined}>
                <td><button className="text-left text-primary hover:underline" onClick={() => setSelected(a.code)}>{a.name}</button>
                  <div className="text-xs text-ink-muted">{a.code}</div></td>
                <td>v{a.activeVersion} <span className="text-xs text-ink-muted">{t(`aiAgents.source.${a.source}`)}</span>
                  {a.draftId && <span className="ml-1 text-xs text-warning">{t('aiAgents.hasDraft')}</span>}</td>
                <td>{t(`aiAgents.levels.${a.maxActionLevel}`)}</td>
                <td>{a.toolCount}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </Card>
      {selected ? <AgentVersions code={selected} /> : <EmptyState>{t('aiAgents.pick')}</EmptyState>}
    </div>
  );
}

function AgentVersions({ code }: { code: string }) {
  const { t } = useTranslation();
  const manage = useCan('ai.prompt.manage');
  const versions = useAgentVersions(code);
  const confirm = useConfirmAgentDraft();
  const discard = useDiscardAgentDraft();
  const [editing, setEditing] = useState<AgentPromptVersion | 'new' | null>(null);
  const [open, setOpen] = useState<number | null>(null);
  if (versions.isPending) return <Loading />;
  if (versions.isError) return <ErrorState error={versions.error} onRetry={() => void versions.refetch()} />;
  const list = [...versions.data].sort((a, b) => b.versionNo - a.versionNo);
  const active = list.find((v) => v.status === 'ACTIVE') ?? list[0];
  const draft = list.find((v) => v.status === 'DRAFT');
  const error = confirm.error ?? discard.error;
  return (
    <Card title={t('aiAgents.history', { code })}>
      {manage && !editing && (
        <div className="mb-3 flex flex-wrap gap-2">
          {draft ? (
            <>
              <Button onClick={() => setEditing(draft)}>{t('aiAgents.editDraft', { version: draft.versionNo })}</Button>
              <Button variant="primary" loading={confirm.isPending} onClick={() => confirm.mutate(draft.id)}>{t('aiAgents.confirm')}</Button>
              <Button variant="danger" loading={discard.isPending} onClick={() => discard.mutate(draft.id)}>{t('aiAgents.discard')}</Button>
            </>
          ) : (
            <Button onClick={() => setEditing('new')}>{t('aiAgents.newDraft')}</Button>
          )}
        </div>
      )}
      {manage && <p className="mb-2 text-xs text-ink-muted">{t('aiAgents.confirmHint')}</p>}
      {error && <p className="mb-2 text-sm text-danger" role="alert">{error.message}</p>}
      {editing && active && (
        <DraftEditor code={code} base={editing === 'new' ? active : editing} draftId={editing === 'new' ? null : editing.id} onDone={() => setEditing(null)} />
      )}
      <ol className="space-y-2">
        {list.map((v) => (
          <li key={`${v.versionNo}-${v.id}`} className="rounded border border-line p-2 text-sm">
            <button className="flex w-full flex-wrap items-center gap-2 text-left" aria-expanded={open === v.versionNo}
              onClick={() => setOpen(open === v.versionNo ? null : v.versionNo)}>
              <span className="font-medium">v{v.versionNo}</span>
              <span className="rounded bg-surface-2 px-1.5 text-xs">{t(`aiAgents.status.${v.status}`)}</span>
              <span className="text-xs text-ink-muted">{t(`aiAgents.source.${v.source}`)}</span>
              {v.confirmedAt && <span className="text-xs text-ink-muted">{t('aiAgents.confirmedAt', { at: formatDateTime(v.confirmedAt) })}</span>}
              {v.changeNote && <span className="text-xs">– {v.changeNote}</span>}
            </button>
            {open === v.versionNo && (
              <dl className="mt-2 grid gap-1 text-xs">
                <dt className="font-medium">{t('aiAgents.role')}</dt><dd>{v.role}</dd>
                <dt className="font-medium">{t('aiAgents.scope')}</dt><dd>{v.scope}</dd>
                <dt className="font-medium">{t('aiAgents.systemPrompt')}</dt><dd className="whitespace-pre-wrap">{v.systemPrompt}</dd>
                <dt className="font-medium">{t('aiAgents.tools')}</dt><dd>{v.toolCodes.join(', ')}</dd>
                <dt className="font-medium">{t('aiAgents.permissions')}</dt><dd>{v.requiredPermissions.join(', ') || '—'}</dd>
                <dt className="font-medium">{t('aiAgents.level')}</dt><dd>{t(`aiAgents.levels.${v.maxActionLevel}`)}</dd>
                <dt className="font-medium">{t('aiAgents.memory')}</dt><dd>{t(`aiAgents.memoryPolicies.${v.memoryPolicy}`)}</dd>
                <dt className="font-medium">{t('aiAgents.guardrails')}</dt><dd className="whitespace-pre-wrap">{v.guardrails.join('\n') || '—'}</dd>
                <dt className="font-medium">{t('aiAgents.contextTypes')}</dt><dd>{v.contextTypes.join(', ') || '—'}</dd>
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
  const save = () => {
    const body: AgentPromptRequest = { ...f, requiredPermissions: splitList(lists.permissions), guardrails: splitList(lists.guardrails, /\n/),
      lexicon: splitList(lists.lexicon), contextTypes: splitList(lists.contextTypes) };
    if (draftId) update.mutate({ id: draftId, body }, { onSuccess: onDone });
    else create.mutate({ code, body }, { onSuccess: onDone });
  };
  const toggleTool = (c: string) =>
    setF((x) => ({ ...x, toolCodes: x.toolCodes.includes(c) ? x.toolCodes.filter((y) => y !== c) : [...x.toolCodes, c] }));
  return (
    <form className="mb-4 grid gap-2 rounded border border-line p-3" onSubmit={(e) => { e.preventDefault(); save(); }}>
      <Field label={t('aiAgents.displayName')} value={f.displayName} onChange={(e) => setF({ ...f, displayName: e.target.value })} required maxLength={255} />
      <label className="grid gap-1 text-sm font-medium">{t('aiAgents.role')}
        <textarea className={inputCls} rows={2} maxLength={1000} value={f.role} onChange={(e) => setF({ ...f, role: e.target.value })} required /></label>
      <label className="grid gap-1 text-sm font-medium">{t('aiAgents.scope')}
        <textarea className={inputCls} rows={2} maxLength={2000} value={f.scope} onChange={(e) => setF({ ...f, scope: e.target.value })} required /></label>
      <label className="grid gap-1 text-sm font-medium">{t('aiAgents.systemPrompt')}
        <textarea className={inputCls} rows={8} maxLength={8000} value={f.systemPrompt} onChange={(e) => setF({ ...f, systemPrompt: e.target.value })} required />
      </label>
      <p className="text-xs text-ink-muted">{t('aiAgents.promptHint')}</p>
      <div className="grid grid-cols-2 gap-2">
        <label className="grid gap-1 text-sm font-medium">{t('aiAgents.level')}
          <select className={inputCls} value={f.maxActionLevel} onChange={(e) => setF({ ...f, maxActionLevel: e.target.value })}>
            {ACTION_LEVELS.map((l) => <option key={l} value={l}>{t(`aiAgents.levels.${l}`)}</option>)}
          </select></label>
        <label className="grid gap-1 text-sm font-medium">{t('aiAgents.memory')}
          <select className={inputCls} value={f.memoryPolicy} onChange={(e) => setF({ ...f, memoryPolicy: e.target.value })}>
            {MEMORY_POLICIES.map((m) => <option key={m} value={m}>{t(`aiAgents.memoryPolicies.${m}`)}</option>)}
          </select></label>
      </div>
      <fieldset className="grid max-h-48 gap-1 overflow-y-auto rounded border border-line p-2 text-xs">
        <legend className="text-sm font-medium">{t('aiAgents.tools')}</legend>
        {tools.isPending ? <Loading /> : tools.isError ? <p className="text-danger">{tools.error.message}</p> : tools.data.map((o) => (
          <label key={o.code} className="flex items-start gap-2" title={o.description}>
            <input type="checkbox" checked={f.toolCodes.includes(o.code)} onChange={() => toggleTool(o.code)} />
            <span><code>{o.code}</code> <span className="text-ink-muted">({o.level}{o.requiredPermission ? ` · ${o.requiredPermission}` : ''})</span></span>
          </label>
        ))}
      </fieldset>
      <Field label={t('aiAgents.permissions')} value={lists.permissions} onChange={(e) => setLists({ ...lists, permissions: e.target.value })} />
      <label className="grid gap-1 text-sm font-medium">{t('aiAgents.guardrails')}
        <textarea className={inputCls} rows={3} value={lists.guardrails} onChange={(e) => setLists({ ...lists, guardrails: e.target.value })} /></label>
      <Field label={t('aiAgents.lexicon')} value={lists.lexicon} onChange={(e) => setLists({ ...lists, lexicon: e.target.value })} />
      <Field label={t('aiAgents.contextTypes')} value={lists.contextTypes} onChange={(e) => setLists({ ...lists, contextTypes: e.target.value })} />
      <Field label={t('aiAgents.changeNote')} value={f.changeNote} onChange={(e) => setF({ ...f, changeNote: e.target.value })} maxLength={1000} required />
      {error && <p className="text-sm text-danger" role="alert">{error.message}</p>}
      <div className="flex gap-2">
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
  return (
    <Card title={t('aiAgents.usageTitle')}>
      <div className="mb-3 flex flex-wrap items-end gap-2">
        <Field label={t('aiAdmin.month')} type="month" value={periodMonth} onChange={(e) => setMonth(e.target.value)} />
        <label className="grid gap-1 text-sm font-medium">{t('aiAgents.groupBy')}
          <select className={inputCls} value={groupBy} onChange={(e) => setGroupBy(e.target.value)}>
            {USAGE_GROUPS.map((g) => <option key={g} value={g}>{t(`aiAgents.groups.${g}`)}</option>)}
          </select></label>
        <Field label={t('aiAgents.filterAgent')} value={agentCode} onChange={(e) => setAgent(e.target.value.toUpperCase())} placeholder="CONTRACT" />
        <Field label={t('aiAdmin.feature')} value={feature} onChange={(e) => setFeature(e.target.value.toUpperCase())} placeholder="ASSISTANT" />
      </div>
      {r.isPending ? <Loading /> : r.isError ? <ErrorState error={r.error} onRetry={() => void r.refetch()} /> : r.data.rows.length === 0 ? (
        <EmptyState>{t('aiAdmin.noUsage')}</EmptyState>
      ) : (
        <table className="w-full text-sm">
          <thead><tr><th className={th}>{t(`aiAgents.groups.${r.data.groupBy}`)}</th><th className={th}>{t('aiAdmin.calls')}</th>
            <th className={th}>{t('aiAgents.tokens')}</th><th className={th}>{t('aiAgents.errors')}</th><th className={th}>{t('aiAdmin.cost')}</th></tr></thead>
          <tbody>
            {r.data.rows.map((x) => (
              <tr key={x.key}><td>{x.label}</td><td>{formatNumber(x.calls)}</td><td>{formatNumber(x.tokensIn)} / {formatNumber(x.tokensOut)}</td>
                <td>{formatNumber(x.errors)}</td><td>{formatNumber(x.cost)}</td></tr>
            ))}
            <tr className="font-medium"><td>{t('aiAgents.total')}</td><td>{formatNumber(r.data.calls)}</td>
              <td>{formatNumber(r.data.tokensIn)} / {formatNumber(r.data.tokensOut)}</td><td /><td>{formatNumber(r.data.cost)}</td></tr>
          </tbody>
        </table>
      )}
    </Card>
  );
}
