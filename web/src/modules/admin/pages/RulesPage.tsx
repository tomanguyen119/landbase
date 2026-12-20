import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, EmptyState, ErrorState, Field, Loading, PageHeader } from '../../../design-system';
import { formatDate, formatDateTime } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { parseRuleValue, ruleActions, useCreateRuleVersion, useLegalEntities, RULE_ENTITY_TYPES, usePreviewRule, useRuleCoverage, useRuleEvaluations, useRuleDefinitions, useRuleStep, useRuleVersions } from '../api';
import { inputCls, th } from './shared';
import { DateField, DateInput } from '../../../design-system/DateInput';
import { RuleValueView } from './RuleValueView';

/**
 * Business Rule Registry (ADR-005): every legal / financial rule the system applies is a versioned value entered by the business with its legal
 * reference, and takes effect only after a second person approves it. The server validates the value against the rule's schema.
 */
export function RulesPage() {
  const { t } = useTranslation();
  const defs = useRuleDefinitions();
  const les = useLegalEntities();
  const [code, setCode] = useState<string | null>(null);
  const versions = useRuleVersions(code);
  const manage = useCan('core.rule.manage');
  const approve = useCan('core.rule.approve');
  const create = useCreateRuleVersion();
  const step = useRuleStep();
  const today = new Date().toISOString().slice(0, 10);
  const [f, setF] = useState({ le: '', value: '{}', legalReference: '', effectiveFrom: today, changeNote: '' });
  const def = defs.data?.find((d) => d.ruleCode === code);
  const value = parseRuleValue(f.value);
  return (
    <>
      <PageHeader title={t('admin.rules')}>{t('admin.rulesHint')}</PageHeader>
      <div className="grid gap-4 lg:grid-cols-[20rem_1fr]">
        <Card>
          {defs.isPending ? <Loading /> : defs.isError ? <ErrorState error={defs.error} /> : (
            <ul className="grid max-h-[70vh] gap-0.5 overflow-y-auto text-sm">
              {defs.data.map((d) => (
                <li key={d.ruleCode}>
                  <button className={`w-full rounded px-2 py-1 text-left ${d.ruleCode === code ? 'bg-primary-soft font-medium' : 'hover:bg-surface-2'}`}
                    onClick={() => { setCode(d.ruleCode); create.reset(); }}>
                    <div>{d.name}</div><div className="font-mono text-[11px] text-ink-muted">{d.ruleCode}</div>
                  </button>
                </li>
              ))}
            </ul>
          )}
        </Card>
        {!def ? <div className="grid gap-4"><CoverageCard onPick={setCode} /><EvaluationsCard /></div> : (
          <div className="grid gap-4">
            <Card title={`${def.ruleCode} · ${def.name}`}>
              <p className="text-sm">{def.description}</p>
              <p className="mt-1 text-xs text-ink-muted">{t('admin.scopes')}: {def.allowedScopes} · {def.ownerModule}{def.blockingWhenMissing && ` · ${t('admin.blocking')}`}</p>
              <details className="mt-2 text-xs"><summary>{t('admin.schema')}</summary><pre className="whitespace-pre-wrap break-all">{def.valueSchemaJson}</pre></details>
            </Card>
            <PreviewCard ruleCode={def.ruleCode} />
            <Card title={t('admin.versions')}>
              {versions.isPending ? <Loading /> : versions.isError ? <ErrorState error={versions.error} /> : versions.data.length === 0 ? <EmptyState>{t('app.none')}</EmptyState> : (
                <table className="w-full text-sm">
                  <thead><tr className={th}><th>#</th><th>{t('admin.scope')}</th><th>{t('admin.effective')}</th><th>{t('admin.value')}</th><th>{t('admin.status')}</th><th /></tr></thead>
                  <tbody>{versions.data.map((v) => (
                    <tr key={v.id} className="border-t border-line [&>td]:py-2 [&>td]:align-top">
                      <td>{v.versionNo}</td>
                      <td>{v.scopeLegalEntityId ? les.data?.find((l) => l.id === v.scopeLegalEntityId)?.legalEntityCode ?? v.scopeLegalEntityId : t('admin.tenant')}
                        {v.scopeProjectId && ` / P${v.scopeProjectId}`}</td>
                      <td>{formatDate(v.effectiveFrom)}{v.effectiveTo && ` – ${formatDate(v.effectiveTo)}`}</td>
                      <td className="min-w-[16rem] max-w-md py-1.5"><RuleValueView json={v.valueJson} />
                        {v.legalReference && <div className="text-xs text-ink-muted">{v.legalReference}</div>}</td>
                      <td><span className={`lb-pill ${v.status === 'APPROVED' || v.status === 'ACTIVE' ? 'bg-success-soft text-success-fg' : v.status === 'PENDING_APPROVAL' ? 'bg-warning-soft text-warning-fg' : 'bg-surface-2 text-ink-muted'}`}>{t(`admin.ruleStatus.${v.status}`, { defaultValue: v.status })}</span></td>
                      <td className="flex gap-1 py-1">
                        {ruleActions(v.status).filter((a) => (a === 'approve' || a === 'reject' ? approve : manage)).map((a) => (
                          <Button key={a} loading={step.isPending} onClick={() => {
                            const reason = a === 'reject' ? window.prompt(t('admin.rejectReason')) ?? '' : undefined;
                            if (a === 'reject' && !reason) return;
                            step.mutate({ id: v.id, action: a, reason });
                          }}>{t(`admin.ruleAction.${a}`)}</Button>
                        ))}
                      </td>
                    </tr>))}</tbody>
                </table>
              )}
              {step.isError && <ErrorState error={step.error} />}
            </Card>
            {manage && (
              <Card title={t('admin.newVersion')}>
                <form className="grid gap-2" onSubmit={(e) => {
                  e.preventDefault();
                  if (value === null) return;
                  create.mutate({ ruleCode: def.ruleCode, scopeLegalEntityId: f.le ? Number(f.le) : null, value, legalReference: f.legalReference,
                    effectiveFrom: f.effectiveFrom, changeNote: f.changeNote || undefined });
                }}>
                  <label className="grid gap-1 text-sm">{t('admin.scope')}
                    <select className={inputCls} value={f.le} onChange={(e) => setF({ ...f, le: e.target.value })}>
                      <option value="">{t('admin.tenant')}</option>
                      {les.data?.map((l) => <option key={l.id} value={l.id}>{l.legalEntityCode} – {l.legalName}</option>)}
                    </select>
                  </label>
                  <label className="grid gap-1 text-sm">{t('admin.value')} (JSON)
                    <textarea className={`${inputCls} font-mono`} rows={8} value={f.value} onChange={(e) => setF({ ...f, value: e.target.value })} />
                    {value === null && <span className="text-xs text-danger">{t('admin.badJson')}</span>}
                  </label>
                  <Field label={t('admin.legalReference')} required value={f.legalReference} onChange={(e) => setF({ ...f, legalReference: e.target.value })} />
                  <DateField label={t('admin.validFrom')} required value={f.effectiveFrom} onChange={(e) => setF({ ...f, effectiveFrom: e.target.value })} />
                  <Field label={t('admin.changeNote')} value={f.changeNote} onChange={(e) => setF({ ...f, changeNote: e.target.value })} />
                  {create.isError && <ErrorState error={create.error} />}
                  {create.isSuccess && <p className="text-sm text-success">{t('admin.draftSaved')}</p>}
                  <Button variant="primary" type="submit" disabled={value === null} loading={create.isPending}>{t('admin.saveDraft')}</Button>
                </form>
              </Card>
            )}
          </div>
        )}
      </div>
    </>
  );
}

/** Blocking rules with no approved, effective version: the operation that needs them stops with RULE_NOT_CONFIGURED (go-live checklist). */
function CoverageCard({ onPick }: { onPick: (code: string) => void }) {
  const { t } = useTranslation();
  const les = useLegalEntities();
  const [le, setLe] = useState('');
  const gaps = useRuleCoverage(le ? Number(le) : undefined);
  return (
    <Card title={t('admin.coverage')}>
      <p className="mb-2 text-sm text-ink-muted">{t('admin.coverageHint')}</p>
      <select className={`${inputCls} mb-2`} aria-label={t('admin.scope')} value={le} onChange={(e) => setLe(e.target.value)}>
        <option value="">{t('admin.tenant')}</option>
        {les.data?.map((l) => <option key={l.id} value={l.id}>{l.legalEntityCode} – {l.legalName}</option>)}
      </select>
      {gaps.isPending ? <Loading /> : gaps.isError ? <ErrorState error={gaps.error} /> : gaps.data.length === 0
        ? <p className="text-sm text-success">{t('admin.coverageOk')}</p> : (
          <ul className="grid gap-1 text-sm">{gaps.data.map((d) => (
            <li key={d.ruleCode}><button className="text-left hover:underline" onClick={() => onPick(d.ruleCode)}>
              <span className="font-mono text-xs text-danger-fg">{d.ruleCode}</span> · {d.name}</button></li>
          ))}</ul>
        )}
      <p className="mt-3 text-xs text-ink-muted">{t('admin.pickRule')}</p>
    </Card>
  );
}

/** Which version would apply for a legal entity on a date, and why (writes no evaluation evidence). */
function EvaluationsCard() {
  const { t } = useTranslation();
  const [f, setF] = useState({ type: RULE_ENTITY_TYPES[0] as string, id: '' });
  const [query, setQuery] = useState<{ type: string; id: number } | null>(null);
  const q = useRuleEvaluations(query?.type ?? '', query?.id ?? null);
  return (
    <Card title={t('admin.evaluations')}>
      <p className="mb-2 text-xs text-ink-muted">{t('admin.evaluationsHint')}</p>
      <form className="flex flex-wrap items-end gap-2" onSubmit={(e) => { e.preventDefault(); setQuery({ type: f.type, id: Number(f.id) }); }}>
        <select className={inputCls} aria-label={t('admin.entityType')} value={f.type} onChange={(e) => setF({ ...f, type: e.target.value })}>
          {RULE_ENTITY_TYPES.map((x) => <option key={x} value={x}>{x}</option>)}
        </select>
        <input className={inputCls} aria-label={t('admin.entityId')} placeholder={t('admin.entityId')} inputMode="numeric" pattern="[0-9]+" required
          value={f.id} onChange={(e) => setF({ ...f, id: e.target.value })} />
        <Button type="submit">{t('admin.evaluationsFind')}</Button>
      </form>
      {query && (q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} /> : q.data.length === 0 ? <EmptyState>{t('app.none')}</EmptyState> : (
        <table className="mt-2 w-full text-sm">
          <thead><tr className={th}><th>{t('admin.rule')}</th><th>{t('admin.version')}</th><th>{t('admin.result')}</th><th>{t('admin.evaluatedAt')}</th></tr></thead>
          <tbody>{q.data.map((x) => (
            <tr key={x.id} className="border-t border-line align-top">
              <td>{x.ruleCode}</td><td>#{x.versionId}</td>
              <td><code className="break-all text-xs">{x.resultJson}</code><details className="text-xs"><summary>{t('admin.context')}</summary><code className="break-all">{x.contextJson}</code></details></td>
              <td>{formatDateTime(x.createdAt)}</td>
            </tr>
          ))}</tbody>
        </table>
      ))}
    </Card>
  );
}

function PreviewCard({ ruleCode }: { ruleCode: string }) {
  const { t } = useTranslation();
  const les = useLegalEntities();
  const preview = usePreviewRule();
  const [f, setF] = useState({ le: '', date: new Date().toISOString().slice(0, 10) });
  return (
    <Card title={t('admin.preview')}>
      <form className="flex flex-wrap items-end gap-2" onSubmit={(e) => { e.preventDefault(); preview.mutate({ ruleCode, legalEntityId: f.le ? Number(f.le) : null, businessDate: f.date }); }}>
        <select className={inputCls} aria-label={t('admin.scope')} value={f.le} onChange={(e) => setF({ ...f, le: e.target.value })}>
          <option value="">{t('admin.tenant')}</option>
          {les.data?.map((l) => <option key={l.id} value={l.id}>{l.legalEntityCode} – {l.legalName}</option>)}
        </select>
        <DateInput className={inputCls} aria-label={t('admin.effective')} value={f.date} onChange={(e) => setF({ ...f, date: e.target.value })} required />
        <Button type="submit" loading={preview.isPending}>{t('admin.previewRun')}</Button>
      </form>
      {preview.isError && <ErrorState error={preview.error} />}
      {preview.data && preview.data.ruleCode === ruleCode && (
        <div className="mt-2 text-sm">
          <p>{t('admin.previewResult', { no: preview.data.versionNo })} – {preview.data.reason}</p>
          <div className="mt-1 rounded-lg border border-line p-2"><RuleValueView json={preview.data.valueJson} /></div>
          {preview.data.legalReference && <p className="text-xs text-ink-muted">{preview.data.legalReference}</p>}
        </div>
      )}
    </Card>
  );
}
