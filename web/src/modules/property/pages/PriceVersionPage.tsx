import { Calculator, Plus, Rocket, Send, Trash2 } from 'lucide-react';
import { useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { Button, Card, Dialog, EmptyState, ErrorState, Field, Loading, PageHeader } from '../../../design-system';
import { StatusBadge } from '../../../domain-ui/StatusBadge';
import { formatArea, formatDateTime, formatVnd } from '../../../platform/format';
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
import { fromLocalInput, toLocalInput } from './PriceListsPage';

const UNSOLD = ['NOT_RELEASED', 'READY_FOR_SALE', 'AVAILABLE', 'LOCKED'];
/** Plain digits (an optional "." decimal point); spaces and "," group separators are ignored. */
const parseMoney = (s: string) => {
  const n = Number(s.replace(/[\s,]/g, ''));
  return s.trim() === '' || !Number.isFinite(n) ? null : n;
};

function AddLinesDialog({ v, subdivisionId, existing, onClose }: { v: PriceVersion; subdivisionId: number | null; existing: Set<number>; onClose: () => void }) {
  const typeName = usePropertyTypeName();
  const { t } = useTranslation();
  const q = useProperties({ projectId: v.projectId, subdivisionId: subdivisionId ?? undefined, pageSize: 500 });
  const m = useUpsertPriceLines();
  const candidates = (q.data?.items ?? []).filter((p) => !existing.has(p.id) && UNSOLD.includes(p.statuses.sales));
  const [picked, setPicked] = useState<Set<number>>(new Set());
  const [unitPrice, setUnitPrice] = useState('');
  const [lumpSum, setLumpSum] = useState('');
  const toggle = (id: number) => setPicked((s) => (s.has(id) ? new Set([...s].filter((x) => x !== id)) : new Set([...s, id])));
  const invalid = picked.size === 0 || (parseMoney(unitPrice) === null && parseMoney(lumpSum) === null);

  return (
    <Dialog open title={t('price.addLines')} onClose={onClose}>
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
          m.mutate({ vid: v.id, lines }, { onSuccess: onClose });
        }}
      >
        {q.isPending ? (
          <Loading />
        ) : q.isError ? (
          <ErrorState error={q.error} />
        ) : candidates.length === 0 ? (
          <EmptyState>{t('price.noCandidates')}</EmptyState>
        ) : (
          <div className="max-h-64 overflow-y-auto rounded-md border border-line">
            <label className="flex items-center gap-2 border-b border-line px-3 py-1.5 text-sm font-medium">
              <input
                type="checkbox"
                checked={picked.size === candidates.length}
                onChange={(e) => setPicked(e.target.checked ? new Set(candidates.map((c) => c.id)) : new Set())}
              />
              {t('price.selectAll', { count: candidates.length })}
            </label>
            {candidates.map((p) => (
              <label key={p.id} className="flex items-center gap-2 px-3 py-1 text-sm">
                <input type="checkbox" checked={picked.has(p.id)} onChange={() => toggle(p.id)} />
                <span className="font-mono text-xs">{p.propertyCode}</span>
                <span className="text-ink-muted">
                  {typeName(p.propertyTypeCode)} · {p.priceAreaBasis} · {formatArea(p.netAreaM2 ?? p.landAreaM2 ?? p.grossAreaM2)}
                </span>
              </label>
            ))}
          </div>
        )}
        <Field label={t('price.unitPriceExVat')} inputMode="numeric" value={unitPrice} onChange={(e) => setUnitPrice(e.target.value)} />
        <Field label={t('price.lumpSumExVat')} inputMode="numeric" value={lumpSum} onChange={(e) => setLumpSum(e.target.value)} />
        <p className="text-xs text-ink-muted">{t('price.addLinesHint')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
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
  const [from, setFrom] = useState(toLocalInput(v.effectiveFrom));
  const [note, setNote] = useState(v.pricingNote ?? '');
  return (
    <Dialog open title={t('price.editVersion')} onClose={onClose}>
      <form
        className="flex flex-col gap-3"
        onSubmit={(e) => {
          e.preventDefault();
          m.mutate({ vid: v.id, effectiveFrom: fromLocalInput(from), pricingNote: note.trim() || null, rowVersion: v.rowVersion }, { onSuccess: onClose });
        }}
      >
        <Field label={t('price.effectiveFrom')} type="datetime-local" required value={from} onChange={(e) => setFrom(e.target.value)} />
        <Field label={t('price.note')} maxLength={1000} value={note} onChange={(e) => setNote(e.target.value)} />
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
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
  const [reason, setReason] = useState('');
  return (
    <Dialog open title={t('price.release')} onClose={onClose}>
      <form
        className="flex flex-col gap-3"
        onSubmit={(e) => {
          e.preventDefault();
          if (!reason.trim()) return;
          m.mutate({ propertyIds: ids, reason: reason.trim() }, { onSuccess: onClose });
        }}
      >
        <p className="text-sm">{t('price.releaseConfirm', { count: ids.length })}</p>
        <Field label={t('property.reason')} required maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} />
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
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
  const [draft, setDraft] = useState<Record<number, string>>({});
  const upsert = useUpsertPriceLines();
  const del = useDeletePriceLine();
  const changed = Object.entries(draft).filter(([id, s]) => {
    const l = lines.find((x) => x.propertyId === Number(id));
    const cur = l ? (l.priceAreaBasis === 'LUMPSUM' ? l.priceExVat : l.unitPriceExVat) : null;
    return parseMoney(s) !== null && parseMoney(s) !== cur;
  });

  return (
    <>
      {editable && changed.length > 0 && (
        <div className="mb-2 flex items-center justify-end gap-2">
          <span className="text-sm text-ink-muted">{t('price.unsaved', { count: changed.length })}</span>
          <Button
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
                { onSuccess: () => setDraft({}) },
              )
            }
          >
            {t('app.save')}
          </Button>
        </div>
      )}
      {upsert.isError && <ErrorState error={upsert.error} />}
      {del.isError && <ErrorState error={del.error} />}
      <div className="overflow-x-auto">
        <table className="w-full text-sm">
          <thead className="text-left text-ink-muted">
            <tr>
              <th className="px-2 py-2 font-medium">{t('property.code')}</th>
              <th className="px-2 py-2 font-medium">{t('price.basis')}</th>
              <th className="px-2 py-2 text-right font-medium">{t('price.area')}</th>
              <th className="px-2 py-2 text-right font-medium">{t('price.unitPriceExVat')}</th>
              <th className="px-2 py-2 text-right font-medium">{t('price.priceExVat')}</th>
              <th className="px-2 py-2 text-right font-medium">{t('price.vat')}</th>
              <th className="px-2 py-2 text-right font-medium">{t('price.maintenance')}</th>
              <th className="px-2 py-2 text-right font-medium">{t('price.totalPrice')}</th>
              <th className="px-2 py-2 font-medium">{t('price.salesStatus')}</th>
              {editable && <th className="px-2 py-2" />}
            </tr>
          </thead>
          <tbody>
            {lines.map((l) => {
              const lump = l.priceAreaBasis === 'LUMPSUM';
              const input = lump ? l.priceExVat : l.unitPriceExVat;
              return (
                <tr key={l.id} className="border-t border-line">
                  <td className="px-2 py-1.5">
                    <Link className="font-mono text-xs text-primary hover:underline" to={`/app/properties/${l.propertyId}`}>
                      {l.propertyCode}
                    </Link>
                  </td>
                  <td className="px-2 py-1.5">{l.priceAreaBasis}</td>
                  <td className="px-2 py-1.5 text-right tabular-nums">{formatArea(l.area)}</td>
                  <td className="px-2 py-1.5 text-right tabular-nums">
                    {editable ? (
                      <input
                        className="w-36 rounded-md border border-line-strong bg-surface px-2 py-1 text-right text-sm"
                        aria-label={`${t(lump ? 'price.lumpSumExVat' : 'price.unitPriceExVat')} ${l.propertyCode}`}
                        inputMode="numeric"
                        value={draft[l.propertyId] ?? (input === null ? '' : String(input))}
                        onChange={(e) => setDraft({ ...draft, [l.propertyId]: e.target.value })}
                      />
                    ) : lump ? (
                      '—'
                    ) : (
                      formatVnd(l.unitPriceExVat)
                    )}
                  </td>
                  <td className="px-2 py-1.5 text-right tabular-nums">{formatVnd(l.priceExVat)}</td>
                  <td className="px-2 py-1.5 text-right tabular-nums">{formatVnd(l.vatAmount)}</td>
                  <td className="px-2 py-1.5 text-right tabular-nums">{formatVnd(l.maintenanceFee)}</td>
                  <td className="px-2 py-1.5 text-right font-medium tabular-nums">{formatVnd(l.totalPrice)}</td>
                  <td className="px-2 py-1.5">
                    <StatusBadge dimension="SALES" code={l.salesStatus} />
                  </td>
                  {editable && (
                    <td className="px-2 py-1.5 text-right">
                      <Button aria-label={t('price.removeLine')} loading={del.isPending && del.variables?.propertyId === l.propertyId} onClick={() => del.mutate({ vid: v.id, propertyId: l.propertyId })}>
                        <Trash2 className="h-4 w-4" aria-hidden />
                      </Button>
                    </td>
                  )}
                </tr>
              );
            })}
          </tbody>
        </table>
      </div>
    </>
  );
}

/** One price list version: lines priced by the server from approved rules; DRAFT is edited, then submitted to workflow PRICE_LIST. */
export function PriceVersionPage() {
  const { t } = useTranslation();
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

  return (
    <>
      <PageHeader
        title={`${list.data?.priceListCode ?? ''} · v${v.versionNo}`}
        actions={
          <div className="flex flex-wrap gap-2">
            {editable && (
              <>
                <Button onClick={() => setEditing(true)}>{t('price.editVersion')}</Button>
                <Button onClick={() => setAdding(true)}>
                  <Plus className="h-4 w-4" aria-hidden />
                  {t('price.addLines')}
                </Button>
                <Button loading={recalc.isPending} onClick={() => recalc.mutate(v.id)}>
                  <Calculator className="h-4 w-4" aria-hidden />
                  {t('price.recalculate')}
                </Button>
                <Button variant="primary" loading={submit.isPending} disabled={v.lineCount === 0} onClick={() => submit.mutate({ vid: v.id, rowVersion: v.rowVersion })}>
                  <Send className="h-4 w-4" aria-hidden />
                  {t('price.submit')}
                </Button>
              </>
            )}
            {canRelease && releasable.length > 0 && (
              <Button variant="primary" onClick={() => setReleasing(true)}>
                <Rocket className="h-4 w-4" aria-hidden />
                {t('price.releaseCount', { count: releasable.length })}
              </Button>
            )}
          </div>
        }
      >
        <Link className="text-primary hover:underline" to={`/app/price-lists?projectId=${v.projectId}&listId=${v.priceListId}`}>
          {list.data?.priceListName ?? t('price.lists')}
        </Link>{' '}
        · {t(`price.versionStatuses.${v.status}`)}
      </PageHeader>
      {recalc.isError && <ErrorState error={recalc.error} />}
      {submit.isError && <ErrorState error={submit.error} />}

      <div className="grid gap-4 lg:grid-cols-3">
        <Card title={t('price.summary')}>
          <dl className="grid grid-cols-2 gap-x-3 gap-y-2 text-sm">
            <dt className="text-ink-muted">{t('price.effectiveFrom')}</dt>
            <dd>{formatDateTime(v.effectiveFrom)}</dd>
            <dt className="text-ink-muted">{t('price.effectiveTo')}</dt>
            <dd>{formatDateTime(v.effectiveTo)}</dd>
            <dt className="text-ink-muted">{t('price.lines')}</dt>
            <dd>{v.lineCount}</dd>
            <dt className="text-ink-muted">{t('price.totalExVat')}</dt>
            <dd>{v.masked ? '•••' : formatVnd(v.totalValueExVat)}</dd>
            <dt className="text-ink-muted">{t('price.total')}</dt>
            <dd className="font-semibold">{v.masked ? '•••' : formatVnd(v.totalPrice)}</dd>
            <dt className="text-ink-muted">{t('price.calculatedAt')}</dt>
            <dd>{formatDateTime(v.calculatedAt)}</dd>
            {v.submittedAt && (
              <>
                <dt className="text-ink-muted">{t('price.submittedAt')}</dt>
                <dd>{formatDateTime(v.submittedAt)}</dd>
              </>
            )}
            {v.approvedAt && (
              <>
                <dt className="text-ink-muted">{t('price.approvedAt')}</dt>
                <dd>{formatDateTime(v.approvedAt)}</dd>
              </>
            )}
          </dl>
          {v.pricingNote && <p className="mt-3 text-sm text-ink-muted">{v.pricingNote}</p>}
          {rules && (
            <details className="mt-3 text-xs">
              <summary className="cursor-pointer text-ink-muted">{t('price.rulesUsed')}</summary>
              <pre className="mt-1 overflow-x-auto rounded-md bg-surface-2 p-2">{JSON.stringify(rules, null, 2)}</pre>
            </details>
          )}
          {draft && <p className="mt-3 text-xs text-ink-muted">{t('price.draftHint')}</p>}
        </Card>
        <Card title={t('price.lines')} className="lg:col-span-2">
          {lq.isPending ? (
            <Loading />
          ) : lq.isError ? (
            <ErrorState error={lq.error} />
          ) : lq.data.length === 0 ? (
            <EmptyState>{t('price.noLines')}</EmptyState>
          ) : (
            <LinesTable v={v} lines={lq.data} editable={editable} />
          )}
        </Card>
      </div>
      {adding && <AddLinesDialog v={v} subdivisionId={list.data?.subdivisionId ?? null} existing={existing} onClose={() => setAdding(false)} />}
      {editing && <VersionHeaderForm v={v} onClose={() => setEditing(false)} />}
      {releasing && <ReleaseDialog ids={releasable} onClose={() => setReleasing(false)} />}
    </>
  );
}
