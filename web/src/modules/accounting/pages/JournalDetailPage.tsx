import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useParams } from 'react-router';
import { Button, Card, DatePicker, Dialog, ErrorState, Loading, PageHeader, useConfirm } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { formatDate, formatDateTime, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { LedgerTable } from '../components/LedgerTable';
import { journalActions, needsReason, useJournal, useJournalAction, useReverseJournal } from '../api';
import { businessToday, GlStatus, money } from './shared';
import { AiContextActions } from '../../../domain-ui/AiContextActions';

/** One journal entry: lines, two-person steps (submit → post by someone else), reversal of a posted entry. */
export function JournalDetailPage() {
  const { t } = useTranslation();
  const nav = useNavigate();
  const { prompt } = useConfirm();
  const id = Number(useParams().id);
  const q = useJournal(id);
  const me = useAuthStore((s) => s.me?.userId);
  const canCreate = useCan('gl.journal.create');
  const canPost = useCan('gl.journal.post');
  const act = useJournalAction();
  const reverse = useReverseJournal();
  const [reverseDate, setReverseDate] = useState<string | null>(null);
  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const j = q.data;
  return (
    <>
      <PageHeader title={`${j.entryNo} · ${j.description}`} actions={
        <>
          {journalActions(j, me, canCreate, canPost).map((a) => (
            <Button key={a} variant={a === 'post' || a === 'submit' ? 'primary' : a === 'cancel' ? 'danger' : undefined} loading={act.isPending} onClick={async () => {
              const reason = needsReason(a)
                ? await prompt({ title: t(`gl.act.${a}`), label: t('gl.reasonAsk'), confirmLabel: t(`gl.act.${a}`), cancelLabel: t('app.back'),
                  tone: a === 'cancel' ? 'danger' : 'default' }) ?? ''
                : undefined;
              if (needsReason(a) && !reason?.trim()) return;
              act.mutate({ id: j.id, action: a, rowVersion: j.rowVersion, reason });
            }}>{t(`gl.act.${a}`)}</Button>
          ))}
          {j.status === 'POSTED' && canCreate && j.sourceType !== 'REVERSAL' && !j.reversedByEntryId && (
            <Button loading={reverse.isPending} onClick={() => setReverseDate(businessToday())}>{t('gl.act.reverse')}</Button>
          )}
        </>
      }>
        <span className="flex flex-wrap items-center gap-2"><GlStatus status={j.status} t={t} /><span className="num">{formatDate(j.entryDate)}</span> · {t('gl.period')}
          <span className="num">{j.periodCode}</span>
          {j.reversalOfEntryId && <Link className="text-primary underline-offset-2 hover:underline" to={`/app/gl/entries/${j.reversalOfEntryId}`}>{t('gl.reversalOf')}</Link>}
          {j.reversedByEntryId && <Link className="text-primary underline-offset-2 hover:underline" to={`/app/gl/entries/${j.reversedByEntryId}`}>{t('gl.reversedBy')}</Link>}
        </span>
      </PageHeader>
      <AiContextActions entity={{ type: 'gl.JournalEntry', id, label: j.entryNo }} />
      {[act, reverse].map((m, n) => m.isError && <div key={n} className="mb-3"><ErrorState error={m.error} /></div>)}
      {j.statusReason && <p className="mb-3 text-sm text-ink-muted">{t('gl.reason')}: {j.statusReason}</p>}
      {j.status === 'SUBMITTED' && canPost && <p className="mb-3 rounded-md bg-info-soft px-3 py-2 text-caption text-info-fg">{t('gl.postHint')}</p>}
      <Card padding="none" footer={j.postedAt ? <p className="mr-auto text-caption text-ink-muted">{t('gl.postedAt', { at: formatDateTime(j.postedAt) })}</p> : undefined}>
        <LedgerTable caption={`${j.entryNo} · ${j.description}`} rows={j.lines} rowKey={(l) => l.id}
          columns={[
            { key: 'no', header: '#', width: '3rem', numeric: true, cell: (l) => l.lineNo },
            { key: 'account', header: t('gl.account'), cell: (l) => <><span className="num font-mono">{l.accountCode}</span> {l.accountName}</> },
            { key: 'note', header: t('gl.lineNote'), cell: (l) => l.description },
            { key: 'debit', header: t('gl.debit'), numeric: true, width: '10rem', cell: (l) => money(l.debit) },
            { key: 'credit', header: t('gl.credit'), numeric: true, width: '10rem', cell: (l) => money(l.credit) },
          ]}
          totals={[{ key: 'total', cells: { note: <span className="block text-right">{t('gl.total')}</span>, debit: formatVnd(j.totalDebit), credit: formatVnd(j.totalCredit) } }]} />
      </Card>
      {reverseDate !== null && (
        <Dialog open size="sm" title={t('gl.act.reverse')} onClose={() => setReverseDate(null)} footer={<>
          <Button variant="secondary" onClick={() => setReverseDate(null)}>{t('app.back')}</Button>
          <Button variant="primary" disabled={!reverseDate || reverse.isPending} onClick={() => {
            const date = reverseDate;
            setReverseDate(null);
            if (date) reverse.mutate({ id: j.id, entryDate: date }, { onSuccess: (r) => nav(`/app/gl/entries/${r.id}`) });
          }}>{t('gl.act.reverse')}</Button>
        </>}>
          <DatePicker label={t('gl.reverseAsk')} value={reverseDate} onChange={setReverseDate} />
        </Dialog>
      )}
    </>
  );
}
