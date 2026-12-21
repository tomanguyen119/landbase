import { ArrowRight, Pencil, Plus, Tags } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate, useSearchParams } from 'react-router';
import {
  Badge, Button, Card, DataTable, Dialog, EmptyState, ErrorState, Input, KeyFigures, Loading, MobileCardList, PageHeader, Select, Skeleton, Textarea, useToast,
  type DataColumn, type Tone,
} from '../../../design-system';
import { formatCompact, formatFull } from '../../../design-system/charts/format';
import { useMediaQuery } from '../../../design-system/shell/useMediaQuery';
import { StatusBadge } from '../../../domain-ui/StatusBadge';
import { formatArea, formatDateTime, formatNumber, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import {
  useCreatePriceVersion, usePriceLines, usePriceList, usePriceLists, useSavePriceList, useSubdivisionOptions, type PriceLine, type PriceList, type PriceVersion,
} from '../api';
import { MasterList } from '../components/MasterList';
import { ProjectSelect } from '../components/ProjectSelect';

/** datetime-local value (local time) ↔ ISO instant. */
export const toLocalInput = (iso: string) => {
  const d = new Date(iso);
  return new Date(d.getTime() - d.getTimezoneOffset() * 60_000).toISOString().slice(0, 16);
};
export const fromLocalInput = (v: string) => new Date(v).toISOString();

const VERSION_TONES: Record<string, Tone> = {
  DRAFT: 'neutral', PENDING_APPROVAL: 'warning', APPROVED: 'info', ACTIVE: 'success', SUPERSEDED: 'neutral', REJECTED: 'danger',
};
export const versionTone = (s: string): Tone => VERSION_TONES[s] ?? 'neutral';

function ListForm({ projectId, list, onClose }: { projectId: number; list: PriceList | null; onClose: () => void }) {
  const { t } = useTranslation();
  const toast = useToast();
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
            { onSuccess: () => { toast.show({ title: t('price.saved'), tone: 'success' }); onClose(); } },
          );
        }}
      >
        <Input label={t('price.code')} required maxLength={50} value={code} disabled={!!list} onChange={(e) => setCode(e.target.value)} />
        <Input label={t('price.name')} required maxLength={200} value={name} onChange={(e) => setName(e.target.value)} />
        <Select label={t('price.scope')} value={sub} onChange={(e) => setSub(e.target.value)} placeholder={t('price.wholeProject')}
          options={(subs.data ?? []).map((s) => ({ value: String(s.id), label: `${s.subdivisionCode} · ${s.subdivisionName}` }))} />
        {list && (
          <Select label={t('price.listStatus')} value={status} onChange={(e) => setStatus(e.target.value)}
            options={['ACTIVE', 'INACTIVE'].map((s) => ({ value: s, label: t(`price.listStatuses.${s}`) }))} />
        )}
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2 border-t border-line pt-3">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={invalid}>{t('app.save')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

function VersionForm({ list, onClose }: { list: PriceList; onClose: () => void }) {
  const { t } = useTranslation();
  const toast = useToast();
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
            { onSuccess: () => { toast.show({ title: t('price.saved'), tone: 'success' }); onClose(); } },
          );
        }}
      >
        <Input label={t('price.effectiveFrom')} type="datetime-local" required value={from} onChange={(e) => setFrom(e.target.value)} />
        <Select label={t('price.copyFrom')} value={copy} onChange={(e) => setCopy(e.target.value)} placeholder={t('price.emptyVersion')}
          options={(list.versions ?? []).map((v) => ({ value: String(v.id), label: `v${v.versionNo} · ${t(`price.versionStatuses.${v.status}`)}` }))} />
        <Textarea label={t('price.note')} maxLength={1000} rows={2} value={note} onChange={(e) => setNote(e.target.value)} hint={t('price.versionHint')} />
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2 border-t border-line pt-3">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={!from}>{t('app.save')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

function ListVersions({ id, canManage }: { id: number; canManage: boolean }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const q = usePriceList(id);
  const [creating, setCreating] = useState(false);
  const [editing, setEditing] = useState(false);
  if (q.isPending) return <Card><Skeleton lines={5} /></Card>;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const l = q.data;
  const shown = l.versions?.find((v) => v.status === 'ACTIVE') ?? l.versions?.[0];
  const columns: DataColumn<PriceVersion>[] = [
    {
      key: 'version', header: t('price.version'), width: '6rem',
      cell: (v) => <Link className="num font-medium text-link hover:underline" to={`/app/price-list-versions/${v.id}`}>v{v.versionNo}</Link>,
    },
    { key: 'from', header: t('price.effectiveFrom'), cell: (v) => <span className="num whitespace-nowrap">{formatDateTime(v.effectiveFrom)}</span> },
    { key: 'to', header: t('price.effectiveTo'), cell: (v) => <span className="num whitespace-nowrap">{formatDateTime(v.effectiveTo)}</span> },
    { key: 'status', header: t('price.status'), cell: (v) => <Badge size="sm" tone={versionTone(v.status)} dot>{t(`price.versionStatuses.${v.status}`)}</Badge> },
    { key: 'lines', header: t('price.lines'), numeric: true, cell: (v) => formatNumber(v.lineCount) },
    { key: 'total', header: t('price.total'), numeric: true, cell: (v) => (v.masked ? '•••' : formatVnd(v.totalPrice)) },
  ];
  return (
    <div className="flex flex-col gap-4">
    <Card
      padding="none"
      title={<span><span className="num font-mono text-caption text-ink-muted">{l.priceListCode}</span> · {l.priceListName}</span>}
      description={`${t(`price.listStatuses.${l.status}`)}${l.activeVersionNo !== null ? ` · ${t('price.activeVersion', { no: l.activeVersionNo })}` : ''}`}
      actions={
        canManage && (
          <>
            <Button size="sm" icon={<Pencil className="h-3.5 w-3.5" aria-hidden />} onClick={() => setEditing(true)}>{t('price.editList')}</Button>
            {l.status === 'ACTIVE' && (
              <Button size="sm" variant="primary" icon={<Plus className="h-3.5 w-3.5" aria-hidden />} onClick={() => setCreating(true)}>{t('price.newVersion')}</Button>
            )}
          </>
        )
      }
    >
      <DataTable caption={t('price.versionsCaption')} columns={columns} rows={l.versions ?? []} rowKey={(v) => v.id}
        onRowClick={(v) => navigate(`/app/price-list-versions/${v.id}`)} rowLabel={(v) => `${l.priceListCode} v${v.versionNo}`}
        selectedKey={l.versions?.find((v) => v.status === 'ACTIVE')?.id ?? null} empty={t('price.noVersions')} />
      {creating && <VersionForm list={l} onClose={() => setCreating(false)} />}
      {editing && <ListForm projectId={l.projectId} list={l} onClose={() => setEditing(false)} />}
    </Card>
    {shown && <VersionLines version={shown} />}
    </div>
  );
}

/**
 * The lines of the version in force (else the newest one): key figures – total value, units, average price per m², price range – then every
 * line with its unit, area, unit price, total and sales status. Read from the version's own lines endpoint; masked versions (no price
 * permission) show no amounts. (ui-polish 2026-12)
 */
function VersionLines({ version: v }: { version: PriceVersion }) {
  const { t } = useTranslation();
  const q = usePriceLines(v.id);
  const narrow = useMediaQuery('(max-width: 767px)');
  const masked = (x: string) => (v.masked ? '•••' : x);
  const columns: DataColumn<PriceLine>[] = [
    { key: 'code', header: t('property.code'), cell: (l) => <Link className="num font-medium text-link hover:underline" to={`/app/properties/${l.propertyId}`}>{l.propertyCode}</Link> },
    { key: 'area', header: t('price.area'), numeric: true, cell: (l) => formatArea(l.area) },
    { key: 'unitPrice', header: t('price.unitPriceExVat'), numeric: true,
      cell: (l) => <span className="text-ink-muted">{masked(l.priceAreaBasis === 'LUMPSUM' ? '—' : formatVnd(l.unitPriceExVat))}</span> },
    { key: 'maintenance', header: t('price.maintenance'), numeric: true, cell: (l) => <span className="text-ink-muted">{masked(formatVnd(l.maintenanceFee))}</span> },
    { key: 'total', header: t('price.totalPrice'), numeric: true, cell: (l) => <span className="font-medium text-ink">{masked(formatVnd(l.totalPrice))}</span> },
    { key: 'sales', header: t('price.salesStatus'), cell: (l) => <StatusBadge dimension="SALES" code={l.salesStatus} /> },
  ];
  const body = () => {
    if (q.isPending) return <div className="p-4"><Skeleton lines={4} /></div>;
    if (q.isError) return <div className="p-4"><ErrorState error={q.error} onRetry={() => void q.refetch()} /></div>;
    const lines = q.data;
    if (lines.length === 0) return <EmptyState size="sm">{t('price.noLines')}</EmptyState>;
    const total = lines.reduce((a, l) => a + l.totalPrice, 0);
    const areaLines = lines.filter((l) => l.area && l.area > 0);
    const area = areaLines.reduce((a, l) => a + (l.area ?? 0), 0);
    const perM2 = area > 0 ? areaLines.reduce((a, l) => a + l.priceExVat, 0) / area : null;
    const prices = lines.map((l) => l.totalPrice).filter((x) => x > 0);
    const min = prices.length ? Math.min(...prices) : null;
    const max = prices.length ? Math.max(...prices) : null;
    return (
      <>
        {!v.masked && (
          <div className="px-4 pt-4 sm:px-5">
            <KeyFigures items={[
              { label: t('price.total'), value: <span title={formatFull(total, 'VND')}>{formatCompact(total, 'VND', true)}</span>, emphasis: true },
              { label: t('price.unitCount'), value: formatNumber(lines.length) },
              { label: t('price.avgPerM2'), value: perM2 === null ? '—' : <span title={formatFull(perM2, 'VND')}>{formatCompact(perM2, 'VND', true)}</span> },
              { label: t('price.range'), value: min === null || max === null ? '—'
                : <span className="whitespace-nowrap">{formatCompact(min, 'VND')}<span className="mx-1 text-ink-subtle">–</span>{formatCompact(max, 'VND', true)}</span> },
            ]} />
          </div>
        )}
        {narrow ? (
          <MobileCardList className="border-t border-line" items={lines.map((l) => ({
            key: l.id, to: `/app/properties/${l.propertyId}`,
            title: <span className="num">{l.propertyCode}</span>,
            subtitle: formatArea(l.area),
            trailing: <span className="flex flex-col items-end gap-1"><span className="num font-medium text-ink">{masked(formatVnd(l.totalPrice))}</span>
              <StatusBadge dimension="SALES" code={l.salesStatus} /></span>,
          }))} />
        ) : (
          <DataTable caption={t('price.linesOf', { no: v.versionNo })} columns={columns} rows={lines} rowKey={(l) => l.id} density="compact" maxHeight="34rem"
            className="border-t border-line" />
        )}
      </>
    );
  };
  return (
    <Card padding="none"
      title={<span className="flex items-center gap-2">{t('price.linesOf', { no: v.versionNo })}
        <Badge size="sm" tone={versionTone(v.status)} dot>{t(`price.versionStatuses.${v.status}`)}</Badge></span>}
      actions={<Link className="inline-flex items-center gap-1 text-sm font-medium text-link hover:underline" to={`/app/price-list-versions/${v.id}`}>
        {t('price.openVersion')}<ArrowRight className="h-4 w-4" aria-hidden /></Link>}>
      {body()}
    </Card>
  );
}

/** Price lists of a project (03 §3.9): a list has dated versions; a version is priced by rule (VAT, maintenance, rounding), approved, then activated. */
export function PriceListsPage() {
  const { t } = useTranslation();
  const [params, setParams] = useSearchParams();
  const projectId = params.get('projectId') ? Number(params.get('projectId')) : null;
  const listId = params.get('listId') ? Number(params.get('listId')) : null;
  const lists = usePriceLists(projectId);
  const canManage = useCan('prop.pricelist.manage');
  const [creating, setCreating] = useState(false);

  return (
    <>
      <PageHeader
        title={t('price.lists')}
        description={t('price.listsDescription')}
        actions={canManage && projectId !== null && (
          <Button variant="primary" icon={<Plus className="h-4 w-4" aria-hidden />} onClick={() => setCreating(true)}>{t('price.newList')}</Button>
        )}
        toolbar={<ProjectSelect value={projectId === null ? '' : String(projectId)} onChange={(v) => setParams(v ? { projectId: v } : {})} />}
      />
      {projectId === null ? (
        <EmptyState icon={<Tags />} description={t('price.chooseProjectHint')} />
      ) : lists.isPending ? (
        <Loading />
      ) : lists.isError ? (
        <ErrorState error={lists.error} onRetry={() => void lists.refetch()} />
      ) : lists.data.length === 0 ? (
        <EmptyState icon={<Tags />} description={t('price.noLists')} />
      ) : lists.data.length === 1 ? (
        // one price list: no picker column, the list's own card (titled with its code and name) takes the full width
        <ListVersions key={lists.data[0]!.id} id={lists.data[0]!.id} canManage={canManage} />
      ) : (
        <div className="grid items-start gap-4 lg:grid-cols-3 xl:grid-cols-4">
          <MasterList items={lists.data} label={t('price.lists')} selectedId={listId ?? lists.data[0]?.id ?? null} itemKey={(l) => l.id}
            onSelect={(l) => setParams({ projectId: String(projectId), listId: String(l.id) })}
            render={(l) => (
              <>
                <div className="flex items-center justify-between gap-2">
                  <span className="truncate"><span className="num font-mono text-caption">{l.priceListCode}</span> · {l.priceListName}</span>
                  <Badge size="sm" tone={l.status === 'ACTIVE' ? 'success' : 'neutral'}>{t(`price.listStatuses.${l.status}`)}</Badge>
                </div>
                {l.activeVersionNo !== null && <div className="text-caption text-ink-muted">{t('price.activeVersion', { no: l.activeVersionNo })}</div>}
              </>
            )} />
          <div className="min-w-0 lg:col-span-2 xl:col-span-3">
            {/* the first list opens by itself, so the page never lands on an empty pane */}
            {(listId ?? lists.data[0]?.id) === undefined ? <EmptyState description={t('price.chooseList')} />
              : <ListVersions key={listId ?? lists.data[0]!.id} id={listId ?? lists.data[0]!.id} canManage={canManage} />}
          </div>
        </div>
      )}
      {creating && projectId !== null && <ListForm projectId={projectId} list={null} onClose={() => setCreating(false)} />}
    </>
  );
}
