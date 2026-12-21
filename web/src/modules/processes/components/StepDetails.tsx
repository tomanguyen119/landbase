import { ExternalLink, Info, Lightbulb, SquarePlus, TriangleAlert, X } from 'lucide-react';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Badge, Button, ButtonLink, cx, focusRing, type Tone } from '../../../design-system';
import { DetailSection } from '../../../design-system/DetailSection';
import { STATE_CLS, STATE_ICON } from '../../../design-system/FlowDiagram';
import { useAuthStore } from '../../../platform/auth/authStore';
import type { ModuleKey, ProcessDefinition, ProcessStep, StepState } from '../../../platform/processes/types';
import { canOpenRoute } from '../model';

/** A bulleted list, or "—" (never an invented value). */
export function Bullets({ items, empty = '—' }: { items: ReactNode[] | undefined; empty?: string }) {
  if (!items || items.length === 0) return <p className="text-sm text-ink-subtle">{empty}</p>;
  return <ul className="list-disc space-y-0.5 pl-5 text-sm text-ink marker:text-ink-subtle">{items.map((x, i) => <li key={i}>{x}</li>)}</ul>;
}

export function ModuleChips({ modules }: { modules: ModuleKey[] }) {
  const { t } = useTranslation();
  if (modules.length === 0) return <p className="text-sm text-ink-subtle">—</p>;
  return <div className="flex flex-wrap gap-1">{modules.map((m) => <Badge key={m} tone="map">{t(`processes.module.${m}`)}</Badge>)}</div>;
}

export function StateBadge({ state }: { state: StepState }) {
  const { t } = useTranslation();
  const Icon = STATE_ICON[state];
  return (
    <span className={cx('inline-flex items-center gap-1 rounded-full border px-2 py-0.5 text-caption font-medium', STATE_CLS[state].badge)}>
      <Icon className="h-3 w-3" aria-hidden />{t(`processes.state.${state}`)}
    </span>
  );
}

const NOTE_TONE: Record<'gap' | 'assumption' | 'rule', Tone> = { gap: 'warning', assumption: 'info', rule: 'neutral' };
const NOTE_ICON = { gap: TriangleAlert, assumption: Lightbulb, rule: Info } as const;

/** Gap / assumption / rule notes, each clearly labelled (never presented as an implemented rule). */
export function ProcessNotes({ notes }: { notes: ProcessDefinition['notes'] }) {
  const { t } = useTranslation();
  if (!notes?.length) return null;
  return (
    <ul className="flex flex-col gap-1.5">
      {notes.map((n, i) => {
        const Icon = NOTE_ICON[n.kind];
        return (
          <li key={i} className="flex items-start gap-2 text-sm text-ink">
            <Badge tone={NOTE_TONE[n.kind]} icon={<Icon />}>{t(`processes.note.${n.kind}`)}</Badge>
            <span className="min-w-0">{n.text}</span>
          </li>
        );
      })}
    </ul>
  );
}

/** "Mở màn hình" when the user may open the step's route; otherwise an honest explanation. */
export function OpenScreen({ route }: { route?: string }) {
  const { t } = useTranslation();
  const me = useAuthStore((s) => s.me);
  const permissions = me?.permissions ?? [];
  if (!route) return <p className="text-caption text-ink-subtle">{t('processes.step.noRoute')}</p>;
  if (route.includes(':')) return <p className="text-caption text-ink-subtle">{t('processes.step.detailRoute')} <code className="text-footnote">{route}</code></p>;
  if (!canOpenRoute(route, permissions)) return <p className="text-caption text-ink-subtle">{t('processes.step.noAccess')}</p>;
  return <ButtonLink to={route} variant="primary" icon={<ExternalLink />}>{t('processes.step.open')}</ButtonLink>;
}

/**
 * Details of one step: purpose, owner, entry conditions, actions, data created / updated, receiving modules, exit conditions, documents,
 * common errors with their fix, the screen to open, and – clearly labelled – whether the description is an assumption.
 */
export function StepDetails({ step, state, onOpenProcess, onClose, headingLevel = 2 }: {
  step: ProcessStep; state?: StepState; onOpenProcess?: (id: string) => void; onClose?: () => void; headingLevel?: 2 | 3;
}) {
  const { t } = useTranslation();
  const H = headingLevel === 2 ? 'h2' : 'h3';
  const assumption = step.source.some((s) => s.toLowerCase() === 'assumption');
  const necessity = step.necessity ?? 'required';
  return (
    <section aria-label={t('processes.step.title')} className="flex flex-col" data-testid="step-details">
      <header className="flex items-start justify-between gap-2 border-b border-line pb-3">
        <div className="min-w-0">
          <p className="text-caption font-medium text-ink-muted">{t('processes.step.title')}</p>
          <H className="text-headline text-ink">{step.label}</H>
          <div className="mt-1 flex flex-wrap gap-1">
            <Badge tone="neutral">{t(`processes.kind.${step.kind}`)}</Badge>
            <Badge tone={necessity === 'required' ? 'primary' : necessity === 'optional' ? 'neutral' : 'danger'}>{t(`processes.necessity.${necessity}`)}</Badge>
            {step.module && <Badge tone="map">{t(`processes.module.${step.module}`)}</Badge>}
            {state && <StateBadge state={state} />}
            {assumption && <Badge tone="info" icon={<Lightbulb />}>{t('processes.step.assumption')}</Badge>}
          </div>
        </div>
        {onClose && (
          <button type="button" onClick={onClose} aria-label={t('processes.step.close')}
            className={cx('rounded-sm p-1 text-ink-muted hover:bg-surface-2 hover:text-ink', focusRing)}>
            <X className="h-4 w-4" aria-hidden />
          </button>
        )}
      </header>
      <div className="flex flex-wrap items-center gap-2 py-3">
        <OpenScreen route={step.route} />
        {step.subprocess && onOpenProcess && (
          <Button size="sm" variant="soft" icon={<SquarePlus className="h-3.5 w-3.5" aria-hidden />} onClick={() => onOpenProcess(step.subprocess!)}>
            {t('processes.step.openSub')}
          </Button>
        )}
      </div>
      <DetailSection id="purpose" title={t('processes.step.purpose')}><p className="text-sm text-ink">{step.purpose || '—'}</p></DetailSection>
      <DetailSection id="owner" title={t('processes.step.owner')}>
        <p className="text-sm text-ink">{step.owner || '—'}{step.lane && step.lane !== step.owner && <span className="text-ink-muted"> · {step.lane}</span>}</p>
      </DetailSection>
      <DetailSection id="inputs" title={t('processes.step.inputs')}><Bullets items={step.inputs} /></DetailSection>
      <DetailSection id="actions" title={t('processes.step.actions')}><Bullets items={step.actions} /></DetailSection>
      <DetailSection id="creates" title={t('processes.step.creates')}><Bullets items={step.creates} /></DetailSection>
      <DetailSection id="updates" title={t('processes.step.updates')}><Bullets items={step.updates} /></DetailSection>
      <DetailSection id="next" title={t('processes.step.nextModules')}><ModuleChips modules={step.nextModules} /></DetailSection>
      <DetailSection id="exit" title={t('processes.step.exitCriteria')}><Bullets items={step.exitCriteria} /></DetailSection>
      <DetailSection id="documents" title={t('processes.step.documents')}><Bullets items={step.documents} /></DetailSection>
      {step.permissions && step.permissions.length > 0 && (
        <DetailSection id="permissions" title={t('processes.step.permissions')}>
          <div className="flex flex-wrap gap-1">{step.permissions.map((p) => <code key={p} className="rounded-sm bg-surface-2 px-1.5 py-0.5 text-footnote text-ink">{p}</code>)}</div>
        </DetailSection>
      )}
      <DetailSection id="errors" title={t('processes.step.errors')}>
        {step.commonErrors && step.commonErrors.length > 0 ? (
          <dl className="flex flex-col gap-2 text-sm">
            {step.commonErrors.map((e, i) => (
              <div key={i} className="rounded-md border border-line bg-surface-2 p-2">
                <dt className="font-medium text-ink"><span className="text-danger-fg">{t('processes.step.problem')}:</span> {e.problem}</dt>
                <dd className="mt-0.5 text-ink"><span className="font-medium text-success-fg">{t('processes.step.fix')}:</span> {e.fix}</dd>
              </div>
            ))}
          </dl>
        ) : <p className="text-sm text-ink-subtle">—</p>}
      </DetailSection>
      <DetailSection id="source" title={t('processes.step.source')}>
        <ul className="flex flex-col gap-0.5 text-footnote text-ink-muted">
          {step.source.map((s) => <li key={s} className="break-all">{s.toLowerCase() === 'assumption' ? t('processes.step.assumption') : s}</li>)}
        </ul>
      </DetailSection>
    </section>
  );
}
