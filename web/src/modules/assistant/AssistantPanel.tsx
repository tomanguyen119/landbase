import { Bot, ExternalLink, History, MessageSquarePlus, Send, Sparkles, X } from 'lucide-react';
import { useEffect, useRef, useState, type KeyboardEvent } from 'react';
import { createPortal } from 'react-dom';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { Button, EmptyState, ErrorState, IconButton, Loading, cx, focusRing } from '../../design-system';
import { presetsFor, suggestionsFor } from '../../domain-ui/aiPresets';
import { useAiContextStore, type AiEntityRef } from '../../platform/ai-context/aiContextStore';
import { useAuthStore } from '../../platform/auth/authStore';
import { formatDateTime } from '../../platform/format';
import { useCan } from '../../platform/permissions/useCan';
import { loadMessages, useChat, useConversations } from './api';
import { entityPath, historyTurns, replyToTurn, type AnswerTurn } from './answer';
import { AnswerCard } from './components/AnswerCard';

const MAX_INPUT = 4000;

/**
 * The AI assistant panel (09 §5, slice READ/SUGGEST; ADR-099/100). Sends the question with the record on screen; the server answers with the
 * user's own permissions. Every answer is split into source data / AI inference / what a person must verify (AnswerCard). Answers are
 * suggestions: nothing here approves, posts or changes data. The panel is rendered in a portal so it is not clipped by the glass top bar.
 */
export function AssistantPanel() {
  const { t } = useTranslation();
  const can = useCan('ai.assistant.use');
  const entity = useAiContextStore((s) => s.entity);
  const open = useAiContextStore((s) => s.open);
  const setOpen = useAiContextStore((s) => s.setOpen);
  const pending = useAiContextStore((s) => s.pending);
  const take = useAiContextStore((s) => s.take);
  const ask = useAiContextStore((s) => s.ask);
  const permissions = useAuthStore((s) => s.me?.permissions);
  const [text, setText] = useState('');
  const [conversationId, setConversationId] = useState<number | null>(null);
  const [turns, setTurns] = useState<AnswerTurn[]>([]);
  const [showHistory, setShowHistory] = useState(false);
  const [loadError, setLoadError] = useState<string | null>(null);
  const chat = useChat();
  const conversations = useConversations(open && showHistory);
  const input = useRef<HTMLTextAreaElement>(null);
  const toggle = useRef<HTMLButtonElement>(null);
  const bottom = useRef<HTMLDivElement>(null);

  // A contextual button (ADR-099) or a suggestion asked a preset question: send it once, for its agent and record.
  useEffect(() => {
    if (!can || !pending || chat.isPending) return;
    const p = take();
    if (p) send(p.question, p.agent, p.entity ?? entity);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [pending?.nonce, can, chat.isPending]);

  // Focus the question box when the panel opens; keep the newest turn in view.
  useEffect(() => {
    if (open) input.current?.focus({ preventScroll: true });
  }, [open]);
  useEffect(() => {
    bottom.current?.scrollIntoView?.({ block: 'end' });
  }, [turns.length, chat.isPending]);

  if (!can) return null;

  const close = () => {
    setOpen(false);
    toggle.current?.focus();
  };
  const openConversation = async (id: number) => {
    setLoadError(null);
    try {
      setTurns(historyTurns(await loadMessages(id), t('ai.redacted')));
      setConversationId(id);
      setShowHistory(false);
    } catch (e) {
      setLoadError(e instanceof Error ? e.message : t('ai.error'));
    }
  };
  const newChat = () => {
    setConversationId(null);
    setTurns([]);
    setShowHistory(false);
    input.current?.focus();
  };

  function send(preset?: string, agent?: string, about: AiEntityRef | null = entity) {
    const message = (preset ?? text).trim();
    if (!message || chat.isPending) return;
    setTurns((x) => [...x, { role: 'user', text: message }]);
    if (preset === undefined) setText('');
    chat.mutate(
      { conversationId, message, context: about ? { type: about.type, id: about.id } : null, agent: agent ?? null },
      {
        onSuccess: (r) => {
          setConversationId(r.conversationId);
          setTurns((x) => [...x, replyToTurn(r, about)]);
        },
        onError: (e) => setTurns((x) => [...x, { role: 'assistant', text: e instanceof Error ? e.message : t('ai.error'), status: 'ERROR' }]),
      },
    );
  }

  /** A suggestion whose text ends with ": " needs the user's keyword: put it in the box instead of sending. */
  const pickSuggestion = (question: string, agent?: string, about?: AiEntityRef | null) => {
    if (question.trimEnd().endsWith(':')) {
      setText(question);
      requestAnimationFrame(() => {
        const el = input.current;
        if (el) { el.focus(); el.setSelectionRange(question.length, question.length); }
      });
    } else ask(question, agent, about ?? entity);
  };

  const contextPresets = entity ? presetsFor(entity.type) : [];
  const suggestions = suggestionsFor(permissions ?? []);
  const contextLink = entityPath(entity);

  const panel = (
    <aside
      id="ai-panel"
      aria-label={t('ai.title')}
      onKeyDown={(e: KeyboardEvent) => {
        if (e.key === 'Escape' && !e.defaultPrevented) { e.stopPropagation(); close(); }
      }}
      className="fixed bottom-0 right-0 top-12 z-40 flex w-full flex-col border-l border-line bg-canvas text-ink shadow-overlay motion-safe:animate-slide-in-right sm:max-w-[440px]"
    >
      <header className="flex items-center gap-2 border-b border-line bg-surface-elevated px-3 py-2">
        <span aria-hidden className="flex h-8 w-8 shrink-0 items-center justify-center rounded-full bg-ai-soft text-ai"><Bot className="h-4 w-4" /></span>
        <div className="min-w-0 flex-1">
          <h2 className="truncate text-headline text-ink">{t('ai.title')}</h2>
          <p className="truncate text-caption text-ink-muted">{t('ai.subtitle')}</p>
        </div>
        <IconButton label={t('ai.newChat')} icon={<MessageSquarePlus className="h-4 w-4" />} onClick={newChat} />
        <IconButton label={t('ai.history')} icon={<History className="h-4 w-4" />} pressed={showHistory} onClick={() => setShowHistory(!showHistory)} />
        <IconButton label={t('ai.close')} icon={<X className="h-4 w-4" />} onClick={close} />
      </header>

      {entity && (
        <div className="flex items-center gap-2 border-b border-line bg-surface px-3 py-1.5 text-caption text-ink-muted">
          <span className="min-w-0 flex-1 truncate">{t('ai.context', { label: entity.label ?? `${entity.type} #${entity.id}` })}</span>
          {contextLink && (
            <Link to={contextLink} className={cx('inline-flex shrink-0 items-center gap-0.5 rounded-sm font-medium text-primary hover:underline', focusRing)}>
              {t('ai.openRecord')}<ExternalLink aria-hidden className="h-3 w-3" />
            </Link>
          )}
        </div>
      )}

      {showHistory && (
        <div className="max-h-64 overflow-y-auto border-b border-line bg-surface p-2 text-sm">
          {conversations.isPending ? <Loading /> : conversations.isError ? (
            <ErrorState error={conversations.error} onRetry={() => void conversations.refetch()} />
          ) : conversations.data.length === 0 ? <EmptyState size="sm">{t('ai.noHistory')}</EmptyState> : (
            <ul className="flex flex-col gap-0.5">{conversations.data.map((c) => (
              <li key={c.id}>
                <button type="button" aria-current={c.id === conversationId ? 'true' : undefined}
                  className={cx('w-full rounded-md px-2 py-1.5 text-left hover:bg-surface-2', focusRing, c.id === conversationId && 'bg-primary-soft')}
                  onClick={() => void openConversation(c.id)}>
                  <div className="truncate text-ink">{c.title}</div>
                  <div className="num text-footnote text-ink-muted">{formatDateTime(c.updatedAt ?? c.createdAt)}</div>
                </button>
              </li>
            ))}</ul>
          )}
          {loadError && <p role="alert" className="px-2 py-1 text-caption text-danger-fg">{loadError}</p>}
        </div>
      )}

      <div className="flex-1 space-y-3 overflow-y-auto p-3" aria-live="polite" aria-relevant="additions">
        {turns.length === 0 && (
          <div className="flex flex-col gap-3">
            <p className="text-callout text-ink-muted">{t('ai.hint')}</p>
            {contextPresets.length > 0 && entity && (
              <SuggestionGroup title={t('ai.contextSuggestions')}
                items={contextPresets.map((p) => ({ key: p.key, label: t(`aiAgents.actions.${p.key}.label`),
                  onClick: () => pickSuggestion(t(`aiAgents.actions.${p.key}.question`), p.agent, entity) }))} />
            )}
            {suggestions.length > 0 && (
              <SuggestionGroup title={t('ai.suggestionsTitle')}
                items={suggestions.map((s) => ({ key: s.key, label: t(`ai.suggestions.${s.key}.label`),
                  onClick: () => pickSuggestion(t(`ai.suggestions.${s.key}.question`), s.agent, entity) }))} />
            )}
          </div>
        )}
        {turns.map((m, i) => m.role === 'user' ? (
          <div key={i} className="ml-8 flex justify-end">
            <div className="max-w-full rounded-lg rounded-br-sm bg-primary-soft px-3 py-2 text-sm text-ink">
              <span className="sr-only">{t('ai.you')}: </span><span className="whitespace-pre-wrap">{m.text}</span>
            </div>
          </div>
        ) : <AnswerCard key={i} turn={m} />)}
        {chat.isPending && (
          <div role="status" className="mr-6 flex items-center gap-2 rounded-lg border border-line bg-surface-elevated px-3 py-2 text-sm text-ink-muted">
            <Sparkles aria-hidden className="h-4 w-4 text-ai motion-safe:animate-pulse" />{t('ai.thinking')}
          </div>
        )}
        <div ref={bottom} />
      </div>

      <form
        className="border-t border-line bg-surface-elevated p-3"
        onSubmit={(e) => {
          e.preventDefault();
          send();
        }}
      >
        <div className="flex items-end gap-2">
          <textarea
            ref={input}
            rows={2}
            className="min-h-[2.75rem] flex-1 resize-none rounded-md border border-line-strong bg-surface px-3 py-2 text-sm text-ink placeholder:text-ink-subtle focus:border-focus focus:outline-none focus:ring-2 focus:ring-focus/30"
            aria-label={t('ai.input')}
            aria-describedby="ai-input-hint"
            placeholder={t('ai.input')}
            maxLength={MAX_INPUT}
            value={text}
            onChange={(e) => setText(e.target.value)}
            onKeyDown={(e) => {
              if (e.key === 'Enter' && !e.shiftKey && !e.nativeEvent.isComposing) {
                e.preventDefault();
                send();
              }
            }}
          />
          <Button variant="primary" type="submit" loading={chat.isPending} disabled={text.trim().length === 0 && !chat.isPending} aria-label={t('ai.send')}>
            <Send className="h-4 w-4" aria-hidden />
          </Button>
        </div>
        <div className="mt-1.5 flex items-start justify-between gap-2 text-footnote text-ink-muted">
          <span id="ai-input-hint">{t('ai.inputHint')}</span>
          <span className="num shrink-0" aria-hidden>{text.length}/{MAX_INPUT}</span>
        </div>
        <p className="mt-1 text-footnote text-ink-muted">{t('ai.disclaimer')}</p>
      </form>
    </aside>
  );

  return (
    <>
      <button
        ref={toggle}
        type="button"
        className={cx('flex h-9 items-center gap-1.5 rounded-md px-2 text-sm transition-colors duration-fast hover:bg-white/10 sm:px-2.5', focusRing)}
        aria-expanded={open}
        aria-controls="ai-panel"
        onClick={() => setOpen(!open)}
      >
        <Bot className="h-4 w-4" aria-hidden />
        <span className="hidden lg:inline">{t('ai.open')}</span>
      </button>
      {open && createPortal(panel, document.body)}
    </>
  );
}

function SuggestionGroup({ title, items }: { title: string; items: { key: string; label: string; onClick: () => void }[] }) {
  return (
    <section aria-label={title}>
      <h3 className="mb-1.5 text-caption font-semibold text-ink-muted">{title}</h3>
      <ul className="flex flex-wrap gap-1.5">
        {items.map((s) => (
          <li key={s.key}>
            <button type="button" onClick={s.onClick}
              className={cx('inline-flex items-center gap-1 rounded-full border border-ai/25 bg-ai-soft px-2.5 py-1 text-caption font-medium text-ai transition-colors duration-fast hover:border-ai/50', focusRing)}>
              <Sparkles aria-hidden className="h-3 w-3" />{s.label}
            </button>
          </li>
        ))}
      </ul>
    </section>
  );
}
