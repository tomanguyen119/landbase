import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useParams } from 'react-router';
import { Button, Card, ErrorState, Loading, PageHeader } from '../../../design-system';
import { useAuthStore } from '../../../platform/auth/authStore';
import { formatDate, formatDateTime, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { journalActions, needsReason, useJournal, useJournalAction, useReverseJournal } from '../api';
import { businessToday, GlStatus, money } from './shared';
import { AiContextActions } from '../../../domain-ui/AiContextActions';

/** One journal entry: lines, two-person steps (submit → post by someone else), reversal of a posted entry. */
export function JournalDetailPage() {
  const { t } = useTranslation();
  const nav = useNavigate();
  const id = Number(useParams().id);
  const q = useJournal(id);
  const me = useAuthStore((s) => s.me?.userId);
  const canCreate = useCan('gl.journal.create');
  const canPost = useCan('gl.journal.post');
  const act = useJournalAction();
  const reverse = useReverseJournal();
  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const j = q.data;
  return (
    <>
      <PageHeader title={`${j.entryNo} · ${j.description}`} actions={
        <span className="flex gap-2">
          {journalActions(j, me, canCreate, canPost).map((a) => (
            <Button key={a} variant={a === 'post' || a === 'submit' ? 'primary' : undefined} loading={act.isPending} onClick={() => {
              const reason = needsReason(a) ? window.prompt(t('gl.reasonAsk')) ?? '' : undefined;
              if (needsReason(a) && !reason?.trim()) return;
              act.mutate({ id: j.id, action: a, rowVersion: j.rowVersion, reason });
            }}>{t(`gl.act.${a}`)}</Button>
          ))}
          {j.status === 'POSTED' && canCreate && j.sourceType !== 'REVERSAL' && !j.reversedByEntryId && (
            <Button loading={reverse.isPending} onClick={() => {
              const date = window.prompt(t('gl.reverseAsk'), businessToday());
              if (date) reverse.mutate({ id: j.id, entryDate: date }, { onSuccess: (r) => nav(`/app/gl/entries/${r.id}`) });
            }}>{t('gl.act.reverse')}</Button>
          )}
        </span>
      }>
        <span className="flex flex-wrap items-center gap-2 text-sm"><GlStatus status={j.status} t={t} />{formatDate(j.entryDate)} · {t('gl.period')} {j.periodCode}
          {j.reversalOfEntryId && <Link className="text-primary underline" to={`/app/gl/entries/${j.reversalOfEntryId}`}>{t('gl.reversalOf')}</Link>}
          {j.reversedByEntryId && <Link className="text-primary underline" to={`/app/gl/entries/${j.reversedByEntryId}`}>{t('gl.reversedBy')}</Link>}
        </span>
      </PageHeader>
      <AiContextActions entity={{ type: 'gl.JournalEntry', id, label: j.entryNo }} />
      {[act, reverse].map((m, n) => m.isError && <div key={n} className="mb-3"><ErrorState error={m.error} /></div>)}
      {j.statusReason && <p className="mb-3 text-sm text-ink-muted">{t('gl.reason')}: {j.statusReason}</p>}
      {j.status === 'SUBMITTED' && canPost && <p className="mb-3 text-xs text-ink-muted">{t('gl.postHint')}</p>}
      <Card>
        <table className="w-full text-sm">
          <thead><tr className="text-left text-ink-muted"><th>#</th><th>{t('gl.account')}</th><th>{t('gl.lineNote')}</th>
            <th className="text-right">{t('gl.debit')}</th><th className="text-right">{t('gl.credit')}</th></tr></thead>
          <tbody>
            {j.lines.map((l) => (
              <tr key={l.id} className="border-t border-line">
                <td>{l.lineNo}</td><td><span className="font-mono">{l.accountCode}</span> {l.accountName}</td><td>{l.description}</td>
                <td className="text-right tabular-nums">{money(l.debit)}</td><td className="text-right tabular-nums">{money(l.credit)}</td>
              </tr>
            ))}
          </tbody>
          <tfoot><tr className="border-t border-line font-semibold"><td colSpan={3} className="text-right">{t('gl.total')}</td>
            <td className="text-right tabular-nums">{formatVnd(j.totalDebit)}</td><td className="text-right tabular-nums">{formatVnd(j.totalCredit)}</td></tr></tfoot>
        </table>
        {j.postedAt && <p className="mt-2 text-xs text-ink-muted">{t('gl.postedAt', { at: formatDateTime(j.postedAt) })}</p>}
      </Card>
    </>
  );
}
