import { Activity, Bot, Coins, Cpu, FileClock, Gauge, KeyRound, Power } from 'lucide-react';
import { useState, type FormEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import {
  Badge, Button, Card, DashboardWidget, DataTable, EmptyState, ErrorState, Field, Input, Loading, MonthInput, PageHeader, Select, Tabs, Textarea, cx, focusRing,
  useToast, type DataColumn, type Tone,
} from '../../../design-system';
import { formatDateTime, formatNumber } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import {
  budgetUsedPct, currentMonth, useAiBudgets, useAiDataPolicies, useAiModels, useAiProfiles, useAiProviders, useAiSetting, useAiUsage, useCreateAiDataPolicy,
  useCreateAiModel, useCreateAiProvider, useSaveAiProfile, useSetAiBudget, useSetAiEnabled, useSetAiModelStatus, useSubmitAiDataPolicy,
  type AiBudget, type AiDataPolicy, type AiModel, type AiProfile, type AiProvider, type AiUsage,
} from '../aiApi';
import { useUsageReport } from '../aiAgentsApi';
import { AiAgentsTab, AiUsageReportTab, UsageChart } from './AiAgentsTab';

const CLASSES = ['PUBLIC', 'INTERNAL', 'CONFIDENTIAL', 'SECRET'];
const tabs = ['overview', 'settings', 'providers', 'models', 'profiles', 'budgets', 'policies', 'agents', 'usageReport'] as const;
type Tab = (typeof tabs)[number];
const opts = (values: readonly string[]) => values.map((v) => ({ value: v, label: v }));
const submit = (fn: () => void) => (e: FormEvent) => { e.preventDefault(); fn(); };

/**
 * AI platform administration (ADR-049). The server enforces everything: ai.admin.manage (critical, step-up) for the kill switch, providers, models,
 * profiles and budgets; data policies are drafted here and take effect only after someone else approves them in the approval inbox. API keys are never
 * entered or shown here – only the NAME of the host secret and whether the server found it (đã cấu hình / chưa cấu hình).
 */
export function AiAdminPage() {
  const { t } = useTranslation();
  const usageView = useCan('ai.usage.view');
  // The overview reads settings, providers, models, budgets and usage (ai.usage.view); without it the page opens on the first tab as before.
  const visible = tabs.filter((k) => k !== 'overview' || usageView);
  const [tab, setTab] = useState<Tab>(usageView ? 'overview' : 'settings');
  return (
    <>
      <PageHeader title={t('aiAdmin.title')} description={t('aiAdmin.description')}
        actions={(
          <Link className={cx('inline-flex items-center gap-1.5 rounded-md border border-line-strong bg-surface px-3 py-1.5 text-sm font-medium text-ink hover:bg-surface-2', focusRing)}
            to="/app/admin/ai/eval">
            <Gauge aria-hidden className="h-4 w-4 text-ai" />{t('aiEval.link')}
          </Link>
        )} />
      <Tabs label={t('aiAdmin.title')} value={tab} onChange={setTab} items={visible.map((k) => ({ id: k, label: t(`aiAdmin.tab.${k}`) }))}>
        {tab === 'overview' && <OverviewTab onOpen={setTab} />}
        {tab === 'settings' && <SettingsTab />}
        {tab === 'providers' && <ProvidersTab />}
        {tab === 'models' && <ModelsTab />}
        {tab === 'profiles' && <ProfilesTab />}
        {tab === 'budgets' && <BudgetsTab />}
        {tab === 'policies' && <PoliciesTab />}
        {tab === 'agents' && <AiAgentsTab />}
        {tab === 'usageReport' && <AiUsageReportTab />}
      </Tabs>
    </>
  );
}

/** Whether the host secret named by the provider exists – never the key itself (the API does not return it). */
export function SecretState({ present }: { present: boolean }) {
  const { t } = useTranslation();
  return present
    ? <Badge tone="success" dot title={t('aiAdmin.secretOk')}>{t('aiAdmin.secretConfigured')}</Badge>
    : <Badge tone="danger" dot title={t('aiAdmin.secretMissing')}>{t('aiAdmin.secretNotConfigured')}</Badge>;
}

/** Budget meter: used + reserved against the limit, the soft-limit tick, and the figures in text (never the bar alone). */
export function BudgetMeter({ b }: { b: AiBudget }) {
  const { t } = useTranslation();
  const pct = budgetUsedPct(b);
  const usedPct = b.costLimit > 0 ? Math.min(100, (b.usedCost / b.costLimit) * 100) : 0;
  const reservedPct = b.costLimit > 0 ? Math.min(100 - usedPct, (b.reservedCost / b.costLimit) * 100) : 0;
  const over = pct >= b.softLimitPct;
  return (
    <div className="flex flex-col gap-1.5">
      <div role="meter" aria-valuemin={0} aria-valuemax={100} aria-valuenow={Math.min(100, pct)} aria-label={t('aiAdmin.overview.budget', { month: b.periodMonth })}
        aria-valuetext={t('aiAdmin.overview.budgetPct', { pct: formatNumber(pct) })}
        className="relative h-2.5 w-full overflow-hidden rounded-full bg-surface-2">
        <div className={cx('absolute inset-y-0 left-0', over ? 'bg-danger' : 'bg-primary')} style={{ width: `${usedPct}%` }} />
        <div className="absolute inset-y-0 bg-primary/35" style={{ left: `${usedPct}%`, width: `${reservedPct}%` }} />
        <div aria-hidden className="absolute inset-y-0 w-px bg-ink-muted" style={{ left: `${Math.min(100, b.softLimitPct)}%` }} />
      </div>
      <div className="flex flex-wrap items-center justify-between gap-2 text-caption text-ink-muted">
        <span className="num">{t('aiAdmin.overview.budgetMeter', { used: formatNumber(b.usedCost), reserved: formatNumber(b.reservedCost),
          limit: formatNumber(b.costLimit), currency: b.currency })}</span>
        <span className="inline-flex items-center gap-1.5">
          <span className="num font-medium text-ink">{t('aiAdmin.overview.budgetPct', { pct: formatNumber(pct) })}</span>
          {over && <Badge size="sm" tone="danger">{t('aiAdmin.softLimitReached')}</Badge>}
        </span>
      </div>
    </div>
  );
}

function OverviewTab({ onOpen }: { onOpen: (t: Tab) => void }) {
  const { t } = useTranslation();
  const month = currentMonth();
  const setting = useAiSetting();
  const providers = useAiProviders();
  const models = useAiModels();
  const budgets = useAiBudgets();
  const byAgent = useUsageReport({ periodMonth: month, groupBy: 'agent' });
  const byDay = useUsageReport({ periodMonth: month, groupBy: 'day' });
  const budget = budgets.data?.find((b) => b.periodMonth === month);
  const okProviders = providers.data?.filter((p) => p.isActive && p.secretPresent).length ?? 0;
  const source = t('aiAdmin.overview.source', { month });
  const state = (q: { isPending: boolean; isError: boolean; error: unknown; refetch: () => unknown }) => ({
    loading: q.isPending, error: q.isError ? q.error : undefined, onRetry: () => void q.refetch() });
  return (
    <div className="grid gap-4">
      <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
        <DashboardWidget title={<span className="inline-flex items-center gap-1.5"><Power aria-hidden className="h-4 w-4" />{t('aiAdmin.overview.status')}</span>}
          {...state(setting)}
          value={setting.data ? (setting.data.aiEnabled ? t('aiAdmin.on') : t('aiAdmin.off')) : undefined}
          footer={setting.data?.disabledReason ?? (setting.data?.updatedAt ? formatDateTime(setting.data.updatedAt) : undefined)} />
        <DashboardWidget title={<span className="inline-flex items-center gap-1.5"><KeyRound aria-hidden className="h-4 w-4" />{t('aiAdmin.overview.providers')}</span>}
          {...state(providers)} empty={providers.data?.length === 0}
          value={providers.data ? t('aiAdmin.overview.providersValue', { ok: okProviders, total: providers.data.length }) : undefined} />
        <DashboardWidget title={<span className="inline-flex items-center gap-1.5"><Cpu aria-hidden className="h-4 w-4" />{t('aiAdmin.overview.models')}</span>}
          {...state(models)} empty={models.data?.length === 0}
          value={models.data ? formatNumber(models.data.filter((m) => m.status === 'ACTIVE').length) : undefined}
          footer={models.data?.filter((m) => m.status === 'ACTIVE').map((m) => m.displayName).join(', ') || undefined} />
        <DashboardWidget title={<span className="inline-flex items-center gap-1.5"><Coins aria-hidden className="h-4 w-4" />{t('aiAdmin.overview.cost')}</span>}
          subtitle={source} {...state(byAgent)}
          value={byAgent.data ? formatNumber(byAgent.data.cost) : undefined}
          footer={byAgent.data ? `${t('aiAdmin.overview.calls')}: ${formatNumber(byAgent.data.calls)} · ${t('aiAdmin.overview.tokens')}: ${formatNumber(byAgent.data.tokensIn)} / ${formatNumber(byAgent.data.tokensOut)}` : undefined} />
      </div>

      <Card title={t('aiAdmin.overview.budget', { month })}>
        {budgets.isPending ? <Loading /> : budgets.isError ? <ErrorState error={budgets.error} onRetry={() => void budgets.refetch()} />
          : budget ? <BudgetMeter b={budget} /> : (
            <EmptyState size="sm" icon={<Coins />} description={t('aiAdmin.overview.budgetNone')}
              action={<Button size="sm" onClick={() => onOpen('budgets')}>{t('aiAdmin.tab.budgets')}</Button>} />
          )}
      </Card>

      <div className="grid gap-4 lg:grid-cols-2">
        <DashboardWidget title={t('aiAdmin.overview.costByAgent')} subtitle={source} {...state(byAgent)} empty={byAgent.data?.rows.length === 0}>
          {byAgent.data && <UsageChart rows={byAgent.data.rows} groupBy="agent" metric="cost" title={t('aiAdmin.overview.costByAgent')} />}
        </DashboardWidget>
        <DashboardWidget title={t('aiAdmin.overview.callsByDay')} subtitle={source} {...state(byDay)} empty={byDay.data?.rows.length === 0}>
          {byDay.data && <UsageChart rows={byDay.data.rows} groupBy="day" metric="calls" title={t('aiAdmin.overview.callsByDay')} />}
        </DashboardWidget>
      </div>

      <Card title={<span className="inline-flex items-center gap-1.5"><FileClock aria-hidden className="h-4 w-4" />{t('aiAdmin.overview.requestHistory')}</span>}>
        <EmptyState size="sm" icon={<Activity />} description={t('aiAdmin.overview.requestHistoryEmpty')}
          action={<Button size="sm" onClick={() => onOpen('usageReport')}>{t('aiAdmin.overview.requestHistoryLink')}</Button>} />
      </Card>
      <Card title={<span className="inline-flex items-center gap-1.5"><Bot aria-hidden className="h-4 w-4" />{t('aiAdmin.tab.agents')}</span>}>
        <p className="text-sm text-ink-muted">{t('aiAgents.hint')}</p>
        <Button className="mt-2" size="sm" onClick={() => onOpen('agents')}>{t('aiAdmin.tab.agents')}</Button>
      </Card>
    </div>
  );
}

function SettingsTab() {
  const { t } = useTranslation();
  const toast = useToast();
  const s = useAiSetting();
  const set = useSetAiEnabled();
  const manage = useCan('ai.admin.manage');
  const [reason, setReason] = useState('');
  if (s.isPending) return <Loading />;
  if (s.isError) return <ErrorState error={s.error} onRetry={() => void s.refetch()} />;
  const on = s.data.aiEnabled;
  return (
    <Card title={t('aiAdmin.killSwitch')}>
      <div className="flex flex-wrap items-center gap-2 text-sm">
        <Badge tone={on ? 'success' : 'danger'} dot>{on ? t('aiAdmin.on') : t('aiAdmin.off')}</Badge>
        {s.data.disabledReason && <span>– {s.data.disabledReason}</span>}
        {s.data.updatedAt && <span className="num text-ink-muted">· {formatDateTime(s.data.updatedAt)}</span>}
      </div>
      <p className="mt-1 text-caption text-ink-muted">{t('aiAdmin.killHint')}</p>
      {manage && (
        <form className="mt-3 grid max-w-md gap-3" onSubmit={submit(() => set.mutate({ enabled: !on, reason: reason.trim() }, {
          onSuccess: () => { setReason(''); toast.show({ tone: 'success', title: on ? t('aiAdmin.off') : t('aiAdmin.on') }); } }))}>
          <Input label={t('aiAdmin.reason')} required={on} value={reason} onChange={(e) => setReason(e.target.value)} />
          {set.isError && <ErrorState error={set.error} />}
          <div><Button variant={on ? 'danger' : 'primary'} type="submit" loading={set.isPending}>{on ? t('aiAdmin.turnOff') : t('aiAdmin.turnOn')}</Button></div>
        </form>
      )}
    </Card>
  );
}

function ProvidersTab() {
  const { t } = useTranslation();
  const toast = useToast();
  const list = useAiProviders();
  const create = useCreateAiProvider();
  const manage = useCan('ai.admin.manage');
  const empty = { displayName: '', baseUrl: '', apiKeySecretName: '', dataResidency: 'FOREIGN' };
  const [f, setF] = useState(empty);
  const columns: DataColumn<AiProvider>[] = [
    { key: 'name', header: t('aiAdmin.name'), value: (p) => p.displayName, sortable: true,
      cell: (p) => <><span className="font-medium">{p.displayName}</span> <span className="text-caption text-ink-muted">{p.providerCode}</span></> },
    { key: 'secret', header: t('aiAdmin.secretName'), value: (p) => p.apiKeySecretName, cell: (p) => <span className="font-mono text-caption">{p.apiKeySecretName}</span> },
    { key: 'residency', header: t('aiAdmin.residency'), value: (p) => p.dataResidency, sortable: true },
    { key: 'state', header: t('aiAdmin.apiKeyState'), value: (p) => p.secretPresent, cell: (p) => <SecretState present={p.secretPresent} /> },
  ];
  return (
    <div className="grid gap-4">
      <Card padding="none">
        <DataTable caption={t('aiAdmin.tab.providers')} columns={columns} rows={list.data ?? []} rowKey={(p) => p.id} loading={list.isPending}
          error={list.isError ? list.error : undefined} onRetry={() => void list.refetch()} empty={t('aiAdmin.noProviders')} />
      </Card>
      {manage && (
        <Card title={t('aiAdmin.newProvider')}>
          <form className="grid max-w-md gap-3" onSubmit={submit(() => create.mutate({ providerCode: 'ANTHROPIC', displayName: f.displayName.trim(), baseUrl: f.baseUrl.trim() || null,
            apiKeySecretName: f.apiKeySecretName.trim(), dataResidency: f.dataResidency }, { onSuccess: () => { setF(empty); toast.show({ tone: 'success', title: t('aiAdmin.saved') }); } }))}>
            <p className="text-caption text-ink-muted">{t('aiAdmin.secretHint')}</p>
            <Input label={t('aiAdmin.name')} required value={f.displayName} onChange={(e) => setF({ ...f, displayName: e.target.value })} />
            <Input label={t('aiAdmin.secretName')} required pattern="[A-Za-z0-9_\-]{1,100}" autoComplete="off" value={f.apiKeySecretName}
              onChange={(e) => setF({ ...f, apiKeySecretName: e.target.value })} />
            <Input label={t('aiAdmin.baseUrl')} type="url" placeholder="https://…" value={f.baseUrl} onChange={(e) => setF({ ...f, baseUrl: e.target.value })} />
            <Select label={t('aiAdmin.residency')} value={f.dataResidency} onChange={(e) => setF({ ...f, dataResidency: e.target.value })} options={opts(['VN', 'FOREIGN', 'SELF_HOSTED'])} />
            {create.isError && <ErrorState error={create.error} />}
            <div><Button variant="primary" type="submit" loading={create.isPending}>{t('aiAdmin.create')}</Button></div>
          </form>
        </Card>
      )}
    </div>
  );
}

function ModelsTab() {
  const { t } = useTranslation();
  const toast = useToast();
  const list = useAiModels();
  const providers = useAiProviders();
  const create = useCreateAiModel();
  const status = useSetAiModelStatus();
  const manage = useCan('ai.admin.manage');
  const empty = { providerId: '', modelKey: '', displayName: '', capabilitiesJson: '{"effortLevels":["low","medium","high"],"strictTools":true}', maxOutputTokens: '8192',
    inputCostPerMTok: '', outputCostPerMTok: '', cacheReadCostPerMTok: '0', cacheWriteCostPerMTok: '0', billingCurrency: 'USD' };
  const [f, setF] = useState(empty);
  const num = (k: keyof typeof empty, label: string) => (
    <Input label={label} type="number" min={0} step="any" required numeric value={f[k]} onChange={(e) => setF({ ...f, [k]: e.target.value })} />
  );
  const columns: DataColumn<AiModel>[] = [
    { key: 'key', header: t('aiAdmin.modelKey'), value: (m) => m.modelKey, sortable: true, cell: (m) => <span className="font-mono text-caption">{m.modelKey}</span> },
    { key: 'name', header: t('aiAdmin.name'), value: (m) => m.displayName, sortable: true },
    { key: 'max', header: t('aiAdmin.maxTokens'), value: (m) => m.maxOutputTokens, numeric: true, sortable: true, cell: (m) => formatNumber(m.maxOutputTokens) },
    { key: 'price', header: t('aiAdmin.priceInOut'), numeric: true, value: (m) => m.inputCostPerMTok,
      cell: (m) => `${formatNumber(m.inputCostPerMTok)} / ${formatNumber(m.outputCostPerMTok)} ${m.billingCurrency}` },
    { key: 'status', header: t('col.statusLabel'), value: (m) => m.status,
      cell: (m) => <Badge tone={m.status === 'ACTIVE' ? 'success' : 'neutral'} dot>{t(`aiAdmin.modelStatus.${m.status}`, { defaultValue: m.status })}</Badge> },
    { key: 'action', header: <span className="sr-only">{t('aiAdmin.enable')}</span>, headerLabel: t('aiAdmin.enable'),
      cell: (m) => manage ? (
        <Button size="sm" loading={status.isPending && status.variables?.id === m.id}
          onClick={() => status.mutate({ id: m.id, status: m.status === 'ACTIVE' ? 'INACTIVE' : 'ACTIVE' })}>
          {m.status === 'ACTIVE' ? t('aiAdmin.disable') : t('aiAdmin.enable')}
        </Button>
      ) : null },
  ];
  return (
    <div className="grid gap-4">
      <Card padding="none">
        <DataTable caption={t('aiAdmin.tab.models')} columns={columns} rows={list.data ?? []} rowKey={(m) => m.id} loading={list.isPending}
          error={list.isError ? list.error : undefined} onRetry={() => void list.refetch()} empty={t('aiAdmin.noModels')} />
        {status.isError && <div className="p-3"><ErrorState error={status.error} /></div>}
      </Card>
      {manage && (
        <Card title={t('aiAdmin.newModel')}>
          <form className="grid max-w-xl gap-3 sm:grid-cols-2" onSubmit={submit(() => create.mutate({ providerId: Number(f.providerId), modelKey: f.modelKey.trim(),
            displayName: f.displayName.trim(), capabilitiesJson: f.capabilitiesJson, maxOutputTokens: Number(f.maxOutputTokens), inputCostPerMTok: Number(f.inputCostPerMTok),
            outputCostPerMTok: Number(f.outputCostPerMTok), cacheReadCostPerMTok: Number(f.cacheReadCostPerMTok), cacheWriteCostPerMTok: Number(f.cacheWriteCostPerMTok),
            billingCurrency: f.billingCurrency.trim().toUpperCase() }, { onSuccess: () => { setF(empty); toast.show({ tone: 'success', title: t('aiAdmin.saved') }); } }))}>
            <Select label={t('aiAdmin.provider')} value={f.providerId} onChange={(e) => setF({ ...f, providerId: e.target.value })} placeholder="–"
              options={(providers.data ?? []).map((p) => ({ value: String(p.id), label: p.displayName }))} />
            <Input label={t('aiAdmin.modelKey')} required value={f.modelKey} onChange={(e) => setF({ ...f, modelKey: e.target.value })} />
            <Input label={t('aiAdmin.name')} required value={f.displayName} onChange={(e) => setF({ ...f, displayName: e.target.value })} />
            {num('maxOutputTokens', t('aiAdmin.maxTokens'))}
            {num('inputCostPerMTok', t('aiAdmin.priceIn'))}{num('outputCostPerMTok', t('aiAdmin.priceOut'))}
            {num('cacheReadCostPerMTok', t('aiAdmin.priceCacheRead'))}{num('cacheWriteCostPerMTok', t('aiAdmin.priceCacheWrite'))}
            <Input label={t('aiAdmin.currency')} required maxLength={3} value={f.billingCurrency} onChange={(e) => setF({ ...f, billingCurrency: e.target.value })} />
            <Textarea className="sm:col-span-2 [&_textarea]:font-mono" label={t('aiAdmin.capabilities')} rows={2} value={f.capabilitiesJson}
              onChange={(e) => setF({ ...f, capabilitiesJson: e.target.value })} />
            {create.isError && <div className="sm:col-span-2"><ErrorState error={create.error} /></div>}
            <div className="sm:col-span-2"><Button variant="primary" type="submit" disabled={!f.providerId} loading={create.isPending}>{t('aiAdmin.create')}</Button></div>
          </form>
        </Card>
      )}
    </div>
  );
}

function ProfilesTab() {
  const { t } = useTranslation();
  const toast = useToast();
  const list = useAiProfiles();
  const models = useAiModels();
  const save = useSaveAiProfile();
  const manage = useCan('ai.admin.manage');
  const empty = { profileCode: '', primaryModelId: '', effort: '', maxOutputTokens: '4096', timeoutSeconds: '60', maxDataClass: 'INTERNAL', fallbackModelId: '' };
  const [f, setF] = useState(empty);
  const name = (id: number) => models.data?.find((m) => m.id === id)?.displayName ?? `#${id}`;
  const active = (models.data ?? []).filter((m) => m.status === 'ACTIVE');
  const columns: DataColumn<AiProfile>[] = [
    { key: 'code', header: t('aiAdmin.profileCode'), value: (p) => p.profileCode, sortable: true, cell: (p) => <span className="font-mono text-caption">{p.profileCode}</span> },
    { key: 'model', header: t('aiAdmin.primaryModel'), value: (p) => name(p.primaryModelId) },
    { key: 'effort', header: 'effort', value: (p) => p.effort ?? '–' },
    { key: 'class', header: t('aiAdmin.maxDataClass'), value: (p) => p.maxDataClass, cell: (p) => <Badge size="sm">{p.maxDataClass}</Badge> },
    { key: 'fallbacks', header: t('aiAdmin.fallbacks'), value: (p) => p.fallbacks.map((x) => `${name(x.modelId)} (${x.onConditions})`).join(', ') || '–' },
  ];
  return (
    <div className="grid gap-4">
      <Card padding="none">
        <DataTable caption={t('aiAdmin.tab.profiles')} columns={columns} rows={list.data ?? []} rowKey={(p) => p.id} loading={list.isPending}
          error={list.isError ? list.error : undefined} onRetry={() => void list.refetch()} empty={t('aiAdmin.noProfiles')} />
      </Card>
      {manage && (
        <Card title={t('aiAdmin.saveProfile')}>
          <form className="grid max-w-xl gap-3 sm:grid-cols-2" onSubmit={submit(() => save.mutate({ profileCode: f.profileCode.trim().toUpperCase(), primaryModelId: Number(f.primaryModelId),
            effort: f.effort || null, maxOutputTokens: Number(f.maxOutputTokens), timeoutSeconds: Number(f.timeoutSeconds), maxDataClass: f.maxDataClass,
            fallbacks: f.fallbackModelId ? [{ modelId: Number(f.fallbackModelId), onConditions: 'TRANSIENT,RATE_LIMIT' }] : [] },
          { onSuccess: () => { setF(empty); toast.show({ tone: 'success', title: t('aiAdmin.saved') }); } }))}>
            <Input label={t('aiAdmin.profileCode')} required placeholder="ASSISTANT_DEFAULT" value={f.profileCode} onChange={(e) => setF({ ...f, profileCode: e.target.value })} />
            <Select label={t('aiAdmin.primaryModel')} value={f.primaryModelId} onChange={(e) => setF({ ...f, primaryModelId: e.target.value })} placeholder="–"
              options={active.map((m) => ({ value: String(m.id), label: m.displayName }))} />
            <Select label="effort" value={f.effort} onChange={(e) => setF({ ...f, effort: e.target.value })} placeholder={t('aiAdmin.default')}
              options={opts(['low', 'medium', 'high', 'xhigh', 'max'])} />
            <Select label={t('aiAdmin.maxDataClass')} value={f.maxDataClass} onChange={(e) => setF({ ...f, maxDataClass: e.target.value })} options={opts(CLASSES)} />
            <Input label={t('aiAdmin.maxTokens')} type="number" min={256} required numeric value={f.maxOutputTokens} onChange={(e) => setF({ ...f, maxOutputTokens: e.target.value })} />
            <Input label={t('aiAdmin.timeout')} type="number" min={5} max={900} required numeric value={f.timeoutSeconds} onChange={(e) => setF({ ...f, timeoutSeconds: e.target.value })} />
            <Select label={t('aiAdmin.fallbackModel')} value={f.fallbackModelId} onChange={(e) => setF({ ...f, fallbackModelId: e.target.value })} placeholder="–"
              options={active.filter((m) => String(m.id) !== f.primaryModelId).map((m) => ({ value: String(m.id), label: m.displayName }))} />
            {save.isError && <div className="sm:col-span-2"><ErrorState error={save.error} /></div>}
            <div className="sm:col-span-2"><Button variant="primary" type="submit" disabled={!f.primaryModelId} loading={save.isPending}>{t('aiAdmin.save')}</Button></div>
          </form>
        </Card>
      )}
    </div>
  );
}

function BudgetsTab() {
  const { t } = useTranslation();
  const toast = useToast();
  const list = useAiBudgets();
  const set = useSetAiBudget();
  const manage = useCan('ai.admin.manage');
  const [month, setMonth] = useState(currentMonth());
  const usage = useAiUsage(month);
  const [f, setF] = useState({ periodMonth: currentMonth(), costLimit: '', softLimitPct: '80', currency: 'USD' });
  const budgetCols: DataColumn<AiBudget>[] = [
    { key: 'month', header: t('aiAdmin.month'), value: (b) => b.periodMonth, sortable: true, cell: (b) => <span className="num">{b.periodMonth}</span> },
    { key: 'limit', header: t('aiAdmin.limit'), numeric: true, value: (b) => b.costLimit, cell: (b) => `${formatNumber(b.costLimit)} ${b.currency}` },
    { key: 'used', header: t('aiAdmin.used'), numeric: true, value: (b) => b.usedCost, cell: (b) => `${formatNumber(b.usedCost)} (+${formatNumber(b.reservedCost)})` },
    { key: 'pct', header: '%', numeric: true, value: (b) => budgetUsedPct(b),
      cell: (b) => budgetUsedPct(b) >= b.softLimitPct
        ? <Badge size="sm" tone="danger" title={t('aiAdmin.softLimitReached')}>{formatNumber(budgetUsedPct(b))}</Badge>
        : formatNumber(budgetUsedPct(b)) },
    { key: 'meter', header: <span className="sr-only">{t('aiAdmin.budgets')}</span>, headerLabel: t('aiAdmin.budgets'), width: '30%',
      cell: (b) => <BudgetBar b={b} /> },
  ];
  const usageCols: DataColumn<AiUsage>[] = [
    { key: 'feature', header: t('aiAdmin.feature'), value: (u) => u.feature, sortable: true },
    { key: 'model', header: t('aiAdmin.model'), value: (u) => u.model, sortable: true },
    { key: 'calls', header: t('aiAdmin.calls'), numeric: true, sortable: true, value: (u) => u.calls, cell: (u) => formatNumber(u.calls) },
    { key: 'tokens', header: 'tokens in/out', numeric: true, value: (u) => u.tokensIn, cell: (u) => `${formatNumber(u.tokensIn)} / ${formatNumber(u.tokensOut)}` },
    { key: 'cost', header: t('aiAdmin.cost'), numeric: true, sortable: true, value: (u) => u.cost, cell: (u) => formatNumber(u.cost) },
  ];
  return (
    <div className="grid gap-4">
      <Card title={t('aiAdmin.budgets')} padding="none">
        <DataTable caption={t('aiAdmin.budgets')} columns={budgetCols} rows={list.data ?? []} rowKey={(b) => b.id} loading={list.isPending}
          error={list.isError ? list.error : undefined} onRetry={() => void list.refetch()} empty={t('aiAdmin.noBudgets')} />
        {manage && (
          <form className="grid max-w-2xl items-end gap-3 border-t border-line p-4 sm:grid-cols-4" onSubmit={submit(() => set.mutate({ periodMonth: f.periodMonth, costLimit: Number(f.costLimit),
            softLimitPct: Number(f.softLimitPct), currency: f.currency.trim().toUpperCase() }, { onSuccess: () => toast.show({ tone: 'success', title: t('aiAdmin.saved') }) }))}>
            <Field label={t('aiAdmin.month')} type="month" required value={f.periodMonth} onChange={(e) => setF({ ...f, periodMonth: e.target.value })} />
            <Input label={t('aiAdmin.limit')} type="number" min={0} step="any" required numeric value={f.costLimit} onChange={(e) => setF({ ...f, costLimit: e.target.value })} />
            <Input label={t('aiAdmin.softLimit')} type="number" min={1} max={100} required numeric value={f.softLimitPct} onChange={(e) => setF({ ...f, softLimitPct: e.target.value })} />
            <Input label={t('aiAdmin.currency')} maxLength={3} required value={f.currency} onChange={(e) => setF({ ...f, currency: e.target.value })} />
            {set.isError && <div className="sm:col-span-4"><ErrorState error={set.error} /></div>}
            <div className="sm:col-span-4"><Button variant="primary" type="submit" loading={set.isPending}>{t('aiAdmin.setBudget')}</Button></div>
          </form>
        )}
      </Card>
      <Card title={t('aiAdmin.usage')} actions={(
        // "Tháng 4/2026" with one-step arrows in every browser language (ui-polish 2026-12)
        <MonthInput aria-label={t('aiAdmin.month')} className="h-9 rounded-md border border-line-strong bg-surface" value={month} onChange={(e) => setMonth(e.target.value)} />
      )}>
        {usage.isPending ? <Loading /> : usage.isError ? <ErrorState error={usage.error} onRetry={() => void usage.refetch()} /> : usage.data.length === 0 ? <EmptyState>{t('aiAdmin.noUsage')}</EmptyState> : (
          <div className="grid gap-4">
            <UsageChart title={t('aiAdmin.usage')} metric="cost" groupBy="feature"
              rows={usage.data.map((u) => ({ key: `${u.feature}|${u.model}`, label: `${u.feature} · ${u.model}`, calls: u.calls, cost: u.cost }))} />
            <DataTable caption={t('aiAdmin.usage')} columns={usageCols} rows={usage.data} rowKey={(u, i) => `${u.feature}|${u.model}|${i}`} />
          </div>
        )}
      </Card>
    </div>
  );
}

/** Compact row meter for the budget table. */
function BudgetBar({ b }: { b: AiBudget }) {
  const pct = Math.min(100, budgetUsedPct(b));
  return (
    <div aria-hidden className="h-1.5 w-full min-w-16 overflow-hidden rounded-full bg-surface-2">
      <div className={cx('h-full', budgetUsedPct(b) >= b.softLimitPct ? 'bg-danger' : 'bg-primary')} style={{ width: `${pct}%` }} />
    </div>
  );
}

function PoliciesTab() {
  const { t } = useTranslation();
  const toast = useToast();
  const list = useAiDataPolicies();
  const create = useCreateAiDataPolicy();
  const submitP = useSubmitAiDataPolicy();
  const manage = useCan('ai.datapolicy.manage');
  const empty = { dataClass: 'INTERNAL', allowedResidency: 'VN', piiHandling: 'BLOCK', contentLogging: 'REDACTED', conversationRetentionDays: '90', note: '' };
  const [f, setF] = useState(empty);
  const tone = (s: string): Tone => (s === 'ACTIVE' || s === 'APPROVED' ? 'success' : s === 'PENDING_APPROVAL' ? 'warning' : s === 'REJECTED' ? 'danger' : 'neutral');
  const columns: DataColumn<AiDataPolicy>[] = [
    { key: 'class', header: t('aiAdmin.dataClass'), value: (p) => p.dataClass, sortable: true },
    { key: 'residency', header: t('aiAdmin.residency'), value: (p) => p.allowedResidency },
    { key: 'pii', header: 'PII', value: (p) => p.piiHandling },
    { key: 'logging', header: t('aiAdmin.logging'), value: (p) => p.contentLogging },
    { key: 'retention', header: t('aiAdmin.retention'), numeric: true, value: (p) => p.conversationRetentionDays, cell: (p) => formatNumber(p.conversationRetentionDays) },
    { key: 'status', header: t('col.statusLabel'), value: (p) => p.status,
      cell: (p) => <Badge tone={tone(p.status)} dot>{t(`aiAdmin.policyStatus.${p.status}`, { defaultValue: p.status })}</Badge> },
    { key: 'action', header: <span className="sr-only">{t('aiAdmin.submit')}</span>, headerLabel: t('aiAdmin.submit'),
      cell: (p) => manage && p.status === 'DRAFT'
        ? <Button size="sm" loading={submitP.isPending && submitP.variables === p.id}
          onClick={() => submitP.mutate(p.id, { onSuccess: () => toast.show({ tone: 'success', title: t('aiAdmin.policyStatus.PENDING_APPROVAL') }) })}>{t('aiAdmin.submit')}</Button>
        : null },
  ];
  return (
    <div className="grid gap-4">
      <Card padding="none">
        <p className="border-b border-line px-4 py-2.5 text-caption text-ink-muted">{t('aiAdmin.policyHint')}</p>
        <DataTable caption={t('aiAdmin.tab.policies')} columns={columns} rows={list.data ?? []} rowKey={(p) => p.id} loading={list.isPending}
          error={list.isError ? list.error : undefined} onRetry={() => void list.refetch()} empty={t('aiAdmin.noPolicies')} />
        {submitP.isError && <div className="p-3"><ErrorState error={submitP.error} /></div>}
      </Card>
      {manage && (
        <Card title={t('aiAdmin.newPolicy')}>
          <form className="grid max-w-xl gap-3 sm:grid-cols-2" onSubmit={submit(() => create.mutate({ ...f, conversationRetentionDays: Number(f.conversationRetentionDays),
            note: f.note.trim() || null }, { onSuccess: () => { setF(empty); toast.show({ tone: 'success', title: t('aiAdmin.saved') }); } }))}>
            <Select label={t('aiAdmin.dataClass')} value={f.dataClass} onChange={(e) => setF({ ...f, dataClass: e.target.value })} options={opts(CLASSES)} />
            <Input label={t('aiAdmin.residency')} required placeholder="VN,FOREIGN" value={f.allowedResidency} onChange={(e) => setF({ ...f, allowedResidency: e.target.value })} />
            <Select label="PII" value={f.piiHandling} onChange={(e) => setF({ ...f, piiHandling: e.target.value })} options={opts(['BLOCK', 'REDACT', 'ALLOW'])} />
            <Select label={t('aiAdmin.logging')} value={f.contentLogging} onChange={(e) => setF({ ...f, contentLogging: e.target.value })} options={opts(['NONE', 'REDACTED', 'FULL'])} />
            <Input label={t('aiAdmin.retention')} type="number" min={1} max={3650} required numeric value={f.conversationRetentionDays}
              onChange={(e) => setF({ ...f, conversationRetentionDays: e.target.value })} />
            <Input label={t('aiAdmin.note')} value={f.note} onChange={(e) => setF({ ...f, note: e.target.value })} />
            {create.isError && <div className="sm:col-span-2"><ErrorState error={create.error} /></div>}
            <div className="sm:col-span-2"><Button variant="primary" type="submit" loading={create.isPending}>{t('aiAdmin.createDraft')}</Button></div>
          </form>
        </Card>
      )}
    </div>
  );
}
