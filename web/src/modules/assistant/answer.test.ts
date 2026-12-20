import { describe, expect, it } from 'vitest';
import vi from '../../platform/i18n/vi.json';
import { AI_SUGGESTIONS, suggestionsFor } from '../../domain-ui/aiPresets';
import type { ChatReply } from './api';
import { entityPath, groundingBadge, historyTurns, markUnverified, needsVerification, otherNotices, replyToTurn, toolKey } from './answer';

const reply = (over: Partial<ChatReply> = {}): ChatReply => ({
  conversationId: 1, messageId: 2, answer: 'Công nợ quá hạn là 1,2 tỷ, gồm 15 đợt.', status: 'ANSWERED', contextStatus: 'VERIFIED',
  toolsUsed: ['col.installment_aging'], model: 'm', fallbackUsed: false, notices: ['Cảnh báo X'], agent: 'COLLECTION', agentName: 'Trợ lý thu tiền',
  promptVersion: 3, grounding: { status: 'PARTIAL', checked: 2, unmatched: ['1,2 tỷ'], warning: 'Cảnh báo X' }, ...over,
});

describe('answer parts (source / inference / verification)', () => {
  it('maps a reply without inventing fields; the record link only when the server verified it', () => {
    const about = { type: 'ctr.Contract', id: 7, label: 'HĐ-07' };
    const t = replyToTurn(reply(), about);
    expect(t).toMatchObject({ role: 'assistant', groundingStatus: 'PARTIAL', grounding: 'PARTIAL', unmatched: ['1,2 tỷ'], groundingWarning: 'Cảnh báo X',
      agentName: 'Trợ lý thu tiền', promptVersion: 3, about });
    expect(replyToTurn(reply({ contextStatus: 'DROPPED_NO_ACCESS' }), about).about).toBeNull();
    expect(replyToTurn(reply({ agent: 'GENERAL' }), null).agentName).toBeUndefined();
    expect(replyToTurn(reply({ grounding: null }), null).groundingStatus).toBeUndefined();
  });

  it('shows the grounding warning once (not again among the notices)', () => {
    const t = replyToTurn(reply({ notices: ['Cảnh báo X', 'Câu trả lời bị cắt'] }), null);
    expect(otherNotices(t)).toEqual(['Câu trả lời bị cắt']);
  });

  it('marks every occurrence of an unmatched figure, longest first, never inside a longer number', () => {
    expect(markUnverified('A 1,2 tỷ và 1,2 tỷ', ['1,2 tỷ'])).toEqual([
      { text: 'A ', unverified: false }, { text: '1,2 tỷ', unverified: true }, { text: ' và ', unverified: false }, { text: '1,2 tỷ', unverified: true }]);
    expect(markUnverified('Có 112 căn, 12 căn trống', ['12 căn'])).toEqual([
      { text: 'Có 112 căn, ', unverified: false }, { text: '12 căn', unverified: true }, { text: ' trống', unverified: false }]);
    expect(markUnverified('15%', ['15', '15%'])).toEqual([{ text: '15%', unverified: true }]);
    expect(markUnverified('Không có số', [])).toEqual([{ text: 'Không có số', unverified: false }]);
    expect(markUnverified('', ['1'])).toEqual([]);
  });

  it('gives every grounding status a labelled badge', () => {
    expect(groundingBadge('GROUNDED')).toEqual({ tone: 'success', key: 'ai.groundingBadge.GROUNDED' });
    expect(groundingBadge('PARTIAL')?.tone).toBe('warning');
    expect(groundingBadge('UNGROUNDED')?.tone).toBe('danger');
    expect(groundingBadge('NOT_APPLICABLE')?.tone).toBe('neutral');
    expect(groundingBadge(undefined)).toBeNull();
    for (const s of ['GROUNDED', 'PARTIAL', 'UNGROUNDED', 'NOT_APPLICABLE']) expect((vi.ai.groundingBadge as Record<string, string>)[s]).toBeTruthy();
  });

  it('asks for verification only when there is something to verify', () => {
    expect(needsVerification(replyToTurn(reply(), null))).toBe(true);
    expect(needsVerification(replyToTurn(reply({ notices: [], grounding: { status: 'GROUNDED', checked: 2, unmatched: [], warning: null } }), null))).toBe(false);
    expect(needsVerification(replyToTurn(reply({ status: 'INCOMPLETE', notices: [], grounding: null }), null))).toBe(true);
  });

  it('links only known record types', () => {
    expect(entityPath({ type: 'ctr.Contract', id: 7 })).toBe('/app/contracts/7');
    expect(entityPath({ type: 'ivm.InvestmentCase', id: 3 })).toBe('/app/ivm/cases/3/analytics');
    expect(entityPath({ type: 'land.Parcel', id: 3 })).toBeNull();
    expect(entityPath({ type: 'ctr.Contract', id: 0 })).toBeNull();
    expect(entityPath(null)).toBeNull();
  });

  it('marks history turns (tools are not stored) and keeps every grounding status', () => {
    const turns = historyTurns([
      { id: 1, role: 'USER', content: 'Hỏi', contentRedacted: false, model: null, fallbackUsed: false, stopReason: null, createdAt: '' },
      { id: 2, role: 'ASSISTANT', content: 'Đáp', contentRedacted: false, model: 'm', fallbackUsed: true, stopReason: null, createdAt: '', groundingStatus: 'GROUNDED' },
    ], 'R');
    expect(turns[0]).toEqual({ role: 'user', text: 'Hỏi' });
    expect(turns[1]).toMatchObject({ role: 'assistant', text: 'Đáp', fromHistory: true, groundingStatus: 'GROUNDED', fallbackUsed: true });
  });

  it('names tools in Vietnamese', () => {
    const names = vi.ai.toolNames as unknown as Record<string, Record<string, string>>;
    const [mod, name] = toolKey('land.parcel_list').replace('ai.toolNames.', '').split('.');
    expect(names[mod!]![name!]).toBe('Sổ thửa đất');
  });
});

describe('starter suggestions', () => {
  it('only use tools an agent has, have Vietnamese texts, and follow the view permission', () => {
    const texts = vi.ai.suggestions as Record<string, { label: string; question: string }>;
    for (const s of AI_SUGGESTIONS) {
      expect(texts[s.key]?.label, s.key).toBeTruthy();
      expect(texts[s.key]?.question, s.key).toBeTruthy();
    }
    expect(suggestionsFor([]).map((s) => s.key)).toEqual(['myApprovals']);
    expect(suggestionsFor(['land.parcel.view']).map((s) => s.key)).toEqual(['parcelSearch', 'parcelDisputed', 'myApprovals']);
  });
});
