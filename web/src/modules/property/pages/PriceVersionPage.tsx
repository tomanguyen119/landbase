import { Calculator, Pencil, Plus, Rocket, Send, Trash2 } from 'lucide-react';
import { useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import {
  Badge, Button, Card, Checkbox, DataTable, Dialog, EmptyState, ErrorState, IconButton, Input, Loading, PageHeader, Skeleton, Textarea, controlCls, cx,
  useConfirm, useToast, type DataColumn,
} from '../../../design-system';
import { StatusBadge } from '../../../domain-ui/StatusBadge';
import { formatArea, formatDateTime, formatNumber, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import {
  useDeletePriceLine,
  usePriceLines,
  usePriceList,
  usePriceVersion,
  useProperties,
  useRecalculatePrices,
  useReleaseProperties,
  useSubmitPriceVersion,
  useUpdatePriceVersion,
  useUpsertPriceLines,
  type PriceLine,
  type PriceVersion,
  usePropertyTypeName,
} from '../api';
import { fromLocalInput, toLocalInput, versionTone } from './PriceListsPage';

const UNSOLD = ['NOT_RELEASED', 'READY_FOR_SALE', 'AVAILABLE', 'LOCKED', 'SUSPENDED'];
/** Plain digits (an optional "." decimal point); spaces and "," group separators are ignored. */
const parseMoney = (s: string) => {
  const n = Number(s.replace(/[\s,]/g, ''));
  return s.trim() === '' || !Number.isFinite(n) ? null : n;
};

function AddLinesDialog({ v, subdivisionId, existing, onClose }: { v: PriceVersion; subdivisionId: number | null; existing: Set<number>; onClose: () => void }) {
  const { t } = useTranslation();
  const typeName = usePropertyTypeName();
  const q = useProperties({ projectId: v.projectId, subdivisionId: subdivisionId ?? undefined, pageSize: 500 });
  const m = useUpsertPriceLines();
  const toast = useToast();
  const candidates = (q.data?.items ?? []).filter((p) => !existing.has(p.id) && UNSOLD.includes(p.statuses.sales));
  const [picked, setPicked] = useState<Set<number>>(new Set());
  const [unitPrice, setUnitPrice] = useState('');
  const [lumpSum, setLumpSum] = useState('');
  const toggle = (id: number) => setPicked((s) => (s.has(id) ? new Set([...s].filter((x) => x !== id)) : new Set([...s, id])));
  const invalid = picked.size === 0 || (parseMoney(unitPrice) === null && parseMoney(lumpSum) === null);

  return (
    <Dialog open size="lg" title={t('price.addLines')} onClose={onClose}>
      <form
        className="flex flex-col gap-3"
        onSubmit={(e) => {
          e.preventDefault();
          if (invalid) return;
          const lines = [...picked].map((id) => {
            const p = q.data!.items.find((x) => x.id === id)!;
            const lump = p.priceAreaBasis === 'LUMPSUM';
            return { propertyId: id, unitPriceExVat: lump ? null : parseMoney(unitPrice), priceExVat: lump ? parseMoney(lumpSum) : null, landValueDeductible: null, note: null };
          });
          m.mutate({ vid: v.id, lines }, { onSuccess: () => { toast.show({ title: t('price.linesAdded'), tone: 'success' }); onClose(); } });
        }}
      >
        {q.isPending ? (
          <Loading />
        ) : q.isError ? (
          <ErrorState error={q.error} />
        ) : candidates.length === 0 ? (
          <EmptyState>{t('price.noCandidates')}</EmptyState>
        ) : (
          <div className="max-h-64 overflow-y-auto rounded-md border border-line scrollbar-thin">
            <div className="sticky top-0 z-[1] border-b border-line bg-surface-elevated px-3 py-2">
              <Checkbox
                label={<span className="font-medium">{t('price.selectAll', { count: candidates.length })}</span>}
                checked={picked.size === candidates.length}
                indeterminate={picked.size > 0 && picked.size < candidates.length}
                onChange={(e) => setPicked(e.target.checked ? new Set(candidates.map((c) => c.id)) : new Set())}
              />
            </div>
            <ul className="divide-y divide-line">
              {candidates.map((p) => (
                <li key={p.id} className="px-3 py-1.5 hover:bg-surface-2">
                  <Checkbox
                    checked={picked.has(p.id)}
                    onChange={() => toggle(p.id)}
                    label={<span className="num font-mono text-caption">{p.propertyCode}</span>}
                    description={`${typeName(p.propertyTypeCode)} · ${p.priceAreaBasis} · ${formatArea(p.netAreaM2 ?? p.landAreaM2 ?? p.grossAreaM2)}`}
                  />
                </li>
              ))}
            </ul>
          </div>
        )}
        <div className="grid gap-3 sm:grid-cols-2">
          <Input label={t('price.unitPriceExVat')} inputMode="numeric" numeric value={unitPrice} onChange={(e) => setUnitPrice(e.target.value)} />
          <Input label={t('price.lumpSumExVat')} inputMode="numeric" numeric value={lumpSum} onChange={(e) => setLumpSum(e.target.value)} />
        </div>
        <p className="text-caption text-ink-muted">{t('price.addLinesHint')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2 border-t border-line pt-3">
          <Button type="button" onClick={onClose}>
            {t('app.cancel')}
          </Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={invalid}>
            {t('app.save')}
          </Button>
        </div>
      </form>
    </Dialog>
  );
}

function VersionHeaderForm({ v, onClose }: { v: PriceVersion; onClose: () => void }) {
  const { t } = useTranslation();
  const m = useUpdatePriceVersion();
  const toast = useToast();
  const [from, setFrom] = useState(toLocalInput(v.effectiveFrom));
  const [note, setNote] = useState(v.pricingNote ?? '');
  return (
    <Dialog open title={t('price.editVersion')} onClose={onClose}>
      <form
        className="flex flex-col gap-3"
        onSubmit={(e) => {
          e.preventDefault();
          m.mutate({ vid: v.id, effectiveFrom: fromLocalInput(from), pricingNote: note.trim() || null, rowVersion: v.rowVersion }, {
            onSuccess: () => { toast.show({ title: t('price.saved'), tone: 'success' }); onClose(); },
          });
        }}
      >
        <Input label={t('price.effectiveFrom')} type="datetime-local" required value={from} onChange={(e) => setFrom(e.target.value)} />
        <Textarea label={t('price.note')} rows={2} maxLength={1000} value={note} onChange={(e) => setNote(e.target.value)} />
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2 border-t border-line pt-3">
          <Button type="button" onClick={onClose}>
            {t('app.cancel')}
          </Button>
          <Button type="submit" variant="primary" loading={m.isPending}>
            {t('app.save')}
          </Button>
        </div>
      </form>
    </Dialog>
  );
}

function ReleaseDialog({ ids, onClose }: { ids: number[]; onClose: () => void }) {
  const { t } = useTranslation();
  const m = useReleaseProperties();
  const toast = useToast();
  const [reason, setReason] = useState('');
  return (
    <Dialog open title={t('price.release')} onClose={onClose}>
      <form
        className="flex flex-col gap-3"
        onSubmit={(e) => {
          e.preventDefault();
          if (!reason.trim()) return;
          m.mutate({ propertyIds: ids, reason: reason.trim() }, {
            onSuccess: () => { toast.show({ title: t('price.released', { count: ids.length }), tone: 'success' }); onClose(); },
          });
        }}
      >
        <p className="text-sm">{t('price.releaseConfirm', { count: ids.length })}</p>
        <Textarea label={t('property.reason')} required rows={2} maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} />
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2 border-t border-line pt-3">
          <Button type="button" onClick={onClose}>
            {t('app.cancel')}
          </Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={!reason.trim()}>
            {t('app.confirm')}
          </Button>
        </div>
      </form>
    </Dialog>
  );
}

function LinesTable({ v, lines, editable }: { v: PriceVersion; lines: PriceLine[]; editable: boolean }) {
  const { t } = useTranslation();
  const toast = useToast();
  const { confirm } = useConfirm();
  const [draft, setDraft] = useState<Record<number, string>>({});
  const upsert = useUpsertPriceLines();
  const del = useDeletePriceLine();
  const changed = Object.entries(draft).filter(([id, s]) => {
    const l = lines.find((x) => x.propertyId === Number(id));
    const cur = l ? (l.priceAreaBasis === 'LUMPSUM' ? l.priceExVat : l.unitPriceExVat) : null;
    return parseMoney(s) !== null && parseMoney(s) !== cur;
  });
  const remove = async (l: PriceLine) => {
    const ok = await confirm({ title: t('price.removeLineConfirm', { code: l.propertyCode }), message: t('price.removeLineMessage'),
      confirmLabel: t('price.removeLine'), tone: 'danger' });
    if (ok) del.mutate({ vid: v.id, propertyId: l.propertyId });
  };

  const columns: DataColumn<PriceLine>[] = [
    {
      key: 'code', header: t('property.code'), value: (l) => l.propertyCode, sortable: true,
      cell: (l) => <Link className="num font-mono text-caption font-medium text-link hover:underline" to={`/app/properties/${l.propertyId}`}>{l.propertyCode}</Link>,
    },
    { key: 'basis', header: t('price.basis'), cell: (l) => t(`property.bases.${l.priceAreaBasis}`, { defaultValue: l.priceAreaBasis }) },
    { key: 'area', header: t('price.area'), numeric: true, value: (l) => l.area, sortable: true, cell: (l) => formatArea(l.area) },
    {
      key: 'unit', header: t('price.unitPriceExVat'), numeric: true,
      cell: (l) => {
        const lump = l.priceAreaBasis === 'LUMPSUM';
        const input = lump ? l.priceExVat : l.unitPriceExVat;
        if (editable) return (
          <input
            className={cx(controlCls, 'num ml-auto w-36 py-1 text-right')}
            aria-label={`${t(lump ? 'price.lumpSumExVat' : 'price.unitPriceExVat')} ${l.propertyCode}`}
            inputMode="numeric"
            value={draft[l.propertyId] ?? (input === null ? '' : String(input))}
            onChange={(e) => setDraft({ ...draft, [l.propertyId]: e.target.value })}
          />
        );
        return lump ? '—' : formatVnd(l.unitPriceExVat);
      },
    },
    { key: 'priceExVat', header: t('price.priceExVat'), numeric: true, value: (l) => l.priceExVat, sortable: true, cell: (l) => formatVnd(l.priceExVat) },
    { key: 'vat', header: t('price.vat'), numeric: true, cell: (l) => formatVnd(l.vatAmount) },
    { key: 'maintenance', header: t('price.maintenance'), numeric: true, cell: (l) => formatVnd(l.maintenanceFee) },
    { key: 'total', header: t('price.totalPrice'), numeric: true, value: (l) => l.totalPrice, sortable: true, cell: (l) => <span className="font-semibold">{formatVnd(l.totalPrice)}</span> },
    { key: 'sales', header: t('price.salesStatus'), cell: (l) => <StatusBadge dimension="SALES" code={l.salesStatus} /> },
    ...(editable ? [{
      key: 'remove', header: <span className="sr-only">{t('price.removeLine')}</span>, align: 'right' as const, width: '3.5rem',
      cell: (l: PriceLine) => (
        <IconButton size="sm" variant="ghost" label={`${t('price.removeLine')} ${l.propertyCode}`}
          disabled={del.isPending && del.variables?.propertyId === l.propertyId} icon={<Trash2 />} onClick={() => void remove(l)} />
      ),
    }] : []),
  ];

  return (
    <>
      {editable && changed.length > 0 && (
        <div className="flex flex-wrap items-center justify-end gap-2 border-b border-line bg-primary-soft/50 px-3 py-2">
          <span className="text-sm text-ink">{t('price.unsaved', { count: changed.length })}</span>
          <Button size="sm" onClick={() => setDraft({})}>{t('app.cancel')}</Button>
          <Button
            size="sm"
            variant="primary"
            loading={upsert.isPending}
            onClick={() =>
              upsert.mutate(
                {
                  vid: v.id,
                  lines: changed.map(([id, s]) => {
                    const l = lines.find((x) => x.propertyId === Number(id))!;
                    const lump = l.priceAreaBasis === 'LUMPSUM';
                    return {
                      propertyId: l.propertyId,
                      unitPriceExVat: lump ? null : parseMoney(s),
                      priceExVat: lump ? parseMoney(s) : null,
                      landValueDeductible: l.landValueDeductible || null,
                      note: l.note,
                    };
                  }),
                },
                { onSuccess: () => { setDraft({}); toast.show({ title: t('price.saved'), tone: 'success' }); } },
              )
            }
          >
            {t('app.save')}
          </Button>
        </div>
      )}
      {upsert.isError && <div className="p-3"><ErrorState error={upsert.error} /></div>}
      {del.isError && <div className="p-3"><ErrorState error={del.error} /></div>}
      <DataTable caption={t('price.linesCaption')} columns={columns} rows={lines} rowKey={(l) => l.id} density="compact" maxHeight="70vh" />
    </>
  );
}

function Figure({ label, value, strong }: { label: string; value: string; strong?: boolean }) {
  return (
    <div className="min-w-0">
      <dt className="truncate text-caption text-ink-muted">{label}</dt>
      <dd className={cx('num truncate', strong ? 'text-title-sm text-ink' : 'text-body text-ink')}>{value}</dd>
    </div>
  );
}

/** One price list version: lines priced by the server from approved rules; DRAFT is edited, then submitted to workflow PRICE_LIST. */
export function PriceVersionPage() {
  const { t } = useTranslation();
  const toast = useToast();
  const vid = Number(useParams().vid);
  const vq = usePriceVersion(vid);
  const lq = usePriceLines(vid);
  const list = usePriceList(vq.data?.priceListId ?? null);
  const canManage = useCan('prop.pricelist.manage');
  const canRelease = useCan('prop.property.release');
  const recalc = useRecalculatePrices();
  const submit = useSubmitPriceVersion();
  const [adding, setAdding] = useState(false);
  const [editing, setEditing] = useState(false);
  const [releasing, setReleasing] = useState(false);
  const existing = useMemo(() => new Set((lq.data ?? []).map((l) => l.propertyId)), [lq.data]);

  if (vq.isPending) return <Loading />;
  if (vq.isError) return <ErrorState error={vq.error} onRetry={() => void vq.refetch()} />;
  const v = vq.data;
  const draft = v.status === 'DRAFT';
  const editable = draft && canManage;
  const releasable = v.status === 'ACTIVE' ? (lq.data ?? []).filter((l) => l.salesStatus === 'READY_FOR_SALE').map((l) => l.propertyId) : [];
  let rules: Record<string, unknown> | null = null;
  try {
    rules = v.ruleVersionsJson ? (JSON.parse(v.ruleVersionsJson) as Record<string, unknown>) : null;
  } catch {
    rules = null;
  }
  const masked = (n: number | null) => (v.masked ? '•••' : formatVnd(n));

  return (
    <>
      <PageHeader
        eyebrow={t('price.lists')}
        title={<span className="num">{`${list.data?.priceListCode ?? ''} · v${v.versionNo}`}</span>}
        actions={
          <>
            {editable && (
              <>
                <Button icon={<Pencil className="h-4 w-4" aria-hidden />} onClick={() => setEditing(true)}>{t('price.editVersion')}</Button>
                <Button icon={<Plus className="h-4 w-4" aria-hidden />} onClick={() => setAdding(true)}>{t('price.addLines')}</Button>
                <Button icon={<Calculator className="h-4 w-4" aria-hidden />} loading={recalc.isPending}
                  onClick={() => recalc.mutate(v.id, { onSuccess: () => toast.show({ title: t('price.recalculated'), tone: 'success' }) })}>
                  {t('price.recalculate')}
                </Button>
                <Button variant="primary" icon={<Send className="h-4 w-4" aria-hidden />} loading={submit.isPending} disabled={v.lineCount === 0}
                  onClick={() => submit.mutate({ vid: v.id, rowVersion: v.rowVersion }, { onSuccess: () => toast.show({ title: t('price.submitted'), tone: 'success' }) })}>
                  {t('price.submit')}
                </Button>
              </>
            )}
            {canRelease && releasable.length > 0 && (
              <Button variant="primary" icon={<Rocket className="h-4 w-4" aria-hidden />} onClick={() => setReleasing(true)}>
                {t('price.releaseCount', { count: releasable.length })}
              </Button>
            )}
          </>
        }
      >
        <span className="flex flex-wrap items-center gap-2">
          <Badge tone={versionTone(v.status)} dot>{t(`price.versionStatuses.${v.status}`)}</Badge>
          <Link className="text-link hover:underline" to={`/app/price-lists?projectId=${v.projectId}&listId=${v.priceListId}`}>
            {list.data?.priceListName ?? t('price.lists')}
          </Link>
        </span>
      </PageHeader>
      {recalc.isError && <ErrorState error={recalc.error} />}
      {submit.isError && <ErrorState error={submit.error} />}

      <Card className="mb-4" title={t('price.summary')}>
        <dl className="grid grid-cols-2 gap-4 sm:grid-cols-3 xl:grid-cols-6">
          <Figure label={t('price.total')} value={masked(v.totalPrice)} strong />
          <Figure label={t('price.totalExVat')} value={masked(v.totalValueExVat)} />
          <Figure label={t('price.lines')} value={formatNumber(v.lineCount)} />
          <Figure label={t('price.effectiveFrom')} value={formatDateTime(v.effectiveFrom)} />
          <Figure label={t('price.effectiveTo')} value={formatDateTime(v.effectiveTo)} />
          <Figure label={t('price.calculatedAt')} value={formatDateTime(v.calculatedAt)} />
          {v.submittedAt && <Figure label={t('price.submittedAt')} value={formatDateTime(v.submittedAt)} />}
          {v.approvedAt && <Figure label={t('price.approvedAt')} value={formatDateTime(v.approvedAt)} />}
        </dl>
        {v.pricingNote && <p className="mt-4 whitespace-pre-line border-t border-line pt-3 text-sm text-ink-muted">{v.pricingNote}</p>}
        {rules && (
          <details className="mt-3 text-caption">
            <summary className="cursor-pointer rounded-sm text-ink-muted hover:text-ink">{t('price.rulesUsed')}</summary>
            <pre className="mt-1 overflow-x-auto rounded-md bg-surface-2 p-2 font-mono text-footnote">{JSON.stringify(rules, null, 2)}</pre>
          </details>
        )}
        {draft && <p className="mt-3 text-caption text-ink-muted">{t('price.draftHint')}</p>}
      </Card>

      <Card title={t('price.lines')} padding="none">
        {lq.isPending ? (
          <div className="p-4"><Skeleton lines={6} /></div>
        ) : lq.isError ? (
          <div className="p-4"><ErrorState error={lq.error} /></div>
        ) : lq.data.length === 0 ? (
          <EmptyState size="sm">{t('price.noLines')}</EmptyState>
        ) : (
          <LinesTable v={v} lines={lq.data} editable={editable} />
        )}
      </Card>
      {adding && <AddLinesDialog v={v} subdivisionId={list.data?.subdivisionId ?? null} existing={existing} onClose={() => setAdding(false)} />}
      {editing && <VersionHeaderForm v={v} onClose={() => setEditing(false)} />}
      {releasing && <ReleaseDialog ids={releasable} onClose={() => setReleasing(false)} />}
    </>
  );
}
