import { useMemo, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Plus, Trash2 } from 'lucide-react';
import {
  Badge as DsBadge, Button, Card, DataTable, EmptyState, ErrorState, Loading, PageHeader, SegmentedControl, Skeleton, cx, useConfirm, type DataColumn, type Tone,
} from '../../../design-system';
import { TypedInput } from '../../../design-system/DateInput';
import { AdminEyebrow } from '../components/Settings';
import { formatDateTime, formatNumber } from '../../../platform/format';
import { useAuthStore } from '../../../platform/auth/authStore';
import { useCan } from '../../../platform/permissions/useCan';
import {
  allowedActions, availableCommands, defaultValue, depth, emptyDraft, fromVersion, insertPlaceholder, isGroup, listOps, newLeaf, noValueOps,
  unknownPlaceholders, LEAD_PRIORITIES, SETTABLE_FIELDS, useCatalog, useSaveSendingSettings, useSendingSettings, type SendingSettings, type SettableField, useCreateRule, useDryRun, useExecutions, useRejectRule, useRule, useRuleCommand, useRules, useTemplates,
  useUpdateRule, type Action, type RuleListItem, type ActionType, type Catalog, type ExecutionStatus, type Group, type Leaf, type Rule, type RuleDraft, type RuleStatus,
  type Trigger,
} from '../automationRulesApi';
import { inputCls, th } from './shared';
import { UserPicker, useUserNames } from '../../../domain-ui/UserPicker';

const statusTone: Record<string, Tone> = {
  ACTIVE: 'success', DONE: 'success', PAUSED: 'warning', PENDING: 'warning', SUBMITTED: 'warning', FAILED: 'danger', REJECTED: 'danger',
};
function Badge({ code }: { code: string }) {
  const { t } = useTranslation();
  return <DsBadge size="sm" tone={statusTone[code] ?? 'neutral'}>{t(`automations.status.${code}`, code)}</DsBadge>;
}

/** ADR-081: list of automation rules, the visual builder (event → conditions → actions), dry-run and the execution log. */
export function AutomationRulesPage() {
  const { t } = useTranslation();
  const canManage = useCan('automation.rule.manage');
  const [status, setStatus] = useState<RuleStatus | undefined>();
  const [selected, setSelected] = useState<number | 'new' | null>(null);
  const catalog = useCatalog();
  const rules = useRules(status);
  const triggers = useMemo(() => new Map((catalog.data?.triggers ?? []).map((x) => [x.code, x])), [catalog.data]);
  const columns: DataColumn<RuleListItem>[] = [
    { key: 'name', header: t('automations.name'), sortable: true, value: (r) => r.name, cell: (r) => <span className="font-medium">{r.name}</span> },
    { key: 'trigger', header: t('automations.trigger'), value: (r) => (r.triggerCode ? triggers.get(r.triggerCode)?.label ?? r.triggerCode : '—') },
    { key: 'status', header: t('automations.statusLabel'), cell: (r) => <Badge code={r.status} /> },
    { key: 'version', header: t('automations.version'), cell: (r) => (
      <span className="inline-flex items-center gap-1">v{r.latestVersionNo}{r.latestVersionStatus && r.latestVersionStatus !== 'ACTIVE' && <Badge code={r.latestVersionStatus} />}</span>
    ) },
    { key: 'stats', header: t('automations.last24h'), cell: (r) => <span className="num">{t('automations.stats', { done: formatNumber(r.done24h), failed: formatNumber(r.failed24h) })}</span> },
  ];
  const filters = [undefined, 'ACTIVE', 'DRAFT', 'PAUSED'] as const;
  return (
    <div className="flex flex-col gap-4">
      <PageHeader eyebrow={<AdminEyebrow />} title={t('automations.title')} description={t('automations.intro')} actions={canManage && (
        <Button variant="primary" onClick={() => setSelected('new')}><Plus className="h-4 w-4" aria-hidden />{t('automations.new')}</Button>
      )} />
      <SegmentedControl label={t('automations.statusLabel')} value={status ?? 'all'} onChange={(v) => setStatus(v === 'all' ? undefined : v as RuleStatus)}
        options={filters.map((s) => ({ value: s ?? 'all', label: s ? t(`automations.status.${s}`) : t('automations.all') }))} />
      {catalog.isPending ? <Card><Skeleton lines={5} /></Card> : catalog.isError ? <ErrorState error={catalog.error} /> : (
        <Card padding="sm">
          <DataTable caption={t('automations.title')} columns={columns} rows={rules.data ?? []} rowKey={(r) => r.id}
            loading={rules.isPending} error={rules.isError ? rules.error : undefined} onRetry={() => void rules.refetch()}
            empty={t('automations.empty')} onRowClick={(r) => setSelected(r.id)} rowLabel={(r) => r.name}
            selectedKey={typeof selected === 'number' ? selected : undefined} />
        </Card>
      )}
      {catalog.data && selected === 'new' && <RuleEditor key="new" catalog={catalog.data} onSaved={(r) => setSelected(r.id)} />}
      {catalog.data && typeof selected === 'number' && <RuleDetail key={selected} id={selected} catalog={catalog.data} />}
      <SendingSettingsCard />
    </div>
  );
}

/** ADR-096 (BQ-174): quiet hours (Vietnam time) and the hourly cap of the tenant; marketing never goes out in quiet hours. */
function SendingSettingsCard() {
  const { t } = useTranslation();
  const canEdit = useCan('automation.rule.activate');
  const q = useSendingSettings();
  const save = useSaveSendingSettings();
  const [draft, setDraft] = useState<Omit<SendingSettings, 'isDefault' | 'bounds'> | null>(null);
  if (q.isPending) return null;
  if (q.isError) return <ErrorState error={q.error} />;
  const v = draft ?? q.data;
  const num = (k: 'quietFromHour' | 'quietUntilHour' | 'maxMessagesPerHour', min: number, max: number) => (
    <label className="flex flex-col gap-1">{t(`automations.sending.${k}`)}
      <input type="number" min={min} max={max} disabled={!canEdit} className={`w-28 ${inputCls}`} value={v[k]}
        onChange={(e) => setDraft({ ...v, [k]: Number(e.target.value) })} /></label>
  );
  return (
    <Card title={t('automations.sending.title')}>
      <p className="mb-2 text-xs text-ink-muted">{t('automations.sending.hint')}</p>
      <div className="flex flex-wrap items-end gap-3 text-sm">
        {num('quietFromHour', 18, 22)}
        {num('quietUntilHour', 6, 9)}
        {num('maxMessagesPerHour', 1, 1000)}
        <label className="flex items-center gap-1"><input type="checkbox" disabled={!canEdit} checked={v.allowServiceInQuietHours}
          onChange={(e) => setDraft({ ...v, allowServiceInQuietHours: e.target.checked })} />{t('automations.sending.allowService')}</label>
        {canEdit && draft && <Button variant="primary" loading={save.isPending} onClick={() => save.mutate(draft, { onSuccess: () => setDraft(null) })}>
          {t('app.save')}</Button>}
      </div>
      {q.data.isDefault && <p className="mt-2 text-xs text-ink-muted">{t('automations.sending.isDefault')}</p>}
      {save.isError && <ErrorState error={save.error} />}
    </Card>
  );
}

function RuleDetail({ id, catalog }: { id: number; catalog: Catalog }) {
  const { t } = useTranslation();
  const q = useRule(id);
  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  return (
    <div className="grid gap-4">
      <LifecycleCard rule={q.data} />
      <RuleEditor key={`${q.data.id}-${q.data.versions[0]?.id}-${q.data.versions[0]?.status}`} catalog={catalog} rule={q.data} />
      <DryRunCard id={id} />
      <ExecutionLog id={id} />
      <p className="text-xs text-ink-muted">{t('automations.auditNote')}</p>
    </div>
  );
}

function LifecycleCard({ rule }: { rule: Rule }) {
  const { t } = useTranslation();
  const me = useAuthStore((s) => s.me);
  const canManage = useCan('automation.rule.manage');
  const canActivate = useCan('automation.rule.activate');
  const command = useRuleCommand();
  const reject = useRejectRule();
  const [reason, setReason] = useState('');
  const { confirm } = useConfirm();
  const commands = availableCommands(rule, { userId: me?.userId ?? 0, canManage, canActivate });
  const latest = rule.versions[0];
  const selfSubmitted = latest?.status === 'SUBMITTED' && canActivate && !commands.includes('activate');
  return (
    <Card title={<span className="flex items-center gap-2">{rule.name} <Badge code={rule.status} /></span>}>
      <div className="grid gap-3 p-4 text-sm">
        <ol className="flex flex-wrap gap-2">
          {rule.versions.map((v) => (
            <li key={v.id} className="rounded border border-line px-2 py-1">
              v{v.versionNo} <Badge code={v.status} />
              {v.activatedAt && <span className="ml-1 text-xs text-ink-muted">{t('automations.activatedAt', { at: formatDateTime(v.activatedAt) })}</span>}
              {v.rejectReason && <span className="ml-1 text-xs text-danger-fg">{v.rejectReason}</span>}
            </li>
          ))}
        </ol>
        {selfSubmitted && <p className="text-xs text-ink-muted">{t('automations.fourEyes')}</p>}
        {(command.isError || reject.isError) && <ErrorState error={command.error ?? reject.error} />}
        <div className="flex flex-wrap items-end gap-2">
          {commands.map((c) => (
            <Button key={c} variant={c === 'activate' ? 'primary' : 'secondary'} loading={command.isPending}
              onClick={async () => {
                if (c !== 'activate' || await confirm({ title: t('automations.cmd.activate'), message: t('automations.activateConfirm'), confirmLabel: t('automations.cmd.activate') }))
                  command.mutate({ id: rule.id, command: c });
              }}>
              {t(`automations.cmd.${c}`)}
            </Button>
          ))}
          {canActivate && latest?.status === 'SUBMITTED' && (
            <>
              <input className={inputCls} placeholder={t('automations.rejectReason')} value={reason} onChange={(e) => setReason(e.target.value)} />
              <Button variant="danger" disabled={!reason.trim()} loading={reject.isPending} onClick={() => reject.mutate({ id: rule.id, reason })}>
                {t('automations.cmd.reject')}
              </Button>
            </>
          )}
        </div>
      </div>
    </Card>
  );
}

/** The builder: Khi [sự kiện] · Và [điều kiện] · Thì [hành động]. Editing an active rule creates a new draft version. */
function RuleEditor({ catalog, rule, onSaved }: { catalog: Catalog; rule?: Rule; onSaved?: (r: Rule) => void }) {
  const { t } = useTranslation();
  const canManage = useCan('automation.rule.manage');
  const latest = rule?.versions[0];
  const [d, setD] = useState<RuleDraft>(() => (rule && latest ? fromVersion(rule, latest) : emptyDraft(catalog.triggers[0])));
  const create = useCreateRule();
  const update = useUpdateRule();
  const trigger = catalog.triggers.find((x) => x.code === d.triggerCode);
  const readOnly = !canManage || latest?.status === 'SUBMITTED';
  const modules = [...new Set(catalog.triggers.map((x) => x.module))];
  const save = rule ? update : create;
  const setTrigger = (code: string) => {
    const next = catalog.triggers.find((x) => x.code === code);
    setD({ ...d, triggerCode: code, triggerOffset: next?.kind === 'SCHEDULE' ? next.offsetMin : null, condition: { op: 'AND', items: [] },
      actions: emptyDraft(next).actions });
  };
  const submit = () => {
    if (rule) update.mutate({ id: rule.id, draft: d }, { onSuccess: (r) => onSaved?.(r) });
    else create.mutate(d, { onSuccess: (r) => onSaved?.(r) });
  };
  return (
    <Card title={rule ? t('automations.editTitle', { v: latest?.versionNo }) : t('automations.new')}>
      <fieldset disabled={readOnly} className="grid min-w-0 grid-cols-1 gap-4 p-4 text-sm">
        {rule?.status === 'ACTIVE' && latest?.status === 'ACTIVE' && <p className="text-xs text-ink-muted">{t('automations.newVersionNote')}</p>}
        <div className="grid gap-2 md:grid-cols-2">
          <label className="block">{t('automations.name')}
            <input className={`mt-1 block w-full ${inputCls}`} maxLength={200} value={d.name} onChange={(e) => setD({ ...d, name: e.target.value })} />
          </label>
          <label className="block">{t('automations.description')}
            <input className={`mt-1 block w-full ${inputCls}`} maxLength={1000} value={d.description} onChange={(e) => setD({ ...d, description: e.target.value })} />
          </label>
        </div>

        <section aria-label={t('automations.when')} className="rounded border border-line p-3">
          <h3 className="mb-2 font-semibold">1. {t('automations.when')}</h3>
          <div className="flex flex-wrap items-end gap-2">
            <select aria-label={t('automations.trigger')} className={inputCls} value={d.triggerCode} onChange={(e) => setTrigger(e.target.value)}>
              {modules.map((m) => (
                <optgroup key={m} label={t(`automations.module.${m}`, m)}>
                  {catalog.triggers.filter((x) => x.module === m).map((x) => <option key={x.code} value={x.code}>{x.label}</option>)}
                </optgroup>
              ))}
            </select>
            {trigger?.kind === 'SCHEDULE' && (
              <label className="flex items-center gap-1">N =
                <input type="number" className={`w-20 ${inputCls}`} min={trigger.offsetMin} max={trigger.offsetMax} value={d.triggerOffset ?? trigger.offsetMin}
                  onChange={(e) => setD({ ...d, triggerOffset: Number(e.target.value) })} />
                {t(`automations.unit.${trigger.offsetUnit}`)}
              </label>
            )}
          </div>
          {trigger?.kind === 'SCHEDULE' && <p className="mt-1 text-xs text-ink-muted">{t('automations.scheduleNote')}</p>}
        </section>

        {trigger && (
          <section aria-label={t('automations.and')} className="rounded border border-line p-3">
            <h3 className="mb-2 font-semibold">2. {t('automations.and')}</h3>
            <ConditionEditor group={d.condition} trigger={trigger} catalog={catalog} level={1} onChange={(condition) => setD({ ...d, condition })} />
          </section>
        )}

        {trigger && (
          <section aria-label={t('automations.then')} className="rounded border border-line p-3">
            <h3 className="mb-2 font-semibold">3. {t('automations.then')}</h3>
            <div className="grid gap-3">
              {d.actions.map((a, i) => (
                <ActionEditor key={i} action={a} trigger={trigger} onChange={(next) => setD({ ...d, actions: d.actions.map((x, j) => (j === i ? next : x)) })}
                  onRemove={d.actions.length > 1 ? () => setD({ ...d, actions: d.actions.filter((_, j) => j !== i) }) : undefined} />
              ))}
              {d.actions.length < catalog.maxActions && (
                <Button type="button" variant="ghost" onClick={() => setD({ ...d, actions: [...d.actions, { type: 'NOTIFY', recipient: trigger.hasOwner ? 'OWNER' : 'USER', title: '' }] })}>
                  <Plus className="h-4 w-4" aria-hidden />{t('automations.addAction')}
                </Button>
              )}
            </div>
            <p className="mt-2 text-xs text-ink-muted">{t('automations.forbiddenNote')}</p>
          </section>
        )}

        <div className="grid gap-2 md:grid-cols-2">
          <label className="block">{t('automations.maxPerHour')}
            <input type="number" min={1} max={1000} className={`mt-1 block w-full ${inputCls}`} value={d.maxPerHour}
              onChange={(e) => setD({ ...d, maxPerHour: Math.max(1, Math.min(1000, Number(e.target.value) || 1)) })} />
          </label>
          <label className="block">{t('automations.changeNote')}
            <input className={`mt-1 block w-full ${inputCls}`} maxLength={1000} value={d.changeNote} onChange={(e) => setD({ ...d, changeNote: e.target.value })} />
          </label>
        </div>
        {save.isError && <ErrorState error={save.error} />}
        {save.isSuccess && <p role="status" className="text-success-fg">{t('automations.saved')}</p>}
        {!readOnly && (
          <div><Button variant="primary" type="button" loading={save.isPending} disabled={!d.name.trim() || !trigger} onClick={submit}>{t('automations.saveDraft')}</Button></div>
        )}
      </fieldset>
    </Card>
  );
}

function ConditionEditor({ group, trigger, catalog, level, onChange, onRemove }: {
  group: Group; trigger: Trigger; catalog: Catalog; level: number; onChange: (g: Group) => void; onRemove?: () => void;
}) {
  const { t } = useTranslation();
  const set = (i: number, x: Leaf | Group) => onChange({ ...group, items: group.items.map((y, j) => (j === i ? x : y)) });
  const remove = (i: number) => onChange({ ...group, items: group.items.filter((_, j) => j !== i) });
  const first = trigger.fields[0];
  return (
    <div className={cx('grid gap-2', level > 1 && 'rounded border border-dashed border-line-strong p-2')}>
      <div className="flex items-center gap-2">
        <select aria-label={t('automations.logic')} className={inputCls} value={group.op} onChange={(e) => onChange({ ...group, op: e.target.value as 'AND' | 'OR' })}>
          <option value="AND">{t('automations.allOf')}</option><option value="OR">{t('automations.anyOf')}</option>
        </select>
        {onRemove && <Button type="button" variant="ghost" aria-label={t('automations.remove')} onClick={onRemove}><Trash2 className="h-4 w-4" aria-hidden /></Button>}
      </div>
      {group.items.length === 0 && <p className="text-xs text-ink-muted">{t('automations.noCondition')}</p>}
      {group.items.map((x, i) => isGroup(x)
        ? <ConditionEditor key={i} group={x} trigger={trigger} catalog={catalog} level={level + 1} onChange={(g) => set(i, g)} onRemove={() => remove(i)} />
        : <LeafEditor key={i} leaf={x} trigger={trigger} catalog={catalog} onChange={(l) => set(i, l)} onRemove={() => remove(i)} />)}
      <div className="flex gap-2">
        {first && <Button type="button" variant="ghost" onClick={() => onChange({ ...group, items: [...group.items, newLeaf(first, catalog)] })}>
          <Plus className="h-4 w-4" aria-hidden />{t('automations.addCondition')}</Button>}
        {first && level < catalog.maxDepth && depth(group) < catalog.maxDepth + 1 && (
          <Button type="button" variant="ghost" onClick={() => onChange({ ...group, items: [...group.items, { op: group.op === 'AND' ? 'OR' : 'AND', items: [newLeaf(first, catalog)] }] })}>
            <Plus className="h-4 w-4" aria-hidden />{t('automations.addGroup')}</Button>
        )}
      </div>
    </div>
  );
}

function LeafEditor({ leaf, trigger, catalog, onChange, onRemove }: { leaf: Leaf; trigger: Trigger; catalog: Catalog; onChange: (l: Leaf) => void; onRemove: () => void }) {
  const { t } = useTranslation();
  const found = trigger.fields.find((f) => f.key === leaf.field) ?? trigger.fields[0];
  if (!found) return null;
  const field = found;
  const ops = catalog.operators[field.type];
  const list = listOps.includes(leaf.operator);
  const valueInput = () => {
    if (noValueOps.includes(leaf.operator)) return null;
    if (field.type === 'BOOL')
      return <select aria-label={t('automations.value')} className={inputCls} value={String(leaf.value)} onChange={(e) => onChange({ ...leaf, value: e.target.value === 'true' })}>
        <option value="true">{t('automations.yes')}</option><option value="false">{t('automations.no')}</option></select>;
    if (field.type === 'ENUM' && field.values)
      return list
        ? <select aria-label={t('automations.value')} multiple className={inputCls} value={(leaf.value as string[]) ?? []}
            onChange={(e) => onChange({ ...leaf, value: [...e.target.selectedOptions].map((o) => o.value) })}>
            {field.values.map((v) => <option key={v} value={v}>{t(`automations.enum.${v}`, v)}</option>)}</select>
        : <select aria-label={t('automations.value')} className={inputCls} value={String(leaf.value ?? '')} onChange={(e) => onChange({ ...leaf, value: e.target.value })}>
            {field.values.map((v) => <option key={v} value={v}>{t(`automations.enum.${v}`, v)}</option>)}</select>;
    const numeric = field.type === 'NUMBER' || field.type === 'ID';
    if (list)
      return <input aria-label={t('automations.value')} className={inputCls} placeholder={t('automations.listHint')} value={((leaf.value as unknown[]) ?? []).join(', ')}
        onChange={(e) => onChange({ ...leaf, value: e.target.value.split(',').map((s) => s.trim()).filter(Boolean).map((s) => (numeric ? Number(s) : s)) })} />;
    return <TypedInput aria-label={t('automations.value')} className={inputCls} type={field.type === 'DATE' ? 'date' : numeric ? 'number' : 'text'} value={String(leaf.value ?? '')}
      onChange={(e) => onChange({ ...leaf, value: numeric ? Number(e.target.value) : e.target.value })} />;
  };
  return (
    <div className="flex flex-wrap items-center gap-2">
      <select aria-label={t('automations.field')} className={inputCls} value={field.key}
        onChange={(e) => onChange(newLeaf(trigger.fields.find((f) => f.key === e.target.value)!, catalog))}>
        {trigger.fields.map((f) => <option key={f.key} value={f.key}>{f.label}</option>)}
      </select>
      <select aria-label={t('automations.operator')} className={inputCls} value={leaf.operator}
        onChange={(e) => onChange({ ...leaf, operator: e.target.value, value: defaultValue(field, e.target.value) })}>
        {ops.map((o) => <option key={o} value={o}>{t(`automations.op.${o}`, o)}</option>)}
      </select>
      {valueInput()}
      <Button type="button" variant="ghost" aria-label={t('automations.remove')} onClick={onRemove}><Trash2 className="h-4 w-4" aria-hidden /></Button>
    </div>
  );
}

function ActionEditor({ action: a, trigger, onChange, onRemove }: { action: Action; trigger: Trigger; onChange: (a: Action) => void; onRemove?: () => void }) {
  const { t } = useTranslation();
  const canManage = useCan('automation.rule.manage');
  const templates = useTemplates(canManage && a.type === 'SEND_MESSAGE');
  const focused = useRef<{ name: 'smsText' | 'title' | 'body' | 'subject' | 'content'; caret: number | null }>({ name: 'title', caret: null });
  const types = allowedActions(trigger);
  const message = a.type === 'SEND_MESSAGE';
  const keys = [...trigger.fields.map((f) => f.key), ...(message ? ['customer_name'] : [])];
  const textProps = (name: 'smsText' | 'title' | 'body' | 'subject' | 'content') => ({
    value: (a[name] as string | undefined) ?? '',
    onChange: (e: { target: { value: string } }) => onChange({ ...a, [name]: e.target.value }),
    onFocus: () => { focused.current = { name, caret: null }; },
    onSelect: (e: { currentTarget: HTMLInputElement | HTMLTextAreaElement }) => { focused.current = { name, caret: e.currentTarget.selectionStart }; },
    className: `mt-1 block w-full ${inputCls}`,
  });
  const unknown = ['smsText', 'title', 'body', 'subject', 'content'].flatMap((n) => unknownPlaceholders(a[n as keyof Action] as string | undefined, trigger, message));
  const setType = (type: ActionType) => onChange(type === 'SEND_MESSAGE' ? { type, channel: 'SMS', purpose: 'SERVICE', smsText: '', delayMinutes: a.delayMinutes }
    : type === 'NOTIFY' ? { type, recipient: trigger.hasOwner ? 'OWNER' : 'USER', title: '', delayMinutes: a.delayMinutes }
    : type === 'SET_FIELD' ? { type, field: 'LEAD_PRIORITY', value: 'HIGH', delayMinutes: a.delayMinutes }
    : { type, assignee: trigger.hasOwner ? 'OWNER' : 'USER', subject: '', dueInHours: 24, delayMinutes: a.delayMinutes });
  return (
    <div className="grid gap-2 rounded border border-line bg-surface-2/40 p-2">
      <div className="flex flex-wrap items-end gap-2">
        <select aria-label={t('automations.actionType')} className={inputCls} value={a.type} onChange={(e) => setType(e.target.value as ActionType)}>
          {types.map((x) => <option key={x} value={x}>{t(`automations.action.${x}`)}</option>)}
        </select>
        <label className="flex items-center gap-1">{t('automations.delay')}
          <input type="number" min={0} max={43200} className={`w-24 ${inputCls}`} value={a.delayMinutes ?? 0}
            onChange={(e) => onChange({ ...a, delayMinutes: Math.max(0, Number(e.target.value) || 0) })} />{t('automations.minutes')}
        </label>
        {onRemove && <Button type="button" variant="ghost" aria-label={t('automations.remove')} onClick={onRemove}><Trash2 className="h-4 w-4" aria-hidden /></Button>}
      </div>
      {message && (
        <>
          <div className="flex flex-wrap gap-2">
            <select aria-label={t('automations.channel')} className={inputCls} value={a.channel} onChange={(e) => onChange({ ...a, channel: e.target.value as 'SMS' | 'ZALO' })}>
              <option value="SMS">SMS</option><option value="ZALO">Zalo ZNS</option>
            </select>
            <select aria-label={t('automations.purpose')} className={inputCls} value={a.purpose} onChange={(e) => onChange({ ...a, purpose: e.target.value as 'SERVICE' | 'MARKETING' })}>
              <option value="SERVICE">{t('automations.purposeService')}</option><option value="MARKETING">{t('automations.purposeMarketing')}</option>
            </select>
            {templates.data && templates.data.length > 0 && (
              <select aria-label={t('automations.template')} className={inputCls} value="" onChange={(e) => {
                const tpl = templates.data[Number(e.target.value)];
                if (tpl) onChange({ ...a, channel: tpl.channel, smsText: tpl.smsText ?? undefined, templateId: tpl.templateId ?? undefined });
              }}>
                <option value="">{t('automations.pickTemplate')}</option>
                {templates.data.map((tpl, i) => <option key={i} value={i}>{t(`auto.code.${tpl.source}`, tpl.source)} · {tpl.channel}</option>)}
              </select>
            )}
          </div>
          <p className="text-xs text-ink-muted">{t('automations.consentNote')}</p>
          {a.channel === 'ZALO'
            ? <label className="block">{t('automations.templateId')}<input className={`mt-1 block w-full ${inputCls}`} maxLength={100} value={a.templateId ?? ''} onChange={(e) => onChange({ ...a, templateId: e.target.value })} /></label>
            : <label className="block">{t('automations.smsText')}<textarea rows={3} maxLength={612} {...textProps('smsText')} /></label>}
        </>
      )}
      {a.type === 'NOTIFY' && (
        <>
          <Recipient value={a.recipient ?? 'USER'} options={trigger.hasOwner ? ['OWNER', 'OWNER_MANAGER', 'USER', 'ROLE'] : ['USER', 'ROLE']}
            userId={a.userId} roleCode={a.roleCode} onChange={(v) => onChange({ ...a, ...v })} />
          <label className="block">{t('automations.notifyTitle')}<input maxLength={200} {...textProps('title')} /></label>
          <label className="block">{t('automations.notifyBody')}<textarea rows={2} maxLength={1000} {...textProps('body')} /></label>
        </>
      )}
      {a.type === 'SET_FIELD' && (
        <div className="flex flex-wrap items-end gap-2">
          <select aria-label={t('automations.setField')} className={inputCls} value={a.field ?? 'LEAD_PRIORITY'}
            onChange={(e) => onChange({ ...a, field: e.target.value as SettableField, value: e.target.value === 'LEAD_PRIORITY' ? 'HIGH' : '' })}>
            {SETTABLE_FIELDS.map((f) => <option key={f} value={f}>{t(`automations.settable.${f}`)}</option>)}
          </select>
          {(a.field ?? 'LEAD_PRIORITY') === 'LEAD_PRIORITY' ? (
            <select aria-label={t('automations.value')} className={inputCls} value={a.value ?? 'HIGH'} onChange={(e) => onChange({ ...a, value: e.target.value })}>
              {LEAD_PRIORITIES.map((p) => <option key={p} value={p}>{t(`crm.lead.priorities.${p}`)}</option>)}
            </select>
          ) : (
            <label className="block min-w-64 flex-1">{a.field === 'LEAD_TAG' ? t('automations.tagCode') : t('automations.noteText')}
              <input className={`mt-1 block w-full ${inputCls}`} maxLength={a.field === 'LEAD_TAG' ? 50 : 1000} value={a.value ?? ''}
                onChange={(e) => onChange({ ...a, value: e.target.value })} /></label>
          )}
          <p className="w-full text-xs text-ink-muted">{t('automations.setFieldHint')}</p>
        </div>
      )}
      {a.type === 'CREATE_TASK' && (
        <>
          <Recipient value={a.assignee ?? 'OWNER'} options={trigger.hasOwner ? ['OWNER', 'USER'] : ['USER']} userId={a.userId}
            onChange={(v) => onChange({ ...a, assignee: v.recipient as 'OWNER' | 'USER', userId: v.userId })} />
          <label className="block">{t('automations.taskSubject')}<input maxLength={200} {...textProps('subject')} /></label>
          <label className="block">{t('automations.taskContent')}<textarea rows={2} maxLength={2000} {...textProps('content')} /></label>
          <label className="flex items-center gap-1">{t('automations.dueInHours')}
            <input type="number" min={1} max={720} className={`w-24 ${inputCls}`} value={a.dueInHours ?? 24} onChange={(e) => onChange({ ...a, dueInHours: Number(e.target.value) || 24 })} />
          </label>
        </>
      )}
      <div className="flex flex-wrap items-center gap-1 text-xs">
        <span className="text-ink-muted">{t('automations.insertVariable')}:</span>
        {keys.map((k) => (
          <button key={k} type="button" className="rounded bg-surface-2 px-1.5 py-0.5 font-mono hover:bg-line" onClick={() => {
            const { name, caret } = focused.current;
            const target = message && a.channel === 'SMS' ? 'smsText' : name === 'smsText' ? (a.type === 'CREATE_TASK' ? 'subject' : 'title') : name;
            onChange({ ...a, [target]: insertPlaceholder((a[target] as string | undefined) ?? '', k, target === name ? caret : null) });
          }}>{`{${k}}`}</button>
        ))}
      </div>
      {unknown.length > 0 && <p role="alert" className="text-xs text-danger-fg">{t('automations.unknownVariable', { keys: unknown.join(', ') })}</p>}
    </div>
  );
}

function Recipient({ value, options, userId, roleCode, onChange }: {
  value: string; options: string[]; userId?: number; roleCode?: string; onChange: (v: { recipient: Action['recipient']; userId?: number; roleCode?: string }) => void;
}) {
  const { t } = useTranslation();
  const names = useUserNames(value === 'USER' ? [userId] : []);
  return (
    <div className="flex flex-wrap items-end gap-2">
      <select aria-label={t('automations.recipient')} className={inputCls} value={value}
        onChange={(e) => onChange({ recipient: e.target.value as Action['recipient'], userId: undefined, roleCode: undefined })}>
        {options.map((o) => <option key={o} value={o}>{t(`automations.recipients.${o}`)}</option>)}
      </select>
      {value === 'USER' && (
        <div className="min-w-64">
          <span className="text-sm">{t('automations.userId')}</span>
          <UserPicker value={userId ?? null} currentName={userId ? names.data?.[userId] : null} className={inputCls} label={t('automations.userId')}
            onChange={(id) => onChange({ recipient: 'USER', userId: id ?? undefined })} />
        </div>
      )}
      {value === 'ROLE' && (
        <label className="flex items-center gap-1">{t('automations.roleCode')}
          <input className={`w-40 ${inputCls}`} value={roleCode ?? ''} onChange={(e) => onChange({ recipient: 'ROLE', roleCode: e.target.value.toUpperCase() })} />
        </label>
      )}
    </div>
  );
}

function DryRunCard({ id }: { id: number }) {
  const { t } = useTranslation();
  const canManage = useCan('automation.rule.manage');
  const dry = useDryRun();
  const [days, setDays] = useState(7);
  if (!canManage) return null;
  return (
    <Card title={t('automations.dryRun')} actions={
      <div className="flex items-center gap-2 text-sm">
        <select aria-label={t('automations.days')} className={inputCls} value={days} onChange={(e) => setDays(Number(e.target.value))}>
          {[1, 7, 30, 90].map((n) => <option key={n} value={n}>{t('automations.lastDays', { n })}</option>)}
        </select>
        <Button loading={dry.isPending} onClick={() => dry.mutate({ id, days })}>{t('automations.tryRecent')}</Button>
      </div>}>
      <div className="p-4 text-sm">
        <p className="mb-2 text-xs text-ink-muted">{t('automations.dryRunNote')}</p>
        {dry.isError && <ErrorState error={dry.error} />}
        {dry.data && (
          <>
            <p role="status" className="mb-2">{t('automations.dryRunResult', { scanned: formatNumber(dry.data.scanned), matched: formatNumber(dry.data.matched) })}</p>
            <table className="w-full text-xs">
              <thead><tr><th className={th}>{t('automations.when')}</th><th className={th}>{t('automations.object')}</th><th className={th}>{t('automations.result')}</th></tr></thead>
              <tbody>
                {dry.data.items.map((i) => (
                  <tr key={i.eventKey} className="border-t border-line">
                    <td className="py-1">{formatDateTime(i.occurredAt)}</td>
                    <td>{i.entityType} #{i.entityId}</td>
                    <td>{i.matched ? t('automations.wouldRun') : t(`automations.skip.${i.reason}`, i.reason ?? '')}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </>
        )}
      </div>
    </Card>
  );
}

function ExecutionLog({ id }: { id: number }) {
  const { t } = useTranslation();
  const [status, setStatus] = useState<ExecutionStatus | undefined>();
  const q = useExecutions(id, status);
  const statuses: ExecutionStatus[] = ['PENDING', 'DONE', 'SKIPPED_CONDITION', 'SKIPPED_CONSENT', 'SKIPPED_RATE_LIMIT', 'SKIPPED_LOOP', 'FAILED', 'CANCELLED'];
  return (
    <Card title={t('automations.log')} actions={
      <select aria-label={t('automations.statusLabel')} className={inputCls} value={status ?? ''} onChange={(e) => setStatus((e.target.value || undefined) as ExecutionStatus | undefined)}>
        <option value="">{t('automations.all')}</option>
        {statuses.map((s) => <option key={s} value={s}>{t(`automations.status.${s}`)}</option>)}
      </select>}>
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} /> : q.data.length === 0 ? <EmptyState>{t('automations.noExecutions')}</EmptyState> : (
        <table className="w-full text-xs">
          <thead><tr>
            <th className={cx(th, 'p-2')}>{t('automations.runAt')}</th><th className={th}>{t('automations.object')}</th><th className={th}>{t('automations.actionType')}</th>
            <th className={th}>{t('automations.statusLabel')}</th><th className={th}>{t('automations.reason')}</th>
          </tr></thead>
          <tbody>
            {q.data.map((e) => (
              <tr key={e.id} className="border-t border-line">
                <td className="p-2">{formatDateTime(e.executedAt ?? e.runAt)}</td>
                <td>{e.entityType} #{e.entityId} · v{e.versionNo}</td>
                <td>{e.actionNo === 0 ? '—' : t(`automations.action.${e.actionType}`, e.actionType)}</td>
                <td><Badge code={e.status} /></td>
                <td>{e.reason ? t(`errors.${e.reason}`, e.reason) : ''}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </Card>
  );
}
