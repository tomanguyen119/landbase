import { Plus, Scale } from 'lucide-react';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useSearchParams } from 'react-router';
import {
  Button, Card, Checkbox, DataTable, Dialog, EmptyState, ErrorState, FormField, Input, Loading, PageHeader, Select, Skeleton, controlCls, cx, useToast,
  type DataColumn,
} from '../../../design-system';
import { formatDate, formatDateTime, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import {
  POLICY_TYPES, usePolicyPreview, useProjectOptions, useProperties, useSalesPolicies, useSalesPolicy, useSalesPolicyAction, useSaveSalesPolicy,
  useValidatePolicy, type PolicyLineResult, type SalesPolicy,
} from '../api';
import { CatalogStatusBadge } from '../components/CatalogStatusBadge';
import { MasterList } from '../components/MasterList';
import { ProjectSelect } from '../components/ProjectSelect';
import { PolicyDslView } from './PolicyDslView';

const area = cx(controlCls, 'min-h-32 font-mono text-caption leading-relaxed');
const pretty = (v: unknown) => JSON.stringify(v, null, 2);
/** Shared with the product list: the project last looked at. */
const LAST_PROJECT = 'lb.properties.project';
const today = () => new Date(Date.now() + 7 * 3600_000).toISOString().slice(0, 10);

/** JSON typed by a person: parsed here only to send it; the server is the one that validates the DSL (03 §5). */
function parse(text: string): { value?: unknown; error?: string } {
  try {
    return { value: JSON.parse(text) };
  } catch (e) {
    return { error: (e as Error).message };
  }
}

function PolicyForm({ projectId, policy, onClose }: { projectId: number; policy: SalesPolicy | null; onClose: () => void }) {
  const { t } = useTranslation();
  const m = useSaveSalesPolicy();
  const toast = useToast();
  const check = useValidatePolicy();
  const [code, setCode] = useState(policy?.policyCode ?? '');
  const [name, setName] = useState(policy?.policyName ?? '');
  const [type, setType] = useState(policy?.policyType ?? 'DISCOUNT');
  const [from, setFrom] = useState(policy?.effectiveFrom ?? today());
  const [to, setTo] = useState(policy?.effectiveTo ?? '');
  const [priority, setPriority] = useState(String(policy?.priority ?? 100));
  const [stackable, setStackable] = useState(policy?.stackable ?? false);
  const [group, setGroup] = useState(policy?.stackGroup ?? '');
  const [maxPct, setMaxPct] = useState(policy?.maxValuePct?.toString() ?? '');
  const [description, setDescription] = useState(policy?.description ?? '');
  const [condition, setCondition] = useState(pretty(policy?.condition ?? { v: 1 }));
  const [calculation, setCalculation] = useState(
    pretty(policy?.calculation ?? { v: 1, effect: 'PRICE_REDUCTION', type: 'PCT_OF_BASE', base: 'LIST_PRICE_EX_VAT', pct: 1 }),
  );
  const c = parse(condition);
  const k = parse(calculation);
  const invalid = !code.trim() || !name.trim() || !from || !!c.error || !!k.error || !/^\d+$/.test(priority);
  return (
    <Dialog open size="lg" title={policy ? t('policy.edit') : t('policy.new')} onClose={onClose}>
      <form
        className="flex flex-col gap-3"
        onSubmit={(e) => {
          e.preventDefault();
          if (invalid) return;
          m.mutate(
            {
              id: policy?.id,
              body: {
                projectId, policyCode: code.trim().toUpperCase(), policyName: name.trim(), policyType: type, effectiveFrom: from, effectiveTo: to || null,
                priority: Number(priority), stackable, stackGroup: group.trim() || null, maxValuePct: maxPct ? Number(maxPct) : null,
                description: description.trim() || null, condition: c.value, calculation: k.value, rowVersion: policy?.rowVersion,
              },
            },
            { onSuccess: () => { toast.show({ title: t('policy.saved'), tone: 'success' }); onClose(); } },
          );
        }}
      >
        <div className="grid gap-3 sm:grid-cols-2">
          <Input label={t('policy.code')} required maxLength={50} value={code} disabled={!!policy} onChange={(e) => setCode(e.target.value)} />
          <Input label={t('policy.name')} required maxLength={255} value={name} onChange={(e) => setName(e.target.value)} />
          <Select label={t('policy.type')} value={type} onChange={(e) => setType(e.target.value)}
            options={POLICY_TYPES.map((p) => ({ value: p, label: t(`policy.types.${p}`) }))} />
          <Input label={t('policy.priority')} inputMode="numeric" numeric value={priority} onChange={(e) => setPriority(e.target.value)} />
          <Input label={t('policy.effectiveFrom')} type="date" required value={from} onChange={(e) => setFrom(e.target.value)} />
          <Input label={t('policy.effectiveTo')} type="date" value={to} onChange={(e) => setTo(e.target.value)} />
          <Input label={t('policy.stackGroup')} maxLength={50} value={group} onChange={(e) => setGroup(e.target.value)} />
          <Input label={t('policy.maxValuePct')} inputMode="decimal" numeric suffix="%" value={maxPct} onChange={(e) => setMaxPct(e.target.value)} />
        </div>
        <Checkbox label={t('policy.stackable')} checked={stackable} onChange={(e) => setStackable(e.target.checked)} />
        <Input label={t('policy.description')} maxLength={2000} value={description} onChange={(e) => setDescription(e.target.value)} />
        <div className="grid gap-3 md:grid-cols-2">
          <FormField label={t('policy.condition')} error={c.error ? t('policy.jsonError', { message: c.error }) : undefined}>
            {(a) => <textarea {...a} className={area} spellCheck={false} value={condition} onChange={(e) => setCondition(e.target.value)} />}
          </FormField>
          <FormField label={t('policy.calculation')} error={k.error ? t('policy.jsonError', { message: k.error }) : undefined}>
            {(a) => <textarea {...a} className={area} spellCheck={false} value={calculation} onChange={(e) => setCalculation(e.target.value)} />}
          </FormField>
        </div>
        <p className="text-caption text-ink-muted">{t('policy.dslHint')}</p>
        {check.isSuccess && <p role="status" className="text-sm font-medium text-success-fg">{t('policy.dslValid')}</p>}
        {check.isError && <ErrorState error={check.error} />}
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2 border-t border-line pt-3">
          <Button type="button" className="mr-auto" disabled={!!c.error || !!k.error} loading={check.isPending} onClick={() => check.mutate({ condition: c.value, calculation: k.value })}>
            {t('policy.check')}
          </Button>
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

function RetireDialog({ policy, onClose }: { policy: SalesPolicy; onClose: () => void }) {
  const { t } = useTranslation();
  const m = useSalesPolicyAction();
  const toast = useToast();
  const [reason, setReason] = useState('');
  return (
    <Dialog open title={t('policy.retire')} onClose={onClose}>
      <form
        className="flex flex-col gap-3"
        onSubmit={(e) => {
          e.preventDefault();
          if (!reason.trim()) return;
          m.mutate({ id: policy.id, action: 'retire', rowVersion: policy.rowVersion, reason: reason.trim() }, {
            onSuccess: () => { toast.show({ title: t('policy.retired'), tone: 'success' }); onClose(); },
          });
        }}
      >
        <p className="text-sm text-ink-muted">{t('policy.retireHint')}</p>
        <Input label={t('policy.retireReason')} required maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} />
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex flex-wrap justify-end gap-2 border-t border-line pt-3">
          <Button type="button" onClick={onClose}>
            {t('app.cancel')}
          </Button>
          <Button type="submit" variant="danger" loading={m.isPending} disabled={!reason.trim()}>
            {t('policy.retire')}
          </Button>
        </div>
      </form>
    </Dialog>
  );
}

function PolicyDetail({ id, onVersion }: { id: number; onVersion: (id: number) => void }) {
  const { t } = useTranslation();
  const q = useSalesPolicy(id);
  const act = useSalesPolicyAction();
  const toast = useToast();
  const canManage = useCan('prop.salespolicy.manage');
  const canApprove = useCan('prop.salespolicy.approve');
  const [editing, setEditing] = useState(false);
  const [retiring, setRetiring] = useState(false);
  if (q.isPending) return <Card><Skeleton lines={6} /></Card>;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const p = q.data;
  return (
    <Card
      title={<span><span className="num font-mono text-caption text-ink-muted">{p.policyCode} v{p.versionNo}</span> · {p.policyName}</span>}
      actions={
        <div className="flex flex-wrap justify-end gap-2">
          {canManage && p.status === 'DRAFT' && <Button size="sm" onClick={() => setEditing(true)}>{t('policy.edit')}</Button>}
          {canManage && p.status === 'DRAFT' && (
            <Button size="sm" variant="primary" loading={act.isPending}
              onClick={() => act.mutate({ id: p.id, action: 'submit', rowVersion: p.rowVersion }, { onSuccess: () => toast.show({ title: t('policy.submitted'), tone: 'success' }) })}>
              {t('policy.submit')}
            </Button>
          )}
          {canManage && p.status !== 'DRAFT' && p.status !== 'PENDING_APPROVAL' && (
            <Button size="sm" loading={act.isPending} onClick={() => act.mutate({ id: p.id, action: 'versions' }, {
              onSuccess: (r) => { toast.show({ title: t('policy.versionCreated'), tone: 'success' }); onVersion(r.id); },
            })}>
              {t('policy.newVersion')}
            </Button>
          )}
          {canApprove && p.status === 'APPROVED' && (
            <Button size="sm" variant="danger" onClick={() => setRetiring(true)}>
              {t('policy.retire')}
            </Button>
          )}
        </div>
      }
    >
      <dl className="mb-4 grid grid-cols-2 gap-x-4 gap-y-2 text-sm sm:grid-cols-4 [&>dt]:text-caption">
        <dt className="text-ink-muted">{t('policy.status')}</dt>
        <dd>
          <CatalogStatusBadge status={p.status} />
        </dd>
        <dt className="text-ink-muted">{t('policy.type')}</dt>
        <dd>{t(`policy.types.${p.policyType}`)}</dd>
        <dt className="text-ink-muted">{t('policy.period')}</dt>
        <dd>
          {formatDate(p.effectiveFrom)} – {p.effectiveTo ? formatDate(p.effectiveTo) : '∞'}
        </dd>
        <dt className="text-ink-muted">{t('policy.priority')}</dt>
        <dd className="num">{p.priority}</dd>
        <dt className="text-ink-muted">{t('policy.stackable')}</dt>
        <dd>
          {p.stackable ? t('policy.yes') : t('policy.no')}
          {p.stackGroup && ` · ${p.stackGroup}`}
        </dd>
        <dt className="text-ink-muted">{t('policy.maxValuePct')}</dt>
        <dd className="num">{p.maxValuePct ?? '—'}</dd>
        <dt className="text-ink-muted">{t('policy.approvedAt')}</dt>
        <dd>{formatDateTime(p.approvedAt)}</dd>
        {p.retireReason && (
          <>
            <dt className="text-ink-muted">{t('policy.retireReason')}</dt>
            <dd>{p.retireReason}</dd>
          </>
        )}
      </dl>
      {p.description && <p className="mb-3 text-sm">{p.description}</p>}
      <div className="grid gap-3 md:grid-cols-2">
        <div>
          <h3 className="mb-1 text-caption font-semibold text-ink">{t('policyDsl.conditionTitle')}</h3>
          <PolicyDslView kind="condition" value={p.condition} />
        </div>
        <div>
          <h3 className="mb-1 text-caption font-semibold text-ink">{t('policyDsl.calculationTitle')}</h3>
          <PolicyDslView kind="calculation" value={p.calculation} />
        </div>
      </div>
      {act.isError && <ErrorState error={act.error} />}
      {editing && <PolicyForm projectId={p.projectId} policy={p} onClose={() => setEditing(false)} />}
      {retiring && <RetireDialog policy={p} onClose={() => setRetiring(false)} />}
    </Card>
  );
}

function PreviewCard({ projectId, drafts }: { projectId: number; drafts: SalesPolicy[] }) {
  const { t } = useTranslation();
  const props = useProperties({ projectId, pageSize: 200 });
  const m = usePolicyPreview();
  const [propertyId, setPropertyId] = useState('');
  const [listPrice, setListPrice] = useState('');
  const [date, setDate] = useState(today());
  const [facts, setFacts] = useState(pretty({ 'plan.type': 'STANDARD', 'customer.segment': 'RETAIL', channel: 'DIRECT' }));
  const [withDrafts, setWithDrafts] = useState(false);
  const f = parse(facts);
  const price = listPrice.replace(/[\s,.]/g, '');
  const invalid = !!f.error || (!propertyId && !price);
  const columns: DataColumn<PolicyLineResult>[] = [
    { key: 'order', header: '#', numeric: true, width: '3rem', cell: (l) => l.applyOrder },
    { key: 'code', header: t('policy.code'), cell: (l) => <span className="num font-mono text-caption">{l.policyCode} v{l.versionNo}</span> },
    {
      key: 'result', header: t('policy.result'),
      cell: (l) => (
        <span className={l.result === 'APPLIED' ? 'font-medium text-success-fg' : 'text-ink-muted'}>
          {t(`policy.results.${l.result}`, { defaultValue: l.result })}
          {l.capped && ` · ${t('policy.capped')}`}
        </span>
      ),
    },
    { key: 'amount', header: t('policy.amount'), numeric: true, cell: (l) => (l.result === 'APPLIED' ? formatVnd(l.amount) : '—') },
  ];
  return (
    <Card title={t('policy.preview')}>
      <form
        className="flex flex-col gap-3"
        onSubmit={(e) => {
          e.preventDefault();
          if (invalid) return;
          m.mutate({
            projectId, propertyId: propertyId ? Number(propertyId) : null, listPriceExVat: price ? Number(price) : null, quoteDate: date,
            facts: f.value as Record<string, unknown>, manualValues: {}, draftPolicyIds: withDrafts ? drafts.map((d) => d.id) : [],
          });
        }}
      >
        <div className="grid gap-3 sm:grid-cols-3">
          <Select label={t('policy.property')} value={propertyId} onChange={(e) => setPropertyId(e.target.value)} placeholder="—"
            options={(props.data?.items ?? []).map((p) => ({ value: String(p.id), label: p.propertyCode }))} />
          <Input label={t('policy.listPrice')} inputMode="numeric" numeric value={listPrice} onChange={(e) => setListPrice(e.target.value)} />
          <Input label={t('policy.quoteDate')} type="date" value={date} onChange={(e) => setDate(e.target.value)} />
        </div>
        <FormField label={t('policy.facts')} error={f.error ? t('policy.jsonError', { message: f.error }) : undefined}>
          {(a) => <textarea {...a} className={area} spellCheck={false} value={facts} onChange={(e) => setFacts(e.target.value)} />}
        </FormField>
        <div className="flex flex-wrap items-center justify-between gap-2">
          <Checkbox label={t('policy.includeDrafts', { count: drafts.length })} checked={withDrafts} disabled={drafts.length === 0}
            onChange={(e) => setWithDrafts(e.target.checked)} />
          <Button type="submit" variant="primary" loading={m.isPending} disabled={invalid}>
            {t('policy.runPreview')}
          </Button>
        </div>
      </form>
      {m.isError && <div className="mt-3"><ErrorState error={m.error} /></div>}
      {m.data && (
        <div className="mt-4 flex flex-col gap-3 border-t border-line pt-4 text-sm">
          <dl className="grid grid-cols-2 gap-3 sm:grid-cols-4">
            <div>
              <dt className="text-caption text-ink-muted">{t('policy.listPrice')}</dt>
              <dd className="num">{formatVnd(m.data.listPriceExVat)}</dd>
            </div>
            <div>
              <dt className="text-caption text-ink-muted">{t('policy.discount')}</dt>
              <dd className="num">{formatVnd(m.data.result.discountTotal)} ({m.data.result.discountPctOfList}%)</dd>
            </div>
            <div>
              <dt className="text-caption text-ink-muted">{t('policy.net')}</dt>
              <dd className="num text-headline text-ink">{formatVnd(m.data.result.netPriceExVat)}</dd>
            </div>
            <div>
              <dt className="text-caption text-ink-muted">{t('policy.benefits')}</dt>
              <dd className="num">{formatVnd(m.data.result.nonPriceBenefitTotal)}</dd>
            </div>
          </dl>
          <div className="rounded-md border border-line">
            <DataTable caption={t('policy.previewCaption')} columns={columns} rows={m.data.result.lines} rowKey={(l) => l.policyId} density="compact" />
          </div>
          <p className="text-caption text-ink-muted">{m.data.note}</p>
        </div>
      )}
    </Card>
  );
}

/** Sales policies of a project (03 §5): versioned, written in the policy DSL, approved by someone else, previewed with the same evaluator E2 quotations will use. */
export function SalesPoliciesPage() {
  const { t } = useTranslation();
  const [params, setParams] = useSearchParams();
  const id = params.get('id') ? Number(params.get('id')) : null;
  const selected = useSalesPolicy(id);
  const projectId = params.get('projectId') ? Number(params.get('projectId')) : (selected.data?.projectId ?? null);
  const list = useSalesPolicies(projectId);
  const canManage = useCan('prop.salespolicy.manage');
  const [creating, setCreating] = useState(false);
  const go = (next: { projectId?: number | null; id?: number | null }) => {
    const p = new URLSearchParams();
    const pid = next.projectId === undefined ? projectId : next.projectId;
    if (pid) p.set('projectId', String(pid));
    if (next.id) p.set('id', String(next.id));
    setParams(p);
  };
  const drafts = list.data?.filter((p) => p.status === 'DRAFT' || p.status === 'PENDING_APPROVAL') ?? [];
  const projects = useProjectOptions();
  // opens on the project last chosen on the product pages, else the largest one – not on an empty "Chọn dự án" screen
  useEffect(() => {
    if (projectId !== null || id !== null || !projects.data?.length) return;
    const stored = projects.data.find((p) => String(p.id) === localStorage.getItem(LAST_PROJECT));
    const pick = stored ?? [...projects.data].sort((a, b) => (b.plannedUnits ?? 0) - (a.plannedUnits ?? 0))[0]!;
    setParams(new URLSearchParams({ projectId: String(pick.id) }), { replace: true });
  }, [projectId, id, projects.data, setParams]);

  return (
    <>
      <PageHeader
        title={t('policy.title')}
        description={t('policy.pageDescription')}
        actions={canManage && projectId !== null && (
          <Button variant="primary" icon={<Plus className="h-4 w-4" aria-hidden />} onClick={() => setCreating(true)}>{t('policy.new')}</Button>
        )}
        toolbar={<ProjectSelect value={projectId === null ? '' : String(projectId)} onChange={(v) => {
          if (v) localStorage.setItem(LAST_PROJECT, v);
          go({ projectId: v ? Number(v) : null, id: null });
        }} />}
      />
      {projectId === null ? (
        <EmptyState icon={<Scale />} description={t('policy.chooseProjectHint')} />
      ) : list.isPending ? (
        <Loading />
      ) : list.isError ? (
        <ErrorState error={list.error} onRetry={() => void list.refetch()} />
      ) : (
        <div className="grid gap-4 lg:grid-cols-5">
          <div className="min-w-0 lg:col-span-2">
            {list.data.length === 0 ? (
              <EmptyState icon={<Scale />} description={t('policy.none')} />
            ) : (
              <MasterList items={list.data} label={t('policy.listLabel')} selectedId={id} itemKey={(p) => p.id} onSelect={(p) => go({ id: p.id })}
                render={(p) => (
                  <>
                    <div className="flex items-center justify-between gap-2">
                      <span className="num font-mono text-caption text-ink-muted">{p.policyCode} v{p.versionNo}</span>
                      <CatalogStatusBadge status={p.status} />
                    </div>
                    <div className="font-medium text-ink">{p.policyName}</div>
                    <div className="num text-caption text-ink-muted">
                      {t('policy.priority')} {p.priority} · {formatDate(p.effectiveFrom)} – {p.effectiveTo ? formatDate(p.effectiveTo) : '∞'}
                    </div>
                  </>
                )} />
            )}
          </div>
          <div className="flex min-w-0 flex-col gap-4 lg:col-span-3">
            {id === null ? <EmptyState description={t('policy.choose')} /> : <PolicyDetail key={id} id={id} onVersion={(v) => go({ id: v })} />}
            <PreviewCard projectId={projectId} drafts={drafts} />
          </div>
        </div>
      )}
      {creating && projectId !== null && <PolicyForm projectId={projectId} policy={null} onClose={() => setCreating(false)} />}
    </>
  );
}
