import { Home, LayoutGrid, LayoutTemplate, Plus, Share2 } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router';
import { Button, Card, Dialog, EmptyState, ErrorState, Input, Loading, PageHeader } from '../../../design-system';
import { formatDateTime } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import { useCreateDashboard, useCreateFromTemplate, useDashboards, useTemplates, type DashboardSummary } from '../dashboards/api';

/** "Dashboard động" (ADR-077): my dashboards and the shared ones; create blank or from a template. */
export function DashboardsPage() {
  const { t } = useTranslation();
  const nav = useNavigate();
  const manage = useCan('rpt.report.manage');
  const list = useDashboards();
  const templates = useTemplates();
  const create = useCreateDashboard();
  const fromTemplate = useCreateFromTemplate();
  const [blank, setBlank] = useState(false);
  const [name, setName] = useState('');

  if (list.isPending) return <Loading />;
  if (list.isError) return <ErrorState error={list.error} onRetry={() => void list.refetch()} />;
  const mine = list.data.filter((d) => d.isOwner);
  const shared = list.data.filter((d) => !d.isOwner);

  const tile = (d: DashboardSummary) => (
    <li key={d.id}>
      <Link to={`/app/dashboards/${d.id}`} className="block h-full rounded-lg border border-line bg-surface p-3 transition-[border-color,box-shadow] duration-fast hover:border-primary/50 hover:shadow-card focus-visible:outline focus-visible:outline-2 focus-visible:outline-focus">
        <div className="flex items-center gap-1.5 font-medium text-ink">
          {d.name}
          {d.isHome && <Home className="h-3.5 w-3.5 text-ink-muted" aria-label={t('dashboards.isHome')} />}
          {d.visibility !== 'PRIVATE' && <Share2 className="h-3.5 w-3.5 text-ink-muted" aria-label={t(`dashboards.visibility.${d.visibility}`)} />}
        </div>
        {d.description && <p className="mt-0.5 line-clamp-2 text-caption text-ink-muted">{d.description}</p>}
        <p className="num mt-1.5 text-footnote text-ink-subtle">
          {t('dashboards.widgetCount', { n: d.widgetCount })} · {d.isOwner ? t(`dashboards.visibility.${d.visibility}`) : t('dashboards.owner', { name: d.ownerName ?? `#${d.ownerUserId}` })}
          {' · '}{formatDateTime(d.updatedAt ?? d.createdAt)}
        </p>
      </Link>
    </li>
  );

  return (
    <>
      <PageHeader title={t('dashboards.title')} actions={manage && (
        <Button variant="primary" onClick={() => { setName(''); setBlank(true); }}><Plus className="h-4 w-4" aria-hidden />{t('dashboards.createBlank')}</Button>
      )} description={t('dashboards.hint')} />

      <div className="grid gap-4 lg:grid-cols-[2fr_1fr]">
        <div className="flex flex-col gap-4">
          <Card title={t('dashboards.mine')}>
            {mine.length === 0 ? <EmptyState size="sm" icon={<LayoutGrid />}>{t('dashboards.noneMine')}</EmptyState>
              : <ul className="grid gap-2 sm:grid-cols-2">{mine.map(tile)}</ul>}
          </Card>
          <Card title={t('dashboards.shared')}>
            {shared.length === 0 ? <EmptyState size="sm" icon={<Share2 />}>{t('dashboards.noneShared')}</EmptyState>
              : <ul className="grid gap-2 sm:grid-cols-2">{shared.map(tile)}</ul>}
          </Card>
        </div>
        {manage && (
          <Card title={<span className="flex items-center gap-1.5"><LayoutTemplate className="h-4 w-4" aria-hidden />{t('dashboards.templates')}</span>}>
            {templates.isError && <ErrorState error={templates.error} />}
            {fromTemplate.isError && <div className="mb-2"><ErrorState error={fromTemplate.error} /></div>}
            <ul className="flex flex-col gap-2">
              {(templates.data ?? []).map((tp) => (
                <li key={tp.code} className="rounded-lg border border-line p-3">
                  <div className="font-medium text-ink">{tp.name}</div>
                  <p className="text-caption text-ink-muted">{tp.description}</p>
                  <p className="num mt-1 text-footnote text-ink-subtle">
                    {tp.availableWidgetCount === tp.widgetCount ? t('dashboards.widgetCount', { n: tp.widgetCount })
                      : t('dashboards.templatePartial', { n: tp.availableWidgetCount, total: tp.widgetCount })}
                  </p>
                  <Button size="sm" className="mt-2" disabled={tp.availableWidgetCount === 0} loading={fromTemplate.isPending && fromTemplate.variables?.templateCode === tp.code}
                    onClick={() => fromTemplate.mutateAsync({ templateCode: tp.code }).then((d) => nav(`/app/dashboards/${d.id}`)).catch(() => undefined)}>
                    {t('dashboards.fromTemplate')}
                  </Button>
                </li>
              ))}
            </ul>
          </Card>
        )}
      </div>

      <Dialog open={blank} title={t('dashboards.createBlank')} onClose={() => setBlank(false)}>
        <form className="flex flex-col gap-3" onSubmit={(e) => {
          e.preventDefault();
          create.mutateAsync({ name, visibility: 'PRIVATE', widgets: [] }).then((d) => nav(`/app/dashboards/${d.id}`)).catch(() => undefined);
        }}>
          <Input label={t('dashboards.name')} value={name} required maxLength={200} onChange={(e) => setName(e.target.value)} />
          {create.isError && <ErrorState error={create.error} />}
          <div className="flex justify-end gap-2">
            <Button type="button" onClick={() => setBlank(false)}>{t('dashboards.cancel')}</Button>
            <Button type="submit" variant="primary" loading={create.isPending} disabled={!name.trim()}>{t('dashboards.create')}</Button>
          </div>
        </form>
      </Dialog>
    </>
  );
}
