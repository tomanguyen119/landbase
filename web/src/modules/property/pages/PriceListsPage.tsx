import { ArrowRight, Plus } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useSearchParams } from 'react-router';
import { Button, Card, Dialog, EmptyState, ErrorState, Field, Loading, PageHeader, cx } from '../../../design-system';
import { formatArea, formatDateTime, formatVnd } from '../../../platform/format';
import { formatCompact, formatFull } from '../../../design-system/charts';
import { StatusBadge } from '../../../domain-ui/StatusBadge';
import { useCan } from '../../../platform/permissions/useCan';
import { useCreatePriceVersion, usePriceLines, usePriceList, usePriceLists, useProjectOptions, useSavePriceList, useSubdivisionOptions, type PriceList, type PriceVersion } from '../api';

const select = 'rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm';

/** datetime-local value (local time) ↔ ISO instant. */
export const toLocalInput = (iso: string) => {
  const d = new Date(iso);
  return new Date(d.getTime() - d.getTimezoneOffset() * 60_000).toISOString().slice(0, 16);
};
export const fromLocalInput = (v: string) => new Date(v).toISOString();

function ListForm({ projectId, list, onClose }: { projectId: number; list: PriceList | null; onClose: () => void }) {
  const { t } = useTranslation();
  const subs = useSubdivisionOptions(projectId);
  const m = useSavePriceList();
  const [code, setCode] = useState(list?.priceListCode ?? '');
  const [name, setName] = useState(list?.priceListName ?? '');
  const [sub, setSub] = useState(list?.subdivisionId ? String(list.subdivisionId) : '');
  const [status, setStatus] = useState(list?.status ?? 'ACTIVE');
  const invalid = !code.trim() || !name.trim();
  return (
    <Dialog open title={list ? t('price.editList') : t('price.newList')} onClose={onClose}>
      <form
        className="flex flex-col gap-3"
        onSubmit={(e) => {
          e.preventDefault();
          if (invalid) return;
          m.mutate(
            {
              id: list?.id,
              body: { projectId, priceListCode: code.trim().toUpperCase(), priceListName: name.trim(), subdivisionId: sub ? Number(sub) : null, status, rowVersion: list?.rowVersion },
            },
            { onSuccess: onClose },
          );
        }}
      >
        <Field label={t('price.code')} required maxLength={50} value={code} disabled={!!list} onChange={(e) => setCode(e.target.value)} />
        <Field label={t('price.name')} required maxLength={200} value={name} onChange={(e) => setName(e.target.value)} />
        <label className="flex flex-col gap-1 text-sm font-medium">
          {t('price.scope')}
          <select className={select} value={sub} onChange={(e) => setSub(e.target.value)}>
            <option value="">{t('price.wholeProject')}</option>
            {subs.data?.map((s) => (
              <option key={s.id} value={s.id}>
                {s.subdivisionCode} · {s.subdivisionName}
              </option>
            ))}
          </select>
        </label>
        {list && (
          <label className="flex flex-col gap-1 text-sm font-medium">
            {t('price.listStatus')}
            <select className={select} value={status} onChange={(e) => setStatus(e.target.value)}>
              <option value="ACTIVE">{t('price.listStatuses.ACTIVE')}</option>
              <option value="INACTIVE">{t('price.listStatuses.INACTIVE')}</option>
            </select>
          </label>
        )}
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

function VersionForm({ list, onClose }: { list: PriceList; onClose: () => void }) {
  const { t } = useTranslation();
  const m = useCreatePriceVersion();
  const [from, setFrom] = useState(toLocalInput(new Date().toISOString()));
  const [note, setNote] = useState('');
  const latest = list.versions?.[0];
  const [copy, setCopy] = useState(latest ? String(latest.id) : '');
  return (
    <Dialog open title={t('price.newVersion')} onClose={onClose}>
      <form
        className="flex flex-col gap-3"
        onSubmit={(e) => {
          e.preventDefault();
          if (!from) return;
          m.mutate(
            { listId: list.id, effectiveFrom: fromLocalInput(from), pricingNote: note.trim() || null, copyFromVersionId: copy ? Number(copy) : null },
            { onSuccess: onClose },
          );
        }}
      >
        <Field label={t('price.effectiveFrom')} type="datetime-local" required value={from} onChange={(e) => setFrom(e.target.value)} />
        <label className="flex flex-col gap-1 text-sm font-medium">
          {t('price.copyFrom')}
          <select className={select} value={copy} onChange={(e) => setCopy(e.target.value)}>
            <option value="">{t('price.emptyVersion')}</option>
            {list.versions?.map((v) => (
              <option key={v.id} value={v.id}>
                v{v.versionNo} · {t(`price.versionStatuses.${v.status}`)}
              </option>
            ))}
          </select>
        </label>
        <Field label={t('price.note')} maxLength={1000} value={note} onChange={(e) => setNote(e.target.value)} />
        <p className="text-xs text-ink-muted">{t('price.versionHint')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>
            {t('app.cancel')}
          </Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={!from}>
            {t('app.save')}
          </Button>
        </div>
      </form>
    </Dialog>
  );
}

function ListVersions({ id, canManage }: { id: number; canManage: boolean }) {
  const { t } = useTranslation();
  const q = usePriceList(id);
  const [creating, setCreating] = useState(false);
  const [editing, setEditing] = useState(false);
  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const l = q.data;
  const shown = l.versions?.find((v) => v.status === 'ACTIVE') ?? l.versions?.[0];
  return (
    <div className="flex flex-col gap-4">
    <Card
      title={`${l.priceListCode} · ${l.priceListName}`}
      actions={
        canManage && (
          <div className="flex gap-2">
            <Button onClick={() => setEditing(true)}>{t('price.editList')}</Button>
            {l.status === 'ACTIVE' && (
              <Button variant="primary" onClick={() => setCreating(true)}>
                <Plus className="h-4 w-4" aria-hidden />
                {t('price.newVersion')}
              </Button>
            )}
          </div>
        )
      }
    >
      {!l.versions || l.versions.length === 0 ? (
        <EmptyState>{t('price.noVersions')}</EmptyState>
      ) : (
        <div className="overflow-x-auto">
          <table className="w-full text-sm">
            <thead className="text-left text-ink-muted">
              <tr>
                <th className="px-3 py-2 font-medium">{t('price.version')}</th>
                <th className="px-3 py-2 font-medium">{t('price.effectiveFrom')}</th>
                <th className="px-3 py-2 font-medium">{t('price.effectiveTo')}</th>
                <th className="px-3 py-2 font-medium">{t('price.status')}</th>
                <th className="px-3 py-2 text-right font-medium">{t('price.lines')}</th>
                <th className="px-3 py-2 text-right font-medium">{t('price.total')}</th>
              </tr>
            </thead>
            <tbody>
              {l.versions.map((v) => (
                <tr key={v.id} className="border-t border-line">
                  <td className="px-3 py-2">
                    <Link className="font-medium text-link hover:underline" to={`/app/price-list-versions/${v.id}`}>
                      v{v.versionNo}
                    </Link>
                  </td>
                  <td className="px-3 py-2 tabular-nums">{formatDateTime(v.effectiveFrom)}</td>
                  <td className="px-3 py-2 tabular-nums">{formatDateTime(v.effectiveTo)}</td>
                  <td className="px-3 py-2"><span className={cx('lb-pill', v.status === 'ACTIVE' ? 'bg-success-soft text-success-fg' : v.status === 'REJECTED' ? 'bg-danger-soft text-danger-fg' : v.status === 'PENDING_APPROVAL' ? 'bg-warning-soft text-warning-fg' : 'bg-surface-2 text-ink-muted')}>{t(`price.versionStatuses.${v.status}`)}</span></td>
                  <td className="px-3 py-2 text-right tabular-nums">{v.lineCount}</td>
                  <td className="px-3 py-2 text-right tabular-nums">{v.masked ? '•••' : formatVnd(v.totalPrice)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {creating && <VersionForm list={l} onClose={() => setCreating(false)} />}
      {editing && <ListForm projectId={l.projectId} list={l} onClose={() => setEditing(false)} />}
    </Card>
    {shown && <VersionLines version={shown} />}
    </div>
  );
}

const kpi = 'rounded-xl border border-line bg-surface px-4 py-3';

/**
 * The lines of the version in force (else the newest one): a strip of key figures – total value, units, average price per m², price range –
 * then every line with its unit, area, unit price, total and sales status. Read from the version's own lines endpoint; masked versions
 * (no price permission) show no amounts.
 */
function VersionLines({ version: v }: { version: PriceVersion }) {
  const { t } = useTranslation();
  const q = usePriceLines(v.id);
  return (
    <Card title={<span className="flex items-center gap-2">{t('price.linesOf', { no: v.versionNo })}
      <span className={cx('lb-pill', v.status === 'ACTIVE' ? 'bg-success-soft text-success-fg' : 'bg-surface-2 text-ink-muted')}>{t(`price.versionStatuses.${v.status}`)}</span></span>}
      actions={<Link className="inline-flex items-center gap-1 text-sm font-medium text-link hover:underline" to={`/app/price-list-versions/${v.id}`}>{t('price.openVersion')}<ArrowRight className="h-4 w-4" aria-hidden /></Link>}>
      {q.isPending ? <Loading /> : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : q.data.length === 0 ? (
        <EmptyState compact>{t('price.noLines')}</EmptyState>
      ) : (() => {
        const lines = q.data;
        const total = lines.reduce((a, l) => a + l.totalPrice, 0);
        const areaLines = lines.filter((l) => l.area && l.area > 0);
        const area = areaLines.reduce((a, l) => a + (l.area ?? 0), 0);
        const perM2 = area > 0 ? areaLines.reduce((a, l) => a + l.priceExVat, 0) / area : null;
        const prices = lines.map((l) => l.totalPrice).filter((x) => x > 0);
        const min = prices.length ? Math.min(...prices) : null, max = prices.length ? Math.max(...prices) : null;
        return (
          <>
            {!v.masked && (
              <div className="mb-4 grid grid-cols-2 gap-3 lg:grid-cols-4">
                <div className={kpi}><div className="text-xs text-ink-muted">{t('price.total')}</div>
                  <div className="mt-1 font-display text-xl font-semibold tabular-nums text-ink" title={formatFull(total, 'VND')}>{formatCompact(total, 'VND', true)}</div></div>
                <div className={kpi}><div className="text-xs text-ink-muted">{t('price.unitCount')}</div>
                  <div className="mt-1 font-display text-xl font-semibold tabular-nums text-ink">{lines.length}</div></div>
                <div className={kpi}><div className="text-xs text-ink-muted">{t('price.avgPerM2')}</div>
                  <div className="mt-1 font-display text-xl font-semibold tabular-nums text-ink" title={perM2 === null ? undefined : formatFull(perM2, 'VND')}>
                    {perM2 === null ? '—' : formatCompact(perM2, 'VND', true)}</div></div>
                <div className={kpi}><div className="text-xs text-ink-muted">{t('price.range')}</div>
                  <div className="mt-1 font-display text-xl font-semibold tabular-nums text-ink">
                    {min === null || max === null ? '—' : <span className="whitespace-nowrap">{formatCompact(min, 'VND')}<span className="mx-1 text-ink-subtle">–</span>{formatCompact(max, 'VND', true)}</span>}</div></div>
              </div>
            )}
            <div className="-mx-5 -mb-5 max-h-[34rem] overflow-auto border-t border-line">
              <table className="w-full text-sm">
                <thead className="sticky top-0 z-[1] bg-surface-2 text-left text-xs text-ink-muted">
                  <tr className="[&>th]:whitespace-nowrap [&>th]:px-3 [&>th]:py-2 [&>th]:font-medium">
                    <th className="!pl-5">{t('property.code')}</th>
                    <th className="text-right">{t('price.area')}</th>
                    <th className="text-right">{t('price.unitPriceExVat')}</th>
                    <th className="text-right">{t('price.maintenance')}</th>
                    <th className="text-right">{t('price.totalPrice')}</th>
                    <th className="!pr-5">{t('price.salesStatus')}</th>
                  </tr>
                </thead>
                <tbody>
                  {lines.map((l) => (
                    <tr key={l.id} className="border-t border-line [&>td]:whitespace-nowrap [&>td]:px-3 [&>td]:py-2">
                      <td className="!pl-5"><Link className="font-mono text-link hover:underline" to={`/app/properties/${l.propertyId}`}>{l.propertyCode}</Link></td>
                      <td className="text-right tabular-nums">{formatArea(l.area)}</td>
                      <td className="text-right tabular-nums text-ink-muted">{v.masked ? '•••' : l.priceAreaBasis === 'LUMPSUM' ? '—' : formatVnd(l.unitPriceExVat)}</td>
                      <td className="text-right tabular-nums text-ink-muted">{v.masked ? '•••' : formatVnd(l.maintenanceFee)}</td>
                      <td className="text-right font-medium tabular-nums">{v.masked ? '•••' : formatVnd(l.totalPrice)}</td>
                      <td className="!pr-5"><StatusBadge dimension="SALES" code={l.salesStatus} /></td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </>
        );
      })()}
    </Card>
  );
}

/** Price lists of a project (03 §3.9): a list has dated versions; a version is priced by rule (VAT, maintenance, rounding), approved, then activated. */
export function PriceListsPage() {
  const { t } = useTranslation();
  const [params, setParams] = useSearchParams();
  const projectId = params.get('projectId') ? Number(params.get('projectId')) : null;
  const listId = params.get('listId') ? Number(params.get('listId')) : null;
  const projects = useProjectOptions();
  const lists = usePriceLists(projectId);
  const canManage = useCan('prop.pricelist.manage');
  const [creating, setCreating] = useState(false);

  return (
    <>
      <PageHeader
        title={t('price.lists')}
        actions={
          canManage &&
          projectId !== null && (
            <Button variant="primary" onClick={() => setCreating(true)}>
              <Plus className="h-4 w-4" aria-hidden />
              {t('price.newList')}
            </Button>
          )
        }
      />
      <div className="mb-3 flex flex-wrap gap-2">
        <select className={select} aria-label={t('property.chooseProject')} value={projectId ?? ''} onChange={(e) => setParams(e.target.value ? { projectId: e.target.value } : {})}>
          <option value="">{t('property.chooseProject')}</option>
          {projects.data?.map((p) => (
            <option key={p.id} value={p.id}>
              {p.projectCode} · {p.projectName}
            </option>
          ))}
        </select>
      </div>
      {projectId === null ? (
        <EmptyState>{t('price.chooseProjectHint')}</EmptyState>
      ) : lists.isPending ? (
        <Loading />
      ) : lists.isError ? (
        <ErrorState error={lists.error} onRetry={() => void lists.refetch()} />
      ) : lists.data.length === 0 ? (
        <EmptyState>{t('price.noLists')}</EmptyState>
      ) : (
        (() => { const openId = listId ?? lists.data[0]?.id; return lists.data.length === 1 ? (
          // one price list: no picker column, the list's own card (titled with its code and name) takes the full width
          <ListVersions key={openId} id={lists.data[0]!.id} canManage={canManage} />
        ) : (
        <div className="grid items-start gap-4 lg:grid-cols-3 xl:grid-cols-4">
          <ul className="lb-card flex h-fit flex-col gap-1 rounded-xl border border-line bg-surface p-2 text-sm lg:sticky lg:top-20">
            {lists.data.map((l) => (
              <li key={l.id}>
                <button
                  type="button"
                  className={cx('w-full rounded-lg px-3 py-2.5 text-left transition-colors hover:bg-surface-2', l.id === (listId ?? lists.data[0]?.id) && 'bg-primary-soft font-medium hover:bg-primary-soft')}
                  onClick={() => setParams({ projectId: String(projectId), listId: String(l.id) })}
                >
                  <div className="truncate" title={`${l.priceListCode} · ${l.priceListName}`}><span className="font-mono text-xs">{l.priceListCode}</span> · {l.priceListName}</div>
                  <div className="text-xs text-ink-muted">
                    {t(`price.listStatuses.${l.status}`)}
                    {l.activeVersionNo !== null && ` · ${t('price.activeVersion', { no: l.activeVersionNo })}`}
                  </div>
                </button>
              </li>
            ))}
          </ul>
          <div className="lg:col-span-2 xl:col-span-3">{openId === undefined ? <EmptyState>{t('price.chooseList')}</EmptyState> : <ListVersions key={openId} id={openId} canManage={canManage} />}</div>
        </div>); })()
      )}
      {creating && projectId !== null && <ListForm projectId={projectId} list={null} onClose={() => setCreating(false)} />}
    </>
  );
}
