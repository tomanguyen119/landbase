import { Building2, History } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  Badge, Button, ButtonLink, Card, Checkbox, DataTable, Dialog, EmptyState, ErrorState, PageHeader, Pagination, Select, Skeleton, Switch, Tabs,
  Textarea, useToast, type DataColumn, type Tone,
} from '../../../design-system';
import { MODULE_ICONS } from '../../../platform/businessModel/navModules';
import { formatDateTime } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import {
  type BizChange, type BizConfig, type EnterpriseTypeDef, type ModuleState, type RecommendationLevel, useApplyRecommendation, useBizCatalogue, useBizConfig,
  useBizHistory, useRecommendation, useSetLegalEntityProfile, useSetModule,
} from '../../../platform/businessModel/api';
import { useLegalEntities } from '../api';
import { AdminEyebrow } from '../components/Settings';

type Tab = 'setup' | 'modules' | 'entities' | 'history';
const LEVEL_TONE: Record<RecommendationLevel, Tone> = { CORE: 'info', REQUIRED: 'primary', RECOMMENDED: 'success', OPTIONAL: 'neutral' };

/**
 * "Mô hình kinh doanh" (ADR-112): the business model(s) of the enterprise, which business modules the menu shows, per-legal-entity models of a
 * group, and the versioned history. Applying a recommendation only turns modules on / off (menus); roles, workflows, dashboards and reports are
 * suggestions linking to their own screens – nothing is created and no permission is granted here.
 */
export function BusinessModelPage() {
  const { t } = useTranslation();
  const config = useBizConfig();
  const catalogue = useBizCatalogue();
  const [tab, setTab] = useState<Tab | null>(null);
  if (config.isPending || catalogue.isPending) return <Card><Skeleton lines={8} /></Card>;
  if (config.isError) return <ErrorState error={config.error} onRetry={() => void config.refetch()} />;
  if (catalogue.isError) return <ErrorState error={catalogue.error} onRetry={() => void catalogue.refetch()} />;
  const current: Tab = tab ?? (config.data.setupCompletedAt ? 'modules' : 'setup');
  const types = catalogue.data.enterpriseTypes;
  const typeName = (code: string) => types.find((x) => x.code === code)?.name ?? code;
  return (
    <div className="flex flex-col gap-4">
      <PageHeader eyebrow={<AdminEyebrow />} title={t('bizModel.title')} description={t('bizModel.hint')} />
      <Card>
        <div className="flex flex-wrap items-center gap-2 text-sm">
          <span className="text-ink-muted">{t('bizModel.currentTypes')}</span>
          {config.data.enterpriseTypes.length === 0 ? <Badge tone="warning">{t('bizModel.notSetUp')}</Badge>
            : config.data.enterpriseTypes.map((c) => <Badge key={c} tone={c === config.data.primaryEnterpriseType ? 'primary' : 'neutral'}>{typeName(c)}</Badge>)}
          <span className="num ml-auto text-caption text-ink-muted">{t('bizModel.version', { no: config.data.versionNo, catalogue: config.data.catalogueVersion })}</span>
        </div>
      </Card>
      <Tabs label={t('bizModel.title')} value={current} onChange={setTab} items={[
        { id: 'setup', label: t('bizModel.tabs.setup') }, { id: 'modules', label: t('bizModel.tabs.modules') },
        { id: 'entities', label: t('bizModel.tabs.entities') }, { id: 'history', label: t('bizModel.tabs.history') },
      ]}>
        <div className="pt-4">
          {current === 'setup' && <SetupWizard config={config.data} types={types} onDone={() => setTab('modules')} />}
          {current === 'modules' && <ModulesTab config={config.data} />}
          {current === 'entities' && <EntitiesTab config={config.data} types={types} />}
          {current === 'history' && <HistoryTab />}
        </div>
      </Tabs>
    </div>
  );
}

/** Three steps: choose the business models → review the recommendation → confirm with a reason. */
function SetupWizard({ config, types, onDone }: { config: BizConfig; types: EnterpriseTypeDef[]; onDone: () => void }) {
  const { t } = useTranslation();
  const can = useCan('core.bizconfig.manage');
  const toast = useToast();
  const [step, setStep] = useState(1);
  const [chosen, setChosen] = useState<string[]>(config.enterpriseTypes);
  const [primary, setPrimary] = useState(config.primaryEnterpriseType ?? '');
  const [disableOthers, setDisableOthers] = useState(!config.setupCompletedAt);
  const [reason, setReason] = useState('');
  const rec = useRecommendation(step >= 2 ? chosen : []);
  const apply = useApplyRecommendation();
  const ordered = types.filter((x) => chosen.includes(x.code)).map((x) => x.code);
  const toggle = (code: string) => setChosen((c) => (c.includes(code) ? c.filter((x) => x !== code) : [...c, code]));
  return (
    <div className="flex flex-col gap-4">
      <ol className="flex flex-wrap gap-2 text-sm" aria-label={t('bizModel.wizard.steps')}>
        {[1, 2, 3].map((n) => (
          <li key={n} aria-current={step === n ? 'step' : undefined}>
            <Badge tone={step === n ? 'primary' : step > n ? 'success' : 'neutral'}>{t(`bizModel.wizard.step${n}`)}</Badge>
          </li>
        ))}
      </ol>
      {step === 1 && (
        <Card title={t('bizModel.wizard.step1')} description={t('bizModel.wizard.step1Hint')}>
          <div className="grid gap-3 md:grid-cols-2">
            {types.map((x) => (
              <Checkbox key={x.code} checked={chosen.includes(x.code)} onChange={() => toggle(x.code)} label={x.name} description={x.description} />
            ))}
          </div>
          {ordered.length > 1 && (
            <div className="mt-4 max-w-sm">
              <Select label={t('bizModel.primary')} value={primary || ordered[0]} onChange={(e) => setPrimary(e.target.value)}
                options={ordered.map((c) => ({ value: c, label: types.find((x) => x.code === c)!.name }))} />
            </div>
          )}
          <div className="mt-4 flex justify-end">
            <Button variant="primary" disabled={ordered.length === 0} onClick={() => setStep(2)}>{t('bizModel.wizard.next')}</Button>
          </div>
        </Card>
      )}
      {step === 2 && (
        rec.isPending ? <Card><Skeleton lines={8} /></Card> : rec.isError ? <ErrorState error={rec.error} onRetry={() => void rec.refetch()} /> : (
          <>
            <Card title={t('bizModel.rec.modules')} description={t('bizModel.rec.modulesHint')} padding="none">
              <DataTable caption={t('bizModel.rec.modules')} rows={rec.data.modules} rowKey={(m) => m.key} columns={[
                { key: 'name', header: t('bizModel.module'), value: (m) => m.name },
                { key: 'group', header: t('bizModel.menuGroup'), value: (m) => m.menuGroup },
                { key: 'level', header: t('bizModel.rec.level'), cell: (m) => <Badge size="sm" tone={LEVEL_TONE[m.level]}>{t(`bizModel.level.${m.level}`)}</Badge> },
                { key: 'now', header: t('bizModel.rec.now'), cell: (m) => (m.currentlyEnabled ? t('bizModel.on') : t('bizModel.off')) },
              ]} />
            </Card>
            <Card title={t('bizModel.rec.suggestions')} description={t('bizModel.rec.suggestionsHint')}>
              <div className="grid gap-4 md:grid-cols-2">
                <Suggestions title={t('bizModel.rec.roles')} link="/app/admin/roles" linkLabel={t('bizModel.rec.openRoles')}
                  items={rec.data.roles.map((r) => ({ key: r.code, text: `${r.name} (${r.code})`, badge: r.existsInTenant ? t('bizModel.rec.exists') : t('bizModel.rec.missing'),
                    tone: r.existsInTenant ? 'success' : 'warning' }))} />
                <Suggestions title={t('bizModel.rec.workflows')} link="/app/admin/workflows" linkLabel={t('bizModel.rec.openWorkflows')}
                  items={rec.data.workflows.map((w) => ({ key: w.code, text: w.code }))} />
                <Suggestions title={t('bizModel.rec.dashboards')} link="/app/dashboards" linkLabel={t('bizModel.rec.openDashboards')}
                  items={rec.data.dashboards.map((w) => ({ key: w.code, text: w.code }))} />
                <Suggestions title={t('bizModel.rec.reports')} link="/app/report-studio" linkLabel={t('bizModel.rec.openReports')}
                  items={rec.data.reports.map((w) => ({ key: w.code, text: w.code }))} />
              </div>
            </Card>
            {rec.data.gaps.length > 0 && (
              <Card title={t('bizModel.rec.gaps')} description={t('bizModel.rec.gapsHint')}>
                <ul className="list-disc space-y-1 pl-5 text-sm">{rec.data.gaps.map((g) => <li key={g}>{g}</li>)}</ul>
              </Card>
            )}
            <div className="flex justify-between">
              <Button onClick={() => setStep(1)}>{t('bizModel.wizard.back')}</Button>
              <Button variant="primary" onClick={() => setStep(3)} disabled={!can}>{t('bizModel.wizard.next')}</Button>
            </div>
          </>
        )
      )}
      {step === 3 && (
        <Card title={t('bizModel.wizard.step3')} description={t('bizModel.wizard.step3Hint')}>
          <form className="grid gap-3" onSubmit={(e) => {
            e.preventDefault();
            apply.mutate({ enterpriseTypes: ordered, primaryEnterpriseType: primary || ordered[0], disableNotRecommended: disableOthers, reason: reason.trim(),
              notes: config.notes ?? undefined, expectedVersionNo: config.versionNo }, {
              onSuccess: (r) => {
                toast.show({ title: t('bizModel.applied', { on: r.enabled.length, off: r.disabled.length }) });
                onDone();
              },
            });
          }}>
            <Switch checked={disableOthers} onChange={setDisableOthers} label={t('bizModel.wizard.disableOthers')} description={t('bizModel.wizard.disableOthersHint')} />
            <Textarea label={t('bizModel.reason')} required minLength={5} maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)}
              hint={t('bizModel.reasonHint')} />
            {apply.isError && <ErrorState error={apply.error} />}
            <div className="flex justify-between">
              <Button type="button" onClick={() => setStep(2)}>{t('bizModel.wizard.back')}</Button>
              <Button variant="primary" type="submit" loading={apply.isPending} disabled={!can || reason.trim().length < 5}>{t('bizModel.wizard.apply')}</Button>
            </div>
          </form>
        </Card>
      )}
    </div>
  );
}

function Suggestions({ title, items, link, linkLabel }: {
  title: string; items: { key: string; text: string; badge?: string; tone?: Tone }[]; link: string; linkLabel: string;
}) {
  const { t } = useTranslation();
  return (
    <section className="flex flex-col gap-2">
      <h3 className="text-sm font-semibold text-ink">{title}</h3>
      {items.length === 0 ? <p className="text-caption text-ink-muted">{t('bizModel.rec.none')}</p> : (
        <ul className="flex flex-wrap gap-1.5">
          {items.map((i) => (
            <li key={i.key}><Badge size="sm" tone={i.tone ?? 'neutral'} title={i.badge}>{i.text}{i.badge ? ` · ${i.badge}` : ''}</Badge></li>
          ))}
        </ul>
      )}
      <div><ButtonLink to={link}>{linkLabel}</ButtonLink></div>
    </section>
  );
}

function ModulesTab({ config }: { config: BizConfig }) {
  const { t } = useTranslation();
  const can = useCan('core.bizconfig.manage');
  const [editing, setEditing] = useState<ModuleState | null>(null);
  const name = (k: string) => config.modules.find((m) => m.key === k)?.name ?? k;
  const columns: DataColumn<ModuleState>[] = [
    { key: 'name', header: t('bizModel.module'), cell: (m) => {
      const Icon = (MODULE_ICONS as Record<string, (typeof MODULE_ICONS)[keyof typeof MODULE_ICONS] | undefined>)[m.key];
      return (
        <span className="flex items-start gap-2">
          {Icon && <Icon className="mt-0.5 h-4 w-4 shrink-0 text-ink-muted" />}
          <span className="flex flex-col">
            <span className="font-medium text-ink">{m.name}</span>
            <span className="text-caption text-ink-muted">{m.description}</span>
          </span>
        </span>
      );
    } },
    { key: 'group', header: t('bizModel.menuGroup'), value: (m) => m.menuGroup },
    { key: 'deps', header: t('bizModel.dependsOn'), value: (m) => m.dependsOn.map(name).join(', ') || '–' },
    { key: 'reason', header: t('bizModel.lastReason'), cell: (m) => m.reason ? (
      <span className="text-caption">{m.reason}{m.changedAt && <span className="num block text-ink-muted">{formatDateTime(m.changedAt)}</span>}</span>
    ) : '–' },
    { key: 'state', header: t('bizModel.state'), cell: (m) => m.isCore ? <Badge size="sm" tone="info">{t('bizModel.core')}</Badge> : (
      <Switch size="sm" checked={m.enabled} disabled={!can} label={m.enabled ? t('bizModel.on') : t('bizModel.off')} onChange={() => setEditing(m)} />
    ) },
  ];
  return (
    <Card title={t('bizModel.tabs.modules')} description={t('bizModel.modulesHint')} padding="none">
      <DataTable caption={t('bizModel.tabs.modules')} rows={config.modules} rowKey={(m) => m.key} columns={columns} />
      {editing && <ModuleDialog module={editing} versionNo={config.versionNo} onClose={() => setEditing(null)} />}
    </Card>
  );
}

function ModuleDialog({ module, versionNo, onClose }: { module: ModuleState; versionNo: number; onClose: () => void }) {
  const { t } = useTranslation();
  const set = useSetModule();
  const [reason, setReason] = useState('');
  const enable = !module.enabled;
  return (
    <Dialog open title={enable ? t('bizModel.enableTitle', { name: module.name }) : t('bizModel.disableTitle', { name: module.name })} onClose={onClose}>
      <form className="grid gap-3" onSubmit={(e) => {
        e.preventDefault();
        set.mutate({ key: module.key, enabled: enable, reason: reason.trim(), expectedVersionNo: versionNo }, { onSuccess: onClose });
      }}>
        <p className="text-sm text-ink-muted">{enable ? t('bizModel.enableHint') : t('bizModel.disableHint')}</p>
        <Textarea label={t('bizModel.reason')} required minLength={5} maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} />
        {set.isError && <ErrorState error={set.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button variant="primary" type="submit" loading={set.isPending} disabled={reason.trim().length < 5}>{t('admin.save')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

function EntitiesTab({ config, types }: { config: BizConfig; types: EnterpriseTypeDef[] }) {
  const { t } = useTranslation();
  const can = useCan('core.bizconfig.manage');
  const les = useLegalEntities();
  const [editing, setEditing] = useState<{ id: number; name: string } | null>(null);
  const own = (id: number) => config.legalEntityProfiles.find((p) => p.legalEntityId === id)?.enterpriseTypes ?? [];
  const typeName = (c: string) => types.find((x) => x.code === c)?.name ?? c;
  if (les.isPending) return <Card><Skeleton lines={4} /></Card>;
  if (les.isError) return <ErrorState error={les.error} onRetry={() => void les.refetch()} />;
  return (
    <Card title={t('bizModel.tabs.entities')} description={t('bizModel.entitiesHint')} padding="none">
      {les.data.length === 0 ? <EmptyState icon={<Building2 />}>{t('bizModel.noEntities')}</EmptyState> : (
        <DataTable caption={t('bizModel.tabs.entities')} rows={les.data} rowKey={(l) => l.id} columns={[
          { key: 'code', header: t('bizModel.legalEntity'), value: (l) => `${l.legalEntityCode} – ${l.legalName}` },
          { key: 'types', header: t('bizModel.enterpriseTypes'), cell: (l) => own(l.id).length === 0
            ? <span className="text-ink-muted">{t('bizModel.inherit')}</span>
            : <span className="flex flex-wrap gap-1">{own(l.id).map((c) => <Badge key={c} size="sm">{typeName(c)}</Badge>)}</span> },
          { key: 'edit', header: <span className="sr-only">{t('bizModel.edit')}</span>, align: 'right', cell: (l) => can && (
            <Button size="sm" onClick={() => setEditing({ id: l.id, name: l.legalName })}>{t('bizModel.edit')}</Button>
          ) },
        ]} />
      )}
      {editing && <EntityDialog entity={editing} initial={own(editing.id)} types={types} versionNo={config.versionNo} onClose={() => setEditing(null)} />}
    </Card>
  );
}

function EntityDialog({ entity, initial, types, versionNo, onClose }: {
  entity: { id: number; name: string }; initial: string[]; types: EnterpriseTypeDef[]; versionNo: number; onClose: () => void;
}) {
  const { t } = useTranslation();
  const set = useSetLegalEntityProfile();
  const [chosen, setChosen] = useState<string[]>(initial);
  const [reason, setReason] = useState('');
  return (
    <Dialog open title={t('bizModel.entityTitle', { name: entity.name })} onClose={onClose}>
      <form className="grid gap-3" onSubmit={(e) => {
        e.preventDefault();
        set.mutate({ legalEntityId: entity.id, enterpriseTypes: types.filter((x) => chosen.includes(x.code)).map((x) => x.code), reason: reason.trim(),
          expectedVersionNo: versionNo }, { onSuccess: onClose });
      }}>
        <p className="text-sm text-ink-muted">{t('bizModel.entityHint')}</p>
        <div className="grid gap-2">
          {types.map((x) => (
            <Checkbox key={x.code} label={x.name} checked={chosen.includes(x.code)}
              onChange={() => setChosen((c) => (c.includes(x.code) ? c.filter((y) => y !== x.code) : [...c, x.code]))} />
          ))}
        </div>
        <Textarea label={t('bizModel.reason')} required minLength={5} maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} />
        {set.isError && <ErrorState error={set.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>{t('app.cancel')}</Button>
          <Button variant="primary" type="submit" loading={set.isPending} disabled={reason.trim().length < 5}>{t('admin.save')}</Button>
        </div>
      </form>
    </Dialog>
  );
}

const show = (v: unknown) => (v === null || v === undefined ? '–' : JSON.stringify(v));

function HistoryTab() {
  const { t } = useTranslation();
  const [page, setPage] = useState(1);
  const q = useBizHistory(page);
  const columns: DataColumn<BizChange>[] = [
    { key: 'v', header: t('bizModel.history.version'), numeric: true, value: (c) => c.versionNo },
    { key: 'at', header: t('bizModel.history.at'), cell: (c) => <span className="num whitespace-nowrap">{formatDateTime(c.changedAt)}</span> },
    { key: 'by', header: t('bizModel.history.by'), value: (c) => c.changedByName ?? `#${c.changedBy}` },
    { key: 'type', header: t('bizModel.history.type'), cell: (c) => (
      <span>{t(`bizModel.change.${c.changeType}`)}{c.moduleKey && <span className="font-mono text-caption"> · {c.moduleKey}</span>}</span>
    ) },
    { key: 'before', header: t('bizModel.history.before'), cell: (c) => <code className="break-all text-caption">{show(c.before)}</code> },
    { key: 'after', header: t('bizModel.history.after'), cell: (c) => <code className="break-all text-caption">{show(c.after)}</code> },
    { key: 'reason', header: t('bizModel.reason'), value: (c) => c.reason },
  ];
  return (
    <Card title={t('bizModel.tabs.history')} description={t('bizModel.historyHint')} padding="none">
      {q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} /> : (
        <>
          <DataTable caption={t('bizModel.tabs.history')} rows={q.data?.items ?? []} rowKey={(c) => c.versionNo} columns={columns} loading={q.isPending}
            empty={<EmptyState icon={<History />}>{t('bizModel.history.empty')}</EmptyState>} />
          {q.data && q.data.total > q.data.pageSize && (
            <div className="p-3"><Pagination page={page} pageSize={q.data.pageSize} total={q.data.total} onPageChange={setPage} /></div>
          )}
        </>
      )}
    </Card>
  );
}

