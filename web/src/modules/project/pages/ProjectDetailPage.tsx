import { AlertTriangle, Columns3, ExternalLink, FileCheck2, Grid3x3, Landmark, Pencil, Plus, RefreshCw, ShieldCheck } from 'lucide-react';
import { useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams, useSearchParams } from 'react-router';
import {
  Badge, Button, ButtonLink, Card, DataTable, EmptyState, ErrorState, IconButton, Loading, PageHeader, Skeleton, Tabs, Timeline, type DataColumn,
  type TabItem,
} from '../../../design-system';
import { AdminUnitLabel } from '../../../domain-ui/AdminUnitPicker';
import { AiContextActions } from '../../../domain-ui/AiContextActions';
import { CustomFieldsSection } from '../../../domain-ui/CustomFieldsSection';
import { codeLabel, formatArea, formatDate, formatNumber, formatVnd } from '../../../platform/format';
import { HttpError } from '../../../platform/http/errors';
import { useCan } from '../../../platform/permissions/useCan';
import {
  headlineCase, useMembers, useProject, useProjectBudget, useProjectInvestmentCases, useProjectLegalDocuments, useSubdivisionTree, type Member,
  type Phase, type ProjectInvestmentCase, type ProjectLegalDocument, type Subdivision,
} from '../api';
import { ProjectLifecycle } from '../components/ProjectLifecycle';
import { SalesMix } from '../components/SalesMix';
import { gateLevelCounts, gateTone, phaseProgress, phaseStatusTone, projectStatusTargets, projectStatusTone, type StatusTone } from '../status';
import { PhaseForm, ProjectForm, SubdivisionForm } from './ProjectForms';
import { ProjectStatusDialog } from './ProjectStatusDialog';
import { SubdivisionLayoutDialog } from './SubdivisionLayoutDialog';

type TabId = 'overview' | 'lifecycle' | 'structure' | 'legal' | 'investment' | 'members';
const TAB_IDS: readonly TabId[] = ['overview', 'lifecycle', 'structure', 'legal', 'investment', 'members'];

const flatten = (nodes: Subdivision[]): Subdivision[] => nodes.flatMap((n) => [n, ...flatten(n.children ?? [])]);
const withDepth = (nodes: Subdivision[], depth = 0): { s: Subdivision; depth: number }[] =>
  nodes.flatMap((n) => [{ s: n, depth }, ...withDepth(n.children ?? [], depth + 1)]);

/** One key figure in the header strip: label, value in tabular figures, optional sub-line. */
function Fact({ label, value, sub }: { label: string; value: ReactNode; sub?: ReactNode }) {
  return (
    <div className="min-w-0 rounded-lg border border-line bg-surface px-4 py-3 shadow-card">
      <dt className="truncate text-caption text-ink-muted">{label}</dt>
      <dd className="num mt-0.5 truncate text-headline text-ink">{value}</dd>
      {sub && <dd className="truncate text-footnote text-ink-muted">{sub}</dd>}
    </div>
  );
}

function Progress({ done, total, label }: { done: number; total: number; label: string }) {
  const pct = total > 0 ? Math.round((done / total) * 100) : 0;
  return (
    <div className="flex flex-col gap-1">
      <div className="flex items-baseline justify-between gap-2 text-caption text-ink-muted">
        <span>{label}</span>
        <span className="num">{done}/{total}</span>
      </div>
      <div role="progressbar" aria-label={label} aria-valuemin={0} aria-valuemax={total} aria-valuenow={done}
        className="h-2 w-full overflow-hidden rounded-full bg-surface-2">
        <span className="block h-full rounded-full bg-primary transition-[width] duration-slow ease-standard" style={{ width: `${pct}%` }} />
      </div>
    </div>
  );
}

function PhaseTimeline({ phases }: { phases: Phase[] }) {
  const { t } = useTranslation();
  if (phases.length === 0) return <p className="text-sm text-ink-muted">{t('project.noPhases')}</p>;
  return (
    <Timeline label={t('project.phases')} items={[...phases].sort((a, b) => a.sortOrder - b.sortOrder).map((ph) => ({
      key: ph.id,
      title: <span><span className="num font-mono text-caption text-ink-muted">{ph.phaseCode}</span> · {ph.phaseName}</span>,
      aside: <Badge size="sm" tone={phaseStatusTone(ph.status)}>{t(`project.phaseStatus.${ph.status}`, { defaultValue: ph.status })}</Badge>,
      meta: <span className="num">{formatDate(ph.plannedStart)} – {formatDate(ph.plannedEnd)}</span>,
    }))} />
  );
}

function GateSummary({ tree }: { tree: Subdivision[] }) {
  const { t } = useTranslation();
  const counts = gateLevelCounts(tree);
  if (counts.length === 0) return <p className="text-sm text-ink-muted">{t('project.noSubdivisions')}</p>;
  return (
    <ul className="flex flex-wrap gap-2" aria-label={t('project.legalGate')}>
      {counts.map((c) => (
        <li key={c.level}>
          <Badge tone={gateTone(c.level)} dot>
            {t(`legal.levels.${c.level}`, { defaultValue: c.level })}: <span className="num">{formatNumber(c.count)}</span>
          </Badge>
        </li>
      ))}
    </ul>
  );
}

const docTone = (s: string) => (s === 'VERIFIED' ? 'success' : s === 'EXPIRED' || s === 'REVOKED' ? 'danger' : s === 'DRAFT' ? 'warning' : 'neutral');

function LegalDocuments({ projectId }: { projectId: number }) {
  const { t } = useTranslation();
  const q = useProjectLegalDocuments(projectId, true);
  if (q.isPending) return <Skeleton lines={4} />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const items = q.data.items;
  const byStatus = new Map<string, number>();
  for (const d of items) byStatus.set(d.status, (byStatus.get(d.status) ?? 0) + 1);
  const expired = items.filter((d) => d.isExpired).length;
  const columns: DataColumn<ProjectLegalDocument>[] = [
    { key: 'no', header: t('legal.documentNo'), value: (d) => d.documentNo, cell: (d) => <span className="num font-mono text-caption">{d.documentNo}</span> },
    { key: 'type', header: t('legal.docType'), value: (d) => d.typeName },
    { key: 'issued', header: t('legal.issuedDate'), value: (d) => d.issuedDate, cell: (d) => <span className="num">{formatDate(d.issuedDate)}</span>, sortable: true },
    {
      key: 'expiry', header: t('legal.expiry'), value: (d) => d.expiryDate, sortable: true,
      cell: (d) => <span className={d.isExpired ? 'num font-medium text-danger-fg' : 'num'}>{formatDate(d.expiryDate)}</span>,
    },
    { key: 'status', header: t('legal.status'), cell: (d) => <Badge size="sm" tone={docTone(d.status)}>{t(`legal.docStatuses.${d.status}`, { defaultValue: d.status })}</Badge> },
  ];
  return (
    <div className="flex flex-col gap-3">
      <div className="flex flex-wrap items-center gap-2">
        <span className="num text-sm text-ink">{t('project.legalDocsTotal', { count: q.data.total, n: formatNumber(q.data.total) })}</span>
        {[...byStatus.entries()].map(([s, n]) => (
          <Badge key={s} size="sm" tone={docTone(s)}>{t(`legal.docStatuses.${s}`, { defaultValue: s })}: <span className="num">{n}</span></Badge>
        ))}
        {expired > 0 && (
          <Badge size="sm" tone="danger" icon={<AlertTriangle />}>{t('project.legalExpired', { count: expired })}</Badge>
        )}
      </div>
      {items.length === 0 ? (
        <EmptyState size="sm" icon={<FileCheck2 />} description={t('project.noLegalDocs')} />
      ) : (
        <DataTable caption={t('project.legalDocs')} columns={columns} rows={items} rowKey={(d) => d.id} density="compact" />
      )}
      {q.data.total > items.length && <p className="text-caption text-ink-muted">{t('project.shownOf', { shown: items.length, total: q.data.total })}</p>}
    </div>
  );
}

function caseTone(status: string): StatusTone {
  return status === 'APPROVED' ? 'success' : status === 'PENDING_APPROVAL' ? 'warning' : 'neutral';
}

function InvestmentCases({ projectId }: { projectId: number }) {
  const { t } = useTranslation();
  const q = useProjectInvestmentCases(projectId, true);
  if (q.isPending) return <Skeleton lines={3} />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  if (q.data.length === 0) return <p className="text-sm text-ink-muted">{t('project.noInvestmentCases')}</p>;
  const head = headlineCase(q.data);
  const columns: DataColumn<ProjectInvestmentCase>[] = [
    { key: 'no', header: t('ivm.caseNo'), value: (c) => c.caseNo, cell: (c) => <span className="num font-mono text-caption">{c.caseNo}</span> },
    { key: 'title', header: t('ivm.title'), value: (c) => c.title },
    { key: 'status', header: t('project.status'), cell: (c) => <Badge size="sm" tone={caseTone(c.status)} dot>{t(`ivm.status.${c.status}`, { defaultValue: c.status })}</Badge> },
    { key: 'total', header: t('project.investmentTotal'), numeric: true, value: (c) => c.totalInvestment, cell: (c) => formatVnd(c.totalInvestment) },
    { key: 'profit', header: t('project.investmentProfit'), numeric: true, value: (c) => c.expectedProfit, cell: (c) => formatVnd(c.expectedProfit) },
  ];
  return (
    <div className="flex flex-col gap-3">
      {head ? (
        <>
          <p className="text-caption text-ink-muted">{t('project.investmentHeadline', { no: head.caseNo, date: formatDate(head.approvedAt) })}</p>
          <dl className="grid grid-cols-2 gap-3 lg:grid-cols-5">
            <Fact label={t('project.investmentTotal')} value={formatVnd(head.totalInvestment)} />
            <Fact label={t('project.investmentRevenue')} value={formatVnd(head.expectedRevenue)} />
            <Fact label={t('project.investmentProfit')} value={formatVnd(head.expectedProfit)} />
            <Fact label={t('ivm.irr')} value={head.irrPct === null ? '—' : `${formatNumber(head.irrPct)} %`} />
            <Fact label={t('ivm.payback')} value={head.paybackMonths === null ? '—' : formatNumber(head.paybackMonths)} />
          </dl>
        </>
      ) : (
        <p className="text-sm text-ink-muted">{t('project.noApprovedCase')}</p>
      )}
      <DataTable caption={t('project.investmentCases')} columns={columns} rows={q.data} rowKey={(c) => c.id} density="compact" />
      <p className="text-footnote text-ink-muted">{t('project.investmentNote')}</p>
    </div>
  );
}

function BudgetFacts({ projectId }: { projectId: number }) {
  const { t } = useTranslation();
  const q = useProjectBudget(projectId, true);
  if (q.isPending) return <Skeleton lines={3} />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const b = q.data;
  return (
    <div className="flex flex-col gap-3">
      {b.budgetId === null ? (
        <p className="text-sm text-ink-muted">{t('project.noBudget')}</p>
      ) : (
        <p className="text-caption text-ink-muted">{t('project.budgetVersion', { no: b.versionNo })}</p>
      )}
      <dl className="grid grid-cols-2 gap-3 lg:grid-cols-5">
        <Fact label={t('bud.measures.budget')} value={formatVnd(b.budgetAmount)} />
        <Fact label={t('bud.measures.committed')} value={formatVnd(b.committedAmount)}
          sub={b.committedPercent !== null ? t('project.committedPct', { pct: formatNumber(b.committedPercent) }) : undefined} />
        <Fact label={t('bud.measures.actual')} value={formatVnd(b.actualAmount)} />
        <Fact label={t('bud.measures.paid')} value={formatVnd(b.paidAmount)} />
        <Fact label={t('bud.measures.remaining')} value={formatVnd(b.remainingAmount)} />
      </dl>
      {b.overBudget && (
        <p role="note" className="flex items-start gap-2 rounded-md border border-danger/20 bg-danger-soft p-2 text-caption text-danger-fg">
          <AlertTriangle className="mt-0.5 h-3.5 w-3.5 shrink-0" aria-hidden />
          {t('bud.overBudget')}
        </p>
      )}
      <p className="text-footnote text-ink-muted">{t('bud.comparisonNote')}</p>
    </div>
  );
}

export function ProjectDetailPage() {
  const { t } = useTranslation();
  const id = Number(useParams().id);
  const [params, setParams] = useSearchParams();
  const project = useProject(id);
  const tree = useSubdivisionTree(id);
  const canSeeInventory = useCan('prop.property.view');
  // GET /prj/projects/{id}/members requires prj.member.manage on the server; without it the request is a 403, so it is not sent.
  const canMembers = useCan('prj.member.manage');
  const members = useMembers(id, canMembers);
  const canEdit = useCan('prj.project.update');
  const canStructure = useCan('prj.structure.manage');
  const canGate = useCan('lgl.salesgate.view');
  const canStatus = useCan('prj.project.status.change');
  const canLegal = useCan('lgl.document.view');
  const canBudget = useCan('bud.budget.view');
  const canCases = useCan('ivm.case.view');
  const canLifecycle = useCan('prj.lifecycle.manage');
  const [editing, setEditing] = useState(false);
  const [changingStatus, setChangingStatus] = useState(false);
  const [sub, setSub] = useState<Subdivision | 'new' | null>(null);
  const [layoutOf, setLayoutOf] = useState<Subdivision | null>(null);
  const [phase, setPhase] = useState<Phase | 'new' | null>(null);
  const tabParam = params.get('tab') as TabId | null;
  const tab: TabId = tabParam && TAB_IDS.includes(tabParam) && (tabParam !== 'members' || canMembers) ? tabParam : 'overview';
  const setTab = (v: TabId) => {
    const next = new URLSearchParams(params);
    if (v === 'overview') next.delete('tab'); else next.set('tab', v);
    setParams(next, { replace: true });
  };

  if (project.isPending) return <Loading />;
  if (project.isError) return <ErrorState error={project.error} onRetry={() => void project.refetch()} />;
  const p = project.data;
  const phases = p.phases ?? [];
  const prog = phaseProgress(phases);
  const subCount = tree.data ? flatten(tree.data).length : undefined;

  const items: TabItem<TabId>[] = [
    { id: 'overview', label: t('project.tabs.overview') },
    { id: 'lifecycle', label: t('audit02.tab') },
    { id: 'structure', label: t('project.tabs.structure'), badge: subCount },
    { id: 'legal', label: t('project.tabs.legal') },
    { id: 'investment', label: t('project.tabs.investment') },
    ...(canMembers ? [{ id: 'members' as const, label: t('project.tabs.members'), badge: members.data?.length }] : []),
  ];

  return (
    <>
      <PageHeader
        eyebrow={t('project.list')}
        title={p.projectName}
        actions={
          <>
            {canEdit && <Button icon={<Pencil className="h-4 w-4" aria-hidden />} onClick={() => setEditing(true)}>{t('project.edit')}</Button>}
            {canStatus && projectStatusTargets(p.status).length > 0 && (
              <Button icon={<RefreshCw className="h-4 w-4" aria-hidden />} onClick={() => setChangingStatus(true)}>{t('bizGaps.project.changeStatus')}</Button>
            )}
            {canSeeInventory && <ButtonLink variant="primary" to={`/app/inventory/${p.id}`} icon={<Grid3x3 className="h-4 w-4" aria-hidden />}>{t('project.openInventory')}</ButtonLink>}
          </>
        }
      >
        <span className="flex flex-wrap items-center gap-2">
          <Badge tone={projectStatusTone(p.status)} dot>{t(`bizGaps.projectStatuses.${p.status}`, { defaultValue: p.status })}</Badge>
          <span className="num font-mono">{p.projectCode}</span>
          <span aria-hidden>·</span>
          <span>{codeLabel(t, 'project.types', p.projectType)}</span>
          {p.address && (<><span aria-hidden>·</span><span className="truncate">{p.address}</span></>)}
        </span>
      </PageHeader>
      <AiContextActions entity={{ type: 'prj.Project', id: p.id, label: `${p.projectCode} – ${p.projectName}` }} />

      <dl className="mb-6 grid grid-cols-2 gap-3 md:grid-cols-3 xl:grid-cols-6" aria-label={t('project.keyFacts')}>
        <Fact label={t('project.landArea')} value={formatArea(p.landAreaM2)} />
        <Fact label={t('project.grossFloorArea')} value={formatArea(p.grossFloorAreaM2)} />
        <Fact label={t('project.plannedUnits')} value={formatNumber(p.plannedUnits)} />
        <Fact label={t('project.startDate')} value={formatDate(p.startDate)} />
        <Fact label={t('project.handover')} value={formatDate(p.expectedHandoverDate)} />
        <Fact label={t('project.phases')} value={`${prog.done}/${prog.total}`} sub={t('project.phasesDone')} />
      </dl>

      <Tabs items={items} value={tab} onChange={setTab} label={t('project.tabsLabel')}>
        {tab === 'overview' && (
          <div className="grid gap-4 lg:grid-cols-3">
            <Card title={t('project.facts')}>
              <dl className="grid grid-cols-[auto_1fr] gap-x-4 gap-y-2 text-sm">
                <dt className="text-ink-muted">{t('project.province')}</dt>
                <dd><AdminUnitLabel code={p.provinceCode} name={p.provinceName} status={p.addressCodeStatus} /></dd>
                <dt className="text-ink-muted">{t('project.ward')}</dt>
                <dd><AdminUnitLabel code={p.wardCode} name={p.wardName} status={p.addressCodeStatus} /></dd>
                {p.addressCodeStatus === 'INVALID' && (
                  <dd className="col-span-2 text-caption text-danger-fg">{t(`adminUnit.problems.${p.addressCodeProblem ?? 'PROVINCE_UNKNOWN'}`)} {t('adminUnit.fixWhenEditing')}</dd>
                )}
                <dt className="text-ink-muted">{t('project.address')}</dt>
                <dd>{p.address ?? '—'}</dd>
                <dt className="text-ink-muted">{t('project.shortName')}</dt>
                <dd>{p.shortName ?? '—'}</dd>
              </dl>
              {p.description && <p className="mt-3 whitespace-pre-line border-t border-line pt-3 text-sm text-ink">{p.description}</p>}
            </Card>
            <Card title={t('project.progress')} className="lg:col-span-2">
              <div className="grid gap-6 md:grid-cols-2">
                <div className="flex flex-col gap-3">
                  <Progress done={prog.done} total={prog.total} label={t('project.phasesDone')} />
                  <PhaseTimeline phases={phases} />
                </div>
                {canSeeInventory ? <SalesMix projectId={p.id} /> : <p className="text-sm text-ink-muted">{t('project.salesMixNoAccess')}</p>}
              </div>
            </Card>
            <Card title={t('project.legalGate')} className="lg:col-span-3"
              actions={<Button size="sm" variant="ghost" onClick={() => setTab('legal')}>{t('project.seeLegal')}</Button>}>
              {tree.isPending ? <Skeleton lines={1} /> : tree.isError ? <ErrorState error={tree.error} /> : <GateSummary tree={tree.data} />}
            </Card>
            <CustomFieldsSection entityType="PROJECT" entityId={p.id} className="lg:col-span-3" />
          </div>
        )}

        {tab === 'lifecycle' && (
          <ProjectLifecycle projectId={p.id} projectClosed={projectStatusTargets(p.status).length === 0} canManage={canLifecycle} projectType={p.projectType} />
        )}

        {tab === 'structure' && (
          <div className="flex flex-col gap-4">
            <PhasesCard phases={phases} canStructure={canStructure} onEdit={setPhase} />
            <Card title={t('project.subdivisions')} padding="none"
              actions={canStructure && <Button size="sm" icon={<Plus className="h-4 w-4" aria-hidden />} onClick={() => setSub('new')}>{t('project.createSubdivision')}</Button>}>
              <SubdivisionTable tree={tree} canGate={canGate} onEdit={canStructure ? setSub : undefined} onLayout={canStructure ? setLayoutOf : undefined} />
            </Card>
          </div>
        )}

        {tab === 'legal' && (
          <div className="flex flex-col gap-4">
            <Card title={t('project.legalGate')} description={t('project.legalGateHint')}>
              {tree.isPending ? <Skeleton lines={1} /> : tree.isError ? <ErrorState error={tree.error} /> : <GateSummary tree={tree.data} />}
              {canGate && (
                <div className="mt-3">
                  <ButtonLink variant="ghost" to={`/app/sales-gate?projectId=${p.id}`} icon={<ShieldCheck className="h-4 w-4" aria-hidden />}>{t('project.salesGate')}</ButtonLink>
                </div>
              )}
            </Card>
            {canLegal && (
              <Card title={t('project.legalDocs')}
                actions={<ButtonLink variant="ghost" to="/app/legal-documents" icon={<ExternalLink className="h-4 w-4" aria-hidden />}>{t('project.openLegalDocs')}</ButtonLink>}>
                <LegalDocuments projectId={p.id} />
              </Card>
            )}
          </div>
        )}

        {tab === 'investment' && (
          <div className="flex flex-col gap-4">
            {canCases && (
              <Card title={t('project.investmentCases')}
                actions={<ButtonLink variant="ghost" to="/app/ivm/cases" icon={<ExternalLink className="h-4 w-4" aria-hidden />}>{t('project.openInvestmentCases')}</ButtonLink>}>
                <InvestmentCases projectId={p.id} />
              </Card>
            )}
            <Card title={t('project.investmentTitle')}>
              <EmptyState size="sm" icon={<Landmark />} title={t('project.investmentMissingTitle')} description={t('project.investmentMissing')} />
            </Card>
            {canBudget && (
              <Card title={t('bud.comparison')}
                actions={<ButtonLink variant="ghost" to={`/app/bud/budgets?projectId=${p.id}`} icon={<ExternalLink className="h-4 w-4" aria-hidden />}>{t('project.openBudget')}</ButtonLink>}>
                <BudgetFacts projectId={p.id} />
              </Card>
            )}
          </div>
        )}

        {tab === 'members' && <MembersCard members={members} />}
      </Tabs>

      {editing && <ProjectForm project={p} onClose={() => setEditing(false)} />}
      {changingStatus && <ProjectStatusDialog project={p} onClose={() => setChangingStatus(false)} />}
      {phase !== null && <PhaseForm projectId={p.id} phase={phase === 'new' ? null : phase} onClose={() => setPhase(null)} />}
      {sub !== null && (
        <SubdivisionForm projectId={p.id} subdivision={sub === 'new' ? null : sub} all={flatten(tree.data ?? [])} phases={phases} onClose={() => setSub(null)} />
      )}
      {layoutOf && <SubdivisionLayoutDialog projectId={p.id} subdivision={layoutOf} onClose={() => setLayoutOf(null)} />}
    </>
  );
}

function PhasesCard({ phases, canStructure, onEdit }: { phases: Phase[]; canStructure: boolean; onEdit: (p: Phase | 'new') => void }) {
  const { t } = useTranslation();
  const columns: DataColumn<Phase>[] = [
    { key: 'code', header: t('project.phaseCode'), value: (ph) => ph.phaseCode, cell: (ph) => <span className="num font-mono text-caption">{ph.phaseCode}</span> },
    { key: 'name', header: t('project.phaseName'), value: (ph) => ph.phaseName },
    { key: 'start', header: t('project.plannedStart'), value: (ph) => ph.plannedStart, cell: (ph) => <span className="num">{formatDate(ph.plannedStart)}</span> },
    { key: 'end', header: t('project.plannedEnd'), value: (ph) => ph.plannedEnd, cell: (ph) => <span className="num">{formatDate(ph.plannedEnd)}</span> },
    { key: 'status', header: t('project.status'), cell: (ph) => <Badge size="sm" tone={phaseStatusTone(ph.status)}>{t(`project.phaseStatus.${ph.status}`, { defaultValue: ph.status })}</Badge> },
    ...(canStructure ? [{
      key: 'actions', header: <span className="sr-only">{t('project.editPhase')}</span>, align: 'right' as const, width: '4rem',
      cell: (ph: Phase) => <IconButton size="sm" variant="ghost" label={`${t('project.editPhase')} ${ph.phaseCode}`} icon={<Pencil />} onClick={() => onEdit(ph)} />,
    }] : []),
  ];
  return (
    <Card title={t('project.phases')} padding="none"
      actions={canStructure && <Button size="sm" icon={<Plus className="h-4 w-4" aria-hidden />} onClick={() => onEdit('new')}>{t('project.addPhase')}</Button>}>
      <DataTable caption={t('project.phases')} columns={columns} rows={phases} rowKey={(ph) => ph.id} empty={t('project.noPhases')} />
    </Card>
  );
}

function SubdivisionTable({ tree, canGate, onEdit, onLayout }: {
  tree: ReturnType<typeof useSubdivisionTree>; canGate: boolean; onEdit?: (s: Subdivision) => void; onLayout?: (s: Subdivision) => void;
}) {
  const { t } = useTranslation();
  const rows = tree.data ? withDepth(tree.data) : [];
  const columns: DataColumn<{ s: Subdivision; depth: number }>[] = [
    {
      key: 'name', header: t('project.subdivisions'),
      cell: ({ s, depth }) => (
        <span className="inline-flex items-center gap-1.5" style={{ paddingLeft: `${depth * 1.25}rem` }}>
          {depth > 0 && <span aria-hidden className="text-ink-subtle">└</span>}
          <span className="num font-mono text-caption">{s.subdivisionCode}</span>
          <span className="text-ink-muted">·</span>
          <span>{s.subdivisionName}</span>
        </span>
      ),
    },
    { key: 'type', header: t('project.type'), cell: ({ s }) => codeLabel(t, 'project.subdivisionTypes', s.subdivisionType) },
    { key: 'floors', header: t('project.floors'), numeric: true, cell: ({ s }) => s.floorsAbove ?? '—' },
    { key: 'gate', header: t('project.salesGate'), cell: ({ s }) => <Badge size="sm" tone={gateTone(s.salesGateLevel)} dot>{codeLabel(t, 'legal.levels', s.salesGateLevel)}</Badge> },
    { key: 'status', header: t('project.status'), cell: ({ s }) => codeLabel(t, 'project.subdivisionStatuses', s.status) },
    {
      key: 'actions', header: <span className="sr-only">{t('project.actions')}</span>, align: 'right',
      cell: ({ s }) => (
        <span className="inline-flex items-center justify-end gap-1 whitespace-nowrap">
          {canGate && (
            <Link className="inline-flex items-center gap-1 rounded-sm px-1.5 py-0.5 text-caption font-medium text-primary hover:bg-primary-soft"
              to={`/app/sales-gate?projectId=${s.projectId}&subdivisionId=${s.id}`}>
              <ShieldCheck className="h-3.5 w-3.5" aria-hidden />
              {t('project.salesGate')}
            </Link>
          )}
          {s.layout && <Badge size="sm" tone="neutral">{t('project.layout.wingCount', { count: s.layout.wings.length })}</Badge>}
          {onLayout && <IconButton size="sm" variant="ghost" label={`${t('project.layout.title')} ${s.subdivisionCode}`} icon={<Columns3 />} onClick={() => onLayout(s)} />}
          {onEdit && <IconButton size="sm" variant="ghost" label={`${t('project.editSubdivision')} ${s.subdivisionCode}`} icon={<Pencil />} onClick={() => onEdit(s)} />}
        </span>
      ),
    },
  ];
  return (
    <DataTable caption={t('project.subdivisions')} columns={columns} rows={rows} rowKey={(r) => r.s.id}
      loading={tree.isPending} error={tree.isError ? tree.error : undefined} onRetry={() => void tree.refetch()} empty={t('project.noSubdivisions')} />
  );
}

function MembersCard({ members }: { members: ReturnType<typeof useMembers> }) {
  const { t } = useTranslation();
  const columns: DataColumn<Member>[] = [
    { key: 'user', header: t('project.userColumn'), value: (m) => m.userId, cell: (m) => t('project.user', { id: m.userId }) },
    { key: 'role', header: t('project.role'), value: (m) => m.projectRole },
    { key: 'from', header: t('project.validFrom'), value: (m) => m.validFrom, cell: (m) => <span className="num">{formatDate(m.validFrom)}</span> },
    { key: 'to', header: t('project.validTo'), value: (m) => m.validTo, cell: (m) => <span className="num">{formatDate(m.validTo)}</span> },
  ];
  return (
    <Card title={t('project.members')} padding="none">
      {members.isError && members.error instanceof HttpError && members.error.status === 403 ? (
        <p role="note" className="px-4 py-6 text-sm text-ink-muted">{t('project.membersForbidden')}</p>
      ) : <DataTable caption={t('project.members')} columns={columns} rows={members.data ?? []} rowKey={(m) => m.id}
        loading={members.isPending && members.fetchStatus !== 'idle'} error={members.isError ? members.error : undefined} empty={t('project.noMembers')} />}
    </Card>
  );
}

