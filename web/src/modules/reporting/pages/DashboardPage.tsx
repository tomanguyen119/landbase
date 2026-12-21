import { Copy, Home, Pencil, Plus, Save, Settings2, Trash2, X } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useNavigate, useParams } from 'react-router';
import { Button, Checkbox, Dialog, EmptyState, ErrorState, IconButton, Input, Loading, OverflowMenu, PageHeader, useToast, type OverflowItem } from '../../../design-system';
import { errorMessage } from '../../../platform/http/errorMessage';
import { useCan } from '../../../platform/permissions/useCan';
import { useDatasets, useSavedReports } from '../studio';
import { DASHBOARD_VISIBILITIES, toInput, useShareTargets, useDashboard, useDeleteDashboard, useDuplicateDashboard, useSetHome, useUpdateDashboard, type DashboardDetail,
  type WidgetInput } from '../dashboards/api';
import { DashboardGrid } from '../dashboards/DashboardGrid';
import { DashboardView } from '../dashboards/DashboardView';
import { FilterBar, initialFilter, toDashFilter, type FilterState } from '../dashboards/FilterBar';
import { bottom, compact, type Box } from '../dashboards/layout';
import { WidgetEditor } from '../dashboards/WidgetEditor';
import { PreviewWidget, useLabels } from '../dashboards/widgets';

type Item = { key: string; input: WidgetInput };
let seq = 0;

/** "Dashboard động" – one dashboard: view (viewer-scoped data, filters, auto-refresh, CSV) and, for its owner, the layout editor. */
export function DashboardPage() {
  const { t } = useTranslation();
  const id = Number(useParams().id);
  const nav = useNavigate();
  const q = useDashboard(Number.isFinite(id) ? id : null);
  const manage = useCan('rpt.report.manage');
  const setHome = useSetHome();
  const dup = useDuplicateDashboard();
  const del = useDeleteDashboard();
  const [editing, setEditing] = useState(false);
  const [confirmDelete, setConfirmDelete] = useState(false);
  const [actionError, setActionError] = useState<unknown>(null);

  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const d = q.data;

  const run = (p: Promise<unknown>) => { setActionError(null); p.catch(setActionError); };
  return (
    <>
      <PageHeader title={d.name} actions={!editing && (
        <>
          {manage && d.isOwner && <Button variant="primary" onClick={() => setEditing(true)}><Pencil className="h-4 w-4" aria-hidden />{t('dashboards.edit')}</Button>}
          {/* home / copy / delete are occasional: one menu, delete last and in red, never next to the primary button */}
          <OverflowMenu items={[
            { key: 'home', icon: <Home className="h-4 w-4 text-ink-subtle" aria-hidden />, label: d.isHome ? t('dashboards.unsetHome') : t('dashboards.setHome'),
              onSelect: () => run(setHome.mutateAsync({ dashboardId: d.isHome ? null : d.id }).then(() => q.refetch())) },
            ...(manage ? [{ key: 'dup', icon: <Copy className="h-4 w-4 text-ink-subtle" aria-hidden />, label: t('dashboards.duplicate'),
              onSelect: () => run(dup.mutateAsync({ id: d.id }).then((r) => nav(`/app/dashboards/${r.id}`))) }] : []),
            ...(manage && d.isOwner ? [{ key: 'del', danger: true, icon: <Trash2 className="h-4 w-4" aria-hidden />, label: t('dashboards.delete'),
              onSelect: () => setConfirmDelete(true) }] : []),
          ] satisfies OverflowItem[]} />
        </>
      )} description={(
        <span className="line-clamp-2 sm:line-clamp-none">
          {d.description && <span>{d.description} · </span>}
          <span>{t(`dashboards.visibility.${d.visibility}`)}</span>
          {!d.isOwner && d.ownerName && <span> · {t('dashboards.owner', { name: d.ownerName })}</span>}
          <span> · {t('dashboards.scopeNote')}</span>
        </span>
      )} />
      {actionError !== null && <div className="mb-3"><ErrorState error={actionError} /></div>}
      {editing ? <DashboardEditor dashboard={d} onDone={() => { setEditing(false); void q.refetch(); }} /> : <DashboardView dashboard={d} />}
      <Dialog open={confirmDelete} title={t('dashboards.deleteTitle')} onClose={() => setConfirmDelete(false)}>
        <p className="mb-3 text-sm">{t('dashboards.deleteConfirm', { name: d.name })}</p>
        <div className="flex justify-end gap-2">
          <Button onClick={() => setConfirmDelete(false)}>{t('dashboards.cancel')}</Button>
          <Button variant="danger" loading={del.isPending} onClick={() => run(del.mutateAsync({ id: d.id, rowVersion: d.rowVersion }).then(() => nav('/app/dashboards')))}>
            {t('dashboards.delete')}</Button>
        </div>
      </Dialog>
    </>
  );
}

function DashboardEditor({ dashboard, onDone }: { dashboard: DashboardDetail; onDone: () => void }) {
  const { t } = useTranslation();
  const label = useLabels();
  const datasets = useDatasets();
  const reports = useSavedReports();
  const save = useUpdateDashboard();
  const toast = useToast().show;
  const [name, setName] = useState(dashboard.name);
  const [description, setDescription] = useState(dashboard.description ?? '');
  const [visibility, setVisibility] = useState(dashboard.visibility);
  const [shares, setShares] = useState(() => (dashboard.shares ?? []).map((s) => ({ targetType: s.targetType, targetId: s.targetId })));
  const targets = useShareTargets(visibility === 'SHARED_TARGETED');
  const toggleShare = (targetType: 'ROLE' | 'DEPARTMENT', targetId: number) => setShares((ss) =>
    ss.some((s) => s.targetType === targetType && s.targetId === targetId) ? ss.filter((s) => !(s.targetType === targetType && s.targetId === targetId))
      : [...ss, { targetType, targetId }]);
  const [items, setItems] = useState<Item[]>(() => dashboard.widgets.map((w) => ({ key: String(w.id), input: toInput(w) })));
  const [editor, setEditor] = useState<{ key: string | null } | null>(null);
  const [f, setF] = useState<FilterState>(initialFilter);
  const [showSettings, setShowSettings] = useState(false);
  const filter = toDashFilter(f);
  const boxes: Box[] = items.map((i) => ({ key: i.key, x: i.input.x, y: i.input.y, w: i.input.w, h: i.input.h }));
  const applyBoxes = (bs: Box[]) => setItems((its) => its.map((i) => {
    const b = bs.find((x) => x.key === i.key)!;
    return { ...i, input: { ...i.input, x: b.x, y: b.y, w: b.w, h: b.h } };
  }));
  const inaccessible = dashboard.widgets.filter((w) => !w.accessible).length;

  const onSaveWidget = (w: WidgetInput) => {
    if (editor?.key) setItems((its) => its.map((i) => (i.key === editor.key ? { ...i, input: { ...w, x: i.input.x, y: i.input.y } } : i)));
    else {
      const key = `new-${++seq}`;
      const placed = compact([...boxes, { key, x: 0, y: bottom(boxes), w: w.w, h: w.h }], key);
      const b = placed.find((x) => x.key === key)!;
      setItems((its) => [...its, { key, input: { ...w, x: b.x, y: b.y } }]);
    }
    setEditor(null);
  };
  const submit = () => save.mutateAsync({ id: dashboard.id, rowVersion: dashboard.rowVersion, name, description: description || null, visibility,
    shares: visibility === 'SHARED_TARGETED' ? shares : [], widgets: items.map((i) => i.input) }).then(() => { toast({ tone: 'success', title: t('dashboards.savedToast') }); onDone(); }).catch(() => undefined);

  return (
    <>
      <div className="mb-3 flex items-center gap-2 rounded-lg border border-primary/30 bg-primary-soft/40 p-2 shadow-card">
        <span className="hidden text-sm font-medium text-ink sm:inline">{t('dashboards.editing')}</span>
        <Button onClick={() => setEditor({ key: null })} disabled={!datasets.data?.length} aria-label={t('dashboards.addWidget')} title={t('dashboards.addWidget')}>
          <Plus className="h-4 w-4" aria-hidden /><span className="hidden sm:inline">{t('dashboards.addWidget')}</span></Button>
        <Button variant="ghost" onClick={() => setShowSettings(true)} aria-label={t('dashboards.settings')} title={t('dashboards.settings')}>
          <Settings2 className="h-4 w-4" aria-hidden /><span className="hidden sm:inline">{t('dashboards.settings')}</span></Button>
        <span className="ml-auto hidden text-xs text-ink-muted lg:inline">{t('dashboards.keyboardHint')}</span>
        <Button className="ml-auto lg:ml-0" onClick={onDone} aria-label={t('dashboards.cancel')}><X className="h-4 w-4" aria-hidden /><span className="hidden sm:inline">{t('dashboards.cancel')}</span></Button>
        <Button variant="primary" loading={save.isPending} onClick={() => void submit()}><Save className="h-4 w-4" aria-hidden />{t('dashboards.save')}</Button>
      </div>
      {inaccessible > 0 && <p className="mb-2 text-caption text-warning-fg">{t('dashboards.inaccessibleOnSave', { n: inaccessible })}</p>}
      {save.isError && <div className="mb-3"><ErrorState error={save.error} /></div>}
      <FilterBar value={f} onChange={setF} onRefresh={() => undefined} />
      <DashboardGrid editing boxes={boxes} onChange={applyBoxes} render={(key) => {
        const it = items.find((i) => i.key === key)!;
        return (
          <PreviewWidget input={it.input} filter={filter} label={label} datasets={datasets.data} controls={(
            <>
              <IconButton size="sm" label={t('dashboards.editWidget')} icon={<Pencil aria-hidden />} onClick={() => setEditor({ key })} />
              <IconButton size="sm" label={t('dashboards.removeWidget')} icon={<Trash2 aria-hidden />} onClick={() => setItems((its) => its.filter((i) => i.key !== key))} />
            </>
          )} />
        );
      }} />
      {items.length === 0 && <EmptyState className="rounded-lg border border-dashed border-line" icon={<Plus />}>{t('dashboards.emptyEditor')}</EmptyState>}
      {editor && datasets.data && (
        <WidgetEditor initial={editor.key ? items.find((i) => i.key === editor.key)!.input : null} datasets={datasets.data} reports={reports.data ?? []}
          filter={filter} label={label} onSave={onSaveWidget} onClose={() => setEditor(null)} />
      )}
      <Dialog open={showSettings} title={t('dashboards.settings')} onClose={() => setShowSettings(false)}>
        <div className="flex flex-col gap-3">
          <Input label={t('dashboards.name')} value={name} maxLength={200} onChange={(e) => setName(e.target.value)} />
          <Input label={t('dashboards.description')} value={description} maxLength={1000} onChange={(e) => setDescription(e.target.value)} />
          <fieldset className="text-sm">
            <legend className="mb-1 font-medium text-ink">{t('dashboards.sharing')}</legend>
            {DASHBOARD_VISIBILITIES.map((v) => (
              <label key={v} className="flex items-center gap-2 py-0.5"><input type="radio" className="h-4 w-4 accent-primary" checked={visibility === v} onChange={() => setVisibility(v)} />
                {t(`dashboards.visibility.${v}`)}</label>
            ))}
            {visibility === 'SHARED_TARGETED' && (
              <div className="mt-2 flex max-h-48 flex-col gap-1.5 overflow-auto rounded-md border border-line p-2">
                {shares.filter((s) => s.targetType === 'USER').length > 0 && (
                  <p className="text-xs text-ink-muted">{t('dashboards.shareUsersKept', { n: shares.filter((s) => s.targetType === 'USER').length })}</p>
                )}
                <span className="text-xs font-medium">{t('dashboards.shareRoles')}</span>
                {(targets.data?.roles ?? []).map((r) => (
                  <Checkbox key={`r${r.id}`} label={r.name} checked={shares.some((s) => s.targetType === 'ROLE' && s.targetId === r.id)} onChange={() => toggleShare('ROLE', r.id)} />
                ))}
                {(targets.data?.departments.length ?? 0) > 0 && <span className="text-xs font-medium">{t('dashboards.shareDepartments')}</span>}
                {(targets.data?.departments ?? []).map((d) => (
                  <Checkbox key={`d${d.id}`} label={d.name} checked={shares.some((s) => s.targetType === 'DEPARTMENT' && s.targetId === d.id)}
                    onChange={() => toggleShare('DEPARTMENT', d.id)} />
                ))}
              </div>
            )}
            <p className="mt-1 text-xs text-ink-muted">{t('dashboards.sharedHint')}</p>
          </fieldset>
          <div className="flex justify-end"><Button variant="primary" onClick={() => setShowSettings(false)}>{t('dashboards.done')}</Button></div>
        </div>
      </Dialog>
      {save.isError && <span className="sr-only">{errorMessage(save.error)}</span>}
    </>
  );
}
