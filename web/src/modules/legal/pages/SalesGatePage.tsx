import { CheckCircle2, RefreshCw, ShieldCheck, XCircle } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useSearchParams } from 'react-router';
import { Button, Card, Dialog, EmptyState, ErrorState, Field, Loading, PageHeader, cx } from '../../../design-system';
import { formatDate, formatDateTime } from '../../../platform/format';
import { useCan } from '../../../platform/permissions/useCan';
import {
  GATE_LEVELS,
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
  type SalesGateView,
} from '../api';

const select = 'rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm';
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
            { onSuccess: onClose },
          );
        }}
      >
        <label className="flex flex-col gap-1 text-sm font-medium">
          {t('legal.checkStatus')}
          <select className={select} value={status} onChange={(e) => setStatus(e.target.value)}>
            {CHECK_STATUSES.map((s) => (
              <option key={s} value={s}>
                {t(`legal.checkStatuses.${s}`)}
              </option>
            ))}
          </select>
        </label>
        {status === 'SATISFIED' && (
          <label className="flex flex-col gap-1 text-sm font-medium">
            {t('legal.document')}
            <select className={select} value={docId} onChange={(e) => setDocId(e.target.value)} required>
              <option value="">{t('legal.chooseDocument')}</option>
              {usable.map((d) => (
                <option key={d.id} value={d.id}>
                  {d.typeCode} · {d.documentNo} {d.expiryDate ? `(${t('legal.expiry')} ${formatDate(d.expiryDate)})` : ''}
                </option>
              ))}
            </select>
            {docs.isSuccess && usable.length === 0 && <span className="text-xs text-ink-muted">{t('legal.noVerifiedDocuments')}</span>}
          </label>
        )}
        <Field label={t('legal.note')} required={needsNote} maxLength={1000} value={note} onChange={(e) => setNote(e.target.value)} />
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
  const opening = GATE_LEVELS.indexOf(toLevel as (typeof GATE_LEVELS)[number]) > GATE_LEVELS.indexOf(gate.currentLevel as (typeof GATE_LEVELS)[number]);
  const ready = gate.levels.find((l) => l.level === toLevel);

  return (
    <Dialog open title={t('legal.submitDecision')} onClose={onClose}>
      <form
        className="flex flex-col gap-3"
        onSubmit={(e) => {
          e.preventDefault();
          if (!reason.trim()) return;
          m.mutate({ subdivisionId: gate.subdivisionId, toLevel, reason: reason.trim() }, { onSuccess: onClose });
        }}
      >
        <p className="text-sm">
          {t('legal.currentLevel')}: <strong>{t(`legal.levels.${gate.currentLevel}`)}</strong>
        </p>
        <label className="flex flex-col gap-1 text-sm font-medium">
          {t('legal.toLevel')}
          <select className={select} value={toLevel} onChange={(e) => setToLevel(e.target.value)}>
            {targets.map((l) => (
              <option key={l} value={l}>
                {t(`legal.levels.${l}`)}
              </option>
            ))}
          </select>
        </label>
        {opening && ready && !ready.ready && (
          <p className="rounded-md bg-warning-soft px-3 py-2 text-sm text-warning-fg">{t('legal.notReadyWarning', { count: ready.gaps.length })}</p>
        )}
        <Field label={t('legal.reason')} required maxLength={1000} value={reason} onChange={(e) => setReason(e.target.value)} />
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

function GateDetail({ sid }: { sid: number }) {
  const { t } = useTranslation();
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

  return (
    <div className="grid gap-4 lg:grid-cols-3">
      <Card title={t('legal.gateStatus')}>
        <dl className="grid grid-cols-2 gap-x-3 gap-y-2 text-sm">
          <dt className="text-ink-muted">{t('legal.currentLevel')}</dt>
          <dd className="font-semibold">{t(`legal.levels.${g.currentLevel}`)}</dd>
          <dt className="text-ink-muted">{t('legal.readyLevel')}</dt>
          <dd>{t(`legal.levels.${g.readyLevel}`)}</dd>
          <dt className="text-ink-muted">{t('legal.rule')}</dt>
          <dd>{g.ruleConfigured ? `#${g.ruleVersionId}` : <span className="text-danger-fg">{g.ruleProblem ?? t('legal.ruleMissing')}</span>}</dd>
        </dl>
        <ul className="mt-3 flex flex-col gap-1 text-sm">
          {g.levels.map((l) => (
            <li key={l.level} className="flex items-center gap-2">
              {l.ready ? <CheckCircle2 className="h-4 w-4 text-success-fg" aria-hidden /> : <XCircle className="h-4 w-4 text-danger-fg" aria-hidden />}
              {t(`legal.levels.${l.level}`)}
              {!l.ready && <span className="text-ink-muted">· {t('legal.gaps', { count: l.gaps.length })}</span>}
            </li>
          ))}
        </ul>
        {g.warnings.length > 0 && (
          <ul className="mt-3 flex flex-col gap-1 rounded-md bg-warning-soft px-3 py-2 text-sm text-warning-fg">
            {g.warnings.map((w) => (
              <li key={w}>{w}</li>
            ))}
          </ul>
        )}
        <div className="mt-3 flex flex-wrap gap-2">
          {canSubmit && !g.pendingDecision && (
            <Button variant="primary" onClick={() => setDeciding(true)}>
              <ShieldCheck className="h-4 w-4" aria-hidden />
              {t('legal.submitDecision')}
            </Button>
          )}
        </div>
        {g.pendingDecision && (
          <div className="mt-3 rounded-md border border-line px-3 py-2 text-sm">
            <p>
              {t('legal.pendingDecision', { from: t(`legal.levels.${g.pendingDecision.fromLevel}`), to: t(`legal.levels.${g.pendingDecision.toLevel}`) })}
            </p>
            <p className="text-ink-muted">{g.pendingDecision.reason}</p>
            {canSubmit && (
              <Button
                className="mt-2"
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
        actions={
          canPrepare &&
          missingChecks && (
            <Button loading={sync.isPending} onClick={() => sync.mutate(sid)}>
              <RefreshCw className="h-4 w-4" aria-hidden />
              {t('legal.sync')}
            </Button>
          )
        }
      >
        {sync.isError && <ErrorState error={sync.error} />}
        {confirm.isError && <ErrorState error={confirm.error} />}
        {g.checks.length === 0 ? (
          <EmptyState>{g.ruleConfigured ? t('legal.noChecks') : t('legal.ruleMissing')}</EmptyState>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full text-sm">
              <thead className="text-left text-ink-muted">
                <tr>
                  <th className="px-3 py-2 font-medium">{t('legal.level')}</th>
                  <th className="px-3 py-2 font-medium">{t('legal.requirement')}</th>
                  <th className="px-3 py-2 font-medium">{t('legal.checkStatus')}</th>
                  <th className="px-3 py-2 font-medium">{t('legal.document')}</th>
                  <th className="px-3 py-2 font-medium">{t('legal.confirmed')}</th>
                  <th className="px-3 py-2" />
                </tr>
              </thead>
              <tbody>
                {g.checks.map((c) => (
                  <tr key={c.id} className="border-t border-line align-top">
                    <td className="px-3 py-2">{t(`legal.levels.${c.gateLevel}`)}</td>
                    <td className="px-3 py-2">
                      {c.requirementName}
                      {!c.required && <span className="ml-1 text-xs text-ink-muted">({t('legal.notRequired')})</span>}
                      {c.note && <div className="text-xs text-ink-muted">{c.note}</div>}
                    </td>
                    <td className="px-3 py-2">
                      {t(`legal.checkStatuses.${c.status}`)}
                      {c.problem && <div className={cx('text-xs', c.required ? 'text-danger-fg' : 'text-ink-muted')}>{t(`legal.problems.${c.problem}`)}</div>}
                    </td>
                    <td className="px-3 py-2">
                      {c.documentNo ?? '—'}
                      {c.documentExpiryDate && <div className="text-xs text-ink-muted">{t('legal.expiry')} {formatDate(c.documentExpiryDate)}</div>}
                    </td>
                    <td className="px-3 py-2 text-ink-muted">{c.confirmedAt ? formatDateTime(c.confirmedAt) : '—'}</td>
                    <td className="whitespace-nowrap px-3 py-2 text-right">
                      {canPrepare && (
                        <Button onClick={() => setPreparing(c)} disabled={!!g.pendingDecision}>
                          {t('legal.prepare')}
                        </Button>
                      )}
                      {canConfirm && c.status !== 'PENDING' && !c.confirmedAt && (
                        <Button
                          className="ml-2"
                          variant="primary"
                          loading={confirm.isPending && confirm.variables?.id === c.id}
                          onClick={() => confirm.mutate({ id: c.id, rowVersion: c.rowVersion })}
                        >
                          {t('legal.confirm')}
                        </Button>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </Card>

      <Card title={t('legal.decisions')} className="lg:col-span-3">
        {g.decisions.length === 0 ? (
          <EmptyState>{t('legal.noDecisions')}</EmptyState>
        ) : (
          <ul className="divide-y divide-line text-sm">
            {g.decisions.map((d) => (
              <li key={d.id} className="flex flex-wrap justify-between gap-2 py-1.5">
                <span>
                  {t(`legal.levels.${d.fromLevel}`)} → {t(`legal.levels.${d.toLevel}`)} · {t(`legal.decisionStatuses.${d.status}`)}
                  <span className="ml-2 text-ink-muted">{d.reason}</span>
                </span>
                <span className="text-ink-muted">
                  {formatDateTime(d.createdAt)}
                  {d.decidedAt && ` → ${formatDateTime(d.decidedAt)}`}
                </span>
              </li>
            ))}
          </ul>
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
      <PageHeader title={t('legal.salesGate')}>{t('legal.salesGateIntro')}</PageHeader>
      <div className="mb-3 flex flex-wrap gap-2">
        <select
          className={select}
          aria-label={t('legal.chooseProject')}
          value={projectId ?? ''}
          onChange={(e) => setParams(e.target.value ? { projectId: e.target.value } : {})}
        >
          <option value="">{t('legal.chooseProject')}</option>
          {projects.data?.map((p) => (
            <option key={p.id} value={p.id}>
              {p.projectCode} · {p.projectName}
            </option>
          ))}
        </select>
        <select
          className={select}
          aria-label={t('legal.chooseSubdivision')}
          value={subdivisionId ?? ''}
          disabled={projectId === null}
          onChange={(e) => setParams(e.target.value ? { projectId: String(projectId), subdivisionId: e.target.value } : { projectId: String(projectId) })}
        >
          <option value="">{t('legal.chooseSubdivision')}</option>
          {subdivisions.data?.map((s) => (
            <option key={s.id} value={s.id}>
              {s.subdivisionCode} · {s.subdivisionName} ({t(`legal.levels.${s.salesGateLevel}`)})
            </option>
          ))}
        </select>
      </div>
      {subdivisionId === null ? <EmptyState>{t('legal.chooseSubdivisionHint')}</EmptyState> : <GateDetail key={subdivisionId} sid={subdivisionId} />}
    </>
  );
}
