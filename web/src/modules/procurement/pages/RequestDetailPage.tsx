import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useParams } from 'react-router';
import { Button, Card, DatePicker, ErrorState, Input, Loading, PageHeader, Select, useConfirm } from '../../../design-system';
import { LedgerTable } from '../components/LedgerTable';
import { formatDate, formatNumber, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { itemsTotal, requestActions, toItems, useCreateOrder, useOrders, useRequest, useRequestAction, useSuppliers, type ItemInput } from '../api';
import { businessToday, ItemsEditor, PurStatus } from './shared';
import { ApprovalTrail } from '../../../domain-ui/ApprovalTrail';

/** One purchase request: items, approval state, its orders, and a new order (approved requests only, within the estimate). */
export function RequestDetailPage() {
  const { t } = useTranslation();
  const nav = useNavigate();
  const { prompt } = useConfirm();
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
        <>
          {requestActions(r.status, canCreate).map((a) => (
            <Button key={a} variant={a === 'submit' ? 'primary' : a === 'cancel' ? 'danger' : undefined} loading={act.isPending} onClick={async () => {
              const reason = a !== 'submit'
                ? await prompt({ title: t(`pur.act.${a}`), label: t('pur.reasonAsk'), confirmLabel: t(`pur.act.${a}`), cancelLabel: t('app.back'),
                  tone: a === 'cancel' ? 'danger' : 'default' }) ?? ''
                : undefined;
              if (a !== 'submit' && !reason?.trim()) return;
              act.mutate({ id: r.id, action: a, rowVersion: r.rowVersion, reason });
            }}>{t(`pur.act.${a}`)}</Button>
          ))}
        </>
      }>
        <span className="flex flex-wrap items-center gap-2"><PurStatus status={r.status} t={t} />{t('pur.estimate')} <span className="num text-ink">{formatVnd(r.estimatedAmount)}</span>
          · {t('pur.ordered')} <span className="num text-ink">{formatVnd(r.orderedAmount)}</span>
          {r.neededBy && <> · {t('pur.neededBy')} <span className="num">{formatDate(r.neededBy)}</span></>}</span>
      </PageHeader>
      {[act, createOrder].map((m, n) => m.isError && <div key={n} className="mb-3"><ErrorState error={m.error} /></div>)}
      {r.statusReason && <p className="mb-3 text-sm text-ink-muted">{t('pur.reason')}: {r.statusReason}</p>}
      {r.status === 'PENDING_APPROVAL' && <p className="mb-3 rounded-md bg-info-soft px-3 py-2 text-caption text-info-fg">{t('pur.pendingHint')}</p>}
      <div className="flex flex-col gap-4 xl:gap-6">
      <Card title={t('pur.items')} padding="none">
        <LedgerTable caption={t('pur.items')} rows={r.lines} rowKey={(l) => l.id}
          columns={[
            { key: 'item', header: t('pur.item'), cell: (l) => l.description },
            { key: 'unit', header: t('pur.unit'), cell: (l) => l.unit },
            { key: 'qty', header: t('pur.qty'), numeric: true, cell: (l) => formatNumber(l.quantity) },
            { key: 'price', header: t('pur.unitPrice'), numeric: true, cell: (l) => formatVnd(l.unitPrice) },
            { key: 'amount', header: t('pur.amount'), numeric: true, cell: (l) => formatVnd(l.amount) },
          ]}
          totals={[{ key: 'total', cells: { item: t('pur.estimate'), amount: formatVnd(r.estimatedAmount) } }]} />
      </Card>
      <Card title={t('pur.orders')}>
        {(orders.data?.items ?? []).length === 0 ? <p className="text-sm text-ink-muted">{t('pur.noOrders')}</p> : (
          <ul className="flex flex-col divide-y divide-line text-sm">
            {orders.data!.items.map((x) => (
              <li key={x.id} className="flex flex-wrap items-center gap-2 py-2 first:pt-0 last:pb-0">
                <Link className="num font-mono text-primary underline-offset-2 hover:underline" to={`/app/pur/orders/${x.id}`}>{x.orderNo}</Link>
                {x.supplierName} · <span className="num">{formatVnd(x.totalAmount)}</span> <PurStatus status={x.status} t={t} /></li>
            ))}
          </ul>
        )}
      </Card>
      {r.status === 'APPROVED' && canOrder && (
        <Card title={t('pur.newOrder')}>
          <form onSubmit={(e) => {
            e.preventDefault();
            createOrder.mutate({ requestId: r.id, supplierId: Number(o.supplierId), orderDate: o.orderDate, vatAmount: Number(o.vatAmount.replace(/\D/g, '')) || 0,
              terms: o.terms || undefined, paymentTermDays: o.termDays === '' ? undefined : Number(o.termDays), lines: toItems(orderRows) }, { onSuccess: (x) => nav(`/app/pur/orders/${x.id}`) });
          }}>
            <div className="mb-3 grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
              <Select label={t('pur.supplier')} value={o.supplierId} onChange={(e) => setO({ ...o, supplierId: e.target.value })} required placeholder={t('pur.supplier')}
                options={(suppliers.data ?? []).filter((s) => s.status === 'ACTIVE').map((s) => ({ value: String(s.id), label: `${s.supplierCode} – ${s.supplierName}` }))} />
              <DatePicker label={t('pur.orderDate')} value={o.orderDate} onChange={(v) => setO({ ...o, orderDate: v })} />
              <Input label={t('pur.vat')} numeric suffix="₫" inputMode="numeric" hint={t('pur.vatHint')} value={o.vatAmount} onChange={(e) => setO({ ...o, vatAmount: e.target.value })} />
              <Input label={t('pur.terms')} value={o.terms} onChange={(e) => setO({ ...o, terms: e.target.value })} />
              <Input label={t('pur.paymentTermDays')} type="number" min={0} max={365} numeric hint={t('pur.paymentTermHint')} value={o.termDays}
                onChange={(e) => setO({ ...o, termDays: e.target.value })} />
            </div>
            <div className="-mx-4 border-y border-line"><ItemsEditor rows={orderRows} onChange={setRows} t={t} projectId={r.projectId} /></div>
            <div className="mt-3 flex flex-wrap items-center gap-2">
              <span className="text-sm">{t('pur.subTotal')}: <b className="num">{formatVnd(itemsTotal(orderRows))}</b></span>
              <Button className="ml-auto" variant="primary" type="submit" loading={createOrder.isPending}>{t('pur.saveOrder')}</Button>
            </div>
          </form>
        </Card>
      )}
      <ApprovalTrail documentType="PURCHASE_REQUEST" documentId={id} />
      </div>
    </>
  );
}
