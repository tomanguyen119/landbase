import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Card, EmptyState, ErrorState, Loading, PageHeader } from '../../../design-system';
import { formatDate, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { parseMoney, useCandidates, useCashAccounts, useCashBook, useConfirmMatch, useCreateCashAccount, useIgnoreLine, useImportStatement, useStatement,
  useStatements, useUnmatchLine, type StatementImport, type StatementLine } from '../api';
import { businessToday, FinBadge, inputCls } from './shared';
import { DateInput } from '../../../design-system/DateInput';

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
      <PageHeader title={t('fin.cashTitle')}><p className="text-sm text-ink-muted">{t('fin.cashHint')}</p></PageHeader>
      <div className="grid gap-4 lg:grid-cols-3">
        <div className="space-y-4 lg:col-span-2">
          <Card title={t('fin.accounts')}>
            {accounts.isPending ? <Loading /> : accounts.isError ? <ErrorState error={accounts.error} /> : accounts.data.length === 0 ? <EmptyState>{t('fin.noAccounts')}</EmptyState> : (
              <table className="w-full text-sm">
                <thead><tr className="text-left text-ink-muted"><th>{t('fin.accountCode')}</th><th>{t('fin.accountName')}</th><th>{t('fin.kindLabel')}</th>
                  <th className="text-right">{t('fin.bookBalance')}</th><th>{t('fin.status')}</th></tr></thead>
                <tbody>{accounts.data.map((a) => (
                  <tr key={a.id} className={`cursor-pointer border-t border-line ${selected === a.id ? 'bg-surface-2' : ''}`} onClick={() => setSelected(a.id)}>
                    <td className="font-mono">{a.accountCode}</td><td>{a.accountName}{a.bankAccountNo && <div className="text-xs text-ink-muted">{a.bankName} · {a.bankAccountNo}</div>}</td>
                    <td>{t(`fin.value.${a.kind}`)}</td><td className="text-right">{formatVnd(a.balance)}</td><td><FinBadge value={a.status} t={t} /></td>
                  </tr>
                ))}</tbody>
              </table>
            )}
            <p className="mt-2 text-xs text-ink-muted">{t('fin.bookNote')}</p>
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
  const create = useCreateCashAccount();
  const empty = { accountCode: '', accountName: '', kind: 'BANK', bankName: '', bankAccountNo: '', openingBalance: '', openingDate: businessToday() };
  const [f, setF] = useState(empty);
  const set = (k: keyof typeof empty) => (e: { target: { value: string } }) => setF({ ...f, [k]: e.target.value });
  return (
    <Card title={t('fin.newAccount')}>
      <form className="space-y-2 text-sm" onSubmit={(e) => {
        e.preventDefault();
        create.mutate({ ...f, openingBalance: parseMoney(f.openingBalance), ...(f.kind === 'CASH' ? { bankName: undefined, bankAccountNo: undefined } : {}) },
          { onSuccess: () => setF(empty) });
      }}>
        {create.isError && <ErrorState error={create.error} />}
        <label className="block">{t('fin.kindLabel')}<select className={`${inputCls} w-full`} value={f.kind} onChange={set('kind')}>
          {['BANK', 'CASH'].map((k) => <option key={k} value={k}>{t(`fin.value.${k}`)}</option>)}</select></label>
        <label className="block">{t('fin.accountCode')}<input className={`${inputCls} w-full`} value={f.accountCode} onChange={set('accountCode')} /></label>
        <label className="block">{t('fin.accountName')}<input className={`${inputCls} w-full`} value={f.accountName} onChange={set('accountName')} /></label>
        {f.kind === 'BANK' && <>
          <label className="block">{t('fin.bankName')}<input className={`${inputCls} w-full`} value={f.bankName} onChange={set('bankName')} /></label>
          <label className="block">{t('fin.bankAccountNo')}<input className={`${inputCls} w-full`} value={f.bankAccountNo} onChange={set('bankAccountNo')} /></label>
        </>}
        <label className="block">{t('fin.openingBalance')}<input className={`${inputCls} w-full`} inputMode="numeric" value={f.openingBalance} onChange={set('openingBalance')} /></label>
        <label className="block">{t('fin.openingDate')}<DateInput className={`${inputCls} w-full`} value={f.openingDate} onChange={set('openingDate')} /></label>
        <Button type="submit" variant="primary" disabled={!f.accountCode || !f.accountName || create.isPending}>{t('fin.save')}</Button>
      </form>
    </Card>
  );
}

function BookCard({ id }: { id: number }) {
  const { t } = useTranslation();
  const b = useCashBook(id);
  return (
    <Card title={t('fin.book')}>
      {b.isPending ? <Loading /> : b.isError ? <ErrorState error={b.error} /> : (
        <table className="w-full text-sm">
          <thead><tr className="text-left text-ink-muted"><th>{t('fin.date')}</th><th>{t('fin.document')}</th><th className="text-right">{t('fin.in')}</th>
            <th className="text-right">{t('fin.out')}</th><th className="text-right">{t('fin.balance')}</th></tr></thead>
          <tbody>
            <tr className="border-t border-line text-ink-muted"><td>{formatDate(b.data.from)}</td><td>{t('fin.opening')}</td><td /><td />
              <td className="text-right">{formatVnd(b.data.openingBalance)}</td></tr>
            {b.data.lines.map((l, n) => (
              <tr key={n} className="border-t border-line"><td>{formatDate(l.date)}</td>
                <td>{t(`fin.kind.${l.kind}`, { defaultValue: l.kind })} <span className="font-mono">{l.documentNo}</span>{l.description && <div className="text-xs">{l.description}</div>}</td>
                <td className="text-right">{l.in ? formatVnd(l.in) : ''}</td><td className="text-right">{l.out ? formatVnd(l.out) : ''}</td>
                <td className="text-right">{formatVnd(l.balance)}</td></tr>
            ))}
            <tr className="border-t border-line font-medium"><td>{formatDate(b.data.to)}</td><td>{t('fin.closing')}</td><td className="text-right">{formatVnd(b.data.totalIn)}</td>
              <td className="text-right">{formatVnd(b.data.totalOut)}</td><td className="text-right">{formatVnd(b.data.closingBalance)}</td></tr>
          </tbody>
        </table>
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
      {manage && (
        <div className="mb-3 flex flex-wrap items-center gap-2 text-sm">
          <input type="file" accept=".csv,.xlsx" aria-label={t('fin.statementFile')} onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
          <Button type="button" variant="primary" disabled={!file || upload.isPending}
            onClick={() => file && upload.mutate({ cashAccountId, file }, { onSuccess: (r) => { setResult(r); if (r.statement) setOpen(r.statement.id); } })}>
            {t('fin.import')}</Button>
          <span className="text-xs text-ink-muted">{t('fin.importHint')}</span>
        </div>
      )}
      {upload.isError && <ErrorState error={upload.error} />}
      {result && (
        <div className="mb-3 text-sm">
          <p>{t('fin.imported', { imported: result.imported, duplicates: result.duplicates })}</p>
          {result.problems.map((p) => <p key={p.line} className="text-warning">{t('fin.problemLine', { line: p.line })}: {p.message}</p>)}
        </div>
      )}
      {statements.isPending ? <Loading /> : statements.isError ? <ErrorState error={statements.error} /> : statements.data.length === 0 ? <EmptyState>{t('fin.noStatements')}</EmptyState> : (
        <table className="w-full text-sm">
          <thead><tr className="text-left text-ink-muted"><th>{t('fin.statementNo')}</th><th>{t('fin.period')}</th><th className="text-right">{t('fin.in')}</th>
            <th className="text-right">{t('fin.out')}</th><th>{t('fin.matching')}</th></tr></thead>
          <tbody>{statements.data.map((s) => (
            <tr key={s.id} className="cursor-pointer border-t border-line" onClick={() => setOpen(s.id)}>
              <td className="font-mono">{s.statementNo}<div className="text-xs text-ink-muted">{s.fileName}</div></td>
              <td>{formatDate(s.dateFrom)} – {formatDate(s.dateTo)}</td><td className="text-right">{formatVnd(s.totalIn)}</td><td className="text-right">{formatVnd(s.totalOut)}</td>
              <td className="text-xs">{t('fin.matchCounts', { matched: s.matched, suggested: s.suggested, unmatched: s.unmatched })}</td>
            </tr>
          ))}</tbody>
        </table>
      )}
      {open !== undefined && <StatementLines id={open} manage={manage} />}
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
    <table className="mt-3 w-full text-sm">
      <thead><tr className="text-left text-ink-muted"><th>{t('fin.date')}</th><th>{t('fin.description')}</th><th className="text-right">{t('fin.amount')}</th>
        <th>{t('fin.matching')}</th><th /></tr></thead>
      <tbody>{s.data.lines.map((l) => (
        <LineRow key={l.id} line={l} manage={manage} picking={picking === l.id} onPick={() => setPicking(picking === l.id ? undefined : l.id)} />
      ))}</tbody>
    </table>
  );
}

function LineRow({ line: l, manage, picking, onPick }: { line: StatementLine; manage: boolean; picking: boolean; onPick: () => void }) {
  const { t } = useTranslation();
  const confirm = useConfirmMatch();
  const ignore = useIgnoreLine();
  const unmatch = useUnmatchLine();
  const candidates = useCandidates(picking ? l.id : undefined);
  const [reason, setReason] = useState('');
  const done = l.matchStatus === 'MATCHED' || l.matchStatus === 'IGNORED';
  return (
    <>
      <tr className="border-t border-line align-top">
        <td>{formatDate(l.txnDate)}</td>
        <td>{l.description}{l.reference && <div className="font-mono text-xs">{l.reference}</div>}</td>
        <td className={`text-right ${l.direction === 'OUT' ? 'text-danger' : 'text-success'}`}>{l.direction === 'OUT' ? '−' : '+'}{formatVnd(l.amount)}</td>
        <td><FinBadge value={l.matchStatus} t={t} />{l.documentNo && <div className="font-mono text-xs">{t(`fin.value.${l.matchedKind ?? l.suggestedKind}`)} {l.documentNo}</div>}
          {l.ignoreReason && <div className="text-xs">{l.ignoreReason}</div>}</td>
        <td className="space-x-1 whitespace-nowrap">
          {[confirm, ignore, unmatch].map((m, n) => m.isError && <ErrorState key={n} error={m.error} />)}
          {manage && l.matchStatus === 'SUGGESTED' && <Button type="button" variant="primary" disabled={confirm.isPending}
            onClick={() => confirm.mutate({ lineId: l.id })}>{t('fin.confirmMatch')}</Button>}
          {manage && !done && <Button type="button" onClick={onPick}>{t('fin.pickOther')}</Button>}
          {manage && (
            <span className="inline-flex gap-1">
              <input className={`${inputCls} w-36`} placeholder={t('fin.reasonPlaceholder')} value={reason} onChange={(e) => setReason(e.target.value)} />
              {!done && <Button type="button" disabled={reason.trim().length < 5 || ignore.isPending}
                onClick={() => ignore.mutate({ lineId: l.id, reason }, { onSuccess: () => setReason('') })}>{t('fin.ignore')}</Button>}
              {done && <Button type="button" disabled={reason.trim().length < 5 || unmatch.isPending}
                onClick={() => unmatch.mutate({ lineId: l.id, reason }, { onSuccess: () => setReason('') })}>{t('fin.unmatch')}</Button>}
            </span>
          )}
        </td>
      </tr>
      {picking && (
        <tr><td colSpan={5} className="bg-surface-2 p-2 text-xs">
          {candidates.isPending ? <Loading /> : candidates.isError ? <ErrorState error={candidates.error} /> : candidates.data.length === 0 ? t('fin.noCandidates') : (
            <ul className="space-y-1">{candidates.data.map((c) => (
              <li key={`${c.kind}-${c.id}`} className="flex items-center gap-2">
                <span className="font-mono">{t(`fin.value.${c.kind}`)} {c.documentNo}</span><span>{formatDate(c.date)}</span><span>{formatVnd(c.amount)}</span>
                <Button type="button" disabled={confirm.isPending} onClick={() => confirm.mutate({ lineId: l.id, kind: c.kind, documentId: c.id }, { onSuccess: onPick })}>
                  {t('fin.choose')}</Button>
              </li>
            ))}</ul>
          )}
        </td></tr>
      )}
    </>
  );
}
