import { CheckCircle2, ClipboardList, FileWarning, RefreshCw, ShieldCheck, TriangleAlert, XCircle } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useSearchParams } from 'react-router';
import {
  Badge, Button, Card, DataTable, Dialog, EmptyState, ErrorState, Input, Loading, PageHeader, Select, cx, useToast, type DataColumn,
} from '../../../design-system';
import { formatDate, formatDateTime } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import {
  GATE_LEVELS,
  canMarkNotApplicable,
  useCancelGateDecision,
  useConfirmCheck,
  useLegalDocuments,
  usePrepareCheck,
  useProjectOptions,
  useSalesGate,
  useSubdivisionOptions,
  useSubmitGateDecision,
  useSyncGate,
  type GateCheck,
  type GateDecision,
  type SalesGateView,
} from '../api';
import { CheckStatusBadge, DecisionStatusBadge } from '../components/LegalBadges';
const CHECK_STATUSES = ['PENDING', 'SATISFIED', 'NOT_APPLICABLE', 'REJECTED'] as const;

function PrepareDialog({ check, projectId, subdivisionId, onClose }: { check: GateCheck; projectId: number; subdivisionId: number; onClose: () => void }) {
  const { t } = useTranslation();
  const [status, setStatus] = useState(check.status === 'PENDING' ? 'SATISFIED' : check.status);
  const [docId, setDocId] = useState(check.legalDocumentId ? String(check.legalDocumentId) : '');
  const [note, setNote] = useState(check.note ?? '');
  // Only VERIFIED documents of the project can satisfy an item; the server re-checks subdivision and expiry (06 §3.6).
  const docs = useLegalDocuments({ projectId, status: 'VERIFIED', pageSize: 200 });
  const usable = docs.data?.items.filter((d) => d.subdivisionId === null || d.subdivisionId === subdivisionId) ?? [];
  const m = usePrepareCheck();
  const toast = useToast();
  const needsNote = status === 'NOT_APPLICABLE' || status === 'REJECTED';
  const invalid = (status === 'SATISFIED' && !docId) || (needsNote && !note.trim());

  return (
    <Dialog open title={`${t('legal.prepare')} · ${check.requirementName}`} onClose={onClose}>
      <form
        className="flex flex-col gap-3"
        onSubmit={(e) => {
          e.preventDefault();
          if (invalid) return;
          m.mutate(
            { id: check.id, status, legalDocumentId: status === 'SATISFIED' ? Number(docId) : null, note: note.trim() || null, rowVersion: check.rowVersion },
            { onSuccess: () => { toast.show({ tone: 'success', title: t('legal.preparedToast'), description: check.requirementName }); onClose(); } },
          );
        }}
      >
        <Select label={t('legal.checkStatus')} value={status} onChange={(e) => setStatus(e.target.value)}
          options={CHECK_STATUSES.filter((s) => s !== 'NOT_APPLICABLE' || canMarkNotApplicable(check))
            .map((s) => ({ value: s, label: t(`legal.checkStatuses.${s}`) }))} />
        {status === 'SATISFIED' && (
          <Select label={t('legal.document')} required value={docId} onChange={(e) => setDocId(e.target.value)} placeholder={t('legal.chooseDocument')}
            hint={docs.isSuccess && usable.length === 0 ? t('legal.noVerifiedDocuments') : undefined}
            options={usable.map((d) => ({ value: String(d.id),
              label: `${d.typeCode} · ${d.documentNo} ${d.expiryDate ? `(${t('legal.expiry')} ${formatDate(d.expiryDate)})` : ''}`.trim() }))} />
        )}
        <Input label={t('legal.note')} required={needsNote} maxLength={1000} value={note} onChange={(e) => setNote(e.target.value)} />
        <p className="text-xs text-ink-muted">{t('legal.prepareHint')}</p>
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

function DecisionDialog({ gate, onClose }: { gate: SalesGateView; onClose: () => void }) {
  const { t } = useTranslation();
  const targets = GATE_LEVELS.filter((l) => l !== gate.currentLevel);
  const [toLevel, setToLevel] = useState<string>(targets.find((l) => l === gate.readyLevel) ?? targets[0] ?? 'CLOSED');
  const [reason, setReason] = useState('');
  const m = useSubmitGateDecision();
  const toast = useToast();
  const opening = GATE_LEVELS.indexOf(toLevel as (typeof GATE_LEVELS)[number]) > GATE_LEVELS.indexOf(gate.currentLevel as (typeof GATE_LEVELS)[number]);
  const ready = gate.levels.find((l) => l.level === toLevel);

  return (
    <Dialog open title={t('legal.submitDecision')} onClose={onClose}>
      <form
        className="flex flex-col gap-3"
        onSubmit={(e) => {
          e.preventDefault();
          if (!reason.trim()) return;
          m.mutate({ subdivisionId: gate.subdivisionId, toLevel, reason: reason.trim() }, {
            onSuccess: () => { toast.show({ tone: 'success', title: t('legal.decisionSubmitted') }); onClose(); },
          });
        }}
      >
        <p className="text-sm">
          {t('legal.currentLevel')}: <strong>{t(`legal.levels.${gate.currentLevel}`)}</strong>
        </p>
        <Select label={t('legal.toLevel')} value={toLevel} onChange={(e) => setToLevel(e.target.value)}
          options={targets.map((l) => ({ value: l, label: t(`legal.levels.${l}`) }))} />
        {opening && ready && !ready.ready && (
          <p role="alert" className="flex items-start gap-2 rounded-md bg-warning-soft px-3 py-2 text-sm text-warning-fg">
            <TriangleAlert className="mt-0.5 h-4 w-4 shrink-0" aria-hidden />
            {t('legal.notReadyWarning', { count: ready.gaps.length })}
          </p>
        )}
        <Input label={t('legal.reason')} required maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} />
        <p className="text-xs text-ink-muted">{t('legal.decisionHint')}</p>
        {m.isError && <ErrorState error={m.error} />}
        <div className="flex justify-end gap-2">
          <Button type="button" onClick={onClose}>
            {t('app.cancel')}
          </Button>
          <Button type="submit" variant="primary" loading={m.isPending} disabled={!reason.trim()}>
            {t('legal.submit')}
          </Button>
        </div>
      </form>
    </Dialog>
  );
}

/** Requirement name for a gap code (from the rule's requirement list the API returns). */
const requirementName = (g: SalesGateView, level: string, code: string) =>
  g.requirements.find((r) => r.gateLevel === level && r.code === code)?.name ?? code;

/**
 * "Hồ sơ còn thiếu": the gaps the SERVER computed for the next level that is not ready (SalesGateRules.Gaps). Nothing is computed here.
 * Hidden when every level is ready.
 */
function MissingDocuments({ g }: { g: SalesGateView }) {
  const { t } = useTranslation();
  const next = g.levels.find((l) => !l.ready && l.gaps.length > 0);
  if (!next) return null;
  return (
    <section role="region" aria-label={t('legal.missing.title', { level: t(`legal.levels.${next.level}`) })}
      className="rounded-lg border border-warning/25 bg-warning-soft px-4 py-3 text-warning-fg lg:col-span-3">
      <h2 className="flex items-center gap-2 text-sm font-semibold">
        <FileWarning className="h-4 w-4 shrink-0" aria-hidden />
        {t('legal.missing.title', { level: t(`legal.levels.${next.level}`) })}
      </h2>
      <ul className="mt-2 grid gap-1 text-sm sm:grid-cols-2">
        {next.gaps.map((gap) => (
          <li key={`${gap.gateLevel}-${gap.requirementCode}`} className="flex min-w-0 flex-wrap items-baseline gap-x-2">
            <span className="font-medium">{gap.requirementCode === '*'
              ? (gap.reason === 'LEVEL_NOT_CONFIGURED' ? t('legal.problems.LEVEL_NOT_CONFIGURED') : t('legal.ruleMissing'))
              : requirementName(g, gap.gateLevel, gap.requirementCode)}</span>
            {gap.requirementCode !== '*' && (
              <span className="text-caption">
                {t(`legal.levels.${gap.gateLevel}`)} · {t(`legal.problems.${gap.reason}`, { defaultValue: gap.reason })}
              </span>
            )}
          </li>
        ))}
      </ul>
      <p className="mt-2 text-caption">{t('legal.missing.hint')}</p>
    </section>
  );
}

function GateDetail({ sid }: { sid: number }) {
  const { t } = useTranslation();
  const toast = useToast();
  const q = useSalesGate(sid);
  const sync = useSyncGate();
  const confirm = useConfirmCheck();
  const cancel = useCancelGateDecision();
  const canPrepare = useCan('lgl.salesgate.prepare');
  const canConfirm = useCan('lgl.salesgate.confirm');
  const canSubmit = useCan('lgl.salesgate.submit');
  const [preparing, setPreparing] = useState<GateCheck | null>(null);
  const [deciding, setDeciding] = useState(false);

  if (q.isPending) return <Loading />;
  if (q.isError) return <ErrorState error={q.error} onRetry={() => void q.refetch()} />;
  const g = q.data;
  const missingChecks = g.requirements.some((r) => r.checkId === null);

  const checkColumns: DataColumn<GateCheck>[] = [
    { key: 'level', header: t('legal.level'), cell: (c) => t(`legal.levels.${c.gateLevel}`) },
    { key: 'requirement', header: t('legal.requirement'), cell: (c) => (
      <div className="min-w-[10rem]">
        {c.requirementName}
        {c.requirementKind && (
          <Badge className="ml-1" tone={c.requirementKind === 'LEGAL_MANDATORY' ? 'danger' : 'neutral'}>{t(`legal.kinds.${c.requirementKind}`)}</Badge>
        )}
        {!c.required && <span className="ml-1 text-caption text-ink-muted">({t('legal.notRequired')})</span>}
        {c.note && <div className="text-caption text-ink-muted">{c.note}</div>}
      </div>
    ) },
    { key: 'status', header: t('legal.checkStatus'), cell: (c) => (
      <div className="flex flex-col items-start gap-0.5">
        <CheckStatusBadge status={c.status} />
        {c.problem && <span className={cx('text-caption', c.required ? 'text-danger-fg' : 'text-ink-muted')}>{t(`legal.problems.${c.problem}`)}</span>}
      </div>
    ) },
    { key: 'document', header: t('legal.document'), cell: (c) => (
      <>
        {c.documentNo ?? '—'}
        {c.documentExpiryDate && <div className="num text-caption text-ink-muted">{t('legal.expiry')} {formatDate(c.documentExpiryDate)}</div>}
      </>
    ) },
    { key: 'confirmed', header: t('legal.confirmed'), numeric: true, cell: (c) => <span className="text-ink-muted">{c.confirmedAt ? formatDateTime(c.confirmedAt) : '—'}</span> },
    { key: 'actions', header: <span className="sr-only">{t('legal.actionsColumn')}</span>, align: 'right', className: 'whitespace-nowrap', cell: (c) => (
      <div className="flex justify-end gap-2">
        {canPrepare && (
          <Button size="sm" onClick={() => setPreparing(c)} disabled={!!g.pendingDecision}>
            {t('legal.prepare')}
          </Button>
        )}
        {canConfirm && c.status !== 'PENDING' && !c.confirmedAt && (
          <Button
            size="sm"
            variant="primary"
            loading={confirm.isPending && confirm.variables?.id === c.id}
            onClick={() => confirm.mutate({ id: c.id, rowVersion: c.rowVersion }, {
              onSuccess: () => toast.show({ tone: 'success', title: t('legal.confirmedToast'), description: c.requirementName }),
            })}
          >
            {t('legal.confirm')}
          </Button>
        )}
      </div>
    ) },
  ];

  return (
    <div className="grid gap-4 lg:grid-cols-3">
      <MissingDocuments g={g} />
      <Card title={t('legal.gateStatus')}>
        <dl className="grid grid-cols-2 gap-x-3 gap-y-2 text-sm">
          <dt className="text-ink-muted">{t('legal.currentLevel')}</dt>
          <dd><Badge tone={g.currentLevel === 'CLOSED' ? 'neutral' : 'primary'}>{t(`legal.levels.${g.currentLevel}`)}</Badge></dd>
          <dt className="text-ink-muted">{t('legal.readyLevel')}</dt>
          <dd>{t(`legal.levels.${g.readyLevel}`)}</dd>
          {g.effectiveLevel && (
            <>
              <dt className="text-ink-muted" title={t('legal.effectiveLevelHint')}>{t('legal.effectiveLevel')}</dt>
              <dd><Badge tone={g.effectiveLevel === g.currentLevel ? (g.effectiveLevel === 'CLOSED' ? 'neutral' : 'success') : 'danger'}>
                {t(`legal.levels.${g.effectiveLevel}`)}</Badge></dd>
            </>
          )}
          <dt className="text-ink-muted">{t('legal.rule')}</dt>
          <dd>{g.ruleConfigured ? <span className="num">#{g.ruleVersionId}</span> : <span className="text-danger-fg">{g.ruleProblem ?? t('legal.ruleMissing')}</span>}</dd>
        </dl>
        <ol className="mt-4 flex flex-col gap-2 text-sm" aria-label={t('legal.levelsTitle')}>
          {g.levels.map((l) => (
            <li key={l.level} className="flex items-center gap-2">
              {l.ready ? <CheckCircle2 className="h-4 w-4 shrink-0 text-success-fg" aria-hidden /> : <XCircle className="h-4 w-4 shrink-0 text-danger-fg" aria-hidden />}
              <span className="font-medium">{t(`legal.levels.${l.level}`)}</span>
              <span className="sr-only">{l.ready ? t('legal.levelReady') : t('legal.levelNotReady')}</span>
              {!l.ready && <span className="text-ink-muted">· {t('legal.gaps', { count: l.gaps.length })}</span>}
            </li>
          ))}
        </ol>
        {g.effectiveLevel && g.effectiveLevel !== g.currentLevel && (
          <p role="alert" className="mt-3 flex items-start gap-2 rounded-md bg-danger-soft px-3 py-2 text-sm text-danger-fg">
            <TriangleAlert className="mt-0.5 h-4 w-4 shrink-0" aria-hidden />
            {t('legal.effectiveBelowCurrent', { level: t(`legal.levels.${g.effectiveLevel}`) })}
          </p>
        )}
        {g.warnings.length > 0 && (
          <div role="note" className="mt-3 rounded-md bg-warning-soft px-3 py-2 text-sm text-warning-fg">
            <div className="mb-1 flex items-center gap-1.5 font-medium"><TriangleAlert className="h-4 w-4" aria-hidden />{t('legal.warningsTitle')}</div>
            <ul className="flex flex-col gap-1">
              {g.warnings.map((w) => (
                <li key={w}>{w}</li>
              ))}
            </ul>
          </div>
        )}
        <div className="mt-3 flex flex-wrap gap-2">
          {canSubmit && !g.pendingDecision && (
            <Button variant="primary" icon={<ShieldCheck className="h-4 w-4" aria-hidden />} onClick={() => setDeciding(true)}>
              {t('legal.submitDecision')}
            </Button>
          )}
        </div>
        {g.pendingDecision && (
          <div className="mt-3 rounded-md border border-line bg-surface-2 px-3 py-2 text-sm">
            <p className="flex flex-wrap items-center gap-2">
              <DecisionStatusBadge status={g.pendingDecision.status} />
              {t('legal.pendingDecision', { from: t(`legal.levels.${g.pendingDecision.fromLevel}`), to: t(`legal.levels.${g.pendingDecision.toLevel}`) })}
            </p>
            <p className="mt-1 text-ink-muted">{g.pendingDecision.reason}</p>
            {canSubmit && (
              <Button
                className="mt-2"
                size="sm"
                loading={cancel.isPending}
                onClick={() => cancel.mutate({ id: g.pendingDecision!.id, reason: t('legal.cancelledByUser') })}
              >
                {t('legal.cancelDecision')}
              </Button>
            )}
            {cancel.isError && <ErrorState error={cancel.error} />}
          </div>
        )}
      </Card>

      <Card
        title={t('legal.checklist')}
        className="lg:col-span-2"
        padding="none"
        actions={
          canPrepare &&
          missingChecks && (
            <Button size="sm" icon={<RefreshCw className="h-4 w-4" aria-hidden />} loading={sync.isPending}
              onClick={() => sync.mutate(sid, { onSuccess: () => toast.show({ tone: 'success', title: t('legal.syncedToast') }) })}>
              {t('legal.sync')}
            </Button>
          )
        }
      >
        {(sync.isError || confirm.isError) && (
          <div className="p-3">
            {sync.isError && <ErrorState error={sync.error} />}
            {confirm.isError && <ErrorState error={confirm.error} />}
          </div>
        )}
        {g.checks.length === 0 ? (
          <EmptyState icon={<ClipboardList className="h-6 w-6" aria-hidden />} title={g.ruleConfigured ? t('legal.noChecks') : t('legal.ruleMissing')} />
        ) : (
          <DataTable<GateCheck> caption={t('legal.checklist')} columns={checkColumns} rows={g.checks} rowKey={(c) => c.id} />
        )}
      </Card>

      <Card title={t('legal.decisions')} className="lg:col-span-3">
        {g.decisions.length === 0 ? (
          <EmptyState size="sm">{t('legal.noDecisions')}</EmptyState>
        ) : (
          <ol className="flex flex-col gap-3" aria-label={t('legal.decisions')}>
            {g.decisions.map((d: GateDecision) => (
              <li key={d.id} className="flex flex-wrap items-start justify-between gap-2 border-l-2 border-line pl-3 text-sm">
                <div className="min-w-0">
                  <div className="flex flex-wrap items-center gap-2">
                    <span className="font-medium">{t(`legal.levels.${d.fromLevel}`)} → {t(`legal.levels.${d.toLevel}`)}</span>
                    <DecisionStatusBadge status={d.status} />
                  </div>
                  <div className="text-ink-muted">{d.reason}</div>
                  {d.decisionComment && <div className="text-caption text-ink-muted">{d.decisionComment}</div>}
                </div>
                <span className="num text-caption text-ink-muted">
                  {formatDateTime(d.createdAt)}
                  {d.decidedAt && ` → ${formatDateTime(d.decidedAt)}`}
                </span>
              </li>
            ))}
          </ol>
        )}
      </Card>

      {preparing && <PrepareDialog check={preparing} projectId={g.projectId} subdivisionId={g.subdivisionId} onClose={() => setPreparing(null)} />}
      {deciding && <DecisionDialog gate={g} onClose={() => setDeciding(false)} />}
    </div>
  );
}

/** Sales gate per subdivision (02 §4, 06 §3.6): checklist from the approved rule, two-person prepare/confirm, decision via workflow. */
export function SalesGatePage() {
  const { t } = useTranslation();
  const [params, setParams] = useSearchParams();
  const projectId = params.get('projectId') ? Number(params.get('projectId')) : null;
  const subdivisionId = params.get('subdivisionId') ? Number(params.get('subdivisionId')) : null;
  const projects = useProjectOptions();
  const subdivisions = useSubdivisionOptions(projectId);

  return (
    <>
      <PageHeader title={t('legal.salesGate')} description={t('legal.salesGateIntro')}
        toolbar={(
          <>
            <Select label={t('legal.chooseProject')} hideLabel className="w-full sm:w-72" value={projectId === null ? '' : String(projectId)}
              onChange={(e) => setParams(e.target.value ? { projectId: e.target.value } : {})}
              options={[{ value: '', label: t('legal.chooseProject') },
                ...(projects.data ?? []).map((p) => ({ value: String(p.id), label: `${p.projectCode} · ${p.projectName}` }))]} />
            <Select label={t('legal.chooseSubdivision')} hideLabel className="w-full sm:w-72" value={subdivisionId === null ? '' : String(subdivisionId)}
              disabled={projectId === null}
              onChange={(e) => setParams(e.target.value ? { projectId: String(projectId), subdivisionId: e.target.value } : { projectId: String(projectId) })}
              options={[{ value: '', label: t('legal.chooseSubdivision') },
                ...(subdivisions.data ?? []).map((s) => ({ value: String(s.id),
                  label: `${s.subdivisionCode} · ${s.subdivisionName} (${t(`legal.levels.${s.salesGateLevel}`)})` }))]} />
          </>
        )} />
      {subdivisionId === null
        ? <Card><EmptyState icon={<ShieldCheck className="h-6 w-6" aria-hidden />} title={t('legal.chooseSubdivisionHint')} /></Card>
        : <GateDetail key={subdivisionId} sid={subdivisionId} />}
    </>
  );
}
