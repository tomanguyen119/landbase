import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, Dialog, EmptyState, ErrorState, Loading } from '../../../design-system';
import { formatDateTime } from '../../../platform/format';
import { useAuthStore } from '../../../platform/auth/authStore';
import { useCan } from '../../../platform/permissions/useCan';
import { type Supplier, useRequestBankChange, useReviewBankChange, useSupplierBankChanges } from '../api';
import { inputCls } from './shared';

/**
 * Bank details of a supplier (ADR-096, BQ-181): a change is proposed with a reason and applies only once another person approves it (step-up);
 * whoever created the supplier's portal account cannot approve. The server enforces all of it; this only hides buttons that would fail.
 */
export function SupplierBankDialog({ supplier, onClose }: { supplier: Supplier; onClose: () => void }) {
  const { t } = useTranslation();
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
    <Dialog open title={t('pur.bank.title', { name: supplier.supplierName })} onClose={onClose}>
      <div className="flex flex-col gap-3 text-sm">
        <p>{supplier.bankAccountNoMasked
          ? t('pur.bank.current', { bank: supplier.bankName ?? '', no: supplier.bankAccountNoMasked, name: supplier.bankAccountName ?? '' })
          : t('pur.bank.none')}</p>
        {list.isPending ? <Loading /> : list.isError ? <ErrorState error={list.error} /> : list.data.length === 0 ? <EmptyState>{t('pur.bank.noChanges')}</EmptyState> : (
          <ul className="flex flex-col gap-2">
            {list.data.map((c) => (
              <li key={c.id} className="rounded border border-line p-2">
                <div className="font-medium">{c.bankName} · <span className="font-mono">{c.bankAccountNo}</span> · {c.bankAccountName}</div>
                <div className="text-xs text-ink-muted">{t(`pur.bank.status.${c.status}`)} · {formatDateTime(c.createdAt)} · {c.reason}
                  {c.reviewReason ? ` · ${c.reviewReason}` : ''}</div>
                {c.status === 'PENDING' && canApprove && c.createdBy !== me?.userId && (
                  <div className="mt-1 flex gap-2">
                    <Button variant="primary" loading={review.isPending} onClick={() => review.mutate({ id: c.id, action: 'approve' })}>{t('pur.bank.approve')}</Button>
                    <Button variant="danger" loading={review.isPending} onClick={() => {
                      const reason = window.prompt(t('pur.reasonAsk')) ?? '';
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
          <form className="grid gap-2" onSubmit={(e) => {
            e.preventDefault();
            request.mutate({ supplierId: supplier.id, ...f }, { onSuccess: () => setF(empty) });
          }}>
            {(['bankName', 'bankAccountNo', 'bankAccountName', 'reason'] as const).map((k) => (
              <input key={k} className={inputCls} required placeholder={t(`pur.bank.${k}`)} aria-label={t(`pur.bank.${k}`)} value={f[k]}
                maxLength={k === 'reason' ? 1000 : k === 'bankAccountNo' ? 60 : 200} onChange={(e) => setF({ ...f, [k]: e.target.value })} />
            ))}
            <p className="text-xs text-ink-muted">{t('pur.bank.hint')}</p>
            {request.isError && <ErrorState error={request.error} />}
            <Button variant="primary" type="submit" loading={request.isPending}>{t('pur.bank.request')}</Button>
          </form>
        )}
        <div className="flex justify-end"><Button onClick={onClose}>{t('app.close')}</Button></div>
      </div>
    </Dialog>
  );
}
