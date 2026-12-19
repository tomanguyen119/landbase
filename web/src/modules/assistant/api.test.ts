import { describe, expect, it } from 'vitest';
import { isFlaggedGrounding, isRefusal, toTurns } from './api';

describe('assistant', () => {
  it('treats blocked and refused answers as notices', () => {
    expect(isRefusal('BLOCKED_FORBIDDEN_ACTION')).toBe(true);
    expect(isRefusal('MODEL_REFUSED')).toBe(true);
    expect(isRefusal('ANSWERED')).toBe(false);
    expect(isRefusal(undefined)).toBe(false);
  });
});

describe('toTurns', () => {
  it('maps stored roles and marks redacted content', () => {
    const turns = toTurns(
      [
        { id: 1, role: 'USER', content: 'Hỏi', contentRedacted: false, model: null, fallbackUsed: false, stopReason: null, createdAt: '' },
        { id: 2, role: 'ASSISTANT', content: null, contentRedacted: true, model: null, fallbackUsed: false, stopReason: null, createdAt: '' },
      ],
      'REDACTED',
    );
    expect(turns).toEqual([{ role: 'user', text: 'Hỏi' }, { role: 'assistant', text: 'REDACTED' }]);
  });
});

describe('toTurns with prompt versions (ADR-099)', () => {
  it('keeps the prompt version an assistant answer used', () => {
    const turns = toTurns(
      [{ id: 3, role: 'ASSISTANT', content: 'Đáp', contentRedacted: false, model: null, fallbackUsed: false, stopReason: null, createdAt: '',
        agentCode: 'CONTRACT', promptVersion: 2 }],
      'REDACTED',
    );
    expect(turns).toEqual([{ role: 'assistant', text: 'Đáp', promptVersion: 2 }]);
  });
});

describe('grounding marker', () => {
  it('flags only partial and ungrounded answers', () => {
    expect(isFlaggedGrounding('UNGROUNDED')).toBe(true);
    expect(isFlaggedGrounding('PARTIAL')).toBe(true);
    expect(isFlaggedGrounding('GROUNDED')).toBe(false);
    expect(isFlaggedGrounding('NOT_APPLICABLE')).toBe(false);
    expect(isFlaggedGrounding(undefined)).toBe(false);
  });
  it('keeps the grounding status of stored answers', () => {
    const turns = toTurns(
      [{ id: 1, role: 'ASSISTANT', content: 'Doanh số 12,5 tỷ', contentRedacted: false, model: null, fallbackUsed: false, stopReason: null, createdAt: '',
        groundingStatus: 'UNGROUNDED' },
      { id: 2, role: 'ASSISTANT', content: 'OK', contentRedacted: false, model: null, fallbackUsed: false, stopReason: null, createdAt: '',
        groundingStatus: 'GROUNDED' }],
      'REDACTED',
    );
    expect(turns).toEqual([{ role: 'assistant', text: 'Doanh số 12,5 tỷ', grounding: 'UNGROUNDED' }, { role: 'assistant', text: 'OK' }]);
  });
});
