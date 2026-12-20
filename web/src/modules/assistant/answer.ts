import type { Tone } from '../../design-system';
import type { AiEntityRef } from '../../platform/ai-context/aiContextStore';
import { isFlaggedGrounding, isRefusal, toTurns, type ChatReply, type ChatTurn, type StoredMessage } from './api';

/**
 * How an assistant answer is shown (UI_BRIEF, audit F15): three labelled parts – the data the server read (tools, the record on screen), the
 * text the model wrote (inference), and what a person must verify (numbers the grounding check could not trace, notices). Nothing here
 * changes the answer: the parts come from the reply the server returned (ADR-099 / ADR-100).
 */
export type AnswerTurn = ChatTurn & {
  /** GROUNDED | PARTIAL | UNGROUNDED | NOT_APPLICABLE – every status, not only the flagged ones (`grounding`). */
  groundingStatus?: string;
  /** Figures of the answer that matched no data read in the turn, as written in the answer (ADR-100). */
  unmatched?: string[];
  /** The server's grounding warning; it is also in `notices`, shown once in the verification part. */
  groundingWarning?: string | null;
  /** VERIFIED (the record was sent), NONE, DROPPED_NO_ACCESS, DROPPED_INVALID. */
  contextStatus?: string;
  /** The record that was on screen when the question was asked. */
  about?: AiEntityRef | null;
  model?: string | null;
  fallbackUsed?: boolean;
  /** Loaded from the history: tools and unmatched figures are not stored with the message. */
  fromHistory?: boolean;
};

/** Reply of POST /ai/chat → an answer turn (no field is invented; missing ones stay undefined). */
export function replyToTurn(r: ChatReply, about: AiEntityRef | null): AnswerTurn {
  return {
    role: 'assistant', text: r.answer, status: r.status, toolsUsed: r.toolsUsed, notices: r.notices,
    agentName: r.agent && r.agent !== 'GENERAL' ? r.agentName : undefined, promptVersion: r.promptVersion,
    grounding: isFlaggedGrounding(r.grounding?.status) ? r.grounding?.status : undefined,
    groundingStatus: r.grounding?.status ?? undefined, unmatched: r.grounding?.unmatched ?? [], groundingWarning: r.grounding?.warning ?? null,
    contextStatus: r.contextStatus, about: r.contextStatus === 'VERIFIED' ? about : null, model: r.model, fallbackUsed: r.fallbackUsed,
  };
}

/** Stored messages of a conversation → turns, keeping every grounding status and marking them as history. */
export function historyTurns(messages: StoredMessage[], redactedText: string): AnswerTurn[] {
  const base = toTurns(messages, redactedText);
  return base.map((turn, i) => {
    const m = messages[i]!;
    if (turn.role === 'user') return turn;
    return { ...turn, fromHistory: true, groundingStatus: m.groundingStatus ?? undefined, model: m.model, fallbackUsed: m.fallbackUsed };
  });
}

/** Badge tone and i18n key of a grounding status (meaning in the text, never colour alone). */
export function groundingBadge(status: string | undefined | null): { tone: Tone; key: string } | null {
  switch (status) {
    case 'GROUNDED': return { tone: 'success', key: 'ai.groundingBadge.GROUNDED' };
    case 'PARTIAL': return { tone: 'warning', key: 'ai.groundingBadge.PARTIAL' };
    case 'UNGROUNDED': return { tone: 'danger', key: 'ai.groundingBadge.UNGROUNDED' };
    case 'NOT_APPLICABLE': return { tone: 'neutral', key: 'ai.groundingBadge.NOT_APPLICABLE' };
    default: return null;
  }
}

export type Segment = { text: string; unverified: boolean };

/**
 * Splits the answer so that every occurrence of an unmatched figure can be highlighted. Longer figures win over shorter ones that they contain
 * ("1,2 tỷ đồng" before "1,2"); the text itself is never altered.
 */
export function markUnverified(text: string, unmatched: readonly string[] | undefined): Segment[] {
  const needles = [...new Set((unmatched ?? []).map((u) => u.trim()).filter((u) => u.length > 0))].sort((a, b) => b.length - a.length);
  if (needles.length === 0 || text.length === 0) return text.length === 0 ? [] : [{ text, unverified: false }];
  const taken = new Array<boolean>(text.length).fill(false);
  for (const n of needles) {
    let from = 0;
    for (;;) {
      const at = text.indexOf(n, from);
      if (at < 0) break;
      const end = at + n.length;
      // A figure glued to more digits is a different number ("12" inside "123").
      const glued = (at > 0 && /\d/.test(text[at - 1]!)) || (end < text.length && /\d/.test(text[end]!) && /\d$/.test(n));
      if (!glued && !taken.slice(at, end).some(Boolean)) taken.fill(true, at, end);
      from = at + 1;
    }
  }
  const out: Segment[] = [];
  for (let i = 0; i < text.length; i++) {
    const last = out[out.length - 1];
    if (last && last.unverified === taken[i]) last.text += text[i];
    else out.push({ text: text[i]!, unverified: taken[i]! });
  }
  return out;
}

/** Notices other than the grounding warning (that one is shown with the unverified figures). */
export const otherNotices = (t: AnswerTurn) => (t.notices ?? []).filter((n) => n !== t.groundingWarning);

/** Whether the answer has something a person must check before using it. */
export function needsVerification(t: AnswerTurn): boolean {
  return isFlaggedGrounding(t.groundingStatus ?? t.grounding) || (t.unmatched?.length ?? 0) > 0 || otherNotices(t).length > 0 || t.status === 'INCOMPLETE';
}

export const isFailed = (t: ChatTurn) => t.status === 'ERROR' || isRefusal(t.status);

/**
 * Detail screen of a record the assistant can be asked about (the AI context types of the internal app). Unknown types get no link rather
 * than a guessed one.
 */
const ENTITY_ROUTES: Record<string, (id: number) => string> = {
  'prj.Project': (id) => `/app/projects/${id}`,
  'prop.Property': (id) => `/app/properties/${id}`,
  'crm.Customer': (id) => `/app/customers/${id}`,
  'crm.Lead': (id) => `/app/leads/${id}`,
  'sal.Transaction': (id) => `/app/transactions/${id}`,
  'ctr.Contract': (id) => `/app/contracts/${id}`,
  'cs.Ticket': (id) => `/app/tickets/${id}`,
  'mkt.Campaign': (id) => `/app/campaigns/${id}`,
  'gl.JournalEntry': (id) => `/app/gl/entries/${id}`,
  'pur.PurchaseOrder': (id) => `/app/pur/orders/${id}`,
  'ast.Asset': (id) => `/app/ast/assets/${id}`,
  'agy.AgencyContract': (id) => `/app/agency-contracts/${id}`,
  'hdo.HandoverPlan': (id) => `/app/handover-plans/${id}`,
  'hdo.HandoverItem': (id) => `/app/handover-items/${id}`,
  'ivm.InvestmentCase': (id) => `/app/ivm/cases/${id}/analytics`,
};

export const entityPath = (e: AiEntityRef | null | undefined): string | null =>
  e && Number.isInteger(e.id) && e.id > 0 ? ENTITY_ROUTES[e.type]?.(e.id) ?? null : null;

/** i18n key of a tool code ("land.parcel_list" → "ai.toolNames.land.parcel_list"); the caller falls back to the code. */
export const toolKey = (code: string) => `ai.toolNames.${code}`;
