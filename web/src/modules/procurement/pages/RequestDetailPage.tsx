import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useParams } from 'react-router';
import { Button, Card, ErrorState, Loading, PageHeader } from '../../../design-system';
import { formatDate, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { itemsTotal, requestActions, toItems, useCreateOrder, useOrders, useRequest, useRequestAction, useSuppliers, type ItemInput } from '../api';
import { businessToday, inputCls, ItemsEditor, PurStatus } from './shared';
import { ApprovalTrail } from '../../../domain-ui/ApprovalTrail';
import { DateInput } from '../../../design-system/DateInput';

/** One purchase request: items, approval state, its orders, and a new order (approved requests only, within the estimate). */
export function RequestDetailPage() {
  const { t } = useTranslation();
  const nav = useNavigate();
  const id = Number(useParams().id);
  const q = useRequest(id);
  const orders = useOrders({ requestId: id });
  const canCreate = useCan('pur.request.create');
  const canOrder = useCan('pur.order.create');
  const suppliers = useSuppliers();
  const act = useRequestAction();
  const createOrder = useCreateOrder();
  const [o, setO] = useState({ supplierId: '', orderDate: businessToday(), vatAmount: '', terms: '', termDays: '' });
  const [rows, setRows] = useState<ItemInput[] | null>(null);
  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const r = q.data;
  const orderRows = rows ?? r.lines.map((l) => ({ description: l.description, unit: l.unit, quantity: String(l.quantity), unitPrice: String(l.unitPrice), costCode: l.costCode ?? '' }));
  return (
    <>
      <PageHeader title={`${r.requestNo} · ${r.title}`} actions={
        <span className="flex gap-2">
          {requestActions(r.status, canCreate).map((a) => (
            <Button key={a} variant={a === 'submit' ? 'primary' : undefined} loading={act.isPending} onClick={() => {
              const reason = a !== 'submit' ? window.prompt(t('pur.reasonAsk')) ?? '' : undefined;
              if (a !== 'submit' && !reason?.trim()) return;
              act.mutate({ id: r.id, action: a, rowVersion: r.rowVersion, reason });
            }}>{t(`pur.act.${a}`)}</Button>
          ))}
        </span>
      }>
        <span className="flex items-center gap-2 text-sm"><PurStatus status={r.status} t={t} />{t('pur.estimate')} {formatVnd(r.estimatedAmount)} · {t('pur.ordered')} {formatVnd(r.orderedAmount)}
          {r.neededBy && <> · {t('pur.neededBy')} {formatDate(r.neededBy)}</>}</span>
      </PageHeader>
      {[act, createOrder].map((m, n) => m.isError && <div key={n} className="mb-3"><ErrorState error={m.error} /></div>)}
      {r.statusReason && <p className="mb-3 text-sm text-ink-muted">{t('pur.reason')}: {r.statusReason}</p>}
      {r.status === 'PENDING_APPROVAL' && <p className="mb-3 text-sm text-ink-muted">{t('pur.pendingHint')}</p>}
      <Card title={t('pur.items')}>
        <table className="w-full text-sm">
          <thead><tr className="text-left text-ink-muted"><th>{t('pur.item')}</th><th>{t('pur.unit')}</th><th className="text-right">{t('pur.qty')}</th>
            <th className="text-right">{t('pur.unitPrice')}</th><th className="text-right">{t('pur.amount')}</th></tr></thead>
          <tbody>{r.lines.map((l) => (
            <tr key={l.id} className="border-t border-line"><td>{l.description}</td><td>{l.unit}</td><td className="text-right">{l.quantity.toLocaleString('vi-VN')}</td>
              <td className="text-right tabular-nums">{formatVnd(l.unitPrice)}</td><td className="text-right tabular-nums">{formatVnd(l.amount)}</td></tr>
          ))}</tbody>
        </table>
      </Card>
      <Card title={t('pur.orders')} className="mt-4">
        {(orders.data?.items ?? []).length === 0 ? <p className="text-sm text-ink-muted">{t('pur.noOrders')}</p> : (
          <ul className="space-y-1 text-sm">
            {orders.data!.items.map((x) => (
              <li key={x.id} className="flex gap-2"><Link className="font-mono text-primary underline" to={`/app/pur/orders/${x.id}`}>{x.orderNo}</Link>
                {x.supplierName} · {formatVnd(x.totalAmount)} <PurStatus status={x.status} t={t} /></li>
            ))}
          </ul>
        )}
      </Card>
      {r.status === 'APPROVED' && canOrder && (
        <Card title={t('pur.newOrder')} className="mt-4">
          <form onSubmit={(e) => {
            e.preventDefault();
            createOrder.mutate({ requestId: r.id, supplierId: Number(o.supplierId), orderDate: o.orderDate, vatAmount: Number(o.vatAmount.replace(/\D/g, '')) || 0,
              terms: o.terms || undefined, paymentTermDays: o.termDays === '' ? undefined : Number(o.termDays), lines: toItems(orderRows) }, { onSuccess: (x) => nav(`/app/pur/orders/${x.id}`) });
          }}>
            <div className="mb-2 grid gap-2 sm:grid-cols-4">
              <select className={inputCls} aria-label={t('pur.supplier')} value={o.supplierId} onChange={(e) => setO({ ...o, supplierId: e.target.value })} required>
                <option value="">{t('pur.supplier')}</option>
                {(suppliers.data ?? []).filter((s) => s.status === 'ACTIVE').map((s) => <option key={s.id} value={s.id}>{s.supplierCode} – {s.supplierName}</option>)}
              </select>
              <DateInput className={inputCls} aria-label={t('pur.orderDate')} value={o.orderDate} onChange={(e) => setO({ ...o, orderDate: e.target.value })} />
              <input className={inputCls} inputMode="numeric" placeholder={t('pur.vat')} aria-label={t('pur.vat')} value={o.vatAmount} onChange={(e) => setO({ ...o, vatAmount: e.target.value })} />
              <input className={inputCls} placeholder={t('pur.terms')} aria-label={t('pur.terms')} value={o.terms} onChange={(e) => setO({ ...o, terms: e.target.value })} />
              <input className={inputCls} type="number" min={0} max={365} placeholder={t('pur.paymentTermDays')} aria-label={t('pur.paymentTermDays')}
                title={t('pur.paymentTermHint')} value={o.termDays} onChange={(e) => setO({ ...o, termDays: e.target.value })} />
            </div>
            <ItemsEditor rows={orderRows} onChange={setRows} t={t} projectId={r.projectId} />
            <p className="mt-1 text-xs text-ink-muted">{t('pur.vatHint')}</p>
            <div className="mt-2 flex items-center gap-2">
              <span className="text-sm">{t('pur.subTotal')}: <b className="tabular-nums">{formatVnd(itemsTotal(orderRows))}</b></span>
              <Button className="ml-auto" variant="primary" type="submit" loading={createOrder.isPending}>{t('pur.saveOrder')}</Button>
            </div>
          </form>
        </Card>
      )}
      <div className="mt-4"><ApprovalTrail documentType="PURCHASE_REQUEST" documentId={id} /></div>
    </>
  );
}
