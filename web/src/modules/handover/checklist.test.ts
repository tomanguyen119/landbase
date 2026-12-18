import { describe, expect, it } from 'vitest';
import { blankChecklistItem } from './api';

describe('checklist template editing', () => {
  it('numbers a new line after the highest existing one', () => {
    const first = blankChecklistItem([]);
    expect(first.seqNo).toBe(1);
    expect(blankChecklistItem([first, { ...first, seqNo: 5 }]).seqNo).toBe(6);
    expect(first.resultType).toBe('PASS_FAIL');
    expect(first.isMandatory).toBe(true);
  });
});
