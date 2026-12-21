import { Plus } from 'lucide-react';
import { useEffect, useState } from 'react';

const LAST_PROJECT = 'lb.properties.project';
import { useTranslation } from 'react-i18next';
import { PolicyDslView } from './PolicyDslView';
import { useSearchParams } from 'react-router';
import { Button, Card, Dialog, EmptyState, ErrorState, Field, Loading, PageHeader, cx } from '../../../design-system';
import { formatDate, formatDateTime, formatVnd } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import {
  POLICY_TYPES, usePolicyPreview, useProjectOptions, useProperties, useSalesPolicies, useSalesPolicy, useSalesPolicyAction, useSaveSalesPolicy,
  useValidatePolicy, type SalesPolicy,
} from '../api';
import { DateField } from '../../../design-system/DateInput';

const select = 'rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm';
const area = 'min-h-32 rounded-md border border-line-strong bg-surface px-2 py-1.5 font-mono text-xs';
const pretty = (v: unknown) => JSON.stringify(v, null, 2);
const today = () => new Date(Date.now() + 7 * 3600_000).toISOString().slice(0, 10);

/** JSON typed by a person: parsed here only to send it; the server is the one that validates the DSL (03 §5). */
function parse(text: string): { value?: unknown; error?: string } {
  try {
    return { value: JSON.parse(text) };
  } catch (e) {
    return { error: (e as Error).message };
  }
}

const statusTone: Record<string, string> = {
  APPROVED: 'bg-success-soft text-success-fg', PENDING_APPROVAL: 'bg-warning-soft text-warning-fg', REJECTED: 'bg-danger-soft text-danger-fg',
  RETIRED: 'bg-surface-2 text-ink-muted', DRAFT: 'bg-surface-2',
};
export function StatusBadge({ status }: { status: string }) {
  const { t } = useTranslation();
  return <span className={cx('lb-pill', statusTone[status])}>{t(`policy.statuses.${status}`, { defaultValue: status })}</span>;
}

function PolicyForm({ projectId, policy, onClose }: { projectId: number; policy: SalesPolicy | null; onClose: () => void }) {
  const { t } = useTranslation();
  const m = useSaveSalesPolicy();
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
    <Dialog open title={policy ? t('policy.edit') : t('policy.new')} onClose={onClose}>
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
            { onSuccess: onClose },
          );
        }}
      >
        <div className="grid gap-3 sm:grid-cols-2">
          <Field label={t('policy.code')} required maxLength={50} value={code} disabled={!!policy} onChange={(e) => setCode(e.target.value)} />
          <Field label={t('policy.name')} required maxLength={255} value={name} onChange={(e) => setName(e.target.value)} />
          <label className="flex flex-col gap-1 text-sm font-medium">
            {t('policy.type')}
            <select className={select} value={type} onChange={(e) => setType(e.target.value)}>
              {POLICY_TYPES.map((p) => (
                <option key={p} value={p}>
                  {t(`policy.types.${p}`)}
                </option>
              ))}
            </select>
          </label>
          <Field label={t('policy.priority')} inputMode="numeric" value={priority} onChange={(e) => setPriority(e.target.value)} />
          <DateField label={t('policy.effectiveFrom')} required value={from} onChange={(e) => setFrom(e.target.value)} />
          <DateField label={t('policy.effectiveTo')} value={to} onChange={(e) => setTo(e.target.value)} />
          <Field label={t('policy.stackGroup')} maxLength={50} value={group} onChange={(e) => setGroup(e.target.value)} />
          <Field label={t('policy.maxValuePct')} inputMode="decimal" value={maxPct} onChange={(e) => setMaxPct(e.target.value)} />
        </div>
        <label className="flex items-center gap-2 text-sm">
          <input type="checkbox" checked={stackable} onChange={(e) => setStackable(e.target.checked)} />
          {t('policy.stackable')}
        </label>
        <Field label={t('policy.description')} maxLength={2000} value={description} onChange={(e) => setDescription(e.target.value)} />
        <label className="flex flex-col gap-1 text-sm font-medium">
          {t('policy.condition')}
          <textarea className={area} spellCheck={false} value={condition} onChange={(e) => setCondition(e.target.value)} />
          {c.error && <span className="text-xs text-danger-fg">{t('policy.jsonError', { message: c.error })}</span>}
        </label>
        <label className="flex flex-col gap-1 text-sm font-medium">
          {t('policy.calculation')}
          <textarea className={area} spellCheck={false} value={calculation} onChange={(e) => setCalculation(e.target.value)} />
          {k.error && <span className="text-xs text-danger-fg">{t('policy.jsonError', { message: k.error })}</span>}
        </label>
        <p className="text-xs text-ink-muted">{t('policy.dslHint')}</p>
        {check.isSuccess && <p className="text-sm text-success-fg">{t('policy.dslValid')}</p>}
        {check.isError && <ErrorState error={check.error} />}
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" disabled={!!c.error || !!k.error} loading={check.isPending} onClick={() => check.mutate({ condition: c.value, calculation: k.value })}>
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
  const [reason, setReason] = useState('');
  return (
    <Dialog open title={t('policy.retire')} onClose={onClose}>
      <form
        className="flex flex-col gap-3"
        onSubmit={(e) => {
          e.preventDefault();
          if (!reason.trim()) return;
          m.mutate({ id: policy.id, action: 'retire', rowVersion: policy.rowVersion, reason: reason.trim() }, { onSuccess: onClose });
        }}
      >
        <p className="text-sm">{t('policy.retireHint')}</p>
        <Field label={t('policy.retireReason')} required maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} />
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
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
  const canManage = useCan('prop.salespolicy.manage');
  const canApprove = useCan('prop.salespolicy.approve');
  const [editing, setEditing] = useState(false);
  const [retiring, setRetiring] = useState(false);
  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const p = q.data;
  return (
    <Card
      title={`${p.policyCode} v${p.versionNo} · ${p.policyName}`}
      actions={
        <div className="flex flex-wrap gap-2">
          {canManage && p.status === 'DRAFT' && <Button onClick={() => setEditing(true)}>{t('policy.edit')}</Button>}
          {canManage && p.status === 'DRAFT' && (
            <Button variant="primary" loading={act.isPending} onClick={() => act.mutate({ id: p.id, action: 'submit', rowVersion: p.rowVersion })}>
              {t('policy.submit')}
            </Button>
          )}
          {canManage && p.status !== 'DRAFT' && p.status !== 'PENDING_APPROVAL' && (
            <Button loading={act.isPending} onClick={() => act.mutate({ id: p.id, action: 'versions' }, { onSuccess: (r) => onVersion(r.id) })}>
              {t('policy.newVersion')}
            </Button>
          )}
          {canApprove && p.status === 'APPROVED' && (
            <Button variant="danger" onClick={() => setRetiring(true)}>
              {t('policy.retire')}
            </Button>
          )}
        </div>
      }
    >
      <dl className="mb-3 grid grid-cols-2 gap-x-4 gap-y-1 text-sm sm:grid-cols-4">
        <dt className="text-ink-muted">{t('policy.status')}</dt>
        <dd>
          <StatusBadge status={p.status} />
        </dd>
        <dt className="text-ink-muted">{t('policy.type')}</dt>
        <dd>{t(`policy.types.${p.policyType}`)}</dd>
        <dt className="text-ink-muted">{t('policy.period')}</dt>
        <dd>
          {formatDate(p.effectiveFrom)} – {p.effectiveTo ? formatDate(p.effectiveTo) : '∞'}
        </dd>
        <dt className="text-ink-muted">{t('policy.priority')}</dt>
        <dd>{p.priority}</dd>
        <dt className="text-ink-muted">{t('policy.stackable')}</dt>
        <dd>
          {p.stackable ? t('policy.yes') : t('policy.no')}
          {p.stackGroup && ` · ${p.stackGroup}`}
        </dd>
        <dt className="text-ink-muted">{t('policy.maxValuePct')}</dt>
        <dd>{p.maxValuePct ?? '—'}</dd>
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
          <h3 className="mb-1 text-sm font-semibold">{t('policyDsl.conditionTitle')}</h3>
          <PolicyDslView kind="condition" value={p.condition} />
        </div>
        <div>
          <h3 className="mb-1 text-sm font-semibold">{t('policyDsl.calculationTitle')}</h3>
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
          <label className="flex flex-col gap-1 text-sm font-medium">
            {t('policy.property')}
            <select className={select} value={propertyId} onChange={(e) => setPropertyId(e.target.value)}>
              <option value="">—</option>
              {props.data?.items.map((p) => (
                <option key={p.id} value={p.id}>
                  {p.propertyCode}
                </option>
              ))}
            </select>
          </label>
          <Field label={t('policy.listPrice')} inputMode="numeric" value={listPrice} onChange={(e) => setListPrice(e.target.value)} />
          <DateField label={t('policy.quoteDate')} value={date} onChange={(e) => setDate(e.target.value)} />
        </div>
        <label className="flex flex-col gap-1 text-sm font-medium">
          {t('policy.facts')}
          <textarea className={area} spellCheck={false} value={facts} onChange={(e) => setFacts(e.target.value)} />
          {f.error && <span className="text-xs text-danger-fg">{t('policy.jsonError', { message: f.error })}</span>}
        </label>
        <label className="flex items-center gap-2 text-sm">
          <input type="checkbox" checked={withDrafts} disabled={drafts.length === 0} onChange={(e) => setWithDrafts(e.target.checked)} />
          {t('policy.includeDrafts', { count: drafts.length })}
        </label>
        <div className="flex justify-end">
          <Button type="submit" variant="primary" loading={m.isPending} disabled={invalid}>
            {t('policy.runPreview')}
          </Button>
        </div>
      </form>
      {m.isError && <ErrorState error={m.error} />}
      {m.data && (
        <div className="mt-3 flex flex-col gap-2 text-sm">
          <div className="grid grid-cols-2 gap-2 sm:grid-cols-4">
            <div>
              <div className="text-ink-muted">{t('policy.listPrice')}</div>
              <div className="tabular-nums">{formatVnd(m.data.listPriceExVat)}</div>
            </div>
            <div>
              <div className="text-ink-muted">{t('policy.discount')}</div>
              <div className="tabular-nums">
                {formatVnd(m.data.result.discountTotal)} ({m.data.result.discountPctOfList}%)
              </div>
            </div>
            <div>
              <div className="text-ink-muted">{t('policy.net')}</div>
              <div className="font-semibold tabular-nums">{formatVnd(m.data.result.netPriceExVat)}</div>
            </div>
            <div>
              <div className="text-ink-muted">{t('policy.benefits')}</div>
              <div className="tabular-nums">{formatVnd(m.data.result.nonPriceBenefitTotal)}</div>
            </div>
          </div>
          <table className="w-full">
            <thead className="text-left text-ink-muted">
              <tr>
                <th className="px-2 py-1 font-medium">#</th>
                <th className="px-2 py-1 font-medium">{t('policy.code')}</th>
                <th className="px-2 py-1 font-medium">{t('policy.result')}</th>
                <th className="px-2 py-1 text-right font-medium">{t('policy.amount')}</th>
              </tr>
            </thead>
            <tbody>
              {m.data.result.lines.map((l) => (
                <tr key={`${l.policyId}`} className={cx('border-t border-line', l.result === 'APPLIED' && 'bg-success-soft')}>
                  <td className="px-2 py-1 tabular-nums">{l.applyOrder}</td>
                  <td className="px-2 py-1 font-mono text-xs">
                    {l.policyCode} v{l.versionNo}
                  </td>
                  <td className="px-2 py-1">
                    {t(`policy.results.${l.result}`, { defaultValue: l.result })}
                    {l.capped && ` · ${t('policy.capped')}`}
                  </td>
                  <td className="px-2 py-1 text-right tabular-nums">{l.result === 'APPLIED' ? formatVnd(l.amount) : '—'}</td>
                </tr>
              ))}
            </tbody>
          </table>
          <p className="text-xs text-ink-muted">{m.data.note}</p>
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
  const projects = useProjectOptions();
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
        actions={
          canManage &&
          projectId !== null && (
            <Button variant="primary" onClick={() => setCreating(true)}>
              <Plus className="h-4 w-4" aria-hidden />
              {t('policy.new')}
            </Button>
          )
        }
      />
      <div className="mb-3 flex flex-wrap gap-2">
        <select className={select} aria-label={t('property.chooseProject')} value={projectId ?? ''} onChange={(e) => { if (e.target.value) localStorage.setItem(LAST_PROJECT, e.target.value); go({ projectId: e.target.value ? Number(e.target.value) : null, id: null }); }}>
          <option value="">{t('property.chooseProject')}</option>
          {projects.data?.map((p) => (
            <option key={p.id} value={p.id}>
              {p.projectCode} · {p.projectName}
            </option>
          ))}
        </select>
      </div>
      {projectId === null ? (
        <EmptyState>{t('policy.chooseProjectHint')}</EmptyState>
      ) : list.isPending ? (
        <Loading />
      ) : list.isError ? (
        <ErrorState error={list.error} onRetry={() => void list.refetch()} />
      ) : (
        <div className="grid gap-4 lg:grid-cols-5">
          <div className="lg:col-span-2">
            {list.data.length === 0 ? (
              <EmptyState>{t('policy.none')}</EmptyState>
            ) : (
              <ul className="flex flex-col gap-1 rounded-lg border border-line bg-surface p-2 text-sm">
                {list.data.map((p) => (
                  <li key={p.id}>
                    <button
                      type="button"
                      className={cx('w-full rounded-md px-3 py-2 text-left hover:bg-surface-2', p.id === id && 'bg-surface-2')}
                      onClick={() => go({ id: p.id })}
                    >
                      <div className="flex items-center justify-between gap-2">
                        <span className="font-mono text-xs">
                          {p.policyCode} v{p.versionNo}
                        </span>
                        <StatusBadge status={p.status} />
                      </div>
                      <div>{p.policyName}</div>
                      <div className="text-xs text-ink-muted">
                        {t('policy.priority')} {p.priority} · {formatDate(p.effectiveFrom)} – {p.effectiveTo ? formatDate(p.effectiveTo) : '∞'}
                      </div>
                    </button>
                  </li>
                ))}
              </ul>
            )}
          </div>
          <div className="flex flex-col gap-4 lg:col-span-3">
            {id === null ? <EmptyState>{t('policy.choose')}</EmptyState> : <PolicyDetail key={id} id={id} onVersion={(v) => go({ id: v })} />}
            <PreviewCard projectId={projectId} drafts={drafts} />
          </div>
        </div>
      )}
      {creating && projectId !== null && <PolicyForm projectId={projectId} policy={null} onClose={() => setCreating(false)} />}
    </>
  );
}
