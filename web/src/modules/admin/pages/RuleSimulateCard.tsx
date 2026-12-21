import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Badge, Button, Card, DatePicker, ErrorState, Input, Select, Textarea, type Tone } from '../../../design-system';
import { parseSimulationInputs, useSimulateRuleVersion, type RuleEngineAction, type RuleVersion } from '../api';

const actionTone = (a: RuleEngineAction): Tone =>
  a.type === 'BLOCK' ? 'danger' : a.type === 'REQUIRE_APPROVAL' ? 'warning' : a.type === 'WARN' ? 'info' : 'success';

function ActionBadge({ action }: { action: RuleEngineAction }) {
  const detail = action.workflowCode ?? action.code;
  return <Badge tone={actionTone(action)} title={action.message ?? undefined}>{action.type}{detail ? ` · ${detail}` : ''}</Badge>;
}

/**
 * LD-060: simulate a rule set version (any status) on sample inputs and / or the last N live evaluations of its extension point. The server records
 * each simulation – a rule set cannot be submitted for approval without one – and never applies the version.
 */
export function RuleSimulateCard({ versions }: { versions: RuleVersion[] }) {
  const { t } = useTranslation();
  const simulate = useSimulateRuleVersion();
  const candidates = versions.filter((v) => v.status !== 'RETIRED');
  const [f, setF] = useState({ id: '', inputs: '{\n  "AMOUNT": 40000000\n}', lastN: '0', date: '' });
  const inputs = parseSimulationInputs(f.inputs);
  const lastN = Number(f.lastN) || 0;
  const id = Number(f.id || candidates[0]?.id || 0);
  return (
    <Card title={t('admin.simulate')}>
      <p className="mb-3 text-sm text-ink-muted">{t('admin.simulateHint')}</p>
      <form className="grid gap-3" onSubmit={(e) => {
        e.preventDefault();
        if (!id || inputs === null) return;
        simulate.mutate({ id, inputs, lastN: lastN || undefined, businessDate: f.date || undefined });
      }}>
        <Select label={t('admin.version')} value={f.id || String(candidates[0]?.id ?? '')} onChange={(e) => setF({ ...f, id: e.target.value })}
          options={candidates.map((v) => ({ value: String(v.id), label: `#${v.versionNo} · ${t(`admin.ruleStatus.${v.status}`, { defaultValue: v.status })}` }))} />
        <Textarea label={t('admin.simulateInputs')} className="[&_textarea]:font-mono" rows={6} value={f.inputs}
          error={inputs === null ? t('admin.badJson') : undefined} onChange={(e) => setF({ ...f, inputs: e.target.value })} />
        <div className="grid gap-3 sm:grid-cols-2">
          <Input label={t('admin.simulateLastN')} type="number" min={0} max={50} value={f.lastN} onChange={(e) => setF({ ...f, lastN: e.target.value })} />
          <DatePicker label={t('admin.effective')} value={f.date} onChange={(v) => setF({ ...f, date: v })} />
        </div>
        {simulate.isError && <ErrorState error={simulate.error} />}
        <div className="flex justify-end">
          <Button variant="primary" type="submit" disabled={!id || inputs === null || (inputs.length === 0 && lastN === 0)} loading={simulate.isPending}>
            {t('admin.simulateRun')}
          </Button>
        </div>
      </form>
      {simulate.data && (
        <div className="mt-4 grid gap-3 text-sm" role="status">
          <p className="flex flex-wrap items-center gap-2">
            {t('admin.simulateCombined', { no: simulate.data.versionNo })} <ActionBadge action={simulate.data.action} />
          </p>
          {simulate.data.cases.map((c, i) => (
            <div key={i} className="rounded-md border border-line p-2">
              <p className="flex flex-wrap items-center gap-2">
                <span className="font-medium">{c.source === 'RECORD' ? t('admin.simulateRecord', { id: c.sourceEvaluationId }) : t('admin.simulateCase', { n: i + 1 })}</span>
                <ActionBadge action={c.action} />
                {c.failClosed && <Badge tone="warning">{t('admin.simulateFailClosed')}</Badge>}
              </p>
              <pre className="mt-1 whitespace-pre-wrap break-all font-mono text-caption text-ink-muted">{JSON.stringify(c.inputs)}</pre>
              <ul className="mt-1 grid gap-1">
                {c.rules.map((r) => (
                  <li key={r.ruleCode} className="flex flex-wrap items-center gap-2">
                    <span className="font-mono text-footnote">{r.ruleCode}</span>
                    <span className="text-ink-muted">{r.conditionValue === null ? '–' : r.conditionValue ? t('admin.simulateTrue') : t('admin.simulateFalse')}</span>
                    <ActionBadge action={r.action} />
                    {r.errorMessage && <span className="text-danger-fg">{r.errorMessage}</span>}
                  </li>
                ))}
              </ul>
            </div>
          ))}
        </div>
      )}
    </Card>
  );
}
