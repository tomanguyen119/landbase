import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, Checkbox, controlCls, DataTable, EmptyState, ErrorState, FormField, Input, Loading, MonthInput, PageHeader, Select, useConfirm, useToast } from '../../../design-system';
import { monthLabel } from '../../../design-system/DateInput';
import { formatDate } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { ACCOUNT_TYPES, useAccounts, useCreateAccount, useCreatePeriod, useLockPeriod, usePeriods, type Account } from '../api';
import { businessToday, GlStatus } from './shared';

/** Chart of accounts declared by the company (no default chart) and accounting periods. */
export function AccountsPage() {
  const { t } = useTranslation();
  const { confirm } = useConfirm();
  const toast = useToast();
  const accounts = useAccounts();
  const periods = usePeriods();
  const manage = useCan('gl.account.manage');
  const periodManage = useCan('gl.period.manage');
  const lockOk = useCan('gl.period.lock');
  const create = useCreateAccount();
  const createPeriod = useCreatePeriod();
  const lock = useLockPeriod();
  const [f, setF] = useState({ accountCode: '', accountName: '', parentAccountId: '', accountType: 'ASSET', normalBalance: 'DEBIT', isPosting: true, requiresProject: false });
  const [periodCode, setPeriodCode] = useState(businessToday().slice(0, 7));
  const summaries = (accounts.data ?? []).filter((a) => !a.isPosting);
  return (
    <>
      <PageHeader title={t('gl.accountsTitle')} description={t('gl.accountsHint')} />
      {[create, createPeriod, lock].map((m, n) => m.isError && <div key={n} className="mb-3"><ErrorState error={m.error} /></div>)}
      <div className="grid gap-4 lg:grid-cols-3 xl:gap-6">
        <div className="min-w-0 space-y-4 lg:col-span-2 xl:space-y-6">
          <Card title={t('gl.accounts')} padding="none">
            <DataTable<Account> caption={t('gl.accounts')} rows={accounts.data ?? []} rowKey={(a) => a.id} loading={accounts.isPending} error={accounts.error}
              density="compact" empty={t('gl.noAccounts')} columns={[
                { key: 'code', header: t('gl.code'), cell: (a) => <span className={a.isPosting ? 'num pl-3 font-mono' : 'num font-mono font-semibold'}>{a.accountCode}</span> },
                { key: 'name', header: t('gl.name'), cell: (a) => (
                  <span className={a.isPosting ? undefined : 'font-medium'}>{a.accountName}{!a.isPosting && <span className="ml-1 text-caption text-ink-muted">({t('gl.summary')})</span>}</span>) },
                { key: 'type', header: t('gl.type'), cell: (a) => t(`gl.typeValue.${a.accountType}`, { defaultValue: a.accountType }) },
                { key: 'balance', header: t('gl.balance'), cell: (a) => t(`gl.balanceValue.${a.normalBalance}`) },
                { key: 'status', header: t('gl.statusLabel'), cell: (a) => <GlStatus status={a.status} t={t} /> },
              ]} />
          </Card>
          {manage && (
            <Card title={t('gl.newAccount')}>
              <form className="grid gap-3 sm:grid-cols-3" onSubmit={(e) => {
                e.preventDefault();
                create.mutate({ ...f, parentAccountId: f.parentAccountId ? Number(f.parentAccountId) : undefined },
                  { onSuccess: () => { setF({ ...f, accountCode: '', accountName: '' }); toast.show({ title: t('gl.accountAdded'), tone: 'success' }); } });
              }}>
                <Input label={t('gl.code')} className="num" value={f.accountCode} onChange={(e) => setF({ ...f, accountCode: e.target.value })} required />
                <Input label={t('gl.name')} className="sm:col-span-2" value={f.accountName} onChange={(e) => setF({ ...f, accountName: e.target.value })} required />
                <Select label={t('gl.parent')} value={f.parentAccountId} onChange={(e) => setF({ ...f, parentAccountId: e.target.value })} placeholder={t('gl.noParent')}
                  options={summaries.map((a) => ({ value: String(a.id), label: `${a.accountCode} – ${a.accountName}` }))} />
                <Select label={t('gl.type')} value={f.accountType} onChange={(e) => setF({ ...f, accountType: e.target.value })}
                  options={ACCOUNT_TYPES.map((x) => ({ value: x, label: t(`gl.typeValue.${x}`) }))} />
                <Select label={t('gl.balance')} value={f.normalBalance} onChange={(e) => setF({ ...f, normalBalance: e.target.value })}
                  options={['DEBIT', 'CREDIT'].map((x) => ({ value: x, label: t(`gl.balanceValue.${x}`) }))} />
                <Checkbox label={t('gl.isPosting')} checked={f.isPosting} onChange={(e) => setF({ ...f, isPosting: e.target.checked })} />
                <Checkbox label={t('gl.requiresProject')} checked={f.requiresProject} onChange={(e) => setF({ ...f, requiresProject: e.target.checked })} />
                <div className="flex items-end sm:justify-end"><Button variant="primary" type="submit" loading={create.isPending}>{t('gl.addAccount')}</Button></div>
              </form>
            </Card>
          )}
        </div>
        <Card title={t('gl.periods')}>
          {periods.isPending ? <Loading /> : periods.isError ? <ErrorState error={periods.error} /> : (
            <ul className="flex flex-col divide-y divide-line text-sm" aria-label={t('gl.periods')}>
              {periods.data.length === 0 && <li><EmptyState size="sm">{t('gl.noPeriods')}</EmptyState></li>}
              {periods.data.map((p) => (
                <li key={p.id} className="flex flex-wrap items-center gap-2 py-2 first:pt-0 last:pb-0">
                  {/* a period reads "Tháng 11/2026" with its dates underneath (ui-polish 2026-12) */}
                  <span className="min-w-0">
                    <span className="flex items-center gap-2">
                      <span className="whitespace-nowrap font-medium text-ink" title={p.periodCode}>{monthLabel(p.periodCode) || p.periodCode}</span><GlStatus status={p.status} t={t} />
                    </span>
                    <span className="num block text-caption text-ink-muted">{formatDate(p.startDate)} – {formatDate(p.endDate)}</span>
                  </span>
                  {lockOk && p.status === 'OPEN' && (
                    <Button className="ml-auto" variant="ghost" size="sm" loading={lock.isPending && lock.variables?.id === p.id} onClick={async () => {
                      if (await confirm({ title: t('gl.lockConfirm', { code: p.periodCode }), confirmLabel: t('gl.lock'), cancelLabel: t('app.back'), tone: 'danger' }))
                        lock.mutate({ id: p.id, rowVersion: p.rowVersion });
                    }}>
                      {t('gl.lock')}
                    </Button>
                  )}
                </li>
              ))}
            </ul>
          )}
          {periodManage && (
            <form className="mt-4 flex items-end gap-2 border-t border-line pt-4" onSubmit={(e) => { e.preventDefault(); createPeriod.mutate({ periodCode }); }}>
              <FormField className="flex-1" label={t('gl.period')} required>
                {(a) => <MonthInput {...a} className={`${controlCls} w-full`} value={periodCode} onChange={(e) => setPeriodCode(e.target.value)} required />}
              </FormField>
              <Button type="submit" loading={createPeriod.isPending}>{t('gl.openPeriod')}</Button>
            </form>
          )}
        </Card>
      </div>
    </>
  );
}
