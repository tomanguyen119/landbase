import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { monthLabel } from '../../../design-system/DateInput';
import { Button, Card, EmptyState, ErrorState, Loading, PageHeader, MonthInput } from '../../../design-system';
import { formatDate } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { ACCOUNT_TYPES, useAccounts, useCreateAccount, useCreatePeriod, useLockPeriod, usePeriods } from '../api';
import { businessToday, GlStatus, inputCls } from './shared';

/** Chart of accounts declared by the company (no default chart) and accounting periods. */
export function AccountsPage() {
  const { t } = useTranslation();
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
      <PageHeader title={t('gl.accountsTitle')}><p className="text-sm text-ink-muted">{t('gl.accountsHint')}</p></PageHeader>
      {[create, createPeriod, lock].map((m, n) => m.isError && <div key={n} className="mb-3"><ErrorState error={m.error} /></div>)}
      <div className="grid gap-4 lg:grid-cols-3">
        <div className="lg:col-span-2">
          <Card title={t('gl.accounts')}>
            {accounts.isPending ? <Loading /> : accounts.isError ? <ErrorState error={accounts.error} /> : accounts.data.length === 0 ? (
              <EmptyState>{t('gl.noAccounts')}</EmptyState>
            ) : (
              <table className="w-full text-sm">
                <thead><tr className="text-left text-ink-muted"><th>{t('gl.code')}</th><th>{t('gl.name')}</th><th>{t('gl.type')}</th><th>{t('gl.balance')}</th><th /></tr></thead>
                <tbody>
                  {accounts.data.map((a) => (
                    <tr key={a.id} className="border-t border-line">
                      <td className={a.isPosting ? 'pl-3 font-mono' : 'font-mono font-semibold'}>{a.accountCode}</td>
                      <td>{a.accountName}{!a.isPosting && <span className="ml-1 text-xs text-ink-muted">({t('gl.summary')})</span>}</td>
                      <td>{t(`gl.typeValue.${a.accountType}`, { defaultValue: a.accountType })}</td>
                      <td>{t(`gl.balanceValue.${a.normalBalance}`)}</td>
                      <td><GlStatus status={a.status} t={t} /></td>
                    </tr>
                  ))}
                </tbody>
              </table>
            )}
          </Card>
          {manage && (
            <Card title={t('gl.newAccount')} className="mt-4">
              <form className="grid gap-2 sm:grid-cols-3" onSubmit={(e) => {
                e.preventDefault();
                create.mutate({ ...f, parentAccountId: f.parentAccountId ? Number(f.parentAccountId) : undefined },
                  { onSuccess: () => setF({ ...f, accountCode: '', accountName: '' }) });
              }}>
                <input className={inputCls} placeholder={t('gl.code')} aria-label={t('gl.code')} value={f.accountCode} onChange={(e) => setF({ ...f, accountCode: e.target.value })} required />
                <input className={`${inputCls} sm:col-span-2`} placeholder={t('gl.name')} aria-label={t('gl.name')} value={f.accountName}
                  onChange={(e) => setF({ ...f, accountName: e.target.value })} required />
                <select className={inputCls} aria-label={t('gl.parent')} value={f.parentAccountId} onChange={(e) => setF({ ...f, parentAccountId: e.target.value })}>
                  <option value="">{t('gl.noParent')}</option>
                  {summaries.map((a) => <option key={a.id} value={a.id}>{a.accountCode} – {a.accountName}</option>)}
                </select>
                <select className={inputCls} aria-label={t('gl.type')} value={f.accountType} onChange={(e) => setF({ ...f, accountType: e.target.value })}>
                  {ACCOUNT_TYPES.map((x) => <option key={x} value={x}>{t(`gl.typeValue.${x}`)}</option>)}
                </select>
                <select className={inputCls} aria-label={t('gl.balance')} value={f.normalBalance} onChange={(e) => setF({ ...f, normalBalance: e.target.value })}>
                  {['DEBIT', 'CREDIT'].map((x) => <option key={x} value={x}>{t(`gl.balanceValue.${x}`)}</option>)}
                </select>
                <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={f.isPosting} onChange={(e) => setF({ ...f, isPosting: e.target.checked })} />{t('gl.isPosting')}</label>
                <label className="flex items-center gap-2 text-sm"><input type="checkbox" checked={f.requiresProject} onChange={(e) => setF({ ...f, requiresProject: e.target.checked })} />{t('gl.requiresProject')}</label>
                <Button variant="primary" type="submit" loading={create.isPending}>{t('gl.addAccount')}</Button>
              </form>
            </Card>
          )}
        </div>
        <Card title={t('gl.periods')}>
          {periods.isPending ? <Loading /> : periods.isError ? <ErrorState error={periods.error} /> : (
            <ul className="space-y-2 text-sm">
              {periods.data.length === 0 && <li className="text-ink-muted">{t('gl.noPeriods')}</li>}
              {periods.data.map((p) => (
                <li key={p.id} className="flex items-center gap-3">
                  <span className="min-w-0">
                    <span className="flex items-center gap-2"><span className="whitespace-nowrap font-medium text-ink">{monthLabel(p.periodCode) || p.periodCode}</span><GlStatus status={p.status} t={t} /></span>
                    <span className="block text-xs tabular-nums text-ink-muted">{formatDate(p.startDate)} – {formatDate(p.endDate)}</span>
                  </span>
                  {lockOk && p.status === 'OPEN' && (
                    <Button variant="ghost" className="ml-auto" loading={lock.isPending && lock.variables?.id === p.id} onClick={() => { if (window.confirm(t('gl.lockConfirm', { code: p.periodCode }))) lock.mutate({ id: p.id, rowVersion: p.rowVersion }); }}>
                      {t('gl.lock')}
                    </Button>
                  )}
                </li>
              ))}
            </ul>
          )}
          {periodManage && (
            <form className="mt-3 flex gap-2" onSubmit={(e) => { e.preventDefault(); createPeriod.mutate({ periodCode }); }}>
              <MonthInput className={inputCls} aria-label={t('gl.period')} value={periodCode} onChange={(e) => setPeriodCode(e.target.value)} required />
              <Button type="submit" loading={createPeriod.isPending}>{t('gl.openPeriod')}</Button>
            </form>
          )}
        </Card>
      </div>
    </>
  );
}
