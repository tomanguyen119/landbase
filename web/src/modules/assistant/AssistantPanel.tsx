import { Bot, History, Plus, Send, X } from 'lucide-react';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Button, cx } from '../../design-system';
import { useAiContextStore, type AiEntityRef } from '../../platform/ai-context/aiContextStore';
import { useCan } from '../../platform/permissions/useCan';
import { formatDateTime } from '../../platform/format';
import { isFlaggedGrounding, isRefusal, loadMessages, toTurns, useChat, useConversations, type ChatTurn } from './api';

/**
 * Assistant drawer (09 §5, slice READ/SUGGEST). Sends the question with the record on screen; the server answers with the user's own
 * permissions. Answers are suggestions: nothing here approves, posts or changes data.
 */
export function AssistantPanel() {
  const { t } = useTranslation();
  const can = useCan('ai.assistant.use');
  const entity = useAiContextStore((s) => s.entity);
  const open = useAiContextStore((s) => s.open);
  const setOpen = useAiContextStore((s) => s.setOpen);
  const pending = useAiContextStore((s) => s.pending);
  const take = useAiContextStore((s) => s.take);
  const [text, setText] = useState('');
  const [conversationId, setConversationId] = useState<number | null>(null);
  const [turns, setTurns] = useState<ChatTurn[]>([]);
  const [showHistory, setShowHistory] = useState(false);
  const [loadError, setLoadError] = useState<string | null>(null);
  const chat = useChat();
  const conversations = useConversations(open && showHistory);

  // A contextual button (ADR-099) asked a preset question: send it once, for its agent and record.
  useEffect(() => {
    if (!can || !pending || chat.isPending) return;
    const p = take();
    if (p) send(p.question, p.agent, p.entity ?? entity);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [pending?.nonce, can, chat.isPending]);
  if (!can) return null;

  const openConversation = async (id: number) => {
    setLoadError(null);
    try {
      setTurns(toTurns(await loadMessages(id), t('ai.redacted')));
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
          setTurns((x) => [...x, { role: 'assistant', text: r.answer, status: r.status, toolsUsed: r.toolsUsed, notices: r.notices,
            agentName: r.agent && r.agent !== 'GENERAL' ? r.agentName : undefined, promptVersion: r.promptVersion,
            grounding: isFlaggedGrounding(r.grounding?.status) ? r.grounding?.status : undefined }]);
        },
        onError: (e) => setTurns((x) => [...x, { role: 'assistant', text: e instanceof Error ? e.message : t('ai.error'), status: 'ERROR' }]),
      },
    );
  }

  return (
    <>
      <button
        className="flex h-9 items-center gap-1.5 rounded-lg px-2 text-sm text-white/80 transition-colors duration-150 hover:bg-white/10 hover:text-white sm:px-2.5"
        aria-expanded={open}
        aria-controls="ai-panel"
        onClick={() => setOpen(!open)}
      >
        <Bot className="h-4 w-4" aria-hidden />
        <span className="hidden lg:inline">{t('ai.open')}</span>
      </button>
      {open && (
        <aside
          id="ai-panel"
          aria-label={t('ai.title')}
          className="fixed bottom-0 right-0 top-14 z-40 flex w-full max-w-md flex-col border-l border-line bg-surface text-ink shadow-lg"
        >
          <div className="flex items-center gap-2 border-b border-line px-3 py-2">
            <Bot className="h-4 w-4 text-primary" aria-hidden />
            <span className="font-medium">{t('ai.title')}</span>
            <button className="ml-auto rounded p-1 hover:bg-surface-2" aria-label={t('ai.newChat')} title={t('ai.newChat')} onClick={newChat}>
              <Plus className="h-4 w-4" aria-hidden />
            </button>
            <button className="rounded p-1 hover:bg-surface-2" aria-label={t('ai.history')} title={t('ai.history')} aria-pressed={showHistory}
              onClick={() => setShowHistory(!showHistory)}>
              <History className="h-4 w-4" aria-hidden />
            </button>
            <button className="rounded p-1 hover:bg-surface-2" aria-label={t('ai.close')} onClick={() => setOpen(false)}>
              <X className="h-4 w-4" aria-hidden />
            </button>
          </div>
          {entity && (
            <div className="border-b border-line bg-surface-2 px-3 py-1.5 text-xs text-ink-subtle">
              {t('ai.context', { label: entity.label ?? `${entity.type} #${entity.id}` })}
            </div>
          )}
          {showHistory && (
            <div className="max-h-64 overflow-y-auto border-b border-line p-2 text-sm">
              {conversations.isPending ? <p className="text-ink-subtle">{t('ai.thinking')}</p> : conversations.isError ? (
                <p className="text-danger">{conversations.error.message}</p>
              ) : conversations.data.length === 0 ? <p className="text-ink-subtle">{t('ai.noHistory')}</p> : (
                <ul>{conversations.data.map((c) => (
                  <li key={c.id}>
                    <button className={cx('w-full rounded px-2 py-1 text-left hover:bg-surface-2', c.id === conversationId && 'bg-primary-soft')}
                      onClick={() => void openConversation(c.id)}>
                      <div className="truncate">{c.title}</div>
                      <div className="text-xs text-ink-subtle">{formatDateTime(c.updatedAt ?? c.createdAt)}</div>
                    </button>
                  </li>
                ))}</ul>
              )}
              {loadError && <p className="text-danger">{loadError}</p>}
            </div>
          )}
          <div className="flex-1 space-y-3 overflow-y-auto p-3" aria-live="polite">
            {turns.length === 0 && <p className="text-sm text-ink-subtle">{t('ai.hint')}</p>}
            {turns.map((m, i) => (
              <div key={i} className={cx('rounded-md px-3 py-2 text-sm', m.role === 'user' ? 'ml-8 bg-primary-soft' : 'mr-8 bg-surface-2')}>
                {m.agentName && (
                  <div className="mb-1 text-xs font-medium text-ink-subtle">
                    {t('ai.agent', { name: m.agentName })}
                    {m.promptVersion != null && <span className="ml-1 font-normal">{t('aiAgents.promptVersion', { version: m.promptVersion })}</span>}
                  </div>
                )}
                {isRefusal(m.status) && <div className="mb-1 text-xs font-medium text-danger">{t(`ai.status.${m.status}`)}</div>}
                {isFlaggedGrounding(m.grounding) && (
                  <div role="status" className="mb-1 rounded border border-warning px-2 py-1 text-xs font-medium text-warning">
                    {t(`aiEval.grounding.${m.grounding}`)}
                  </div>
                )}
                <div className="whitespace-pre-wrap">{m.text}</div>
                {m.toolsUsed && m.toolsUsed.length > 0 && (
                  <div className="mt-1 text-xs text-ink-subtle">{t('ai.sources', { tools: m.toolsUsed.join(', ') })}</div>
                )}
                {m.notices?.map((n) => (
                  <div key={n} className="mt-1 text-xs text-warning">{n}</div>
                ))}
              </div>
            ))}
            {chat.isPending && <p className="text-sm text-ink-subtle">{t('ai.thinking')}</p>}
          </div>
          <form
            className="flex gap-2 border-t border-line p-3"
            onSubmit={(e) => {
              e.preventDefault();
              send();
            }}
          >
            <textarea
              className="min-h-[2.5rem] flex-1 resize-none rounded-lg border border-line-strong bg-surface px-3 py-1.5 text-sm"
              aria-label={t('ai.input')}
              placeholder={t('ai.input')}
              maxLength={4000}
              value={text}
              onChange={(e) => setText(e.target.value)}
              onKeyDown={(e) => {
                if (e.key === 'Enter' && !e.shiftKey) {
                  e.preventDefault();
                  send();
                }
              }}
            />
            <Button variant="primary" type="submit" loading={chat.isPending} aria-label={t('ai.send')}>
              <Send className="h-4 w-4" aria-hidden />
            </Button>
          </form>
          <p className="px-3 pb-2 text-[11px] text-ink-subtle">{t('ai.disclaimer')}</p>
        </aside>
      )}
    </>
  );
}
