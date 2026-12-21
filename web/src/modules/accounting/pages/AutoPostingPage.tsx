import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Badge, Button, Card, DataTable, ErrorState, Input, PageHeader, Select, useToast } from '../../../design-system';
import { formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { POSTING_SOURCES, customerMoneyAsRevenue, toRuleRequest, useAccounts, useCreatePostingRule, useDeactivatePostingRule, usePeriods, usePostingRules, usePrepareAutoEntries,
  type AutoEntryResult, type PostingRule } from '../api';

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
  const toast = useToast();
  const [f, setF] = useState({ sourceType: 'RECEIPT', variant: '', debitAccountId: '', creditAccountId: '', description: '', confirmRevenueAccount: false });
  const [periodId, setPeriodId] = useState('');
  const [result, setResult] = useState<AutoEntryResult | null>(null);
  const open = (periods.data ?? []).filter((p) => p.status === 'OPEN');
  const active = (accounts.data ?? []).filter((a) => a.status === 'ACTIVE');
  const typeOf = (id: string) => active.find((a) => String(a.id) === id)?.accountType;
  const asRevenue = customerMoneyAsRevenue(f.sourceType, typeOf(f.debitAccountId), typeOf(f.creditAccountId));
  return (
    <>
      <PageHeader title={t('gl.autoTitle')} description={t('gl.autoHint')} />
      {[create, deactivate, prepare].map((m, n) => m.isError && <div key={n} className="mb-3"><ErrorState error={m.error} /></div>)}
      <div className="grid gap-4 lg:grid-cols-3 xl:gap-6">
        <div className="min-w-0 space-y-4 lg:col-span-2 xl:space-y-6">
          <Card title={t('gl.rules')} padding="none">
            <DataTable<PostingRule> caption={t('gl.rules')} rows={rules.data ?? []} rowKey={(r) => r.id} loading={rules.isPending} error={rules.error}
              empty={t('gl.noRules')} columns={[
                { key: 'source', header: t('gl.source'), cell: (r) => (
                  <>{t(`gl.sourceValue.${r.sourceType}`, { defaultValue: r.sourceType })}{r.description ? <div className="text-caption text-ink-muted">{r.description}</div> : null}</>) },
                { key: 'variant', header: t('gl.variant'), cell: (r) => r.variant ?? t('gl.anyVariant') },
                { key: 'debit', header: t('gl.debitAccount'), cell: (r) => <span className="num font-mono">{r.debitAccountCode}</span> },
                { key: 'credit', header: t('gl.creditAccount'), cell: (r) => <span className="num font-mono">{r.creditAccountCode}</span> },
                { key: 'status', header: t('gl.statusLabel'), cell: (r) => (
                  <Badge size="sm" tone={r.status === 'ACTIVE' ? 'success' : 'neutral'}>{t(`gl.ruleStatus.${r.status}`, { defaultValue: r.status })}</Badge>) },
                { key: 'act', header: <span className="sr-only">{t('gl.deactivate')}</span>, cell: (r) => manage && r.status === 'ACTIVE' && (
                  <Button type="button" size="sm" onClick={() => deactivate.mutate({ id: r.id, rowVersion: r.rowVersion })} disabled={deactivate.isPending}>{t('gl.deactivate')}</Button>) },
              ]} />
          </Card>
          {prepareOk && (
            <Card title={t('gl.prepareTitle')}>
              <div className="flex flex-wrap items-end gap-2">
                <Select className="w-44" label={t('gl.period')} value={periodId} onChange={(e) => setPeriodId(e.target.value)} placeholder="—"
                  options={open.map((p) => ({ value: String(p.id), label: p.periodCode }))} />
                <Button type="button" disabled={!periodId || prepare.isPending}
                  onClick={() => prepare.mutate({ periodId: Number(periodId) }, { onSuccess: setResult })}>{t('gl.prepare')}</Button>
              </div>
              {result && (
                <div role="status" className="mt-3 space-y-1 rounded-md bg-surface-2 px-3 py-2 text-sm">
                  <p>{t('gl.prepared', { created: result.created, already: result.alreadyJournalised, period: result.periodCode })}</p>
                  {result.created > 0 && <p><Link className="font-medium text-primary underline-offset-2 hover:underline" to={`/app/gl/entries?status=DRAFT&periodCode=${result.periodCode}`}>{t('gl.reviewDrafts')}</Link></p>}
                  {result.missingRules.map((m) => (
                    <p key={`${m.sourceType}-${m.variant}`} className="text-warning-fg">{t('gl.missingRule', { source: t(`gl.sourceValue.${m.sourceType}`, { defaultValue: m.sourceType }),
                      variant: m.variant ?? '—', count: m.documents, amount: formatVnd(m.amount) })}</p>
                  ))}
                  {result.failures.map((x) => <p key={x.sourceNo} className="text-danger-fg">{x.sourceNo}: {x.message}</p>)}
                </div>
              )}
            </Card>
          )}
        </div>
        {manage && (
          <Card title={t('gl.newRule')}>
            <form className="flex flex-col gap-3" onSubmit={(e) => {
              e.preventDefault();
              create.mutate(toRuleRequest({ ...f, confirmRevenueAccount: asRevenue && f.confirmRevenueAccount }), { onSuccess: () => { setF({ ...f, variant: '', description: '', confirmRevenueAccount: false }); toast.show({ title: t('gl.ruleSaved'), tone: 'success' }); } });
            }}>
              <Select label={t('gl.source')} value={f.sourceType} onChange={(e) => setF({ ...f, sourceType: e.target.value })}
                options={POSTING_SOURCES.map((s) => ({ value: s, label: t(`gl.sourceValue.${s}`, { defaultValue: s }) }))} />
              <Input label={t('gl.variant')} value={f.variant} placeholder={t('gl.variantHint')} onChange={(e) => setF({ ...f, variant: e.target.value })} />
              {(['debitAccountId', 'creditAccountId'] as const).map((k) => (
                <Select key={k} label={t(k === 'debitAccountId' ? 'gl.debitAccount' : 'gl.creditAccount')} value={f[k]} onChange={(e) => setF({ ...f, [k]: e.target.value })}
                  placeholder="—" options={active.map((a) => ({ value: String(a.id), label: `${a.accountCode} – ${a.accountName}` }))} />
              ))}
              <Input label={t('gl.description')} value={f.description} onChange={(e) => setF({ ...f, description: e.target.value })} />
              {asRevenue && (
                <div role="alert" className="space-y-2 rounded-md border border-warning-fg/40 bg-surface-2 px-3 py-2 text-sm">
                  <p className="text-warning-fg">{t(f.sourceType === 'RECEIPT' ? 'audit06.receiptAsRevenue' : 'audit06.refundAsRevenue')}</p>
                  <label className="flex items-start gap-2">
                    <input type="checkbox" className="mt-1" checked={f.confirmRevenueAccount}
                      onChange={(e) => setF({ ...f, confirmRevenueAccount: e.target.checked })} />
                    <span>{t('audit06.confirmRevenueAccount')}</span>
                  </label>
                </div>
              )}
              <Button type="submit" disabled={!f.debitAccountId || !f.creditAccountId || f.debitAccountId === f.creditAccountId || create.isPending
                || (asRevenue && !f.confirmRevenueAccount)}>{t('gl.saveRule')}</Button>
              <p className="text-caption text-ink-muted">{t('gl.ruleNote')}</p>
            </form>
          </Card>
        )}
      </div>
    </>
  );
}
