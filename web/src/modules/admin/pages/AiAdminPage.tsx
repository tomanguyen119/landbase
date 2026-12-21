import { useState, type FormEvent, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Button, Card, EmptyState, ErrorState, Field, Loading, PageHeader, MonthInput } from '../../../design-system';
import { formatDateTime, formatNumber } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import {
  budgetUsedPct, currentMonth, useAiBudgets, useAiDataPolicies, useAiModels, useAiProfiles, useAiProviders, useAiSetting, useAiUsage, useCreateAiDataPolicy,
  useCreateAiModel, useCreateAiProvider, useSaveAiProfile, useSetAiBudget, useSetAiEnabled, useSetAiModelStatus, useSubmitAiDataPolicy,
} from '../aiApi';
import { inputCls, th } from './shared';
import { AiAgentsTab, AiUsageReportTab } from './AiAgentsTab';

const CLASSES = ['PUBLIC', 'INTERNAL', 'CONFIDENTIAL', 'SECRET'];
const tabs = ['settings', 'providers', 'models', 'profiles', 'budgets', 'policies', 'agents', 'usageReport'] as const;
type Tab = (typeof tabs)[number];

function Sel({ label, value, onChange, children }: { label: string; value: string; onChange: (v: string) => void; children: ReactNode }) {
  return <label className="grid gap-1 text-sm font-medium">{label}<select className={inputCls} value={value} onChange={(e) => onChange(e.target.value)}>{children}</select></label>;
}
const submit = (fn: () => void) => (e: FormEvent) => { e.preventDefault(); fn(); };

/**
 * AI platform administration (ADR-049). The server enforces everything: ai.admin.manage (critical, step-up) for the kill switch, providers, models,
 * profiles and budgets; data policies are drafted here and take effect only after someone else approves them in the approval inbox. API keys are never
 * entered here – only the NAME of the host secret.
 */
export function AiAdminPage() {
  const { t } = useTranslation();
  const [tab, setTab] = useState<Tab>('settings');
  return (
    <>
      <PageHeader title={t('aiAdmin.title')}
        actions={<Link className="text-sm text-link hover:underline" to="/app/admin/ai/eval">{t('aiEval.link')}</Link>} />
      <div className="mb-3 flex flex-wrap gap-1" role="tablist">
        {tabs.map((k) => (
          <button key={k} role="tab" aria-selected={tab === k} onClick={() => setTab(k)}
            className={tab === k ? 'rounded bg-primary px-3 py-1 text-sm text-white' : 'rounded px-3 py-1 text-sm hover:bg-surface-2'}>{t(`aiAdmin.tab.${k}`)}</button>
        ))}
      </div>
      {tab === 'settings' && <SettingsTab />}
      {tab === 'providers' && <ProvidersTab />}
      {tab === 'models' && <ModelsTab />}
      {tab === 'profiles' && <ProfilesTab />}
      {tab === 'budgets' && <BudgetsTab />}
      {tab === 'policies' && <PoliciesTab />}
      {tab === 'agents' && <AiAgentsTab />}
      {tab === 'usageReport' && <AiUsageReportTab />}
    </>
  );
}

function SettingsTab() {
  const { t } = useTranslation();
  const s = useAiSetting();
  const set = useSetAiEnabled();
  const manage = useCan('ai.admin.manage');
  const [reason, setReason] = useState('');
  if (s.isPending) return <Loading />;
  if (s.isError) return <ErrorState error={s.error} onRetry={() => void s.refetch()} />;
  const on = s.data.aiEnabled;
  return (
    <Card title={t('aiAdmin.killSwitch')}>
      <p className="text-sm">{on ? t('aiAdmin.on') : t('aiAdmin.off')} {s.data.disabledReason && `– ${s.data.disabledReason}`}
        {s.data.updatedAt && <span className="text-ink-muted"> · {formatDateTime(s.data.updatedAt)}</span>}</p>
      <p className="mt-1 text-xs text-ink-muted">{t('aiAdmin.killHint')}</p>
      {manage && (
        <form className="mt-3 grid max-w-md gap-2" onSubmit={submit(() => set.mutate({ enabled: !on, reason: reason.trim() }, { onSuccess: () => setReason('') }))}>
          <Field label={t('aiAdmin.reason')} required={on} value={reason} onChange={(e) => setReason(e.target.value)} />
          {set.isError && <ErrorState error={set.error} />}
          <Button variant={on ? 'secondary' : 'primary'} type="submit" loading={set.isPending}>{on ? t('aiAdmin.turnOff') : t('aiAdmin.turnOn')}</Button>
        </form>
      )}
    </Card>
  );
}

function ProvidersTab() {
  const { t } = useTranslation();
  const list = useAiProviders();
  const create = useCreateAiProvider();
  const manage = useCan('ai.admin.manage');
  const empty = { displayName: '', baseUrl: '', apiKeySecretName: '', dataResidency: 'FOREIGN' };
  const [f, setF] = useState(empty);
  return (
    <div className="grid gap-4">
      <Card>
        {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} /> : list.data.length === 0 ? <EmptyState>{t('aiAdmin.noProviders')}</EmptyState> : (
          <table className="w-full text-sm"><thead><tr className={th}><th>{t('aiAdmin.name')}</th><th>{t('aiAdmin.secretName')}</th><th>{t('aiAdmin.residency')}</th><th>{t('aiAdmin.apiKeyState')}</th></tr></thead>
            <tbody>{list.data.map((p) => (
              <tr key={p.id} className="border-t border-line"><td>{p.displayName} <span className="text-xs text-ink-muted">{p.providerCode}</span></td>
                <td className="font-mono">{p.apiKeySecretName}</td><td>{p.dataResidency}</td>
                <td>{p.secretPresent ? <span className="text-success">{t('aiAdmin.secretOk')}</span> : <span className="text-danger">{t('aiAdmin.secretMissing')}</span>}</td></tr>
            ))}</tbody></table>
        )}
      </Card>
      {manage && (
        <Card title={t('aiAdmin.newProvider')}>
          <form className="grid max-w-md gap-2" onSubmit={submit(() => create.mutate({ providerCode: 'ANTHROPIC', displayName: f.displayName.trim(), baseUrl: f.baseUrl.trim() || null,
            apiKeySecretName: f.apiKeySecretName.trim(), dataResidency: f.dataResidency }, { onSuccess: () => setF(empty) }))}>
            <p className="text-xs text-ink-muted">{t('aiAdmin.secretHint')}</p>
            <Field label={t('aiAdmin.name')} required value={f.displayName} onChange={(e) => setF({ ...f, displayName: e.target.value })} />
            <Field label={t('aiAdmin.secretName')} required pattern="[A-Za-z0-9_\-]{1,100}" value={f.apiKeySecretName} onChange={(e) => setF({ ...f, apiKeySecretName: e.target.value })} />
            <Field label={t('aiAdmin.baseUrl')} type="url" placeholder="https://…" value={f.baseUrl} onChange={(e) => setF({ ...f, baseUrl: e.target.value })} />
            <Sel label={t('aiAdmin.residency')} value={f.dataResidency} onChange={(v) => setF({ ...f, dataResidency: v })}>
              {['VN', 'FOREIGN', 'SELF_HOSTED'].map((r) => <option key={r}>{r}</option>)}
            </Sel>
            {create.isError && <ErrorState error={create.error} />}
            <Button variant="primary" type="submit" loading={create.isPending}>{t('aiAdmin.create')}</Button>
          </form>
        </Card>
      )}
    </div>
  );
}

function ModelsTab() {
  const { t } = useTranslation();
  const list = useAiModels();
  const providers = useAiProviders();
  const create = useCreateAiModel();
  const status = useSetAiModelStatus();
  const manage = useCan('ai.admin.manage');
  const empty = { providerId: '', modelKey: '', displayName: '', capabilitiesJson: '{"effortLevels":["low","medium","high"],"strictTools":true}', maxOutputTokens: '8192',
    inputCostPerMTok: '', outputCostPerMTok: '', cacheReadCostPerMTok: '0', cacheWriteCostPerMTok: '0', billingCurrency: 'USD' };
  const [f, setF] = useState(empty);
  const num = (k: keyof typeof empty, label: string) => (
    <Field label={label} type="number" min={0} step="any" required value={f[k]} onChange={(e) => setF({ ...f, [k]: e.target.value })} />
  );
  return (
    <div className="grid gap-4">
      <Card>
        {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} /> : list.data.length === 0 ? <EmptyState>{t('aiAdmin.noModels')}</EmptyState> : (
          <table className="w-full text-sm"><thead><tr className={th}><th>{t('aiAdmin.modelKey')}</th><th>{t('aiAdmin.name')}</th><th className="text-right">{t('aiAdmin.maxTokens')}</th>
            <th className="text-right">{t('aiAdmin.priceInOut')}</th><th>{t('col.statusLabel')}</th><th /></tr></thead>
            <tbody>{list.data.map((m) => (
              <tr key={m.id} className="border-t border-line"><td className="font-mono">{m.modelKey}</td><td>{m.displayName}</td><td className="text-right">{formatNumber(m.maxOutputTokens)}</td>
                <td className="text-right">{m.inputCostPerMTok} / {m.outputCostPerMTok} {m.billingCurrency}</td><td>{m.status}</td>
                <td>{manage && <Button loading={status.isPending} onClick={() => status.mutate({ id: m.id, status: m.status === 'ACTIVE' ? 'INACTIVE' : 'ACTIVE' })}>
                  {m.status === 'ACTIVE' ? t('aiAdmin.disable') : t('aiAdmin.enable')}</Button>}</td></tr>
            ))}</tbody></table>
        )}
        {status.isError && <ErrorState error={status.error} />}
      </Card>
      {manage && (
        <Card title={t('aiAdmin.newModel')}>
          <form className="grid max-w-xl grid-cols-2 gap-2" onSubmit={submit(() => create.mutate({ providerId: Number(f.providerId), modelKey: f.modelKey.trim(),
            displayName: f.displayName.trim(), capabilitiesJson: f.capabilitiesJson, maxOutputTokens: Number(f.maxOutputTokens), inputCostPerMTok: Number(f.inputCostPerMTok),
            outputCostPerMTok: Number(f.outputCostPerMTok), cacheReadCostPerMTok: Number(f.cacheReadCostPerMTok), cacheWriteCostPerMTok: Number(f.cacheWriteCostPerMTok),
            billingCurrency: f.billingCurrency.trim().toUpperCase() }, { onSuccess: () => setF(empty) }))}>
            <Sel label={t('aiAdmin.provider')} value={f.providerId} onChange={(v) => setF({ ...f, providerId: v })}>
              <option value="">–</option>{providers.data?.map((p) => <option key={p.id} value={p.id}>{p.displayName}</option>)}
            </Sel>
            <Field label={t('aiAdmin.modelKey')} required value={f.modelKey} onChange={(e) => setF({ ...f, modelKey: e.target.value })} />
            <Field label={t('aiAdmin.name')} required value={f.displayName} onChange={(e) => setF({ ...f, displayName: e.target.value })} />
            {num('maxOutputTokens', t('aiAdmin.maxTokens'))}
            {num('inputCostPerMTok', t('aiAdmin.priceIn'))}{num('outputCostPerMTok', t('aiAdmin.priceOut'))}
            {num('cacheReadCostPerMTok', t('aiAdmin.priceCacheRead'))}{num('cacheWriteCostPerMTok', t('aiAdmin.priceCacheWrite'))}
            <Field label={t('aiAdmin.currency')} required maxLength={3} value={f.billingCurrency} onChange={(e) => setF({ ...f, billingCurrency: e.target.value })} />
            <label className="col-span-2 grid gap-1 text-sm font-medium">{t('aiAdmin.capabilities')}
              <textarea className={`${inputCls} font-mono`} rows={2} value={f.capabilitiesJson} onChange={(e) => setF({ ...f, capabilitiesJson: e.target.value })} /></label>
            {create.isError && <div className="col-span-2"><ErrorState error={create.error} /></div>}
            <Button className="col-span-2" variant="primary" type="submit" disabled={!f.providerId} loading={create.isPending}>{t('aiAdmin.create')}</Button>
          </form>
        </Card>
      )}
    </div>
  );
}

function ProfilesTab() {
  const { t } = useTranslation();
  const list = useAiProfiles();
  const models = useAiModels();
  const save = useSaveAiProfile();
  const manage = useCan('ai.admin.manage');
  const empty = { profileCode: '', primaryModelId: '', effort: '', maxOutputTokens: '4096', timeoutSeconds: '60', maxDataClass: 'INTERNAL', fallbackModelId: '' };
  const [f, setF] = useState(empty);
  const name = (id: number) => models.data?.find((m) => m.id === id)?.displayName ?? `#${id}`;
  return (
    <div className="grid gap-4">
      <Card>
        {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} /> : list.data.length === 0 ? <EmptyState>{t('aiAdmin.noProfiles')}</EmptyState> : (
          <table className="w-full text-sm"><thead><tr className={th}><th>{t('aiAdmin.profileCode')}</th><th>{t('aiAdmin.primaryModel')}</th><th>effort</th>
            <th>{t('aiAdmin.maxDataClass')}</th><th>{t('aiAdmin.fallbacks')}</th></tr></thead>
            <tbody>{list.data.map((p) => (
              <tr key={p.id} className="border-t border-line"><td className="font-mono">{p.profileCode}</td><td>{name(p.primaryModelId)}</td><td>{p.effort ?? '–'}</td>
                <td>{p.maxDataClass}</td><td>{p.fallbacks.map((x) => `${name(x.modelId)} (${x.onConditions})`).join(', ') || '–'}</td></tr>
            ))}</tbody></table>
        )}
      </Card>
      {manage && (
        <Card title={t('aiAdmin.saveProfile')}>
          <form className="grid max-w-xl grid-cols-2 gap-2" onSubmit={submit(() => save.mutate({ profileCode: f.profileCode.trim().toUpperCase(), primaryModelId: Number(f.primaryModelId),
            effort: f.effort || null, maxOutputTokens: Number(f.maxOutputTokens), timeoutSeconds: Number(f.timeoutSeconds), maxDataClass: f.maxDataClass,
            fallbacks: f.fallbackModelId ? [{ modelId: Number(f.fallbackModelId), onConditions: 'TRANSIENT,RATE_LIMIT' }] : [] }, { onSuccess: () => setF(empty) }))}>
            <Field label={t('aiAdmin.profileCode')} required placeholder="ASSISTANT_DEFAULT" value={f.profileCode} onChange={(e) => setF({ ...f, profileCode: e.target.value })} />
            <Sel label={t('aiAdmin.primaryModel')} value={f.primaryModelId} onChange={(v) => setF({ ...f, primaryModelId: v })}>
              <option value="">–</option>{models.data?.filter((m) => m.status === 'ACTIVE').map((m) => <option key={m.id} value={m.id}>{m.displayName}</option>)}
            </Sel>
            <Sel label="effort" value={f.effort} onChange={(v) => setF({ ...f, effort: v })}>
              <option value="">{t('aiAdmin.default')}</option>{['low', 'medium', 'high', 'xhigh', 'max'].map((x) => <option key={x}>{x}</option>)}
            </Sel>
            <Sel label={t('aiAdmin.maxDataClass')} value={f.maxDataClass} onChange={(v) => setF({ ...f, maxDataClass: v })}>{CLASSES.map((c) => <option key={c}>{c}</option>)}</Sel>
            <Field label={t('aiAdmin.maxTokens')} type="number" min={256} required value={f.maxOutputTokens} onChange={(e) => setF({ ...f, maxOutputTokens: e.target.value })} />
            <Field label={t('aiAdmin.timeout')} type="number" min={5} max={900} required value={f.timeoutSeconds} onChange={(e) => setF({ ...f, timeoutSeconds: e.target.value })} />
            <Sel label={t('aiAdmin.fallbackModel')} value={f.fallbackModelId} onChange={(v) => setF({ ...f, fallbackModelId: v })}>
              <option value="">–</option>{models.data?.filter((m) => m.status === 'ACTIVE' && String(m.id) !== f.primaryModelId).map((m) => <option key={m.id} value={m.id}>{m.displayName}</option>)}
            </Sel>
            {save.isError && <div className="col-span-2"><ErrorState error={save.error} /></div>}
            <Button className="col-span-2" variant="primary" type="submit" disabled={!f.primaryModelId} loading={save.isPending}>{t('aiAdmin.save')}</Button>
          </form>
        </Card>
      )}
    </div>
  );
}

function BudgetsTab() {
  const { t } = useTranslation();
  const list = useAiBudgets();
  const set = useSetAiBudget();
  const manage = useCan('ai.admin.manage');
  const [month, setMonth] = useState(currentMonth());
  const usage = useAiUsage(month);
  const [f, setF] = useState({ periodMonth: currentMonth(), costLimit: '', softLimitPct: '80', currency: 'USD' });
  return (
    <div className="grid gap-4">
      <Card title={t('aiAdmin.budgets')}>
        {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} /> : list.data.length === 0 ? <EmptyState>{t('aiAdmin.noBudgets')}</EmptyState> : (
          <table className="w-full text-sm"><thead><tr className={th}><th>{t('aiAdmin.month')}</th><th className="text-right">{t('aiAdmin.limit')}</th>
            <th className="text-right">{t('aiAdmin.used')}</th><th className="text-right">%</th></tr></thead>
            <tbody>{list.data.map((b) => (
              <tr key={b.id} className="border-t border-line"><td>{b.periodMonth}</td><td className="text-right">{b.costLimit} {b.currency}</td>
                <td className="text-right">{b.usedCost} (+{b.reservedCost})</td><td className={budgetUsedPct(b) >= b.softLimitPct ? 'text-right text-danger' : 'text-right'}>{budgetUsedPct(b)}</td></tr>
            ))}</tbody></table>
        )}
        {manage && (
          <form className="mt-3 grid max-w-xl grid-cols-4 items-end gap-2" onSubmit={submit(() => set.mutate({ periodMonth: f.periodMonth, costLimit: Number(f.costLimit),
            softLimitPct: Number(f.softLimitPct), currency: f.currency.trim().toUpperCase() }))}>
            <Field label={t('aiAdmin.month')} type="month" required value={f.periodMonth} onChange={(e) => setF({ ...f, periodMonth: e.target.value })} />
            <Field label={t('aiAdmin.limit')} type="number" min={0} step="any" required value={f.costLimit} onChange={(e) => setF({ ...f, costLimit: e.target.value })} />
            <Field label={t('aiAdmin.softLimit')} type="number" min={1} max={100} required value={f.softLimitPct} onChange={(e) => setF({ ...f, softLimitPct: e.target.value })} />
            <Field label={t('aiAdmin.currency')} maxLength={3} required value={f.currency} onChange={(e) => setF({ ...f, currency: e.target.value })} />
            {set.isError && <div className="col-span-4"><ErrorState error={set.error} /></div>}
            <Button className="col-span-4" variant="primary" type="submit" loading={set.isPending}>{t('aiAdmin.setBudget')}</Button>
          </form>
        )}
      </Card>
      <Card title={t('aiAdmin.usage')}>
        <MonthInput className={inputCls} aria-label={t('aiAdmin.month')} value={month} onChange={(e) => setMonth(e.target.value)} />
        {usage.isPending ? <Loading /> : usage.isError ? <ErrorState error={usage.error} /> : usage.data.length === 0 ? <EmptyState>{t('aiAdmin.noUsage')}</EmptyState> : (
          <table className="mt-2 w-full text-sm"><thead><tr className={th}><th>{t('aiAdmin.feature')}</th><th>{t('aiAdmin.model')}</th><th className="text-right">{t('aiAdmin.calls')}</th>
            <th className="text-right">tokens in/out</th><th className="text-right">{t('aiAdmin.cost')}</th></tr></thead>
            <tbody>{usage.data.map((u, i) => (
              <tr key={i} className="border-t border-line"><td>{u.feature}</td><td>{u.model}</td><td className="text-right">{formatNumber(u.calls)}</td>
                <td className="text-right">{formatNumber(u.tokensIn)} / {formatNumber(u.tokensOut)}</td><td className="text-right">{u.cost}</td></tr>
            ))}</tbody></table>
        )}
      </Card>
    </div>
  );
}

function PoliciesTab() {
  const { t } = useTranslation();
  const list = useAiDataPolicies();
  const create = useCreateAiDataPolicy();
  const submitP = useSubmitAiDataPolicy();
  const manage = useCan('ai.datapolicy.manage');
  const empty = { dataClass: 'INTERNAL', allowedResidency: 'VN', piiHandling: 'BLOCK', contentLogging: 'REDACTED', conversationRetentionDays: '90', note: '' };
  const [f, setF] = useState(empty);
  return (
    <div className="grid gap-4">
      <Card>
        <p className="mb-2 text-xs text-ink-muted">{t('aiAdmin.policyHint')}</p>
        {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} /> : list.data.length === 0 ? <EmptyState>{t('aiAdmin.noPolicies')}</EmptyState> : (
          <table className="w-full text-sm"><thead><tr className={th}><th>{t('aiAdmin.dataClass')}</th><th>{t('aiAdmin.residency')}</th><th>PII</th><th>{t('aiAdmin.logging')}</th>
            <th>{t('aiAdmin.retention')}</th><th>{t('col.statusLabel')}</th><th /></tr></thead>
            <tbody>{list.data.map((p) => (
              <tr key={p.id} className="border-t border-line"><td>{p.dataClass}</td><td>{p.allowedResidency}</td><td>{p.piiHandling}</td><td>{p.contentLogging}</td>
                <td>{p.conversationRetentionDays}</td><td>{t(`aiAdmin.policyStatus.${p.status}`, { defaultValue: p.status })}</td>
                <td>{manage && p.status === 'DRAFT' && <Button loading={submitP.isPending} onClick={() => submitP.mutate(p.id)}>{t('aiAdmin.submit')}</Button>}</td></tr>
            ))}</tbody></table>
        )}
        {submitP.isError && <ErrorState error={submitP.error} />}
      </Card>
      {manage && (
        <Card title={t('aiAdmin.newPolicy')}>
          <form className="grid max-w-xl grid-cols-2 gap-2" onSubmit={submit(() => create.mutate({ ...f, conversationRetentionDays: Number(f.conversationRetentionDays),
            note: f.note.trim() || null }, { onSuccess: () => setF(empty) }))}>
            <Sel label={t('aiAdmin.dataClass')} value={f.dataClass} onChange={(v) => setF({ ...f, dataClass: v })}>{CLASSES.map((c) => <option key={c}>{c}</option>)}</Sel>
            <Field label={t('aiAdmin.residency')} required placeholder="VN,FOREIGN" value={f.allowedResidency} onChange={(e) => setF({ ...f, allowedResidency: e.target.value })} />
            <Sel label="PII" value={f.piiHandling} onChange={(v) => setF({ ...f, piiHandling: v })}>{['BLOCK', 'REDACT', 'ALLOW'].map((c) => <option key={c}>{c}</option>)}</Sel>
            <Sel label={t('aiAdmin.logging')} value={f.contentLogging} onChange={(v) => setF({ ...f, contentLogging: v })}>{['NONE', 'REDACTED', 'FULL'].map((c) => <option key={c}>{c}</option>)}</Sel>
            <Field label={t('aiAdmin.retention')} type="number" min={1} max={3650} required value={f.conversationRetentionDays} onChange={(e) => setF({ ...f, conversationRetentionDays: e.target.value })} />
            <Field label={t('aiAdmin.note')} value={f.note} onChange={(e) => setF({ ...f, note: e.target.value })} />
            {create.isError && <div className="col-span-2"><ErrorState error={create.error} /></div>}
            <Button className="col-span-2" variant="primary" type="submit" loading={create.isPending}>{t('aiAdmin.createDraft')}</Button>
          </form>
        </Card>
      )}
    </div>
  );
}
