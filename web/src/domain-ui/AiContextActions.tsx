import { Sparkles } from 'lucide-react';
import { useLayoutEffect, useState } from 'react';
import { createPortal } from 'react-dom';
import { useTranslation } from 'react-i18next';
import { Button } from '../design-system';
import { useAiContext, useAiContextStore, type AiEntityRef } from '../platform/ai-context/aiContextStore';
import { useCan } from '../platform/permissions/useCan';
import { presetsFor } from './aiPresets';

/**
 * The record a detail page shows, declared to the assistant (AI context protocol), plus its contextual AI buttons (ADR-099): each opens the
 * assistant with a preset question for the right agent. Render it once the record is loaded.
 */
export function AiContextActions({ entity }: { entity: AiEntityRef | null }) {
  useAiContext(entity);
  // The buttons sit in the page header's action area (PageHeader leaves a slot for them) rather than on a row of their own.
  const [slot, setSlot] = useState<Element | null | undefined>(undefined);
  useLayoutEffect(() => { setSlot(document.querySelector('[data-lb-ai-slot]')); }, []);
  if (!entity || slot === undefined) return null;
  return slot ? createPortal(<AiAskButtons entity={entity} header />, slot) : <div className="-mt-2 mb-3"><AiAskButtons entity={entity} /></div>;
}

/**
 * Buttons only (no page context): for a row inside a page – an opportunity of the customer, a quotation of the transaction – the question is
 * sent with that row as the record.
 */
export function AiAskButtons({ entity, compact, header }: { entity: AiEntityRef; compact?: boolean; header?: boolean }) {
  const { t } = useTranslation();
  const can = useCan('ai.assistant.use');
  const ask = useAiContextStore((s) => s.ask);
  const presets = presetsFor(entity.type);
  if (!can || presets.length === 0) return null;
  return (
    <span className="inline-flex flex-wrap items-center gap-2">
      {presets.map((p) => (
        <Button key={p.key} type="button" variant={compact || header ? 'ghost' : 'secondary'} className={compact ? 'px-2 py-0.5 text-xs' : header ? 'text-ink-muted hover:text-ink' : undefined}
          title={t('aiAgents.askTitle', { agent: t(`aiAgents.agents.${p.agent}`) })}
          onClick={() => ask(t(`aiAgents.actions.${p.key}.question`), p.agent, entity)}>
          <Sparkles aria-hidden className={header ? 'mr-1 inline h-4 w-4 text-teal' : 'mr-1 inline h-4 w-4'} />{t(`aiAgents.actions.${p.key}.label`)}
        </Button>
      ))}
    </span>
  );
}
