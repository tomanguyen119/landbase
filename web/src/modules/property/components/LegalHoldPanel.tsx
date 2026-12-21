import { ShieldAlert } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Badge, Button, Card, DataTable, Dialog, EmptyState, ErrorState, Input, Textarea, Timeline, useToast, type DataColumn } from '../../../design-system';
import type { Tone } from '../../../design-system/Badge';
import { formatDateTime } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { useLegalHoldActions, useLegalHoldDetail, useLegalHolds, type LegalHold } from '../api';

const TONE: Record<LegalHold['status'], Tone> = { DRAFT: 'neutral', PENDING_APPROVAL: 'warning', ACTIVE: 'danger', LIFTED: 'success', REJECTED: 'neutral' };

/** Who may see the panel: the legal team (manage / approve) and readers of the legal dossier. */
export function useCanSeeLegalHolds() {
  const manage = useCan('lgl.hold.manage');
  const approve = useCan('lgl.hold.approve');
  const view = useCan('lgl.document.view');
  return manage || approve || view;
}

type Ask = { hold: LegalHold; action: 'withdraw' | 'lift' | 'lift/withdraw' };

/**
 * ADR-122 (LD-014): legal holds of a unit – minimal panel on the unit page. Legal drafts and submits; a second person approves placing and
 * lifting in the approval inbox (workflow LGL_HOLD). The server enforces everything (four eyes, transitions, LEGAL_HOLD_ACTIVE elsewhere).
 */
export function LegalHoldPanel({ propertyId }: { propertyId: number }) {
  const { t } = useTranslation();
  const toast = useToast();
  const canManage = useCan('lgl.hold.manage');
  const holds = useLegalHolds(propertyId, true);
  const { create, act, remove } = useLegalHoldActions();
  const [creating, setCreating] = useState(false);
  const [form, setForm] = useState({ transactionId: '', reason: '', legalBasis: '', referenceNo: '' });
  const [ask, setAsk] = useState<Ask | null>(null);
  const [askReason, setAskReason] = useState('');
  const [openId, setOpenId] = useState<number | null>(null);
  const detail = useLegalHoldDetail(openId);
  const status = (h: LegalHold) => t(`legal.hold.statuses.${h.status}`, { defaultValue: h.status });

  const columns: DataColumn<LegalHold>[] = [
    { key: 'no', header: t('legal.hold.holdNo'), cell: (h) => (
      <button type="button" className="num text-primary underline-offset-2 hover:underline" onClick={() => setOpenId(h.id)}>{h.holdNo}</button>
    ) },
    { key: 'scope', header: t('legal.hold.scope'), cell: (h) => (h.transactionId ? `${t('legal.hold.transaction')} ${h.transactionNo ?? `#${h.transactionId}`}` : t('legal.hold.wholeUnit')) },
    { key: 'basis', header: t('legal.hold.legalBasis'), cell: (h) => <span>{h.legalBasis}{h.referenceNo ? ` · ${h.referenceNo}` : ''}</span> },
    { key: 'status', header: t('legal.hold.status'), cell: (h) => (
      <span className="flex flex-wrap items-center gap-1">
        <Badge size="sm" tone={TONE[h.status]}>{status(h)}</Badge>
        {h.liftPending && <Badge size="sm" tone="warning">{t('legal.hold.liftPending')}</Badge>}
      </span>
    ) },
    { key: 'at', header: t('legal.hold.approvedAt'), cell: (h) => <span className="num whitespace-nowrap">{h.approvedAt ? formatDateTime(h.approvedAt) : '—'}</span> },
    ...(canManage ? [{ key: 'actions', header: '', cell: (h: LegalHold) => (
      <span className="flex flex-wrap justify-end gap-1">
        {h.status === 'DRAFT' && (
          <>
            <Button size="sm" variant="primary" loading={act.isPending}
              onClick={() => act.mutate({ id: h.id, action: 'submit', rowVersion: h.rowVersion },
                { onSuccess: () => toast.show({ title: t('legal.hold.submitted'), tone: 'success' }) })}>{t('legal.hold.submit')}</Button>
            <Button size="sm" loading={remove.isPending} onClick={() => remove.mutate({ id: h.id, rowVersion: h.rowVersion })}>{t('legal.hold.delete')}</Button>
          </>
        )}
        {h.status === 'PENDING_APPROVAL' && <Button size="sm" onClick={() => { setAskReason(''); setAsk({ hold: h, action: 'withdraw' }); }}>{t('legal.hold.withdraw')}</Button>}
        {h.status === 'ACTIVE' && !h.liftPending && <Button size="sm" onClick={() => { setAskReason(''); setAsk({ hold: h, action: 'lift' }); }}>{t('legal.hold.requestLift')}</Button>}
        {h.status === 'ACTIVE' && h.liftPending && <Button size="sm" onClick={() => { setAskReason(''); setAsk({ hold: h, action: 'lift/withdraw' }); }}>{t('legal.hold.withdrawLift')}</Button>}
      </span>
    ) }] : []),
  ];

  const active = (holds.data ?? []).filter((h) => h.status === 'ACTIVE');
  return (
    <Card title={t('legal.hold.title')} actions={canManage ? <Button size="sm" icon={<ShieldAlert className="h-4 w-4" aria-hidden />}
      onClick={() => { create.reset(); setForm({ transactionId: '', reason: '', legalBasis: '', referenceNo: '' }); setCreating(true); }}>{t('legal.hold.new')}</Button> : undefined}>
      <p className="mb-3 text-caption text-ink-muted">{t('legal.hold.intro')}</p>
      {active.length > 0 && (
        <p role="status" className="mb-3 flex items-center gap-2 rounded-md border border-danger/30 bg-danger-soft px-3 py-2 text-sm text-danger-fg">
          <ShieldAlert className="h-4 w-4" aria-hidden /> {t('legal.hold.activeBanner')}: <span className="num">{active.map((h) => h.holdNo).join(', ')}</span>
        </p>
      )}
      {holds.isError ? <ErrorState error={holds.error} onRetry={() => void holds.refetch()} />
        : !holds.isPending && (holds.data ?? []).length === 0 ? <EmptyState size="sm">{t('legal.hold.none')}</EmptyState>
          : <DataTable caption={t('legal.hold.title')} columns={columns} rows={holds.data ?? []} rowKey={(h) => h.id} loading={holds.isPending} />}
      {act.isError && <ErrorState error={act.error} />}
      {remove.isError && <ErrorState error={remove.error} />}
      <p className="mt-2 text-caption text-ink-muted">{t('legal.hold.approveHint')}</p>

      <Dialog open={creating} title={t('legal.hold.new')} onClose={() => setCreating(false)}>
        <form className="flex flex-col gap-3" onSubmit={(e) => {
          e.preventDefault();
          if (!form.reason.trim() || !form.legalBasis.trim()) return;
          create.mutate({ propertyId, transactionId: form.transactionId.trim() ? Number(form.transactionId) : null, reason: form.reason.trim(),
            legalBasis: form.legalBasis.trim(), referenceNo: form.referenceNo.trim() || null },
          { onSuccess: () => { toast.show({ title: t('legal.hold.created'), tone: 'success' }); setCreating(false); } });
        }}>
          <Input label={t('legal.hold.transactionId')} inputMode="numeric" value={form.transactionId}
            onChange={(e) => setForm({ ...form, transactionId: e.target.value.replace(/\D/g, '') })} />
          <Textarea label={t('legal.hold.reason')} required rows={3} maxLength={2000} value={form.reason} onChange={(e) => setForm({ ...form, reason: e.target.value })} />
          <Textarea label={t('legal.hold.legalBasis')} required rows={2} maxLength={1000} value={form.legalBasis}
            onChange={(e) => setForm({ ...form, legalBasis: e.target.value })} />
          <Input label={t('legal.hold.referenceNo')} maxLength={100} value={form.referenceNo} onChange={(e) => setForm({ ...form, referenceNo: e.target.value })} />
          {create.isError && <ErrorState error={create.error} />}
          <div className="flex justify-end gap-2 border-t border-line pt-3">
            <Button type="button" onClick={() => setCreating(false)}>{t('app.cancel')}</Button>
            <Button type="submit" variant="primary" loading={create.isPending} disabled={!form.reason.trim() || !form.legalBasis.trim()}>{t('app.confirm')}</Button>
          </div>
        </form>
      </Dialog>

      <Dialog open={ask !== null} title={ask?.action === 'lift' ? t('legal.hold.requestLift') : ask?.action === 'withdraw' ? t('legal.hold.withdraw') : t('legal.hold.withdrawLift')}
        onClose={() => setAsk(null)}>
        <form className="flex flex-col gap-3" onSubmit={(e) => {
          e.preventDefault();
          if (!ask || !askReason.trim()) return;
          act.mutate({ id: ask.hold.id, action: ask.action, rowVersion: ask.hold.rowVersion, reason: askReason.trim() },
            { onSuccess: () => { toast.show({ title: t('legal.hold.done'), tone: 'success' }); setAsk(null); } });
        }}>
          <Textarea label={ask?.action === 'lift' ? t('legal.hold.liftReason') : t('legal.hold.withdrawReason')} required rows={3} maxLength={1000}
            value={askReason} onChange={(e) => setAskReason(e.target.value)} />
          {act.isError && <ErrorState error={act.error} />}
          <div className="flex justify-end gap-2 border-t border-line pt-3">
            <Button type="button" onClick={() => setAsk(null)}>{t('app.cancel')}</Button>
            <Button type="submit" variant="primary" loading={act.isPending} disabled={!askReason.trim()}>{t('app.confirm')}</Button>
          </div>
        </form>
      </Dialog>

      <Dialog open={openId !== null} title={detail.data ? `${t('legal.hold.title')} ${detail.data.holdNo}` : t('legal.hold.title')} onClose={() => setOpenId(null)}>
        {detail.isError ? <ErrorState error={detail.error} /> : detail.data ? (
          <div className="flex flex-col gap-3 text-sm">
            <p><span className="text-ink-muted">{t('legal.hold.reason')}: </span>{detail.data.reason}</p>
            {detail.data.liftReason && <p><span className="text-ink-muted">{t('legal.hold.liftReason')}: </span>{detail.data.liftReason}</p>}
            <Timeline label={t('legal.hold.history')} items={detail.data.history.map((e, i) => ({
              key: i,
              title: t(`legal.hold.actions.${e.action}`, { defaultValue: e.action }),
              meta: <span className="num">{formatDateTime(e.createdAt)}{e.actorUserId ? ` · #${e.actorUserId}` : ''}</span>,
              note: e.comment ?? undefined,
            }))} />
          </div>
        ) : null}
      </Dialog>
    </Card>
  );
}
