import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from '../../platform/http/client';

/**
 * Tenant-configured automation rules (ADR-081): "khi [sự kiện] và [điều kiện] thì [hành động]". The catalogue of events, fields, operators and
 * actions comes from the server; nothing here can add an action the server does not allow (no approval, price, ledger, money, status, delete).
 */
export type FieldType = 'STRING' | 'ENUM' | 'NUMBER' | 'DATE' | 'BOOL' | 'ID';
export type TriggerField = { key: string; label: string; type: FieldType; values: string[] | null };
export type Trigger = {
  code: string; label: string; module: string; kind: 'EVENT' | 'SCHEDULE'; eventType: string | null; entityType: string; fields: TriggerField[];
  hasCustomer: boolean; hasOwner: boolean; canCreateTask: boolean; offsetUnit: 'HOURS' | 'DAYS' | null; offsetMin: number; offsetMax: number;
};
export type Catalog = { triggers: Trigger[]; operators: Record<FieldType, string[]>; actionTypes: string[]; recipients: string[]; maxDepth: number;
  maxActions: number; maxDelayMinutes: number };

export type Leaf = { field: string; operator: string; value?: unknown };
export type Group = { op: 'AND' | 'OR'; items: (Leaf | Group)[] };
export type ActionType = 'SEND_MESSAGE' | 'NOTIFY' | 'CREATE_TASK' | 'SET_FIELD';
/** ADR-096 (BQ-174): the only fields an automation may write – never a status, price, owner or amount. */
export type SettableField = 'LEAD_PRIORITY' | 'LEAD_TAG' | 'SYSTEM_NOTE';
export const SETTABLE_FIELDS: SettableField[] = ['LEAD_PRIORITY', 'LEAD_TAG', 'SYSTEM_NOTE'];
export const LEAD_PRIORITIES = ['LOW', 'NORMAL', 'HIGH', 'URGENT'] as const;
export type Action = {
  type: ActionType; delayMinutes?: number;
  channel?: 'SMS' | 'ZALO'; purpose?: 'SERVICE' | 'MARKETING'; smsText?: string; templateId?: string;
  recipient?: 'OWNER' | 'OWNER_MANAGER' | 'USER' | 'ROLE'; userId?: number; roleCode?: string; title?: string; body?: string;
  assignee?: 'OWNER' | 'USER'; subject?: string; content?: string; dueInHours?: number;
  field?: SettableField; value?: string;
};

export type RuleStatus = 'DRAFT' | 'ACTIVE' | 'PAUSED';
export type VersionStatus = 'DRAFT' | 'SUBMITTED' | 'ACTIVE' | 'SUPERSEDED' | 'REJECTED';
export type RuleListItem = { id: number; name: string; legalEntityId: number; projectId: number | null; status: RuleStatus; triggerCode: string | null;
  activeVersionNo: number | null; latestVersionNo: number; latestVersionStatus: VersionStatus | null; createdAt: string; done24h: number; failed24h: number };
export type RuleVersion = { id: number; versionNo: number; triggerCode: string; triggerOffset: number | null; condition: Group | Record<string, never>;
  actions: Action[]; maxPerHour: number; status: VersionStatus; createdBy: number | null; updatedBy: number | null; createdAt: string;
  submittedBy: number | null; submittedAt: string | null; activatedBy: number | null; activatedAt: string | null; rejectedBy: number | null;
  rejectReason: string | null; changeNote: string | null };
export type Rule = { id: number; name: string; description: string | null; legalEntityId: number; projectId: number | null; status: RuleStatus;
  activeVersionId: number | null; pausedAt: string | null; createdBy: number | null; createdAt: string; versions: RuleVersion[] };
export type ExecutionStatus = 'PENDING' | 'DONE' | 'SKIPPED_CONDITION' | 'SKIPPED_CONSENT' | 'SKIPPED_RATE_LIMIT' | 'SKIPPED_LOOP' | 'FAILED' | 'CANCELLED';
export type Execution = { id: number; ruleId: number; ruleName: string; versionNo: number; triggerCode: string; eventKey: string; entityType: string;
  entityId: number; actionNo: number; actionType: string; status: ExecutionStatus; reason: string | null; runAt: string; executedAt: string | null;
  createdAt: string; chainDepth: number; resultRef: string | null };
export type DryRunItem = { eventKey: string; occurredAt: string; entityType: string; entityId: number; matched: boolean; reason: string | null;
  fields: Record<string, unknown> };
export type DryRun = { triggerCode: string; kind: string; scanned: number; matched: number; items: DryRunItem[] };
export type Template = { source: string; channel: 'SMS' | 'ZALO'; smsText: string | null; templateId: string | null };

export type RuleDraft = { name: string; description: string; projectId: number | null; triggerCode: string; triggerOffset: number | null;
  condition: Group; actions: Action[]; maxPerHour: number; changeNote: string };

const key = ['automation'] as const;
export const useCatalog = () =>
  useQuery({ queryKey: [...key, 'catalog'], staleTime: 3600_000, queryFn: ({ signal }) => http.get<Catalog>('/automation/catalog', undefined, signal) });
export const useTemplates = (enabled: boolean) =>
  useQuery({ queryKey: [...key, 'templates'], enabled, queryFn: ({ signal }) => http.get<Template[]>('/automation/templates', undefined, signal) });
export const useRules = (status?: RuleStatus) =>
  useQuery({ queryKey: [...key, 'rules', status ?? ''], queryFn: ({ signal }) => http.get<RuleListItem[]>('/automation/rules', { status }, signal) });
export const useRule = (id: number | null) =>
  useQuery({ queryKey: [...key, 'rule', id], enabled: id != null, queryFn: ({ signal }) => http.get<Rule>(`/automation/rules/${id}`, undefined, signal) });
export const useExecutions = (ruleId: number | null, status?: ExecutionStatus) =>
  useQuery({ queryKey: [...key, 'executions', ruleId, status ?? ''], enabled: ruleId != null,
    queryFn: ({ signal }) => http.get<Execution[]>('/automation/executions', { ruleId: ruleId ?? undefined, status, take: 100 }, signal) });

function useRuleMutation<V>(fn: (v: V) => Promise<Rule>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSettled: () => void qc.invalidateQueries({ queryKey: key }) });
}
export const useCreateRule = () => useRuleMutation((d: RuleDraft) => http.post<Rule>('/automation/rules', toBody(d)));
export const useUpdateRule = () => useRuleMutation(({ id, draft }: { id: number; draft: RuleDraft }) => http.put<Rule>(`/automation/rules/${id}`, toBody(draft)));
export type RuleCommand = 'submit' | 'activate' | 'pause' | 'resume';
export const useRuleCommand = () => useRuleMutation(({ id, command }: { id: number; command: RuleCommand }) => http.post<Rule>(`/automation/rules/${id}/${command}`));
export const useRejectRule = () => useRuleMutation(({ id, reason }: { id: number; reason: string }) => http.post<Rule>(`/automation/rules/${id}/reject`, { reason }));
export const useDryRun = () =>
  useMutation({ mutationFn: ({ id, days }: { id: number; days: number }) => http.post<DryRun>(`/automation/rules/${id}/dry-run`, undefined, { query: { days } }) });

// ------------------------------------------------------------------------------------------------------------ pure helpers (tested)

export const noValueOps = ['IS_EMPTY', 'IS_NOT_EMPTY'];
export const listOps = ['IN', 'NOT_IN'];

/** The request body: an empty condition group is sent as null (always true); empty optional texts are left out. */
export function toBody(d: RuleDraft) {
  const clean = (a: Action): Action => Object.fromEntries(Object.entries(a).filter(([, v]) => v !== '' && v !== undefined && v !== null)) as Action;
  return {
    name: d.name.trim(), description: d.description.trim() || undefined, projectId: d.projectId ?? undefined, triggerCode: d.triggerCode,
    triggerOffset: d.triggerOffset ?? undefined, condition: d.condition.items.length ? d.condition : null, actions: d.actions.map(clean),
    maxPerHour: d.maxPerHour, changeNote: d.changeNote.trim() || undefined,
  };
}

/** A draft from a stored version (the form starts from the latest version). */
export function fromVersion(rule: Rule, v: RuleVersion): RuleDraft {
  const c = v.condition as Partial<Group>;
  return { name: rule.name, description: rule.description ?? '', projectId: rule.projectId, triggerCode: v.triggerCode, triggerOffset: v.triggerOffset,
    condition: c.op && c.items ? (c as Group) : { op: 'AND', items: [] }, actions: v.actions.map(taskAssignee), maxPerHour: v.maxPerHour, changeNote: '' };
}

/** The server stores a task's assignee in "recipient"; the form edits it as "assignee" (otherwise a saved USER task re-opened as OWNER and lost its user). */
function taskAssignee(a: Action): Action {
  if (a.type !== 'CREATE_TASK' || a.assignee || !a.recipient) return a;
  const { recipient, ...rest } = a;
  return { ...rest, assignee: recipient as 'OWNER' | 'USER' };
}

export const emptyDraft = (trigger?: Trigger): RuleDraft => ({
  name: '', description: '', projectId: null, triggerCode: trigger?.code ?? '', triggerOffset: trigger?.kind === 'SCHEDULE' ? trigger.offsetMin : null,
  condition: { op: 'AND', items: [] }, actions: [{ type: 'NOTIFY', recipient: trigger?.hasOwner ? 'OWNER' : 'USER', title: '' }], maxPerHour: 60, changeNote: '',
});

/** A new condition row for a field: the first allowed operator and a typed empty value. */
export function newLeaf(field: TriggerField, catalog: Pick<Catalog, 'operators'>): Leaf {
  const op = catalog.operators[field.type][0] ?? 'EQ';
  return { field: field.key, operator: op, value: defaultValue(field, op) };
}

export function defaultValue(field: TriggerField, op: string): unknown {
  if (noValueOps.includes(op)) return undefined;
  if (listOps.includes(op)) return [];
  if (field.type === 'BOOL') return true;
  if (field.type === 'ENUM') return field.values?.[0] ?? '';
  if (field.type === 'NUMBER' || field.type === 'ID') return 0;
  return '';
}

export const isGroup = (x: Leaf | Group): x is Group => (x as Group).items !== undefined;

/** Depth of a condition tree (root group = 1); the server allows at most maxDepth. */
export function depth(g: Group): number {
  return 1 + Math.max(0, ...g.items.filter(isGroup).map(depth));
}

/** Inserts a {placeholder} at the caret (or the end) of a text. */
export function insertPlaceholder(text: string, keyName: string, caret?: number | null): string {
  const at = caret == null || caret < 0 || caret > text.length ? text.length : caret;
  return `${text.slice(0, at)}{${keyName}}${text.slice(at)}`;
}

/** Placeholders a text uses that the event does not offer (the server refuses them too). */
export function unknownPlaceholders(text: string | undefined, trigger: Trigger, allowCustomer: boolean): string[] {
  const known = new Set(trigger.fields.map((f) => f.key));
  if (allowCustomer) known.add('customer_name');
  return [...(text ?? '').matchAll(/\{([A-Za-z0-9_]+)\}/g)].map((m) => m[1] ?? '').filter((k) => !known.has(k));
}

/** Actions an event allows: messages need a customer, tasks a lead / customer, SET_FIELD a lead event (ADR-096). */
export function allowedActions(trigger: Trigger): ActionType[] {
  return (['NOTIFY', 'SEND_MESSAGE', 'CREATE_TASK', 'SET_FIELD'] as const).filter((t) =>
    t === 'NOTIFY' || (t === 'SEND_MESSAGE' ? trigger.hasCustomer : t === 'SET_FIELD' ? trigger.entityType === 'crm.Lead' : trigger.canCreateTask));
}

/** Quiet hours and the hourly sending cap of the tenant (ADR-096, BQ-174); the server keeps them inside hard bounds. */
export type SendingSettings = { quietFromHour: number; quietUntilHour: number; maxMessagesPerHour: number; allowServiceInQuietHours: boolean; isDefault: boolean;
  bounds?: unknown };
export const useSendingSettings = () =>
  useQuery({ queryKey: ['automation', 'settings', 'sending'], queryFn: ({ signal }) => http.get<SendingSettings>('/automation/settings/sending', undefined, signal) });
export const useSaveSendingSettings = () => {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (v: Omit<SendingSettings, 'isDefault' | 'bounds'>) => http.put<SendingSettings>('/automation/settings/sending', v),
    onSettled: () => void qc.invalidateQueries({ queryKey: ['automation', 'settings', 'sending'] }),
  });
};

/** Who may press what: four-eyes is checked on the server; this only hides buttons that would fail. */
export function availableCommands(rule: Rule, me: { userId: number; canManage: boolean; canActivate: boolean }): RuleCommand[] {
  const latest = rule.versions[0];
  const out: RuleCommand[] = [];
  if (me.canManage && latest?.status === 'DRAFT') out.push('submit');
  if (me.canActivate && latest?.status === 'SUBMITTED' && ![latest.createdBy, latest.updatedBy, latest.submittedBy].includes(me.userId)) out.push('activate');
  if (me.canManage && rule.status === 'ACTIVE') out.push('pause');
  if (me.canActivate && rule.status === 'PAUSED') out.push('resume');
  return out;
}
