import { describe, expect, it } from 'vitest';
import { reassignTarget } from './reassign';

describe('reassignTarget', () => {
  it('needs a chosen user other than the current assignee', () => {
    expect(reassignTarget(5, null)).toBeNull();
    expect(reassignTarget(5, 5)).toBeNull();
    expect(reassignTarget(5, 8)).toBe(8);
    expect(reassignTarget(null, 8)).toBe(8);
  });
});
