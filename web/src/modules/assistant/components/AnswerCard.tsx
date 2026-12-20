import { AlertTriangle, Ban, Database, ExternalLink, ShieldAlert, Sparkles } from 'lucide-react';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Badge, cx, focusRing } from '../../../design-system';
import { isRefusal } from '../api';
import { entityPath, groundingBadge, markUnverified, needsVerification, otherNotices, toolKey, type AnswerTurn } from '../answer';

/** A labelled part of an answer: icon + name + one-line meaning, so the kind of content never depends on colour. */
function Part({ icon, title, hint, tone, children, testId }: {
  icon: ReactNode; title: string; hint: string; tone: 'source' | 'inference' | 'verify'; children: ReactNode; testId: string;
}) {
  return (
    <section data-testid={testId} aria-label={title}
      className={cx('rounded-md border px-3 py-2',
        tone === 'source' && 'border-line bg-surface',
        tone === 'inference' && 'border-ai/20 bg-ai-soft',
        tone === 'verify' && 'border-warning/30 bg-warning-soft')}>
      <header className={cx('mb-1 flex items-center gap-1.5 text-caption font-semibold',
        tone === 'source' ? 'text-ink-muted' : tone === 'inference' ? 'text-ai' : 'text-warning-fg')}>
        <span aria-hidden className="inline-flex [&>svg]:h-3.5 [&>svg]:w-3.5">{icon}</span>
        <span>{title}</span>
        <span className="sr-only">– {hint}</span>
      </header>
      {children}
    </section>
  );
}

/**
 * One assistant answer (audit F15): header (agent, prompt version, grounding badge), then three labelled parts –
 * "Dữ liệu nguồn" (tools the server ran, the record on screen with a link), "AI suy luận" (the model's text, unverified figures highlighted)
 * and "Cần người xác minh" (grounding warning, unmatched figures, notices). Refusals and errors are shown as such, never as facts.
 */
export function AnswerCard({ turn }: { turn: AnswerTurn }) {
  const { t } = useTranslation();
  if (turn.status === 'ERROR') {
    return (
      <div role="alert" className="mr-6 flex gap-2 rounded-lg border border-danger/25 bg-danger-soft px-3 py-2 text-sm text-danger-fg">
        <AlertTriangle aria-hidden className="mt-0.5 h-4 w-4 shrink-0" />
        <div><div className="font-medium">{t('ai.errorTitle')}</div><div className="whitespace-pre-wrap">{turn.text}</div></div>
      </div>
    );
  }
  if (isRefusal(turn.status)) {
    return (
      <div className="mr-6 rounded-lg border border-line bg-surface-2 px-3 py-2 text-sm" data-testid="ai-refusal">
        <Badge tone="danger" icon={<Ban />}>{t(`ai.status.${turn.status}`)}</Badge>
        <p className="mt-1.5 whitespace-pre-wrap text-ink">{turn.text}</p>
        {otherNotices(turn).map((n) => <p key={n} className="mt-1 text-caption text-ink-muted">{n}</p>)}
      </div>
    );
  }

  const badge = groundingBadge(turn.groundingStatus ?? turn.grounding);
  const segments = markUnverified(turn.text, turn.unmatched);
  const tools = turn.toolsUsed ?? [];
  const link = entityPath(turn.about);
  const notices = otherNotices(turn);
  return (
    <article className="mr-2 flex flex-col gap-2 rounded-lg border border-line bg-surface-elevated p-2.5 shadow-card sm:mr-6" aria-label={t('ai.title')}>
      <div className="flex flex-wrap items-center gap-1.5 text-caption text-ink-muted">
        {turn.agentName && (
          <span className="font-medium text-ink">
            {t('ai.agent', { name: turn.agentName })}
            {turn.promptVersion != null && <span className="ml-1 font-normal text-ink-muted">{t('aiAgents.promptVersion', { version: turn.promptVersion })}</span>}
          </span>
        )}
        {badge && <Badge size="sm" tone={badge.tone} dot>{t(badge.key)}</Badge>}
        {turn.fallbackUsed && <Badge size="sm" tone="neutral">{t('ai.fallback')}</Badge>}
      </div>

      <Part testId="ai-part-source" tone="source" icon={<Database />} title={t('ai.part.source')} hint={t('ai.part.sourceHint')}>
        {turn.fromHistory ? (
          <p className="text-caption text-ink-muted">{t('ai.historyNoSources')}</p>
        ) : (
          <>
            {tools.length > 0 ? (
              <ul className="flex flex-wrap gap-1" aria-label={t('ai.sources', { tools: tools.join(', ') })}>
                {tools.map((code) => (
                  <li key={code}><Badge size="sm" tone="map" title={code}>{t(toolKey(code), { defaultValue: code })}</Badge></li>
                ))}
              </ul>
            ) : (
              <p className="text-caption text-ink-muted">{t('ai.noTools')}</p>
            )}
            {turn.about && (
              <p className="mt-1 flex flex-wrap items-center gap-1 text-caption text-ink-muted">
                {t('ai.contextRecord', { label: turn.about.label ?? `${turn.about.type} #${turn.about.id}` })}
                {link && (
                  <Link to={link} className={cx('inline-flex items-center gap-0.5 rounded-sm font-medium text-primary hover:underline', focusRing)}>
                    {t('ai.openRecord')}<ExternalLink aria-hidden className="h-3 w-3" />
                  </Link>
                )}
              </p>
            )}
          </>
        )}
      </Part>

      <Part testId="ai-part-inference" tone="inference" icon={<Sparkles />} title={t('ai.part.inference')} hint={t('ai.part.inferenceHint')}>
        <div className="whitespace-pre-wrap text-sm leading-relaxed text-ink">
          {segments.map((s, i) => s.unverified ? (
            <mark key={i} data-unverified className="rounded-sm bg-warning-soft px-0.5 text-warning-fg underline decoration-warning decoration-dotted underline-offset-2">
              {s.text}<span className="sr-only"> {t('ai.unverifiedMark')}</span>
            </mark>
          ) : <span key={i}>{s.text}</span>)}
        </div>
      </Part>

      {needsVerification(turn) && (
        <Part testId="ai-part-verify" tone="verify" icon={<ShieldAlert />} title={t('ai.part.verify')} hint={t('ai.part.verifyHint')}>
          <div role="status" className="flex flex-col gap-1 text-caption text-warning-fg">
            {turn.groundingWarning ? <p>{turn.groundingWarning}</p>
              : (turn.groundingStatus ?? turn.grounding) === 'PARTIAL' || (turn.groundingStatus ?? turn.grounding) === 'UNGROUNDED'
                ? <p>{t(`aiEval.grounding.${turn.groundingStatus ?? turn.grounding}`)}</p> : null}
            {(turn.unmatched?.length ?? 0) > 0 && (
              <div>
                <span>{t('ai.unverifiedNumbers')}</span>{' '}
                <span className="inline-flex flex-wrap gap-1 align-middle">
                  {turn.unmatched!.map((u) => <span key={u} className="num rounded-sm border border-warning/40 bg-surface px-1 font-medium">{u}</span>)}
                </span>
              </div>
            )}
            {turn.status === 'INCOMPLETE' && <p>{t('ai.incomplete')}</p>}
            {notices.map((n) => <p key={n}>{n}</p>)}
          </div>
        </Part>
      )}
    </article>
  );
}
