import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useSearchParams } from 'react-router';
import { Button, Card, EmptyState, ErrorState, Loading, PageHeader } from '../../../design-system';
import { formatDate, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { ENTRY_STATUSES, totals, toLines, useAccounts, useCreateJournal, useJournals, type LineInput } from '../api';
import { businessToday, GlStatus, inputCls } from './shared';
import { DateInput } from '../../../design-system/DateInput';

const emptyLine = (): LineInput => ({ accountId: '', debit: '', credit: '', description: '' });

/** Journal entries: list and a manual entry form (Nợ / Có per line, saved as a draft). */
export function JournalsPage() {
  const { t } = useTranslation();
  const nav = useNavigate();
  const [params] = useSearchParams();
  const [status, setStatus] = useState(params.get('status') ?? '');
  const [q, setQ] = useState('');
  const list = useJournals({ status: status || undefined, q: q || undefined });
  const canCreate = useCan('gl.journal.create');
  const accounts = useAccounts(true);
  const create = useCreateJournal();
  const [form, setForm] = useState({ entryDate: businessToday(), description: '' });
  const [lines, setLines] = useState<LineInput[]>([emptyLine(), emptyLine()]);
  const sum = totals(lines);
  const setLine = (i: number, p: Partial<LineInput>) => setLines(lines.map((l, n) => (n === i ? { ...l, ...p } : l)));
  return (
    <>
      <PageHeader title={t('gl.journalsTitle')}>
        <Link className="text-sm text-primary underline" to="/app/gl/trial-balance">{t('gl.trialBalance')}</Link>
      </PageHeader>
      <div className="mb-3 flex flex-wrap gap-2">
        <select className={inputCls} aria-label={t('gl.statusLabel')} value={status} onChange={(e) => setStatus(e.target.value)}>
          <option value="">{t('gl.allStatuses')}</option>
          {ENTRY_STATUSES.map((s) => <option key={s} value={s}>{t(`gl.status.${s}`)}</option>)}
        </select>
        <input className={inputCls} placeholder={t('gl.search')} aria-label={t('gl.search')} value={q} onChange={(e) => setQ(e.target.value)} />
      </div>
      <Card>
        {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} /> : list.data.items.length === 0 ? <EmptyState>{t('gl.noEntries')}</EmptyState> : (
          <table className="w-full text-sm">
            <thead><tr className="text-left text-ink-muted"><th>{t('gl.entryNo')}</th><th>{t('gl.date')}</th><th>{t('gl.description')}</th>
              <th className="text-right">{t('gl.amount')}</th><th /></tr></thead>
            <tbody>
              {list.data.items.map((j) => (
                <tr key={j.id} className="border-t border-line">
                  <td><Link className="font-mono text-primary underline" to={`/app/gl/entries/${j.id}`}>{j.entryNo}</Link></td>
                  <td>{formatDate(j.entryDate)}</td><td>{j.description}{j.sourceType === 'REVERSAL' && <span className="ml-1 text-xs text-ink-muted">({t('gl.reversal')})</span>}
                    {j.sourceNo && <span className="ml-1 text-xs text-ink-muted">({t(`gl.sourceValue.${j.sourceType}`, { defaultValue: j.sourceType })} {j.sourceNo})</span>}</td>
                  <td className="text-right tabular-nums">{formatVnd(j.totalDebit)}</td><td><GlStatus status={j.status} t={t} /></td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </Card>
      {canCreate && (
        <Card title={t('gl.newEntry')} className="mt-4">
          {create.isError && <div className="mb-2"><ErrorState error={create.error} /></div>}
          <form onSubmit={(e) => {
            e.preventDefault();
            create.mutate({ ...form, lines: toLines(lines) }, { onSuccess: (j) => nav(`/app/gl/entries/${j.id}`) });
          }}>
            <div className="mb-2 flex flex-wrap gap-2">
              <DateInput className={inputCls} aria-label={t('gl.date')} value={form.entryDate} onChange={(e) => setForm({ ...form, entryDate: e.target.value })} required />
              <input className={`${inputCls} flex-1`} placeholder={t('gl.description')} aria-label={t('gl.description')} value={form.description}
                onChange={(e) => setForm({ ...form, description: e.target.value })} required maxLength={1000} />
            </div>
            <table className="w-full text-sm">
              <thead><tr className="text-left text-ink-muted"><th>{t('gl.account')}</th><th>{t('gl.debit')}</th><th>{t('gl.credit')}</th><th>{t('gl.lineNote')}</th></tr></thead>
              <tbody>
                {lines.map((l, i) => (
                  <tr key={i}>
                    <td><select className={`${inputCls} w-full`} aria-label={t('gl.account')} value={l.accountId}
                      onChange={(e) => setLine(i, { accountId: e.target.value ? Number(e.target.value) : '' })}>
                      <option value="">—</option>
                      {(accounts.data ?? []).map((a) => <option key={a.id} value={a.id}>{a.accountCode} – {a.accountName}</option>)}
                    </select></td>
                    <td><input className={`${inputCls} w-32 text-right`} inputMode="numeric" aria-label={t('gl.debit')} value={l.debit} onChange={(e) => setLine(i, { debit: e.target.value, credit: '' })} /></td>
                    <td><input className={`${inputCls} w-32 text-right`} inputMode="numeric" aria-label={t('gl.credit')} value={l.credit} onChange={(e) => setLine(i, { credit: e.target.value, debit: '' })} /></td>
                    <td><input className={`${inputCls} w-full`} aria-label={t('gl.lineNote')} value={l.description} onChange={(e) => setLine(i, { description: e.target.value })} /></td>
                  </tr>
                ))}
              </tbody>
              <tfoot><tr className="font-semibold"><td className="text-right">{t('gl.total')}</td><td className="text-right tabular-nums">{formatVnd(sum.debit)}</td>
                <td className="text-right tabular-nums">{formatVnd(sum.credit)}</td>
                <td className={sum.balanced ? 'text-success' : 'text-warning'}>{sum.balanced ? t('gl.balanced') : t('gl.unbalanced')}</td></tr></tfoot>
            </table>
            <div className="mt-2 flex gap-2">
              <Button type="button" onClick={() => setLines([...lines, emptyLine()])}>{t('gl.addLine')}</Button>
              <Button variant="primary" type="submit" loading={create.isPending}>{t('gl.saveDraft')}</Button>
            </div>
          </form>
        </Card>
      )}
    </>
  );
}
