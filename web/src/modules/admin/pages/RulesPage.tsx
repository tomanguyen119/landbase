import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, EmptyState, ErrorState, Field, Loading, PageHeader } from '../../../design-system';
import { formatDate } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { parseRuleValue, ruleActions, useCreateRuleVersion, useLegalEntities, useRuleDefinitions, useRuleStep, useRuleVersions } from '../api';
import { inputCls, th } from './shared';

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
                    <div className="font-mono text-xs">{d.ruleCode}</div><div>{d.name}</div>
                  </button>
                </li>
              ))}
            </ul>
          )}
        </Card>
        {!def ? <Card><EmptyState>{t('admin.pickRule')}</EmptyState></Card> : (
          <div className="grid gap-4">
            <Card title={`${def.ruleCode} · ${def.name}`}>
              <p className="text-sm">{def.description}</p>
              <p className="mt-1 text-xs text-ink-muted">{t('admin.scopes')}: {def.allowedScopes} · {def.ownerModule}{def.blockingWhenMissing && ` · ${t('admin.blocking')}`}</p>
              <details className="mt-2 text-xs"><summary>{t('admin.schema')}</summary><pre className="whitespace-pre-wrap break-all">{def.valueSchemaJson}</pre></details>
            </Card>
            <Card title={t('admin.versions')}>
              {versions.isPending ? <Loading /> : versions.isError ? <ErrorState error={versions.error} /> : versions.data.length === 0 ? <EmptyState>{t('app.none')}</EmptyState> : (
                <table className="w-full text-sm">
                  <thead><tr className={th}><th>#</th><th>{t('admin.scope')}</th><th>{t('admin.effective')}</th><th>{t('admin.value')}</th><th>{t('admin.status')}</th><th /></tr></thead>
                  <tbody>{versions.data.map((v) => (
                    <tr key={v.id} className="border-t border-line align-top">
                      <td>{v.versionNo}</td>
                      <td>{v.scopeLegalEntityId ? les.data?.find((l) => l.id === v.scopeLegalEntityId)?.legalEntityCode ?? v.scopeLegalEntityId : t('admin.tenant')}
                        {v.scopeProjectId && ` / P${v.scopeProjectId}`}</td>
                      <td>{formatDate(v.effectiveFrom)}{v.effectiveTo && ` – ${formatDate(v.effectiveTo)}`}</td>
                      <td className="max-w-xs"><code className="break-all text-xs">{v.valueJson}</code>
                        {v.legalReference && <div className="text-xs text-ink-muted">{v.legalReference}</div>}</td>
                      <td>{v.status}</td>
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
                  <Field label={t('admin.validFrom')} type="date" required value={f.effectiveFrom} onChange={(e) => setF({ ...f, effectiveFrom: e.target.value })} />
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
