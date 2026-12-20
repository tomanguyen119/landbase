import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Badge, Button, Dialog, EmptyState, ErrorState, Input, Loading, useConfirm, useToast, type Tone } from '../../../design-system';
import { formatDateTime } from '../../../platform/format';
import { useAuthStore } from '../../../platform/auth/authStore';
import { useCan } from '../../../platform/permissions/useCan';
import { type Supplier, useRequestBankChange, useReviewBankChange, useSupplierBankChanges } from '../api';

const bankTone: Record<string, Tone> = { PENDING: 'warning', APPROVED: 'success', REJECTED: 'danger' };

/**
 * Bank details of a supplier (ADR-096, BQ-181): a change is proposed with a reason and applies only once another person approves it (step-up);
 * whoever created the supplier's portal account cannot approve. The server enforces all of it; this only hides buttons that would fail.
 */
export function SupplierBankDialog({ supplier, onClose }: { supplier: Supplier; onClose: () => void }) {
  const { t } = useTranslation();
  const { prompt } = useConfirm();
  const toast = useToast();
  const me = useAuthStore((s) => s.me);
  const canRequest = useCan('pur.supplier.bank.request');
  const canApprove = useCan('pur.supplier.bank.approve');
  const list = useSupplierBankChanges(supplier.id);
  const request = useRequestBankChange();
  const review = useReviewBankChange();
  const empty = { bankName: '', bankAccountNo: '', bankAccountName: '', reason: '' };
  const [f, setF] = useState(empty);
  const pending = list.data?.some((c) => c.status === 'PENDING');
  return (
    <Dialog open title={t('pur.bank.title', { name: supplier.supplierName })} onClose={onClose} footer={<Button onClick={onClose}>{t('app.close')}</Button>}>
      <div className="flex flex-col gap-3 text-sm">
        <p className="num rounded-md bg-surface-2 px-3 py-2">{supplier.bankAccountNoMasked
          ? t('pur.bank.current', { bank: supplier.bankName ?? '', no: supplier.bankAccountNoMasked, name: supplier.bankAccountName ?? '' })
          : t('pur.bank.none')}</p>
        {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} /> : list.data.length === 0 ? <EmptyState>{t('pur.bank.noChanges')}</EmptyState> : (
          <ul className="flex flex-col gap-2">
            {list.data.map((c) => (
              <li key={c.id} className="rounded-md border border-line p-3">
                <div className="flex flex-wrap items-center justify-between gap-2">
                  <div className="font-medium">{c.bankName} · <span className="num font-mono">{c.bankAccountNo}</span> · {c.bankAccountName}</div>
                  <Badge size="sm" tone={bankTone[c.status] ?? 'neutral'}>{t(`pur.bank.status.${c.status}`)}</Badge>
                </div>
                <div className="mt-0.5 text-caption text-ink-muted"><span className="num">{formatDateTime(c.createdAt)}</span> · {c.reason}
                  {c.reviewReason ? ` · ${c.reviewReason}` : ''}</div>
                {c.status === 'PENDING' && canApprove && c.createdBy !== me?.userId && (
                  <div className="mt-2 flex gap-2">
                    <Button size="sm" variant="primary" loading={review.isPending}
                      onClick={() => review.mutate({ id: c.id, action: 'approve' }, { onSuccess: () => toast.show({ title: t('pur.bank.approved'), tone: 'success' }) })}>
                      {t('pur.bank.approve')}</Button>
                    <Button size="sm" variant="danger" loading={review.isPending} onClick={async () => {
                      const reason = await prompt({ title: t('pur.bank.reject'), label: t('pur.reasonAsk'), confirmLabel: t('pur.bank.reject'), cancelLabel: t('app.back'),
                        tone: 'danger' }) ?? '';
                      if (reason.trim()) review.mutate({ id: c.id, action: 'reject', reason });
                    }}>{t('pur.bank.reject')}</Button>
                  </div>
                )}
              </li>
            ))}
          </ul>
        )}
        {review.isError && <ErrorState error={review.error} />}
        {canRequest && !pending && (
          <form className="grid gap-3 border-t border-line pt-3" onSubmit={(e) => {
            e.preventDefault();
            request.mutate({ supplierId: supplier.id, ...f }, { onSuccess: () => { setF(empty); toast.show({ title: t('pur.bank.requested'), tone: 'success' }); } });
          }}>
            {(['bankName', 'bankAccountNo', 'bankAccountName', 'reason'] as const).map((k) => (
              <Input key={k} required label={t(`pur.bank.${k}`)} value={f[k]} className={k === 'bankAccountNo' ? 'num' : undefined}
                maxLength={k === 'reason' ? 1000 : k === 'bankAccountNo' ? 60 : 200} onChange={(e) => setF({ ...f, [k]: e.target.value })} />
            ))}
            <p className="text-caption text-ink-muted">{t('pur.bank.hint')}</p>
            {request.isError && <ErrorState error={request.error} />}
            <Button variant="primary" type="submit" loading={request.isPending}>{t('pur.bank.request')}</Button>
          </form>
        )}
      </div>
    </Dialog>
  );
}
