import { Plus } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useSearchParams } from 'react-router';
import { Button, Card, Dialog, EmptyState, ErrorState, Field, Loading, PageHeader, cx } from '../../../design-system';
import { formatDateTime, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { useCreatePriceVersion, usePriceList, usePriceLists, useProjectOptions, useSavePriceList, useSubdivisionOptions, type PriceList } from '../api';

const select = 'rounded-md border border-line-strong bg-surface px-2 py-1.5 text-sm';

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
  return (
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
                <tr key={v.id} className={cx('border-t border-line', v.status === 'ACTIVE' && 'bg-success-soft')}>
                  <td className="px-3 py-2">
                    <Link className="text-primary hover:underline" to={`/app/price-list-versions/${v.id}`}>
                      v{v.versionNo}
                    </Link>
                  </td>
                  <td className="px-3 py-2 tabular-nums">{formatDateTime(v.effectiveFrom)}</td>
                  <td className="px-3 py-2 tabular-nums">{formatDateTime(v.effectiveTo)}</td>
                  <td className="px-3 py-2">{t(`price.versionStatuses.${v.status}`)}</td>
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
        <div className="grid gap-4 lg:grid-cols-3">
          <ul className="flex flex-col gap-1 rounded-lg border border-line bg-surface p-2 text-sm">
            {lists.data.map((l) => (
              <li key={l.id}>
                <button
                  type="button"
                  className={cx('w-full rounded-md px-3 py-2 text-left hover:bg-surface-2', l.id === listId && 'bg-surface-2 font-medium')}
                  onClick={() => setParams({ projectId: String(projectId), listId: String(l.id) })}
                >
                  <span className="font-mono text-xs">{l.priceListCode}</span> · {l.priceListName}
                  <div className="text-xs text-ink-muted">
                    {t(`price.listStatuses.${l.status}`)}
                    {l.activeVersionNo !== null && ` · ${t('price.activeVersion', { no: l.activeVersionNo })}`}
                  </div>
                </button>
              </li>
            ))}
          </ul>
          <div className="lg:col-span-2">{listId === null ? <EmptyState>{t('price.chooseList')}</EmptyState> : <ListVersions key={listId} id={listId} canManage={canManage} />}</div>
        </div>
      )}
      {creating && projectId !== null && <ListForm projectId={projectId} list={null} onClose={() => setCreating(false)} />}
    </>
  );
}
