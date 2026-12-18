import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Button, Card, EmptyState, ErrorState, Loading, PageHeader } from '../../../design-system';
import { formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { POSTING_SOURCES, toRuleRequest, useAccounts, useCreatePostingRule, useDeactivatePostingRule, usePeriods, usePostingRules, usePrepareAutoEntries,
  type AutoEntryResult } from '../api';
import { inputCls } from './shared';

/**
 * Automatic journal drafts (ADR-041): accountants declare posting rules; preparing a period creates DRAFT entries from final documents.
 * Drafts are adjusted on the journal screen, then submitted and posted by a second person – nothing is posted automatically.
 */
export function AutoPostingPage() {
  const { t } = useTranslation();
  const rules = usePostingRules();
  const accounts = useAccounts(true);
  const periods = usePeriods();
  const manage = useCan('gl.postingrule.manage');
  const prepareOk = useCan('gl.journal.create');
  const create = useCreatePostingRule();
  const deactivate = useDeactivatePostingRule();
  const prepare = usePrepareAutoEntries();
  const [f, setF] = useState({ sourceType: 'RECEIPT', variant: '', debitAccountId: '', creditAccountId: '', description: '' });
  const [periodId, setPeriodId] = useState('');
  const [result, setResult] = useState<AutoEntryResult | null>(null);
  const open = (periods.data ?? []).filter((p) => p.status === 'OPEN');
  const active = (accounts.data ?? []).filter((a) => a.status === 'ACTIVE');
  return (
    <>
      <PageHeader title={t('gl.autoTitle')}><p className="text-sm text-ink-muted">{t('gl.autoHint')}</p></PageHeader>
      {[create, deactivate, prepare].map((m, n) => m.isError && <div key={n} className="mb-3"><ErrorState error={m.error} /></div>)}
      <div className="grid gap-4 lg:grid-cols-3">
        <div className="space-y-4 lg:col-span-2">
          <Card title={t('gl.rules')}>
            {rules.isPending ? <Loading /> : rules.isError ? <ErrorState error={rules.error} /> : rules.data.length === 0 ? <EmptyState>{t('gl.noRules')}</EmptyState> : (
              <table className="w-full text-sm">
                <thead><tr className="text-left text-ink-muted"><th>{t('gl.source')}</th><th>{t('gl.variant')}</th><th>{t('gl.debitAccount')}</th>
                  <th>{t('gl.creditAccount')}</th><th>{t('gl.statusLabel')}</th><th /></tr></thead>
                <tbody>{rules.data.map((r) => (
                  <tr key={r.id} className="border-t border-line">
                    <td>{t(`gl.sourceValue.${r.sourceType}`, { defaultValue: r.sourceType })}{r.description ? <div className="text-xs text-ink-muted">{r.description}</div> : null}</td>
                    <td>{r.variant ?? t('gl.anyVariant')}</td><td className="font-mono">{r.debitAccountCode}</td><td className="font-mono">{r.creditAccountCode}</td>
                    <td>{t(`gl.ruleStatus.${r.status}`, { defaultValue: r.status })}</td>
                    <td>{manage && r.status === 'ACTIVE' && (
                      <Button type="button" onClick={() => deactivate.mutate({ id: r.id, rowVersion: r.rowVersion })} disabled={deactivate.isPending}>{t('gl.deactivate')}</Button>)}</td>
                  </tr>
                ))}</tbody>
              </table>
            )}
          </Card>
          {prepareOk && (
            <Card title={t('gl.prepareTitle')}>
              <div className="flex flex-wrap items-end gap-2">
                <label className="text-sm">{t('gl.period')}
                  <select className={`${inputCls} ml-2`} value={periodId} onChange={(e) => setPeriodId(e.target.value)}>
                    <option value="">—</option>{open.map((p) => <option key={p.id} value={p.id}>{p.periodCode}</option>)}
                  </select></label>
                <Button type="button" disabled={!periodId || prepare.isPending}
                  onClick={() => prepare.mutate({ periodId: Number(periodId) }, { onSuccess: setResult })}>{t('gl.prepare')}</Button>
              </div>
              {result && (
                <div className="mt-3 space-y-1 text-sm">
                  <p>{t('gl.prepared', { created: result.created, already: result.alreadyJournalised, period: result.periodCode })}</p>
                  {result.created > 0 && <p><Link className="text-primary underline" to={`/app/gl/entries?status=DRAFT&periodCode=${result.periodCode}`}>{t('gl.reviewDrafts')}</Link></p>}
                  {result.missingRules.map((m) => (
                    <p key={`${m.sourceType}-${m.variant}`} className="text-warning">{t('gl.missingRule', { source: t(`gl.sourceValue.${m.sourceType}`, { defaultValue: m.sourceType }),
                      variant: m.variant ?? '—', count: m.documents, amount: formatVnd(m.amount) })}</p>
                  ))}
                  {result.failures.map((x) => <p key={x.sourceNo} className="text-danger">{x.sourceNo}: {x.message}</p>)}
                </div>
              )}
            </Card>
          )}
        </div>
        {manage && (
          <Card title={t('gl.newRule')}>
            <form className="space-y-2 text-sm" onSubmit={(e) => { e.preventDefault(); create.mutate(toRuleRequest(f), { onSuccess: () => setF({ ...f, variant: '', description: '' }) }); }}>
              <label className="block">{t('gl.source')}<select className={`${inputCls} w-full`} value={f.sourceType} onChange={(e) => setF({ ...f, sourceType: e.target.value })}>
                {POSTING_SOURCES.map((s) => <option key={s} value={s}>{t(`gl.sourceValue.${s}`, { defaultValue: s })}</option>)}</select></label>
              <label className="block">{t('gl.variant')}<input className={`${inputCls} w-full`} value={f.variant} placeholder={t('gl.variantHint')}
                onChange={(e) => setF({ ...f, variant: e.target.value })} /></label>
              {(['debitAccountId', 'creditAccountId'] as const).map((k) => (
                <label key={k} className="block">{t(k === 'debitAccountId' ? 'gl.debitAccount' : 'gl.creditAccount')}
                  <select className={`${inputCls} w-full`} value={f[k]} onChange={(e) => setF({ ...f, [k]: e.target.value })}>
                    <option value="">—</option>{active.map((a) => <option key={a.id} value={a.id}>{a.accountCode} – {a.accountName}</option>)}</select></label>
              ))}
              <label className="block">{t('gl.description')}<input className={`${inputCls} w-full`} value={f.description} onChange={(e) => setF({ ...f, description: e.target.value })} /></label>
              <Button type="submit" disabled={!f.debitAccountId || !f.creditAccountId || f.debitAccountId === f.creditAccountId || create.isPending}>{t('gl.saveRule')}</Button>
              <p className="text-xs text-ink-muted">{t('gl.ruleNote')}</p>
            </form>
          </Card>
        )}
      </div>
    </>
  );
}
