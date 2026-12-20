import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, DataTable, DatePicker, EmptyState, ErrorState, Input, Loading, PageHeader, Select, useToast } from '../../../design-system';
import { formatDate, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { LedgerTable } from '../components/LedgerTable';
import { parseMoney, useCandidates, useCashAccounts, useCashBook, useConfirmMatch, useCreateCashAccount, useIgnoreLine, useImportStatement, useStatement,
  useStatements, useUnmatchLine, type CashAccount, type Statement, type StatementImport, type StatementLine } from '../api';
import { businessToday, FinBadge } from './shared';

/**
 * Cash books and bank accounts (ADR-097): book balance from the opening balance (receipts in, payments out), bank statements imported from a CSV /
 * XLSX file (no bank connection), the system's suggested match per line confirmed – or another document picked, or the line ignored – by a person.
 */
export function CashAccountsPage() {
  const { t } = useTranslation();
  const accounts = useCashAccounts();
  const manage = useCan('fin.cash.manage');
  const [selected, setSelected] = useState<number | undefined>();
  return (
    <>
      <PageHeader title={t('fin.cashTitle')} description={t('fin.cashHint')} />
      <div className="grid gap-4 lg:grid-cols-3 xl:gap-6">
        <div className="min-w-0 space-y-4 lg:col-span-2 xl:space-y-6">
          <Card title={t('fin.accounts')} padding="none" footer={<p className="mr-auto text-caption text-ink-muted">{t('fin.bookNote')}</p>}>
            <DataTable<CashAccount> caption={t('fin.accounts')} rows={accounts.data ?? []} rowKey={(a) => a.id} loading={accounts.isPending} error={accounts.error}
              empty={t('fin.noAccounts')} selectedKey={selected ?? null} onRowClick={(a) => setSelected(a.id)} rowLabel={(a) => `${a.accountCode} – ${a.accountName}`}
              columns={[
                { key: 'code', header: t('fin.accountCode'), cell: (a) => <span className="num font-mono">{a.accountCode}</span> },
                { key: 'name', header: t('fin.accountName'), cell: (a) => (
                  <>{a.accountName}{a.bankAccountNo && <div className="num text-caption text-ink-muted">{a.bankName} · {a.bankAccountNo}</div>}</>) },
                { key: 'kind', header: t('fin.kindLabel'), cell: (a) => t(`fin.value.${a.kind}`) },
                { key: 'balance', header: t('fin.bookBalance'), numeric: true, cell: (a) => formatVnd(a.balance) },
                { key: 'status', header: t('fin.status'), cell: (a) => <FinBadge value={a.status} t={t} /> },
              ]} />
          </Card>
          {selected !== undefined && <BookCard id={selected} />}
          {selected !== undefined && accounts.data?.find((a) => a.id === selected)?.kind === 'BANK' && <StatementsCard cashAccountId={selected} />}
        </div>
        {manage && <NewAccountCard />}
      </div>
    </>
  );
}

function NewAccountCard() {
  const { t } = useTranslation();
  const toast = useToast();
  const create = useCreateCashAccount();
  const empty = { accountCode: '', accountName: '', kind: 'BANK', bankName: '', bankAccountNo: '', openingBalance: '', openingDate: businessToday() };
  const [f, setF] = useState(empty);
  const set = (k: keyof typeof empty) => (e: { target: { value: string } }) => setF({ ...f, [k]: e.target.value });
  return (
    <Card title={t('fin.newAccount')}>
      <form className="flex flex-col gap-3" onSubmit={(e) => {
        e.preventDefault();
        create.mutate({ ...f, openingBalance: parseMoney(f.openingBalance), ...(f.kind === 'CASH' ? { bankName: undefined, bankAccountNo: undefined } : {}) },
          { onSuccess: () => { setF(empty); toast.show({ title: t('fin.accountCreated'), tone: 'success' }); } });
      }}>
        {create.isError && <ErrorState error={create.error} />}
        <Select label={t('fin.kindLabel')} value={f.kind} onChange={set('kind')} options={['BANK', 'CASH'].map((k) => ({ value: k, label: t(`fin.value.${k}`) }))} />
        <Input label={t('fin.accountCode')} value={f.accountCode} onChange={set('accountCode')} />
        <Input label={t('fin.accountName')} value={f.accountName} onChange={set('accountName')} />
        {f.kind === 'BANK' && <>
          <Input label={t('fin.bankName')} value={f.bankName} onChange={set('bankName')} />
          <Input label={t('fin.bankAccountNo')} className="num" value={f.bankAccountNo} onChange={set('bankAccountNo')} />
        </>}
        <Input label={t('fin.openingBalance')} numeric suffix="₫" inputMode="numeric" value={f.openingBalance} onChange={set('openingBalance')} />
        <DatePicker label={t('fin.openingDate')} value={f.openingDate} onChange={(v) => setF({ ...f, openingDate: v })} />
        <Button type="submit" variant="primary" disabled={!f.accountCode || !f.accountName || create.isPending}>{t('fin.save')}</Button>
      </form>
    </Card>
  );
}

function BookCard({ id }: { id: number }) {
  const { t } = useTranslation();
  const b = useCashBook(id);
  return (
    <Card title={t('fin.book')} padding={b.data ? 'none' : 'md'}>
      {b.isPending ? <Loading /> : b.isError ? <ErrorState error={b.error} /> : (
        <LedgerTable caption={t('fin.book')} rows={b.data.lines} rowKey={(_, n) => n}
          leading={[{ key: 'opening', tone: 'muted', cells: { date: formatDate(b.data.from), doc: t('fin.opening'), balance: formatVnd(b.data.openingBalance) } }]}
          totals={[{ key: 'closing', cells: { date: formatDate(b.data.to), doc: t('fin.closing'), in: formatVnd(b.data.totalIn), out: formatVnd(b.data.totalOut),
            balance: formatVnd(b.data.closingBalance) } }]}
          columns={[
            { key: 'date', header: t('fin.date'), width: '7rem', cell: (l) => <span className="num">{formatDate(l.date)}</span> },
            { key: 'doc', header: t('fin.document'), cell: (l) => (
              <>{t(`fin.kind.${l.kind}`, { defaultValue: l.kind })} <span className="num font-mono">{l.documentNo}</span>
                {l.description && <div className="text-caption text-ink-muted">{l.description}</div>}</>) },
            { key: 'in', header: t('fin.in'), numeric: true, cell: (l) => (l.in ? formatVnd(l.in) : '') },
            { key: 'out', header: t('fin.out'), numeric: true, cell: (l) => (l.out ? formatVnd(l.out) : '') },
            { key: 'balance', header: t('fin.balance'), numeric: true, cell: (l) => formatVnd(l.balance) },
          ]} />
      )}
    </Card>
  );
}

function StatementsCard({ cashAccountId }: { cashAccountId: number }) {
  const { t } = useTranslation();
  const statements = useStatements(cashAccountId);
  const manage = useCan('fin.statement.manage');
  const upload = useImportStatement();
  const [file, setFile] = useState<File | null>(null);
  const [result, setResult] = useState<StatementImport | null>(null);
  const [open, setOpen] = useState<number | undefined>();
  return (
    <Card title={t('fin.statements')}>
      <div className="flex flex-col gap-3">
        {manage && (
          <div className="flex flex-wrap items-center gap-2 rounded-md border border-dashed border-line-strong p-3 text-sm">
            <input type="file" accept=".csv,.xlsx" aria-label={t('fin.statementFile')} className="max-w-full text-sm file:mr-2 file:rounded-md file:border file:border-line-strong file:bg-surface file:px-3 file:py-1 file:text-sm file:text-ink"
              onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
            <Button type="button" variant="primary" disabled={!file || upload.isPending}
              onClick={() => file && upload.mutate({ cashAccountId, file }, { onSuccess: (r) => { setResult(r); if (r.statement) setOpen(r.statement.id); } })}>
              {t('fin.import')}</Button>
            <span className="text-caption text-ink-muted">{t('fin.importHint')}</span>
          </div>
        )}
        {upload.isError && <ErrorState error={upload.error} />}
        {result && (
          <div role="status" className="rounded-md bg-surface-2 px-3 py-2 text-sm">
            <p>{t('fin.imported', { imported: result.imported, duplicates: result.duplicates })}</p>
            {result.problems.map((p) => <p key={p.line} className="text-warning-fg">{t('fin.problemLine', { line: p.line })}: {p.message}</p>)}
          </div>
        )}
        {statements.isPending ? <Loading /> : statements.isError ? <ErrorState error={statements.error} /> : statements.data.length === 0 ? <EmptyState>{t('fin.noStatements')}</EmptyState> : (
          <div className="-mx-4 border-y border-line">
            <DataTable<Statement> caption={t('fin.statements')} rows={statements.data} rowKey={(s) => s.id} selectedKey={open ?? null} onRowClick={(s) => setOpen(s.id)}
              rowLabel={(s) => s.statementNo}
              columns={[
                { key: 'no', header: t('fin.statementNo'), cell: (s) => <><span className="num font-mono">{s.statementNo}</span><div className="text-caption text-ink-muted">{s.fileName}</div></> },
                { key: 'period', header: t('fin.period'), cell: (s) => <span className="num whitespace-nowrap">{formatDate(s.dateFrom)} – {formatDate(s.dateTo)}</span> },
                { key: 'in', header: t('fin.in'), numeric: true, cell: (s) => formatVnd(s.totalIn) },
                { key: 'out', header: t('fin.out'), numeric: true, cell: (s) => formatVnd(s.totalOut) },
                { key: 'matching', header: t('fin.matching'), className: 'text-caption', cell: (s) => t('fin.matchCounts', { matched: s.matched, suggested: s.suggested, unmatched: s.unmatched }) },
              ]} />
          </div>
        )}
        {open !== undefined && <StatementLines id={open} manage={manage} />}
      </div>
    </Card>
  );
}

function StatementLines({ id, manage }: { id: number; manage: boolean }) {
  const { t } = useTranslation();
  const s = useStatement(id);
  const [picking, setPicking] = useState<number | undefined>();
  if (s.isPending) return <Loading />;
  if (s.isError) return <ErrorState error={s.error} />;
  return (
    <div className="-mx-4 border-y border-line">
      <LedgerTable caption={`${t('fin.statementNo')} ${s.data.statementNo}`} rows={s.data.lines} rowKey={(l) => l.id}
        detail={(l) => (picking === l.id ? <Candidates line={l} onDone={() => setPicking(undefined)} /> : null)}
        columns={[
          { key: 'date', header: t('fin.date'), width: '7rem', className: 'align-top', cell: (l) => <span className="num">{formatDate(l.txnDate)}</span> },
          { key: 'desc', header: t('fin.description'), className: 'align-top', cell: (l) => (
            <>{l.description}{l.reference && <div className="num font-mono text-caption text-ink-muted">{l.reference}</div>}</>) },
          { key: 'amount', header: t('fin.amount'), numeric: true, className: 'align-top', cell: (l) => (
            <span className={l.direction === 'OUT' ? 'text-danger' : 'text-success'}>{l.direction === 'OUT' ? '−' : '+'}{formatVnd(l.amount)}</span>) },
          { key: 'match', header: t('fin.matching'), className: 'align-top', cell: (l) => (
            <><FinBadge value={l.matchStatus} t={t} />
              {l.documentNo && <div className="num font-mono text-caption">{t(`fin.value.${l.matchedKind ?? l.suggestedKind}`)} {l.documentNo}</div>}
              {l.ignoreReason && <div className="text-caption">{l.ignoreReason}</div>}</>) },
          { key: 'act', header: <span className="sr-only">{t('fin.matching')}</span>, className: 'align-top',
            cell: (l) => <LineActions line={l} manage={manage} onPick={() => setPicking(picking === l.id ? undefined : l.id)} /> },
        ]} />
    </div>
  );
}

function LineActions({ line: l, manage, onPick }: { line: StatementLine; manage: boolean; onPick: () => void }) {
  const { t } = useTranslation();
  const confirm = useConfirmMatch();
  const ignore = useIgnoreLine();
  const unmatch = useUnmatchLine();
  const [reason, setReason] = useState('');
  const done = l.matchStatus === 'MATCHED' || l.matchStatus === 'IGNORED';
  return (
    <div className="flex min-w-[16rem] flex-col gap-1.5">
      {[confirm, ignore, unmatch].map((m, n) => m.isError && <ErrorState key={n} error={m.error} />)}
      {manage && (
        <div className="flex flex-wrap gap-1.5">
          {l.matchStatus === 'SUGGESTED' && <Button type="button" size="sm" variant="primary" disabled={confirm.isPending}
            onClick={() => confirm.mutate({ lineId: l.id })}>{t('fin.confirmMatch')}</Button>}
          {!done && <Button type="button" size="sm" onClick={onPick}>{t('fin.pickOther')}</Button>}
        </div>
      )}
      {manage && (
        <div className="flex flex-wrap items-center gap-1.5">
          <Input hideLabel className="w-40" label={t('fin.reasonPlaceholder')} placeholder={t('fin.reasonPlaceholder')} value={reason} onChange={(e) => setReason(e.target.value)} />
          {!done && <Button type="button" size="sm" disabled={reason.trim().length < 5 || ignore.isPending}
            onClick={() => ignore.mutate({ lineId: l.id, reason }, { onSuccess: () => setReason('') })}>{t('fin.ignore')}</Button>}
          {done && <Button type="button" size="sm" disabled={reason.trim().length < 5 || unmatch.isPending}
            onClick={() => unmatch.mutate({ lineId: l.id, reason }, { onSuccess: () => setReason('') })}>{t('fin.unmatch')}</Button>}
        </div>
      )}
    </div>
  );
}

function Candidates({ line: l, onDone }: { line: StatementLine; onDone: () => void }) {
  const { t } = useTranslation();
  const confirm = useConfirmMatch();
  const candidates = useCandidates(l.id);
  if (candidates.isPending) return <Loading />;
  if (candidates.isError) return <ErrorState error={candidates.error} />;
  if (candidates.data.length === 0) return <>{t('fin.noCandidates')}</>;
  return (
    <ul className="flex flex-col gap-1.5">
      {confirm.isError && <li><ErrorState error={confirm.error} /></li>}
      {candidates.data.map((c) => (
        <li key={`${c.kind}-${c.id}`} className="flex flex-wrap items-center gap-3">
          <span className="num font-mono">{t(`fin.value.${c.kind}`)} {c.documentNo}</span><span className="num">{formatDate(c.date)}</span>
          <span className="num font-medium">{formatVnd(c.amount)}</span>
          <Button type="button" size="sm" disabled={confirm.isPending} onClick={() => confirm.mutate({ lineId: l.id, kind: c.kind, documentId: c.id }, { onSuccess: onDone })}>
            {t('fin.choose')}</Button>
        </li>
      ))}
    </ul>
  );
}
