import { describe, expect, it } from 'vitest';
import { isRefusal, toTurns } from './api';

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
