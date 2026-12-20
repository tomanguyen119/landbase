import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useSearchParams } from 'react-router';
import { Button, Card, DataTable, DatePicker, ErrorState, FilterBar, Input, PageHeader, Select } from '../../../design-system';
import { formatDate, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { LedgerTable } from '../components/LedgerTable';
import { ENTRY_STATUSES, totals, toLines, useAccounts, useCreateJournal, useJournals, type Journal, type LineInput } from '../api';
import { businessToday, GlStatus } from './shared';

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
  const accountOptions = (accounts.data ?? []).map((a) => ({ value: String(a.id), label: `${a.accountCode} – ${a.accountName}` }));
  return (
    <>
      <PageHeader title={t('gl.journalsTitle')} description={t('gl.journalsHint')}
        actions={<Link className="rounded-sm text-sm font-medium text-primary underline-offset-2 hover:underline focus-ring" to="/app/gl/trial-balance">{t('gl.trialBalance')}</Link>} />
      <Card padding="none">
        <FilterBar className="border-b border-line p-3" search={q} onSearch={setQ} searchLabel={t('gl.search')} resultCount={list.data?.total}
          active={status ? [{ key: 'status', label: t(`gl.status.${status}`), onRemove: () => setStatus('') }] : []}>
          <Select hideLabel label={t('gl.statusLabel')} className="w-44" value={status} onChange={(e) => setStatus(e.target.value)} placeholder={t('gl.allStatuses')}
            options={ENTRY_STATUSES.map((s) => ({ value: s, label: t(`gl.status.${s}`) }))} />
        </FilterBar>
        <DataTable<Journal> caption={t('gl.journalsTitle')} rows={list.data?.items ?? []} rowKey={(j) => j.id} loading={list.isPending} error={list.error}
          empty={t('gl.noEntries')} onRowClick={(j) => nav(`/app/gl/entries/${j.id}`)} rowLabel={(j) => `${j.entryNo} – ${j.description}`}
          columns={[
            { key: 'no', header: t('gl.entryNo'), cell: (j) => <Link className="num font-mono text-primary underline-offset-2 hover:underline" to={`/app/gl/entries/${j.id}`}>{j.entryNo}</Link> },
            { key: 'date', header: t('gl.date'), cell: (j) => <span className="num">{formatDate(j.entryDate)}</span> },
            { key: 'desc', header: t('gl.description'), cell: (j) => (
              <>{j.description}{j.sourceType === 'REVERSAL' && <span className="ml-1 text-caption text-ink-muted">({t('gl.reversal')})</span>}
                {j.sourceNo && <span className="ml-1 text-caption text-ink-muted">({t(`gl.sourceValue.${j.sourceType}`, { defaultValue: j.sourceType })} {j.sourceNo})</span>}</>) },
            { key: 'amount', header: t('gl.amount'), numeric: true, cell: (j) => formatVnd(j.totalDebit) },
            { key: 'status', header: t('gl.statusLabel'), cell: (j) => <GlStatus status={j.status} t={t} /> },
          ]} />
      </Card>
      {canCreate && (
        <Card title={t('gl.newEntry')} className="mt-4 xl:mt-6">
          {create.isError && <div className="mb-3"><ErrorState error={create.error} /></div>}
          <form onSubmit={(e) => {
            e.preventDefault();
            create.mutate({ ...form, lines: toLines(lines) }, { onSuccess: (j) => nav(`/app/gl/entries/${j.id}`) });
          }}>
            <div className="mb-3 grid gap-3 sm:grid-cols-[12rem_1fr]">
              <DatePicker label={t('gl.date')} value={form.entryDate} onChange={(v) => setForm({ ...form, entryDate: v })} required />
              <Input label={t('gl.description')} value={form.description} onChange={(e) => setForm({ ...form, description: e.target.value })} required maxLength={1000} />
            </div>
            <div className="-mx-4 border-y border-line">
              <LedgerTable caption={t('gl.newEntry')} rows={lines} rowKey={(_, i) => i}
                columns={[
                  { key: 'account', header: t('gl.account'), cell: (l, i) => (
                    <Select hideLabel className="min-w-48" label={t('gl.account')} value={l.accountId === '' ? '' : String(l.accountId)} placeholder="—" options={accountOptions}
                      onChange={(e) => setLine(i, { accountId: e.target.value ? Number(e.target.value) : '' })} />) },
                  { key: 'debit', header: t('gl.debit'), numeric: true, width: '10rem', cell: (l, i) => (
                    <Input hideLabel numeric className="w-36" inputMode="numeric" label={t('gl.debit')} value={l.debit} onChange={(e) => setLine(i, { debit: e.target.value, credit: '' })} />) },
                  { key: 'credit', header: t('gl.credit'), numeric: true, width: '10rem', cell: (l, i) => (
                    <Input hideLabel numeric className="w-36" inputMode="numeric" label={t('gl.credit')} value={l.credit} onChange={(e) => setLine(i, { credit: e.target.value, debit: '' })} />) },
                  { key: 'note', header: t('gl.lineNote'), cell: (l, i) => (
                    <Input hideLabel className="min-w-40" label={t('gl.lineNote')} value={l.description} onChange={(e) => setLine(i, { description: e.target.value })} />) },
                ]}
                totals={[{ key: 'sum', cells: {
                  account: <span className="block text-right">{t('gl.total')}</span>,
                  debit: <span className="pr-3">{formatVnd(sum.debit)}</span>, credit: <span className="pr-3">{formatVnd(sum.credit)}</span>,
                  note: <span className={sum.balanced ? 'text-success' : 'text-warning'}>{sum.balanced ? t('gl.balanced') : t('gl.unbalanced')}</span>,
                } }]} />
            </div>
            <div className="mt-3 flex flex-wrap gap-2">
              <Button type="button" onClick={() => setLines([...lines, emptyLine()])}>{t('gl.addLine')}</Button>
              <Button variant="primary" type="submit" loading={create.isPending}>{t('gl.saveDraft')}</Button>
            </div>
          </form>
        </Card>
      )}
    </>
  );
}
