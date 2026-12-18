import { describe, expect, it } from 'vitest';
import { groupSecret } from './SecurityPage';

describe('security page', () => {
  it('groups the authenticator secret in blocks of four', () => {
    expect(groupSecret('GEZDGNBVGY3TQOJQ')).toBe('GEZD GNBV GY3T QOJQ');
    expect(groupSecret('ABCDE')).toBe('ABCD E');
  });
});
