import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  Badge, Button, Card, DataTable, DateInput, DatePicker, EmptyState, ErrorState, Input, Loading, PageHeader, SearchInput, Select, Textarea, cx, focusRing, useConfirm, useToast,
  type DataColumn, type Tone,
} from '../../../design-system';
import { fold } from '../../../shells/internal/navigation';
import { formatDate, formatDateTime } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import {
  parseRuleValue, ruleActions, useCreateRuleVersion, useLegalEntities, RULE_ENTITY_TYPES, usePreviewRule, useRuleCoverage, useRuleEvaluations, useRuleDefinitions,
  useRuleStep, useRuleVersions, isRuleSet, type RuleVersion,
} from '../api';
import { AdminEyebrow } from '../components/Settings';
import { RuleSimulateCard } from './RuleSimulateCard';
import { RuleValueView } from './RuleValueView';
import { inputCls, th } from './shared';

/** Badge tone of a rule version status. */
export const ruleStatusTone = (status: string): Tone =>
  status === 'ACTIVE' || status === 'APPROVED' ? 'success' : status === 'PENDING_APPROVAL' ? 'warning' : status === 'DRAFT' ? 'info' : status === 'REJECTED' ? 'danger' : 'neutral';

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
  const { prompt } = useConfirm();
  const toast = useToast();
  const [q, setQ] = useState('');
  const query = fold(q.trim());
  const leCode = (id: number | null) => (id ? les.data?.find((l) => l.id === id)?.legalEntityCode ?? id : t('admin.tenant'));
  const versionColumns: DataColumn<RuleVersion>[] = [
    { key: 'no', header: '#', numeric: true, value: (v) => v.versionNo },
    { key: 'scope', header: t('admin.scope'), cell: (v) => <>{leCode(v.scopeLegalEntityId)}{v.scopeProjectId && ` / P${v.scopeProjectId}`}</> },
    { key: 'effective', header: t('admin.effective'), cell: (v) => <span className="num whitespace-nowrap">{formatDate(v.effectiveFrom)}{v.effectiveTo && ` – ${formatDate(v.effectiveTo)}`}</span> },
    { key: 'value', header: t('admin.value'), className: 'min-w-[16rem] max-w-md', cell: (v) => (
      <><RuleValueView json={v.valueJson} />{v.legalReference && <span className="block text-caption text-ink-muted">{v.legalReference}</span>}</>
    ) },
    { key: 'status', header: t('admin.status'), cell: (v) => <Badge tone={ruleStatusTone(v.status)} dot>{t(`admin.ruleStatus.${v.status}`, { defaultValue: v.status })}</Badge> },
    { key: 'actions', header: <span className="sr-only">{t('admin.actions')}</span>, align: 'right', cell: (v) => (
      <span className="flex flex-wrap justify-end gap-1">
        {ruleActions(v.status).filter((a) => (a === 'approve' || a === 'reject' ? approve : manage)).map((a) => (
          <Button key={a} size="sm" variant={a === 'approve' ? 'primary' : a === 'reject' ? 'danger' : 'secondary'} loading={step.isPending && step.variables?.id === v.id}
            onClick={async () => {
              const reason = a === 'reject' ? (await prompt({ title: t('admin.ruleAction.reject'), label: t('admin.rejectReason'), confirmLabel: t('admin.ruleAction.reject'), tone: 'danger' })) ?? '' : undefined;
              if (a === 'reject' && !reason) return;
              step.mutate({ id: v.id, action: a, reason }, { onSuccess: () => toast.show({ title: t(`admin.ruleAction.${a}`), description: `${v.ruleCode} #${v.versionNo}`, tone: 'success' }) });
            }}>{t(`admin.ruleAction.${a}`)}</Button>
        ))}
      </span>
    ) },
  ];
  return (
    <div className="flex flex-col gap-4">
      <PageHeader eyebrow={<AdminEyebrow />} title={t('admin.rules')} description={t('admin.rulesHint')} />
      <div className="grid gap-4 lg:grid-cols-[20rem_1fr] lg:items-start">
        <nav aria-label={t('admin.rules')} className="flex flex-col gap-2 lg:sticky lg:top-16">
          <SearchInput value={q} onChange={setQ} label={t('admin.searchRules')} placeholder={t('admin.searchRules')} />
          {defs.isPending ? <Loading /> : defs.isError ? <ErrorState error={defs.error} /> : (
            <ul className="max-h-[70vh] divide-y divide-line overflow-y-auto rounded-lg border border-line bg-surface text-sm shadow-card">
              {defs.data.filter((d) => !query || fold(`${d.ruleCode} ${d.name}`).includes(query)).map((d) => (
                <li key={d.ruleCode}>
                  <button type="button" aria-current={d.ruleCode === code || undefined}
                    className={cx('w-full px-3 py-2 text-left hover:bg-surface-2', focusRing, 'focus-visible:-outline-offset-2', d.ruleCode === code && 'bg-primary-soft')}
                    onClick={() => { setCode(d.ruleCode); create.reset(); }}>
                    <span className={cx('block text-ink', d.ruleCode === code && 'font-semibold')}>{d.name}</span>
                    <span className="block font-mono text-footnote text-ink-muted">{d.ruleCode}</span>
                  </button>
                </li>
              ))}
            </ul>
          )}
        </nav>
        {!def ? <div className="grid gap-4"><CoverageCard onPick={setCode} /><EvaluationsCard /></div> : (
          <div className="grid gap-4">
            <Card title={`${def.ruleCode} · ${def.name}`}>
              <p className="text-sm">{def.description}</p>
              <p className="mt-2 flex flex-wrap items-center gap-1.5 text-caption text-ink-muted">
                {t('admin.scopes')}: {def.allowedScopes} · {def.ownerModule}{def.blockingWhenMissing && <Badge size="sm" tone="warning">{t('admin.blocking')}</Badge>}
              </p>
              <details className="mt-3 text-caption"><summary className="cursor-pointer text-ink-muted">{t('admin.schema')}</summary>
                <pre className="mt-1 whitespace-pre-wrap break-all rounded-md bg-surface-2 p-2 font-mono">{def.valueSchemaJson}</pre></details>
            </Card>
            <PreviewCard ruleCode={def.ruleCode} />
            {isRuleSet(def.ruleCode) && (manage || approve) && <RuleSimulateCard versions={versions.data ?? []} />}
            <Card title={t('admin.versions')} padding="none">
              <DataTable caption={t('admin.versions')} columns={versionColumns} rows={versions.data ?? []} rowKey={(v) => v.id} loading={versions.isPending}
                error={versions.isError ? versions.error : undefined} empty={t('app.none')} className="[&_td]:align-top" />
              {step.isError && <div className="p-3"><ErrorState error={step.error} /></div>}
            </Card>
            {manage && (
              <Card title={t('admin.newVersion')}>
                <form className="grid gap-3" onSubmit={(e) => {
                  e.preventDefault();
                  if (value === null) return;
                  create.mutate({ ruleCode: def.ruleCode, scopeLegalEntityId: f.le ? Number(f.le) : null, value, legalReference: f.legalReference,
                    effectiveFrom: f.effectiveFrom, changeNote: f.changeNote || undefined });
                }}>
                  <Select label={t('admin.scope')} value={f.le} onChange={(e) => setF({ ...f, le: e.target.value })}
                    options={[{ value: '', label: t('admin.tenant') }, ...(les.data ?? []).map((l) => ({ value: String(l.id), label: `${l.legalEntityCode} – ${l.legalName}` }))]} />
                  <Textarea label={`${t('admin.value')} (JSON)`} className="[&_textarea]:font-mono" rows={8} value={f.value}
                    error={value === null ? t('admin.badJson') : undefined} onChange={(e) => setF({ ...f, value: e.target.value })} />
                  <Input label={t('admin.legalReference')} required value={f.legalReference} onChange={(e) => setF({ ...f, legalReference: e.target.value })} />
                  <DatePicker label={t('admin.validFrom')} required value={f.effectiveFrom} onChange={(v) => setF({ ...f, effectiveFrom: v })} />
                  <Input label={t('admin.changeNote')} value={f.changeNote} onChange={(e) => setF({ ...f, changeNote: e.target.value })} />
                  {create.isError && <ErrorState error={create.error} />}
                  {create.isSuccess && <p role="status" className="rounded-md bg-success-soft p-2 text-sm text-success-fg">{t('admin.draftSaved')}</p>}
                  <div className="flex justify-end"><Button variant="primary" type="submit" disabled={value === null} loading={create.isPending}>{t('admin.saveDraft')}</Button></div>
                </form>
              </Card>
            )}
          </div>
        )}
      </div>
    </div>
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
      <p className="mb-3 text-sm text-ink-muted">{t('admin.coverageHint')}</p>
      <Select label={t('admin.scope')} hideLabel className="mb-3 max-w-sm" value={le} onChange={(e) => setLe(e.target.value)}
        options={[{ value: '', label: t('admin.tenant') }, ...(les.data ?? []).map((l) => ({ value: String(l.id), label: `${l.legalEntityCode} – ${l.legalName}` }))]} />
      {gaps.isPending ? <Loading /> : gaps.isError ? <ErrorState error={gaps.error} /> : gaps.data.length === 0
        ? <p role="status" className="rounded-md bg-success-soft p-2 text-sm text-success-fg">{t('admin.coverageOk')}</p> : (
          <ul className="divide-y divide-line rounded-md border border-line text-sm">{gaps.data.map((d) => (
            <li key={d.ruleCode}><button type="button" className={cx('w-full px-3 py-2 text-left hover:bg-surface-2', focusRing)} onClick={() => onPick(d.ruleCode)}>
              <span className="font-mono text-caption text-danger-fg">{d.ruleCode}</span> · {d.name}</button></li>
          ))}</ul>
        )}
      <p className="mt-3 text-caption text-ink-muted">{t('admin.pickRule')}</p>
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
          <div className="mt-1 rounded-md border border-line p-2"><RuleValueView json={preview.data.valueJson} /></div>
          {preview.data.legalReference && <p className="text-xs text-ink-muted">{preview.data.legalReference}</p>}
        </div>
      )}
    </Card>
  );
}
