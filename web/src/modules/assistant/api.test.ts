import { describe, expect, it } from 'vitest';
import { isRefusal } from './api';

describe('assistant', () => {
  it('treats blocked and refused answers as notices', () => {
    expect(isRefusal('BLOCKED_FORBIDDEN_ACTION')).toBe(true);
    expect(isRefusal('MODEL_REFUSED')).toBe(true);
    expect(isRefusal('ANSWERED')).toBe(false);
    expect(isRefusal(undefined)).toBe(false);
  });
});
